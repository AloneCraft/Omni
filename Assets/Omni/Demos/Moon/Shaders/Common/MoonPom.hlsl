// Moon の地面の POM(視差オクルージョンマッピング)。MoonTerrainPass.hlsl が読む(Core.hlsl → RadialInject.hlsl → MoonDepthInvariance.hlsl の後)。
// 根拠と測定は Docs/Plans/PomSpike.md、決めたことは Docs/Plans/MoonDesign.md。
//
// 契約:
//  - 光線は論理視線(OmniRadialObjectToLogicalViewDirection)を物体空間へ戻して作る。Radial の写像は視点からの方向を保つので、画素の光線は標準の透視と同じ。変わるのは深度だけ。
//  - 交点(hitOS)から OmniRadialResolveFragmentDepth で SV_Depth を書く。色だけ POM にして深度を面のままにしてはならない(実メッシュと 100〜500 mm ずれる)。
//  - ForwardLit・DepthOnly・DepthNormals の全部が、この 1 つの追跡関数を、同じ入力で呼ぶ。位置・深度を作る演算は precise(Depth Priming の ZTest Equal で穴を出さないため)。
//    LOD も画面微分ではなく距離から決める(パスごとの微分の差で交点が変わらないように)。
//  - 高さ場は面(補間した頂点の法線 n を通る平面)の下へ凹む(面が最上面、1 = 面、0 = 最深)。凸は作らない(頂点の bounds の外へ出ないように)。
//    高さ場 = 小クレーターのテクスチャ + メッシュが落とした帯域(形と同じ関数、PlanetGradientNoise.hlsl。頂点で 0 にせず位置だけで決めるので、三角形の辺で継ぎ目が出ない)。
//    帯域は画素ごとの面の変位として入れる(面を bound だけ下げた所から帯域の高さだけ戻す)。帯域どうしの遮り合いは表さない(勾配は陰影の法線に入る)。
//  - 高さテクスチャの座標 w は Cell の原点の w(phase、CPU が double で求めて wrap)+ 地面に沿った変位の双対基底(dualU/dualV。MoonPomMapping)。
//    基準点は要らない。w は面の座標に比例するので、隣の Cell と(同じ面の中では)連続する。
//  - 物体は回転・縮尺が惑星全体で共通(Cell ごとの回転は無い)。縮尺は 1 を仮定する(深さは物体空間の単位 = m)。
#ifndef MOON_POM_INCLUDED
#define MOON_POM_INCLUDED

TEXTURE2D(_MoonPomHeight); SAMPLER(sampler_MoonPomHeight);
// 細層(周期 = 粗層の 1/32)・微層(1/512)。目の高さ 1 cm(1 画素 14.5 µm)で、粗層(2 mm/テクセル)が拡大されてぼけるのを補う。座標は粗層の w に整数倍率を掛けるだけ(位相の桁落ちは粗層と同じ)。
TEXTURE2D(_MoonPomHeightFine); SAMPLER(sampler_MoonPomHeightFine);
TEXTURE2D(_MoonPomHeightMicro); SAMPLER(sampler_MoonPomHeightMicro);
// x = 細層の深さ(m)、y = 微層の深さ(m)(無効・無い層は 0)、z = 細層の倍率(32)、w = 微層の倍率(512)。
float4 _MoonPomParams4;
// x/y = 細層のフェードの開始/終了(目からの距離 m)、z/w = 微層。
float4 _MoonPomParams5;
// x = 細層のテクスチャの画素数、y = 微層、z = 細層・微層の追跡の層数。
float4 _MoonPomParams6;
// x = 有効(0/1)、y = 深さ(m)、z/w = 深さを 0 に落とす距離の開始/終了(m)。
float4 _MoonPomParams;
// x = 最大層数、y = 周期(m)、z = テクスチャの画素数、w = 谷の暗さ(0〜1)。
float4 _MoonPomParams2;
// x = 自己影(0/1)、y = メッシュが落とした帯域のうち、POM に入れる octave の振幅の下限(画素の大きさの倍率)、z = POM に入れる最短の波長を決める画素の倍率(4 なら画素の 8〜16 倍で消す)。
float4 _MoonPomParams3;
// Cell ごと(MoonCellProperties が MaterialPropertyBlock で書く): xy = phase、w = 有効なら 1。dualU/dualV は単位球面での値(_PlanetCellUp.w で割って使う)。
float4 _MoonPomPhase;
float4 _MoonPomDualU;
float4 _MoonPomDualV;

