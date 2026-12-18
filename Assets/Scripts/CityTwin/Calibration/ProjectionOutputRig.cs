using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using CityTwin.Core;
using Klak.Ndi;

namespace CityTwin.Calibration
{
    /// <summary>
    /// In-game projection mapping. While enabled, the source camera (Output Camera) renders the whole table
    /// into a square render texture instead of the screen, and one <see cref="ProjectorOutput"/> per projector
    /// draws that texture warped (corner pin / mesh) and cut at the seam into its part of the screen.
    /// Each projector is also sent as its own NDI source, except the four-screen circle, which sends one NDI
    /// image of all four games. Disable this component to get the original unwarped output back
    /// (e.g. for mouse testing).
    /// Game code is untouched: everything happens after the table image is rendered.
    /// Also applies the table setup's play areas on scene load (games not in the setup are switched off), even
    /// while the component itself is disabled. The two-projector setup seats the four games around the table
    /// first, so each one awakes on its own wedge. Runs early so they are off before they initialise.
    /// </summary>
    [DefaultExecutionOrder(-10000)]
    public class ProjectionOutputRig : MonoBehaviour
    {
        [Tooltip("Camera that renders the table (the Screen Space - Camera canvas camera). Redirected into the table texture while enabled.")]
        [SerializeField] private Camera sourceCamera;

        [Tooltip("Size of the square table render texture. Should match the canvas reference resolution (3840).")]
        [SerializeField] private int tableResolution = 3840;

        [Tooltip("CityTwin/ProjectorWarp. Assigned here so the shader is included in builds.")]
        [SerializeField] private Shader warpShader;

        [Tooltip("Layer used only by the warp meshes and projector cameras. Excluded from the source camera.")]
        [SerializeField] private string outputLayerName = "ProjectionOutput";

        [Tooltip("Warp mesh subdivisions per side. 32 is visually perspective-correct; raise only for extreme keystone.")]
        [Range(4, 128)]
        [SerializeField] private int meshResolution = 32;

        [Tooltip("Table setup used until staff pick one: pilot (1 screen), testrig (2 screens, 4 play areas), or circle (4 screens, one circle). " +
                 "Staff switch from the playtest menu or calibration mode, and the choice is remembered; the launch option -tableSetup <id> overrides both.")]
        [SerializeField] private string defaultSetup = "pilot";

        [Tooltip("Load projector calibration from the active setup's saved calibration file (site, then shipped, then placeholder). Off = use the list below.")]
        [SerializeField] private bool useSavedCalibration = true;

        [Tooltip("Per-projector calibration. In Play mode with Use Saved Calibration on, this shows the live loaded data (edits apply immediately; use Save Calibration to keep them). Empty = the active setup's placeholder layout.")]
        [SerializeField] private List<ProjectorCalibration> projectors = new List<ProjectorCalibration>();

        [Tooltip("One projector (pilot): scale the canvas so the square table image is exactly as wide as the flat view (rig off) at the projector's shape. The projector then shows the same picture as a flat window instead of a narrower, cropped one. Off = the canvas keeps its own scaling into the square image.")]
        [SerializeField] private bool matchFlatViewForSingleProjector = true;

        [Tooltip("Test pattern on every projector (grid, table rim, central piece, seam). Calibration mode drives this while open.")]
        [SerializeField] private TestPattern testPattern = TestPattern.Off;

        [Tooltip("Send each projector's warped image as its own NDI source, in addition to drawing it on screen.")]
        [SerializeField] private bool sendToNdi = true;

        [Tooltip("Master switch for NDI output. Off by default: NDI encoding loaded the PC, and Resolume on this PC takes Spout. " +
                 "While off, no NDI sender is made and any NDI sender placed in the scene is switched off.")]
        [SerializeField] private bool ndiOutput = false;

        private bool SendsNdi => sendToNdi && ndiOutput;

        [Tooltip("Width of each projector NDI frame. Height follows that projector's aspect. KlakNDI needs a width multiple of 16 and a height multiple of 8.")]
        [SerializeField] private int ndiWidth = 1920;

        [Tooltip("Klak NDI resources. Empty = borrow them from an NDI sender already in the scene.")]
        [SerializeField] private NdiResources ndiResources;

        [Tooltip("Also send the circle (four-screen setup) over Spout as '4 Games': GPU sharing with apps on this PC such as Resolume, no network.")]
        [SerializeField] private bool sendToSpout = true;

        [Tooltip("Klak Spout resources. Filled in automatically when the scene is built or played (Editor/SpoutResourcesInjector).")]
        [SerializeField] private Klak.Spout.SpoutResources spoutResources;

        /// <summary>For the video window, which receives what this rig sends.</summary>
        public Klak.Spout.SpoutResources SpoutResources => spoutResources;

        private static readonly HashSet<int> ActivatedDisplays = new HashSet<int>();

        private static readonly Vector2 OffTable = new Vector2(-100000f, -100000f);

