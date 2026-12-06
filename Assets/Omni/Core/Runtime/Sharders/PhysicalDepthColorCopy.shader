Shader "Hidden/Omni/PhysicalDepthColorCopy"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "CopyDepth"
            ZTest Always
            ZWrite[_ZWrite]
            ColorMask R
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment CopyDepth
            #pragma multi_compile _ _DEPTH_MSAA_2 _DEPTH_MSAA_4 _DEPTH_MSAA_8
            #pragma multi_compile _ _OUTPUT_DEPTH

            #define frag URPNativeCopyDepth
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/CopyDepthPass.hlsl"
            #undef frag
            #include "RadialScreenSpace.hlsl"
            #include "RadialScenePhysicalDepth.hlsl"

            float4 _OmniRadialCamera_AuthoredClipRange;

            // Write physical eye depth in the authored camera's depth encoding for this color copy.
            float DepthBlitPhysicalRaw(float raw, float2 uv)
            {
                if (!OmniRadialScreenEnabled() || unity_OrthoParams.w > 0.5)
                    return raw;
            #if UNITY_REVERSED_Z
                if (raw <= 0.0)
                    return raw;
            #else
                if (raw >= 1.0)
                    return raw;
            #endif
                float3 mappedView = OmniRadialResolveMappedViewFromAttachment(UNITY_MATRIX_I_P,
                    ComputeClipSpacePosition(uv, OmniRadialNdcFromRawDepth(raw)),
                    raw, OmniRadialMappedProjectionDepthRow(), OmniRadialSplitProjectionEnabled());
                float3 mappedRelative = _OmniRadialCamera_ViewRow0.xyz * mappedView.x +
                    _OmniRadialCamera_ViewRow1.xyz * mappedView.y + _OmniRadialCamera_ViewRow2.xyz * mappedView.z;
                float3 physicalRelative = OmniRadialScreenToPhysicalCameraRelative(mappedRelative);
                float eyeDepth = OmniRadialScreenPhysicalLinearEyeDepth(physicalRelative, -mappedView.z);
                return saturate(OmniRadialEncodePhysicalRawDepth(eyeDepth, OmniRadialPhysicalZBufferParams(
                    _OmniRadialCamera_AuthoredClipRange.x, _OmniRadialCamera_AuthoredClipRange.y)));
            }

            #if defined(_OUTPUT_DEPTH)
            float CopyDepth(Varyings input) : SV_Depth
            {
                return URPNativeCopyDepth(input);
            }
            #else
            float CopyDepth(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float raw = SampleDepth(input.positionCS.xy);
                return DepthBlitPhysicalRaw(raw, GetNormalizedScreenSpaceUV(input.positionCS));
            }
            #endif
            ENDHLSL
        }
    }
}
