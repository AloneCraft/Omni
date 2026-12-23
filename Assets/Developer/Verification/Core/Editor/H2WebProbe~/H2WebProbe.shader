Shader "Hidden/Omni/H2WebProbe"
{
    SubShader
    {
        Cull Off
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Assets/Omni/Core/Runtime/Sharders/RadialDepthEncoding.hlsl"
        float4 Vert(uint id : SV_VertexID) : SV_POSITION { return GetFullScreenTriangleVertexPosition(id); }
        float4 _ProbeRange;
        ENDHLSL
        Pass
        {
            ZWrite On ZTest LEqual
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Draw
            float _ProbeGap, _ProbeOrder;
            float4 Draw(float4 screen : SV_POSITION, out float depth : SV_Depth) : SV_Target
            {
                // Left and right halves draw the same surfaces in opposite orders.
                bool front = (screen.x < 4.0) == (_ProbeOrder == 0);
                if (front && screen.x >= 6.0) discard; // Back-only control.
                depth = OmniH2EncodeEye(50000.0, front ? 0.0 : _ProbeGap, _ProbeRange);
                return front ? float4(1,0,0,1) : float4(0,0,1,1);
            }
            ENDHLSL
        }
        Pass
        {
            ZWrite Off ZTest Always
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Read
            TEXTURE2D_FLOAT(_ProbeDepth);
            float4 Read(float4 screen : SV_POSITION) : SV_Target
            {
                float raw = LOAD_TEXTURE2D(_ProbeDepth, uint2(screen.xy)).r;
                uint code = asuint(OmniH2LoadFormat(raw, _ProbeRange.z));
                return float4(code & 255u, (code >> 8) & 255u, (code >> 16) & 255u, code >> 24) / 255.0;
            }
            ENDHLSL
        }
        Pass
        {
            ZWrite On ZTest Always
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment DrawIndex
            float4 DrawIndex(float4 p : SV_POSITION, out float depth : SV_Depth) : SV_Target
            {
                int index = (int)p.y * 256 + (int)p.x;
                if (index == 65535) discard;
                depth = OmniH2StoreFormat(index, _ProbeRange.z);
                return float4(index & 255, index >> 8, 0, 255) / 255.0;
            }
            ENDHLSL
        }
        Pass
        {
            ZWrite On ZTest LEqual
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Phase
            float _ProbeStep, _ProbeOrder;
            float4 Phase(float4 p : SV_POSITION, out float depth : SV_Depth) : SV_Target
            {
                bool front = (p.x < 128) == (_ProbeOrder == 0);
                float phase = (p.x - (p.x < 128 ? 0 : 128)) / 128.0 - 0.5;
                float gap = (int)p.y * (_ProbeStep / 128.0);
                depth = OmniH2EncodeEye(50000.0, phase * _ProbeStep + (front ? 0 : gap), _ProbeRange);
                return front ? float4(1,0,0,1) : float4(0,0,1,1);
            }
            ENDHLSL
        }
        Pass
        {
            ColorMask 0
            ZWrite Off ZTest Always
            Stencil { Ref 165 Comp Always Pass Replace }
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Mark
            float _ProbeSide;
            float4 Mark(float4 p : SV_POSITION) : SV_Target
            {
                if ((p.x < 4) != (_ProbeSide == 0)) discard;
                return 0;
            }
            ENDHLSL
        }
        Pass
        {
            ColorMask G
            ZWrite Off ZTest Always
            Stencil { Ref 165 Comp Equal Pass Keep }
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Reveal
            float4 Reveal() : SV_Target { return float4(0,1,0,1); }
            ENDHLSL
        }
    }
}