        private readonly List<ProjectorOutput> _outputs = new List<ProjectorOutput>();
        private readonly List<NdiSender> _ndiSenders = new List<NdiSender>();
        private readonly List<NdiSender> _suspendedSenders = new List<NdiSender>();
        private readonly List<RenderTexture> _ndiTextures = new List<RenderTexture>();
        private readonly List<RenderTexture> _quadrantTextures = new List<RenderTexture>();
        private readonly List<GameObject> _ndiCameraObjects = new List<GameObject>();
        private RenderTexture _circleComposite;
        private readonly Rect[] _circleCells = new Rect[4];
        private bool _loggedMissingNdiResources;
        private CanvasScaler _flatViewScaler;
        private CanvasScaler.ScaleMode _previousScaleMode;
        private float _previousScaleFactor;

        /// <summary>The table image is scaled to the flat view's width (single projector): the frame x 0..1, centred, is exactly the flat picture.</summary>
        public bool UsesFlatView { get; private set; }
        private readonly List<Camera> _backdrops = new List<Camera>();
        private readonly List<int> _hookedPointerBindings = new List<int>();
        private InputAction _hookedPointerAction;

        /// <summary>The enabled rig, if any. Pointer remapping (<see cref="ProjectedPointer"/>) goes through it.</summary>
        public static ProjectionOutputRig Active { get; private set; }
        private RenderTexture _tableTexture;
        private RenderTexture _previousTarget;
        private int _previousCullingMask;
        private bool _redirected;
        private int _outputLayer;
        private TableSetup _setup;
        private string _setupSource;

        public RenderTexture TableTexture => _tableTexture;
        public IReadOnlyList<ProjectorOutput> Outputs => _outputs;
        public List<ProjectorCalibration> Projectors => projectors;

        /// <summary>The table setup in use (chosen once at startup, then by <see cref="SwitchSetup"/>).</summary>
        public TableSetup ActiveSetup => _setup ??= ResolveStartupSetup();

        /// <summary>Why <see cref="ActiveSetup"/> was picked at startup (launch option, last choice, default), or "switched".</summary>
        public string SetupSource => _setupSource;

        /// <summary>The active setup's calibration store.</summary>
        public TableCalibrationStore Store => TableCalibrationStore.For(ActiveSetup);

        public TestPattern Pattern
        {
            get => testPattern;
            set => testPattern = value;
        }

        /// <summary>Raised after the projector outputs were (re)created, e.g. after Reload or Restore. Old outputs are gone.</summary>
        public event System.Action OutputsRebuilt;

        /// <summary>Raised when the sensor mappings or filters in <see cref="Store"/> were replaced or edited, so input picks them up.</summary>
        public event System.Action SensorCalibrationChanged;

        public void NotifySensorCalibrationChanged() => SensorCalibrationChanged?.Invoke();

        // Awake runs even while this component is disabled, so the play areas follow the setup either way.
        private void Awake() => ApplyPlayAreas();

        private void ApplyPlayAreas()
        {
            var setup = ActiveSetup;
            var roots = new List<GameInstanceRoot>();
            foreach (var root in FindObjectsByType<GameInstanceRoot>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (root.gameObject.scene != gameObject.scene) continue;
                roots.Add(root);
            }
            // Place and strip the surrounding chrome before SetActive, so a game that was off
            // awakes as a bare table on its wedge, not on the stacked scene pose.
            TablePlayAreaLayout.HideSurroundings(roots, setup);
            int placed = TablePlayAreaLayout.Arrange(setup, roots);
            foreach (var root in roots)
            {
                bool run = setup.RunsPlayArea(root.InstanceId);
                if (root.gameObject.activeSelf != run) root.gameObject.SetActive(run);
            }
            Debug.Log($"[ProjectionOutputRig] Setup '{setup.Id}' ({_setupSource}): play areas {setup.PlayAreaList}" +
                      (placed > 0 ? $", seated {placed} around the table." : "."), this);
        }

        private void OnEnable()
        {
            if (sourceCamera == null)
            {
                Debug.LogError("[ProjectionOutputRig] No source camera assigned; projection mapping disabled.", this);
                enabled = false;
                return;
            }
            if (warpShader == null) warpShader = Shader.Find("CityTwin/ProjectorWarp");
            if (warpShader == null)
            {
                Debug.LogError("[ProjectionOutputRig] Shader 'CityTwin/ProjectorWarp' not found; projection mapping disabled.", this);
                enabled = false;
                return;
            }
            _outputLayer = LayerMask.NameToLayer(outputLayerName);
            if (_outputLayer < 0)
            {
                Debug.LogError($"[ProjectionOutputRig] Layer '{outputLayerName}' does not exist (add it in Tags and Layers); projection mapping disabled.", this);
                enabled = false;
                return;
            }

            if (useSavedCalibration)
            {
                // Always from disk: after a setup switch (scene reload) no unsaved edits linger in the store.
                var store = Store;
                store.Load();
                projectors = store.Current.projectors;
                Debug.Log($"[ProjectionOutputRig] Setup '{ActiveSetup.Id}' ({_setupSource}): using {store.CurrentSource} calibration ({projectors.Count} projector(s)).", this);
            }
            if (projectors == null || projectors.Count == 0)
                projectors = ActiveSetup.CreateDefaultProjectors();
            PrepareCircleOutputs();
            if (!SendsNdi) StopSceneNdiSenders();

            CreateTableTexture();
            MatchFlatView();
            RedirectSourceCamera(_outputLayer);
            CreateOutputs();
            Active = this;
            HookUiPointer();
        }

