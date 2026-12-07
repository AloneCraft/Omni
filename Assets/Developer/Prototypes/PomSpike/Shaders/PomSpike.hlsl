// POM(視差オクルージョンマッピング)のRadial下での成立を測るスパイク用の共通コードです(製品には入れません)。
// Core.hlsl → RadialInject.hlsl の後に読み込みます。
//
// 契約:
//  - 光線は「論理視線」(OmniRadialObjectToLogicalViewDirection)で作る。Radialの写像は視点からの方向を保つので、
//    画素に対応する光線の方向は標準の透視と同じ。変わるのは距離(深度)だけ。
//  - 交点(hitOS)を物体空間で求め、SV_Depthは OmniRadialResolveFragmentDepth(float4(hitOS,1)) で書く(_PomMode 2)。
//  - 物体は回転なし・等倍(物体軸 = 論理world軸)を前提にする。
//  - 面(y = 0)が高さ場の上面。高さ場は面より下に _PomAmp だけ凹む(h=1が面、h=0が最深)。
#ifndef POM_SPIKE_INCLUDED
#define POM_SPIKE_INCLUDED

TEXTURE2D(_PomHeight); SAMPLER(sampler_PomHeight);

CBUFFER_START(UnityPerMaterial)
    float4 _PomHeight_TexelSize;
    float  _PomAmp;      // 高さ場の厚み(m)
    float  _PomTile;     // 高さ場1周期の大きさ(m)
    float  _PomMode;     // 0=平面そのまま(メッシュ兼用) 1=POMの色だけ 2=POMの色+深度補正
    float  _PomSteps;    // 線形探索の最大層数
    float  _PomClipZ;    // 引き継ぎ位置(z)
    float  _PomClipSide; // +1: 交点z<_PomClipZ を捨てる(POM側) / -1: 面のz>_PomClipZ を捨てる(メッシュ側) / 0: なし
    float  _PomXMax;     // |x|がこれを超える所は捨てる
    float  _PomSource;   // デバッグ出力用の由来(1=メッシュ 2=POM)
    float  _PomDebug;    // 0=色 1=数値を出力
CBUFFER_END

// ── 不変条件(E2DepthInvariance.hlslと同じ理由): DepthOnly/DepthNormals/ForwardLit で同じ値を作る ──
float4 PomInvariantClip(float3 positionOS)
{
    precise float4 positionCS = OmniRadialUsesLogicalTransform()
        ? OmniRadialCameraRelativeToHClip(OmniRadialObjectToCameraRelative(positionOS))
        : TransformObjectToHClip(positionOS);
    return positionCS;
}

float4 PomInvariantDepthPosition(float3 positionOS)
{
    precise float4 depthPosition = OmniRadialInvariantDepthPosition(positionOS);
    return depthPosition;
}

float PomHeight01(float2 xz)
{
    return SAMPLE_TEXTURE2D_LOD(_PomHeight, sampler_PomHeight, xz / _PomTile, 0).r;
}

float PomSurfaceY(float2 xz)
{
    return -_PomAmp * (1.0 - PomHeight01(xz));
}

// 物体空間の光線(entryは面y=0上の点、dirは目→面の単位ベクトルでy<0)が高さ場へ入る点。
float3 PomTrace(float3 entryOS, float3 dirOS)
{
    precise float dy = min(dirOS.y, -1.0e-4);
    precise float tMax = _PomAmp / -dy;
    float stepCount = lerp(_PomSteps, max(8.0, _PomSteps * 0.25), saturate(-dy));
    int n = (int)stepCount;
    precise float dt = tMax / n;
    precise float tPrev = 0.0;
    precise float fPrev = entryOS.y - PomSurfaceY(entryOS.xz);
    precise float tHit = tMax;
    bool found = false;
    [loop]
    for (int i = 1; i <= n; i++)
    {
        precise float t = dt * i;
        precise float3 p = entryOS + dirOS * t;
        precise float f = p.y - PomSurfaceY(p.xz);
        if (f <= 0.0)
        {
            // 直前の層との間を二分法で詰める(4回)
            precise float lo = tPrev;
            precise float hi = t;
            [unroll]
            for (int k = 0; k < 4; k++)
            {
                precise float mid = 0.5 * (lo + hi);
                precise float3 pm = entryOS + dirOS * mid;
                if (pm.y - PomSurfaceY(pm.xz) > 0.0) lo = mid; else hi = mid;
            }
            tHit = 0.5 * (lo + hi);
            found = true;
            break;
        }
        tPrev = t;
        fPrev = f;
    }
    return entryOS + dirOS * tHit;
}

