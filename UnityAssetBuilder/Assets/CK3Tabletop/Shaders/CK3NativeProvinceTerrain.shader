Shader "Custom/CK3NativeProvinceTerrain"
{
    Properties
    {
        // Jomini 13,269-Province GPU Indirection (9216x4608 or 4608x2304 RG16 Point) + 256x256 Dynamic LUTs
        [NoScaleOffset] _ProvinceIndirectionTex ("Province Indirection (RG16 Point)", 2D) = "black" {}
        [NoScaleOffset] _ProvinceColorTex ("Province Color LUT (256x256 RGBA32 Point)", 2D) = "black" {}
        [NoScaleOffset] _ProvinceStateTex ("Province State LUT (R=GroupHash G=Highlight B=Occupation A=0.5:Impassable,1:Water)", 2D) = "black" {}

        // CK3 Native World Geographic Maps (4K 4096x2048, Y=0 South -> Y=1 North)
        [NoScaleOffset] _HeightRiverTex ("Height/Rivers/Depth/ForestSnow (RGBA)", 2D) = "gray" {}
        [NoScaleOffset] _MacroColorTex ("CK3 Official Macro Colormap (4K)", 2D) = "gray" {}
        [NoScaleOffset] _FlatMapTex ("CK3 Official Hand-Drawn Paper Flatmap", 2D) = "white" {}
        _PaperTearMask ("CK3 Paper Tear Transition Mask", 2D) = "white" {}

        // Shared CK3 Detail & Water Normal Maps (share sampler_PlainsTex -> total 9 samplers <= 16!)
        _PlainsTex ("CK3 Ground Detail Grain", 2D) = "gray" {}
        [NoScaleOffset] _RoughOverlayTex ("CK3 Paper & Terrain Organic Noise", 2D) = "gray" {}
        [NoScaleOffset] _WaterColorTex ("CK3 Official Water Color & Spec Map (Optional)", 2D) = "black" {}
        [NoScaleOffset] _WaterAmbientNormalTex ("CK3 Water Ambient Normal", 2D) = "bump" {}
        [NoScaleOffset] _WaterFlowNormalTex ("CK3 Water Flow Normal", 2D) = "bump" {}
        [NoScaleOffset] _WaterFoamTex ("CK3 Water Shore Foam", 2D) = "black" {}
        [NoScaleOffset] _CK3EnvMap ("CK3 Environment Cubemap", Cube) = "black" {}

        // Core Control Uniforms (strictly matching #118/#122/#130/#140 contract)
        _FlatMapLerp ("Paper Flat-Map Transition (0=3D Terrain, 1=CK3 Paper Map)", Range(0, 1)) = 0.0
        _ZoomStageT ("Unified 3-Stage Zoom (0=Close 0.5=Mid 1=Paper)", Range(0, 1)) = 0.0
        _HeightScale ("Max 3D Mountain Elevation (-Z Units)", Float) = 18.0
        _PoliticalBlend ("Political Territory Fill Opacity", Range(0, 1)) = 0.62
        _ShowProvinceLines ("Close-Up 13,269 Province Border Opacity", Range(0, 1)) = 0.65
        _IndirectionTexelSize ("Indirection Texel Size (1/W, 1/H, W, H)", Vector) = (0.00010851, 0.00021701, 9216, 4608)
        _MapWorldSize ("Map World Size (W, H, 1/W, 1/H)", Vector) = (1536, 768, 0.00065104, 0.00130208)
        _PixelStyleBlend ("WorldBox Pixel Art Style Blend", Range(0, 1)) = 0.0
        _PixelGridSize ("WorldBox Pixel Grid Resolution", Vector) = (2560, 1280, 0, 0)

        // Terrain & Water Visual Tuning
        _SeaLevel ("Sea Level in HeightRiverTex.r (38/255)", Range(0.05, 0.35)) = 0.15
        _LandHeightPower ("Mountain Peak Curve", Range(0.7, 2.2)) = 1.25
        _SkirtDepth ("Diorama Slab Skirt Depth (+Z)", Float) = 7.0
        _SkirtColor ("Diorama Slab Skirt Rock Color", Color) = (0.20, 0.17, 0.14, 1)
        _WaterShallowColor ("Ocean Shallow Color", Color) = (0.16, 0.44, 0.52, 1)
        _WaterDeepColor ("Ocean Deep Color", Color) = (0.048, 0.140, 0.235, 1)
        _WaterSkyReflectColor ("Water Sky Reflection Tint", Color) = (0.46, 0.56, 0.66, 1)
        _WaterFoamColor ("Coastal Surf Foam Color", Color) = (0.90, 0.93, 0.94, 1)
        _WaterWaveScale ("Water Wave World Tiling", Float) = 0.032
        _WaterWaveSpeed ("Water Wave Speed", Float) = 0.26
        _WaterWaveStrength ("Water Wave Normal Strength", Range(0, 1.5)) = 0.28
        _HighlightColor ("Hover/Select Golden Glow Color", Color) = (1.0, 0.88, 0.54, 1)

        // Self-Contained CK3 Lighting & Filmic Tonemap (WorldBox: 0 Lights, Gamma ColorSpace, -Z is UP)
        _SunDir ("Sun Direction (WorldBox Space, -Z is Up)", Vector) = (-2.8, 1.2, -2.6, 0)
        _SunColor ("Sun Color", Color) = (1.0, 0.94, 0.86, 1)
        _SunIntensity ("Sun Intensity", Float) = 3.20
        _SkyAmbientColor ("Sky Hemisphere Ambient", Color) = (0.40, 0.45, 0.52, 1)
        _GroundAmbientColor ("Valley Bounce Ambient", Color) = (0.17, 0.15, 0.13, 1)
        _IblScale ("Cubemap IBL Scale", Float) = 0.36
        _Exposure ("Exposure", Float) = 1.42
        _Contrast ("Contrast", Float) = 1.04
        _Warmth ("Warmth Shift", Range(-1, 1)) = 0.0
        _Brightness ("Brightness Multiplier", Float) = 1.0
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull Mode", Float) = 2
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry+12"
            "DisableBatching" = "True"
        }

        Pass
        {
            Name "CK3NativeProvinceTerrainForward"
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

            // 8 dedicated samplers + 1 shared Repeat sampler (_PlainsTex) = 9 total (<= 16 D3D11 limit!)
            sampler2D _ProvinceIndirectionTex;
            float4 _ProvinceIndirectionTex_TexelSize;
            sampler2D _ProvinceColorTex;
            sampler2D _ProvinceStateTex;
            sampler2D _HeightRiverTex;
            float4 _HeightRiverTex_TexelSize;
            sampler2D _MacroColorTex;
            sampler2D _FlatMapTex;
            sampler2D _PaperTearMask;
            samplerCUBE _CK3EnvMap;

            UNITY_DECLARE_TEX2D(_PlainsTex);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_RoughOverlayTex);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_WaterColorTex);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_WaterAmbientNormalTex);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_WaterFlowNormalTex);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_WaterFoamTex);
            // Plan A Global Atmosphere Maps (share sampler_PlainsTex -> 0 extra samplers!)
            UNITY_DECLARE_TEX2D_NOSAMPLER(_CK3CloudShadowTex);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_CK3SnowMaskTex);

            #if defined(UNITY_SEPARATE_TEXTURE_SAMPLER)
                #define CK3N_SAMPLE_GRAD(tex, coord, gx, gy) tex.SampleGrad(sampler_PlainsTex, coord, gx, gy)
            #else
                #define CK3N_SAMPLE_GRAD(tex, coord, gx, gy) tex2Dgrad(tex, coord, gx, gy)
            #endif

            // Plan A Global Atmosphere Uniforms (driven via Shader.SetGlobal*, NEVER in Properties)
            float _CK3SnowAmount;
            float _CK3NightAmount;
            float4 _CK3AgeTint;
            float _CK3CloudShadowStrength;

            float _FlatMapLerp;
            float _ZoomStageT;
            float _HeightScale;
            float _PoliticalBlend;
            float _ShowProvinceLines;
            float4 _IndirectionTexelSize;
            float4 _MapWorldSize;
            float _PixelStyleBlend;
            float4 _PixelGridSize;

            float _SeaLevel;
            float _LandHeightPower;
            float _SkirtDepth;
            float4 _SkirtColor;
            float4 _WaterShallowColor;
            float4 _WaterDeepColor;
            float4 _WaterSkyReflectColor;
            float4 _WaterFoamColor;
            float _WaterWaveScale;
            float _WaterWaveSpeed;
            float _WaterWaveStrength;
            float4 _HighlightColor;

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

            struct Attributes
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR; // color.a < 0.5 marks outer diorama slab skirt vertices
            };

            struct Varyings
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 posWS : TEXCOORD1;
                float isSkirt : TEXCOORD2;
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

            float2 UnpackWaterNormalXY(float4 s)
            {
                return float2(s.r * 2.0 - 1.0, -(s.g * 2.0 - 1.0));
            }

            // Decode 16-bit province ID from RG16 Point texture (R = low byte, G = high byte)
            uint SampleProvinceId(float2 uv)
            {
                float2 rg = tex2Dlod(_ProvinceIndirectionTex, float4(uv, 0.0, 0.0)).rg;
                uint lo = (uint)floor(rg.r * 255.0 + 0.5);
                uint hi = (uint)floor(rg.g * 255.0 + 0.5);
                return lo + (hi << 8u);
            }

            float2 ProvIdToLutUV(uint provId)
            {
                float lx = (float)(provId & 255u) + 0.5;
                float ly = (float)((provId >> 8u) & 255u) + 0.5;
                return float2(lx, ly) * (1.0 / 256.0);
            }

            float4 SampleProvState(uint provId)
            {
                return tex2Dlod(_ProvinceStateTex, float4(ProvIdToLutUV(provId), 0.0, 0.0));
            }

            // State.a convention: 0.0 = playable land, ~0.5 (0.32..0.78) = impassable mountain/wasteland, ~1.0 (>=0.78) = ocean/sea
            bool IsImpassableState(float stateA)
            {
                return (stateA > 0.32 && stateA < 0.78);
            }

            bool IsWaterState(float stateA)
            {
                return (stateA >= 0.78);
            }

            bool IsPlayableLandState(float stateA)
            {
                return (stateA <= 0.32);
            }

            float EvalElevationUnits(float h01)
            {
                if (h01 <= _SeaLevel)
                    return 0.0;
                float rel = saturate((h01 - _SeaLevel) / max(1.0 - _SeaLevel, 0.001));
                float pixB = saturate(_PixelStyleBlend);
                float steppedRel = floor(rel * 6.0 + 0.25) / 6.0;
                float relFinal = lerp(rel, steppedRel, pixB * 0.65);
                float scaleFinal = lerp(_HeightScale, _HeightScale * 0.22, pixB);
                return pow(saturate(relFinal), _LandHeightPower) * scaleFinal;
            }

            float PixHash(float2 cell)
            {
                return frac(sin(dot(cell, float2(127.1, 311.7))) * 43758.5453);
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
                float h01 = tex2Dlod(_HeightRiverTex, float4(v.uv, 0.0, 0.0)).r;
                float flattenFactor = saturate(1.0 - _FlatMapLerp);
                float isSkirtVert = v.color.a < 0.5 ? 1.0 : 0.0;

                float upHeight = isSkirtVert > 0.5
                    ? (-_SkirtDepth * flattenFactor)
                    : (EvalElevationUnits(h01) * flattenFactor);

                float4 localPos = v.vertex;
                // WorldBox -Z is UP towards camera
                localPos.z -= upHeight;

                o.pos = UnityObjectToClipPos(localPos);
                o.uv = v.uv;
                o.posWS = mul(unity_ObjectToWorld, localPos).xyz;
                o.isSkirt = isSkirtVert;
                return o;
            }

            fixed4 Frag(Varyings i) : SV_Target
            {
                float2 uv = i.uv;
                float2 worldXY = i.posWS.xy;
                float2 wdx = ddx(worldXY);
                float2 wdy = ddy(worldXY);
                float2 uvDx = abs(ddx(uv));
                float2 uvDy = abs(ddy(uv));
                float2 screenUvStep = max(uvDx + uvDy, float2(1e-6, 1e-6));
                float pixelFootprint = length(wdx) + length(wdy);

                // Clean diorama slab skirt edge
                if (i.isSkirt > 0.5)
                {
                    float nSkirt = UNITY_SAMPLE_TEX2D_SAMPLER(_RoughOverlayTex, _PlainsTex, worldXY * 0.02).r;
                    float3 sc = CK3ToLinear(_SkirtColor.rgb) * (0.80 + 0.20 * nSkirt);
                    return fixed4(CK3ToOutputSpace(CK3ToneMapAcesHill(sc * _Exposure)), 1.0);
                }

                // ---------- 1. Jomini 13,269-Province Indirection & 2x2 Sub-Pixel Smooth Lookup ----------
                // Auto-detect 9216x4608 vs 4608x2304 from bound texture TexelSize (with _IndirectionTexelSize fallback)
                float2 indTexel = _ProvinceIndirectionTex_TexelSize.z > 512.0
                    ? _ProvinceIndirectionTex_TexelSize.xy
                    : (_IndirectionTexelSize.x > 1e-7 ? _IndirectionTexelSize.xy : float2(1.0 / 9216.0, 1.0 / 4608.0));
                float2 indSize = 1.0 / max(indTexel, float2(1e-7, 1e-7));

                // 2x2 sub-pixel bilinear cell on the RG16 province indirection grid (eliminates staircase jaggies!)
                float2 indPos = uv * indSize - 0.5;
                float2 indBase = floor(indPos);
                float2 subF = frac(indPos);
                float2 subS = smoothstep(0.08, 0.92, subF);
                float w00 = (1.0 - subS.x) * (1.0 - subS.y);
                float w10 = subS.x * (1.0 - subS.y);
                float w01 = (1.0 - subS.x) * subS.y;
                float w11 = subS.x * subS.y;

                float2 uv00 = (indBase + 0.5) * indTexel;
                uint id00 = SampleProvinceId(uv00);
                uint id10 = SampleProvinceId(uv00 + float2(indTexel.x, 0.0));
                uint id01 = SampleProvinceId(uv00 + float2(0.0, indTexel.y));
                uint id11 = SampleProvinceId(uv00 + indTexel);

                float4 st00 = SampleProvState(id00);
                float4 st10 = SampleProvState(id10);
                float4 st01 = SampleProvState(id01);
                float4 st11 = SampleProvState(id11);

                float4 col00 = tex2Dlod(_ProvinceColorTex, float4(ProvIdToLutUV(id00), 0.0, 0.0));
                float4 col10 = tex2Dlod(_ProvinceColorTex, float4(ProvIdToLutUV(id10), 0.0, 0.0));
                float4 col01 = tex2Dlod(_ProvinceColorTex, float4(ProvIdToLutUV(id01), 0.0, 0.0));
                float4 col11 = tex2Dlod(_ProvinceColorTex, float4(ProvIdToLutUV(id11), 0.0, 0.0));

                // Center nearest sample for canonical province identity + smoothly blended political color/state across 2x2 cell
                uint provId = SampleProvinceId(uv);
                float4 provState = SampleProvState(provId);
                float4 provColRaw = tex2Dlod(_ProvinceColorTex, float4(ProvIdToLutUV(provId), 0.0, 0.0));

                // Bilinear-filtered political fill color (only blending playable land corners -> zero bleed across ocean/mountains!)
                float lw00 = w00 * (IsPlayableLandState(st00.a) ? col00.a : 0.0);
                float lw10 = w10 * (IsPlayableLandState(st10.a) ? col10.a : 0.0);
                float lw01 = w01 * (IsPlayableLandState(st01.a) ? col01.a : 0.0);
                float lw11 = w11 * (IsPlayableLandState(st11.a) ? col11.a : 0.0);
                float lwSum = lw00 + lw10 + lw01 + lw11;
                float3 provRgbSmooth = lwSum > 0.001
                    ? ((col00.rgb * lw00 + col10.rgb * lw10 + col01.rgb * lw01 + col11.rgb * lw11) / lwSum)
                    : provColRaw.rgb;
                float provAlphaSmooth = saturate(lwSum);

                bool centerImpassable = IsImpassableState(provState.a);
                bool centerPlayableLand = IsPlayableLandState(provState.a);
                float impassableMask = w00 * (IsImpassableState(st00.a) ? 1.0 : 0.0)
                                     + w10 * (IsImpassableState(st10.a) ? 1.0 : 0.0)
                                     + w01 * (IsImpassableState(st01.a) ? 1.0 : 0.0)
                                     + w11 * (IsImpassableState(st11.a) ? 1.0 : 0.0);

                // Geography maps (4K _HeightRiverTex & 4K _MacroColorTex, sampled outside branches)
                float4 hr = tex2D(_HeightRiverTex, uv);
                float h01 = hr.r;
                float riverMask = hr.g;
                float coastGrad = hr.b; // 0=deep ocean .. 1=shoreline
                float floraSnow = hr.a; // 0..0.5=forest, 0.5..1.0=snow peak

                float3 macroSrgb = tex2D(_MacroColorTex, uv).rgb;
                float3 flatSrgb = tex2D(_FlatMapTex, uv).rgb;
                float tearNoise = tex2D(_PaperTearMask, uv * float2(3.0, 1.5)).r;
                // Optional CK3 official ocean watercolor map (shares sampler_PlainsTex -> 0 extra samplers!)
                float4 waterColorSample = UNITY_SAMPLE_TEX2D_SAMPLER(_WaterColorTex, _PlainsTex, clamp(uv, 0.0005, 0.9995));
                float hasWaterColorTex = step(0.015, dot(waterColorSample.rgb, float3(1.0, 1.0, 1.0)));

                // CK3 smooth organic paper-tear transition blend (0=3D world, 1=flat paper map)
                // Snappy Paradox 3-stage transition:
                //   [0.00..0.20] Stage 1 Close-Up: 100% pure sunlit natural terrain + thin outer border ribbon
                //   [0.20..0.36] Crisp dissolve into rich saturated political color over full 3D mountains
                //   [0.36..0.72] Stage 2 Mid-Zoom: 100% rich solid political color draped over 3D mountain relief
                //   [0.72..0.98] Stage 3 Far Paper: smooth tear-mask flatten into antique hand-painted map
                float paperT = saturate(_FlatMapLerp);
                float zoomStage = saturate(max(_ZoomStageT, paperT));
                float polFillT = smoothstep(0.20, 0.36, zoomStage);
                float tearBlend = paperT <= 0.001 ? 0.0 : (paperT >= 0.999 ? 1.0 : smoothstep(0.0, 0.26, paperT * 1.26 - tearNoise * 0.26));
                float flattenFactor = saturate(1.0 - paperT);

                // Multi-scale CK3 ground & stone micro-detail + Plan A atmosphere noise (all outside branches!)
                float grainMid = UNITY_SAMPLE_TEX2D_SAMPLER(_PlainsTex, _PlainsTex, worldXY * 0.085).g;
                float grainFine = UNITY_SAMPLE_TEX2D_SAMPLER(_PlainsTex, _PlainsTex, worldXY * 0.260 + float2(0.17, 0.31)).r;
                float nCoarse = UNITY_SAMPLE_TEX2D_SAMPLER(_RoughOverlayTex, _PlainsTex, worldXY * 0.014).r;
                float nRockDetail = UNITY_SAMPLE_TEX2D_SAMPLER(_RoughOverlayTex, _PlainsTex, worldXY * 0.068 + float2(0.53, 0.19)).g;
                // Screen-space micro-relief gradient from high-frequency detail (zero extra samplers!)
                float detailH = grainFine * 0.55 + nRockDetail * 0.45;
                float dDetailDx = ddx(detailH);
                float dDetailDy = ddy(detailH);

                float sn1 = UNITY_SAMPLE_TEX2D_SAMPLER(_CK3SnowMaskTex, _PlainsTex, worldXY * 0.010).r;
                float sn2 = UNITY_SAMPLE_TEX2D_SAMPLER(_CK3SnowMaskTex, _PlainsTex, worldXY * 0.028 + float2(0.41, 0.23)).g;
                float snowBreakup = (sn1 + sn2 > 0.01) ? (sn1 * 0.65 + sn2 * 0.35) : nCoarse;

                float2 cloudDrift = float2(-1.0, 0.4) * (_Time.y * 0.0065);
                float cl1 = UNITY_SAMPLE_TEX2D_SAMPLER(_CK3CloudShadowTex, _PlainsTex, worldXY * 0.0042 + cloudDrift).r;
                float cl2 = UNITY_SAMPLE_TEX2D_SAMPLER(_CK3CloudShadowTex, _PlainsTex, worldXY * 0.0095 + cloudDrift * 1.65 + float2(0.37, 0.61)).g;
                float cloudDensity = smoothstep(0.34, 0.80, (cl1 * 0.65 + cl2 * 0.35)) * step(0.005, cl1 + cl2);
                float cloudFactor = lerp(1.0, 1.0 - 0.20 * cloudDensity, saturate(_CK3CloudShadowStrength) * (1.0 - tearBlend));

                float3 ageTintSrgb = dot(_CK3AgeTint.rgb, 1.0) > 0.01 ? _CK3AgeTint.rgb : float3(1.0, 1.0, 1.0);
                float3 ageTintLin = CK3ToLinear(ageTintSrgb);
                float nightRaw = saturate(_CK3NightAmount);
                float night3D = nightRaw * lerp(1.0, 0.32, tearBlend);
                float3 moonTint = lerp(float3(1.0, 1.0, 1.0), float3(0.48, 0.62, 0.94), night3D);
                float3 eraLightMod = ageTintLin * moonTint * lerp(1.0, 0.42, night3D) * cloudFactor;

                // ---------- 2. Sub-Pixel Anti-Aliased CK3 Multi-Tier Borders (Zero Impassable Black Frames!) ----------
                // 2a. Sub-pixel 2x2 smooth realm & province edge (butter-smooth at close-up!)
                float g00 = st00.r;
                float g10 = st10.r;
                float g01 = st01.r;
                float g11 = st11.r;
                float gCenter = provState.r;

                // A valid realm border exists ONLY between two playable land realms (suppress ocean & impassable mountain rings!)
                float subRealmDiff = 0.0;
                float subProvDiff = 0.0;
                if (centerPlayableLand)
                {
                    if (IsPlayableLandState(st00.a) && col00.a > 0.05)
                    {
                        if (abs(g00 - gCenter) > 0.002) subRealmDiff += w00;
                        else if (id00 != provId)        subProvDiff  += w00;
                    }
                    if (IsPlayableLandState(st10.a) && col10.a > 0.05)
                    {
                        if (abs(g10 - gCenter) > 0.002) subRealmDiff += w10;
                        else if (id10 != provId)        subProvDiff  += w10;
                    }
                    if (IsPlayableLandState(st01.a) && col01.a > 0.05)
                    {
                        if (abs(g01 - gCenter) > 0.002) subRealmDiff += w01;
                        else if (id01 != provId)        subProvDiff  += w01;
                    }
                    if (IsPlayableLandState(st11.a) && col11.a > 0.05)
                    {
                        if (abs(g11 - gCenter) > 0.002) subRealmDiff += w11;
                        else if (id11 != provId)        subProvDiff  += w11;
                    }
                }
                // Sub-pixel edge peak (highest right at 50/50 split between two realms/provinces)
                float subRealmEdge = smoothstep(0.06, 0.42, subRealmDiff) * (1.0 - smoothstep(0.75, 0.99, subRealmDiff));
                float subProvEdge  = smoothstep(0.08, 0.44, subProvDiff)  * (1.0 - smoothstep(0.76, 0.99, subProvDiff));

                // 2b. Zoom-adaptive 4-way tight ring (ensures crisp borders at medium/far zoom without shimmering)
                float2 rThin = clamp(screenUvStep * 0.95, indTexel * 0.85, indTexel * 9.0);
                uint pL = SampleProvinceId(uv - float2(rThin.x, 0.0));
                uint pR = SampleProvinceId(uv + float2(rThin.x, 0.0));
                uint pD = SampleProvinceId(uv - float2(0.0, rThin.y));
                uint pU = SampleProvinceId(uv + float2(0.0, rThin.y));
                float4 stL = SampleProvState(pL);
                float4 stR = SampleProvState(pR);
                float4 stD = SampleProvState(pD);
                float4 stU = SampleProvState(pU);

                float ringRealmDiff = 0.0;
                float ringProvDiff = 0.0;
                if (centerPlayableLand)
                {
                    if (IsPlayableLandState(stL.a)) { if (abs(stL.r - gCenter) > 0.002) ringRealmDiff += 0.25; else if (pL != provId) ringProvDiff += 0.25; }
                    if (IsPlayableLandState(stR.a)) { if (abs(stR.r - gCenter) > 0.002) ringRealmDiff += 0.25; else if (pR != provId) ringProvDiff += 0.25; }
                    if (IsPlayableLandState(stD.a)) { if (abs(stD.r - gCenter) > 0.002) ringRealmDiff += 0.25; else if (pD != provId) ringProvDiff += 0.25; }
                    if (IsPlayableLandState(stU.a)) { if (abs(stU.r - gCenter) > 0.002) ringRealmDiff += 0.25; else if (pU != provId) ringProvDiff += 0.25; }
                }

                // Blend sub-pixel anti-aliased edge (close-up) smoothly into zoom-adaptive ring (farther out)
                float farBlend = smoothstep(indTexel.x * 1.1, indTexel.x * 3.5, screenUvStep.x);
                float rawOuter = lerp(max(subRealmEdge, ringRealmDiff * 0.72), saturate(ringRealmDiff * 1.85), farBlend);
                float outerAA = max(fwidth(rawOuter), 0.06);
                float outerBorder = smoothstep(0.18 - outerAA * 0.35, 0.62 + outerAA * 0.35, rawOuter) * (1.0 - impassableMask);

                float rawProv = lerp(max(subProvEdge, ringProvDiff * 0.65), saturate(ringProvDiff * 1.55), farBlend);
                float provAA = max(fwidth(rawProv), 0.08);
                // Delicate engraved province hairline: crisp in Stage 1 & close Stage 2 -> cleanly fades to 0.0 by Empire/Paper zoom!
                float provZoomFade = 1.0 - smoothstep(0.36, 0.58, zoomStage);
                float provLine = smoothstep(0.22 - provAA * 0.3, 0.70 + provAA * 0.3, rawProv)
                               * (1.0 - outerBorder) * (1.0 - impassableMask) * saturate(_ShowProvinceLines) * provZoomFade;

                // 2c. Dual-Ring Smooth CK3 Inner Frontier Color Ribbon (blooms softly inward from realm border & coastline!)
                float2 rMid  = clamp(screenUvStep * 2.20, indTexel * 2.2, indTexel * 16.0);
                float2 rWide = clamp(screenUvStep * 4.80, indTexel * 5.0, indTexel * 34.0);

                float4 stML = SampleProvState(SampleProvinceId(uv + float2(-rMid.x,  0.0)));
                float4 stMR = SampleProvState(SampleProvinceId(uv + float2( rMid.x,  0.0)));
                float4 stMD = SampleProvState(SampleProvinceId(uv + float2( 0.0, -rMid.y)));
                float4 stMU = SampleProvState(SampleProvinceId(uv + float2( 0.0,  rMid.y)));

                float4 stDL = SampleProvState(SampleProvinceId(uv + float2(-rWide.x, -rWide.y)));
                float4 stDR = SampleProvState(SampleProvinceId(uv + float2( rWide.x, -rWide.y)));
                float4 stUL = SampleProvState(SampleProvinceId(uv + float2(-rWide.x,  rWide.y)));
                float4 stUR = SampleProvState(SampleProvinceId(uv + float2( rWide.x,  rWide.y)));

                float diffMid = 0.0;
                float diffWide = 0.0;
                if (centerPlayableLand)
                {
                    // Ribbon blooms along real foreign borders AND coastlines (never around impassable mountains!)
                    if (!IsImpassableState(stML.a) && (abs(stML.r - gCenter) > 0.002 || IsWaterState(stML.a))) diffMid += 0.25;
                    if (!IsImpassableState(stMR.a) && (abs(stMR.r - gCenter) > 0.002 || IsWaterState(stMR.a))) diffMid += 0.25;
                    if (!IsImpassableState(stMD.a) && (abs(stMD.r - gCenter) > 0.002 || IsWaterState(stMD.a))) diffMid += 0.25;
                    if (!IsImpassableState(stMU.a) && (abs(stMU.r - gCenter) > 0.002 || IsWaterState(stMU.a))) diffMid += 0.25;

                    if (!IsImpassableState(stDL.a) && (abs(stDL.r - gCenter) > 0.002 || IsWaterState(stDL.a))) diffWide += 0.25;
                    if (!IsImpassableState(stDR.a) && (abs(stDR.r - gCenter) > 0.002 || IsWaterState(stDR.a))) diffWide += 0.25;
                    if (!IsImpassableState(stUL.a) && (abs(stUL.r - gCenter) > 0.002 || IsWaterState(stUL.a))) diffWide += 0.25;
                    if (!IsImpassableState(stUR.a) && (abs(stUR.r - gCenter) > 0.002 || IsWaterState(stUR.a))) diffWide += 0.25;
                }
                float innerRibbon = smoothstep(0.04, 0.85, saturate(diffMid * 0.95 + diffWide * 0.65 + outerBorder * 0.55)) * (1.0 - impassableMask);

                // Smooth Organic Anti-Aliased Ocean & River Masks (silky curved L2 SDF + micro-organic warp, ZERO pixel staircases!)
                float organicWarp = (nCoarse - 0.5) * 0.0042 + (grainMid - 0.5) * 0.0022;
                float hCoast = h01 + organicWarp * (1.0 - riverMask * 0.75);
                float hEdgeW = max(fwidth(hCoast) * 1.15, 0.0028);
                float isOceanHeight = smoothstep(_SeaLevel + hEdgeW, _SeaLevel - hEdgeW, hCoast);

                float rivOrganic = saturate(riverMask + (grainMid - 0.5) * 0.075 * smoothstep(0.08, 0.65, riverMask));
                // Soft natural river banks + smooth Gaussian-antialiased flowing water channel (zero muddy pixel blocks!)
                float riverBankMask = smoothstep(0.08, 0.34, rivOrganic) * (1.0 - smoothstep(0.36, 0.66, rivOrganic)) * (1.0 - isOceanHeight);
                float isRiverWater  = smoothstep(0.30, 0.64, rivOrganic) * (1.0 - isOceanHeight);
                float riverCore     = smoothstep(0.46, 0.90, rivOrganic);
                // Delicate warm sunlit sandy beach fringe hugging ONLY natural ocean shorelines (no dark brown steps!)
                float beachFringe   = smoothstep(_SeaLevel + 0.018, _SeaLevel + 0.001, hCoast) * (1.0 - isOceanHeight) * (1.0 - smoothstep(0.18, 0.45, rivOrganic));
                float isWater = saturate(max(isOceanHeight, isRiverWater));
                float isLand = 1.0 - isWater;
                float hasPol = provAlphaSmooth * isLand * (1.0 - impassableMask) * saturate(_PoliticalBlend);

                float hlGlow = saturate(provState.g);
                float occMask = saturate(provState.b) * isLand * (1.0 - impassableMask);

                // ---------- 3. CK3 Authentic Close-Up 3D Sculpted Relief & Flowing Water Branch ----------
                float pixBlend = saturate(_PixelStyleBlend);
                float3 color3D = float3(0.0, 0.0, 0.0);
                UNITY_BRANCH
                if (tearBlend < 0.995 && pixBlend < 0.995)
                {
                    float3 toCamera = SafeNormalize(_WorldSpaceCameraPos - i.posWS, float3(0.0, 0.0, -1.0));
                    float3 toLight = SafeNormalize(_SunDir.xyz, float3(-0.5, 0.2, -0.8));
                    float3 sunLin = CK3ToLinear(_SunColor.rgb) * _SunIntensity;

                    // High-precision 4K finite difference 3D terrain normal from _HeightRiverTex.r
                    float2 hTex = _HeightRiverTex_TexelSize.z > 512.0
                        ? _HeightRiverTex_TexelSize.xy
                        : float2(1.0 / 4096.0, 1.0 / 2048.0);
                    float2 stepH = hTex * 1.15;
                    float hL = EvalElevationUnits(tex2Dlod(_HeightRiverTex, float4(uv - float2(stepH.x, 0.0), 0.0, 0.0)).r) * flattenFactor;
                    float hR = EvalElevationUnits(tex2Dlod(_HeightRiverTex, float4(uv + float2(stepH.x, 0.0), 0.0, 0.0)).r) * flattenFactor;
                    float hD = EvalElevationUnits(tex2Dlod(_HeightRiverTex, float4(uv - float2(0.0, stepH.y), 0.0, 0.0)).r) * flattenFactor;
                    float hU = EvalElevationUnits(tex2Dlod(_HeightRiverTex, float4(uv + float2(0.0, stepH.y), 0.0, 0.0)).r) * flattenFactor;

                    float worldDx = 2.0 * stepH.x * max(_MapWorldSize.x, 1.0);
                    float worldDy = 2.0 * stepH.y * max(_MapWorldSize.y, 1.0);
                    float dhdx = ((hR - hL) / max(worldDx, 0.008)) * 1.08;
                    float dhdy = ((hU - hD) / max(worldDy, 0.008)) * 1.08;
                    float3 macroN = SafeNormalize(float3(-dhdx, -dhdy, -1.0), float3(0.0, 0.0, -1.0));
                    float slopeAmt = saturate(1.0 - abs(macroN.z));

                    // Land 3D Shading
                    float3 landLin = float3(0.0, 0.0, 0.0);
                    UNITY_BRANCH
                    if (isWater < 0.995)
                    {
                        // Crisp 4K CK3 composited 105-material true surface albedo + gentle micro-grain
                        float microVar = lerp(0.90, 1.11, grainMid) * lerp(0.93, 1.07, grainFine) * lerp(0.95, 1.05, nCoarse);
                        float3 albedoSrgb = macroSrgb * microVar;

                        // Warm sunlit sandy beach ribbon along ocean shores (clean CK3 beach transition, zero muddy stairs!)
                        if (beachFringe > 0.005)
                        {
                            float3 warmSand = lerp(albedoSrgb * float3(1.12, 1.08, 0.94), float3(0.76, 0.68, 0.52), 0.48);
                            albedoSrgb = lerp(albedoSrgb, warmSand, beachFringe * 0.58);
                        }

                        // Lush verdant riverbank grass along rivers (eliminates harsh painted-on edges!)
                        if (riverBankMask > 0.005)
                        {
                            float3 lushBank = lerp(albedoSrgb * float3(0.88, 1.08, 0.80), float3(0.32, 0.48, 0.24), 0.22);
                            albedoSrgb = lerp(albedoSrgb, lushBank, riverBankMask * 0.52);
                        }

                        // Subtle sunlit granite crag accent ONLY on genuinely steep high cliffs (macroSrgb already carries true CK3 rock/biome albedos!)
                        float rockFactor = saturate(smoothstep(0.34, 0.72, slopeAmt) * 0.72
                                                  + smoothstep(0.50, 0.80, h01) * 0.30
                                                  + impassableMask * 0.22 * smoothstep(0.36, 0.64, h01));
                        if (rockFactor > 0.01)
                        {
                            float strata = 0.5 + 0.5 * sin(h01 * 95.0 + nRockDetail * 6.5);
                            float3 rockDark  = float3(0.44, 0.42, 0.38);
                            float3 rockLight = float3(0.68, 0.65, 0.59);
                            float3 rockCol = lerp(rockDark, rockLight, saturate(nRockDetail * 0.65 + strata * 0.35));
                            rockCol *= lerp(0.88, 1.12, grainFine);
                            float3 rockTinted = lerp(rockCol, rockCol * lerp(float3(1.0, 1.0, 1.0), macroSrgb * 1.95, 0.55), 0.52);
                            albedoSrgb = lerp(albedoSrgb, rockTinted, rockFactor * 0.36);
                        }

                        // Synthesize subtle screen-space micro-bump normal (stronger on mountain rock crags!)
                        float bumpAmp = lerp(0.14, 0.52, rockFactor) * saturate(1.0 - pixelFootprint * 0.35);
                        float3 surfN = SafeNormalize(macroN + float3(clamp(dDetailDx * 4.5, -0.40, 0.40) * bumpAmp,
                                                                     clamp(dDetailDy * 4.5, -0.40, 0.40) * bumpAmp, 0.0), macroN);

                        // Natural slope-aware alpine snowline + Plan A dynamic winter snow
                        float peakSnow = max(smoothstep(0.58, 0.84, h01), smoothstep(0.56, 0.86, floraSnow))
                                       * saturate(1.0 - slopeAmt * 0.72) * (0.78 + 0.32 * nRockDetail);
                        float dynSnowAmt = saturate(_CK3SnowAmount) * flattenFactor;
                        float dynSnow = 0.0;
                        if (dynSnowAmt > 0.005)
                        {
                            float flatUp = smoothstep(0.18, 0.72, abs(surfN.z));
                            float snowThresh = lerp(1.12, -0.08, dynSnowAmt);
                            dynSnow = smoothstep(snowThresh, snowThresh + 0.38, snowBreakup * 0.68 + flatUp * 0.42 + h01 * 0.18) * dynSnowAmt;
                        }
                        float wSnow = saturate(max(peakSnow, dynSnow));
                        albedoSrgb = lerp(albedoSrgb, float3(0.955, 0.950, 0.935), wSnow * 0.90);

                        // Standard Paradox 3-Stage Unified Zoom Political Blending:
                        // Stage 1 Close (<=0.20): polFillT=0 -> 100% pure sunlit natural terrain in heartland + sleek thin outer frontier ribbon ONLY!
                        // Stage 2 Mid (0.36..0.72): full 3D mountains + rich saturated empire color with sculpted litRelief shining through!
                        // Stage 3 Far (0.72..0.98): smooth paper-tear transition into flat antique watercolor map (zero internal province lines)
                        float gbInside  = lerp(0.0, 0.92, polFillT);
                        float gbOutside = lerp(0.68, 0.96, polFillT);
                        float closeRibbon = lerp(innerRibbon * innerRibbon, innerRibbon, polFillT);
                        float gbGradAlpha = lerp(gbInside, gbOutside, closeRibbon) * hasPol;
                        float gbPreBlend  = lerp(0.32, 0.62, polFillT);
                        float gbEdgeMul   = lerp(0.28, 0.56, polFillT);

                        if (hasPol > 0.001)
                        {
                            // Pre-lighting political tint preserves full 3D sun/relief shading on mountains & hills
                            float3 polTintPre = lerp(albedoSrgb, albedoSrgb * lerp(float3(1.0, 1.0, 1.0), provRgbSmooth * 1.48, 0.84), gbGradAlpha * gbPreBlend);
                            albedoSrgb = polTintPre;

                            // Anti-aliased CK3 outer realm border edge (EdgeColorMultiplier)
                            float3 borderEdgeCol = lerp(provRgbSmooth * gbEdgeMul, float3(0.12, 0.09, 0.07), 0.34);
                            albedoSrgb = lerp(albedoSrgb, borderEdgeCol, outerBorder * hasPol * lerp(0.80, 0.88, polFillT));
                        }

                        // Delicate semi-transparent engraved province/county hairline (0.24 close/lower-mid -> 0.0 empire/paper!)
                        if (provLine > 0.005)
                        {
                            float3 hairlineCol = lerp(albedoSrgb * 0.72, float3(0.28, 0.24, 0.19), 0.28);
                            albedoSrgb = lerp(albedoSrgb, hairlineCol, provLine * 0.24);
                        }

                        float3 albedoLin = CK3ToLinear(albedoSrgb);
                        float nDotL = saturate((dot(surfN, toLight) + 0.28) / 1.28);
                        float3 halfDir = SafeNormalize(toCamera + toLight, surfN);
                        float nDotH = saturate(dot(surfN, halfDir));

                        float3 diffDirect = (1.0 / UNITY_PI) * albedoLin * sunLin * nDotL;
                        float specDirect = pow(nDotH, 26.0) * lerp(0.03, 0.11, max(wSnow, rockFactor * 0.35)) * sunLin * nDotL * 0.35;
                        float upF = saturate(-surfN.z * 0.5 + 0.5);
                        float3 hemiAmb = lerp(CK3ToLinear(_GroundAmbientColor.rgb), CK3ToLinear(_SkyAmbientColor.rgb), upF);
                        float3 ck3N = float3(surfN.x, -surfN.z, surfN.y);
                        float3 iblDiff = CK3ToLinear(texCUBElod(_CK3EnvMap, float4(ck3N, 7.0)).rgb) * _IblScale;

                        landLin = (diffDirect + (hemiAmb + iblDiff) * albedoLin + specDirect) * eraLightMod;

                        // Stage 2 Post-Lighting Sculpted Political Color:
                        // Luminous Paradox imperial palette (lifts dark purples/crimsons so Byzantine stays royal plum, never dark maroon!)
                        if (hasPol > 0.001)
                        {
                            float3 provLifted = lerp(provRgbSmooth, pow(max(provRgbSmooth, 0.001), 0.74), 0.62);
                            float3 provLin = CK3ToLinear(provLifted);
                            float reliefNdotL = saturate((dot(surfN, toLight) + 0.14) / 1.14);
                            float litRelief = lerp(0.56, 1.44, reliefNdotL) * lerp(0.84, 1.08, saturate(1.0 - slopeAmt * 0.50));
                            float postHeart = polFillT * 0.84 * hasPol;
                            float postBorder = closeRibbon * lerp(0.42, 0.88, polFillT) * hasPol;
                            float postW = saturate(max(postHeart, postBorder));
                            float3 imperialLit = provLin * (0.76 * litRelief) * eraLightMod + specDirect * 0.42 * eraLightMod;
                            landLin = lerp(landLin, imperialLit, postW);
                        }

                        // 45-degree Crimson-Gold Occupation Hatching (_ProvinceStateTex.b)
                        if (occMask > 0.01)
                        {
                            float diag = frac((worldXY.x + worldXY.y) * 0.26 - _Time.y * 0.08);
                            float stripe = smoothstep(0.28, 0.36, diag) * (1.0 - smoothstep(0.64, 0.72, diag));
                            float3 occTint = lerp(float3(0.42, 0.05, 0.03), float3(1.18, 0.70, 0.16), stripe);
                            landLin = lerp(landLin, occTint, occMask * (0.28 + 0.36 * stripe));
                        }

                        // Golden Hover / Selected Province & Realm Highlight (_ProvinceStateTex.g)
                        if (hlGlow > 0.01)
                        {
                            float3 hlLin = CK3ToLinear(_HighlightColor.rgb);
                            landLin = lerp(landLin, landLin * 1.28 + hlLin * 0.18, hlGlow * 0.42);
                            landLin += hlLin * outerBorder * hlGlow * 0.48;
                        }
                    }

                    // Animated CK3 Ocean & Flowing River Water Branch
                    float3 waterLin = float3(0.0, 0.0, 0.0);
                    UNITY_BRANCH
                    if (isWater > 0.005)
                    {
                        float t = _Time.y * _WaterWaveSpeed;
                        float riverMix = saturate(isRiverWater * (1.0 - isOceanHeight));

                        // Ocean uses wide gentle swells; rivers use finer lively flowing ripples!
                        float waveMul = lerp(1.0, 2.35, riverMix);
                        float2 wuv = worldXY * (_WaterWaveScale * waveMul);
                        float2 gx = wdx * (_WaterWaveScale * waveMul);
                        float2 gy = wdy * (_WaterWaveScale * waveMul);

                        float2 n1 = UnpackWaterNormalXY(CK3N_SAMPLE_GRAD(_WaterAmbientNormalTex, wuv * 1.00 + float2( t * 0.18,  t * 0.11), gx, gy));
                        float2 n2 = UnpackWaterNormalXY(CK3N_SAMPLE_GRAD(_WaterAmbientNormalTex, wuv * 1.65 + float2(-t * 0.14,  t * 0.21), gx * 1.65, gy * 1.65));
                        float2 n3 = UnpackWaterNormalXY(CK3N_SAMPLE_GRAD(_WaterFlowNormalTex,    wuv * 2.40 + float2( t * (0.12 + 0.32 * riverMix), -t * (0.18 + 0.24 * riverMix)), gx * 2.40, gy * 2.40));
                        float2 wXY = (n1 * lerp(0.50, 0.26, riverMix) + n2 * lerp(0.32, 0.24, riverMix) + n3 * lerp(0.25, 0.62, riverMix)) * _WaterWaveStrength;
                        float3 wN = SafeNormalize(float3(wXY.x, wXY.y, -1.0), float3(0.0, 0.0, -1.0));
                        float3 wHalf = SafeNormalize(toCamera + toLight, wN);

                        // Ocean depth color (integrating CK3 official _WaterColorTex + calm mid-zoom slate-blue shift!)
                        float3 fallbackOcean = lerp(CK3ToLinear(_WaterDeepColor.rgb), CK3ToLinear(_WaterShallowColor.rgb), pow(saturate(coastGrad), 1.55));
                        float3 ck3WaterLin = CK3ToLinear(waterColorSample.rgb) * lerp(0.62, 1.18, pow(saturate(coastGrad), 1.15));
                        float3 oceanBase = lerp(fallbackOcean, lerp(fallbackOcean, ck3WaterLin, 0.72), hasWaterColorTex);
                        // Mid-range strategic view shifts ocean gently toward regal Paradox slate-blue with crisp coast foam
                        float3 midSlateOcean = CK3ToLinear(lerp(float3(0.20, 0.28, 0.37), float3(0.34, 0.44, 0.52), pow(saturate(coastGrad), 1.3)));
                        oceanBase = lerp(oceanBase, midSlateOcean, polFillT * 0.36);
                        // Seamless ocean-to-river-mouth palette (zero grey estuary seam!)
                        float3 riverShallowLin = lerp(CK3ToLinear(float3(0.18, 0.44, 0.47)), oceanBase * 1.08, smoothstep(0.75, 0.96, coastGrad) * 0.65);
                        float3 riverDeepLin    = lerp(CK3ToLinear(float3(0.075, 0.265, 0.375)), oceanBase, smoothstep(0.70, 0.95, coastGrad) * 0.55);
                        float3 riverBase = lerp(riverShallowLin, riverDeepLin, riverCore);
                        float3 wBase = lerp(oceanBase, riverBase, riverMix);

                        float wDotL = saturate(dot(wN, toLight));
                        wBase *= (0.74 + 0.40 * wDotL);

                        float wDotV = saturate(dot(wN, toCamera));
                        float fresnel = 0.03 + lerp(0.44, 0.32, riverMix) * pow(saturate(1.0 - wDotV), 4.0);
                        float3 reflWS = reflect(-toCamera, wN);
                        float3 ck3Refl = float3(reflWS.x, -reflWS.z, reflWS.y);
                        float3 envRefl = min(CK3ToLinear(texCUBElod(_CK3EnvMap, float4(ck3Refl, 3.8)).rgb) * 0.30, 0.42);
                        float3 skyRefl = CK3ToLinear(_WaterSkyReflectColor.rgb) * lerp(0.40, 0.34, riverMix);

                        float specAA = saturate(pixelFootprint * _WaterWaveScale * 3.0);
                        float specExp = lerp(58.0, 18.0, specAA);
                        float glint = min(pow(saturate(dot(wN, wHalf)), specExp) * (specExp * 0.0085), 0.90);
                        float3 c = wBase + (envRefl + skyRefl) * fresnel + sunLin * glint * lerp(0.28, 0.36, riverMix);

                        // Delicate lacy CK3 coastal surf hugging curved Euclidean ocean beaches (NEVER blocks estuaries & ZERO box walls!)
                        float foamG = CK3N_SAMPLE_GRAD(_WaterFoamTex, wuv * 2.2 + float2(t * 0.08, -t * 0.06), gx * 2.2, gy * 2.2).g;
                        float foamWarp = (foamG - 0.5) * 0.042 + (nCoarse - 0.5) * 0.025;
                        float coastCurve = saturate(coastGrad + foamWarp);
                        // Suppress ocean surf inside navigable river mouths / estuaries cleanly!
                        float notEstuary = 1.0 - smoothstep(0.12, 0.48, rivOrganic);
                        float shoreBand = smoothstep(0.885, 0.992, coastCurve) * isOceanHeight * notEstuary;
                        float crest = smoothstep(0.32, 0.92, 0.5 + 0.5 * sin(t * 2.8 - (1.0 - coastCurve) * 95.0 + foamG * 2.8));
                        float innerLace = smoothstep(0.955, 0.998, coastCurve) * 0.55;
                        float foam = saturate(shoreBand * (innerLace + (0.35 + 0.65 * crest) * (0.42 + 0.58 * foamG) * 0.58));
                        waterLin = lerp(c, CK3ToLinear(_WaterFoamColor.rgb) * (0.86 + 0.18 * wDotL), foam) * eraLightMod;
                    }

                    color3D = lerp(landLin, waterLin, isWater);
                    color3D = clamp(color3D * _Exposure * _Brightness, 0.0, 16.0);
                    color3D = max(0.0, (color3D - 0.12) * _Contrast + 0.12);
                    if (abs(_Warmth) > 0.001)
                    {
                        color3D *= max(float3(1.0 + _Warmth * 0.14, 1.0 + _Warmth * 0.02, 1.0 - _Warmth * 0.16), 0.1);
                    }
                    color3D = CK3ToOutputSpace(CK3ToneMapAcesHill(color3D));
                }

                // ---------- 3b. WorldBox Classic Pixel-Art Sandbox Style Branch (0 extra samplers!) ----------
                float3 pixelOut = float3(0.0, 0.0, 0.0);
                UNITY_BRANCH
                if (tearBlend < 0.995 && pixBlend > 0.005)
                {
                    float2 gridSz = max(_PixelGridSize.xy, float2(256.0, 128.0));
                    float2 pixCell = floor(uv * gridSz);
                    float2 pixUV = (pixCell + 0.5) / gridSz;
                    float2 pixStep = 1.0 / gridSz;

                    float hHash1 = PixHash(pixCell);
                    float hHash2 = PixHash(pixCell + float2(37.0, 19.0));
                    float checker = fmod(pixCell.x + pixCell.y, 2.0);

                    // Quantized 4K geography samples (tex2Dlod -> 0 gradient warnings)
                    float4 pHR = tex2Dlod(_HeightRiverTex, float4(pixUV, 0.0, 0.0));
                    float pH = pHR.r;
                    float pRiv = pHR.g;
                    float pCoast = pHR.b;
                    float pFlora = pHR.a;
                    float3 pMac = tex2Dlod(_MacroColorTex, float4(pixUV, 0.0, 0.0)).rgb;

                    // 4-neighbor pixel heights for crisp 1-pixel terraced mountain outlines & white surf coast
                    float pH_L = tex2Dlod(_HeightRiverTex, float4(pixUV - float2(pixStep.x, 0.0), 0.0, 0.0)).r;
                    float pH_R = tex2Dlod(_HeightRiverTex, float4(pixUV + float2(pixStep.x, 0.0), 0.0, 0.0)).r;
                    float pH_D = tex2Dlod(_HeightRiverTex, float4(pixUV - float2(0.0, pixStep.y), 0.0, 0.0)).r;
                    float pH_U = tex2Dlod(_HeightRiverTex, float4(pixUV + float2(0.0, pixStep.y), 0.0, 0.0)).r;

                    bool pIsOcean = (pH <= _SeaLevel);
                    bool pIsRiver = (!pIsOcean && pRiv > 0.36);

                    float3 pixCol = float3(0.41, 0.72, 0.23);

                    if (pIsOcean)
                    {
                        // WorldBox Iconic Clean 3-Tier Ocean (#294F82 Deep / #34689E Close / #4FA8C6 Shallow) — ZERO random white dandruff noise!
                        float3 colDeep    = float3(0.161, 0.310, 0.510);
                        float3 colClose   = float3(0.204, 0.408, 0.620);
                        float3 colShallow = float3(0.310, 0.659, 0.776);

                        // Subtle horizontal scrolling pixel wave band (clean WorldBox water ripples, zero speckled noise)
                        float waveBand = sin(pixCell.y * 0.42 + sin(pixCell.x * 0.14 + _Time.y * 1.1) * 1.4 - _Time.y * 1.6);
                        float waveShade = step(0.62, waveBand) * 0.055 - step(0.68, -waveBand) * 0.032;

                        float coastBand = pCoast + (checker - 0.5) * 0.022;
                        if (coastBand < 0.42)
                            pixCol = colDeep + waveShade * float3(0.75, 0.90, 1.0);
                        else if (coastBand < 0.76)
                            pixCol = colClose + waveShade * float3(0.82, 0.95, 1.0);
                        else
                            pixCol = colShallow + waveShade * float3(0.90, 0.98, 1.0);

                        // Crisp 1-pixel clean light-cyan/white shoreline foam hugging ONLY ocean pixels directly touching land
                        bool adjLand = (pH_L > _SeaLevel) || (pH_R > _SeaLevel) || (pH_D > _SeaLevel) || (pH_U > _SeaLevel);
                        if (adjLand)
                        {
                            float surfWave = 0.5 + 0.5 * sin(pixCell.x * 0.35 + pixCell.y * 0.35 - _Time.y * 2.4);
                            pixCol = lerp(float3(0.70, 0.91, 0.97), float3(0.88, 0.97, 1.00), step(0.45, surfWave));
                        }
                    }
                    else if (pIsRiver)
                    {
                        // WorldBox Bright Sky-Blue Pixel River #42B2E0 (clean flowing ripple, zero random specks!)
                        float rivFlow = 0.5 + 0.5 * sin((pixCell.x + pixCell.y) * 0.48 - _Time.y * 3.0);
                        float3 rivBase = lerp(float3(0.259, 0.698, 0.878), float3(0.195, 0.610, 0.835), smoothstep(0.46, 0.90, pRiv));
                        pixCol = lerp(rivBase, float3(0.44, 0.82, 0.95), step(0.72, rivFlow) * 0.40);
                    }
                    else
                    {
                        // WorldBox Bright Sunny Pixel Land Biomes (calibrated to true 105-material macro_colormap albedo!)
                        bool adjSea = (pH_L <= _SeaLevel) || (pH_R <= _SeaLevel) || (pH_D <= _SeaLevel) || (pH_U <= _SeaLevel);
                        float rgDiff = pMac.r - pMac.g;
                        float arid = rgDiff * 2.40 + (pMac.r - pMac.b) * 0.45;
                        float lush = pMac.g - max(pMac.r, pMac.b) * 0.94;
                        float ditherBit = step(0.55, checker * 0.70 + hHash1 * 0.30);

                        if (pH > 0.72 || pFlora > 0.62)
                        {
                            // Pure White Pixel Snow Peak #EDF5FA
                            pixCol = lerp(float3(0.929, 0.961, 0.980), float3(0.865, 0.918, 0.955), ditherBit * 0.45);
                        }
                        else if (pH > 0.54)
                        {
                            // True Alpine Mountain Rock #636260 with crisp terraced NW rim / SE contour
                            pixCol = lerp(float3(0.388, 0.384, 0.376), float3(0.352, 0.348, 0.340), ditherBit);
                            float tierC = floor(pH * 14.0);
                            float tierDropSE = max(tierC - floor(pH_R * 14.0), tierC - floor(pH_D * 14.0));
                            float tierRiseNW = max(tierC - floor(pH_L * 14.0), tierC - floor(pH_U * 14.0));
                            if (tierDropSE >= 1.0)
                                pixCol = float3(0.285, 0.280, 0.272);
                            else if (tierRiseNW >= 1.0)
                                pixCol = float3(0.495, 0.488, 0.474);
                        }
                        else if (pH > 0.44)
                        {
                            // Warm-Grey Mountain Foothills #8A867C
                            pixCol = lerp(float3(0.541, 0.525, 0.486), float3(0.498, 0.482, 0.445), ditherBit);
                            float tierH = floor(pH * 14.0);
                            if (tierH - floor(pH_R * 14.0) >= 1.0 || tierH - floor(pH_D * 14.0) >= 1.0)
                                pixCol *= 0.85;
                            else if (tierH - floor(pH_L * 14.0) >= 1.0 || tierH - floor(pH_U * 14.0) >= 1.0)
                                pixCol *= 1.10;
                        }
                        else if (adjSea)
                        {
                            // Crisp 1-pixel Sunny Golden Beach Sand #F7E19C hugging ONLY the actual shoreline!
                            pixCol = lerp(float3(0.969, 0.882, 0.612), float3(0.933, 0.835, 0.549), ditherBit);
                        }
                        else if (rgDiff > 0.085 && pMac.r > 0.54 && arid > 0.34 && pFlora < 0.22)
                        {
                            // True Sahara / Arabia / Taklamakan Golden Desert #F0CF78
                            pixCol = lerp(float3(0.941, 0.812, 0.471), float3(0.898, 0.757, 0.400), ditherBit);
                        }
                        else if (rgDiff > 0.045 && pMac.r > 0.46 && arid > 0.22 && pFlora < 0.28)
                        {
                            // Warm Steppe / Savanna #D4B452
                            pixCol = lerp(float3(0.831, 0.706, 0.322), float3(0.769, 0.639, 0.267), ditherBit);
                        }
                        else if (pixUV.y > 0.78 || (pMac.b > pMac.r * 0.90 && pMac.g < 0.44))
                        {
                            // Boreal Tundra #82A684
                            pixCol = lerp(float3(0.510, 0.651, 0.518), float3(0.447, 0.588, 0.455), ditherBit);
                        }
                        else if (pFlora > 0.22 && pFlora < 0.52 && pixUV.y < 0.42)
                        {
                            // Tropical Jungle #287A35
                            pixCol = lerp(float3(0.157, 0.478, 0.208), float3(0.129, 0.412, 0.173), ditherBit);
                        }
                        else if ((pFlora > 0.16 && pFlora < 0.52) || (lush > 0.055 && pMac.g < 0.42))
                        {
                            // Lush Pixel Forest #3D8C30
                            pixCol = lerp(float3(0.239, 0.549, 0.188), float3(0.200, 0.478, 0.153), ditherBit);
                        }
                        else
                        {
                            // Iconic WorldBox Sunny Grass #77C446 / #5CA336 soft micro-grid!
                            pixCol = lerp(float3(0.467, 0.769, 0.275), float3(0.361, 0.639, 0.212), ditherBit * 0.72);
                        }

                        // Plan A Winter Snow cover
                        float dynSnowAmt = saturate(_CK3SnowAmount) * flattenFactor;
                        if (dynSnowAmt > 0.01)
                        {
                            float pixSnowNoise = frac(hHash1 * 0.45 + snowBreakup * 0.55);
                            float snowMask = step(lerp(1.08, 0.05, dynSnowAmt), pixSnowNoise + pH * 0.25);
                            pixCol = lerp(pixCol, lerp(float3(0.93, 0.96, 0.99), float3(0.86, 0.92, 0.97), checker * 0.40), snowMask * dynSnowAmt * 0.88);
                        }

                        // Pixel-snapped 13,269-Province Live Political Fill & Crisp Pixel Borders (Impassable suppressed!)
                        uint pIdC = SampleProvinceId(pixUV);
                        float2 pLutC = ProvIdToLutUV(pIdC);
                        float4 pPolCol = tex2Dlod(_ProvinceColorTex, float4(pLutC, 0.0, 0.0));
                        float4 pStateC = tex2Dlod(_ProvinceStateTex, float4(pLutC, 0.0, 0.0));
                        bool pPlayable = IsPlayableLandState(pStateC.a);
                        float pHasPol = pPlayable ? (saturate(pPolCol.a) * saturate(_PoliticalBlend)) : 0.0;

                        float2 pBStep = max(pixStep, clamp(screenUvStep * 1.05, indTexel, indTexel * 9.0));
                        uint ppL = SampleProvinceId(pixUV - float2(pBStep.x, 0.0));
                        uint ppR = SampleProvinceId(pixUV + float2(pBStep.x, 0.0));
                        uint ppD = SampleProvinceId(pixUV - float2(0.0, pBStep.y));
                        uint ppU = SampleProvinceId(pixUV + float2(0.0, pBStep.y));

                        float4 pstL = SampleProvState(ppL);
                        float4 pstR = SampleProvState(ppR);
                        float4 pstD = SampleProvState(ppD);
                        float4 pstU = SampleProvState(ppU);

                        float pgC = pStateC.r;
                        bool pOuter = pPlayable && (
                              (IsPlayableLandState(pstL.a) && abs(pstL.r - pgC) > 0.002)
                           || (IsPlayableLandState(pstR.a) && abs(pstR.r - pgC) > 0.002)
                           || (IsPlayableLandState(pstD.a) && abs(pstD.r - pgC) > 0.002)
                           || (IsPlayableLandState(pstU.a) && abs(pstU.r - pgC) > 0.002));
                        bool pProvEdge = pPlayable && (!pOuter) && (
                              (IsPlayableLandState(pstL.a) && ppL != pIdC)
                           || (IsPlayableLandState(pstR.a) && ppR != pIdC)
                           || (IsPlayableLandState(pstD.a) && ppD != pIdC)
                           || (IsPlayableLandState(pstU.a) && ppU != pIdC));

                        if (pHasPol > 0.001)
                        {
                            // Unified 3-stage zoom in WorldBox pixel mode too: 0.0 pure sunny pixel heartland up close -> rich mid-zoom!
                            float3 polVivid = lerp(pixCol * lerp(float3(1.0, 1.0, 1.0), pPolCol.rgb * 1.36, 0.72), pPolCol.rgb * 1.04, 0.56);
                            float pRibbon = lerp(innerRibbon * innerRibbon, innerRibbon, polFillT);
                            float fillAmt = lerp(lerp(0.0, 0.68, polFillT), lerp(0.60, 0.80, polFillT), pRibbon) * pHasPol;
                            pixCol = lerp(pixCol, polVivid, saturate(fillAmt));
                            if (pOuter)
                                pixCol = lerp(pixCol, pPolCol.rgb * 0.28, pHasPol * 0.82);
                        }
                        if (pProvEdge && _ShowProvinceLines > 0.01 && provZoomFade > 0.01)
                        {
                            pixCol = lerp(pixCol, pixCol * 0.80, saturate(_ShowProvinceLines) * provZoomFade * 0.24);
                        }

                        // 45-degree Pixel Occupation Hatching (_ProvinceStateTex.b)
                        float pOcc = pPlayable ? saturate(pStateC.b) : 0.0;
                        if (pOcc > 0.01)
                        {
                            float pDiag = frac((pixCell.x + pixCell.y) * 0.1667 - floor(_Time.y * 4.0) * 0.1667);
                            float pStripe = step(0.48, pDiag);
                            float3 pOccCol = lerp(float3(0.68, 0.12, 0.09), float3(0.98, 0.78, 0.24), pStripe);
                            pixCol = lerp(pixCol, pOccCol, pOcc * (0.34 + 0.36 * pStripe));
                        }

                        // Golden Hover / Selected Province Highlight (_ProvinceStateTex.g)
                        float pHl = saturate(pStateC.g);
                        if (pHl > 0.01)
                        {
                            pixCol = lerp(pixCol, lerp(pixCol * 1.25, _HighlightColor.rgb, 0.52), pHl * 0.52);
                            if (pOuter)
                                pixCol = lerp(pixCol, _HighlightColor.rgb, pHl * 0.85);
                        }
                    }

                    // Apply Plan A Age Tint, Night Moonlight & Gentle Cloud Shadows cleanly to pixel art
                    float3 pixMoon = lerp(float3(1.0, 1.0, 1.0), float3(0.46, 0.58, 0.88), night3D * 0.78);
                    float pixCloud = lerp(1.0, 0.84, cloudDensity * saturate(_CK3CloudShadowStrength) * (1.0 - tearBlend));
                    pixCol *= ageTintSrgb * pixMoon * pixCloud * clamp(_Brightness, 0.5, 1.6);
                    pixelOut = saturate(pixCol);
                }

                // ---------- 4. CK3 Official Hand-Drawn Paper Map (`flatmap.dds`) Branch ----------
                float3 paperOut = float3(0.0, 0.0, 0.0);
                UNITY_BRANCH
                if (tearBlend > 0.005)
                {
                    float3 pCol = flatSrgb;
                    pCol *= lerp(0.95, 1.05, nCoarse);

                    if (hasPol > 0.001)
                    {
                        float pLuma = dot(pCol, float3(0.299, 0.587, 0.114));
                        float3 watercolor = lerp(pCol * lerp(float3(1.0, 1.0, 1.0), provRgbSmooth * 1.18, 0.85), provRgbSmooth * (0.68 + 0.42 * pLuma), 0.48);
                        float fillAmt = lerp(0.46, 0.82, innerRibbon) * hasPol;
                        pCol = lerp(pCol, watercolor, saturate(fillAmt));
                        float3 borderInk = lerp(float3(0.14, 0.10, 0.07), provRgbSmooth * 0.25, 0.35);
                        pCol = lerp(pCol, borderInk, outerBorder * hasPol * 0.88);
                    }
                    // Far Paper Map: zero internal province lines for crisp imperial legibility (#140)!
                    if (occMask > 0.01)
                    {
                        float diag = frac((uv.x * 160.0 + uv.y * 80.0) - _Time.y * 0.06);
                        float stripe = smoothstep(0.26, 0.36, diag) * (1.0 - smoothstep(0.64, 0.74, diag));
                        float3 occInk = lerp(float3(0.58, 0.14, 0.10), float3(0.88, 0.66, 0.24), stripe);
                        pCol = lerp(pCol, occInk, occMask * (0.34 + 0.38 * stripe));
                    }
                    if (hlGlow > 0.01)
                    {
                        pCol = lerp(pCol, lerp(pCol * 1.18, _HighlightColor.rgb, 0.45), hlGlow * 0.45);
                        pCol = lerp(pCol, _HighlightColor.rgb, outerBorder * hlGlow * 0.75);
                    }
                    pCol *= lerp(float3(1.0, 1.0, 1.0), float3(0.76, 0.72, 0.78), nightRaw * 0.45);
                    paperOut = saturate(pCol);
                }

                // Delicate warm deckle highlight right along the moving paper-tear edge
                float3 worldOut = lerp(color3D, pixelOut, pixBlend);
                float3 finalCol = lerp(worldOut, paperOut, tearBlend);
                float tearEdge = smoothstep(0.08, 0.48, tearBlend) * smoothstep(0.92, 0.52, tearBlend);
                float tearActive = step(0.002, paperT) * step(paperT, 0.998);
                finalCol = lerp(finalCol, float3(0.92, 0.86, 0.74), tearEdge * tearActive * 0.38);

                return fixed4(saturate(finalCol), 1.0);
            }
            ENDCG
        }
    }

    Fallback Off
}
