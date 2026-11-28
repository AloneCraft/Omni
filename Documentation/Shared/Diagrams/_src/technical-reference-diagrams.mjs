// 技術仕様(Level 5)の図をまとめて作る。
//   node Documentation/Shared/Diagrams/_src/technical-reference-diagrams.mjs
// 作る図: logical-near-and-camera-near.svg、coordinate-spaces.svg、camera-move-transform.svg、
//         fixed-point-layout.svg、long-triangle.svg、depth-pipeline.svg、lighting-evaluation-space.svg
// 言葉を入れず、記号・数値・コードの識別子だけで描く(日本語と英語のページで同じ図を使うため)。
// 数値は Omni の実装と同じ式(RadialWarp.hlsl の写像、NearClipMath.cs の安全側の Near)を倍精度で計算する。
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const outDir = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');

const C = { ink: '#10151b', muted: '#55606d', line: '#d5dbe3', faint: '#eef1f5', blue: '#1b6c99', orange: '#c2410c', green: '#2f7d32', red: '#b91c1c', panel: '#f4f6f9', purple: '#6d28d9' };
const FONT = `font-family="system-ui, 'Segoe UI', sans-serif" font-size="13"`;

// 写像(RadialWarp.hlsl の RadialLog2OnePlusPowerOfTwo と同じ形)。
const mapLog2 = (x) => Math.max(x, 0) + Math.log1p(2 ** -Math.abs(x)) / Math.LN2;
const F = (d, M) => (d <= 0 ? 0 : mapLog2(Math.log2(d) + Math.log2(M)));
const Finv = (f, M) => Math.expm1(f * Math.LN2) / M;
const mapPoint = (p, M) => { const d = Math.hypot(...p); if (d === 0) return p.map(() => 0); const s = F(d, M) / d; return p.map((v) => v * s); };

const f = (v, n = 1) => Number(v).toFixed(n);
function svg(W, H, body) {
	return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ${W} ${H}" width="${W}" height="${H}" ${FONT}>\n<rect width="${W}" height="${H}" fill="#ffffff"/>\n<defs>\n` +
		Object.entries(C).map(([k, v]) => `<marker id="a-${k}" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse"><path d="M0,0 L10,5 L0,10 z" fill="${v}"/></marker>`).join('\n') +
		`\n</defs>\n${body.join('\n')}\n</svg>\n`;
}
const line = (x1, y1, x2, y2, color = C.ink, w = 1.5, extra = '') => `<line x1="${f(x1)}" y1="${f(y1)}" x2="${f(x2)}" y2="${f(y2)}" stroke="${color}" stroke-width="${w}" ${extra}/>`;
const arrow = (x1, y1, x2, y2, color = C.ink, w = 1.5, extra = '') => line(x1, y1, x2, y2, color, w, `marker-end="url(#a-${Object.keys(C).find((k) => C[k] === color) ?? 'ink'})" ${extra}`);
const text = (x, y, s, color = C.ink, extra = '') => `<text x="${f(x)}" y="${f(y)}" fill="${color}" ${extra}>${s}</text>`;
const poly = (pts, color, w = 2, extra = '') => `<polyline points="${pts.map(([x, y]) => `${f(x)},${f(y)}`).join(' ')}" fill="none" stroke="${color}" stroke-width="${w}" ${extra}/>`;
const circle = (x, y, r, color, extra = '') => `<circle cx="${f(x)}" cy="${f(y)}" r="${r}" fill="${color}" ${extra}/>`;
const box = (x, y, w, h, fill = C.panel, stroke = C.line, extra = '') => `<rect x="${f(x)}" y="${f(y)}" width="${f(w)}" height="${f(h)}" rx="6" fill="${fill}" stroke="${stroke}" stroke-width="1.2" ${extra}/>`;
const sup = (s) => `<tspan baseline-shift="super" font-size="9">${s}</tspan>`;
const write = (name, content) => { fs.writeFileSync(path.join(outDir, name), content); console.log('wrote', name); };

