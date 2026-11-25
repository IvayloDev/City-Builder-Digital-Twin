using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace CityTwin.UI
{
    /// <summary>
    /// Many dashed lines in one UI mesh. Each line marches its dashes outward from its start and fades towards its end.
    /// Coordinates are this graphic's local space. Fill <see cref="Lines"/> and call SetVerticesDirty.
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public class DashedLinesGraphic : MaskableGraphic
    {
        public struct Line
        {
            public Vector2 From, To;
            public Color Color;     // alpha is the strength; the last part of the line fades to 0
        }

        public readonly List<Line> Lines = new List<Line>();
        public float Width = 4f;
        public float DashLength = 14f;
        public float GapLength = 10f;
        /// <summary>Dash offset along the line (units); grow it over time to march the dashes outward.</summary>
        public float Phase;

        // Full strength for the first 70% of the line, then fading to nothing at its tip.
        private static float Fade(float t) => 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.7f, 1f, t));

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            float period = Mathf.Max(1f, DashLength + GapLength);
            float half = Mathf.Max(0.25f, Width * 0.5f);
            for (int i = 0; i < Lines.Count; i++)
            {
                var line = Lines[i];
                Vector2 d = line.To - line.From;
                float length = d.magnitude;
                if (length < 1f || line.Color.a <= 0.001f) continue;
                Vector2 dir = d / length, n = new Vector2(-dir.y, dir.x) * half;
                // First dash starts where the marching phase puts it (may begin before 0 and get clipped).
                float start = Mathf.Repeat(Phase, period) - period;
                for (float s = start; s < length; s += period)
                {
                    float a = Mathf.Max(0f, s), b = Mathf.Min(length, s + DashLength);
                    if (b <= a) continue;
                    // Split long pieces so the fade towards the tip stays smooth.
                    int pieces = Mathf.Clamp(Mathf.CeilToInt((b - a) / 12f), 1, 64);
                    for (int k = 0; k < pieces; k++)
                    {
                        float a0 = Mathf.Lerp(a, b, k / (float)pieces), b0 = Mathf.Lerp(a, b, (k + 1) / (float)pieces);
                        Color ca = line.Color, cb = line.Color;
                        ca.a *= Fade(a0 / length);
                        cb.a *= Fade(b0 / length);
                        int v = vh.currentVertCount;
                        Vector2 pa = line.From + dir * a0, pb = line.From + dir * b0;
                        vh.AddVert(pa - n, ca, Vector2.zero);
                        vh.AddVert(pa + n, ca, Vector2.zero);
                        vh.AddVert(pb + n, cb, Vector2.zero);
                        vh.AddVert(pb - n, cb, Vector2.zero);
                        vh.AddTriangle(v, v + 1, v + 2);
                        vh.AddTriangle(v, v + 2, v + 3);
                    }
                }
            }
        }
    }
}
