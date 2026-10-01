// SolarSystemの天体の照明(SolarBodyLit)の純関数。URPの主光源は使わず、SolarSystemShadingが毎フレーム入れるglobal配列から計算します。
// 配列の添字はSolarBody(0〜28)。受光天体の天体固定座標(Meshローカル: X=本初子午線、Y=北極、Z=東経90°、メートル)で扱います。
//   _SolarSun[i]      : xyz = 天体中心から太陽へ向かう単位ベクトル(Meshローカル)、w = 太陽放射照度(圧縮した逆二乗)
//   _SolarSunWorld[i] : xyz = 同じ向き(Unity座標=Logical World軸)、w = 太陽の見かけの角半径(rad)
//   _SolarOcc[i*4+k]  : xyz = k番目の掩蔽球の中心(受光天体中心からのMeshローカル、メートル)、w = 半径(メートル、0で無効)
#ifndef SOLAR_SHADING_INCLUDED
#define SOLAR_SHADING_INCLUDED

#define SOLAR_OCCLUDERS_PER_BODY 4

float4 _SolarSun[32];
float4 _SolarSunWorld[32];
float4 _SolarOcc[128];

// 角半径r1(太陽)の円板のうち、角半径r2の円板(中心の角距離d)に隠されない割合(0〜1)。小さな角では平面の円と同じ。
float SolarDiscVisibleFraction(float r1, float r2, float d)
{
    if (d >= r1 + r2)
    {
        return 1.0;
    }
    float small = min(r1, r2);
    if (d <= abs(r1 - r2))
    {
        // 一方が他方に完全に入る。掩蔽体が大きければ全食、小さければ金環。
        return r2 >= r1 ? 0.0 : 1.0 - (r2 * r2) / (r1 * r1);
    }
    float a1 = (d * d + r1 * r1 - r2 * r2) / (2.0 * d * r1);
    float a2 = (d * d + r2 * r2 - r1 * r1) / (2.0 * d * r2);
    float lens = r1 * r1 * acos(clamp(a1, -1.0, 1.0)) + r2 * r2 * acos(clamp(a2, -1.0, 1.0))
        - 0.5 * sqrt(max(0.0, (-d + r1 + r2) * (d + r1 - r2) * (d - r1 + r2) * (d + r1 + r2)));
    return saturate(1.0 - lens / (3.14159265 * r1 * r1));
}

// 受光天体iの表面の点P(Meshローカル、メートル)で見える太陽円板の割合(日食・月食・衛星の影、半影つき)。
float SolarSunVisibility(uint body, float3 positionLocal)
{
    float3 sunDirection = _SolarSun[body].xyz;
    float sunRadius = _SolarSunWorld[body].w;
    float visible = 1.0;
    [unroll]
    for (uint k = 0; k < SOLAR_OCCLUDERS_PER_BODY; k++)
    {
        float4 occluder = _SolarOcc[body * SOLAR_OCCLUDERS_PER_BODY + k];
        if (occluder.w > 0.0)
        {
            float3 toOccluder = occluder.xyz - positionLocal;
            float distance = max(length(toOccluder), occluder.w);
            float cosine = dot(toOccluder / distance, sunDirection);
            if (cosine > 0.0)
            {
                float occluderRadius = asin(min(occluder.w / distance, 1.0));
                float separation = acos(clamp(cosine, -1.0, 1.0));
                visible *= SolarDiscVisibleFraction(sunRadius, occluderRadius, separation);
            }
        }
    }
    return visible;
}

// 球・回転楕円体の点P(Meshローカル、メートル)の外向き法線。radiiは(a, c, b) = Meshローカル軸ごとの半径。
float3 SolarEllipsoidNormal(float3 positionLocal, float3 radii)
{
    return normalize(positionLocal / (radii * radii));
}

#endif
