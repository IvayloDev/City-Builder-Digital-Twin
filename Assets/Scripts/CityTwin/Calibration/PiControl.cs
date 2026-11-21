using System;
using System.Diagnostics;
using System.Net.Sockets;
using System.Threading;
using UnityEngine;
using CityTwin.Input;
using Debug = UnityEngine.Debug;

namespace CityTwin.Calibration
{
    /// <summary>
    /// The four reacTIVision Raspberry Pis, watched and controlled from the game so staff don't need a terminal.
    /// A background thread checks each Pi every few seconds: is it on the network (SSH port open) and is its tracker
    /// running (over SSH with this PC's key, no password). Restart and reboot also go over SSH, off the main thread.
    /// Tile counts and message rates come from the play area listening to that Pi's port.
    /// </summary>
    public sealed class PiControl
    {
        public enum Reach { Unknown, Online, Offline }
        public enum Tracker { Unknown, Running, RunningCameraView, Stopped, NoAccess }

        public sealed class Pi
        {
            public int Input;
            public string Address;
            public volatile Reach Reach;
            public volatile Tracker Tracker;
            public volatile string Busy;      // action in progress, or null
            public volatile string Result;    // last action's outcome, shown for a while
            public float ResultUntil;
            // Main thread: from the play area on this Pi's port.
            public int Tiles = -1;            // -1 = no play area listens to this Pi
            public float MessagesPerSecond;
            internal int LastMessages = -1;
        }

        public static readonly PiControl Instance = new PiControl();

        public readonly Pi[] Pis = new Pi[SensorInputPorts.Count];

        private const int ReachEverySeconds = 3;
        private const int TrackerEverySeconds = 10;
        private const int SshTimeoutMs = 15000;
        private Thread _poller;
        private float _nextRate;
        private TileTrackingManager[] _sensors = new TileTrackingManager[0];
        private float _nextSensorLookup;

        private PiControl()
        {
            for (int i = 0; i < Pis.Length; i++)
                Pis[i] = new Pi { Input = i, Address = SensorInputPorts.PiAddressOf(i) };
        }

        /// <summary>Call every frame from the UI that shows the Pis: starts the checks and updates tiles and rates.</summary>
        public void Tick()
        {
            if (_poller == null)
            {
                _poller = new Thread(PollLoop) { IsBackground = true, Name = "PiControl" };
                _poller.Start();
            }

            float now = Time.unscaledTime;
            if (now >= _nextSensorLookup)
            {
                _nextSensorLookup = now + 2f;
                _sensors = UnityEngine.Object.FindObjectsByType<TileTrackingManager>(FindObjectsSortMode.None);
            }

            bool rate = now >= _nextRate;
            if (rate) _nextRate = now + 1f;
            foreach (var pi in Pis)
            {
                TileTrackingManager sensor = null;
                foreach (var s in _sensors)
                    if (s != null && s.isActiveAndEnabled && SensorInputPorts.InputOf(s.ListenPort) == pi.Input) { sensor = s; break; }
                pi.Tiles = sensor != null ? sensor.LiveInputCount : -1;
                if (!rate) continue;
                int messages = sensor != null ? sensor.OscMessageCount : -1;
                pi.MessagesPerSecond = messages >= 0 && pi.LastMessages >= 0 ? Mathf.Max(0, messages - pi.LastMessages) : 0f;
                pi.LastMessages = messages;
                if (pi.Result != null && now >= pi.ResultUntil && pi.Busy == null) pi.Result = null;
            }
        }

        /// <summary>Stop and start the tracker (also closes a camera-view window someone left open).</summary>
        public void RestartTracker(int input)
        {
            Run(input, "RESTARTING", "pkill -x reacTIVision; sleep 1; systemctl --user restart reactivision && echo ok", rebooting: false);
        }

        /// <summary>Reboot the Pi. It comes back in normal mode with the tracker running, about a minute later.</summary>
        public void Reboot(int input)
        {
            Run(input, "REBOOTING", "sudo systemctl reboot", rebooting: true);
        }

        public bool AnyBusy
        {
            get { foreach (var pi in Pis) if (pi.Busy != null) return true; return false; }
        }

