using System;
using System.Collections.Generic;
using UnityEngine;
using extOSC;
using CityTwin.Calibration;
using CityTwin.Core;
using CityTwin.UI;
using extOSC.Core;

namespace CityTwin.Input
{
    /// <summary>Per-instance OSC tile tracking. One receiver per instance; port from GameInstanceRoot. No statics.</summary>
    [RequireComponent(typeof(OSCReceiver))]
    public class TileTrackingManager : MonoBehaviour, ITileSource
    {
        [Tooltip("Optional: map TUIO classId to building id. Empty = use classId as string.")]
        [SerializeField] private List<ClassIdToBuilding> classIdToBuilding = new List<ClassIdToBuilding>();

        [Tooltip("If true, Local Port is set from Game Instance Root's Listen Port each OnEnable. If false, the OSC Receiver's Inspector port is left as-is.")]
        [SerializeField] private bool useInstancePort = true;

        [Header("Local testing")]
        [Tooltip("When enabled, any TUIO classId not in the mapping list is treated as this building (e.g. TUIO simulator classId 33 → garden). Disable for production.")]
        [SerializeField] private bool useLocalTestingFallback = false;
        [Tooltip("Building id to use when Use Local Testing Fallback is on and classId has no mapping (e.g. garden, park).")]
        [SerializeField] private string localTestingBuildingId = "garden";

        [Header("Presence debounce")]
        [Tooltip("Keep a marker for this long after it stops being reported, to ride out tracking flicker (e.g. TUIO dropping a frame). Should comfortably exceed the TUIO frame interval; 0 = remove almost immediately.")]
        [Range(0f, 2f)]
        [SerializeField] private float removeGraceSeconds = 0.25f;
        [Tooltip("Require a new marker to be seen continuously for this long before it is placed, to reject spurious one-frame detections. 0 = place immediately.")]
        [Range(0f, 1f)]
        [SerializeField] private float addConfirmSeconds = 0f;

        public event Action<TilePose> OnTileUpdated;
        public event Action<string> OnTileRemoved;

        [SerializeField] private GameInstanceRoot _instanceRoot;
        [SerializeField] private OSCReceiver _receiver;
        private IOSCBind _bind;
        private readonly Dictionary<int, string> _sessionToTileId = new Dictionary<int, string>();
        private readonly Dictionary<int, LiveSession> _live = new Dictionary<int, LiveSession>();
        private readonly List<int> _sessionScratch = new List<int>();
        private readonly Dictionary<int, float> _lastSeen = new Dictionary<int, float>();
        private readonly Dictionary<int, PendingAdd> _pendingAdd = new Dictionary<int, PendingAdd>();
        private readonly List<int> _promoteScratch = new List<int>();
        private readonly List<int> _dropScratch = new List<int>();
        // Sessions in the most recent TUIO "alive" message.
        private readonly HashSet<int> _lastAlive = new HashSet<int>();
        // A new session this close to a vanished one with the same marker id is the same physical tile.
        private const float HandoverRawDistance = 0.05f;
        private int _handoverCount;
        private int _nextLocalId;
        private int _oscMessageCount;

        /// <summary>TUIO objects currently tracked (live sessions). Debug readout.</summary>
        public int LiveInputCount => _live.Count;
        /// <summary>Total /tuio/2Dobj OSC messages received since start. Climbs whenever TUIO data arrives at all (debug readout).</summary>
        public int OscMessageCount => _oscMessageCount;
        /// <summary>Most recent raw TUIO position (0..1, as sent by the tracker, before any mapping). Debug readout.</summary>
        public Vector2 LastRawPosition { get; private set; }
        /// <summary>The camera mapping used before any camera fit: the camera is assumed to see exactly projector 0's frame. Null without the rig.</summary>
        public SensorMapping DefaultCameraMapping => RigReady ? DefaultMapping() : null;

        // Falls back to the defaults for a sensor that has no saved settings yet.
        private readonly SensorFilterSettings _defaultFilter = new SensorFilterSettings();
        private ProjectionOutputRig _rig;
        private BuildingSpawner _spawner;
        private SensorCalibration _sensor;
        private bool _calibrationResolved;
        // Used until the camera is fitted: assumes the camera sees exactly projector 0's frame.
        private SensorMapping _defaultMapping;
        private Vector2[] _defaultMappingTable, _defaultMappingProjector;
        private bool _defaultMappingLogged;
        private bool _suppressGameInput;