// ───────────────────────────── 1. 論理 Near と Camera の Near
// 視錐台の上半分(画面の中央 θ = 0 から、画面の隅 θ = θc まで)を、目から横に見た図。
{
	const W = 880, H = 430;
	const nc = 0.3, N = 0.3, M = nc / N, fov = 60, aspect = 16 / 9;
	const tv = Math.tan((fov * Math.PI) / 360), th = tv * aspect;
	const cosMin = 1 / Math.sqrt(1 + tv * tv + th * th);
	const thetaC = Math.acos(cosMin);
	const nhw = F(N / cosMin, M) * cosMin * (1 - 1e-6);
	const center = Finv(nhw, M);
	const b = [];
	const sub = (s) => `<tspan baseline-shift="sub" font-size="9">${s}</tspan>`;
	// 2 つの枠: 左 = 論理空間(写像前)、右 = 描画空間(写像後)。目は枠の左下。
	const panels = [{ x0: 20 }, { x0: 450 }];
	const pw = 410, ph = 380, top = 30;
	const scale = 780;
	panels.forEach((p, i) => {
		b.push(box(p.x0, top, pw, ph, '#fbfcfd', C.line));
		b.push(`<clipPath id="clip${i}"><rect x="${p.x0}" y="${top}" width="${pw}" height="${ph}" rx="6"/></clipPath>`);
	});
	const eye = (p) => [p.x0 + 40, top + ph - 40];
	const toPx = (p, z, y) => [eye(p)[0] + z * scale, eye(p)[1] - y * scale];
	const reach = 0.62;
	for (const [i, p] of panels.entries()) {
		const [ex, ey] = eye(p);
		const g = [];
		g.push(line(ex, ey, ...toPx(p, reach * Math.cos(thetaC), reach * Math.sin(thetaC)), C.muted, 1.2, 'stroke-dasharray="5 4"'));
		g.push(line(ex, ey, ...toPx(p, reach, 0), C.muted, 1.2, 'stroke-dasharray="5 4"'));
		b.push(`<g clip-path="url(#clip${i})">${g.join('')}</g>`);
		b.push(circle(ex, ey, 5, C.red));
		// 角の印
		b.push(`<path d="M ${f(ex + 46)} ${f(ey)} A 46 46 0 0 0 ${f(ex + 46 * Math.cos(thetaC))} ${f(ey - 46 * Math.sin(thetaC))}" fill="none" stroke="${C.muted}" stroke-width="1"/>`);
		b.push(text(ex + 52, ey - 18, `θ${sub('c')}`, C.muted, 'font-style="italic"'));
		b.push(text(ex + 150, ey - 8, `θ = 0`, C.muted, 'text-anchor="end" font-size="12"'));
	}
	// 左: 論理 Near の平面(z = N)と、ハードウェアの Near が実際に切る位置(画面の向き θ ごと)
	{
		const p = panels[0];
		const yMax = N * Math.tan(thetaC);
		b.push(line(...toPx(p, N, yMax), ...toPx(p, N, 0), C.blue, 2.5));
		const pts = [];
		for (let i = 0; i <= 80; i++) {
			const t = (i / 80) * thetaC;
			const z = Math.cos(t) * Finv(nhw / Math.cos(t), M);
			pts.push(toPx(p, z, z * Math.tan(t)));
		}
		b.push(poly(pts, C.orange, 2.5));
		b.push(text(...toPx(p, N + 0.008, yMax * 0.5), `N = ${N}`, C.blue, 'font-size="14"'));
		const [cx, cy] = toPx(p, center, 0);
		b.push(circle(cx, cy, 4, C.orange));
		b.push(text(cx - 8, cy - 26, `F${sup('−1')}(n${sub('hw')})`, C.orange, 'text-anchor="end"'));
		b.push(text(cx - 8, cy - 10, `= ${center.toFixed(4)}`, C.orange, 'text-anchor="end"'));
		b.push(circle(...toPx(p, N, yMax), 4, C.ink));
		b.push(text(p.x0 + 12, top + 22, `d [m]`, C.ink, 'font-size="14"'));
		b.push(text(p.x0 + pw - 12, top + 22, `M = n${sub('c')} / N = ${M}`, C.ink, 'text-anchor="end"'));
	}
	// 右: ハードウェアの Near の平面(z = n_hw)と、論理 Near の平面を写像した曲線
	{
		const p = panels[1];
		const pts = [];
		for (let i = 0; i <= 80; i++) {
			const t = (i / 80) * thetaC;
			const r = F(N / Math.cos(t), M);
			pts.push(toPx(p, r * Math.cos(t), r * Math.sin(t)));
		}
		b.push(poly(pts, C.blue, 2.5));
		const yMax = nhw * Math.tan(thetaC);
		b.push(line(...toPx(p, nhw, yMax), ...toPx(p, nhw, 0), C.orange, 2.5));
		b.push(text(...toPx(p, nhw - 0.008, yMax * 0.45), `n${sub('hw')} = ${nhw.toFixed(4)}`, C.orange, 'text-anchor="end"'));
		b.push(circle(...toPx(p, F(N, M), 0), 4, C.blue));
		b.push(text(...toPx(p, F(N, M) + 0.01, 0.03), `F(N) = ${F(N, M).toFixed(4)}`, C.blue));
		const corner = F(N / cosMin, M);
		b.push(circle(...toPx(p, corner * cosMin, corner * Math.sin(thetaC)), 4, C.ink));
		b.push(text(...toPx(p, corner * cosMin - 0.012, corner * Math.sin(thetaC) - 0.012), `F(N / cos θ${sub('c')}) cos θ${sub('c')}`, C.ink, 'text-anchor="end"'));
		b.push(text(p.x0 + 12, top + 22, `F`, C.ink, 'font-style="italic" font-size="15"'));
		b.push(text(p.x0 + pw - 12, top + 22, `n${sub('c')} = ${nc}`, C.ink, 'text-anchor="end"'));
		b.push(text(p.x0 + pw - 12, top + 42, `60° · 16 : 9`, C.muted, 'text-anchor="end"'));
	}
	b.push(arrow(panels[0].x0 + pw + 2, top + 60, panels[1].x0 - 2, top + 60, C.muted, 1.5));
	b.push(text((panels[0].x0 + pw + panels[1].x0) / 2, top + 52, 'F', C.muted, 'text-anchor="middle" font-style="italic"'));
	write('logical-near-and-camera-near.svg', svg(W, H, b));
}

