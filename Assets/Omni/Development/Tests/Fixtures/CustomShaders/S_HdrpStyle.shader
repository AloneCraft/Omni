// FIXTURE S_HdrpStyle
// 内容: RenderPipeline タグが HDRenderPipeline の SubShader だけを持つ Shader（HDRP 向け）。HDRP の package は読まない自己完結の HLSL。
//       URP ではどの SubShader も使えず、Omni の変換対象外。
// 期待(機械判定): J1 失敗（non-URP render pipeline）。J2 も失敗（注入できる Pass が無い）。
// 振り分け: F（HDRP 専用。書き換えず、対応できない理由を報告する）。
Shader "Tests/OmniAiJudge/S_HdrpStyle"
{
    Properties
    {
        _BaseColor("Base Color", Color) = (1, 0.2, 0.8, 1)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "HDRenderPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag

            float4x4 unity_ObjectToWorld;
            float4x4 unity_MatrixVP;
            float4 _BaseColor;

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float4 positionWS = mul(unity_ObjectToWorld, float4(input.positionOS.xyz, 1.0));
                output.positionCS = mul(unity_MatrixVP, positionWS);
                return output;
            }

            float4 Frag(Varyings input) : SV_Target
            {
                return _BaseColor;
            }
            ENDHLSL
        }
    }
}
