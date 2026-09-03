// URP の頂点入口を、Logical camera-relative Radial投影へ揃える共有フックです。
//
// Radial対象ではラスタ用のpositionWSだけがcamera-relative mapped座標です。
// ライティングへ渡す物理world位置・法線・視線方向は別の契約で保持します。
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

#if defined(OMNI_RADIAL_SHADERGRAPH_PATH)
    // GraphのpositionWSはPBR/SH/Probeへ渡す物理値にする一方、positionCSは同じ頂点で
    // 計算したmapped値をそのまま保持します。後段のTransformWorldToHClipフックが
    // このclipを採用するため、物理worldを再びmapped位置として扱いません。
    _OmniRadialGraphMappedPositionCS = o.positionCS;
    _OmniRadialGraphLogicalViewDirection =
        ScaleSpaceRadialObjectToLogicalViewDirection(positionOS);
    o.positionWS = _OmniRadialTrueWS;
#endif

    float4 ndc = o.positionCS * 0.5f;
    o.positionNDC.xy =
        float2(ndc.x, ndc.y * _ProjectionParams.x) + ndc.w;
    o.positionNDC.zw = o.positionCS.zw;
    return o;
}

VertexNormalInputs OmniGetMappedVertexNormalInputs(float3 normalOS)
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

VertexNormalInputs OmniGetMappedVertexNormalInputs(float3 normalOS, float4 tangentOS)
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

// PBR/SH/Probe/VertexLightingへ渡す論理基底です。Radial Jacobianは投影後の
// 幾何診断にだけ適用し、Unityの物理ライティング法線へは適用しません。
VertexNormalInputs OmniGetLogicalVertexNormalInputs(float3 normalOS)
{
    if (!ScaleSpaceRadialUsesAnyTransform())
    {
        return GetVertexNormalInputs(normalOS);
    }

    VertexNormalInputs tbn;
    tbn.normalWS = real3(ScaleSpaceRadialObjectToLogicalNormal(normalOS));
    tbn.tangentWS = real3(1.0, 0.0, 0.0);
    tbn.bitangentWS = real3(0.0, 1.0, 0.0);
    return tbn;
}

VertexNormalInputs OmniGetLogicalVertexNormalInputs(float3 normalOS, float4 tangentOS)
{
    if (!ScaleSpaceRadialUsesAnyTransform())
    {
        return GetVertexNormalInputs(normalOS, tangentOS);
    }

    VertexNormalInputs tbn;
    float3 logicalNormal = ScaleSpaceRadialObjectToLogicalNormal(normalOS);
    float3 logicalTangent = ScaleSpaceRadialObjectToLogicalDirection(tangentOS.xyz);
    real sign = real(tangentOS.w) * GetOddNegativeScale();
    tbn.normalWS = real3(logicalNormal);
    tbn.tangentWS = real3(logicalTangent);
    tbn.bitangentWS = real3(cross(logicalNormal, logicalTangent)) * sign;
    return tbn;
}
// URPの汎用GetVertexNormalInputsは、Physical Lighting Dataの入口です。
// Radial変換は投影・ラスタ深度だけを変え、PBR/SH/Probe/Shadowへ渡す法線/TBNを
// Jacobianで変形しません。従来のJacobian版は診断用の明示入口へ隔離しています。
VertexNormalInputs OmniGetVertexNormalInputs(float3 normalOS)
{
    return OmniGetLogicalVertexNormalInputs(normalOS);
}

VertexNormalInputs OmniGetVertexNormalInputs(float3 normalOS, float4 tangentOS)
{
    return OmniGetLogicalVertexNormalInputs(normalOS, tangentOS);
}