        private struct PendingAdd { public float FirstSeen; public Vector2 Pos; public string BuildingId; public int SourceId; }

        private sealed class LiveSession
        {
            public readonly SensorInputFilter Filter = new SensorInputFilter();
            public Vector2 Raw;
            public int ClassId;
            public string BuildingId;
            public int SourceId;
            public float FirstSeen;
            public bool HasSent;     // a pose was passed to the game for this tile
            public Vector2 LastSent; // that pose, to skip repeats of a tile that hasn't moved
        }

        // Game-space (normalised table) distance below which a placed tile counts as not moved: ~0.05% of the table.
        private const float UnchangedPoseEpsilon = 0.0005f;

        [Serializable]
        public class ClassIdToBuilding
        {
            public int classId;
            public string buildingId;
        }

        private void Awake()
        {
            _instanceRoot = GetComponent<GameInstanceRoot>();
            _receiver = GetComponent<OSCReceiver>();
            _spawner = GetComponentInChildren<BuildingSpawner>(true);
        }

        /// <summary>Sensor / game instance this tracker feeds (0-3).</summary>
        public int SensorIndex => _instanceRoot != null ? _instanceRoot.InstanceId : 0;
        public int ListenPort => _instanceRoot != null ? _instanceRoot.ListenPort : 0;
        public BuildingSpawner Spawner => _spawner;
        public GameInstanceRoot InstanceRoot => _instanceRoot;
        public OSCReceiver Receiver => _receiver;

        private bool _started;

        private void Start()
        {
            _started = true;
            SensorInputPorts.ApplyAll();
        }

        /// <summary>
        /// While true (F9 camera tab) tiles on the table are only observed, not played: calibration tiles must not turn
        /// into buildings. Removals still go through. Turning it off applies every tile still on the table to the game.
        /// </summary>
        public bool SuppressGameInput
        {
            get => _suppressGameInput;
            set
            {
                if (_suppressGameInput == value) return;
                _suppressGameInput = value;
                if (value) _pendingAdd.Clear();
                else ReplayLiveSessions();
            }
        }

        /// <summary>Markers the camera reports right now, unfiltered, for calibration.</summary>
        public void GetLiveMarkers(List<SensorMarker> into)
        {
            into.Clear();
            foreach (var kv in _live)
                into.Add(new SensorMarker
                {
                    SessionId = kv.Key,
                    Raw = kv.Value.Raw,
                    FirstSeen = kv.Value.FirstSeen,
                    ClassId = kv.Value.ClassId,
                    BuildingId = kv.Value.BuildingId,
                });
        }

        /// <summary>Pick up a changed mapping or filter, restarting every tile's filter in the new coordinate space.</summary>
        public void RefreshCalibration()
        {
            if (_started) SensorInputPorts.ApplyAll(); // the saved camera inputs may have been reloaded or discarded
            _calibrationResolved = false;
            ResolveCalibration();
            if (!_suppressGameInput) ReplayLiveSessions();
        }

        private void ResolveCalibration()
        {
            if (_calibrationResolved) return;
            _calibrationResolved = true;
            _sensor = null;
            _defaultMapping = null;
            _defaultMappingTable = _defaultMappingProjector = null;
            if (_rig != null)
            {
                var store = _rig.Store;
                if (store.Current == null) store.Load();
                _sensor = store.Current.FindSensor(SensorIndex);
            }
            foreach (var live in _live.Values)
            {
                live.Filter.Reset();
                live.Filter.Settings = CurrentFilterSettings;
            }
        }

        // Without a rig (scenes with no calibration) tiles use the raw camera positions.
        private SensorFilterSettings CurrentFilterSettings =>
            _rig == null ? null : _sensor != null ? _sensor.filter : _defaultFilter;

        // The table uv of a mapping only means something while the table renders through the rig.
        private bool RigReady =>
            ProjectionOutputRig.Active == _rig && _rig != null && _spawner != null && _spawner.ContentRoot != null;

        private bool HasFittedSensor => _sensor != null && _sensor.IsFitted;

        private bool IsMapped => RigReady && ActiveMapping != null;

        /// <summary>The fitted camera mapping, else the projector-frame default, else null.</summary>
        private SensorMapping ActiveMapping => HasFittedSensor ? _sensor.mapping : DefaultMapping();

