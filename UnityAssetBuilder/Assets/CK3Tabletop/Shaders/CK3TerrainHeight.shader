Shader "Hidden/CK3TerrainHeight"
{
    SubShader
    {
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest Always
            Blend One One
            BlendOp Max
            ColorMask R

            CGPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"
            #define CK3_CAST_TERRAIN
            #include "CK3TerrainLight.cginc"
            #include "CK3TerrainSurface.cginc"

            sampler2D _TerrainDataTex;
            struct InputVertex { float2 uv : TEXCOORD0; };
            struct OutputVertex
            {
                float4 pos : SV_POSITION;
                float h : TEXCOORD0;
            };

            OutputVertex Vert(InputVertex v)
            {
                // The duplicate skirt ring shares the edge UVs and therefore
                // collapses to zero area. It cannot cast a wall around the map.
                float h = EvalTerrainHeightUnits(tex2Dlod(_TerrainDataTex, float4(v.uv, 0, 0)).r);
                float3 world = float3(v.uv * _CK3TerrainArea.xy, _CK3TerrainRay.z - h);
                float2 clipXY = CK3TerrainUV(world) * 2.0 - 1.0;
                #if UNITY_UV_STARTS_AT_TOP
                    clipXY.y = -clipXY.y;
                #endif
                OutputVertex o;
                o.pos = float4(clipXY, 0.5, 1.0);
                o.h = h;
                return o;
            }

            float Frag(OutputVertex i) : SV_Target { return i.h; }
            ENDCG
        }

        // Resolve visibility on the ground once per terrain revision. Filtering
        // in map space keeps the penumbra stable even at grazing light angles.
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest Always
            ColorMask R
            CGPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"
            #include "CK3TerrainLight.cginc"
            #include "CK3TerrainSurface.cginc"

            sampler2D _TerrainDataTex;
            struct InputVertex { float2 uv : TEXCOORD0; };
            struct OutputVertex
            {
                float4 pos : SV_POSITION;
                float3 world : TEXCOORD0;
            };
            OutputVertex Vert(InputVertex v)
            {
                float h = EvalTerrainHeightUnits(tex2Dlod(_TerrainDataTex, float4(v.uv, 0, 0)).r);
                float2 clipXY = v.uv * 2.0 - 1.0;
                #if UNITY_UV_STARTS_AT_TOP
                    clipXY.y = -clipXY.y;
                #endif
                OutputVertex o;
                o.pos = float4(clipXY, 0.5, 1.0);
                o.world = float3(v.uv * _CK3TerrainArea.xy, _CK3TerrainRay.z - h);
                return o;
            }

            float Frag(OutputVertex i) : SV_Target
            {
                float3 normal = normalize(cross(ddx(i.world), ddy(i.world)));
                return CK3RidgeShadow(i.world, normal);
            }
            ENDCG
        }
    }
    Fallback Off
}
