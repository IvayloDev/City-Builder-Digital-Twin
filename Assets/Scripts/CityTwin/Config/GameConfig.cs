using System;
using System.Collections.Generic;
using UnityEngine;
using CityTwin.Core;

namespace CityTwin.Config
{
    /// <summary>Loaded game config (instance-held, no statics).</summary>
    [Serializable]
    public class GameConfig
    {
        public MetaData Meta;
        public SessionData Session;
        public BudgetData Budget;
        public ScoringData Scoring;
        public AccessibilityData Accessibility;
        public OscData Osc;
        public BuildingDefinition[] Buildings;
        public MapData Map;
        public TooltipsData Tooltips;
        public StopsData Stops;
        public TutorialData Tutorial;
        public TipsData Tips;
        public InactivityData Inactivity;
        public EndMessageData[] EndMessages;
        public Dictionary<string, Dictionary<string, string>> Localization;

        /// <summary>Map layout: hubs (nodes) and roads (edges). Like HTML generateMap. Optional obstacles mark placement inactive.</summary>
        [Serializable]
        public class MapData
        {
            public MapNodeData[] nodes;
            public MapEdgeData[] edges;
            public MapObstacleData[] obstacles;
        }

        [Serializable]
        public class MapNodeData
        {
            public float x;
            public float y;
            public float population = 50000f;
        }

        [Serializable]
        public class MapEdgeData
        {
            public int from;
            public int to;
            public float length;
        }

        [Serializable]
        public class MapObstacleData
        {
            public float x;
            public float y;
            public float radius;
            public string type;
        }

        [Serializable]
        public class MetaData
        {
            public string version = "1.0.0";
            public string defaultLanguage = "EN";
        }

        [Serializable]
        public class SessionData
        {
            public int gameplaySeconds = 270;
            public int maxPlayers = 4;
        }

        [Serializable]
        public class BudgetData
        {
            public string mode = "PerQuadrant";
            public int startingBudget = 1000;
        }

        [Serializable]
        public class ScoringData
        {
            public float epsilonDistance = 1f;
            /// <summary>Normalization constant. One full contribution ≈ 1×NORM raw → 100%. HTML default 150.</summary>
            public float norm = 150f;
            /// <summary>Equal weight for all districts. HTML default 100000.</summary>
            public float equalDistrictWeight = 100000f;
            /// <summary>Divides building baseValue to normalize raw influence. Higher = weaker per-building impact.
            /// HTML reference default = 10. (Was 20 in Unity = half-impact bug.)</summary>
            public float influenceRefBase = 10f;
            /// <summary>Reference distance (metres) for decay curve. At path = ref, curve = 0.5^exp. HTML default 15.</summary>
            public float influenceReferenceMeters = 15f;
            /// <summary>Exponent for distance decay curve. Higher = steeper falloff. HTML default 1.</summary>
            public float distanceExponent = 1f;
            /// <summary>Minimum effective distance in game units (prevents near-zero path from inflating score). HTML default 50.</summary>
            public float distanceFloor = 50f;
            /// <summary>Converts game units to metres (gameUnits / distanceScale = metres). HTML: 100px = 1m.</summary>
            public float distanceScale = 100f;
            /// <summary>Base max road-network distance in game units. Multiplied by building connectionDistanceMult. HTML: 1.5m × 100 = 150.</summary>
            public float maxRoadDistance = 150f;
            /// <summary>Balance penalty: city QOL = mean(hubQol) − penalty × (maxHubQol − minHubQol). HTML default 0.5.</summary>
            public float qolBalancePenalty = 0.5f;
            /// <summary>Hard cap on final QOL score.</summary>
            public float qolCap = 80f;
            public float sizeBoostSmall = 1.2f;
            public float sizeBoostMedium = 1.1f;
            public float sizeBoostLarge = 1f;
            /// <summary>nearCap for direct-range (0 transport hops) small buildings. HTML default 0.5.</summary>
            public float nearCapSmall = 0.5f;
            public float nearCapMedium = 0.75f;
            public float nearCapLarge = 1f;
            /// <summary>Impact radius (seed stop search) per building size. Buildings find stops within this radius for scoring.</summary>
            public float impactRadiusSmall = 75f;
            public float impactRadiusMedium = 112f;
            public float impactRadiusLarge = 150f;
            /// <summary>Debug halo multipliers (marker size, connection range, footprint). 1 = prefab/catalog default.
            /// Effective = master x per-size.</summary>
            public float haloMultiplierMaster = 1f;
            public float haloMultiplierSmall = 1f;
            public float haloMultiplierMedium = 1f;
            public float haloMultiplierLarge = 1f;
            /// <summary>Visual scale multiplier applied to every placed building tile/marker.
            /// Purely cosmetic (does not change scoring reach); 1 = prefab default.</summary>
            public float tileScale = 1f;
            /// <summary>Building look: false = building icons, true = colour dots only (each building's colour, no icon).
            /// Purely cosmetic.</summary>
            public bool markerColourOnly = false;
            /// <summary>Visual size of the building marker (icon or colour dot) per impact size. Cosmetic: reach and
            /// scoring come from the halo, not from this.</summary>
            public float markerScaleSmall = 1f;
            public float markerScaleMedium = 1f;
            public float markerScaleLarge = 1f;
            /// <summary>Size of the colour dot in colour-only mode, on top of the per-size marker scale.</summary>
            public float colourDotScale = 1.5f;
            /// <summary>Opacity of the coloured halo (radius) around each building, 0..1. Cosmetic; warning colours stay full.</summary>
            public float haloIntensity = 0.55f;
            /// <summary>Pillar weight for per-hub QOL weighted average.</summary>
            public float qolWeightEnv = 1f;
            public float qolWeightEco = 1f;
            public float qolWeightSaf = 1f;
            public float qolWeightCul = 1f;
        }

