// CosmicHierarchy のスカイボックス: 天の川の分解できない淡い光だけを描きます（星は描かない。星はすべて点群 = カタログと推定の点）。
// 架空の星の空（CosmicSky）をやめ、空をデータと一致させるため（2026-10-05 のユーザー判断）。式は Common/CosmicHierarchySkyShading.hlsl。
// Radial の写像の外（無限遠の方向だけ）なので Radial 契約は持ちません。keyword は使いません。
Shader "Omni/CosmicScale/CosmicHierarchySky"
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

            CBUFFER_START(UnityPerMaterial)
                float _Exposure;
            CBUFFER_END
            #include "Assets/Omni/Demos/CosmicScale/Shaders/Common/CosmicNoise.hlsl"
            #include "Assets/Omni/Demos/CosmicScale/Shaders/Common/CosmicHierarchySkyShading.hlsl"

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
                float weight = _CosmicHierarchySkyOrigin.w;
                if (weight <= 0.001) return half4(0, 0, 0, 1);
                float3 d = normalize(input.direction);
                float3 dx = ddx(d), dy = ddy(d);
                float pixelAngle = max(sqrt(max(dot(dx, dx), dot(dy, dy))), 1e-6);
                return half4(CosmicHierarchySkyLight(_CosmicHierarchySkyOrigin.xyz, d, pixelAngle) * weight * _Exposure, 1);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
