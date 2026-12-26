Shader "Custom/CK3MapNameInk"
{
    Properties
    {
        _MainTex ("Dynamic Font Atlas (Alpha = Glyph)", 2D) = "white" {}
        _RoughTex ("CK3 Paper Roughness Overlay", 2D) = "gray" {}

        _InkColor ("Ink Color", Color) = (0.11, 0.095, 0.085, 1)
        _OutlineColor ("Paper Halo Outline Color", Color) = (0.91, 0.86, 0.75, 0.85)
        _OutlineWidth ("Outline Radius (Texels)", Range(0, 4)) = 1.35
        _OutlineSoftness ("Outline Falloff", Range(0.2, 3)) = 1.15
        _TexelSize ("Atlas Texel Override (0=auto)", Vector) = (0, 0, 0, 0)

        _RoughStrength ("Paper Ink Grain & Dry-Brush Strength", Range(0, 1)) = 0.42
        _RoughTile ("Rough Texture World Scale", Float) = 0.06
        _VertexColorTint ("Vertex RGB Influence on Ink", Range(0, 1)) = 0.25
        _PaperMapLerp ("0=3D Terrain High-Contrast Ivory, 1=Paper Map Ink", Range(0, 1)) = 1.0
        _GlobalAlpha ("Global Alpha", Range(0, 1)) = 1.0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent+80"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "CK3MapNameInkPass"
            Cull Off
            ZWrite Off
            ZTest Always
            Blend SrcAlpha OneMinusSrcAlpha

            CGPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag

            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            sampler2D _RoughTex;

            float4 _InkColor;
            float4 _OutlineColor;
            float _OutlineWidth;
            float _OutlineSoftness;
            float4 _TexelSize;

            float _RoughStrength;
            float _RoughTile;
            float _VertexColorTint;
            float _PaperMapLerp;
            float _GlobalAlpha;

            struct Attributes
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
            };

            struct Varyings
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 worldXY : TEXCOORD1;
                fixed4 color : COLOR;
            };

            float OverlayChan(float a, float b)
            {
                return a < 0.5 ? (2.0 * a * b) : (1.0 - 2.0 * (1.0 - a) * (1.0 - b));
            }

            float3 OverlayCol(float3 a, float3 b)
            {
                return float3(OverlayChan(a.r, b.r), OverlayChan(a.g, b.g), OverlayChan(a.b, b.b));
            }

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.worldXY = mul(unity_ObjectToWorld, v.vertex).xy;
                o.color = v.color;
                return o;
            }

            fixed4 Frag(Varyings i) : SV_Target
            {
                float2 texel = (_TexelSize.x > 0.000001 && _TexelSize.y > 0.000001)
                    ? _TexelSize.xy
                    : _MainTex_TexelSize.xy;

                float paperT = saturate(_PaperMapLerp);
                float effOutlineWidth = lerp(2.3, _OutlineWidth, paperT);

                // Unity Dynamic Font Atlas stores glyph coverage in Alpha (.a)
                float centerA = tex2D(_MainTex, i.uv).a;

                // 8-direction outline (bold crisp ink border on 3D terrain -> soft paper halo on paper map)
                float outlineA = 0.0;
                if (effOutlineWidth > 0.001)
                {
                    float2 o = texel * effOutlineWidth;
                    float2 od = o * 0.70710678;

                    float s0 = tex2D(_MainTex, i.uv + float2( o.x,  0.0)).a;
                    float s1 = tex2D(_MainTex, i.uv + float2(-o.x,  0.0)).a;
                    float s2 = tex2D(_MainTex, i.uv + float2( 0.0,  o.y)).a;
                    float s3 = tex2D(_MainTex, i.uv + float2( 0.0, -o.y)).a;
                    float s4 = tex2D(_MainTex, i.uv + float2( od.x,  od.y)).a;
                    float s5 = tex2D(_MainTex, i.uv + float2(-od.x,  od.y)).a;
                    float s6 = tex2D(_MainTex, i.uv + float2( od.x, -od.y)).a;
                    float s7 = tex2D(_MainTex, i.uv + float2(-od.x, -od.y)).a;

                    float maxN = max(max(max(s0, s1), max(s2, s3)), max(max(s4, s5), max(s6, s7)));
                    float avgN = (s0 + s1 + s2 + s3 + s4 + s5 + s6 + s7) * 0.125;
                    float paperHalo = pow(saturate(lerp(maxN, avgN, 0.35)), _OutlineSoftness);
                    float terrainStroke = saturate(pow(saturate(lerp(maxN, avgN, 0.12)), 0.65) * 1.18);
                    outlineA = lerp(terrainStroke, paperHalo, paperT);
                }

                // World-space paper grain & subtle dry-brush ink absorption (reduced on 3D terrain so ivory text stays razor-sharp)
                float4 roughSample = tex2D(_RoughTex, i.worldXY * _RoughTile);
                float effRough = _RoughStrength * lerp(0.16, 1.0, paperT);
                float dryBrush = lerp(1.0, lerp(0.84, 1.06, roughSample.a), effRough);

                float inkFill = saturate(centerA * dryBrush);
                float effOutlineAlpha = lerp(0.95, _OutlineColor.a, paperT);
                float haloMask = saturate(outlineA * (1.0 - inkFill * lerp(0.75, 0.85, paperT))) * effOutlineAlpha;

                // Paper mode: deep burnt ink + warm parchment halo | 3D terrain mode: warm ivory-gold (#F6EED6) + solid deep ink (#14100C)
                float3 paperInkRgb = lerp(_InkColor.rgb, _InkColor.rgb * 0.5 + i.color.rgb * 0.5, _VertexColorTint);
                paperInkRgb = lerp(paperInkRgb, OverlayCol(paperInkRgb, roughSample.rgb), effRough * 0.45);
                float3 paperHaloRgb = lerp(_OutlineColor.rgb, OverlayCol(_OutlineColor.rgb, roughSample.rgb), effRough * 0.25);

                float3 terrainIvoryRgb = float3(0.965, 0.933, 0.839); // #F6EED6
                float3 terrainOutlineRgb = float3(0.078, 0.063, 0.047); // #14100C

                float3 inkRgb = lerp(terrainIvoryRgb, paperInkRgb, paperT);
                float3 haloRgb = lerp(terrainOutlineRgb, paperHaloRgb, paperT);

                float combinedAlpha = saturate(max(inkFill, haloMask));
                float inkWeight = saturate(inkFill / max(combinedAlpha, 0.0001));
                float3 finalRgb = lerp(haloRgb, inkRgb, inkWeight);

                float outAlpha = combinedAlpha * i.color.a * lerp(1.0, _InkColor.a, paperT) * _GlobalAlpha;
                if (outAlpha <= 0.003)
                {
                    discard;
                }

                return fixed4(saturate(finalRgb), saturate(outAlpha));
            }
            ENDCG
        }
    }

    Fallback Off
}
