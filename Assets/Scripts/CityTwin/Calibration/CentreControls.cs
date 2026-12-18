using System;
using UnityEngine;
using CityTwin.Core;
using static CityTwin.Calibration.StaffText;

namespace CityTwin.Calibration
{
    /// <summary>
    /// Staff buttons in the empty middle of the ring of games: GAME CONFIG (game balance menu), PROJECTOR, SENSORS, SETUP,
    /// HELP and QUIT.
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
        private GUIStyle _button, _danger, _status, _fps, _fpsShadow;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (CityTwin.Core.ProcessRole.IsVideoWindow) return;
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
            // Every setup. Several games: in the black middle of the ring. One game: a column in the black left of the
            // game field, with the look and size of its RESTART button.
            if (ProjectionCalibrationController.AnyOpen) return;
            bool ring = _rig != null && _rig.isActiveAndEnabled && MultiGame;
            EnsureStyles();

            var previous = GUI.matrix;
            GUI.depth = -900;
            var config = ConfigMenu();
            bool armed = Time.unscaledTime < _quitArmedUntil;
            string configLabel = config != null && config.PickerOpen ? T("CLOSE CONFIG") : T("GAME CONFIG");
            string quitLabel = T(armed ? "SURE? QUIT" : "QUIT");

            float x, y, rowWidth;
            if (!ring && TryBesideGame(out Rect slot))
            {
                // Pixel space, sized like the RESTART button.
                GUI.matrix = Matrix4x4.identity;
                int font = Mathf.Clamp(Mathf.RoundToInt(slot.height * 0.34f), 10, 40);
                _button.fontSize = _danger.fontSize = font;
                float gap = slot.height * 0.18f;
                rowWidth = slot.width;
                x = slot.x;
                y = slot.y - FpsBlock(font) - gap;
                DrawFps(x, y, rowWidth, font);
                y += FpsBlock(font) + gap;
                if (CalibrationMenu.FitButton(new Rect(x, y, slot.width, slot.height), configLabel, _button) && config != null) config.TogglePicker();
                y += slot.height + gap;
                foreach (var (name, open) in Pages)
                {
                    if (CalibrationMenu.FitButton(new Rect(x, y, slot.width, slot.height), T(name), _button)) OpenMenu(open);
                    y += slot.height + gap;
                }
                if (CalibrationMenu.FitButton(new Rect(x, y, slot.width, slot.height), quitLabel, _danger)) Quit(armed);
                y += slot.height + gap;
            }
            else
            {
                float scale = Mathf.Clamp(Screen.height / 1080f, 0.6f, 2f);
                GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
                _button.fontSize = _danger.fontSize = 12;
                float w = Screen.width / scale, h = Screen.height / scale;
                rowWidth = ButtonWidth * 2f + Gap;
                x = ring ? (w - rowWidth) * 0.5f : 16f;
                y = ring ? h * 0.5f - 48f : 16f;
                DrawFps(x, y, rowWidth, 13);
                y += 40f;
                if (CalibrationMenu.FitButton(new Rect(x, y, ButtonWidth, ButtonHeight), configLabel, _button) && config != null) config.TogglePicker();
                int at = 1; // two columns, CONFIG took the first cell and QUIT gets the last
                foreach (var (name, open) in Pages)
                {
                    if (CalibrationMenu.FitButton(Cell(x, y, at++), T(name), _button)) OpenMenu(open);
                }
                if (CalibrationMenu.FitButton(Cell(x, y, at), quitLabel, _danger)) Quit(armed);
                y += (ButtonHeight + Gap) * 3f;
            }

