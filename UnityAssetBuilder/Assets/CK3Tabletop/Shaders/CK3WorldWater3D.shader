Shader "Custom/CK3WorldWater3D"
{
    Properties
    {
        _TerrainDataTex ("Terrain Data (R=SmoothHeight G=Biome B=CoastSDF A=Detail)", 2D) = "gray" {}
        _AmbientNormalTex ("CK3 Water Ambient Normal (RGB)", 2D) = "bump" {}
        _FlowNormalTex ("CK3 Water Flow Normal (RGB)", 2D) = "bump" {}
        _FoamTex ("CK3 Water Foam (G=Large B=Small)", 2D) = "black" {}
        [NoScaleOffset] _CK3EnvMap ("CK3 Environment Cubemap", Cube) = "black" {}

        _SeaLevel ("Sea Level in TerrainData.r", Range(0.05, 0.85)) = 0.38
        _FlatMapLerp ("CK3 Flat-Map Transition (0=3D Water, 1=Fade to Paper)", Range(0, 1)) = 0.0
        _OpaqueBackdropMode ("0=3D Coastal Water, 1=Opaque Deep-Ocean Backdrop", Float) = 0.0

        _ShallowColor ("Shallow Coastal Water Color", Color) = (0.14, 0.44, 0.48, 1)
        _DeepColor ("Deep Ocean Water Color", Color) = (0.04, 0.12, 0.21, 1)
        _SkyReflectColor ("Sky Reflection Tint", Color) = (0.48, 0.58, 0.68, 1)
        _FoamColor ("Shoreline Foam Color", Color) = (0.90, 0.93, 0.94, 1)

        _WaveScale ("Wave World-Space Tiling", Float) = 0.036
        _WaveSpeed ("Wave Animation Speed", Float) = 0.28
        _WaveStrength ("Wave Normal Strength", Range(0, 1.5)) = 0.26
        _ShoreFadeDepth ("Shallow Shoreline Fade Depth", Range(0.01, 0.25)) = 0.032
        _DepthAbsorption ("Water Depth Absorption Rate", Range(1, 20)) = 7.5
        _FoamDepth ("Shore Foam Depth Band", Range(0.01, 0.25)) = 0.032
        _FoamStrength ("Shore Foam Intensity", Range(0, 2)) = 0.60

        // Self-contained CK3 Sun & IBL (WorldBox space: -Z is UP)
        _SunDir ("Sun Direction (WorldBox Space, -Z is Up)", Vector) = (-2.8, 1.2, -2.6, 0)
        _SunColor ("Sun Specular Color", Color) = (1.0, 0.93, 0.82, 1)
        _SunIntensity ("Sun Specular Intensity", Float) = 2.4
        _SpecularPower ("Sun Glint Tightness", Range(16, 256)) = 56.0
        _IblScale ("Cubemap Reflection Scale", Float) = 0.30
        _Exposure ("Exposure", Float) = 1.35
        _Warmth ("Warmth Shift", Range(-1, 1)) = 0.0
        _Brightness ("Brightness Multiplier", Float) = 1.0
        _GlobalOpacity ("Global Opacity", Range(0, 1)) = 1.0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent-10"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
            "DisableBatching" = "True"
        }

        Pass
        {
            Name "CK3WorldWater3DPass"
            Cull Off
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha
            Offset -1, -1

            CGPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag

            #include "UnityCG.cginc"

            sampler2D _TerrainDataTex;
            sampler2D _AmbientNormalTex;
            sampler2D _FlowNormalTex;
            sampler2D _FoamTex;
            samplerCUBE _CK3EnvMap;
            // Plan A Era Atmosphere Globals (driven via Shader.SetGlobal*, NOT in Properties)
            sampler2D _CK3CloudShadowTex;
            float _CK3NightAmount;
            float4 _CK3AgeTint;
            float _CK3CloudShadowStrength;

            float _SeaLevel;
            float _FlatMapLerp;
            float _OpaqueBackdropMode;

            float4 _ShallowColor;
            float4 _DeepColor;
            float4 _SkyReflectColor;
            float4 _FoamColor;

            float _WaveScale;
            float _WaveSpeed;
            float _WaveStrength;
            float _ShoreFadeDepth;
            float _DepthAbsorption;
            float _FoamDepth;
            float _FoamStrength;

            float4 _SunDir;
            float4 _SunColor;
            float _SunIntensity;
            float _SpecularPower;
            float _IblScale;
            float _Exposure;
            float _Warmth;
            float _Brightness;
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
                float3 posWS : TEXCOORD1;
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

            // Authentic CK3 water normal unpacking (cw/utility.fxh UnpackNormal: RGB - 0.5, flip G)
            float2 UnpackCK3WaterNormalXY(float4 s)
            {
                float x = s.r * 2.0 - 1.0;
                float y = -(s.g * 2.0 - 1.0);
                return float2(x, y);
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
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.posWS = mul(unity_ObjectToWorld, v.vertex).xyz;
                return o;
            }

            fixed4 Frag(Varyings i) : SV_Target
            {
                bool backdropMode = _OpaqueBackdropMode > 0.5;

                // Fade water cleanly as paper map takes over (in 3D mode)
                float paperFade = backdropMode ? 1.0 : (1.0 - smoothstep(0.68, 0.99, _FlatMapLerp));
                if (paperFade <= 0.002)
                {
                    discard;
                }

                float4 terrain = tex2D(_TerrainDataTex, i.uv);
                float terrainH = terrain.r;
                float coastSdf = terrain.b - 0.5; // <0 ocean, >0 land

                // Water depth from both heightmap and coastal signed distance field
                float heightDepth = _SeaLevel - terrainH;
                float sdfOceanDepth = max(-coastSdf, 0.0);
                float waterDepth = backdropMode
                    ? max(max(heightDepth, sdfOceanDepth * 0.65), 0.008)
                    : max(heightDepth, (coastSdf < 0.0 ? sdfOceanDepth * 0.45 : heightDepth));

                if (!backdropMode && waterDepth <= 0.001)
                {
                    discard;
                }

                // 3-layer scrolling CK3 water wave normals in world XY plane
                float t = _Time.y * _WaveSpeed;
                float2 wuv = i.posWS.xy * _WaveScale;

                float2 n1 = UnpackCK3WaterNormalXY(tex2D(_AmbientNormalTex, wuv * 1.00 + float2( t * 0.18,  t * 0.11)));
                float2 n2 = UnpackCK3WaterNormalXY(tex2D(_AmbientNormalTex, wuv * 1.65 + float2(-t * 0.14,  t * 0.21)));
                float2 n3 = UnpackCK3WaterNormalXY(tex2D(_FlowNormalTex,    wuv * 2.40 + float2( t * 0.09, -t * 0.17)));

                float2 waveXY = (n1 * 0.50 + n2 * 0.32 + n3 * 0.25) * _WaveStrength;
                // WorldBox water normal points toward -Z (sky)
                float3 N = SafeNormalize(float3(waveXY.x, waveXY.y, -1.0), float3(0.0, 0.0, -1.0));

                float3 toCamera = SafeNormalize(_WorldSpaceCameraPos - i.posWS, float3(0.0, 0.0, -1.0));
                float3 toLight = SafeNormalize(_SunDir.xyz, float3(-0.5, 0.2, -0.8));
                float3 halfDir = SafeNormalize(toCamera + toLight, N);

                // Depth-based color absorption (turquoise shallows -> deep CK3 ocean blue/slate)
                float depthFactor = 1.0 - exp(-max(waterDepth, 0.0) * _DepthAbsorption);
                float3 shallowLin = CK3ToLinear(_ShallowColor.rgb);
                float3 deepLin = CK3ToLinear(_DeepColor.rgb);
                float3 waterBase = lerp(shallowLin, deepLin, saturate(depthFactor));

                // Subtle diffuse wave modulation
                float nDotL = saturate(dot(N, toLight));
                waterBase *= (0.72 + 0.42 * nDotL);

                // Fresnel sky & CK3 cubemap reflection (silky deep ocean, zero metallic glare)
                float nDotV = saturate(dot(N, toCamera));
                float fresnel = 0.03 + 0.46 * pow(saturate(1.0 - nDotV), 4.0);

                float3 reflWS = reflect(-toCamera, N);
                float3 ck3Refl = float3(reflWS.x, -reflWS.z, reflWS.y);
                float3 envRefl = min(CK3ToLinear(texCUBElod(_CK3EnvMap, float4(ck3Refl, 3.8)).rgb) * _IblScale, 0.45);
                float3 skyRefl = CK3ToLinear(_SkyReflectColor.rgb) * 0.42;
                float3 totalRefl = (envRefl + skyRefl) * fresnel;

                // Soft warm sunlight ocean glints (aggressive Specular AA eliminates grainy upper-left sparkle noise)
                float3 dndu = ddx(N);
                float3 dndv = ddy(N);
                float normalVar = saturate(dot(dndu, dndu) + dot(dndv, dndv));
                float specExp = lerp(_SpecularPower, 16.0, saturate(normalVar * 6.0));
                float nDotH = saturate(dot(N, halfDir));
                float specGlint = min(pow(nDotH, specExp) * (specExp * 0.0085), 0.95);
                float3 sunLin = CK3ToLinear(_SunColor.rgb) * _SunIntensity;
                float3 sunSpec = sunLin * specGlint * 0.32;

                float3 color = waterBase + totalRefl + sunSpec;

                // Soft multi-layer animated CK3 coastline surf & lapping foam driven by smooth CoastSDF (active in both 3D & VanillaPixel!)
                float foamMask = 0.0;
                if (_FoamStrength > 0.001)
                {
                    float coastDist = max(-coastSdf, 0.0);
                    // Tight ocean coastal surf ribbon attenuated in narrow/shallow river mouths for seamless merge into terrain rivers
                    float effectiveCoast = min(waterDepth * 1.15, coastDist * 1.40 + waterDepth * 0.25);
                    float estuaryAtten = smoothstep(0.006, 0.024, waterDepth);
                    float backdropWaterMask = backdropMode ? smoothstep(0.018, -0.003, coastSdf) : 1.0;
                    float shoreBand = (1.0 - smoothstep(0.0, _FoamDepth, effectiveCoast)) * estuaryAtten * backdropWaterMask;

                    float2 fuv = i.posWS.xy * (_WaveScale * 2.4);
                    float foamLarge = tex2D(_FoamTex, fuv * 0.75 + float2(t * 0.08, -t * 0.06)).g;
                    float foamSmall = tex2D(_FoamTex, fuv * 1.95 + float2(-t * 0.11, t * 0.09)).b;
                    float foamPattern = smoothstep(0.20, 0.78, foamLarge * 0.62 + foamSmall * 0.52);

                    // Rolling dual-crest surf lines gently lapping inward toward the beach
                    float crest1 = smoothstep(0.35, 0.92, 0.5 + 0.5 * sin(t * 3.4 - effectiveCoast * 95.0 + foamLarge * 2.8));
                    float crest2 = smoothstep(0.45, 0.95, 0.5 + 0.5 * sin(t * 2.3 - effectiveCoast * 155.0 + foamSmall * 2.2));
                    float surfWaves = saturate(crest1 * 0.75 + crest2 * 0.45) * shoreBand;

                    // Soft frothy edge right where water meets wet sand
                    float innerFroth = (1.0 - smoothstep(0.0, 0.024, effectiveCoast)) * smoothstep(0.0, 0.004, waterDepth) * backdropWaterMask;
                    foamMask = saturate((surfWaves * (0.45 + 0.75 * foamPattern) + innerFroth * (0.55 + 0.45 * foamPattern)) * _FoamStrength);
                }

                float3 foamLin = CK3ToLinear(_FoamColor.rgb) * (0.85 + 0.25 * nDotL);
                color = lerp(color, foamLin, foamMask * 0.90);

                // Plan A Era Atmosphere: drifting cloud shadows, age tint & moonlit night (keeps VanillaPixel crisp!)
                float2 cloudDrift = float2(-1.0, 0.4) * (_Time.y * 0.0065);
                float cl1 = tex2D(_CK3CloudShadowTex, i.posWS.xy * 0.0042 + cloudDrift).r;
                float cl2 = tex2D(_CK3CloudShadowTex, i.posWS.xy * 0.0095 + cloudDrift * 1.65 + float2(0.37, 0.61)).g;
                float cloudDensity = smoothstep(0.34, 0.80, (cl1 * 0.65 + cl2 * 0.35)) * step(0.005, cl1 + cl2);
                float cloudFactor = lerp(1.0, 1.0 - 0.22 * cloudDensity, saturate(_CK3CloudShadowStrength) * paperFade);

                float3 ageTintSrgb = dot(_CK3AgeTint.rgb, 1.0) > 0.01 ? _CK3AgeTint.rgb : float3(1.0, 1.0, 1.0);
                float night = saturate(_CK3NightAmount) * lerp(1.0, 0.35, saturate(_FlatMapLerp));
                float3 moonTint = lerp(float3(1.0, 1.0, 1.0), float3(0.50, 0.65, 0.95), night);
                color *= CK3ToLinear(ageTintSrgb) * moonTint * lerp(1.0, 0.44, night) * cloudFactor;

                // Exposure, Warmth, ACES Filmic Tonemap & Gamma Output
                color = clamp(color * _Exposure * _Brightness, 0.0, 16.0);
                if (abs(_Warmth) > 0.001)
                {
                    color *= max(float3(1.0 + _Warmth * 0.12, 1.0 + _Warmth * 0.02, 1.0 - _Warmth * 0.14), 0.1);
                }
                color = CK3ToneMapAcesHill(color);

                // Alpha: transparent right at shoreline -> richly opaque in deeper ocean (zero tabletop leak!)
                float shoreAlpha = backdropMode
                    ? 1.0
                    : saturate(smoothstep(0.0, _ShoreFadeDepth, waterDepth) * 0.86 + depthFactor * 0.20 + foamMask * 0.55);
                float outAlpha = saturate(shoreAlpha * paperFade * _GlobalOpacity);

                return fixed4(CK3ToOutputSpace(color), outAlpha);
            }
            ENDCG
        }
    }

    Fallback Off
}
