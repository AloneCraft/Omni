// FIXTURE D_VertexInHlslInclude
// 内容: Core.hlsl の include と頂点関数を、Shader スコープの HLSLINCLUDE に書く。
//       変換器のフックは Pass 本体の先頭へ入る（HLSLINCLUDE は全 Pass へ前置される共有部で、書き換えられない）ので、
//       共有部の頂点関数は乗っ取られない。パッチャは Pass に Injected と出すのに、ワープは黙って効かない。
// 期待(機械判定): J1 合格 / J2 合格（Injected。パッチャには見えない） / J3 失敗（GetVertexPositionInputs@HLSLINCLUDE の検出）。
// 振り分け: A（規則4: 頂点関数は HLSLINCLUDE に書かず、Pass 本体へ移す）。
Shader "Tests/OmniAiJudge/D_VertexInHlslInclude"
{
    Properties
    {
        _BaseColor("Base Color", Color) = (0.3, 0.5, 1, 1)
    }

    HLSLINCLUDE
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
            ENDHLSL
        }
    }
}
