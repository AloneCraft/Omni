// Complex Lit is superset of Lit, but provides
// advanced material properties and is always forward rendered.
// It also has higher hardware and shader model requirements.
// Shader "Universal Render Pipeline/Complex Lit" // Removed in Omni 0.1.0: Give the converted copy a shader name distinct from the original.
Shader "Omni/Radial/com.unity.render-pipelines.universal/Shaders/ComplexLit" // Added in Omni 0.1.0: Give the converted copy a shader name distinct from the original.
{
    Properties
    {
        // Specular vs Metallic workflow
        _WorkflowMode("WorkflowMode", Float) = 1.0

        [MainTexture] _BaseMap("Albedo", 2D) = "white" {}
        [MainColor] _BaseColor("Color", Color) = (1,1,1,1)

        _Cutoff("Alpha Cutoff", Range(0.0, 1.0)) = 0.5

        _Smoothness("Smoothness", Range(0.0, 1.0)) = 0.5
        _SmoothnessTextureChannel("Smoothness texture channel", Float) = 0

        _Metallic("Metallic", Range(0.0, 1.0)) = 0.0
        _MetallicGlossMap("Metallic", 2D) = "white" {}

        _SpecColor("Specular", Color) = (0.2, 0.2, 0.2)
        _SpecGlossMap("Specular", 2D) = "white" {}

        [ToggleOff] _SpecularHighlights("Specular Highlights", Float) = 1.0
        [ToggleOff] _EnvironmentReflections("Environment Reflections", Float) = 1.0
        [ToggleOff] _ScreenSpaceReflections("Screen Space Reflections", Float) = 1.0
        [ToggleUI] _ScreenSpaceReflectionsContributeTransparent("Screen Space Reflections Contribute Transparent", Float) = 1.0

        _BumpScale("Scale", Float) = 1.0
        _BumpMap("Normal Map", 2D) = "bump" {}

        _Parallax("Scale", Range(0.005, 0.08)) = 0.005
        _ParallaxMap("Height Map", 2D) = "black" {}

        _OcclusionStrength("Strength", Range(0.0, 1.0)) = 1.0
        _OcclusionMap("Occlusion", 2D) = "white" {}

        [HDR] _EmissionColor("Color", Color) = (0,0,0)
        _EmissionMap("Emission", 2D) = "white" {}

        _DetailMask("Detail Mask", 2D) = "white" {}
        _DetailAlbedoMapScale("Scale", Range(0.0, 2.0)) = 1.0
        _DetailAlbedoMap("Detail Albedo x2", 2D) = "linearGrey" {}
        _DetailNormalMapScale("Scale", Range(0.0, 2.0)) = 1.0
        [Normal] _DetailNormalMap("Normal Map", 2D) = "bump" {}

        [ToggleUI] _ClearCoat("Clear Coat", Float) = 0.0
        _ClearCoatMap("Clear Coat Map", 2D) = "white" {}
        _ClearCoatMask("Clear Coat Mask", Range(0.0, 1.0)) = 0.0
        _ClearCoatSmoothness("Clear Coat Smoothness", Range(0.0, 1.0)) = 1.0

        // Blending state
        _Surface("__surface", Float) = 0.0
        _Blend("__mode", Float) = 0.0
        _ReceiveFog("__receiveFog", Float) = 1.0
        _Cull("__cull", Float) = 2.0
        [ToggleUI] _AlphaClip("__clip", Float) = 0.0
        [HideInInspector] _BlendOp("__blendop", Float) = 0.0
        [HideInInspector] _SrcBlend("__src", Float) = 1.0
        [HideInInspector] _DstBlend("__dst", Float) = 0.0
        [HideInInspector] _SrcBlendAlpha("__srcA", Float) = 1.0
        [HideInInspector] _DstBlendAlpha("__dstA", Float) = 0.0
        [HideInInspector] _ZWrite("__zw", Float) = 1.0
        [HideInInspector] _BlendModePreserveSpecular("_BlendModePreserveSpecular", Float) = 1.0
        [HideInInspector] _AlphaToMask("__alphaToMask", Float) = 0.0
        [HideInInspector] _AddPrecomputedVelocity("_AddPrecomputedVelocity", Float) = 0.0
        [HideInInspector] _XRMotionVectorsPass("_XRMotionVectorsPass", Float) = 1.0

        [ToggleUI] _ReceiveShadows("Receive Shadows", Float) = 1.0
        // Editmode props
        _QueueOffset("Queue offset", Float) = 0.0

        [HideInInspector][NoScaleOffset]unity_Lightmaps("unity_Lightmaps", 2DArray) = "" {}
        [HideInInspector][NoScaleOffset]unity_LightmapsInd("unity_LightmapsInd", 2DArray) = "" {}
        [HideInInspector][NoScaleOffset]unity_ShadowMasks("unity_ShadowMasks", 2DArray) = "" {}
    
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
        // Universal Pipeline tag is required. If Universal render pipeline is not set in the graphics settings
        // this Subshader will fail. One can add a subshader below or fallback to Standard built-in to make this
        // material work with both Universal Render Pipeline and Builtin Unity Pipeline
        Tags // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        "OmniRadialDepth" = "FacePlane" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            "RenderType" = "Opaque" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            "RenderPipeline" = "UniversalPipeline" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            "UniversalMaterialType" = "ComplexLit" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            "IgnoreProjector" = "True" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
         "OmniRadial" = "True" } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        LOD 300 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

        // ------------------------------------------------------------------
        // Forward only pass.
        // Acts also as an opaque forward fallback for deferred rendering.
        Pass // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            // Lightmode matches the ShaderPassName set in UniversalRenderPipeline.cs. SRPDefaultUnlit and passes with
            // no LightMode tag are also rendered by Universal Render Pipeline
            Name "ForwardLit" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Tags // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                "LightMode" = "UniversalForwardOnly" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Render State Commands
            Blend[_SrcBlend][_DstBlend], [_SrcBlendAlpha][_DstBlendAlpha] // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            ZWrite[_ZWrite] // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Cull[_Cull] // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            AlphaToMask[_AlphaToMask] // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            HLSLPROGRAM // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma target 4.5 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Shader Stages
            #pragma vertex LitPassVertex // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma fragment LitPassFragment // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local _NORMALMAP // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local _PARALLAXMAP // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local _RECEIVE_SHADOWS_OFF // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local _ _DETAIL_MULX2 _DETAIL_SCALED // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _SURFACE_TYPE_TRANSPARENT // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _ALPHATEST_ON // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _ _ALPHAPREMULTIPLY_ON _ALPHAMODULATE_ON // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _EMISSION // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _METALLICSPECGLOSSMAP // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _OCCLUSIONMAP // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _ _CLEARCOAT _CLEARCOATMAP // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _SPECULARHIGHLIGHTS_OFF // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _ENVIRONMENTREFLECTIONS_OFF // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _SCREENSPACEREFLECTIONS_OFF // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _SPECULAR_SETUP // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Universal Pipeline keywords
#if defined(UNITY_PLATFORM_META_QUEST) // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ META_QUEST_LIGHTUNROLL // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#endif // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHTS // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ _LIGHT_FALLOFF_QUADRATIC // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ _LIGHT_LAYERS // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _CLUSTER_LIGHT_LOOP // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#if defined(UNITY_PLATFORM_META_QUEST) // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ META_QUEST_ORTHO_PROJ // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ META_QUEST_NO_SPOTLIGHTS_LIGHT_LOOP // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#endif // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _SCREEN_SPACE_REFLECTION // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _SCREEN_SPACE_IRRADIANCE // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _DBUFFER_MRT1 _DBUFFER_MRT2 _DBUFFER_MRT3 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _LIGHT_COOKIES // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ _EXPOSURE // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _VOLUMETRIC_FOG // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _FOG_ANALYTIC _FOG_VOLUMETRIC // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _TRANSPARENT_RECEIVE_FOG // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.


            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile _ LIGHTMAP_SHADOW_MIXING // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ SHADOWS_SHADOWMASK // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ DIRLIGHTMAP_COMBINED // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ LIGHTMAP_ON // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ LIGHTMAP_BICUBIC_SAMPLING // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ REFLECTION_PROBE_ROTATION // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ DYNAMICLIGHTMAP_ON // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ USE_LEGACY_LIGHTMAPS // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ LOD_FADE_CROSSFADE // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ DEBUG_DISPLAY // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ProbeVolumeVariants.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma instancing_options renderinglayer // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma use_dxc // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma require barycentrics // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include "Assets/Radial/Hlsl/FacePlane/Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#pragma target 4.5 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            ENDHLSL // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

        Pass // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Name "ShadowCaster" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Tags // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                "LightMode" = "ShadowCaster" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Render State Commands
            ZWrite On // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            ZTest LEqual // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            ColorMask 0 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Cull[_Cull] // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            HLSLPROGRAM // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma require barycentrics // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma target 4.5 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Shader Stages
            #pragma vertex ShadowPassVertex // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma fragment ShadowPassFragment // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local _ALPHATEST_ON // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile _ LOD_FADE_CROSSFADE // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // This is used during shadow map generation to differentiate between directional and punctual light shadows, as they use different formulas to apply Normal Bias
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialShadowCasterPass.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            ENDHLSL // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

        Pass // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            // Lightmode matches the ShaderPassName set in UniversalRenderPipeline.cs. SRPDefaultUnlit and passes with
            // no LightMode tag are also rendered by Universal Render Pipeline
            //
            // Fill GBuffer data to prevent "holes", just in case someone wants to reuse GBuffer data.
            // Deferred lighting is stenciled out for ComplexLit and rendered as forward.
            Name "GBuffer" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Tags // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                "LightMode" = "OmniRadialUnsupportedGBuffer" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Render State Commands
            ZWrite[_ZWrite] // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            ZTest LEqual // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Cull[_Cull] // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            HLSLPROGRAM // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma require barycentrics // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma target 4.5 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // Deferred Rendering Path does not support the OpenGL-based graphics API:
            // Desktop OpenGL, OpenGL ES 3.0, WebGL 2.0.
            #pragma exclude_renderers gles3 glcore // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Shader Stages
            #pragma vertex LitGBufferPassVertex // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma fragment LitGBufferPassFragment // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local _NORMALMAP // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _ALPHATEST_ON // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            //#pragma shader_feature_local_fragment _ALPHAPREMULTIPLY_ON
            #pragma shader_feature_local_fragment _EMISSION // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _METALLICSPECGLOSSMAP // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _OCCLUSIONMAP // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local _PARALLAXMAP // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local _ _DETAIL_MULX2 _DETAIL_SCALED // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            #pragma shader_feature_local_fragment _SPECULARHIGHLIGHTS_OFF // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _ENVIRONMENTREFLECTIONS_OFF // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _SCREENSPACEREFLECTIONS_OFF // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _SPECULAR_SETUP // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local _RECEIVE_SHADOWS_OFF // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Universal Pipeline keywords
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            //#pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            //#pragma multi_compile _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _SCREEN_SPACE_REFLECTION // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _DBUFFER_MRT1 _DBUFFER_MRT2 _DBUFFER_MRT3 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _RENDER_PASS_ENABLED // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _CLUSTER_LIGHT_LOOP // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _SCREEN_SPACE_IRRADIANCE // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ _EXPOSURE // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile _ LIGHTMAP_SHADOW_MIXING // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ SHADOWS_SHADOWMASK // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ DIRLIGHTMAP_COMBINED // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ LIGHTMAP_ON // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ LIGHTMAP_BICUBIC_SAMPLING // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ REFLECTION_PROBE_ROTATION // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ DYNAMICLIGHTMAP_ON // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ USE_LEGACY_LIGHTMAPS // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ LOD_FADE_CROSSFADE // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ProbeVolumeVariants.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma instancing_options renderinglayer // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitGBufferPass.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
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
            Cull[_Cull] // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            HLSLPROGRAM // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma target 4.5 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Shader Stages
            #pragma vertex DepthOnlyVertex // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma fragment DepthOnlyFragment // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local _ALPHATEST_ON // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local _PARALLAXMAP // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile _ LOD_FADE_CROSSFADE // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma use_dxc // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma require barycentrics // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include "Assets/Radial/Hlsl/FacePlane/Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#pragma target 4.5 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            ENDHLSL // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

        // This pass is used when drawing to a _CameraNormalsTexture texture with the forward renderer or the depthNormal prepass with the deferred renderer.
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
            Cull[_Cull] // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            HLSLPROGRAM // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma target 4.5 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Shader Stages
            #pragma vertex DepthNormalsVertex // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma fragment DepthNormalsFragment // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local _NORMALMAP // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local _PARALLAXMAP // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local _ _DETAIL_MULX2 _DETAIL_SCALED // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local _ALPHATEST_ON // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _METALLICSPECGLOSSMAP // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _SCREENSPACEREFLECTIONS_OFF // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Universal Pipeline keywords
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT // forward-only variant // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ _WRITE_SMOOTHNESS // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile _ LOD_FADE_CROSSFADE // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma use_dxc // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma require barycentrics // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include "Assets/Radial/Hlsl/FacePlane/Packages/com.unity.render-pipelines.universal/Shaders/LitDepthNormalsPass.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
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
            #pragma fragment UniversalFragmentMetaLit // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local_fragment _SPECULAR_SETUP // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _METALLICSPECGLOSSMAP // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _ALPHATEST_ON // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _ _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local _ _DETAIL_MULX2 _DETAIL_SCALED // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _SPECGLOSSMAP // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature EDITOR_VISUALIZATION // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // Required for SampleEmission to sample the emission; GI extraction gates emission
            // by the material's GI flags instead of the keyword.
            #define _EMISSION 1 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitMetaPass.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            ENDHLSL // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

        Pass // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Name "Universal2D" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Tags // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                "LightMode" = "Universal2D" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Render State Commands
            Blend[_SrcBlend][_DstBlend] // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            ZWrite[_ZWrite] // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Cull[_Cull] // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            HLSLPROGRAM // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma require barycentrics // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma target 4.5 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Shader Stages
            #pragma vertex vert // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma fragment frag // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local_fragment _ALPHATEST_ON // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_fragment _ _ALPHAPREMULTIPLY_ON // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/Universal2D.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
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

            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.alonecraft.omni/Runtime/Sharders/RadialObjectMotionVectors.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            ENDHLSL // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

        Pass // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Name "XRMotionVectors" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Tags { "LightMode" = "XRMotionVectors" } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            ColorMask RGB // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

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
            #pragma multi_compile _ APPLICATION_SPACE_WARP_MOTION_TRANSPARENT // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma shader_feature_local_vertex _ADD_PRECOMPUTED_VELOCITY // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #define APPLICATION_SPACE_WARP_MOTION 1 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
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
        // Universal Pipeline tag is required. If Universal render pipeline is not set in the graphics settings
        // this Subshader will fail. One can add a subshader below or fallback to Standard built-in to make this
        // material work with both Universal Render Pipeline and Builtin Unity Pipeline
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "UniversalMaterialType" = "ComplexLit"
            "IgnoreProjector" = "True"
        // } // Removed in Omni 0.1.0: Select the render pipeline and tags of the converted SubShader.
         "OmniRadial" = "True" } // Added in Omni 0.1.0: Select the render pipeline and tags of the converted SubShader.
        LOD 300

        // ------------------------------------------------------------------
        // Forward only pass.
        // Acts also as an opaque forward fallback for deferred rendering.
        Pass
        {
            // Lightmode matches the ShaderPassName set in UniversalRenderPipeline.cs. SRPDefaultUnlit and passes with
            // no LightMode tag are also rendered by Universal Render Pipeline
            Name "ForwardLit"
            Tags
            {
                "LightMode" = "UniversalForwardOnly"
            }

            // -------------------------------------
            // Render State Commands
            Blend[_SrcBlend][_DstBlend], [_SrcBlendAlpha][_DstBlendAlpha]
            ZWrite[_ZWrite]
            Cull[_Cull]
            AlphaToMask[_AlphaToMask]

            HLSLPROGRAM
            // #pragma target 2.0 // Removed in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
            #pragma target 4.5 // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.

            // -------------------------------------
            // Shader Stages
            #pragma vertex LitPassVertex
            #pragma fragment LitPassFragment

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local _NORMALMAP
            #pragma shader_feature_local _PARALLAXMAP
            #pragma shader_feature_local _RECEIVE_SHADOWS_OFF
            #pragma shader_feature_local _ _DETAIL_MULX2 _DETAIL_SCALED
            #pragma shader_feature_local_fragment _SURFACE_TYPE_TRANSPARENT
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma shader_feature_local_fragment _ _ALPHAPREMULTIPLY_ON _ALPHAMODULATE_ON
            #pragma shader_feature_local_fragment _EMISSION
            #pragma shader_feature_local_fragment _METALLICSPECGLOSSMAP
            #pragma shader_feature_local_fragment _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A
            #pragma shader_feature_local_fragment _OCCLUSIONMAP
            #pragma shader_feature_local_fragment _ _CLEARCOAT _CLEARCOATMAP
            #pragma shader_feature_local_fragment _SPECULARHIGHLIGHTS_OFF
            #pragma shader_feature_local_fragment _ENVIRONMENTREFLECTIONS_OFF
            #pragma shader_feature_local_fragment _SCREENSPACEREFLECTIONS_OFF
            #pragma shader_feature_local_fragment _SPECULAR_SETUP

            // -------------------------------------
            // Universal Pipeline keywords
#if defined(UNITY_PLATFORM_META_QUEST)
            #pragma multi_compile _ META_QUEST_LIGHTUNROLL
#endif
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _LIGHT_FALLOFF_QUADRATIC
            #pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX
            #pragma multi_compile _ _LIGHT_LAYERS
            #pragma multi_compile_fragment _ _CLUSTER_LIGHT_LOOP
#if defined(UNITY_PLATFORM_META_QUEST)
            #pragma multi_compile _ META_QUEST_ORTHO_PROJ
            #pragma multi_compile _ META_QUEST_NO_SPOTLIGHTS_LIGHT_LOOP
#endif
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile_fragment _ _SCREEN_SPACE_REFLECTION
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _SCREEN_SPACE_IRRADIANCE
            #pragma multi_compile_fragment _ _DBUFFER_MRT1 _DBUFFER_MRT2 _DBUFFER_MRT3
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile _ _EXPOSURE
            #pragma multi_compile_fragment _ _VOLUMETRIC_FOG
            #pragma multi_compile_fragment _FOG_ANALYTIC _FOG_VOLUMETRIC
            #pragma shader_feature_local_fragment _TRANSPARENT_RECEIVE_FOG
            #include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"


            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile _ LIGHTMAP_SHADOW_MIXING
            #pragma multi_compile _ SHADOWS_SHADOWMASK
            #pragma multi_compile _ DIRLIGHTMAP_COMBINED
            #pragma multi_compile _ LIGHTMAP_ON
            #pragma multi_compile_fragment _ LIGHTMAP_BICUBIC_SAMPLING
            #pragma multi_compile_fragment _ REFLECTION_PROBE_ROTATION
            #pragma multi_compile _ DYNAMICLIGHTMAP_ON
            #pragma multi_compile _ USE_LEGACY_LIGHTMAPS
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma multi_compile_fragment _ DEBUG_DISPLAY
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ProbeVolumeVariants.hlsl"

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing
            #pragma instancing_options renderinglayer
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
            // #include "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl" // Removed in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
            #include "Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl" // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
#pragma target 4.5 // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.

            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags
            {
                "LightMode" = "ShadowCaster"
            }

            // -------------------------------------
            // Render State Commands
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull[_Cull]

            HLSLPROGRAM
            #pragma target 2.0

            // -------------------------------------
            // Shader Stages
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma shader_feature_local_fragment _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile _ LOD_FADE_CROSSFADE

            // This is used during shadow map generation to differentiate between directional and punctual light shadows, as they use different formulas to apply Normal Bias
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
            // #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl" // Removed in Omni Unreleased: Keep shadow-caster coordinates consistent with radial rendering.
            #include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialShadowCasterPass.hlsl" // Added in Omni Unreleased: Keep shadow-caster coordinates consistent with radial rendering.
            ENDHLSL
        }

        Pass
        {
            // Lightmode matches the ShaderPassName set in UniversalRenderPipeline.cs. SRPDefaultUnlit and passes with
            // no LightMode tag are also rendered by Universal Render Pipeline
            //
            // Fill GBuffer data to prevent "holes", just in case someone wants to reuse GBuffer data.
            // Deferred lighting is stenciled out for ComplexLit and rendered as forward.
            Name "GBuffer"
            Tags
            {
                // "LightMode" = "UniversalGBuffer" // Removed in Omni Unreleased: Route the converted passes through the supported forward lighting path.
                "LightMode" = "OmniRadialUnsupportedGBuffer" // Added in Omni Unreleased: Route the converted passes through the supported forward lighting path.
            }

            // -------------------------------------
            // Render State Commands
            ZWrite[_ZWrite]
            ZTest LEqual
            Cull[_Cull]

            HLSLPROGRAM
            #pragma target 4.5

            // Deferred Rendering Path does not support the OpenGL-based graphics API:
            // Desktop OpenGL, OpenGL ES 3.0, WebGL 2.0.
            #pragma exclude_renderers gles3 glcore

            // -------------------------------------
            // Shader Stages
            #pragma vertex LitGBufferPassVertex
            #pragma fragment LitGBufferPassFragment

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local _NORMALMAP
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            //#pragma shader_feature_local_fragment _ALPHAPREMULTIPLY_ON
            #pragma shader_feature_local_fragment _EMISSION
            #pragma shader_feature_local_fragment _METALLICSPECGLOSSMAP
            #pragma shader_feature_local_fragment _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A
            #pragma shader_feature_local_fragment _OCCLUSIONMAP
            #pragma shader_feature_local _PARALLAXMAP
            #pragma shader_feature_local _ _DETAIL_MULX2 _DETAIL_SCALED

            #pragma shader_feature_local_fragment _SPECULARHIGHLIGHTS_OFF
            #pragma shader_feature_local_fragment _ENVIRONMENTREFLECTIONS_OFF
            #pragma shader_feature_local_fragment _SCREENSPACEREFLECTIONS_OFF
            #pragma shader_feature_local_fragment _SPECULAR_SETUP
            #pragma shader_feature_local _RECEIVE_SHADOWS_OFF

            // -------------------------------------
            // Universal Pipeline keywords
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            //#pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            //#pragma multi_compile _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _SCREEN_SPACE_REFLECTION
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _DBUFFER_MRT1 _DBUFFER_MRT2 _DBUFFER_MRT3
            #pragma multi_compile_fragment _ _RENDER_PASS_ENABLED
            #pragma multi_compile_fragment _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX
            #pragma multi_compile_fragment _ _SCREEN_SPACE_IRRADIANCE
            #pragma multi_compile _ _EXPOSURE
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile _ LIGHTMAP_SHADOW_MIXING
            #pragma multi_compile _ SHADOWS_SHADOWMASK
            #pragma multi_compile _ DIRLIGHTMAP_COMBINED
            #pragma multi_compile _ LIGHTMAP_ON
            #pragma multi_compile_fragment _ LIGHTMAP_BICUBIC_SAMPLING
            #pragma multi_compile_fragment _ REFLECTION_PROBE_ROTATION
            #pragma multi_compile _ DYNAMICLIGHTMAP_ON
            #pragma multi_compile _ USE_LEGACY_LIGHTMAPS
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ProbeVolumeVariants.hlsl"

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing
            #pragma instancing_options renderinglayer
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitGBufferPass.hlsl"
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
            Cull[_Cull]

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
            #pragma shader_feature_local _PARALLAXMAP
            #pragma shader_feature_local_fragment _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile _ LOD_FADE_CROSSFADE

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
            // #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl" // Removed in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
            #include "Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl" // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
#pragma target 4.5 // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.

            ENDHLSL
        }

        // This pass is used when drawing to a _CameraNormalsTexture texture with the forward renderer or the depthNormal prepass with the deferred renderer.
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
            Cull[_Cull]

            HLSLPROGRAM
            // #pragma target 2.0 // Removed in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
            #pragma target 4.5 // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.

            // -------------------------------------
            // Shader Stages
            #pragma vertex DepthNormalsVertex
            #pragma fragment DepthNormalsFragment

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local _NORMALMAP
            #pragma shader_feature_local _PARALLAXMAP
            #pragma shader_feature_local _ _DETAIL_MULX2 _DETAIL_SCALED
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma shader_feature_local_fragment _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A
            #pragma shader_feature_local_fragment _METALLICSPECGLOSSMAP
            #pragma shader_feature_local_fragment _SCREENSPACEREFLECTIONS_OFF

            // -------------------------------------
            // Universal Pipeline keywords
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT // forward-only variant
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"
            #pragma multi_compile _ _WRITE_SMOOTHNESS

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile _ LOD_FADE_CROSSFADE

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
            // #include "Packages/com.unity.render-pipelines.universal/Shaders/LitDepthNormalsPass.hlsl" // Removed in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
            #include "Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/LitDepthNormalsPass.hlsl" // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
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
            #pragma fragment UniversalFragmentMetaLit

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local_fragment _SPECULAR_SETUP
            #pragma shader_feature_local_fragment _METALLICSPECGLOSSMAP
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma shader_feature_local_fragment _ _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A
            #pragma shader_feature_local _ _DETAIL_MULX2 _DETAIL_SCALED
            #pragma shader_feature_local_fragment _SPECGLOSSMAP
            #pragma shader_feature EDITOR_VISUALIZATION

            // Required for SampleEmission to sample the emission; GI extraction gates emission
            // by the material's GI flags instead of the keyword.
            #define _EMISSION 1

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitMetaPass.hlsl"

            ENDHLSL
        }

        Pass
        {
            Name "Universal2D"
            Tags
            {
                "LightMode" = "Universal2D"
            }

            // -------------------------------------
            // Render State Commands
            Blend[_SrcBlend][_DstBlend]
            ZWrite[_ZWrite]
            Cull[_Cull]

            HLSLPROGRAM
            #pragma target 2.0

            // -------------------------------------
            // Shader Stages
            #pragma vertex vert
            #pragma fragment frag

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma shader_feature_local_fragment _ _ALPHAPREMULTIPLY_ON

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/Universal2D.hlsl"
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

            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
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
            ColorMask RGB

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
            #pragma multi_compile _ APPLICATION_SPACE_WARP_MOTION_TRANSPARENT
            #pragma shader_feature_local_vertex _ADD_PRECOMPUTED_VELOCITY
            #define APPLICATION_SPACE_WARP_MOTION 1

            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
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

    //////////////////////////////////////////////////////

    FallBack "Hidden/Universal Render Pipeline/Lit"
    FallBack "Hidden/Universal Render Pipeline/FallbackError"
    CustomEditor "UnityEditor.Rendering.Universal.ShaderGUI.LitShader"
}
