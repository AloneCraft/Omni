#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialInject.hlsl" // Added in Omni Unreleased: Write fragment depth in the same radial space as the pass.
#ifndef UNIVERSAL_FORWARD_LIT_PASS_INCLUDED
#define UNIVERSAL_FORWARD_LIT_PASS_INCLUDED

// #include "LitInput.hlsl" // Removed in Omni 0.1.0: Resolve includes from the converted asset's location.
#include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl" // Added in Omni 0.1.0: Resolve includes from the converted asset's location.
#include "Packages/com.unity.render-pipelines.universal/Shaders/LitFeatures.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DistanceFog.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialShadowSpace.hlsl" // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.

// Realtime shadows are never sampled when Receive Shadows is off at compile time;
// drop the vertex shadow-coord interpolator.
#if _RECEIVE_SHADOWS_OFF_STATICALLY_ENABLED
    #undef USE_VERTEX_SHADOW_COORD_INTERPOLATOR
    #define USE_VERTEX_SHADOW_COORD_INTERPOLATOR 0
#endif

#if FEATURES_PARALLAXMAP
#define REQUIRES_TANGENT_SPACE_VIEW_DIR_INTERPOLATOR 1
#endif

#if (FEATURES_NORMALMAP || FEATURES_DETAILMAP)
#define REQUIRES_WORLD_SPACE_TANGENT_INTERPOLATOR 1
#endif

// keep this file in sync with LitGBufferPass.hlsl