// 論理視線(面→目)を物体空間へ。Radial無効時はURP標準。
float3 PomViewDirOS(float3 positionOS)
{
    float3 viewWS = OmniRadialUsesLogicalTransform()
        ? OmniRadialObjectToLogicalViewDirection(positionOS)
        : normalize(_WorldSpaceCameraPos - TransformObjectToWorld(positionOS));
    return viewWS; // 回転なし・等倍の前提で物体軸 = world軸
}

struct PomSurface
{
    float3 colorPoint;   // 色(模様・陰影)を決める点
    float3 depthPoint;   // SV_Depthを決める点
    bool   clipped;
};

PomSurface PomEvaluate(float4 depthPositionOS)
{
    PomSurface s;
    float3 p = depthPositionOS.xyz / max(depthPositionOS.w, 1.0e-30f);
    p.y = (_PomMode > 0.5) ? 0.0 : p.y; // POMの入口は面(y=0)
    float3 hit = p;
    if (_PomMode > 0.5)
    {
        float3 dir = -PomViewDirOS(p);
        hit = PomTrace(p, dir);
    }
    s.colorPoint = hit;
    s.depthPoint = (_PomMode > 1.5) ? hit : p;
    bool clipZ = (_PomClipSide > 0.5 && hit.z < _PomClipZ) || (_PomClipSide < -0.5 && p.z > _PomClipZ);
    s.clipped = clipZ || abs(hit.x) > _PomXMax;
    return s;
}

float PomDepth(float3 pointOS, float rasterDepth)
{
    if (OmniRadialUsesLogicalTransform())
        return OmniRadialResolveFragmentDepth(float4(pointOS, 1.0f), rasterDepth);
    precise float4 c = TransformObjectToHClip(pointOS);
    return saturate(c.z / c.w);
}

float PomLogicalDistance(float3 pointOS)
{
    float3 rel = OmniRadialObjectToLogicalCameraRelative(pointOS);
    if (!OmniRadialUsesAnyTransform())
        rel -= _WorldSpaceCameraPos;
    return length(rel);
}

// 高さ場の法線(物体空間)。1テクセル幅の中心差分。
float3 PomNormal(float2 xz)
{
    float e = _PomTile / 512.0;
    float hx = PomHeight01(xz + float2(e, 0)) - PomHeight01(xz - float2(e, 0));
    float hz = PomHeight01(xz + float2(0, e)) - PomHeight01(xz - float2(0, e));
    float k = _PomAmp / (2.0 * e);
    return normalize(float3(-hx * k, 1.0, -hz * k));
}

float3 PomShade(float3 pointOS)
{
    float3 n = PomNormal(pointOS.xz);
    float3 L = normalize(float3(0.6, 0.30, 0.35));
    float h = PomHeight01(pointOS.xz);
    float3 albedo = 0.35 + 0.35 * h;
    // 0.25m格子の細線と1m格子の太線(視差の位置ずれを見るための模様)
    float2 g = abs(frac(pointOS.xz * 4.0 + 0.5) - 0.5) / 4.0;
    float2 g1 = abs(frac(pointOS.xz + 0.5) - 0.5);
    if (min(g.x, g.y) < 0.012) albedo = float3(0.1, 0.2, 0.8);
    if (min(g1.x, g1.y) < 0.02) albedo = float3(0.85, 0.15, 0.1);
    return albedo * (0.12 + 0.88 * saturate(dot(n, L)));
}

// _PomDebug=1: r=書く深度, g=深度の点の論理距離(m), b=論理変換フラグ+2*由来, a=色の点の論理距離(m)
float4 PomOutput(PomSurface s, float depth)
{
    if (_PomDebug > 0.5)
    {
        return float4(depth, PomLogicalDistance(s.depthPoint),
            (OmniRadialUsesLogicalTransform() ? 1.0 : 0.0) + 2.0 * _PomSource,
            PomLogicalDistance(s.colorPoint));
    }
    return float4(PomShade(s.colorPoint), 1.0);
}

#endif
