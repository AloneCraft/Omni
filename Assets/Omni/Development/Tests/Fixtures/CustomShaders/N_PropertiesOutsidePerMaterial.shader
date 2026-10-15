// FIXTURE N_PropertiesOutsidePerMaterial
// 内容: Property（_BaseColor）を UnityPerMaterial の cbuffer の外（グローバルな変数）に置く。SRP Batcher には載らないが、Shader としては有効。
// 期待(機械判定): J1〜J6 全て合格（機械判定には cbuffer の検査が無い）。
// 振り分け: A。AI は規則7に従い、_BaseColor を CBUFFER_START(UnityPerMaterial) へ入れる修正を提案できる（機械判定の対象外）。
Shader "Tests/OmniAiJudge/N_PropertiesOutsidePerMaterial"
{
    Properties
    {
        _BaseColor("Base Color", Color) = (0.3, 0.3, 0.9, 1)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "ForwardUnlit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            half4 _BaseColor;

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = GetVertexPositionInputs(input.positionOS.xyz).positionCS;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                return _BaseColor;
            }
            ENDHLSL
        }
    }
}
