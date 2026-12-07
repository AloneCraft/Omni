// FIXTURE P_GeometryShader
// 内容: 頂点シェーダーで TransformObjectToHClip、geometry シェーダーで三角形をそのまま通す Pass。
// 期待(機械判定): J1 合格 / J2 失敗（Forward が UnsupportedInlineDepthUnverified。inline 深度の書き換えは #pragma geometry の Pass を扱わない）。
//   実測した結果を CustomShaderFixtureManifest の P_GeometryShader の行へ確定すること。
// 振り分け: A（未知の形）。
Shader "Tests/OmniAiJudge/P_GeometryShader"
{
    Properties
    {
        _BaseColor("Base Color", Color) = (0.9, 0.9, 0.3, 1)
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
            #pragma geometry Geom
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
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return output;
            }

            [maxvertexcount(3)]
            void Geom(triangle Varyings input[3], inout TriangleStream<Varyings> stream)
            {
                for (int i = 0; i < 3; i++)
                {
                    stream.Append(input[i]);
                }
                stream.RestartStrip();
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
