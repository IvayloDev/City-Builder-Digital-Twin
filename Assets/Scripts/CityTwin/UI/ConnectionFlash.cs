using UnityEngine;
using UnityEngine.UI;

namespace CityTwin.UI
{
    /// <summary>
    /// A short flash on a connection line when it first appears: brighter and wider, settling back to its normal look.
    /// Added to the line by <see cref="HubConnectionRenderer"/>; idle (disabled) the rest of the time.
    /// </summary>
    public class ConnectionFlash : MonoBehaviour
    {
        private Graphic _graphic;
        private RectTransform _rect;
        private Color _baseColor;
        private float _baseWidth;
        private float _duration = 0.8f, _widthBoost = 3f, _t = -1f;

        public void Play(float seconds, float widthBoost)
        {
            if (_t >= 0f) Restore(); // a flash still running: start again from the line's normal look
            _graphic = GetComponent<Graphic>();
            _rect = transform as RectTransform;
            if (_graphic == null || _rect == null) return;
            _baseColor = _graphic.color;
            _baseWidth = _rect.sizeDelta.y;
            _duration = Mathf.Max(0.05f, seconds);
            _widthBoost = Mathf.Max(1f, widthBoost);
            _t = 0f;
            enabled = true;
            Apply(1f);
        }

        private void LateUpdate()
        {
            if (_t < 0f) { enabled = false; return; }
            _t += Time.unscaledDeltaTime;
            float k = 1f - Mathf.Clamp01(_t / _duration);
            Apply(k * k);
            if (_t >= _duration) { Restore(); enabled = false; }
        }

        // k = 1 at the start of the flash, 0 when it has settled.
        private void Apply(float k)
        {
            if (_graphic == null || _rect == null) return;
            Color hot = Color.Lerp(_baseColor, Color.white, 0.75f);
            hot.a = 1f;
            _graphic.color = Color.Lerp(_baseColor, hot, k);
            _rect.sizeDelta = new Vector2(_rect.sizeDelta.x, Mathf.Lerp(_baseWidth, _baseWidth * _widthBoost, k));
        }

        private void Restore()
        {
            if (_graphic != null) _graphic.color = _baseColor;
            if (_rect != null) _rect.sizeDelta = new Vector2(_rect.sizeDelta.x, _baseWidth);
            _t = -1f;
        }

        // A pooled line hidden mid-flash goes back to its normal look, so it doesn't come back half-flashed.
        private void OnDisable()
        {
            if (_t >= 0f) Restore();
        }
    }
}