        private void OnDisable()
        {
            RestoreCanvasScaler();
            UnhookUiPointer();
            if (Active == this) Active = null;
            DestroyOutputs();

            if (_redirected && sourceCamera != null)
            {
                sourceCamera.targetTexture = _previousTarget;
                sourceCamera.cullingMask = _previousCullingMask;
            }
            _redirected = false;

            if (_tableTexture != null)
            {
                _tableTexture.Release();
                Destroy(_tableTexture);
                _tableTexture = null;
            }
        }

        private void Update()
        {
            for (int i = 0; i < _outputs.Count; i++)
                _outputs[i].Pattern = testPattern;
            // A resize of the main window should keep the four frames one square.
            if (TableSetups.IsCircle(ActiveSetup)) PackCircleOnMainScreen();
        }

        /// <summary>Rebuild every projector's mesh after editing control points or mesh offsets.</summary>
        public void MarkAllDirty()
        {
            foreach (var o in _outputs)
                if (o != null) o.MarkDirty();
        }

        /// <summary>
        /// A main-window pixel position on the projector output -> the same spot in the table camera's pixel space
        /// (what UI raycasts and RectTransformUtility expect while the table renders into the texture). Points on no
        /// projector frame, or on the cut side of a seam, map far off the table so they hit nothing.
        /// </summary>
        public Vector2 WindowToTablePixels(Vector2 windowPosition)
        {
            if (_tableTexture == null) return windowPosition;
            for (int i = 0; i < _outputs.Count; i++)
            {
                var o = _outputs[i];
                if (o == null || o.OutputCamera == null || o.OutputCamera.targetDisplay != 0) continue;
                Rect r = o.OutputCamera.pixelRect;
                if (!r.Contains(windowPosition)) continue;
                var projectorUv = new Vector2((windowPosition.x - r.x) / r.width, (windowPosition.y - r.y) / r.height);
                Vector2 uv = ProjectionMath.ProjectorUvToTableUv(o.Calibration, o.ProjectorToTable, projectorUv);
                if (!float.IsFinite(uv.x) || !float.IsFinite(uv.y)) continue; // degenerate mapping: treat as off-table
                if (!o.Calibration.KeepsTablePoint(uv)) continue;
                return new Vector2(uv.x * _tableTexture.width, uv.y * _tableTexture.height);
            }
            return OffTable;
        }

        /// <summary>Inverse of <see cref="WindowToTablePixels"/>: where a table-camera pixel shows in the main window (off-screen if no projector shows it).</summary>
        public Vector2 TablePixelsToWindow(Vector2 tablePixels)
        {
            if (_tableTexture == null) return tablePixels;
            var uv = new Vector2(tablePixels.x / _tableTexture.width, tablePixels.y / _tableTexture.height);
            for (int i = 0; i < _outputs.Count; i++)
            {
                var o = _outputs[i];
                if (o == null || o.OutputCamera == null || o.OutputCamera.targetDisplay != 0) continue;
                if (!o.Calibration.KeepsTablePoint(uv)) continue;
                Vector2 p = ProjectionMath.TableUvToProjectorUv(o.Calibration, o.TableToProjector, uv);
                if (!float.IsFinite(p.x) || !float.IsFinite(p.y)) continue;
                if (p.x < 0f || p.x > 1f || p.y < 0f || p.y > 1f) continue;
                Rect r = o.OutputCamera.pixelRect;
                return new Vector2(r.x + p.x * r.width, r.y + p.y * r.height);
            }
            return OffTable;
        }

        /// <summary>Table uv -> the world point on a UI rect's plane. Same pixel space as <see cref="WindowToTablePixels"/>.</summary>
        public bool TryTableUvToWorld(Vector2 tableUv, RectTransform plane, out Vector3 world)
        {
            world = default;
            if (sourceCamera == null || plane == null) return false;
            var pixels = new Vector2(tableUv.x * sourceCamera.pixelWidth, tableUv.y * sourceCamera.pixelHeight);
            return RectTransformUtility.ScreenPointToWorldPointInRectangle(plane, pixels, sourceCamera, out world);
        }

        /// <summary>World point -> table uv.</summary>
        public bool TryWorldToTableUv(Vector3 world, out Vector2 tableUv)
        {
            tableUv = default;
            if (sourceCamera == null) return false;
            tableUv = sourceCamera.WorldToViewportPoint(world);
            return true;
        }

        /// <summary>Where a table point shows in the main window (Input System pixels), far off-screen if it doesn't.</summary>
        public Vector2 TableUvToWindow(Vector2 tableUv)
        {
            if (_tableTexture == null) return OffTable;
            return TablePixelsToWindow(new Vector2(tableUv.x * _tableTexture.width, tableUv.y * _tableTexture.height));
        }

