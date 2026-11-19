// Moon の地形(VG の PlanetHeightTerrainSource の Cell)の頂点・フラグメントの共通部。
// 使う側は Core.hlsl → RadialInject.hlsl → MoonDepthInvariance.hlsl → このファイルの順に読み、パスを MOON_PASS_FORWARD / MOON_PASS_DEPTH_ONLY / MOON_PASS_DEPTH_NORMALS のどれかで define する。
// 物体空間は Cell の原点からの差(float の桁が落ちない)。頂点の法線は起伏のある地面の法線(照明に使う)。天体の局所の方向(画像の UV に使う)は、
// Cell の原点の方向と距離(_PlanetCellUp = xyz 方向、w 距離。VG が Cell ごとに書く)に、物体空間の位置を足した点の方向から画素ごとに求める。
// 照明は _MoonSun(xyz = 太陽へ向かう向き、Logical の世界軸、w = 強さ。MoonSun が毎フレーム書く)。URP のライトの位置は使わない
// (Radial のラスタ位置と物理の照明データを混ぜないため)。深度を書く3つのパスは MoonDepthInvariance の precise 関数で、クリップ座標と SV_Depth を一致させる(Depth Priming の穴を防ぐ)。
// Attributes/Varyings は最初から UNITY_VERTEX_INPUT_INSTANCE_ID を持つ(BRG の sidecar 生成の条件)。
#ifndef MOON_TERRAIN_PASS_INCLUDED
#define MOON_TERRAIN_PASS_INCLUDED

// 全パスで同じ配置(BRG は UnityPerMaterial の大きさが違う描画を拒否する)。
CBUFFER_START(UnityPerMaterial)
    float4 _BaseMap_ST;
    float4 _BaseColor;
CBUFFER_END

TEXTURE2D(_BaseMap);  SAMPLER(sampler_BaseMap);
// Cell ごとの色のタイル(BC1 の Texture2DArray。MoonStreamingSetup が global に置く)。
TEXTURE2D_ARRAY(_MoonTiles); SAMPLER(sampler_MoonTiles);

// xyz = 太陽へ向かう向き(Logical の世界軸)、w = 強さ。
float4 _MoonSun;
// 診断の表示(MoonPlayCheck が書く。0 = 通常)。1 = 照明なしの色、2 = 法線、3 = slice の番号、4 = 法線と太陽の内積、5 = 視線、6 = タイルを使わず元の画像、7 = タイルと元の画像の差(×4)、8 = POM の交点の高さ、9 = POM の重み・座標系・有効、10 = メッシュより細かい凹凸の高さ、11 = その傾きと層の有効。
float _MoonDebugView;
// 診断(6、7)の元の equirectangular 画像。MoonPlayCheck が global に置く。
TEXTURE2D(_MoonDebugEquirect); SAMPLER(sampler_MoonDebugEquirect);
// VG が Cell ごとに MaterialPropertyBlock で書く値(PlanetLayerSource.WriteCellProperties)。xyz = Cell の原点の外向きの単位方向(物体空間)、w = 惑星の中心から Cell の原点までの距離。
float4 _PlanetCellUp;
// 色のタイル(StreamedCellTileSource が Cell ごとに書く _PlanetTileSlice・_PlanetTileMap)は VG の共通部品で読む。
// Moon は色のゆらぎ(PlanetNoiseColorSource)を書かないので、VGApplyColorNoise は使わない。
#include "Assets/Omni/Experimental/VirtualGeometry/Shaders/PlanetSurfaceColor.hlsl"
// 生成クレーター(VG の共通部品。EarthToMoon・SolarSystem と同じ値。Cell ごとの値は PlanetCraterShadingSource が書く)。
#include "Assets/Omni/Experimental/VirtualGeometry/Shaders/PlanetCraters.hlsl"

// _PlanetCellQuad.x = この Cell の quad の弧長(VG が書く。メッシュの帯域制限の間隔)。
float4 _PlanetCellQuad;
// メッシュより細かい凹凸: 形(CPU の PlanetAmplifiedHeightProvider)の 2 層の、Cell の原点の格子(MoonCellProperties が書く。並びは PlanetGradientNoise.hlsl)。
float4 _PlanetNoise0A, _PlanetNoise0B, _PlanetNoise0C, _PlanetNoise0D;
float4 _PlanetNoise1A, _PlanetNoise1B, _PlanetNoise1C, _PlanetNoise1D;
// x = 有効(0/1)、y = 頂点の法線が弱めた勾配も補う(0/1)、z = noise の球の半径(m)、w = 評価する octave の重みの下限。MoonStreamingSetup が書く。
float4 _MoonDetailParams;

