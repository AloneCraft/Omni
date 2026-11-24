// SolarSystem の地表(VG の PlanetHeightTerrainSource の Cell)の頂点・フラグメントの共通部。
// 使う側は Core.hlsl → RadialInject.hlsl → SolarDepthInvariance.hlsl → SolarShading.hlsl → このファイルの順に読み、
// パスを SOLAR_TERRAIN_PASS_FORWARD / SOLAR_TERRAIN_PASS_DEPTH_ONLY / SOLAR_TERRAIN_PASS_DEPTH_NORMALS のどれかで define する。
// 物体空間は Cell の原点からの差(天体固定座標の軸、メートル)。天体固定座標の位置は、VG が Cell ごとに書く Cell の原点(_PlanetCellUp = xyz 方向、w 距離)に
// 物体空間の位置を足した点。照明は SolarBodyLit の拡散および地球と同じ式で、天体固定座標の _SolarSun[天体] と食(SolarSunVisibility)・屈折光、物理視線と太陽方向を使う
// (URP のライト・Radial のラスタ位置は使わない)。照明の入力が無い(_SolarShadingValid が 0、放射照度が 0 以下・非有限)ときは診断色を出す(Fail Closed)。
// 深度を書く 3 つのパスは SolarDepthInvariance の precise 関数で、クリップ座標と SV_Depth を一致させる(Depth Priming の穴を防ぐ)。
#ifndef SOLAR_TERRAIN_PASS_INCLUDED
#define SOLAR_TERRAIN_PASS_INCLUDED

// 全パスで同じ配置(BRG は UnityPerMaterial の大きさが違う描画を拒否する)。
CBUFFER_START(UnityPerMaterial)
    float4 _BaseColor;
    float4 _SolarGlobalMap_ST;
    float4 _SolarEarth;
    // x = 天体の添字(SolarBody)、y = 種類(0 = タイル、1 = global、2 = 地球)、z = 屈折光を受けるか(月)。
    float4 _SolarBody;
    float4 _SolarSourceResolution; // 元色/標高のm/画素、半径、色変動幅。全pass共通。
    float _SolarGlobalMapFallback; // Approved streamed sphere maps only; a resident tile always wins.
CBUFFER_END

// Cell ごとの色のタイル(BC1 の Texture2DArray)。天体ごとに SolarSurfaceController が Material に置く。
TEXTURE2D(_SolarGlobalMap); SAMPLER(sampler_SolarGlobalMap);
TEXTURE2D(_NightMap); SAMPLER(sampler_NightMap);
TEXTURE2D(_LandMask); SAMPLER(sampler_LandMask);
TEXTURE2D(_CloudMap); SAMPLER(sampler_CloudMap);
TEXTURE2D_ARRAY(_SolarTerrainTiles); SAMPLER(sampler_SolarTerrainTiles);
// SolarSystemShading が照明の配列を書いたフレームで 1。0 なら照明の入力が無い。
float _SolarShadingValid;
// VG が Cell ごとに MaterialPropertyBlock で書く値。xyz = Cell の原点の外向きの単位方向(天体固定座標)、w = 天体の中心から Cell の原点までの距離。
float4 _PlanetCellUp;
// 色のタイル(_PlanetTileSlice・_PlanetTileMap)と色のゆらぎは VG の共通部品(PlanetSurfaceColor.hlsl)。
#include "Assets/Omni/Experimental/Core/VirtualGeometry/Shaders/PlanetSurfaceColor.hlsl"
// 生成クレーター(VG の共通部品。月だけ。Cell ごとの値は PlanetCraterShadingSource が書き、無い天体では _VGCraterInfo.x = 0 で何もしない)。
#include "Assets/Omni/Experimental/Core/VirtualGeometry/Shaders/PlanetCraters.hlsl"

struct SolarTerrainAttributes
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionOS : POSITION;
    float3 normalOS   : NORMAL;
    float2 uv         : TEXCOORD0;
};

struct SolarTerrainVaryings
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionCS : SV_POSITION;
    float4 positionOS : TEXCOORD0;
    float2 uv         : TEXCOORD1;
    float3 normalWS   : TEXCOORD2;
    float3 normalOS   : TEXCOORD3;
};

