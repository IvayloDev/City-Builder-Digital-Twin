using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using DG.Tweening;
using CityTwin.Core;

namespace CityTwin.UI
{
    /// <summary>
    /// Owns the end-of-session screen UI: the overlay panel, title/body text,
    /// and the restart status line used by RestartFlowController.
    /// Other components (TooltipService, RestartFlowController) drive this via its public API
    /// instead of holding direct references to the UI fields.
    /// </summary>
    public class EndScreenController : MonoBehaviour
    {
        [SerializeField] private DashboardController _dashboardController;
        
        [Header("End Screen UI")]
        [Tooltip("Root GameObject of the end screen overlay. Toggled on when the session ends, off on restart.")]
        [SerializeField] private GameObject endPanel;
        [SerializeField] private TextMeshProUGUI endTitleText;
        [SerializeField] private TextMeshProUGUI endBodyText;
        [SerializeField] private TextMeshProUGUI QOLText;

        [Tooltip("Seconds the end panel fades in over when the session ends (CanvasGroup alpha 0 -> 1).")]
        [SerializeField] private float endPanelFadeSeconds = 1.5f;

        [Header("Restart Flow UI")]
        [Tooltip("Text shown during the restart flow (remove-tiles prompt, then countdown).")]
        [SerializeField] private TextMeshProUGUI restartStatusText;

        [Header("Restart Status Pulse")]
        [Tooltip("Gently pulse the restart status line while it shows a message (e.g. the clear-tiles prompt).")]
        [SerializeField] private bool pulseRestartStatus = true;
        [Tooltip("Peak scale of the pulse relative to the resting scale.")]
        [SerializeField] private float pulseScaleAmount = 1.06f;
        [Tooltip("Seconds for one half of the pulse (grow or shrink). Full breath = twice this.")]
        [SerializeField] private float pulseHalfPeriodSeconds = 0.6f;

        [Header("Restart Status Glow")]
        [Tooltip("Gentle HDR glow breath on the completion/restart message (nothing moves; brightness breathes and the bloom pass halos it).")]
        [SerializeField] private bool glowRestartStatus = true;
        [Tooltip("Glow at the dim end of the breath (must clear the bloom threshold, ~2.24, to be visible).")]
        [SerializeField] private float statusGlowMin = 2.3f;
        [Tooltip("Glow at the bright end of the breath.")]
        [SerializeField] private float statusGlowMax = 2.9f;
        [Tooltip("Seconds for one full breath (dim -> bright -> dim).")]
        [SerializeField] private float statusGlowPeriod = 4f;

        [Header("Text To Read (under the clear-table message)")]
        [Tooltip("Letter size relative to the clear-table message.")]
        [SerializeField, Range(0.5f, 1.5f)] private float noteSize = 1.15f;
        [Tooltip("Gap between the message and this text, in canvas units.")]
        [SerializeField] private float noteGap = 44f;
        [Tooltip("Reading pace: a sentence stays up for its length divided by this many letters a second.")]
        [SerializeField] private float noteLettersPerSecond = 14f;
        [Tooltip("Shortest time a sentence stays up, in seconds.")]
        [SerializeField] private float noteMinSeconds = 5f;

        [Header("Completion Phase")]
        [Tooltip("Seconds the scorecard (score, cards, band text) stays up before it gives way to the big completion message. The restart status text is hidden until then.")]
        [SerializeField] private float scorecardSeconds = 12f;
        [Tooltip("The card's background image. Auto-resolved by name (\"Background\") when left empty.")]
        [SerializeField] private Image cardBackground;
        [Tooltip("Level visuals switched off while the completion message shows, leaving only the placed-tile pins and the message. Hidden via CanvasGroup alpha, so no object lifecycles are touched.")]
        [SerializeField] private GameObject[] hideOnCompletion;
        [Tooltip("The map image itself. It parents the pins, so its component is disabled rather than alpha-fading the whole subtree.")]
        [SerializeField] private Graphic mapGraphic;
        [Tooltip("Seconds per fade stage of the end transition: (1) map+UI out / roads dim, (2) roads+particles out, (3) message up.")]
        [SerializeField] private float completionFadeSeconds = 0.8f;
        [Tooltip("Extra pause before the clear-table message fades up, after everything else has left the screen. Applies to the natural end and the direct jump (idle end) alike.")]
        [SerializeField] private float messageDelaySeconds = 1f;
        [Tooltip("Road network alpha during stage 1, before it fades out fully in stage 2.")]
        [Range(0f, 1f)] [SerializeField] private float completionRoadDim = 0.4f;

