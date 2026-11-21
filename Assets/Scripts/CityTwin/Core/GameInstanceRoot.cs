using extOSC;
using UnityEngine;
using CityTwin.Localization;
using CityTwin.Config;

namespace CityTwin.Core
{
    /// <summary>
    /// Root component for the master game instance prefab. Each copy of the prefab represents one game instance.
    /// Set InstanceId (0-3) and ListenPort (e.g. 3333 for TUIO simulator, 9001-9004 for multi-instance) per copy.
    /// Call ApplyOscConfig to override port/host from game_config.json at runtime. No statics.
    /// </summary>
    public class GameInstanceRoot : MonoBehaviour
    {
        [Tooltip("Quadrant/instance index 0-3. Used to identify this instance and select OSC source from config.")]
        [Range(0, 3)]
        [SerializeField] private int instanceId = 0;
        
        [SerializeField]
        private OSCReceiver oscReceiver;

        [Tooltip("UDP port this instance listens on for OSC. Use 3333 for TUIO simulator; 9001–9004 for multi-instance. Overridden at runtime if game_config.json has a matching OSC source.")]
        [SerializeField] private int listenPort = 3333;

        [SerializeField] private string host;

        [Tooltip("Per-instance localization. Used by LocalizedLabel and others. Assign on prefab or leave null to resolve from sibling.")]
        [SerializeField] private LocalizationService localizationService;

        /// <summary>Quadrant/instance index (0-3).</summary>
        public int InstanceId => instanceId;

        /// <summary>UDP port for this instance's OSC receiver. Any valid port 1024–65535. The camera input chosen in
        /// calibration wins over game_config.json.</summary>
        public int ListenPort => _inputPortOverride > 0 ? _inputPortOverride : listenPort;

        /// <summary>Local address the OSC receiver binds to (override first, then config).</summary>
        public string ListenHost => _inputPortOverride > 0 ? _inputHostOverride : host;

        /// <summary>Port picked for this play area in calibration (camera tab, INPUT), or 0 to use game_config.json.</summary>
        public int InputPortOverride => _inputPortOverride;

        private int _inputPortOverride;
        private string _inputHostOverride;

        /// <summary>Listen on this camera input instead of the configured port. 0 returns to game_config.json.
        /// Pushes the values to the receiver; the caller restarts it.</summary>
        public void SetInputOverride(int port, string bindHost)
        {
            _inputPortOverride = port > 0 ? Mathf.Clamp(port, 1024, 65535) : 0;
            _inputHostOverride = bindHost;
            SetPortAndHost(ListenPort, ListenHost);
        }

        /// <summary>Per-instance localization for this game instance. Resolved once from sibling if not assigned.</summary>
        public LocalizationService LocalizationService => _localizationService ??= localizationService != null ? localizationService : GetComponentInChildren<LocalizationService>(true);
        private LocalizationService _localizationService;


        private void OnValidate()
        {
            instanceId = Mathf.Clamp(instanceId, 0, 3);
            listenPort = Mathf.Clamp(listenPort, 1, 65535);
            SetPortAndHost(listenPort, host);
            
        }

        void Awake()
        {
            _localizationService = localizationService != null ? localizationService : GetComponentInChildren<LocalizationService>(true);
            SetPortAndHost(ListenPort, ListenHost);
        }

        /// <summary>Apply OSC source from game_config.json. Matches by instanceId index into osc.sources[].
        /// Call after config is loaded (e.g. from GameInstanceCoordinator.OnEnable).</summary>
        public void ApplyOscConfig(GameConfig config)
        {
            if (config?.Osc?.sources == null || config.Osc.sources.Length == 0) return;
            if (instanceId < 0 || instanceId >= config.Osc.sources.Length)
            {
                Debug.LogWarning($"[GameInstanceRoot] instanceId {instanceId} out of range for osc.sources (length={config.Osc.sources.Length}). Keeping inspector values.");
                return;
            }

            var source = config.Osc.sources[instanceId];
            if (source.listenPort > 0)
                listenPort = Mathf.Clamp(source.listenPort, 1024, 65535);
            if (!string.IsNullOrEmpty(source.expectedSenderIp))
                host = source.expectedSenderIp;

            SetPortAndHost(ListenPort, ListenHost);
        }

        private void SetPortAndHost(int _port, string _host)
        {
            if (oscReceiver != null)
            {
                oscReceiver.LocalPort = _port;
                oscReceiver.LocalHost = _host;
            }
        }
    }
}