            // One line per sensor: a dot (green tracking, amber needs attention, red off) and the tiles it sees.
            // Click it to open the sensor page, where trackers can be restarted and Pis rebooted.
            var pis = PiControl.Instance;
            pis.Tick();
            pis.StampResults();
            int perRow = ring ? pis.Pis.Length : 2; // the column beside one game is too narrow for all four
            float cell = rowWidth / perRow;
            for (int i = 0; i < pis.Pis.Length; i++)
            {
                var pi = pis.Pis[i];
                CalibrationMenu.PiStatus(pi, out _, out Color color);
                var r = new Rect(x + cell * (i % perRow), y + 22f * (i / perRow), cell - 2f, 20f);
                var dot = new Rect(r.x + 4f, r.y + 6f, 8f, 8f);
                var old = GUI.color;
                GUI.color = color;
                GUI.DrawTexture(dot, Texture2D.whiteTexture);
                GUI.color = old;
                string tiles = pi.Tiles < 0 ? "-" : pi.Tiles.ToString();
                if (GUI.Button(new Rect(r.x + 14f, r.y, r.width - 14f, r.height), $"S{i + 1}  {tiles}", _status))
                    OpenMenu(c => c.ShowCameraTab());
            }
            GUI.matrix = previous;
        }

        private void Quit(bool armed)
        {
            if (armed) GameQuit.QuitNow("centre button");
            else _quitArmedUntil = Time.unscaledTime + 3f;
        }

        private static float FpsBlock(int font) => font * 2.6f;

        private void DrawFps(float x, float y, float width, int font)
        {
            if (!CityTwin.UI.FpsMeter.Visible || string.IsNullOrEmpty(CityTwin.UI.FpsMeter.Text)) return;
            _fps.fontSize = _fpsShadow.fontSize = font;
            var r = new Rect(x, y, width, FpsBlock(font));
            GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), CityTwin.UI.FpsMeter.Text, _fpsShadow);
            GUI.Label(r, CityTwin.UI.FpsMeter.Text, _fps);
        }

        // ---------- placement beside the single game ----------

        private const float MapSideMargin = 190f / 2818f; // transparent border left of the fan in the map art

        private RectTransform _restart;
        private RectTransform _gameArt;
        private float _nextRestartLookup;
        private Texture2D _restartTexture;
        private RectOffset _restartBorder;

        /// <summary>
        /// Where the staff column goes with one game: the RESTART button's size and height, on the other side of the
        /// game, wholly outside the visible map (the map widens downwards, so mirroring RESTART put the lower buttons on it).
        /// Window pixels, y down. False when there is no visible RESTART button to follow.
        /// </summary>
        private bool TryBesideGame(out Rect slot)
        {
            slot = default;
            if (_restart == null || !_restart.gameObject.activeInHierarchy || Time.unscaledTime >= _nextRestartLookup)
            {
                _nextRestartLookup = Time.unscaledTime + 2f;
                _restart = null;
                _gameArt = null;
                foreach (var rt in FindObjectsByType<RectTransform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                {
                    if (rt.name != "Restart Button") continue;
                    _restart = rt;
                    var game = rt.GetComponentInParent<GameInstanceRoot>();
                    if (game != null)
                        foreach (var img in game.GetComponentsInChildren<UnityEngine.UI.Image>(false))
                            if (img.name == "Main BG") { _gameArt = img.rectTransform; break; }
                    break;
                }
            }
            if (_restart == null || !TryWindowRect(_restart, out Rect button)) return false;
            float right = Screen.width - button.xMin;
            if (_gameArt != null && TryWindowRect(_gameArt, out Rect art)) right = art.xMin + art.width * MapSideMargin - button.height * 0.4f;
            float width = Mathf.Min(button.width, right - 4f); // narrower rather than off the window
            slot = new Rect(right - width, button.yMin, width, button.height);
            return slot.width > 8f && slot.height > 8f && slot.xMin > -slot.width && slot.xMax < Screen.width + slot.width;
        }

        // A UI rect on the main window: through the projection rig when it is on (the game renders into the table image),
        // else through the canvas camera. Window pixels, y down (IMGUI).
        private bool TryWindowRect(RectTransform rt, out Rect rect)
        {
            rect = default;
            var corners = new Vector3[4];
            rt.GetWorldCorners(corners);
            Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = new Vector2(float.MinValue, float.MinValue);
            var canvas = rt.GetComponentInParent<Canvas>();
            Camera cam = canvas != null && canvas.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.rootCanvas.worldCamera : null;
            bool viaRig = _rig != null && _rig.isActiveAndEnabled;
            for (int i = 0; i < 4; i++)
            {
                Vector2 p;
                if (viaRig)
                {
                    if (!_rig.TryWorldToTableUv(corners[i], out Vector2 uv)) return false;
                    p = _rig.TableUvToWindow(uv);
                }
                else p = RectTransformUtility.WorldToScreenPoint(cam, corners[i]);
                if (!float.IsFinite(p.x) || !float.IsFinite(p.y) || Mathf.Abs(p.x) > 100000f) return false;
                min = Vector2.Min(min, p);
                max = Vector2.Max(max, p);
            }
            rect = Rect.MinMaxRect(min.x, Screen.height - max.y, max.x, Screen.height - min.y);
            return true;
        }

        private static readonly (string name, Action<ProjectionCalibrationController> open)[] Pages =
        {
            ("PROJECTOR", c => c.ShowProjectorTab()),
            ("SENSORS", c => c.ShowCameraTab()),
            ("SETUP", c => c.ShowSetupTab()),
            ("HELP", c => c.ShowHelpTab()),
        };

        private static Rect Cell(float x, float y, int index) =>
            new Rect(x + index % 2 * (ButtonWidth + Gap), y + index / 2 * (ButtonHeight + Gap), ButtonWidth, ButtonHeight);

        private void OpenMenu(Action<ProjectionCalibrationController> open)
        {
            if (_calibration == null) return;
            _calibration.Open();
            if (ProjectionCalibrationController.AnyOpen) open(_calibration);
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
            // Take the RESTART button's own graphic as soon as it can be found, so the staff buttons look like it.
            if (_restartTexture == null && _restart != null)
            {
                var image = _restart.GetComponent<UnityEngine.UI.Image>();
                if (image != null && image.sprite != null)
                {
                    _restartTexture = image.sprite.texture;
                    Vector4 b = image.sprite.border;
                    _restartBorder = new RectOffset((int)b.x, (int)b.z, (int)b.w, (int)b.y);
                    _button = null; // rebuild with it
                }
            }
            if (_button != null) return;
            if (_restartTexture != null)
            {
                _button = Outlined(Color.white, new Color(0.016f, 0.757f, 0.996f));
                _danger = Outlined(new Color(1f, 0.45f, 0.5f), new Color(1f, 0.25f, 0.35f));
            }
            else
            {
                _button = Make(new Color(0.157f, 0.184f, 0.247f), new Color(0.216f, 0.251f, 0.329f));
                _danger = Make(new Color(0.62f, 0.18f, 0.2f), new Color(0.78f, 0.24f, 0.26f));
            }
            _status = new GUIStyle { alignment = TextAnchor.MiddleLeft, fontSize = 12, fontStyle = FontStyle.Bold };
            _fps = new GUIStyle { alignment = TextAnchor.MiddleCenter, fontSize = 13, fontStyle = FontStyle.Bold, wordWrap = false };
            _fps.normal.textColor = Color.green;
            _fpsShadow = new GUIStyle(_fps);
            _fpsShadow.normal.textColor = Color.black;
            _status.normal.textColor = Color.white;
            _status.hover.textColor = new Color(0.016f, 0.757f, 0.996f);
        }

        private GUIStyle Outlined(Color text, Color hoverText)
        {
            return new GUIStyle
            {
                normal = { background = _restartTexture, textColor = text },
                hover = { background = _restartTexture, textColor = hoverText },
                active = { background = _restartTexture, textColor = hoverText },
                border = _restartBorder,
                alignment = TextAnchor.MiddleCenter,
                fontSize = 12,
                fontStyle = FontStyle.Bold,
            };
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