        [Header("End Body Paragraph Cycle")]
        [Tooltip("Freeze the end-report body to its first paragraph (the verdict). Pro-tip paragraphs are gameplay advice and stay off the final report. Overrides the cycle below.")]
        [SerializeField] private bool freezeBodyToFirstParagraph = true;
        [Tooltip("When the end body holds multiple paragraphs (blank-line separated), page through them one at a time instead of cramming everything into the box at an unreadable size.")]
        [SerializeField] private bool cycleBodyParagraphs = true;
        [Tooltip("Seconds each paragraph stays on screen before switching to the next.")]
        [SerializeField] private float bodyParagraphSeconds = 5f;
        [Tooltip("Fade seconds when paragraphs switch.")]
        [SerializeField] private float bodyFadeSeconds = 0.35f;

        [Header("End Report Cards")]
        [Tooltip("Body text of the Balance card (feedback.* localization). Set by TutorialSequenceController.")]
        [SerializeField] private TextMeshProUGUI balanceBodyText;
        [Tooltip("Body text of the Strategic card (reaction.*.access.v2 localization). Set by TutorialSequenceController.")]
        [SerializeField] private TextMeshProUGUI strategicBodyText;

        public bool IsVisible => endPanel != null && endPanel.activeSelf;

        /// <summary>The score is gone and the clear-table message is up.</summary>
        public bool IsMessageShowing => IsVisible && restartStatusText != null && restartStatusText.gameObject.activeInHierarchy;

        /// <summary>Activate the overlay and fill in the final title/body text. Clears any prior restart status.
        /// Starts in the scorecard phase; after <see cref="scorecardSeconds"/> the scorecard yields to the
        /// big completion/restart message (see <see cref="CompletionPhaseRoutine"/>).</summary>
        public void Show(string title, string body)
        {
            if (endPanel != null)
            {
                endPanel.SetActive(true);
                // Fade the whole overlay up instead of popping it on. Unscaled time: the end
                // screen must animate even if the session freeze stops timeScale.
                var cg = GetOrAddGroup(endPanel);
                DOTween.Kill(cg);
                cg.alpha = 0f;
                cg.blocksRaycasts = true; // block the table immediately, not only after the fade
                cg.DOFade(1f, Mathf.Max(0.01f, endPanelFadeSeconds))
                    .SetEase(Ease.InOutSine).SetUpdate(true).SetTarget(cg);
            }
            if (endTitleText != null) endTitleText.text = title ?? string.Empty;
            SetBody(body ?? string.Empty);

            //Set QOL Score
            QOLText.text = Mathf.RoundToInt(_dashboardController.DisplayQol).ToString();

            SetRestartStatus(string.Empty);
            EnterScorecardPhase();
        }

        /// <summary>Hide the overlay and clear the restart status.</summary>
        public void Hide()
        {
            StopBodyCycle();
            StopCompletionPhase();
            if (endPanel != null)
            {
                // Kill a mid-flight fade so a restart during the fade can't leave the panel
                // half-transparent on its next Show.
                var cg = endPanel.GetComponent<CanvasGroup>();
                if (cg != null) { DOTween.Kill(cg); cg.alpha = 1f; }
                endPanel.SetActive(false);
            }
            SetRestartStatus(string.Empty);
        }

        // ---- scorecard -> completion phase ----

        private Coroutine _completionRoutine;
        private List<GameObject> _scorecardElements;

