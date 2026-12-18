using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using CityTwin.Core;
using static CityTwin.Calibration.StaffText;

namespace CityTwin.Calibration
{
    /// <summary>
    /// The F9 panel: tabs, buttons and sliders, drawn on the main window. Every control calls the same action as its
    /// keyboard shortcut, so staff can work from either. Both tabs follow the play area chosen at the top. It starts centred and sized to its content, and slides aside only
    /// while it would cover the target or point being worked on. Staff can drag it by the title bar and resize it from any edge;
    /// after that it stays where they put it, across runs, until they press Fit.
    /// </summary>
    internal sealed class CalibrationMenu
    {
        private const float PanelWidth = 500f;
        private const float MinPanelWidth = 420f;
        private const float MaxPanelWidth = 900f;
        private const float TitleBarHeight = 52f;
        private const float EdgeGrab = 7f;
        private const float CornerGrab = 16f;
        private const string PrefsPrefix = "CityTwin.CalibrationMenu.v2."; // v2: bigger redesign, old placement dropped
        private const float Margin = 14f;
        private const float RowHeight = 46f;
        private const float TabHeight = 50f;
        private const float PanelPaddingX = 20f;
        private const float PanelPaddingY = 16f;
        private const float ScrollbarGutter = 18f;
        private const float RoundingSlack = 2f;
        private const float MinScrollHeight = 80f;
        private const float MinScale = 0.75f;
        private const float MaxScale = 3f;
        private const float ReferenceHeight = 1080f;
        private const float CmPerUv = SensorInputFilter.TableWidthCm;

        private static readonly Color Accent = new Color(0.016f, 0.757f, 0.996f);
        private static readonly Color Panel = new Color(0.055f, 0.067f, 0.106f, 0.97f);
        private static readonly Color Card = new Color(0.098f, 0.118f, 0.169f);
        private static readonly Color Control = new Color(0.157f, 0.184f, 0.247f);
        private static readonly Color ControlHover = new Color(0.216f, 0.251f, 0.329f);
        private static readonly Color Danger = new Color(0.62f, 0.18f, 0.2f);
        private static readonly Color Muted = new Color(0.66f, 0.71f, 0.79f);
        private static readonly Color Warning = new Color(1f, 0.76f, 0.25f);
        private static readonly Color Good = new Color(0.36f, 0.92f, 0.5f);
        private static readonly Color Bad = new Color(1f, 0.42f, 0.42f);

        private readonly ProjectionCalibrationController _controller;
        private readonly ProjectionOutputRig _rig;
        private readonly SensorCalibrationTab _sensors;
        private readonly List<Texture2D> _textures = new List<Texture2D>();
        private GUIStyle _panel, _card, _title, _section, _label, _labelLine, _areaLabel, _areaMuted, _muted, _mutedLine, _tab, _tabActive, _field, _button, _buttonActive, _primary, _danger, _sliderTrack, _sliderThumb;
        private Texture2D _white;
        private Vector2 _scroll;
        private int _dock; // 0 centred, -1 left, +1 right
        private float _topHeight = 70f;
        private float _contentHeight = 360f;
        private float _bottomHeight = 70f;
        private float _sizeFactor = 1f;
        private bool _reserveScrollbar;
        private int _reserveKey;
        private bool _placed;
        private Vector2 _placedPixels; // top-left in window pixels, so A- and A+ don't move the panel
        private float _width = PanelWidth;
        private float _userHeight; // 0 = follow the content
        private float _quitArmedUntil = -1f;
        private bool _turned; // half turn on four tables; off by default, staff flip it with the 180° button
        private int _blueFrame = -1;
        private int _followArea = int.MinValue;
        private bool _spawnOk;
        private Rect _spawnGui; // the projector image that play area is shown on, GUI pixels, y down
        private bool _pointerActive, _pointerMoved;
        private int _resizeX, _resizeY; // both 0 = moving
        private Vector2 _pressScreen;
        private Rect _pressRect;
                private Action _pending;

        public CalibrationMenu(ProjectionCalibrationController controller, ProjectionOutputRig rig, SensorCalibrationTab sensors)
        {
            _controller = controller;
            _rig = rig;
            _sensors = sensors;
            LoadPlacement();
        }

        /// <summary>
        /// Button actions wait for the next frame. IMGUI lays a window out once per event, so an action that adds or
        /// removes controls part-way through an event makes it throw.
        /// </summary>
        private void Later(Action action) => _pending = action;

        public void RunPending()
        {
            var action = _pending;
            _pending = null;
            action?.Invoke();
        }

        // Four tables: the fan is a thin arch, so the single-screen minimum (0.75) would still spill out of the blue.
        private float Scale
        {
            get
            {
                float screen = Mathf.Clamp(Screen.height / ReferenceHeight * _sizeFactor, MinScale, MaxScale);
                // Setup and help have nothing to line up on the table, so they may cover it: as big as the window allows.
                if (_controller.StaffPageOpen) return Mathf.Clamp(Screen.height * 0.96f / Mathf.Max(1f, WantedHeight), 0.5f, screen);
                if (!FourTables || !TrySpawnScreen(out Rect spawn)) return screen;
                float longest = Mathf.Max(_width, WantedHeight);
                float fit = Mathf.Min(spawn.width, spawn.height) * 0.78f / Mathf.Max(1f, longest) * _sizeFactor;
                return Mathf.Clamp(fit, 0.35f, screen);
            }
        }

        /// <summary>Two projectors, four play areas. The menu then turns over and shrinks into the blue fan.</summary>
        private bool FourTables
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

        private Rect PanelRect(float scale, int dock)
        {
            float screenW = Screen.width / scale, screenH = Screen.height / scale;
            float maxHeight = screenH - Margin * 2f;
            float width = Mathf.Min(_width, screenW - Margin * 2f);
            float height = Mathf.Min(_userHeight > 0f && !_controller.StaffPageOpen ? Mathf.Max(_userHeight, MinPanelHeight) : WantedHeight + RoundingSlack, maxHeight);
            // The panel is only on the PC screen, so it stays where it is (or where staff dragged it) and does not
            // jump to the selected play area.
            if (_placed)
            {
                return new Rect(
                    Mathf.Clamp(_placedPixels.x / scale, 0f, screenW - width),
                    Mathf.Clamp(_placedPixels.y / scale, 0f, screenH - height),
                    width, height);
            }
            float left = dock < 0 ? Margin : dock > 0 ? screenW - width - Margin : (screenW - width) * 0.5f;
            return new Rect(left, (screenH - height) * 0.5f, width, height);
        }

        /// <summary>Projector image the selected play area is shown on, in GUI pixels (y down).</summary>
        private bool TrySpawnScreen(out Rect screen)
        {
            if (_blueFrame != Time.frameCount) CacheBlueZone();
            screen = _spawnGui;
            return _spawnOk;
        }

        /// <summary>Next time the panel is drawn, sit it in the middle of the screen that play area is on.</summary>
        public void RecenterOnSpawnScreen()
        {
            _placed = false;
            _followArea = _sensors != null ? _sensors.SelectedIndex : int.MinValue;
        }

