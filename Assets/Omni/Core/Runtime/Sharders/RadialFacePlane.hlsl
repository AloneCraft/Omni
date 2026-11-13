#ifndef OMNI_VERIFICATION_RADIAL_FACE_PLANE_INCLUDED
#define OMNI_VERIFICATION_RADIAL_FACE_PLANE_INCLUDED

// 検証用(段階 1): Radial の奥行き・照明の位置・模様を「面と視線の交点」から作ります。
// 設計: Docs/refactoring-designs/20261113-1500-radial-face-plane-depth.md
//
// 現方式は、頂点の位置を GPU に三角形の中で補間させ、画素で位置を戻してから写像・投影します。
// 式は正しいが、三角形が長い(例: 500 km の帯の途中、横 12 m から見る)と補間の桁が足りず、
// どの画素も同じ位置に戻って奥行きが崩れます(Docs/CurrentWork.md の RADIAL-LONG-TRIANGLE-DEPTH-001)。
//
// 新方式は補間に頼りません。頂点は自分の値を補間なし(nointerpolation)で渡し、画素シェーダーが
// 三角形の 3 頂点の値を読みます(GetAttributeAtVertex。DXC と Shader Model 6.1 の barycentrics が要る)。
// 1. 面の向き: 3 頂点の物体座標の外積(物体座標は小さい数なので桁落ちしない。頂点の法線は使わない)。
// 2. 面までの距離: 向きと、カメラに最も近い頂点の Logical のカメラ相対位置の内積。
// 3. 画素の視線(写像は視線方向を保つので、画素の位置と投影行列から作る)と面の交点 X。
// 4. 奥行き: X を写像して投影する(写像以降は現方式と同じ関数)。
// 5. 照明の位置: X(物理 world = カメラ位置 + X)。
// 6. 模様・法線: X の、3 頂点に対する重心座標で 3 頂点の値を重み付けする。
//
// 使う側は、RadialInject.hlsl を先に include し、#pragma use_dxc と #pragma require barycentrics を付けます。

struct OmniFacePlaneVertex
{
    // 物体座標(xyz)。w は使いません。
    float4 positionOS;
    // Logical のカメラ相対位置の仮数(xyz)と指数(w)。
    float4 relative;
};

// 頂点シェーダーで、この頂点の値を作ります。
OmniFacePlaneVertex OmniFacePlaneVertexValues(float3 positionOS)
{
    OmniFacePlaneVertex v;
    v.positionOS = float4(positionOS, 1.0f);
    float3 mantissa;
    float exponent;
    OmniRadialLogicalEyePosition(positionOS, mantissa, exponent);
    v.relative = float4(mantissa, exponent);
    return v;
}

// 新方式を使える表示か(視点が写像の中心にある透視投影で、Logical の座標を使う物体)。
// 使えないとき(俯瞰の表示、正射影、剛体アンカー、Radial 無効)は、現方式の値を使います。
bool OmniFacePlaneActive()
{
    if (!OmniRadialUsesLogicalTransform() || unity_OrthoParams.w > 0.5f ||
        OmniRadialUseRigidAnchorValue() > 0.5f)
        return false;
    RadialMapSample eye = OmniRadialEyeSample();
    return dot(eye.mappedRelative, eye.mappedRelative) <= 1.0e-12f;
}

// 頂点シェーダーの clip 座標を、ラスタで近い面・遠い面に切られない形にします(奥行きは画素で作る)。
// 長い三角形の頂点は、写像後に近い面より手前へ来ることがあり、そのままだと面の一部が欠けます。
float4 OmniFacePlaneRasterClip(float4 positionCS)
{
    if (OmniFacePlaneActive())
        positionCS.z = 0.5f * positionCS.w;
    return positionCS;
}

