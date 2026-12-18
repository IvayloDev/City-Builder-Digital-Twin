using System.Collections.Generic;
using UnityEngine;
using CityTwin.Core;
using CityTwin.Input;
using CityTwin.Simulation;
using CityTwin.Config;
using CityTwin.UI;
using CityTwin.Audio;

namespace CityTwin.Core
{
    /// <summary>Wires TileTrackingManager and SimulationEngine for this instance. Subscribes to OSC and updates simulation. No statics.</summary>
    public class GameInstanceCoordinator : MonoBehaviour
    {
        [SerializeField] private SimulationEngine simulationEngine;
        // Resolved via GetComponent in Awake (interface, not Inspector-serializable).
        // TUIO is the default ITileSource; replay/mock/live sources can substitute without touching this class.
        private ITileSource tileTracking;
        [SerializeField] private GameConfigLoader configLoader;
        [SerializeField] private SessionTimer sessionTimer;
        [SerializeField] private BuildingSpawner buildingSpawner;
        [SerializeField] private GameInstanceRoot gameInstanceRoot;
        [Tooltip("Optional. If set and valid, simulation uses prefab-driven hub positions and population instead of config.")]
        [SerializeField] private HubRegistry hubRegistry;
        [Tooltip("Optional. Draws connection lines between buildings and hubs. Assign or auto-found in children.")]
        [SerializeField] private HubConnectionRenderer hubConnectionRenderer;
        [Tooltip("Tutorial controller; while it blocks tile edits, incoming tile updates are ignored. Auto-resolved.")]
        [SerializeField] private TutorialSequenceController tutorialSequence;
        [Tooltip("Dashboard used for over-budget feedback (budget readout blink). Auto-resolved.")]
        [SerializeField] private DashboardController dashboard;
        [Tooltip("Optional. Validates building overlap against buildings and hubs using visual radii.")]
        [SerializeField] private PlacementOverlapValidator placementOverlapValidator;
        [Tooltip("Optional. Manages randomized hub layout presets. Restart will pick a new random preset.")]
        [SerializeField] private HubLayoutManager hubLayoutManager;
        [Tooltip("Omit outer ring links: top (LT–RT), diagonal BL–TR, and diagonal TL–BR.")]
        [SerializeField] private bool excludeDefaultOuterHubLinks = true;
        [Tooltip("Optional. Start/language overlay. Restart will re-show it so the next session is a fresh start.")]
        [SerializeField] private StartScreenController startScreen;
        [Tooltip("Optional. End-of-session overlay. Restart will hide it.")]
        [SerializeField] private EndScreenController endScreen;
        [Tooltip("Optional. Inactivity popup. The debug Save persists its timeout into config.")]
        [SerializeField] private InactivityPopupController inactivityPopup;

        private readonly Dictionary<string, string> _oscToEngineTileId = new Dictionary<string, string>();
        private readonly HashSet<string> _overBudgetTiles = new HashSet<string>();
        // Last pose of each tile shown as over budget (by tile id), so it can still be placed once money frees up.
        private readonly Dictionary<string, TilePose> _overBudgetPoses = new Dictionary<string, TilePose>();
        // Tiles that sat on the table while the tutorial locked it (e.g. the language-select tile);
        // they must move before they count as a placement.
        private readonly Dictionary<string, Vector2> _parkedTilePositions = new Dictionary<string, Vector2>();
        // Stand-in pins showing physical tiles that lie on the table while it is locked (not yet counted).
        private readonly Dictionary<string, RectTransform> _parkedPins = new Dictionary<string, RectTransform>();
        // Every tile lying on the locked table (start screen, language tile, SKIP tile, tiles put down while the tutorial
        // talks): each counts as a building as soon as play starts, wherever it lies. Waiting for players to move them
        // left tiles on the table that silently did nothing for the whole round.
        private readonly Dictionary<string, TilePose> _parkedDuringTutorial = new Dictionary<string, TilePose>();
        private bool _tutorialCompleteHooked;
        private int _overBudgetCounter;

        [Header("Sound")]
        [Tooltip("A refused tile (on another building, or over budget) sounds only if it is still refused this long after it " +
                 "was put down: a tile moved by lifting it arrives as a new tile while its old spot still counts for the removal grace.")]
        [SerializeField, Range(0f, 2f)] private float refusalSoundDelay = 0.6f;
        private readonly HashSet<string> _refusalSounded = new HashSet<string>();   // tile ids already refused (one sound each)
        private readonly TileMoveWatch _moves = new TileMoveWatch();
        private readonly HashSet<string> _overlapSounded = new HashSet<string>();   // engine ids moved onto another building

        /// <summary>Current budget for this instance. Decremented when placing tiles.</summary>
        public int Budget { get; private set; }

        /// <summary>Fires whenever a tile is placed, moved, or removed (from any input source).</summary>
        public event System.Action OnTileActivity;

        private void Awake()
        {
            if (gameInstanceRoot == null) gameInstanceRoot = GetComponentInParent<GameInstanceRoot>(true) ?? GetComponent<GameInstanceRoot>();
            if (configLoader == null) configLoader = GetComponentInChildren<GameConfigLoader>(true);

            if (gameInstanceRoot != null && configLoader?.Config != null)
                gameInstanceRoot.ApplyOscConfig(configLoader.Config);

            if (simulationEngine == null) simulationEngine = GetComponentInChildren<SimulationEngine>(true);
            if (tileTracking == null) tileTracking = GetComponent<ITileSource>();
            if (sessionTimer == null) sessionTimer = GetComponentInChildren<SessionTimer>(true);
            if (hubLayoutManager == null) hubLayoutManager = GetComponentInChildren<HubLayoutManager>(true);
        }

        private void OnEnable()
        {
            if (buildingSpawner == null) buildingSpawner = GetComponentInChildren<BuildingSpawner>(true);
            if (placementOverlapValidator == null) placementOverlapValidator = GetComponentInChildren<PlacementOverlapValidator>(true);
            if (startScreen == null) startScreen = GetComponentInChildren<CityTwin.UI.StartScreenController>(true);
            if (endScreen == null) endScreen = GetComponentInChildren<CityTwin.UI.EndScreenController>(true);
            if (inactivityPopup == null) inactivityPopup = GetComponentInChildren<CityTwin.UI.InactivityPopupController>(true);
            if (configLoader != null)
            {
                configLoader.OnConfigLoaded += HandleConfigLoaded;
                if (configLoader.Config != null)
                    ApplyConfig(configLoader.Config);
            }
            if (tileTracking != null)
            {
                tileTracking.OnTileUpdated += OnTileUpdated;
                tileTracking.OnTileRemoved += OnTileRemoved;
            }
            if (hubConnectionRenderer == null) hubConnectionRenderer = GetComponentInChildren<HubConnectionRenderer>(true);
            if (hubConnectionRenderer != null)
                hubConnectionRenderer.OnRoadGeometryChanged += HandleRoadGeometryChanged;
            if (tutorialSequence == null) tutorialSequence = GetComponentInChildren<TutorialSequenceController>(true);
            if (dashboard == null) dashboard = GetComponentInChildren<DashboardController>(true);
            if (simulationEngine != null)
                simulationEngine.OnMetricsChanged += PushHubIndicators;
        }

