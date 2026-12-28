#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialInject.hlsl" // Added in Omni Unreleased: Use physical lighting inputs and projection-consistent depth for particles.
#ifndef UNIVERSAL_PARTICLES_LIT_DEPTH_ONLY_PASS_INCLUDED
#define UNIVERSAL_PARTICLES_LIT_DEPTH_ONLY_PASS_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

VaryingsDepthOnlyParticle DepthOnlyVertex(AttributesDepthOnlyParticle input)
{
    VaryingsDepthOnlyParticle output = (VaryingsDepthOnlyParticle)0;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

    // VertexPositionInputs vertexInput = GetParticleVertexPositionInputs(input.vertex.xyz); // Removed in Omni Unreleased: Use physical lighting inputs and projection-consistent depth for particles.
    VertexPositionInputs vertexInput = GetVertexPositionInputs(input.vertex.xyz); // Added in Omni Unreleased: Use physical lighting inputs and projection-consistent depth for particles.
    output.clipPos = vertexInput.positionCS;

    #if defined(_ALPHATEST_ON)
        output.color = GetParticleColor(input.color);

        #if defined(_FLIPBOOKBLENDING_ON)
            #if defined(UNITY_PARTICLE_INSTANCING_ENABLED)
                GetParticleTexcoords(output.texcoord, output.texcoord2AndBlend, input.texcoords.xyxy, 0.0);
            #else
                GetParticleTexcoords(output.texcoord, output.texcoord2AndBlend, input.texcoords, input.texcoordBlend);
            #endif
        #else
            GetParticleTexcoords(output.texcoord, input.texcoords.xy);
        #endif
    #endif

    output.omniDepthPositionOS = OmniRadialInvariantDepthPosition(input.vertex.xyz); // Added in Omni Unreleased: Use physical lighting inputs and projection-consistent depth for particles.
    return output;
}

// half DepthOnlyFragment(VaryingsDepthOnlyParticle input) : SV_TARGET // Removed in Omni Unreleased: Use physical lighting inputs and projection-consistent depth for particles.
half DepthOnlyFragment(VaryingsDepthOnlyParticle input, out float outputDepth : SV_Depth) : SV_TARGET // Added in Omni Unreleased: Use physical lighting inputs and projection-consistent depth for particles.
{
    UNITY_SETUP_INSTANCE_ID(input);
    outputDepth = OmniRadialResolveFragmentDepth( // Added in Omni Unreleased: Use physical lighting inputs and projection-consistent depth for particles.
        input.omniDepthPositionOS, input.clipPos.z); // Added in Omni Unreleased: Use physical lighting inputs and projection-consistent depth for particles.
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

    // Check if we need to discard...
    #if defined(_ALPHATEST_ON)
        float2 uv = input.texcoord;
        half4 vertexColor = input.color;
        half4 baseColor = _BaseColor;

        #if defined(_FLIPBOOKBLENDING_ON)
            float3 blendUv = input.texcoord2AndBlend;
        #else
            float3 blendUv = float3(0,0,0);
        #endif

        half4 albedo = BlendTexture(UnityBuildTexture2DStructNoScaleNoTexelSize(_BaseMap), uv, blendUv) * baseColor;
        half4 colorAddSubDiff = half4(0, 0, 0, 0);
        #if defined (_COLORADDSUBDIFF_ON)
            colorAddSubDiff = _BaseColorAddSubDiff;
        #endif

        albedo = MixParticleColor(albedo, vertexColor, colorAddSubDiff);
        AlphaDiscard(albedo.a, _Cutoff);
    #endif

    // return input.clipPos.z; // Removed in Omni Unreleased: Use physical lighting inputs and projection-consistent depth for particles.
    return outputDepth; // Added in Omni Unreleased: Use physical lighting inputs and projection-consistent depth for particles.
}

#endif // UNIVERSAL_PARTICLES_LIT_DEPTH_ONLY_PASS_INCLUDED
