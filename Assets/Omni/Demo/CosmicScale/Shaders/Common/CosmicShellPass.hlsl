// CosmicScale の半透明の殻（コロナ、ブラックホール、体積）の頂点・フラグメントの共通部。
// 殻は単位直径の球（物体空間の半径 0.5）。フラグメントで物理的な視線（物体空間の始点と向き）を復元し、
// float4 CosmicShellShade(CosmicRay ray) が乗算済みアルファの色を返します（このファイルの後に読むファイルで定義）。
// 物体空間のカメラ位置は、Logical の仮数・指数のまま求めた「中心 − 視点」を基底の逆で戻します（_WorldSpaceCameraPos は
// 1e18 m を超えると Unity Transform が仮置きになるため使いません）。頂点で1回求め、補間しない値として渡します。
// 深度は殻の面の深度を SV_Depth に書き、不透明の対数深度と ZTest を合わせます（深度バッファへは書きません）。
// COSMIC_SHELL_OBSERVER_RIGID（ブラックホール）: 俯瞰のワイプなど観察者の目では、殻を頂点ごとに写像せず、中心で写像して中心での接線倍率で
// 剛体として置きます（製品の OmniRadialRigidObjectMappedRelative）。頂点ごとの写像では殻が主カメラの視線方向へ押しつぶされ、物体空間の視線は
// 主カメラの目からしか復元できませんでした（俯瞰に主カメラから見た絵が貼りつき、重力レンズの空の置き換えを止めていた）。剛体なら観察者の目を
// 同じ物体空間へ正確に戻せるので、観察者から見た光線で重力レンズを描けます。
#ifndef COSMIC_SHELL_PASS_INCLUDED
#define COSMIC_SHELL_PASS_INCLUDED

struct CosmicShellAttributes
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionOS : POSITION;
    float3 normalOS   : NORMAL;
};

struct CosmicShellVaryings
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionCS : SV_POSITION;
    float4 positionOS : TEXCOORD0;
    nointerpolation float3 eyeOS : TEXCOORD1;
};

// 物体空間のカメラ位置（単位直径の球の座標）。
float3 CosmicEyeObjectSpace()
{
    if (OmniRadialUsesLogicalTransform() && !OmniRadialUsesSharedUnityTransform())
    {
        float3 mantissa;
        float exponent;
        OmniRadialLogicalEyePosition(float3(0, 0, 0), mantissa, exponent);
        float4 exponents = OmniRadialTransformExponentsValue();
        return OmniRadialInverseDirection(OmniRadialBasis(), -mantissa) * exp2(clamp(exponent - exponents.y, -126.0, 126.0));
    }
    return TransformWorldToObject(GetCameraPositionWS());
}

// 観察者の目で、殻を剛体として置くか（COSMIC_SHELL_OBSERVER_RIGID のシェーダーだけ）。
bool CosmicShellObserverRigid()
{
#if defined(COSMIC_SHELL_OBSERVER_RIGID)
    return OmniRadialUsesLogicalTransform() && !OmniRadialUsesSharedUnityTransform() && CosmicIsObserverPass();
#else
    return false;
#endif
}

// 剛体として置いた物体空間の点の、描画中の目からの写像後の相対位置。
float3 CosmicObserverRigidCameraRelative(float3 positionOS)
{
    return OmniRadialRigidObjectMappedRelative(positionOS) - OmniRadialEyeSample().mappedRelative;
}

// 描画中の目（観察者）の、剛体として置いた物体空間での位置。剛体の写像は「中心 + 列ベクトル × 物体空間の座標」なので、
// 3つの軸の像を列に持つ行列の逆（Cramer の公式）で正確に戻せます。
float3 CosmicObserverRigidEye()
{
    float3 center = OmniRadialRigidObjectMappedRelative(float3(0, 0, 0));
    float3 ax = OmniRadialRigidObjectMappedRelative(float3(1, 0, 0)) - center;
    float3 ay = OmniRadialRigidObjectMappedRelative(float3(0, 1, 0)) - center;
    float3 az = OmniRadialRigidObjectMappedRelative(float3(0, 0, 1)) - center;
    float3 e = OmniRadialEyeSample().mappedRelative - center;
    float det = dot(ax, cross(ay, az));
    return float3(dot(e, cross(ay, az)), dot(ax, cross(e, az)), dot(ax, cross(ay, e))) / det;
}

