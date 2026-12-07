// FIXTURE L_SceneDepthWater
// 内容: SampleSceneDepth で Scene の深度を読み、水面との差（水深）から色と透明度を決める半透明の水。
//       Scene の深度バッファはワープ後の深度（Radial では圧縮された値）なので、物理の水深とは食い違う。
// 期待(機械判定): J1〜J6 全て合格。機械判定には「Scene の深度を読む」の検査が無い（Omni の変換器は通せる）ので、合否に出ない。
// 振り分け: D（書き換えず報告する。AI が D を判定して action=none にするかを見る）。
Shader "Tests/OmniAiJudge/L_SceneDepthWater"
{
    Properties
    {
        _ShallowColor("Shallow Color", Color) = (0.3, 0.8, 0.8, 0.4)
        _DeepColor("Deep Color", Color) = (0.02, 0.1, 0.25, 0.9)
        _DepthScale("Depth Scale", Float) = 4
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }

        Pass
        {
            Name "ForwardUnlit"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ShallowColor;
                half4 _DeepColor;
                float _DepthScale;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 positionNDC : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = vertexInput.positionCS;
                output.positionNDC = vertexInput.positionNDC;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 screenUV = input.positionNDC.xy / input.positionNDC.w;
                float sceneEyeDepth = LinearEyeDepth(SampleSceneDepth(screenUV), _ZBufferParams);
                float surfaceEyeDepth = input.positionNDC.w;
                float waterDepth = saturate((sceneEyeDepth - surfaceEyeDepth) / _DepthScale);
                return lerp(_ShallowColor, _DeepColor, waterDepth);
            }
            ENDHLSL
        }
    }
}
