// SolarSystem の地表(VG の PlanetHeightTerrainSource の Cell)の頂点・フラグメントの共通部。
// 使う側は Core.hlsl → RadialInject.hlsl → SolarDepthInvariance.hlsl → SolarShading.hlsl → このファイルの順に読み、
// パスを SOLAR_TERRAIN_PASS_FORWARD / SOLAR_TERRAIN_PASS_DEPTH_ONLY / SOLAR_TERRAIN_PASS_DEPTH_NORMALS のどれかで define する。
// 物体空間は Cell の原点からの差(天体固定座標の軸、メートル)。天体固定座標の位置は、VG が Cell ごとに書く Cell の原点(_PlanetCellUp = xyz 方向、w 距離)に
// 物体空間の位置を足した点。照明は SolarBodyLit の拡散(kind 0)と同じ式で、天体固定座標の _SolarSun[天体] と食(SolarSunVisibility)・屈折光だけを使う
// (URP のライト・Radial のラスタ位置は使わない)。照明の入力が無い(_SolarShadingValid が 0、放射照度が 0 以下・非有限)ときは診断色を出す(Fail Closed)。
// 深度を書く 3 つのパスは SolarDepthInvariance の precise 関数で、クリップ座標と SV_Depth を一致させる(Depth Priming の穴を防ぐ)。
#ifndef SOLAR_TERRAIN_PASS_INCLUDED
#define SOLAR_TERRAIN_PASS_INCLUDED

// 全パスで同じ配置(BRG は UnityPerMaterial の大きさが違う描画を拒否する)。
CBUFFER_START(UnityPerMaterial)
    float4 _BaseColor;
    // x = 天体の添字(SolarBody)、y = 種類(0 = 拡散)、z = 屈折光を受けるか(月)。
    float4 _SolarBody;
CBUFFER_END

// Cell ごとの色のタイル(BC1 の Texture2DArray)。天体ごとに SolarSurfaceController が Material に置く。
TEXTURE2D_ARRAY(_SolarTerrainTiles); SAMPLER(sampler_SolarTerrainTiles);
// SolarSystemShading が照明の配列を書いたフレームで 1。0 なら照明の入力が無い。
float _SolarShadingValid;
// VG が Cell ごとに MaterialPropertyBlock で書く値。xyz = Cell の原点の外向きの単位方向(天体固定座標)、w = 天体の中心から Cell の原点までの距離。
float4 _PlanetCellUp;
// 色のタイル(StreamedCellTileSource が Cell ごとに書く)。_PlanetTileSlice.x = slice(無ければ −1)、_PlanetTileMap = Cell の UV からタイルの UV への変換。
float4 _PlanetTileSlice;
float4 _PlanetTileMap;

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
        output.positionCS = SolarInvariantLogicalClip(positionOS);
#if defined(SOLAR_TERRAIN_PASS_DEPTH_NORMALS)
        RadialMapSample mapSample = OmniRadialObjectSample(positionOS);
        output.normalWS = OmniRadialObjectToMappedNormal(positionOS, normalOS, mapSample);
#else
        output.normalWS = OmniRadialObjectToLogicalNormal(normalOS);
#endif
    }
    else
    {
        output.positionCS = SolarInvariantObjectClip(positionOS);
        output.normalWS = TransformObjectToWorldNormal(normalOS);
    }
    output.positionOS = SolarInvariantDepthPosition(positionOS);
    output.uv = input.uv;
    output.normalOS = normalOS;
    return output;
}

void SolarTerrainFragment(SolarTerrainVaryings input, out half4 outputColor : SV_Target, out float outputDepth : SV_Depth)
{
    UNITY_SETUP_INSTANCE_ID(input);
#if defined(SOLAR_TERRAIN_PASS_FORWARD)
    uint body = (uint)(_SolarBody.x + 0.5);
    float3 objectPosition = input.positionOS.xyz / input.positionOS.w;
    // 天体固定座標(メートル): Cell の原点(方向 × 距離)+ 物体空間の位置。法線は起伏のある地面の法線(物体空間の軸 = 天体固定座標の軸)。
    float3 positionLocal = _PlanetCellUp.xyz * _PlanetCellUp.w + objectPosition;
    float3 normalLocal = normalize(input.normalOS);
    float3 sunLocal = _SolarSun[body].xyz;
    float irradiance = _SolarSun[body].w;
    float3 color;
    if (_SolarShadingValid < 0.5 || !(irradiance > 0.0) || !(dot(sunLocal, sunLocal) > 0.5))
    {
        // 照明の入力が無い: もっともらしい照明を作らず、診断色にする。
        color = float3(1.0, 0.0, 1.0);
    }
    else
    {
        // 色: 届いたタイルから。届くまでは(祖先のタイルがあればそれで、無ければ)中間の灰色。偽の画像で埋めない。
        float3 albedo = float3(0.18, 0.18, 0.18);
        if (_PlanetTileSlice.x > -0.5)
        {
            float2 tileUv = input.uv * _PlanetTileMap.xy + _PlanetTileMap.zw;
            // slice は float のまま渡す(D3D12 で (uint) の動的な値が別の slice に化けた。Moon デモで確認)。
            albedo = SAMPLE_TEXTURE2D_ARRAY(_SolarTerrainTiles, sampler_SolarTerrainTiles, tileUv, round(_PlanetTileSlice.x)).rgb;
        }
        albedo *= _BaseColor.rgb;
        // SolarBodyLit の拡散(kind 0)と同じ式: 拡散 + 食 + 本影の屈折光 + 環境光。
        float sunCosine = dot(normalLocal, sunLocal);
        float visibility = SolarSunVisibility(body, positionLocal);
        float refracted = _SolarBody.z > 0.5 ? SolarRefractedWeight(body, positionLocal) : 0.0;
        float diffuse = saturate(sunCosine) * visibility;
        float3 refractedLight = SOLAR_REFRACTED_TINT * (SOLAR_REFRACTED_BRIGHTNESS * refracted * (1.0 - visibility) * saturate(sunCosine));
        float3 ambient = float3(0.015, 0.016, 0.02);
        color = albedo * (irradiance * (diffuse + refractedLight) + ambient);
    }
    outputColor = half4(color, 1);
#elif defined(SOLAR_TERRAIN_PASS_DEPTH_NORMALS)
    outputColor = half4(normalize(input.normalWS) * 0.5 + 0.5, 0);
#else
    outputColor = input.positionCS.z;
#endif
    outputDepth = SolarInvariantFragmentDepth(input.positionOS, input.positionCS.z);
}

#endif