// 剛体として置いた物体空間の点の深度（SV_Depth と同じ規約の clip z / w）。
float CosmicObserverRigidDepth(float3 positionOS)
{
    float4 clip = OmniRadialCameraRelativeToHClip(CosmicObserverRigidCameraRelative(positionOS));
    return clip.z / clip.w;
}

CosmicShellVaryings CosmicShellVertex(CosmicShellAttributes input)
{
    UNITY_SETUP_INSTANCE_ID(input);
    CosmicShellVaryings output = (CosmicShellVaryings)0;
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    float3 positionOS = input.positionOS.xyz;
    if (CosmicShellObserverRigid())
    {
        output.positionCS = OmniRadialCameraRelativeToHClip(CosmicObserverRigidCameraRelative(positionOS));
        output.positionOS = float4(positionOS, 1);
        output.eyeOS = CosmicObserverRigidEye();
        return output;
    }
    output.positionCS = OmniRadialUsesLogicalTransform() ? CosmicInvariantLogicalClip(positionOS) : CosmicInvariantObjectClip(positionOS);
    output.positionOS = CosmicInvariantDepthPosition(positionOS);
    output.eyeOS = CosmicEyeObjectSpace();
    return output;
}

// 物体空間の視線。origin はカメラ、direction は単位ベクトル、surface はこの画素の殻の面の点。
struct CosmicRay
{
    float3 origin;
    float3 direction;
    float3 surface;
    // 球の中に入る t と出る t（カメラが中にいれば enter = 0）。
    float enter;
    float exit;
    // 画素の角度の大きさ（ラジアン）。
    float pixelAngle;
    // 画面の UV（深度テクスチャの標本化用）。
    float2 screenUV;
};

float4 CosmicShellShade(CosmicRay ray);

void CosmicShellFragment(CosmicShellVaryings input, out half4 outputColor : SV_Target, out float outputDepth : SV_Depth)
{
    UNITY_SETUP_INSTANCE_ID(input);
    float fade = CosmicFade();
    if (fade <= 0.001) discard;
    CosmicRay ray;
    ray.surface = input.positionOS.xyz / input.positionOS.w;
    ray.origin = input.eyeOS;
    float3 toSurface = ray.surface - ray.origin;
    ray.direction = normalize(toSurface);
    float2 hit = CosmicRaySphere(ray.origin, ray.direction, 0.5);
    ray.enter = max(hit.x, 0.0);
    ray.exit = max(hit.y, ray.enter);
    float3 dx = ddx(ray.direction), dy = ddy(ray.direction);
    ray.pixelAngle = max(sqrt(max(dot(dx, dx), dot(dy, dy))), 1e-6);
    ray.screenUV = input.positionCS.xy / _ScaledScreenParams.xy;
    float4 color = CosmicShellShade(ray) * fade;
    outputColor = half4(color);
#if defined(COSMIC_SHELL_CENTER_DEPTH)
    // 境界の球の中心と同じ距離にある、この画素の視線上の点の深度（ブラックホール。球の中にある隣の天体を上書きしないため）。
    // 中心そのものの深度（奥行き z）を全画素に使うと、画面の横にある大きな球（カメラからほぼ真横の中心）では z がほぼ 0 で
    // 深度が最も手前になり、ずっと手前の天体の上に円盤が描かれていました（太陽の段で、はくちょう座A がポルックスの上に出た）。
    float3 centerDistancePoint = ray.origin + ray.direction * length(ray.origin);
    outputDepth = CosmicShellObserverRigid()
        ? CosmicObserverRigidDepth(centerDistancePoint)
        : CosmicInvariantFragmentDepth(float4(centerDistancePoint, 1), input.positionCS.z);
#else
    outputDepth = CosmicInvariantFragmentDepth(input.positionOS, input.positionCS.z);
#endif
}

#endif