        private void CacheBlueZone()
        {
            _blueFrame = Time.frameCount;
            _spawnOk = false;
            _spawnGui = default;
            var area = _sensors != null ? _sensors.SelectedArea : null;
            if (area == null || area.Sensor == null || _rig == null || _rig.Outputs == null) return;
            var root = area.Sensor.GetComponentInParent<GameInstanceRoot>(true);
            if (root == null) return;
            Image art = null;
            var images = root.GetComponentsInChildren<Image>(true);
            for (int i = 0; i < images.Length; i++)
            {
                if (images[i].name != "Main BG" || Under(images[i].transform, "End Screen")) continue;
                art = images[i];
                break;
            }
            if (art == null) return;

            // One fan can cross the projector seam. The screen it spawns on is the projector that shows most of it.
            var rt = art.rectTransform;
            Rect rect = rt.rect;
            const int cols = 7;
            const int rows = 3;
            int count = 0;
            int projectors = _rig.Outputs.Count;
            var votes = new int[Mathf.Max(1, projectors)];
            for (int y = 0; y < rows; y++)
            {
                float ty = Mathf.Lerp(0.16f, 0.34f, rows == 1 ? 0.5f : y / (float)(rows - 1));
                for (int x = 0; x < cols; x++)
                {
                    float tx = Mathf.Lerp(0.18f, 0.82f, cols == 1 ? 0.5f : x / (float)(cols - 1));
                    var world = rt.TransformPoint(new Vector3(
                        Mathf.Lerp(rect.xMin, rect.xMax, tx),
                        Mathf.Lerp(rect.yMin, rect.yMax, ty),
                        0f));
                    if (!TryWindowPoint(world, out Vector2 window)) continue;
                    int projector = ProjectorOf(window);
                    if (projector < 0) continue;
                    votes[projector]++;
                    count++;
                }
            }
            if (count < 3) return;

            int best = 0;
            for (int i = 1; i < votes.Length; i++)
                if (votes[i] > votes[best]) best = i;
            var spawnCam = best < _rig.Outputs.Count && _rig.Outputs[best] != null ? _rig.Outputs[best].OutputCamera : null;
            if (spawnCam == null) return;
            Rect r = spawnCam.pixelRect;
            if (r.width < 30f || r.height < 30f) return;
            _spawnGui = new Rect(r.x, Screen.height - (r.y + r.height), r.width, r.height);
            _spawnOk = true;
        }

        private bool TryWindowPoint(Vector3 world, out Vector2 window)
        {
            window = default;
            if (!_rig.TryWorldToTableUv(world, out Vector2 uv)) return false;
            window = _rig.TableUvToWindow(uv);
            return window.x > -10000f;
        }

        private int ProjectorOf(Vector2 window)
        {
            var outputs = _rig.Outputs;
            for (int i = 0; i < outputs.Count; i++)
            {
                var camera = outputs[i] != null ? outputs[i].OutputCamera : null;
                if (camera == null || camera.targetDisplay != 0) continue;
                if (camera.pixelRect.Contains(window)) return i;
            }
            return -1;
        }

        private static bool Under(Transform t, string ancestor)
        {
            while (t != null)
            {
                if (t.name == ancestor) return true;
                t = t.parent;
            }
            return false;
        }

        // 180° about the panel centre: same footprint, readable from the far side of a four-table wedge.
        private bool Turned => FourTables && _turned;

        private void PushMatrix(float scale, Rect panel)
        {
            if (!Turned)
            {
                GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
                return;
            }
            var pivot = new Vector3(panel.center.x * scale, panel.center.y * scale, 0f);
            GUI.matrix = Matrix4x4.Translate(pivot)
                * Matrix4x4.Rotate(Quaternion.Euler(0f, 0f, 180f))
                * Matrix4x4.Scale(new Vector3(scale, scale, 1f))
                * Matrix4x4.Translate(new Vector3(-panel.center.x, -panel.center.y, 0f));
        }

        // Header, tabs and footer always stay reachable; only the middle scrolls.
        private float MinPanelHeight => _topHeight + _bottomHeight + MinScrollHeight + PanelPaddingY;

        private float WantedHeight => _topHeight + _contentHeight + _bottomHeight + PanelPaddingY;

        // The content's width must not follow the scrollbar's visibility: wrapped text would change height, which resizes
        // the panel, which toggles the scrollbar again, and the panel flickers every frame. Once a page overflows it keeps
        // the narrow width until the page or the window changes.
        private float ContentWidth(Rect panel)
        {
            if (Event.current.type == EventType.Layout)
            {
                int page = _controller.HelpTabOpen ? 3 : _controller.SetupTabOpen ? 2 : _controller.CameraTabOpen ? 1 : 0;
                int key = (page, Screen.height, _sizeFactor, panel.width, _userHeight).GetHashCode();
                // Not while a resize is under way: the key changes every frame and the width would flicker with it.
                if (key != _reserveKey && !_pointerActive)
                {
                    _reserveKey = key;
                    _reserveScrollbar = false;
                }
                else if (WantedHeight > panel.height)
                {
                    _reserveScrollbar = true;
                }
            }
            return panel.width - PanelPaddingX - (_reserveScrollbar ? ScrollbarGutter : 0f);
        }

        /// <summary>True when a mouse position (Input System window pixels) is over the panel, so it doesn't also grab projector handles.</summary>
        public bool ContainsWindowPoint(Vector2 window)
        {
            float scale = Scale;
            return PanelRect(scale, _dock).Contains(new Vector2(window.x, Screen.height - window.y) / scale);
        }

        public void Draw()
        {
            EnsureStyles();
            float scale = Scale;
            var previousMatrix = GUI.matrix;

            // The menu is drawn on the projected image: during a camera capture keep it to one small bar.
            if (!_controller.StaffPageOpen && _controller.CameraTabOpen && _sensors.IsCapturing)
            {
                DrawCompactCapture(scale);
                GUI.matrix = previousMatrix;
                return;
            }

            if (!FourTables) AvoidFocus(scale);
            Rect panel = PanelRect(scale, _dock);
            PushMatrix(scale, panel);
            int pointerControl = GUIUtility.GetControlID(FocusType.Passive);
            HandlePointer(panel, scale, pointerControl);
            GUILayout.BeginArea(panel, _panel);

            GUILayout.BeginVertical();
            DrawHeader();
            DrawTabs();
            if (_controller.TextOnStaffScreenOnly && !_controller.StaffPageOpen) DrawGuide();
            GUILayout.EndVertical();
            if (Event.current.type == EventType.Repaint) _topHeight = GUILayoutUtility.GetLastRect().height;

            float viewHeight = Mathf.Max(MinScrollHeight, panel.height - PanelPaddingY - _topHeight - _bottomHeight);
            _scroll = GUILayout.BeginScrollView(_scroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUILayout.Height(viewHeight));
            GUILayout.BeginVertical(GUILayout.Width(ContentWidth(panel)));
            if (_controller.HelpTabOpen) DrawHelpTab();
            else if (_controller.SetupTabOpen) DrawSetupTab();
            else if (_controller.CameraTabOpen) DrawCameraTab();
            else DrawProjectorTab();
            GUILayout.EndVertical();
            if (Event.current.type == EventType.Repaint) _contentHeight = GUILayoutUtility.GetLastRect().height;
            GUILayout.EndScrollView();

            GUILayout.BeginVertical();
            DrawFooter();
            GUILayout.EndVertical();
            if (Event.current.type == EventType.Repaint) _bottomHeight = GUILayoutUtility.GetLastRect().height;

            GUILayout.EndArea();

            // After the controls: a press the header's buttons took never reaches this.
            Event e = Event.current;
            if (!_pointerActive && e.type == EventType.MouseDown && e.button == 0
                && new Rect(panel.x, panel.y, panel.width, TitleBarHeight).Contains(e.mousePosition))
                BeginPointer(0, 0, panel, pointerControl);
            DrawGrips(panel);

            GUI.matrix = previousMatrix;
        }

        private const float CompactWidth = 700f;
        private const float CompactButtonHeight = 56f;
        // Kept well inside the window: a projector can crop the outer edge of its image.
        private const float CompactInset = 0.07f;

        private const float CompactGuideHeight = 40f;

        /// <summary>What the other modes write into the projected picture: what to do now, and the last message.</summary>
        private void DrawGuide()
        {
            if (_controller.CameraTabOpen) GUILayout.Label(_sensors.BannerText().ToUpperInvariant(), _muted);
            if (_controller.Status != null) Warn(_controller.Status);
        }

