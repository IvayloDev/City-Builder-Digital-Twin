using System.Collections.Generic;
using UnityEngine;
using CityTwin.Simulation;

namespace CityTwin.UI
{
    /// <summary>
    /// Why didn't my building connect? A building that is too far from every bus stop and city centre shows a few dashed
    /// "ghost" lines reaching from it towards the nearest ones. The dashes march outward, the line keeps stretching and
    /// falling back, and it always fades out before it gets there: the gap is the answer. Fewer and fainter than real
    /// connections. Lives on the game instance root next to <see cref="PlacementFxController"/>, which adds it.
    /// </summary>
    public class GhostConnections : MonoBehaviour
    {
        [Header("Which targets")]
        [Tooltip("Ghost lines per unconnected building (nearest stops first, plus the nearest city centre).")]
        [SerializeField, Range(1, 5)] private int maxLines = 3;
        [Tooltip("Of those, how many may go to bus stops; the rest go to the nearest city centre.")]
        [SerializeField, Range(0, 5)] private int maxStopLines = 2;
        [Tooltip("Look for stops and centres within this many times the building's own reach.")]
        [SerializeField, Range(1f, 20f)] private float searchRangeMultiplier = 8f;
        [Tooltip("Never search less far than this (content units), however small the building's reach.")]
        [SerializeField] private float minSearchRange = 500f;

        [Header("Look")]
        [SerializeField] private Color color = new Color(1f, 0.25f, 0.55f, 1f);
        [Tooltip("Strength of the line; it fades out over its last part.")]
        [SerializeField, Range(0f, 1f)] private float alpha = 0.85f;
        [SerializeField, Range(1f, 16f)] private float width = 7f;
        [SerializeField, Range(2f, 60f)] private float dashLength = 16f;
        [SerializeField, Range(2f, 60f)] private float gapLength = 10f;
        [Tooltip("How fast the dashes march outward (units per second).")]
        [SerializeField, Range(0f, 200f)] private float marchSpeed = 45f;

        [Header("Reaching")]
        [Tooltip("How far the line gets across the gap between the building's reach and the target, at its shortest and longest. Kept below 1 so it never arrives.")]
        [SerializeField, Range(0f, 1f)] private float reachMin = 0.55f;
        [SerializeField, Range(0f, 1f)] private float reachMax = 0.9f;
        [Tooltip("Seconds for one stretch-and-fall-back.")]
        [SerializeField, Range(0.3f, 6f)] private float reachPeriod = 1.8f;
        [Tooltip("Lines start this far from the building centre (just outside the icon), cross the halo and reach out across the gap beyond it.")]
        [SerializeField] private float startOffset = 40f;
        [Tooltip("Seconds to fade in when a building turns out unconnected.")]
        [SerializeField, Range(0f, 2f)] private float fadeInSeconds = 0.4f;
        [Tooltip("0 = show for as long as the building is unconnected. Otherwise only this many seconds after it was put down or moved.")]
        [SerializeField, Range(0f, 30f)] private float showSeconds = 0f;
        [Tooltip("A move shorter than this (content units) is camera jitter, not the building being moved: it doesn't restart the show timer.")]
        [SerializeField] private float moveThreshold = 30f;

        private SimulationEngine _engine;
        private BuildingSpawner _spawner;
        private DashedLinesGraphic _graphic;
        // Per unconnected building: where it was last put down (for showSeconds), when, and its current fade-in strength.
        private readonly Dictionary<string, (Vector2 pos, float since, float strength)> _seen = new Dictionary<string, (Vector2, float, float)>();
        private readonly List<string> _stale = new List<string>();
        private readonly HashSet<string> _present = new HashSet<string>();
        private readonly List<(Vector2 target, float dist)> _targets = new List<(Vector2, float)>();
        private string _lastReport;

        private void Awake()
        {
            _engine = GetComponentInChildren<SimulationEngine>(true) ?? GetComponentInParent<SimulationEngine>();
            _spawner = GetComponentInChildren<BuildingSpawner>(true) ?? GetComponentInParent<BuildingSpawner>();
        }

        private void OnDisable()
        {
            if (_graphic != null) { _graphic.Lines.Clear(); _graphic.SetVerticesDirty(); }
        }

        private void OnDestroy()
        {
            if (_graphic != null) Destroy(_graphic.gameObject);
        }

