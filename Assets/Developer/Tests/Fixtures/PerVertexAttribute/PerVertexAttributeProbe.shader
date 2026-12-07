// 画素シェーダーが、三角形の 3 頂点それぞれの値を読めるか(GetAttributeAtVertex)と、重心座標(SV_Barycentrics)を
// 受け取れるかを確かめるための試験用 Shader です。頂点はクリップ空間の座標をそのまま持ちます。
Shader "Hidden/Omni/Tests/PerVertexAttributeProbe"
{
    SubShader
    {
        Pass
        {
            Name "AttributeAtVertex"
            ZTest Always ZWrite Off Cull Off
            HLSLPROGRAM
            #pragma use_dxc
            #pragma require barycentrics
            #pragma vertex Vert
            #pragma fragment Frag
            struct Attributes { float4 position : POSITION; float4 color : COLOR; };
            struct Varyings { float4 position : SV_POSITION; nointerpolation float4 color : TEXCOORD0; };
            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.position = float4(input.position.xy, 0.5, 1.0);
                output.color = input.color;
                return output;
            }
            float4 Frag(Varyings input) : SV_Target
            {
                float4 a = GetAttributeAtVertex(input.color, 0);
                float4 b = GetAttributeAtVertex(input.color, 1);
                float4 c = GetAttributeAtVertex(input.color, 2);
                return float4(a.r, b.g, c.b, 1.0);
            }
            ENDHLSL
        }
        Pass
        {
            Name "Barycentrics"
            ZTest Always ZWrite Off Cull Off
            HLSLPROGRAM
            #pragma use_dxc
            #pragma require barycentrics
            #pragma vertex Vert
            #pragma fragment Frag
            struct Attributes { float4 position : POSITION; float4 color : COLOR; };
            struct Varyings { float4 position : SV_POSITION; nointerpolation float4 color : TEXCOORD0; };
            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.position = float4(input.position.xy, 0.5, 1.0);
                output.color = input.color;
                return output;
            }
            float4 Frag(Varyings input, float3 barycentrics : SV_Barycentrics) : SV_Target
            {
                return float4(barycentrics, 1.0);
            }
            ENDHLSL
        }
    }
}