struct MoonPomResult
{
    float3 hitOS;     // 交点(物体空間)。無効なら面の点そのまま
    float3 normalOS;  // 陰影用の法線(ForwardLit だけ高さ場の傾きを足す。深度のパスでは面の法線)
    float  relief;    // 交点の高さ(1 = 面、0 = 最深)
    float  weight;    // 距離による深さの重み(0〜1)
    float  sunVisibility; // 太陽が高さ場に遮られない割合(1 = 日向、ForwardLit だけ)
    bool   active;
};

// 論理空間(world 軸)の方向を物体空間へ。惑星全体で共通の基底の逆(Cell ごとの回転は無い)。
float3 MoonLogicalToObjectDirection(float3 directionWS)
{
    if (OmniRadialUsesLogicalTransform() && !OmniRadialUsesSharedUnityTransform())
        return normalize(OmniRadialInverseDirection(OmniRadialBasis(), directionWS));
    return normalize(TransformWorldToObjectDir(directionWS, false));
}

// 目から面の点までの論理距離(m)。
float MoonPomCameraDistance(float3 positionOS)
{
    precise float3 relative = OmniRadialObjectToLogicalCameraRelative(MoonGeometryPosition(positionOS));
    if (!OmniRadialUsesAnyTransform())
        relative -= _WorldSpaceCameraPos;
    precise float distanceToEye = length(relative);
    return distanceToEye;
}

float MoonPomSample(float2 w, float lod)
{
    return SAMPLE_TEXTURE2D_LOD(_MoonPomHeight, sampler_MoonPomHeight, w, lod).r;
}

float MoonPomFineSample(float2 w, float lod)
{
    return SAMPLE_TEXTURE2D_LOD(_MoonPomHeightFine, sampler_MoonPomHeightFine, w * _MoonPomParams4.z, lod).r;
}

float MoonPomMicroSample(float2 w, float lod)
{
    return SAMPLE_TEXTURE2D_LOD(_MoonPomHeightMicro, sampler_MoonPomHeightMicro, w * _MoonPomParams4.w, lod).r;
}

// 細層・微層が面(粗層の凹みの上)から更に下へ足す深さ(m、0 以上)。depthFine・depthMicro は距離のフェードを掛けた値。層ごとの LOD は距離から(画面微分は使わない)。
float MoonPomExtraDepth(float2 w, float depthFine, float depthMicro, float lodFine, float lodMicro)
{
    float extra = 0.0;
    if (depthFine > 0.0)
        extra += depthFine * (1.0 - MoonPomFineSample(w, lodFine));
    if (depthMicro > 0.0)
        extra += depthMicro * (1.0 - MoonPomMicroSample(w, lodMicro));
    return extra;
}

// 画素が地面に落ちる長さ(m)。浅い視線では視線の方向に 1/cos 倍に伸びるので、長い方の軸にする(短い方で決めると、画素より細かい波長が残ってちらつく)。
// 伸びは球面の法線(Cell の原点 + 位置の方向)で決める: 凹凸のある補間法線で決めると画素ごとに跳び、粒が乱れた。20 倍で頭打ち(地平線の近くで細部を全部消さない)。
// 距離から決め、画面微分は使わない(3 パスで同じ値にするため)。
float MoonPixelFootprint(float3 positionOS, float eyeDistance)
{
    float pixelAngle = 2.0 / max(abs(UNITY_MATRIX_P[1][1]) * _ScreenParams.y, 1.0);
    float3 toEye = MoonLogicalToObjectDirection(OmniRadialObjectToLogicalViewDirection(MoonGeometryPosition(positionOS)));
    float3 sphereUp = normalize(_PlanetCellUp.xyz * _PlanetCellUp.w + positionOS);
    float stretch = 1.0 / max(abs(dot(toEye, sphereUp)), 0.05);
    return max(eyeDistance * pixelAngle * stretch, 1.0e-6);
}