        private void Start()
        {
            ApplyRegistryHubsToSimulation();
            // Only generate stops here if config is already loaded; otherwise ApplyConfig will do it.
            if (configLoader != null && configLoader.Config != null)
                GenerateTransitStops();
            placementOverlapValidator?.RefreshHubFootprints();
            simulationEngine?.RecalculateMetrics();

            LogStartupDiagnostics();
        }

        private void LogStartupDiagnostics()
        {
            if (buildingSpawner == null || buildingSpawner.ContentRoot == null)
                Debug.LogWarning("[Coordinator:Startup] ContentRoot is NULL - TUIO mapping will fail!");
            if (hubRegistry == null || !hubRegistry.IsValid)
                Debug.LogWarning("[Coordinator:Startup] HubRegistry is null or invalid - no scoring hubs!");
            if (configLoader?.Config?.Buildings == null)
                Debug.LogWarning("[Coordinator:Startup] No building catalog loaded!");
        }

        private void OnDisable()
        {
            if (_tutorialCompleteHooked && tutorialSequence != null) tutorialSequence.OnTutorialComplete -= CountTilesPutDownDuringTutorial;
            _tutorialCompleteHooked = false;
            if (hubConnectionRenderer != null)
                hubConnectionRenderer.OnRoadGeometryChanged -= HandleRoadGeometryChanged;
            if (configLoader != null)
                configLoader.OnConfigLoaded -= HandleConfigLoaded;
            if (tileTracking != null)
            {
                tileTracking.OnTileUpdated -= OnTileUpdated;
                tileTracking.OnTileRemoved -= OnTileRemoved;
            }
            if (simulationEngine != null)
                simulationEngine.OnMetricsChanged -= PushHubIndicators;
        }

        private void HandleConfigLoaded(GameConfig cfg)
        {
            if (cfg == null) return;
            ApplyConfig(cfg);
            gameInstanceRoot?.ApplyOscConfig(cfg);
        }

        private void ApplyConfig(GameConfig cfg)
        {
            if (cfg == null) return;

            Budget = cfg.Budget?.startingBudget ?? 1000;
            simulationEngine?.SetBuildingCatalog(new List<BuildingDefinition>(cfg.Buildings ?? System.Array.Empty<BuildingDefinition>()));
            buildingSpawner?.InitDebugHaloScales(cfg.Buildings,
                cfg.Scoring != null ? cfg.Scoring.haloMultiplierMaster : 1f,
                cfg.Scoring != null ? cfg.Scoring.haloMultiplierSmall : 1f,
                cfg.Scoring != null ? cfg.Scoring.haloMultiplierMedium : 1f,
                cfg.Scoring != null ? cfg.Scoring.haloMultiplierLarge : 1f);
            buildingSpawner?.SetTileScale(cfg.Scoring != null ? cfg.Scoring.tileScale : 1f);
            if (cfg.Scoring != null)
                buildingSpawner?.SetMarkerLook(cfg.Scoring.markerColourOnly, cfg.Scoring.markerScaleSmall,
                    cfg.Scoring.markerScaleMedium, cfg.Scoring.markerScaleLarge, cfg.Scoring.colourDotScale, cfg.Scoring.haloIntensity);

            simulationEngine?.SetConfig(cfg.Scoring, cfg.Accessibility);

            hubConnectionRenderer?.SetConnectionRemoval(
                cfg.Accessibility != null ? cfg.Accessibility.connectionRemovalRate : 0f,
                cfg.Accessibility != null ? cfg.Accessibility.connectionRemovalSeed : 4321);

            if (simulationEngine != null && buildingSpawner != null)
            {
                // Reach = the halo as you see it on the table (tile scale and the shader's visible disc included).
                simulationEngine.HaloRadiusResolver = (buildingId) =>
                {
                    if (buildingSpawner.TryGetVisibleHaloRadius(buildingId, out float r))
                        return r;
                    return 0f;
                };
            }

            if (cfg.Map != null && cfg.Map.nodes != null && cfg.Map.nodes.Length > 0)
                BuildTransitGraphFromConfig(cfg.Map);
            else
                BuildDefaultTransitGraphIfNeeded();

            ApplyRegistryHubsToSimulation();
            GenerateTransitStops();
            placementOverlapValidator?.RefreshHubFootprints();

            if (sessionTimer != null)
            {
                sessionTimer.SetFromConfig(cfg);
                sessionTimer.Stop();
            }
        }

        /// <summary>While the start screen is up: a tile at this pose picks the language it sits on. Returns true if one was picked.</summary>
        public bool TryPickLanguage(TilePose pose) => startScreen != null && startScreen.TryPickLanguage(pose);

        /// <summary>
        /// Process a tile update through the same path used by OSC/TUIO.
        /// Returns true only when the tile is tracked by the coordinator after processing
        /// (e.g. placement succeeded and budget allowed, or an existing tile was updated).
        /// </summary>
        public bool TryProcessTileUpdate(TilePose pose, out string engineTileId)
        {
            engineTileId = null;
            if (string.IsNullOrEmpty(pose.TileId))
                return false;

            // Physical tiles reach the start screen through TileTrackingManager; tiles placed here (mouse
            // tester, palette) must pick a language the same way.
            startScreen?.TryPickLanguage(pose);

            OnTileUpdated(pose);
            return _oscToEngineTileId.TryGetValue(pose.TileId, out engineTileId);
        }