        private void Run(int input, string busy, string command, bool rebooting)
        {
            if (input < 0 || input >= Pis.Length) return;
            var pi = Pis[input];
            if (pi.Busy != null) return;
            pi.Busy = busy;
            pi.Result = null;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string result;
                try
                {
                    int code = Ssh(pi.Address, command, out string output);
                    if (rebooting)
                    {
                        // The connection drops as the Pi goes down, so any exit is fine unless SSH never got in.
                        result = code == 255 && !output.Contains("closed") && !output.Contains("reset") ? "NO ACCESS" : "REBOOTING, BACK IN ~1 MIN";
                        if (result != "NO ACCESS") { pi.Reach = Reach.Offline; pi.Tracker = Tracker.Unknown; }
                    }
                    else
                    {
                        result = output.Contains("ok") ? "RESTARTED" : code == 255 ? "NO ACCESS" : "RESTART FAILED";
                        if (result == "RESTARTED") pi.Tracker = Tracker.Running;
                    }
                    Debug.Log($"[PiControl] {pi.Address} {busy}: exit {code}, {output.Trim()}");
                }
                catch (Exception e)
                {
                    result = "FAILED";
                    Debug.LogWarning($"[PiControl] {pi.Address} {busy} failed: {e.Message}");
                }
                pi.Result = result;
                pi.ResultUntil = float.MaxValue; // set properly on the main thread below
                pi.Busy = null;
                _resultStamp = true;
            });
        }

        private volatile bool _resultStamp;

        /// <summary>Main thread: results from worker threads get their display time here.</summary>
        public void StampResults()
        {
            if (!_resultStamp) return;
            _resultStamp = false;
            foreach (var pi in Pis)
                if (pi.Result != null && pi.ResultUntil == float.MaxValue) pi.ResultUntil = Time.unscaledTime + 20f;
        }

        private void PollLoop()
        {
            int tick = 0;
            while (true)
            {
                foreach (var pi in Pis)
                {
                    if (pi.Busy != null) continue;
                    bool online = PortOpen(pi.Address, 22, 700);
                    pi.Reach = online ? Reach.Online : Reach.Offline;
                    if (!online) { pi.Tracker = Tracker.Unknown; continue; }
                    if (tick % (TrackerEverySeconds / ReachEverySeconds) != 0 && pi.Tracker != Tracker.Unknown) continue;
                    try
                    {
                        int code = Ssh(pi.Address, "systemctl --user is-active reactivision; pgrep -x reacTIVision > /dev/null && echo proc", out string output);
                        if (code == 255) pi.Tracker = Tracker.NoAccess;
                        else if (output.StartsWith("active")) pi.Tracker = Tracker.Running;
                        else if (output.Contains("proc")) pi.Tracker = Tracker.RunningCameraView; // started by hand (camera window)
                        else pi.Tracker = Tracker.Stopped;
                    }
                    catch (Exception e)
                    {
                        pi.Tracker = Tracker.NoAccess;
                        Debug.LogWarning($"[PiControl] {pi.Address} status check failed: {e.Message}");
                    }
                }
                tick++;
                Thread.Sleep(ReachEverySeconds * 1000);
            }
        }

        private static bool PortOpen(string host, int port, int timeoutMs)
        {
            try
            {
                using (var client = new TcpClient())
                {
                    var connect = client.BeginConnect(host, port, null, null);
                    bool ok = connect.AsyncWaitHandle.WaitOne(timeoutMs) && client.Connected;
                    if (ok) client.EndConnect(connect);
                    return ok;
                }
            }
            catch
            {
                return false;
            }
        }

        private static string SshExe
        {
            get
            {
                string windows = System.IO.Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe");
                return System.IO.File.Exists(windows) ? windows : "ssh";
            }
        }

        /// <summary>One command on a Pi as user pi, with this PC's SSH key (never a password prompt).</summary>
        private static int Ssh(string host, string command, out string output)
        {
            var info = new ProcessStartInfo
            {
                FileName = SshExe,
                Arguments = $"-o BatchMode=yes -o ConnectTimeout=4 -o StrictHostKeyChecking=accept-new pi@{host} \"{command}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using (var process = Process.Start(info))
            {
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(SshTimeoutMs))
                {
                    try { process.Kill(); } catch { }
                    output = "timeout";
                    return -1;
                }
                output = (stdout.Result ?? "") + (stderr.Result ?? "");
                return process.ExitCode;
            }
        }
    }
}