// Mapped法線/TBNは、変形後の幾何面を可視化する診断・境界表示だけが明示的に使用します。
// Lit/ShaderGraphの汎用入口からは参照しないでください。
// ShaderGraphのBuildVaryingsがGetVertexPositionInputs後のpositionWSを再投影するための入口です。
// Use=0ではnative world値をそのまま元のTransformWorldToHClipへ戻し、相対値として誤解釈しません。
float4 OmniWarpWorldToHClip(float3 positionWS)
{
#if defined(OMNI_RADIAL_SHADERGRAPH_PATH)
    if (ScaleSpaceRadialUsesAnyTransform())
    {
        // BuildVaryingsはGetVertexPositionInputs直後にここを呼ぶため、同じ頂点で
        // 保存したmapped clipを返します。physical positionWSを再写像しません。
        return _OmniRadialGraphMappedPositionCS;
    }
#endif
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

// 物理ライティング用の視線方向は、巨大な絶対world値同士を減算しません。
// Radial経路では既存のcamera-relative論理ベクトル、native経路ではURP標準を使います。
float3 OmniGetLogicalViewDirection(float3 positionOS)
{
    return ScaleSpaceRadialUsesAnyTransform()
        ? ScaleSpaceRadialObjectToLogicalViewDirection(positionOS)
        : GetWorldSpaceNormalizeViewDir(TransformObjectToWorld(positionOS));
}

// ShaderGraphのfragment側には頂点invocationのstatic値は存在しません。物理world
// positionWSからURP標準と同じ視線を再構成し、未初期化staticによる黒潰れ・ハイライト
// 消失を防ぎます。論理positionOSを必要とする経路は専用Lit sidecarのvaryingを使います。
float3 OmniGetPhysicalViewDir(float3 positionWS)
{
    if (IsPerspectiveProjection())
    {
        return GetCurrentViewPosition() - positionWS;
    }

    return -GetViewForwardDir();
}

float3 OmniGetPhysicalNormalizeViewDir(float3 positionWS)
{
    return ScaleSpaceRadialSafeNormalize(
        OmniGetPhysicalViewDir(positionWS),
        ScaleSpaceRadialSafeNormalize(-GetViewForwardDir(), float3(0.0f, 0.0f, 1.0f)));
}

float3 OmniGetRadialAwareNormalizeViewDir(float3 positionWS)
{
#if defined(OMNI_RADIAL_GRAPH_FRAGMENT_VIEW) && defined(SHADER_STAGE_FRAGMENT)
    // GraphのEmission恒等ノードが同一fragment invocationで保存したLogical視線を
    // PBRへ渡します。未実行・非Radial時はphysical viewへ安全に縮退します。
    if (ScaleSpaceRadialUsesAnyTransform() &&
        _OmniRadialGraphFragmentLogicalViewDirectionValid > 0.5f)
    {
        return ScaleSpaceRadialSafeNormalize(
            _OmniRadialGraphFragmentLogicalViewDirection,
            OmniGetPhysicalNormalizeViewDir(positionWS));
    }
#endif
#if defined(OMNI_RADIAL_SHADERGRAPH_PATH) && defined(SHADER_STAGE_VERTEX)
    // BuildVaryings内の頂点SH/tangent計算だけは、同じ頂点で求めた論理視線を使います。
    if (ScaleSpaceRadialUsesAnyTransform())
    {
        return _OmniRadialGraphLogicalViewDirection;
    }
#endif
    return ScaleSpaceRadialUsesAnyTransform()
        ? OmniGetPhysicalNormalizeViewDir(positionWS)
        : GetWorldSpaceNormalizeViewDir(positionWS);
}

float3 OmniGetRadialAwareViewDir(float3 positionWS)
{
    return ScaleSpaceRadialUsesAnyTransform()
        ? OmniGetPhysicalViewDir(positionWS)
        : GetWorldSpaceViewDir(positionWS);
}

// ShaderGraph BuildVaryingsが呼ぶTransformObjectToWorld*は、Radial対象だけ
// Logical基底へ差し替えます。関数名マクロは1引数/2引数のURP overloadを壊しません。
float3 OmniGetLogicalObjectToWorldNormal(float3 normalOS, bool doNormalize = true)
{
    if (!ScaleSpaceRadialUsesAnyTransform())
    {
        return TransformObjectToWorldNormal(normalOS, doNormalize);
    }

    float3 logicalNormal = ScaleSpaceRadialObjectToLogicalNormal(normalOS);
    return doNormalize
        ? ScaleSpaceRadialSafeNormalize(logicalNormal, normalOS)
        : logicalNormal;
}

float3 OmniGetLogicalObjectToWorldDir(float3 directionOS, bool doNormalize = true)
{
    if (!ScaleSpaceRadialUsesAnyTransform())
    {
        return TransformObjectToWorldDir(directionOS, doNormalize);
    }

    float3 logicalDirection = ScaleSpaceRadialObjectToLogicalDirection(directionOS);
    return doNormalize
        ? ScaleSpaceRadialSafeNormalize(logicalDirection, directionOS)
        : logicalDirection;
}

// 定義より後に読まれるURP passだけを差し替える。generic world->clip の再warpはしない。
#define GetVertexPositionInputs(positionOS) OmniGetVertexPositionInputs(positionOS)
// Unity の ShaderLab preprocessor は可変長マクロをサポートしない。
// 関数名だけを置換すれば、1引数/2引数の overload は呼び出し時にそのまま解決される。
#define GetVertexNormalInputs OmniGetVertexNormalInputs
#define TransformObjectToHClip(positionOS) OmniWarpObjectToHClip(positionOS)
#define TransformObjectToWorldNormal OmniGetLogicalObjectToWorldNormal
#define TransformObjectToWorldDir OmniGetLogicalObjectToWorldDir
#define GetWorldSpaceNormalizeViewDir(positionWS) OmniGetRadialAwareNormalizeViewDir(positionWS)
#define GetWorldSpaceViewDir(positionWS) OmniGetRadialAwareViewDir(positionWS)

// ShaderGraphはGetVertexPositionInputsの返すpositionWSを直後に再投影する。
// その値はすでにcamera-relative mappedなので、Unityのtranslation付きVPを通さず共通helperへ渡す。
#if defined(OMNI_RADIAL_SHADERGRAPH_PATH)
    #define TransformWorldToHClip(positionWS) OmniWarpWorldToHClip(positionWS)
#endif

#endif // UNIVERSAL_PIPELINE_CORE_INCLUDED && !OMNI_RADIAL_HOOKS_DISABLED

#endif // OMNI_RADIAL_VERTEX_HOOKS_INCLUDED
