Shader "Custom/CK3WorldPaperMap"
{
    Properties
    {
        _TerrainDataTex ("Terrain Data (R=Height G=Biome B=CoastSDF A=Detail)", 2D) = "gray" {}
        _WorldColorTex ("WorldBox Live World Texture", 2D) = "gray" {}
        _PoliticalTex ("Political Data (RGB=KingdomColor A=InnerBorderDist)", 2D) = "black" {}
        _CityBorderTex ("Optional City/Province Border Hint (R/A)", 2D) = "black" {}
        _HighlightTex ("Hover/Select Highlight Mask (R=Hovered G=Selected)", 2D) = "black" {}

        _ParchmentTex ("CK3 Parchment / Xuan Paper Diffuse", 2D) = "white" {}
        _RoughOverlayTex ("CK3 Paper Grain Overlay", 2D) = "gray" {}
        _PaperTearMask ("CK3 Paper Tear Mask", 2D) = "white" {}

        _Style ("Paper Style (0=TGP Xuan Ink, 1=Western Parchment)", Range(0, 1)) = 0.0
        _PaperMapLerp ("CK3 Tear Transition (0=Vanilla World, 1=Full Paper Map)", Range(0, 1)) = 1.0
        _PoliticalStrength ("Political Territory Strength", Range(0, 1)) = 0.72
        _PaperGrainStrength ("Paper Texture & Grain Strength", Range(0, 1)) = 0.78
        _WorldTintStrength ("Subtle WorldBox Biome Color Tint", Range(0, 1)) = 0.22
        _ReliefStrength ("Mountain & Hill Ink Relief Strength", Range(0, 2)) = 1.05
        _CoastRippleStrength ("Ocean Coastline Contour Ripples", Range(0, 1.5)) = 0.90
        _GridStrength ("Vintage Cartographic Grid & Rhumb Lines", Range(0, 1)) = 0.24

        _BorderWidth ("Kingdom Inner Glow Band Width", Range(0.05, 0.8)) = 0.34
        _BorderLineWidth ("Kingdom Outer Ink Border Thickness", Range(0.01, 0.25)) = 0.085
        _CityBorderStrength ("City / Province Fine Border Strength", Range(0, 1)) = 0.35
        _HighlightColor ("Hover/Select Glow Color", Color) = (1.0, 0.92, 0.68, 1)
        _HighlightStrength ("Hover/Select Glow Strength", Range(0, 2)) = 1.0

        _MapTexelSize ("Map Texel Override (0=auto)", Vector) = (0, 0, 0, 0)
        _PaperTile ("Paper UV Tiling (xy=scale zw=offset)", Vector) = (5, 5, 0, 0)
        _VignetteStrength ("Map Edge Vignette Strength", Range(0, 1)) = 0.22
        _GlobalOpacity ("Global Opacity", Range(0, 1)) = 1.0

        // Style palette colors (pre-tuned per theme material)
        _OceanDeepColor ("Ocean Deep Paper Color", Color) = (0.58, 0.62, 0.59, 1)
        _OceanShallowColor ("Ocean Shallow Paper Color", Color) = (0.74, 0.76, 0.71, 1)
        _LandBaseColor ("Land Base Paper Color", Color) = (0.87, 0.83, 0.73, 1)
        _ForestColor ("Forest Wash Color", Color) = (0.70, 0.74, 0.62, 1)
        _DesertColor ("Sand / Desert Wash Color", Color) = (0.86, 0.79, 0.64, 1)
        _MountainColor ("Mountain Ink Wash Color", Color) = (0.54, 0.53, 0.48, 1)
        _InkColor ("Cartographic Ink Color", Color) = (0.13, 0.12, 0.11, 1)
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent+10"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "CK3WorldPaperMapPass"
            Cull Off
            ZWrite Off
            ZTest Always
            Blend SrcAlpha OneMinusSrcAlpha

            CGPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag

            #include "UnityCG.cginc"

            sampler2D _TerrainDataTex;
            float4 _TerrainDataTex_TexelSize;
            sampler2D _WorldColorTex;
            sampler2D _PoliticalTex;
            sampler2D _CityBorderTex;
            sampler2D _HighlightTex;

            sampler2D _ParchmentTex;
            sampler2D _RoughOverlayTex;
            sampler2D _PaperTearMask;

            float _Style;
            float _PaperMapLerp;
            float _PoliticalStrength;
            float _PaperGrainStrength;
            float _WorldTintStrength;
            float _ReliefStrength;
            float _CoastRippleStrength;
            float _GridStrength;

            float _BorderWidth;
            float _BorderLineWidth;
            float _CityBorderStrength;
            float4 _HighlightColor;
            float _HighlightStrength;

            float4 _MapTexelSize;
            float4 _PaperTile;
            float _VignetteStrength;
            float _GlobalOpacity;

            float4 _OceanDeepColor;
            float4 _OceanShallowColor;
            float4 _LandBaseColor;
            float4 _ForestColor;
            float4 _DesertColor;
            float4 _MountainColor;
            float4 _InkColor;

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
                if (amount >= 0.999) return 1.0;
                if (amount <= 0.001) return 0.0;

                float maskVal = tex2D(_PaperTearMask, uv * float2(12.0, 6.0)).r;
                float variation = tex2D(_PaperTearMask, uv * float2(16.0, 8.0)).g;
                float largeScale = tex2D(_PaperTearMask, uv).b;

                maskVal = maskVal * 0.5 + largeScale * 0.5;
                float threshold = 1.2 - amount * 1.4 + (largeScale - 0.5) * 0.3;
                float blendBase = threshold + variation;
                return smoothstep(blendBase - 0.35, blendBase + 0.35, maskVal);
            }

            float SoftOverlayChannel(float a, float b)
            {
                return a < 0.5 ? (2.0 * a * b) : (1.0 - 2.0 * (1.0 - a) * (1.0 - b));
            }

            float3 SoftOverlay(float3 baseCol, float3 blendCol)
            {
                return float3(
                    SoftOverlayChannel(baseCol.r, blendCol.r),
                    SoftOverlayChannel(baseCol.g, blendCol.g),
                    SoftOverlayChannel(baseCol.b, blendCol.b));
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
                float tearBlend = CK3PaperTransition(uv, _PaperMapLerp);
                float finalAlpha = tearBlend * _GlobalOpacity;
                if (finalAlpha <= 0.002)
                {
                    discard;
                }

                float2 texel = (_MapTexelSize.x > 0.000001 && _MapTexelSize.y > 0.000001)
                    ? _MapTexelSize.xy
                    : _TerrainDataTex_TexelSize.xy;

                // Sample live map channels
                float4 terrain = tex2D(_TerrainDataTex, uv);
                float3 worldCol = tex2D(_WorldColorTex, uv).rgb;
                float4 pol = tex2D(_PoliticalTex, uv);
                float4 citySample = tex2D(_CityBorderTex, uv);
                float4 hl = tex2D(_HighlightTex, uv);

                float height = terrain.r;
                float biome = terrain.g;
                float coastSdf = terrain.b - 0.5; // <0 ocean, 0 coast, >0 land
                float detailHint = terrain.a;

                // Antique paper & fiber grain layers
                float2 paperUV = uv * _PaperTile.xy + _PaperTile.zw;
                float3 parchment = tex2D(_ParchmentTex, paperUV).rgb;
                float roughMed = tex2D(_RoughOverlayTex, paperUV * 1.35).r;
                float roughFine = tex2D(_RoughOverlayTex, paperUV * 3.8 + float2(0.37, 0.61)).r;
                float paperGrain = lerp(roughMed, roughFine, 0.45);
                float paperLuma = dot(parchment, float3(0.299, 0.587, 0.114));

                // Subtle style modulation so _Style slider can also cross-blend if single material is used
                float3 warmParchTint = lerp(float3(1.01, 1.00, 0.96), float3(1.03, 0.96, 0.85), _Style);

                // Coastline mask (smooth anti-aliased boundary)
                float inkJitter = (paperGrain - 0.5) * 0.0045;
                float isLand = smoothstep(-0.007, 0.007, coastSdf);
                float isOcean = 1.0 - isLand;

                // ---------- 1. OCEAN PAPER RENDERING ----------
                float oceanDist = max(-coastSdf, 0.0);
                float deepT = smoothstep(0.0, 0.30, oceanDist);
                float3 oceanCol = lerp(_OceanShallowColor.rgb, _OceanDeepColor.rgb, deepT);

                // Subtle WorldBox ocean hint (keeps deep water vs shallows slightly legible without bright blue)
                float worldLuma = dot(worldCol, float3(0.299, 0.587, 0.114));
                oceanCol *= lerp(0.94, 1.05, saturate(worldLuma));

                // CK3 signature multi-ring coastline contour ripples hugging every landmass
                float rippleEnvelope = exp(-oceanDist * 13.5) * smoothstep(0.006, 0.020, oceanDist);
                float ripplePhase = cos(oceanDist * 155.0 + (paperGrain - 0.5) * 1.4);
                float rippleLine = smoothstep(0.76, 0.94, 0.5 + 0.5 * ripplePhase) * rippleEnvelope * _CoastRippleStrength;
                oceanCol = lerp(oceanCol, _InkColor.rgb, saturate(rippleLine * 0.42));

                // Subtle vintage cartographic latitude/longitude grid & diagonal rhumb lines over open ocean
                float gridFade = smoothstep(0.02, 0.12, oceanDist) * _GridStrength;
                if (gridFade > 0.001)
                {
                    float2 gCoord = frac(uv * float2(10.0, 10.0));
                    float2 gDist = min(gCoord, 1.0 - gCoord);
                    float orthoLine = 1.0 - smoothstep(0.002, 0.007, min(gDist.x, gDist.y));

                    // Faint compass rhumb lines radiating from two decorative centers
                    float2 d1 = uv - float2(0.18, 0.22);
                    float ang1 = atan2(d1.y, d1.x);
                    float rhumb1 = abs(frac(ang1 * (16.0 / (2.0 * UNITY_PI))) - 0.5);
                    float rhumbLine1 = (1.0 - smoothstep(0.004, 0.014, rhumb1)) * smoothstep(0.03, 0.12, length(d1));

                    float2 d2 = uv - float2(0.82, 0.78);
                    float ang2 = atan2(d2.y, d2.x);
                    float rhumb2 = abs(frac(ang2 * (16.0 / (2.0 * UNITY_PI))) - 0.5);
                    float rhumbLine2 = (1.0 - smoothstep(0.004, 0.014, rhumb2)) * smoothstep(0.03, 0.12, length(d2));

                    float cartoLines = saturate(orthoLine * 0.55 + (rhumbLine1 + rhumbLine2) * 0.30) * gridFade;
                    oceanCol = lerp(oceanCol, _InkColor.rgb, cartoLines * 0.26);
                }

                // ---------- 2. LAND BIOMES + INK RELIEF ----------
                // Biome G channel: 0.45 sand/desert, 0.60 plains, 0.75 forest/swamp, 0.88 hills, 1.0 mountain/snow
                float desertW = (1.0 - smoothstep(0.45, 0.56, biome)) * smoothstep(0.32, 0.43, biome);
                float forestW = smoothstep(0.65, 0.76, biome) * (1.0 - smoothstep(0.81, 0.89, biome));
                float hillW = smoothstep(0.79, 0.89, biome);
                float peakW = smoothstep(0.90, 0.98, biome);

                float3 landCol = _LandBaseColor.rgb;
                landCol = lerp(landCol, _DesertColor.rgb, desertW * 0.75);
                landCol = lerp(landCol, _ForestColor.rgb, forestW * 0.65);
                landCol = lerp(landCol, _MountainColor.rgb, saturate(hillW * 0.55 + peakW * 0.45));

                // Gently harmonize live WorldBox biome colors (keeps snow/lava/enchanted/savanna recognizable)
                float3 mutedWorld = lerp(worldLuma.xxx, worldCol, 0.55) * warmParchTint;
                landCol = lerp(landCol, SoftOverlay(landCol, mutedWorld), _WorldTintStrength);

                // Neighbor-gradient mountain & hill relief shading (classic sumi-e / engraved slope shading)
                float hL = tex2D(_TerrainDataTex, uv - float2(texel.x * 1.5, 0.0)).r;
                float hR = tex2D(_TerrainDataTex, uv + float2(texel.x * 1.5, 0.0)).r;
                float hD = tex2D(_TerrainDataTex, uv - float2(0.0, texel.y * 1.5)).r;
                float hU = tex2D(_TerrainDataTex, uv + float2(0.0, texel.y * 1.5)).r;
                float2 slope = float2(hR - hL, hU - hD);
                float slopeMag = length(slope);

                // NW illumination (-0.707, +0.707): sunlit NW face, ink-shaded SE ridge
                float shadeDir = dot(slope, float2(-0.7071, 0.7071));
                float reliefBoost = lerp(0.65, 1.65, saturate(hillW + peakW));
                float hillShade = clamp(shadeDir * 7.5 * _ReliefStrength * reliefBoost, -0.45, 0.28);

                // Apply ink wash darkening on steep slopes & sunlit paper highlight on NW peaks
                landCol = lerp(landCol, _InkColor.rgb, saturate(-hillShade) * 0.68);
                landCol += saturate(hillShade) * float3(0.18, 0.16, 0.12) * (0.4 + 0.6 * peakW);

                // Subtle ink ridge hachure contour on mountain chains
                float ridgeInk = smoothstep(0.035, 0.14, slopeMag) * (0.30 + 0.70 * saturate(hillW + peakW)) * _ReliefStrength;
                landCol = lerp(landCol, _InkColor.rgb, saturate(ridgeInk * 0.36 * lerp(0.75, 1.25, paperGrain)));

                // Snow-capped peak paper highlight on highest alpine ridges
                float snowHighlight = peakW * smoothstep(0.80, 0.96, height);
                landCol = lerp(landCol, float3(0.95, 0.93, 0.88), snowHighlight * 0.38);

                // Subtle coastal inland wash (gives islands grounded relief)
                float landCoastBand = smoothstep(0.045, 0.0, max(coastSdf, 0.0));
                landCol = lerp(landCol, landCol * 0.86, landCoastBand * 0.45);

                // ---------- 3. CK3 POLITICAL TERRITORY WATERCOLOR + SILKY CURVED INNER BORDER GLOW ----------
                float polDist = pol.a; // 0=unclaimed, small=border edge, 1=deep interior
                float hasPol = smoothstep(0.008, 0.030, polDist) * isLand * _PoliticalStrength;
                if (hasPol > 0.001)
                {
                    // Harmonize raw kingdom RGB into rich antique watercolor ink pigment
                    float polLuma = dot(pol.rgb, float3(0.299, 0.587, 0.114));
                    float3 pigment = lerp(polLuma.xxx, pol.rgb, 0.76);
                    pigment = lerp(pigment, pigment * warmParchTint, 0.35);

                    // Zone A: Soft translucent watercolor interior wash (terrain relief & paper still visible)
                    float3 interiorWash = lerp(landCol, landCol * lerp(float3(1.0, 1.0, 1.0), pigment * 1.18, 0.62), 0.58);
                    interiorWash = lerp(interiorWash, pigment * 0.88, 0.16);

                    // Zone B: Signature CK3 saturated dark inner border ribbon
                    float innerBand = 1.0 - smoothstep(_BorderLineWidth, max(_BorderWidth, _BorderLineWidth + 0.06), polDist);
                    float3 borderRibbonCol = pigment * 0.58;
                    float3 polCol = lerp(interiorWash, borderRibbonCol, innerBand * 0.68);

                    // Zone C: Smooth hand-inked outer kingdom frontier curve
                    float outerLine = 1.0 - smoothstep(0.012, max(_BorderLineWidth, 0.045), polDist);
                    float3 frontierInk = lerp(_InkColor.rgb, pigment * 0.25, 0.35);
                    polCol = lerp(polCol, frontierInk, outerLine * 0.86);

                    landCol = lerp(landCol, polCol, hasPol);
                }

                // Optional subtle internal city / province divider ink line
                float cityBorder = max(citySample.r, citySample.a) * isLand * _CityBorderStrength;
                if (cityBorder > 0.001)
                {
                    landCol = lerp(landCol, _InkColor.rgb, saturate(cityBorder * 0.45));
                }

                // Smooth organic curved GPU hover/select warm parchment glow + Tier 4 siege/occupation 45-deg hatching (_HighlightTex.b)
                float hlHover = smoothstep(0.32, 0.62, hl.r);
                float hlSel = smoothstep(0.32, 0.62, hl.g);
                float hlOcc = smoothstep(0.18, 0.55, hl.b) * isLand;
                if (hlOcc > 0.01)
                {
                    float diag = frac((uv.x * 110.0 + uv.y * 55.0) - _Time.y * 0.06);
                    float stripe = smoothstep(0.26, 0.36, diag) * (1.0 - smoothstep(0.64, 0.74, diag));
                    float3 occInk = lerp(float3(0.58, 0.14, 0.10), float3(0.88, 0.66, 0.24), stripe);
                    landCol = lerp(landCol, occInk, hlOcc * (0.34 + 0.36 * stripe));
                }
                float hlMax = max(hlHover, hlSel);
                if (hlMax > 0.01)
                {
                    float landOnly = isLand * _HighlightStrength;
                    float interior = saturate((hlHover * 0.22 + hlSel * 0.30) * landOnly);
                    float rim = saturate(4.0 * hlMax * (1.0 - hlMax));
                    landCol = lerp(landCol, lerp(landCol * 1.18, _HighlightColor.rgb, 0.45), interior);
                    landCol = lerp(landCol, _HighlightColor.rgb, saturate(rim * (0.44 * hlHover + 0.62 * hlSel) * landOnly));
                }

                // ---------- 4. COMBINE LAND + OCEAN + HAND-DRAWN COASTLINE INK ----------
                float3 mapCol = lerp(oceanCol, landCol, isLand);

                // Hand-inked coastline outline
                float coastInk = exp(-pow((coastSdf + inkJitter) / 0.013, 2.0));
                mapCol = lerp(mapCol, _InkColor.rgb, saturate(coastInk * 0.78));

                // ---------- 5. ANTIQUE PAPER FIBER & VIGNETTE FINISH ----------
                float3 paperMod = lerp(float3(1.0, 1.0, 1.0), parchment * 1.12, _PaperGrainStrength * 0.48);
                float grainMod = lerp(1.0, lerp(0.90, 1.08, paperGrain), _PaperGrainStrength * 0.75);
                mapCol *= paperMod * grainMod * lerp(0.96, 1.04, detailHint);
                mapCol = lerp(mapCol, SoftOverlay(mapCol, paperLuma.xxx), _PaperGrainStrength * 0.18);

                // Subtle aged vignette around the 4 map borders
                float2 edgeD = min(uv, 1.0 - uv);
                float edgeMask = 1.0 - smoothstep(0.0, 0.10, min(edgeD.x, edgeD.y));
                mapCol = lerp(mapCol, mapCol * lerp(float3(0.76, 0.71, 0.63), float3(0.68, 0.59, 0.47), _Style), edgeMask * _VignetteStrength);

                // Delicate warm deckle highlight right along the moving paper-tear transition edge
                float tearEdge = smoothstep(0.08, 0.48, tearBlend) * smoothstep(0.92, 0.52, tearBlend);
                float tearActive = step(0.002, _PaperMapLerp) * step(_PaperMapLerp, 0.998);
                mapCol = lerp(mapCol, _LandBaseColor.rgb * 1.08, tearEdge * tearActive * 0.42);

                return fixed4(saturate(mapCol), saturate(finalAlpha));
            }
            ENDCG
        }
    }

    Fallback Off
}
