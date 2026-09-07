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
    float4 positionOS : TEXCOORD0;

    UNITY_VERTEX_INPUT_INSTANCE_ID
};

OmniPickingVaryings OmniPickingVert(OmniPickingAttributes input)
{
    UNITY_SETUP_INSTANCE_ID(input);
    OmniPickingVaryings output = (OmniPickingVaryings)0;
    UNITY_TRANSFER_INSTANCE_ID(input, output);
#if defined(OMNI_RADIAL_PICKER_PROJECTION)
    output.positionCS = ScaleSpaceRadialUsesLogicalTransform()
        ? mul(_OmniPickerProjection, float4(ScaleSpaceRadialCameraRelativeToView(
            ScaleSpaceRadialObjectToCameraRelative(input.positionOS.xyz)), 1.0f))
        : mul(_OmniPickerViewProjection, mul(unity_ObjectToWorld, input.positionOS));
#else
    output.positionCS = ScaleSpaceRadialUsesLogicalTransform()
        ? ScaleSpaceRadialCameraRelativeToHClip(
            ScaleSpaceRadialObjectToCameraRelative(input.positionOS.xyz))
        : TransformObjectToHClip(input.positionOS.xyz);
#endif
    output.positionOS = ScaleSpaceRadialDepthPosition(input.positionOS.xyz);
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
        input.positionOS, input.positionCS.z);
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
        input.positionOS, input.positionCS.z);
}

#endif // OMNI_RADIAL_PICKING_PASS_INCLUDED