        /// <summary>
        /// Remove a tracked tile through the same path used by OSC/TUIO alive messages.
        /// Returns true when a tracked tile id existed and was removed.
        /// </summary>
        public bool TryProcessTileRemoval(string tileId)
        {
            if (string.IsNullOrEmpty(tileId))
                return false;
            // A tile lifted while the table was locked: forget where it was parked and drop its stand-in.
            _parkedTilePositions.Remove(tileId);
            _parkedDuringTutorial.Remove(tileId);
            DropParkedPin(tileId);
            _refusalSounded.Remove(tileId);
            bool existed = _oscToEngineTileId.ContainsKey(tileId);
            if (!existed)
                return false;

            OnTileRemoved(tileId);
            return true;
        }

        /// <summary>
        /// Local per-instance restart. Clears all placed tiles, resets budget, picks a random
        /// hub layout, rebuilds the transit graph, and restarts the session timer.
        /// Does NOT reload the scene — other game instances are unaffected.
        /// </summary>
        public void RestartGame()
        {
            buildingSpawner?.ClearAll();
            simulationEngine?.ClearAllTiles();
            placementOverlapValidator?.ClearAllTiles();
            tileTracking?.ClearSessions();
            _oscToEngineTileId.Clear();
            _overBudgetTiles.Clear();
            _overBudgetPoses.Clear();
            _refusalSounded.Clear();
            _overlapSounded.Clear();
            _moves.Clear();
            _parkedTilePositions.Clear();
            _parkedDuringTutorial.Clear();
            foreach (var pin in _parkedPins.Values) if (pin != null) Destroy(pin.gameObject);
            _parkedPins.Clear();

            if (configLoader?.Config != null)
                Budget = configLoader.Config.Budget?.startingBudget ?? 1000;

            hubLayoutManager?.PickPresetForRound();

            ApplyRegistryHubsToSimulation();
            GenerateTransitStops();
            placementOverlapValidator?.RefreshHubFootprints();
            simulationEngine?.RecalculateMetrics();

            sessionTimer?.Stop();
            endScreen?.Hide();
            startScreen?.ShowStartScreen();
        }

        /// <summary>
        /// Rebuild the road network + stops from the CURRENT hub positions and refresh all
        /// tile connections/metrics. Use after moving cities (hubs) — including live in play
        /// mode via the component context menu — without restarting the round.
        /// </summary>
        [ContextMenu("Regenerate Road Network")]
        public void RegenerateRoadNetworkDebug()
        {
            ApplyRegistryHubsToSimulation();
            GenerateTransitStops();
            simulationEngine?.RefreshAllTileConnections();
            simulationEngine?.RecalculateMetrics();
        }

        // ── Debug / playtest setters (used by the secret menu, MouseBuildingTester) ──

        /// <summary>Debug/playtest: starting budget a new round begins with (this is what Save persists).
        /// Also tops the current budget up to it so the value can be tested immediately. Decoupled from the
        /// live, spent-down budget so saving never captures a half-spent amount.</summary>
        public void SetStartingBudgetDebug(int amount)
        {
            amount = Mathf.Max(0, amount);
            var cfg = configLoader != null ? configLoader.Config : null;
            if (cfg != null && cfg.Budget != null) cfg.Budget.startingBudget = amount;
            Budget = amount;
            RetryOverBudgetTiles();
        }

        /// <summary>Starting budget from config (stable; not the live spent-down budget).</summary>
        public int DebugStartingBudget => configLoader != null && configLoader.Config != null && configLoader.Config.Budget != null
            ? configLoader.Config.Budget.startingBudget : 0;

        /// <summary>Debug/playtest: seconds left on the current countdown.</summary>
        public void SetTimeRemainingDebug(float seconds)
        {
            sessionTimer?.SetRemainingSeconds(seconds);
        }

        /// <summary>Debug/playtest: session length in seconds (resets the current countdown).</summary>
        public void SetSessionLengthDebug(int seconds)
        {
            sessionTimer?.SetGameplaySeconds(seconds);
        }

        /// <summary>Debug/playtest: reseed the bus-stop layout (jitter + which stops the removal rate
        /// drops) and regenerate live. Each seed gives a different but repeatable pattern.</summary>
        public void SetBusStopSeedDebug(int seed)
        {
            if (configLoader != null && configLoader.Config != null && configLoader.Config.Stops != null)
                configLoader.Config.Stops.seed = seed;
            GenerateTransitStops();
            simulationEngine?.RefreshAllTileConnections();
        }

        /// <summary>Debug/playtest: fraction of generated bus stops randomly removed (0 = keep all).
        /// Regenerates stops live; deterministic per seed, so the same rate always drops the same stops.</summary>
        public void SetBusStopRemovalDebug(float removalRate)
        {
            if (configLoader != null && configLoader.Config != null && configLoader.Config.Stops != null)
                configLoader.Config.Stops.removalRate = Mathf.Clamp01(removalRate);
            GenerateTransitStops();
            // Same cache-refresh rule as the spacing slider: tiles hold stop indices into the old list.
            simulationEngine?.RefreshAllTileConnections();
        }

        /// <summary>Debug/playtest: fraction of per-building connection lines randomly hidden to de-clutter
        /// a dense network (visual only; scoring/connectivity unaffected). Stable per seed. Edits config in
        /// place so Save config persists it.</summary>
        public void SetConnectionRemovalDebug(float rate)
        {
            float clamped = Mathf.Clamp01(rate);
            if (configLoader != null && configLoader.Config != null && configLoader.Config.Accessibility != null)
                configLoader.Config.Accessibility.connectionRemovalRate = clamped;
            int seed = configLoader != null && configLoader.Config != null && configLoader.Config.Accessibility != null
                ? configLoader.Config.Accessibility.connectionRemovalSeed : 4321;
            hubConnectionRenderer?.SetConnectionRemoval(clamped, seed);
        }

        /// <summary>Debug/playtest: change bus-stop spacing (lower = denser) and regenerate stops live.
        /// Density relates to road length: stop count is roughly road length / spacing.</summary>
        public void SetBusStopDensityDebug(float spacing)
        {
            if (configLoader != null && configLoader.Config != null && configLoader.Config.Stops != null)
                configLoader.Config.Stops.spacing = Mathf.Max(1f, spacing);
            GenerateTransitStops();
            // Placed tiles cache stop indices into the previous stops list; refresh them before
            // recalc, otherwise RecalculateMetrics indexes a resized list and throws.
            simulationEngine?.RefreshAllTileConnections();
        }

        /// <summary>Debug/playtest readouts for the secret menu.</summary>
        public float DebugTimeRemaining => sessionTimer != null ? sessionTimer.RemainingSeconds : 0f;
        public int DebugSessionLength => sessionTimer != null ? sessionTimer.GameplaySeconds : 0;

