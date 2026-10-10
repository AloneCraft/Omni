#ifndef OMNI_SURFACE_PICKING_INCLUDED
#define OMNI_SURFACE_PICKING_INCLUDED
#include "Assets/Omni/Core/Runtime/Sharders/RadialPickingPass.hlsl"

// Omni共通選択処理には手を加えず、同じ補間済み位置を渡します。
struct SurfacePickingAttributes
{
    float4 positionOS : POSITION;
    float4 morphPosition : TEXCOORD3;
    float4 morphNormal : TEXCOORD4;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

OmniPickingVaryings SurfacePickingVert(SurfacePickingAttributes input)
{
    UNITY_SETUP_INSTANCE_ID(input);
    OmniPickingAttributes picked = (OmniPickingAttributes)0;
    UNITY_TRANSFER_INSTANCE_ID(input, picked);
    picked.positionOS = input.positionOS;
    picked.positionOS.xyz = SurfaceMorphPosition(input.positionOS.xyz,
        input.morphPosition, input.morphNormal.w, _Time.y);
    return OmniPickingVert(picked);
}

#endif