        private Vector2 ToFilterSpace(Vector2 raw) => IsMapped ? ActiveMapping.Map(raw) : raw;

        /// <summary>
        /// Before any camera fit, assume the camera sees exactly projector 0's frame: raw (0,0) = the frame's top-left,
        /// raw (1,1) = its bottom-right (raw y is down, projector uv y is up). Rebuilt whenever the projector geometry
        /// changes (auto fit, projector editor), so pins follow the frame. The camera calibration replaces it.
        /// </summary>
        private SensorMapping DefaultMapping()
        {
            if (_rig == null || _rig.Projectors == null || _rig.Projectors.Count == 0) return null;
            if (RunsSeveralPlayAreas)
            {
                var area = AreaDefaultMapping();
                if (area != null) return area;
            }
            var cal = _rig.Projectors[0];
            if (cal == null || cal.tablePoints == null || cal.projectorPoints == null) return null;
            if (_defaultMapping != null && SamePoints(cal.tablePoints, _defaultMappingTable)
                && SamePoints(cal.projectorPoints, _defaultMappingProjector))
                return _defaultMapping;

            bool rebuilt = _defaultMapping != null;
            _defaultMapping = null;
            _defaultMappingTable = (Vector2[])cal.tablePoints.Clone();
            _defaultMappingProjector = (Vector2[])cal.projectorPoints.Clone();
            if (!cal.TryGetTableToProjector(out Homography tableToProjector) || !tableToProjector.TryInverse(out Homography projectorToTable))
                return null;

            // raw (x, y down) -> projector uv (x, 1 - y), then projector uv -> table uv.
            var rawToProjector = new Homography { m00 = 1, m11 = -1, m12 = 1, m22 = 1 };
            _defaultMapping = new SensorMapping { homography = (projectorToTable * rawToProjector).Normalized(), k1 = 0 };
            if (!_defaultMappingLogged)
            {
                _defaultMappingLogged = true;
                Debug.Log("[TileTracking] No camera fit: using the projector frame as the default camera mapping", this);
            }
            if (rebuilt)
                foreach (var live in _live.Values) live.Filter.Reset(); // old filter state is in the previous frame's space
            return _defaultMapping;
        }

        private bool RunsSeveralPlayAreas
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

        private SensorMapping _areaMapping;
        private Vector2[] _areaMappingCorners;
        private bool _areaMappingLogged;
        private readonly Vector3[] _cornerScratch = new Vector3[4];

        /// <summary>
        /// With several games round the table each camera looks at its own play area, turned with it. Before any camera
        /// fit, assume the camera sees exactly this game's content rect: raw (0,0) = its top-left, raw (1,1) = its
        /// bottom-right, so pins turn with the play area. Rebuilt when the area moves. The camera calibration replaces it.
        /// </summary>
        private SensorMapping AreaDefaultMapping()
        {
            var rect = _spawner != null ? _spawner.ContentRoot : null;
            if (rect == null) return null;
            rect.GetWorldCorners(_cornerScratch); // bottom-left, top-left, top-right, bottom-right
            var uv = new Vector2[4];
            for (int i = 0; i < 4; i++)
                if (!_rig.TryWorldToTableUv(_cornerScratch[i], out uv[i])) return null;
            if (_areaMapping != null && SamePoints(uv, _areaMappingCorners)) return _areaMapping;

            var raw = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
            var table = new[] { uv[1], uv[2], uv[3], uv[0] };
            if (!Homography.TrySolve(raw, table, out Homography rawToTable)) return null;

            bool rebuilt = _areaMapping != null;
            _areaMapping = new SensorMapping { homography = rawToTable.Normalized(), k1 = 0 };
            _areaMappingCorners = uv;
            if (!_areaMappingLogged)
            {
                _areaMappingLogged = true;
                Debug.Log($"[TileTracking] Game {SensorIndex + 1}: no camera fit, the camera is assumed to see this play area (turned with it)", this);
            }
            if (rebuilt)
                foreach (var live in _live.Values) live.Filter.Reset();
            return _areaMapping;
        }