        [Serializable]
        public class AccessibilityData
        {
            public float walkingDistance = 0.5f;
            public float snapToTransitMaxDistance = 0.5f;
            /// <summary>Max distance from building to road segment to count as "connected" (HTML: 200).</summary>
            public float roadConnectRange = 200f;
            /// <summary>Radius around hub to count buildings for proximity score (HTML: 200).</summary>
            public float zoneRadius = 200f;
            /// <summary>Default connection radius for buildings that don't specify one (HTML: 500).</summary>
            public float defaultConnectionRadius = 500f;
            /// <summary>0..1. Fraction of building connection lines (building→stop and building→hub) randomly
            /// hidden to de-clutter a dense network. Purely visual; does not change scoring. 0 = show all.</summary>
            public float connectionRemovalRate = 0f;
            /// <summary>Seed for which connections the removal rate drops. Stable per seed, so the same rate
            /// always hides the same connections.</summary>
            public int connectionRemovalSeed = 4321;
        }

        [Serializable]
        public class OscData
        {
            public OscSourceData[] sources;
        }

        [Serializable]
        public class OscSourceData
        {
            public string id;
            public int listenPort;
            public string expectedSenderIp;
        }

        [Serializable]
        public class TooltipsData
        {
            public string[] introKeys;
        }

        [Serializable]
        public class EndMessageData
        {
            public int min;
            public int max;
            public string titleKey;
            public string bodyKey;
        }

        [Serializable]
        public class StopsData
        {
            public float spacing = 60f;
            public float minDistanceFromNode = 30f;
            public float minDistanceBetweenStops = 30f;
            /// <summary>0..1. Randomises each stop's offset within its own slot. HTML default 0.25.</summary>
            public float spacingJitter = 0.25f;
            /// <summary>0..1. Probability that a candidate stop is dropped. HTML default 0.30.</summary>
            public float removalRate = 0.30f;
            /// <summary>Seed for reproducible stop layout. -1 = non-deterministic.</summary>
            public int seed = 1234;
        }

        [Serializable]
        public class TutorialData
        {
            public TutorialStepData[] steps;
            /// <summary>Demo sweep: seconds for a stat bar to fill to full, and the same again to fall back.</summary>
            public float metricRiseSeconds = 0.96f;
            /// <summary>Demo sweep: seconds the bar sits at full before falling back.</summary>
            public float metricHoldSeconds = 0.3f;
            /// <summary>categoryGlow: quiet beat after a bar settles, before the next category starts.</summary>
            public float metricGapSeconds = 0.5f;
        }

        [Serializable]
        public class TutorialStepData
        {
            public string textKey;
            public float durationSeconds = 5f;
            /// <summary>Optional choreography hook: "placementGate" (ripple hint + wait for first tile),
            /// "scoreGlow" (QOL badge), "categoryGlow" (4 pillars in turn), "qolDemo" (QOL to max + timer glow).</summary>
            public string action;
        }

        /// <summary>Cadence of the in-game popups: score-band pro-tips, citizen reaction bubbles and
        /// idle nudges. Text for all three comes from the localization tables; this is only timing.</summary>
        [Serializable]
        public class TipsData
        {
            /// <summary>Seconds a score-band pro-tip popup stays on screen.</summary>
            public float bandPopupSeconds = 12f;
            /// <summary>Seconds between timed citizen reactions once the tutorial is over.</summary>
            public float reactionIntervalSeconds = 18f;
            /// <summary>Seconds a hub reaction bubble stays up.</summary>
            public float bubbleSeconds = 8f;
            /// <summary>Minimum silence between any two tips (band, reaction or reminder).</summary>
            public float minTipGapSeconds = 18f;
            /// <summary>Seconds of total tip silence before the robot re-shows the current pro-tip.</summary>
            public float tipReminderSeconds = 24f;
            /// <summary>Each consecutive reminder without a placement waits this much longer.</summary>
            public float reminderBackoffSeconds = 20f;
        }

        [Serializable]
        public class InactivityData
        {
            public float timeoutSeconds = 30f;
            public string textKey = "ui.inactivity";
        }
    }
}
