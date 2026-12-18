using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using UnityEngine;
using CityTwin.Core;
using Debug = UnityEngine.Debug;

namespace CityTwin.Calibration
{
    /// <summary>
    /// The game's side of "Video out": while that table setup is active it keeps a second window open (a second, idle
    /// copy of this program, see <see cref="VideoOutViewer"/>) that fills the chosen monitor with the four games, and
    /// restarts it if it dies. The picture travels over Spout on the graphics card. Unity's own second display is not
    /// used: it drew a zoomed, cropped picture on a monitor of another size.
    /// </summary>
    public sealed class VideoOutControl : MonoBehaviour
    {
        public enum State { Off, Editor, NoSecondMonitor, Starting, Showing, NoPicture, Failed }

        public static VideoOutControl Instance { get; private set; }

        private const float MonitorScanSeconds = 2f;
        private const float RestartDelay = 3f;
        private const int MaxQuickRestarts = 4;
        private const float StartupSeconds = 20f;
        private const long StatusFreshMs = 4000;
        private const long IdentifyMs = 5000;

        private readonly List<DisplayInfo> _raw = new List<DisplayInfo>();
        private List<MonitorInfo> _monitors = new List<MonitorInfo>();
        private string _savedKey;
        private long _identifyUntilMs;
        private float _nextScan, _nextStatus, _nextLaunch, _launchedAt;
        private int _quickRestarts;
        private Process _window;
        private string _lastOrder;

        public State Current { get; private set; }
        public IReadOnlyList<MonitorInfo> Monitors => _monitors;
        /// <summary>The monitor this game's own window (with the staff controls) is on.</summary>
        public string StaffKey { get; private set; } = "";
        /// <summary>The monitor the picture goes to, or -1.</summary>
        public int Target => MonitorInfo.Pick(_monitors, _savedKey, StaffKey);
        /// <summary>Showing in a small window on the staff screen, to check the picture without a second monitor.</summary>
        public bool TestWindow { get; private set; }
        public bool Identifying => VideoOutFiles.NowMs < _identifyUntilMs;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (ProcessRole.IsVideoWindow || Instance != null) return;
            var go = new GameObject("VideoOutControl");
            DontDestroyOnLoad(go);
            go.AddComponent<VideoOutControl>();
        }

        private void Awake()
        {
            Instance = this;
            VideoOutFiles.Read(VideoOutFiles.TryLoad(VideoOutFiles.OrderPath)).TryGetValue("monitor", out _savedKey);
        }

        private void OnDestroy()
        {
            CloseWindow();
            if (Instance == this) Instance = null;
        }

        private void OnApplicationQuit() => CloseWindow();

        // ---------- actions (setup menu) ----------

        public void Choose(int monitor)
        {
            if (monitor < 0 || monitor >= _monitors.Count || _monitors[monitor].Key == StaffKey) return;
            _savedKey = _monitors[monitor].Key;
            TestWindow = false;
            SendOrder();
        }

        /// <summary>Show each screen's number on it for a few seconds.</summary>
        public void Identify()
        {
            _identifyUntilMs = VideoOutFiles.NowMs + IdentifyMs;
            SendOrder();
        }

        public void Reopen()
        {
            CloseWindow();
            _quickRestarts = 0;
            _nextLaunch = 0f;
        }

        public void ToggleTestWindow()
        {
            TestWindow = !TestWindow;
            if (_quickRestarts >= MaxQuickRestarts) Reopen();
            SendOrder();
        }

        private GUIStyle _number;

        // The video window shows its own number (VideoOutViewer); this is the staff screen's.
        private void OnGUI()
        {
            if (!Identifying || Current == State.Off) return;
            int staff = -1;
            for (int i = 0; i < _monitors.Count; i++)
                if (_monitors[i].Key == StaffKey) staff = i;
            if (staff < 0) return;
            _number ??= new GUIStyle { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, normal = { textColor = new Color(0.016f, 0.757f, 0.996f) } };
            _number.fontSize = Mathf.RoundToInt(Screen.height * 0.35f);
            GUI.depth = -2000;
            GUI.Label(new Rect(0f, 0f, Screen.width, Screen.height), VideoOutFiles.Text(staff + 1), _number);
        }

        // ---------- keeping the window alive ----------