        /// <summary>Debug/playtest: sync live tweaks into the loaded config and write it to game_config.json.
        /// Persists scoring/accessibility (from the engine), session length, inactivity timeout, and per-size
        /// halo multipliers; starting budget, stop spacing, end-message bands, and building scores are already
        /// edited into the config in place. Returns true on success.</summary>
        public bool SaveConfigDebug()
        {
            var cfg = configLoader != null ? configLoader.Config : null;
            if (cfg == null)
            {
                Debug.LogWarning("[Coordinator] SaveConfigDebug: no config loaded.");
                return false;
            }

            SyncLiveToConfig();
            return configLoader.SaveToFile();
        }

        /// <summary>Debug/playtest: export the current (live-synced) config as a JSON string for download.</summary>
        public string ExportConfigDebug()
        {
            if (configLoader == null || configLoader.Config == null) return null;
            SyncLiveToConfig();
            return configLoader.ExportToJson();
        }

        /// <summary>Debug/playtest: load game_config.default.json and apply it live. Not saved until Save config.</summary>
        public bool RestoreDefaultsDebug()
        {
            string json = configLoader != null ? configLoader.ReadDefaultsJson() : null;
            return !string.IsNullOrEmpty(json) && configLoader.ImportFromJson(json);
        }

        /// <summary>Debug/playtest: import a config JSON string and apply it live (rebuilds via OnConfigLoaded).</summary>
        public bool ImportConfigDebug(string json)
        {
            return configLoader != null && configLoader.ImportFromJson(json);
        }

        /// <summary>Copy live tweaks (engine scoring/accessibility, session length, inactivity timeout, halo
        /// multipliers) into the loaded config in place. Starting budget, stop spacing, end-message bands and
        /// building scores are already edited into the config directly elsewhere.</summary>
        private void SyncLiveToConfig()
        {
            var cfg = configLoader != null ? configLoader.Config : null;
            if (cfg == null) return;
            simulationEngine?.WriteTunablesToConfig(cfg.Scoring, cfg.Accessibility);
            if (cfg.Session != null && sessionTimer != null) cfg.Session.gameplaySeconds = sessionTimer.GameplaySeconds;
            if (cfg.Inactivity != null && inactivityPopup != null) cfg.Inactivity.timeoutSeconds = inactivityPopup.TimeoutSeconds;
            if (buildingSpawner != null && cfg.Scoring != null)
            {
                cfg.Scoring.haloMultiplierMaster = buildingSpawner.GetDebugHaloMasterScale();
                cfg.Scoring.haloMultiplierSmall = buildingSpawner.GetDebugHaloScaleForSize(BuildingSpawner.HaloSizeSmall);
                cfg.Scoring.haloMultiplierMedium = buildingSpawner.GetDebugHaloScaleForSize(BuildingSpawner.HaloSizeMedium);
                cfg.Scoring.haloMultiplierLarge = buildingSpawner.GetDebugHaloScaleForSize(BuildingSpawner.HaloSizeLarge);
                cfg.Scoring.tileScale = buildingSpawner.TileScale;
                cfg.Scoring.markerColourOnly = buildingSpawner.MarkerColourOnly;
                cfg.Scoring.markerScaleSmall = buildingSpawner.GetMarkerScaleForSize(BuildingSpawner.HaloSizeSmall);
                cfg.Scoring.markerScaleMedium = buildingSpawner.GetMarkerScaleForSize(BuildingSpawner.HaloSizeMedium);
                cfg.Scoring.markerScaleLarge = buildingSpawner.GetMarkerScaleForSize(BuildingSpawner.HaloSizeLarge);
                cfg.Scoring.colourDotScale = buildingSpawner.ColourDotScale;
                cfg.Scoring.haloIntensity = buildingSpawner.HaloIntensity;
            }
        }

        /// <summary>Debug/playtest: cosmetic scale for placed building tiles. Applied live; persisted by Save.</summary>
        public void SetTileScaleDebug(float scale)
        {
            buildingSpawner?.SetTileScale(scale);
            // The reach follows the drawn halo, which the tile scale sizes: reconnect everything.
            simulationEngine?.RefreshAllTileConnections();
            simulationEngine?.RecalculateMetrics();
            var cfg = configLoader != null ? configLoader.Config : null;
            if (cfg != null && cfg.Scoring != null && buildingSpawner != null)
                cfg.Scoring.tileScale = buildingSpawner.TileScale;
        }

        /// <summary>Current tile visual scale (from the spawner).</summary>
        public float DebugTileScale => buildingSpawner != null ? buildingSpawner.TileScale : 1f;

        private void ApplyRegistryHubsToSimulation()
        {
            if (simulationEngine == null) return;
            if (hubRegistry == null) hubRegistry = GetComponentInChildren<HubRegistry>(true);
            if (hubRegistry == null) return;

            hubRegistry.FetchHubs();

            var hubs = new List<(Vector2 position, float population)>();
            var hubIds = new List<string>();
            if (hubRegistry.IsValid && hubRegistry.Hubs.Count > 0)
            {
                foreach (var h in hubRegistry.Hubs)
                {
                    hubIds.Add(h.HubId);
                    Vector2 hubPos = buildingSpawner != null
                        ? buildingSpawner.WorldToContentLocal(h.transform.position)
                        : h.Position2D;
                    hubs.Add((hubPos, h.Population));
                }
            }

            simulationEngine.SetScoringHubs(hubs);

            if (hubs.Count >= 2)
                RebuildTransitGraphFromHubs(hubs, hubIds.Count == hubs.Count ? hubIds : null);
        }

