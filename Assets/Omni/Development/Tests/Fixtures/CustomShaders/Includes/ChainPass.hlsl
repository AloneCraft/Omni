// FIXTURE の include（H_RelativeIncludeChain）。Core.hlsl の後に読まれる。相対 include の連鎖の1段目。
#ifndef OMNI_FIXTURE_CHAIN_PASS_INCLUDED
#define OMNI_FIXTURE_CHAIN_PASS_INCLUDED

#include "ChainHelpers.hlsl"

CBUFFER_START(UnityPerMaterial)
    half4 _BaseColor;
CBUFFER_END

struct Attributes
{
    float4 positionOS : POSITION;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct Varyings
{
    float4 positionCS : SV_POSITION;
    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

Varyings Vert(Attributes input)
{
    Varyings output = (Varyings)0;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
    output.positionCS = ChainClipPosition(input.positionOS.xyz);
    return output;
}

half4 Frag(Varyings input) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
    return ChainTint(_BaseColor);
}

#endif
