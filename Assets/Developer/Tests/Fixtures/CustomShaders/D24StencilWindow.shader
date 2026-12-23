Shader "Hidden/Omni/Tests/D24StencilWindow"
{
    Properties
    {
        [HideInInspector] _WindowRect ("Window rectangle", Vector) = (0, 0, 0, 0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Cull Off
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Assets/Omni/Core/Runtime/Sharders/RadialWarp.hlsl"
        #include "Assets/Omni/Core/Runtime/Sharders/RadialDepthEncoding.hlsl"

        float _RadialGlobal_LogicalNearClip;
        float4 _WindowRect;
        float4 _WindowCurve;
        float _Log2LogicalDistance;
        float4 _WindowColor;
        TEXTURE2D_FLOAT(_CameraDepthTexture);

        float4 Vert(uint vertexID : SV_VertexID) : SV_POSITION
        {
            float2 uv = float2((vertexID << 1) & 2, vertexID & 2);
            return float4(lerp(_WindowRect.xy, _WindowRect.zw, uv), 0.5, 1);
        }

        void ClipWindow(float4 position)
        {
            float2 ndc = position.xy / _ScaledScreenParams.xy * 2.0 - 1.0;
#if UNITY_UV_STARTS_AT_TOP
            ndc.y = -ndc.y;
#endif
            clip(ndc - _WindowRect.xy);
            clip(_WindowRect.zw - ndc);
        }

        // The viewport is fixed for this diagnostic. Only the depth coordinate
        // is produced from a logical distance, using the camera's actual curve and range.
        void WindowDepth(float4 position : SV_POSITION, out float4 color : SV_Target, out float depth : SV_Depth)
        {
            ClipWindow(position);
            clip(_RadialGlobal_LinearDepthRange.w > 0.0 ? 1.0 : -1.0);
            float mapped = RadialMapLog2ScaledDistance(_Log2LogicalDistance + _WindowCurve.w);
            float4 projectionRow = OmniRadialSplitProjectionEnabled() ? OmniRadialMappedProjectionDepthRow() : UNITY_MATRIX_P[2];
            float raw = OmniRadialProjectedRawDepth(float4(0, 0, projectionRow.w - projectionRow.z * mapped, mapped));
            depth = OmniH2Active(_RadialGlobal_LinearDepthRange)
                ? OmniH2EncodeEye(exp2(_Log2LogicalDistance),0,_RadialGlobal_LinearDepthRange)
                : OmniRadialEncodeCameraDepth(mapped, raw, _RadialGlobal_LinearDepthRange);
            float display = _RadialGlobal_LinearDepthRange.z == -2.0
                ? (asuint(depth)-0x00800000u) / 1056964608.0 : depth;
            color = float4(_WindowColor.r, display, _WindowColor.b, 1);
        }

        float4 Mask(float4 position : SV_POSITION) : SV_Target
        {
            ClipWindow(position);
            return 0;
        }

        float SeedDepth(float4 position : SV_POSITION) : SV_Depth
        {
            ClipWindow(position);
            clip(_RadialGlobal_LinearDepthRange.w > 0.0 ? 1.0 : -1.0);
            if (OmniH2Active(_RadialGlobal_LinearDepthRange))
            {
                // A constant mapped Z of 1. Off-axis physical eye depth changes with the ray.
                float2 ndc = 2 * position.xy / _ScaledScreenParams.xy - 1;
                float r = length(float3(ndc / float2(UNITY_MATRIX_P[0][0],UNITY_MATRIX_P[1][1]),1));
                float logM = _RadialGlobal_LinearDepthRange.x - log2(_RadialGlobal_LogicalNearClip);
                return OmniH2EncodeEye((exp2(r)-1) * exp2(-logM) / r,0,_RadialGlobal_LinearDepthRange);
            }
            float mapped = _RadialGlobal_LinearDepthRange.x + 0.375 * _RadialGlobal_LinearDepthRange.z;
            return OmniRadialEncodeCameraDepth(mapped, 0, _RadialGlobal_LinearDepthRange);
        }

        float4 CopySample(float4 position : SV_POSITION) : SV_Target
        {
            ClipWindow(position);
            float perspective = LOAD_TEXTURE2D(_CameraDepthTexture, (int2)position.xy).r;
            return float4(1, perspective, 1, 1);
        }
        ENDHLSL

        Pass
        {
            Name "WindowMask"
            Tags { "LightMode"="OmniD24StencilWindow" }
            ColorMask 0
            ZWrite Off
            ZTest Always
            Stencil { Ref 73 ReadMask 255 WriteMask 255 Comp Always Pass Replace }
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Mask
            ENDHLSL
        }

        Pass
        {
            Name "OccluderAndBackground"
            Tags { "LightMode"="OmniD24StencilWindow" }
            ZWrite On
            ZTest LEqual
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment WindowDepth
            ENDHLSL
        }

        Pass
        {
            Name "ThroughWindow"
            Tags { "LightMode"="OmniD24StencilWindow" }
            ZWrite On
            ZTest LEqual
            Stencil { Ref 73 ReadMask 255 WriteMask 0 Comp Equal Pass Keep ZFail Keep }
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment WindowDepth
            ENDHLSL
        }

        Pass
        {
            Name "SeedCameraDepth"
            Tags { "LightMode"="DepthOnly" }
            ColorMask 0
            ZWrite On
            ZTest LEqual
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment SeedDepth
            ENDHLSL
        }

        Pass
        {
            Name "ObserveDepthCopy"
            Tags { "LightMode"="OmniD24StencilWindow" }
            ZWrite Off
            ZTest Always
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment CopySample
            ENDHLSL
        }
    }
}