struct Attributes
{
    float4 positionOS   : POSITION;
    float3 normalOS     : NORMAL;
    float4 tangentOS    : TANGENT;
    float2 texcoord     : TEXCOORD0;
    float2 staticLightmapUV   : TEXCOORD1;
    float2 dynamicLightmapUV  : TEXCOORD2;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct Varyings
{
    float2 uv                       : TEXCOORD0;

#if REQUIRES_WORLD_SPACE_POS_INTERPOLATOR
    float3 positionWS               : TEXCOORD1;
#endif

    float3 normalWS                 : TEXCOORD2;

#if REQUIRES_WORLD_SPACE_TANGENT_INTERPOLATOR
    half4 tangentWS                : TEXCOORD3;    // xyz: tangent, w: sign
#endif

#ifdef _ADDITIONAL_LIGHTS_VERTEX
    URP_LIGHT_ACCUM4 fogFactorAndVertexLight   : TEXCOORD5; // x: fogFactor, yzw: vertex light
#else
    half  fogFactor                 : TEXCOORD5;
#endif

#if USE_VERTEX_SHADOW_COORD_INTERPOLATOR
    float4 shadowCoord              : TEXCOORD6;
#endif

#if REQUIRES_TANGENT_SPACE_VIEW_DIR_INTERPOLATOR
    half3 viewDirTS                : TEXCOORD7;
#endif

#if USE_LIGHTMAP_UV_INTERPOLATOR
    float2 staticLightmapUV         : LIGHTMAPUV;
#endif

#if USE_VERTEX_SH_INTERPOLATOR
    half3 vertexSH                  : VERTEXSH;
#endif

#if USE_DYNAMICLIGHTMAP_UV_INTERPOLATOR
    float2 dynamicLightmapUV        : DYNLIGHTMAPUV;
#endif

#ifdef USE_APV_PROBE_OCCLUSION
    float4 probeOcclusion           : PROBEOCCLUSION;
#endif

    // float4 positionCS               : SV_POSITION; // Removed in Omni Unreleased: Write fragment depth in the same radial space as the pass.
    float4 positionCS : SV_POSITION; // Added in Omni Unreleased: Write fragment depth in the same radial space as the pass.
    float4 omniDepthPositionOS : TEXCOORD13; // Added in Omni Unreleased: Write fragment depth in the same radial space as the pass.

    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

void InitializeInputData(Varyings input, half3 normalTS, out InputData inputData)
{
    inputData = (InputData)0;

// #if defined(REQUIRES_WORLD_SPACE_POS_INTERPOLATOR) // Removed in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    // inputData.positionWS = input.positionWS; // Removed in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
// #endif // Removed in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    float3 omniFragmentPositionWSTrue = // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
        OmniRadialReconstructPhysicalWorldPosition(input.omniDepthPositionOS); // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    inputData.positionWS = omniFragmentPositionWSTrue; // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.

#if defined(DEBUG_DISPLAY)
    inputData.positionCS = input.positionCS;
#endif

    // half3 viewDirWS = GetWorldSpaceNormalizeViewDir(input.positionWS); // Removed in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    half3 viewDirWS = (half3)OmniRadialReconstructLogicalViewDirection(input.omniDepthPositionOS); // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    inputData.normalWS = input.normalWS;
#if defined(REQUIRES_WORLD_SPACE_TANGENT_INTERPOLATOR)
    if (UseNormalMap() || UseDetailMap())
    {
        float sgn = input.tangentWS.w;      // should be either +1 or -1
        float3 bitangent = sgn * cross(input.normalWS.xyz, input.tangentWS.xyz);
        half3x3 tangentToWorld = half3x3(input.tangentWS.xyz, bitangent.xyz, input.normalWS.xyz);
        if (UseNormalMap())
            inputData.tangentToWorld = tangentToWorld;
        inputData.normalWS = TransformTangentToWorld(normalTS, tangentToWorld);
    }
#else
    inputData.normalWS = input.normalWS;
#endif

    inputData.normalWS = NormalizeNormalPerPixel(inputData.normalWS, UseNormalMap());
    inputData.viewDirectionWS = viewDirWS;

#if USE_VERTEX_SHADOW_COORD_INTERPOLATOR
    // inputData.shadowCoord = ShadowCoordInterpolatorAvailable() ? input.shadowCoord : TransformWorldToShadowCoord(inputData.positionWS, IsSurfaceTypeTransparent()); // Removed in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    inputData.shadowCoord = OmniGetFragmentShadowCoordTrue(omniFragmentPositionWSTrue, input.positionCS, IsSurfaceTypeTransparent()); // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
#else
    // inputData.shadowCoord = MainLightShadowsAvailable() ? TransformWorldToShadowCoord(inputData.positionWS, IsSurfaceTypeTransparent()) : float4(0, 0, 0, 0); // Removed in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    inputData.shadowCoord = MainLightShadowsAvailable() ? OmniGetFragmentShadowCoordTrue(omniFragmentPositionWSTrue, input.positionCS, IsSurfaceTypeTransparent()) : float4(0, 0, 0, 0); // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
#endif
#ifdef _ADDITIONAL_LIGHTS_VERTEX
    inputData.vertexLighting = input.fogFactorAndVertexLight.yzw;
#endif
                           
    inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);  

    #if defined(DEBUG_DISPLAY)
    #if USE_DYNAMICLIGHTMAP_UV_INTERPOLATOR
    inputData.dynamicLightmapUV = input.dynamicLightmapUV;
    #endif
    #if USE_LIGHTMAP_UV_INTERPOLATOR
    inputData.staticLightmapUV = input.staticLightmapUV;
    #endif
    #if USE_VERTEX_SH_INTERPOLATOR
    inputData.vertexSH = input.vertexSH;
    #endif
    #if defined(USE_APV_PROBE_OCCLUSION)
    inputData.probeOcclusion = input.probeOcclusion;
    #endif
    #endif

    inputData.preExposureMultiplier = GetPreExposureMultiplier();
}

void InitializeBakedGIData(Varyings input, inout InputData inputData)
{
    GIParams giParams = (GIParams)0;

    #if USE_LIGHTMAP_UV_INTERPOLATOR
    giParams.staticLightmapUV = input.staticLightmapUV;
    #endif
    #if USE_VERTEX_SH_INTERPOLATOR
    giParams.vertexSH = input.vertexSH;
    #endif
    #if USE_DYNAMICLIGHTMAP_UV_INTERPOLATOR
    giParams.dynamicLightmapUV = input.dynamicLightmapUV;
    #endif
    #ifdef USE_APV_PROBE_OCCLUSION
    giParams.vertexProbeOcclusion = input.probeOcclusion;
    #endif

    giParams.positionWS = inputData.positionWS;
    giParams.normalWS = inputData.normalWS;
    giParams.viewDirWS = inputData.viewDirectionWS;
    giParams.positionSS = input.positionCS.xy;
    giParams.isSurfaceTypeTransparent = IsSurfaceTypeTransparent();

    InitializeBakedGI(giParams, inputData.bakedGI, inputData.shadowMask);
}

///////////////////////////////////////////////////////////////////////////////
//                  Vertex and Fragment functions                            //
///////////////////////////////////////////////////////////////////////////////

// Used in Standard (Physically Based) shader
Varyings LitPassVertex(Attributes input)
{
    Varyings output = (Varyings)0;

    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

    VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);
    float3 omniPositionWSTrue = _OmniRadialTrueWS; // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.

    // normalWS and tangentWS already normalize.
    // this is required to avoid skewing the direction during interpolation
    // also required for per-vertex lighting and SH evaluation
    // VertexNormalInputs normalInput = GetVertexNormalInputs(input.normalOS, input.tangentOS); // Removed in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    VertexNormalInputs normalInput = OmniGetLogicalVertexNormalInputs(input.normalOS, input.tangentOS); // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.