        /// <summary>
        /// Build a transit graph using the actual hub positions in content-local space.
        /// Each hub connects to its k nearest neighbors (k=3), matching the HTML editor logic.
        /// Edges are undirected and deduplicated.
        /// </summary>
        private void RebuildTransitGraphFromHubs(List<(Vector2 position, float population)> hubs, List<string> hubIds = null)
        {
            if (simulationEngine == null || hubs.Count < 2) return;

            var graph = new TransitGraph();
            for (int i = 0; i < hubs.Count; i++)
                graph.AddNode(hubs[i].position, hubs[i].population);

            // A layout that lists its own roads uses exactly those.
            var preset = hubLayoutManager != null ? hubLayoutManager.ActivePreset : null;
            if (preset != null && preset.HasExplicitLinks && hubIds != null)
            {
                int added = 0;
                foreach (var link in preset.HubLinks)
                {
                    if (!HubLayoutPreset.TryParseLink(link, out string idA, out string idB)) continue;
                    int a = hubIds.IndexOf(idA), b = hubIds.IndexOf(idB);
                    if (a < 0 || b < 0)
                    {
                        Debug.LogWarning($"[GameInstanceCoordinator] {preset.name}: hub link '{link}' names a hub that is not in the layout.");
                        continue;
                    }
                    float d = Vector2.Distance(hubs[a].position, hubs[b].position);
                    graph.AddEdge(a, b, d);
                    graph.AddEdge(b, a, d);
                    added++;
                }
                if (added > 0)
                {
                    simulationEngine.SetTransitGraph(graph);
                    return;
                }
                graph = new TransitGraph();
                for (int i = 0; i < hubs.Count; i++)
                    graph.AddNode(hubs[i].position, hubs[i].population);
            }

            const int k = 3;
            var edgeSet = new HashSet<long>();
            var excluded = excludeDefaultOuterHubLinks ? BuildDefaultExcludedHubEdges(hubs) : null;

            for (int i = 0; i < hubs.Count; i++)
            {
                // Sort all other hubs by distance
                var nearest = new List<(int index, float dist)>();
                for (int j = 0; j < hubs.Count; j++)
                {
                    if (j == i) continue;
                    nearest.Add((j, Vector2.Distance(hubs[i].position, hubs[j].position)));
                }
                nearest.Sort((a, b) => a.dist.CompareTo(b.dist));

                int keep = Mathf.Min(k, nearest.Count);
                for (int n = 0; n < keep; n++)
                {
                    int a = i;
                    int b = nearest[n].index;
                    if (IsExcludedHubEdge(a, b, excluded)) continue;

                    int lo = Mathf.Min(a, b);
                    int hi = Mathf.Max(a, b);
                    long key = ((long)lo << 32) | (uint)hi;
                    if (!edgeSet.Add(key)) continue;

                    float dist = nearest[n].dist;
                    graph.AddEdge(a, b, dist);
                    graph.AddEdge(b, a, dist);
                }
            }

            simulationEngine.SetTransitGraph(graph);
        }

        /// <summary>Corner hubs by mean X/Y split: LT, LB, RT, RB.</summary>
        private static (int lt, int lb, int rt, int rb) FindCornerHubIndices(
            IReadOnlyList<(Vector2 position, float population)> hubs)
        {
            if (hubs == null || hubs.Count < 2) return (-1, -1, -1, -1);

            float centerX = 0f;
            for (int i = 0; i < hubs.Count; i++)
                centerX += hubs[i].position.x;
            centerX /= hubs.Count;

            int lt = -1, lb = -1, rt = -1, rb = -1;
            float ltY = float.NegativeInfinity, lbY = float.PositiveInfinity;
            float rtY = float.NegativeInfinity, rbY = float.PositiveInfinity;

            for (int i = 0; i < hubs.Count; i++)
            {
                var p = hubs[i].position;
                if (p.x < centerX)
                {
                    if (p.y > ltY) { ltY = p.y; lt = i; }
                    if (p.y < lbY) { lbY = p.y; lb = i; }
                }
                else
                {
                    if (p.y > rtY) { rtY = p.y; rt = i; }
                    if (p.y < rbY) { rbY = p.y; rb = i; }
                }
            }

            return (lt, lb, rt, rb);
        }

        private static HashSet<long> BuildDefaultExcludedHubEdges(
            IReadOnlyList<(Vector2 position, float population)> hubs)
        {
            var excluded = new HashSet<long>();
            var (lt, lb, rt, rb) = FindCornerHubIndices(hubs);
            AddExcludedHubEdge(excluded, lt, rt); // top chord
            AddExcludedHubEdge(excluded, lb, rt); // BL → TR diagonal
            AddExcludedHubEdge(excluded, lt, rb); // TL → BR diagonal
            return excluded;
        }

        private static void AddExcludedHubEdge(HashSet<long> excluded, int a, int b)
        {
            if (excluded == null || a < 0 || b < 0 || a == b) return;
            int lo = Mathf.Min(a, b);
            int hi = Mathf.Max(a, b);
            excluded.Add(((long)lo << 32) | (uint)hi);
        }

        private static bool IsExcludedHubEdge(int a, int b, HashSet<long> excluded)
        {
            if (excluded == null || excluded.Count == 0) return false;
            int lo = Mathf.Min(a, b);
            int hi = Mathf.Max(a, b);
            return excluded.Contains(((long)lo << 32) | (uint)hi);
        }

        /// <summary>Generate transit stops along road edges using config values.</summary>
        private void GenerateTransitStops()
        {
            if (simulationEngine == null)
            {
                Debug.LogWarning("[Coordinator:Stops] simulationEngine is NULL — cannot generate stops.");
                return;
            }
            var graph = simulationEngine.TransitGraph;
            if (graph == null)
            {
                Debug.LogWarning("[Coordinator:Stops] TransitGraph is NULL — cannot generate stops.");
                return;
            }

            var stopsConfig = configLoader?.Config?.Stops;
            float spacing = stopsConfig?.spacing ?? 60f;
            float minNodeDist = stopsConfig?.minDistanceFromNode ?? 30f;
            float minStopDist = stopsConfig?.minDistanceBetweenStops ?? 30f;
            float jitter = stopsConfig?.spacingJitter ?? 0.25f;
            float removal = stopsConfig?.removalRate ?? 0.30f;
            int seed = stopsConfig?.seed ?? 1234;

            graph.GenerateStops(spacing, minNodeDist, minStopDist, jitter, removal, seed);

            // Extensions beyond the hubs live in the renderer (visual, hand-editable polylines);
            // sprinkle stops along them too so the whole drawn network is serviced, not just
            // the hub-to-hub cores. Entry node = the hub the extension hangs off.
            if (hubConnectionRenderer != null)
            {
                hubConnectionRenderer.GetHubLineSnapshots(_lineSnapshotScratch);
                foreach (var s in _lineSnapshotScratch)
                {
                    int pairSeed = seed + s.HubMin * 131 + s.HubMax * 17;

                    _extPathScratch.Clear();
                    _extPathScratch.Add(s.EndMin);
                    if (s.WpExtMin != null) _extPathScratch.AddRange(s.WpExtMin);
                    _extPathScratch.Add(s.HubMinPos);
                    graph.GenerateStopsAlongPath(_extPathScratch, s.HubMin,
                        spacing, minNodeDist, minStopDist, jitter, removal, pairSeed + 1);

                    _extPathScratch.Clear();
                    _extPathScratch.Add(s.HubMaxPos);
                    if (s.WpExtMax != null) _extPathScratch.AddRange(s.WpExtMax);
                    _extPathScratch.Add(s.EndMax);
                    graph.GenerateStopsAlongPath(_extPathScratch, s.HubMax,
                        spacing, minNodeDist, minStopDist, jitter, removal, pairSeed + 2);
                }
            }
        }