// 描画先の大きさ(ピクセル)。SV_Position を画面の -1〜1 へ直すのに使う。カメラの描画では URP の _ScaledScreenParams。
// 自分の描画先へ描く経路(GPU ピッカー)は、include の前に定義して差し替える。
#ifndef OMNI_FACE_PLANE_TARGET_SIZE
#define OMNI_FACE_PLANE_TARGET_SIZE _ScaledScreenParams.xy
#endif

// 画素の視線(Logical のカメラ相対の向き。長さは 1 ではない)。
float3 OmniFacePlaneViewRay(float4 positionCS)
{
    float4x4 projection = OMNI_RADIAL_DEPTH_PROJECTION;
    precise float2 ndc = positionCS.xy / OMNI_FACE_PLANE_TARGET_SIZE * 2.0f - 1.0f;
#if UNITY_UV_STARTS_AT_TOP
    ndc.y = -ndc.y;
#endif
    precise float3 viewDirection = float3(
        (ndc.x + projection[0][2]) / projection[0][0],
        (ndc.y + projection[1][2]) / projection[1][1],
        -1.0f);
    // view の行列は直交なので、逆は転置。
    float3 column0 = OmniRadialCameraRelativeToView(float3(1, 0, 0));
    float3 column1 = OmniRadialCameraRelativeToView(float3(0, 1, 0));
    float3 column2 = OmniRadialCameraRelativeToView(float3(0, 0, 1));
    precise float3 ray = float3(
        dot(column0, viewDirection),
        dot(column1, viewDirection),
        dot(column2, viewDirection));
    return ray;
}

struct OmniFacePlaneHit
{
    // 交点が作れたか(視線が面と平行、または交点がカメラの後ろなら false)。
    bool valid;
    // Logical のカメラ相対位置(m)。
    float3 relative;
    // 3 頂点に対する重心座標。
    float3 barycentric;
    // 面の向き(Logical、長さ 1)。
    float3 normal;
};

// 3 頂点の値と画素の位置から、面と視線の交点を求めます。
OmniFacePlaneHit OmniFacePlaneIntersect(
    OmniFacePlaneVertex v0, OmniFacePlaneVertex v1, OmniFacePlaneVertex v2, float4 positionCS)
{
    OmniFacePlaneHit hit = (OmniFacePlaneHit)0;
    precise float3 crossOS = cross(v1.positionOS.xyz - v0.positionOS.xyz, v2.positionOS.xyz - v0.positionOS.xyz);
    if (!(dot(crossOS, crossOS) > 0.0f))
        return hit;
    precise float3 normal = OmniRadialObjectToLogicalNormal(crossOS);

    // 3 頂点の Logical のカメラ相対位置(m)。重心座標と、面までの距離に使う。
    precise float3 r0 = v0.relative.xyz * exp2(v0.relative.w);
    precise float3 r1 = v1.relative.xyz * exp2(v1.relative.w);
    precise float3 r2 = v2.relative.xyz * exp2(v2.relative.w);
    // 面までの距離は、カメラに最も近い頂点から求める(誤差は頂点までの距離に比例する)。
    float d0 = dot(r0, r0), d1 = dot(r1, r1), d2 = dot(r2, r2);
    precise float3 nearest = d0 <= d1 && d0 <= d2 ? r0 : (d1 <= d2 ? r1 : r2);
    precise float distance = dot(normal, nearest);

    precise float3 ray = OmniFacePlaneViewRay(positionCS);
    precise float denominator = dot(normal, ray);
    if (!(abs(denominator) > 0.0f))
        return hit;
    precise float t = distance / denominator;
    if (!(t > 0.0f) || !isfinite(t))
        return hit;
    precise float3 x = ray * t;

    // 重心座標(面の上の点 x に対して、三角形の面積の比)。
    precise float3 e0 = r1 - r0;
    precise float3 e1 = r2 - r0;
    precise float3 ex = x - r0;
    precise float d00 = dot(e0, e0);
    precise float d01 = dot(e0, e1);
    precise float d11 = dot(e1, e1);
    precise float d20 = dot(ex, e0);
    precise float d21 = dot(ex, e1);
    precise float denominatorB = d00 * d11 - d01 * d01;
    precise float b1 = denominatorB != 0.0f ? (d11 * d20 - d01 * d21) / denominatorB : 0.0f;
    precise float b2 = denominatorB != 0.0f ? (d00 * d21 - d01 * d20) / denominatorB : 0.0f;
    hit.barycentric = float3(1.0f - b1 - b2, b1, b2);
    hit.relative = x;
    hit.normal = normal;
    hit.valid = true;
    return hit;
}