// 形と同じ関数の GPU 版(メッシュより細かい凹凸。POM と陰影が使う)。POM が使うので、その前に置く。
#include "Assets/Omni/Experimental/VirtualGeometry/Shaders/PlanetGradientNoise.hlsl"
// 共有VGの描画原点と、既存のCellの材質原点の対応。Surfaceはw=0で従来の式を使う。
float4 _MoonMeshToMaterial;
float4 _MoonMeshToMaterialLow;
float3 MoonGeometryPosition(float3 materialPosition)
{
    if(_MoonMeshToMaterial.w<0.5) return materialPosition;
    precise float3 low=materialPosition-_MoonMeshToMaterialLow.xyz;
    precise float3 common=low-_MoonMeshToMaterial.xyz;
    return common;
}
float3 MoonMaterialPosition(float3 geometryPosition)
{
    if(_MoonMeshToMaterial.w<0.5) return geometryPosition;
    precise float3 high=geometryPosition+_MoonMeshToMaterial.xyz;
    precise float3 material=high+_MoonMeshToMaterialLow.xyz;
    return material;
}
// 地面の POM(高さテクスチャを光線で追跡し、交点で色・陰影・深度を作る)。_PlanetCellUp を読むので、その宣言の後に置く。
#include "Assets/Omni/Demos/Moon/Shaders/Common/MoonPom.hlsl"

// メッシュが表せない短い波長の凹凸(形と同じ関数)の、高さ(m)と地面に沿った勾配(物体空間)。陰影の法線に使う(ForwardLit だけ)。
// 足す octave は Cell の quad で決まり(メッシュが落とした分。頂点の法線が弱めた分も補う)、画素の大きさの 2〜4 倍の波長で消す(LOD は距離から。画面微分は使わない)。
// 位置(深度)へは POM が同じ帯域を入れる(MoonPomTrace。頂点の法線が弱めた分の補いは陰影だけ)。
float3 MoonDetailGradient(float3 positionOS, float3 normalOS, out float detailHeight)
{
    detailHeight = 0.0;
    float3 gradient = 0.0;
    if (_MoonDetailParams.x < 0.5)
        return gradient;
    float pixelMeters = MoonPixelFootprint(positionOS, MoonPomCameraDistance(positionOS));
    float3 local = PlanetNoiseLocalMeters(positionOS, _PlanetCellUp.xyz, _PlanetCellUp.w, _MoonDetailParams.z);
    PlanetNoiseAccumulate(_PlanetNoise0A, _PlanetNoise0B, _PlanetNoise0C, _PlanetNoise0D, local, _PlanetCellQuad.x, pixelMeters, _MoonDetailParams.y, _MoonDetailParams.w, 0.0, detailHeight, gradient);
    PlanetNoiseAccumulate(_PlanetNoise1A, _PlanetNoise1B, _PlanetNoise1C, _PlanetNoise1D, local, _PlanetCellQuad.x, pixelMeters, _MoonDetailParams.y, _MoonDetailParams.w, 0.0, detailHeight, gradient);
    return gradient - normalOS * dot(gradient, normalOS);
}

struct MoonAttributes
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionOS : POSITION;
    float3 normalOS   : NORMAL;
    float2 uv         : TEXCOORD0;
};

struct MoonVaryings
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionCS : SV_POSITION;
    float4 positionOS : TEXCOORD0;
    float2 uv         : TEXCOORD1;
    float3 normalWS   : TEXCOORD2;
    float3 normalOS   : TEXCOORD3;
};