        private readonly List<HubConnectionRenderer.HubLineSnapshot> _lineSnapshotScratch =
            new List<HubConnectionRenderer.HubLineSnapshot>();
        private readonly List<Vector2> _extPathScratch = new List<Vector2>();

        /// <summary>
        /// Road geometry (extensions/bends/endpoints) changed in the renderer — regenerate stops
        /// so they cover the new layout, and refresh tile connections that cache stop indices.
        /// </summary>
        private void HandleRoadGeometryChanged()
        {
            if (configLoader == null || configLoader.Config == null) return;
            GenerateTransitStops();
            simulationEngine?.RefreshAllTileConnections();
        }

        private static int IndexOfHub(IReadOnlyList<ResidentialHubMono> list, ResidentialHubMono hub)
        {
            for (int i = 0; i < list.Count; i++)
                if (list[i] == hub) return i;
            return -1;
        }

        /// <summary>Build transit graph from config map (nodes + edges). Node positions are treated as content root local space.</summary>
        private void BuildTransitGraphFromConfig(GameConfig.MapData map)
        {
            if (simulationEngine == null || map.nodes == null || map.nodes.Length == 0) return;
            var graph = new TransitGraph();
            for (int i = 0; i < map.nodes.Length; i++)
            {
                var n = map.nodes[i];
                Vector2 nodePos = new Vector2(n.x, n.y);
                graph.AddNode(nodePos, n.population > 0 ? n.population : 50000f);
            }
            if (map.edges != null)
            {
                for (int i = 0; i < map.edges.Length; i++)
                {
                    var e = map.edges[i];
                    if (e.from >= 0 && e.from < map.nodes.Length && e.to >= 0 && e.to < map.nodes.Length)
                    {
                        float len = e.length > 0 ? e.length : Vector2.Distance(graph.GetNode(e.from).Position, graph.GetNode(e.to).Position);
                        graph.AddEdge(e.from, e.to, len);
                    }
                }
            }
            simulationEngine.SetTransitGraph(graph);
            if (map.obstacles != null && map.obstacles.Length > 0)
            {
                var obstacles = new List<(Vector2 center, float radius)>();
                foreach (var o in map.obstacles)
                    obstacles.Add((new Vector2(o.x, o.y), Mathf.Max(0.1f, o.radius)));
                simulationEngine.SetObstacles(obstacles);
            }
        }

        /// <summary>Build a simple default hub+road layout when no map config is provided. Uses content root local space (center-origin).</summary>
        private void BuildDefaultTransitGraphIfNeeded()
        {
            if (simulationEngine == null) return;
            var graph = new TransitGraph();
            float half = 90f;
            graph.AddNode(new Vector2(-half, -half), 50000f);
            graph.AddNode(new Vector2( half, -half), 50000f);
            graph.AddNode(new Vector2( half,  half), 50000f);
            graph.AddNode(new Vector2(-half,  half), 50000f);
            float len = Vector2.Distance(graph.GetNode(0).Position, graph.GetNode(1).Position);
            graph.AddEdge(0, 1, len);
            graph.AddEdge(1, 2, len);
            graph.AddEdge(2, 3, len);
            graph.AddEdge(3, 0, len);
            graph.AddEdge(0, 2, len * 1.4f);
            graph.AddEdge(1, 3, len * 1.4f);
            simulationEngine.SetTransitGraph(graph);
        }

        [Tooltip("Scale TUIO 0-1 coordinates to simulation space (default graph uses 0-300).")]
        [SerializeField] private float tableScale = 300f;

