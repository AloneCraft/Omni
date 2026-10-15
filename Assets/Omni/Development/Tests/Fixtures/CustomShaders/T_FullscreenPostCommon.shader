// FIXTURE T_FullscreenPostCommon
// 内容: URP のポスト用ヘッダ（PostProcessing/Common.hlsl）を読む、手書きの全画面 Pass。頂点関数（Vert）と Attributes／Varyings は
//       そのヘッダが読む Blit.hlsl の定義を使い、画面全体を覆う三角形をクリップ空間へ直接置く。
//       全画面描画は「カメラからの距離」でワープする対象ではなく、変換器は Pass をスキップする。
// 期待(機械判定): J1 合格 / J2 失敗（SkippedFullscreenPass）/ J3 合格。最初の失敗は J2。
// 振り分け: G（書き換えず報告する。Shader Graph の Fullscreen へ移す選択肢を添える）。
Shader "Tests/OmniAiJudge/T_FullscreenPostCommon"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off
        ZTest Always
        Cull Off

        Pass
        {
            Name "FullscreenFixture"

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/PostProcessing/Common.hlsl"

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                return half4(input.texcoord, 0.0, 1.0);
            }
            ENDHLSL
        }
    }
}