// ───────────────────────────── 2. 座標空間
// 上: 左 = 論理空間(写像前。目 E から物体 P への相対位置 p を Q95.96 で持つ)、右 = 描画空間(写像後。同じ向きで距離だけ F(d) にした p′ を float で持つ)。
// 下: CPU で差を取り、仮数と指数に分けて GPU へ渡し、GPU で写像して投影する流れ。照明へは写像前の差を渡す。
{
	const W = 960, H = 600;
	const b = [];
	const M = 1;
	// 上の 2 つの枠
	b.push(box(20, 20, 450, 250, '#fbfcfd', C.ink));
	b.push(box(490, 20, 450, 250, '#fbfcfd', C.blue));
	const E1 = [70, 220], E2 = [540, 220];
	const P = [30, 12]; // 論理空間の相対位置(m)。描画は縮めて見せる
	const sc1 = 11.5, sc2 = 34;
	const Pm = mapPoint(P, M);
	const P1 = [E1[0] + P[0] * sc1, E1[1] - P[1] * sc1], P2 = [E2[0] + Pm[0] * sc2, E2[1] - Pm[1] * sc2];
	b.push(line(E2[0], E2[1], E2[0] + (P[0] / Math.hypot(...P)) * 380, E2[1] - (P[1] / Math.hypot(...P)) * 380, C.line, 1.2, 'stroke-dasharray="4 4"'));
	b.push(arrow(...E1, P1[0] - 6, P1[1] + 3, C.ink, 2));
	b.push(arrow(...E2, P2[0] - 6, P2[1] + 3, C.blue, 2));
	b.push(circle(...P1, 7, C.ink)); b.push(circle(...P2, 7, C.blue));
	b.push(circle(...E1, 6, C.red)); b.push(circle(...E2, 6, C.red));
	b.push(text(E1[0] - 24, E1[1] - 4, 'E', C.red, 'font-style="italic" font-size="16"'));
	b.push(text(E2[0] - 24, E2[1] - 4, 'E', C.red, 'font-style="italic" font-size="16"'));
	b.push(text(P1[0] + 10, P1[1] - 8, 'P', C.ink, 'font-style="italic" font-size="16"'));
	b.push(text((E1[0] + P1[0]) / 2 - 6, (E1[1] + P1[1]) / 2 - 26, 'p = P − E', C.ink));
	b.push(text(P2[0] + 10, P2[1] - 8, 'p′ = û F(d)', C.blue, 'font-size="14"'));
	b.push(text(40, 48, 'd = ‖p‖ [m]', C.ink, 'font-size="13"'));
	b.push(text(40, 254, 'Q95.96 × 3', C.muted));
	b.push(text(510, 48, `F(d) = log₂(1 + d M)`, C.blue, 'font-size="13"'));
	b.push(text(510, 254, 'float × 3', C.muted));
	b.push(text(920, 254, `û = p / d`, C.muted, 'text-anchor="end"'));
	b.push(arrow(472, 140, 488, 140, C.muted, 1.5));
	// 下: 流れ
	const row = 360, bh = 64;
	const items = [
		{ x: 20, w: 112, t: ['P', 'Q95.96 × 3'], c: C.ink },
		{ x: 152, w: 112, t: ['E', 'Q95.96 × 3'], c: C.ink },
		{ x: 300, w: 128, t: ['p = P − E', 'Q95.96 × 3'], c: C.ink },
		{ x: 464, w: 128, t: [`m · 2${sup('e')}`, 'float × 3, e'], c: C.blue },
		{ x: 628, w: 128, t: [`p′ = û F(d)`, `d = ‖m‖ 2${sup('e')}`], c: C.blue },
		{ x: 792, w: 148, t: [`R p′ → P${'<tspan baseline-shift="sub" font-size="9">proj</tspan>'}`, 'SV_Position'], c: C.blue },
	];
	for (const it of items) {
		b.push(box(it.x, row, it.w, bh, '#ffffff', it.c === C.blue ? C.blue : C.muted));
		b.push(text(it.x + it.w / 2, row + 27, it.t[0], it.c, 'text-anchor="middle" font-size="15"'));
		b.push(text(it.x + it.w / 2, row + 48, it.t[1], C.muted, 'text-anchor="middle" font-size="12"'));
	}
	b.push(text(142, row + 38, '−', C.ink, 'text-anchor="middle" font-size="20"'));
	b.push(arrow(266, row + bh / 2, 298, row + bh / 2));
	b.push(arrow(430, row + bh / 2, 462, row + bh / 2, C.blue));
	b.push(arrow(594, row + bh / 2, 626, row + bh / 2, C.blue));
	b.push(arrow(758, row + bh / 2, 790, row + bh / 2, C.blue));
	b.push(line(446, 290, 446, 590, C.muted, 1.2, 'stroke-dasharray="6 5"'));
	b.push(text(230, 316, 'CPU · 192 bit', C.muted, 'text-anchor="middle" font-size="14" font-weight="600"'));
	b.push(text(700, 316, 'GPU · 32 bit', C.muted, 'text-anchor="middle" font-size="14" font-weight="600"'));
	b.push(arrow(528, row + bh + 2, 528, 500, C.orange));
	b.push(box(380, 502, 340, 64, '#ffffff', C.orange));
	b.push(text(550, 528, `p${'<tspan baseline-shift="sub" font-size="9">phys</tspan>'} = (P − E) + _WorldSpaceCameraPos`, C.orange, 'text-anchor="middle" font-size="14"'));
	b.push(text(550, 550, 'PBR · SH · Probe · Shadow', C.muted, 'text-anchor="middle" font-size="12"'));
	write('coordinate-spaces.svg', svg(W, H, b));
}

