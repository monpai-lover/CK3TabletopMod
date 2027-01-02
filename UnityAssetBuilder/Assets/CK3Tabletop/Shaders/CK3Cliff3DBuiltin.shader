Shader "Custom/CK3Cliff3DBuiltin"
{
    Properties
    {
        _BaseMap ("Cliff Rock Diffuse", 2D) = "gray" {}
        [NoScaleOffset] _NormalMap ("Cliff Rock RRxG Normal", 2D) = "bump" {}
        [NoScaleOffset] _PropertiesMap ("Cliff Properties (G=Spec B=Metal A=Rough)", 2D) = "white" {}
        _SnowMap ("Alpine Snow Cap Diffuse", 2D) = "white" {}
        [NoScaleOffset] _SnowNormal ("Alpine Snow RRxG Normal", 2D) = "bump" {}
        [NoScaleOffset] _CK3EnvMap ("CK3 Environment Cubemap", Cube) = "black" {}

        _BaseColor ("Base Rock Tint", Color) = (1, 1, 1, 1)
        // RGB = Per-instance rock color multiplier, A = Snow cap amount (0..1)
        _InstanceColor ("Instance Tint (RGB) & Snow Amount (A)", Color) = (1, 1, 1, 0)
        _SnowTile ("Snow World Tiling", Float) = 0.22
        _SnowThreshold ("Snow Slope Upward Threshold", Range(0.0, 0.95)) = 0.62
        _FadeAlpha ("Paper Transition Bayer Fade (0..1)", Range(0, 1)) = 1.0

        // Optional volcanic crater inner rim glow (0 on normal cliffs, >0 on volcano cone)
        _CraterGlowStrength ("Volcano Crater Inner Glow Strength", Range(0, 3)) = 0.0
        _CraterGlowColor ("Volcano Crater Glow Color", Color) = (1.0, 0.28, 0.04, 1)

        // WorldBox Space Lighting (-Z is UP)
        _SunDir ("Sun Direction (WorldBox Space, -Z is Up)", Vector) = (-2.8, 1.2, -2.6, 0)
        _SunColor ("Sun Color", Color) = (1.0, 0.94, 0.86, 1)
        _SunIntensity ("Sun Intensity", Float) = 3.1
        _SkyAmbient ("Sky Hemisphere Ambient", Color) = (0.44, 0.48, 0.54, 1)
        _GroundAmbient ("Valley Bounce Ambient", Color) = (0.24, 0.22, 0.20, 1)
        _IblScale ("Cubemap IBL Scale", Float) = 0.42
        _Exposure ("Exposure", Float) = 1.44
        _Contrast ("Contrast", Float) = 1.05
        _Warmth ("Warmth Shift", Range(-1, 1)) = 0.0
        _Brightness ("Brightness Multiplier", Float) = 1.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry+15"
        }

        Pass
        {
            Name "CK3Cliff3DForward"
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

            sampler2D _BaseMap;
            float4 _BaseMap_ST;
            sampler2D _NormalMap;
            sampler2D _PropertiesMap;
            sampler2D _SnowMap;
            sampler2D _SnowNormal;
            samplerCUBE _CK3EnvMap;
            // Plan A Era Atmosphere Globals (driven via Shader.SetGlobal*, NOT in Properties)
            sampler2D _CK3CloudShadowTex;
            float _CK3SnowAmount;
            float _CK3NightAmount;
            float4 _CK3AgeTint;
            float _CK3CloudShadowStrength;

            float4 _BaseColor;
            float _SnowTile;
            float _SnowThreshold;
            float _FadeAlpha;

            float _CraterGlowStrength;
            float4 _CraterGlowColor;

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
                fixed4 color : COLOR; // color.r carries optional volcano crater heat mask
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 posWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float4 tangentWS : TEXCOORD3;
                float craterHeat : TEXCOORD4;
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
                o.craterHeat = v.color.r;
                return o;
            }

            fixed4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);

                if (_FadeAlpha < 0.985)
                {
                    clip(_FadeAlpha - CK3Bayer4x4(i.pos.xy));
                }

                float4 instCol = UNITY_ACCESS_INSTANCED_PROP(Props, _InstanceColor);
                float snowAmount = saturate(max(instCol.a, saturate(_CK3SnowAmount) * 0.92 * (1.0 - saturate(_CraterGlowStrength))));

                float3 rockDiffRaw = tex2D(_BaseMap, i.uv).rgb;
                float rockLuma = dot(rockDiffRaw, float3(0.299, 0.587, 0.114));
                // Natural mid-grey granite with chiseled crevice definition (never coal-black when snowAmt=0!)
                float creviceContrast = lerp(0.76, 1.22, smoothstep(0.14, 0.72, rockLuma));
                float3 rockDiff = rockDiffRaw * creviceContrast * _BaseColor.rgb * instCol.rgb;

                float3 rockTS = UnpackCK3RRxGNormal(tex2D(_NormalMap, i.uv));
                rockTS.xy *= 1.65;
                rockTS = SafeNormalize(rockTS, float3(0.0, 0.0, 1.0));
                float4 rockProps = tex2D(_PropertiesMap, i.uv);

                // Safe world-space TBN
                float3 baseN = SafeNormalize(i.normalWS, float3(0.0, 0.0, -1.0));
                float3 orthoT = i.tangentWS.xyz - baseN * dot(baseN, i.tangentWS.xyz);
                float3 fallbackAxis = abs(baseN.z) < 0.99 ? float3(0.0, 0.0, -1.0) : float3(0.0, 1.0, 0.0);
                float3 fallbackT = SafeNormalize(cross(fallbackAxis, baseN), float3(1.0, 0.0, 0.0));
                float3 T = SafeNormalize(orthoT, fallbackT);
                float tSign = i.tangentWS.w < 0.0 ? -1.0 : 1.0;
                float3 B = SafeNormalize(cross(baseN, T) * tSign, cross(baseN, fallbackT));

                float3 rockN = SafeNormalize(rockTS.x * T + rockTS.y * B + rockTS.z * baseN, baseN);

                // Craggy alpine snow cap blending on steep upward shelves (broken up by rock noise so tops never look like smooth grey pancakes)
                float upAlignment = saturate(-rockN.z);
                float2 snowUV = i.posWS.xy * _SnowTile;
                float3 snowDiff = tex2D(_SnowMap, snowUV).rgb;
                float3 snowTS = UnpackCK3RRxGNormal(tex2D(_SnowNormal, snowUV));
                float3 snowN = SafeNormalize(snowTS.x * T + snowTS.y * B + snowTS.z * baseN, baseN);

                float rockNoise = sin(i.posWS.x * 0.85 + rockLuma * 4.0) * cos(i.posWS.y * 0.85 - rockLuma * 3.0) * 0.14
                                + (rockLuma - 0.45) * 0.30;
                float snowMask = smoothstep(_SnowThreshold, _SnowThreshold + 0.24, upAlignment + rockNoise + (snowAmount - 0.5) * 0.35) * snowAmount;
                // Luminous warm-white alpine snow (#F4F2EC) while preserving chiseled granite rock relief underneath
                float3 pureSnow = lerp(snowDiff, float3(0.957, 0.949, 0.925), 0.55);
                float3 albedoSrgb = lerp(rockDiff, pureSnow, snowMask);
                // Keep rock chiseled facets cutting clearly through snow crust (never smooth grey pancakes!)
                float3 N = SafeNormalize(lerp(rockN, snowN, snowMask * 0.45), rockN);

                float3 albedoLin = CK3ToLinear(albedoSrgb);

                // Specular AA + Lighting
                float3 toCamera = SafeNormalize(_WorldSpaceCameraPos - i.posWS, float3(0.0, 0.0, -1.0));
                float3 toLight = CK3SunDirection(_SunDir.xyz);
                float3 halfDir = SafeNormalize(toCamera + toLight, N);

                float nDotL = saturate(dot(N, toLight));
                float nDotH = saturate(dot(N, halfDir));

                float3 dndu = ddx(N);
                float3 dndv = ddy(N);
                float normalVar = saturate(dot(dndu, dndu) + dot(dndv, dndv));
                float perceptualRough = clamp(lerp(rockProps.a, 0.48, snowMask), 0.22, 1.0);
                perceptualRough = saturate(sqrt(perceptualRough * perceptualRough + normalVar * 0.35));
                float alpha2 = max(perceptualRough * perceptualRough, 0.04);

                float3 sunLin = CK3ToLinear(_SunColor.rgb) * _SunIntensity;
                float3 directDiff = (1.0 / UNITY_PI) * albedoLin * sunLin * nDotL;

                float dDen = (nDotH * alpha2 - nDotH) * nDotH + 1.0;
                float ggxD = alpha2 / max(UNITY_PI * dDen * dDen, 0.0002);
                float specScale = lerp(0.04 * saturate(rockProps.g + 0.25), 0.09, snowMask);
                float3 directSpec = min(ggxD * specScale * sunLin * nDotL * 0.45, 1.5);

                float upFactor = saturate(-N.z * 0.5 + 0.5);
                float3 hemiAmb = lerp(CK3ToLinear(_GroundAmbient.rgb), CK3ToLinear(_SkyAmbient.rgb), upFactor);
                // Crisp glacier-blue shadow fill (#6B86B0) on shaded alpine snow + warm bright sunlit snow lift
                float3 glacierShadow = CK3ToLinear(float3(0.420, 0.525, 0.690));
                hemiAmb = lerp(hemiAmb, lerp(glacierShadow * 0.65, float3(0.64, 0.68, 0.76), upFactor), snowMask * (1.0 - nDotL * 0.55));
                float snowSunBoost = lerp(1.0, 1.26, snowMask * nDotL);

                float3 ck3N = float3(N.x, -N.z, N.y);
                float3 iblDiff = CK3ToLinear(texCUBElod(_CK3EnvMap, float4(ck3N, 7.0)).rgb) * _IblScale;

                hemiAmb += float3(0.10, 0.13, 0.17) * (1.0 - nDotL) * (1.0 - snowMask);
                float sun = 1.0 - CK3RidgeShadow(i.posWS, float3(0,0,-1)) * lerp(0.84, 0.34, saturate(_CK3NightAmount));
                float3 color = (directDiff * snowSunBoost + directSpec) * sun + (hemiAmb + iblDiff) * albedoLin;

                // Plan A Era Atmosphere: drifting cloud shadows, age tint & moonlit night
                float2 cloudDrift = float2(-1.0, 0.4) * (_Time.y * 0.0065);
                float cl1 = tex2D(_CK3CloudShadowTex, i.posWS.xy * 0.0042 + cloudDrift).r;
                float cl2 = tex2D(_CK3CloudShadowTex, i.posWS.xy * 0.0095 + cloudDrift * 1.65 + float2(0.37, 0.61)).g;
                float cloudDensity = smoothstep(0.34, 0.80, (cl1 * 0.65 + cl2 * 0.35)) * step(0.005, cl1 + cl2);
                float cloudFactor = lerp(1.0, 1.0 - 0.24 * cloudDensity, saturate(_CK3CloudShadowStrength));

                float3 ageTintSrgb = dot(_CK3AgeTint.rgb, 1.0) > 0.01 ? _CK3AgeTint.rgb : float3(1.0, 1.0, 1.0);
                float night = saturate(_CK3NightAmount);
                float3 moonTint = lerp(float3(1.0, 1.0, 1.0), float3(0.48, 0.62, 0.94), night);
                color *= CK3ToLinear(ageTintSrgb) * moonTint * lerp(1.0, 0.42, night) * cloudFactor;

                // Optional fiery molten rim glow inside volcano crater (glows fiercely at night!)
                if (_CraterGlowStrength > 0.001)
                {
                    float pulse = 0.84 + 0.16 * sin(_Time.y * 2.8 + i.posWS.x * 0.3);
                    color += CK3ToLinear(_CraterGlowColor.rgb) * _CraterGlowStrength * i.craterHeat * pulse;
                }

                color = clamp(color * _Exposure * _Brightness, 0.0, 16.0);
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
