// Asteria のシェーダーが共有する、天体に依存しない模様の関数（箱フィルターした線、区画の模様を見せる重み）。
// 長さの単位はどれも m。footprint は 1 画素が覆う長さで、模様が画素より細かいときは平均へ置き換えます（遠景でちらつかない）。
#ifndef ASTERIA_PATTERNS_INCLUDED
#define ASTERIA_PATTERNS_INCLUDED

// 区画の模様をそのまま見せる重み。区画が画素の 4 倍以下で 0（平均）、8 倍以上で 1。
// 数画素の乱数の区画は砂粒のように見えるので、十分に大きくなってから見せます。
float AsteriaResolved(float cellSize, float footprint)
{
    return saturate(cellSize / max(footprint * 4.0, 1e-3) - 1.0);
}

// 周期 period(m) ごとに幅 width(m) の線が並ぶときの、0 から x までに線が占める長さ。
float AsteriaLineIntegral(float x, float period, float width)
{
    float q = x / period;
    return floor(q) * width + min(frac(q) * period, width);
}

// 区画の境（x = 0, period, ...）を中心にした幅 width の線が、中心 x・幅 filter の画素に占める割合（箱フィルター）。
float AsteriaLineCoverage(float x, float period, float width, float filter)
{
    float f = max(filter, 1e-3);
    float x0 = x + 0.5 * width - 0.5 * f;
    return saturate((AsteriaLineIntegral(x0 + f, period, width) - AsteriaLineIntegral(x0, period, width)) / f);
}

// 1 本の線（中心からの距離 distance、幅 width）が画素に占める割合。
float AsteriaSingleLine(float distance, float width, float footprint)
{
    float f = max(footprint, 1e-3);
    float lo = max(distance - 0.5 * f, -0.5 * width);
    float hi = min(distance + 0.5 * f, 0.5 * width);
    return saturate((hi - lo) / f);
}

#endif
