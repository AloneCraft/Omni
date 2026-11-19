// 月面の接触の影(着地した球 2 つが、地面へ落とす環境光の遮蔽と主光源の落ち影)。デモ共通の月のシェーダー(LunarTerrainVG)が読む。
// 球が無い場面(Moon・EarthToMoon)では何も変えない: 基準点が無い(_PlanetCellRef.w <= 0.5)か、球の半径が 0 なら遮蔽 1・影 1 を返す。
// 値は使う側が global で書く(2026-11-19、CosmicScale の着地したボールの接触の影を共通のシェーダーへ移した)。
#ifndef LUNAR_CONTACT_SHADE_INCLUDED
#define LUNAR_CONTACT_SHADE_INCLUDED

// 着地した球 2 つ。xyz = 中心 − 基準点(月の局所、m)、w = 半径(0 なら無し)。
float4 _LunarContactBalls[2];
// 主光源へ向かう向き(月の局所)。w は使わない。
float4 _LunarContactLight;

// 点 q(基準点からの相対、月の局所)・法線 n(月の局所)の、球 2 つによる環境光の遮蔽(球の立体角の近似)と、主光源の落ち影(光線が球に近いほど暗い)。
void LunarContactShade(float3 q, float3 n, out float occlusion, out float shadow)
{
    occlusion = 1.0;
    shadow = 1.0;
    if (_LunarContactBalls[0].w <= 0.0 && _LunarContactBalls[1].w <= 0.0) return;
    float3 lightDirection = normalize(_LunarContactLight.xyz);
    [unroll] for (int i = 0; i < 2; i++)
    {
        float4 ball = _LunarContactBalls[i];
        if (ball.w <= 0.0) continue;
        float3 toBall = ball.xyz - q;
        float distance2 = max(dot(toBall, toBall), ball.w * ball.w);
        float3 direction = toBall * rsqrt(max(dot(toBall, toBall), 1e-10));
        float ao = saturate(dot(n, direction)) * (ball.w * ball.w) / distance2;
        occlusion *= 1.0 - 0.9 * ao;
        float along = dot(toBall, lightDirection);
        if (along > 0.0)
        {
            float3 closest = q + lightDirection * along;
            float miss = length(closest - ball.xyz);
            shadow *= lerp(0.08, 1.0, smoothstep(ball.w * 0.85, ball.w * 1.3, miss));
        }
    }
}
#endif