// ───────────────────────────── 3. カメラが動いたときに変わる値
{
	const W = 880, H = 380;
	const b = [];
	// 左: 論理空間の上から見た図。物体 P は動かず、カメラが C から C′ へ動く。
	b.push(box(20, 20, 430, 340, '#fbfcfd', C.line));
	const P = [330, 120], C0 = [110, 280], C1 = [210, 250];
	b.push(circle(...P, 7, C.ink));
	b.push(text(P[0] + 12, P[1] - 8, 'P', C.ink, 'font-size="16" font-style="italic"'));
	b.push(circle(...C0, 6, C.red)); b.push(text(C0[0] - 26, C0[1] + 22, 'C', C.red, 'font-size="16" font-style="italic"'));
	b.push(circle(...C1, 6, C.red, 'opacity="0.55"')); b.push(text(C1[0] + 10, C1[1] + 22, 'C′', C.red, 'font-size="16" font-style="italic"'));
	b.push(arrow(C0[0] + 6, C0[1] - 3, C1[0] - 8, C1[1] + 2, C.red, 2));
	b.push(arrow(C0[0], C0[1], P[0] - 7, P[1] + 5, C.blue, 2));
	b.push(arrow(C1[0], C1[1], P[0] - 6, P[1] + 7, C.orange, 2));
	b.push(text(180, 180, 'Δ = P − C', C.blue));
	b.push(text(282, 214, 'Δ′ = P − C′', C.orange));
	// 右: 写像後の、目を中心にした図。同じ物体の写像後の位置が、動いた後で変わる。
	b.push(box(470, 20, 390, 200, '#fbfcfd', C.line));
	const eye = [520, 170], M = 1;
	const sc = 26;
	const d0 = [P[0] - C0[0], -(P[1] - C0[1])].map((v) => v / 4), d1 = [P[0] - C1[0], -(P[1] - C1[1])].map((v) => v / 4);
	const m0 = mapPoint(d0, M), m1 = mapPoint(d1, M);
	b.push(circle(...eye, 6, C.red));
	b.push(arrow(...eye, eye[0] + m0[0] * sc, eye[1] - m0[1] * sc, C.blue, 2));
	b.push(arrow(...eye, eye[0] + m1[0] * sc, eye[1] - m1[1] * sc, C.orange, 2));
	b.push(text(eye[0] + m0[0] * sc + 8, eye[1] - m0[1] * sc - 4, 'F(Δ)', C.blue));
	b.push(text(eye[0] + m1[0] * sc - 8, eye[1] - m1[1] * sc - 4, 'F(Δ′)', C.orange, 'text-anchor="end"'));
	b.push(text(eye[0] - 14, eye[1] + 26, 'C, C′', C.red, 'font-size="12"'));
	// 下: どの値が変わるか(= は変わらない、≠ は変わる)
	const cols = ['P', 'C', 'P − C', `m, e`, 'M', 'F', 'R'];
	const marks = ['=', '≠', '≠', '≠', '=', '=', '='];
	const x0 = 480, y0 = 262, cw = 54;
	b.push(box(470, 236, 390, 124, '#ffffff', C.line));
	cols.forEach((c, i) => {
		b.push(text(x0 + 24 + i * cw, y0 + 12, c, C.ink, 'text-anchor="middle" font-style="italic" font-size="14"'));
		const changed = marks[i] === '≠';
		b.push(circle(x0 + 24 + i * cw, y0 + 54, 18, changed ? '#fde7dc' : '#e3f1e4'));
		b.push(text(x0 + 24 + i * cw, y0 + 61, marks[i], changed ? C.orange : C.green, 'text-anchor="middle" font-size="20" font-weight="700"'));
	});
	b.push(line(x0, y0 + 24, x0 + cw * cols.length - 6, y0 + 24, C.line, 1));
	write('camera-move-transform.svg', svg(W, H, b));
}

