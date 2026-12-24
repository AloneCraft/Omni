#include "Packages/com.omni.rendering/Runtime/Sharders/RadialInject.hlsl" // Added in Omni Unreleased: Write fragment depth in the same radial space as the pass.
#ifndef UNIVERSAL_BAKEDLIT_FORWARD_PASS_INCLUDED
#define UNIVERSAL_BAKEDLIT_FORWARD_PASS_INCLUDED

// #include "BakedLitInput.hlsl" // Removed in Omni 0.1.0: Resolve includes from the converted asset's location.
#include "Packages/com.unity.render-pipelines.universal/Shaders/BakedLitInput.hlsl" // Added in Omni 0.1.0: Resolve includes from the converted asset's location.
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#if defined(LOD_FADE_CROSSFADE)
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
#endif

struct Attributes
{
    float4 positionOS       : POSITION;
    float2 uv               : TEXCOORD0;
    float2 staticLightmapUV : TEXCOORD1;
    float3 normalOS         : NORMAL;
    float4 tangentOS        : TANGENT;

    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct Varyings
{
    float4 positionCS : SV_POSITION;
    float4 omniDepthPositionOS : TEXCOORD13; // Added in Omni Unreleased: Write fragment depth in the same radial space as the pass.
    float3 uv0AndFogCoord : TEXCOORD0; // xy: uv0, z: fogCoord
    DECLARE_LIGHTMAP_OR_SH(staticLightmapUV, vertexSH, 1);
    half3 normalWS : TEXCOORD2;

    #if defined(_NORMALMAP)
    half4 tangentWS : TEXCOORD3;
    #endif

    #if defined(DEBUG_DISPLAY) || (defined(PROBE_VOLUMES_L1) || defined(PROBE_VOLUMES_L2))
    float3 positionWS : TEXCOORD4;
    float3 viewDirWS : TEXCOORD5;
    #endif

    #ifdef USE_APV_PROBE_OCCLUSION
    float4 probeOcclusion : TEXCOORD6;
    #endif

    half3 omniLogicalViewDirectionWS : TEXCOORD7; // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.

    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

void InitializeInputData(Varyings input, half3 normalTS, out InputData inputData)
{
    inputData = (InputData)0;

    float3 omniFragmentPositionWSTrue = // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
        OmniRadialReconstructPhysicalWorldPosition(input.omniDepthPositionOS); // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    inputData.positionWS = omniFragmentPositionWSTrue; // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    inputData.viewDirectionWS = input.omniLogicalViewDirectionWS; // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    #if defined(DEBUG_DISPLAY)
    // inputData.positionWS = input.positionWS; // Removed in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    inputData.positionCS = input.positionCS;
    // inputData.viewDirectionWS = input.viewDirWS; // Removed in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    // #else // Removed in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    // inputData.positionWS = float3(0, 0, 0); // Removed in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    // inputData.viewDirectionWS = half3(0, 0, 1); // Removed in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    #endif

    #if defined(_NORMALMAP)
    float sgn = input.tangentWS.w;      // should be either +1 or -1
    float3 bitangent = sgn * cross(input.normalWS.xyz, input.tangentWS.xyz);

    inputData.tangentToWorld = half3x3(input.tangentWS.xyz, bitangent.xyz, input.normalWS.xyz);
    inputData.normalWS = TransformTangentToWorld(normalTS, inputData.tangentToWorld);
    #else
    inputData.normalWS = input.normalWS;
    #endif

    inputData.shadowCoord = float4(0, 0, 0, 0);
    // inputData.fogCoord = input.uv0AndFogCoord.z; // Removed in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    inputData.fogCoord = TransformWorldToView(omniFragmentPositionWSTrue).z; // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    inputData.vertexLighting = half3(0, 0, 0);
    inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
    inputData.shadowMask = half4(1, 1, 1, 1);

    #if defined(DEBUG_DISPLAY)
    #if defined(LIGHTMAP_ON)
    inputData.staticLightmapUV = input.staticLightmapUV;
    #else
    inputData.vertexSH = input.vertexSH;
    #endif
    #if defined(USE_APV_PROBE_OCCLUSION)
    inputData.probeOcclusion = input.probeOcclusion;
    #endif
    #endif
}

void InitializeBakedGIData(Varyings input, inout InputData inputData)
{
#if !defined(LIGHTMAP_ON) && (defined(PROBE_VOLUMES_L1) || defined(PROBE_VOLUMES_L2))
    inputData.bakedGI = SAMPLE_GI(input.vertexSH,
        GetAbsolutePositionWS(input.positionWS),
        inputData.normalWS,
        input.viewDirWS,
        input.positionCS.xy,
        input.probeOcclusion,
        inputData.shadowMask);
#else
    inputData.bakedGI = SAMPLE_GI(input.staticLightmapUV, input.vertexSH, inputData.normalWS);
#endif
}

Varyings BakedLitForwardPassVertex(Attributes input)
{
    Varyings output;

    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

    VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);
    output.omniLogicalViewDirectionWS = // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
        OmniGetLogicalViewDirection(input.positionOS.xyz); // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    output.positionCS = vertexInput.positionCS;
    output.uv0AndFogCoord.xy = TRANSFORM_TEX(input.uv, _BaseMap);
    #if defined(_FOG_FRAGMENT)
    output.uv0AndFogCoord.z = vertexInput.positionVS.z;
    #else
    output.uv0AndFogCoord.z = ComputeFogFactor(vertexInput.positionCS.z);
    #endif

    // normalWS and tangentWS already normalize.
    // this is required to avoid skewing the direction during interpolation
    // also required for per-vertex SH evaluation
    // VertexNormalInputs normalInput = GetVertexNormalInputs(input.normalOS, input.tangentOS); // Removed in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    VertexNormalInputs normalInput = OmniGetLogicalVertexNormalInputs( // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
        input.normalOS, input.tangentOS); // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    output.normalWS = normalInput.normalWS;
    #if defined(_NORMALMAP)
    real sign = input.tangentOS.w * GetOddNegativeScale();
    output.tangentWS = half4(normalInput.tangentWS.xyz, sign);
    #endif
    OUTPUT_LIGHTMAP_UV(input.staticLightmapUV, unity_LightmapST, output.staticLightmapUV);
    // OUTPUT_SH4(vertexInput.positionWS, output.normalWS.xyz, GetWorldSpaceNormalizeViewDir(vertexInput.positionWS), output.vertexSH, output.probeOcclusion); // Removed in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    OUTPUT_SH4(_OmniRadialTrueWS, output.normalWS.xyz, output.omniLogicalViewDirectionWS, output.vertexSH, output.probeOcclusion); // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.

