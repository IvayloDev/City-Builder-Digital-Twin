using System.Collections;
using UnityEngine;
using UnityEngine.Serialization;
using CityTwin.Localization;
using CityTwin.Simulation;
using CityTwin.UI;

namespace CityTwin.Core
{
    /// <summary>
    /// Drives the end-of-session restart flow for a single game instance:
    ///   1. Session timer ends -> wait for the play field to be cleared of all tiles.
    ///   2. Once empty, restart at once (GameInstanceCoordinator.RestartGame()). Only while the score is still up is there
    ///      a countdown first, so the score doesn't vanish the moment the last tile is lifted.
    ///   3. If a tile is placed during the countdown, reset back to step 1.
    /// All UI is driven through EndScreenController - this component holds no UI fields.
    /// </summary>
    public class RestartFlowController : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private SessionTimer sessionTimer;
        [SerializeField] private SimulationEngine simulationEngine;
        [SerializeField] private GameInstanceCoordinator coordinator;
        [Tooltip("End screen that owns the overlay panel and restart status text.")]
        [SerializeField] private EndScreenController endScreen;
        [Tooltip("Translates the restart-flow messages. Auto-resolved from siblings/parent if left null.")]
        [SerializeField] private LocalizationService localization;

        [Header("Messages")]
        [Tooltip("Localization key for the prompt shown while the player still has tiles on the play field after the game ends.")]
        [SerializeField] private string removeTilesKey = "restart.clearTiles";
        [Tooltip("Fallback text if removeTilesKey is missing from the localization table.")]
        [FormerlySerializedAs("removeTilesMessage")]
        [SerializeField] private string removeTilesFallback = "Please, clear all tiles from the table to start the game!";
        [Tooltip("Localization key of the heading of the text to read under the clear-tiles prompt.")]
        [SerializeField] private string noteTitleKey = "aiSafety.title";
        [Tooltip("Localization key of that text. Shown one sentence at a time. Empty = no text.")]
        [SerializeField] private string noteBodyKey = "aiSafety.body";
        [Tooltip("Localization key for the countdown. Resolved value (or fallback) is a format string; {0} = seconds remaining.")]
        [SerializeField] private string countdownKey = "restart.countdown";
        [Tooltip("Fallback format string if countdownKey is missing. {0} = seconds remaining.")]
        [FormerlySerializedAs("countdownFormat")]
        [SerializeField] private string countdownFallback = "Restarting in {0}...";

        [Header("Timing")]
        [Tooltip("Clear-table message showing: seconds the field must stay empty before the restart. Only guards against a camera losing the last tile for a moment.")]
        [SerializeField] private float clearedSeconds = 0.5f;
        [Tooltip("Score still showing: how many seconds the countdown runs after the field is confirmed empty.")]
        [SerializeField] private int countdownSeconds = 3;

        private enum FlowState { Idle, WaitingForEmpty, CountingDown }

        /// <summary>The game is over and tiles are still on the table (the "return all tiles" prompt).</summary>
        public bool IsWaitingForTiles => _state == FlowState.WaitingForEmpty;
        private FlowState _state = FlowState.Idle;
        private Coroutine _countdownRoutine;
        private Coroutine _messageRoutine;

        private void Awake()
        {
            if (sessionTimer == null) sessionTimer = GetComponentInChildren<SessionTimer>(true) ?? GetComponentInParent<SessionTimer>();
            if (simulationEngine == null) simulationEngine = GetComponentInChildren<SimulationEngine>(true) ?? GetComponentInParent<SimulationEngine>();
            if (coordinator == null) coordinator = GetComponentInChildren<GameInstanceCoordinator>(true) ?? GetComponentInParent<GameInstanceCoordinator>();
            if (endScreen == null) endScreen = GetComponentInChildren<EndScreenController>(true) ?? GetComponentInParent<EndScreenController>();
            if (localization == null) localization = GetComponentInChildren<LocalizationService>(true) ?? GetComponentInParent<LocalizationService>();
        }

        private void OnEnable()
        {
            if (sessionTimer != null)
                sessionTimer.OnTimerEnded += HandleTimerEnded;
            if (simulationEngine != null)
                simulationEngine.OnMetricsChanged += HandleMetricsChanged;
            if (localization != null)
                localization.OnLanguageChanged += HandleLanguageChanged;
        }