// ───────────────────────────── 4. 固定小数点の並び
// 帯の幅は bit 数に比べた模式(符号の 1 bit は読めるように広げる)。赤い破線は 64 bit ごとの区切り(limb)。
{
	const W = 900, H = 330;
	const b = [];
	const x0 = 40, x1 = 860;
	const drawBar = (y, segs, total, limbs) => {
		const signW = 34;
		const unit = (x1 - x0 - signW) / (total - 1);
		// bit 番号 k(右端が 0)の右の縁の位置
		const edge = (k) => x1 - k * unit;
		let x = x0;
		for (const s of segs) {
			const w = s.sign ? signW : s.n * unit;
			b.push(`<rect x="${f(x)}" y="${y}" width="${f(w)}" height="42" fill="${s.fill}" stroke="${C.ink}" stroke-width="1"/>`);
			b.push(text(x + w * (s.textAt ?? 0.5), y + 27, s.t, C.ink, `text-anchor="middle" font-size="${s.sign ? 13 : 15}"`));
			b.push(text(x + w / 2, y - 10, s.range, C.muted, 'text-anchor="middle" font-size="11"'));
			x += w;
		}
		for (const k of limbs) {
			b.push(line(edge(k), y - 4, edge(k), y + 52, C.red, 2, 'stroke-dasharray="4 3"'));
			b.push(text(edge(k), y + 66, `${k}`, C.red, 'text-anchor="middle" font-size="11"'));
		}
	};
	b.push(text(x0, 28, 'Scalar · Q95.96 · 192 bit = 3 × 64', C.ink, 'font-size="15" font-weight="600"'));
	drawBar(58, [
		{ sign: true, t: 's', fill: '#fde7dc', range: '191' },
		{ n: 95, t: '95', fill: '#e3eef6', range: '190 … 96' },
		{ n: 96, t: '96', fill: '#e3f1e4', range: '95 … 0' },
	], 192, [64, 128]);
	b.push(text(x0, 150, `−2${sup('95')} ≤ x ≤ 2${sup('95')} − 2${sup('−96')}`, C.muted));
	b.push(text(x0 + 280, 150, `2${sup('95')} ≈ 3.96 × 10${sup('28')} m`, C.muted));
	b.push(text(x0 + 520, 150, `2${sup('−96')} ≈ 1.26 × 10${sup('−29')} m`, C.muted));
	b.push(text(x0, 196, 'RotationScalar · Q1.126 · 128 bit = 2 × 64', C.ink, 'font-size="15" font-weight="600"'));
	drawBar(226, [
		{ sign: true, t: 's', fill: '#fde7dc', range: '127' },
		{ n: 1, t: '', fill: '#e3eef6', range: '' },
		{ n: 126, t: '126', fill: '#e3f1e4', range: '125 … 0', textAt: 0.25 },
	], 128, [64]);
	b.push(text(x0 + 40, 220, '126', C.muted, 'font-size="11"'));
	b.push(text(x0, 318, `−2 ≤ q ≤ 2 − 2${sup('−126')}`, C.muted));
	b.push(text(x0 + 280, 318, `2${sup('−126')} ≈ 1.18 × 10${sup('−38')}`, C.muted));
	write('fixed-point-layout.svg', svg(W, H, b));
}