        // One row of big buttons, centred at the bottom (the black band under a letterboxed frame); the on-table text says what to do.
        private void DrawCompactCapture(float scale)
        {
            var session = _sensors.Session;
            float screenW = Screen.width / scale, screenH = Screen.height / scale;
            float width = Mathf.Min(CompactWidth, screenW - Margin * 2f);
            float height = CompactButtonHeight + 20f + (_controller.TextOnStaffScreenOnly ? CompactGuideHeight : 0f);
            Rect area;
            if (FourTables && TrySpawnScreen(out Rect spawn))
                area = new Rect(spawn.center.x / scale - width * 0.5f, spawn.center.y / scale - height * 0.5f, width, height);
            else
                area = new Rect((screenW - width) * 0.5f, screenH * (1f - CompactInset) - height, width, height);
            var previous = GUI.matrix;
            PushMatrix(scale, area);
            GUILayout.BeginArea(area, _panel);
            if (_controller.TextOnStaffScreenOnly)
                GUILayout.Label((_controller.Status ?? _sensors.BannerText()).ToUpperInvariant(), _label, GUILayout.Height(CompactGuideHeight));
            GUILayout.BeginHorizontal();
            var tall = GUILayout.Height(CompactButtonHeight);
            if (session.IsClearingTable)
            {
                GUILayout.Label(T("CLEAR THIS AREA"), _label, tall);
            }
            else
            {
                int shown = Mathf.Min(session.CurrentIndex + 1, session.Targets.Count);
                GUILayout.Label($"{shown}/{session.Targets.Count}", _label, GUILayout.Width(64f), tall);
                if (FitButton(T("BACK"), _button, tall)) Later(() => _sensors.BackTarget());
                if (FitButton(T("NEXT"), session.AwaitingNext ? _primary : _button, tall)) Later(() => _sensors.NextTarget());
                if (FitButton(T("SKIP"), _button, tall)) Later(() => _sensors.SkipTarget());
            }
            if (FitButton(T("RESTART"), _button, tall)) Later(() => _sensors.RequestRecapture());
            if (FitButton(T("MENU"), _button, tall)) Later(() => _sensors.ShowVerify());
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
            GUI.matrix = previous;
        }

        /// <summary>A small way back when the panel is hidden to see the whole table.</summary>
        public void DrawHidden()
        {
            EnsureStyles();
            float scale = Scale;
            var previousMatrix = GUI.matrix;
            var button = new Rect(Margin, Margin, 200f, RowHeight);
            if (FourTables && TrySpawnScreen(out Rect spawn))
                button = new Rect(spawn.center.x / scale - 100f, spawn.center.y / scale - RowHeight * 0.5f, 200f, RowHeight);
            PushMatrix(scale, button);
            if (GUI.Button(button, T("MENU") + "  (H)", _button)) _controller.TextVisible = true;
            GUI.matrix = previousMatrix;
        }

        private void AvoidFocus(float scale)
        {
            _dock = 0;
            if (_placed) return; // staff chose this spot, so it doesn't jump away under the mouse
            if (!_controller.TryGetFocusWindow(out Vector2 window)) return;
            Vector2 point = new Vector2(window.x, Screen.height - window.y) / scale;
            if (PanelRect(scale, 0).Contains(point))
                _dock = point.x > Screen.width / scale * 0.5f ? -1 : 1;
        }

        // ---------- move and resize ----------

        private void HandlePointer(Rect panel, float scale, int control)
        {
            Event e = Event.current;
            if (_pointerActive)
            {
                // MouseMove only fires with no button held, so it also recovers a release that was missed outside the window.
                if (e.rawType == EventType.MouseUp || e.type == EventType.MouseMove)
                {
                    EndPointer(scale, control);
                    if (e.type == EventType.MouseUp) e.Use();
                }
                else if (e.type == EventType.MouseDrag)
                {
                    ApplyPointer(scale);
                    e.Use();
                }
                return;
            }
            if (e.type != EventType.MouseDown || e.button != 0) return;
            EdgeAt(panel, e.mousePosition, out int x, out int y);
            if (x != 0 || y != 0) BeginPointer(x, y, panel, control);
        }

        private void BeginPointer(int resizeX, int resizeY, Rect panel, int control)
        {
            _pointerActive = true;
            _pointerMoved = false;
            _resizeX = resizeX;
            _resizeY = resizeY;
            _pressScreen = ScreenMouse();
            _pressRect = panel;
            GUIUtility.hotControl = control;
            Event.current.Use();
        }

        // Event.mousePosition is already run through the inverse of GUI.matrix. Reading it across events
        // mixes two different pivots once the panel moves, and the 180° turn makes that delta point backwards.
        private static Vector2 ScreenMouse()
        {
            Vector3 p = GUI.matrix.MultiplyPoint(Event.current.mousePosition);
            return new Vector2(p.x, p.y);
        }

        private void ApplyPointer(float scale)
        {
            Vector2 delta = (ScreenMouse() - _pressScreen) / Mathf.Max(0.01f, scale);
            // After the half turn the grabbed edge is the opposite side of the layout rect.
            if (Turned && (_resizeX != 0 || _resizeY != 0))
                delta = -delta;
            Rect r = _pressRect;
            float screenW = Screen.width / scale, screenH = Screen.height / scale;

            if (_resizeX == 0 && _resizeY == 0)
            {
                r.position += delta;
            }
            if (_resizeX > 0)
            {
                r.width = Limit(r.width + delta.x, MinPanelWidth, Mathf.Min(MaxPanelWidth, screenW - r.x));
            }
            else if (_resizeX < 0)
            {
                float right = r.xMax;
                r.width = Limit(r.width - delta.x, MinPanelWidth, Mathf.Min(MaxPanelWidth, right));
                r.x = right - r.width;
            }
            if (_resizeY > 0)
            {
                r.height = Limit(r.height + delta.y, MinPanelHeight, screenH - r.y);
            }
            else if (_resizeY < 0)
            {
                float bottom = r.yMax;
                r.height = Limit(r.height - delta.y, MinPanelHeight, bottom);
                r.y = bottom - r.height;
            }

            r.x = Mathf.Clamp(r.x, 0f, Mathf.Max(0f, screenW - r.width));
            r.y = Mathf.Clamp(r.y, 0f, Mathf.Max(0f, screenH - r.height));

            _placed = true;
            _pointerMoved = true;
            _placedPixels = r.position * scale;
            if (_resizeX != 0) _width = r.width;
            if (_resizeY != 0) _userHeight = r.height;
        }

        private static float Limit(float value, float min, float max) => Mathf.Clamp(value, min, Mathf.Max(min, max));

        private void EndPointer(float scale, int control)
        {
            _pointerActive = false;
            if (GUIUtility.hotControl == control) GUIUtility.hotControl = 0;
            if (!_pointerMoved) return;
            _placedPixels = PanelRect(scale, 0).position * scale;
            SavePlacement();
        }

        private static void EdgeAt(Rect panel, Vector2 mouse, out int x, out int y)
        {
            x = y = 0;
            if (!panel.Contains(mouse)) return;
            bool left = mouse.x < panel.xMin + EdgeGrab, right = mouse.x > panel.xMax - EdgeGrab;
            bool top = mouse.y < panel.yMin + EdgeGrab, bottom = mouse.y > panel.yMax - EdgeGrab;
            bool nearLeft = mouse.x < panel.xMin + CornerGrab, nearRight = mouse.x > panel.xMax - CornerGrab;
            bool nearTop = mouse.y < panel.yMin + CornerGrab, nearBottom = mouse.y > panel.yMax - CornerGrab;

            if (nearRight && nearBottom) { x = 1; y = 1; return; } // the visible grip
            if (left || right || top || bottom)
            {
                x = left || (nearLeft && (top || bottom)) ? -1 : right || (nearRight && (top || bottom)) ? 1 : 0;
                y = top || (nearTop && (left || right)) ? -1 : bottom || (nearBottom && (left || right)) ? 1 : 0;
            }
        }

        private void DrawGrips(Rect panel)
        {
            if (Event.current.type != EventType.Repaint) return;

            // Title bar: a block of dots that reads as "hold here".
            for (int column = 0; column < 2; column++)
                for (int row = 0; row < 3; row++)
                    DrawRect(new Rect(panel.x + 12f + column * 5f, panel.y + TitleBarHeight * 0.5f - 6f + row * 5f, 3f, 3f), Muted);

            // Resize corner: a triangle of dots.
            for (int row = 0; row < 3; row++)
                for (int column = 0; column < 3 - row; column++)
                    DrawRect(new Rect(panel.xMax - 4f - column * 4f, panel.yMax - 4f - row * 4f, 2f, 2f), Muted);

            int x = _resizeX, y = _resizeY;
            if (!_pointerActive) EdgeAt(panel, Event.current.mousePosition, out x, out y);
            if (x < 0) DrawRect(new Rect(panel.xMin, panel.yMin, 2f, panel.height), Accent);
            if (x > 0) DrawRect(new Rect(panel.xMax - 2f, panel.yMin, 2f, panel.height), Accent);
            if (y < 0) DrawRect(new Rect(panel.xMin, panel.yMin, panel.width, 2f), Accent);
            if (y > 0) DrawRect(new Rect(panel.xMin, panel.yMax - 2f, panel.width, 2f), Accent);
        }

