// EarthToMoon2の地表(EarthSurfaceLit)と月面(LunarSurfaceLit)で、深度を書くパス(ForwardLit、DepthOnly、DepthNormals)の
// クリップ座標とSV_Depthをビット単位で一致させます。RadialInject.hlslの後に読み込みます。
//
// 既定のレンダラー(PC_High_Renderer)はDepth Priming(Forced)のため、DepthOnly/DepthNormalsで深度を先に書き、
// ForwardLitはZTest Equalで描かれます。同じ式でもパスごとに別々にコンパイルされると、積和の融合や演算順の違いで
// 1ulpずれることがあり、ずれた画素はForwardLitが描かれず、カメラの背景色が穴として残りました
// (観測: 海面の画素の約9%、遠いほど多い。大気の合成を重ねると水平線の点状のノイズに見えた)。
// preciseで、これらの値を作る演算の並べ替えと融合を禁じます。各パスは必ずこの関数を通して計算します。
#ifndef E2_DEPTH_INVARIANCE_INCLUDED
#define E2_DEPTH_INVARIANCE_INCLUDED

// Logical(Radial)経路のクリップ座標。
float4 E2InvariantLogicalClip(float3 positionOS)
{
    precise float4 positionCS = OmniRadialCameraRelativeToHClip(OmniRadialObjectToCameraRelative(positionOS));
    return positionCS;
}

// Radialを使わない経路のクリップ座標。
float4 E2InvariantObjectClip(float3 positionOS)
{
    precise float4 positionCS = TransformObjectToHClip(positionOS);
    return positionCS;
}

// SV_Depthを復元するための同次object座標(OmniRadialDepthPosition)。
float4 E2InvariantDepthPosition(float3 positionOS)
{
    precise float4 depthPosition = OmniRadialDepthPosition(positionOS);
    return depthPosition;
}

// SV_Depth(OmniRadialResolveFragmentDepth)。
float E2InvariantFragmentDepth(float4 depthPositionOS, float rasterDepth)
{
    precise float depth = OmniRadialResolveFragmentDepth(depthPositionOS, rasterDepth);
    return depth;
}

#endif
