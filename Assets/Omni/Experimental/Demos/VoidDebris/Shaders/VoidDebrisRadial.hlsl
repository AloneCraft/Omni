// 動くブロックの頂点と深度の共通部分(Radial 対応)。ForwardLit・DepthOnly・DepthNormals の 3 つのパスが、同じ式で位置と深度を決める
// (Depth Priming を使うので、前段と本描画の深度が 1 ビットもずれてはいけない)。
// 前提: Core.hlsl(ForwardLit は Lighting.hlsl も)と RadialInject.hlsl を、この順で include 済み。VoidDebrisInstanced.shader の HLSLINCLUDE で
// Attributes・DebrisPose・_DebrisLocalOrigin を宣言済み。
//
// 2 つの描き方に使う:
//  - Radial の描画: 位置はアンカー(アリーナの原点)からの局所座標(_DebrisLocalOrigin を引いた値)。OmniRadialInvariantLogicalClip で写す。
//  - Radial でない描画(Graphics.RenderMeshIndirect): _DebrisLocalOrigin は 0。位置は Unity のワールド座標のまま、TransformWorldToHClip で写す。
#ifndef OMNI_PCGWFC_VOID_DEBRIS_RADIAL_INCLUDED
#define OMNI_PCGWFC_VOID_DEBRIS_RADIAL_INCLUDED

struct DebrisVaryings
{
    float4 positionCS : SV_POSITION;
    // 論理 eye 相対位置(仮数・指数でなく、深度の復元に使う同次の値)。Radial の描画だけで使う。
    float4 depthPosition : TEXCOORD0;
    // 面の上で変化する値に掛ける同次 w。fragment で割って、物理 clip-W の補間へ戻す(Radial でないときは 1)。
    float3 normal : TEXCOORD1;
    float3 worldPosition : TEXCOORD2;
    float weight : TEXCOORD3;
    half shade : TEXCOORD4;
};

DebrisVaryings DebrisVertex(Attributes input)
{
    float3 positionOS, normalOS;
    DebrisPose(input, positionOS, normalOS);
    DebrisVaryings output = (DebrisVaryings)0;
    output.worldPosition = positionOS + _DebrisLocalOrigin.xyz;
    float3 normalWS = normalOS;
    output.weight = 1.0;
    if (OmniRadialUsesLogicalTransform())
    {
        output.positionCS = OmniRadialInvariantLogicalClip(positionOS);
        normalWS = OmniRadialObjectToLogicalNormal(normalOS);
        output.depthPosition = OmniRadialInvariantDepthPosition(positionOS);
        output.weight = output.depthPosition.w;
    }
    else
    {
        output.positionCS = TransformWorldToHClip(output.worldPosition);
        output.depthPosition = float4(positionOS, 1.0);
    }
    output.normal = normalWS * output.weight;
    // ブロックごとに、明るさを少し変える(同じ色の塊が平らに見えないように)。
    output.shade = (half)(0.9 + 0.1 * frac(sin((float)input.instanceID * 12.9898) * 43758.5453));
    return output;
}

float3 DebrisNormal(DebrisVaryings input)
{
    return normalize(input.normal * rcp(max(input.weight, 1.0e-30)));
}

float DebrisDepth(DebrisVaryings input)
{
    return OmniRadialResolveFragmentDepth(input.depthPosition, input.positionCS.z);
}

// 照明に使う物理の位置(影の受け取りと同じ空間)。Radial の写像は掛けない。
float3 DebrisLightingPosition(DebrisVaryings input)
{
    float3 position = input.worldPosition;
    if (OmniRadialUsesLogicalTransform())
    {
        position = OmniRadialShadowPhysicalPosition(input.depthPosition.xyz / max(input.depthPosition.w, 1.0e-30));
    }
    return position;
}

#endif
