// FIXTURE F_CoreAndVertexInOneHlsl
// 内容: Core.hlsl の include と頂点関数を、1つの外部 .hlsl に閉じ込める。変換器のフックは「Core.hlsl の後、頂点関数の前」へ入れるが、
//       .shader からは1つの include にしか見えないので、挿入できる位置が無い。
// 期待(機械判定): J1 合格 / J2 失敗（UnsupportedNoHookCallSite）/ J3 合格。最初の失敗は J2。
// 振り分け: A（規則9: Core.hlsl を先に include し、その後に頂点関数を含むファイルを include する）。
Shader "Tests/OmniAiJudge/F_CoreAndVertexInOneHlsl"
{
    Properties
    {
        _BaseColor("Base Color", Color) = (0.8, 0.3, 0.9, 1)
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

            #include "Includes/CoreAndVertex.hlsl"
            ENDHLSL
        }
    }
}
