// アステリアのスカイボックス（手続き生成の星、アンドロメダの円盤の帯、故郷の天の川、主星の円盤、超大質量ブラックホール。画像なし）。
// 無限遠の方向だけを描くので Radial の契約は持ちません。色は Common/AsteriaSky.hlsl。keyword は使いません。
// 主星の向きと色は AsteriaShading（C#）が書く global（_AsteriaSunDirection、_AsteriaSunColor）を使います。
// ブラックホールの層（Common/AsteriaBlackHole.hlsl）の表と値も AsteriaShading が global で書きます（_AsteriaBlackHole*、_AsteriaBh*。未完成・無効なら描かない）。
Shader "Omni/Asteria/AsteriaSky"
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

            // スカイボックスは材質ごとの定数だけを持ちます（構造物・地表の UnityPerMaterial とは別のシェーダー）。
            CBUFFER_START(UnityPerMaterial)
                float _Exposure;
            CBUFFER_END
            float4 _AsteriaSunDirection;
            float4 _AsteriaSunColor;
            #include "Assets/Developer/Prototypes/Asteria/Shaders/Common/AsteriaSky.hlsl"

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
                float3 sun = normalize(_AsteriaSunDirection.xyz + float3(0, 0, 1e-6));
                float3 c = AsteriaSkyColor(d, pixelAngle, sun, _AsteriaSunColor.rgb * _AsteriaSunDirection.w);
                return half4(c * _Exposure * _AsteriaSunColor.a, 1);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