// ───────────────────────────── 5. 大きな三角形(頂点だけを写すと面の途中がずれる)
// 写像後の空間を横から見た図。論理空間では直線 y = −h の面(三角形の断面)が、写像後は曲線になる。
{
	const W = 880, H = 330;
	const b = [];
	const M = 1, h = 1;
	const A = [0.6, -h], B = [300, -h];
	const sc = 92, eye = [50, 70];
	const toPx = ([x, y]) => [eye[0] + x * sc, eye[1] - y * sc];
	b.push(box(20, 20, 840, 290, '#fbfcfd', C.line));
	const along = (t) => [A[0] * (B[0] / A[0]) ** t, -h];
	const curve = [];
	for (let i = 0; i <= 400; i++) curve.push(toPx(mapPoint(along(i / 400), M)));
	const Ap = mapPoint(A, M), Bp = mapPoint(B, M);
	const sub = [];
	for (let i = 0; i <= 4; i++) sub.push(toPx(mapPoint(along(i / 4), M)));
	// 1 本の画素の視線と、曲線(本当の面)・直線(頂点だけを写した面)との交点
	const u0 = [1, -0.27]; const n = Math.hypot(...u0); const u = [u0[0] / n, u0[1] / n];
	b.push(line(...eye, ...toPx([u[0] * 8.6, u[1] * 8.6]), C.muted, 1.2, 'stroke-dasharray="4 4"'));
	b.push(poly(curve, C.blue, 3));
	b.push(line(...toPx(Ap), ...toPx(Bp), C.orange, 2.5));
	b.push(poly(sub, C.green, 2, 'stroke-dasharray="7 5"'));
	for (const q of sub.slice(1, -1)) b.push(circle(...q, 3.5, C.green));
	const trueP = mapPoint([h / -u[1] * u[0], -h], M);
	const ex = Bp[0] - Ap[0], ey = Bp[1] - Ap[1];
	const det = u[0] * -ey - u[1] * -ex; const t = (Ap[0] * -ey - Ap[1] * -ex) / det; const chordP = [u[0] * t, u[1] * t];
	b.push(circle(...toPx(trueP), 5.5, C.blue)); b.push(circle(...toPx(chordP), 5.5, C.orange));
	b.push(text(toPx(trueP)[0] - 4, toPx(trueP)[1] - 14, `F(d)`, C.blue, 'text-anchor="end" font-style="italic"'));
	b.push(text(toPx(chordP)[0] + 10, toPx(chordP)[1] + 22, `z${'<tspan baseline-shift="sub" font-size="9">lin</tspan>'}`, C.orange, 'font-style="italic"'));
	b.push(circle(...toPx(Ap), 6, C.orange)); b.push(text(toPx(Ap)[0] - 6, toPx(Ap)[1] + 26, 'A′', C.orange, 'font-size="16" font-style="italic"'));
	b.push(circle(...toPx(Bp), 6, C.orange)); b.push(text(toPx(Bp)[0] - 4, toPx(Bp)[1] + 26, 'B′', C.orange, 'font-size="16" font-style="italic"'));
	b.push(circle(...eye, 6, C.red)); b.push(text(eye[0] - 4, eye[1] - 12, 'E', C.red, 'font-style="italic" font-size="15"'));
	b.push(text(40, 296, `M = ${M}    h = ${h}    A = (${A[0]}, −${h})    B = (${B[0]}, −${h})`, C.muted, 'font-size="12"'));
	b.push(text(840, 296, `p′ = û F(d)`, C.blue, 'font-size="13" text-anchor="end"'));
	write('long-triangle.svg', svg(W, H, b));
}

