using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace CityTwin.Calibration
{
    /// <summary>
    /// Brightness, gamma, lift and contrast of the projected picture, one set for all games. The warp shader applies them,
    /// so the screen, the Spout picture and the second window all show the same. Kept in a small text file in the player's
    /// data folder: it belongs to the projector on this PC and survives a new build.
    /// </summary>
    public static class PictureSettings
    {
        public struct Values
        {
            public float Brightness, Gamma, Lift, Contrast;

            public static Values Neutral => new Values { Brightness = 1f, Gamma = 1f, Lift = 0f, Contrast = 1f };

            /// <summary>In the order ProjectorWarp.shader reads _Picture.</summary>
            public Vector4 ForShader => new Vector4(Brightness, Gamma, Lift, Contrast);
        }

        private const float SaveDelay = 0.5f; // after the last change, so dragging a slider writes once

        private static Values _current = Values.Neutral;
        private static bool _loaded;
        private static float _saveAt = -1f;

        private static string FilePath => Path.Combine(Application.persistentDataPath, "picture.txt");

        public static Values Current
        {
            get
            {
                if (!_loaded) { _loaded = true; _current = Parse(VideoOutFiles.TryLoad(FilePath)); }
                return _current;
            }
            set
            {
                if (Current.ForShader == value.ForShader) return;
                _current = Clamp(value);
                _saveAt = Time.unscaledTime + SaveDelay;
            }
        }

        /// <summary>Call every frame; writes the file shortly after the last change.</summary>
        public static void SaveWhenDue(bool now = false)
        {
            if (_saveAt < 0f || (!now && Time.unscaledTime < _saveAt)) return;
            _saveAt = -1f;
            if (!VideoOutFiles.TrySave(FilePath, Format(_current))) Debug.LogWarning("[PictureSettings] Could not save " + FilePath);
        }

        public static string Format(Values v) => VideoOutFiles.Write(
            ("brightness", Text(v.Brightness)), ("gamma", Text(v.Gamma)), ("lift", Text(v.Lift)), ("contrast", Text(v.Contrast)));

        public static Values Parse(string text)
        {
            var lines = VideoOutFiles.Read(text);
            var n = Values.Neutral;
            return Clamp(new Values
            {
                Brightness = Number(lines, "brightness", n.Brightness),
                Gamma = Number(lines, "gamma", n.Gamma),
                Lift = Number(lines, "lift", n.Lift),
                Contrast = Number(lines, "contrast", n.Contrast),
            });
        }

        // A damaged file must never leave the table black.
        private static Values Clamp(Values v) => new Values
        {
            Brightness = Mathf.Clamp(v.Brightness, 0.5f, 2f),
            Gamma = Mathf.Clamp(v.Gamma, 0.5f, 2.5f),
            Lift = Mathf.Clamp(v.Lift, -0.15f, 0.15f),
            Contrast = Mathf.Clamp(v.Contrast, 0.5f, 2f),
        };

        private static string Text(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        private static float Number(Dictionary<string, string> lines, string key, float fallback) =>
            lines.TryGetValue(key, out string s) && float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v)
            && !float.IsNaN(v) ? v : fallback;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnStart() { _loaded = false; _saveAt = -1f; }
    }
}
