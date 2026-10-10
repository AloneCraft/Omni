// CosmicScale のワイプ（RadialObserverRig）に描くカメラの模型の線（CosmicObserverView）。ワイプの描画空間（有限、主カメラの位置が原点）に
// Graphics.RenderMesh でワイプのカメラにだけ描くので、Radial の写像の外です（Radial 契約は持ちません）。注記なので常に手前に描きます。
Shader "Omni/CosmicScale/CosmicObserverModel"
{
    Properties
    {
        _Color("Color", Color) = (0.62, 0.92, 1, 1)
        // 深度テスト（8 = Always、4 = LessEqual）、カリング（0 = Off、2 = Back）、明滅の強さ（0 なら明滅しない。視錐台の面だけ）。
        [HideInInspector] _ZTest("ZTest", Float) = 8
        [HideInInspector] _Cull("Cull", Float) = 0
        [HideInInspector] _Pulse("Pulse", Float) = 0
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Overlay" "RenderType" = "Transparent" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        ZTest [_ZTest]
        Cull [_Cull]

        Pass
        {
            HLSLPROGRAM
            #pragma vertex ModelVertex
            #pragma fragment ModelFragment
            #pragma target 4.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
                float _Pulse;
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
                half4 color = half4(input.color);
                // 視錐台の面は透明 ⇔ 半透明で明滅します（常に半透明だと、面の向こうの重力レンズの像が見えない）。周期は約 5 秒、最大の濃さは _Pulse。
                if (_Pulse > 0.0)
                {
                    float wave = 0.5 + 0.5 * sin(_Time.y * 1.2566 - 1.5708);
                    color.a *= _Pulse * wave;
                }
                return color;
            }
            ENDHLSL
        }
    }
    FallBack Off
}