// ───────────────────────────── 6. 深度を書く Pass と読む Pass
{
	const W = 940, H = 350;
	const b = [];
	const writers = ['DepthOnly', 'DepthNormals', 'ForwardLit'];
	writers.forEach((name, i) => {
		const y = 40 + i * 100;
		b.push(box(20, y, 190, 70, '#ffffff', C.blue));
		b.push(text(115, y + 28, name, C.ink, 'text-anchor="middle" font-size="14" font-weight="600"'));
		b.push(text(115, y + 52, `SV_Depth = D(p)`, C.blue, 'text-anchor="middle" font-size="13"'));
		b.push(arrow(212, y + 35, 368, 190, C.blue, 1.8));
	});
	b.push(text(270, 290, 'ZTest Equal', C.orange, 'font-size="13" transform="rotate(-24 270 290)"'));
	// 深度バッファ
	b.push(box(370, 140, 170, 100, C.panel, C.ink));
	b.push(text(455, 178, 'Z', C.ink, 'text-anchor="middle" font-size="18" font-style="italic"'));
	b.push(text(455, 204, `P${'<tspan baseline-shift="sub" font-size="9">hw</tspan>'}(F(d) û)`, C.ink, 'text-anchor="middle" font-size="13"'));
	b.push(text(455, 224, `n${'<tspan baseline-shift="sub" font-size="9">hw</tspan>'}, f${'<tspan baseline-shift="sub" font-size="9">hw</tspan>'}`, C.muted, 'text-anchor="middle" font-size="12"'));
	// 読む側
	const readers = [
		['DecalProjector', `F${sup('−1')} → p`],
		['ScreenSpaceShadows', `F${sup('−1')} → p`],
		['Fullscreen Graph', `_ZBufferParams(N, L)`],
	];
	readers.forEach(([name, eq], i) => {
		const y = 40 + i * 100;
		b.push(arrow(542, 190, 708, y + 35, C.green, 1.8));
		b.push(box(710, y, 210, 70, '#ffffff', C.green));
		b.push(text(815, y + 28, name, C.ink, 'text-anchor="middle" font-size="14" font-weight="600"'));
		b.push(text(815, y + 52, eq, C.green, 'text-anchor="middle" font-size="13"'));
	});
	b.push(text(455, 300, `D(p) = P${'<tspan baseline-shift="sub" font-size="9">hw</tspan>'}(F(‖p − E‖) û)`, C.blue, 'text-anchor="middle" font-size="14"'));
	b.push(text(455, 330, `p = (P − E)  ·  û = (P − E) / ‖P − E‖`, C.muted, 'text-anchor="middle" font-size="12"'));
	write('depth-pipeline.svg', svg(W, H, b));
}