        private void OnTileUpdated(TilePose pose)
        {
            OnTileActivity?.Invoke();
            // While the tutorial locks the table (start screen, guided steps after the first tile),
            // updates are ignored — but remember where each tile sat, so the language-select tile
            // doesn't instantly turn into a building the moment the placement gate opens.
            if (TrySkipTutorialWith(pose)) return;
            if (tutorialSequence != null && tutorialSequence.TileEditsBlocked)
            {
                // Already a building (the tutorial's first tile): it stays where it is until the table opens. Parking
                // it would add a stand-in pin next to the building on every jitter or drag (a "ghost" pin).
                if (_oscToEngineTileId.ContainsKey(pose.TileId)) return;
                _parkedTilePositions[pose.TileId] = pose.Position;
                ParkUntilPlay(pose);
                ShowParkedPin(pose);
                return;
            }
            // A tile parked on the table before the gate opened only counts once the player actually
            // moves it; placing a fresh tile works immediately. Same action either way.
            if (_parkedTilePositions.TryGetValue(pose.TileId, out Vector2 parkedAt))
            {
                const float moveThreshold = 0.02f; // normalized TUIO units (~2% of the table)
                if ((pose.Position - parkedAt).sqrMagnitude < moveThreshold * moveThreshold) return;
                _parkedTilePositions.Remove(pose.TileId);
            }
            _parkedDuringTutorial.Remove(pose.TileId);
            DropParkedPin(pose.TileId);
            if (simulationEngine == null) { Debug.LogWarning("[Coordinator] simulationEngine is null, skipping."); return; }
            placementOverlapValidator?.RefreshHubFootprints();

            Vector2 simPos = buildingSpawner != null
                ? buildingSpawner.TuioToLocalPosition(pose.Position)
                : pose.Position * tableScale;
            var simPose = new TilePose(simPos, pose.Rotation, pose.BuildingId, pose.SourceId, pose.TileId);

            if (_oscToEngineTileId.TryGetValue(pose.TileId, out string engineId))
            {
                if (_overBudgetTiles.Contains(engineId))
                {
                    _overBudgetPoses[pose.TileId] = pose;
                    buildingSpawner?.MoveBuilding(pose, engineId);
                    return;
                }

                buildingSpawner?.MoveBuilding(pose, engineId);
                float radius = placementOverlapValidator != null
                    ? placementOverlapValidator.ResolveRadiusForTile(engineId, simPose.BuildingId)
                    : 24f;
                bool overlaps = placementOverlapValidator != null &&
                                placementOverlapValidator.IsOverlapping(engineId, simPose.Position, radius);

                simulationEngine.UpdateTilePosition(engineId, simPose.Position, simPose.Rotation, overlaps);
                bool connected = simulationEngine.IsTileConnected(engineId);

                placementOverlapValidator?.UpsertTile(engineId, simPose.Position, radius, overlaps);
                placementOverlapValidator?.SetTileVisualInvalid(engineId, overlaps);
                UpdateMarkerConnectionState(engineId, overlaps);
                // Not while the table is being cleared: lifting a tile often drags it a little.
                if (_moves.Moved(engineId, pose.Position, Time.unscaledTime) && !overlaps && (endScreen == null || !endScreen.IsVisible))
                    GameAudio.TileMoved();
                if (!overlaps) _overlapSounded.Remove(engineId);
                else if (_overlapSounded.Add(engineId)) GameAudio.Forbidden(); // slid onto another building
                return;
            }

            int price = 0;
            if (configLoader?.Config?.Buildings != null)
            {
                foreach (var b in configLoader.Config.Buildings)
                {
                    if (b.Id == pose.BuildingId) { price = b.Price; break; }
                }
            }
            float candidateRadius = placementOverlapValidator != null
                ? placementOverlapValidator.ResolveRadiusForBuilding(simPose.BuildingId)
                : 24f;
            bool initialOverlap = placementOverlapValidator != null &&
                placementOverlapValidator.IsOverlapping(null, simPose.Position, candidateRadius);

            if (initialOverlap)
            {
                QueueRefusalSound(pose.TileId, false);
                return;
            }
            if (price > 0 && Budget < price)
            {
                Debug.LogWarning($"[Coordinator:NewTile] OVER BUDGET — need {price}, have {Budget}. Spawning visual-only marker.");
                string overBudgetId = $"ob:{pose.TileId}:{++_overBudgetCounter}";
                _oscToEngineTileId[pose.TileId] = overBudgetId;
                _overBudgetTiles.Add(overBudgetId);
                _overBudgetPoses[pose.TileId] = pose;
                buildingSpawner?.SpawnBuilding(pose, overBudgetId);
                buildingSpawner?.SetMarkerOverBudget(overBudgetId, true);
                buildingSpawner?.SetMarkerConnectionState(overBudgetId, MarkerConnectionState.Inactive);
                tutorialSequence?.ShowBudgetDepletedTip(); // robot explains; the tile just glows red
                dashboard?.HighlightBudget(1f);            // and the budget readout blinks at the culprit
                QueueRefusalSound(pose.TileId, true);
                return;
            }
            if (price > 0) Budget -= price;
            engineId = simulationEngine.AddTile(simPose);

            if (string.IsNullOrEmpty(engineId))
            {
                Debug.LogWarning($"[Coordinator:NewTile] BLOCKED — SimulationEngine.AddTile returned null for building '{pose.BuildingId}'. " +
                                 "Building not in catalog? Check classId→buildingId mapping.");
                return;
            }

            if (!string.IsNullOrEmpty(pose.TileId))
                _oscToEngineTileId[pose.TileId] = engineId;
            if (buildingSpawner == null) Debug.LogWarning("[Coordinator:NewTile] buildingSpawner is null, no visual will be spawned.");

            buildingSpawner?.SpawnBuilding(pose, engineId);
            if (!string.IsNullOrEmpty(pose.TileId)) _refusalSounded.Remove(pose.TileId); // a later refusal sounds again
            GameAudio.PinDrop();
            _moves.Placed(engineId, pose.Position);
            float placedRadius = placementOverlapValidator != null
                ? placementOverlapValidator.ResolveRadiusForTile(engineId, simPose.BuildingId)
                : candidateRadius;
            placementOverlapValidator?.UpsertTile(engineId, simPose.Position, placedRadius, false);
            placementOverlapValidator?.SetTileVisualInvalid(engineId, false);

            // AddTile computed connections before the marker existed, but the connection range comes
            // from the spawned marker's halo (HaloRadiusResolver) — re-evaluate now that it does, or
            // the first placement of a building type shows as disconnected until it is moved.
            simulationEngine.RefreshAllTileConnections();
            UpdateMarkerConnectionState(engineId, false);

            simulationEngine.RecalculateMetrics();

            // The halo rect only gets its real size after a layout pass, so the synchronous refresh
            // above can still run with a stale radius on the very first spawn. One more pass next
            // frame settles it — important during the tutorial, where follow-up updates are blocked.
            StartCoroutine(DeferredConnectionRefresh(engineId));
        }

        // One sound per refused tile, and only if it is still refused a moment later (see refusalSoundDelay).
        private void QueueRefusalSound(string tileId, bool unavailable)
        {
            if (string.IsNullOrEmpty(tileId) || !isActiveAndEnabled || !_refusalSounded.Add(tileId)) return;
            StartCoroutine(RefusalSoundAfterDelay(tileId, unavailable));
        }

        private System.Collections.IEnumerator RefusalSoundAfterDelay(string tileId, bool unavailable)
        {
            if (refusalSoundDelay > 0f) yield return new WaitForSecondsRealtime(refusalSoundDelay);
            if (!_refusalSounded.Contains(tileId)) yield break; // lifted, or placed after all
            if (_oscToEngineTileId.TryGetValue(tileId, out string id) && !_overBudgetTiles.Contains(id)) yield break; // placed
            if (unavailable) GameAudio.Unavailable();
            else GameAudio.Forbidden();
        }

        private System.Collections.IEnumerator DeferredConnectionRefresh(string engineId)
        {
            yield return null; // let UI layout size the marker's halo
            if (simulationEngine == null) yield break;
            simulationEngine.RefreshAllTileConnections();
            UpdateMarkerConnectionState(engineId, false);
            simulationEngine.RecalculateMetrics();
        }

        private void UpdateMarkerConnectionState(string engineId, bool overlapInvalid)
        {
            if (buildingSpawner == null || simulationEngine == null) return;

            bool inactive = simulationEngine.IsTileInactive(engineId);
            bool connected = simulationEngine.IsTileConnected(engineId);

            MarkerConnectionState state;
            if (inactive)
                state = MarkerConnectionState.Inactive;
            else if (!connected)
                state = MarkerConnectionState.Disconnected;
            else
                state = MarkerConnectionState.Connected;

            buildingSpawner.SetMarkerConnectionState(engineId, state);
        }

        /// <summary>The engine id a tile counts as, if it has become a building.</summary>
        public bool TryGetEngineId(string tileId, out string engineId)
        {
            engineId = null;
            return !string.IsNullOrEmpty(tileId) && _oscToEngineTileId.TryGetValue(tileId, out engineId);
        }