MoonVaryings MoonTerrainVertex(MoonAttributes input)
{
    UNITY_SETUP_INSTANCE_ID(input);
    MoonVaryings output = (MoonVaryings)0;
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    precise float3 positionOS = input.positionOS.xyz;
    float3 normalOS = input.normalOS;
    if (OmniRadialUsesLogicalTransform())
    {
        output.positionCS = OmniRadialInvariantLogicalClip(positionOS);
#if defined(MOON_PASS_DEPTH_NORMALS)
        RadialMapSample mapSample = OmniRadialObjectSample(positionOS);
        output.normalWS = OmniRadialObjectToMappedNormal(positionOS, normalOS, mapSample);
#else
        output.normalWS = OmniRadialObjectToLogicalNormal(normalOS);
#endif
    }
    else
    {
        output.positionCS = OmniRadialInvariantObjectClip(positionOS);
        output.normalWS = TransformObjectToWorldNormal(normalOS);
    }
    output.positionOS = OmniRadialInvariantDepthPosition(positionOS);
    output.uv = input.uv;
    output.normalOS = normalOS;
    output.uv *= output.positionOS.w;
    output.normalOS *= output.positionOS.w;
    output.normalWS *= output.positionOS.w;
    return output;
}

// 球面上の方向を equirectangular 画像の UV(Y が北極、u = (atan2(z, x) + π) / 2π、v = asin(y) / π + 0.5)にする。
// 経度の継ぎ目(u が 1 から 0 へ跳ぶ所)で隣の画素との差が大きくなり、ミップが最も粗くなって線が見えないよう、
// 継ぎ目を反対側へ移した u と比べて、画面上の変化が小さい方を使う(範囲外の u はテクスチャの繰り返しで同じ色)。
float2 MoonUvFromDirection(float3 direction)
{
    float u = (atan2(direction.z, direction.x) + PI) / (2.0 * PI);
    float v = asin(clamp(direction.y, -1.0, 1.0)) / PI + 0.5;
    float wrapped = frac(u + 0.5) - 0.5;
    return float2(fwidth(u) <= fwidth(wrapped) + 1e-6 ? u : wrapped, v);
}

// 月面の拡散: 満月で縁が暗くならない Lommel-Seeliger を Lambert と混ぜる。
float3 MoonShade(float3 albedo, float3 normalWS, float3 viewWS, float sunVisibility)
{
    float3 lightDir = normalize(_MoonSun.xyz);
    float mu0 = dot(normalWS, lightDir);
    float mu = saturate(dot(normalWS, viewWS));
    float ls = mu0 > 0 ? 2.0 * mu0 / (mu0 + mu + 1e-4) : 0;
    float diffuse = lerp(saturate(mu0), ls * 0.5, 0.6);
    float3 ambient = float3(0.012, 0.013, 0.016);
    return albedo * (_MoonSun.w * diffuse * sunVisibility + ambient) * 1.35;
}

