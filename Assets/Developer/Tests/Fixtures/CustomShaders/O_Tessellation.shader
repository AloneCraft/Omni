// FIXTURE O_Tessellation
// 内容: hull／domain シェーダーを持つテッセレーションの Pass（Boat Attack の WaterTessellated と同型）。クリップ変換は domain で TransformObjectToHClip。
// 期待(機械判定): J1 合格 / J2 失敗（Forward が UnsupportedInlineDepthUnverified。inline 深度の書き換えは #pragma hull／domain の Pass を扱わない）。
//   実測した結果を CustomShaderFixtureManifest の O_Tessellation の行へ確定すること。
// 振り分け: A（未知の形。AI は規則に合わない箇所だけを直す）。
Shader "Tests/OmniAiJudge/O_Tessellation"
{
    Properties
    {
        _BaseColor("Base Color", Color) = (0.2, 0.6, 0.9, 1)
        _TessFactor("Tessellation Factor", Range(1, 16)) = 4
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "ForwardUnlit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 4.6
            #pragma vertex TessVert
            #pragma hull Hull
            #pragma domain Domain
            #pragma fragment Frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float _TessFactor;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct ControlPoint
            {
                float3 positionOS : INTERNALTESSPOS;
            };

            struct TessFactors
            {
                float edge[3] : SV_TessFactor;
                float inside : SV_InsideTessFactor;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            ControlPoint TessVert(Attributes input)
            {
                ControlPoint output;
                output.positionOS = input.positionOS.xyz;
                return output;
            }

            TessFactors PatchConstants(InputPatch<ControlPoint, 3> patch)
            {
                TessFactors factors;
                factors.edge[0] = _TessFactor;
                factors.edge[1] = _TessFactor;
                factors.edge[2] = _TessFactor;
                factors.inside = _TessFactor;
                return factors;
            }

            [domain("tri")]
            [outputcontrolpoints(3)]
            [outputtopology("triangle_cw")]
            [partitioning("integer")]
            [patchconstantfunc("PatchConstants")]
            ControlPoint Hull(InputPatch<ControlPoint, 3> patch, uint id : SV_OutputControlPointID)
            {
                return patch[id];
            }

            [domain("tri")]
            Varyings Domain(TessFactors factors, OutputPatch<ControlPoint, 3> patch, float3 barycentric : SV_DomainLocation)
            {
                Varyings output = (Varyings)0;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                float3 positionOS = patch[0].positionOS * barycentric.x +
                                    patch[1].positionOS * barycentric.y +
                                    patch[2].positionOS * barycentric.z;
                output.positionCS = TransformObjectToHClip(positionOS);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                return _BaseColor;
            }
            ENDHLSL
        }
    }
}
