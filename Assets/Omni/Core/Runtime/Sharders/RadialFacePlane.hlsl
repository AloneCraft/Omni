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
// 2. 面までの距離: 物体座標で測る(CPU が「描画の中心を物体座標で表した値」を float×2 で渡す物)。
//    渡されない物は、向きと、カメラに最も近い頂点の Logical のカメラ相対位置の内積(とても長い物では
//    x・y・z が共有する指数が長さで決まり、近くで面ごとずれる)。
//    設計: Docs/refactoring-designs/20261113-2000-face-plane-mesh-space-precision.md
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

// Logical の向き(カメラ相対)を物体座標の向きへ写します(B⁻¹ · direction)。
// 基底の仮数は全成分で 1 つの指数を共有するので、長さ 10²⁷ m・幅 1 m の物では細い軸の列が 10⁻²⁷ 程度になり、
// 行列式(3 列の積)が float の下限を割ります。列ごとに最大成分で割ってから逆に解き、最後に列の大きさで割ります。
// 解けない(退化した)基底は 0 を返します。
float3 OmniFacePlaneDirectionToObject(float3 direction)
{
    float3x3 rows = OmniRadialBasis();
    float3 column0 = float3(rows[0][0], rows[1][0], rows[2][0]);
    float3 column1 = float3(rows[0][1], rows[1][1], rows[2][1]);
    float3 column2 = float3(rows[0][2], rows[1][2], rows[2][2]);
    float3 size = float3(
        max(max(abs(column0.x), abs(column0.y)), abs(column0.z)),
        max(max(abs(column1.x), abs(column1.y)), abs(column1.z)),
        max(max(abs(column2.x), abs(column2.y)), abs(column2.z)));
    precise float3 c0 = column0 / max(size.x, 1.0e-38f);
    precise float3 c1 = column1 / max(size.y, 1.0e-38f);
    precise float3 c2 = column2 / max(size.z, 1.0e-38f);
    precise float3 cofactor0 = cross(c1, c2);
    precise float3 cofactor1 = cross(c2, c0);
    precise float3 cofactor2 = cross(c0, c1);
    precise float determinant = dot(c0, cofactor0);
    bool solvable = size.x > 0.0f && size.y > 0.0f && size.z > 0.0f && abs(determinant) > 1.0e-30f;
    precise float3 normalized = float3(
        dot(cofactor0, direction), dot(cofactor1, direction), dot(cofactor2, direction)) /
        (solvable ? determinant : 1.0f);
    // 列の実際の大きさ = 仮数の最大成分 × 2^(基底の指数)。
    precise float3 columnScale = max(size, 1.0e-38f) * exp2(OmniRadialTransformExponentsValue().y);
    precise float3 result = normalized / columnScale;
    return solvable ? result : float3(0.0f, 0.0f, 0.0f);
}

