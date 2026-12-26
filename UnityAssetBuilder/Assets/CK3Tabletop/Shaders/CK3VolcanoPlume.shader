Shader "Custom/CK3VolcanoPlume"
{
    Properties
    {
        _NoiseTex ("Smoke Plume Noise (Rough Overlay)", 2D) = "gray" {}
        _SmokeColor ("Volcanic Ash Smoke Color", Color) = (0.16, 0.14, 0.13, 0.72)
        _UnderGlowColor ("Crater Fire Under-Glow Color", Color) = (1.0, 0.40, 0.06, 1)
        _RiseSpeed ("Plume Rise Speed", Float) = 0.42
        _GlowIntensity ("Under-Glow Intensity", Float) = 1.65
        _FadeAlpha ("Global / Paper Fade Alpha", Range(0, 1)) = 1.0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent-5"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "CK3VolcanoPlumePass"
            Cull Off
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha

            CGPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag

            #include "UnityCG.cginc"

            sampler2D _NoiseTex;
            float4 _SmokeColor;
            float4 _UnderGlowColor;
            float _RiseSpeed;
            float _GlowIntensity;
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
                float phase : TEXCOORD1;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                float3 objOrigin = float3(unity_ObjectToWorld[0].w, unity_ObjectToWorld[1].w, unity_ObjectToWorld[2].w);
                o.phase = dot(objOrigin.xy, float2(0.73, 1.19));

                // Gentle billowing sway as plume rises
                float4 p = v.vertex;
                p.x += sin(_Time.y * 1.1 + o.phase + v.uv.y * 2.5) * 0.08 * v.uv.y;
                o.pos = UnityObjectToClipPos(p);
                o.uv = v.uv;
                return o;
            }

            fixed4 Frag(Varyings i) : SV_Target
            {
                if (_FadeAlpha <= 0.002) discard;

                float2 uv = i.uv;
                float t = _Time.y * _RiseSpeed + i.phase;

                // Taper wider as smoke rises from crater mouth (y=0) to billowing top (y=1)
                float halfWidth = lerp(0.32, 0.92, pow(saturate(uv.y), 0.65));
                float horizDist = abs(uv.x - 0.5) * 2.0 / max(halfWidth, 0.05);
                float horizMask = smoothstep(1.0, 0.15, horizDist);

                float vertMask = smoothstep(0.0, 0.16, uv.y) * smoothstep(1.0, 0.25, uv.y);

                // Swirling upward ash noise
                float n1 = tex2D(_NoiseTex, float2(uv.x * 1.4, uv.y * 1.2 - t)).r;
                float n2 = tex2D(_NoiseTex, float2(uv.x * 2.3 + 0.37, uv.y * 2.1 - t * 1.45)).g;
                float billow = smoothstep(0.18, 0.78, n1 * 0.62 + n2 * 0.38);

                float smokeAlpha = horizMask * vertMask * billow * _SmokeColor.a * _FadeAlpha;

                // Fiery orange crater light illuminating the underside of the rising ash plume
                float fireGlow = smoothstep(0.58, 0.0, uv.y) * smoothstep(0.95, 0.1, horizDist);
                float pulse = 0.85 + 0.15 * sin(_Time.y * 3.5 + i.phase);
                float3 col = lerp(_SmokeColor.rgb, _UnderGlowColor.rgb * (_GlowIntensity * pulse), fireGlow * (0.45 + 0.55 * n2));

                return fixed4(saturate(col), saturate(smokeAlpha));
            }
            ENDCG
        }
    }

    Fallback Off
}
