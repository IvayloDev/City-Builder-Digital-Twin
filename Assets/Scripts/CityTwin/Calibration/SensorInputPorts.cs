using System;
using System.Collections.Generic;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using UnityEngine;
using CityTwin.Input;

namespace CityTwin.Calibration
{
    /// <summary>
    /// The four camera inputs (one reacTIVision Pi each) and which play area listens to which. Input n is the UDP port
    /// its Pi sends TUIO to (3332..3335, Pi 192.168.50.2..5). The choice is saved per play area in the table calibration
    /// file (<see cref="SensorCalibration.inputPort"/>) and wins over the port in game_config.json.
    /// </summary>
    public static class SensorInputPorts
    {
        public const int Count = 4;
        public const int FirstPort = 3332;
        private const string PiSubnet = "192.168.50.";

        public static int PortOf(int input) => FirstPort + input;

        /// <summary>0-based input for a port, or -1 when the port isn't one of the camera inputs.</summary>
        public static int InputOf(int port) => port >= FirstPort && port < FirstPort + Count ? port - FirstPort : -1;

        public static string PiAddressOf(int input) => PiSubnet + (input + 2);

        private static volatile string _piNetworkAddress;
        private static float _nextAddressCheck;

        /// <summary>This PC's address on the Pi network right now, or null: for the help page. Looked up in the background
        /// every few seconds, so plugging in the cable shows without a restart.</summary>
        public static string PiNetworkAddress
        {
            get
            {
                if (Time.unscaledTime >= _nextAddressCheck || _nextAddressCheck > Time.unscaledTime + 10f)
                {
                    _nextAddressCheck = Time.unscaledTime + 3f;
                    System.Threading.ThreadPool.QueueUserWorkItem(_ =>
                    {
                        try { _piNetworkAddress = FindPiNetworkAddress(); }
                        catch (Exception) { _piNetworkAddress = null; }
                    });
                }
                return _piNetworkAddress;
            }
        }

        private static string FindPiNetworkAddress()
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                foreach (var address in nic.GetIPProperties().UnicastAddresses)
                {
                    if (address.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    string ip = address.Address.ToString();
                    if (ip.StartsWith(PiSubnet, StringComparison.Ordinal)) return ip;
                }
            }
            return null;
        }

        private static string _bindHost;

        /// <summary>This PC's address on the Pi network, so the receiver hears the Pis; any address when it has none.</summary>
        public static string BindHost
        {
            get
            {
                if (_bindHost != null) return _bindHost;
                _bindHost = "0.0.0.0";
                try
                {
                    _bindHost = FindPiNetworkAddress() ?? _bindHost;
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[SensorInputPorts] Could not read network addresses ({e.Message}); listening on all of them.");
                }
                return _bindHost;
            }
        }

        /// <summary>
        /// Point every play area's receiver at its saved camera input. Receivers that change are all closed before any
        /// reopens, so two play areas can swap inputs without one failing to bind a port the other still holds.
        /// </summary>
        public static void ApplyAll()
        {
            var rig = UnityEngine.Object.FindFirstObjectByType<ProjectionOutputRig>(FindObjectsInactive.Include);
            if (rig == null) return;
            var store = rig.Store;
            if (store.Current == null) store.Load();
            var file = store.Current;

            var changing = new List<(TileTrackingManager sensor, int port)>();
            foreach (var sensor in UnityEngine.Object.FindObjectsByType<TileTrackingManager>(FindObjectsSortMode.None))
            {
                var root = sensor.InstanceRoot;
                if (root == null) continue;
                var saved = file?.FindSensor(sensor.SensorIndex);
                int port = saved != null && saved.inputPort > 0 ? saved.inputPort : 0;
                if (root.InputPortOverride != port) changing.Add((sensor, port));
            }
            if (changing.Count == 0) return;

            foreach (var (sensor, _) in changing)
                if (sensor.Receiver != null) sensor.Receiver.Close();

            foreach (var (sensor, port) in changing)
            {
                var root = sensor.InstanceRoot;
                root.SetInputOverride(port, port > 0 ? BindHost : null);
                var receiver = sensor.Receiver;
                if (receiver == null) continue;
                receiver.LocalPort = root.ListenPort;
                receiver.LocalHost = root.ListenHost;
            }

            foreach (var (sensor, _) in changing)
            {
                var receiver = sensor.Receiver;
                if (receiver == null || !receiver.isActiveAndEnabled) continue;
                try
                {
                    receiver.Connect();
                    Debug.Log($"[SensorInputPorts] Play area {sensor.SensorIndex + 1} listens on {receiver.LocalHost}:{receiver.LocalPort}" +
                              (InputOf(receiver.LocalPort) >= 0 ? $" (input {InputOf(receiver.LocalPort) + 1})." : "."), sensor);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[SensorInputPorts] Play area {sensor.SensorIndex + 1} could not listen on port {receiver.LocalPort}: {e.Message}", sensor);
                }
            }
        }
    }
}