    // URP_LIGHT_ACCUM3 vertexLight = VertexLighting(vertexInput.positionWS, normalInput.normalWS); // Removed in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    URP_LIGHT_ACCUM3 vertexLight = VertexLighting(omniPositionWSTrue, normalInput.normalWS); // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.

    half fogFactor = 0;

    output.uv = TRANSFORM_TEX(input.texcoord, _BaseMap);

    // already normalized from normal transform to WS.
    output.normalWS = normalInput.normalWS;

#if defined(REQUIRES_WORLD_SPACE_TANGENT_INTERPOLATOR) || defined(REQUIRES_TANGENT_SPACE_VIEW_DIR_INTERPOLATOR)
    real sign = input.tangentOS.w * GetOddNegativeScale();
    half4 tangentWS = half4(normalInput.tangentWS.xyz, sign);
#endif

#if defined(REQUIRES_WORLD_SPACE_TANGENT_INTERPOLATOR)
    output.tangentWS = tangentWS;
#endif

// half3 viewDirWS = GetWorldSpaceNormalizeViewDir(vertexInput.positionWS); // Removed in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
half3 viewDirWS = (half3)OmniGetLogicalViewDirection(input.positionOS.xyz); // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.

#if defined(REQUIRES_TANGENT_SPACE_VIEW_DIR_INTERPOLATOR)
    half3 viewDirTS = GetViewDirectionTangentSpace(tangentWS, output.normalWS, viewDirWS);
    output.viewDirTS = viewDirTS;
#endif

#if USE_LIGHTMAP_UV_INTERPOLATOR
    output.staticLightmapUV = LightmapAvailable() ? TransformLightmapUV(input.staticLightmapUV.xy, unity_LightmapST) : float2(0, 0);
#endif

#if USE_VERTEX_SH_INTERPOLATOR
    if (!LightmapAvailable())
    {
        #ifdef USE_APV_PROBE_OCCLUSION
        // output.vertexSH = SampleProbeSHVertex(vertexInput.positionWS, output.normalWS.xyz, viewDirWS, output.probeOcclusion); // Removed in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
        output.vertexSH = SampleProbeSHVertex(omniPositionWSTrue, output.normalWS.xyz, viewDirWS, output.probeOcclusion); // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
        #else
        // output.vertexSH = SampleProbeSHVertex(vertexInput.positionWS, output.normalWS.xyz, viewDirWS); // Removed in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
        output.vertexSH = SampleProbeSHVertex(omniPositionWSTrue, output.normalWS.xyz, viewDirWS); // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
        #endif
    }
    else
    {
        output.vertexSH = half3(0, 0, 0);
    }
#endif

#if USE_DYNAMICLIGHTMAP_UV_INTERPOLATOR
    output.dynamicLightmapUV = DynamicLightmapAvailable() ? TransformLightmapUV(input.dynamicLightmapUV.xy, unity_DynamicLightmapST) : float2(0, 0);
#endif

#ifdef _ADDITIONAL_LIGHTS_VERTEX
    output.fogFactorAndVertexLight = URP_LIGHT_ACCUM4(fogFactor, vertexLight);
#else
    output.fogFactor = fogFactor;
#endif

#if defined(REQUIRES_WORLD_SPACE_POS_INTERPOLATOR)
    // output.positionWS = vertexInput.positionWS; // Removed in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    output.positionWS = omniPositionWSTrue; // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
#endif

#if USE_VERTEX_SHADOW_COORD_INTERPOLATOR
    // output.shadowCoord = ShadowCoordInterpolatorAvailable() ? GetShadowCoord(vertexInput, IsSurfaceTypeTransparent()) : float4(0, 0, 0, 0); // Removed in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    output.shadowCoord = ShadowCoordInterpolatorAvailable() ? OmniGetShadowCoordTrue(vertexInput, IsSurfaceTypeTransparent()) : float4(0, 0, 0, 0); // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
#endif

    output.positionCS = vertexInput.positionCS;

