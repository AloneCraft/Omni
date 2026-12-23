// SolarSystem の小天体の軌道線（全部の天体に薄く、2026-10-07 のユーザー判断）。1 天体 = 1 インスタンスの線分の列（MeshTopology.Lines）。
// 楕円は離心近点角 E を等分してたどります（近点の近くが細かくなる）。色と濃さは種類ごと（_SolarMinorKindColor の a）。加算で重ね、深度は書きません。
Shader "Hidden/Omni/SolarSystem/SolarOrbitLines"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent+5" }
        Pass
        {
            Name "SolarOrbitLines"
            Tags { "LightMode" = "UniversalForwardOnly" }
            Cull Off
            ZWrite Off
            ZTest LEqual
            Blend One One

            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #pragma target 4.5
            #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/SolarMinorBodies.hlsl"

            // x = 1 本の線分の数、y = 全体の濃さ、z = 最初のインスタンスの行（衛星・準惑星と、それ以外で分けて描く）
            float4 _SolarOrbitLines;

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 color : TEXCOORD0;
                float2 depthPair : TEXCOORD1;
            };

            Varyings Vertex(uint vertexID : SV_VertexID, uint instanceID : SV_InstanceID)
            {
                Varyings output;
                uint index = instanceID + (uint)_SolarOrbitLines.z;
                SolarMinorBodyGpu body = _SolarMinorBodies[index];
                uint segment = vertexID / 2u + (vertexID & 1u);
                float anomaly = 6.28318530718f * segment / _SolarOrbitLines.x;
                float3 world = SolarMinorWorldAt(body, anomaly);
                float distanceMeters;
                float3 cameraRelative = SolarMinorCameraRelative(world, distanceMeters, output.depthPair);
                output.positionCS = body.look.w > 0.5f ? float4(0, 0, -1, 1) : SolarMinorClip(cameraRelative);
                float4 kindColor = _SolarMinorKindColor[(uint)body.look.x];
                output.color = kindColor.rgb * kindColor.a * _SolarOrbitLines.y;
                return output;
            }

            half4 Fragment(Varyings input, out float depth : SV_Depth) : SV_Target
            {
                depth = SolarMinorAttachmentDepth(input.depthPair, input.positionCS.z);
                return half4(input.color, 0);
            }
            ENDHLSL
        }
    }
}
