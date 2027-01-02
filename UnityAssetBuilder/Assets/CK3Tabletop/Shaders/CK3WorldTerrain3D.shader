Shader "Custom/CK3WorldTerrain3D"
{
    Properties
    {
        // Live WorldBox data textures (shared with PaperMapRenderer)
        _TerrainDataTex ("Terrain Data (R=SmoothHeight G=Biome B=CoastSDF A=WaterMask)", 2D) = "gray" {}
        _WorldColorTex ("WorldBox Live World Color", 2D) = "gray" {}
        _SmoothColorTex ("Bilinear Edge-Dilated Smooth World Color", 2D) = "gray" {}
        _UseSmoothColorTex ("Use SmoothColorTex (0/1)", Float) = 0.0
        _PoliticalTex ("Political Map (RGB=KingdomColor A=InnerBorderDist)", 2D) = "black" {}
        _CityBorderTex ("Optional City/Province Border (R/A)", 2D) = "black" {}
        _HighlightTex ("Hover/Select Highlight Mask (R=Hovered G=Selected)", 2D) = "black" {}
        _RoughOverlayTex ("Organic Transition Noise Overlay", 2D) = "gray" {}

        // Authentic CK3 terrain detail diffuse + RRxG normal maps
        _PlainsTex ("CK3 Plains Diffuse", 2D) = "gray" {}
        [NoScaleOffset] _PlainsNormal ("CK3 Plains RRxG Normal", 2D) = "bump" {}
        _ForestTex ("CK3 Forest Diffuse", 2D) = "gray" {}
        [NoScaleOffset] _ForestNormal ("CK3 Forest RRxG Normal", 2D) = "bump" {}
        _BeachTex ("CK3 Beach/Desert Diffuse", 2D) = "gray" {}
        [NoScaleOffset] _BeachNormal ("CK3 Beach/Desert RRxG Normal", 2D) = "bump" {}
        _CliffTex ("CK3 Cliff/Rock Diffuse", 2D) = "gray" {}
        [NoScaleOffset] _CliffNormal ("CK3 Cliff/Rock RRxG Normal", 2D) = "bump" {}
        _SnowTex ("CK3 Snow Diffuse", 2D) = "white" {}
        [NoScaleOffset] _SnowNormal ("CK3 Snow RRxG Normal", 2D) = "bump" {}
        [NoScaleOffset] _CK3EnvMap ("CK3 Environment Cubemap", Cube) = "black" {}

        // Unified single-pass CK3 water (ocean + bays + estuaries + 1-tile rivers, zero seams)
        [NoScaleOffset] _WaterAmbientNormalTex ("CK3 Water Ambient Normal (RGB)", 2D) = "bump" {}
        [NoScaleOffset] _WaterFlowNormalTex ("CK3 Water Flow Normal (RGB)", 2D) = "bump" {}
        [NoScaleOffset] _WaterFoamTex ("CK3 Water Foam (G=Large B=Small)", 2D) = "black" {}
        _WaterShallowColor ("Water Shallow Color", Color) = (0.16, 0.45, 0.53, 1)
        _WaterDeepColor ("Water Deep Color", Color) = (0.055, 0.155, 0.245, 1)
        _WaterSkyReflectColor ("Water Sky Reflection Tint", Color) = (0.46, 0.56, 0.64, 1)
        _WaterFoamColor ("Water Shore Foam Color", Color) = (0.90, 0.93, 0.94, 1)
        _WaterWaveScale ("Water Wave World Tiling", Float) = 0.036
        _WaterWaveSpeed ("Water Wave Speed", Float) = 0.28
        _WaterWaveStrength ("Water Wave Normal Strength", Range(0, 1.5)) = 0.26
        _WaterDepthAbsorption ("Water Depth Absorption", Range(1, 20)) = 7.5
        _WaterFoamDepth ("Water Shore Foam Band", Range(0.005, 0.25)) = 0.032
        _WaterFoamStrength ("Water Shore Foam Intensity", Range(0, 2)) = 0.60
        _WaterSpecularPower ("Water Sun Glint Tightness", Range(16, 256)) = 56.0
        _WaterIblScale ("Water Cubemap Reflection Scale", Float) = 0.30
        _WaterSunIntensity ("Water Sun Specular Intensity", Float) = 2.4
        _WaterFlatten ("Flatten Water Vertices To Z=0 (0/1)", Range(0, 1)) = 1.0

        // Elevation & CK3 flat-map flatten transition (WorldBox: -Z is UP towards camera)
        _SeaLevel ("Sea Level in TerrainData.r", Range(0.05, 0.85)) = 0.38
        _ElevationScale ("Max Land Elevation (-Z Units)", Float) = 15.0
        _LandHeightPower ("Land Peak Power Curve", Range(0.6, 2.5)) = 1.35
        _SeaDepthScale ("Max Seafloor Depth (+Z Units, only when _WaterFlatten<1)", Float) = 4.5
        _SkirtDepth ("Map Edge Skirt Drop (+Z Units)", Float) = 6.0
        _FlatMapLerp ("CK3 Flat-Map Flatten Transition (0=3D, 1=Flat)", Range(0, 1)) = 0.0
        _ZoomStageT ("Unified 3-Stage Zoom (0=Close 0.5=Mid 1=Paper)", Range(0, 1)) = 0.0

        // Detail & Macro coloring
        _MapWorldSize ("Map World Size (W, H, 1/W, 1/H)", Vector) = (512, 512, 0.001953, 0.001953)
        _DetailTiling ("World-Space Detail Tiling", Float) = 0.065
        _DetailNormalStrength ("Detail Normal Strength", Range(0, 2)) = 0.85
        _MacroNormalScale ("Macro Slope Normal Scale", Range(0.2, 3)) = 1.15
        _MacroColorStrength ("WorldBox SoftLight Macro Color Strength", Range(0, 1.5)) = 0.92
        _CliffSlopeStart ("Cliff Exposure Slope Start", Range(0.05, 0.8)) = 0.20
        _CliffSlopeEnd ("Cliff Exposure Slope Full", Range(0.15, 0.95)) = 0.48
        _SnowHeightStart ("Alpine Snow Start Height", Range(0.5, 0.98)) = 0.80

        // CK3 2-Stage Political Territory Coloring
        _PoliticalStrength ("Political Territory Strength", Range(0, 1)) = 0.52
        _PoliticalPreLightBlend ("Pre-Lighting Albedo Tint", Range(0, 1)) = 0.48
        _PoliticalPostLightBlend ("Post-Lighting Border Clarity", Range(0, 1)) = 0.45
        _BorderWidth ("Kingdom Inner Glow Band Width", Range(0.05, 0.8)) = 0.32
        _BorderLineWidth ("Kingdom Outer Border Thickness", Range(0.01, 0.25)) = 0.08
        _CityBorderStrength ("City Border Subtle Strength", Range(0, 1)) = 0.28
        _HighlightColor ("Hover/Select Glow Color", Color) = (1.0, 0.86, 0.54, 1)
        _HighlightStrength ("Hover/Select Glow Strength", Range(0, 2)) = 1.0

        // Self-contained CK3 Lighting & Tonemap (WorldBox has 0 lights & Gamma ColorSpace)
        _SunDir ("Sun Direction (WorldBox Space, -Z is Up)", Vector) = (-2.8, 1.2, -2.6, 0)
        _SunColor ("Sun Color", Color) = (1.0, 0.94, 0.86, 1)
        _SunIntensity ("Sun Intensity", Float) = 3.2
        _SkyAmbientColor ("Sky Hemisphere Ambient", Color) = (0.36, 0.41, 0.48, 1)
        _GroundAmbientColor ("Valley Bounce Ambient", Color) = (0.14, 0.12, 0.10, 1)
        _IblScale ("Cubemap IBL Scale", Float) = 0.35
        _Exposure ("Exposure", Float) = 1.38
        _Contrast ("Contrast", Float) = 1.04
        _Warmth ("Warmth Shift", Range(-1, 1)) = 0.0
        _Brightness ("Brightness Multiplier", Float) = 1.0
        _SkirtColor ("Edge Skirt Rock Tint", Color) = (0.20, 0.17, 0.14, 1)

        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull Mode", Float) = 2
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry+10"
            "DisableBatching" = "True"
        }

        Pass
        {
            Name "CK3WorldTerrain3DForward"
            Tags { "LightMode" = "ForwardBase" }

            Cull [_Cull]
            ZWrite On
            ZTest LEqual
            Blend Off

            CGPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag

            #include "UnityCG.cginc"
            #include "CK3HouseLight.cginc"
            #include "CK3TerrainSurface.cginc"
            #include "CK3TerrainLight.cginc"

            sampler2D _TerrainDataTex;
            sampler2D _CK3GroundShade;
            float4 _TerrainDataTex_TexelSize;
            sampler2D _WorldColorTex;
            sampler2D _SmoothColorTex;
            float _UseSmoothColorTex;
            sampler2D _PoliticalTex;
            sampler2D _CityBorderTex;
            sampler2D _HighlightTex;
            samplerCUBE _CK3EnvMap;

            // One shared Repeat/Trilinear sampler (from _PlainsTex) serves all 14 CK3 detail/overlay/water textures
            UNITY_DECLARE_TEX2D(_PlainsTex);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_PlainsNormal);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_ForestTex);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_ForestNormal);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_BeachTex);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_BeachNormal);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_CliffTex);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_CliffNormal);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_SnowTex);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_SnowNormal);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_RoughOverlayTex);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_WaterAmbientNormalTex);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_WaterFlowNormalTex);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_WaterFoamTex);
            // Plan A Era Atmosphere Globals (share sampler_PlainsTex -> stays at 8 samplers total!)
            UNITY_DECLARE_TEX2D_NOSAMPLER(_CK3CloudShadowTex);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_CK3SnowMaskTex);

            float _CK3SnowAmount;
            float _CK3NightAmount;
            float4 _CK3AgeTint;
            float _CK3CloudShadowStrength;

            // Explicit-gradient sampling: legal inside dynamic branches with zero gradient-in-flow-control warnings
            #if defined(UNITY_SEPARATE_TEXTURE_SAMPLER)
                #define CK3_SAMPLE_GRAD(tex, coord, gx, gy) tex.SampleGrad(sampler_PlainsTex, coord, gx, gy)
            #else
                #define CK3_SAMPLE_GRAD(tex, coord, gx, gy) tex2Dgrad(tex, coord, gx, gy)
            #endif

            float4 _WaterShallowColor;
            float4 _WaterDeepColor;
            float4 _WaterSkyReflectColor;
            float4 _WaterFoamColor;
            float _WaterWaveScale;
            float _WaterWaveSpeed;
            float _WaterWaveStrength;
            float _WaterDepthAbsorption;
            float _WaterFoamDepth;
            float _WaterFoamStrength;
            float _WaterSpecularPower;
            float _WaterIblScale;
            float _WaterSunIntensity;
            float4 _CK3MeshStep;
            float _SkirtDepth;
            float _FlatMapLerp;
            float _ZoomStageT;

            float4 _MapWorldSize;
            float _DetailTiling;
            float _DetailNormalStrength;
            float _MacroNormalScale;
            float _MacroColorStrength;
            float _CliffSlopeStart;
            float _CliffSlopeEnd;
            float _SnowHeightStart;

            float _PoliticalStrength;
            float _PoliticalPreLightBlend;
            float _PoliticalPostLightBlend;
            float _BorderWidth;
            float _BorderLineWidth;
            float _CityBorderStrength;
            float4 _HighlightColor;
            float _HighlightStrength;

            float4 _SunDir;
            float4 _SunColor;
            float _SunIntensity;
            float4 _SkyAmbientColor;
            float4 _GroundAmbientColor;
            float _IblScale;
            float _Exposure;
            float _Contrast;
            float _Warmth;
            float _Brightness;
            float4 _SkirtColor;

            struct Attributes
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR; // color.a < 0.5 marks outer map skirt vertices
            };

            struct Varyings
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 posWS : TEXCOORD1;
                float isSkirt : TEXCOORD2;
                float2 gridSlope : TEXCOORD3;
            };

            float3 SafeNormalize(float3 v, float3 fallback)
            {
                float lenSq = dot(v, v);
                return lenSq > 1e-8 ? v * rsqrt(lenSq) : fallback;
            }

            float3 CK3ToLinear(float3 c)
            {
                #if defined(UNITY_COLORSPACE_GAMMA)
                    return pow(max(c, 0.0), 2.2);
                #else
                    return max(c, 0.0);
                #endif
            }

            float3 CK3ToOutputSpace(float3 c)
            {
                #if defined(UNITY_COLORSPACE_GAMMA)
                    return pow(saturate(c), 1.0 / 2.2);
                #else
                    return saturate(c);
                #endif
            }

            float3 UnpackCK3RRxGNormal(float4 s)
            {
                float x = s.g * 2.0 - 1.0;
                float y = -(s.a * 2.0 - 1.0);
                float z = sqrt(saturate(1.0 - x * x - y * y));
                return float3(x, y, z);
            }

            // Authentic CK3 water normal unpacking (RGB - 0.5, flip G)
            float2 UnpackCK3WaterNormalXY(float4 s)
            {
                return float2(s.r * 2.0 - 1.0, -(s.g * 2.0 - 1.0));
            }

            float CK3SoftLightChan(float baseVal, float blendVal)
            {
                return (1.0 - 2.0 * blendVal) * baseVal * baseVal + 2.0 * baseVal * blendVal;
            }

            float3 CK3SoftLight(float3 baseCol, float3 blendCol, float opacity)
            {
                float3 res = float3(
                    CK3SoftLightChan(baseCol.r, blendCol.r),
                    CK3SoftLightChan(baseCol.g, blendCol.g),
                    CK3SoftLightChan(baseCol.b, blendCol.b));
                return lerp(baseCol, res, saturate(opacity));
            }

            float HeightAt(float2 uv)
            {
                return EvalTerrainHeightUnits(tex2Dlod(_TerrainDataTex, float4(uv, 0, 0)).r);
            }

            float3 CK3ToneMapAcesHill(float3 color)
            {
                static const float3x3 inputMat = float3x3(
                    0.59719, 0.35458, 0.04823,
                    0.07600, 0.90834, 0.01566,
                    0.02840, 0.13383, 0.83777
                );
                static const float3x3 outputMat = float3x3(
                    1.60475, -0.53108, -0.07367,
                    -0.10208, 1.10813, -0.00605,
                    -0.00327, -0.07276, 1.07602
                );
                color = mul(inputMat, max(color, 0.0));
                float3 a = color * (color + 0.0245786) - 0.000090537;
                float3 b = color * (0.983729 * color + 0.4329510) + 0.238081;
                color = a / max(b, 0.00001);
                color = mul(outputMat, color);
                return saturate(color);
            }

            Varyings Vert(Attributes v)
            {
                Varyings o;
                float h01 = tex2Dlod(_TerrainDataTex, float4(v.uv, 0.0, 0.0)).r;
                float flattenFactor = saturate(1.0 - _FlatMapLerp);
                float isSkirtVert = v.color.a < 0.5 ? 1.0 : 0.0;

                float upHeight = isSkirtVert > 0.5
                    ? (-_SkirtDepth * flattenFactor)
                    : (EvalTerrainHeightUnits(h01) * flattenFactor);

                float4 localPos = v.vertex;
                // WorldBox -Z is UP towards camera
                localPos.z -= upHeight;

                o.pos = UnityObjectToClipPos(localPos);
                o.uv = v.uv;
                o.posWS = mul(unity_ObjectToWorld, localPos).xyz;
                o.isSkirt = isSkirtVert;
                // Derive the broad slopes from the same grid vertices as the
                // silhouette. ZW are reciprocal two-cell distances in tiles.
                float2 dx = float2(_CK3MeshStep.x, 0);
                float2 dy = float2(0, _CK3MeshStep.y);
                o.gridSlope = float2(HeightAt(v.uv + dx) - HeightAt(v.uv - dx),
                                     HeightAt(v.uv + dy) - HeightAt(v.uv - dy)) * _CK3MeshStep.zw * flattenFactor;
                return o;
            }

            fixed4 Frag(Varyings i) : SV_Target
            {
                float2 uv = i.uv;
                float flattenFactor = saturate(1.0 - _FlatMapLerp);
                float zoomStage = saturate(max(_ZoomStageT, _FlatMapLerp));
                float polFillT = smoothstep(0.20, 0.36, zoomStage);
                float cityFade = 1.0 - smoothstep(0.36, 0.60, zoomStage);

                // ---------- Shared inputs (all implicit-gradient work lives OUTSIDE dynamic branches) ----------
                float4 terrain = tex2D(_TerrainDataTex, uv);
                float3 rawWorldCol = tex2D(_WorldColorTex, uv).rgb;
                float3 smoothWorldCol = tex2D(_SmoothColorTex, uv).rgb;
                float3 worldColSrgb = _UseSmoothColorTex > 0.5 ? smoothWorldCol : rawWorldCol;
                float4 pol = tex2D(_PoliticalTex, uv);
                float4 citySample = tex2D(_CityBorderTex, uv);
                float4 hl = tex2D(_HighlightTex, uv);

                float h01 = terrain.r;
                float biome = terrain.g;
                float coastSdf = terrain.b - 0.5;
                float waterMask = terrain.a;
                float isLand = smoothstep(-0.014, 0.014, coastSdf);

                float2 worldXY = i.posWS.xy;
                float2 wdx = ddx(worldXY);
                float2 wdy = ddy(worldXY);
                float pixelFootprint = length(wdx) + length(wdy);

                float nCoarse = UNITY_SAMPLE_TEX2D_SAMPLER(_RoughOverlayTex, _PlainsTex, worldXY * 0.012).r;
                float nMed = UNITY_SAMPLE_TEX2D_SAMPLER(_RoughOverlayTex, _PlainsTex, worldXY * 0.036 + float2(0.31, 0.57)).r;
                float organicNoise = (nCoarse * 0.65 + nMed * 0.35) - 0.5; // [-0.5..+0.5]

                // Plan A Era Atmosphere: snow breakup mask & drifting dual-layer cloud shadows (sampled outside branches)
                float sn1 = UNITY_SAMPLE_TEX2D_SAMPLER(_CK3SnowMaskTex, _PlainsTex, worldXY * 0.010).r;
                float sn2 = UNITY_SAMPLE_TEX2D_SAMPLER(_CK3SnowMaskTex, _PlainsTex, worldXY * 0.030 + float2(0.41, 0.23)).g;
                float snowBreakup = (sn1 + sn2 > 0.01) ? (sn1 * 0.65 + sn2 * 0.35) : (nCoarse * 0.65 + nMed * 0.35);

                float2 cloudDrift = float2(-1.0, 0.4) * (_Time.y * 0.0065);
                float cl1 = UNITY_SAMPLE_TEX2D_SAMPLER(_CK3CloudShadowTex, _PlainsTex, worldXY * 0.0042 + cloudDrift).r;
                float cl2 = UNITY_SAMPLE_TEX2D_SAMPLER(_CK3CloudShadowTex, _PlainsTex, worldXY * 0.0095 + cloudDrift * 1.65 + float2(0.37, 0.61)).g;
                float cloudTexReady = step(0.005, cl1 + cl2);
                float cloudDensity = smoothstep(0.34, 0.80, (cl1 * 0.65 + cl2 * 0.35)) * cloudTexReady;
                float cloudEff = saturate(_CK3CloudShadowStrength) * flattenFactor;
                float cloudFactor = lerp(1.0, 1.0 - 0.24 * cloudDensity, cloudEff);

                float3 ageTintSrgb = dot(_CK3AgeTint.rgb, 1.0) > 0.01 ? _CK3AgeTint.rgb : float3(1.0, 1.0, 1.0);
                float3 ageTintLin = CK3ToLinear(ageTintSrgb);
                float nightRaw = saturate(_CK3NightAmount);
                float night = nightRaw * lerp(1.0, 0.35, saturate(_FlatMapLerp));
                float3 moonTint = lerp(float3(1.0, 1.0, 1.0), float3(0.48, 0.62, 0.94), night);
                float3 eraLightMod = ageTintLin * moonTint * lerp(1.0, 0.42, night);
                float3 skyMod = eraLightMod * lerp(1.0, cloudFactor, 0.22);
                float3 beamMod = eraLightMod * cloudFactor;

                // Unified per-pixel water coverage (waterMask for rivers/coast + height fallback for deep ocean)
                float maskWater = smoothstep(0.42, 0.58, waterMask + organicNoise * 0.06);
                float deepWater = 1.0 - smoothstep(_SeaLevel - 0.06, _SeaLevel - 0.015, h01);
                float waterEdge = saturate(max(maskWater, deepWater));
                // The receiver plane tracks the actual triangle. Surface
                // shading uses a smooth slope and an orthonormal -Z-up basis.
                float3 planeN = SafeNormalize(cross(ddx(i.posWS), ddy(i.posWS)), float3(0,0,-1));
                if (planeN.z > 0) planeN = -planeN;
                float ridge = 0;
                UNITY_BRANCH
                if (_CK3TerrainRay.w > 0)
                    ridge = tex2Dlod(_CK3GroundShade, float4(uv, 0, 0.45)).r * _CK3TerrainRay.w;
                float2 texel = _TerrainDataTex_TexelSize.xy;
                float2 spacing = max(texel * _MapWorldSize.xy * 1.35, 1.0);
                float2 delta = spacing * _MapWorldSize.zw;
                float4 left = tex2Dlod(_TerrainDataTex, float4(uv - float2(delta.x, 0), 0, 0));
                float4 right = tex2Dlod(_TerrainDataTex, float4(uv + float2(delta.x, 0), 0, 0));
                float4 down = tex2Dlod(_TerrainDataTex, float4(uv - float2(0, delta.y), 0, 0));
                float4 up = tex2Dlod(_TerrainDataTex, float4(uv + float2(0, delta.y), 0, 0));
                float2 waterGrad = float2(right.a - left.a, up.a - down.a) / (2.0 * spacing);
                float hL = EvalTerrainHeightUnits(left.r) * flattenFactor;
                float hR = EvalTerrainHeightUnits(right.r) * flattenFactor;
                float hD = EvalTerrainHeightUnits(down.r) * flattenFactor;
                float hU = EvalTerrainHeightUnits(up.r) * flattenFactor;
                float2 fine = float2(hR-hL, hU-hD) / (2.0 * spacing);
                float2 slope = lerp(fine, i.gridSlope, 0.34) * _MacroNormalScale;
                float3 macroN = SafeNormalize(float3(-slope, -1), float3(0,0,-1));
                float3 T = normalize(float3(1, 0, -slope.x));
                float3 B = cross(T, macroN);
                float slopeAmount = saturate(1.0 - abs(macroN.z));
                float3 mdx = ddx(macroN);
                float3 mdy = ddy(macroN);
                float macroVar = saturate(dot(mdx, mdx) + dot(mdy, mdy));

                float3 toCamera = SafeNormalize(_WorldSpaceCameraPos - i.posWS, float3(0.0, 0.0, -1.0));
                float3 toLight = SafeNormalize(_SunDir.xyz, float3(-0.5, 0.2, -0.8));
                float3 sunLin = CK3ToLinear(_SunColor.rgb) * _SunIntensity;

                // ======================= LAND (skipped entirely for pure-water pixels) =======================
                float3 landColor = float3(0.0, 0.0, 0.0);
                UNITY_BRANCH
                if (waterEdge < 0.995)
                {
                    float2 dUV = worldXY * _DetailTiling;
                    float2 gdx = wdx * _DetailTiling;
                    float2 gdy = wdy * _DetailTiling;

                    float noisyCoast = coastSdf + organicNoise * 0.022;
                    float noisyH = h01 + organicNoise * 0.055;
                    float noisyBiome = biome + organicNoise * 0.05;

                    // Open-sea proximity (separates sandy sea beaches from grass-banked inland rivers)
                    float oceanNear = 0.0;
                    if (waterMask > 0.04 || coastSdf < 0.06)
                    {
                        float2 o = texel * 6.0;
                        float m1 = tex2Dlod(_TerrainDataTex, float4(uv + float2( o.x, 0.0), 0.0, 0.0)).r;
                        float m2 = tex2Dlod(_TerrainDataTex, float4(uv + float2(-o.x, 0.0), 0.0, 0.0)).r;
                        float m3 = tex2Dlod(_TerrainDataTex, float4(uv + float2(0.0,  o.y), 0.0, 0.0)).r;
                        float m4 = tex2Dlod(_TerrainDataTex, float4(uv + float2(0.0, -o.y), 0.0, 0.0)).r;
                        float minH = min(min(m1, m2), min(m3, min(m4, h01)));
                        oceanNear = 1.0 - smoothstep(_SeaLevel - 0.035, _SeaLevel + 0.005, minH);
                    }

                    float bankRim = smoothstep(0.24, 0.50, waterMask + organicNoise * 0.05) * (1.0 - maskWater) * (1.0 - oceanNear);
                    float coastalSand = (1.0 - smoothstep(0.002, 0.036, noisyCoast)) * oceanNear;
                    float desertSand = (1.0 - smoothstep(0.45, 0.56, noisyBiome)) * smoothstep(0.32, 0.42, noisyBiome);
                    float wBeach = saturate(max(coastalSand, desertSand));
                    float wetShore = (1.0 - smoothstep(-0.008, 0.014, noisyCoast)) * smoothstep(-0.04, -0.005, noisyCoast) * oceanNear;

                    float wForest = smoothstep(0.64, 0.75, noisyBiome) * (1.0 - smoothstep(0.81, 0.89, noisyBiome));
                    float wHillRock = smoothstep(0.80, 0.90, noisyBiome);
                    float wSlopeCliff = smoothstep(_CliffSlopeStart, _CliffSlopeEnd, slopeAmount + organicNoise * 0.06);
                    float wCliff = saturate(max(wHillRock * 0.84, wSlopeCliff * 0.96));
                    float isLava = smoothstep(0.935, 0.965, biome);

                    float worldMax = max(worldColSrgb.r, max(worldColSrgb.g, worldColSrgb.b));
                    float worldMin = min(worldColSrgb.r, min(worldColSrgb.g, worldColSrgb.b));
                    float worldSat = (worldMax - worldMin) / max(worldMax, 0.001);
                    float coldWhiteBiome = smoothstep(0.74, 0.88, worldMax + organicNoise * 0.07) * (1.0 - smoothstep(0.14, 0.30, worldSat)) * isLand;
                    // Snow clings to shelves, while abrupt changes in the
                    // local height field still expose the rock beneath.
                    float localSlope = 1.0 - rsqrt(1.0 + dot(fine, fine) * _MacroNormalScale * _MacroNormalScale);
                    float steepRockExpose = smoothstep(0.24, 0.61, max(slopeAmount, localSlope * 0.88) + organicNoise * 0.10);
                    float alpineSnow = smoothstep(_SnowHeightStart - 0.03, 0.94, noisyH) * (1.0 - steepRockExpose * 0.78);
                    float wSnow = saturate(max(alpineSnow, coldWhiteBiome * (1.0 - steepRockExpose * 0.52))) * (1.0 - isLava);

                    // Plan A Dynamic Seasonal Snow (natural slope + noise accumulation, never on water or paper flatmap)
                    float dynSnowAmt = saturate(_CK3SnowAmount) * flattenFactor;
                    if (dynSnowAmt > 0.005)
                    {
                        float flatUp = smoothstep(0.18, 0.72, abs(macroN.z));
                        float snowThresh = lerp(1.12, -0.08, dynSnowAmt);
                        float dynSnow = smoothstep(snowThresh, snowThresh + 0.38, snowBreakup * 0.68 + flatUp * 0.42 + h01 * 0.18);
                        dynSnow *= dynSnowAmt * (1.0 - steepRockExpose * 0.52) * isLand * (1.0 - maskWater) * (1.0 - isLava);
                        wSnow = saturate(max(wSnow, dynSnow));
                    }

                    // Weight-skipped CK3 detail layers: Plains -> Forest -> Beach/Sand -> Cliff -> Snow
                    float3 detailSrgb = CK3_SAMPLE_GRAD(_PlainsTex, dUV, gdx, gdy).rgb;
                    float3 detailTS = UnpackCK3RRxGNormal(CK3_SAMPLE_GRAD(_PlainsNormal, dUV, gdx, gdy));

                    UNITY_BRANCH
                    if (wForest > 0.01)
                    {
                        float2 u = dUV * 1.15;
                        float3 fD = CK3_SAMPLE_GRAD(_ForestTex, u, gdx * 1.15, gdy * 1.15).rgb;
                        float3 fN = UnpackCK3RRxGNormal(CK3_SAMPLE_GRAD(_ForestNormal, u, gdx * 1.15, gdy * 1.15));
                        detailSrgb = lerp(detailSrgb, fD, wForest);
                        detailTS = lerp(detailTS, fN, wForest);
                    }

                    UNITY_BRANCH
                    if (wBeach > 0.01)
                    {
                        float2 u = dUV * 1.1;
                        float3 bD = CK3_SAMPLE_GRAD(_BeachTex, u, gdx * 1.1, gdy * 1.1).rgb;
                        float3 bN = UnpackCK3RRxGNormal(CK3_SAMPLE_GRAD(_BeachNormal, u, gdx * 1.1, gdy * 1.1));
                        detailSrgb = lerp(detailSrgb, bD, wBeach);
                        detailTS = lerp(detailTS, bN, wBeach);
                    }

                    float3 cliffDiff = float3(0.32, 0.30, 0.28);
                    UNITY_BRANCH
                    if (wCliff > 0.01 || isLava > 0.001)
                    {
                        float2 u = dUV * 0.85;
                        cliffDiff = CK3_SAMPLE_GRAD(_CliffTex, u, gdx * 0.85, gdy * 0.85).rgb;
                        float3 cN = UnpackCK3RRxGNormal(CK3_SAMPLE_GRAD(_CliffNormal, u, gdx * 0.85, gdy * 0.85));
                        // Crisp chiseled alpine granite ridge relief directly on the 3D mountains
                        float cliffLuma = dot(cliffDiff, float3(0.299, 0.587, 0.114));
                        cliffDiff *= lerp(1.06, 1.10, smoothstep(0.18, 0.70, cliffLuma));
                        cliffDiff = lerp(cliffDiff, float3(0.44, 0.45, 0.47), 0.15);
                        cN = SafeNormalize(float3(cN.xy * 1.12, cN.z), float3(0.0, 0.0, 1.0));
                        detailSrgb = lerp(detailSrgb, cliffDiff, wCliff);
                        detailTS = lerp(detailTS, cN, wCliff);
                    }

                    // Luminous warm-white alpine snow (#F4F2EC)
                    float3 pureSnowDiff = float3(0.965, 0.957, 0.933);
                    UNITY_BRANCH
                    if (wSnow > 0.01)
                    {
                        float2 u = dUV * 0.9;
                        float3 sD = CK3_SAMPLE_GRAD(_SnowTex, u, gdx * 0.9, gdy * 0.9).rgb;
                        float3 sN = UnpackCK3RRxGNormal(CK3_SAMPLE_GRAD(_SnowNormal, u, gdx * 0.9, gdy * 0.9));
                        pureSnowDiff = lerp(sD, float3(0.965, 0.957, 0.933), 0.58);
                        detailSrgb = lerp(detailSrgb, pureSnowDiff, wSnow);
                        detailTS = lerp(detailTS, sN, wSnow * 0.55);
                    }

                    // Wet sea-shore sand + subtle moist grass rim along inland riverbanks (no dark mud trench)
                    detailSrgb *= lerp(1.0, 0.78, wetShore);
                    detailSrgb *= lerp(1.0, 0.88, bankRim);

                    // CK3 Soft Light macro coloring from smooth WorldBox color (alpine snow stays clean)
                    float macroLandW = _MacroColorStrength * lerp(0.45, 1.0, isLand) * (1.0 - wSnow * 0.62);
                    // The tile colour already contains dark mountain ink. Let
                    // bare rock keep its albedo instead of multiplying it twice.
                    macroLandW *= 1.0 - 0.63 * wCliff;
                    float3 macroCol = CK3SoftLight(detailSrgb, worldColSrgb, macroLandW);
                    macroCol = lerp(macroCol, worldColSrgb * (0.65 + 0.55 * dot(detailSrgb, float3(0.299, 0.587, 0.114))), macroLandW * 0.22 * isLand);
                    macroCol = lerp(macroCol, pureSnowDiff, wSnow * 0.42);
                    macroCol = lerp(macroCol, cliffDiff * float3(0.22, 0.18, 0.16), isLava * 0.85);

                    // CK3 Unified 3-Stage Political Territory Coloring:
                    // Stage 1 Close (<=0.20): polFillT=0 -> 100% pure natural WorldBox 3D terrain heartland + sleek thin outer border ribbon ONLY!
                    // Stage 2 Mid (0.36..0.72): full 3D sculpted mountains + rich saturated kingdom color with sunlit ridge relief!
                    // Stage 3 Far (0.72..0.98): smooth flatten into antique paper map with zero city border clutter!
                    float polDist = pol.a;
                    float hasPol = smoothstep(0.008, 0.030, polDist) * isLand * (1.0 - maskWater) * _PoliticalStrength;
                    float innerBand = 1.0 - smoothstep(_BorderLineWidth, max(_BorderWidth, _BorderLineWidth + 0.06), polDist);
                    float tightBand = 1.0 - smoothstep(_BorderLineWidth, max(_BorderLineWidth + 0.055, _BorderWidth * 0.42), polDist);
                    float outerLine = 1.0 - smoothstep(0.012, max(_BorderLineWidth, 0.045), polDist);
                    float closeBand = lerp(tightBand * tightBand, innerBand, polFillT);

                    float3 albedoSrgb = macroCol;
                    if (hasPol > 0.001)
                    {
                        float polLuma = dot(pol.rgb, float3(0.299, 0.587, 0.114));
                        float3 polRich = lerp(polLuma.xxx, pol.rgb, 0.92);
                        float3 terrainTinted = lerp(albedoSrgb * lerp(float3(1.0, 1.0, 1.0), polRich * 1.34, 0.80), polRich, 0.48);
                        float heartlandPre = lerp(0.0, 0.70, polFillT);
                        float interiorBlend = lerp(heartlandPre, lerp(0.56, 0.88, polFillT), closeBand) * hasPol * lerp(0.76, 1.0, _PoliticalPreLightBlend);
                        albedoSrgb = lerp(albedoSrgb, terrainTinted, saturate(interiorBlend));
                        albedoSrgb = lerp(albedoSrgb, polRich * 0.28, outerLine * hasPol * 0.78);
                    }

                    float cityBorder = max(citySample.r, citySample.a) * isLand * (1.0 - maskWater) * _CityBorderStrength * cityFade;
                    albedoSrgb *= lerp(1.0, 0.74, cityBorder);

                    float3 albedoLin = CK3ToLinear(albedoSrgb);

                    // Macro slope normal + CK3 detail normal
                    detailTS.xy *= _DetailNormalStrength * (1.0 - 0.52 * wSnow);
                    detailTS = SafeNormalize(detailTS, float3(0.0, 0.0, 1.0));
                    float3 N = SafeNormalize(detailTS.x * T + detailTS.y * B + detailTS.z * macroN, macroN);

                    float3 halfDir = SafeNormalize(toCamera + toLight, N);
                    float facing = smoothstep(-0.08, 0.12, dot(macroN, toLight));
                    float nDotL = saturate(dot(N, toLight)) * facing;
                    float nDotH = saturate(dot(N, halfDir));

                    // Specular AA from macro-normal screen variance (computed outside the branch)
                    float normalVar = saturate(macroVar + 0.02 * _DetailNormalStrength);
                    float rough = lerp(0.86, 0.52, wSnow * 0.7 + wCliff * 0.25);
                    rough = saturate(sqrt(rough * rough + normalVar * 0.35));
                    float alpha2 = max(rough * rough, 0.04);

                    float3 diffuseDirect = (1.0 / UNITY_PI) * albedoLin * sunLin * nDotL;
                    float dDen = (nDotH * alpha2 - nDotH) * nDotH + 1.0;
                    float ggxD = alpha2 / max(UNITY_PI * dDen * dDen, 0.0002);
                    float specStrength = lerp(0.03, 0.11, wSnow);
                    float3 specDirect = min(ggxD * specStrength * sunLin * nDotL * 0.38, 1.5);

                    // Hemisphere ambient with crisp glacier-blue shadow fill (#6B86B0) on alpine snow
                    float upFactor = saturate(-macroN.z * 0.5 + 0.5);
                    float3 hemiAmb = lerp(CK3ToLinear(_GroundAmbientColor.rgb), CK3ToLinear(_SkyAmbientColor.rgb), upFactor);
                    float exposedRock = wCliff * (1.0 - wSnow);
                    hemiAmb += float3(0.13, 0.17, 0.23) * (1.0 - nDotL) * (0.42 + 0.76 * exposedRock);
                    float3 glacierShadow = CK3ToLinear(float3(0.420, 0.525, 0.690));
                    hemiAmb = lerp(hemiAmb, lerp(glacierShadow * 0.68, float3(0.39, 0.49, 0.62), upFactor), wSnow * (1.0 - nDotL * 0.60));

                    float3 ck3N = float3(N.x, -N.z, N.y);
                    float3 iblDiff = CK3ToLinear(texCUBElod(_CK3EnvMap, float4(ck3N, 7.0)).rgb) * _IblScale;

                    // Local concavity limits sky visibility in gullies only.
                    float centre = EvalTerrainHeightUnits(h01) * flattenFactor;
                    float curvature = (hL + hR - 2.0 * centre) / spacing.x + (hD + hU - 2.0 * centre) / spacing.y;
                    float valleyAo = 1.0 - 0.21 * smoothstep(0.02, 1.20, curvature);
                    float snowSunBoost = lerp(1.0, 1.08, wSnow * nDotL);

                    // Receive the roof silhouette on the displaced land surface.
                    // Preserve sky fill, water, lava and political overlays.
                    float shade = CK3HouseShadow(i.posWS, planeN) * isLand * (1.0 - maskWater);
                    float sun = 1.0 - max(shade * 0.70, ridge * 0.84) * lerp(1.0, 0.40, night);
                    float3 direct = (diffuseDirect * snowSunBoost + specDirect) * sun * beamMod;
                    landColor = direct + (hemiAmb + iblDiff) * albedoLin * valleyAo * skyMod;

                    // Incandescent flowing molten lava (biome >= 0.94) - stays fiery bright at night!
                    UNITY_BRANCH
                    if (isLava > 0.001)
                    {
                        float lt = _Time.y * 0.22;
                        float lFlow1 = CK3_SAMPLE_GRAD(_RoughOverlayTex, worldXY * 0.055 + float2(lt * 0.35, -lt * 0.55), wdx * 0.055, wdy * 0.055).r;
                        float lFlow2 = CK3_SAMPLE_GRAD(_RoughOverlayTex, worldXY * 0.11 + float2(-lt * 0.28, lt * 0.42), wdx * 0.11, wdy * 0.11).g;
                        float moltenVeins = smoothstep(0.28, 0.78, lFlow1 * 0.6 + lFlow2 * 0.4);
                        float pulse = 0.85 + 0.15 * sin(_Time.y * 3.2 + lFlow1 * 6.0);
                        float3 magma = lerp(float3(0.95, 0.14, 0.02), float3(3.2, 1.35, 0.18), moltenVeins) * pulse;
                        landColor += magma * isLava * (0.45 + 0.85 * moltenVeins);
                    }

                    // CK3 Stage-2 Post-Lighting 3-Stage Relief Political Tint + sharp dark-ink frontier line
                    if (hasPol > 0.001)
                    {
                        float3 polLin = CK3ToLinear(pol.rgb);
                        float litRelief = lerp(0.58, 1.36, nDotL * sun);
                        float postHeart = polFillT * 0.76 * hasPol * lerp(0.80, 1.0, _PoliticalPostLightBlend);
                        float postRibbon = closeBand * hasPol * lerp(0.32, 0.70, polFillT) * lerp(0.80, 1.0, _PoliticalPostLightBlend);
                        float postW = saturate(max(postHeart, postRibbon));
                        landColor = lerp(landColor, polLin * (0.46 * litRelief) * skyMod + specDirect * 0.40 * sun * beamMod, postW);
                        float3 frontierInkLin = lerp(float3(0.015, 0.012, 0.010), polLin * 0.14, 0.35);
                        landColor = lerp(landColor, frontierInkLin, outerLine * hasPol * 0.88);
                    }

                    // Smooth organic curved GPU hover/select glow + Tier 4 siege/occupation 45-deg hatching (_HighlightTex.b, 0 extra samplers!)
                    float hlHover = smoothstep(0.32, 0.62, hl.r);
                    float hlSel = smoothstep(0.32, 0.62, hl.g);
                    float hlOcc = smoothstep(0.18, 0.55, hl.b) * isLand * (1.0 - maskWater);
                    if (hlOcc > 0.01)
                    {
                        float diag = frac((worldXY.x + worldXY.y) * 0.24 - _Time.y * 0.08);
                        float stripe = smoothstep(0.28, 0.36, diag) * (1.0 - smoothstep(0.64, 0.72, diag));
                        float3 occTint = lerp(float3(0.45, 0.05, 0.03), float3(1.15, 0.68, 0.14), stripe);
                        landColor = lerp(landColor, occTint, hlOcc * (0.28 + 0.34 * stripe));
                    }
                    float hlMax = max(hlHover, hlSel);
                    if (hlMax > 0.01)
                    {
                        float3 hlLin = CK3ToLinear(_HighlightColor.rgb);
                        float landOnly = isLand * (1.0 - maskWater) * _HighlightStrength;
                        float interior = (hlHover * 0.16 + hlSel * 0.24) * landOnly;
                        float rim = saturate(4.0 * hlMax * (1.0 - hlMax));
                        landColor = lerp(landColor, landColor * 1.25 + hlLin * 0.10, interior);
                        landColor += hlLin * rim * (0.28 * hlHover + 0.40 * hlSel) * landOnly;
                    }
                }

                // ======================= UNIFIED CK3 WATER (skipped entirely for pure-land pixels) =======================
                float3 waterColor = float3(0.0, 0.0, 0.0);
                UNITY_BRANCH
                if (waterEdge > 0.005)
                {
                    float t = _Time.y * _WaterWaveSpeed;
                    float2 wuv = worldXY * _WaterWaveScale;
                    float2 gx = wdx * _WaterWaveScale;
                    float2 gy = wdy * _WaterWaveScale;

                    float2 n1 = UnpackCK3WaterNormalXY(CK3_SAMPLE_GRAD(_WaterAmbientNormalTex, wuv * 1.00 + float2( t * 0.18,  t * 0.11), gx, gy));
                    float2 n2 = UnpackCK3WaterNormalXY(CK3_SAMPLE_GRAD(_WaterAmbientNormalTex, wuv * 1.65 + float2(-t * 0.14,  t * 0.21), gx * 1.65, gy * 1.65));
                    float2 n3 = UnpackCK3WaterNormalXY(CK3_SAMPLE_GRAD(_WaterFlowNormalTex,    wuv * 2.40 + float2( t * 0.09, -t * 0.17), gx * 2.40, gy * 2.40));

                    float openSea = 1.0 - smoothstep(_SeaLevel - 0.02, _SeaLevel + 0.015, h01);
                    float2 waveXY = (n1 * 0.50 + n2 * 0.32 + n3 * 0.25) * _WaterWaveStrength;
                    // Gentle recessed-bank shading on narrow inland rivers
                    waveXY += clamp(waterGrad * 0.30, -0.12, 0.12) * (1.0 - openSea);
                    float3 N = SafeNormalize(float3(waveXY.x, waveXY.y, -1.0), float3(0.0, 0.0, -1.0));
                    float3 halfDir = SafeNormalize(toCamera + toLight, N);

                    // Depth: ocean height depth + coastal SDF + river core
                    float seaDepth = max(_SeaLevel - h01, 0.0);
                    float sdfDepth = max(-coastSdf, 0.0) * 0.45;
                    float riverDepth = smoothstep(0.50, 0.92, waterMask) * 0.035;
                    float waterDepth = max(seaDepth, sdfDepth) + riverDepth;
                    float depthFactor = 1.0 - exp(-waterDepth * _WaterDepthAbsorption);
                    float3 waterBase = lerp(CK3ToLinear(_WaterShallowColor.rgb), CK3ToLinear(_WaterDeepColor.rgb), saturate(depthFactor));
                    // Mid-range strategic view shifts open sea gently toward regal Paradox slate-blue
                    float3 midSlateOcean = CK3ToLinear(lerp(float3(0.32, 0.42, 0.50), float3(0.18, 0.26, 0.35), saturate(depthFactor)));
                    waterBase = lerp(waterBase, midSlateOcean, polFillT * openSea * 0.32);

                    float nDotL = saturate(dot(N, toLight));
                    float openLight = (1.0 - ridge * 0.92) * cloudFactor;
                    waterBase *= (0.65 + 0.53 * nDotL * openLight);

                    float nDotV = saturate(dot(N, toCamera));
                    float fresnel = 0.03 + 0.46 * pow(saturate(1.0 - nDotV), 4.0);
                    float3 reflWS = reflect(-toCamera, N);
                    float3 ck3Refl = float3(reflWS.x, -reflWS.z, reflWS.y);
                    float3 envRefl = min(CK3ToLinear(texCUBElod(_CK3EnvMap, float4(ck3Refl, 3.8)).rgb) * _WaterIblScale, 0.45);
                    float3 skyRefl = CK3ToLinear(_WaterSkyReflectColor.rgb) * 0.42;
                    float3 totalRefl = (envRefl + skyRefl) * fresnel;

                    // Specular AA from on-screen wave footprint (zero grainy sparkle)
                    float specAA = saturate(pixelFootprint * _WaterWaveScale * 3.0);
                    float specExp = lerp(_WaterSpecularPower, 16.0, specAA);
                    float nDotH = saturate(dot(N, halfDir));
                    float specGlint = min(pow(nDotH, specExp) * (specExp * 0.0085), 0.95);
                    float3 waterSunLin = CK3ToLinear(_SunColor.rgb) * _WaterSunIntensity;
                    float3 c = waterBase + totalRefl + waterSunLin * specGlint * 0.32 * openLight * (1.0 - night);

                    // Shore surf foam on open sea & bays only (fades out on 1-2 tile inland rivers)
                    float foamMask = 0.0;
                    UNITY_BRANCH
                    if (openSea > 0.01 && _WaterFoamStrength > 0.001)
                    {
                        float coastDist = max(-coastSdf, 0.0);
                        float effectiveCoast = min(waterDepth * 1.15, coastDist * 1.40 + waterDepth * 0.25);
                        float shoreBand = (1.0 - smoothstep(0.0, _WaterFoamDepth, effectiveCoast)) * smoothstep(0.004, 0.020, waterDepth);

                        float2 fuv = worldXY * (_WaterWaveScale * 2.4);
                        float2 fgx = wdx * (_WaterWaveScale * 2.4);
                        float2 fgy = wdy * (_WaterWaveScale * 2.4);
                        float foamLarge = CK3_SAMPLE_GRAD(_WaterFoamTex, fuv * 0.75 + float2(t * 0.08, -t * 0.06), fgx * 0.75, fgy * 0.75).g;
                        float foamSmall = CK3_SAMPLE_GRAD(_WaterFoamTex, fuv * 1.95 + float2(-t * 0.11, t * 0.09), fgx * 1.95, fgy * 1.95).b;
                        float foamPattern = smoothstep(0.20, 0.78, foamLarge * 0.62 + foamSmall * 0.52);

                        float crest1 = smoothstep(0.35, 0.92, 0.5 + 0.5 * sin(t * 3.4 - effectiveCoast * 95.0 + foamLarge * 2.8));
                        float crest2 = smoothstep(0.45, 0.95, 0.5 + 0.5 * sin(t * 2.3 - effectiveCoast * 155.0 + foamSmall * 2.2));
                        float surfWaves = saturate(crest1 * 0.75 + crest2 * 0.45) * shoreBand;
                        float innerFroth = (1.0 - smoothstep(0.0, 0.024, effectiveCoast)) * smoothstep(0.0, 0.004, waterDepth);
                        foamMask = saturate((surfWaves * (0.45 + 0.75 * foamPattern) + innerFroth * (0.55 + 0.45 * foamPattern)) * _WaterFoamStrength) * openSea;
                    }

                    float3 foamLin = CK3ToLinear(_WaterFoamColor.rgb) * (0.72 + 0.38 * nDotL * openLight);
                    waterColor = lerp(c, foamLin, foamMask * 0.90) * eraLightMod;
                }

                float3 color = lerp(landColor, waterColor, waterEdge);

                // Clean sculpted diorama skirt slab edge
                if (i.isSkirt > 0.5)
                {
                    color = CK3ToLinear(_SkirtColor.rgb) * (0.82 + 0.18 * nCoarse);
                }

                // Exposure, Contrast, Warmth, ACES Filmic Tonemap & Gamma Output
                color = clamp(color * _Exposure * _Brightness, 0.0, 16.0);
                // Keep black anchored when applying contrast at low exposure.
                color *= lerp(1.0, _Contrast, smoothstep(0.12, 0.55, color));
                if (abs(_Warmth) > 0.001)
                {
                    color *= max(float3(1.0 + _Warmth * 0.14, 1.0 + _Warmth * 0.02, 1.0 - _Warmth * 0.16), 0.1);
                }
                color = CK3ToneMapAcesHill(color);
                return fixed4(CK3ToOutputSpace(color), 1.0);
            }
            ENDCG
        }
    }

    Fallback Off
}