        private void LateUpdate()
        {
            if (_engine == null || _spawner == null || _spawner.ContentRoot == null) return;
            if (!EnsureGraphic()) return;
            // On top of the buildings too, so the dashes show across the coloured halo (they start outside the icon).
            if (_graphic.transform.GetSiblingIndex() != _graphic.transform.parent.childCount - 1) _graphic.transform.SetAsLastSibling();

            float now = Time.unscaledTime;
            _graphic.Lines.Clear();
            _present.Clear();
            var states = _engine.TileStates;
            var graph = _engine.TransitGraph;
            var hubs = _engine.HubPositions;
            float wave = 0.5f - 0.5f * Mathf.Cos(now * Mathf.PI * 2f / Mathf.Max(0.1f, reachPeriod));
            float reach01 = Mathf.Lerp(Mathf.Min(reachMin, reachMax), Mathf.Max(reachMin, reachMax), wave);

            for (int i = 0; i < states.Count; i++)
            {
                var s = states[i];
                if (s.Connected || s.Inactive || s.OverlapInvalid || string.IsNullOrEmpty(s.TileId)) continue;
                _present.Add(s.TileId);

                // Fade in once when it shows up unconnected. Camera jitter moves tiles a few units every frame, so only a
                // real move (beyond moveThreshold) restarts the show timer, and it never resets the fade.
                if (!_seen.TryGetValue(s.TileId, out var seen))
                    seen = (s.Position, now, 0f);
                else if ((seen.pos - s.Position).sqrMagnitude > moveThreshold * moveThreshold)
                    seen = (s.Position, now, seen.strength);
                seen.strength = fadeInSeconds > 0f ? Mathf.MoveTowards(seen.strength, 1f, Time.unscaledDeltaTime / fadeInSeconds) : 1f;
                _seen[s.TileId] = seen;
                float strength = seen.strength;
                if (showSeconds > 0f) strength *= Mathf.Clamp01((showSeconds - (now - seen.since)) / 0.6f);
                if (strength <= 0.001f) continue;

                float reach = ReachOf(s.BuildingId);
                FindTargets(s.Position, Mathf.Max(minSearchRange, reach * searchRangeMultiplier), graph, hubs);
                float start = startOffset; // from the icon's edge, through the halo, out across the gap
                Color c = color;
                c.a = alpha * strength;
                for (int t = 0; t < _targets.Count; t++)
                {
                    var (target, dist) = _targets[t];
                    if (dist <= Mathf.Max(start, reach) + 4f) continue;
                    Vector2 dir = (target - s.Position) / dist;
                    // Across the gap between its reach and the target, never all the way: the gap left is why.
                    Vector2 from = s.Position + dir * start;
                    float edge = Mathf.Max(start, reach); // where its reach ends
                    Vector2 to = s.Position + dir * (edge + (dist - edge) * reach01);
                    _graphic.Lines.Add(new DashedLinesGraphic.Line { From = from, To = to, Color = c });
                }
            }

            Report(states.Count, _present.Count, _graphic.Lines.Count);
            _stale.Clear();
            foreach (var id in _seen.Keys) if (!_present.Contains(id)) _stale.Add(id);
            foreach (var id in _stale) _seen.Remove(id);

            _graphic.Width = width;
            _graphic.DashLength = dashLength;
            _graphic.GapLength = gapLength;
            _graphic.Phase = now * marchSpeed;
            _graphic.SetVerticesDirty();
        }

        // One log line whenever the picture changes, so "I see nothing" can be told apart: no buildings, all connected,
        // or unconnected but nothing near enough to reach for.
        private void Report(int buildings, int unconnected, int lines)
        {
            string report = $"[GhostConnections] {name}: {buildings} building(s), {unconnected} unconnected, {lines} ghost line(s)";
            if (report == _lastReport) return;
            _lastReport = report;
            Debug.Log(report, this);
        }

        // The building's connection reach: its halo radius when the engine resolves it, else the road connect range.
        private float ReachOf(string buildingId)
        {
            float r = _engine.HaloRadiusResolver != null ? _engine.HaloRadiusResolver(buildingId) : 0f;
            if (r <= 0f) r = _engine.RoadConnectRange;
            return Mathf.Max(1f, r + _engine.ConnectionRangeOffset);
        }

        private void FindTargets(Vector2 pos, float searchRange, TransitGraph graph, IReadOnlyList<Vector2> hubs)
        {
            _targets.Clear();
            if (graph != null && maxStopLines > 0)
            {
                var stops = graph.GetStopConnections(pos, searchRange); // sorted by distance
                for (int i = 0; i < stops.Count && _targets.Count < Mathf.Min(maxStopLines, maxLines); i++)
                    _targets.Add((stops[i].Position, stops[i].Distance));
            }
            if (hubs != null)
            {
                // Nearest city centres fill the remaining lines.
                var order = new List<(Vector2, float)>();
                for (int i = 0; i < hubs.Count; i++)
                {
                    float d = Vector2.Distance(pos, hubs[i]);
                    if (d <= searchRange) order.Add((hubs[i], d));
                }
                order.Sort((a, b) => a.Item2.CompareTo(b.Item2));
                for (int i = 0; i < order.Count && _targets.Count < maxLines; i++) _targets.Add(order[i]);
            }
        }

        // One graphic for all ghost lines, under the buildings, in the same space as the engine's positions
        // (content root, centre origin).
        private bool EnsureGraphic()
        {
            if (_graphic != null) return true;
            var root = _spawner.ContentRoot;
            var go = new GameObject("GhostConnections", typeof(RectTransform), typeof(CanvasRenderer));
            var rt = (RectTransform)go.transform;
            rt.SetParent(root, false);
            // Stretched over the whole content root (a zero-size rect can be culled by masks); the centre pivot keeps the
            // local origin on the root's centre, where the engine's positions start.
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            // Above the map and the buildings (kept last in LateUpdate as buildings are spawned).
            rt.SetAsLastSibling();
            _graphic = go.AddComponent<DashedLinesGraphic>();
            _graphic.raycastTarget = false;
            return true;
        }
    }
}
