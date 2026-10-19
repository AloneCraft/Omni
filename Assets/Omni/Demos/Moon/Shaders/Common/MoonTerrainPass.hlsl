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
// 診断の表示(MoonPlayCheck が書く。0 = 通常)。1 = 照明なしの色、2 = 法線、3 = slice の番号、4 = 法線と太陽の内積、5 = 視線、6 = タイルを使わず元の画像、7 = タイルと元の画像の差(×4)、8 = POM の交点の高さ、9 = POM の重み・座標系・有効。
float _MoonDebugView;
// 診断(6、7)の元の equirectangular 画像。MoonPlayCheck が global に置く。
TEXTURE2D(_MoonDebugEquirect); SAMPLER(sampler_MoonDebugEquirect);
// VG が Cell ごとに MaterialPropertyBlock で書く値(PlanetLayerSource.WriteCellProperties)。xyz = Cell の原点の外向きの単位方向(物体空間)、w = 惑星の中心から Cell の原点までの距離。
float4 _PlanetCellUp;
// 色のタイル(StreamedCellTileSource が Cell ごとに書く)。_PlanetTileSlice.x = slice(タイルが無ければ −1)、
// _PlanetTileMap = (scaleU, scaleV, offsetU, offsetV): Cell の面の UV(頂点の UV)からタイルの UV への変換。
float4 _PlanetTileSlice;
float4 _PlanetTileMap;

// 地面の POM(高さテクスチャを光線で追跡し、交点で色・陰影・深度を作る)。_PlanetCellUp を読むので、その宣言の後に置く。
#include "Assets/Omni/Demos/Moon/Shaders/Common/MoonPom.hlsl"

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
        output.positionCS = MoonInvariantLogicalClip(positionOS);
#if defined(MOON_PASS_DEPTH_NORMALS)
        RadialMapSample mapSample = OmniRadialObjectSample(positionOS);
        output.normalWS = OmniRadialObjectToMappedNormal(positionOS, normalOS, mapSample);
#else
        output.normalWS = OmniRadialObjectToLogicalNormal(normalOS);
#endif
    }
    else
    {
        output.positionCS = MoonInvariantObjectClip(positionOS);
        output.normalWS = TransformObjectToWorldNormal(normalOS);
    }
    output.positionOS = MoonInvariantDepthPosition(positionOS);
    output.uv = input.uv;
    output.normalOS = normalOS;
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
    // 3 つのパスとも同じ入力で POM を追跡する(交点が違うと、Depth Priming の ZTest Equal で穴になる)。POM が無効なら面の点のまま。
    float3 objectPosition = input.positionOS.xyz / input.positionOS.w;
    MoonPomResult pom = MoonPomTrace(objectPosition, input.normalOS);
#if defined(MOON_PASS_FORWARD)
    // 天体の局所の方向: Cell の原点(方向 × 距離)に物体空間の位置を足した点から。照明の法線は頂点の法線(起伏の面)。
    float3 direction = normalize(_PlanetCellUp.xyz * _PlanetCellUp.w + objectPosition);
    float3 normalOS = pom.normalOS;
    float3 normalWS = OmniRadialUsesLogicalTransform() ? OmniRadialObjectToLogicalNormal(normalOS) : TransformObjectToWorldNormal(normalOS);
    float3 viewWS = OmniRadialUsesLogicalTransform() ? OmniRadialReconstructLogicalViewDirection(input.positionOS) : GetWorldSpaceNormalizeViewDir(TransformObjectToWorld(objectPosition));
    // 色: 届いたタイルから。届くまでは(祖先のタイルがあればそれで、無ければ)中間の灰色。偽の画像で埋めない。
    float3 albedo = float3(0.18, 0.18, 0.18);
    if (_PlanetTileSlice.x > -0.5)
    {
        float2 tileUv = input.uv * _PlanetTileMap.xy + _PlanetTileMap.zw;
        // slice は float のまま渡す。(uint) の動的な値を渡すと、この環境(D3D12)では奇数の slice が別の slice に化けた(同じ shader で型だけ替えて確認、2026-10-19)。
        albedo = SAMPLE_TEXTURE2D_ARRAY(_MoonTiles, sampler_MoonTiles, tileUv, round(_PlanetTileSlice.x)).rgb;
    }
    albedo *= _BaseColor.rgb;
    // POM の谷を暗くする(窪みの中は光が届きにくい)。
    albedo *= 1.0 - _MoonPomParams2.w * pom.weight * (1.0 - pom.relief);
    float3 color = MoonShade(albedo, normalWS, viewWS, pom.sunVisibility);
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
    }
    outputColor = half4(color, 1);
#elif defined(MOON_PASS_DEPTH_NORMALS)
    outputColor = half4(normalize(input.normalWS) * 0.5 + 0.5, 0);
#else
    outputColor = input.positionCS.z;
#endif
    // 深度は交点から(色だけ POM にして深度を面のままにしない)。POM が無効な画素は従来どおり頂点の補間した位置。
    outputDepth = MoonInvariantFragmentDepth(pom.active ? float4(pom.hitOS, 1.0) : input.positionOS, input.positionCS.z);
}

#endif
