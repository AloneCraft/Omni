// Scene ViewのPicking / SceneSelection用。可視描画と同じcamera-relative Radial投影を使います。
#ifndef OMNI_RADIAL_PICKING_PASS_INCLUDED
#define OMNI_RADIAL_PICKING_PASS_INCLUDED

#ifndef OMNI_PICKING_RASTER_CLIP
#define OMNI_PICKING_RASTER_CLIP(value) (value)
#endif
#ifndef OMNI_PICKING_FRAGMENT_DEPTH
#define OMNI_PICKING_FRAGMENT_DEPTH(position, raster) OmniRadialResolveFragmentDepth(position, raster)
#endif

float _ObjectId;
float _PassValue;
float4 _SelectionID;

struct OmniPickingAttributes
{
    float4 positionOS : POSITION;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

// OMNI_FACE_PLANE_PICKING: 見えている描画が交点方式(面と視線の交点、RadialFacePlane.hlsl)の SubShader では、
// 選択の奥行きも同じ交点から作る(表示と選択は同じ空間の約束を満たす)。DXC と barycentrics が要る。
#if defined(OMNI_FACE_PLANE_PICKING)
#include "RadialFacePlane.hlsl"
#endif

struct OmniPickingVaryings
{
    float4 positionCS : SV_POSITION;
    float4 positionOS : TEXCOORD0;
#if defined(OMNI_FACE_PLANE_PICKING)
    nointerpolation float4 omniFacePosition : TEXCOORD1;
    nointerpolation float4 omniFaceRelative : TEXCOORD2;
#endif

    UNITY_VERTEX_INPUT_INSTANCE_ID
};

// 交点方式の選択の奥行き(交点から作る)。交点方式を使える表示なら true を返し、交点が作れない画素は描かない。
bool OmniPickingFacePlaneDepth(OmniPickingVaryings input, out float depth)
{
    depth = 0.0f;
#if defined(OMNI_FACE_PLANE_PICKING)
    if (OmniFacePlaneActive())
    {
        OmniFacePlaneHit hit = OMNI_FACE_PLANE_READ_HIT(input);
        if (!hit.valid) clip(-1.0f);
        depth = OmniFacePlaneDepth(hit);
        return true;
    }
#endif
    return false;
}

OmniPickingVaryings OmniPickingVert(OmniPickingAttributes input)
{
    UNITY_SETUP_INSTANCE_ID(input);
    OmniPickingVaryings output = (OmniPickingVaryings)0;
    UNITY_TRANSFER_INSTANCE_ID(input, output);
#if defined(OMNI_RADIAL_PICKER_PROJECTION)
    precise float4 positionCS = OmniRadialUsesLogicalTransform()
        ? mul(_OmniPickerProjection, float4(OmniRadialCameraRelativeToView(
            OmniRadialObjectToCameraRelative(input.positionOS.xyz)), 1.0f))
        : mul(_OmniPickerViewProjection, mul(unity_ObjectToWorld, input.positionOS));
#else
    precise float4 positionCS = OmniRadialUsesLogicalTransform()
        ? OmniRadialInvariantLogicalClip(input.positionOS.xyz)
        : OmniRadialInvariantObjectClip(input.positionOS.xyz);
#endif
    output.positionCS = OMNI_PICKING_RASTER_CLIP(positionCS);
    output.positionOS = OmniRadialInvariantDepthPosition(input.positionOS.xyz);
#if defined(OMNI_FACE_PLANE_PICKING)
    OmniFacePlaneVertex face = OmniFacePlaneVertexValues(input.positionOS.xyz);
    output.omniFacePosition = face.positionOS;
    output.omniFaceRelative = face.relative;
    output.positionCS = OmniFacePlaneRasterClip(output.positionCS);
#endif
    return output;
}

void OmniPickingSelectionFrag(
    OmniPickingVaryings input,
    out half4 color : SV_Target,
    out float depth : SV_Depth)
{
    UNITY_SETUP_INSTANCE_ID(input);
#ifdef OMNI_RADIAL_TMP_LABEL_VISIBILITY
    clip(OmniRadialLabelVisibleValue() - 0.5);
#endif
    color = float4(_ObjectId, _PassValue, 1, 1);
    if (OmniPickingFacePlaneDepth(input, depth)) return;
    depth = OMNI_PICKING_FRAGMENT_DEPTH(input.positionOS, input.positionCS.z);
}

void OmniPickingPickFrag(
    OmniPickingVaryings input,
    out half4 color : SV_Target,
    out float depth : SV_Depth)
{
    UNITY_SETUP_INSTANCE_ID(input);
#ifdef OMNI_RADIAL_TMP_LABEL_VISIBILITY
    clip(OmniRadialLabelVisibleValue() - 0.5);
#endif
    // BRG / Entities Graphics は unity_EntityId と submesh index から個々の
    // Entity selection ID を解決します。非DOTS variantではURPが
    // unity_SelectionIDを_SelectionIDへ定義するため、GameObject Pickingも同じ式です。
    color = unity_SelectionID;
    if (OmniPickingFacePlaneDepth(input, depth)) return;
    depth = OMNI_PICKING_FRAGMENT_DEPTH(input.positionOS, input.positionCS.z);
}

#endif // OMNI_RADIAL_PICKING_PASS_INCLUDED