        /// <summary>Where a table point lands in one projector's frame, even just outside it (for text laid along a path).</summary>
        public bool TryTableUvToProjectorOn(int projector, Vector2 tableUv, out Vector2 projectorUv)
        {
            projectorUv = default;
            if (projector < 0 || projector >= _outputs.Count || _outputs[projector] == null) return false;
            var o = _outputs[projector];
            projectorUv = ProjectionMath.TableUvToProjectorUv(o.Calibration, o.TableToProjector, tableUv);
            return true;
        }

        /// <summary>Which projector shows a table point and where in its frame. False if none does.</summary>
        public bool TryTableUvToProjector(Vector2 tableUv, out int projector, out Vector2 projectorUv)
        {
            for (int i = 0; i < _outputs.Count; i++)
            {
                var o = _outputs[i];
                if (o == null || !o.Calibration.KeepsTablePoint(tableUv)) continue;
                Vector2 p = ProjectionMath.TableUvToProjectorUv(o.Calibration, o.TableToProjector, tableUv);
                if (p.x < 0f || p.x > 1f || p.y < 0f || p.y > 1f) continue;
                projector = i;
                projectorUv = p;
                return true;
            }
            projector = -1;
            projectorUv = default;
            return false;
        }

        // EventSystem clicks/drags read the UI module's Point action: add the remapping processor to its bindings.
        private void HookUiPointer()
        {
            var module = FindFirstObjectByType<InputSystemUIInputModule>();
            var action = module != null && module.point != null ? module.point.action : null;
            if (action == null) return;
            var bindings = action.bindings;
            for (int i = 0; i < bindings.Count; i++)
            {
                if (bindings[i].isComposite || bindings[i].isPartOfComposite) continue;
                string processors = string.IsNullOrEmpty(bindings[i].processors)
                    ? ProjectedPointer.ProcessorName
                    : bindings[i].processors + "," + ProjectedPointer.ProcessorName;
                action.ApplyBindingOverride(i, new InputBinding { overrideProcessors = processors });
                _hookedPointerBindings.Add(i);
            }
            _hookedPointerAction = action;
        }

        private void UnhookUiPointer()
        {
            if (_hookedPointerAction != null)
                foreach (int i in _hookedPointerBindings) _hookedPointerAction.RemoveBindingOverride(i);
            _hookedPointerBindings.Clear();
            _hookedPointerAction = null;
        }

        private void OnValidate()
        {
            // Inspector edits in Play mode take effect immediately.
            if (Application.isPlaying && isActiveAndEnabled) MarkAllDirty();
        }

        /// <summary>
        /// Switch to another table setup: remember the choice and reload the scene, so the setup's play areas and
        /// projector calibration start fresh (games are only switched on or off at scene start, never mid-session).
        /// The choice beats the -tableSetup launch option for the rest of this run and is saved for the next launch.
        /// Unsaved calibration edits are dropped, so callers should save or discard first. Returns false if already active.
        /// </summary>
        public bool SwitchSetup(TableSetup setup)
        {
            if (setup == null || setup == ActiveSetup) return false;
            TableSetups.ChooseForSession(setup);
            TableSetups.WriteSavedChoice(Application.persistentDataPath, setup);
            Debug.Log($"[ProjectionOutputRig] Switching to setup '{setup.Id}': reloading the scene.", this);
            ReloadScene();
            return true;
        }

        private void ReloadScene()
        {
            var scene = gameObject.scene;
            if (scene.buildIndex >= 0)
            {
                SceneManager.LoadScene(scene.buildIndex);
                return;
            }
#if UNITY_EDITOR
            // Scene not enabled in Build Settings: load it by path (Editor only).
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(scene.path, new LoadSceneParameters(LoadSceneMode.Single));
#else
            Debug.LogError($"[ProjectionOutputRig] Scene '{scene.name}' is not in the build; restart to apply the new setup.", this);
#endif
        }

        /// <summary>Save the live projector calibration (with backup of the previous file). Returns false on failure.</summary>
        [ContextMenu("Save Calibration")]
        public bool SaveCalibration()
        {
            var store = Store;
            if (store.Current == null) store.Load();
            store.Current.projectors = projectors;
            bool ok = store.Save(store.Current);
            if (ok) Debug.Log($"[ProjectionOutputRig] Calibration saved to {store.SitePath}", this);
            return ok;
        }

        /// <summary>Discard unsaved changes: reload from disk and rebuild the outputs.</summary>
        [ContextMenu("Reload Calibration")]
        public void ReloadCalibration()
        {
            var store = Store;
            store.Load();
            ApplyCalibration(store.Current);
        }

        /// <summary>Roll back to a backup (see <see cref="TableCalibrationStore.ListBackups"/>) and rebuild the outputs.</summary>
        public bool RestoreBackup(string backupPath, out string error)
        {
            var store = Store;
            if (!store.TryRestoreBackup(backupPath, out error)) return false;
            ApplyCalibration(store.Current);
            return true;
        }

