// URP の頂点入口を、Logical camera-relative Radial投影へ揃える共有フックです。
//
// Radial対象では絶対float worldを経由しません。positionWS は互換上の名称のまま、
// 実体は objectMapped-eyeMapped の camera-relative mapped 座標です。
#ifndef OMNI_RADIAL_VERTEX_HOOKS_INCLUDED
#define OMNI_RADIAL_VERTEX_HOOKS_INCLUDED

#if !defined(SCALESPACE_RADIAL_INJECT_INCLUDED)
    #error "RadialVertexHooks.hlsl requires RadialInject.hlsl before inclusion."
#endif

#if defined(UNIVERSAL_PIPELINE_CORE_INCLUDED) && !defined(OMNI_RADIAL_HOOKS_DISABLED)

// ShadowCasterは非warpのままなので、受け手側専用sidecarが参照する物理world値だけを保持します。
// 表示・Depth・Pickingの位置としては使いません。
static float3 _OmniRadialTrueWS;
static float3 _OmniRadialSampleDirection;
static float _OmniRadialSampleTangentialLog2;
static float _OmniRadialSampleRadialLog2;
static float _OmniRadialHasSample;

void OmniStoreRadialSample(RadialMapSample sample)
{
    _OmniRadialSampleDirection = sample.direction;
    _OmniRadialSampleTangentialLog2 = sample.log2TangentialScale;
    _OmniRadialSampleRadialLog2 = sample.log2RadialScale;
    _OmniRadialHasSample = 1.0f;
}

RadialMapSample OmniLoadRadialSample()
{
    RadialMapSample sample;
    sample.mappedRelative = float3(0.0f, 0.0f, 0.0f);
    sample.direction = _OmniRadialSampleDirection;
    sample.log2Distance = 0.0f;
    sample.log2TangentialScale = _OmniRadialSampleTangentialLog2;
    sample.log2RadialScale = _OmniRadialSampleRadialLog2;
    return sample;
}

// Object -> camera-relative mapped -> projection。
// UseRadialTransform=0 は絶対floatを誤解釈せず、native Unity非warpへ確実に縮退します。
float4 OmniWarpObjectToHClip(float3 positionOS)
{
    if (!ScaleSpaceRadialUsesAnyTransform())
    {
        return TransformObjectToHClip(positionOS);
    }

    return ScaleSpaceRadialCameraRelativeToHClip(
        ScaleSpaceRadialObjectToCameraRelative(positionOS));
}

VertexPositionInputs OmniGetVertexPositionInputs(float3 positionOS)
{
    _OmniRadialTrueWS = TransformObjectToWorld(positionOS);
    _OmniRadialHasSample = 0.0f;

    if (!ScaleSpaceRadialUsesAnyTransform())
    {
        return GetVertexPositionInputs(positionOS);
    }

    RadialMapSample sample = ScaleSpaceRadialObjectSample(positionOS);
    OmniStoreRadialSample(sample);

    float3 cameraRelative =
        ScaleSpaceRadialObjectMappedRelativeFromSample(positionOS, sample) -
        ScaleSpaceRadialEyeSample().mappedRelative;

    VertexPositionInputs o;
    o.positionWS = cameraRelative;
    o.positionVS = ScaleSpaceRadialCameraRelativeToView(cameraRelative);
    o.positionCS = ScaleSpaceRadialCameraRelativeToHClip(cameraRelative);

    float4 ndc = o.positionCS * 0.5f;
    o.positionNDC.xy =
        float2(ndc.x, ndc.y * _ProjectionParams.x) + ndc.w;
    o.positionNDC.zw = o.positionCS.zw;
    return o;
}

VertexNormalInputs OmniGetVertexNormalInputs(float3 normalOS)
{
    if (!ScaleSpaceRadialUsesAnyTransform())
    {
        return GetVertexNormalInputs(normalOS);
    }

    VertexNormalInputs tbn;
    RadialMapSample sample = OmniLoadRadialSample();
    float3 logicalNormal = ScaleSpaceRadialObjectToLogicalNormal(normalOS);
    tbn.tangentWS = real3(1.0, 0.0, 0.0);
    tbn.bitangentWS = real3(0.0, 1.0, 0.0);
    tbn.normalWS = real3(
        _OmniRadialHasSample > 0.5f &&
        ScaleSpaceRadialUseRigidAnchorValue() <= 0.5f
            ? RadialApplyJacobianInverseTranspose(logicalNormal, sample)
            : logicalNormal);
    return tbn;
}

