// CosmicScale のワイプ（RadialObserverRig）に描くカメラの模型の線（CosmicObserverView）。ワイプの描画空間（有限、主カメラの位置が原点）に
// Graphics.RenderMesh でワイプのカメラにだけ描くので、Radial の写像の外です（Radial 契約は持ちません）。注記なので常に手前に描きます。
Shader "Omni/CosmicScale/CosmicObserverModel"
{
    Properties
    {
        _Color("Color", Color) = (0.62, 0.92, 1, 1)
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Overlay" "RenderType" = "Transparent" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        ZTest Always
        Cull Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex ModelVertex
            #pragma fragment ModelFragment
            #pragma target 4.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float4 color : COLOR; };

            Varyings ModelVertex(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.color = input.color * _Color;
                return output;
            }

            half4 ModelFragment(Varyings input) : SV_Target
            {
                return half4(input.color);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