        /// <summary>Roll back to the calibration saved before the current one.</summary>
        [ContextMenu("Restore Previous Calibration")]
        public void RestorePreviousCalibration()
        {
            var backups = Store.ListBackups();
            if (backups.Count == 0) { Debug.LogWarning("[ProjectionOutputRig] No calibration backups yet.", this); return; }
            if (!RestoreBackup(backups[0], out string error))
                Debug.LogError($"[ProjectionOutputRig] Restore failed: {error}", this);
        }

#if UNITY_EDITOR
        [ContextMenu("Copy Saved Calibration To StreamingAssets")]
        private void CopySavedCalibrationToStreamingAssets()
        {
            if (Store.TryCopySiteToShipped(out string error))
                Debug.Log($"[ProjectionOutputRig] Copied to {Store.ShippedPath}; builds now ship with it.", this);
            else
                Debug.LogError($"[ProjectionOutputRig] Copy failed: {error}", this);
        }
#endif

        private TableSetup ResolveStartupSetup()
        {
            return TableSetups.Resolve(TableSetups.SessionChoice, System.Environment.GetCommandLineArgs(),
                TableSetups.ReadSavedChoice(Application.persistentDataPath), defaultSetup, out _setupSource);
        }

        private void ApplyCalibration(TableCalibrationFile file)
        {
            projectors = file.projectors;
            if (projectors == null || projectors.Count == 0)
                projectors = file.projectors = ActiveSetup.CreateDefaultProjectors();
            PrepareCircleOutputs();
            SensorCalibrationChanged?.Invoke();
            if (!isActiveAndEnabled || _tableTexture == null) return;
            // Projector count or displays may have changed: rebuild rather than patch.
            DestroyOutputs();
            CreateOutputs();
        }

        private void CreateOutputs()
        {
            var displays = new HashSet<int>();
            for (int i = 0; i < projectors.Count; i++)
            {
                CreateOutput(projectors[i], i, _outputLayer);
                displays.Add(Mathf.Clamp(projectors[i].displayIndex, 0, 7));
            }
            foreach (int d in displays) CreateBackdrop(d);
            if (TableSetups.IsCircle(ActiveSetup)) CreateCircleNdi();
            OutputsRebuilt?.Invoke();
        }

        private void DestroyOutputs()
        {
            ReleaseNdi();
            foreach (var o in _outputs)
                if (o != null) Destroy(o.gameObject);
            _outputs.Clear();
            foreach (var b in _backdrops)
                if (b != null) Destroy(b.gameObject);
            _backdrops.Clear();
        }

        // Clears a display to black under the projector frames, so letterbox bars never show stale pixels.
        private void CreateBackdrop(int display)
        {
            var go = new GameObject($"Backdrop (display {display})");
            go.transform.SetParent(transform, false);
            var cam = go.AddComponent<Camera>();
            cam.cullingMask = 0;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.depth = sourceCamera.depth + 0.5f;
            cam.targetDisplay = display;
            cam.allowHDR = false;
            cam.allowMSAA = false;
            _backdrops.Add(cam);
        }

        /// <summary>
        /// The canvas scales with screen size. Rendered into the square table image it would get the square's canvas size
        /// (narrower than a 16:10 screen's), so the outer strips of the game, visible in a flat window, fall off the table
        /// image and the projector shows a cropped, roughly 4:3 picture. With one projector, scale the canvas instead so
        /// the table image spans exactly the flat view's width at the projector's shape.
        /// </summary>
        private void MatchFlatView()
        {
            UsesFlatView = false;
            if (!matchFlatViewForSingleProjector || projectors == null || projectors.Count != 1) return;

            CanvasScaler scaler = null;
            foreach (var canvas in FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (!canvas.isRootCanvas || canvas.renderMode != RenderMode.ScreenSpaceCamera || canvas.worldCamera != sourceCamera) continue;
                scaler = canvas.GetComponent<CanvasScaler>();
                if (scaler != null) break;
            }
            // Same framing as the flat preview: the play area fit sets the scaler's Expand reference first.
            if (scaler != null && scaler.uiScaleMode == CanvasScaler.ScaleMode.ScaleWithScreenSize) CityTwin.UI.PlayAreaFit.EnsureOn(scaler)?.Apply();
            if (scaler == null || scaler.uiScaleMode != CanvasScaler.ScaleMode.ScaleWithScreenSize
)
            {
                Debug.LogWarning("[ProjectionOutputRig] No 'Scale With Screen Size' canvas on the source camera; the table image keeps the canvas's own scaling.", this);
                return;
            }

            float aspect = projectors[0].aspect > 0f ? projectors[0].aspect : 16f / 10f;
            Vector2 reference = scaler.referenceResolution;
            // CanvasScaler's own formula for a screen of this shape (size cancels out): canvas width in canvas units.
            float logWidth = Mathf.Log(aspect / reference.x, 2f), logHeight = Mathf.Log(1f / reference.y, 2f);
            float flatScale = scaler.screenMatchMode == CanvasScaler.ScreenMatchMode.Expand
                ? Mathf.Min(aspect / reference.x, 1f / reference.y) // Expand: the whole reference area always fits
                : scaler.screenMatchMode == CanvasScaler.ScreenMatchMode.Shrink
                    ? Mathf.Max(aspect / reference.x, 1f / reference.y)
                    : Mathf.Pow(2f, Mathf.Lerp(logWidth, logHeight, scaler.matchWidthOrHeight));
            float flatWidthUnits = aspect / flatScale;

            _flatViewScaler = scaler;
            _previousScaleMode = scaler.uiScaleMode;
            _previousScaleFactor = scaler.scaleFactor;
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = _tableTexture.width / flatWidthUnits;
            UsesFlatView = true;
            Debug.Log($"[ProjectionOutputRig] Table image matches the flat {aspect:F2} view: {flatWidthUnits:F0} canvas units across ({scaler.scaleFactor:F3} px per unit).", this);
        }