    output.omniDepthPositionOS = OmniRadialInvariantDepthPosition(input.positionOS.xyz); // Added in Omni Unreleased: Write fragment depth in the same radial space as the pass.
    output.uv *= output.omniDepthPositionOS.w; // Added in Omni Unreleased: Reconstruct surface UVs in physical space after projection.
#if defined(LIGHTMAP_ON) // Added in Omni Unreleased: Reconstruct surface UVs in physical space after projection.
    output.staticLightmapUV *= output.omniDepthPositionOS.w; // Added in Omni Unreleased: Reconstruct surface UVs in physical space after projection.
#endif // Added in Omni Unreleased: Reconstruct surface UVs in physical space after projection.
#if defined(DYNAMICLIGHTMAP_ON) // Added in Omni Unreleased: Reconstruct surface UVs in physical space after projection.
    output.dynamicLightmapUV *= output.omniDepthPositionOS.w; // Added in Omni Unreleased: Reconstruct surface UVs in physical space after projection.
#endif // Added in Omni Unreleased: Reconstruct surface UVs in physical space after projection.
    output.positionCS = OmniRadialLogicalNearRasterClip(output.positionCS); // Added in Omni Unreleased: Write fragment depth in the same radial space as the pass.
    return output;
}

// Used in Standard (Physically Based) shader
void LitPassFragment(
    // Varyings input // Removed in Omni Unreleased: Write fragment depth in the same radial space as the pass.
    Varyings input, out float outputDepth : SV_Depth // Added in Omni Unreleased: Write fragment depth in the same radial space as the pass.
    , out half4 outColor : SV_Target0
#ifdef _WRITE_RENDERING_LAYERS
    , out uint outRenderingLayers : SV_Target1
#endif
)
{
    UNITY_SETUP_INSTANCE_ID(input);
    outputDepth = OmniRadialResolveFragmentDepth(input.omniDepthPositionOS, input.positionCS.z, 1.0f, true); // Added in Omni Unreleased: Write fragment depth in the same radial space as the pass.
    input.uv /= max(input.omniDepthPositionOS.w, 1.0e-30f); // Added in Omni Unreleased: Reconstruct surface UVs in physical space after projection.
#if defined(LIGHTMAP_ON) // Added in Omni Unreleased: Reconstruct surface UVs in physical space after projection.
    input.staticLightmapUV /= max(input.omniDepthPositionOS.w, 1.0e-30f); // Added in Omni Unreleased: Reconstruct surface UVs in physical space after projection.
#endif // Added in Omni Unreleased: Reconstruct surface UVs in physical space after projection.
#if defined(DYNAMICLIGHTMAP_ON) // Added in Omni Unreleased: Reconstruct surface UVs in physical space after projection.
    input.dynamicLightmapUV /= max(input.omniDepthPositionOS.w, 1.0e-30f); // Added in Omni Unreleased: Reconstruct surface UVs in physical space after projection.
#endif // Added in Omni Unreleased: Reconstruct surface UVs in physical space after projection.
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

#if defined(REQUIRES_TANGENT_SPACE_VIEW_DIR_INTERPOLATOR)
    half3 viewDirTS = input.viewDirTS;
    ApplyPerPixelDisplacement(viewDirTS, input.uv);
#endif

    SurfaceData surfaceData;
    InitializeStandardLitSurfaceData(input.uv, surfaceData);

    LODFadeCrossFade(input.positionCS);

    InputData inputData;
    InitializeInputData(input, surfaceData.normalTS, inputData);
    SETUP_DEBUG_TEXTURE_DATA(inputData, UNDO_TRANSFORM_TEX(input.uv, _BaseMap));

#if defined(_DBUFFER)
    if (!IsSurfaceTypeTransparent())
        ApplyDecalToSurfaceData(input.positionCS, surfaceData, inputData, IsSpecularSetup());
#endif

    InitializeBakedGIData(input, inputData);

    URP_LIGHT_ACCUM4 color = UniversalFragmentPBR(inputData, surfaceData,
        IsSpecularSetup(), UseSpecularHighlights(), UseAlphaPremultiply(),
        UseClearCoat() || UseClearCoatMap(), ReceiveShadows(), IsSurfaceTypeTransparent(), UseEnvironmentReflections());
    // color.rgb = ClampExposed(inputData.preExposureMultiplier * BlendDistanceFog(color.rgb, input.positionCS)); // Removed in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    color.rgb = ClampExposed(inputData.preExposureMultiplier * BlendDistanceFogFromEyeDepth(color.rgb, -TransformWorldToView(inputData.positionWS).z)); // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
#if defined(_TRANSPARENT_RECEIVE_FOG)
    if (IsSurfaceTypeTransparent())
        color.rgb = MixVolumetricFog(color.rgb, color.a, _Blend, UseAlphaPremultiply(), input.positionCS);
#endif
    color.a = OutputAlpha(color.a, IsSurfaceTypeTransparent());

    outColor = color;

#ifdef _WRITE_RENDERING_LAYERS
    outRenderingLayers = EncodeMeshRenderingLayer();
#endif
}

#endif