    #if defined(DEBUG_DISPLAY) || (defined(PROBE_VOLUMES_L1) || defined(PROBE_VOLUMES_L2))
    // output.positionWS = vertexInput.positionWS; // Removed in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    // output.viewDirWS = GetWorldSpaceViewDir(vertexInput.positionWS); // Removed in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    output.positionWS = _OmniRadialTrueWS; // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    output.viewDirWS = output.omniLogicalViewDirectionWS; // Added in Omni 0.1.0: Keep forward lighting and shadow coordinates in physical space.
    #endif

    output.omniDepthPositionOS = OmniRadialInvariantDepthPosition(input.positionOS.xyz); // Added in Omni Unreleased: Write fragment depth in the same radial space as the pass.
    output.positionCS = OmniRadialLogicalNearRasterClip(output.positionCS); // Added in Omni Unreleased: Write fragment depth in the same radial space as the pass.
    return output;
}

void BakedLitForwardPassFragment(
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
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

    half2 uv = input.uv0AndFogCoord.xy;
    #if defined(_NORMALMAP)
    half3 normalTS = SampleNormal(uv, TEXTURE2D_ARGS(_BumpMap, sampler_BumpMap)).xyz;
    #else
    half3 normalTS = half3(0, 0, 1);
    #endif
    InputData inputData;
    InitializeInputData(input, normalTS, inputData);
    SETUP_DEBUG_TEXTURE_DATA(inputData, UNDO_TRANSFORM_TEX(input.uv0AndFogCoord.xy, _BaseMap));

    half4 texColor = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv);
    half3 color = texColor.rgb * _BaseColor.rgb;
    half alpha = texColor.a * _BaseColor.a;

    alpha = AlphaDiscard(alpha, _Cutoff);
    color = AlphaModulate(color, alpha);

#ifdef LOD_FADE_CROSSFADE
    LODFadeCrossFade(input.positionCS);
#endif

#if defined(_DBUFFER)
    ApplyDecalToBaseColorAndNormal(input.positionCS, color, inputData.normalWS);
#endif

    InitializeBakedGIData(input, inputData);

    half4 finalColor = UniversalFragmentBakedLit(inputData, color, alpha, normalTS);

    finalColor.a = OutputAlpha(finalColor.a, IsSurfaceTypeTransparent());
    outColor = finalColor;

#ifdef _WRITE_RENDERING_LAYERS
    outRenderingLayers = EncodeMeshRenderingLayer();
#endif
}

#endif