        private void RestoreCanvasScaler()
        {
            if (_flatViewScaler != null)
            {
                _flatViewScaler.uiScaleMode = _previousScaleMode;
                _flatViewScaler.scaleFactor = _previousScaleFactor;
            }
            _flatViewScaler = null;
            UsesFlatView = false;
        }

        // The circle setup always draws four square quadrants on the main window, packed into one square.
        // Corner pins from a saved calibration stay; the frames are what make the four screens one circle.
        private void PrepareCircleOutputs()
        {
            if (!TableSetups.IsCircle(ActiveSetup) || projectors == null) return;
            for (int i = 0; i < projectors.Count; i++)
            {
                var p = projectors[i];
                if (p == null) continue;
                p.displayIndex = 0;
                p.aspect = 1f;
                p.seamEnabled = false;
            }
            PackCircleOnMainScreen();
        }

        private void PackCircleOnMainScreen()
        {
            if (projectors == null || projectors.Count < 4) return;
            float width = Screen.width > 1 ? Screen.width : 16f;
            float height = Screen.height > 1 ? Screen.height : 9f;
            ProjectorCalibration.CirclePreviewCells(width, height, _circleCells);
            for (int i = 0; i < 4; i++)
            {
                if (projectors[i] == null) continue;
                projectors[i].viewport = _circleCells[i];
            }
        }

        private void CreateTableTexture()
        {
            int size = Mathf.Clamp(tableResolution, 256, 8192);
            // sRGB in a linear project so the table image is stored like the screen it replaces.
            _tableTexture = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default)
            {
                name = "Projection Table",
                // Each projector shows about half the table at its own (likely lower) resolution: mips avoid shimmer.
                useMipMap = true,
                autoGenerateMips = true,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4,
                wrapMode = TextureWrapMode.Clamp,
            };
            _tableTexture.Create();
        }

        private void RedirectSourceCamera(int outputLayer)
        {
            _previousTarget = sourceCamera.targetTexture;
            _previousCullingMask = sourceCamera.cullingMask;
            sourceCamera.targetTexture = _tableTexture;
            sourceCamera.cullingMask &= ~(1 << outputLayer); // never render the warp meshes back into the table
            _redirected = true;
        }

        private void CreateOutput(ProjectorCalibration calibration, int index, int layer)
        {
            ActivateDisplay(calibration.displayIndex);

            var go = new GameObject($"Projector {index} ({calibration.name})");
            go.layer = layer;
            go.transform.SetParent(transform, false);
            // Space the outputs apart so each camera only frames its own mesh.
            go.transform.localPosition = new Vector3(index * 10f, 0f, 0f);

            var output = go.AddComponent<ProjectorOutput>();
            output.Init(calibration, _tableTexture, warpShader, layer, sourceCamera.depth + 1f + index, meshResolution);
            output.Pattern = testPattern;
            _outputs.Add(output);
            if (!TableSetups.IsCircle(ActiveSetup)) CreateNdiSender(output, index);
        }

