// 地球の天体座標(+Y 北極、+X 経度 0、+Z 東経 90 度)と画像の UV。C# の EarthDefinition.UvFromDirection と同じ式。
#ifndef EARTH_FRAME_INCLUDED
#define EARTH_FRAME_INCLUDED

// 経度の継ぎ目(u が 1 から 0 へ跳ぶ所)でミップが最も粗くならないよう、継ぎ目を反対側へ移した u と比べて、画面上の変化が小さい方を使います。
float2 EarthUvFromDirection(float3 direction)
{
    float u = atan2(direction.z, direction.x) / (2.0 * PI) + 0.5;
    float v = asin(clamp(direction.y, -1.0, 1.0)) / PI + 0.5;
    float wrapped = frac(u + 0.5) - 0.5;
    return float2(fwidth(u) <= fwidth(wrapped) + 1e-6 ? u : wrapped, v);
}
#endif
