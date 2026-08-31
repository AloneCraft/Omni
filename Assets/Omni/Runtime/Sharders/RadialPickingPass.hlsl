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
    return output;
}

half4 OmniPickingSelectionFrag(OmniPickingVaryings input) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(input);
#ifdef SCALESPACE_RADIAL_TMP_LABEL_VISIBILITY
    clip(ScaleSpaceRadialLabelVisibleValue() - 0.5);
#endif
    return float4(_ObjectId, _PassValue, 1, 1);
}

half4 OmniPickingPickFrag(OmniPickingVaryings input) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(input);
#ifdef SCALESPACE_RADIAL_TMP_LABEL_VISIBILITY
    clip(ScaleSpaceRadialLabelVisibleValue() - 0.5);
#endif
    return _SelectionID;
}

#endif // OMNI_RADIAL_PICKING_PASS_INCLUDED
