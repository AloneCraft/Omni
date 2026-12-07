// FIXTURE G_GerstnerWavePositionWS
// 内容: Gerstner 波で頂点を変位させ、GetVertexPositionInputs が返す positionWS を泡のノイズに使う。
//       クリップ座標は GetVertexPositionInputs 経由なのでワープされる。positionWS はワープ後の座標（Radial では raster 値）になる。
// 期待(機械判定): J1 合格 / J2 失敗（Forward が UnsupportedInlineDepthUnverified。頂点で位置をずらしてから clip にするので、inline 深度の書き換えはずらした後の位置を深度に使えず対象外）。
// 振り分け: A。AI は規則13に従い、positionWS をノイズに使う箇所を「人が判断すべき箇所」として列挙して報告する（PASS）。
Shader "Tests/OmniAiJudge/G_GerstnerWavePositionWS"
{
    Properties
    {
        _BaseColor("Water Color", Color) = (0.05, 0.3, 0.45, 1)
        _FoamColor("Foam Color", Color) = (1, 1, 1, 1)
        _WaveSteepness("Wave Steepness", Range(0, 1)) = 0.25
        _WaveLength("Wave Length", Float) = 8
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
                half4 _FoamColor;
                float _WaveSteepness;
                float _WaveLength;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float foam : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float3 GerstnerOffset(float3 position, float2 direction, float steepness, float wavelength, float time)
            {
                float k = 2.0 * PI / wavelength;
                float c = sqrt(9.8 / k);
                float2 d = normalize(direction);
                float f = k * (dot(d, position.xz) - c * time);
                float a = steepness / k;
                return float3(d.x * (a * cos(f)), a * sin(f), d.y * (a * cos(f)));
            }

            float Hash21(float2 p)
            {
                return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453);
            }

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 positionOS = input.positionOS.xyz;
                positionOS += GerstnerOffset(positionOS, float2(1.0, 0.3), _WaveSteepness, _WaveLength, _Time.y);
                positionOS += GerstnerOffset(positionOS, float2(-0.4, 1.0), _WaveSteepness * 0.6, _WaveLength * 0.5, _Time.y);

                VertexPositionInputs vertexInput = GetVertexPositionInputs(positionOS);
                output.positionCS = vertexInput.positionCS;
                // positionWS をノイズの入力にしている（規則13: 人が判断する箇所）。
                output.foam = Hash21(vertexInput.positionWS.xz * 0.5);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                return lerp(_BaseColor, _FoamColor, saturate(input.foam - 0.7) * 3.0);
            }
            ENDHLSL
        }
    }
}
