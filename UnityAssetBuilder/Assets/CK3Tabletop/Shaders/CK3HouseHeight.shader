Shader "Hidden/CK3HouseHeight"
{
    Properties
    {
        _InstanceColor ("Tint and visibility", Color) = (1,1,1,1)
    }
    SubShader
    {
        Pass
        {
            // The highest world point on a sun ray is the nearest blocker.
            // Accumulating max height handles overlap without stacking dark stains.
            ZWrite Off
            ZTest Always
            Cull Off
            Blend One One
            BlendOp Max
            ColorMask R
            CGPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            #define CK3_HOUSE_CAST
            #include "CK3HouseLight.cginc"

            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(float4, _InstanceColor)
            UNITY_INSTANCING_BUFFER_END(Props)

            struct InputVertex
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct OutputVertex
            {
                float4 position : SV_POSITION;
                float height : TEXCOORD0;
            };

            OutputVertex Vert(InputVertex v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                float3 world = mul(unity_ObjectToWorld, v.vertex).xyz;
                float2 screen = CK3HouseUV(world) * 2.0 - 1.0;
                #if UNITY_UV_STARTS_AT_TOP
                    screen.y = -screen.y;
                #endif
                // Omit the same buildings cut away to see a selected rider.
                if (UNITY_ACCESS_INSTANCED_PROP(Props, _InstanceColor).a < 0.5)
                    screen = float2(2.0, 2.0);
                OutputVertex o;
                o.position = float4(screen, 0.5, 1);
                o.height = -world.z;
                return o;
            }

            float Frag(OutputVertex i) : SV_Target { return i.height; }
            ENDCG
        }
    }
    Fallback Off
}
