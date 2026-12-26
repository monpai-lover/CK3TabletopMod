Shader "Custom/CK3MapDeskFrame"
{
    Properties
    {
        _PaperTex ("Parchment / Xuan Paper Diffuse", 2D) = "white" {}
        _RoughOverlayTex ("Paper Fiber Grain Overlay", 2D) = "gray" {}
        _PaperTearMask ("CK3 Paper Tear Mask", 2D) = "white" {}
        _SurroundMask ("CK3 Surround Mask", 2D) = "white" {}
        _SurroundFade ("CK3 Surround Fade", 2D) = "white" {}

        _PaperColor ("Paper Base Tint", Color) = (0.87, 0.81, 0.70, 1)
        _EdgeInkColor ("Scroll Border & Aged Edge Tint", Color) = (0.30, 0.21, 0.12, 1)
        _ShadowColor ("Tabletop Drop Shadow Color", Color) = (0.04, 0.025, 0.015, 0.82)

        _PaperTile ("Paper UV Tiling (xy=scale zw=offset)", Vector) = (4, 4, 0, 0)
        _InnerRect ("Map Inner UV Rect (minX minY maxX maxY)", Vector) = (0.045, 0.045, 0.955, 0.955)
        _BorderWidth ("Paper Margin Width", Range(0.005, 0.25)) = 0.04
        _EdgeShadowStrength ("Outer Drop Shadow Strength", Range(0, 1)) = 0.72
        _InnerVignetteStrength ("Map Edge Vignette Strength", Range(0, 1)) = 0.28
        _TearEdgeStrength ("Deckle Tear Edge Irregularity", Range(0, 1)) = 0.55
        _PaperBlend ("Zoom Paper Grain Overlay Blend", Range(0, 1)) = 0.0
        _UseSurroundMask ("CK3 Surround Mask Influence", Range(0, 1)) = 0.30
        _Mode ("Mode (0=Backing Scroll Under Map, 1=Edge & Paper Overlay Above Map)", Float) = 0
        _GlobalOpacity ("Global Opacity", Range(0, 1)) = 1.0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent-50"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "CK3MapDeskFramePass"
            Cull Off
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha

            CGPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag

            #include "UnityCG.cginc"

            sampler2D _PaperTex;
            sampler2D _RoughOverlayTex;
            sampler2D _PaperTearMask;
            sampler2D _SurroundMask;
            sampler2D _SurroundFade;

            float4 _PaperColor;
            float4 _EdgeInkColor;
            float4 _ShadowColor;

            float4 _PaperTile;
            float4 _InnerRect;
            float _BorderWidth;
            float _EdgeShadowStrength;
            float _InnerVignetteStrength;
            float _TearEdgeStrength;
            float _PaperBlend;
            float _UseSurroundMask;
            float _Mode;
            float _GlobalOpacity;

            struct Attributes
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            // Direct port of CK3 paper_transition.fxh CalculatePaperTransitionBlend
            float CK3PaperTransition(float2 uv, float amount)
            {
                if (amount >= 1.0) return 1.0;
                if (amount <= 0.001) return 0.0;

                float maskVal = tex2D(_PaperTearMask, uv * float2(12.0, 6.0)).r;
                float variation = tex2D(_PaperTearMask, uv * float2(16.0, 8.0)).g;
                float largeScale = tex2D(_PaperTearMask, uv).b;

                maskVal = maskVal * 0.5 + largeScale * 0.5;
                float threshold = 1.2 - amount * 1.4 + (largeScale - 0.5) * 0.3;
                float blendBase = threshold + variation;
                return smoothstep(blendBase - 0.35, blendBase + 0.35, maskVal);
            }

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            fixed4 Frag(Varyings i) : SV_Target
            {
                float2 uv = i.uv;
                // Unity IHVImageFormatImporter flips DDS to bottom-left origin (v=1 is North/top), matching Quad UVs directly
                float2 ddsUV = uv;

                // Signed distance outside _InnerRect (<= 0 inside map, > 0 on border margin)
                float2 rectMin = _InnerRect.xy;
                float2 rectMax = _InnerRect.zw;
                float2 outsideDistVec = max(rectMin - uv, uv - rectMax);
                float outsideDist = max(outsideDistVec.x, outsideDistVec.y);
                float2 insideDistVec = min(uv - rectMin, rectMax - uv);
                float insideDist = min(insideDistVec.x, insideDistVec.y);

                // Paper & grain samples
                float2 paperUV = uv * _PaperTile.xy + _PaperTile.zw;
                float3 paperSample = tex2D(_PaperTex, paperUV).rgb;
                float roughGrain = tex2D(_RoughOverlayTex, paperUV * 1.5).r;
                float tearNoise = tex2D(_PaperTearMask, uv * 6.0).r * 0.65
                                + tex2D(_PaperTearMask, uv * 14.0).g * 0.35;

                // CK3 surround mask & fade contribution
                float surroundMaskB = tex2D(_SurroundMask, ddsUV).b;
                float2 fadeUV = ddsUV * 0.75 + float2(0.125, 0.125);
                float surroundFadeR = tex2D(_SurroundFade, fadeUV).r;
                float surroundShadow = saturate(surroundMaskB * surroundFadeR);

                if (_Mode < 0.5)
                {
                    // Mode 0: Ancient scroll / parchment backing underneath and around the WorldBox map
                    float tearJitter = (tearNoise - 0.5) * _BorderWidth * 0.42 * _TearEdgeStrength;
                    float edgeCoord = outsideDist + tearJitter;

                    // Paper body mask: 1 inside scroll, smoothly tapers at outer deckle edge
                    float paperEdgePos = _BorderWidth * 0.68;
                    float paperMask = 1.0 - smoothstep(paperEdgePos - 0.005, paperEdgePos + 0.004, edgeCoord);

                    // Drop shadow cast softly beyond the paper edge onto the 3D tabletop
                    float shadowMask = (1.0 - smoothstep(paperEdgePos * 0.85, _BorderWidth * 1.15, outsideDist))
                                     * (1.0 - paperMask);
                    float shadowAlpha = shadowMask * _ShadowColor.a * _EdgeShadowStrength;

                    // Rich parchment color modulated by grain & aged edge darkening
                    float3 paperCol = paperSample * _PaperColor.rgb * lerp(0.88, 1.08, roughGrain);

                    // Aged edge burn + delicate double ink/gold rule around map opening
                    float outerEdgeBurn = smoothstep(0.0, paperEdgePos, max(edgeCoord, 0.0));
                    paperCol = lerp(paperCol, paperCol * _EdgeInkColor.rgb * 1.35, outerEdgeBurn * 0.58);

                    float line1 = 1.0 - smoothstep(0.0012, 0.0030, abs(outsideDist - _BorderWidth * 0.12));
                    float line2 = 1.0 - smoothstep(0.0008, 0.0022, abs(outsideDist - _BorderWidth * 0.26));
                    float inkRule = saturate(line1 * 0.55 + line2 * 0.32) * step(-0.001, outsideDist);
                    paperCol = lerp(paperCol, _EdgeInkColor.rgb, inkRule * 0.72);

                    // Subtle CK3 surround shadow tint near outer margin
                    paperCol *= lerp(1.0, 1.0 - surroundShadow * 0.32, _UseSurroundMask * outerEdgeBurn);

                    float outAlpha = saturate(paperMask + shadowAlpha) * _GlobalOpacity;
                    float3 outRgb = lerp(_ShadowColor.rgb, paperCol, paperMask / max(paperMask + shadowAlpha, 0.0001));
                    return fixed4(outRgb, outAlpha);
                }
                else
                {
                    // Mode 1: Crisp-preserving edge vignette + optional zoom-out CK3 paper transition above map
                    float rimWidth = max(_BorderWidth * 0.85, 0.015);
                    float innerRim = 1.0 - smoothstep(0.0, rimWidth, max(insideDist, 0.0));
                    float outsideMask = smoothstep(-0.002, 0.008, outsideDist);
                    float rimWeight = saturate(innerRim * (1.0 - outsideMask));

                    // Subtle deckle edge softening at the very rim of the WorldBox map
                    float rimTintAlpha = rimWeight * _InnerVignetteStrength * lerp(0.75, 1.15, tearNoise);
                    float surroundEdgeAlpha = rimWeight * surroundShadow * _UseSurroundMask * 0.35;

                    // Optional CK3 paper transition overlay when zoomed far out
                    float paperTrans = CK3PaperTransition(uv, _PaperBlend) * _PaperBlend;
                    float grainAlpha = paperTrans * 0.42 * (1.0 - outsideMask);

                    float3 paperCol = paperSample * _PaperColor.rgb * lerp(0.85, 1.12, roughGrain);
                    float3 edgeCol = lerp(_EdgeInkColor.rgb, _ShadowColor.rgb, 0.45);

                    float rawTotal = saturate(rimTintAlpha + surroundEdgeAlpha + grainAlpha);
                    float3 finalCol = lerp(edgeCol, paperCol, saturate(grainAlpha / max(rawTotal, 0.0001)));
                    float totalAlpha = rawTotal * _GlobalOpacity;
                    return fixed4(finalCol, totalAlpha);
                }
            }
            ENDCG
        }
    }

    Fallback Off
}
