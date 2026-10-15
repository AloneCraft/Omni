#ifndef OMNI_RADIAL_STENCIL_PASS_INCLUDED
#define OMNI_RADIAL_STENCIL_PASS_INCLUDED

// Native Renderer と BRG override pass が同じ頂点契約を共有します。
// DOTS variant では UNITY_SETUP_INSTANCE_ID が object-to-world と Omni の
// DOTS instanced property を現在 instance へ結び付けます。
struct OmniStencilAttributes
{
    float4 positionOS : POSITION;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct OmniStencilVaryings
{
    float4 positionCS : SV_POSITION;
};

OmniStencilVaryings OmniStencilVertex(OmniStencilAttributes input)
{
    UNITY_SETUP_INSTANCE_ID(input);

    OmniStencilVaryings output;
    output.positionCS = OmniRadialUsesLogicalTransform()
        ? OmniRadialCameraRelativeToHClip(
            OmniRadialObjectToCameraRelative(input.positionOS.xyz))
        : TransformObjectToHClip(input.positionOS.xyz);
    return output;
}

half4 OmniStencilFragment(OmniStencilVaryings input) : SV_Target
{
    return 0;
}

#endif
