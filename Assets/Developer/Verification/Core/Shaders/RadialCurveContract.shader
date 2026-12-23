Shader "Hidden/OmniVerification/RadialCurveContract"
{
    SubShader
    {
        Pass
        {
            Cull Off
            ZTest Always
            ZWrite Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "../../../../Omni/Core/Runtime/Sharders/RadialInject.hlsl"

            float4 Vert(uint id : SV_VertexID) : SV_POSITION
            {
                return GetFullScreenTriangleVertexPosition(id);
            }

            // 選ばれた写像と、透視補間が原点・原点近傍で使う倍率を記録します。
            float4 Frag() : SV_Target
            {
                float4 curve = OmniRadialCurveValue();
                return float4(
                    OmniRadialDepthInterpolationLog2Scale(0.0f, 0.0f), curve.y,
                    OmniRadialDepthInterpolationLog2Scale(float3(1.0f, 0.0f, 0.0f), -10.0f), curve.w);
            }
            ENDHLSL
        }
    }
}