// 交点の奥行き(SV_Depth に書く値)。近い面より手前・遠い面より奥は描きません。
float OmniFacePlaneDepth(OmniFacePlaneHit hit)
{
    // Logical の近接面(現方式の OmniRadialResolveFragmentDepth と同じく、写像の前の視線方向の深さで切る)。
    if (_RadialGlobal_LogicalNearClip > 0.0f)
    {
        precise float logicalViewDepth = -OmniRadialCameraRelativeToView(hit.relative).z;
        clip(logicalViewDepth - _RadialGlobal_LogicalNearClip);
    }
    float4 curve = OmniRadialCurveValue();
    RadialMapSample mapped = RadialSampleRelativeExponent(hit.relative, 0.0f, curve.x, curve.y, curve.z, curve.w);
    precise float3 view = OmniRadialCameraRelativeToView(mapped.mappedRelative - OmniRadialEyeSample().mappedRelative);
    clip(-view.z);
    precise float4 projected = mul(OMNI_RADIAL_DEPTH_PROJECTION, float4(view, 1.0f));
    precise float raw = OmniRadialProjectedRawDepth(projected);
    clip(raw);
    clip(1.0f - raw);
    precise float depth = saturate(raw);
    return depth;
}

// 交点の物理 world 位置(照明・影に使う)。
float3 OmniFacePlanePhysicalPosition(OmniFacePlaneHit hit)
{
    return hit.relative + _WorldSpaceCameraPos;
}

// 交点から見たカメラの向き(長さ 1)。
float3 OmniFacePlaneViewDirection(OmniFacePlaneHit hit)
{
    return normalize(-hit.relative);
}

// 3 頂点の値(GetAttributeAtVertex で読んだもの)から交点を求めます。
OmniFacePlaneHit OmniFacePlaneReadHit(float4 facePosition0, float4 facePosition1, float4 facePosition2,
    float4 faceRelative0, float4 faceRelative1, float4 faceRelative2, float4 positionCS)
{
    OmniFacePlaneVertex v0, v1, v2;
    v0.positionOS = facePosition0; v1.positionOS = facePosition1; v2.positionOS = facePosition2;
    v0.relative = faceRelative0; v1.relative = faceRelative1; v2.relative = faceRelative2;
    return OmniFacePlaneIntersect(v0, v1, v2, positionCS);
}

// 画素シェーダーで、Varyings の omniFacePosition・omniFaceRelative(nointerpolation)から交点を求めます。
#define OMNI_FACE_PLANE_READ_HIT(input) OmniFacePlaneReadHit( \
    GetAttributeAtVertex(input.omniFacePosition, 0), GetAttributeAtVertex(input.omniFacePosition, 1), GetAttributeAtVertex(input.omniFacePosition, 2), \
    GetAttributeAtVertex(input.omniFaceRelative, 0), GetAttributeAtVertex(input.omniFaceRelative, 1), GetAttributeAtVertex(input.omniFaceRelative, 2), \
    input.positionCS)

// 補間なしで渡した 3 頂点の値を、交点の重心座標 b で重み付けします。
#define OMNI_FACE_PLANE_LERP(input, member, b) \
    ((b).x * GetAttributeAtVertex(input.member, 0) + (b).y * GetAttributeAtVertex(input.member, 1) + (b).z * GetAttributeAtVertex(input.member, 2))

#endif
