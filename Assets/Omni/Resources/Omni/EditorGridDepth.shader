// Omni NavigatorのScene Viewグリッド専用GPU深度シェーダーです。
// 入力Meshは既にNDCへ投影済みであり、頂点シェーダーでUnityのVP行列を再適用しません。
// 2 passのZTest値はScene ViewごとにMaterialへ設定し、Reversed-Zでは比較方向を反転します。
Shader "Hidden/Omni/EditorGridDepth"
{
    Properties
    {
        [Enum(UnityEngine.Rendering.CompareFunction)] _VisibleZTest("Visible Z Test", Float) = 4
        [Enum(UnityEngine.Rendering.CompareFunction)] _OccludedZTest("Occluded Z Test", Float) = 5
        _OccludedOpacity("Occluded Opacity", Range(0, 1)) = 0.5
        _MainTex("Glyph Atlas", 2D) = "white" {}
    }

    SubShader
    {
        Tags { "Queue" = "Overlay" "RenderType" = "Transparent" }
        Cull Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            Name "Visible"
            ZTest [_VisibleZTest]

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            struct Attributes
            {
                float3 positionOS : POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = float4(input.positionOS, 1.0);
                output.color = input.color;
                output.uv = input.uv;
                return output;
            }

            sampler2D _MainTex;
            float _UseTexture;

            float4 Frag(Varyings input) : SV_Target
            {
                float4 color = input.color;
                if (_UseTexture > 0.5)
                {
                    color.a *= tex2D(_MainTex, input.uv).a;
                }
                return color;
            }
            ENDHLSL
        }

        Pass
        {
            Name "Occluded"
            ZTest [_OccludedZTest]

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            float _OccludedOpacity;
            sampler2D _MainTex;
            float _UseTexture;

            struct Attributes
            {
                float3 positionOS : POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = float4(input.positionOS, 1.0);
                output.color = input.color;
                output.uv = input.uv;
                return output;
            }

            float4 Frag(Varyings input) : SV_Target
            {
                float4 color = input.color;
                if (_UseTexture > 0.5)
                {
                    color.a *= tex2D(_MainTex, input.uv).a;
                }
                color.a *= _OccludedOpacity;
                return color;
            }
            ENDHLSL
        }
    }
}
