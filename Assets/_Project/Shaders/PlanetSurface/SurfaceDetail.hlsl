#ifndef OMNI_SURFACE_DETAIL_INCLUDED
#define OMNI_SURFACE_DETAIL_INCLUDED
TEXTURE2D_ARRAY(_SurfaceNormalAtlas);
SAMPLER(sampler_SurfaceNormalAtlas);
// 専用検証Playerだけが設定します。0は製品描画、1は細部法線を外した比較です。
float _SurfaceDiagnosticMode;

uint SurfaceMicroHash(uint3 cell, uint seed) {
    uint value = seed ^ (cell.x * 0x9E3779B9u) ^ (cell.y * 0x85EBCA6Bu) ^ (cell.z * 0xC2B2AE35u);
    value ^= value >> 16;
    value *= 0x7FEB352Du;
    value ^= value >> 15;
    value *= 0x846CA68Bu;
    return value ^ (value >> 16);
}

int SurfaceMicroWrap(int value, int period) {
    int wrapped = value % period;
    return wrapped < 0 ? wrapped + period : wrapped;
}

float SurfaceMicroCorner(int3 cell, int period, uint seed) {
    uint3 wrapped = uint3(
        SurfaceMicroWrap(cell.x, period),
        SurfaceMicroWrap(cell.y, period),
        SurfaceMicroWrap(cell.z, period));
    return (SurfaceMicroHash(wrapped, seed) & 0x00FFFFFFu) * (2.0 / 16777215.0) - 1.0;
}

// 周期value noiseの値と、格子座標に対する解析勾配を返します。
float4 SurfaceMicroNoise(float3 positionMeters, float scaleMeters, int period, uint seed) {
    float3 grid = positionMeters / scaleMeters;
    int3 cell = int3(floor(grid));
    float3 f = frac(grid);
    float3 u = f * f * (3.0 - 2.0 * f);
    float3 du = 6.0 * f * (1.0 - f);
    float v000 = SurfaceMicroCorner(cell + int3(0, 0, 0), period, seed);
    float v100 = SurfaceMicroCorner(cell + int3(1, 0, 0), period, seed);
    float v010 = SurfaceMicroCorner(cell + int3(0, 1, 0), period, seed);
    float v110 = SurfaceMicroCorner(cell + int3(1, 1, 0), period, seed);
    float v001 = SurfaceMicroCorner(cell + int3(0, 0, 1), period, seed);
    float v101 = SurfaceMicroCorner(cell + int3(1, 0, 1), period, seed);
    float v011 = SurfaceMicroCorner(cell + int3(0, 1, 1), period, seed);
    float v111 = SurfaceMicroCorner(cell + int3(1, 1, 1), period, seed);
    float x00 = lerp(v000, v100, u.x), x10 = lerp(v010, v110, u.x);
    float x01 = lerp(v001, v101, u.x), x11 = lerp(v011, v111, u.x);
    float y0 = lerp(x00, x10, u.y), y1 = lerp(x01, x11, u.y);
    float value = lerp(y0, y1, u.z);
    float dx = lerp(lerp(v100 - v000, v110 - v010, u.y),
        lerp(v101 - v001, v111 - v011, u.y), u.z) * du.x;
    float dy = lerp(x10 - x00, x11 - x01, u.z) * du.y;
    float dz = (y1 - y0) * du.z;
    return float4(value, dx, dy, dz);
}

// 32/8/2mm帯を保存せず再生成します。fwidthで画素未満の帯域を消し、遠景のちらつきを防ぎます。
float3 SurfaceMicroDetail(float3 microPosition, float3 fallbackNormal, float3 positionOS,
    bool mappedNormal, float blend, uint seed, float strength, out float grain) {
    grain = 0;
    if (blend <= 0 || strength <= 0) return fallbackNormal;
    float footprint = max(max(fwidth(microPosition.x), fwidth(microPosition.y)), fwidth(microPosition.z));
    float scales[3] = { 0.03125, 0.0078125, 0.001953125 };
    int periods[3] = { 262144, 1048576, 4194304 };
    float weights[3] = { 0.52, 0.31, 0.17 };
    float3 localGradient = 0;
    float visibleWeight = 0;
    [unroll] for (int band = 0; band < 3; band++) {
        float visibility = 1.0 - smoothstep(scales[band] * 0.5, scales[band] * 1.5, footprint);
        float4 noise = SurfaceMicroNoise(microPosition, scales[band], periods[band],
            seed + uint(band) * 0x9E3779B9u);
        float weight = weights[band] * visibility;
        grain += noise.x * weight;
        localGradient += noise.yzw * weight;
        visibleWeight += weight;
    }
    if (visibleWeight <= 0) return fallbackNormal;
    grain /= visibleWeight;
    float3 gradientWS;
    if (ScaleSpaceRadialUsesLogicalTransform()) {
        if (mappedNormal) {
            RadialMapSample sample = ScaleSpaceRadialObjectSample(positionOS);
            gradientWS = ScaleSpaceRadialObjectToMappedDirection(localGradient, sample);
        } else {
            gradientWS = ScaleSpaceRadialObjectToLogicalDirection(localGradient);
        }
    } else {
        gradientWS = TransformObjectToWorldDir(localGradient);
    }
    gradientWS -= fallbackNormal * dot(gradientWS, fallbackNormal);
    return normalize(fallbackNormal - gradientWS * strength * saturate(blend));
}

// UV2.z=0は未接続、生成済み領域だけlayer+1を格納します。
// 欠落属性のwが1でも時刻だけで有効判定せず、未生成atlasを読みません。
float3 SurfaceDetailNormal(float4 detail, float3 fallbackNormal, float3 positionOS,
    bool mappedNormal, out float roughness, out float blend) {
    roughness = 0.94;
    blend = 0;
    if (detail.z < 1 || detail.w <= 0 || (_SurfaceDiagnosticMode > 0.5 && _SurfaceDiagnosticMode < 1.5)) return fallbackNormal;
    blend = smoothstep(0, 0.15, _Time.y + 1 - detail.w);
    float4 encoded = SAMPLE_TEXTURE2D_ARRAY(_SurfaceNormalAtlas, sampler_SurfaceNormalAtlas, detail.xy, detail.z - 1);
    float3 normalOS = normalize(encoded.xyz * 2 - 1);
    float3 normalWS;
    if (ScaleSpaceRadialUsesLogicalTransform()) {
        if (mappedNormal) {
            RadialMapSample sample = ScaleSpaceRadialObjectSample(positionOS);
            normalWS = ScaleSpaceRadialObjectToMappedNormal(positionOS, normalOS, sample);
        } else {
            normalWS = ScaleSpaceRadialObjectToLogicalNormal(normalOS);
        }
    } else {
        normalWS = TransformObjectToWorldNormal(normalOS);
    }
    roughness = encoded.w;
    return normalize(lerp(fallbackNormal, normalWS, blend));
}

// CPU評価器と同じ傾斜由来の微細色です。NASAカラーへ影を焼かず、変化量を3%以内に留めます。
float SurfaceDetailAlbedoMultiplier(float roughness, float blend, float grain) {
    float slope = saturate((0.94 - roughness) * 10.0);
    float slopeMultiplier = lerp(1.0, 1.0 - 0.03 * slope, saturate(blend));
    return slopeMultiplier * lerp(1.0, 1.0 + 0.012 * grain, saturate(blend));
}
#endif
