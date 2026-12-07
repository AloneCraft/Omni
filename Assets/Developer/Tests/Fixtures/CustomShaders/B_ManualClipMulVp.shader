// FIXTURE B_ManualClipMulVp
// 内容: 頂点のクリップ座標を mul(UNITY_MATRIX_VP, ...) で自前に作る（乗っ取る先が無いので、黙って未ワープになる形）。
// 期待(機械判定): J1 合格 / J2 失敗（UnsupportedNoHookCallSite）/ J3 失敗（mul(UNITY_MATRIX_VP, の検出）。最初の失敗は J2。
// 振り分け: A（規則5: TransformObjectToHClip か GetVertexPositionInputs へ直す）。
Shader "Tests/OmniAiJudge/B_ManualClipMulVp"
{
    Properties
    {
        _BaseColor("Base Color", Color) = (0.2, 0.8, 0.4, 1)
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

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
            CBUFFER_END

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
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = mul(UNITY_MATRIX_VP, float4(positionWS, 1.0));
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