SolarTerrainVaryings SolarTerrainVertex(SolarTerrainAttributes input)
{
    UNITY_SETUP_INSTANCE_ID(input);
    SolarTerrainVaryings output = (SolarTerrainVaryings)0;
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    precise float3 positionOS = input.positionOS.xyz;
    float3 normalOS = input.normalOS;
    if (OmniRadialUsesLogicalTransform())
    {
        output.positionCS = OmniRadialInvariantLogicalClip(positionOS);
#if defined(SOLAR_TERRAIN_PASS_DEPTH_NORMALS)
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

void SolarTerrainFragment(SolarTerrainVaryings input, out half4 outputColor : SV_Target, out float outputDepth : SV_Depth)
{
    UNITY_SETUP_INSTANCE_ID(input);
    input.uv /= max(input.positionOS.w, 1.0e-30f);
    input.normalOS /= max(input.positionOS.w, 1.0e-30f);
    input.normalWS /= max(input.positionOS.w, 1.0e-30f);
    float3 objectPositionDetail=input.positionOS.xyz/input.positionOS.w;
    float3 localMeters=objectPositionDetail+_PlanetCellUp.xyz*(_PlanetCellUp.w-_SolarSourceResolution.z);
    float minimumPixelMeters,maximumPixelMeters;
    VGPixelFootprint(localMeters,minimumPixelMeters,maximumPixelMeters);
    float3 surfaceDirection=normalize(_PlanetCellUp.xyz*_SolarSourceResolution.z+localMeters);
    float3 detailNormal=normalize(input.normalOS);
    float normalWeight=VGSourceDetailWeight(_SolarSourceResolution.y,minimumPixelMeters);
    if(normalWeight>0&&_VGNoiseShadingInfo.x>0)
        detailNormal=normalize(lerp(detailNormal,VGPlanetNoiseShadingNormal(detailNormal,surfaceDirection,localMeters,maximumPixelMeters),normalWeight));
#if defined(SOLAR_TERRAIN_PASS_FORWARD)
    uint body = (uint)(_SolarBody.x + 0.5);
    float3 objectPosition = input.positionOS.xyz / input.positionOS.w;
    // 天体固定座標(メートル): Cell の原点(方向 × 距離)+ 物体空間の位置。法線は起伏のある地面の法線(物体空間の軸 = 天体固定座標の軸)。
    float3 positionLocal = _PlanetCellUp.xyz * _PlanetCellUp.w + objectPosition;
    float3 normalLocal = detailNormal;
    float3 sunLocal = _SolarSun[body].xyz;
    // 生成クレーター: 画素の点を基準球へ投影した位置で評価し、法線の勾配・明るさ・太陽の影を足す(凹みのうちメッシュで表せる大きさは CPU が入れている)。
    float craterRatio = 1.0;
    float craterShadow = 1.0;
    if (_VGCraterInfo.x > 0.5 && dot(sunLocal, sunLocal) > 0.5)
    {
        float craterRadius = max(_VGCraterInfo.y, 1.0);
        float3 craterLocal = PlanetNoiseLocalMeters(objectPosition, _PlanetCellUp.xyz, _PlanetCellUp.w, craterRadius);
        float3 craterUp = normalize(_PlanetCellUp.xyz + craterLocal / craterRadius);
        float3 craterGradient = 0.0;
        VGPlanetCraters(craterLocal, craterUp, normalize(sunLocal), maximumPixelMeters, 1.0, craterGradient, craterRatio, craterShadow);
        normalLocal = normalize(normalLocal - craterGradient);
    }
    float irradiance = _SolarSun[body].w;
    float3 color;
    if (_SolarShadingValid < 0.5 || !(irradiance > 0.0) || !(dot(sunLocal, sunLocal) > 0.5))
    {
        // 照明の入力が無い: もっともらしい照明を作らず、診断色にする。
        color = float3(1.0, 0.0, 1.0);
    }
    else
    {
        // 色: Resident tile を最優先。許可済みstreamed bodyだけ、未着 tileを球の既存global mapで補う。fallbackも無ければ従来の中間灰色。
        float3 albedo = float3(0.18, 0.18, 0.18);
        float2 globalUv = 0;
        bool sampleGlobalMap = _SolarBody.y > 0.5;
        if (!sampleGlobalMap && _SolarGlobalMapFallback > 0.5 && _PlanetTileSlice.x <= -0.5)
        {
            sampleGlobalMap = true;
        }
        if (sampleGlobalMap)
        {
            float3 directionLocal = normalize(positionLocal);
            globalUv = float2(atan2(directionLocal.z, directionLocal.x) / 6.28318530718 + 0.5, asin(clamp(directionLocal.y, -1.0, 1.0)) / 3.14159265359 + 0.5);
            globalUv = globalUv * _SolarGlobalMap_ST.xy + _SolarGlobalMap_ST.zw;
            albedo = SAMPLE_TEXTURE2D(_SolarGlobalMap, sampler_SolarGlobalMap, globalUv).rgb;
        }
        else
        {
            float3 tile;
            if (VGSampleCellTile(TEXTURE2D_ARRAY_ARGS(_SolarTerrainTiles, sampler_SolarTerrainTiles), input.uv, tile))
            {
                albedo = tile;
            }
        }
        // 対称な零平均の変動で、全球画像の大きな模様と平均反射率を維持する(VG の共通部品)。
        albedo = VGApplyColorNoise(albedo, localMeters, minimumPixelMeters, maximumPixelMeters);
        albedo *= _BaseColor.rgb * craterRatio;
        // SolarBodyLit の拡散(kind 0)と同じ式: 拡散 + 食 + 本影の屈折光 + 環境光。
        float sunCosine = dot(normalLocal, sunLocal);
        float visibility = SolarSunVisibility(body, positionLocal);
        float refracted = _SolarBody.z > 0.5 ? SolarRefractedWeight(body, positionLocal) : 0.0;
        float diffuse = saturate(sunCosine) * visibility * craterShadow;
        float3 refractedLight = SOLAR_REFRACTED_TINT * (SOLAR_REFRACTED_BRIGHTNESS * refracted * (1.0 - visibility) * saturate(sunCosine));
        float3 ambient = float3(0.015, 0.016, 0.02);
        float3 emission = 0;
        float glint = 0;
        float rim = 0;
        if (_SolarBody.y > 1.5)
        {
            float land = SAMPLE_TEXTURE2D(_LandMask, sampler_LandMask, globalUv).r;
            float cloud = saturate(SAMPLE_TEXTURE2D(_CloudMap, sampler_CloudMap, globalUv).r * _SolarEarth.y);
            float3 haze = float3(0.02, 0.045, 0.12) * _SolarEarth.x;
            albedo = 1.0 - (1.0 - albedo) * (1.0 - haze);
            albedo = lerp(albedo, float3(0.92, 0.93, 0.95), cloud);
            float water = saturate(1.0 - land) * (1.0 - cloud);
            // 球と同じ物理視線を描画中のカメラごとに再構成する。
            float3 viewWS = normalize(OmniRadialReconstructLogicalViewDirection(input.positionOS));
            float3 normalWS = normalize(input.normalWS);
            float3 sunWS = _SolarSunWorld[body].xyz;
            float3 halfVector = normalize(sunWS + viewWS);
            float exponent = 4000.0;
            glint = min(water * 0.02 * (exponent + 2.0) / (2.0 * 3.14159265) * pow(saturate(dot(normalWS, halfVector)), exponent)
                * saturate(dot(normalWS, sunWS)) * _SolarEarth.w, 6.0);
            float night = smoothstep(0.08, -0.12, sunCosine) * (1.0 - cloud * 0.8);
            emission = SAMPLE_TEXTURE2D(_NightMap, sampler_NightMap, globalUv).rgb * _SolarEarth.z * night;
            rim = pow(1.0 - saturate(dot(normalWS, viewWS)), 4.0) * saturate(sunCosine + 0.15);
        }
        color = albedo * (irradiance * (diffuse + refractedLight) + ambient) + irradiance * visibility * glint
            + emission + float3(0.10, 0.24, 0.60) * (irradiance * rim * 0.35 * _SolarEarth.x);
    }
    outputColor = half4(color, 1);
#elif defined(SOLAR_TERRAIN_PASS_DEPTH_NORMALS)
    float3 normalWS;
    if(OmniRadialUsesLogicalTransform())
    {
        RadialMapSample normalSample=OmniRadialObjectSample(objectPositionDetail);
        normalWS=OmniRadialObjectToMappedNormal(objectPositionDetail,detailNormal,normalSample);
    }
    else normalWS=TransformObjectToWorldNormal(detailNormal);
    outputColor = half4(normalize(normalWS) * 0.5 + 0.5, 0);
#else
    outputColor = input.positionCS.z;
#endif
    outputDepth = OmniRadialResolveFragmentDepth(input.positionOS, input.positionCS.z);
}

#endif