// POM に足す、メッシュが落とした帯域(形と同じ関数。頂点で 0 にしない)の、画素の面の点での高さ(m)。
// 追跡では、この高さだけ面をずらして(画素ごとの変位)、そこからテクスチャの凹みを探す。値は位置だけで決まるので、三角形・Cell の境界で連続する。
// 追跡の途中の点で評価し直さない: 層ごとに noise を評価すると負荷が数十倍になる。勾配で外挿すると、浅い視線で光線が長く進む所で画素ごとにずれ、引き伸ばし・段・筋が出た。
// bound は |高さ| の上界(画素の大きさだけで決まり、Cell の quad に依らない)。振幅が _MoonPomParams3.y 未満の octave は省く(視差として見えない)。
void MoonPomResidual(float3 positionOS, float3 normalOS, float pixelMeters, out float height, out float bound)
{
    height = 0.0;
    bound = 0.0;
    if (_MoonDetailParams.x < 0.5)
        return;
    precise float3 local = PlanetNoiseLocalMeters(positionOS, _PlanetCellUp.xyz, _PlanetCellUp.w, _MoonDetailParams.z);
    precise float h = 0.0;
    precise float3 g = 0.0;
    // 変位に入れるのは、波長が画素の 8〜16 倍より長い octave だけ(画素の大きさを _MoonPomParams3.z 倍にして消す)。それより細かい変位は画素ごとに参照点がばらばらに動き、
    // 引き裂いたような筋になった(視差のずらしは、変位が画素の間でなめらかなときだけ成り立つ)。細かい帯域は陰影の法線(MoonDetailGradient)が受け持つ。
    float smoothPixel = pixelMeters * max(_MoonPomParams3.z, 1.0);
    // 振幅の下限は画素の大きさの倍率(視差で拡大される高さが、画素の何分の一まで効くか)。絶対値にすると、目の高さ 1 cm で細かい octave が全て落ちる。
    float minimumAmplitude = _MoonPomParams3.y * pixelMeters;
    PlanetNoiseAccumulate(_PlanetNoise0A, _PlanetNoise0B, _PlanetNoise0C, _PlanetNoise0D, local, _PlanetCellQuad.x, smoothPixel, 0.0, 0.0, minimumAmplitude, h, g);
    PlanetNoiseAccumulate(_PlanetNoise1A, _PlanetNoise1B, _PlanetNoise1C, _PlanetNoise1D, local, _PlanetCellQuad.x, smoothPixel, 0.0, 0.0, minimumAmplitude, h, g);
    height = h;
    bound = PlanetNoiseAmplitudeBound(_PlanetNoise0B, _PlanetNoise0D, smoothPixel) + PlanetNoiseAmplitudeBound(_PlanetNoise1B, _PlanetNoise1D, smoothPixel);
}

