#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialInject.hlsl" // Added in Omni Unreleased: Write fragment depth in the same radial space as the pass.
#ifndef UNIVERSAL_UNLIT_DEPTH_NORMALS_PASS_INCLUDED
#define UNIVERSAL_UNLIT_DEPTH_NORMALS_PASS_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/PackNormalsTexture.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Shaders/UnlitFeatures.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/NormalMap.hlsl"

struct Attributes
{
    float3 normal       : NORMAL;
    float4 positionOS   : POSITION;
    float4 tangentOS    : TANGENT;
    float2 texcoord     : TEXCOORD0;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct Varyings
{
    // float4 positionCS   : SV_POSITION; // Removed in Omni Unreleased: Write fragment depth in the same radial space as the pass.
    float4 positionCS : SV_POSITION; // Added in Omni Unreleased: Write fragment depth in the same radial space as the pass.
    float4 omniDepthPositionOS : TEXCOORD13; // Added in Omni Unreleased: Write fragment depth in the same radial space as the pass.
    #if defined(_ALPHATEST_ON)
        float2 uv       : TEXCOORD0;
    #endif
    float3 normalWS     : TEXCOORD1;

    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

Varyings DepthNormalsVertex(Attributes input)
{
    Varyings output = (Varyings)0;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

    #if defined(_ALPHATEST_ON)
        output.uv = TRANSFORM_TEX(input.texcoord, _BaseMap);
    #endif
    output.positionCS = TransformObjectToHClip(input.positionOS.xyz);

    VertexNormalInputs normalInput = GetVertexNormalInputs(input.normal, input.tangentOS);
    output.normalWS = NormalizeNormalPerVertex(normalInput.normalWS);

    output.omniDepthPositionOS = OmniRadialInvariantDepthPosition(input.positionOS.xyz); // Added in Omni Unreleased: Write fragment depth in the same radial space as the pass.
    // Omni physical normal interpolation: pack
    output.normalWS.xyz *= output.omniDepthPositionOS.w; // Added in Omni Unreleased: Compute surface normals from the physical surface.

    output.positionCS = OmniRadialLogicalNearRasterClip(output.positionCS); // Added in Omni Unreleased: Write fragment depth in the same radial space as the pass.
    return output;
}

void DepthNormalsFragment(
    // Varyings input // Removed in Omni Unreleased: Write fragment depth in the same radial space as the pass.
    Varyings input, out float outputDepth : SV_Depth // Added in Omni Unreleased: Write fragment depth in the same radial space as the pass.
    , out half4 outNormalWS : SV_Target0
#ifdef _WRITE_RENDERING_LAYERS
    , out uint outRenderingLayers : SV_Target1
#endif
)
{
    UNITY_SETUP_INSTANCE_ID(input);
    outputDepth = OmniRadialResolveFragmentDepth(input.omniDepthPositionOS, input.positionCS.z, 1.0f, true); // Added in Omni Unreleased: Write fragment depth in the same radial space as the pass.
    // Omni physical normal interpolation: unpack
    input.normalWS.xyz /= max(input.omniDepthPositionOS.w, 1.0e-30f); // Added in Omni Unreleased: Compute surface normals from the physical surface.

    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

    #if defined(_ALPHATEST_ON)
        half albedoAlpha = SampleBaseMap(input.uv).a;
        AlphaDiscard((UseSmoothnessTextureAlbedoChannelA() || UseGlossinessFromBaseAlpha()) ? _BaseColor.a : albedoAlpha * _BaseColor.a, _Cutoff);
    #endif

    LODFadeCrossFade(input.positionCS);

    // Output...
    outNormalWS = half4(PackNormalWSToTexture(NormalizeNormalPerPixel(input.normalWS, UseNormalMap())), 0.0);

    #ifdef _WRITE_RENDERING_LAYERS
        outRenderingLayers = EncodeMeshRenderingLayer();
    #endif
}

#endif
