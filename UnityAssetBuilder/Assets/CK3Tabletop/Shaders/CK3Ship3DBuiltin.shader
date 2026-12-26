Shader "Custom/CK3Ship3DBuiltin"
{
    Properties
    {
        _BaseMap ("Ship Diffuse (Hull / Sail)", 2D) = "gray" {}
        [NoScaleOffset] _NormalMap ("Ship RRxG Normal", 2D) = "bump" {}
        [NoScaleOffset] _PropertiesMap ("Ship Properties (R=UserColor G=Spec B=Metal A=Rough)", 2D) = "white" {}
        [NoScaleOffset] _CK3EnvMap ("CK3 Environment Cubemap", Cube) = "black" {}

        _BaseColor ("Calibrated Albedo Lift", Color) = (1.6, 1.56, 1.50, 1)
        _KingColor ("Instance Kingdom Tint (RGB) & Fade (A)", Color) = (1, 1, 1, 1)
        _KingTintStrength ("Sail/Banner Kingdom Color Strength", Range(0, 1)) = 0.55
        _IsSailSubmesh ("Sail Submesh Hint (0=Hull/Mixed, 1=Dedicated Sail)", Float) = 0.0
        _Cutoff ("Alpha Cutoff (0=Opaque, >0=AlphaClip)", Range(0, 1)) = 0.0
        _FadeAlpha ("Paper Transition Bayer Fade (0..1)", Range(0, 1)) = 1.0
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull Mode", Float) = 0

        // WorldBox Space Lighting (-Z is UP towards camera)
        _SunDir ("Sun Direction (WorldBox Space, -Z is Up)", Vector) = (-2.8, 1.2, -2.6, 0)
        _SunColor ("Sun Color", Color) = (1.0, 0.94, 0.86, 1)
        _SunIntensity ("Sun Intensity", Float) = 3.25
        _SkyAmbient ("Sky Hemisphere Ambient", Color) = (0.50, 0.54, 0.58, 1)
        _GroundAmbient ("Ocean Bounce Ambient", Color) = (0.24, 0.30, 0.34, 1)
        _IblScale ("Cubemap IBL Scale", Float) = 0.48
        _Exposure ("Exposure", Float) = 1.48
        _Contrast ("Contrast", Float) = 1.03
        _Warmth ("Warmth Shift", Range(-1, 1)) = 0.0
        _Brightness ("Brightness Multiplier", Float) = 1.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry+22"
        }

        Pass
        {
            Name "CK3Ship3DForward"
            Tags { "LightMode" = "ForwardBase" }

            Cull [_Cull]
            ZWrite On
            ZTest LEqual

            CGPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing

            #include "UnityCG.cginc"

            sampler2D _BaseMap;
            float4 _BaseMap_ST;
            sampler2D _NormalMap;
            sampler2D _PropertiesMap;
            samplerCUBE _CK3EnvMap;

            // Plan A Era Atmosphere Globals (driven via Shader.SetGlobal*, NEVER in Properties)
            sampler2D _CK3CloudShadowTex;
            float _CK3NightAmount;
            float4 _CK3AgeTint;
            float _CK3CloudShadowStrength;

            float4 _BaseColor;
            float _KingTintStrength;
            float _IsSailSubmesh;
            float _Cutoff;
            float _FadeAlpha;

            float4 _SunDir;
            float4 _SunColor;
            float _SunIntensity;
            float4 _SkyAmbient;
            float4 _GroundAmbient;
            float _IblScale;
            float _Exposure;
            float _Contrast;
            float _Warmth;
            float _Brightness;

            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(float4, _KingColor)
            UNITY_INSTANCING_BUFFER_END(Props)

            struct Attributes
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 tangent : TANGENT;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 posWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float4 tangentWS : TEXCOORD3;
                float3 localPos : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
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

            float CK3Bayer4x4(float2 screenPos)
            {
                uint2 p = uint2(screenPos) & 3u;
                static const float bayer[16] = {
                    0.0625, 0.5625, 0.1875, 0.6875,
                    0.8125, 0.3125, 0.9375, 0.4375,
                    0.2500, 0.7500, 0.1250, 0.6250,
                    1.0000, 0.5000, 0.8750, 0.3750
                };
                return bayer[p.y * 4u + p.x];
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
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);

                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                o.posWS = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.normalWS = UnityObjectToWorldNormal(v.normal);
                float3 tanWS = mul((float3x3)unity_ObjectToWorld, v.tangent.xyz);
                o.tangentWS = float4(SafeNormalize(tanWS, float3(1.0, 0.0, 0.0)), v.tangent.w);
                o.localPos = v.vertex.xyz;
                return o;
            }

            fixed4 Frag(Varyings i, fixed facing : VFACE) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);

                float4 kingProp = UNITY_ACCESS_INSTANCED_PROP(Props, _KingColor);
                // Safe fallback if _KingColor wasn't populated (rgb==0 && a==0)
                float kingAlpha = (dot(kingProp.rgb, 1.0) < 0.001 && kingProp.a < 0.001) ? 1.0 : kingProp.a;
                float3 kingRgbRaw = (dot(kingProp.rgb, 1.0) < 0.001) ? float3(1.0, 1.0, 1.0) : kingProp.rgb;

                float fade = saturate(_FadeAlpha * kingAlpha);
                if (fade < 0.985)
                {
                    clip(fade - CK3Bayer4x4(i.pos.xy));
                }

                float4 diffSample = tex2D(_BaseMap, i.uv);
                if (_Cutoff > 0.001)
                {
                    clip(diffSample.a - _Cutoff);
                }

                float4 normSample = tex2D(_NormalMap, i.uv);
                float4 propsSample = tex2D(_PropertiesMap, i.uv);

                // Calibrated diffuse + kingdom heraldic sail/banner tinting (safe floor >= 0.56 so dark kingdoms keep vivid sails!)
                float3 albedoSrgb = diffSample.rgb * _BaseColor.rgb;
                float userMask = _IsSailSubmesh > 0.5
                    ? max(propsSample.r, 0.72)
                    : saturate(max(propsSample.r, normSample.b * 0.50));
                float3 safeKingRgb = max(kingRgbRaw, float3(0.56, 0.56, 0.56));
                float tintW = saturate(userMask * _KingTintStrength);
                albedoSrgb *= lerp(float3(1.0, 1.0, 1.0), safeKingRgb, tintW);

                float3 albedoLin = CK3ToLinear(albedoSrgb);

                // Two-sided safe TBN (keeps backfaces of thin cloth sails brightly lit too!)
                float faceSign = facing >= 0.0 ? 1.0 : -1.0;
                float3 baseN = SafeNormalize(i.normalWS * faceSign, float3(0.0, 0.0, -1.0));
                float3 orthoT = i.tangentWS.xyz - baseN * dot(baseN, i.tangentWS.xyz);
                float3 fallbackAxis = abs(baseN.z) < 0.99 ? float3(0.0, 0.0, -1.0) : float3(0.0, 1.0, 0.0);
                float3 fallbackT = SafeNormalize(cross(fallbackAxis, baseN), float3(1.0, 0.0, 0.0));
                float3 T = SafeNormalize(orthoT, fallbackT);
                float tSign = i.tangentWS.w < 0.0 ? -1.0 : 1.0;
                float3 B = SafeNormalize(cross(baseN, T) * tSign, cross(baseN, fallbackT));

                float3 tsN = UnpackCK3RRxGNormal(normSample);
                float3 N = SafeNormalize(tsN.x * T + tsN.y * B + tsN.z * baseN, baseN);

                // Self-contained CK3 PBR lighting in WorldBox space (-Z is UP)
                float3 toCamera = SafeNormalize(_WorldSpaceCameraPos - i.posWS, float3(0.0, 0.0, -1.0));
                float3 toLight = SafeNormalize(_SunDir.xyz, float3(-0.5, 0.2, -0.8));
                float3 halfDir = SafeNormalize(toCamera + toLight, N);

                // Gentle wrapped diffuse + warm sail translucency keeps hulls & billowed sails crisp from every heading
                float nDotL = saturate((dot(N, toLight) + 0.30) / 1.30);
                float nDotH = saturate(dot(N, halfDir));

                float3 dndu = ddx(N);
                float3 dndv = ddy(N);
                float normalVar = saturate(dot(dndu, dndu) + dot(dndv, dndv));
                float metal = saturate(propsSample.b);
                float perceptualRough = clamp(propsSample.a, 0.28, 1.0);
                perceptualRough = saturate(sqrt(perceptualRough * perceptualRough + normalVar * 0.35));
                float alpha2 = max(perceptualRough * perceptualRough, 0.06);

                float3 sunLin = CK3ToLinear(_SunColor.rgb) * _SunIntensity;
                float3 diffAlbedo = albedoLin * (1.0 - metal * 0.85);
                float3 directDiff = (1.0 / UNITY_PI) * diffAlbedo * sunLin * nDotL;

                float dDen = (nDotH * alpha2 - nDotH) * nDotH + 1.0;
                float ggxD = alpha2 / max(UNITY_PI * dDen * dDen, 0.0002);
                float3 f0 = lerp(float3(0.04, 0.04, 0.04) * saturate(propsSample.g * 1.25 + 0.20), albedoLin, metal);
                float3 directSpec = min(ggxD * f0 * sunLin * nDotL * 0.40, 1.4);

                float upFactor = saturate(-N.z * 0.5 + 0.5);
                float3 hemiAmb = lerp(CK3ToLinear(_GroundAmbient.rgb), CK3ToLinear(_SkyAmbient.rgb), upFactor);
                float3 ck3N = float3(N.x, -N.z, N.y);
                float3 iblDiff = CK3ToLinear(texCUBElod(_CK3EnvMap, float4(ck3N, 6.5)).rgb) * _IblScale;

                float3 color = directDiff + (hemiAmb + iblDiff) * diffAlbedo + directSpec;

                // Plan A Era Atmosphere: drifting cloud shadows, age tint & moonlit night
                float2 cloudDrift = float2(-1.0, 0.4) * (_Time.y * 0.0065);
                float cl1 = tex2D(_CK3CloudShadowTex, i.posWS.xy * 0.0042 + cloudDrift).r;
                float cl2 = tex2D(_CK3CloudShadowTex, i.posWS.xy * 0.0095 + cloudDrift * 1.65 + float2(0.37, 0.61)).g;
                float cloudDensity = smoothstep(0.34, 0.80, (cl1 * 0.65 + cl2 * 0.35)) * step(0.005, cl1 + cl2);
                float cloudFactor = lerp(1.0, 1.0 - 0.24 * cloudDensity, saturate(_CK3CloudShadowStrength));

                float3 ageTintSrgb = dot(_CK3AgeTint.rgb, 1.0) > 0.01 ? _CK3AgeTint.rgb : float3(1.0, 1.0, 1.0);
                float night = saturate(_CK3NightAmount);
                float3 moonTint = lerp(float3(1.0, 1.0, 1.0), float3(0.48, 0.62, 0.94), night);
                color *= CK3ToLinear(ageTintSrgb) * moonTint * lerp(1.0, 0.44, night) * cloudFactor;

                // Plan A Warm Nighttime Stern/Cabin Navigation Lantern Glow (bow=+X, stern=-X, deck/cabin at localPos.z in [-0.24..-0.02])
                if (night > 0.10)
                {
                    float sternZone = smoothstep(0.05, -0.38, i.localPos.x);
                    float deckBand = smoothstep(0.02, -0.04, i.localPos.z) * (1.0 - smoothstep(-0.22, -0.34, i.localPos.z));
                    float bowLantern = smoothstep(0.30, 0.46, i.localPos.x) * smoothstep(0.02, -0.05, i.localPos.z) * (1.0 - smoothstep(-0.16, -0.26, i.localPos.z));
                    float shipSeed = frac(sin(dot(floor(i.posWS.xy * 0.25), float2(12.9898, 78.233))) * 43758.5453);
                    float flicker = 0.86 + 0.14 * sin(_Time.y * (4.2 + shipSeed * 2.5) + shipSeed * 17.0);
                    float nightLantern = smoothstep(0.10, 0.55, night);
                    float lanternMask = saturate(sternZone * deckBand * 0.85 + bowLantern * 0.55);
                    float3 lanternCol = float3(2.85, 1.48, 0.36);
                    color += lanternCol * lanternMask * nightLantern * flicker * (1.0 - _IsSailSubmesh * 0.65);
                }

                color = clamp(color * _Exposure * _Brightness, 0.0, 16.0);
                color = max(0.0, (color - 0.12) * _Contrast + 0.12);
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
