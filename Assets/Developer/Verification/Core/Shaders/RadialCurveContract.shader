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

            // Terminalのshared/precise経路が選ぶ写像設定を浮動小数RTへそのまま記録する。
            float4 Frag() : SV_Target
            {
                return OmniRadialCurveValue();
            }
            ENDHLSL
        }
    }
}
