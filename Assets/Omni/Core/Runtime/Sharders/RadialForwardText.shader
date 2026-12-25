// Based on the TextMesh Pro distance field shaders (TMP_SDF, TMP_SDF-Mobile and their SSD versions) of com.unity.ugui.
// See Third-Party Notices.txt.
Shader "Omni/Radial/TextMeshPro/Distance Field"
{
    Properties
    {
        _FaceTex("Face Texture", 2D) = "white" {}
        _FaceUVSpeedX("Face UV Speed X", Range(-5, 5)) = 0.0
        _FaceUVSpeedY("Face UV Speed Y", Range(-5, 5)) = 0.0
        _FaceColor("Face Color", Color) = (1,1,1,1)
        _FaceDilate("Face Dilate", Range(-1,1)) = 0
        _OutlineColor("Outline Color", Color) = (0,0,0,1)
        _OutlineTex("Outline Texture", 2D) = "white" {}
        _OutlineUVSpeedX("Outline UV Speed X", Range(-5, 5)) = 0.0
        _OutlineUVSpeedY("Outline UV Speed Y", Range(-5, 5)) = 0.0
        _OutlineWidth("Outline Thickness", Range(0, 1)) = 0
        _OutlineSoftness("Outline Softness", Range(0,1)) = 0
        _Bevel("Bevel", Range(0,1)) = 0.5
        _BevelOffset("Bevel Offset", Range(-0.5,0.5)) = 0
        _BevelWidth("Bevel Width", Range(-.5,0.5)) = 0
        _BevelClamp("Bevel Clamp", Range(0,1)) = 0
        _BevelRoundness("Bevel Roundness", Range(0,1)) = 0
        _LightAngle("Light Angle", Range(0.0, 6.2831853)) = 3.1416
        _SpecularColor("Specular", Color) = (1,1,1,1)
        _SpecularPower("Specular", Range(0,4)) = 2.0
        _Reflectivity("Reflectivity", Range(5.0,15.0)) = 10
        _Diffuse("Diffuse", Range(0,1)) = 0.5
        _Ambient("Ambient", Range(1,0)) = 0.5
        _BumpMap("Normal map", 2D) = "bump" {}
        _BumpOutline("Bump Outline", Range(0,1)) = 0
        _BumpFace("Bump Face", Range(0,1)) = 0
        _ReflectFaceColor("Reflection Color", Color) = (0,0,0,1)
        _ReflectOutlineColor("Reflection Color", Color) = (0,0,0,1)
        _Cube("Reflection Cubemap", Cube) = "black" { /* TexGen CubeReflect */ }
        _EnvMatrixRotation("Texture Rotation", vector) = (0, 0, 0, 0)
        _UnderlayColor("Border Color", Color) = (0,0,0, 0.5)
        _UnderlayOffsetX("Border OffsetX", Range(-1,1)) = 0
        _UnderlayOffsetY("Border OffsetY", Range(-1,1)) = 0
        _UnderlayDilate("Border Dilate", Range(-1,1)) = 0
        _UnderlaySoftness("Border Softness", Range(0,1)) = 0
        _GlowColor("Color", Color) = (0, 1, 0, 0.5)
        _GlowOffset("Offset", Range(-1,1)) = 0
        _GlowInner("Inner", Range(0,1)) = 0.05
        _GlowOuter("Outer", Range(0,1)) = 0.05
        _GlowPower("Falloff", Range(1, 0)) = 0.75
        _WeightNormal("Weight Normal", float) = 0
        _WeightBold("Weight Bold", float) = 0.5
        _ShaderFlags("Flags", float) = 0
        _ScaleRatioA("Scale RatioA", float) = 1
        _ScaleRatioB("Scale RatioB", float) = 1
        _ScaleRatioC("Scale RatioC", float) = 1
        _MainTex("Font Atlas", 2D) = "white" {}
        _TextureWidth("Texture Width", float) = 512
        _TextureHeight("Texture Height", float) = 512
        _GradientScale("Gradient Scale", float) = 5.0
        _ScaleX("Scale X", float) = 1.0
        _ScaleY("Scale Y", float) = 1.0
        _PerspectiveFilter("Perspective Correction", Range(0, 1)) = 0.875
        _Sharpness("Sharpness", Range(-1,1)) = 0
        _VertexOffsetX("Vertex OffsetX", float) = 0
        _VertexOffsetY("Vertex OffsetY", float) = 0
        _MaskCoord("Mask Coordinates", vector) = (0, 0, 32767, 32767)
        _ClipRect("Clip Rect", vector) = (-32767, -32767, 32767, 32767)
        _MaskSoftnessX("Mask SoftnessX", float) = 0
        _MaskSoftnessY("Mask SoftnessY", float) = 0
        _StencilComp("Stencil Comparison", Float) = 8
        _Stencil("Stencil ID", Float) = 0
        _StencilOp("Stencil Operation", Float) = 0
        _StencilWriteMask("Stencil Write Mask", Float) = 255
        _StencilReadMask("Stencil Read Mask", Float) = 255
        _CullMode("Cull Mode", Float) = 0
        _ColorMask("Color Mask", Float) = 15
        [HideInInspector] _RadialGlobal_Mode("_RadialGlobal_Mode", Float) = 0
        [HideInInspector] _RadialGlobal_Log2ViewScale("_RadialGlobal_Log2ViewScale", Float) = 0
        [HideInInspector] _RadialGlobal_EyeRelative("_RadialGlobal_EyeRelative", Vector) = (0, 0, 0, 0)
        [HideInInspector] _RadialGlobal_EyeRelativeExponent("_RadialGlobal_EyeRelativeExponent", Float) = 0
        [HideInInspector] _RadialGlobal_ViewRow0("_RadialGlobal_ViewRow0", Vector) = (1, 0, 0, 0)
        [HideInInspector] _RadialGlobal_ViewRow1("_RadialGlobal_ViewRow1", Vector) = (0, 1, 0, 0)
        [HideInInspector] _RadialGlobal_ViewRow2("_RadialGlobal_ViewRow2", Vector) = (0, 0, -1, 0)
        [HideInInspector] _RadialGlobal_UseRadialTransform("_RadialGlobal_UseRadialTransform", Float) = 0
        [HideInInspector] _RadialGlobal_RadialTransformRelative("_RadialGlobal_RadialTransformRelative", Vector) = (0, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformExponents("_RadialGlobal_RadialTransformExponents", Vector) = (0, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow0("_RadialGlobal_RadialTransformBasisRow0", Vector) = (1, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow1("_RadialGlobal_RadialTransformBasisRow1", Vector) = (0, 1, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow2("_RadialGlobal_RadialTransformBasisRow2", Vector) = (0, 0, 1, 0)
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow0("_RadialGlobal_RadialTransformNormalRow0", Vector) = (1, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow1("_RadialGlobal_RadialTransformNormalRow1", Vector) = (0, 1, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow2("_RadialGlobal_RadialTransformNormalRow2", Vector) = (0, 0, 1, 0)
        [HideInInspector] _RadialGlobal_UseRigidAnchor("_RadialGlobal_UseRigidAnchor", Float) = 0
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "OmniRadial"="True" }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull [_CullMode]
        ZWrite Off
        ZTest LEqual
        Blend One OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            Name "ForwardText"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex TextVertex
            #pragma fragment TextFragment
            #pragma multi_compile_instancing
            #pragma shader_feature_local_fragment _ OMNI_TMP_MOBILE
            #pragma shader_feature_local_fragment _ OMNI_TMP_SCREEN_DERIVATIVES
            #pragma shader_feature_local_fragment _ OUTLINE_ON
            #pragma shader_feature_local_fragment _ UNDERLAY_ON UNDERLAY_INNER
            #pragma shader_feature_local_fragment _ BEVEL_ON
            #pragma shader_feature_local_fragment _ GLOW_ON
            #pragma shader_feature_local_vertex _ FORCE_LINEAR

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "RadialVertexInject.hlsl"
            #include "RadialForwardText.hlsl"
            ENDHLSL
        }
    }
    FallBack Off
    CustomEditor "TMPro.EditorUtilities.TMP_SDFShaderGUI"
}
