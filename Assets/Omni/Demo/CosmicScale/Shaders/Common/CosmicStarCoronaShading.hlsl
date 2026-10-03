// 恒星のコロナ・外層大気（CosmicStarCorona、StarCorona）。恒星と同じ中心の大きな殻に描き、視線と中心の最接近距離 b から光を求めて加算します。
// 光は縁の外へ指数的に減り、方向ごとのノイズで筋（ストリーマー）を作り、ゆっくり動かします。恒星の円板の内側には足しません。
// _CosmicP0: rgb = 色、w = 強さ。_CosmicP1: x = 恒星の半径 ÷ 殻の半径、y = 減衰の長さ（恒星の半径の倍数）、z = 筋の強さ、w = 時間の倍率。
#ifndef COSMIC_STAR_CORONA_SHADING_INCLUDED
#define COSMIC_STAR_CORONA_SHADING_INCLUDED

float4 CosmicShellShade(CosmicRay ray)
{
    float starRadius = 0.5 * _CosmicP1.x;
    float tc = -dot(ray.origin, ray.direction);
    float3 closest = ray.origin + ray.direction * tc;
    float b = length(closest);
    if (b < starRadius * 0.995) return 0;
    float height = (b - starRadius) / starRadius;
    float falloff = exp(-height / max(_CosmicP1.y, 1e-3));
    float edge = smoothstep(0.5, 0.42, b);
    float3 u = closest / max(b, 1e-6);
    float t = CosmicSeconds() * _CosmicP1.w;
    // 方向ごとの筋（中心からの方向だけに依存するノイズを、時間でゆっくり回す）。
    float3 su = CosmicRotateY(u, t * 0.01);
    float streamer = CosmicFbm(su * 9.0 + _CosmicBody.z, 4, ray.pixelAngle * 30.0, 2.1, 0.5);
    float streak = saturate(0.75 + _CosmicP1.z * streamer * 0.8);
    float glow = falloff * streak * edge;
    float3 color = _CosmicP0.rgb * glow * _CosmicP0.w * CosmicEmission();
    return float4(color, 0);
}

#endif
