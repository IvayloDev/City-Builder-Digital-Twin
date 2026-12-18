using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using CityTwin.Simulation;

namespace CityTwin.Input
{
    /// <summary>
    /// Debug log of camera input and game load, written next to Player.log as input_debug.log (new file each run).
    /// Once a second: frame rate, then one line per game (port, packets, tiles live / cropped / placed, updates,
    /// placements, removals, camera fit and crop, score recalculations). In between: one line per tile event
    /// (placed, removed, cropped out, back in) with its camera position, table position and whether it is on the art.
    /// F7 pauses / resumes writing.
    /// </summary>
    public sealed class InputDebugLog : MonoBehaviour
    {
        private const float Interval = 1f;
        private static StreamWriter _writer;
        private static bool _enabled = true;
        private static float _startTime;

        private readonly List<TileTrackingManager> _trackers = new List<TileTrackingManager>();
        private readonly List<SimulationEngine> _engines = new List<SimulationEngine>();
        private float _next, _rescan;
        private int _frames;
        private float _worst;
        private float _accum;

        public static string FilePath => Path.Combine(Application.persistentDataPath, "input_debug.log");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (CityTwin.Core.ProcessRole.IsVideoWindow) return;
            if (FindFirstObjectByType<InputDebugLog>() != null) return;
            var go = new GameObject("InputDebugLog");
            DontDestroyOnLoad(go);
            go.AddComponent<InputDebugLog>();
        }

        private void Awake()
        {
            try
            {
                _writer?.Dispose();
                _writer = new StreamWriter(FilePath, false, new UTF8Encoding(false)) { AutoFlush = false };
                _startTime = Time.unscaledTime;
                _writer.WriteLine($"# input_debug.log started {DateTime.Now:yyyy-MM-dd HH:mm:ss}. Times are seconds since start.");
                _writer.WriteLine("# STAT lines every second; TILE lines per event. raw = camera 0..1 (y down), table = table uv, art = on the play area art.");
                _writer.Flush();
                Debug.Log($"[InputDebugLog] Writing {FilePath} (F7 pauses).");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[InputDebugLog] Can't write {FilePath}: {e.Message}");
                _writer = null;
            }
        }

        private void OnDestroy()
        {
            if (_writer == null) return;
            try { _writer.Flush(); _writer.Dispose(); } catch (Exception) { }
            _writer = null;
        }

        /// <summary>One event line (no-op while paused or without a file).</summary>
        public static void Event(string text)
        {
            if (!_enabled || _writer == null) return;
            try { _writer.WriteLine($"{Time.unscaledTime - _startTime,8:0.00} {text}"); }
            catch (Exception) { }
        }

        private void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.f7Key.wasPressedThisFrame)
            {
                _enabled = !_enabled;
                Debug.Log($"[InputDebugLog] {(_enabled ? "resumed" : "paused")}.");
                if (_writer != null) { _writer.WriteLine($"# {(_enabled ? "resumed" : "paused")} at {Time.unscaledTime - _startTime:0.00}"); _writer.Flush(); }
            }

            float dt = Time.unscaledDeltaTime;
            _frames++;
            _accum += dt;
            _worst = Mathf.Max(_worst, dt);
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + Interval;

            if (Time.unscaledTime >= _rescan || _trackers.Exists(t => t == null))
            {
                _rescan = Time.unscaledTime + 5f;
                _trackers.Clear();
                _trackers.AddRange(FindObjectsByType<TileTrackingManager>(FindObjectsSortMode.None));
                _trackers.Sort((a, b) => a.SensorIndex.CompareTo(b.SensorIndex));
                _engines.Clear();
                _engines.AddRange(FindObjectsByType<SimulationEngine>(FindObjectsSortMode.None));
            }

            float fps = _accum > 0f ? _frames / _accum : 0f;
            string frame = $"STAT fps {fps:0} (slowest {_worst * 1000f:0} ms)";
            _frames = 0; _accum = 0f; _worst = 0f;
            if (!_enabled || _writer == null) { ResetCounters(); return; }

            Event(frame);
            foreach (var t in _trackers)
            {
                if (t == null) continue;
                var engine = t.GetComponentInChildren<SimulationEngine>(true) ?? t.GetComponentInParent<SimulationEngine>();
                int recalcs = engine != null ? engine.TakeRecalculationCount() : -1;
                int buildings = engine != null ? engine.PlacedTileCount : -1;
                var game = t.GetComponent<CityTwin.Core.GameInstanceCoordinator>();
                var tutorial = t.GetComponentInChildren<CityTwin.UI.TutorialSequenceController>(true);
                string state = tutorial == null ? "?" : tutorial.IsRunning ? "tutorial" : tutorial.TileEditsBlocked ? "locked" : "playing";
                Event($"STAT game {t.SensorIndex + 1} {t.TakeDebugStats()} | game {state} buildings {buildings} budget {(game != null ? game.Budget.ToString() : "?")} recalcs {recalcs}");
            }
            try { _writer.Flush(); } catch (Exception) { }
        }

        private void ResetCounters()
        {
            foreach (var t in _trackers) if (t != null) t.TakeDebugStats();
            foreach (var e in _engines) if (e != null) e.TakeRecalculationCount();
        }
    }
}