        /// <summary>
        /// The stand-in pin this coordinator shows for a tile lying on the locked table, or null. Simulated tiles
        /// (mouse tester, palette) reuse it instead of adding a second pin on the same spot.
        /// </summary>
        public RectTransform ParkedPinFor(string tileId)
        {
            return !string.IsNullOrEmpty(tileId) && _parkedPins.TryGetValue(tileId, out RectTransform pin) && pin != null ? pin : null;
        }

        /// <summary>
        /// A tile put on the tutorial's SKIP (inside the play area) skips it, the way a tile on a language button picks
        /// the language. The tile then lies there uncounted, like the language tile, until it is moved.
        /// </summary>
        private bool TrySkipTutorialWith(TilePose pose)
        {
            if (tutorialSequence == null || !tutorialSequence.IsRunning || startScreen == null) return false;
            if (string.IsNullOrEmpty(pose.TileId) || _oscToEngineTileId.ContainsKey(pose.TileId)) return false; // a building slid over it doesn't skip
            var target = tutorialSequence.SkipTarget;
            if (target == null || !startScreen.IsTileOver(target, pose.Position, tutorialSequence.SkipHitPadding)) return false;
            _parkedTilePositions[pose.TileId] = pose.Position;
            ParkUntilPlay(pose);   // counted as a building the moment the skip starts the game
            ShowParkedPin(pose);
            tutorialSequence.SkipTutorial();
            return true;
        }

        private void ParkUntilPlay(TilePose pose)
        {
            _parkedDuringTutorial[pose.TileId] = pose;
            if (_tutorialCompleteHooked || tutorialSequence == null) return;
            _tutorialCompleteHooked = true;
            tutorialSequence.OnTutorialComplete += CountTilesPutDownDuringTutorial;
        }

        private void CountTilesPutDownDuringTutorial()
        {
            if (_parkedDuringTutorial.Count == 0) return;
            var poses = new List<TilePose>(_parkedDuringTutorial.Values);
            _parkedDuringTutorial.Clear();
            foreach (var pose in poses)
            {
                _parkedTilePositions.Remove(pose.TileId); // no need to move it first: it was placed for the game
                OnTileUpdated(pose);
            }
        }

        private void ShowParkedPin(TilePose pose)
        {
            if (buildingSpawner == null || string.IsNullOrEmpty(pose.TileId)) return;
            if (_parkedPins.TryGetValue(pose.TileId, out RectTransform pin) && pin != null)
                buildingSpawner.PlaceStandIn(pin, pose.Position);
            else
                _parkedPins[pose.TileId] = buildingSpawner.CreateStandIn(pose.BuildingId, pose.Position);
        }

        private void DropParkedPin(string tileId)
        {
            if (string.IsNullOrEmpty(tileId) || !_parkedPins.TryGetValue(tileId, out RectTransform pin)) return;
            _parkedPins.Remove(tileId);
            if (pin != null) Destroy(pin.gameObject);
        }

        private void OnTileRemoved(string oscTileId)
        {
            OnTileActivity?.Invoke();
            _refusalSounded.Remove(oscTileId);
            _parkedTilePositions.Remove(oscTileId); // lifted off the table: no longer parked
            _parkedDuringTutorial.Remove(oscTileId);
            DropParkedPin(oscTileId);
            if (simulationEngine == null) return;
            if (_oscToEngineTileId.TryGetValue(oscTileId, out string engineId))
            {
                if (_overBudgetTiles.Remove(engineId))
                {
                    _oscToEngineTileId.Remove(oscTileId);
                    _overBudgetPoses.Remove(oscTileId);
                    buildingSpawner?.RemoveBuilding(engineId);
                    return;
                }

                string buildingId = simulationEngine.GetBuildingIdForTile(engineId);
                _overlapSounded.Remove(engineId);
                _oscToEngineTileId.Remove(oscTileId);
                buildingSpawner?.RemoveBuilding(engineId);
                simulationEngine.RemoveTile(engineId);
                placementOverlapValidator?.RemoveTile(engineId);
                RefundBudgetForBuilding(buildingId);
                RetryOverBudgetTiles();
            }
        }

        /// <summary>
        /// Money came back (a building was lifted): place over-budget tiles that are now affordable. A tile lifted and put
        /// down elsewhere arrives as a new tile while the old one is still counted for the removal grace (~1 s), so the
        /// new spot was charged before the refund and showed "budget depleted" with the money back on the readout.
        /// </summary>
        private void RetryOverBudgetTiles()
        {
            if (_overBudgetPoses.Count == 0) return;
            foreach (var pose in new List<TilePose>(_overBudgetPoses.Values))
            {
                if (!_oscToEngineTileId.TryGetValue(pose.TileId, out string overBudgetId) || !_overBudgetTiles.Contains(overBudgetId))
                {
                    _overBudgetPoses.Remove(pose.TileId);
                    continue;
                }
                if (PriceOf(pose.BuildingId) > Budget) continue;
                _overBudgetTiles.Remove(overBudgetId);
                _oscToEngineTileId.Remove(pose.TileId);
                _overBudgetPoses.Remove(pose.TileId);
                buildingSpawner?.RemoveBuilding(overBudgetId);
                OnTileUpdated(pose); // placed for real now: charged, scored, connected
            }
        }

        private int PriceOf(string buildingId)
        {
            if (configLoader?.Config?.Buildings == null || string.IsNullOrEmpty(buildingId)) return 0;
            foreach (var b in configLoader.Config.Buildings)
                if (b != null && b.Id == buildingId) return b.Price;
            return 0;
        }

        private void PushHubIndicators()
        {
            if (hubRegistry == null || simulationEngine == null) return;
            var hubs = hubRegistry.Hubs;
            var metrics = simulationEngine.HubMetrics;
            int count = Mathf.Min(hubs.Count, metrics.Count);
            for (int i = 0; i < count; i++)
            {
                var m = metrics[i];
                hubs[i].SetMetricState(m.Environment, m.Economy, m.HealthSafety, m.CultureEdu);
            }
        }

        private void RefundBudgetForBuilding(string buildingId)
        {
            if (configLoader?.Config?.Buildings == null || string.IsNullOrEmpty(buildingId)) return;
            foreach (var b in configLoader.Config.Buildings)
            {
                if (b.Id == buildingId)
                {
                    Budget += b.Price;
                    return;
                }
            }
        }
    }
}
