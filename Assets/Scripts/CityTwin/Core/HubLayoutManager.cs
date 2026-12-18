using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace CityTwin.Core
{
    /// <summary>
    /// Holds all hub layout presets and activates one on Awake and on round restart.
    /// Each preset is a child GameObject containing ResidentialHubMono instances
    /// and its own connection configuration.
    /// All non-selected presets are deactivated so HubRegistry only finds the active hubs.
    /// </summary>
    public class HubLayoutManager : MonoBehaviour
    {
        [Tooltip("Layouts to choose from at random on launch and each round restart.")]
        [SerializeField] private List<HubLayoutPreset> presets = new List<HubLayoutPreset>();

        [Header("Random background")]
        [Tooltip("Sprites to pick from at random on start/restart.")]
        [SerializeField] private Sprite[] backgrounds;
        [Tooltip("The Image component that displays the game background.")]
        [SerializeField] private Image backgroundImage;

        /// <summary>The first authored preset, used to associate older road layouts that have no preset name.</summary>
        public HubLayoutPreset FirstPreset => presets?.Find(preset => preset != null);

        /// <summary>The preset currently active for this table.</summary>
        public HubLayoutPreset ActivePreset { get; private set; }

        /// <summary>Fired on launch and each round restart after the selected preset is active.</summary>
        public event System.Action OnPresetActivated;

        private void Awake() => PickPresetForRound();

        /// <summary>Pick a random preset, skipping the current one if another is available.</summary>
        public void PickPresetForRound()
        {
            var choices = presets?.FindAll(preset => preset != null && preset != ActivePreset);
            var next = choices != null && choices.Count > 0
                ? choices[Random.Range(0, choices.Count)]
                : FirstPreset;
            if (next == null)
            {
                Debug.LogWarning("[HubLayoutManager] No presets assigned.");
                return;
            }

            foreach (var preset in presets)
            {
                if (preset != null) preset.gameObject.SetActive(preset == next);
            }

            ActivePreset = next;
            ApplyRandomBackground();
            OnPresetActivated?.Invoke();
        }

        public void PickRandomPreset() => PickPresetForRound();

        private void ApplyRandomBackground()
        {
            if (backgroundImage == null) return;
            // A layout with its own map background always shows it.
            if (ActivePreset != null && ActivePreset.Background != null)
            {
                backgroundImage.sprite = ActivePreset.Background;
                return;
            }
            if (backgrounds == null || backgrounds.Length == 0) return;
            backgroundImage.sprite = backgrounds[Random.Range(0, backgrounds.Length)];
        }
    }
}
