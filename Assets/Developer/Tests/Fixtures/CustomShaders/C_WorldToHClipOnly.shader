// FIXTURE C_WorldToHClipOnly
// 内容: 頂点のクリップ座標を TransformWorldToHClip(TransformObjectToWorld(...)) だけで作る。
//       TransformWorldToHClip はパッチャの乗っ取り対象の一覧に入るので、J2 は「注入できた」と読むが、
//       手書きの Pass では TransformWorldToHClip は実際には乗っ取られず、黙って未ワープになる。
// 期待(機械判定): J1 合格 / J2 失敗（Forward が UnsupportedInlineDepthUnverified。clip をワールド位置から作るので inline 深度の書き換えの対象外）/ J3 失敗（TransformWorldToHClip）。最初の失敗は J2。
// 振り分け: A（規則5: TransformObjectToHClip へ直す）。
Shader "Tests/OmniAiJudge/C_WorldToHClipOnly"
{
    Properties
    {
        _BaseColor("Base Color", Color) = (0.9, 0.2, 0.2, 1)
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
                output.positionCS = TransformWorldToHClip(TransformObjectToWorld(input.positionOS.xyz));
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
