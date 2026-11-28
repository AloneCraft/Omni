// 図 radial-mapping-curve.svg を作る(写像 F(d) = log2(1 + d·M) の曲線)。
//   node Documentation/Shared/Diagrams/_src/radial-mapping-curve.mjs
// 言葉を入れず、記号と数値だけで描く(日本語と英語のページで同じ図を使うため)。
// 式は Assets/Omni/Core/Runtime/Sharders/RadialWarp.hlsl の RadialLog2OnePlusPowerOfTwo と同じ形で計算する。
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const out = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', 'radial-mapping-curve.svg');

// F = log2(1 + 2^x)、x = log2(d·M)。大きな x でも小さな x でも桁落ちしない形。
const mapLog2 = (x) => Math.max(x, 0) + Math.log2(1 + 2 ** -Math.abs(x));

const W = 880;
const H = 440;
const L = 70;
const R = 30;
const T = 30;
const B = 60;
const xMin = -6; // log10(d·M)
const xMax = 29;
const yMax = 100;
const px = (lx) => L + ((lx - xMin) / (xMax - xMin)) * (W - L - R);
const py = (f) => H - B - (f / yMax) * (H - T - B);

const curve = [];
for (let lx = xMin; lx <= xMax + 1e-9; lx += 0.05) curve.push(`${px(lx).toFixed(1)},${py(mapLog2(lx * Math.log2(10))).toFixed(1)}`);
// 遠くでの近似 F ≈ log2(d·M)(直線)。
const asymptote = [`${px(0).toFixed(1)},${py(0).toFixed(1)}`, `${px(xMax).toFixed(1)},${py(xMax * Math.log2(10)).toFixed(1)}`];

const parts = [];
parts.push(`<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ${W} ${H}" width="${W}" height="${H}" font-family="system-ui, 'Segoe UI', sans-serif" font-size="13">`);
parts.push(`<rect width="${W}" height="${H}" fill="#ffffff"/>`);
// 目盛り
for (let lx = xMin; lx <= xMax; lx += 1) {
	const major = lx % 3 === 0;
	parts.push(`<line x1="${px(lx).toFixed(1)}" y1="${py(0)}" x2="${px(lx).toFixed(1)}" y2="${py(yMax)}" stroke="${major ? '#d5dbe3' : '#eef1f5'}" stroke-width="1"/>`);
	if (major) parts.push(`<text x="${px(lx).toFixed(1)}" y="${py(0) + 18}" text-anchor="middle" fill="#333d49">10<tspan baseline-shift="super" font-size="9">${lx}</tspan></text>`);
}
for (let f = 0; f <= yMax; f += 20) {
	parts.push(`<line x1="${px(xMin)}" y1="${py(f).toFixed(1)}" x2="${px(xMax)}" y2="${py(f).toFixed(1)}" stroke="#d5dbe3" stroke-width="1"/>`);
	parts.push(`<text x="${px(xMin) - 8}" y="${(py(f) + 4).toFixed(1)}" text-anchor="end" fill="#333d49">${f}</text>`);
}
// 曲がり始め d·M = 1
parts.push(`<line x1="${px(0).toFixed(1)}" y1="${py(0)}" x2="${px(0).toFixed(1)}" y2="${py(yMax)}" stroke="#c2410c" stroke-width="1.5" stroke-dasharray="6 4"/>`);
parts.push(`<text x="${px(0) + 8}" y="${py(yMax) + 16}" fill="#c2410c">d·M = 1</text>`);
// 近似の直線と曲線
parts.push(`<polyline points="${asymptote.join(' ')}" fill="none" stroke="#8b98a8" stroke-width="1.5" stroke-dasharray="3 4"/>`);
parts.push(`<polyline points="${curve.join(' ')}" fill="none" stroke="#1b6c99" stroke-width="3"/>`);
// 注記(記号だけ)
parts.push(`<text x="${px(-5.6)}" y="${py(7)}" fill="#1b6c99">F ≈ d·M / ln 2</text>`);
parts.push(`<text x="${px(15)}" y="${py(42)}" fill="#1b6c99" transform="rotate(-21 ${px(15)} ${py(42)})">F ≈ log₂(d·M)</text>`);
parts.push(`<text x="${px(20.5)}" y="${py(12)}" fill="#1b6c99" font-size="15">F(d) = log₂(1 + d·M)</text>`);
// 軸の名前
parts.push(`<text x="${(px(xMin) + px(xMax)) / 2}" y="${H - 14}" text-anchor="middle" fill="#10151b">d·M</text>`);
parts.push(`<text x="18" y="${(py(0) + py(yMax)) / 2}" text-anchor="middle" fill="#10151b" transform="rotate(-90 18 ${(py(0) + py(yMax)) / 2})">F(d)</text>`);
// 枠
parts.push(`<rect x="${px(xMin)}" y="${py(yMax)}" width="${px(xMax) - px(xMin)}" height="${py(0) - py(yMax)}" fill="none" stroke="#55606d" stroke-width="1"/>`);
parts.push('</svg>');

fs.writeFileSync(out, `${parts.join('\n')}\n`);
console.log(`wrote ${out}`);

// ページの「数値の例」の表に使う値(M = 1)。
const examples = [
	['1 mm', 1e-3], ['1 m', 1], ['1 km', 1e3], ['6371 km', 6.371e6], ['384400 km', 3.844e8],
	['1 au', 1.495978707e11], ['1 ly', 9.4607304725808e15], ['1e21 m', 1e21], ['4.4e26 m', 4.4e26], ['2^95 m', 2 ** 95],
];
for (const [label, d] of examples) {
	const F = mapLog2(Math.log2(d));
	const tangential = F / d;
	const radial = 1 / (Math.LN2 * (1 + d));
	console.log(`${label.padEnd(12)} d=${d.toExponential(4)}  F=${F.toFixed(4)}  F/d=${tangential.toExponential(3)}  F'=${radial.toExponential(3)}  (F/d)/F'=${(tangential / radial).toFixed(2)}`);
}
