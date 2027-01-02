Shader "Custom/CK3Tree3DBuiltin"
{
    Properties
    {
        _BaseMap ("Tree Diffuse (Alpha Cutout)", 2D) = "white" {}
        [NoScaleOffset] _NormalMap ("Tree Normal (B=Foliage Tint Mask)", 2D) = "bump" {}
        [NoScaleOffset] _PropertiesMap ("Tree Properties", 2D) = "white" {}

        _BaseColor ("Base Tint", Color) = (0.86, 0.90, 0.84, 1)
        _InstanceColor ("Per-Instance Foliage Color", Color) = (0.34, 0.58, 0.24, 1)
        _TintStrength ("Foliage Tint Strength", Range(0, 1)) = 0.90
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.40
        _FadeAlpha ("Paper Transition Bayer Fade (0..1)", Range(0, 1)) = 1.0

        _WindSpeed ("Wind Sway Speed", Float) = 1.65
        _WindStrength ("Wind Sway Amplitude", Float) = 0.045

        // WorldBox Space Lighting (-Z is UP towards camera)
        _SunDir ("Sun Direction (WorldBox Space, -Z is Up)", Vector) = (-2.8, 1.2, -2.6, 0)
        _SunColor ("Sun Color", Color) = (1.0, 0.94, 0.84, 1)
        _SunIntensity ("Sun Intensity", Float) = 2.35
        _SkyAmbient ("Sky Ambient Color", Color) = (0.44, 0.52, 0.48, 1)
        _GroundAmbient ("Ground Bounce Color", Color) = (0.22, 0.30, 0.18, 1)
        _SubsurfaceStrength ("Canopy Sunlight Translucency", Range(0, 1)) = 0.48
        _Exposure ("Exposure", Float) = 1.38
        _Warmth ("Warmth Shift", Range(-1, 1)) = 0.0
        _Brightness ("Brightness Multiplier", Float) = 1.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "TransparentCutout"
            "Queue" = "AlphaTest"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "CK3Tree3DForward"
            Tags { "LightMode" = "ForwardBase" }

            Cull Off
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
            // Plan A Era Atmosphere Globals (driven via Shader.SetGlobal*, NOT in Properties)
            sampler2D _CK3CloudShadowTex;
            float _CK3SnowAmount;
            float _CK3NightAmount;
            float4 _CK3AgeTint;
            float _CK3CloudShadowStrength;

            float4 _BaseColor;
            float _TintStrength;
            float _Cutoff;
            float _FadeAlpha;

            float _WindSpeed;
            float _WindStrength;

            float4 _SunDir;
            float4 _SunColor;
            float _SunIntensity;
            float4 _SkyAmbient;
            float4 _GroundAmbient;
            float _SubsurfaceStrength;
            float _Exposure;
            float _Warmth;
            float _Brightness;

            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(float4, _InstanceColor)
            UNITY_INSTANCING_BUFFER_END(Props)

            struct Attributes
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR; // color.a > 0.5 marks solid 3D fruit/berries using color.rgb directly
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 domeWS : TEXCOORD2;
                float3 posWS : TEXCOORD3;
                float height01 : TEXCOORD4;
                float seed : TEXCOORD5;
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

                float3 objOrigin = float3(unity_ObjectToWorld[0].w, unity_ObjectToWorld[1].w, unity_ObjectToWorld[2].w);
                float phase = dot(objOrigin.xy, float2(0.47, 0.73));
                float swayMask = saturate(v.vertex.y); // Base at localY=0 stays anchored solidly

                float4 localPos = v.vertex;
                float t = _Time.y * _WindSpeed + phase;
                localPos.x += sin(t) * _WindStrength * swayMask;
                localPos.z += cos(t * 0.83 + 1.3) * (_WindStrength * 0.7) * swayMask;

                o.pos = UnityObjectToClipPos(localPos);
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                o.normalWS = UnityObjectToWorldNormal(v.normal);
                // Parasol dome normal centered near base (0, 0.08, 0) with upward y>=0.32 clamp so low clusters/grass NEVER point downward into black!
                float3 domeRaw = v.vertex.xyz - float3(0.0, 0.08, 0.0);
                domeRaw.y = max(domeRaw.y, 0.32);
                float3 domeOS = SafeNormalize(domeRaw, float3(0.0, 1.0, 0.0));
                o.domeWS = UnityObjectToWorldNormal(domeOS);
                o.posWS = mul(unity_ObjectToWorld, localPos).xyz;
                o.height01 = swayMask;
                o.seed = frac(sin(dot(objOrigin.xy, float2(12.9898, 78.233))) * 43758.5453);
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

                bool isBerry = i.vcol.a > 0.5;
                float4 diff = tex2D(_BaseMap, i.uv);
                float4 normSample = tex2D(_NormalMap, i.uv);
                float4 props = tex2D(_PropertiesMap, i.uv);

                float3 tintedSrgb;
                float foliageMask;
                if (isBerry)
                {
                    // Solid sculpted 3D fruit/berries (skips alpha cutout, vibrant glossy berry albedo!)
                    tintedSrgb = i.vcol.rgb * lerp(0.92, 1.08, i.seed);
                    foliageMask = 0.0;
                }
                else
                {
                    clip(diff.a - _Cutoff);

                    // CK3 tree normal map: GA=RRxG leaf micro-normal, B=foliage tint mask (leaves=high, trunk=low)
                    float tintMask = normSample.b;
                    float canopyHeightMask = smoothstep(0.08, 0.32, i.height01);
                    foliageMask = saturate(max(tintMask, canopyHeightMask * 0.82));

                    // Subtle per-tree organic brightness/hue variation so dense forests look alive
                    float treeVar = lerp(0.84, 1.12, i.seed);
                    float diffLuma = dot(diff.rgb, float3(0.299, 0.587, 0.114));
                    float3 richBase = lerp(diff.rgb, diff.rgb * (0.62 + 0.55 * diffLuma), 0.35);
                    tintedSrgb = richBase * lerp(float3(1.0, 1.0, 1.0), instCol.rgb, foliageMask * _TintStrength);
                    tintedSrgb *= _BaseColor.rgb * treeVar;

                    // Boost foliage chroma slightly before linear/ACES so greens stay lush emerald instead of grey-beige
                    float tLuma = dot(tintedSrgb, float3(0.299, 0.587, 0.114));
                    tintedSrgb = saturate(lerp(tLuma.xxx, tintedSrgb, 1.24));
                }

                float3 albedoLin = CK3ToLinear(tintedSrgb);

                // Spherical canopy dome + mesh normal + RRxG leaf micro-relief for true 3D directional sunlight contrast
                float3 meshN = SafeNormalize(i.normalWS, float3(0.0, 0.0, -1.0));
                float3 domeN = SafeNormalize(i.domeWS, float3(0.0, 0.0, -1.0));
                float2 leafBump = isBerry ? float2(0.0, 0.0) : float2(normSample.g * 2.0 - 1.0, -(normSample.a * 2.0 - 1.0)) * 0.22;
                float3 N = isBerry
                    ? SafeNormalize(lerp(meshN, domeN, 0.25), meshN)
                    : SafeNormalize(lerp(meshN, domeN, 0.68) + float3(leafBump.x, leafBump.y, 0.0), domeN);

                // Plan A Canopy/Bush Winter Snow Frost on upper sunlit crowns (preserves bright parasol lighting & red winter berries!)
                float snowAmt = saturate(_CK3SnowAmount);
                if (snowAmt > 0.005)
                {
                    float skyUp = saturate(-N.z);
                    float crownSnow = smoothstep(0.28, 0.78, i.height01) * smoothstep(0.20, 0.68, skyUp);
                    float frostW = crownSnow * snowAmt * (isBerry ? 0.32 : 0.82);
                    albedoLin = lerp(albedoLin, CK3ToLinear(float3(0.950, 0.948, 0.960)), frostW);
                }

                float3 toLight = CK3SunDirection(_SunDir.xyz);
                float3 toCamera = SafeNormalize(_WorldSpaceCameraPos - i.posWS, float3(0.0, 0.0, -1.0));
                float3 halfDir = SafeNormalize(toCamera + toLight, N);

                // Soft lush directional wrap: bright sunlit NW crown vs rich forest-green SE shade (never #000000 black!)
                float nDotL = saturate((dot(N, toLight) + 0.38) / 1.38);
                float canopyAo = isBerry ? lerp(0.76, 1.14, saturate(i.height01)) : lerp(0.58, 1.14, pow(saturate(i.height01), 0.80));
                float3 crownTint = isBerry
                    ? float3(1.05, 1.00, 0.96)
                    : lerp(float3(0.76, 0.90, 0.86), float3(1.10, 1.04, 0.90), saturate(nDotL * 0.72 + i.height01 * 0.28));

                float3 sunLin = CK3ToLinear(_SunColor.rgb) * _SunIntensity;
                float3 directDiff = (1.0 / UNITY_PI) * albedoLin * sunLin * nDotL * crownTint;

                // Subtle waxy sunlit leaf sheen OR glossy specular pop on 3D crimson berries!
                float specPow = isBerry ? 28.0 : 14.0;
                float specAmt = isBerry ? 0.34 : (saturate(props.g) * 0.07 * foliageMask);
                float leafSheen = pow(saturate(dot(N, halfDir)), specPow) * specAmt * nDotL;
                float3 directSpec = sunLin * leafSheen;

                // Warm leaf translucency scatter fill + backlit glow so shaded canopy & grass stay lush green
                float backLight = pow(saturate(dot(-toLight, toCamera)), 2.5) * _SubsurfaceStrength * foliageMask;
                float3 sss = albedoLin * sunLin * (0.14 * foliageMask + backLight * 0.24);

                float upFactor = saturate(-N.z * 0.5 + 0.5);
                float3 hemiAmb = lerp(CK3ToLinear(_GroundAmbient.rgb), CK3ToLinear(_SkyAmbient.rgb), upFactor);

                float ridge = CK3RidgeShadow(i.posWS, float3(0,0,-1));
                float sun = 1.0 - ridge * lerp(0.80, 0.32, saturate(_CK3NightAmount));
                float3 color = ((directDiff + directSpec) * sun + hemiAmb * albedoLin + sss * lerp(0.45, 1.0, sun)) * canopyAo;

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

                color = clamp(color * _Exposure * _Brightness, 0.0, 16.0);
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