        /// <summary>Everything that belongs to the scorecard view: score, cards, band title/body.
        /// Resolved from the serialized refs (card roots are the parents of their body texts); the
        /// unreferenced "Your score" caption is picked up by name next to the score.</summary>
        private List<GameObject> ScorecardElements()
        {
            if (_scorecardElements != null) return _scorecardElements;
            _scorecardElements = new List<GameObject>();
            void Add(Component c) { if (c != null) _scorecardElements.Add(c.gameObject); }
            Add(QOLText);
            Add(endTitleText);
            Add(endBodyText);
            if (balanceBodyText != null) Add(balanceBodyText.transform.parent);
            if (strategicBodyText != null) Add(strategicBodyText.transform.parent);
            if (QOLText != null && QOLText.transform.parent != null)
            {
                var caption = QOLText.transform.parent.Find("Your score Text");
                if (caption != null) _scorecardElements.Add(caption.gameObject);
                // The report heading belongs to the scorecard too: on the completion screen only
                // the pins and the clear-the-table message may remain.
                var heading = QOLText.transform.parent.Find("Simulation Complete Text");
                if (heading != null) _scorecardElements.Add(heading.gameObject);
            }
            // The android mascot leaves with the scorecard — the clear-the-table message stands alone.
            if (endPanel != null)
            {
                foreach (var t in endPanel.GetComponentsInChildren<Transform>(true))
                    if (t.name == "Avatar Icon") { _scorecardElements.Add(t.gameObject); break; }
            }
            return _scorecardElements;
        }

        private float _cardBaseAlpha = -1f;

        private Image CardBackground()
        {
            if (cardBackground == null && endPanel != null)
            {
                foreach (var img in endPanel.GetComponentsInChildren<Image>(true))
                    if (img.name == "Background") { cardBackground = img; break; }
            }
            if (cardBackground != null && _cardBaseAlpha < 0f) _cardBaseAlpha = cardBackground.color.a;
            return cardBackground;
        }

        private void SetCardAlpha(float a)
        {
            var bg = CardBackground();
            if (bg == null) return;
            var c = bg.color;
            c.a = a;
            bg.color = c;
        }

        private void EnterScorecardPhase()
        {
            StopCompletionPhase();
            foreach (var go in ScorecardElements())
            {
                if (go == null) continue;
                go.SetActive(true);
                ResetGroup(go); // undo any half-finished fade from a previous transition
            }
            // The restart prompt stays out of sight while the player reads their results.
            if (restartStatusText != null) restartStatusText.gameObject.SetActive(false);
            // Inactive instances (the pooled quadrant clones) can't run coroutines and don't render
            // anyway — leave them parked in the scorecard state instead of logging errors.
            if (isActiveAndEnabled)
                _completionRoutine = StartCoroutine(CompletionPhaseRoutine());
        }

        /// <summary>Jump straight to the clear-the-table message: skips the scorecard reading time
        /// and runs the staged fade immediately. For flows that end the session without a player
        /// (e.g. inactivity) — the score means nothing to an empty chair.</summary>
        public void SkipToCompletionMessage()
        {
            if (!IsVisible || !isActiveAndEnabled) return;
            StopBodyCycle();
            if (_completionRoutine != null) StopCoroutine(_completionRoutine);
            _completionRoutine = StartCoroutine(CompletionPhaseRoutine(0f, true));
        }

        /// <summary>Instant version of stages 1-2(+3 head): no tweens, no waits. Kills the panel's
        /// own show fade too, so a direct jump shows nothing of the scorecard — the clear-table
        /// message fading up is the only visible motion.</summary>
        private void SnapToCompletionState()
        {
            if (endPanel != null)
            {
                // Keep (or restart) the panel's entrance fade instead of snapping it opaque:
                // with the scorecard hidden below, the backdrop and the clear-table message
                // fade up together as one unit.
                var pcg = GetOrAddGroup(endPanel);
                if (pcg.alpha < 0.99f)
                {
                    DOTween.Kill(pcg);
                    pcg.DOFade(1f, Mathf.Max(0.1f, completionFadeSeconds))
                        .SetEase(Ease.InOutSine).SetUpdate(true).SetTarget(pcg);
                }
            }
            foreach (var go in ScorecardElements()) if (go != null) go.SetActive(false);
            if (hideOnCompletion != null)
                foreach (var go in hideOnCompletion)
                {
                    if (go == null) continue;
                    var cg = GetOrAddGroup(go);
                    DOTween.Kill(cg);
                    cg.alpha = 0f;
                    cg.blocksRaycasts = false;
                }
            var map = MapGraphic();
            if (map != null) { DOTween.Kill(map); map.enabled = false; }
            var cardBg = CardBackground();
            if (cardBg != null) { DOTween.Kill(cardBg); cardBg.enabled = false; }
        }

