// Shader "Universal Render Pipeline/Nature/SpeedTree7" // Removed in Omni 0.1.0: Give the converted copy a shader name distinct from the original.
Shader "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7" // Added in Omni 0.1.0: Give the converted copy a shader name distinct from the original.
{
    Properties
    {
        _Color("Main Color", Color) = (1,1,1,1)
        _HueVariation("Hue Variation", Color) = (1.0,0.5,0.0,0.1)
        _MainTex("Base (RGB) Trans (A)", 2D) = "white" {}
        _DetailTex("Detail", 2D) = "black" {}
        _BumpMap("Normal Map", 2D) = "bump" {}
        _Cutoff("Alpha Cutoff", Range(0,1)) = 0.333
        [MaterialEnum(Off,0,Front,1,Back,2)] _Cull("Cull", Int) = 2
        [MaterialEnum(None,0,Fastest,1,Fast,2,Better,3,Best,4,Palm,5)] _WindQuality("Wind Quality", Range(0,5)) = 0
    
        [HideInInspector] _RadialGlobal_EyeRelative("_RadialGlobal_EyeRelative", Vector) = (0, 0, 0, 0) // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_EyeRelativeExponent("_RadialGlobal_EyeRelativeExponent", Float) = 0 // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_ViewRow0("_RadialGlobal_ViewRow0", Vector) = (1, 0, 0, 0) // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_ViewRow1("_RadialGlobal_ViewRow1", Vector) = (0, 1, 0, 0) // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_ViewRow2("_RadialGlobal_ViewRow2", Vector) = (0, 0, -1, 0) // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_RadialScale("_RadialGlobal_RadialScale", Float) = 1 // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_Mode("_RadialGlobal_Mode", Float) = 2 // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_LinearRadius("_RadialGlobal_LinearRadius", Float) = 10 // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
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

    SubShader
    {
        Tags
        {
            "Queue" = "Geometry"
            "IgnoreProjector" = "True"
            "RenderType" = "Opaque"
            "DisableBatching" = "LODFading"
            "RenderPipeline" = "UniversalPipeline"
            "UniversalMaterialType" = "SimpleLit"
        // } // Removed in Omni 0.1.0: Select the render pipeline and tags of the converted SubShader.
         "OmniRadial" = "True" } // Added in Omni 0.1.0: Select the render pipeline and tags of the converted SubShader.
        LOD 400
        Cull [_Cull]

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            AlphaToMask On

            HLSLPROGRAM

            #pragma vertex SpeedTree7Vert
            #pragma fragment SpeedTree7Frag

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile LOD_FADE_PERCENTAGE
            #pragma multi_compile_fragment _ DEBUG_DISPLAY
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile _ _LIGHT_LAYERS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX
            #include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ProbeVolumeVariants.hlsl"

            #pragma multi_compile_instancing
            #pragma instancing_options renderinglayer assumeuniformscaling maxcount:50

            #pragma shader_feature_local GEOM_TYPE_BRANCH GEOM_TYPE_BRANCH_DETAIL GEOM_TYPE_FROND GEOM_TYPE_LEAF GEOM_TYPE_MESH
            #pragma shader_feature_local EFFECT_BUMP
            #pragma shader_feature_local EFFECT_HUE_VARIATION

            #define ENABLE_WIND
            #define VERTEX_COLOR

            #if USE_DYNAMIC_BRANCH_FOG_KEYWORD && SHADER_API_VULKAN && SHADER_API_MOBILE
            #define SKIP_SHADOWS_LIGHT_INDEX_CHECK 1
            #endif

            // #include "SpeedTree7Input.hlsl" // Removed in Omni 0.1.0: Resolve includes from the converted asset's location.
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7Input.hlsl" // Added in Omni 0.1.0: Resolve includes from the converted asset's location.
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
#include "Packages/com.omni.rendering/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
            // #include "SpeedTree7Passes.hlsl" // Removed in Omni 0.1.0: Resolve includes from the converted asset's location.
            #include "Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7Passes.hlsl" // Added in Omni 0.1.0: Resolve includes from the converted asset's location.

            ENDHLSL
        }

        Pass
        {
            Name "SceneSelectionPass"
            Tags{"LightMode" = "SceneSelectionPass"}

            HLSLPROGRAM

            #pragma vertex SpeedTree7VertDepth
            #pragma fragment SpeedTree7FragDepth

            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling maxcount:50

            #pragma shader_feature_local GEOM_TYPE_BRANCH GEOM_TYPE_BRANCH_DETAIL GEOM_TYPE_FROND GEOM_TYPE_LEAF GEOM_TYPE_MESH

            #define ENABLE_WIND
            #define DEPTH_ONLY
            #define SCENESELECTIONPASS

            // #include "SpeedTree7Input.hlsl" // Removed in Omni 0.1.0: Resolve includes from the converted asset's location.
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7Input.hlsl" // Added in Omni 0.1.0: Resolve includes from the converted asset's location.
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
#include "Packages/com.omni.rendering/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
            // #include "SpeedTree7Passes.hlsl" // Removed in Omni 0.1.0: Resolve includes from the converted asset's location.
            #include "Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7Passes.hlsl" // Added in Omni 0.1.0: Resolve includes from the converted asset's location.
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags{"LightMode" = "ShadowCaster"}

            ColorMask 0

            HLSLPROGRAM

            #pragma vertex SpeedTree7VertDepth
            #pragma fragment SpeedTree7FragDepth

            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma multi_compile_vertex LOD_FADE_PERCENTAGE

            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling maxcount:50

            #pragma shader_feature_local GEOM_TYPE_BRANCH GEOM_TYPE_BRANCH_DETAIL GEOM_TYPE_FROND GEOM_TYPE_LEAF GEOM_TYPE_MESH

            #define ENABLE_WIND
            #define DEPTH_ONLY
            #define SHADOW_CASTER

            // -------------------------------------
            // Universal Pipeline keywords

            // This is used during shadow map generation to differentiate between directional and punctual light shadows, as they use different formulas to apply Normal Bias
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            // #include "SpeedTree7Input.hlsl" // Removed in Omni 0.1.0: Resolve includes from the converted asset's location.
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7Input.hlsl" // Added in Omni 0.1.0: Resolve includes from the converted asset's location.
#include "Packages/com.omni.rendering/Runtime/Sharders/RadialShadowCasterHooks.hlsl" // Added in Omni Unreleased: Keep shadow-caster coordinates consistent with radial rendering.
            // #include "SpeedTree7Passes.hlsl" // Removed in Omni 0.1.0: Resolve includes from the converted asset's location.
            #include "Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7Passes.hlsl" // Added in Omni 0.1.0: Resolve includes from the converted asset's location.
            ENDHLSL
        }

        Pass
        {
            Name "GBuffer"
            // Tags{"LightMode" = "UniversalGBuffer"} // Removed in Omni Unreleased: Route the converted passes through the supported forward lighting path.
            Tags{"LightMode" = "OmniRadialUnsupportedGBuffer"} // Added in Omni Unreleased: Route the converted passes through the supported forward lighting path.

            HLSLPROGRAM
            #pragma target 4.5

            // Deferred Rendering Path does not support the OpenGL-based graphics API:
            // Desktop OpenGL, OpenGL ES 3.0, WebGL 2.0.
            #pragma exclude_renderers gles3 glcore

            #pragma vertex SpeedTree7Vert
            #pragma fragment SpeedTree7Frag

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            //#pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            //#pragma multi_compile _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma multi_compile LOD_FADE_PERCENTAGE
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #pragma multi_compile_fragment _ _RENDER_PASS_ENABLED
            #pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ProbeVolumeVariants.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"

            #pragma multi_compile_instancing
            #pragma instancing_options renderinglayer assumeuniformscaling maxcount:50

            #pragma shader_feature_local GEOM_TYPE_BRANCH GEOM_TYPE_BRANCH_DETAIL GEOM_TYPE_FROND GEOM_TYPE_LEAF GEOM_TYPE_MESH
            #pragma shader_feature_local EFFECT_BUMP
            #pragma shader_feature_local EFFECT_HUE_VARIATION

            #define ENABLE_WIND
            #define VERTEX_COLOR
            #define GBUFFER

            // #include "SpeedTree7Input.hlsl" // Removed in Omni 0.1.0: Resolve includes from the converted asset's location.
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7Input.hlsl" // Added in Omni 0.1.0: Resolve includes from the converted asset's location.
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
#include "Packages/com.omni.rendering/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
            // #include "SpeedTree7Passes.hlsl" // Removed in Omni 0.1.0: Resolve includes from the converted asset's location.
            #include "Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7Passes.hlsl" // Added in Omni 0.1.0: Resolve includes from the converted asset's location.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/GBufferOutputFormat.hlsl"

            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags{"LightMode" = "DepthOnly"}

            ColorMask R

            HLSLPROGRAM

            #pragma vertex SpeedTree7VertDepth
            #pragma fragment SpeedTree7FragDepth

            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma multi_compile_vertex LOD_FADE_PERCENTAGE

            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling maxcount:50

            #pragma shader_feature_local GEOM_TYPE_BRANCH GEOM_TYPE_BRANCH_DETAIL GEOM_TYPE_FROND GEOM_TYPE_LEAF GEOM_TYPE_MESH

            #define ENABLE_WIND
            #define DEPTH_ONLY

            // #include "SpeedTree7Input.hlsl" // Removed in Omni 0.1.0: Resolve includes from the converted asset's location.
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7Input.hlsl" // Added in Omni 0.1.0: Resolve includes from the converted asset's location.
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
#include "Packages/com.omni.rendering/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
            // #include "SpeedTree7Passes.hlsl" // Removed in Omni 0.1.0: Resolve includes from the converted asset's location.
            #include "Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7Passes.hlsl" // Added in Omni 0.1.0: Resolve includes from the converted asset's location.

            ENDHLSL
        }

        // This pass is used when drawing to a _CameraNormalsTexture texture
        Pass
        {
            Name "DepthNormals"
            Tags{"LightMode" = "DepthNormals"}

            HLSLPROGRAM
            #pragma vertex SpeedTree7VertDepthNormal
            #pragma fragment SpeedTree7FragDepthNormal

            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma multi_compile_vertex LOD_FADE_PERCENTAGE
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT

            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling maxcount:50

            #pragma shader_feature_local GEOM_TYPE_BRANCH GEOM_TYPE_BRANCH_DETAIL GEOM_TYPE_FROND GEOM_TYPE_LEAF GEOM_TYPE_MESH
            #pragma shader_feature_local EFFECT_BUMP

            #define ENABLE_WIND

            // #include "SpeedTree7Input.hlsl" // Removed in Omni 0.1.0: Resolve includes from the converted asset's location.
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7Input.hlsl" // Added in Omni 0.1.0: Resolve includes from the converted asset's location.
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
#include "Packages/com.omni.rendering/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
            // #include "SpeedTree7Passes.hlsl" // Removed in Omni 0.1.0: Resolve includes from the converted asset's location.
            #include "Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7Passes.hlsl" // Added in Omni 0.1.0: Resolve includes from the converted asset's location.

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
            #include "Packages/com.omni.rendering/Runtime/Sharders/RadialInject.hlsl" // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #include "Packages/com.omni.rendering/Runtime/Sharders/RadialPickingPass.hlsl" // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            ENDHLSL // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
        } // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
    }

    Dependency "BillboardShader" = "Universal Render Pipeline/Nature/SpeedTree7 Billboard"
    FallBack "Hidden/Universal Render Pipeline/FallbackError"
    CustomEditor "SpeedTreeMaterialInspector"
}