void MoonTerrainFragment(MoonVaryings input, out half4 outputColor : SV_Target, out float outputDepth : SV_Depth)
{
    UNITY_SETUP_INSTANCE_ID(input);
    input.uv /= max(input.positionOS.w, 1.0e-30f);
    input.normalOS /= max(input.positionOS.w, 1.0e-30f);
    input.normalWS /= max(input.positionOS.w, 1.0e-30f);
    // 3 つのパスとも同じ入力で POM を追跡する(交点が違うと、Depth Priming の ZTest Equal で穴になる)。POM が無効なら面の点のまま。
    float3 objectPosition = MoonMaterialPosition(input.positionOS.xyz / input.positionOS.w);
    MoonPomResult pom = MoonPomTrace(objectPosition, input.normalOS);
#if defined(MOON_PASS_FORWARD)
    // 天体の局所の方向: Cell の原点(方向 × 距離)に物体空間の位置を足した点から。照明の法線は頂点の法線(起伏の面)。
    float3 direction = normalize(_PlanetCellUp.xyz * _PlanetCellUp.w + objectPosition);
    float detailHeight;
    float3 detailSlope = MoonDetailGradient(pom.hitOS, pom.normalOS, detailHeight);
    float3 normalOS = normalize(pom.normalOS - detailSlope);
    // 生成クレーター: 画素の点を基準球へ投影した位置で評価し、法線の勾配・明るさ・太陽の影を足す(凹みのうちメッシュで表せる大きさは CPU が入れている)。
    float craterRatio = 1.0;
    float craterShadow = 1.0;
    {
        float craterRadius = max(_VGCraterInfo.y, 1.0);
        float3 craterLocal = PlanetNoiseLocalMeters(objectPosition, _PlanetCellUp.xyz, _PlanetCellUp.w, craterRadius);
        float3 craterUp = normalize(_PlanetCellUp.xyz + craterLocal / craterRadius);
        float craterPixelMinimum, craterPixelMaximum;
        VGPixelFootprint(craterLocal, craterPixelMinimum, craterPixelMaximum);
        float3 sunOS = (OmniRadialUsesLogicalTransform() && !OmniRadialUsesSharedUnityTransform())
            ? normalize(OmniRadialInverseDirection(OmniRadialBasis(), _MoonSun.xyz)) : normalize(TransformWorldToObjectDir(_MoonSun.xyz));
        float3 craterGradient = 0.0;
        VGPlanetCraters(craterLocal, craterUp, sunOS, craterPixelMaximum, 1.0, craterGradient, craterRatio, craterShadow);
        normalOS = normalize(normalOS - craterGradient);
    }
    float3 normalWS = OmniRadialUsesLogicalTransform() ? OmniRadialObjectToLogicalNormal(normalOS) : TransformObjectToWorldNormal(normalOS);
    float3 viewWS = OmniRadialUsesLogicalTransform() ? OmniRadialReconstructLogicalViewDirection(input.positionOS) : GetWorldSpaceNormalizeViewDir(TransformObjectToWorld(MoonGeometryPosition(objectPosition)));
    // 色: 届いたタイルから。届くまでは(祖先のタイルがあればそれで、無ければ)中間の灰色。偽の画像で埋めない。
    float3 albedo = float3(0.18, 0.18, 0.18);
    float3 tile;
    if (VGSampleCellTile(TEXTURE2D_ARRAY_ARGS(_MoonTiles, sampler_MoonTiles), input.uv, tile))
    {
        albedo = tile;
    }
    albedo *= _BaseColor.rgb;
    // POM の谷を暗くする(窪みの中は光が届きにくい)。
    albedo *= 1.0 - _MoonPomParams2.w * pom.weight * (1.0 - pom.relief);
    albedo *= craterRatio;
    float3 color = MoonShade(albedo, normalWS, viewWS, min(pom.sunVisibility, craterShadow));
    if (_MoonDebugView > 0.5)
    {
        int mode = (int)(_MoonDebugView + 0.5);
        if (mode == 1) color = albedo;
        else if (mode == 2) color = normalWS * 0.5 + 0.5;
        else if (mode == 3) color = frac(float3(_PlanetTileSlice.x * 0.0371, _PlanetTileSlice.x * 0.0713, _PlanetTileSlice.x * 0.1171) + 0.17) * (_PlanetTileSlice.x > -0.5 ? 1 : 0);
        else if (mode == 4) color = saturate(dot(normalWS, normalize(_MoonSun.xyz))).xxx;
        else if (mode == 5) color = viewWS * 0.5 + 0.5;
        else if (mode == 6) color = SAMPLE_TEXTURE2D(_MoonDebugEquirect, sampler_MoonDebugEquirect, MoonUvFromDirection(direction)).rgb;
        else if (mode == 7) color = abs(albedo - SAMPLE_TEXTURE2D(_MoonDebugEquirect, sampler_MoonDebugEquirect, MoonUvFromDirection(direction)).rgb) * 4;
        else if (mode == 8) color = pom.active ? pom.relief.xxx : float3(0.5, 0.0, 0.5);   // POM の交点の高さ(1 = 面)。紫 = POM が効いていない画素
        else if (mode == 9) color = float3(pom.weight, _MoonPomPhase.w, _MoonPomParams.x);   // r = 距離の重み、g = Cell の座標系が届いている、b = 有効
        else if (mode == 10) color = saturate(0.5 + detailHeight / max(_PlanetCellQuad.x, 1.0e-6)).xxx;   // メッシュより細かい凹凸の高さ(quad の長さで ±0.5)
        else if (mode == 11) color = float3(saturate(length(detailSlope) * 4.0), _PlanetNoise0B.w > 0.5 ? 1 : 0, _PlanetNoise1B.w > 0.5 ? 1 : 0);   // r = 足した傾き、g/b = 層が有効
    }
    outputColor = half4(color, 1);
#elif defined(MOON_PASS_DEPTH_NORMALS)
    outputColor = half4(normalize(input.normalWS) * 0.5 + 0.5, 0);
#else
    outputColor = input.positionCS.z;
#endif
    // 深度は交点から(色だけ POM にして深度を面のままにしない)。POM が無効な画素は従来どおり頂点の補間した位置。
    outputDepth = OmniRadialResolveFragmentDepth(pom.active ? float4(MoonGeometryPosition(pom.hitOS), 1.0) : input.positionOS, input.positionCS.z);
}

#endif
