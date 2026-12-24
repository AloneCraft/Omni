#ifndef UNIVERSAL_PARTICLES_EDITOR_PASS_INCLUDED
#define UNIVERSAL_PARTICLES_EDITOR_PASS_INCLUDED

// #include "Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesInput.hlsl" // Removed in Omni 0.1.0: Resolve includes from the converted asset's location.
#include "Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesInput.hlsl" // Added in Omni 0.1.0: Resolve includes from the converted asset's location.
#include_with_pragmas "Packages/com.unity.render-pipelines.universal/Shaders/Particles/Particles.hlsl"

float _ObjectId;
float _PassValue;
float4 _SelectionID;



///////////////////////////////////////////////////////////////////////////////
//                  Vertex and Fragment functions                            //
///////////////////////////////////////////////////////////////////////////////

VaryingsParticle vertParticleEditor(AttributesParticle input)
{
    VaryingsParticle output = (VaryingsParticle)0;

    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

    // VertexPositionInputs vertexInput = GetParticleVertexPositionInputs(input.positionOS.xyz); // Removed in Omni Unreleased: Use physical lighting inputs and projection-consistent depth for particles.
    VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz); // Added in Omni Unreleased: Use physical lighting inputs and projection-consistent depth for particles.

    output.clipPos = vertexInput.positionCS;
    output.color = GetParticleColor(input.color);

#if defined(_FLIPBOOKBLENDING_ON) && !defined(UNITY_PARTICLE_INSTANCING_ENABLED)
    GetParticleTexcoords(output.texcoord, output.texcoord2AndBlend, input.texcoords, input.texcoordBlend);
#else
    GetParticleTexcoords(output.texcoord, input.texcoords.xy);
#endif

    return output;
}

void fragParticleSceneClip(VaryingsParticle input)
{
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

    float2 uv = input.texcoord;
    float3 blendUv = float3(0, 0, 0);
#if defined(_FLIPBOOKBLENDING_ON)
    blendUv = input.texcoord2AndBlend;
#endif

    float4 projectedPosition = float4(0, 0, 0, 0);

    half4 albedo = SampleAlbedo(uv, blendUv, _BaseColor, input.color, projectedPosition, UnityBuildTexture2DStructNoScaleNoTexelSize(_BaseMap));
    half alpha = albedo.a;

#ifdef _ALPHATEST_ON
    clip(alpha - _Cutoff);
#endif
}

half4 fragParticleSceneHighlight(VaryingsParticle input) : SV_Target
{
    fragParticleSceneClip(input);
    return float4(_ObjectId, _PassValue, 1, 1);
}

half4 fragParticleScenePicking(VaryingsParticle input) : SV_Target
{
    fragParticleSceneClip(input);
    // return _SelectionID; // Removed in Omni Unreleased: Use physical lighting inputs and projection-consistent depth for particles.
    return unity_SelectionID; // Added in Omni Unreleased: Use physical lighting inputs and projection-consistent depth for particles.
}

#endif // UNIVERSAL_PARTICLES_EDITOR_PASS_INCLUDED
