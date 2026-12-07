// Shader "Hidden/Universal Render Pipeline/Terrain/Lit (Base Pass)" // Removed in Omni 0.1.0: Give the converted copy a shader name distinct from the original.
Shader "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitBase" // Added in Omni 0.1.0: Give the converted copy a shader name distinct from the original.
{
    Properties
    {
        [MainColor] _BaseColor("Color", Color) = (1,1,1,1)
        _MainTex("Albedo(RGB), Smoothness(A)", 2D) = "white" {}
        _MetallicTex ("Metallic (R)", 2D) = "black" {}
        [HideInInspector] _TerrainHolesTexture("Holes Map (RGB)", 2D) = "white" {}
    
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

    HLSLINCLUDE

    #pragma multi_compile_fragment __ _ALPHATEST_ON

    ENDHLSL

    SubShader
    {
        // Tags { "Queue" = "Geometry-100" "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "UniversalMaterialType" = "Lit" "IgnoreProjector" = "True"} // Removed in Omni 0.1.0: Select the render pipeline and tags of the converted SubShader.
        Tags { "Queue" = "Geometry-100" "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "UniversalMaterialType" = "Lit" "IgnoreProjector" = "True" "OmniRadial" = "True" } // Added in Omni 0.1.0: Select the render pipeline and tags of the converted SubShader.
        LOD 200

        // ------------------------------------------------------------------
        //  Forward pass. Shades all light in a single pass. GI + emission + Fog
        Pass
        {
            Name "ForwardLit"
            // Lightmode matches the ShaderPassName set in UniversalPipeline.cs. SRPDefaultUnlit and passes with
            // no LightMode tag are also rendered by Universal Pipeline
            Tags{"LightMode" = "UniversalForward"}

            HLSLPROGRAM
            // #pragma target 2.0 // Removed in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
            #pragma target 4.5 // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.

            // -------------------------------------
            // Material Keywords
            #define _METALLICSPECGLOSSMAP 1
            #define _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A 1

            // -------------------------------------
            // Universal Pipeline keywords
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ LIGHTMAP_SHADOW_MIXING
            #pragma multi_compile _ SHADOWS_SHADOWMASK
            #pragma multi_compile _ _LIGHT_LAYERS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
#if defined(UNITY_PLATFORM_META_QUEST)
            #pragma multi_compile _ META_QUEST_ORTHO_PROJ
            #pragma multi_compile _ META_QUEST_NO_SPOTLIGHTS_LIGHT_LOOP
#endif
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile_fragment _ _SCREEN_SPACE_REFLECTION
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile_fragment _ _DBUFFER_MRT1 _DBUFFER_MRT2 _DBUFFER_MRT3
            #include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile _ DIRLIGHTMAP_COMBINED
            #pragma multi_compile _ LIGHTMAP_ON
            #pragma multi_compile_fragment _ LIGHTMAP_BICUBIC_SAMPLING
            #pragma multi_compile_fragment _ REFLECTION_PROBE_ROTATION
            #pragma multi_compile _ DYNAMICLIGHTMAP_ON
            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nomatrices nolightprobe nolightmap
            #pragma multi_compile_fragment _ DEBUG_DISPLAY

            #pragma vertex SplatmapVert
            #pragma fragment SplatmapFragment

            #pragma shader_feature_local _NORMALMAP
            // Sample normal in pixel shader when doing instancing
            #pragma shader_feature_local _TERRAIN_INSTANCED_PERPIXEL_NORMAL
            #define TERRAIN_SPLAT_BASEPASS 1

            #if USE_DYNAMIC_BRANCH_FOG_KEYWORD && SHADER_API_VULKAN && SHADER_API_MOBILE
            #define SKIP_SHADOWS_LIGHT_INDEX_CHECK 1
            #endif

            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitInput.hlsl"
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
#include "Packages/com.omni.rendering/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
            // #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitPasses.hlsl" // Removed in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
            #include "Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitPasses.hlsl" // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
#pragma target 4.5 // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.

            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags{"LightMode" = "ShadowCaster"}

            ZWrite On
            ColorMask 0

            HLSLPROGRAM
            // #pragma target 2.0 // Removed in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
            #pragma target 4.5 // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.

            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nomatrices nolightprobe nolightmap

            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment

            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitInput.hlsl"
            // #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitPasses.hlsl" // Removed in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
            #include "Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitPasses.hlsl" // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
#pragma target 4.5 // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.

            ENDHLSL
        }

        // ------------------------------------------------------------------
        //  GBuffer pass. Does GI + emission. All additional lights are done deferred as well as fog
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

            // -------------------------------------
            // Material Keywords
            #define _METALLICSPECGLOSSMAP 1
            #define _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A 1

            // -------------------------------------
            // Universal Pipeline keywords
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            //#pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            //#pragma multi_compile _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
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
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #pragma multi_compile_fragment _ _RENDER_PASS_ENABLED
            #pragma multi_compile_fragment _ _DBUFFER_MRT1 _DBUFFER_MRT2 _DBUFFER_MRT3

            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nomatrices nolightprobe nolightmap

            #pragma vertex SplatmapVert
            #pragma fragment SplatmapFragment

            #pragma shader_feature_local _NORMALMAP
            // Sample normal in pixel shader when doing instancing
            #pragma shader_feature_local _TERRAIN_INSTANCED_PERPIXEL_NORMAL
            #define TERRAIN_SPLAT_BASEPASS 1
            #define TERRAIN_GBUFFER 1

            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitInput.hlsl"
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
#include "Packages/com.omni.rendering/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
            // #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitPasses.hlsl" // Removed in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
            #include "Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitPasses.hlsl" // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
#pragma target 4.5 // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.

            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/GBufferOutputFormat.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags{"LightMode" = "DepthOnly"}

            ZWrite On
            ColorMask R

            HLSLPROGRAM
            // #pragma target 2.0 // Removed in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
            #pragma target 4.5 // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.

            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment

            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nomatrices nolightprobe nolightmap

            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitInput.hlsl"
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
#include "Packages/com.omni.rendering/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
            // #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitPasses.hlsl" // Removed in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
            #include "Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitPasses.hlsl" // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
#pragma target 4.5 // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.

            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags{"LightMode" = "DepthNormals"}

            ZWrite On

            HLSLPROGRAM
            // #pragma target 2.0 // Removed in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
            #pragma target 4.5 // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.

            #pragma vertex DepthNormalOnlyVertex
            #pragma fragment DepthNormalOnlyFragment

            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nomatrices nolightprobe nolightmap
            #pragma shader_feature_local _NORMALMAP
            #pragma multi_compile _ _WRITE_SMOOTHNESS
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT

            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitInput.hlsl"
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
#include "Packages/com.omni.rendering/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
            // #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitDepthNormalsPass.hlsl" // Removed in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
            #include "Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitDepthNormalsPass.hlsl" // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
#pragma target 4.5 // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.

            ENDHLSL
        }

        // This pass it not used during regular rendering, only for lightmap baking.
        Pass
        {
            Name "Meta"
            Tags{"LightMode" = "Meta"}

            Cull Off

            HLSLPROGRAM
            #pragma vertex TerrainVertexMeta
            #pragma fragment TerrainFragmentMeta

            #pragma shader_feature EDITOR_VISUALIZATION
            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nomatrices nolightprobe nolightmap
            #define _METALLICSPECGLOSSMAP 1
            #define _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A 1

            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitMetaPass.hlsl"

            ENDHLSL
        }

        // UsePass "Hidden/Nature/Terrain/Utilities/PICKING" // Removed in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
        // UsePass "Universal Render Pipeline/Terrain/Lit/SceneSelectionPass" // Removed in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
        Pass // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
        { // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            Name "ScenePickingPass" // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            Tags { "LightMode" = "Picking" } // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            ZWrite On // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            ZTest LEqual // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            Cull Off // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.

            HLSLPROGRAM // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            #pragma target 2.0 // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            #pragma vertex OmniTerrainPickingVert // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            #pragma fragment OmniTerrainPickingPickFrag // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl" // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            #include "Packages/com.omni.rendering/Runtime/Sharders/RadialInject.hlsl" // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitInput.hlsl" // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.

            float4 _SelectionID; // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.

            struct OmniTerrainPickingAttributes // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            { // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
                float4 positionOS : POSITION; // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
                float2 texcoord : TEXCOORD0; // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            }; // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.

            struct OmniTerrainPickingVaryings // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            { // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
                float4 positionCS : SV_POSITION; // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
                float2 uv : TEXCOORD0; // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            }; // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.

            OmniTerrainPickingVaryings OmniTerrainPickingVert(OmniTerrainPickingAttributes input) // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            { // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
                OmniTerrainPickingVaryings output = (OmniTerrainPickingVaryings)0; // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
                output.positionCS = OmniRadialUsesLogicalTransform() // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
                    ? OmniRadialCameraRelativeToHClip( // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
                        OmniRadialObjectToCameraRelative(input.positionOS.xyz)) // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
                    : TransformObjectToHClip(input.positionOS.xyz); // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
                output.uv = input.texcoord; // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
                return output; // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            } // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.

            half4 OmniTerrainPickingPickFrag(OmniTerrainPickingVaryings input) : SV_Target // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            { // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            #ifdef _ALPHATEST_ON // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
                ClipHoles(input.uv); // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            #endif // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
                return _SelectionID; // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            } // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            ENDHLSL // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
        } // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
        Pass // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
        { // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            Name "SceneSelectionPass" // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            Tags { "LightMode" = "SceneSelectionPass" } // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.

            HLSLPROGRAM // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            #pragma target 4.5 // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.

            #pragma vertex DepthOnlyVertex // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            #pragma fragment DepthOnlyFragment // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.

            #pragma multi_compile_instancing // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            #pragma instancing_options assumeuniformscaling nomatrices nolightprobe nolightmap // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.

            #define SCENESELECTIONPASS // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitInput.hlsl" // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
#include "Packages/com.omni.rendering/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
            #include "Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitPasses.hlsl" // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
#pragma target 4.5 // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.

            ENDHLSL // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
        } // Added in Omni Unreleased: Inline the picking and selection passes to avoid a terrain dependency cycle.
    }
    FallBack "Hidden/Universal Render Pipeline/FallbackError"
    //CustomEditor "LitShaderGUI"
}
