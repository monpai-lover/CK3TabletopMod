Shader "Custom/CK3CandleFlame"
{
    Properties
    {
        _CoreColor ("Flame Core Color", Color) = (1.0, 0.95, 0.74, 1)
        _OuterColor ("Flame Halo Color", Color) = (1.0, 0.40, 0.07, 1)
        _Intensity ("Glow Intensity", Float) = 1.85
        _FlickerSpeed ("Flicker Speed", Float) = 6.5
        _FlickerAmount ("Flicker Amount", Range(0, 0.5)) = 0.16
        _SwayAmount ("Flame Sway Amount", Range(0, 0.2)) = 0.055
        _PhaseOffset ("Phase Offset", Float) = 0.0
        _HaloSoftness ("Halo Falloff", Range(1, 8)) = 2.5
        _GlobalOpacity ("Global Opacity", Range(0, 1)) = 1.0
        _FadeAlpha ("Paper Transition Fade", Range(0, 1)) = 1.0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent+50"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
            "DisableBatching" = "True"
        }

        Pass
        {
            Name "CK3CandleFlameAdditive"
            Cull Off
            ZWrite Off
            ZTest LEqual
            Blend One One

            CGPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing

            #include "UnityCG.cginc"

            float4 _CoreColor;
            float4 _OuterColor;
            float _Intensity;
            float _FlickerSpeed;
            float _FlickerAmount;
            float _SwayAmount;
            float _PhaseOffset;
            float _HaloSoftness;
            float _GlobalOpacity;
            float _FadeAlpha;

            struct Attributes
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float phase : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;

                // Automatic per-instance phase from world origin so multiple candles/bonfires desync naturally
                float3 objOrigin = float3(unity_ObjectToWorld[0].w, unity_ObjectToWorld[1].w, unity_ObjectToWorld[2].w);
                o.phase = _PhaseOffset + dot(objOrigin, float3(1.73, 2.41, 3.19));
                return o;
            }

            fixed4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                float effOpacity = saturate(_GlobalOpacity * _FadeAlpha);
                if (effOpacity <= 0.002) discard;
                float t = _Time.y * _FlickerSpeed + i.phase;
                float flicker = 1.0
                    + sin(t) * (0.55 * _FlickerAmount)
                    + sin(t * 2.37 + 1.1) * (0.30 * _FlickerAmount)
                    + sin(t * 5.13 + 2.7) * (0.15 * _FlickerAmount);

                // Center coordinates in [-1, 1], with subtle horizontal sway near top of flame
                float2 p = i.uv * 2.0 - 1.0;
                float sway = sin(t * 0.85) * _SwayAmount * saturate(i.uv.y);
                p.x -= sway;

                // Soft warm radial halo
                float dist = length(p);
                float halo = pow(saturate(1.0 - dist), _HaloSoftness);

                // Teardrop inner flame shape
                float2 fp = p;
                fp.y -= 0.08;
                float pinch = lerp(1.35, 2.8, saturate(i.uv.y));
                float flameDist = length(float2(fp.x * pinch, fp.y * 1.25));
                float core = smoothstep(0.58, 0.04, flameDist);
                float hotCenter = smoothstep(0.32, 0.0, length(float2(fp.x * 2.2, (fp.y + 0.10) * 1.8)));

                float3 color = _OuterColor.rgb * (halo * 0.85 + core * 0.65)
                             + _CoreColor.rgb * (core * 0.85 + hotCenter * 1.1);
                color *= _Intensity * flicker * effOpacity;

                // Soft circular edge fade so quad corners are guaranteed invisible
                float edgeMask = smoothstep(1.0, 0.72, dist);
                color *= edgeMask;

                return fixed4(color, saturate(halo * effOpacity));
            }
            ENDCG
        }
    }

    Fallback Off
}