        private void OnDisable()
        {
            if (sessionTimer != null)
                sessionTimer.OnTimerEnded -= HandleTimerEnded;
            if (simulationEngine != null)
                simulationEngine.OnMetricsChanged -= HandleMetricsChanged;
            if (localization != null)
                localization.OnLanguageChanged -= HandleLanguageChanged;

            if (_countdownRoutine != null)
            {
                StopCoroutine(_countdownRoutine);
                _countdownRoutine = null;
            }
            if (_messageRoutine != null)
            {
                StopCoroutine(_messageRoutine);
                _messageRoutine = null;
            }
            _state = FlowState.Idle;
        }

        private void HandleTimerEnded()
        {
            EnterWaitingForEmpty();
        }

        private void HandleLanguageChanged()
        {
            if (_state == FlowState.WaitingForEmpty) ShowRemoveTiles();
        }

        private void HandleMetricsChanged()
        {
            if (_state == FlowState.Idle) return;

            int tileCount = simulationEngine != null ? simulationEngine.PlacedTileCount : 0;

            if (_state == FlowState.WaitingForEmpty)
            {
                if (tileCount == 0)
                {
                    StartCountdown();
                    return;
                }
                // Re-assert the prompt on every removal: another OnTimerEnded subscriber
                // (EndScreenController.Show) may have wiped the status line after we first set it.
                ShowRemoveTiles();
                return;
            }

            if (_state == FlowState.CountingDown && tileCount > 0)
            {
                // Player placed a tile during the countdown - reset to waiting.
                if (_countdownRoutine != null)
                {
                    StopCoroutine(_countdownRoutine);
                    _countdownRoutine = null;
                }
                EnterWaitingForEmpty();
            }
        }

        private void EnterWaitingForEmpty()
        {
            _state = FlowState.WaitingForEmpty;

            // Show the prompt one frame late: EndScreenController.Show (another OnTimerEnded subscriber)
            // clears the status line, and same-event handler order is not guaranteed. Next frame is
            // safely after every handler of this event has run.
            if (_messageRoutine != null) StopCoroutine(_messageRoutine);
            _messageRoutine = StartCoroutine(ShowRemoveTilesNextFrame());

            // If the field is already empty (no tiles ever placed, or all removed before timer end),
            // jump straight to the countdown.
            int tileCount = simulationEngine != null ? simulationEngine.PlacedTileCount : 0;
            if (tileCount == 0)
                StartCountdown();
        }

        private IEnumerator ShowRemoveTilesNextFrame()
        {
            yield return null;
            if (_state == FlowState.WaitingForEmpty)
                ShowRemoveTiles();
            _messageRoutine = null;
        }

        private void ShowRemoveTiles() => endScreen?.SetRestartStatus(
            Localized(removeTilesKey, removeTilesFallback),
            Localized(noteTitleKey, string.Empty), Localized(noteBodyKey, string.Empty));

        private void StartCountdown()
        {
            if (_countdownRoutine != null)
                StopCoroutine(_countdownRoutine);
            _countdownRoutine = StartCoroutine(CountdownRoutine());
        }

        private IEnumerator CountdownRoutine()
        {
            _state = FlowState.CountingDown;
            bool atOnce = endScreen != null && endScreen.IsMessageShowing;
            if (atOnce)
            {
                yield return new WaitForSecondsRealtime(clearedSeconds);
                if (_state != FlowState.CountingDown) yield break;
            }
            for (int n = atOnce ? 0 : countdownSeconds; n > 0; n--)
            {
                ShowMessage(string.Format(Localized(countdownKey, countdownFallback), n));
                yield return new WaitForSeconds(1f);

                // Abort if state changed (tile was placed -> HandleMetricsChanged reset us).
                if (_state != FlowState.CountingDown)
                    yield break;
            }

            _countdownRoutine = null;
            _state = FlowState.Idle;
            coordinator?.RestartGame();
        }

        private void ShowMessage(string message)
        {
            endScreen?.SetRestartStatus(message);
        }

        /// <summary>Resolve a localization key to its current-language string, falling back to the inspector
        /// literal when the table has no entry (GetString returns the key unchanged on a miss).</summary>
        private string Localized(string key, string fallback)
        {
            if (localization == null || string.IsNullOrEmpty(key)) return fallback;
            string value = localization.GetString(key);
            return string.IsNullOrEmpty(value) || value == key ? fallback : value;
        }
    }
}
