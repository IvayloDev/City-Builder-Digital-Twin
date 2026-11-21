using UnityEngine;
using CityTwin.Core;

namespace CityTwin.Calibration
{
    /// <summary>
    /// Staff buttons in the empty middle of the ring of games: CONFIG (game config menu), PROJECTOR, SENSORS and QUIT.
    /// Drawn with IMGUI on the main window only, so they never reach the projectors, NDI or Spout (those carry the
    /// table render textures). Shown on multi-game tables, while no calibration menu is open.
    /// </summary>
    public sealed class CentreControls : MonoBehaviour
    {
        private const float ButtonWidth = 104f;
        private const float ButtonHeight = 30f;
        private const float Gap = 6f;

        private ProjectionCalibrationController _calibration;
        private ProjectionOutputRig _rig;
        private float _nextLookup;
        private float _quitArmedUntil = -1f;
        private GUIStyle _button, _danger, _status;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (FindFirstObjectByType<CentreControls>() != null) return;
            var go = new GameObject("CentreControls");
            DontDestroyOnLoad(go);
            go.AddComponent<CentreControls>();
        }

        private bool MultiGame
        {
            get
            {
                var setup = _rig != null ? _rig.ActiveSetup : null;
                if (setup == null) return false;
                int running = 0;
                for (int i = 0; i < 4; i++)
                    if (setup.RunsPlayArea(i)) running++;
                return running >= 2;
            }
        }

        private void OnGUI()
        {
            if (Time.unscaledTime >= _nextLookup || _rig == null)
            {
                _nextLookup = Time.unscaledTime + 2f;
                _rig = FindFirstObjectByType<ProjectionOutputRig>();
                _calibration = FindFirstObjectByType<ProjectionCalibrationController>();
            }
            if (_rig == null || !_rig.isActiveAndEnabled || !MultiGame || ProjectionCalibrationController.AnyOpen) return;
            EnsureStyles();

            float scale = Mathf.Clamp(Screen.height / 1080f, 0.6f, 2f);
            var previous = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            GUI.depth = -900;

            float w = Screen.width / scale, h = Screen.height / scale;
            var config = ConfigMenu();
            bool armed = Time.unscaledTime < _quitArmedUntil;
            // Two rows under the FPS meter, in the black middle of the ring.
            float rowWidth = ButtonWidth * 2f + Gap;
            float x = (w - rowWidth) * 0.5f, y = h * 0.5f + 10f;
            if (GUI.Button(new Rect(x, y, ButtonWidth, ButtonHeight), config != null && config.PickerOpen ? "CLOSE CONFIG" : "CONFIG", _button) && config != null)
                config.TogglePicker();
            if (GUI.Button(new Rect(x + ButtonWidth + Gap, y, ButtonWidth, ButtonHeight), "PROJECTOR", _button))
                OpenCalibration(false);
            y += ButtonHeight + Gap;
            if (GUI.Button(new Rect(x, y, ButtonWidth, ButtonHeight), "SENSORS", _button))
                OpenCalibration(true);
            if (GUI.Button(new Rect(x + ButtonWidth + Gap, y, ButtonWidth, ButtonHeight), armed ? "SURE? QUIT" : "QUIT", _danger))
            {
                if (armed) GameQuit.QuitNow("centre button");
                else _quitArmedUntil = Time.unscaledTime + 3f;
            }

            // One line per sensor: a dot (green tracking, amber needs attention, red off) and the tiles it sees.
            // Click it to open the sensor page, where trackers can be restarted and Pis rebooted.
            y += ButtonHeight + Gap;
            var pis = PiControl.Instance;
            pis.Tick();
            pis.StampResults();
            float cell = rowWidth / pis.Pis.Length;
            for (int i = 0; i < pis.Pis.Length; i++)
            {
                var pi = pis.Pis[i];
                CalibrationMenu.PiStatus(pi, out _, out Color color);
                var r = new Rect(x + cell * i, y, cell - 2f, 20f);
                var dot = new Rect(r.x + 4f, r.y + 6f, 8f, 8f);
                var old = GUI.color;
                GUI.color = color;
                GUI.DrawTexture(dot, Texture2D.whiteTexture);
                GUI.color = old;
                string tiles = pi.Tiles < 0 ? "-" : pi.Tiles.ToString();
                if (GUI.Button(new Rect(r.x + 14f, r.y, r.width - 14f, r.height), $"S{i + 1}  {tiles}", _status))
                    OpenCalibration(true);
            }
            GUI.matrix = previous;
        }

        private void OpenCalibration(bool sensors)
        {
            if (_calibration == null) return;
            _calibration.Open();
            if (!ProjectionCalibrationController.AnyOpen) return;
            if (sensors) _calibration.ShowCameraTab();
            else _calibration.ShowProjectorTab();
        }

        // The config menu of the first running game (each game has one; they edit the same game_config.json).
        private static MouseBuildingTester ConfigMenu()
        {
            MouseBuildingTester best = null;
            foreach (var m in FindObjectsByType<MouseBuildingTester>(FindObjectsSortMode.None))
            {
                if (!m.isActiveAndEnabled) continue;
                if (m.PickerOpen) return m;
                if (best == null || (m.InstanceId >= 0 && m.InstanceId < best.InstanceId)) best = m;
            }
            return best;
        }

        private void EnsureStyles()
        {
            if (_button != null) return;
            _button = Make(new Color(0.157f, 0.184f, 0.247f), new Color(0.216f, 0.251f, 0.329f));
            _danger = Make(new Color(0.62f, 0.18f, 0.2f), new Color(0.78f, 0.24f, 0.26f));
            _status = new GUIStyle { alignment = TextAnchor.MiddleLeft, fontSize = 12, fontStyle = FontStyle.Bold };
            _status.normal.textColor = Color.white;
            _status.hover.textColor = new Color(0.016f, 0.757f, 0.996f);
        }

        private static GUIStyle Make(Color normal, Color hover)
        {
            return new GUIStyle
            {
                normal = { background = Solid(normal), textColor = Color.white },
                hover = { background = Solid(hover), textColor = Color.white },
                active = { background = Solid(hover), textColor = Color.white },
                alignment = TextAnchor.MiddleCenter,
                fontSize = 12,
                fontStyle = FontStyle.Bold,
            };
        }

        private static Texture2D Solid(Color c)
        {
            var t = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            t.SetPixel(0, 0, c);
            t.Apply(false, true);
            return t;
        }
    }
}
