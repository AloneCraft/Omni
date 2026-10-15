// 島の近くの体積雲のレイマーチ(DX12の拡張)。AtmosphereCompositeの半解像度のPass 2(AtmosphereVolume)だけが使います。
// E2AtmosphereCommon.hlslとE2Clouds.hlslの後に読み込みます。
#ifndef E2_CLOUD_VOLUME_INCLUDED
#define E2_CLOUD_VOLUME_INCLUDED

// 島の近くの体積雲(DX12の拡張、E2VolumeDensity)。視線が積雲の層(1.9〜3.4km)を通る区間を24段でレイマーチします。
// 各点では太陽方向に2段(80mと350m)の光学的厚さからBeer-Powderと位相関数で明るさを決めます。
// 戻り値は雲の放射輝度(不透明度を掛けた後)と不透明度、depthKmは不透明度で重み付けした雲までの距離です。
float4 E2MarchVolume(float3 origin, float3 direction, float maxT, float2 pixel, float3 sunBase, out float depthKm)
{
    depthKm = 0.0;
#if defined(SHADER_API_WEBGPU)
    return 0.0;
#else
    if (_E2CloudVolume.x < 0.5)
    {
        return 0.0;
    }
    float rb = _E2AtmPlanet.x + E2_VOLUME_BOTTOM_KM;
    float rt = _E2AtmPlanet.x + E2_VOLUME_TOP_KM;
    float2 top = E2RaySphere(origin, direction, rt);
    if (top.y <= 0.0)
    {
        return 0.0;
    }
    float2 bottom = E2RaySphere(origin, direction, rb);
    float r = length(origin);
    float tStart = 0.0;
    float tEnd = top.y;
    if (r > rt)
    {
        tStart = top.x;
    }
    else if (r < rb)
    {
        tStart = bottom.y;
    }
    if (r >= rb && bottom.x > 0.0)
    {
        tEnd = bottom.x;
    }
    // カメラが層の中にいるときは、段の間隔を2乗で広げて近くを細かく進み、段数を増やして区域の半径(40km)までにします
    // (水平に近い視線は層の中を60km先まで通り、24段の等間隔では2.5kmごとになって近くの雲の塊を取りこぼしました)。
    // 層の外から横切る視線は24段の等間隔です。
    bool inside = r >= rb && r <= rt;
    float range = 60.0;
    int steps = 24;
    if (inside)
    {
        range = E2_VOLUME_RADIUS_KM;
        steps = 40;
    }
    tEnd = min(min(tEnd, maxT), tStart + range);
    if (tEnd <= tStart)
    {
        return 0.0;
    }
    // 区間の両端と中点が体積雲の区域の外なら描きません(アンカーから離れた視線の早期棄却)。
    float3 a = origin + direction * tStart;
    float3 b = origin + direction * tEnd;
    float3 m = origin + direction * (0.5 * (tStart + tEnd));
    if (E2VolumeWeight(a) <= 0.0 && E2VolumeWeight(b) <= 0.0 && E2VolumeWeight(m) <= 0.0)
    {
        return 0.0;
    }
    // 画素ごとに固定の揺らぎで段の縞を隠します(Interleaved Gradient Noise)。
    float jitter = frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
    float3 sun = normalize(_E2AtmSun.xyz);
    float mu = dot(direction, sun);
    float phase = lerp(E2HenyeyGreenstein(mu, -0.2), E2HenyeyGreenstein(mu, 0.75), 0.7) * 4.0 * PI;
    float transmittance = 1.0;
    float3 light = 0.0;
    float weightSum = 0.0;
    float depthSum = 0.0;
    [loop]
    for (int i = 0; i < steps; i++)
    {
        float x0 = (i + jitter) / steps;
        float x1 = (i + 1 + jitter) / steps;
        if (inside)
        {
            x0 *= x0;
            x1 *= x1;
        }
        float t = tStart + x0 * (tEnd - tStart);
        float dt = (x1 - x0) * (tEnd - tStart);
        float3 p = origin + direction * t;
        // 細かいWorleyは10〜20kmで平均へ移します。
        float density = E2VolumeDensity(p, 1.0 - smoothstep(10.0, 20.0, t));
        if (density < 0.01)
        {
            continue;
        }
        float lightTau = E2VolumeDensity(p + sun * 0.08, 0.0) * 0.12 + E2VolumeDensity(p + sun * 0.35, 0.0) * 0.35;
        float beer = exp(-lightTau);
        float powder = 1.0 - exp(-2.0 * lightTau);
        float3 up = normalize(p);
        float heightFraction = saturate((length(p) - rb) / (rt - rb));
        float3 sunLight = sunBase * E2SunTransmittance(p, sun) * beer * lerp(1.0, powder * 2.0, 0.5) * phase;
        float3 ambient = sunBase * 0.22 * saturate(dot(sun, up) + 0.25) * (0.6 + 0.4 * heightFraction);
        float stepT = exp(-density * dt);
        float absorbed = transmittance * (1.0 - stepT);
        light += absorbed * (sunLight + ambient) * 0.9;
        depthSum += absorbed * t;
        weightSum += absorbed;
        transmittance *= stepT;
        if (transmittance < 0.01)
        {
            break;
        }
    }
    depthKm = tEnd;
    if (weightSum > 0.0)
    {
        depthKm = depthSum / weightSum;
    }
    return float4(light, 1.0 - transmittance);
#endif
}

#endif
