Shader "Custom/CK3Building3DBuiltin"
{
    Properties
    {
        _BaseMap ("Building Diffuse (Atlas / Trim)", 2D) = "gray" {}
        [NoScaleOffset] _NormalMap ("Building RRxG Normal", 2D) = "bump" {}
        [NoScaleOffset] _PropertiesMap ("Building Properties (R=UserColor G=Spec B=Metal A=Rough)", 2D) = "white" {}
        [NoScaleOffset] _UniqueMap ("CK3 Unique Baked AO Map (B=AO on UV2)", 2D) = "white" {}
        [NoScaleOffset] _CK3EnvMap ("CK3 Environment Cubemap", Cube) = "black" {}

        _UseUniqueAO ("Use UniqueMap AO on UV2 (0/1)", Float) = 0.0
        _UniqueAoStrength ("Unique Baked AO Strength", Range(0, 1)) = 0.80
        _UseVertexColor ("Use Vertex Color RGB/A Roof Mask (0=CK3 Real, 1=Custom)", Float) = 0.0
        _HouseWindows ("Use authored house window panes", Float) = 0.0

        _BaseColor ("Base Material Tint", Color) = (1, 1, 1, 1)
        // RGB = Kingdom Banner/Roof Accent Tint, A = Per-Instance Fade Multiplier (default 1)
        _InstanceColor ("Instance Kingdom Tint (RGB) & Fade (A)", Color) = (1, 1, 1, 1)
        _UserTintStrength ("Roof/Banner Kingdom Color Strength", Range(0, 1)) = 0.52
        _BaseTintStrength ("Subtle Overall Kingdom Hue Echo", Range(0, 0.5)) = 0.14
        _Cutoff ("Alpha Cutoff (Optional)", Range(0, 1)) = 0.0
        _FadeAlpha ("Paper Transition Bayer Fade (0..1)", Range(0, 1)) = 1.0

        // WorldBox Space Lighting (-Z is UP towards camera)
        _SunDir ("Sun Direction (WorldBox Space, -Z is Up)", Vector) = (-2.8, 1.2, -2.6, 0)
        _SunColor ("Sun Color", Color) = (1.0, 0.94, 0.86, 1)
        _SunIntensity ("Sun Intensity", Float) = 3.15
        _SkyAmbient ("Sky Hemisphere Ambient", Color) = (0.48, 0.52, 0.56, 1)
        _GroundAmbient ("Ground Bounce Ambient", Color) = (0.28, 0.24, 0.19, 1)
        _IblScale ("Cubemap IBL Scale", Float) = 0.46
        _Exposure ("Exposure", Float) = 1.46
        _Contrast ("Contrast", Float) = 1.04
        _Warmth ("Warmth Shift", Range(-1, 1)) = 0.0
        _Brightness ("Brightness Multiplier", Float) = 1.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry+18"
        }

        Pass
        {
            Name "CK3Building3DForward"
            Tags { "LightMode" = "ForwardBase" }

            Cull Back
            ZWrite On
            ZTest LEqual

            CGPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing

            #include "UnityCG.cginc"
            #include "CK3TerrainLight.cginc"
            #include "CK3HouseLight.cginc"

            sampler2D _BaseMap;
            float4 _BaseMap_ST;
            sampler2D _NormalMap;
            sampler2D _PropertiesMap;
            sampler2D _UniqueMap;
            samplerCUBE _CK3EnvMap;
            // Plan A Era Atmosphere Globals (driven via Shader.SetGlobal*, NOT in Properties)
            sampler2D _CK3CloudShadowTex;
            sampler2D _CK3SnowMaskTex;
            float _CK3SnowAmount;
            float _CK3NightAmount;
            float4 _CK3AgeTint;
            float _CK3CloudShadowStrength;

            float _UseUniqueAO;
            float _UniqueAoStrength;
            float _UseVertexColor;
            float _HouseWindows;

            float4 _BaseColor;
            float _UserTintStrength;
            float _BaseTintStrength;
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
                UNITY_DEFINE_INSTANCED_PROP(float4, _InstanceColor)
            UNITY_INSTANCING_BUFFER_END(Props)

            struct Attributes
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 tangent : TANGENT;
                float2 uv : TEXCOORD0;
                float2 uv2 : TEXCOORD1;
                fixed4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 uv2 : TEXCOORD1;
                float3 posWS : TEXCOORD2;
                float3 normalWS : TEXCOORD3;
                float4 tangentWS : TEXCOORD4;
                float3 originWS : TEXCOORD5;
                fixed4 vcol : COLOR;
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
                o.uv2 = v.uv2;
                o.posWS = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.normalWS = UnityObjectToWorldNormal(v.normal);
                float3 tanWS = mul((float3x3)unity_ObjectToWorld, v.tangent.xyz);
                o.tangentWS = float4(SafeNormalize(tanWS, float3(1.0, 0.0, 0.0)), v.tangent.w);
                o.originWS = unity_ObjectToWorld._m03_m13_m23;
                o.vcol = v.color;
                return o;
            }

            fixed4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);

                float4 instCol = UNITY_ACCESS_INSTANCED_PROP(Props, _InstanceColor);
                float fade = saturate(_FadeAlpha * instCol.a);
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

                float3 albedoSrgb = diffSample.rgb * _BaseColor.rgb;
                if (_UseVertexColor > 0.5)
                {
                    albedoSrgb *= i.vcol.rgb;
                }

                // Authentic CK3 baked Ambient Occlusion from UniqueMap.b (on UV2) with safe luminance floor (>=0.58)
                if (_UseUniqueAO > 0.5)
                {
                    float uniqueAo = max(saturate(tex2D(_UniqueMap, i.uv2).b * 1.18), 0.58);
                    albedoSrgb *= lerp(1.0, uniqueAo, _UniqueAoStrength);
                }

                // Subtle Kingdom banner/roof tinting with luminance floor (>=0.58) so dark kingdoms keep bright crisp roofs!
                float accentMask = (_UseVertexColor > 0.5)
                    ? i.vcol.a
                    : saturate(max(propsSample.r, normSample.b * 0.45));
                float tintW = saturate(max(accentMask * _UserTintStrength, _BaseTintStrength));
                float3 safeKingRgb = max(instCol.rgb, float3(0.58, 0.58, 0.58));
                float3 kingCol = lerp(float3(1.0, 1.0, 1.0), safeKingRgb, tintW);
                albedoSrgb *= kingCol;

                float3 albedoLin = CK3ToLinear(albedoSrgb);

                // Safe world-space TBN
                float3 baseN = SafeNormalize(i.normalWS, float3(0.0, 0.0, -1.0));
                float3 orthoT = i.tangentWS.xyz - baseN * dot(baseN, i.tangentWS.xyz);
                float3 fallbackAxis = abs(baseN.z) < 0.99 ? float3(0.0, 0.0, -1.0) : float3(0.0, 1.0, 0.0);
                float3 fallbackT = SafeNormalize(cross(fallbackAxis, baseN), float3(1.0, 0.0, 0.0));
                float3 T = SafeNormalize(orthoT, fallbackT);
                float tSign = i.tangentWS.w < 0.0 ? -1.0 : 1.0;
                float3 B = SafeNormalize(cross(baseN, T) * tSign, cross(baseN, fallbackT));

                float3 tsN = UnpackCK3RRxGNormal(normSample);
                float3 N = SafeNormalize(tsN.x * T + tsN.y * B + tsN.z * baseN, baseN);

                // Plan A Roof Snow accumulation on upward-facing roofs (WorldBox -Z is UP!)
                float roofSnow = 0.0;
                float snowAmt = saturate(_CK3SnowAmount);
                float roofNoise = tex2D(_CK3SnowMaskTex, i.posWS.xy * 0.045).r;
                if (snowAmt > 0.005)
                {
                    float baseUp = saturate(-baseN.z);
                    // Snow bridges the gaps between tiles. Let the roof pitch
                    // drive coverage and subdue the normal map underneath.
                    float roofUp = lerp(saturate(-N.z), baseUp, 0.78);
                    float snowBreak = roofNoise > 0.005 ? lerp(0.80, 1.10, roofNoise) : 1.0;
                    roofSnow = smoothstep(0.28, 0.58, roofUp * snowBreak) * smoothstep(0.22, 0.50, baseUp) * snowAmt;
                    albedoLin = lerp(albedoLin, CK3ToLinear(float3(0.955, 0.948, 0.925)), roofSnow * 0.88);
                    N = SafeNormalize(lerp(N, baseN, roofSnow * 0.74), baseN);
                }

                // Self-contained CK3 PBR lighting in WorldBox space (-Z is UP)
                float3 toCamera = SafeNormalize(_WorldSpaceCameraPos - i.posWS, float3(0.0, 0.0, -1.0));
                float3 toLight = CK3SunDirection(_SunDir.xyz);
                float3 halfDir = SafeNormalize(toCamera + toLight, N);

                // Gentle wrapped diffuse keeps shaded timbered walls, conical huts & Gothic spires warm and legible from all angles
                float nDotL = saturate((dot(N, toLight) + 0.28) / 1.28);
                float nDotH = saturate(dot(N, halfDir));

                // Specular AA prevents distant roof tile shimmer
                float3 dndu = ddx(N);
                float3 dndv = ddy(N);
                float normalVar = saturate(dot(dndu, dndu) + dot(dndv, dndv));
                float metal = saturate(propsSample.b);
                float perceptualRough = clamp(propsSample.a, 0.24, 1.0);
                perceptualRough = saturate(sqrt(perceptualRough * perceptualRough + normalVar * 0.35));
                float alpha2 = max(perceptualRough * perceptualRough, 0.05);

                float3 sunLin = CK3ToLinear(_SunColor.rgb) * _SunIntensity;
                float3 diffAlbedo = albedoLin * (1.0 - metal * 0.85);
                float3 directDiff = (1.0 / UNITY_PI) * diffAlbedo * sunLin * nDotL;

                float dDen = (nDotH * alpha2 - nDotH) * nDotH + 1.0;
                float ggxD = alpha2 / max(UNITY_PI * dDen * dDen, 0.0002);
                float3 f0 = lerp(float3(0.04, 0.04, 0.04) * saturate(propsSample.g * 1.3 + 0.2), albedoLin, metal);
                float3 directSpec = min(ggxD * f0 * sunLin * nDotL * 0.45, 1.6);

                // Hemisphere sky/ground ambient + CK3 cubemap IBL
                float upFactor = saturate(-N.z * 0.5 + 0.5);
                float3 hemiAmb = lerp(CK3ToLinear(_GroundAmbient.rgb), CK3ToLinear(_SkyAmbient.rgb), upFactor);
                float3 ck3N = float3(N.x, -N.z, N.y);
                float3 iblDiff = CK3ToLinear(texCUBElod(_CK3EnvMap, float4(ck3N, 6.5)).rgb) * _IblScale;

                // The sky and ground still illuminate the shadow side. Limit
                // specular highlights to the bright side of the geometric face.
                float night = saturate(_CK3NightAmount);
                float shade = CK3HouseShadow(i.posWS, baseN);
                float ridge = CK3RidgeShadow(i.posWS, float3(0,0,-1));
                float sun = 1.0 - max(shade * lerp(0.79, 0.40, night), ridge * lerp(0.84, 0.34, night));
                float facing = smoothstep(-0.06, 0.20, dot(baseN, toLight));
                float wall = 1.0 - smoothstep(0.22, 0.54, abs(baseN.z));
                float aboveGround = i.originWS.z - i.posWS.z;
                float footing = 1.0 - 0.28 * wall * (1.0 - smoothstep(0.0, 0.38, aboveGround));
                float3 bounce = (hemiAmb + iblDiff) * (1.0 + wall * 0.38) * diffAlbedo;
                bounce += float3(0.15, 0.19, 0.25) * roofSnow * (1.0 - nDotL);
                float3 color = (directDiff + directSpec * facing) * sun + bounce * footing;

                // Plan A Era Atmosphere: cloud shadow, age tint & cool moonlight
                float2 cloudDrift = float2(-1.0, 0.4) * (_Time.y * 0.0065);
                float cl1 = tex2D(_CK3CloudShadowTex, i.posWS.xy * 0.0042 + cloudDrift).r;
                float cl2 = tex2D(_CK3CloudShadowTex, i.posWS.xy * 0.0095 + cloudDrift * 1.65 + float2(0.37, 0.61)).g;
                float cloudDensity = smoothstep(0.34, 0.80, (cl1 * 0.65 + cl2 * 0.35)) * step(0.005, cl1 + cl2);
                float cloudFactor = lerp(1.0, 1.0 - 0.24 * cloudDensity, saturate(_CK3CloudShadowStrength));

                float3 ageTintSrgb = dot(_CK3AgeTint.rgb, 1.0) > 0.01 ? _CK3AgeTint.rgb : float3(1.0, 1.0, 1.0);
                float3 moonTint = lerp(float3(1.0, 1.0, 1.0), float3(0.48, 0.62, 0.94), night);
                color *= CK3ToLinear(ageTintSrgb) * moonTint * lerp(1.0, 0.42, night) * cloudFactor;

                // CK3BuildingsBuilder puts two glazed panes in the plaster
                // quadrant. Use their UVs and roughness, leaving frames, roofs,
                // scaffolding and stonework unlit, even as the camera rotates.
                if (night > 0.10 && _HouseWindows > 0.5)
                {
                    float2 plaster = i.uv * 2.0 - float2(1, 0);
                    float2 d = abs(plaster - float2(0.5, 0.695));
                    d.x = abs(d.x - 0.21);
                    float pane = (1.0 - smoothstep(0.086, 0.1, d.x)) *
                                 (1.0 - smoothstep(0.100, 0.115, d.y));
                    float glass = pane * wall * (1.0 - smoothstep(0.39, 0.75, propsSample.a));
                    float phase = dot(i.originWS.xy, float2(2.11, 4.37));
                    float flame = 0.96 + 0.04 * sin(_Time.y * 3.4 + phase);
                    color += float3(2.05, 0.91, 0.22) * (glass * smoothstep(0.10, 0.58, night) * flame);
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
