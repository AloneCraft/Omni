// FIXTURE の include（H_RelativeIncludeChain）。相対 include の連鎖の2段目。頂点のクリップ座標は GetVertexPositionInputs 経由。
#ifndef OMNI_FIXTURE_CHAIN_HELPERS_INCLUDED
#define OMNI_FIXTURE_CHAIN_HELPERS_INCLUDED

float4 ChainClipPosition(float3 positionOS)
{
    return GetVertexPositionInputs(positionOS).positionCS;
}

half4 ChainTint(half4 color)
{
    return half4(color.rgb * 0.9, color.a);
}

#endif
