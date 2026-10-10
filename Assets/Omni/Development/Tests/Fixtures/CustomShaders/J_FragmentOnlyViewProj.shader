// FIXTURE J_FragmentOnlyViewProj
// 内容: 頂点は TransformObjectToHClip（ワープされる）。フラグメントだけが mul(UNITY_MATRIX_VP, ...) で画面効果の UV を作る。
//       頂点のクリップ変換ではないので、J3 の検出は誤検出（false positive）。利用者が「この検出は誤り」と承認すれば合格にできる。
// 期待(機械判定): 承認なし = J1 合格 / J2 合格 / J3 失敗（mul(UNITY_MATRIX_VP,）。承認あり = J1〜J6 全て合格。
// 振り分け: A。承認の経路（OmniCustomShaderConversionConfirmations.ApproveSilentHit）の確認に使う。
Shader "Tests/OmniAiJudge/J_FragmentOnlyViewProj"
{
    Properties
    {
        _BaseColor("Base Color", Color) = (0.9, 0.5, 0.1, 1)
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
                float3 positionWS : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                // 画面効果: ワールド位置を画面の UV へ戻して縞を付ける（頂点のクリップ変換ではない）。
                float4 clip = mul(UNITY_MATRIX_VP, float4(input.positionWS, 1.0));
                float2 screenUV = clip.xy / clip.w * 0.5 + 0.5;
                float stripe = step(0.5, frac(screenUV.y * 20.0));
                return _BaseColor * lerp(0.8, 1.0, stripe);
            }
            ENDHLSL
        }
    }
}