        private static bool SamePoints(Vector2[] a, Vector2[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        private Vector2 FilterSpaceToPose(Vector2 position)
        {
            if (!IsMapped || !_rig.TryTableUvToWorld(position, _spawner.ContentRoot, out Vector3 world)) return position;
            return _spawner.LocalToTuioPosition(_spawner.WorldToContentLocal(world));
        }

        private void ReplayLiveSessions()
        {
            ResolveCalibration();
            float now = Time.unscaledTime;
            CopySessionIds();
            foreach (int sessionId in _sessionScratch)
            {
                var live = _live[sessionId];
                live.Filter.Reset();
                live.HasSent = false; // a replay always reaches the game (new mapping, table handed back)
                Emit(sessionId, live, live.Filter.Push(ToFilterSpace(live.Raw), now));
            }
        }

        private void CopySessionIds()
        {
            _sessionScratch.Clear();
            _sessionScratch.AddRange(_live.Keys);
        }

        private void OnEnable()
        {
            if (useInstancePort)
            {
                int port = _instanceRoot != null ? _instanceRoot.ListenPort : 3333;
                _receiver.LocalPort = Mathf.Clamp(port, 1024, 65535);
            }
            _bind = _receiver.Bind("/tuio/2Dobj", OnTuio2DObj);

            _rig = FindFirstObjectByType<ProjectionOutputRig>(FindObjectsInactive.Include);
            if (_rig != null) _rig.SensorCalibrationChanged += RefreshCalibration;
            _calibrationResolved = false;
        }

        private void OnDisable()
        {
            if (_receiver != null && _bind != null)
                _receiver.Unbind(_bind);
            if (_rig != null) _rig.SensorCalibrationChanged -= RefreshCalibration;
        }

        private void OnTuio2DObj(OSCMessage msg)
        {
            _oscMessageCount++; // any /tuio/2Dobj message (set/alive/fseq) = TUIO is reaching us
            if (msg.Values.Count < 1 || msg.Values[0].Type != OSCValueType.String) return;
            string cmd = msg.Values[0].StringValue;
            switch (cmd)
            {
                case "set":
                    HandleSet(msg);
                    break;
                case "alive":
                    HandleAlive(msg);
                    break;
            }
        }

        private void HandleSet(OSCMessage msg)
        {
            // TUIO 2Dobj "set" = "set", sessionId(int), classId(int), x(float), y(float), [angle...].
            // Guard against truncated or wrongly-typed packets - this is untrusted network input and
            // indexing Values[1..4] blindly would throw on a malformed message.
            if (msg.Values.Count < 5) return;
            if (msg.Values[1].Type != OSCValueType.Int || msg.Values[2].Type != OSCValueType.Int) return;

            int sessionId = msg.Values[1].IntValue;
            int classId = msg.Values[2].IntValue;
            float x = msg.Values[3].FloatValue;
            float y = msg.Values[4].FloatValue;
            // reacTIVision often reports one still tile under two or three session ids at once: follow the one tile.
            if (_alias.TryGetValue(sessionId, out int canonical)) sessionId = canonical;

            string buildingId = ResolveBuildingId(classId);
            int sourceId = _instanceRoot != null ? _instanceRoot.InstanceId : 0;

            ResolveCalibration();
            // A calibrated camera also sees past its own play area (the next game, the table edge). Those tiles are
            // not this game's: treat them as unseen, so they never place, and a tile slid out expires after the grace.
            _dbgSets++;
            if (OutsidePlayArea(sessionId, new Vector2(x, y)))
            {
                if (!_outside.ContainsKey(sessionId))
                {
                    _dbgOut++;
                    LogTile("cropped-out", sessionId, classId, new Vector2(x, y));
                }
                _outside[sessionId] = new SensorMarker
                {
                    SessionId = sessionId,
                    Raw = new Vector2(x, y),
                    ClassId = classId,
                    BuildingId = buildingId,
                    FirstSeen = _outside.TryGetValue(sessionId, out var seen) ? seen.FirstSeen : Time.unscaledTime,
                };
                return;
            }
            if (_outside.Remove(sessionId))
            {
                _dbgIn++;
                LogTile("back-in", sessionId, classId, new Vector2(x, y));
            }
            if (!_live.TryGetValue(sessionId, out var live))
            {
                int duplicateOf = FindDuplicate(sessionId, classId, new Vector2(x, y));
                int previous = duplicateOf >= 0 ? -1 : FindHandover(sessionId, classId, new Vector2(x, y));
                if (duplicateOf >= 0)
                {
                    // A second id for a tile we already follow (both still reported): fold it into that tile.
                    _alias[sessionId] = duplicateOf;
                    _dbgDuplicates++;
                    sessionId = duplicateOf;
                    live = _live[duplicateOf];
                }
                else if (previous >= 0)
                {
                    live = Rekey(previous, sessionId);
                }
                else
                {
                    live = new LiveSession { FirstSeen = Time.unscaledTime };
                    live.Filter.Settings = CurrentFilterSettings;
                    _live[sessionId] = live;
                }
            }
            live.Raw = new Vector2(x, y);
            LastRawPosition = live.Raw;
            live.ClassId = classId;
            live.BuildingId = buildingId;
            live.SourceId = sourceId;

            // Mark presence; this also cancels any pending grace removal for an already-placed marker.
            _lastSeen[sessionId] = Time.time;

            if (_suppressGameInput) return;
            Emit(sessionId, live, live.Filter.Push(ToFilterSpace(live.Raw), Time.unscaledTime));
        }

        private void Emit(int sessionId, LiveSession live, Vector2 filtered)
        {
            Vector2 pos = FilterSpaceToPose(filtered);
            if (_sessionToTileId.TryGetValue(sessionId, out string tileId))
            {
                // A still tile is reported every camera frame; each update rescoring the game and redrawing its lines
                // is what made a full table slow. Pass a placed tile on only when it has really moved.
                if (live.HasSent && (pos - live.LastSent).sqrMagnitude < UnchangedPoseEpsilon * UnchangedPoseEpsilon) return;
                live.HasSent = true;
                live.LastSent = pos;
                _dbgUpdates++;
                OnTileUpdated?.Invoke(new TilePose(pos, 0f, live.BuildingId, live.SourceId, tileId));
            }
            else if (addConfirmSeconds <= 0f)
            {
                tileId = NewTileId();
                _sessionToTileId[sessionId] = tileId;
                _dbgPlaced++;
                LogTile("placed", sessionId, live.ClassId, live.Raw);
                Debug.Log($"[TileTracking] Game {SensorIndex + 1}: tile id {live.ClassId} placed as '{live.BuildingId}'.", this);
                OnTileUpdated?.Invoke(new TilePose(pos, 0f, live.BuildingId, live.SourceId, tileId));
            }
            else
            {
                // Hold as pending; placed in Update once it has been seen for addConfirmSeconds.
                if (!_pendingAdd.TryGetValue(sessionId, out var pend))
                    pend = new PendingAdd { FirstSeen = Time.time };
                pend.Pos = pos;
                pend.BuildingId = live.BuildingId;
                pend.SourceId = live.SourceId;
                _pendingAdd[sessionId] = pend;
            }
        }

        private void HandleAlive(OSCMessage msg)
        {
            // "alive" lists every currently-present session each frame. Refresh their last-seen time;
            // the grace-based removal and add-confirmation are handled in Update().
            float now = Time.time;
            _lastAlive.Clear();
            for (int i = 1; i < msg.Values.Count; i++)
            {
                if (msg.Values[i].Type != OSCValueType.Int) continue;
                int id = msg.Values[i].IntValue;
                _lastAlive.Add(id);
                if (_alias.TryGetValue(id, out int canonical))
                {
                    // Any of a tile's ids being reported keeps that one tile alive.
                    _lastAlive.Add(canonical);
                    if (!_outside.ContainsKey(canonical)) _lastSeen[canonical] = now;
                    continue;
                }
                if (_outside.ContainsKey(id)) continue; // outside the play area: not kept alive
                _lastSeen[id] = now;
            }
            if (_alias.Count > 0)
            {
                // Forget extra ids the tracker no longer reports.
                _aliasScratch.Clear();
                foreach (int id in _alias.Keys)
                    if (!_lastAlive.Contains(id)) _aliasScratch.Add(id);
                for (int i = 0; i < _aliasScratch.Count; i++) _alias.Remove(_aliasScratch[i]);
            }
            if (_outside.Count > 0)
            {
                // Forget lifted tiles.
                _dropScratch.Clear();
                foreach (int id in _outside.Keys)
                    if (!_lastAlive.Contains(id)) _dropScratch.Add(id);
                for (int i = 0; i < _dropScratch.Count; i++) _outside.Remove(_dropScratch[i]);
            }
        }

        // ---------- play area crop ----------

        // Tiles this camera sees outside its play area (cropped away), so calibration can tell them apart.
        private readonly Dictionary<int, SensorMarker> _outside = new Dictionary<int, SensorMarker>();

        /// <summary>Tiles the camera sees right now but crops away as outside the play area.</summary>
        public void GetCroppedMarkers(List<SensorMarker> into)
        {
            into.Clear();
            into.AddRange(_outside.Values);
        }
        private TableBounds _bounds;
        private bool _boundsResolved;

        /// <summary>
        /// On by default. The camera tab turns it off for this camera while capturing: the old fit may be wrong then
        /// (a moved camera), and cropping through it could hide the very tiles being captured.
        /// </summary>
        public bool CropToPlayArea { get; set; } = true;

        /// <summary>True when the camera is calibrated and this point, through its fit, lies outside the game's play area art.</summary>
        public bool OutsidePlayArea(Vector2 raw)
        {
            if (!CropToPlayArea || !HasFittedSensor) return false;
            return OnArt(raw, out _) == false;
        }

        // Edge margin: about 1 cm of table. A tile already in the game only leaves once it is that far past the
        // outline, and a cropped tile only comes in once it is that far inside, so a tile on the edge doesn't flicker.
        private const float EdgeMarginCm = 1f;
        private static readonly Vector2[] EdgeProbe = { Vector2.zero, Vector2.right, Vector2.left, Vector2.up, Vector2.down };

        private bool OutsidePlayArea(int sessionId, Vector2 raw)
        {
            if (!CropToPlayArea || !HasFittedSensor) return false;
            bool wasIn = _live.ContainsKey(sessionId), wasOut = _outside.ContainsKey(sessionId);
            if (!wasIn && !wasOut) return OnArt(raw, out _) == false; // new tile: its centre decides
            if (!IsMapped || Bounds == null) return false;
            Vector2 centre = ActiveMapping.Map(raw);
            float margin = EdgeMarginCm / SensorInputFilter.TableWidthCm;
            int inside = 0, probed = 0;
            foreach (var dir in EdgeProbe)
            {
                if (!_rig.TryTableUvToWorld(centre + dir * margin, _spawner.ContentRoot, out Vector3 world)) continue;
                probed++;
                if (Bounds.ContainsWorld(world)) inside++;
            }
            if (probed == 0) return false;
            return wasIn ? inside == 0 : inside < probed;
        }

        private TableBounds Bounds
        {
            get
            {
                if (!_boundsResolved)
                {
                    _boundsResolved = true;
                    _bounds = GetComponentInChildren<TableBounds>(true);
                    if (_bounds == null) _bounds = GetComponentInParent<TableBounds>(true);
                }
                return _bounds;
            }
        }

        /// <summary>Whether a camera point, through the mapping in use, lands on this game's play area art. Null when it
        /// can't be told (no rig, no mapping, no art outline). <paramref name="tableUv"/> is the mapped point.</summary>
        private bool? OnArt(Vector2 raw, out Vector2 tableUv)
        {
            tableUv = raw;
            if (!IsMapped) return null;
            tableUv = ActiveMapping.Map(raw);
            var bounds = Bounds;
            if (bounds == null || !_rig.TryTableUvToWorld(tableUv, _spawner.ContentRoot, out Vector3 world)) return null;
            return bounds.ContainsWorld(world);
        }

        // ---------- debug log ----------

        private int _dbgPackets, _dbgSets, _dbgUpdates, _dbgPlaced, _dbgRemoved, _dbgOut, _dbgIn;

        private string MappingName => !IsMapped ? "raw" : HasFittedSensor ? "fit" : ActiveMapping == _areaMapping ? "area-guess" : "projector-guess";

        private string Describe(int sessionId, int classId, Vector2 raw)
        {
            bool? art = OnArt(raw, out Vector2 uv);
            return $"session {sessionId} id {classId} raw ({raw.x:0.000},{raw.y:0.000}) table ({uv.x:0.000},{uv.y:0.000}) art {(art == null ? "?" : art.Value ? "in" : "OUT")} map {MappingName}";
        }

        private void LogTile(string what, int sessionId, int classId, Vector2 raw) =>
            InputDebugLog.Event($"TILE game {SensorIndex + 1} {what,-11} {Describe(sessionId, classId, raw)}");

        /// <summary>One line of counters since the last call, then resets them (debug log).</summary>
        public string TakeDebugStats()
        {
            int packets = _oscMessageCount - _dbgPackets;
            _dbgPackets = _oscMessageCount;
            string s = $"port {(_receiver != null ? _receiver.LocalPort : 0)} | packets {packets} sets {_dbgSets} | live {_live.Count} cropped {_outside.Count} placed {_sessionToTileId.Count} " +
                       $"| updates {_dbgUpdates} new {_dbgPlaced} removed {_dbgRemoved} out {_dbgOut} in {_dbgIn} dup {_dbgDuplicates} " +
                       $"| map {MappingName} crop {(CropToPlayArea && HasFittedSensor ? "on" : "off")} art {(Bounds != null ? "yes" : "NO")} calib-hold {(_suppressGameInput ? "yes" : "no")}";
            _dbgSets = _dbgUpdates = _dbgPlaced = _dbgRemoved = _dbgOut = _dbgIn = _dbgDuplicates = 0;
            return s;
        }

        /// <summary>
        /// reacTIVision sometimes gives a tile that never left the table a new session id (seen every frame on the
        /// pilot camera). Such a session is matched to a tracked one with the same marker id, close by, that the
        /// latest "alive" no longer lists, so the game keeps one tile instead of placing a new one per frame.
        /// </summary>
        // Session ids folded into the tile they duplicate: extra id -> followed id.
        private readonly Dictionary<int, int> _alias = new Dictionary<int, int>();
        private readonly List<int> _aliasScratch = new List<int>();
        private int _dbgDuplicates;

        /// <summary>A live tile with the same marker id this close that the tracker still reports: the same physical
        /// tile under a second id (two tiles can't sit this close). -1 when there's none.</summary>
        private int FindDuplicate(int sessionId, int classId, Vector2 raw)
        {
            int best = -1;
            float bestDistance = HandoverRawDistance;
            foreach (var kv in _live)
            {
                if (kv.Key == sessionId || kv.Value.ClassId != classId || !_lastAlive.Contains(kv.Key)) continue;
                float d = Vector2.Distance(kv.Value.Raw, raw);
                if (d <= bestDistance) { bestDistance = d; best = kv.Key; }
            }
            return best;
        }

        private void DropAliasesOf(int sessionId)
        {
            if (_alias.Count == 0) return;
            _aliasScratch.Clear();
            foreach (var kv in _alias)
                if (kv.Value == sessionId) _aliasScratch.Add(kv.Key);
            for (int i = 0; i < _aliasScratch.Count; i++) _alias.Remove(_aliasScratch[i]);
        }

        private int FindHandover(int sessionId, int classId, Vector2 raw)
        {
            int best = -1;
            float bestDistance = HandoverRawDistance;
            foreach (var kv in _live)
            {
                if (kv.Key == sessionId || kv.Value.ClassId != classId || _lastAlive.Contains(kv.Key)) continue;
                float d = Vector2.Distance(kv.Value.Raw, raw);
                if (d <= bestDistance) { bestDistance = d; best = kv.Key; }
            }
            return best;
        }

        private LiveSession Rekey(int from, int to)
        {
            var live = _live[from];
            _live.Remove(from);
            _live[to] = live;
            if (_alias.Count > 0)
            {
                _aliasScratch.Clear();
                foreach (var kv in _alias) if (kv.Value == from) _aliasScratch.Add(kv.Key);
                foreach (int id in _aliasScratch) _alias[id] = to;
            }
            if (_sessionToTileId.TryGetValue(from, out string tileId))
            {
                _sessionToTileId.Remove(from);
                _sessionToTileId[to] = tileId;
            }
            if (_pendingAdd.TryGetValue(from, out var pend))
            {
                _pendingAdd.Remove(from);
                _pendingAdd[to] = pend;
            }
            _lastSeen.Remove(from);
            if (_handoverCount++ == 0)
                Debug.Log($"[TileTracking] Game {SensorIndex + 1}: the tracker re-issued a session id for a tile on the table; following it as the same tile.", this);
            return live;
        }

        private void Update()
        {
            float now = Time.time;

            // Finish glides on the frames TUIO sends nothing, or a tile would stop short of where it was put.
            if (!_suppressGameInput && _live.Count > 0)
            {
                CopySessionIds();
                foreach (int sessionId in _sessionScratch)
                {
                    if (!_live.TryGetValue(sessionId, out var live) || !_sessionToTileId.ContainsKey(sessionId)) continue;
                    if (live.Filter.Advance(Time.unscaledTime)) Emit(sessionId, live, live.Filter.Output);
                }
            }

            // Promote pending adds once they have persisted long enough; drop ghosts that vanished first.
            if (_pendingAdd.Count > 0)
            {
                _promoteScratch.Clear();
                _dropScratch.Clear();
                foreach (var kv in _pendingAdd)
                {
                    float seen = _lastSeen.TryGetValue(kv.Key, out var ls) ? ls : 0f;
                    if (now - seen > removeGraceSeconds) _dropScratch.Add(kv.Key);
                    else if (now - kv.Value.FirstSeen >= addConfirmSeconds) _promoteScratch.Add(kv.Key);
                }
                for (int i = 0; i < _dropScratch.Count; i++)
                {
                    int sid = _dropScratch[i];
                    _pendingAdd.Remove(sid);
                    _live.Remove(sid);
                    _lastSeen.Remove(sid);
                    DropAliasesOf(sid);
                }
                for (int i = 0; i < _promoteScratch.Count; i++)
                {
                    int sid = _promoteScratch[i];
                    var pend = _pendingAdd[sid];
                    _pendingAdd.Remove(sid);
                    string tileId = NewTileId();
                    _sessionToTileId[sid] = tileId;
                    _dbgPlaced++;
                    if (_live.TryGetValue(sid, out var placed)) LogTile("placed", sid, placed.ClassId, placed.Raw);
                    OnTileUpdated?.Invoke(new TilePose(pend.Pos, 0f, pend.BuildingId, pend.SourceId, tileId));
                }
            }

            // Grace removal: drop placed markers whose presence lapsed beyond the grace window.
            if (_sessionToTileId.Count > 0)
            {
                _dropScratch.Clear();
                foreach (var kv in _sessionToTileId)
                {
                    float seen = _lastSeen.TryGetValue(kv.Key, out var ls) ? ls : 0f;
                    if (now - seen > removeGraceSeconds) _dropScratch.Add(kv.Key);
                }
                for (int i = 0; i < _dropScratch.Count; i++)
                {
                    int sid = _dropScratch[i];
                    string tileId = _sessionToTileId[sid];
                    _dbgRemoved++;
                    if (_live.TryGetValue(sid, out var gone))
                        LogTile(_outside.ContainsKey(sid) ? "removed-out" : "removed", sid, gone.ClassId, gone.Raw);
                    _sessionToTileId.Remove(sid);
                    _live.Remove(sid);
                    _lastSeen.Remove(sid);
                    DropAliasesOf(sid);
                    OnTileRemoved?.Invoke(tileId);
                }
            }

            // Sessions never played (seen during calibration) still have to disappear when lifted.
            if (_live.Count > 0)
            {
                CopySessionIds();
                foreach (int sessionId in _sessionScratch)
                {
                    float seen = _lastSeen.TryGetValue(sessionId, out var ls) ? ls : 0f;
                    if (now - seen <= removeGraceSeconds) continue;
                    _live.Remove(sessionId);
                    _lastSeen.Remove(sessionId);
                    DropAliasesOf(sessionId);
                }
            }
        }

        private string NewTileId() => $"osc_{(_instanceRoot != null ? _instanceRoot.InstanceId : 0)}_{_nextLocalId++}";

        /// <summary>Forget all tracked TUIO sessions. Used by per-instance restart flows so
        /// physical tiles still on the table are treated as new placements after restart.</summary>
        public void ClearSessions()
        {
            _outside.Clear();
            _alias.Clear();
            _sessionToTileId.Clear();
            _live.Clear();
            _lastSeen.Clear();
            _pendingAdd.Clear();
        }

        private string ResolveBuildingId(int classId)
        {
            foreach (var m in classIdToBuilding)
                if (m.classId == classId) return m.buildingId ?? classId.ToString();
            if (useLocalTestingFallback && !string.IsNullOrEmpty(localTestingBuildingId))
                return localTestingBuildingId;
            return classId.ToString();
        }
    }
}
