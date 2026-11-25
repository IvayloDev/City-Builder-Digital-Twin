using System.Collections.Generic;
using UnityEngine;
using CityTwin.Simulation;

namespace CityTwin.UI
{
    /// <summary>
    /// Why didn't my building connect? A building that is too far from every bus stop and city centre shows a few thin
    /// "ghost" lines slowly growing from it towards the nearest ones, as thin as the real connections. Each grows, fades,
    /// and starts again, and it always stops short of its target: the gap is the answer. Lives on the game instance
    /// root next to <see cref="PlacementFxController"/>, which adds it.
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
        [Tooltip("Strength of the line; its tip fades out.")]
        [SerializeField, Range(0f, 1f)] private float alpha = 0.9f;
        [Tooltip("Line width. 0 = the same as the real building connections (Hub Connection Renderer).")]
        [SerializeField, Range(0f, 16f)] private float width = 0f;
        [Tooltip("Thin open arrowhead at the tip, pointing where the line is heading (content units long; 0 = none).")]
        [SerializeField, Range(0f, 60f)] private float arrowLength = 16f;
        [Tooltip("Half-angle of the arrowhead (degrees): smaller = sleeker.")]
        [SerializeField, Range(10f, 60f)] private float arrowAngle = 24f;
        [SerializeField] private Color arrowColor = Color.white;

        [Header("Growing")]
        [Tooltip("How far the line gets across the gap between the building's reach and its target. Kept below 1 so it never arrives.")]
        [SerializeField, Range(0f, 1f)] private float reachMax = 0.75f;
        [Tooltip("Always leave at least this much of a gap before the target (content units), so a line never looks connected.")]
        [SerializeField] private float minGap = 45f;
        [Tooltip("Seconds for one grow-and-fade cycle (slow).")]
        [SerializeField, Range(0.5f, 8f)] private float reachPeriod = 1.6f;
        [Tooltip("Part of the cycle spent growing; the rest it holds and fades before growing again.")]
        [SerializeField, Range(0.2f, 0.95f)] private float growPart = 0.7f;
        [Tooltip("Each line of a building starts this much of a cycle after the previous one, so they don't move in lockstep.")]
        [SerializeField, Range(0f, 0.5f)] private float lineStagger = 0.33f;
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
        private HubConnectionRenderer _connections;

        private void Awake()
        {
            _engine = GetComponentInChildren<SimulationEngine>(true) ?? GetComponentInParent<SimulationEngine>();
            _spawner = GetComponentInChildren<BuildingSpawner>(true) ?? GetComponentInParent<BuildingSpawner>();
            _connections = GetComponentInChildren<HubConnectionRenderer>(true) ?? GetComponentInParent<HubConnectionRenderer>();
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
                for (int t = 0; t < _targets.Count; t++)
                {
                    var (target, dist) = _targets[t];
                    float edge = Mathf.Max(start, reach); // where its reach ends
                    if (dist <= edge + 4f) continue;
                    Vector2 dir = (target - s.Position) / dist;

                    // Slow growth from the icon out towards the target, then a fade, then again. Never all the way.
                    // Every building starts at its own point in the cycle too, so arrows never all move at once.
                    float cycle = Mathf.Repeat(now / Mathf.Max(0.1f, reachPeriod) + t * lineStagger + TileOffset(s.TileId), 1f);
                    float grow = Mathf.Clamp01(cycle / growPart);
                    grow = 1f - (1f - grow) * (1f - grow); // eases out: quick start, slow arrival
                    float fade = cycle <= growPart ? 1f : 1f - Mathf.SmoothStep(0f, 1f, (cycle - growPart) / (1f - growPart));
                    float full = Mathf.Min(edge + (dist - edge) * reachMax, dist - minGap);
                    float end = start + (full - start) * grow;
                    if (end <= start + 1f) continue;

                    Color c = color;
                    c.a = alpha * strength * fade;
                    _graphic.Lines.Add(new DashedLinesGraphic.Line { From = s.Position + dir * start, To = s.Position + dir * end, Color = c });
                }
            }

            Report(states.Count, _present.Count, _graphic.Lines.Count);
            _stale.Clear();
            foreach (var id in _seen.Keys) if (!_present.Contains(id)) _stale.Add(id);
            foreach (var id in _stale) _seen.Remove(id);

            // A continuous thin line (one "dash" longer than any line), as wide as the real connections.
            _graphic.Width = width > 0f ? width : (_connections != null ? _connections.BuildingStopThickness : 3f);
            _graphic.DashLength = 100000f;
            _graphic.GapLength = 1f;
            _graphic.Phase = 0f;
            _graphic.ArrowLength = arrowLength;
            _graphic.ArrowAngle = arrowAngle;
            _graphic.ArrowColor = arrowColor;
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

        // A stable 0..1 start offset per building, from its id.
        private static float TileOffset(string tileId)
        {
            unchecked
            {
                int h = 17;
                foreach (char ch in tileId) h = h * 31 + ch;
                return (h & 0xFFFF) / 65535f;
            }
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
