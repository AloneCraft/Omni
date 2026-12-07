#ifndef OMNI_RADIAL_TERRAIN_PATCH_NORMALS_INCLUDED
#define OMNI_RADIAL_TERRAIN_PATCH_NORMALS_INCLUDED

TEXTURE2D(_OmniTerrainPatchNormalMap);
SAMPLER(sampler_OmniTerrainPatchNormalMap);
float4 _OmniTerrainPatchNormalUv;

half3 OmniTerrainPatchSampleNormal(float2 uv)
{
    float2 sampleCoords = uv * _OmniTerrainPatchNormalUv.xy + _OmniTerrainPatchNormalUv.zw;
    half3 normalOS = normalize(SAMPLE_TEXTURE2D(_OmniTerrainPatchNormalMap,
        sampler_OmniTerrainPatchNormalMap, sampleCoords).rgb * 2 - 1);
    return TransformObjectToWorldNormal(normalOS);
}

half3 OmniTerrainPatchBaseNormal(float2 uv, half3 fallbackNormalWS)
{
    UNITY_BRANCH
    if (_OmniTerrainPatchNormalUv.x > 0)
        return OmniTerrainPatchSampleNormal(uv);
    return fallbackNormalWS;
}

half3x3 OmniTerrainPatchTangentToWorld(float2 uv, half3x3 fallbackBasis)
{
    UNITY_BRANCH
    if (_OmniTerrainPatchNormalUv.x > 0)
    {
        half3 normalWS = OmniTerrainPatchSampleNormal(uv);
        half3 tangentWS = cross(GetObjectToWorldMatrix()._13_23_33, normalWS);
        return half3x3(-tangentWS, cross(normalWS, tangentWS), normalWS);
    }
    return fallbackBasis;
}

#endif