        /// <summary>Staged end transition: (1) scorecard + map + UI fade out while the road network
        /// dims, (2) roads and their flow particles fade away, (3) the clear-the-table message fades
        /// up over the translucent card. Only the placed-tile pins survive all three stages.
        /// <paramref name="scorecardDelayOverride"/> &gt;= 0 replaces the configured scorecard wait.</summary>
        private IEnumerator CompletionPhaseRoutine(float scorecardDelayOverride = -1f, bool instantStages = false)
        {
            float wait = scorecardDelayOverride >= 0f ? scorecardDelayOverride : Mathf.Max(1f, scorecardSeconds);
            if (wait > 0f)
                yield return new WaitForSecondsRealtime(wait);
            StopBodyCycle();
            float stage = Mathf.Max(0.1f, completionFadeSeconds);

            if (instantStages)
            {
                // Direct jump (idle end): nothing of the scorecard may flash by.
                SnapToCompletionState();
            }
            else
            {
                // Stage 1: scorecard and level UI fade out; the road network only dims for now.
                // The map background PNG fades with them (its Image color doesn't cascade to the
                // pins it parents, so they stay visible).
                foreach (var go in ScorecardElements()) FadeGroup(go, 0f, stage);
                foreach (var go in hideOnCompletion)
                    FadeGroup(go, IsRoadHolder(go) ? completionRoadDim : 0f, stage);
                var map = MapGraphic();
                if (map != null)
                {
                    DOTween.Kill(map);
                    map.DOFade(0f, stage).SetEase(Ease.InOutSine).SetUpdate(true).SetTarget(map);
                }
                yield return new WaitForSecondsRealtime(stage);

                // Stage 2: the roads and their particles go too.
                foreach (var go in hideOnCompletion)
                    if (IsRoadHolder(go)) FadeGroup(go, 0f, stage);
                yield return new WaitForSecondsRealtime(stage);

                // Stage 3: the card backdrop disappears with the scorecard — the clear-the-table
                // message floats free over the pins. The faded map image is switched off entirely
                // so nothing of the level PNG lingers either.
                foreach (var go in ScorecardElements()) if (go != null) go.SetActive(false);
                if (map != null) map.enabled = false;
                var cardBg = CardBackground();
                if (cardBg != null)
                {
                    DOTween.Kill(cardBg);
                    cardBg.DOFade(0f, stage).SetEase(Ease.InOutSine).SetUpdate(true).SetTarget(cardBg)
                        .OnComplete(() => { if (cardBg != null) cardBg.enabled = false; });
                }
            }

            // Breathing room: the stage is clear (or was skipped past); hold it a beat before
            // the message speaks up.
            if (messageDelaySeconds > 0f)
                yield return new WaitForSecondsRealtime(messageDelaySeconds);

            if (restartStatusText != null)
            {
                restartStatusText.gameObject.SetActive(true);
                var cg = GetOrAddGroup(restartStatusText.gameObject);
                DOTween.Kill(cg);
                cg.alpha = 0f;
                cg.DOFade(1f, stage).SetEase(Ease.InOutSine).SetUpdate(true).SetTarget(cg);
            }
            _completionRoutine = null;
        }

        private void StopCompletionPhase()
        {
            if (_completionRoutine != null) { StopCoroutine(_completionRoutine); _completionRoutine = null; }
            if (restartStatusText != null)
            {
                restartStatusText.gameObject.SetActive(true);
                ResetGroup(restartStatusText.gameObject);
            }
            var bg = CardBackground();
            if (bg != null) { DOTween.Kill(bg); bg.enabled = true; }
            if (_cardBaseAlpha >= 0f) SetCardAlpha(_cardBaseAlpha); // back to the opaque scorecard
            RestoreLevelVisuals();
        }