        // One NDI image of the four calibrated projector frames. The table texture is pre-warp, so it is not sent.
        // Each warp camera renders into its own texture (same path as the on-screen projector). Those four
        // textures are copied into the NDI frame. A quad composite stays black in the player: its shader is stripped.
        private void CreateCircleNdi()
        {
            if ((!SendsNdi && !sendToSpout) || _outputs.Count == 0) return;
            var resources = SendsNdi ? ResolveNdiResources() : null;
            var spout = sendToSpout ? ResolveSpoutResources() : null;
            if (SendsNdi && resources == null && !_loggedMissingNdiResources)
            {
                Debug.LogWarning("[ProjectionOutputRig] No Klak NDI resources; the circle isn't sent over NDI.", this);
                _loggedMissingNdiResources = true;
            }
            if (sendToSpout && spout == null)
                Debug.LogWarning("[ProjectionOutputRig] No Klak Spout resources; the circle isn't sent over Spout.", this);
            if (resources == null && spout == null) return;

            NdiFrameSize(ndiWidth, 1f, out int size, out _);
            int quadSize = Mathf.Max(16, size / 2);
            quadSize -= quadSize % 16;
            _circleComposite = CreateNdiTexture("NDI 4 Games", size, size);

            int count = Mathf.Min(4, _outputs.Count);
            for (int i = 0; i < count; i++)
            {
                var quadrant = CreateNdiTexture($"NDI quadrant {i}", quadSize, quadSize);
                _quadrantTextures.Add(quadrant);
                AttachCalibratedCamera(_outputs[i], quadrant, 10f + i);
            }

            var go = new GameObject("NDI 4 Games");
            go.transform.SetParent(transform, false);
            _ndiCameraObjects.Add(go); // released with the rest, whichever senders it carries
            // Start the copy before the sender's end-of-frame read, so the texture is filled first.
            StartCoroutine(PublishCircleNdi());
            if (resources != null)
            {
                var sender = go.AddComponent<NdiSender>();
                sender.enabled = false;
                sender.SetResources(resources);
                sender.captureMethod = CaptureMethod.Texture;
                sender.sourceTexture = _circleComposite;
                sender.keepAlpha = false;
                sender.ndiName = "4 Games";
                sender.enabled = true;
                _ndiSenders.Add(sender);
                SuspendOtherSenders(sender);
                Debug.Log($"[ProjectionOutputRig] NDI '4 Games' {size}x{size} (calibrated circle, four games).", this);
            }
            if (spout != null)
            {
                // Same frame over Spout: shared on the GPU with apps on this PC (Resolume), no network involved.
                var spoutSender = go.AddComponent<Klak.Spout.SpoutSender>();
                spoutSender.enabled = false;
                spoutSender.SetResources(spout);
                spoutSender.captureMethod = Klak.Spout.CaptureMethod.Texture;
                spoutSender.sourceTexture = _circleComposite;
                spoutSender.keepAlpha = false;
                spoutSender.spoutName = "4 Games";
                spoutSender.enabled = true;
                Debug.Log($"[ProjectionOutputRig] Spout '4 Games' {size}x{size} (calibrated circle, four games).", this);
            }
        }

        /// <summary>Set by the build/play-mode scene processor (Editor/SpoutResourcesInjector), which finds the package asset.</summary>
        public void SetSpoutResources(Klak.Spout.SpoutResources resources)
        {
            if (resources != null) spoutResources = resources;
        }

