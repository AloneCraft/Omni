// Shader "Universal Render Pipeline/Unlit" // Removed in Omni 0.1.0: Give the converted copy a shader name distinct from the original.
Shader "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Unlit" // Added in Omni 0.1.0: Give the converted copy a shader name distinct from the original.
{
    Properties
    {
        [MainTexture] _BaseMap("Texture", 2D) = "white" {}
        [MainColor] _BaseColor("Color", Color) = (1, 1, 1, 1)
        _Cutoff("AlphaCutout", Range(0.0, 1.0)) = 0.5

        // BlendMode
        _Surface("__surface", Float) = 0.0
        _Blend("__mode", Float) = 0.0
        _ReceiveFog("__receiveFog", Float) = 0.0
        _Cull("__cull", Float) = 2.0
        [ToggleUI] _AlphaClip("__clip", Float) = 0.0
        [HideInInspector] _BlendOp("__blendop", Float) = 0.0
        [HideInInspector] _SrcBlend("__src", Float) = 1.0
        [HideInInspector] _DstBlend("__dst", Float) = 0.0
        [HideInInspector] _SrcBlendAlpha("__srcA", Float) = 1.0
        [HideInInspector] _DstBlendAlpha("__dstA", Float) = 0.0
        [HideInInspector] _ZWrite("__zw", Float) = 1.0
        [HideInInspector] _AlphaToMask("__alphaToMask", Float) = 0.0
        [HideInInspector] _AddPrecomputedVelocity("_AddPrecomputedVelocity", Float) = 0.0
        [HideInInspector] _XRMotionVectorsPass("_XRMotionVectorsPass", Float) = 1.0

        [ToggleUI] _ScreenSpaceReflectionsContributeTransparent("Screen Space Reflections Contribute Transparent", Float) = 1.0

        // Editmode props
        _QueueOffset("Queue offset", Float) = 0.0

        // ObsoleteProperties
        [HideInInspector] _MainTex("BaseMap", 2D) = "white" {}
        [HideInInspector] _Color("Base Color", Color) = (0.5, 0.5, 0.5, 1)
        [HideInInspector] _SampleGI("SampleGI", float) = 0.0 // needed from bakedlit
    
        [HideInInspector] _RadialGlobal_EyeRelative("_RadialGlobal_EyeRelative", Vector) = (0, 0, 0, 0) // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_EyeRelativeExponent("_RadialGlobal_EyeRelativeExponent", Float) = 0 // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_ViewRow0("_RadialGlobal_ViewRow0", Vector) = (1, 0, 0, 0) // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_ViewRow1("_RadialGlobal_ViewRow1", Vector) = (0, 1, 0, 0) // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_ViewRow2("_RadialGlobal_ViewRow2", Vector) = (0, 0, -1, 0) // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_Mode("_RadialGlobal_Mode", Float) = 0 // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_Log2ViewScale("_RadialGlobal_Log2ViewScale", Float) = 0 // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_UseRadialTransform("_RadialGlobal_UseRadialTransform", Float) = 0 // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_RadialTransformRelative("_RadialGlobal_RadialTransformRelative", Vector) = (0, 0, 0, 0) // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_RadialTransformExponents("_RadialGlobal_RadialTransformExponents", Vector) = (0, 0, 0, 0) // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow0("_RadialGlobal_RadialTransformBasisRow0", Vector) = (1, 0, 0, 0) // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow1("_RadialGlobal_RadialTransformBasisRow1", Vector) = (0, 1, 0, 0) // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow2("_RadialGlobal_RadialTransformBasisRow2", Vector) = (0, 0, 1, 0) // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow0("_RadialGlobal_RadialTransformNormalRow0", Vector) = (1, 0, 0, 0) // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow1("_RadialGlobal_RadialTransformNormalRow1", Vector) = (0, 1, 0, 0) // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow2("_RadialGlobal_RadialTransformNormalRow2", Vector) = (0, 0, 1, 0) // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_UseRigidAnchor("_RadialGlobal_UseRigidAnchor", Float) = 0 // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_LabelVisible("_RadialGlobal_LabelVisible", Float) = 1 // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
    }

    // Omni face plane: 3 頂点の値を読める環境(DX12)では、奥行き・照明の位置・模様を面と視線の交点から作る。
    // 読めない環境では、この SubShader は使えないので、次の SubShader(奥行き対数補間)が選ばれる。
    SubShader // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
    { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        Tags // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        "OmniRadialDepth" = "FacePlane" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            "RenderType" = "Opaque" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            "IgnoreProjector" = "True" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            "UniversalMaterialType" = "Unlit" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            "RenderPipeline" = "UniversalPipeline" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
         "OmniRadial" = "True" } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        LOD 100 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

        // -------------------------------------
        // Render State Commands
        Blend [_SrcBlend][_DstBlend], [_SrcBlendAlpha][_DstBlendAlpha] // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        ZWrite [_ZWrite] // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        Cull [_Cull] // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

        Pass // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Name "Unlit" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Render State Commands
            AlphaToMask[_AlphaToMask] // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            HLSLPROGRAM // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma target 4.5 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Shader Stages
            #pragma vertex UnlitPassVertex // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma fragment UnlitPassFragment // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local_fragment _SURFACE_TYPE_TRANSPARENT // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _ALPHATEST_ON // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _ALPHAMODULATE_ON // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _DBUFFER_MRT1 _DBUFFER_MRT2 _DBUFFER_MRT3 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _FOG_ANALYTIC _FOG_VOLUMETRIC // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _TRANSPARENT_RECEIVE_FOG // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ DEBUG_DISPLAY // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ LOD_FADE_CROSSFADE // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _EXPOSURE // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/UnlitInput.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma use_dxc // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma require barycentrics // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include "Assets/Radial/Hlsl/FacePlane/Packages/com.unity.render-pipelines.universal/Shaders/UnlitForwardPass.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#pragma target 4.5 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            ENDHLSL // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

        // Fill GBuffer data to prevent "holes", just in case someone wants to reuse GBuffer for non-lighting effects.
        // Deferred lighting is stenciled out.
        Pass // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Name "GBuffer" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Tags // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                "LightMode" = "OmniRadialUnsupportedGBuffer" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            HLSLPROGRAM // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma require barycentrics // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma target 4.5 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // Deferred Rendering Path does not support the OpenGL-based graphics API:
            // Desktop OpenGL, OpenGL ES 3.0, WebGL 2.0.
            #pragma exclude_renderers gles3 glcore // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Shader Stages
            #pragma vertex UnlitPassVertex // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma fragment UnlitPassFragment // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local_fragment _ALPHATEST_ON // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _ALPHAMODULATE_ON // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Universal Pipeline keywords
            #pragma multi_compile_fragment _ _RENDER_PASS_ENABLED // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _DBUFFER_MRT1 _DBUFFER_MRT2 _DBUFFER_MRT3 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ LOD_FADE_CROSSFADE // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ SHADOWS_SHADOWMASK // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/UnlitInput.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include "Packages/com.unity.render-pipelines.universal/Shaders/UnlitGBufferPass.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/GBufferOutputFormat.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            ENDHLSL // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

        Pass // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Name "DepthOnly" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Tags // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                "LightMode" = "DepthOnly" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Render State Commands
            ZWrite On // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            ColorMask R // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            HLSLPROGRAM // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma target 4.5 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Shader Stages
            #pragma vertex DepthOnlyVertex // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma fragment DepthOnlyFragment // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local _ALPHATEST_ON // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile _ LOD_FADE_CROSSFADE // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/UnlitInput.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma use_dxc // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma require barycentrics // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include "Assets/Radial/Hlsl/FacePlane/Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#pragma target 4.5 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            ENDHLSL // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

        Pass // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Name "DepthNormalsOnly" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Tags // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                "LightMode" = "DepthNormalsOnly" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Render State Commands
            ZWrite On // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            HLSLPROGRAM // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma target 4.5 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Shader Stages
            #pragma vertex DepthNormalsVertex // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma fragment DepthNormalsFragment // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local _ALPHATEST_ON // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Universal Pipeline keywords
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT // forward-only variant // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ LOD_FADE_CROSSFADE // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/UnlitInput.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma use_dxc // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma require barycentrics // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include "Assets/Radial/Hlsl/FacePlane/Packages/com.unity.render-pipelines.universal/Shaders/UnlitDepthNormalsPass.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#pragma target 4.5 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            ENDHLSL // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

        // This pass it not used during regular rendering, only for lightmap baking.
        Pass // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Name "Meta" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Tags // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                "LightMode" = "Meta" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Render State Commands
            Cull Off // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            HLSLPROGRAM // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma require barycentrics // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma target 4.5 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Shader Stages
            #pragma vertex UniversalVertexMeta // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma fragment UniversalFragmentMetaUnlit // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Unity defined keywords
            #pragma shader_feature EDITOR_VISUALIZATION // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/UnlitInput.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include "Packages/com.unity.render-pipelines.universal/Shaders/UnlitMetaPass.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            ENDHLSL // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

        Pass // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Name "MotionVectors" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Tags { "LightMode" = "MotionVectors" } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            ColorMask RG // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            HLSLPROGRAM // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma require barycentrics // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local _ALPHATEST_ON // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ LOD_FADE_CROSSFADE // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_vertex _ADD_PRECOMPUTED_VELOCITY // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            #include "Packages/com.unity.render-pipelines.universal/Shaders/UnlitInput.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.alonecraft.omni/Runtime/Sharders/RadialObjectMotionVectors.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            ENDHLSL // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

        Pass // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Name "XRMotionVectors" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Tags { "LightMode" = "XRMotionVectors" } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            ColorMask RGBA // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // Stencil write for obj motion pixels
            Stencil // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                WriteMask 1 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                Ref 1 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                Comp Always // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                Pass Replace // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            HLSLPROGRAM // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma require barycentrics // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local _ALPHATEST_ON // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ LOD_FADE_CROSSFADE // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_vertex _ADD_PRECOMPUTED_VELOCITY // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ APPLICATION_SPACE_WARP_MOTION_TRANSPARENT // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #define APPLICATION_SPACE_WARP_MOTION 1 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            #include "Packages/com.unity.render-pipelines.universal/Shaders/UnlitInput.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.alonecraft.omni/Runtime/Sharders/RadialObjectMotionVectors.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            ENDHLSL // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

        Pass // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Name "ScenePickingPass" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Tags { "LightMode" = "Picking" } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            ZWrite On // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            ZTest LEqual // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Cull Off // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            HLSLPROGRAM // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #if UNITY_PLATFORM_ANDROID || (UNITY_PLATFORM_WEBGL && !SHADER_API_WEBGPU) || UNITY_PLATFORM_UWP // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                #pragma target 3.5 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #else // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                #pragma target 4.5 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #endif // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma vertex OmniPickingVert // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma fragment OmniPickingPickFrag // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialInject.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #define OMNI_FACE_PLANE_PICKING 1 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma use_dxc // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma require barycentrics // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialPickingPass.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            ENDHLSL // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

        Pass // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Name "SceneSelectionPass" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Tags { "LightMode" = "SceneSelectionPass" } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            ZWrite On // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            ZTest LEqual // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Cull Off // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            HLSLPROGRAM // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #if UNITY_PLATFORM_ANDROID || (UNITY_PLATFORM_WEBGL && !SHADER_API_WEBGPU) || UNITY_PLATFORM_UWP // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                #pragma target 3.5 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #else // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                #pragma target 4.5 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #endif // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma vertex OmniPickingVert // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma fragment OmniPickingSelectionFrag // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialInject.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #define OMNI_FACE_PLANE_PICKING 1 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma use_dxc // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma require barycentrics // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialPickingPass.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            ENDHLSL // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
    } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "IgnoreProjector" = "True"
            "UniversalMaterialType" = "Unlit"
            "RenderPipeline" = "UniversalPipeline"
        // } // Removed in Omni 0.1.0: Select the render pipeline and tags of the converted SubShader.
         "OmniRadial" = "True" } // Added in Omni 0.1.0: Select the render pipeline and tags of the converted SubShader.
        LOD 100

        // -------------------------------------
        // Render State Commands
        Blend [_SrcBlend][_DstBlend], [_SrcBlendAlpha][_DstBlendAlpha]
        ZWrite [_ZWrite]
        Cull [_Cull]

        Pass
        {
            Name "Unlit"

            // -------------------------------------
            // Render State Commands
            AlphaToMask[_AlphaToMask]

            HLSLPROGRAM
            // #pragma target 2.0 // Removed in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
            #pragma target 4.5 // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.

            // -------------------------------------
            // Shader Stages
            #pragma vertex UnlitPassVertex
            #pragma fragment UnlitPassFragment

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local_fragment _SURFACE_TYPE_TRANSPARENT
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma shader_feature_local_fragment _ALPHAMODULATE_ON

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _DBUFFER_MRT1 _DBUFFER_MRT2 _DBUFFER_MRT3
            #pragma multi_compile_fragment _FOG_ANALYTIC _FOG_VOLUMETRIC
            #pragma shader_feature_local_fragment _TRANSPARENT_RECEIVE_FOG
            #pragma multi_compile _ DEBUG_DISPLAY
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma multi_compile_fragment _ _EXPOSURE
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/UnlitInput.hlsl"
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
            // #include "Packages/com.unity.render-pipelines.universal/Shaders/UnlitForwardPass.hlsl" // Removed in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
            #include "Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/UnlitForwardPass.hlsl" // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
#pragma target 4.5 // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.

            ENDHLSL
        }

        // Fill GBuffer data to prevent "holes", just in case someone wants to reuse GBuffer for non-lighting effects.
        // Deferred lighting is stenciled out.
        Pass
        {
            Name "GBuffer"
            Tags
            {
                // "LightMode" = "UniversalGBuffer" // Removed in Omni Unreleased: Route the converted passes through the supported forward lighting path.
                "LightMode" = "OmniRadialUnsupportedGBuffer" // Added in Omni Unreleased: Route the converted passes through the supported forward lighting path.
            }

            HLSLPROGRAM
            #pragma target 4.5

            // Deferred Rendering Path does not support the OpenGL-based graphics API:
            // Desktop OpenGL, OpenGL ES 3.0, WebGL 2.0.
            #pragma exclude_renderers gles3 glcore

            // -------------------------------------
            // Shader Stages
            #pragma vertex UnlitPassVertex
            #pragma fragment UnlitPassFragment

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma shader_feature_local_fragment _ALPHAMODULATE_ON

            // -------------------------------------
            // Universal Pipeline keywords
            #pragma multi_compile_fragment _ _RENDER_PASS_ENABLED

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _DBUFFER_MRT1 _DBUFFER_MRT2 _DBUFFER_MRT3
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #pragma multi_compile_fragment _ SHADOWS_SHADOWMASK
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/UnlitInput.hlsl"
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
            #include "Packages/com.unity.render-pipelines.universal/Shaders/UnlitGBufferPass.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/GBufferOutputFormat.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags
            {
                "LightMode" = "DepthOnly"
            }

            // -------------------------------------
            // Render State Commands
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            // #pragma target 2.0 // Removed in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
            #pragma target 4.5 // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.

            // -------------------------------------
            // Shader Stages
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local _ALPHATEST_ON

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile _ LOD_FADE_CROSSFADE

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/UnlitInput.hlsl"
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
            // #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl" // Removed in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
            #include "Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl" // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
#pragma target 4.5 // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.

            ENDHLSL
        }

        Pass
        {
            Name "DepthNormalsOnly"
            Tags
            {
                "LightMode" = "DepthNormalsOnly"
            }

            // -------------------------------------
            // Render State Commands
            ZWrite On

            HLSLPROGRAM
            // #pragma target 2.0 // Removed in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
            #pragma target 4.5 // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.

            // -------------------------------------
            // Shader Stages
            #pragma vertex DepthNormalsVertex
            #pragma fragment DepthNormalsFragment

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local _ALPHATEST_ON

            // -------------------------------------
            // Universal Pipeline keywords
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT // forward-only variant
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/UnlitInput.hlsl"
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
            // #include "Packages/com.unity.render-pipelines.universal/Shaders/UnlitDepthNormalsPass.hlsl" // Removed in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
            #include "Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/UnlitDepthNormalsPass.hlsl" // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
#pragma target 4.5 // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.

            ENDHLSL
        }

        // This pass it not used during regular rendering, only for lightmap baking.
        Pass
        {
            Name "Meta"
            Tags
            {
                "LightMode" = "Meta"
            }

            // -------------------------------------
            // Render State Commands
            Cull Off

            HLSLPROGRAM
            #pragma target 2.0

            // -------------------------------------
            // Shader Stages
            #pragma vertex UniversalVertexMeta
            #pragma fragment UniversalFragmentMetaUnlit

            // -------------------------------------
            // Unity defined keywords
            #pragma shader_feature EDITOR_VISUALIZATION

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/UnlitInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/UnlitMetaPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "MotionVectors"
            Tags { "LightMode" = "MotionVectors" }
            ColorMask RG

            HLSLPROGRAM
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma shader_feature_local_vertex _ADD_PRECOMPUTED_VELOCITY

            #include "Packages/com.unity.render-pipelines.universal/Shaders/UnlitInput.hlsl"
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
            // #include_with_pragmas "Packages/com.unity.render-pipelines.universal/Shaders/Utils/ObjectMotionVectors.hlsl" // Removed in Omni 0.1.0: Generate motion vectors in the same projected space as the color pass.
            #include_with_pragmas "Packages/com.alonecraft.omni/Runtime/Sharders/RadialObjectMotionVectors.hlsl" // Added in Omni 0.1.0: Generate motion vectors in the same projected space as the color pass.
            ENDHLSL
        }

        Pass
        {
            Name "XRMotionVectors"
            Tags { "LightMode" = "XRMotionVectors" }
            ColorMask RGBA

            // Stencil write for obj motion pixels
            Stencil
            {
                WriteMask 1
                Ref 1
                Comp Always
                Pass Replace
            }

            HLSLPROGRAM
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma shader_feature_local_vertex _ADD_PRECOMPUTED_VELOCITY
            #pragma multi_compile _ APPLICATION_SPACE_WARP_MOTION_TRANSPARENT
            #define APPLICATION_SPACE_WARP_MOTION 1

            #include "Packages/com.unity.render-pipelines.universal/Shaders/UnlitInput.hlsl"
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
            // #include_with_pragmas "Packages/com.unity.render-pipelines.universal/Shaders/Utils/ObjectMotionVectors.hlsl" // Removed in Omni 0.1.0: Generate motion vectors in the same projected space as the color pass.
            #include_with_pragmas "Packages/com.alonecraft.omni/Runtime/Sharders/RadialObjectMotionVectors.hlsl" // Added in Omni 0.1.0: Generate motion vectors in the same projected space as the color pass.
            ENDHLSL
        }

        Pass // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
        { // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            Name "ScenePickingPass" // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            Tags { "LightMode" = "Picking" } // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            ZWrite On // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            ZTest LEqual // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            Cull Off // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.

            HLSLPROGRAM // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #if UNITY_PLATFORM_ANDROID || (UNITY_PLATFORM_WEBGL && !SHADER_API_WEBGPU) || UNITY_PLATFORM_UWP // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
                #pragma target 3.5 // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #else // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
                #pragma target 4.5 // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #endif // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl" // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #pragma vertex OmniPickingVert // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #pragma fragment OmniPickingPickFrag // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl" // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialInject.hlsl" // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialPickingPass.hlsl" // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            ENDHLSL // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
        } // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.

        Pass // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
        { // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            Name "SceneSelectionPass" // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            Tags { "LightMode" = "SceneSelectionPass" } // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            ZWrite On // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            ZTest LEqual // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            Cull Off // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.

            HLSLPROGRAM // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #if UNITY_PLATFORM_ANDROID || (UNITY_PLATFORM_WEBGL && !SHADER_API_WEBGPU) || UNITY_PLATFORM_UWP // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
                #pragma target 3.5 // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #else // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
                #pragma target 4.5 // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #endif // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl" // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #pragma vertex OmniPickingVert // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #pragma fragment OmniPickingSelectionFrag // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl" // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialInject.hlsl" // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialPickingPass.hlsl" // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            ENDHLSL // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
        } // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
    CustomEditor "UnityEditor.Rendering.Universal.ShaderGUI.UnlitShader"
}