        private void LoadPlacement()
        {
            _turned = PlayerPrefs.GetInt(PrefsPrefix + "Turned", 0) == 1;
            if (PlayerPrefs.GetInt(PrefsPrefix + "Placed", 0) != 1) return;
            _placed = true;
            _placedPixels = new Vector2(PlayerPrefs.GetFloat(PrefsPrefix + "X", 0f), PlayerPrefs.GetFloat(PrefsPrefix + "Y", 0f));
            _width = Mathf.Clamp(PlayerPrefs.GetFloat(PrefsPrefix + "Width", PanelWidth), MinPanelWidth, MaxPanelWidth);
            _userHeight = Mathf.Max(0f, PlayerPrefs.GetFloat(PrefsPrefix + "Height", 0f));
        }

        private void SavePlacement()
        {
            PlayerPrefs.SetInt(PrefsPrefix + "Placed", _placed ? 1 : 0);
            PlayerPrefs.SetFloat(PrefsPrefix + "X", _placedPixels.x);
            PlayerPrefs.SetFloat(PrefsPrefix + "Y", _placedPixels.y);
            PlayerPrefs.SetFloat(PrefsPrefix + "Width", _width);
            PlayerPrefs.SetFloat(PrefsPrefix + "Height", _userHeight);
            PlayerPrefs.SetInt(PrefsPrefix + "Turned", _turned ? 1 : 0);
            PlayerPrefs.Save();
        }

        // ---------- sections ----------
        // Minimal, all caps, big type: readable on a 860x1080 window and on the projected image.

        /// <summary>A layout button that shares its row evenly and shrinks its text to fit: the languages differ in length.</summary>
        private static bool FitButton(string text, GUIStyle style, params GUILayoutOption[] options) =>
            FitButton(GUILayoutUtility.GetRect(GUIContent.none, style, options), text, style);

        internal static bool FitButton(Rect rect, string text, GUIStyle style)
        {
            int size = style.fontSize;
            float wanted = style.CalcSize(new GUIContent(text)).x;
            if (wanted > rect.width && rect.width > 1f) style.fontSize = Mathf.Max(8, Mathf.FloorToInt(size * rect.width / wanted));
            bool clicked = GUI.Button(rect, text, style);
            style.fontSize = size;
            return clicked;
        }

        private static string TileCount(int tiles) => tiles == 1 ? T("1 TILE") : F("{0} TILES", tiles);

        private static string Caps(string text) => string.IsNullOrEmpty(text) ? text : text.ToUpperInvariant();

        private void DrawHeader()
        {
            GUILayout.BeginHorizontal(GUILayout.Height(TitleBarHeight));
            GUILayout.Space(16f); // the drag dots
            GUILayout.Label(T("CALIBRATION"), _title, GUILayout.Height(TitleBarHeight));
            GUILayout.Space(10f);
            var previous = GUI.contentColor;
            GUI.contentColor = _controller.HasUnsavedChanges ? Warning : Good;
            GUILayout.Label(T(_controller.HasUnsavedChanges ? "UNSAVED" : "SAVED"), _mutedLine, GUILayout.Height(TitleBarHeight));
            GUI.contentColor = previous;
            GUILayout.FlexibleSpace();
            var small = GUILayout.Height(TitleBarHeight - 10f);
            if (FitButton("A-", _button, GUILayout.Width(44f), small)) Later(() => _sizeFactor = Mathf.Max(0.6f, _sizeFactor - 0.1f));
            if (FitButton("A+", _button, GUILayout.Width(44f), small)) Later(() => _sizeFactor = Mathf.Min(2f, _sizeFactor + 0.1f));
            if (FourTables && FitButton("180°", _turned ? _buttonActive : _button, GUILayout.Width(64f), small))
                Later(() => { _turned = !_turned; SavePlacement(); });
            if (FitButton(T("HIDE"), _button, GUILayout.Width(76f), small)) Later(() => _controller.TextVisible = false);
            GUILayout.EndHorizontal();
            GUILayout.Space(6f);
        }

        private void DrawTabs()
        {
            bool staff = _controller.StaffPageOpen;
            GUILayout.BeginHorizontal();
            Tab("PROJECTOR", !staff && !_controller.CameraTabOpen, _controller.ShowProjectorTab);
            Tab("CAMERA", !staff && _controller.CameraTabOpen, _controller.ShowCameraTab);
            Tab("SETUP", _controller.SetupTabOpen, _controller.ShowSetupTab);
            Tab("HELP", _controller.HelpTabOpen, _controller.ShowHelpTab);
            GUILayout.EndHorizontal();
            GUILayout.Space(8f);
            // The camera tab picks its area with the area buttons of its sensor card instead.
            if (!staff && !_controller.CameraTabOpen) DrawAreaSwitcher();
        }

        private void Tab(string name, bool active, Action open)
        {
            if (FitButton(T(name), active ? _tabActive : _tab, GUILayout.Height(TabHeight)) && !active) Later(open);
        }

