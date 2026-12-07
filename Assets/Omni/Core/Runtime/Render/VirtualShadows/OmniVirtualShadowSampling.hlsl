// 仮想シャドウマップ(主光源、OmniVirtualShadowsFeature)を引く共通の関数です(DevelopmentDocs/Plans/VirtualShadowMaps.md)。
// 使う側: (1) 画面空間の影を作る Hidden/Omni/VirtualShadows。(2) 深度の前段で描かれない物(VG の惑星の地形など)のシェーダー。
//         (2) は、画面空間の影を作る時点で深度がまだ無いので、fragment で OmniVirtualShadow(カメラからの相対位置) を直接呼びます。
// 値は OmniVirtualShadowsFeature が global に置きます。使えない Camera・環境では _OmniVsmAtlasParams.z = 0 で、関数は -1(分からない)を返します。
// (2) のシェーダーは、global のキーワード _OMNI_VIRTUAL_SHADOWS が有効なときだけ、このファイルを include して呼びます
// (StructuredBuffer を使うので、使えない環境の variant に buffer の宣言を入れないため)。
// include の位置: URP の Core.hlsl の後(sampler_PointClamp と texture のマクロを使います)。
#ifndef OMNI_VIRTUAL_SHADOW_SAMPLING_INCLUDED
#define OMNI_VIRTUAL_SHADOW_SAMPLING_INCLUDED

#define OMNI_VSM_MAX_LEVELS 16
// 段ごと: カメラからの相対位置(m) → 段の窓(光の座標の右・上)の正射影。VP は Unity の規約(xy を窓の位置に使う)、GpuVP は GPU の規約(z を深度に使う)。
float4x4 _OmniVsmLevelVP[OMNI_VSM_MAX_LEVELS];
float4x4 _OmniVsmLevelGpuVP[OMNI_VSM_MAX_LEVELS];
// x = 段の数, y = 段の選び方の基準(段 0 の 1 テクセル × 1 画素あたりのテクセル数、m), z = 1 段の 1 辺のページ数, w = 1 ページの 1 辺のテクセル数
float4 _OmniVsmParams;
// x = 置き場の 1 辺のページ数, y = 1 / 置き場の 1 辺のテクセル数, z = 有効(0/1)
float4 _OmniVsmAtlasParams;
// 光の座標の右・上(Unity の座標の向き)。画素の大きさを光の座標で測るのに使う。Right.w = 画素の足跡の細長さの打ち切り(倍)。
// Up.w = 1 画素の角度(ラジアン)。画素の大きさの下限に使う(0 = 下限なし。正射影のカメラ)。
float4 _OmniVsmLightRight;
float4 _OmniVsmLightUp;
// ページ表: 段 × ページ数。0 = 無し、それ以外 = 置き場のスロット + 1。
StructuredBuffer<uint> _OmniVsmPageTable;
// 物理ページの置き場(深度)。
TEXTURE2D_FLOAT(_OmniVsmAtlas);

// 画素の大きさ(m)から段を選ぶ(OmniVirtualShadowClipmap.SelectLevel と同じ式。基準に 1 画素あたりのテクセル数が掛かっている)。
int OmniVsmSelectLevel(float pixelMeters)
{
    float ratio = pixelMeters / max(_OmniVsmParams.y, 1e-12);
    int level = ratio <= 1.0 ? 0 : (int)floor(log2(ratio));
    return clamp(level, 0, (int)_OmniVsmParams.x - 1);
}

