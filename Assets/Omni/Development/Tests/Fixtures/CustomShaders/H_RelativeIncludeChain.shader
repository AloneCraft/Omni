// FIXTURE H_RelativeIncludeChain
// 内容: Core.hlsl の後に、相対 include で自作 .hlsl を読み、その .hlsl がさらに相対 include を読む（Includes/ChainPass.hlsl → ChainHelpers.hlsl）。
//       変換器は .shader の相対 include を論理パスへ直す（生成物は別の場所へ置かれるため）。.hlsl の中の相対 include は、その .hlsl 自身の場所が基準。
// 期待(機械判定): J1〜J6 全て合格（J3 の走査は、届く自作 include の中も調べる）。
// 振り分け: A（規則9）。
Shader "Tests/OmniAiJudge/H_RelativeIncludeChain"
{
    Properties
    {
        _BaseColor("Base Color", Color) = (0.4, 0.9, 0.9, 1)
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
            #include "Includes/ChainPass.hlsl"
            ENDHLSL
        }
    }
}
