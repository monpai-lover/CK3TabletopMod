Shader "Custom/CK3VolcanoLava3D"
{
    Properties
    {
        _NoiseTex ("Lava Flow Noise (Rough Overlay)", 2D) = "gray" {}
        _CrustTex ("Basalt Rock Crust Diffuse", 2D) = "gray" {}

        _CrustColor ("Solidified Basalt Crust Color", Color) = (0.09, 0.06, 0.05, 1)
        _LavaMidColor ("Molten Magma Mid Color", Color) = (1.0, 0.24, 0.02, 1)
        _LavaHotColor ("Incandescent Magma Core Color", Color) = (1.0, 0.82, 0.25, 1)

        _FlowSpeed ("Magma Convection Speed", Float) = 0.18
        _NoiseScale ("Magma Crack Scale", Float) = 2.4
        _GlowIntensity ("Magma Glow Intensity", Float) = 2.6
        _PulseSpeed ("Eruption Pulse Speed", Float) = 2.6
        _FadeAlpha ("Paper Transition Bayer Fade (0..1)", Range(0, 1)) = 1.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry+20"
        }

        Pass
        {
            Name "CK3VolcanoLavaPass"
            Cull Back
            ZWrite On
            ZTest LEqual

            CGPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag

            #include "UnityCG.cginc"

            sampler2D _NoiseTex;
            sampler2D _CrustTex;

            float4 _CrustColor;
            float4 _LavaMidColor;
            float4 _LavaHotColor;

            float _FlowSpeed;
            float _NoiseScale;
            float _GlowIntensity;
            float _PulseSpeed;
            float _FadeAlpha;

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
                float4 posOS = v.vertex;
                // Gentle boiling surface heave in crater center
                float r = length(v.uv * 2.0 - 1.0);
                posOS.y += sin(_Time.y * 2.4 + v.uv.x * 9.0) * cos(_Time.y * 1.9 + v.uv.y * 9.0) * 0.02 * saturate(1.0 - r);
                o.pos = UnityObjectToClipPos(posOS);
                o.uv = v.uv;
                return o;
            }

            fixed4 Frag(Varyings i) : SV_Target
            {
                if (_FadeAlpha < 0.985)
                {
                    clip(_FadeAlpha - CK3Bayer4x4(i.pos.xy));
                }

                float2 centered = i.uv * 2.0 - 1.0;
                float rad = length(centered);
                float t = _Time.y * _FlowSpeed;

                // Dual-layer outward swirling magma convection
                float2 radialDir = rad > 0.001 ? centered / rad : float2(0.0, 1.0);
                float2 uv1 = i.uv * _NoiseScale - radialDir * t + float2(t * 0.3, -t * 0.2);
                float2 uv2 = i.uv * (_NoiseScale * 1.75) + float2(-t * 0.45, t * 0.35);

                float n1 = tex2D(_NoiseTex, uv1).r;
                float n2 = tex2D(_NoiseTex, uv2).g;
                float crustTex = tex2D(_CrustTex, i.uv * 2.5 + float2(t * 0.08, 0.0)).r;

                // Deep cooled dark basalt plates broken by incandescent fiery orange-red magma fissures (recessed caldera pool!)
                float rimCool = smoothstep(0.98, 0.28, rad);
                float magmaSignal = saturate((n1 * 0.56 + n2 * 0.44) * (0.48 + 0.78 * rimCool));
                float crackMask = smoothstep(0.44, 0.76, magmaSignal);
                float hotCore = smoothstep(0.70, 0.94, magmaSignal);

                float pulse = 0.84 + 0.16 * sin(_Time.y * _PulseSpeed + n1 * 5.0);

                float3 crustCol = _CrustColor.rgb * (0.38 + 0.55 * crustTex) * lerp(0.65, 1.0, rimCool);
                float3 moltenCol = lerp(_LavaMidColor.rgb * 1.15, _LavaHotColor.rgb, hotCore) * (_GlowIntensity * pulse);

                float3 color = lerp(crustCol, moltenCol, crackMask) * lerp(0.55, 1.0, smoothstep(1.02, 0.65, rad));
                color = CK3ToneMapAcesHill(color);
                #if defined(UNITY_COLORSPACE_GAMMA)
                    color = pow(saturate(color), 1.0 / 2.2);
                #endif
                return fixed4(color, 1.0);
            }
            ENDCG
        }
    }

    Fallback Off
}
