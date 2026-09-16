Shader "Omni/Verification/ECS BRG"
{
    Properties
    {
        _BaseColor("Base Color", Color) = (0.25, 0.72, 1.0, 1.0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "UniversalForward"
            Tags { "LightMode"="UniversalForward" }
            Cull Back
            ZWrite On
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex OmniEcsVertex
            #pragma fragment OmniEcsFragment
            #pragma editor_sync_compilation
            #pragma multi_compile DOTS_INSTANCING_ON
            #include "Assets/Omni/Verification/Shaders/RenderingRegressionEcsBrg.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            Cull Back
            ZWrite On
            ColorMask 0
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex OmniEcsVertex
            #pragma fragment OmniEcsDepthFragment
            #pragma editor_sync_compilation
            #pragma multi_compile DOTS_INSTANCING_ON
            #include "Assets/Omni/Verification/Shaders/RenderingRegressionEcsBrg.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormalsOnly" }
            Cull Back
            ZWrite On
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex OmniEcsVertex
            #pragma fragment OmniEcsDepthNormalsFragment
            #pragma editor_sync_compilation
            #pragma multi_compile DOTS_INSTANCING_ON
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #include "Assets/Omni/Verification/Shaders/RenderingRegressionEcsBrg.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "MotionVectors"
            Tags { "LightMode"="MotionVectors" }
            Cull Back
            ZWrite On
            ColorMask RG
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex OmniEcsMotionVertex
            #pragma fragment OmniEcsMotionFragment
            #pragma editor_sync_compilation
            #pragma multi_compile DOTS_INSTANCING_ON
            #include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"
            #include "Assets/Omni/Verification/Shaders/RenderingRegressionEcsBrg.hlsl"
            ENDHLSL
        }
    }
    FallBack Off
}
