// Shader "Hidden/TerrainEngine/Details/UniversalPipeline/Vertexlit" // Removed in Omni 0.1.0: Give the converted copy a shader name distinct from the original.
Shader "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainDetailLit" // Added in Omni 0.1.0: Give the converted copy a shader name distinct from the original.
{
    Properties
    {
        _MainTex ("Main Texture", 2D) = "white" {  }
    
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
        Tags { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        "OmniRadialDepth" = "FacePlane" "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "UniversalMaterialType" = "Unlit" "IgnoreProjector" = "True" "OmniRadial" = "True" } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        LOD 100 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

        ZWrite On // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

        // Lightmapped
        Pass // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Name "TerrainDetailVertex" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Tags { "LightMode" = "UniversalForward" } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            HLSLPROGRAM // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma require barycentrics // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma target 4.5 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Universal Pipeline keywords
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_vertex _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ _LIGHT_FALLOFF_QUADRATIC // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ LIGHTMAP_SHADOW_MIXING // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ SHADOWS_SHADOWMASK // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _SCREEN_SPACE_IRRADIANCE // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _LIGHT_COOKIES // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _VOLUMETRIC_FOG // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_vertex _ _CLUSTER_LIGHT_LOOP // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ _EXPOSURE // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile _ DIRLIGHTMAP_COMBINED // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ LIGHTMAP_ON // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ LIGHTMAP_BICUBIC_SAMPLING // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ REFLECTION_PROBE_ROTATION // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ProbeVolumeVariants.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ DEBUG_DISPLAY // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            #pragma vertex TerrainLitVertex // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma fragment TerrainLitForwardFragment // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            #if USE_DYNAMIC_BRANCH_FOG_KEYWORD && SHADER_API_VULKAN && SHADER_API_MOBILE // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #define SKIP_SHADOWS_LIGHT_INDEX_CHECK 1 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #endif // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainDetailLitInput.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include "Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainDetailLitPasses.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            ENDHLSL // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

        // GBuffer
        Pass // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Name "TerrainDetailVertex - GBuffer" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Tags{"LightMode" = "OmniRadialUnsupportedGBuffer"} // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            HLSLPROGRAM // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma require barycentrics // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma target 4.5 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma vertex Vert // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma fragment Frag // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Universal Pipeline keywords
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX //_ADDITIONAL_LIGHTS // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            //#pragma multi_compile _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ _EXPOSURE // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile _ DIRLIGHTMAP_COMBINED // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile _ LIGHTMAP_ON // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ LIGHTMAP_BICUBIC_SAMPLING // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ REFLECTION_PROBE_ROTATION // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ProbeVolumeVariants.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma multi_compile_fragment _ _RENDER_PASS_ENABLED // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/GBufferOutput.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/GBufferOutputFormat.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/SurfaceType.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/ReceiveShadows.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            TEXTURE2D(_MainTex);       SAMPLER(sampler_MainTex); // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            float4 _MainTex_ST; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            struct Attributes // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                float4  PositionOS  : POSITION; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                float2  UV0         : TEXCOORD0; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                float2  UV1         : TEXCOORD1; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                half3   NormalOS    : NORMAL; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                half4   Color       : COLOR; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                UNITY_VERTEX_INPUT_INSTANCE_ID // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            }; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            struct Varyings // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                float2  UV01            : TEXCOORD0; // UV0 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #if USE_LIGHTMAP_UV_INTERPOLATOR // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                float2  staticLightmapUV : LIGHTMAPUV; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #endif // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #if USE_VERTEX_SH_INTERPOLATOR // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                half3   vertexSH        : VERTEXSH; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #endif // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                half4   Color           : TEXCOORD2; // Vertex Color // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                URP_LIGHT_ACCUM3 VertexLighting : TEXCOORD3; // Vertex Lighting // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                float4  ShadowCoords    : TEXCOORD4; // Shadow UVs // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                half3   NormalWS        : TEXCOORD5; // World Space Normal // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                float3  PositionWS      : TEXCOORD6; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #ifdef USE_APV_PROBE_OCCLUSION // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                float4  probeOcclusion  : PROBEOCCLUSION; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #endif // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                float4  PositionCS      : SV_POSITION; // Clip Position // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

                UNITY_VERTEX_INPUT_INSTANCE_ID // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                UNITY_VERTEX_OUTPUT_STEREO // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            }; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            Varyings Vert(Attributes input) // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                Varyings output = (Varyings)0; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

                UNITY_SETUP_INSTANCE_ID(input); // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                UNITY_TRANSFER_INSTANCE_ID(input, output); // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output); // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

                // Vertex attributes
                output.UV01 = TRANSFORM_TEX(input.UV0, _MainTex); // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #if USE_LIGHTMAP_UV_INTERPOLATOR // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                output.staticLightmapUV = LightmapAvailable() ? TransformLightmapUV(input.UV1.xy, unity_LightmapST) : float2(0, 0); // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #endif // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                VertexPositionInputs vertexInput = GetVertexPositionInputs(input.PositionOS.xyz); // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                output.Color = input.Color; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                output.PositionCS = vertexInput.positionCS; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

                // Shadow Coords
                output.ShadowCoords = GetShadowCoord(vertexInput, IsSurfaceTypeTransparent()); // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

                // Vertex Lighting
                output.NormalWS = TransformObjectToWorldNormal(input.NormalOS).xyz; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            #if USE_VERTEX_SH_INTERPOLATOR // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                if (!LightmapAvailable()) // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                    #ifdef USE_APV_PROBE_OCCLUSION // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                    output.vertexSH = SampleProbeSHVertex(vertexInput.positionWS, output.NormalWS.xyz, GetWorldSpaceNormalizeViewDir(vertexInput.positionWS), output.probeOcclusion); // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                    #else // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                    output.vertexSH = SampleProbeSHVertex(vertexInput.positionWS, output.NormalWS.xyz, GetWorldSpaceNormalizeViewDir(vertexInput.positionWS)); // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                    #endif // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                else // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                    output.vertexSH = half3(0, 0, 0); // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #endif // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

                Light mainLight = GetMainLight(); // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                half3 attenuatedLightColor = mainLight.color * mainLight.distanceAttenuation; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                URP_LIGHT_ACCUM3 diffuseColor = LightingLambert(attenuatedLightColor, mainLight.direction, output.NormalWS); // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #ifdef _ADDITIONAL_LIGHTS // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                int pixelLightCount = GetAdditionalLightsCount(); // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                for (int i = 0; i < pixelLightCount; ++i) // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                    Light light = GetAdditionalLight(i, vertexInput.positionWS); // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                    half3 attenuatedLightColor = light.color * light.distanceAttenuation; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                    diffuseColor += LightingLambert(attenuatedLightColor, light.direction, output.NormalWS); // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #endif // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                output.VertexLighting = diffuseColor; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

                output.PositionWS = vertexInput.positionWS; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

                return output; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            GBufferFragOutput Frag(Varyings input) // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                UNITY_SETUP_INSTANCE_ID(input); // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input); // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

                float preExposureMultiplier = GetPreExposureMultiplier(); // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                GIParams giParams = (GIParams)0; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                #if USE_LIGHTMAP_UV_INTERPOLATOR // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                giParams.staticLightmapUV = input.staticLightmapUV; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                #endif // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                #if USE_VERTEX_SH_INTERPOLATOR // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                giParams.vertexSH = input.vertexSH; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                #endif // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                #ifdef USE_APV_PROBE_OCCLUSION // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                giParams.vertexProbeOcclusion = input.probeOcclusion; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                #endif // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                giParams.positionWS = input.PositionWS; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                giParams.normalWS = input.NormalWS.xyz; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                giParams.viewDirWS = GetWorldSpaceNormalizeViewDir(input.PositionWS); // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                giParams.positionSS = input.PositionCS.xy; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                URP_LIGHT_ACCUM3 bakedGI; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                half4 shadowMask; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                InitializeBakedGI(giParams, bakedGI, shadowMask); // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

                half realtimeShadow = ReceiveShadows() ? SampleMainLightRealtimeShadow(input.ShadowCoords, IsSurfaceTypeTransparent()) : half(1.0); // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                URP_LIGHT_ACCUM3 lighting = input.VertexLighting * realtimeShadow + bakedGI; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

                half4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.UV01); // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                URP_LIGHT_ACCUM4 color = 1.0; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                color.rgb = input.Color.rgb * tex.rgb * lighting; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

                SurfaceData surfaceData = (SurfaceData)0; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                surfaceData.alpha = 1.0; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                surfaceData.occlusion = 1.0; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

                InputData inputData = (InputData)0; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                inputData.preExposureMultiplier = preExposureMultiplier; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                inputData.normalWS = input.NormalWS; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                inputData.positionCS = input.PositionCS; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
                inputData.shadowMask = shadowMask; // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

                return PackGBuffersSurfaceData(surfaceData, inputData, ClampExposed(inputData.preExposureMultiplier * color.rgb), ReceiveShadows()); // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            ENDHLSL // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

        Pass // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Name "DepthOnly" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Tags{"LightMode" = "DepthOnly"} // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            ZWrite On // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            ColorMask R // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            HLSLPROGRAM // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma target 4.5 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            #pragma vertex DepthOnlyVertex // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma fragment DepthOnlyFragment // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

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
            Name "DepthNormals" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Tags{"LightMode" = "DepthNormals"} // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            ZWrite On // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            HLSLPROGRAM // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma require barycentrics // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma target 4.5 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma vertex DepthNormalOnlyVertex // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma fragment DepthNormalOnlyFragment // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitInput.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include "Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitDepthNormalsPass.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
#pragma target 4.5 // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            ENDHLSL // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

        Pass // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
        { // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Name "Meta" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            Tags{ "LightMode" = "Meta" } // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            Cull Off // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            HLSLPROGRAM // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma require barycentrics // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma vertex UniversalVertexMeta // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #pragma fragment UniversalFragmentMetaSimple // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            #pragma shader_feature_local_fragment _SPECGLOSSMAP // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.

            #include "Packages/com.unity.render-pipelines.universal/Shaders/SimpleLitInput.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
            #include "Packages/com.unity.render-pipelines.universal/Shaders/SimpleLitMetaPass.hlsl" // Added in Omni Unreleased: Supply the Face Plane depth path before the interpolation fallback.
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
        // Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "UniversalMaterialType" = "Unlit" "IgnoreProjector" = "True"} // Removed in Omni 0.1.0: Select the render pipeline and tags of the converted SubShader.
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "UniversalMaterialType" = "Unlit" "IgnoreProjector" = "True" "OmniRadial" = "True" } // Added in Omni 0.1.0: Select the render pipeline and tags of the converted SubShader.
        LOD 100

        ZWrite On

        // Lightmapped
        Pass
        {
            Name "TerrainDetailVertex"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 2.0

            // -------------------------------------
            // Universal Pipeline keywords
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_vertex _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _LIGHT_FALLOFF_QUADRATIC
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile _ LIGHTMAP_SHADOW_MIXING
            #pragma multi_compile _ SHADOWS_SHADOWMASK
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _SCREEN_SPACE_IRRADIANCE
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile_fragment _ _VOLUMETRIC_FOG
            #pragma multi_compile_vertex _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _EXPOSURE
            #include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile _ DIRLIGHTMAP_COMBINED
            #pragma multi_compile _ LIGHTMAP_ON
            #pragma multi_compile_fragment _ LIGHTMAP_BICUBIC_SAMPLING
            #pragma multi_compile_fragment _ REFLECTION_PROBE_ROTATION
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ProbeVolumeVariants.hlsl"
            #pragma multi_compile _ DEBUG_DISPLAY

            #pragma vertex TerrainLitVertex
            #pragma fragment TerrainLitForwardFragment

            #if USE_DYNAMIC_BRANCH_FOG_KEYWORD && SHADER_API_VULKAN && SHADER_API_MOBILE
            #define SKIP_SHADOWS_LIGHT_INDEX_CHECK 1
            #endif

            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainDetailLitInput.hlsl"
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
            #include "Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainDetailLitPasses.hlsl"
            ENDHLSL
        }

        // GBuffer
        Pass
        {
            Name "TerrainDetailVertex - GBuffer"
            // Tags{"LightMode" = "UniversalGBuffer"} // Removed in Omni Unreleased: Route the converted passes through the supported forward lighting path.
            Tags{"LightMode" = "OmniRadialUnsupportedGBuffer"} // Added in Omni Unreleased: Route the converted passes through the supported forward lighting path.

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex Vert
            #pragma fragment Frag

            // -------------------------------------
            // Universal Pipeline keywords
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX //_ADDITIONAL_LIGHTS
            //#pragma multi_compile _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile _ _EXPOSURE

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile _ DIRLIGHTMAP_COMBINED
            #pragma multi_compile _ LIGHTMAP_ON
            #pragma multi_compile_fragment _ LIGHTMAP_BICUBIC_SAMPLING
            #pragma multi_compile_fragment _ REFLECTION_PROBE_ROTATION
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ProbeVolumeVariants.hlsl"
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #pragma multi_compile_fragment _ _RENDER_PASS_ENABLED
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/GBufferOutput.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/GBufferOutputFormat.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/SurfaceType.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/ReceiveShadows.hlsl"

            TEXTURE2D(_MainTex);       SAMPLER(sampler_MainTex);
            float4 _MainTex_ST;

            struct Attributes
            {
                float4  PositionOS  : POSITION;
                float2  UV0         : TEXCOORD0;
                float2  UV1         : TEXCOORD1;
                half3   NormalOS    : NORMAL;
                half4   Color       : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float2  UV01            : TEXCOORD0; // UV0
            #if USE_LIGHTMAP_UV_INTERPOLATOR
                float2  staticLightmapUV : LIGHTMAPUV;
            #endif
            #if USE_VERTEX_SH_INTERPOLATOR
                half3   vertexSH        : VERTEXSH;
            #endif
                half4   Color           : TEXCOORD2; // Vertex Color
                URP_LIGHT_ACCUM3 VertexLighting : TEXCOORD3; // Vertex Lighting
                float4  ShadowCoords    : TEXCOORD4; // Shadow UVs
                half3   NormalWS        : TEXCOORD5; // World Space Normal
                float3  PositionWS      : TEXCOORD6;
            #ifdef USE_APV_PROBE_OCCLUSION
                float4  probeOcclusion  : PROBEOCCLUSION;
            #endif
                float4  PositionCS      : SV_POSITION; // Clip Position

                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;

                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                // Vertex attributes
                output.UV01 = TRANSFORM_TEX(input.UV0, _MainTex);
            #if USE_LIGHTMAP_UV_INTERPOLATOR
                output.staticLightmapUV = LightmapAvailable() ? TransformLightmapUV(input.UV1.xy, unity_LightmapST) : float2(0, 0);
            #endif
                VertexPositionInputs vertexInput = GetVertexPositionInputs(input.PositionOS.xyz);
                output.Color = input.Color;
                output.PositionCS = vertexInput.positionCS;

                // Shadow Coords
                output.ShadowCoords = GetShadowCoord(vertexInput, IsSurfaceTypeTransparent());

                // Vertex Lighting
                output.NormalWS = TransformObjectToWorldNormal(input.NormalOS).xyz;

            #if USE_VERTEX_SH_INTERPOLATOR
                if (!LightmapAvailable())
                {
                    #ifdef USE_APV_PROBE_OCCLUSION
                    output.vertexSH = SampleProbeSHVertex(vertexInput.positionWS, output.NormalWS.xyz, GetWorldSpaceNormalizeViewDir(vertexInput.positionWS), output.probeOcclusion);
                    #else
                    output.vertexSH = SampleProbeSHVertex(vertexInput.positionWS, output.NormalWS.xyz, GetWorldSpaceNormalizeViewDir(vertexInput.positionWS));
                    #endif
                }
                else
                {
                    output.vertexSH = half3(0, 0, 0);
                }
            #endif

                Light mainLight = GetMainLight();
                half3 attenuatedLightColor = mainLight.color * mainLight.distanceAttenuation;
                URP_LIGHT_ACCUM3 diffuseColor = LightingLambert(attenuatedLightColor, mainLight.direction, output.NormalWS);
            #ifdef _ADDITIONAL_LIGHTS
                int pixelLightCount = GetAdditionalLightsCount();
                for (int i = 0; i < pixelLightCount; ++i)
                {
                    Light light = GetAdditionalLight(i, vertexInput.positionWS);
                    half3 attenuatedLightColor = light.color * light.distanceAttenuation;
                    diffuseColor += LightingLambert(attenuatedLightColor, light.direction, output.NormalWS);
                }
            #endif
                output.VertexLighting = diffuseColor;

                output.PositionWS = vertexInput.positionWS;

                return output;
            }

            GBufferFragOutput Frag(Varyings input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float preExposureMultiplier = GetPreExposureMultiplier();
                GIParams giParams = (GIParams)0;
                #if USE_LIGHTMAP_UV_INTERPOLATOR
                giParams.staticLightmapUV = input.staticLightmapUV;
                #endif
                #if USE_VERTEX_SH_INTERPOLATOR
                giParams.vertexSH = input.vertexSH;
                #endif
                #ifdef USE_APV_PROBE_OCCLUSION
                giParams.vertexProbeOcclusion = input.probeOcclusion;
                #endif
                giParams.positionWS = input.PositionWS;
                giParams.normalWS = input.NormalWS.xyz;
                giParams.viewDirWS = GetWorldSpaceNormalizeViewDir(input.PositionWS);
                giParams.positionSS = input.PositionCS.xy;
                URP_LIGHT_ACCUM3 bakedGI;
                half4 shadowMask;
                InitializeBakedGI(giParams, bakedGI, shadowMask);

                half realtimeShadow = ReceiveShadows() ? SampleMainLightRealtimeShadow(input.ShadowCoords, IsSurfaceTypeTransparent()) : half(1.0);
                URP_LIGHT_ACCUM3 lighting = input.VertexLighting * realtimeShadow + bakedGI;

                half4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.UV01);
                URP_LIGHT_ACCUM4 color = 1.0;
                color.rgb = input.Color.rgb * tex.rgb * lighting;

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.alpha = 1.0;
                surfaceData.occlusion = 1.0;

                InputData inputData = (InputData)0;
                inputData.preExposureMultiplier = preExposureMultiplier;
                inputData.normalWS = input.NormalWS;
                inputData.positionCS = input.PositionCS;
                inputData.shadowMask = shadowMask;

                return PackGBuffersSurfaceData(surfaceData, inputData, ClampExposed(inputData.preExposureMultiplier * color.rgb), ReceiveShadows());
            }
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

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing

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
            Name "DepthNormals"
            Tags{"LightMode" = "DepthNormals"}

            ZWrite On

            HLSLPROGRAM
            // #pragma target 2.0 // Removed in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
            #pragma target 4.5 // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
            #pragma vertex DepthNormalOnlyVertex
            #pragma fragment DepthNormalOnlyFragment

            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitInput.hlsl"
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
            // #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitDepthNormalsPass.hlsl" // Removed in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
            #include "Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitDepthNormalsPass.hlsl" // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.
#pragma target 4.5 // Added in Omni 0.1.0: Use the converted pass include for radial raster and physical lighting.

            ENDHLSL
        }

        Pass
        {
            Name "Meta"
            Tags{ "LightMode" = "Meta" }

            Cull Off

            HLSLPROGRAM
            #pragma vertex UniversalVertexMeta
            #pragma fragment UniversalFragmentMetaSimple

            #pragma shader_feature_local_fragment _SPECGLOSSMAP

            #include "Packages/com.unity.render-pipelines.universal/Shaders/SimpleLitInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/SimpleLitMetaPass.hlsl"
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

    //Fallback "VertexLit"
}
