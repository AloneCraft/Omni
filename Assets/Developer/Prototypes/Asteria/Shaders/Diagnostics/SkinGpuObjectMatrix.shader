// Explicit D3D12 diagnostic only. Depth prepasses share the exact GS clip positions.
Shader "Hidden/Omni/Diagnostics/SkinGpuObjectMatrix"
{
    Properties { _ProbeTag ("Draw marker", Float) = 1 }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        HLSLINCLUDE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float _ProbeTag;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                nointerpolation float4 c0 : TEXCOORD0;
                nointerpolation float4 c1 : TEXCOORD1;
                nointerpolation float4 c2 : TEXCOORD2;
                nointerpolation float4 c3 : TEXCOORD3;
                nointerpolation float tag : TEXCOORD4;
            };
            Varyings Vert(Attributes input)
            {
                Varyings o;
                // POSITIONをnative頂点入口に残すが、行列採取のclip位置には使わない。
                o.positionCS = float4(input.positionOS.xyz, 1);
                o.c0 = float4(unity_ObjectToWorld[0][0], unity_ObjectToWorld[1][0], unity_ObjectToWorld[2][0], unity_ObjectToWorld[3][0]);
                o.c1 = float4(unity_ObjectToWorld[0][1], unity_ObjectToWorld[1][1], unity_ObjectToWorld[2][1], unity_ObjectToWorld[3][1]);
                o.c2 = float4(unity_ObjectToWorld[0][2], unity_ObjectToWorld[1][2], unity_ObjectToWorld[2][2], unity_ObjectToWorld[3][2]);
                o.c3 = float4(unity_ObjectToWorld[0][3], unity_ObjectToWorld[1][3], unity_ObjectToWorld[2][3], unity_ObjectToWorld[3][3]);
                o.tag = _ProbeTag;
                return o;
            }
            [maxvertexcount(3)]
            void Geom(triangle Varyings input[3], uint primitiveID : SV_PrimitiveID, inout TriangleStream<Varyings> stream)
            {
                // indexed skin meshのSV_VertexID%3で全画面triangleを保証することはできない。
                // 実際の最初のprimitiveだけを全画面triangleへ展開して、同じSMR drawの行列を採る。
                if (primitiveID != 0) return;
                Varyings o = input[0];
                o.positionCS = float4(-1, -1, .5, 1); stream.Append(o);
                o.positionCS = float4(-1,  3, .5, 1); stream.Append(o);
                o.positionCS = float4( 3, -1, .5, 1); stream.Append(o);
                stream.RestartStrip();
            }
            float4 Frag(Varyings input) : SV_Target
            {
                uint pixel = (uint)floor(input.positionCS.x);
                if (pixel == 0) return input.c0;
                if (pixel == 1) return input.c1;
                if (pixel == 2) return input.c2;
                if (pixel == 3) return input.c3;
                return float4(input.tag, 123.25, -17.5, 1);
            }
            float4 FragDepth(Varyings input) : SV_Target { return 0; }
        ENDHLSL
        Pass
        {
            Name "SkinGpuObjectMatrix"
            Tags { "LightMode"="UniversalForward" }
            Cull Off ZTest Always ZWrite Off Blend Off
            HLSLPROGRAM
            #pragma target 4.0
            #pragma require geometry
            #pragma vertex Vert
            #pragma geometry Geom
            #pragma fragment Frag
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            Cull Off ZTest LEqual ZWrite On ColorMask 0
            HLSLPROGRAM
            #pragma target 4.0
            #pragma require geometry
            #pragma vertex Vert
            #pragma geometry Geom
            #pragma fragment FragDepth
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormalsOnly"
            Tags { "LightMode"="DepthNormalsOnly" }
            Cull Off ZTest LEqual ZWrite On ColorMask 0
            HLSLPROGRAM
            #pragma target 4.0
            #pragma require geometry
            #pragma vertex Vert
            #pragma geometry Geom
            #pragma fragment FragDepth
            ENDHLSL
        }
    }
}
