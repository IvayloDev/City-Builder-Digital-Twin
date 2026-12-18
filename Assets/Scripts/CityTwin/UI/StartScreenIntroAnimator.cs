using System.Collections.Generic;
using UnityEngine;
using DG.Tweening;

namespace CityTwin.UI
{
    /// <summary>
    /// Entrance animation for the start screen: children fade + pop in staggered whenever the
    /// screen is (re)shown. Afterwards everything stands still and one big ripple keeps spreading over the map from
    /// the logo, on a loop.
    /// Put on the Start Screen root; animates its direct children in sibling order.
    /// </summary>
    public class StartScreenIntroAnimator : MonoBehaviour
    {
        // Kept short on purpose: visitors put a tile on a language as soon as the game is up, so the
        // buttons must be visible within about a second (a tile already picks a language before that).
        [Tooltip("Silence after load before the logo appears.")]
        [SerializeField] private float startDelay = 0f;
        [Tooltip("Extra pause between the logo landing and the first language button.")]
        [SerializeField] private float logoToButtonsDelay = 0f;
        [Tooltip("Gap between consecutive language buttons popping in.")]
        [SerializeField] private float stagger = 0.1f;
        [SerializeField] private float fadeDuration = 0.4f;
        [SerializeField] private float popScaleFrom = 0.88f;

        [Header("Idle ripple")]
        [Tooltip("The ripple starts at the centre of this child (usually the logo art). Auto: first child.")]
        [SerializeField] private RectTransform rippleOrigin;
        [Tooltip("Seconds from one ripple to the next.")]
        [SerializeField] private float ripplePeriod = 5f;
        [Tooltip("Seconds a ripple takes to spread over the map. The rest of the period is calm.")]
        [SerializeField] private float rippleTravelSeconds = 4f;
        [Tooltip("How far the ripple spreads, in map widths.")]
        [SerializeField] private float rippleReach = 0.36f;
        [Tooltip("Half width of the group of waves, in map widths.")]
        [SerializeField] private float rippleHalfWidth = 0.06f;
        [Tooltip("How far the waves shift the map, in map widths. They only bend it, like the water around tiles.")]
        [SerializeField] private float rippleBend = 0.013f;

        private readonly List<(RectTransform rt, CanvasGroup cg, Vector3 scale, Vector2 pos)> _items =
            new List<(RectTransform, CanvasGroup, Vector3, Vector2)>();

        private void Awake()
        {
            foreach (Transform c in transform)
            {
                var rt = c as RectTransform;
                if (rt == null) continue;
                var cg = c.GetComponent<CanvasGroup>();
                if (cg == null) cg = c.gameObject.AddComponent<CanvasGroup>();
                _items.Add((rt, cg, rt.localScale, rt.anchoredPosition));
            }
            if (rippleOrigin == null && _items.Count > 0)
                rippleOrigin = _items[0].rt;
        }

        private void OnEnable()
        {
            float delay = startDelay; // quiet beat after load
            for (int i = 0; i < _items.Count; i++)
            {
                var (rt, cg, scale, _) = _items[i];
                if (i == 1) delay += fadeDuration + logoToButtonsDelay; // logo lands, breath, then languages
                rt.DOKill(false);
                DOTween.Kill(cg);
                cg.alpha = 0f;
                rt.localScale = scale * popScaleFrom;

                cg.DOFade(1f, fadeDuration).SetDelay(delay).SetEase(Ease.OutQuad).SetUpdate(true).SetTarget(cg);
                rt.DOScale(scale, fadeDuration).SetDelay(delay).SetEase(Ease.OutBack).SetUpdate(true).SetTarget(rt);
                if (i > 0) delay += stagger;
            }

            _rippleStart = Time.unscaledTime + delay + fadeDuration; // once everything has landed
        }

        private float _rippleStart;
        private LiquidSurface _surface;

        private void Update()
        {
            if (rippleOrigin == null) return;
            if (_surface == null && (_surface = GetComponentInParent<LiquidSurface>(true)) == null) return;

            float t = Time.unscaledTime - _rippleStart;
            float progress = t < 0f ? 1f : t % Mathf.Max(ripplePeriod, rippleTravelSeconds) / Mathf.Max(0.1f, rippleTravelSeconds);
            if (progress >= 1f) { _surface.ClearRing(); return; }

            // Swells up at the logo, then dies away towards the edge of the map.
            float strength = Mathf.SmoothStep(0f, 1f, progress / 0.12f) * Mathf.SmoothStep(1f, 0f, (progress - 0.4f) / 0.6f);
            Vector3 centre = rippleOrigin.TransformPoint(rippleOrigin.rect.center);
            _surface.SetRing(centre, rippleReach * progress, rippleHalfWidth, rippleBend * strength);
        }

        private void OnDisable()
        {
            if (_surface != null) _surface.ClearRing();
            foreach (var (rt, cg, scale, pos) in _items)
            {
                if (rt == null) continue;
                rt.DOKill(false);
                DOTween.Kill(cg);
                rt.localScale = scale;
                rt.anchoredPosition = pos;
                cg.alpha = 1f;
            }
        }
    }
}