        private void DrawLanguageRow()
        {
            GUILayout.BeginHorizontal();
            foreach (var (language, label) in StaffText.Choices)
            {
                bool active = language == StaffText.Language;
                var choice = language;
                if (FitButton(label, Choice(active), GUILayout.Height(36f)) && !active) Later(() =>
                {
                    StaffText.Language = choice;
                    _controller.SetStatus(null); // it was written in the other language
                });
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(8f);
        }

        private void DrawAreaSwitcher()
        {
            var areas = _sensors.Areas;
            if (areas.Count < 2) return;
            GUILayout.BeginHorizontal();
            if (FitButton("<", _button, GUILayout.Width(RowHeight), GUILayout.Height(RowHeight))) Later(() => _controller.StepPlayArea(-1));
            GUILayout.Label(Caps(_sensors.SelectedArea.Name), _areaLabel, GUILayout.ExpandWidth(true), GUILayout.Height(RowHeight));
            if (FitButton(">", _button, GUILayout.Width(RowHeight), GUILayout.Height(RowHeight))) Later(() => _controller.StepPlayArea(1));
            GUILayout.EndHorizontal();
            GUILayout.Space(8f);
        }

        private void DrawProjectorTab()
        {
            var editor = _controller.Editor;
            if (editor.ProjectorCount > 1 && !_sensors.AreasReachProjectors(editor.ProjectorCount))
            {
                BeginCard(T("PROJECTOR"));
                GUILayout.BeginHorizontal();
                for (int i = 0; i < editor.ProjectorCount; i++)
                {
                    int index = i;
                    if (FitButton(Caps(editor.Projectors[i].name), Choice(i == editor.SelectedProjector), GUILayout.Height(RowHeight))) Later(() => editor.SelectProjector(index));
                }
                GUILayout.EndHorizontal();
                EndCard();
            }

            bool mesh = editor.Target == CalibrationEditTarget.MeshNodes;
            BeginCard(T(mesh ? "MESH" : "CORNERS"));
            GUILayout.BeginHorizontal();
            if (FitButton(T("CORNERS"), Choice(!mesh), GUILayout.Height(RowHeight)) && mesh) Later(() => editor.ToggleMeshMode());
            if (FitButton(T("MESH"), Choice(mesh), GUILayout.Height(RowHeight)) && !mesh) Later(() => editor.ToggleMeshMode());
            GUILayout.EndHorizontal();
            GUILayout.Label(T(mesh ? "CLICK A NODE · DRAG OR ARROWS" : "CLICK AN INNER POINT · DRAG OR ARROWS"), _muted);
            GUILayout.Label(T("SHIFT ×10 · ALT FINE · SPACE NEXT POINT"), _muted);
            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            if (FitButton(T("RESET POINT"), _button, GUILayout.Height(RowHeight))) Later(() => editor.ResetSelected());
            if (FitButton(T("UNDO"), _button, GUILayout.Height(RowHeight))) Later(() => { if (!editor.Undo()) _controller.SetStatus("Nothing to undo"); });
            if (mesh && FitButton(T("FLATTEN"), _button, GUILayout.Height(RowHeight))) Later(_controller.FlattenMesh);
            GUILayout.EndHorizontal();
            if (FitButton(T(editor.ProjectorCount > 1 ? "RESET THIS PROJECTOR" : "RESET PROJECTOR"), _danger, GUILayout.Height(RowHeight))) Later(_controller.ResetProjector);
            if (editor.ProjectorCount > 1 && FitButton(T("RESET ALL"), _danger, GUILayout.Height(RowHeight))) Later(_controller.ResetAll);
            EndCard();

            if (editor.ProjectorCount > 1)
            {
                var current = editor.Current;
                BeginCard(T("SEAM"));
                bool seamOn = current != null && current.seamEnabled;
                if (GUILayout.Toggle(seamOn, T(seamOn ? "SEAM CUT ON" : "SEAM CUT OFF"), Choice(seamOn), GUILayout.Height(RowHeight)) != seamOn) editor.ToggleSeam();
                float shiftCm = editor.SeamShift * CmPerUv, max = ProjectionCalibrationEditor.MaxSeamShift * CmPerUv;
                float next = Slider(T("POSITION"), shiftCm, -max, max, "{0:+0.0;-0.0;0.0} CM");
                if (!Mathf.Approximately(next, shiftCm)) editor.MoveSeam((next - shiftCm) / CmPerUv);
                EndCard();
            }
        }

        // During a capture the panel gives way to the compact bar (DrawCompactCapture), so this is the camera's summary.
        private void DrawCameraTab()
        {
            var cameras = _sensors.Sensors;
            if (cameras.Count == 0)
            {
                GUILayout.Label(T("NO GAME RUNNING · NO CAMERA"), _label);
                return;
            }

            var sensor = cameras[Mathf.Clamp(_sensors.SelectedIndex, 0, cameras.Count - 1)];
            DrawInputCard();
            DrawPiCard();
            BeginCard(F("CAMERA {0}", sensor.SensorIndex + 1));
            if (_sensors.IsFitted)
            {
                var saved = _sensors.Saved;
                GUILayout.Label(T("CALIBRATED"), _label);
                GUILayout.Label(F("{0} POINTS · ERROR {1:0.0} CM", saved.pointCount, saved.rmsError * CmPerUv), _muted);
            }
            else
            {
                GUILayout.Label(T("NOT CALIBRATED"), _label);
            }
            Warn(_controller.Editor.IsDirty ? T("SAVE THE PROJECTOR FIRST") : null);
            if (_sensors.IsFitted && _sensors.Saved.projectorMovedSinceFit)
            {
                Warn(T("PROJECTOR MOVED SINCE THIS FIT"));
                if (FitButton(T("STILL LINES UP"), _button, GUILayout.Height(RowHeight))) Later(() => _sensors.MarkStillAligned());
            }
            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            if (FitButton(T(_sensors.IsFitted ? "CALIBRATE AGAIN" : "CALIBRATE"), _primary, GUILayout.Height(RowHeight))) Later(() => _sensors.StartCapture());
            if (_sensors.IsFitted && FitButton(T("CLEAR"), _danger, GUILayout.Height(RowHeight))) Later(() => _sensors.RequestClearFit());
            GUILayout.EndHorizontal();
            EndCard();
        }

        // The four Raspberry Pis: on the network? tracker running? tiles seen. Restart / reboot over SSH (PiControl).
        private readonly float[] _rebootArmedUntil = new float[SensorInputPorts.Count];
        private float _rebootAllArmedUntil = -1f;

        private void DrawPiCard()
        {
            var pis = PiControl.Instance;
            pis.Tick();
            pis.StampResults();
            float now = Time.unscaledTime;
            var small = GUILayout.Height(36f);
            BeginCard(T("SENSORS (RASPBERRY PI)"));
            foreach (var pi in pis.Pis)
            {
                PiStatus(pi, out string status, out Color color);
                GUILayout.BeginHorizontal();
                GUILayout.Label(F("SENSOR {0}", pi.Input + 1) + $" · .{pi.Address.Substring(pi.Address.LastIndexOf('.') + 1)}", _label, GUILayout.Width(190f));
                var previous = GUI.contentColor;
                GUI.contentColor = color;
                GUILayout.Label(status, _label);
                GUI.contentColor = previous;
                GUILayout.EndHorizontal();

                string tiles = pi.Tiles < 0 ? T("NO GAME ON THIS SENSOR") : F("{0} · {1:0} MSG/S", TileCount(pi.Tiles), pi.MessagesPerSecond);
                GUILayout.Label(tiles, _muted);

                GUILayout.BeginHorizontal();
                bool canAct = pi.Busy == null && pi.Reach == PiControl.Reach.Online;
                bool wasEnabled = GUI.enabled;
                GUI.enabled = wasEnabled && canAct;
                int input = pi.Input;
                if (FitButton(T("RESTART TRACKER"), _button, small)) Later(() => pis.RestartTracker(input));
                bool armed = now < _rebootArmedUntil[input];
                if (FitButton(T(armed ? "SURE? REBOOT" : "REBOOT PI"), armed ? _danger : _button, small))
                {
                    if (armed) { _rebootArmedUntil[input] = -1f; Later(() => pis.Reboot(input)); }
                    else _rebootArmedUntil[input] = now + 3f;
                }
                GUI.enabled = wasEnabled;
                GUILayout.EndHorizontal();
                GUILayout.Space(6f);
            }

            GUILayout.BeginHorizontal();
            bool allArmed = now < _rebootAllArmedUntil;
            if (FitButton(T("RESTART ALL TRACKERS"), _button, small))
                Later(() => { for (int i = 0; i < pis.Pis.Length; i++) if (pis.Pis[i].Reach == PiControl.Reach.Online) pis.RestartTracker(i); });
            if (FitButton(T(allArmed ? "SURE? REBOOT ALL" : "REBOOT ALL PIS"), _danger, small))
            {
                if (allArmed)
                {
                    _rebootAllArmedUntil = -1f;
                    Later(() => { for (int i = 0; i < pis.Pis.Length; i++) if (pis.Pis[i].Reach == PiControl.Reach.Online) pis.Reboot(i); });
                }
                else _rebootAllArmedUntil = now + 3f;
            }
            GUILayout.EndHorizontal();
            GUILayout.Label(T("RESTART if a camera stops seeing tiles. REBOOT if that doesn't help (back in about a minute)."), _muted);
            EndCard();
        }

        /// <summary>One line of state for a Pi, and its colour.</summary>
        public static void PiStatus(PiControl.Pi pi, out string text, out Color color)
        {
            if (pi.Busy != null) { text = T(pi.Busy) + "…"; color = Warning; return; }
            if (pi.Result != null) { text = T(pi.Result); color = pi.Result == "RESTARTED" || pi.Result.StartsWith("REBOOTING") ? Good : Bad; return; }
            switch (pi.Reach)
            {
                case PiControl.Reach.Offline: text = T("OFF THE NETWORK"); color = Bad; return;
                case PiControl.Reach.Unknown: text = T("CHECKING") + "…"; color = Muted; return;
            }
            switch (pi.Tracker)
            {
                case PiControl.Tracker.Running: text = T("TRACKING"); color = Good; return;
                case PiControl.Tracker.RunningCameraView: text = T("CAMERA VIEW OPEN"); color = Warning; return;
                case PiControl.Tracker.Stopped: text = T("TRACKER STOPPED"); color = Bad; return;
                case PiControl.Tracker.NoAccess: text = T("NO SSH ACCESS"); color = Bad; return;
                default: text = T("ONLINE, CHECKING") + "…"; color = Muted; return;
            }
        }

        // Play areas on top, sensors (cameras / Pis) underneath, a line from each area to the sensor that feeds it.
        // Pick an area, then the sensor whose tile count rises when a tile is put in that (red) area.
        private readonly Rect[] _areaRects = new Rect[SensorInputPorts.Count];
        private readonly Rect[] _sensorRects = new Rect[SensorInputPorts.Count];

        private void DrawInputCard()
        {
            var areas = _sensors.Areas;
            int selectedInput = _sensors.SelectedInput;
            int areaCount = Mathf.Min(areas.Count, SensorInputPorts.Count);
            BeginCard(T("PLAY AREA \u2192 SENSOR"));
            bool repaint = Event.current.type == EventType.Repaint;

            GUILayout.BeginHorizontal();
            for (int i = 0; i < areaCount; i++)
            {
                int index = i;
                bool active = i == _sensors.SelectedIndex;
                if (FitButton(F("AREA {0}", areas[i].Sensor.SensorIndex + 1), Choice(active), GUILayout.Height(RowHeight)) && !active)
                    Later(() => _controller.SelectPlayArea(index));
                if (repaint) _areaRects[i] = GUILayoutUtility.GetLastRect();
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(64f); // the wires

            GUILayout.BeginHorizontal();
            for (int i = 0; i < SensorInputPorts.Count; i++)
            {
                int input = i;
                bool active = i == selectedInput;
                if (FitButton(F("SENSOR {0}", i + 1), Choice(active), GUILayout.Height(RowHeight)) && !active)
                    Later(() => _sensors.AssignInput(input));
                if (repaint) _sensorRects[i] = GUILayoutUtility.GetLastRect();
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            for (int i = 0; i < SensorInputPorts.Count; i++)
            {
                int tiles = _sensors.TilesOnInput(i);
                string text = tiles < 0 ? T("UNUSED") : TileCount(tiles);
                var previous = GUI.contentColor;
                if (tiles > 0) GUI.contentColor = Good;
                GUILayout.Label(text, _areaMuted, GUILayout.ExpandWidth(true));
                GUI.contentColor = previous;
            }
            GUILayout.EndHorizontal();

            if (repaint)
            {
                // The selected area's trace is drawn last so it sits on top.
                for (int pass = 0; pass < 2; pass++)
                    for (int i = 0; i < areaCount; i++)
                    {
                        bool selected = i == _sensors.SelectedIndex;
                        if (selected != (pass == 1)) continue;
                        int input = SensorInputPorts.InputOf(areas[i].Sensor.ListenPort);
                        if (input < 0) continue;
                        // Leave an area just left of its middle and enter a sensor just right of its middle, so a trace
                        // going down a column never runs on top of another one; each trace has its own horizontal lane.
                        Vector2 from = new Vector2(_areaRects[i].center.x - 10f, _areaRects[i].yMax + 2f);
                        Vector2 to = new Vector2(_sensorRects[input].center.x + 10f, _sensorRects[input].yMin - 2f);
                        float laneY = from.y + 14f + 11f * i;
                        DrawTrace(from, to, laneY, selected ? Accent : Muted, selected ? 4f : 3f);
                    }
            }

            GUILayout.Label(selectedInput >= 0
                ? F("SENSOR {0} = PI {1} \u00b7 PORT {2} \u00b7 KEYS 1-4", selectedInput + 1, SensorInputPorts.PiAddressOf(selectedInput), SensorInputPorts.PortOf(selectedInput))
                : T("PICK THE SENSOR FOR THIS AREA (KEYS 1-4)"), _muted);
            EndCard();
        }

        // A circuit-board trace: down from the area, a 45° bend into its lane, across, another bend, down into the
        // sensor, with a solder pad at each end and a via at each bend.
        private void DrawTrace(Vector2 from, Vector2 to, float laneY, Color color, float width)
        {
            float dx = to.x - from.x;
            float bend = Mathf.Min(8f, Mathf.Abs(dx) * 0.5f, laneY - from.y, to.y - laneY);
            float dir = Mathf.Sign(dx);
            if (Mathf.Abs(dx) < 1f || bend < 1f)
            {
                DrawWire(from, new Vector2(from.x, laneY), color, width);
                DrawWire(new Vector2(from.x, laneY), new Vector2(to.x, laneY), color, width);
                DrawWire(new Vector2(to.x, laneY), to, color, width);
            }
            else
            {
                var p1 = new Vector2(from.x, laneY - bend);
                var p2 = new Vector2(from.x + dir * bend, laneY);
                var p3 = new Vector2(to.x - dir * bend, laneY);
                var p4 = new Vector2(to.x, laneY + bend);
                DrawWire(from, p1, color, width);
                DrawWire(p1, p2, color, width);
                DrawWire(p2, p3, color, width);
                DrawWire(p3, p4, color, width);
                DrawWire(p4, to, color, width);
            }
            DrawPad(from, color, width);
            DrawPad(to, color, width);
        }

        private void DrawPad(Vector2 at, Color color, float width)
        {
            float outer = width * 3f;
            DrawRect(new Rect(at.x - outer * 0.5f, at.y - outer * 0.5f, outer, outer), color);
            float inner = width;
            DrawRect(new Rect(at.x - inner * 0.5f, at.y - inner * 0.5f, inner, inner), new Color(0f, 0f, 0f, 0.85f));
        }

        // A straight line of small squares: no rotation, so it stays put inside the scroll view and the 180\u00b0 turn.
        private void DrawWire(Vector2 from, Vector2 to, Color color, float width)
        {
            float length = Vector2.Distance(from, to);
            int steps = Mathf.Max(1, Mathf.CeilToInt(length / (width * 0.6f)));
            for (int i = 0; i <= steps; i++)
            {
                Vector2 p = Vector2.Lerp(from, to, i / (float)steps);
                DrawRect(new Rect(p.x - width * 0.5f, p.y - width * 0.5f, width, width), color);
            }
        }

        private void Warn(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            var previous = GUI.contentColor;
            GUI.contentColor = Warning;
            GUILayout.Label(text, _muted);
            GUI.contentColor = previous;
        }

        private void DrawFilterCard()
        {
            var filter = _sensors.Filter;
            BeginCard(T("JITTER FILTER"));
            bool on = GUILayout.Toggle(filter.enabled, T(filter.enabled ? "FILTER ON" : "FILTER OFF"), Choice(filter.enabled), GUILayout.Height(RowHeight));
            if (on != filter.enabled) _sensors.SetFilterEnabled(on);

            float radius = Slider(T("DEAD ZONE"), filter.radiusCm, 0f, SensorFilterSettings.MaxRadiusCm, "{0:0.0} CM");
            if (!Mathf.Approximately(radius, filter.radiusCm)) _sensors.SetRadius(radius);
            float smoothing = Slider(T("SMOOTHING"), filter.smoothingSeconds, 0f, SensorFilterSettings.MaxSmoothingSeconds, "{0:0.00} S");
            if (!Mathf.Approximately(smoothing, filter.smoothingSeconds)) _sensors.SetSmoothing(smoothing);

            GUILayout.BeginHorizontal();
            GUILayout.Label(_sensors.HasJitterReading ? F("JITTER {0:0.00} CM", _sensors.JitterCm) : T("JITTER · LEAVE A TILE STILL"), _mutedLine, GUILayout.Height(RowHeight));
            if (FitButton(T("AUTO"), _button, GUILayout.Width(100f), GUILayout.Height(RowHeight))) Later(() => _sensors.SetRadiusFromJitter());
            GUILayout.EndHorizontal();
            EndCard();
        }

        private void DrawSetupTab()
        {
            DrawLanguageRow();
            BeginCard(T("MODE"));
            foreach (var setup in TableSetups.Menu)
            {
                bool active = setup == _rig.ActiveSetup;
                string cursor = !active && setup == _controller.SetupCursor ? "\u25b8 " : ""; // where Up/Down is, Enter switches
                if (FitButton(cursor + Caps(T(setup.DisplayName)), active ? _buttonActive : _button, GUILayout.Height(RowHeight)) && !active)
                    Later(() => _controller.ChooseSetup(setup));
            }
            GUILayout.Label(T("SWITCHING RESTARTS THE GAME"), _muted);
            if (_rig.ActiveSetup == TableSetups.Circle) GUILayout.Label(T("In Resolume, pick the Spout source \u201c4 Games\u201d."), _muted);
            if (_controller.Status != null) Warn(_controller.Status);
            EndCard();

            if (_rig.ActiveSetup == TableSetups.VideoOut) DrawVideoOutCard();
            if (_sensors.Sensors.Count > 0) DrawFilterCard();

            // Quits the whole game: every play area, every window, the process. Two clicks, so a stray tap can't end a session.
            BeginCard(T("GAME"));
            bool armed = Time.unscaledTime < _quitArmedUntil;
            if (FitButton(T(armed ? "CLICK AGAIN TO QUIT" : "QUIT GAME"), _danger, GUILayout.Height(RowHeight)))
            {
                if (armed) Later(() => GameQuit.QuitNow("calibration menu"));
                else _quitArmedUntil = Time.unscaledTime + 3f;
            }
            GUILayout.Label(T("ALT+F4 ALSO QUITS FROM ANY WINDOW"), _muted);
            EndCard();
        }

        // ---------- video out ----------

        private void DrawVideoOutCard()
        {
            var video = VideoOutControl.Instance;
            if (video == null) return;
            BeginCard(T("VIDEO OUT"));
            VideoStatus(video, out string status, out Color color);
            var previous = GUI.contentColor;
            GUI.contentColor = color;
            GUILayout.Label(status, _label);
            GUI.contentColor = previous;
            GUILayout.Space(4f);

            var monitors = video.Monitors;
            bool wasEnabled = GUI.enabled;
            for (int i = 0; i < monitors.Count; i++)
            {
                var m = monitors[i];
                int index = i;
                bool staff = m.Key == video.StaffKey;
                GUI.enabled = wasEnabled && !staff;
                string label = $"{i + 1} \u00b7 " + (staff ? T("STAFF SCREEN") : ShortName(m.Name)) + $" \u00b7 {m.Width}\u00d7{m.Height}";
                if (FitButton(label, Choice(!staff && !video.TestWindow && i == video.Target), GUILayout.Height(40f))) Later(() => video.Choose(index));
            }
            GUI.enabled = wasEnabled;
            if (video.Current == VideoOutControl.State.NoSecondMonitor)
                GUILayout.Label(T("Connect the projector, then in Windows press Win+P and choose Extend."), _muted);

            GUILayout.BeginHorizontal();
            if (FitButton(T("IDENTIFY"), _button, GUILayout.Height(36f))) Later(video.Identify);
            if (FitButton(T("REOPEN"), _button, GUILayout.Height(36f))) Later(video.Reopen);
            GUILayout.EndHorizontal();
            if (video.TestWindow || video.Target < 0)
                if (FitButton(T(video.TestWindow ? "CLOSE THE TEST WINDOW" : "OPEN A TEST WINDOW"), _button, GUILayout.Height(36f))) Later(video.ToggleTestWindow);
            EndCard();
        }

        private static string ShortName(string name) => name.Length > 18 ? name.Substring(0, 17) + "\u2026" : name;

        private static void VideoStatus(VideoOutControl video, out string text, out Color color)
        {
            switch (video.Current)
            {
                case VideoOutControl.State.Showing:
                    text = video.TestWindow ? T("SHOWING IN A TEST WINDOW") : F("SHOWING ON SCREEN {0}", video.Target + 1);
                    color = Good;
                    return;
                case VideoOutControl.State.NoPicture: text = T("WINDOW OPEN, NO PICTURE YET"); color = Warning; return;
                case VideoOutControl.State.NoSecondMonitor: text = T("NO SECOND MONITOR FOUND"); color = Warning; return;
                case VideoOutControl.State.Failed: text = T("VIDEO WINDOW KEEPS CLOSING"); color = Bad; return;
                case VideoOutControl.State.Editor: text = T("ONLY WORKS IN THE BUILT GAME"); color = Muted; return;
                default: text = T("OPENING THE VIDEO WINDOW") + "\u2026"; color = Muted; return;
            }
        }

        private const float SidePanelWidth = 440f;
        private const float MinSideBar = 180f;
        private Vector2 _sideScroll;
        private float _sideHeight = 600f;

        /// <summary>
        /// Video out, menu closed: the controls staff need while visitors play, in the empty bar left of the square
        /// picture. Nothing of this reaches the other monitor.
        /// </summary>
        public void DrawSidePanel()
        {
            float bar = (Screen.width - Screen.height) * 0.5f;
            if (bar < MinSideBar) return; // no room beside the picture: the same cards are under SETUP
            EnsureStyles();
            float scale = Mathf.Clamp(bar / SidePanelWidth, 0.4f, 2f);
            var previousMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float width = bar / scale - Margin * 2f, max = Screen.height / scale - Margin * 2f;
            GUILayout.BeginArea(new Rect(Margin, Margin, width, Mathf.Min(_sideHeight + 24f, max)), _panel);
            _sideScroll = GUILayout.BeginScrollView(_sideScroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar);
            GUILayout.BeginVertical(GUILayout.Width(width - 28f - (_sideHeight + 24f > max ? ScrollbarGutter : 0f)));
            DrawLanguageRow();
            DrawVideoOutCard();
            DrawPiCard();
            GUILayout.EndVertical();
            if (Event.current.type == EventType.Repaint) _sideHeight = GUILayoutUtility.GetLastRect().height;
            GUILayout.EndScrollView();
            GUILayout.EndArea();
            GUI.matrix = previousMatrix;
        }

        // ---------- help ----------

        private const string PasswordField = "pi-password";
        private const string GamePcAddress = "192.168.50.1";
        private bool _showPassword, _editPassword;
        private string _typedPassword = "";
        private float _copiedUntil = -1f;

        /// <summary>A text field has the keyboard, so single-key shortcuts must wait.</summary>
        public bool Typing { get; private set; }

        private void DrawHelpTab()
        {
            DrawLanguageRow();
            var pis = PiControl.Instance;
            pis.Tick();
            pis.StampResults();

            BeginCard(T("1 \u00b7 NETWORK"));
            GUILayout.Label(T("Connect this PC and the four Pis to the same network switch. Give this PC's cable connection the address 192.168.50.1, mask 255.255.255.0."), _muted);
            string address = SensorInputPorts.PiNetworkAddress;
            if (address == GamePcAddress) Colored(F("THIS PC: {0}", address), Good);
            else if (address != null) Colored(F("THIS PC: {0}, MUST BE 192.168.50.1", address), Warning);
            else Colored(T("THIS PC: NOT ON THE PI NETWORK"), Bad);
            if (address != GamePcAddress && FitButton(T("OPEN NETWORK SETTINGS"), _button, GUILayout.Height(36f)))
                Later(() => OpenProgram("control.exe", "ncpa.cpl"));
            EndCard();

            BeginCard(T("2 \u00b7 SENSORS"));
            GUILayout.Label(T("All four should say TRACKING. If one is off the network, check its power and cable. Restart and reboot are in the CAMERA tab."), _muted);
            foreach (var pi in pis.Pis)
            {
                PiStatus(pi, out string status, out Color color);
                GUILayout.BeginHorizontal();
                GUILayout.Label($"{pi.Input + 1} \u00b7 {pi.Address}", _label, GUILayout.Width(210f));
                Colored(status, color);
                GUILayout.EndHorizontal();
            }
            EndCard();

            BeginCard(T("3 \u00b7 PI LOGIN"));
            DrawPiLogin();
            EndCard();

            BeginCard(T("4 \u00b7 CAMERA VIEW"));
            GUILayout.Label(T("1. Press a sensor below and log in as above.\n2. On the Pi's desktop double-click \u201cCamera View\u201d. Aim the camera and turn the lens until the tiles are sharp.\n3. Double-click \u201cBack to Tracking\u201d, then close the window."), _muted);
            GUILayout.BeginHorizontal();
            foreach (var pi in pis.Pis)
            {
                string host = pi.Address;
                if (FitButton(F("SENSOR {0}", pi.Input + 1), _button, GUILayout.Height(40f))) Later(() => OpenProgram("mstsc.exe", "/v:" + host));
            }
            GUILayout.EndHorizontal();
            EndCard();

            BeginCard(T("5 \u00b7 PICTURE"));
            GUILayout.Label(T("Choose the mode, and for video out the screen, in SETUP. Then line the picture up in PROJECTOR and each camera in CAMERA."), _muted);
            if (FitButton(T("OPEN SETUP"), _button, GUILayout.Height(36f))) Later(_controller.ShowSetupTab);
            if (_controller.Status != null) Warn(_controller.Status);
            EndCard();

            if (Event.current.type == EventType.Repaint) Typing = GUI.GetNameOfFocusedControl() == PasswordField;
        }

        private void DrawPiLogin()
        {
            var small = GUILayout.Height(36f);
            var name = GUILayout.Width(140f);
            GUILayout.BeginHorizontal();
            GUILayout.Label(T("USER"), _mutedLine, name, small);
            GUILayout.Label(PiLogin.User, _label, small);
            GUILayout.EndHorizontal();

            string saved = PiLogin.Password;
            GUILayout.BeginHorizontal();
            GUILayout.Label(T("PASSWORD"), _mutedLine, name, small);
            if (saved != null && !_editPassword)
            {
                GUILayout.Label(_showPassword ? saved : "\u2022\u2022\u2022\u2022\u2022\u2022\u2022\u2022", _label, small);
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                if (FitButton(T(_showPassword ? "HIDE" : "SHOW"), _button, small)) Later(() => _showPassword = !_showPassword);
                if (FitButton(T(Time.unscaledTime < _copiedUntil ? "COPIED" : "COPY"), _button, small))
                {
                    GUIUtility.systemCopyBuffer = saved;
                    _copiedUntil = Time.unscaledTime + 2f;
                }
                if (FitButton(T("CHANGE"), _button, small)) Later(() => { _editPassword = true; _typedPassword = ""; });
                GUILayout.EndHorizontal();
                return;
            }
            GUI.SetNextControlName(PasswordField);
            _typedPassword = GUILayout.TextField(_typedPassword, 64, _field, small);
            GUILayout.EndHorizontal();
            GUILayout.Label(T("Type the Pi password once. It stays on this PC only."), _muted);
            GUILayout.BeginHorizontal();
            if (FitButton(T("SAVE"), _primary, small) && _typedPassword.Trim().Length > 0) Later(SavePassword);
            if (saved != null && FitButton(T("CANCEL"), _button, small)) Later(StopEditingPassword);
            GUILayout.EndHorizontal();
        }

        private void SavePassword()
        {
            if (PiLogin.Save(_typedPassword)) StopEditingPassword();
        }

        private void StopEditingPassword()
        {
            _editPassword = false;
            _typedPassword = "";
            Typing = false;
        }

        private void OpenProgram(string program, string arguments)
        {
            try { using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(program, arguments) { UseShellExecute = true })) { } }
            catch (Exception e) { _controller.SetStatus(F("Could not open it: {0}", e.Message)); }
        }

        private void Colored(string text, Color color)
        {
            var previous = GUI.contentColor;
            GUI.contentColor = color;
            GUILayout.Label(text, _label);
            GUI.contentColor = previous;
        }

        private void DrawFooter()
        {
            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            if (_controller.StaffPageOpen && !_controller.HasUnsavedChanges)
            {
                if (FitButton(T("CLOSE"), _primary, GUILayout.Height(RowHeight))) Later(_controller.Close);
                GUILayout.EndHorizontal();
                return;
            }
            if (FitButton(T("CANCEL"), _controller.HasUnsavedChanges ? _danger : _button, GUILayout.Height(RowHeight))) Later(() => _controller.DiscardAndClose());
            if (FitButton(T("SAVE"), _button, GUILayout.Height(RowHeight))) Later(() => _controller.Save());
            if (FitButton(T("SAVE & CLOSE"), _primary, GUILayout.Height(RowHeight))) Later(() => _controller.SaveAndClose());
            GUILayout.EndHorizontal();
        }

        // ---------- controls ----------

        private GUIStyle Choice(bool active) => active ? _buttonActive : _button;

        private void BeginCard(string heading)
        {
            GUILayout.BeginVertical(_card);
            GUILayout.Label(heading, _section);
        }

        private void EndCard()
        {
            GUILayout.EndVertical();
            GUILayout.Space(8f);
        }

        private float Slider(string label, float value, float min, float max, string format)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, _labelLine);
            GUILayout.FlexibleSpace();
            GUILayout.Label(string.Format(format, value), _labelLine);
            GUILayout.EndHorizontal();

