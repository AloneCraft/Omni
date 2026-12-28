#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialInject.hlsl" // Added in Omni Unreleased: Write fragment depth in the same radial space as the pass.
#ifndef UNIVERSAL_DEPTH_ONLY_PASS_INCLUDED
#define UNIVERSAL_DEPTH_ONLY_PASS_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/MetallicSpecGloss.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/SpecGloss.hlsl"

#if FEATURES_PARALLAXMAP && defined(_ALPHATEST_ON)
#define REQUIRES_TANGENT_SPACE_VIEW_DIR_INTERPOLATOR
#endif

struct Attributes
{
    float4 position     : POSITION;
    float2 texcoord     : TEXCOORD0;
#if defined(REQUIRES_TANGENT_SPACE_VIEW_DIR_INTERPOLATOR)
    float3 normalOS     : NORMAL;
    float4 tangentOS    : TANGENT;
#endif
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct Varyings
{
    #if defined(_ALPHATEST_ON)
        float2 uv       : TEXCOORD0;
    #endif
#if defined(REQUIRES_TANGENT_SPACE_VIEW_DIR_INTERPOLATOR)
    half3 viewDirTS     : TEXCOORD1;
#endif
    // float4 positionCS   : SV_POSITION; // Removed in Omni Unreleased: Write fragment depth in the same radial space as the pass.
    float4 positionCS : SV_POSITION; // Added in Omni Unreleased: Write fragment depth in the same radial space as the pass.
    float4 omniDepthPositionOS : TEXCOORD13; // Added in Omni Unreleased: Write fragment depth in the same radial space as the pass.
    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

Varyings DepthOnlyVertex(Attributes input)
{
    Varyings output = (Varyings)0;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

    #if defined(_ALPHATEST_ON)
        output.uv = TRANSFORM_TEX(input.texcoord, _BaseMap);
    #endif
    output.positionCS = TransformObjectToHClip(input.position.xyz);

#if defined(REQUIRES_TANGENT_SPACE_VIEW_DIR_INTERPOLATOR)
    VertexPositionInputs vertexInput = GetVertexPositionInputs(input.position.xyz);
    VertexNormalInputs normalInput = GetVertexNormalInputs(input.normalOS, input.tangentOS);

    half3 viewDirWS = GetWorldSpaceNormalizeViewDir(vertexInput.positionWS);
    half sign = input.tangentOS.w * float(GetOddNegativeScale());
    half4 tangentWS = half4(normalInput.tangentWS.xyz, sign);
    output.viewDirTS = GetViewDirectionTangentSpace(tangentWS, half3(normalInput.normalWS), viewDirWS);
#endif

    output.omniDepthPositionOS = OmniRadialInvariantDepthPosition(input.position.xyz); // Added in Omni Unreleased: Write fragment depth in the same radial space as the pass.
#if defined(_ALPHATEST_ON) // Added in Omni Unreleased: Reconstruct surface UVs in physical space after projection.
    output.uv *= output.omniDepthPositionOS.w; // Added in Omni Unreleased: Reconstruct surface UVs in physical space after projection.
#endif // Added in Omni Unreleased: Reconstruct surface UVs in physical space after projection.
    output.positionCS = OmniRadialLogicalNearRasterClip(output.positionCS); // Added in Omni Unreleased: Write fragment depth in the same radial space as the pass.
    return output;
}

// half DepthOnlyFragment(Varyings input) : SV_TARGET // Removed in Omni Unreleased: Write fragment depth in the same radial space as the pass.
half DepthOnlyFragment(Varyings input, out float outputDepth : SV_Depth) : SV_TARGET // Added in Omni Unreleased: Write fragment depth in the same radial space as the pass.
{
    UNITY_SETUP_INSTANCE_ID(input);
    outputDepth = OmniRadialResolveFragmentDepth(input.omniDepthPositionOS, input.positionCS.z, 1.0f, true); // Added in Omni Unreleased: Write fragment depth in the same radial space as the pass.
#if defined(_ALPHATEST_ON) // Added in Omni Unreleased: Reconstruct surface UVs in physical space after projection.
    input.uv /= max(input.omniDepthPositionOS.w, 1.0e-30f); // Added in Omni Unreleased: Reconstruct surface UVs in physical space after projection.
#endif // Added in Omni Unreleased: Reconstruct surface UVs in physical space after projection.
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

#if FEATURES_PARALLAXMAP && defined(_ALPHATEST_ON)
    ApplyPerPixelDisplacement(input.viewDirTS, input.uv);
#endif

    #if defined(_ALPHATEST_ON)
        half albedoAlpha = SampleBaseMap(input.uv).a;
        half alpha = albedoAlpha * _BaseColor.a;
        if (UseSmoothnessTextureAlbedoChannelA() || UseGlossinessFromBaseAlpha())
            alpha = _BaseColor.a;
        AlphaDiscard(alpha, _Cutoff);
    #endif

    LODFadeCrossFade(input.positionCS);

    // return input.positionCS.z; // Removed in Omni Unreleased: Write fragment depth in the same radial space as the pass.
    return outputDepth; // Added in Omni Unreleased: Write fragment depth in the same radial space as the pass.
}
#endif
