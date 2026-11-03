#ifndef OMNI_RADIAL_SHADOW_CASTER_HOOKS_INCLUDED
#define OMNI_RADIAL_SHADOW_CASTER_HOOKS_INCLUDED

// 変換した独自ShaderのShadowCaster passへ、パッチャーがCore.hlslの直後に挿入します。
// caster位置を、影受けと同じ OmniRadialShadowPhysicalPosition へ揃えます（Radial写像は掛けません）。
// 呼出し側の TransformObjectToWorld / GetVertexPositionInputs だけが対象です。別のHLSLファイルの中で
// 呼ばれているものは差し替わらないので、そのファイルを使うpassはURP標準ShadowCasterPass.hlslの置換か
// 専用の書換え規則が必要です。
#include "RadialInject.hlsl"

VertexPositionInputs OmniRadialShadowCasterVertexPositionInputs(float3 positionOS)
{
    VertexPositionInputs inputs = GetVertexPositionInputs(positionOS);
    inputs.positionWS = OmniRadialShadowPhysicalPosition(positionOS);
    inputs.positionVS = TransformWorldToView(inputs.positionWS);
    inputs.positionCS = TransformWorldToHClip(inputs.positionWS);
    float4 ndc = inputs.positionCS * 0.5f;
    inputs.positionNDC.xy = float2(ndc.x, ndc.y * _ProjectionParams.x) + ndc.w;
    inputs.positionNDC.zw = inputs.positionCS.zw;
    return inputs;
}

#define TransformObjectToWorld(positionOS) OmniRadialShadowPhysicalPosition(positionOS)
#define GetVertexPositionInputs(positionOS) OmniRadialShadowCasterVertexPositionInputs(positionOS)

#endif