        // ---- completion fade helpers ----

        private static bool IsRoadHolder(GameObject go)
            => go != null && go.name.Contains("Connector Lines");

        private Graphic _resolvedMapGraphic;
        private float _mapBaseAlpha = -1f;

        /// <summary>The visible map background PNG. The serialized field wins only when it points
        /// at a live component; otherwise fall back to the "Main BG" Image, which is where
        /// HubLayoutManager puts the map art (the old serialized target was a disabled black
        /// backdrop, so "disable the background" silently did nothing).</summary>
        private Graphic MapGraphic()
        {
            if (_resolvedMapGraphic != null) return _resolvedMapGraphic;
            if (mapGraphic != null && mapGraphic.enabled)
            {
                _resolvedMapGraphic = mapGraphic;
            }
            else
            {
                var root = GetComponentInParent<GameInstanceRoot>(true);
                Transform searchFrom = root != null ? root.transform : transform.root;
                foreach (var img in searchFrom.GetComponentsInChildren<Image>(true))
                    if (img.name == "Main BG") { _resolvedMapGraphic = img; break; }
            }
            if (_resolvedMapGraphic != null && _mapBaseAlpha < 0f)
                _mapBaseAlpha = _resolvedMapGraphic.color.a;
            return _resolvedMapGraphic;
        }

        private static CanvasGroup GetOrAddGroup(GameObject go)
        {
            var cg = go.GetComponent<CanvasGroup>();
            if (cg == null) cg = go.AddComponent<CanvasGroup>();
            return cg;
        }

        private static void FadeGroup(GameObject go, float target, float seconds)
        {
            if (go == null) return;
            var cg = GetOrAddGroup(go);
            DOTween.Kill(cg);
            cg.blocksRaycasts = target > 0.99f;
            cg.DOFade(target, seconds).SetEase(Ease.InOutSine).SetUpdate(true).SetTarget(cg);
        }

        private static void ResetGroup(GameObject go)
        {
            if (go == null) return;
            var cg = go.GetComponent<CanvasGroup>();
            if (cg == null) return;
            DOTween.Kill(cg);
            cg.alpha = 1f;
            cg.blocksRaycasts = true;
        }

        /// <summary>Instant restore of everything the staged fade touched (new session incoming).</summary>
        private void RestoreLevelVisuals()
        {
            if (mapGraphic != null) mapGraphic.enabled = true;
            var map = MapGraphic();
            if (map != null)
            {
                DOTween.Kill(map);
                map.enabled = true;
                if (_mapBaseAlpha >= 0f)
                {
                    var c = map.color;
                    c.a = _mapBaseAlpha;
                    map.color = c;
                }
            }
            if (hideOnCompletion == null) return;
            foreach (var go in hideOnCompletion) ResetGroup(go);
        }

        // ---- body paragraph cycle ----

        private Coroutine _bodyCycle;
        private List<string> _bodyParagraphs;
        private float _bodyBaseAlpha = -1f;

        /// <summary>Multi-paragraph bodies (summary + Pro-Tip) page one paragraph at a time so each
        /// renders at a readable size; single-paragraph bodies are shown directly.</summary>
        private void SetBody(string body)
        {
            StopBodyCycle();
            if (endBodyText == null) return;

            var paragraphs = new List<string>();
            foreach (var p in System.Text.RegularExpressions.Regex.Split(body, @"\n\s*\n"))
            {
                string trimmed = p.Trim();
                if (trimmed.Length > 0) paragraphs.Add(trimmed);
            }

            if (freezeBodyToFirstParagraph && paragraphs.Count > 0)
            {
                // Frozen report: just the verdict paragraph, auto-sized to the full box.
                endBodyText.enableAutoSizing = true;
                endBodyText.text = paragraphs[0];
                return;
            }

            if (!cycleBodyParagraphs || paragraphs.Count <= 1 || !isActiveAndEnabled)
            {
                endBodyText.enableAutoSizing = true; // single text: let auto-size do its thing
                endBodyText.text = body;
                return;
            }

            // Pin one common font size for the whole cycle: auto-fit each paragraph, keep the
            // smallest result. Otherwise short tips render bigger than long ones and the text
            // visibly jumps in size on every switch.
            float common = float.MaxValue;
            endBodyText.enableAutoSizing = true;
            foreach (var p in paragraphs)
            {
                endBodyText.text = p;
                endBodyText.ForceMeshUpdate(true, true);
                common = Mathf.Min(common, endBodyText.fontSize);
            }
            endBodyText.enableAutoSizing = false;
            endBodyText.fontSize = common;

            _bodyParagraphs = paragraphs;
            if (_bodyBaseAlpha < 0f) _bodyBaseAlpha = endBodyText.color.a;
            _bodyCycle = StartCoroutine(BodyCycleRoutine());
        }