// 3 頂点の値と画素の位置から、面と視線の交点を求めます。
OmniFacePlaneHit OmniFacePlaneIntersect(
    OmniFacePlaneVertex v0, OmniFacePlaneVertex v1, OmniFacePlaneVertex v2, float4 positionCS)
{
    OmniFacePlaneHit hit = (OmniFacePlaneHit)0;
    precise float3 crossOS = cross(v1.positionOS.xyz - v0.positionOS.xyz, v2.positionOS.xyz - v0.positionOS.xyz);
    if (!(dot(crossOS, crossOS) > 0.0f))
        return hit;
    precise float3 normal = OmniRadialObjectToLogicalNormal(crossOS);
    precise float3 ray = OmniFacePlaneViewRay(positionCS);

    // 交点は、次のどちらかの座標系で、視点から見た 3 頂点の位置 p0〜p2 と視線 dir から求める(t は両方で同じ)。
    // - 物体座標: CPU が描画の中心の物体座標(上位 + 下位の float)を渡した物。p = (頂点 - 上位) - 下位。
    //   とても長い物でも、長さ方向の大きな値が側面までの距離に入らない。誤差は Mesh のデータの刻みまで下がる。
    //   新方式が働くのは視点が写像の中心にあるときだけなので、描画の中心 = 視点として扱う。
    // - Logical のカメラ相対(m): 渡されない物(MaterialPropertyBlock、ほかの BRG、DOTS)。
    float4 eyeHigh;
    float3 eyeLow;
    OmniRadialFacePlaneEyeObject(eyeHigh, eyeLow);
    precise float3 rayOS = OmniFacePlaneDirectionToObject(ray);
    bool objectSpace = eyeHigh.w > 0.5f && !OmniRadialUsesCameraFacingLabel() &&
        dot(rayOS, rayOS) > 0.0f && all(isfinite(rayOS));
#if defined(OMNI_FACE_PLANE_NEAREST_VERTEX)
    // 検証用(D06 の左の列): 物体座標の経路を使わず、最も近い頂点から測る(段階 B の前の製品)。
    objectSpace = false;
#endif
    precise float3 p0 = objectSpace ? (v0.positionOS.xyz - eyeHigh.xyz) - eyeLow : v0.relative.xyz * exp2(v0.relative.w);
    precise float3 p1 = objectSpace ? (v1.positionOS.xyz - eyeHigh.xyz) - eyeLow : v1.relative.xyz * exp2(v1.relative.w);
    precise float3 p2 = objectSpace ? (v2.positionOS.xyz - eyeHigh.xyz) - eyeLow : v2.relative.xyz * exp2(v2.relative.w);
    precise float3 planeNormal = objectSpace ? crossOS : normal;
    precise float3 direction = objectSpace ? rayOS : ray;
    // 面までの距離は、視点に最も近い頂点から求める(誤差は頂点までの距離に比例する)。
    float d0 = dot(p0, p0), d1 = dot(p1, p1), d2 = dot(p2, p2);
    precise float3 nearest = d0 <= d1 && d0 <= d2 ? p0 : (d1 <= d2 ? p1 : p2);
    precise float distance = dot(planeNormal, nearest);

    precise float denominator = dot(planeNormal, direction);
    if (!(abs(denominator) > 0.0f))
        return hit;
    precise float t = distance / denominator;
    if (!(t > 0.0f) || !isfinite(t))
        return hit;
    precise float3 x = ray * t;

    // 重心座標(面の上の点に対して、三角形の面積の比)。同じ座標系で求める。
    precise float3 e0 = p1 - p0;
    precise float3 e1 = p2 - p0;
    precise float3 ex = direction * t - p0;
    precise float d00 = dot(e0, e0);
    precise float d01 = dot(e0, e1);
    precise float d11 = dot(e1, e1);
    precise float d20 = dot(ex, e0);
    precise float d21 = dot(ex, e1);
    precise float denominatorB = d00 * d11 - d01 * d01;
    precise float b1 = denominatorB != 0.0f ? (d11 * d20 - d01 * d21) / denominatorB : 0.0f;
    precise float b2 = denominatorB != 0.0f ? (d00 * d21 - d01 * d20) / denominatorB : 0.0f;
    // 物体座標の経路では重心座標が正確なので、三角形の外を指す画素は描かない。とても長い三角形を傾けると、GPU に渡す
    // 頂点の位置(float)の誤差で被覆が本当の三角形からはみ出し、画面の広い範囲を覆うため(D06 の段 3)。隣の三角形との
    // 境目にすき間ができないよう、少しだけ外側まで許す。はみ出しは捨てられるが、足りない被覆は足せない
    // (Docs/refactoring-designs/20261114-0130-long-triangle-near-camera-coverage.md)。
    // 途中で返す形にしている。判定を hit.valid の式に混ぜると、エラーは出ないのに BRG の絵が黒くなった(DXC の出力と推測)。
    if (objectSpace && !(min(min(1.0f - b1 - b2, b1), b2) >= -1.0e-3f))
        return hit;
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

// とても長い三角形の、視点の近くの欠けを埋める Geometry Shader(案 A)。
// 設計: Docs/refactoring-designs/20261114-0130-long-triangle-near-camera-coverage.md
// 頂点の位置は float なので、とても長い三角形を傾けると、ラスタの被覆が本当の三角形から外れ、視点の近くで欠ける(D06 の段 3)。
// 物体座標の経路では、画素が面と視線の交点と「三角形の内か外か」を正確に求めるので、視点の近くを通る長い三角形には
// 画面全体を覆う四角形を足し(元の 3 頂点の値をそのまま持たせ、表裏の両向きで出す)、三角形の外の画素は画素の側で捨てる。
// 長い = 辺の世界の長さが OMNI_FACE_PLANE_COVER_LONG_EDGE を超える。近い = 面までの距離が OMNI_FACE_PLANE_COVER_NEAR 以下。
// BRG の物ごとの値を読むので、UNITY_SETUP_INSTANCE_ID が要る(無いと判定が常に偽になった)。
#define OMNI_FACE_PLANE_COVER_LONG_EDGE 1.0e5f
#define OMNI_FACE_PLANE_COVER_NEAR 1.0e5f

bool OmniFacePlaneNeedsCover(float4 position0, float4 position1, float4 position2,
    float4 relative0, float4 relative1, float4 relative2)
{
    if (!OmniFacePlaneActive())
        return false;
    float4 eyeHigh;
    float3 eyeLow;
    OmniRadialFacePlaneEyeObject(eyeHigh, eyeLow);
    if (!(eyeHigh.w > 0.5f))
        return false;
    float3 r0 = relative0.xyz * exp2(relative0.w);
    float3 r1 = relative1.xyz * exp2(relative1.w);
    float3 r2 = relative2.xyz * exp2(relative2.w);
    float longest = max(max(length(r1 - r0), length(r2 - r1)), length(r0 - r2));
    if (!(longest > OMNI_FACE_PLANE_COVER_LONG_EDGE))
        return false;
    // 面までの距離は物体座標で測る(Logical の相対位置の float は、とても長い物では数十 km 単位でしか表せない)。
    // 視点から面への垂線の足 q(物体座標)を、基底で世界の長さへ直す(面の上の 1 点なので、世界での距離以上になる)。
    float3 crossOS = cross(position1.xyz - position0.xyz, position2.xyz - position0.xyz);
    float crossLengthSquared = dot(crossOS, crossOS);
    if (!(crossLengthSquared > 0.0f))
        return false;
    float3 p0 = (position0.xyz - eyeHigh.xyz) - eyeLow;
    float3 q = crossOS * (dot(crossOS, p0) / crossLengthSquared);
    float3 world = mul(OmniRadialBasis(), q) * exp2(OmniRadialTransformExponentsValue().y);
    return all(isfinite(world)) && dot(world, world) <= OMNI_FACE_PLANE_COVER_NEAR * OMNI_FACE_PLANE_COVER_NEAR;
}

// 各パスの Varyings(positionCS・omniFacePosition・omniFaceRelative を持つ)に合わせて Geometry Shader を作る。
// 使う側は include の後に OMNI_FACE_PLANE_COVER_GEOMETRY(Varyings) を置き、#pragma geometry OmniFacePlaneCoverGeometry を付ける。
// 覆う形は clip 座標の [-1, 3] × [-1, 3] の四角形(三角形 2 枚 × 表裏の両向き)。
// DX12 で実測すると、Geometry Shader が出す頂点では clip 座標の [-1, 3] が Camera の画面に当たった(分割撮影でも全画面でも、
// 幅 640・1920 でも同じ。理由は未確認。2026-11-14)。以前の三角形 (-1,-1)・(3,-1)・(-1,3) は画面の左上半分しか覆わず、
// 右下半分で長い三角形の被覆が欠けた。[-1, 1] の四角形は左上 4 分の 1 しか覆わない。[-4, 4] 以上を覆う大きな三角形は、
// 切り取られた所で GetAttributeAtVertex の 3 頂点の値が崩れて使えない。画面が [-1, 1] に当たる環境でも、この四角形は画面を覆う。
// Docs/refactoring-designs/20261114-0130-long-triangle-near-camera-coverage.md
#define OMNI_FACE_PLANE_COVER_TRIANGLE(stream, a, b, c, x0, y0, x1, y1, x2, y2) \
    a.positionCS = float4(x0, y0, 0.5f, 1.0f); b.positionCS = float4(x1, y1, 0.5f, 1.0f); c.positionCS = float4(x2, y2, 0.5f, 1.0f); \
    stream.Append(a); stream.Append(b); stream.Append(c); stream.RestartStrip()

#define OMNI_FACE_PLANE_COVER_GEOMETRY(VaryingsType) \
[maxvertexcount(15)] \
void OmniFacePlaneCoverGeometry(triangle VaryingsType input[3], inout TriangleStream<VaryingsType> stream) \
{ \
    UNITY_SETUP_INSTANCE_ID(input[0]); \
    stream.Append(input[0]); stream.Append(input[1]); stream.Append(input[2]); stream.RestartStrip(); \
    if (OmniFacePlaneNeedsCover(input[0].omniFacePosition, input[1].omniFacePosition, input[2].omniFacePosition, \
        input[0].omniFaceRelative, input[1].omniFaceRelative, input[2].omniFaceRelative)) \
    { \
        VaryingsType a = input[0]; VaryingsType b = input[1]; VaryingsType c = input[2]; \
        OMNI_FACE_PLANE_COVER_TRIANGLE(stream, a, b, c, -1.0f, -1.0f, 3.0f, -1.0f, 3.0f, 3.0f); \
        OMNI_FACE_PLANE_COVER_TRIANGLE(stream, a, b, c, -1.0f, -1.0f, 3.0f, 3.0f, -1.0f, 3.0f); \
        OMNI_FACE_PLANE_COVER_TRIANGLE(stream, a, b, c, -1.0f, -1.0f, -1.0f, 3.0f, 3.0f, 3.0f); \
        OMNI_FACE_PLANE_COVER_TRIANGLE(stream, a, b, c, -1.0f, -1.0f, 3.0f, 3.0f, 3.0f, -1.0f); \
    } \
}

// 補間なしで渡した 3 頂点の値を、交点の重心座標 b で重み付けします。
#define OMNI_FACE_PLANE_LERP(input, member, b) \
    ((b).x * GetAttributeAtVertex(input.member, 0) + (b).y * GetAttributeAtVertex(input.member, 1) + (b).z * GetAttributeAtVertex(input.member, 2))

#endif
