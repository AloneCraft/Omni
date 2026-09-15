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
            #pragma multi_compile _ DOTS_INSTANCING_ON
            #include "Assets/OmniVerification/Shaders/RenderingRegressionEcsBrg.hlsl"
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
            #pragma multi_compile _ DOTS_INSTANCING_ON
            #include "Assets/OmniVerification/Shaders/RenderingRegressionEcsBrg.hlsl"
            ENDHLSL
        }
    }
    FallBack Off
}