        private void Update()
        {
            var rig = ProjectionOutputRig.Active;
            if (rig == null || rig.ActiveSetup != TableSetups.VideoOut)
            {
                CloseWindow();
                Current = State.Off;
                return;
            }

            float now = Time.unscaledTime;
            if (now >= _nextScan)
            {
                _nextScan = now + MonitorScanSeconds;
                _monitors = MonitorInfo.ReadAll(_raw);
                StaffKey = MonitorInfo.From(Screen.mainWindowDisplayInfo).Key;
            }
            if (Application.isEditor) { Current = State.Editor; return; } // only a built game can open its second window
            if (Target < 0 && !TestWindow)
            {
                CloseWindow();
                Current = State.NoSecondMonitor;
                return;
            }

            SendOrder();
            if (_window != null && HasExited(_window))
            {
                _quickRestarts = now - _launchedAt < 60f ? _quickRestarts + 1 : 0;
                Debug.LogWarning("[VideoOut] The video window closed" + (_quickRestarts < MaxQuickRestarts ? "; reopening it." : " again and again; press REOPEN to retry."));
                _window.Dispose();
                _window = null;
                _nextLaunch = now + RestartDelay;
            }
            if (_window == null)
            {
                if (_quickRestarts >= MaxQuickRestarts) { Current = State.Failed; return; }
                Current = State.Starting;
                if (now >= _nextLaunch) Launch(now);
                return;
            }
            if (now < _nextStatus) return;
            _nextStatus = now + 0.5f;
            WindowPrefs.Restore(); // the video window saves its size over the game's
            var status = VideoOutFiles.Read(VideoOutFiles.TryLoad(VideoOutFiles.StatusPath));
            bool fresh = VideoOutFiles.Number(status, "pid") == _window.Id
                         && VideoOutFiles.NowMs - VideoOutFiles.Number(status, "time") < StatusFreshMs;
            Current = fresh ? (VideoOutFiles.Number(status, "picture") == 1 ? State.Showing : State.NoPicture)
                : now - _launchedAt < StartupSeconds ? State.Starting : State.Failed;
        }

        private void SendOrder()
        {
            int target = Target;
            string order = VideoOutFiles.Write(
                ("monitor", _savedKey ?? ""),
                ("target", target >= 0 && !TestWindow ? _monitors[target].Key : VideoOutFiles.TestWindow),
                ("number", TestWindow || target < 0 ? "" : VideoOutFiles.Text(target + 1)), // a test window is not a screen
                ("identifyUntil", VideoOutFiles.Text(_identifyUntilMs)));
            if (order != _lastOrder && VideoOutFiles.TrySave(VideoOutFiles.OrderPath, order)) _lastOrder = order;
        }

        private void Launch(float now)
        {
            _launchedAt = now;
            _nextLaunch = now + RestartDelay;
            WindowPrefs.Remember();
            try
            {
                int me;
                using (var self = Process.GetCurrentProcess()) me = self.Id;
                string log = Path.Combine(Application.persistentDataPath, "video_out.log"); // not the game's Player.log
                _window = Process.Start(new ProcessStartInfo
                {
                    FileName = GameExe,
                    Arguments = $"{ProcessRole.VideoWindowOption} {ProcessRole.ParentOption} {me} -logFile \"{log}\" " +
                                "-popupwindow -screen-fullscreen 0 -screen-width 320 -screen-height 320",
                    UseShellExecute = false,
                });
                Debug.Log($"[VideoOut] Video window started (process {_window?.Id}).");
            }
            catch (Exception e)
            {
                _quickRestarts = MaxQuickRestarts;
                Debug.LogError($"[VideoOut] Could not start the video window: {e.Message}");
            }
        }

        // Application.dataPath is "<folder>/<game>_Data", next to "<game>.exe".
        private static string GameExe
        {
            get
            {
                string data = Application.dataPath;
                const string suffix = "_Data";
                return (data.EndsWith(suffix, StringComparison.Ordinal) ? data.Substring(0, data.Length - suffix.Length) : data) + ".exe";
            }
        }

        private void CloseWindow()
        {
            if (_window == null) return;
            try { if (!_window.HasExited) _window.Kill(); }
            catch (Exception e) { Debug.LogWarning($"[VideoOut] Could not close the video window: {e.Message}"); }
            _window.Dispose();
            _window = null;
            WindowPrefs.Restore();
        }

        private static bool HasExited(Process process)
        {
            try { return process.HasExited; }
            catch (Exception) { return true; }
        }
    }
}