MoonPomResult MoonPomTrace(float3 positionOS, float3 normalOS)
{
    MoonPomResult result;
    result.hitOS = positionOS;
    result.normalOS = normalize(normalOS);
    result.relief = 1.0;
    result.weight = 0.0;
    result.sunVisibility = 1.0;
    result.active = false;
    if (_MoonPomParams.x < 0.5 || _MoonPomPhase.w < 0.5)
        return result;

    precise float eyeDistance = MoonPomCameraDistance(positionOS);
    precise float weight = 1.0 - saturate((eyeDistance - _MoonPomParams.z) / max(_MoonPomParams.w - _MoonPomParams.z, 1.0e-3));
    if (weight <= 0.0)
        return result;

    precise float3 viewWS = OmniRadialObjectToLogicalViewDirection(MoonGeometryPosition(positionOS));   // 面 → 目
    precise float3 rayOS = MoonLogicalToObjectDirection(-viewWS);                 // 目 → 面
    float3 n = result.normalOS;
    // 面の下へ潜る速さ。浅すぎる視線は 0.04(約 2.3°)で頭打ちにして、探索の長さを抑える。
    precise float descent = max(-dot(rayOS, n), 0.04);
    precise float depth = _MoonPomParams.y * weight;
    // ディスプレースメント(_MoonPomParams3.w)では、粗層は Cell の頂点の本物の高さなので、追跡(視差)の深さは 0。自己影・谷の暗さ・残りの帯域の法線は depth(実寸の山谷の差)で測る。
    bool displaced = _MoonPomParams3.w > 0.5;
    precise float traceDepth = displaced ? 0.0 : depth;
    // メッシュが落とした帯域(±bound)を足す。凹むだけの約束を保つため、面を bound だけ下げた所を中心にし、そこから帯域の高さだけ戻した面(lift だけ下、0 以上)から凹みを探す。
    precise float residualHeight, residualBound;
    // 画素の大きさは伸びを掛けない値(距離 × 画素の角度)。伸びは補間した法線で決まり、凹凸のある面では画素ごとに跳ぶので、面を下げる量がばらついて筋になった。
    float residualPixelAngle = 2.0 / max(abs(UNITY_MATRIX_P[1][1]) * _ScreenParams.y, 1.0);
    MoonPomResidual(positionOS, n, max(eyeDistance * residualPixelAngle, 1.0e-6), residualHeight, residualBound);
    // 浅い視線では変位のずらし(高さ ÷ 潜る速さ)が最大 25 倍に拡大され、画素ごとにばらついて横に流れた。球面の法線(凹凸の補間法線は画素ごとに跳ぶ)に対する
    // 視線の深さで、約 8.6°(0.15)以下は変位を入れず、約 23.6°(0.4)以上で全部入れる(面を下げる量も同じ倍率で、連続のまま)。
    precise float3 sphereUp = normalize(_PlanetCellUp.xyz * _PlanetCellUp.w + positionOS);
    precise float residualShare = saturate((-dot(rayOS, sphereUp) - 0.15) / 0.25);
    precise float lift = max(residualBound - residualHeight, 0.0) * weight * residualShare;
    precise float start = lift / descent;
    precise float rayLength = traceDepth / descent;

    // 高さテクスチャの座標。dual は単位球面の値なので、Cell の原点までの距離で割る。
    float inverseRadius = 1.0 / max(_PlanetCellUp.w, 1.0);
    float3 dualU = _MoonPomDualU.xyz * inverseRadius;
    float3 dualV = _MoonPomDualV.xyz * inverseRadius;
    precise float2 w0 = _MoonPomPhase.xy + float2(dot(positionOS, dualU), dot(positionOS, dualV));
    precise float2 dw = float2(dot(rayOS, dualU), dot(rayOS, dualV));

    // LOD は距離から(1 画素の大きさ ÷ 1 画素のテクセルの大きさ)。画面微分は使わない。
    float pixelAngle = 2.0 / max(abs(UNITY_MATRIX_P[1][1]) * _ScreenParams.y, 1.0);
    float texelMeters = _MoonPomParams2.y / _MoonPomParams2.z;
    float lod = max(_MoonPomParams6.w, max(0.0, log2(max(eyeDistance * pixelAngle / texelMeters, 1.0e-6)) + 0.5));

    // 線形探索(層ごと)→ 二分法。層 s(0〜1)はずらした面から depth·s だけ下。高さ h(1 = ずらした面)が層より上にあれば光線は高さ場の中。
    float steps = lerp(_MoonPomParams2.x, max(8.0, _MoonPomParams2.x * 0.25), saturate(descent));
    int count = traceDepth > 1.0e-6 ? max((int)steps, 1) : 0;
    precise float layer = 1.0 / count;
    precise float low = 0.0;
    precise float high = 1.0;
    [loop]
    for (int i = 1; i <= count; i++)
    {
        precise float s = layer * i;
        if (MoonPomSample(w0 + dw * (start + s * rayLength), lod) >= 1.0 - s)
        {
            high = s;
            break;
        }
        low = s;
    }
    [unroll]
    for (int k = 0; k < 4; k++)
    {
        precise float mid = 0.5 * (low + high);
        if (MoonPomSample(w0 + dw * (start + mid * rayLength), lod) >= 1.0 - mid)
            high = mid;
        else
            low = mid;
    }
    precise float hitFraction = 0.5 * (low + high);
    precise float travel = start + hitFraction * rayLength;

    // 2 段目: 細層・微層。粗層の命中点から先を、細かく刻み直す(細層・微層は粗層の凹みの上に更に深さを足すだけなので、全体の命中点は粗層の命中点より先にある)。
    // 粗層の 128 層だけでは、浅い視線で 1 層が数 mm〜cm 進み、mm 級の起伏を飛び越える。光線の深さ dr(t) = descent·t − lift(ずらした面からの深さ)が、
    // 粗層の深さ + 足す深さ を超える最初の t を探す。足す深さの最大が 0(遠く、無い層)なら、この段は飛ばす。
    float pixelDistance = eyeDistance * pixelAngle;
    float fadeFine = 1.0 - saturate((eyeDistance - _MoonPomParams5.x) / max(_MoonPomParams5.y - _MoonPomParams5.x, 1.0e-4));
    float fadeMicro = 1.0 - saturate((eyeDistance - _MoonPomParams5.z) / max(_MoonPomParams5.w - _MoonPomParams5.z, 1.0e-4));
    float depthFine = _MoonPomParams4.x * fadeFine, depthMicro = _MoonPomParams4.y * fadeMicro;
    float lodFine = max(0.0, log2(max(pixelDistance / (_MoonPomParams2.y / _MoonPomParams4.z / max(_MoonPomParams6.x, 1.0)), 1.0e-6)) + 0.5);
    float lodMicro = max(0.0, log2(max(pixelDistance / (_MoonPomParams2.y / _MoonPomParams4.w / max(_MoonPomParams6.y, 1.0)), 1.0e-6)) + 0.5);
    // 微層(深さ 0.1 mm)は追跡に入れない(光線の位置への寄与は 0.1 mm ÷ 潜る速さ以下で見えず、追跡の 1 層ごとに 1 回の texture 取得が増えるだけ)。陰影の法線にだけ使う。
    float extraMaximum = depthFine;
    if (extraMaximum > 1.0e-7)
    {
        precise float rangeEnd = travel + extraMaximum / descent;
        int fineCount = clamp((int)_MoonPomParams6.z, 4, 128);
        precise float fineStep = (rangeEnd - travel) / fineCount;
        precise float lowT = travel;
        precise float highT = rangeEnd;
        [loop]
        for (int m = 1; m <= fineCount; m++)
        {
            precise float t = travel + fineStep * m;
            float2 wt = w0 + dw * t;
            precise float below = traceDepth * (1.0 - MoonPomSample(wt, lod)) + MoonPomExtraDepth(wt, depthFine, 0.0, lodFine, lodMicro);
            if (descent * t - lift >= below)
            {
                highT = t;
                break;
            }
            lowT = t;
        }
        [unroll]
        for (int q = 0; q < 4; q++)
        {
            precise float midT = 0.5 * (lowT + highT);
            float2 wm = w0 + dw * midT;
            precise float belowMid = traceDepth * (1.0 - MoonPomSample(wm, lod)) + MoonPomExtraDepth(wm, depthFine, 0.0, lodFine, lodMicro);
            if (descent * midT - lift >= belowMid)
                highT = midT;
            else
                lowT = midT;
        }
        travel = 0.5 * (lowT + highT);
    }

    result.hitOS = positionOS + rayOS * travel;
    float2 wHit = w0 + dw * travel;
    // 谷の暗さ・自己影・診断の高さはテクスチャの凹み(クレーター)で決める(帯域の高さは陰影の法線に入る)。
    result.relief = MoonPomSample(wHit, lod);
    result.weight = weight;
    result.active = true;

#if defined(MOON_PASS_FORWARD)
    // 陰影用の法線: 交点の高さ場の傾き(1 テクセル幅の中心差分)を、面の法線へ足す。
    float e = exp2(lod) / _MoonPomParams2.z;
    float hu = MoonPomSample(wHit + float2(e, 0), lod) - MoonPomSample(wHit - float2(e, 0), lod);
    float hv = MoonPomSample(wHit + float2(0, e), lod) - MoonPomSample(wHit - float2(0, e), lod);
    // 高さ(m)= depth·h。w の 1 あたりの傾き × 変位あたりの w(dual)= 地面に沿った傾き。
    float3 slope = depth * (hu * dualU + hv * dualV) / (2.0 * e);
    if (displaced)
    {
        // メッシュ(頂点の高さ)が、間隔 quad の 2 倍の幅の平均で既に持っている傾きを引く(二重に入れない)。残るのは、メッシュが落とした帯域の傾きだけ。
        float lodMesh = max(log2(max(2.0 * _PlanetCellQuad.x / texelMeters, 1.0e-6)), lod);
        float eMesh = exp2(lodMesh) / _MoonPomParams2.z;
        float mu = MoonPomSample(wHit + float2(eMesh, 0), lodMesh) - MoonPomSample(wHit - float2(eMesh, 0), lodMesh);
        float mv = MoonPomSample(wHit + float2(0, eMesh), lodMesh) - MoonPomSample(wHit - float2(0, eMesh), lodMesh);
        slope -= depth * (mu * dualU + mv * dualV) / (2.0 * eMesh);
    }
    // 細層・微層の傾き(w の 1 あたりの傾きは、層の倍率 × テクセル座標の傾き)。足元の細かい起伏の陰影。
    if (depthFine > 0.0)
    {
        float eFine = exp2(lodFine) / max(_MoonPomParams6.x, 1.0);
        float fu = MoonPomFineSample(wHit + float2(eFine / _MoonPomParams4.z, 0), lodFine) - MoonPomFineSample(wHit - float2(eFine / _MoonPomParams4.z, 0), lodFine);
        float fv = MoonPomFineSample(wHit + float2(0, eFine / _MoonPomParams4.z), lodFine) - MoonPomFineSample(wHit - float2(0, eFine / _MoonPomParams4.z), lodFine);
        slope += depthFine * _MoonPomParams4.z * (fu * dualU + fv * dualV) / (2.0 * eFine);
    }
    if (depthMicro > 0.0)
    {
        float eMicro = exp2(lodMicro) / max(_MoonPomParams6.y, 1.0);
        float mu = MoonPomMicroSample(wHit + float2(eMicro / _MoonPomParams4.w, 0), lodMicro) - MoonPomMicroSample(wHit - float2(eMicro / _MoonPomParams4.w, 0), lodMicro);
        float mv = MoonPomMicroSample(wHit + float2(0, eMicro / _MoonPomParams4.w), lodMicro) - MoonPomMicroSample(wHit - float2(0, eMicro / _MoonPomParams4.w), lodMicro);
        slope += depthMicro * _MoonPomParams4.w * (mu * dualU + mv * dualV) / (2.0 * eMicro);
    }
    slope -= n * dot(slope, n);
    result.normalOS = normalize(n - slope);

    // 自己影: 交点から太陽へ、高さ場の中を進む。光線の高さ(1 = 面)が、通る先の高さ場の高さより低ければ遮られる(縁の暗さは 1/8 の深さで滑らかに)。
    // 太陽が面すれすれ(面に対して約 1° 以下)のときは探索の長さを 1 m に抑える。
    if (_MoonPomParams3.x > 0.5)
    {
        float3 sunOS = MoonLogicalToObjectDirection(normalize(_MoonSun.xyz));
        float sunRise = dot(sunOS, n);
        if (sunRise > 0.02 && depth > 1.0e-5)
        {
            float travel = min((1.0 - result.relief) * depth / sunRise, 1.0);
            float2 dwSun = float2(dot(sunOS, dualU), dot(sunOS, dualV));
            float blocked = 0.0;
            [loop]
            for (int j = 1; j <= 12; j++)
            {
                float t = travel * (j / 12.0);
                float rayLevel = result.relief + sunRise * t / depth;
                blocked = max(blocked, saturate((MoonPomSample(wHit + dwSun * t, lod) - rayLevel) * 8.0));
            }
            result.sunVisibility = 1.0 - blocked;
        }
    }
#endif
    return result;
}

#endif