            Rect r = GUILayoutUtility.GetRect(10f, 30f, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
            {
                float fill = Mathf.InverseLerp(min, max, value);
                var track = new Rect(r.x, r.center.y - 4f, r.width, 8f);
                DrawRect(track, Control);
                DrawRect(new Rect(track.x, track.y, track.width * fill, track.height), Accent);
            }
            return GUI.HorizontalSlider(r, value, min, max, _sliderTrack, _sliderThumb);
        }

        private void DrawRect(Rect r, Color color)
        {
            var previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(r, _white);
            GUI.color = previous;
        }

        // ---------- styles ----------

        private void EnsureStyles()
        {
            if (_panel != null && _white != null) return;

            _white = Solid(Color.white);
            _panel = new GUIStyle { normal = { background = Solid(Panel) }, padding = new RectOffset(14, 14, 8, 12) };
            _card = new GUIStyle { normal = { background = Solid(Card) }, padding = new RectOffset(12, 12, 10, 12) };

            _title = Text(26, FontStyle.Bold, Color.white);
            _section = Text(17, FontStyle.Bold, Accent);
            _section.margin = new RectOffset(0, 0, 0, 6);
            _label = Text(20, FontStyle.Bold, Color.white);
            _muted = Text(15, FontStyle.Normal, Muted);
            _title.wordWrap = false;
            _labelLine = new GUIStyle(_label) { wordWrap = false };
            _mutedLine = new GUIStyle(_muted) { wordWrap = false };
            _areaLabel = new GUIStyle(_labelLine) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            _areaMuted = new GUIStyle(_muted) { alignment = TextAnchor.MiddleCenter, wordWrap = false, normal = { textColor = Color.white } };

            _button = Button(Control, ControlHover, Color.white, FontStyle.Normal);
            _buttonActive = Button(Accent * 0.72f + Color.black * 0.28f, Accent, Color.white, FontStyle.Bold);
            _primary = Button(Accent * 0.62f + Color.black * 0.38f, Accent * 0.8f + Color.black * 0.2f, Color.white, FontStyle.Bold);
            _danger = Button(Danger, Danger * 1.25f, Color.white, FontStyle.Bold);
            _tab = Button(Card, ControlHover, Muted, FontStyle.Bold);
            _tabActive = Button(Accent * 0.72f + Color.black * 0.28f, Accent, Color.white, FontStyle.Bold);

            foreach (var tab in new[] { _tab, _tabActive })
            {
                tab.fontSize = 16;
                tab.padding = new RectOffset(4, 4, 4, 4);
            }
            _field = new GUIStyle(GUI.skin.textField) { fontSize = 20, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(8, 8, 4, 4) };

            var thumb = Solid(Color.white);
            _sliderTrack = new GUIStyle { fixedHeight = 30f };
            _sliderThumb = new GUIStyle
            {
                normal = { background = thumb },
                hover = { background = thumb },
                active = { background = Solid(Accent) },
                fixedWidth = 16f,
                fixedHeight = 28f,
            };
        }

