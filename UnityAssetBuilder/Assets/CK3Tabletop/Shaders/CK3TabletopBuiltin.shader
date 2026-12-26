Shader "Custom/CK3TabletopBuiltin"
{
    Properties
    {
        _BaseMap ("Base Diffuse", 2D) = "white" {}
        [NoScaleOffset] _NormalMap ("CK3 RRxG Normal", 2D) = "bump" {}
        [NoScaleOffset] _PropertiesMap ("CK3 Properties (G=Spec B=Metal A=Rough)", 2D) = "white" {}
        [NoScaleOffset] _CK3EnvMap ("CK3 Environment Cubemap", Cube) = "black" {}
        [NoScaleOffset] _LightDecalMap ("Floor Baked Lighting / Decal Map", 2D) = "white" {}
        [NoScaleOffset] _DetailMap ("CK3 Detail Map (B=Rough RRxG=Normal)", 2D) = "gray" {}

        _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _TileScale ("UV0 Tiling (xy=scale zw=offset)", Vector) = (1, 1, 0, 0)

        _UseNormalMap ("Use Normal Map (0/1)", Float) = 1
        _NormalStrength ("Normal Strength", Range(0, 2)) = 1.0

        _UsePropertiesMap ("Use Properties Map (0/1)", Float) = 1
        _DefaultSpecular ("Fallback Specular (CK3 G)", Range(0, 1)) = 0.20
        _DefaultMetalness ("Fallback Metalness (CK3 B)", Range(0, 1)) = 0.0
        _DefaultRoughness ("Fallback Roughness (CK3 A)", Range(0.05, 1)) = 0.65

        _UseDetailMap ("Use Detail Map (0/1)", Float) = 0
        _DetailTiling ("Detail Tiling (xy=scale zw=offset)", Vector) = (1, 1, 0, 0)
        _DetailRoughnessStrength ("Detail Roughness Strength", Range(0, 1)) = 0.0
        _DetailNormalStrength ("Detail Normal Strength", Range(0, 1)) = 0.0

        _UseBakedLighting ("Use Baked Lighting RGB (0/1)", Float) = 0
        _UseLightingDecal ("Use Lighting Decal Alpha*2 (0/1)", Float) = 0
        _FakeScattering ("Candle Wax Subsurface Glow (0/1)", Float) = 0

        _UseWorldSpaceLighting ("0=CK3 Local Space 1=World Space", Float) = 0
        _SunDir ("Sun Direction", Vector) = (-3.3, 2.3, -1.0, 0)
        _SunColor ("Sun Color", Color) = (1.0, 0.948, 0.90, 1)
        _SunIntensity ("Sun Intensity", Float) = 3.0
        _IblScale ("IBL Scale", Float) = 1.0
        _SpecularFactor ("Specular Factor", Float) = 1.0
        _AmbientFill ("Ambient Fill (Linear)", Color) = (0.04, 0.032, 0.025, 1)

        _Exposure ("Exposure", Float) = 1.65
        _Contrast ("Contrast", Float) = 1.05
        _Pivot ("Contrast Pivot", Float) = 0.12
        _Warmth ("Warmth Shift", Range(-1, 1)) = 0.0
        _Brightness ("Brightness Multiplier", Float) = 1.0
        _TonemapMode ("Tonemap (0=ACES Hill 1=ACES Narkowicz 2=Uchimura)", Float) = 0

        [Toggle(_ALPHATEST_ON)] _AlphaClip ("Alpha Clip", Float) = 0
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.5
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull Mode", Float) = 2
        _GlobalOpacity ("Global Opacity", Range(0, 1)) = 1.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
            "DisableBatching" = "True"
        }

        Pass
        {
            Name "CK3TabletopForward"
            Tags { "LightMode" = "ForwardBase" }

            Cull [_Cull]
            ZWrite On
            ZTest LEqual

            CGPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_local _ _ALPHATEST_ON

            #include "UnityCG.cginc"
            #include "Lighting.cginc"
            #include "AutoLight.cginc"

            sampler2D _BaseMap;
            float4 _BaseMap_ST;
            sampler2D _NormalMap;
            sampler2D _PropertiesMap;
            samplerCUBE _CK3EnvMap;
            sampler2D _LightDecalMap;
            sampler2D _DetailMap;

            float4 _BaseColor;
            float4 _TileScale;

            float _UseNormalMap;
            float _NormalStrength;

            float _UsePropertiesMap;
            float _DefaultSpecular;
            float _DefaultMetalness;
            float _DefaultRoughness;

            float _UseDetailMap;
            float4 _DetailTiling;
            float _DetailRoughnessStrength;
            float _DetailNormalStrength;

            float _UseBakedLighting;
            float _UseLightingDecal;
            float _FakeScattering;

            float _UseWorldSpaceLighting;
            float4 _SunDir;
            float4 _SunColor;
            float _SunIntensity;
            float _IblScale;
            float _SpecularFactor;
            float4 _AmbientFill;

            float _Exposure;
            float _Contrast;
            float _Pivot;
            float _Warmth;
            float _Brightness;
            float _TonemapMode;

            float _Cutoff;
            float _GlobalOpacity;

            struct Attributes
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 tangent : TANGENT;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 pos : SV_POSITION;
                float2 uv0 : TEXCOORD0;
                float3 normalOS : TEXCOORD1;
                float4 tangentOS : TEXCOORD2;
                float3 viewDirOS : TEXCOORD3;
                float3 normalWS : TEXCOORD4;
                float4 tangentWS : TEXCOORD5;
                float3 viewDirWS : TEXCOORD6;
            };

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

            float3 SafeNormalize(float3 v, float3 fallback)
            {
                float lenSq = dot(v, v);
                return lenSq > 1e-8 ? v * rsqrt(lenSq) : fallback;
            }

            // Authentic CK3 Clausewitz RRxG normal decoding (cw/utility.fxh)
            float3 UnpackCK3RRxGNormal(float4 s)
            {
                float x = s.g * 2.0 - 1.0;
                float y = -(s.a * 2.0 - 1.0);
                float z = sqrt(saturate(1.0 - x * x - y * y));
                return float3(x, y, z);
            }

            float3 CK3FresnelSchlick(float3 f0, float3 f90, float cosAngle)
            {
                float t = saturate(1.0 - cosAngle);
                float t2 = t * t;
                return f0 + (f90 - f0) * (t2 * t2 * t);
            }

            float CK3DGGX(float nDotH, float alpha)
            {
                float alpha2 = alpha * alpha;
                float f = (nDotH * alpha2 - nDotH) * nDotH + 1.0;
                return alpha2 / max(UNITY_PI * f * f, 0.0001);
            }

            float CK3VOptimized(float lDotH, float alpha)
            {
                float k = alpha * 0.5;
                float k2 = k * k;
                return 0.25 / max(lDotH * lDotH * (1.0 - k2) + k2, 0.0001);
            }

            float3 CK3GetSpecularDominantDirection(float3 normal, float3 reflection, float roughness)
            {
                float smoothness = saturate(1.0 - roughness);
                float factor = smoothness * (sqrt(smoothness) + roughness);
                return SafeNormalize(lerp(normal, reflection, factor), normal);
            }

            float CK3BurleyToMipSimple(float perceptualRoughness)
            {
                const float mipCount = 10.0;
                const float mipOffset = 2.0;
                float scale = perceptualRoughness * (1.7 - 0.7 * perceptualRoughness);
                return scale * (mipCount - 1.0 - mipOffset);
            }

            float3 CK3RRTAndODTFit(float3 v)
            {
                float3 a = v * (v + 0.0245786) - 0.000090537;
                float3 b = v * (0.983729 * v + 0.4329510) + 0.238081;
                return a / max(b, 0.00001);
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
                color = CK3RRTAndODTFit(color);
                color = mul(outputMat, color);
                return saturate(color);
            }

            float3 CK3ToneMapAcesNarkowicz(float3 color)
            {
                color = max(color, 0.0);
                return saturate((color * (2.51 * color + 0.03)) / (color * (2.43 * color + 0.59) + 0.14));
            }

            float3 CK3ToneMapUchimura(float3 x)
            {
                x = max(x, 0.00001);
                const float P = 1.0;
                const float a = 1.0;
                const float m = 0.22;
                const float l = 0.4;
                const float c = 1.33;
                const float b = 0.0;

                float l0 = ((P - m) * l) / a;
                float S0 = m + l0;
                float S1 = m + a * l0;
                float C2 = (a * P) / (P - S1);
                float CP = -C2 / P;

                float3 w0 = 1.0 - smoothstep(0.0, m, x);
                float3 w2 = step(m + l0, x);
                float3 w1 = 1.0 - w0 - w2;

                float3 T = m * pow(x / m, c) + b;
                float3 S = P - (P - S1) * exp(CP * (x - S0));
                float3 L = m + a * (x - m);

                return saturate(T * w0 + L * w1 + S * w2);
            }

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv0 = TRANSFORM_TEX(v.uv, _BaseMap);

                o.normalOS = normalize(v.normal);
                float tLenOS = length(v.tangent.xyz);
                o.tangentOS = float4(tLenOS > 0.0001 ? v.tangent.xyz / tLenOS : float3(1, 0, 0), v.tangent.w);

                float3 camPosOS = mul(unity_WorldToObject, float4(_WorldSpaceCameraPos, 1.0)).xyz;
                o.viewDirOS = camPosOS - v.vertex.xyz;

                float3 posWS = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.normalWS = UnityObjectToWorldNormal(v.normal);
                float3 tanWS = mul((float3x3)unity_ObjectToWorld, v.tangent.xyz);
                float tLenWS = length(tanWS);
                o.tangentWS = float4(tLenWS > 0.0001 ? tanWS / tLenWS : float3(1, 0, 0), v.tangent.w);
                o.viewDirWS = _WorldSpaceCameraPos - posWS;
                return o;
            }

            fixed4 Frag(Varyings i) : SV_Target
            {
                float2 rawUV = i.uv0;
                float2 tiledUV = rawUV * _TileScale.xy + _TileScale.zw;

                float4 baseSample = tex2D(_BaseMap, tiledUV);
                float alpha = baseSample.a * _BaseColor.a * _GlobalOpacity;
                #if defined(_ALPHATEST_ON)
                    clip(alpha - _Cutoff);
                #endif

                float3 albedoLin = CK3ToLinear(baseSample.rgb) * CK3ToLinear(_BaseColor.rgb);

                // Select lighting frame: CK3 local space (default, rotation-invariant) or world space
                bool useWorld = _UseWorldSpaceLighting > 0.5;
                float3 baseN = SafeNormalize(useWorld ? i.normalWS : i.normalOS, float3(0.0, 1.0, 0.0));
                float4 baseT = useWorld ? i.tangentWS : i.tangentOS;
                float3 orthoT = baseT.xyz - baseN * dot(baseN, baseT.xyz);
                float3 fallbackAxis = abs(baseN.y) < 0.99 ? float3(0.0, 1.0, 0.0) : float3(0.0, 0.0, 1.0);
                float3 fallbackT = SafeNormalize(cross(fallbackAxis, baseN), float3(1.0, 0.0, 0.0));
                float3 T = SafeNormalize(orthoT, fallbackT);
                float tSign = baseT.w < 0.0 ? -1.0 : 1.0;
                float3 B = SafeNormalize(cross(baseN, T) * tSign, cross(baseN, fallbackT));
                float3 toCamera = SafeNormalize(useWorld ? i.viewDirWS : i.viewDirOS, float3(0.0, 1.0, 0.0));

                // Properties: CK3 G=specular, B=metalness, A=perceptualRoughness
                float specG = _DefaultSpecular;
                float metalness = _DefaultMetalness;
                float perceptualRoughness = _DefaultRoughness;
                if (_UsePropertiesMap > 0.5)
                {
                    float4 propSample = tex2D(_PropertiesMap, tiledUV);
                    specG = propSample.g;
                    metalness = propSample.b;
                    perceptualRoughness = propSample.a;
                }

                // Normal map (CK3 RRxG tangent-space format)
                float3 N = baseN;
                if (_UseNormalMap > 0.5)
                {
                    float3 nTS = UnpackCK3RRxGNormal(tex2D(_NormalMap, tiledUV));
                    nTS.xy *= _NormalStrength;
                    nTS = SafeNormalize(nTS, float3(0.0, 0.0, 1.0));
                    N = SafeNormalize(nTS.x * T + nTS.y * B + nTS.z * baseN, baseN);
                }

                // Optional CK3 detail map (index=6: B=roughness delta, RRxG=detail normal)
                if (_UseDetailMap > 0.5)
                {
                    float2 detailUV = tiledUV * _DetailTiling.xy + _DetailTiling.zw;
                    float4 detailSample = tex2D(_DetailMap, detailUV);
                    float detailRough = detailSample.b - 0.5;
                    perceptualRoughness = lerp(
                        perceptualRoughness,
                        detailRough < 0.0 ? 0.0 : 1.0,
                        saturate(abs(detailRough * _DetailRoughnessStrength)));

                    float3 detailTS = UnpackCK3RRxGNormal(detailSample);
                    float3 detailN = SafeNormalize(detailTS.x * T + detailTS.y * B + detailTS.z * baseN, baseN);
                    N = SafeNormalize(N + detailN * _DetailNormalStrength, N);
                }

                // Clamp minimum roughness + apply screen-space normal variance Specular AA to eliminate 1-px floor fireflies
                bool isFloor = (_UseBakedLighting > 0.5 || _UseLightingDecal > 0.5);
                float minRough = isFloor ? 0.24 : 0.16;
                perceptualRoughness = clamp(perceptualRoughness, minRough, 1.0);
                float3 dndu = ddx(N);
                float3 dndv = ddy(N);
                float normalVariance = saturate(dot(dndu, dndu) + dot(dndv, dndv));
                perceptualRoughness = saturate(sqrt(perceptualRoughness * perceptualRoughness + normalVariance * 0.35));

                float roughness = max(perceptualRoughness * perceptualRoughness, 0.0256);
                metalness = saturate(metalness);
                float sampledSpecular = 0.25 * saturate(specG);

                float3 diffuseColor = lerp(albedoLin, float3(0.0, 0.0, 0.0), metalness);
                float3 specularColor = lerp(sampledSpecular.xxx, albedoLin, metalness);

                float3 toLight = SafeNormalize(_SunDir.xyz, float3(0.0, 1.0, 0.0));
                float3 halfDir = SafeNormalize(toCamera + toLight, N);
                float nDotL = saturate(dot(N, toLight)) + 0.00001;
                float nDotH = saturate(dot(N, halfDir));
                float lDotH = saturate(dot(toLight, halfDir));

                float3 sunColorLin = CK3ToLinear(_SunColor.rgb);
                float3 lightIntensity = sunColorLin * _SunIntensity;

                float3 diffuseLight = (1.0 / UNITY_PI) * diffuseColor * lightIntensity * nDotL;
                float3 fresnel = CK3FresnelSchlick(specularColor, float3(1.0, 1.0, 1.0), lDotH);
                float distribution = CK3DGGX(nDotH, lerp(0.05, 1.0, roughness));
                float visibility = CK3VOptimized(lDotH, roughness);
                float3 specularLight = min(max(distribution * fresnel * visibility * lightIntensity * nDotL, 0.0), 3.0);

                // Cubemap IBL (in CK3 orientation so +Y ceiling always matches tabletop up)
                float3 diffuseRadiance = CK3ToLinear(texCUBElod(_CK3EnvMap, float4(N, 7.0)).rgb) * _IblScale;
                float3 diffuseIbl = diffuseRadiance * diffuseColor;

                float3 reflection = reflect(-toCamera, N);
                float3 dominantReflection = CK3GetSpecularDominantDirection(N, reflection, roughness);
                float nDotR = saturate(dot(N, dominantReflection));
                float3 specularReflection = CK3FresnelSchlick(specularColor, float3(1.0, 1.0, 1.0), nDotR);
                float specularFade = 1.0 / (roughness * roughness + 1.0);
                float3 specularRadiance = CK3ToLinear(
                    texCUBElod(_CK3EnvMap, float4(dominantReflection, CK3BurleyToMipSimple(perceptualRoughness))).rgb
                ) * _IblScale;
                float3 specularIbl = min(max(specularRadiance * specularFade * specularReflection, 0.0), 3.0);

                float3 color = diffuseLight
                    + diffuseIbl
                    + _AmbientFill.rgb * diffuseColor
                    + (specularLight + specularIbl) * _SpecularFactor;

                // Subtle warm candle wax subsurface glow
                if (_FakeScattering > 0.5)
                {
                    color += albedoLin * float3(1.0, 0.62, 0.30) * 0.28;
                }

                // CK3 map_floor baked lighting & lighting decal (sampled at un-tiled rawUV)
                if (isFloor)
                {
                    float4 lightDecal = tex2D(_LightDecalMap, rawUV);
                    if (_UseBakedLighting > 0.5)
                    {
                        color *= max(lightDecal.rgb, float3(0.025, 0.025, 0.028));
                    }
                    if (_UseLightingDecal > 0.5)
                    {
                        color = min(color * (lightDecal.a * 2.0), 4.0);
                    }
                }

                // Final HDR range safety clamp before tonemapping (SafeNormalize guarantees finite non-NaN inputs)
                color = clamp(color, 0.0, 16.0);

                // Built-in CK3 Exposure + Contrast + Warmth + Filmic Tonemapping
                color *= _Exposure * _Brightness;
                float preContrastLum = dot(color, float3(0.2126, 0.7152, 0.0722));
                float contrastFade = smoothstep(0.0, 0.02, preContrastLum);
                float3 contrasted = max(0.0, (color - _Pivot) * _Contrast + _Pivot);
                color = lerp(color, contrasted, contrastFade);

                if (abs(_Warmth) > 0.001)
                {
                    float3 warmMult = float3(
                        1.0 + _Warmth * 0.14,
                        1.0 + _Warmth * 0.02,
                        1.0 - _Warmth * 0.16);
                    color *= max(warmMult, 0.1);
                }

                if (_TonemapMode < 0.5)
                {
                    color = CK3ToneMapAcesHill(color);
                }
                else if (_TonemapMode < 1.5)
                {
                    color = CK3ToneMapAcesNarkowicz(color);
                }
                else
                {
                    color = CK3ToneMapUchimura(color);
                }

                color = CK3ToOutputSpace(color);
                return fixed4(color, saturate(alpha));
            }
            ENDCG
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            Cull [_Cull]
            ZWrite On
            ZTest LEqual

            CGPROGRAM
            #pragma target 4.5
            #pragma vertex VertShadow
            #pragma fragment FragShadow
            #pragma multi_compile_shadowcaster
            #pragma multi_compile_local _ _ALPHATEST_ON

            #include "UnityCG.cginc"

            sampler2D _BaseMap;
            float4 _BaseMap_ST;
            float4 _BaseColor;
            float4 _TileScale;
            float _Cutoff;
            float _GlobalOpacity;

            struct ShadowAttr
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct ShadowVaryings
            {
                V2F_SHADOW_CASTER;
                float2 uv : TEXCOORD1;
            };

            ShadowVaryings VertShadow(ShadowAttr v)
            {
                ShadowVaryings o;
                TRANSFER_SHADOW_CASTER_NORMALOFFSET(o)
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap) * _TileScale.xy + _TileScale.zw;
                return o;
            }

            float4 FragShadow(ShadowVaryings i) : SV_Target
            {
                #if defined(_ALPHATEST_ON)
                    float alpha = tex2D(_BaseMap, i.uv).a * _BaseColor.a * _GlobalOpacity;
                    clip(alpha - _Cutoff);
                #endif
                SHADOW_CASTER_FRAGMENT(i)
            }
            ENDCG
        }
    }

    Fallback Off
}