        private void StopBodyCycle()
        {
            if (_bodyCycle != null) { StopCoroutine(_bodyCycle); _bodyCycle = null; }
            if (endBodyText != null && _bodyBaseAlpha >= 0f) SetBodyAlpha(_bodyBaseAlpha);
        }

        private IEnumerator BodyCycleRoutine()
        {
            int i = 0;
            while (true)
            {
                endBodyText.text = _bodyParagraphs[i % _bodyParagraphs.Count];
                yield return FadeBody(0f, _bodyBaseAlpha);
                yield return new WaitForSecondsRealtime(Mathf.Max(1f, bodyParagraphSeconds));
                yield return FadeBody(_bodyBaseAlpha, 0f);
                i++;
            }
        }

        private IEnumerator FadeBody(float from, float to)
        {
            float d = Mathf.Max(0.01f, bodyFadeSeconds);
            for (float t = 0f; t < d; t += Time.unscaledDeltaTime)
            {
                SetBodyAlpha(Mathf.Lerp(from, to, t / d));
                yield return null;
            }
            SetBodyAlpha(to);
        }

        private void SetBodyAlpha(float a)
        {
            var c = endBodyText.color;
            c.a = a;
            endBodyText.color = c;
        }

        // ---- text to read under the clear-table message ----

        private TextMeshProUGUI _noteText;
        private Coroutine _noteCycle;
        private string _noteKey = string.Empty; // what is showing, so repeating the same message keeps the page
        private Vector2 _statusBasePosition;