VertexNormalInputs OmniGetVertexNormalInputs(float3 normalOS, float4 tangentOS)
{
    if (!ScaleSpaceRadialUsesAnyTransform())
    {
        return GetVertexNormalInputs(normalOS, tangentOS);
    }

    VertexNormalInputs tbn;
    RadialMapSample sample = OmniLoadRadialSample();
    float3 logicalNormal = ScaleSpaceRadialObjectToLogicalNormal(normalOS);
    float3 logicalTangent = ScaleSpaceRadialObjectToLogicalDirection(tangentOS.xyz);
    bool applyJacobian =
        _OmniRadialHasSample > 0.5f &&
        ScaleSpaceRadialUseRigidAnchorValue() <= 0.5f;
    float3 normalMapped = applyJacobian
        ? RadialApplyJacobianInverseTranspose(logicalNormal, sample)
        : logicalNormal;
    float3 tangentMapped = applyJacobian
        ? RadialApplyJacobianForward(logicalTangent, sample)
        : logicalTangent;
    float tangentLengthSquared = dot(tangentMapped, tangentMapped);
    tangentMapped = tangentLengthSquared > 0.0f
        ? tangentMapped * rsqrt(tangentLengthSquared)
        : logicalTangent;

    real sign = real(tangentOS.w) * GetOddNegativeScale();
    tbn.normalWS = real3(normalMapped);
    tbn.tangentWS = real3(tangentMapped);
    tbn.bitangentWS =
        real3(cross(normalMapped, tangentMapped)) * sign;
    return tbn;
}

// ShaderGraphのBuildVaryingsがGetVertexPositionInputs後のpositionWSを再投影するための入口です。
// Use=0ではnative world値をそのまま元のTransformWorldToHClipへ戻し、相対値として誤解釈しません。
float4 OmniWarpWorldToHClip(float3 positionWS)
{
    return ScaleSpaceRadialUsesAnyTransform()
        ? ScaleSpaceRadialCameraRelativeToHClip(positionWS)
        : TransformWorldToHClip(positionWS);
}

// positionWS はcamera-relative mapped値なので、view方向も絶対camera位置ではなく原点から求めます。
float3 OmniGetCameraRelativeViewDir(float3 cameraRelative)
{
    float lengthSquared = dot(cameraRelative, cameraRelative);
    return lengthSquared > 0.0f
        ? -cameraRelative * rsqrt(lengthSquared)
        : float3(0.0f, 0.0f, 1.0f);
}

float3 OmniGetRadialAwareNormalizeViewDir(float3 positionWS)
{
    return ScaleSpaceRadialUsesAnyTransform()
        ? OmniGetCameraRelativeViewDir(positionWS)
        : GetWorldSpaceNormalizeViewDir(positionWS);
}

float3 OmniGetRadialAwareViewDir(float3 positionWS)
{
    return ScaleSpaceRadialUsesAnyTransform()
        ? -positionWS
        : GetWorldSpaceViewDir(positionWS);
}

// 定義より後に読まれるURP passだけを差し替える。generic world->clip の再warpはしない。
#define GetVertexPositionInputs(positionOS) OmniGetVertexPositionInputs(positionOS)
// Unity の ShaderLab preprocessor は可変長マクロをサポートしない。
// 関数名だけを置換すれば、1引数/2引数の overload は呼び出し時にそのまま解決される。
#define GetVertexNormalInputs OmniGetVertexNormalInputs
#define TransformObjectToHClip(positionOS) OmniWarpObjectToHClip(positionOS)
#define GetWorldSpaceNormalizeViewDir(positionWS) OmniGetRadialAwareNormalizeViewDir(positionWS)
#define GetWorldSpaceViewDir(positionWS) OmniGetRadialAwareViewDir(positionWS)

// ShaderGraphはGetVertexPositionInputsの返すpositionWSを直後に再投影する。
// その値はすでにcamera-relative mappedなので、Unityのtranslation付きVPを通さず共通helperへ渡す。
#if defined(OMNI_RADIAL_SHADERGRAPH_PATH)
    #define TransformWorldToHClip(positionWS) OmniWarpWorldToHClip(positionWS)
#endif

#endif // UNIVERSAL_PIPELINE_CORE_INCLUDED && !OMNI_RADIAL_HOOKS_DISABLED

#endif // OMNI_RADIAL_VERTEX_HOOKS_INCLUDED
