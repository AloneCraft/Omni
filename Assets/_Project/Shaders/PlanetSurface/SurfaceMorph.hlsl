#ifndef OMNI_SURFACE_MORPH_INCLUDED
#define OMNI_SURFACE_MORPH_INCLUDED

// CPU SurfacePatchMorph.ParentWeightと同じ契約。正の期間は分割、負は統合、0は無効です。
float SurfaceParentWeight(float time, float startTime, float signedDuration)
{
    if (signedDuration == 0.0) { return 0.0; }
    float t = saturate((time - startTime) / abs(signedDuration));
    float smooth = t * t * (3.0 - 2.0 * t);
    if (signedDuration < 0.0) { return smooth; }
    return 1.0 - smooth;
}

float3 SurfaceMorphPosition(float3 position, float4 delta, float signedDuration, float time)
{
    return position + delta.xyz * SurfaceParentWeight(time, delta.w, signedDuration);
}

void SurfaceMorphFrame(inout float3 position, inout float3 normal, inout float4 tangent,
    float4 positionDelta, float4 normalDelta, float time)
{
    float weight = SurfaceParentWeight(time, positionDelta.w, normalDelta.w);
    position += positionDelta.xyz * weight;
    normal = normalize(normal + normalDelta.xyz * weight);
    // 法線の補間後にも接線基底を直交させ、材質の法線変換を安定させます。
    tangent.xyz = normalize(tangent.xyz - normal * dot(tangent.xyz, normal));
}

#endif