        /// <summary>Show a longer text under the status message, one sentence at a time, round and round.
        /// It is a child of the message, so it appears, fades and leaves with it.</summary>
        private void SetNote(string title, string body)
        {
            string key = string.IsNullOrEmpty(body) ? string.Empty : restartStatusText.text + title + body;
            if (key == _noteKey) return;
            _noteKey = key;
            if (_noteCycle != null) { StopCoroutine(_noteCycle); _noteCycle = null; }
            if (_noteText == null)
            {
                if (key.Length == 0) return;
                _statusBasePosition = restartStatusText.rectTransform.anchoredPosition;
                _noteText = new GameObject("Text To Read", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
                _noteText.gameObject.layer = restartStatusText.gameObject.layer;
                _noteText.transform.SetParent(restartStatusText.transform, false);
                _noteText.font = restartStatusText.font;
                _noteText.color = restartStatusText.color;
                _noteText.fontSize = restartStatusText.fontSize * noteSize;
                _noteText.characterSpacing = restartStatusText.characterSpacing;
                _noteText.lineSpacing = restartStatusText.lineSpacing;
                _noteText.alignment = TextAlignmentOptions.Top;
                _noteText.raycastTarget = false;
            }
            _noteText.gameObject.SetActive(key.Length > 0);
            var status = restartStatusText.rectTransform;
            status.anchoredPosition = _statusBasePosition;
            if (key.Length == 0) return;

            var pages = new List<string>();
            foreach (var p in System.Text.RegularExpressions.Regex.Split(body, @"(?<=[.!?\u2026])\s+|\n\s*\n"))
                if (p.Trim().Length > 0) pages.Add(p.Trim());
            var letters = new List<int>();
            float width = status.rect.width, tallest = 0f;
            for (int i = 0; i < pages.Count; i++)
            {
                letters.Add(pages[i].Length);
                pages[i] = $"<size=75%><b>{title}</b></size>\n{pages[i]}";
                if (pages.Count > 1) pages[i] += "\n" + PageDots(i, pages.Count);
                tallest = Mathf.Max(tallest, _noteText.GetPreferredValues(pages[i], width, 0f).y);
            }
            // Centre message and text together, with room for the longest sentence so nothing moves between pages.
            float message = restartStatusText.GetPreferredValues(restartStatusText.text, width, 0f).y;
            status.anchoredPosition = _statusBasePosition + new Vector2(0f, (noteGap + tallest) * 0.5f);
            var note = _noteText.rectTransform;
            note.anchorMin = note.anchorMax = new Vector2(0.5f, 0.5f);
            note.pivot = new Vector2(0.5f, 1f);
            note.sizeDelta = new Vector2(width, tallest);
            note.anchoredPosition = new Vector2(0f, -message * 0.5f - noteGap);
            _noteText.text = pages[0];
            _noteText.alpha = 1f;
            if (pages.Count > 1 && isActiveAndEnabled) _noteCycle = StartCoroutine(NoteRoutine(pages, letters));
        }

        private static string PageDots(int page, int count)
        {
            var dots = new System.Text.StringBuilder();
            for (int i = 0; i < count; i++) dots.Append(i == page ? "<alpha=#FF>" : "<alpha=#50>").Append(i == 0 ? "\u2022" : " \u2022");
            return dots.ToString();
        }

        private IEnumerator NoteRoutine(List<string> pages, List<int> letters)
        {
            for (int i = 0; ; i = (i + 1) % pages.Count)
            {
                _noteText.text = pages[i];
                yield return FadeNote(1f);
                float left = Mathf.Max(noteMinSeconds, letters[i] / Mathf.Max(1f, noteLettersPerSecond));
                while (left > 0f)
                {
                    if (_noteText.isActiveAndEnabled) left -= Time.unscaledDeltaTime; // not while the score is still up
                    yield return null;
                }
                yield return FadeNote(0f);
            }
        }

        private IEnumerator FadeNote(float to)
        {
            float seconds = Mathf.Max(0.01f, bodyFadeSeconds);
            while (!Mathf.Approximately(_noteText.alpha, to))
            {
                _noteText.alpha = Mathf.MoveTowards(_noteText.alpha, to, Time.unscaledDeltaTime / seconds);
                yield return null;
            }
        }

        /// <summary>Update the restart status line (e.g. "Please remove all tiles" / "Restarting in 3..."), with an
        /// optional longer text to read under it.
        /// Pulses while non-empty; text changes mid-pulse do not restart the loop.</summary>
        public void SetRestartStatus(string message, string noteTitle = null, string noteBody = null)
        {
            if (restartStatusText == null) return;
            // The restart flow writes this text. A LocalizedLabel on it would put its own string back each time the
            // text appears, over a running countdown.
            if (restartStatusText.TryGetComponent(out LocalizedLabel label)) Destroy(label);
            restartStatusText.text = message ?? string.Empty;
            SetNote(noteTitle, noteBody);
            if (!string.IsNullOrEmpty(message))
            {
                if (pulseRestartStatus) StartStatusPulse();
                if (glowRestartStatus) StartStatusGlow();
            }
            else
            {
                StopStatusPulse();
                StopStatusGlow();
            }
        }

        private Tween _statusPulse;
        private Vector3 _statusBaseScale = Vector3.one;
        private bool _statusBaseScaleCaptured;

        private void StartStatusPulse()
        {
            if (_statusPulse != null && _statusPulse.IsActive()) return;   // already breathing

            Transform t = restartStatusText.transform;
            // Capture the resting scale once, before any pulse, so repeated prompts never compound.
            if (!_statusBaseScaleCaptured)
            {
                _statusBaseScale = t.localScale;
                _statusBaseScaleCaptured = true;
            }
            t.localScale = _statusBaseScale;
            _statusPulse = t.DOScale(_statusBaseScale * pulseScaleAmount, pulseHalfPeriodSeconds)
                .SetEase(Ease.InOutSine)
                .SetLoops(-1, LoopType.Yoyo)
                .SetUpdate(true)
                .SetTarget(t);
        }

        private void StopStatusPulse()
        {
            if (_statusPulse != null) { _statusPulse.Kill(); _statusPulse = null; }
            if (restartStatusText != null && _statusBaseScaleCaptured)
                restartStatusText.transform.localScale = _statusBaseScale;
        }

        // ---- status glow breath ----

        private Tween _statusGlow;
        private UIGlow _statusGlowComp;

        /// <summary>Slow HDR breath on the status text: brightness sweeps statusGlowMin..Max so the
        /// bloom pass gives the message a living halo without any motion.</summary>
        private void StartStatusGlow()
        {
            if (_statusGlow != null && _statusGlow.IsActive()) return; // already breathing

            if (_statusGlowComp == null)
            {
                _statusGlowComp = restartStatusText.GetComponent<UIGlow>();
                if (_statusGlowComp == null)
                {
                    _statusGlowComp = restartStatusText.gameObject.AddComponent<UIGlow>();
                    _statusGlowComp.glowBoost = Mathf.Max(1f, statusGlowMin);
                }
            }

            _statusGlowComp.GlowBoost = Mathf.Max(1f, statusGlowMin);
            float half = Mathf.Max(0.25f, statusGlowPeriod * 0.5f);
            _statusGlow = DOTween.To(() => _statusGlowComp.GlowBoost, v => _statusGlowComp.GlowBoost = v,
                    Mathf.Max(statusGlowMax, statusGlowMin), half)
                .SetEase(Ease.InOutSine)
                .SetLoops(-1, LoopType.Yoyo)
                .SetUpdate(true)
                .SetTarget(_statusGlowComp);
        }

        private void StopStatusGlow()
        {
            if (_statusGlow != null) { _statusGlow.Kill(); _statusGlow = null; }
            if (_statusGlowComp != null) _statusGlowComp.GlowBoost = _statusGlowComp.BaseGlowBoost;
        }

        private void OnDisable()
        {
            StopStatusPulse();
            StopStatusGlow();
            // Coroutines die with the component; just restore the faded alpha.
            _bodyCycle = null;
            _noteCycle = null;
            _noteKey = null; // set up again next time, with its pages running
            if (endBodyText != null && _bodyBaseAlpha >= 0f) SetBodyAlpha(_bodyBaseAlpha);
        }

        /// <summary>Fill the end-report card bodies (Balance, Strategic). QOL is rendered by <see cref="Show"/>;
        /// this only populates the cards, so call order with Show does not matter. Card titles are static UI.</summary>
        public void SetReport(string balanceBody, string strategicBody)
        {
            if (balanceBodyText != null) balanceBodyText.text = balanceBody ?? string.Empty;
            if (strategicBodyText != null) strategicBodyText.text = strategicBody ?? string.Empty;
            UnifyFontSizes(balanceBodyText, strategicBodyText);
        }

        /// <summary>Fill all three report cards, including the Budget card's remaining-budget line.</summary>
        public void SetReport(string balanceBody, string strategicBody, string budgetBody)
        {
            SetReport(balanceBody, strategicBody); // unifies sizes across all three cards
        }

        /// <summary>Auto-fit each text, then pin all to the smallest fitted size so sibling cards
        /// read at one consistent size instead of each card picking its own.</summary>
        private static void UnifyFontSizes(params TextMeshProUGUI[] texts)
        {
            float common = float.MaxValue;
            foreach (var t in texts)
            {
                if (t == null || string.IsNullOrEmpty(t.text)) continue;
                t.enableAutoSizing = true;
                t.ForceMeshUpdate(true, true);
                common = Mathf.Min(common, t.fontSize);
            }
            if (common == float.MaxValue) return;
            foreach (var t in texts)
            {
                if (t == null) continue;
                t.enableAutoSizing = false;
                t.fontSize = common;
            }
        }
    }
}