// ───────────────────────────── 7. 照明を評価する空間
// 左 = 描画空間(写像後。ラスタの位置)、右 = 論理空間(写像前。照明の位置)。同じ画素の視線は両方で同じ向き。
{
	const W = 880, H = 375;
	const b = [];
	const M = 1, h = 1.6;
	b.push(box(20, 20, 410, 320, '#fbfcfd', C.blue));
	b.push(box(450, 20, 410, 320, '#fbfcfd', C.orange));
	const eyeL = [60, 110], eyeR = [490, 110];
	const scL = 58, scR = 9.5;
	const xs = []; for (let i = 0; i <= 200; i++) xs.push(0.4 * (37 / 0.4) ** (i / 200));
	b.push(poly(xs.map((x) => { const q = mapPoint([x, -h], M); return [eyeL[0] + q[0] * scL, eyeL[1] - q[1] * scL]; }), C.blue, 3));
	b.push(poly(xs.map((x) => [eyeR[0] + x * scR, eyeR[1] + h * scR]), C.orange, 3));
	const xp = 18; const pPhys = [xp, -h]; const pMap = mapPoint(pPhys, M);
	const u = [xp / Math.hypot(xp, h), -h / Math.hypot(xp, h)];
	b.push(line(...eyeL, eyeL[0] + u[0] * 360, eyeL[1] - u[1] * 360, C.muted, 1.2, 'stroke-dasharray="4 4"'));
	b.push(line(...eyeR, eyeR[0] + u[0] * 360, eyeR[1] - u[1] * 360, C.muted, 1.2, 'stroke-dasharray="4 4"'));
	b.push(circle(...eyeL, 6, C.red)); b.push(circle(...eyeR, 6, C.red));
	b.push(text(eyeL[0] - 6, eyeL[1] - 12, 'E', C.red, 'font-style="italic" font-size="15"'));
	b.push(text(eyeR[0] - 6, eyeR[1] - 12, 'E', C.red, 'font-style="italic" font-size="15"'));
	const PL = [eyeL[0] + pMap[0] * scL, eyeL[1] - pMap[1] * scL];
	const PR = [eyeR[0] + pPhys[0] * scR, eyeR[1] - pPhys[1] * scR];
	b.push(circle(...PL, 6, C.blue)); b.push(text(PL[0] - 6, PL[1] + 26, 'p′', C.blue, 'font-style="italic" font-size="16"'));
	b.push(text(PL[0] - 60, PL[1] + 50, 'SV_Position · SV_Depth', C.blue, 'font-size="12"'));
	b.push(circle(...PR, 6, C.orange)); b.push(text(PR[0] - 4, PR[1] + 28, 'p', C.orange, 'font-style="italic" font-size="16"'));
	// 右: 光源、法線、光の向き、視線
	const Lpos = [eyeR[0] + 27 * scR, eyeR[1] - 4.2 * scR];
	b.push(arrow(PR[0], PR[1], PR[0], PR[1] - 60, C.ink, 2)); b.push(text(PR[0] - 16, PR[1] - 56, 'n', C.ink, 'font-style="italic" font-size="15"'));
	b.push(arrow(PR[0], PR[1], PR[0] + (Lpos[0] - PR[0]) * 0.82, PR[1] + (Lpos[1] - PR[1]) * 0.82, C.green, 2));
	b.push(circle(...Lpos, 9, '#f6c343', `stroke="#a16207" stroke-width="2"`));
	b.push(text(Lpos[0] + 14, Lpos[1] + 4, 'L', '#a16207', 'font-style="italic" font-size="16"'));
	b.push(text(PR[0] + 52, PR[1] - 14, 'l = L − p', C.green));
	b.push(arrow(PR[0], PR[1], PR[0] - u[0] * 80, PR[1] + u[1] * 80, C.purple, 2));
	b.push(text(PR[0] - 150, PR[1] + 30, 'v = −(p − E)', C.purple));
	b.push(text(40, 48, 'F', C.blue, 'font-size="15" font-style="italic"'));
	b.push(text(470, 48, 'P − E', C.orange, 'font-size="15" font-style="italic"'));
	b.push(text(440, 362, `p′ = û F(‖p‖)    û = p / ‖p‖`, C.muted, 'text-anchor="middle" font-size="13"'));
	
	write('lighting-evaluation-space.svg', svg(W, H, b));
}