        private Klak.Spout.SpoutResources ResolveSpoutResources()
        {
            if (spoutResources != null) return spoutResources;
            foreach (var sender in FindObjectsByType<Klak.Spout.SpoutSender>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var resources = typeof(Klak.Spout.SpoutSender).GetField("_resources", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.GetValue(sender) as Klak.Spout.SpoutResources;
                if (resources == null) continue;
                spoutResources = resources;
                return resources;
            }
#if UNITY_EDITOR
            // Play mode in the Editor: the scene isn't always run through SpoutResourcesInjector, so load the package asset.
            spoutResources = UnityEditor.AssetDatabase.LoadAssetAtPath<Klak.Spout.SpoutResources>("Packages/jp.keijiro.klak.spout/Editor/SpoutResources.asset");
            if (spoutResources != null) return spoutResources;
#endif
            return null;
        }

        // The warp cameras render during the normal camera loop (after the mesh rebuild). This then packs
        // the four frames before Klak reads the NDI texture at the end of the frame.
        private System.Collections.IEnumerator PublishCircleNdi()
        {
            var wait = new WaitForEndOfFrame();
            while (_circleComposite != null)
            {
                yield return wait;
                CopyQuadrantsToCircle();
            }
        }

        private void CopyQuadrantsToCircle()
        {
            if (_circleComposite == null) return;
            int halfW = _circleComposite.width / 2;
            int halfH = _circleComposite.height / 2;
            var origins = new[]
            {
                new Vector2Int(0, 0),
                new Vector2Int(halfW, 0),
                new Vector2Int(0, halfH),
                new Vector2Int(halfW, halfH),
            };
            int count = Mathf.Min(4, _quadrantTextures.Count);
            for (int i = 0; i < count; i++)
            {
                var src = _quadrantTextures[i];
                if (src == null) continue;
                Graphics.CopyTexture(src, 0, 0, 0, 0, src.width, src.height,
                    _circleComposite, 0, 0, origins[i].x, origins[i].y);
            }
        }

        // Renders the projector's warp mesh (corner pin, mesh warp, seam) into a texture. Same view as the screen camera.
        private void AttachCalibratedCamera(ProjectorOutput output, RenderTexture target, float depth)
        {
            if (output == null || output.OutputCamera == null) return;
            var go = new GameObject($"NDI calibrated {output.Calibration.name}");
            go.transform.SetParent(output.transform, false);
            var cam = go.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = output.OutputCamera.orthographicSize;
            cam.nearClipPlane = output.OutputCamera.nearClipPlane;
            cam.farClipPlane = output.OutputCamera.farClipPlane;
            cam.cullingMask = output.OutputCamera.cullingMask;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.allowHDR = false;
            cam.allowMSAA = false;
            cam.useOcclusionCulling = false;
            cam.targetTexture = target;
            cam.depth = depth;
            _ndiCameraObjects.Add(go);
        }

        private RenderTexture CreateNdiTexture(string textureName, int width, int height)
        {
            var rt = new RenderTexture(width, height, 16, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default)
            {
                name = textureName,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };
            rt.Create();
            _ndiTextures.Add(rt);
            return rt;
        }

        // NDI output off: senders placed in the scene would still encode and stream every frame.
        private void StopSceneNdiSenders()
        {
            int stopped = 0;
            foreach (var sender in FindObjectsByType<NdiSender>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (sender == null || !sender.enabled) continue;
                sender.enabled = false;
                stopped++;
            }
            Debug.Log($"[ProjectionOutputRig] NDI output off{(stopped > 0 ? $" ({stopped} scene NDI sender(s) switched off)" : "")}; the circle goes out over Spout.", this);
        }

        private void SuspendOtherSenders(NdiSender keep)
        {
            foreach (var sender in FindObjectsByType<NdiSender>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (sender == null || sender == keep || !sender.enabled) continue;
                sender.enabled = false;
                _suspendedSenders.Add(sender);
            }
        }

        // Same view as the on-screen projector camera (same pose, ortho size, and layer), into a texture Klak can send.
        // The screen camera is left on the display so pointer mapping still uses window pixels.
        private void CreateNdiSender(ProjectorOutput output, int index)
        {
            if (!SendsNdi || output == null || output.OutputCamera == null) return;
            var resources = ResolveNdiResources();
            if (resources == null)
            {
                if (!_loggedMissingNdiResources)
                    Debug.LogWarning("[ProjectionOutputRig] No Klak NDI resources; projector images stay on screen only.", this);
                _loggedMissingNdiResources = true;
                return;
            }

            float aspect = output.Calibration.aspect > 0f ? output.Calibration.aspect : 16f / 10f;
            NdiFrameSize(ndiWidth, aspect, out int width, out int height);
            var rt = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default)
            {
                name = $"NDI {output.Calibration.name}",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };
            rt.Create();
            _ndiTextures.Add(rt);

            var go = new GameObject($"NDI {output.Calibration.name}");
            go.transform.SetParent(output.transform, false);
            var cam = go.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = output.OutputCamera.orthographicSize;
            cam.nearClipPlane = output.OutputCamera.nearClipPlane;
            cam.farClipPlane = output.OutputCamera.farClipPlane;
            cam.cullingMask = output.OutputCamera.cullingMask;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.allowHDR = false;
            cam.allowMSAA = false;
            cam.useOcclusionCulling = false;
            cam.targetTexture = rt;
            cam.depth = output.OutputCamera.depth;

            string sourceName = $"Projector {index + 1}";
            var sender = go.AddComponent<NdiSender>();
            sender.SetResources(resources);
            sender.captureMethod = CaptureMethod.Texture;
            sender.sourceTexture = rt;
            sender.keepAlpha = false;
            sender.ndiName = sourceName;
            _ndiSenders.Add(sender);
            Debug.Log($"[ProjectionOutputRig] NDI '{sourceName}' ({output.Calibration.name}) {width}x{height}.", this);
        }

        private void ReleaseNdi()
        {
            foreach (var sender in _ndiSenders)
            {
                if (sender == null) continue;
                var go = sender.gameObject;
                sender.enabled = false;
                if (go != null) Destroy(go);
            }
            _ndiSenders.Clear();
            foreach (var sender in _suspendedSenders)
                if (sender != null) sender.enabled = true;
            _suspendedSenders.Clear();
            foreach (var go in _ndiCameraObjects)
                if (go != null) Destroy(go);
            _ndiCameraObjects.Clear();
            _quadrantTextures.Clear();
            _circleComposite = null;
            foreach (var rt in _ndiTextures)
            {
                if (rt == null) continue;
                rt.Release();
                Destroy(rt);
            }
            _ndiTextures.Clear();
        }

        private NdiResources ResolveNdiResources()
        {
            if (ndiResources != null) return ndiResources;
            foreach (var sender in FindObjectsByType<NdiSender>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var resources = typeof(NdiSender).GetField("_resources", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.GetValue(sender) as NdiResources;
                if (resources == null) continue;
                ndiResources = resources;
                return resources;
            }
            return null;
        }

        /// <summary>KlakNDI frame size: width multiple of 16, height multiple of 8, as close as possible to <paramref name="aspect"/>.</summary>
        public static void NdiFrameSize(int requestedWidth, float aspect, out int width, out int height)
        {
            width = Mathf.Clamp(requestedWidth, 16, 3840);
            width -= width % 16;
            if (aspect <= 0f) aspect = 16f / 10f;
            height = Mathf.Max(8, Mathf.RoundToInt(width / aspect / 8f) * 8);
        }

        private static void ActivateDisplay(int index)
        {
            // Displays can only be activated once and never deactivated; in the Editor there is only one.
            if (index <= 0 || ActivatedDisplays.Contains(index) || index >= Display.displays.Length) return;
            Display.displays[index].Activate();
            ActivatedDisplays.Add(index);
        }
    }
}
