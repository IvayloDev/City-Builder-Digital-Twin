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
        /// <summary>Thin open arrowhead at each line's tip, pointing along it. 0 = none.</summary>
        public float ArrowLength;
        /// <summary>Half-angle between the arrowhead's two strokes and the line, in degrees.</summary>
        public float ArrowAngle = 26f;
        /// <summary>Arrowhead strength relative to the line's own strength (the tip of the line itself fades out).</summary>
        public float ArrowAlpha = 0.9f;
        /// <summary>Arrowhead colour (its alpha follows the line's).</summary>
        public Color ArrowColor = Color.white;

        // Full strength for the first 70% of the line, then fading to nothing at its tip.
        private static float Fade(float t) => 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.7f, 1f, t));

        private static void AddStroke(VertexHelper vh, Vector2 a, Vector2 b, float half, Color ca, Color cb)
        {
            Vector2 d = b - a;
            if (d.sqrMagnitude < 1e-4f) return;
            Vector2 n = new Vector2(-d.y, d.x).normalized * half;
            int v = vh.currentVertCount;
            vh.AddVert(a - n, ca, Vector2.zero);
            vh.AddVert(a + n, ca, Vector2.zero);
            vh.AddVert(b + n, cb, Vector2.zero);
            vh.AddVert(b - n, cb, Vector2.zero);
            vh.AddTriangle(v, v + 1, v + 2);
            vh.AddTriangle(v, v + 2, v + 3);
        }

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
                if (ArrowLength > 0.5f)
                {
                    // Two hairline strokes from the tip back along the line, fading towards their open ends.
                    Color tip = ArrowColor, tail = ArrowColor;
                    tip.a = line.Color.a * ArrowAlpha;
                    tail.a = line.Color.a * ArrowAlpha * 0.35f;
                    float arrowHalf = Mathf.Max(0.25f, half * 0.75f);
                    for (int side = -1; side <= 1; side += 2)
                    {
                        Vector2 back = (Vector2)(Quaternion.Euler(0f, 0f, side * ArrowAngle) * (-dir));
                        AddStroke(vh, line.To, line.To + back * Mathf.Min(ArrowLength, length * 0.6f), arrowHalf, tip, tail);
                    }
                }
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
