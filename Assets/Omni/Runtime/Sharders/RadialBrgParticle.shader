Shader "Omni/Radial/BRG Particle"
{
    Properties
    {
        [HDR] _RadialBrgTint("Meso Tint", Color) = (0.72, 0.66, 0.52, 1.0)
        _RadialBrgInnerRadius("Inner Radius (render units)", Float) = 1.0
        _RadialBrgOuterRadius("Outer Radius (render units)", Float) = 2.0
        _RadialBrgVerticalHalfHeight("Vertical Half Height (render units)", Float) = 0.01
        _RadialBrgGravitationalParameter("Gravitational Parameter (render units cubed per second squared)", Float) = 1.0
        _RadialBrgSectorCount("Sector Count", Float) = 1.0
        _RadialBrgParticleSizeScale("Particle Size Scale", Float) = 1.0
        _RadialBrgMissionTime("Mission Time (seconds)", Float) = 0.0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
            "DisableBatching" = "False"
        }

        // v1はCamera viewだけを描画し、Meso粒子の動的影は仕様として生成しない。
        Pass
        {
            Name "UniversalForward"
            Tags { "LightMode" = "UniversalForward" }

            Cull Off
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex RadialBrgParticleVertex
            #pragma fragment RadialBrgParticleFragment
            #pragma multi_compile _ DOTS_INSTANCING_ON

            #include "Assets/Omni/Runtime/Sharders/RadialBrgParticle.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            Cull Off
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex RadialBrgParticleVertex
            #pragma fragment RadialBrgParticleDepthFragment
            #pragma multi_compile _ DOTS_INSTANCING_ON

            #include "Assets/Omni/Runtime/Sharders/RadialBrgParticle.hlsl"
            ENDHLSL
        }
    }

    FallBack Off
}