        private GUIStyle Text(int size, FontStyle style, Color color)
        {
            return new GUIStyle(GUI.skin.label)
            {
                fontSize = size,
                fontStyle = style,
                wordWrap = true,
                normal = { textColor = color },
                margin = new RectOffset(0, 0, 1, 1),
                padding = new RectOffset(0, 0, 1, 1),
                alignment = TextAnchor.MiddleLeft,
            };
        }

        private GUIStyle Button(Color background, Color hover, Color text, FontStyle style)
        {
            Texture2D normal = Solid(new Color(background.r, background.g, background.b, 1f));
            Texture2D over = Solid(new Color(hover.r, hover.g, hover.b, 1f));
            return new GUIStyle
            {
                normal = { background = normal, textColor = text },
                hover = { background = over, textColor = Color.white },
                active = { background = over, textColor = Color.white },
                onNormal = { background = normal, textColor = text },
                onHover = { background = over, textColor = Color.white },
                onActive = { background = over, textColor = Color.white },
                alignment = TextAnchor.MiddleCenter,
                fontSize = 18,
                fontStyle = FontStyle.Bold,
                margin = new RectOffset(3, 3, 3, 3),
                padding = new RectOffset(8, 8, 4, 4),
            };
        }

        private Texture2D Solid(Color color)
        {
            var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            texture.SetPixel(0, 0, color);
            texture.Apply(false, true);
            _textures.Add(texture);
            return texture;
        }

        public void Dispose()
        {
            foreach (var t in _textures)
                if (t != null) UnityEngine.Object.Destroy(t);
            _textures.Clear();
            _panel = null;
            _white = null;
        }
    }
}
