// Scene ViewのPicking / SceneSelection用。可視描画と同じcamera-relative Radial投影を使います。
#ifndef OMNI_RADIAL_PICKING_PASS_INCLUDED
#define OMNI_RADIAL_PICKING_PASS_INCLUDED

float _ObjectId;
float _PassValue;
float4 _SelectionID;

struct OmniPickingAttributes
{
    float4 positionOS : POSITION;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct OmniPickingVaryings
{
    float4 positionCS : SV_POSITION;
    float3 positionOS : TEXCOORD0;
    noperspective float depthInterpolationBasis : TEXCOORD1;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

OmniPickingVaryings OmniPickingVert(OmniPickingAttributes input)
{
    UNITY_SETUP_INSTANCE_ID(input);
    OmniPickingVaryings output = (OmniPickingVaryings)0;
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    output.positionCS = ScaleSpaceRadialUsesLogicalTransform()
        ? ScaleSpaceRadialCameraRelativeToHClip(
            ScaleSpaceRadialObjectToCameraRelative(input.positionOS.xyz))
        : TransformObjectToHClip(input.positionOS.xyz);
    output.positionOS = input.positionOS.xyz;
    output.depthInterpolationBasis =
        ScaleSpaceRadialObjectReciprocalEyeDepth(input.positionOS.xyz);
    return output;
}

void OmniPickingSelectionFrag(
    OmniPickingVaryings input,
    out half4 color : SV_Target,
    out float depth : SV_Depth)
{
    UNITY_SETUP_INSTANCE_ID(input);
#ifdef SCALESPACE_RADIAL_TMP_LABEL_VISIBILITY
    clip(ScaleSpaceRadialLabelVisibleValue() - 0.5);
#endif
    color = float4(_ObjectId, _PassValue, 1, 1);
    depth = ScaleSpaceRadialResolveFragmentDepth(
        input.positionOS, input.positionCS.z, input.depthInterpolationBasis);
}

void OmniPickingPickFrag(
    OmniPickingVaryings input,
    out half4 color : SV_Target,
    out float depth : SV_Depth)
{
    UNITY_SETUP_INSTANCE_ID(input);
#ifdef SCALESPACE_RADIAL_TMP_LABEL_VISIBILITY
    clip(ScaleSpaceRadialLabelVisibleValue() - 0.5);
#endif
    color = _SelectionID;
    depth = ScaleSpaceRadialResolveFragmentDepth(
        input.positionOS, input.positionCS.z, input.depthInterpolationBasis);
}

#endif // OMNI_RADIAL_PICKING_PASS_INCLUDED
