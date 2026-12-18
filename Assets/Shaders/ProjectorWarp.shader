Shader "CityTwin/ProjectorWarp"
{
    // Draws the table render texture onto a projector's warp mesh (built by ProjectorOutput).
    // The mesh does the geometry (corner pin + mesh warp); this shader only samples the table
    // image and applies the per-projector seam cut and optional circle mask, both in table uv
    // so they line up across projectors automatically once geometry is calibrated.
    // No edge blending: the seam sits in the black gap between the game wedges.
    // Seam test mirrors ProjectorCalibration.KeepsTablePoint - keep them in sync.
    // SRPDefaultUnlit pass so it renders through the project's URP 2D renderer without lights.
    Properties
    {
        _MainTex ("Table Texture", 2D) = "black" {}
        _Seam ("Seam (normal x, normal y, offset, enabled)", Vector) = (-0.7071068, 0.7071068, 0, 1)
        _CircleMask ("Circle Mask (cx, cy, radius, feather)", Vector) = (0.5, 0.5, 0, 0.004)
        _PatternMode ("Test Pattern (0 off, 1 overlay, 2 pattern only, 3 white, 4 black, 5 masked grid)", Float) = 0
        _GameMaskTex ("Game Mask (play area art, alpha)", 2D) = "white" {}
        _GameMaskCount ("Game Mask Count", Float) = 0
        _GridSpacing ("Grid Spacing (table uv)", Float) = 0.0833333
        _CentralRadius ("Central Piece Radius (table uv)", Float) = 0.1416667
        _Tint ("Projector Tint", Color) = (1, 1, 1, 1)
        _Picture ("Picture (brightness, gamma, lift, contrast)", Vector) = (1, 1, 0, 1)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "Unlit"
            Tags { "LightMode"="SRPDefaultUnlit" }
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _Seam;
                float4 _CircleMask;
                float _PatternMode;
                float _GridSpacing;
                float _CentralRadius;
                float4 _Tint;
                float4 _Picture;
                float _GameMaskCount;
            CBUFFER_END

            // Masked grid: up to four play areas, each the game's fan art placed on the table.
            // Table uv -> mask texture uv is affine: u = dot(A.xy, uv) + A.z, v = dot(B.xy, uv) + B.z.
            // Rect = the sprite's uv rect in the texture (outside it = not this play area).
            TEXTURE2D(_GameMaskTex);
            SAMPLER(sampler_GameMaskTex);
            float4 _GameMaskA[4];
            float4 _GameMaskB[4];
            float4 _GameMaskRect[4];

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv;
                return o;
            }

            // Anti-aliased line coverage for a signed distance field, ~widthPx screen pixels wide.
            float LineMask(float dist, float widthPx)
            {
                return 1.0 - saturate(abs(dist) / max(fwidth(dist), 1e-6) - widthPx * 0.5);
            }

            // Calibration test pattern in table uv: 25 cm grid, table rim, central piece, centre cross,
            // seam line (dashed). Returns coverage 0..1 per element as (grid, strong, seam).
            float3 TestPattern(float2 uv)
            {
                float2 g = uv / _GridSpacing;
                float2 gd = abs(frac(g - 0.5) - 0.5) * _GridSpacing; // distance to nearest grid line, table uv
                float grid = max(LineMask(gd.x, 1.5), LineMask(gd.y, 1.5));
                // Both diagonals: the gaps between the four game wedges, where the seam belongs.
                grid = max(grid, max(LineMask((uv.x - uv.y) * 0.7071068, 2.0), LineMask((uv.x + uv.y - 1.0) * 0.7071068, 2.0)));

                float r = distance(uv, float2(0.5, 0.5));
                float strong = max(LineMask(r - 0.5, 4.0), LineMask(r - _CentralRadius, 3.0));
                strong = max(strong, max(LineMask(uv.x - 0.5, 3.0), LineMask(uv.y - 0.5, 3.0)));

                float dash = step(0.5, frac(dot(uv, float2(_Seam.y, -_Seam.x)) * 40.0));
                float seam = _Seam.w > 0.5 ? LineMask(dot(uv, _Seam.xy) - _Seam.z, 3.0) * dash : 0.0;
                return float3(grid, strong, seam);
            }

            // 0..1 how much of the play area art covers this table point: its alpha only, so the shape is the solid
            // silhouette of the play area, not the map details drawn inside it.
            static const float OutlinePx = 16.0; // camera calibration outline, output pixels

            float GameMaskCoverage(float2 uv)
            {
                int count = (int)round(_GameMaskCount);
                if (count <= 0) return 1.0; // no game running: grid everywhere
                float best = 0.0;
                [unroll] for (int k = 0; k < 4; k++)
                {
                    if (k >= count) break;
                    float2 t = float2(dot(_GameMaskA[k].xy, uv) + _GameMaskA[k].z, dot(_GameMaskB[k].xy, uv) + _GameMaskB[k].z);
                    float4 r = _GameMaskRect[k];
                    if (any(t < r.xy) || any(t > r.zw)) continue;
                    half4 s = SAMPLE_TEXTURE2D_LOD(_GameMaskTex, sampler_GameMaskTex, t, 0);
                    // Opaque near-black margins of the art are not play area: the grid follows the lit map, like the tile crop (TableBounds).
                    // Linear project: back to the stored (gamma) brightness, then the same 0.06 cut as TableBounds.minBrightness.
                    float lit = pow(max(max(s.r, max(s.g, s.b)), 1e-5), 1.0 / 2.2);
                    float a = smoothstep(0.2, 0.5, s.a) * smoothstep(0.045, 0.075, lit);
                    best = max(best, a);
                }
                return best;
            }

            // Grid line coverage for a square grid of the given spacing (table uv).
            float Grid(float2 uv, float spacing, float widthPx)
            {
                float2 d = abs(frac(uv / spacing - 0.5) - 0.5) * spacing;
                return max(LineMask(d.x, widthPx), LineMask(d.y, widthPx));
            }

            // Picture controls (PictureSettings), on display values so the sliders feel like a projector's own.
            // Lift fades out towards true black: the black around the games must not turn grey on the table.
            half3 AdjustPicture(half3 linearCol)
            {
                if (all(_Picture == float4(1.0, 1.0, 0.0, 1.0))) return linearCol;
                float3 before = LinearToSRGB(saturate(linearCol));
                float3 c = before;
                float level = max(c.r, max(c.g, c.b));
                float lit = saturate(level / 0.06);
                float lift = _Picture.z * smoothstep(0.03, 0.18, level); // not the faint margin around the maps
                c = saturate(c * _Picture.x);
                c = saturate((c - 0.25) * _Picture.w + 0.25); // around the map's own brightness: the picture is dark, a 0.5 pivot crushes it
                c = pow(c, 1.0 / max(_Picture.y, 0.01));
                c = saturate(c + lift * (1.0 - c));
                return SRGBToLinear(lerp(before, c, lit));
            }

            half4 frag(Varyings i) : SV_Target
            {
                if (any(i.uv < 0.0) || any(i.uv > 1.0)) return half4(0.0, 0.0, 0.0, 1.0); // off the table: black, not smeared edge pixels
                half3 col = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).rgb;
                col = AdjustPicture(col);

                int mode = (int)round(_PatternMode);
                if (mode == 2 || mode == 4 || mode == 5 || mode == 6) col = 0;
                else if (mode == 3) col = 1;
                if (mode == 1 || mode == 2)
                {
                    float3 p = TestPattern(i.uv);
                    col = lerp(col, half3(0.45, 0.45, 0.45), p.x);
                    col = lerp(col, half3(1.0, 0.85, 0.1), p.z);
                    col = lerp(col, half3(1.0, 1.0, 1.0), p.y);
                }
                if (mode == 5)
                {
                    // Play area: solid blue with a fine grid (half spacing) and brighter majors; outside: a coarse, dim grid.
                    float inside = GameMaskCoverage(i.uv);
                    half3 outsideCol = lerp(half3(0.0, 0.0, 0.0), half3(0.26, 0.27, 0.30), Grid(i.uv, _GridSpacing * 2.0, 1.5));
                    half3 insideCol = half3(0.0, 0.22, 0.62);
                    insideCol = lerp(insideCol, half3(0.2, 0.55, 0.95), Grid(i.uv, _GridSpacing * 0.5, 1.5));
                    insideCol = lerp(insideCol, half3(0.55, 0.85, 1.0), Grid(i.uv, _GridSpacing, 2.5));
                    col = lerp(outsideCol, insideCol, inside);
                    float3 p = TestPattern(i.uv);
                    col = lerp(col, half3(1.0, 0.85, 0.1), p.z); // seam
                }
                if (mode == 6)
                {
                    // Camera calibration: the selected play area's own shape, a faint fill and a thick outline just
                    // inside its edge, so staff see on the table exactly where the play area is.
                    float c = _GameMaskCount > 0.5 ? GameMaskCoverage(i.uv) : 0.0;
                    float px = max(length(fwidth(i.uv)), 1e-6); // table uv per output pixel
                    float m = c;
                    [unroll] for (int d = 0; d < 12; d++)
                    {
                        float a = d * 0.5235988;
                        float2 dir = float2(cos(a), sin(a));
                        m = min(m, GameMaskCoverage(i.uv + dir * px * OutlinePx));
                        m = min(m, GameMaskCoverage(i.uv + dir * px * OutlinePx * 0.5));
                    }
                    float edge = saturate(c - m);
                    col = lerp(half3(0.0, 0.0, 0.0), half3(0.10, 0.025, 0.025), c);
                    col = lerp(col, half3(1.0, 0.25, 0.25), edge);
                }
                if (mode != 0) col *= _Tint.rgb;

                float w = 1.0;
                if (_Seam.w > 0.5)
                {
                    // Hard cut, anti-aliased over one output pixel.
                    float d = dot(i.uv, _Seam.xy) - _Seam.z;
                    w = saturate(d / max(fwidth(d), 1e-6) + 0.5);
                }

                if (_CircleMask.z > 0.0)
                {
                    float r = distance(i.uv, _CircleMask.xy);
                    w *= 1.0 - smoothstep(_CircleMask.z - _CircleMask.w, _CircleMask.z, r);
                }

                return half4(col * w, 1.0);
            }
            ENDHLSL
        }
    }
}
