// Moon の地面の POM(視差オクルージョンマッピング)。MoonTerrainPass.hlsl が読む(Core.hlsl → RadialInject.hlsl → MoonDepthInvariance.hlsl の後)。
// 根拠と測定は Docs/Plans/PomSpike.md、決めたことは Docs/Plans/MoonDesign.md。
//
// 契約:
//  - 光線は論理視線(OmniRadialObjectToLogicalViewDirection)を物体空間へ戻して作る。Radial の写像は視点からの方向を保つので、画素の光線は標準の透視と同じ。変わるのは深度だけ。
//  - 交点(hitOS)から OmniRadialResolveFragmentDepth で SV_Depth を書く。色だけ POM にして深度を面のままにしてはならない(実メッシュと 100〜500 mm ずれる)。
//  - ForwardLit・DepthOnly・DepthNormals の全部が、この 1 つの追跡関数を、同じ入力で呼ぶ。位置・深度を作る演算は precise(Depth Priming の ZTest Equal で穴を出さないため)。
//    LOD も画面微分ではなく距離から決める(パスごとの微分の差で交点が変わらないように)。
//  - 高さ場は面(補間した頂点の法線 n を通る平面)の下へ凹む(面が最上面、1 = 面、0 = 最深)。凸は作らない(頂点の bounds の外へ出ないように)。
//  - 高さテクスチャの座標 w は Cell の原点の w(phase、CPU が double で求めて wrap)+ 地面に沿った変位の双対基底(dualU/dualV。MoonPomMapping)。
//    基準点は要らない。w は面の座標に比例するので、隣の Cell と(同じ面の中では)連続する。
//  - 物体は回転・縮尺が惑星全体で共通(Cell ごとの回転は無い)。縮尺は 1 を仮定する(深さは物体空間の単位 = m)。
#ifndef MOON_POM_INCLUDED
#define MOON_POM_INCLUDED

TEXTURE2D(_MoonPomHeight); SAMPLER(sampler_MoonPomHeight);
// x = 有効(0/1)、y = 深さ(m)、z/w = 深さを 0 に落とす距離の開始/終了(m)。
float4 _MoonPomParams;
// x = 最大層数、y = 周期(m)、z = テクスチャの画素数、w = 谷の暗さ(0〜1)。
float4 _MoonPomParams2;
// x = 自己影(0/1)。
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
    precise float3 relative = OmniRadialObjectToLogicalCameraRelative(positionOS);
    if (!OmniRadialUsesAnyTransform())
        relative -= _WorldSpaceCameraPos;
    precise float distanceToEye = length(relative);
    return distanceToEye;
}

float MoonPomSample(float2 w, float lod)
{
    return SAMPLE_TEXTURE2D_LOD(_MoonPomHeight, sampler_MoonPomHeight, w, lod).r;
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

    precise float3 viewWS = OmniRadialObjectToLogicalViewDirection(positionOS);   // 面 → 目
    precise float3 rayOS = MoonLogicalToObjectDirection(-viewWS);                 // 目 → 面
    float3 n = result.normalOS;
    // 面の下へ潜る速さ。浅すぎる視線は 0.04(約 2.3°)で頭打ちにして、探索の長さを抑える。
    precise float descent = max(-dot(rayOS, n), 0.04);
    precise float depth = _MoonPomParams.y * weight;
    precise float rayLength = depth / descent;

    // 高さテクスチャの座標。dual は単位球面の値なので、Cell の原点までの距離で割る。
    float inverseRadius = 1.0 / max(_PlanetCellUp.w, 1.0);
    float3 dualU = _MoonPomDualU.xyz * inverseRadius;
    float3 dualV = _MoonPomDualV.xyz * inverseRadius;
    precise float2 w0 = _MoonPomPhase.xy + float2(dot(positionOS, dualU), dot(positionOS, dualV));
    precise float2 dw = float2(dot(rayOS, dualU), dot(rayOS, dualV));

    // LOD は距離から(1 画素の大きさ ÷ 1 画素のテクセルの大きさ)。画面微分は使わない。
    float pixelAngle = 2.0 / max(abs(UNITY_MATRIX_P[1][1]) * _ScreenParams.y, 1.0);
    float texelMeters = _MoonPomParams2.y / _MoonPomParams2.z;
    float lod = max(0.0, log2(max(eyeDistance * pixelAngle / texelMeters, 1.0e-6)) + 0.5);

    // 線形探索(層ごと)→ 二分法。層 s(0〜1)は面から depth·s だけ下。高さ h(1 = 面)の面が層より上にあれば光線は高さ場の中。
    float steps = lerp(_MoonPomParams2.x, max(8.0, _MoonPomParams2.x * 0.25), saturate(descent));
    int count = max((int)steps, 1);
    precise float layer = 1.0 / count;
    precise float low = 0.0;
    precise float high = 1.0;
    [loop]
    for (int i = 1; i <= count; i++)
    {
        precise float s = layer * i;
        if (MoonPomSample(w0 + dw * (s * rayLength), lod) >= 1.0 - s)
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
        if (MoonPomSample(w0 + dw * (mid * rayLength), lod) >= 1.0 - mid)
            high = mid;
        else
            low = mid;
    }
    precise float hitFraction = 0.5 * (low + high);
    result.hitOS = positionOS + rayOS * (hitFraction * rayLength);
    result.relief = 1.0 - hitFraction;
    result.weight = weight;
    result.active = true;

#if defined(MOON_PASS_FORWARD)
    // 陰影用の法線: 交点の高さ場の傾き(1 テクセル幅の中心差分)を、面の法線へ足す。
    float2 wHit = w0 + dw * (hitFraction * rayLength);
    float e = exp2(lod) / _MoonPomParams2.z;
    float hu = MoonPomSample(wHit + float2(e, 0), lod) - MoonPomSample(wHit - float2(e, 0), lod);
    float hv = MoonPomSample(wHit + float2(0, e), lod) - MoonPomSample(wHit - float2(0, e), lod);
    // 高さ(m)= depth·h。w の 1 あたりの傾き × 変位あたりの w(dual)= 地面に沿った傾き。
    float3 slope = depth * (hu * dualU + hv * dualV) / (2.0 * e);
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