// 画素が光の座標(右・上)で覆う大きさ(m)。画素の足跡は斜めから見ると細長くなるので、短い方の幅(最小特異値)で段を選ぶ
// (長い方で選ぶと、短い方向で 1 テクセルが何画素にもなり、影の縁が階段になった)。細長さは _OmniVsmLightRight.w 倍までで打ち切る
// (テクセルを 1/k にするとページは最大 k² 倍になる。4 倍なら、地面を見下ろす角度が約 15 度以上で 1 画素 1 テクセル、それより浅いと視線の向きに粗くなる)。
// 画面微分を使うので、一様な制御フローで呼ぶこと。
float OmniVsmPixelMeters(float3 relative)
{
    float3 dx = ddx(relative), dy = ddy(relative);
    float2 lx = float2(dot(dx, _OmniVsmLightRight.xyz), dot(dx, _OmniVsmLightUp.xyz));
    float2 ly = float2(dot(dy, _OmniVsmLightRight.xyz), dot(dy, _OmniVsmLightUp.xyz));
    float a = dot(lx, lx), b = dot(lx, ly), c = dot(ly, ly);
    float discriminant = sqrt(max(0.0, (a - c) * (a - c) + 4.0 * b * b));
    float major = sqrt(max(1e-20, 0.5 * (a + c + discriminant)));
    float minor = sqrt(max(1e-20, (a * c - b * b) / max(1e-20, 0.5 * (a + c + discriminant))));
    float anisotropy = max(_OmniVsmLightRight.w, 1.0);
    float meters = max(minor, major / anisotropy);
    // 下限: 視線に垂直な画素の幅(距離 × 1 画素の角度)を光の座標へ写すと、細長さの打ち切りの後で「幅 / 打ち切り」より小さくならない。
    // 画面微分は、物の縁(奥の物との深度の段差)や、真横から見た葉・草では、ほぼ視線の向きになる。太陽の方を見る逆光では
    // 視線と光が揃うため、その微分は光の座標で潰れて 1/64 まで小さくなり、いちばん細かい段が選ばれて置き場が溢れた(2026-11-12、Oasis)。
    // 隣の画素が空(位置が無限遠)で微分が NaN・無限大になるときも、この下限で見積もる。
    float floorMeters = length(relative) * _OmniVsmLightUp.w / anisotropy;
    if (!(meters < 1e30))
        meters = _OmniVsmLightUp.w > 0.0 ? floorMeters : 1e30;
    return max(meters, floorMeters);
}

// 段 level の窓の中の位置(ページの単位)。窓の外なら false。
bool OmniVsmWindowPosition(int level, float3 relative, out float2 window)
{
    float4 clip = mul(_OmniVsmLevelVP[level], float4(relative, 1.0));
    window = (clip.xy * 0.5 + 0.5) * _OmniVsmParams.z;
    return all(window >= 0.0) && all(window < _OmniVsmParams.z) && abs(clip.z) <= 1.0;
}

// firstLevel から粗い方へ、ページがある最初の段で影を引く(1 = 光が当たる、0 = 影)。どの段にもページが無ければ -1。
float OmniVsmSample(int firstLevel, float3 relative)
{
    int levels = (int)_OmniVsmParams.x;
    int pagesPerAxis = (int)_OmniVsmParams.z;
    [loop]
    for (int level = firstLevel; level < levels; level++)
    {
        float2 window;
        if (!OmniVsmWindowPosition(level, relative, window))
            continue;
        int2 page = (int2)floor(window);
        uint entry = _OmniVsmPageTable[level * pagesPerAxis * pagesPerAxis + page.y * pagesPerAxis + page.x];
        if (entry == 0u)
            continue;
        uint slot = entry - 1u;
        uint physicalPerAxis = (uint)_OmniVsmAtlasParams.x;
        float2 local = window - page;
        float2 slotOrigin = float2(slot % physicalPerAxis, slot / physicalPerAxis) * _OmniVsmParams.w;
        // ページの縁のテクセルを跨がない(隣のページは別の場所)。テクセルの中心を引く。
        float2 atlasTexel = clamp(floor(slotOrigin + local * _OmniVsmParams.w) + 0.5, slotOrigin + 0.5, slotOrigin + _OmniVsmParams.w - 0.5);
        // 置き場は viewport(左下が原点)へ描いたので、同じ向きの UV で引く(D3D の行の向きは Unity が合わせる)。
        float caster = SAMPLE_TEXTURE2D_LOD(_OmniVsmAtlas, sampler_PointClamp, atlasTexel * _OmniVsmAtlasParams.y, 0).r;
        float receiver = mul(_OmniVsmLevelGpuVP[level], float4(relative, 1.0)).z;
    #if UNITY_REVERSED_Z
        return caster > receiver ? 0.0 : 1.0;
    #else
        return caster < receiver ? 0.0 : 1.0;
    #endif
    }
    return -1.0;
}

// カメラからの相対位置(物理座標、m。Radial の写像前)の影(1 = 光が当たる、0 = 影)。使えない・ページが無いときは -1。
// 画面微分を使うので、一様な制御フローで呼ぶこと。
float OmniVirtualShadow(float3 cameraRelative)
{
    float pixelMeters = OmniVsmPixelMeters(cameraRelative);
    if (_OmniVsmAtlasParams.z < 0.5)
        return -1.0;
    return OmniVsmSample(OmniVsmSelectLevel(pixelMeters), cameraRelative);
}

#endif
