// CosmicScale のスカイボックス（手続き生成の星空、画像なし）。Radial の写像の外（無限遠の方向だけ）なので Radial 契約は持ちません。
// 色は Common/CosmicSkyFunctions.hlsl（ブラックホールの重力レンズの背景と同じ関数）。keyword は使いません。
Shader "Omni/CosmicScale/CosmicSky"
{
    Properties
    {
        _Exposure("Exposure", Float) = 1
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" }
        Cull Off
        ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex SkyVertex
            #pragma fragment SkyFragment
            #pragma target 4.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            // スカイボックスは材質ごとの定数だけを持ちます（天体の UnityPerMaterial とは別のシェーダー）。
            CBUFFER_START(UnityPerMaterial)
                float _Exposure;
            CBUFFER_END
            // 空の切り替え（CosmicScaleDirector が書く global）。
            float4 _CosmicSky;
            #include "Assets/Omni/Demos/CosmicScale/Shaders/Common/CosmicNoise.hlsl"
            #include "Assets/Omni/Demos/CosmicScale/Shaders/Common/CosmicSkyFunctions.hlsl"

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 direction : TEXCOORD0; };

            Varyings SkyVertex(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.direction = input.positionOS.xyz;
                return output;
            }

            half4 SkyFragment(Varyings input) : SV_Target
            {
                float3 d = normalize(input.direction);
                float3 dx = ddx(d), dy = ddy(d);
                float pixelAngle = max(sqrt(max(dot(dx, dx), dot(dy, dy))), 1e-6);
                return half4(CosmicSkyColor(d, pixelAngle) * _Exposure, 1);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
