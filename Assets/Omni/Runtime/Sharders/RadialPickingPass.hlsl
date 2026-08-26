// Scene ViewのPicking / SceneSelection用。可視描画と同じcamera-relative Radial投影を使います。
#ifndef OMNI_RADIAL_PICKING_PASS_INCLUDED
#define OMNI_RADIAL_PICKING_PASS_INCLUDED

float _ObjectId;
float _PassValue;
float4 _SelectionID;

struct OmniPickingAttributes
{
    float4 positionOS : POSITION;
};

struct OmniPickingVaryings
{
    float4 positionCS : SV_POSITION;
};

OmniPickingVaryings OmniPickingVert(OmniPickingAttributes input)
{
    OmniPickingVaryings output = (OmniPickingVaryings)0;
    output.positionCS = ScaleSpaceRadialUsesLogicalTransform()
        ? ScaleSpaceRadialCameraRelativeToHClip(
            ScaleSpaceRadialObjectToCameraRelative(input.positionOS.xyz))
        : TransformObjectToHClip(input.positionOS.xyz);
    return output;
}

half4 OmniPickingSelectionFrag(OmniPickingVaryings input) : SV_Target
{
#ifdef SCALESPACE_RADIAL_TMP_LABEL_VISIBILITY
    clip(_RadialGlobal_LabelVisible - 0.5);
#endif
    return float4(_ObjectId, _PassValue, 1, 1);
}

half4 OmniPickingPickFrag(OmniPickingVaryings input) : SV_Target
{
#ifdef SCALESPACE_RADIAL_TMP_LABEL_VISIBILITY
    clip(_RadialGlobal_LabelVisible - 0.5);
#endif
    return _SelectionID;
}

#endif // OMNI_RADIAL_PICKING_PASS_INCLUDED
