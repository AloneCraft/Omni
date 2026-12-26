// 動く図(Shared/Interactive)の見た目と部品を 1 つにそろえる共通の部品。
// 使い方: 図の <head> で最初に <script src="../figure-kit.js"></script> を読み、OmniFigure の関数を使う。
// 決まり(Documentation/README.md の「操作できる図」):
//   - 青 = Omni、橙 = 標準・従来の比較相手。ほかの意味に使わない。
//   - 深度の形式は、どの図でも D16 = 緑・短い点線、D24 = 紫・実線、D32 = 濃いピンク・長い点線。
//   - 備考は info() のツールチップへ入れる。図の中の文は、読み取りに要る物だけにする。
//   - 明暗は、埋め込み先のページ(html の data-theme)に合わせる。単独で開いたときは端末の設定に合わせる。
// 色と大きさの元は PageDesign の tokens/tokens.json。深度の形式の 3 色は、明暗それぞれで色覚の見分けやすさを計算して選んだ。
(() => {
	'use strict';
	const query = new URLSearchParams(location.search), root = document.documentElement;
	let outer = null;
	try { if (window.parent !== window) outer = window.parent.document.documentElement; } catch { /* 別の出どころのページへ埋め込まれた場合。 */ }
	const alone = window.parent === window;

	// 言語: 引数、埋め込み先のページ、開いた元の URL、端末の順に見る。
	const language = query.get('lang') || outer?.lang || document.referrer.match(/\/(ja|en)\//)?.[1] || navigator.language || 'en';
	const ja = language.toLowerCase().startsWith('ja');
	root.lang = ja ? 'ja' : 'en';
	const t = (text) => (Array.isArray(text) ? text[ja ? 0 : 1] : text);

	const device = matchMedia('(prefers-color-scheme: dark)');
	const theme = () => {
		const name = query.get('theme') || (outer ? outer.dataset.theme || 'light' : alone && device.matches ? 'dark' : 'light');
		root.dataset.theme = name === 'dark' ? 'dark' : 'light';
	};
	theme();
	device.addEventListener('change', theme);
	if (outer) new MutationObserver(theme).observe(outer, { attributeFilter: ['data-theme'] });

	const style = document.createElement('style');
	style.textContent = `
	:root { color-scheme: light; }
	:root[data-theme=dark] { color-scheme: dark; }
	:root {
		--k-bg: light-dark(#fff, #0f151c); --k-panel: light-dark(#f4f6f9, #18212b); --k-soft: light-dark(#e9eef4, #2c3a49);
		--k-ink: light-dark(#10151b, #eaf0f6); --k-muted: light-dark(#55606d, #b4c2d0); --k-line: light-dark(#d5dbe3, #455666); --k-grid: light-dark(#eef1f5, #212c37);
		--k-omni: light-dark(#1b6c99, #3aa3d6); --k-standard: light-dark(#c2410c, #f0c27a); --k-good: light-dark(#15803d, #4ade80); --k-bad: light-dark(#b42318, #ff9a8f);
		--k-d16: light-dark(#1c9c5c, #20b652); --k-d24: light-dark(#9255e7, #8f70eb); --k-d32: light-dark(#8b2371, #cc338c);
	}
	*, ::before, ::after { box-sizing: border-box; }
	body { margin: 0; padding: 14px; background: var(--k-bg); color: var(--k-ink); font: 14px/1.6 system-ui, -apple-system, 'Segoe UI', 'Hiragino Sans', 'Noto Sans JP', 'Yu Gothic UI', sans-serif; }
	main { display: grid; grid-template-columns: minmax(0, 1fr); gap: 14px; max-width: 880px; margin: auto; }
	h1, h2, h3, p { margin: 0; }
	h1 { font-size: 16px; line-height: 1.4; } h2, h3 { font-size: 14px; }
	button, select, input { font: inherit; color: inherit; }
	button { cursor: pointer; }
	:focus-visible { outline: 2px solid var(--k-omni); outline-offset: 2px; }
	[hidden] { display: none !important; }
	.k-row { display: flex; flex-wrap: wrap; align-items: center; gap: 6px 14px; }
	.k-head { display: flex; align-items: center; gap: 6px; }
	.k-head h1 { flex: 1; min-width: 0; }
	[data-k-no]::before { content: attr(data-k-no); display: inline-block; margin-right: 8px; padding: 0 8px; border-radius: 4px; background: var(--k-soft); font-size: 13px; font-weight: 700; line-height: 1.6; vertical-align: .1em; }
	.k-muted { color: var(--k-muted); font-size: 13px; }
	.k-num { text-align: right; font-variant-numeric: tabular-nums; white-space: nowrap; }
	.k-icon { flex: none; width: 18px; height: 18px; fill: none; stroke: currentColor; stroke-width: 1.8; stroke-linecap: round; stroke-linejoin: round; vertical-align: -4px; }
	.k-key { flex: none; width: 28px; height: 10px; overflow: visible; }
	.k-info { display: inline-grid; place-items: center; width: 24px; height: 24px; padding: 0; border: 0; border-radius: 50%; background: none; color: var(--k-muted); vertical-align: middle; }
	.k-info:hover, .k-info[aria-expanded=true] { color: var(--k-omni); background: var(--k-soft); }
	.k-tip { position: absolute; z-index: 60; width: max-content; max-width: min(340px, calc(100% - 16px)); padding: 8px 10px; border: 1px solid var(--k-line); border-radius: 6px; background: var(--k-bg); box-shadow: 0 6px 20px rgb(0 0 0 / .2); font-size: 13px; line-height: 1.55; white-space: pre-line; pointer-events: none; font-variant-numeric: tabular-nums; }
	.k-seg { display: inline-flex; flex-wrap: wrap; border: 1px solid var(--k-line); border-radius: 8px; padding: 2px; gap: 2px; background: var(--k-panel); }
	.k-seg button { display: inline-flex; align-items: center; gap: 6px; min-height: 30px; padding: 2px 10px; border: 0; border-radius: 6px; background: none; white-space: nowrap; }
	.k-seg button:hover { background: var(--k-soft); }
	.k-seg button[aria-pressed=true] { background: var(--k-bg); box-shadow: 0 0 0 1.5px var(--k-omni); font-weight: 600; }
	.k-action { display: inline-flex; align-items: center; gap: 6px; min-height: 34px; padding: 2px 12px; border: 1px solid var(--k-line); border-radius: 8px; background: var(--k-bg); }
	.k-action:hover { background: var(--k-soft); }
	.k-ruler { min-width: 0; }
	.k-ruler-head { display: flex; align-items: baseline; justify-content: space-between; gap: 8px; }
	.k-ruler output { font-weight: 700; font-variant-numeric: tabular-nums; }
	.k-marks { position: relative; height: 26px; margin: 0 8px; }
	.k-marks button { position: absolute; top: 0; display: grid; place-items: center; width: 28px; height: 26px; margin-left: -14px; padding: 0; border: 0; border-radius: 6px; background: none; color: var(--k-muted); }
	.k-marks button::after { content: ''; position: absolute; bottom: -3px; height: 4px; border-left: 1px solid var(--k-muted); }
	.k-marks button:hover, .k-marks button[aria-pressed=true] { color: var(--k-omni); background: var(--k-soft); }
	.k-ruler input[type=range] { display: block; width: 100%; height: 20px; margin: 0; appearance: none; background: none; cursor: pointer; }
	.k-ruler input::-webkit-slider-runnable-track { height: 4px; border-radius: 2px; background: var(--k-line); }
	.k-ruler input::-moz-range-track { height: 4px; border-radius: 2px; background: var(--k-line); }
	.k-ruler input::-webkit-slider-thumb { appearance: none; width: 16px; height: 16px; margin-top: -6px; border: 2px solid var(--k-bg); border-radius: 50%; background: var(--k-omni); box-shadow: 0 0 0 1px var(--k-omni); }
	.k-ruler input::-moz-range-thumb { width: 12px; height: 12px; border: 2px solid var(--k-bg); border-radius: 50%; background: var(--k-omni); box-shadow: 0 0 0 1px var(--k-omni); }
	.k-pair { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 255px), 1fr)); gap: 14px; }
	.k-panel { min-width: 0; display: grid; grid-template-columns: minmax(0, 1fr); gap: 6px; align-content: start; }
	.k-panel h2 { display: flex; align-items: center; gap: 8px; min-height: 30px; }
	.k-panel h2::before { content: ''; flex: none; width: 10px; height: 10px; border-radius: 50%; background: var(--dot); }
	.k-panel > svg, .k-panel > canvas { display: block; width: 100%; border: 1px solid var(--k-line); border-radius: 8px; background: var(--k-bg); }
	.k-panel > svg.k-chart { border: 0; }
	.k-scene { --k-ink: #eaf0f6; --k-muted: #b4c2d0; --k-line: #455666; --k-bg: #101c28; --k-omni: #3aa3d6; --k-standard: #f0c27a; display: block; width: 100%; border-radius: 8px; background: #101c28; font-size: 13px; color-scheme: dark; }
	.k-scene text { fill: var(--k-ink); }
	.k-read { display: flex; align-items: baseline; justify-content: space-between; gap: 10px; font-size: 13px; }
	.k-read span { color: var(--k-muted); } .k-read output { font-weight: 600; font-size: 14px; font-variant-numeric: tabular-nums; text-align: right; }
	.k-verdict { display: flex; align-items: center; gap: 6px; font-weight: 600; }
	.k-verdict[data-kind=check] { color: var(--k-good); } .k-verdict[data-kind=cross], .k-verdict[data-kind=outside] { color: var(--k-bad); } .k-verdict[data-kind=mixed] { color: light-dark(#8a5a00, #f0c24a); }
	.k-chart { display: block; width: 100%; font-size: 12px; font-variant-numeric: tabular-nums; }
	.k-chart:focus:not(:focus-visible) { outline: none; }
	.k-chart text { fill: var(--k-muted); } .k-chart text.k-strong { fill: var(--k-ink); font-weight: 600; }
	.k-chart .k-grid { stroke: var(--k-grid); } .k-chart .k-axis { stroke: var(--k-line); }
	.k-table { width: 100%; table-layout: fixed; border-collapse: collapse; font-size: 13px; font-variant-numeric: tabular-nums; }
	.k-table th, .k-table td { padding: 6px 8px; border-bottom: 1px solid var(--k-line); text-align: right; font-weight: 400; white-space: nowrap; }
	.k-table thead th { color: var(--k-muted); font-size: 12px; } .k-table th:first-child { width: 31%; text-align: left; white-space: normal; }
	.k-table th:first-child:nth-last-child(2) { width: 62%; }
	.k-table tbody th { font-weight: 600; } .k-table .k-key { margin-right: 8px; }
	.k-more { border: 1px solid var(--k-line); border-radius: 8px; }
	.k-more > summary { display: flex; align-items: center; gap: 8px; padding: 8px 12px; cursor: pointer; font-weight: 600; list-style: none; }
	.k-more > summary::-webkit-details-marker { display: none; }
	.k-more > summary::after { content: ''; width: 7px; height: 7px; margin: 0 4px 0 auto; border: solid var(--k-muted); border-width: 0 2px 2px 0; transform: rotate(45deg); }
	.k-more[open] > summary::after { transform: rotate(-135deg); }
	.k-fold { flex: 1 0 100%; }
	.k-fold > summary { display: flex; align-items: center; gap: 8px; min-height: 30px; padding-right: 8px; color: var(--k-muted); font-size: 13px; cursor: pointer; list-style: none; }
	.k-fold > summary::-webkit-details-marker { display: none; }
	.k-fold > summary::after { content: ''; width: 6px; height: 6px; border: solid; border-width: 0 1.5px 1.5px 0; transform: translateY(-2px) rotate(45deg); }
	.k-fold[open] > summary::after { transform: translateY(1px) rotate(-135deg); }
	.k-fold output { color: var(--k-ink); }
	.k-more > div { display: grid; grid-template-columns: minmax(0, 1fr); gap: 12px; padding: 4px 12px 12px; }
	@media (pointer: coarse) { .k-seg button { min-height: 40px; } .k-info { width: 32px; height: 32px; } }
	`;
	document.head.append(style);

	// 絵の部品。すべて 24 × 24 の線画。
	const ICONS = {
		info: '<circle cx="12" cy="12" r="9"/><path d="M12 11v5M12 7.6v.1"/>',
		check: '<circle cx="12" cy="12" r="9"/><path d="m8 12.4 2.8 2.8L16.2 9.5"/>',
		mixed: '<circle cx="12" cy="12" r="9"/><path d="M7 13c1.7-3 3.3-3 5 0s3.300 3 5 0"/>',
		cross: '<circle cx="12" cy="12" r="9"/><path d="m9 9 6 6M15 9l-6 6"/>',
		outside: '<circle cx="12" cy="12" r="9"/><path d="M6 18 18 6"/>',
		person: '<circle cx="12" cy="5" r="2.500"/><path d="M12 8v7M7.500 11h9M12 15l-3 6M12 15l3 6"/>',
		building: '<path d="M6 21V4h12v17M3 21h18M10 8h.1M14 8h.1M10 12h.1M14 12h.1M10.500 21v-4h3v4"/>',
		plane: '<path d="M12 3c1 0 1.500 1.200 1.500 2.500V10l7 4v2l-7-2v4l2 1.500V21L12 20l-3.500 1v-1.500l2-1.500v-4l-7 2v-2l7-4V5.500C10.500 4.200 11 3 12 3z"/>',
		satellite: '<path d="m9 12 3-3 3 3-3 3zM3 9l3-3 4 4-3 3zM14 14l4-3 3 3-3 4zM8 16a4 4 0 0 0 0 4"/>',
		moon: '<path d="M19 14.500A8 8 0 1 1 9.500 5 6.500 6.500 0 0 0 19 14.500z"/>',
		sun: '<circle cx="12" cy="12" r="4"/><path d="M12 3v2M12 19v2M3 12h2M19 12h2M5.600 5.600 7 7M17 17l1.400 1.400M5.600 18.400 7 17M17 7l1.400-1.400"/>',
		star: '<path d="m12 3 2.500 6.500L21 12l-6.500 2.500L12 21l-2.500-6.500L3 12l6.500-2.500z"/>',
		galaxy: '<ellipse cx="12" cy="12" rx="9.500" ry="4" transform="rotate(-25 12 12)"/><circle cx="12" cy="12" r="1.800"/>',
		globe: '<circle cx="12" cy="12" r="9"/><path d="M3 12h18M12 3c3 2.600 4 5.600 4 9s-1 6.400-4 9c-3-2.600-4-5.600-4-9s1-6.400 4-9z"/>',
		universe: '<circle cx="12" cy="12" r="9"/><path d="M8 9h.1M14.500 7.500h.1M11.500 12h.1M7.500 14.500h.1M15.500 13h.1M12 17h.1"/>',
		tower: '<path d="M12 2v4M12 6 6 21M12 6l6 15M8.800 14h6.400M10.300 10h3.400M4 21h16"/>',
		bolt: '<path d="m8 3 8 0 3 5-3 5H8L5 8zM9 13v8h6v-8M9 16l6 1.500M9 19l6 1.500"/><circle cx="12" cy="8" r="2"/>',
		fog: '<path d="M4 8h12M8 12h12M3 16h13M9 20h8M7 4h9"/>',
		eye: '<path d="M2.500 12c2.500-4.500 6-6.500 9.500-6.500s7 2 9.500 6.500c-2.500 4.500-6 6.500-9.500 6.500S5 16.500 2.500 12z"/><circle cx="12" cy="12" r="3"/>',
		light: '<path d="M9 18h6M10 21h4M8.500 15.500C6.500 14 5.500 12 5.500 9.700a6.500 6.500 0 0 1 13 0c0 2.300-1 4.300-3 5.800z"/>',
		clock: '<circle cx="12" cy="12" r="9"/><path d="M12 7v5l3.500 2"/>',
		reset: '<path d="M4 5v5h5M4.700 10A8 8 0 1 1 4 13.500"/>',
		code: '<path d="m8 7-5 5 5 5M16 7l5 5-5 5M13.500 5l-3 14"/>',
		paper: '<path d="M6 3h8l4 4v14H6zM14 3v4h4M9 12h6M9 16h6"/>',
		hand: '<path d="M8 13V6a1.500 1.500 0 0 1 3 0v5V4.500a1.500 1.500 0 0 1 3 0V11V6a1.500 1.500 0 0 1 3 0v8c0 4-2 7-5.500 7S6.500 18.500 4 14.500c1-1.500 2.500-1.200 4 .5"/>',
		mountain: '<path d="m2 20 7.500-13L14 14l2.500-3.500L22 20zM7.500 10.500l2 1.500 2-1.500"/>',
		camera: '<rect x="3" y="7" width="12" height="10" rx="2"/><path d="m15 11 6-3v8l-6-3"/>',
		range: '<path d="M3 12h18M6 8l-3 4 3 4M18 8l3 4-3 4"/>',
		layers: '<path d="m12 4 9 5-9 5-9-5zM3 14l9 5 9-5"/>',
		chart: '<path d="M4 4v16h16M8 15l4-5 3 3 5-7"/>',
		drag: '<path d="M12 3v18M3 12h18M9 6l3-3 3 3M9 18l3 3 3-3M6 9l-3 3 3 3M18 9l3 3-3 3"/>',
	};
	const SVG = 'http://www.w3.org/2000/svg';
	const node = (tag, attributes = {}, text) => {
		const e = document.createElementNS(SVG, tag);
		for (const [key, value] of Object.entries(attributes)) e.setAttribute(key, value);
		if (text != null) e.textContent = text;
		return e;
	};
	const make = (tag, name, ...children) => { const e = document.createElement(tag); if (name) e.className = name; e.append(...children); return e; };
	const icon = (name) => { const e = node('svg', { class: 'k-icon', viewBox: '0 0 24 24', 'aria-hidden': 'true' }); e.innerHTML = ICONS[name]; return e; };

	// 深度の形式。どの図でも、同じ色と線種を使う。
	const FORMATS = [
		{ name: 'D16', bits: 16, k: 65534, color: 'var(--k-d16)', dash: '2 4' },
		{ name: 'D24', bits: 24, k: 16777214, color: 'var(--k-d24)', dash: 'none' },
		{ name: 'D32', bits: 32, k: 1056964608, color: 'var(--k-d32)', dash: '9 5' },
	];
	const key = (color, dash = 'none') => {
		const e = node('svg', { class: 'k-key', viewBox: '0 0 28 10', 'aria-hidden': 'true' });
		e.append(node('path', { d: 'M1 5h26', stroke: color, 'stroke-width': 2.6, 'stroke-dasharray': dash, 'stroke-linecap': 'butt' }));
		return e;
	};

	// 数の書き方。有効 3 桁。表の列では fixed を付けて末尾の 0 も残し、桁をそろえる。大きすぎる数・小さすぎる数だけ 10 の累乗にする。
	const locale = ja ? 'ja-JP' : 'en-US';
	const power = (exponent) => `10${String(exponent).replace(/[-0-9]/g, (c) => '⁻⁰¹²³⁴⁵⁶⁷⁸⁹'['-0123456789'.indexOf(c)])}`;
	const num = (value, digits = 3, fixed = false) => {
		if (!Number.isFinite(value)) return '—';
		const size = Math.abs(value);
		if (size !== 0 && (size < 1e-3 || size >= 1e6)) {
			const [head, tail] = value.toExponential(digits - 1).split('e');
			return `${fixed ? head : Number(head)}×${power(Number(tail))}`;
		}
		return value.toLocaleString(locale, { maximumSignificantDigits: Math.max(digits, size >= 1 ? Math.floor(Math.log10(size)) + 1 : 0), minimumSignificantDigits: fixed ? digits : 1 });
	};
	// 長さの書き方。どの図でも同じ単位の切り替えを使う。
	const AU = 149597870700, LY = 9460730472580800;
	const UNITS = [
		[LY * 1e12, ['兆光年', 'trillion ly'], 0.1], ...(ja ? [[LY * 1e8, '億光年', 1], [LY * 1e4, '万光年', 1]] : [[LY * 1e9, 'billion ly', 0.1], [LY * 1e6, 'million ly', 0.1]]), [LY, ['光年', 'ly'], 0.1], [AU, ['天文単位', 'au'], 0.6],
		...(ja ? [[1e7, '万 km', 1]] : []), [1e3, 'km', 1], [1, 'm', 1], [1e-2, 'cm', 1], [1e-3, 'mm', 0.1], [1e-6, 'µm', 1], [1e-9, 'nm', 0.001], [0, 'm', 0],
	];
	const unitOf = (metres) => { const [size, name] = UNITS.find(([size, , from]) => metres >= size * from * 0.99999); return [size || 1, t(name)]; };
	const len = (metres, digits = 3, fixed = false) => { if (!Number.isFinite(metres)) return '—'; if (metres === 0) return '0 m'; const [size, name] = unitOf(metres); return `${num(metres / size, digits, fixed)} ${name}`; };
	const range = (from, to, digits = 4) => { const [size, name] = unitOf(from); return `${num(from / size, digits, true)}–${num(to / size, digits, true)} ${name}`; };
	const percent = (ratio) => { const p = ratio * 100; return `${p === 0 ? '0' : p < 0.1 ? '<0.1' : p.toLocaleString(locale, { minimumFractionDigits: 1, maximumFractionDigits: 1 })} %`; };

	// ツールチップ。図の枠からはみ出さない位置に、いつも 1 つだけ出す。
	const tip = make('div', 'k-tip');
	tip.setAttribute('role', 'tooltip');
	tip.hidden = true;
	let owner = null;
	const showTip = (text, x, y, below = 14) => {
		if (!tip.isConnected) document.body.append(tip);
		tip.textContent = text;
		tip.hidden = false;
		const wide = root.clientWidth, w = tip.offsetWidth, h = tip.offsetHeight, top = y + scrollY + below;
		tip.style.left = `${Math.max(8, Math.min(wide - w - 8, x - w / 2))}px`;
		tip.style.top = `${top + h > document.body.offsetHeight ? Math.max(4, y + scrollY - h - 14) : top}px`;
	};
	const hideTip = () => { tip.hidden = true; owner?.setAttribute('aria-expanded', 'false'); owner = null; };
	const attachTip = (target, text) => {
		const open = () => { hideTip(); const r = target.getBoundingClientRect(); showTip(typeof text === 'function' ? text() : t(text), r.left + r.width / 2, r.bottom, 6); owner = target; if (target.classList.contains('k-info')) target.setAttribute('aria-expanded', 'true'); };
		target.addEventListener('pointerenter', (e) => { if (e.pointerType === 'mouse') open(); });
		target.addEventListener('focus', () => { if (target.matches(':focus-visible')) open(); });
		target.addEventListener('pointerleave', (e) => { if (e.pointerType === 'mouse') hideTip(); });
		target.addEventListener('blur', hideTip);
		return open;
	};
	addEventListener('keydown', (e) => { if (e.key === 'Escape') hideTip(); });
	const info = (text) => {
		const button = make('button', 'k-info', icon('info'));
		button.type = 'button';
		button.setAttribute('aria-label', `${t(['備考', 'Note'])}: ${t(text)}`);
		const open = attachTip(button, text);
		button.addEventListener('click', (e) => { e.preventDefault(); open(); });
		return button;
	};

	// 図の題。単独で開いたときだけ、言語の切り替えを出す。
	const header = (title, note) => {
		document.title = t(title);
		const h = make('div', 'k-head', make('h1', '', t(title)));
		if (note) h.append(info(note));
		if (alone) { const other = make('a', 'k-muted', ja ? 'English' : '日本語'); const next = new URLSearchParams(query); next.set('lang', ja ? 'en' : 'ja'); other.href = `?${next}`; h.append(other); }
		return h;
	};

	// 選択肢。items: { value, label, icon, key }
	const seg = (label, items, value, change) => {
		const box = make('div', 'k-seg');
		box.setAttribute('role', 'group');
		box.setAttribute('aria-label', t(label));
		const mark = () => { for (const b of box.children) b.setAttribute('aria-pressed', String(b.dataset.value === String(box.value))); };
		for (const item of items) {
			const button = make('button', '', ...(item.icon ? [icon(item.icon)] : []), ...(item.key ? [item.key] : []), t(item.label));
			button.type = 'button';
			button.dataset.value = item.value;
			button.addEventListener('click', () => { box.value = item.value; mark(); change(item.value); });
			box.append(button);
		}
		box.value = value;
		mark();
		return box;
	};

	const action = (label, name, press) => { const b = make('button', 'k-action', icon(name), t(label)); b.type = 'button'; b.addEventListener('click', press); return b; };

	// ふだんは畳んでおく設定。いまの値だけを見出しに出す。box.say(文字) で見出しの値を変える。
	const fold = (label, name, ...children) => {
		const out = make('output'), summary = make('summary', '', icon(name), make('span', '', t(label)), out), box = make('details', 'k-fold', summary, make('div', 'k-row', ...children));
		box.say = (text) => { out.textContent = text; };
		return box;
	};

	// 2 つの絵を横に並べる枠。dot は意味の色(Omni は --k-omni、標準は --k-standard)。
	const panel = (name, dot, ...extra) => {
		const svg = node('svg'), box = make('section', 'k-panel', make('h2', '', make('span', '', t(name)), ...extra), svg);
		box.firstChild.style.setProperty('--dot', dot);
		box.svg = svg;
		return box;
	};
	// 名前を左、値を右に置く 1 行。row.say(文字) で値を変える。
	const read = (label, note) => { const out = make('output'), row = make('div', 'k-read', make('span', '', t(label), ...(note ? [info(note)] : [])), out); row.say = (text) => { if (out.textContent !== text) out.textContent = text; }; return row; };
	// 判定。box.say(種類, 文字)。種類は check・mixed・cross・outside。
	const verdict = () => { const box = make('div', 'k-verdict'); box.say = (kind, text) => { if (box.dataset.kind === kind && box.textContent === t(text)) return; box.dataset.kind = kind; box.replaceChildren(icon(kind), t(text)); }; return box; };

	// 目印つきの物差し。値は 10 の累乗でつまみに割り当てる(linear を付けると等間隔)。marks: { at, icon, label }
	const ruler = (label, { min, max, value, marks = [], change, format = len, linear = false, step = 0.01 }) => {
		const to = linear ? Number : Math.log10, from = linear ? (u) => Number(u) : (u) => Number((10 ** Number(u)).toPrecision(3));
		const name = make('span', '', t(label)), out = make('output'), input = make('input'), row = make('div', 'k-marks');
		Object.assign(input, { type: 'range', min: to(min), max: to(max), step });
		input.setAttribute('aria-label', t(label));
		const lo = to(min), hi = to(max);
		const box = make('div', 'k-ruler', make('div', 'k-ruler-head', name, out), ...(marks.length ? [row] : []), input);
		const show = () => {
			out.textContent = format(box.value);
			input.setAttribute('aria-valuetext', out.textContent);
			for (const b of row.children) b.setAttribute('aria-pressed', String(Math.abs(b.at - box.value) <= 1e-3 * Math.abs(b.at)));
		};
		box.set = (v) => { box.value = Math.min(max, Math.max(min, v)); input.value = to(box.value); show(); };
		for (const mark of marks) {
			const b = make('button', '', icon(mark.icon));
			b.type = 'button';
			b.at = mark.at;
			b.style.left = `${(100 * (to(mark.at) - lo)) / (hi - lo)}%`;
			const text = `${t(mark.label)} ${format(mark.at)}`;
			b.setAttribute('aria-label', text);
			attachTip(b, text);
			b.addEventListener('click', () => { box.set(mark.at); change(box.value); });
			row.append(b);
		}
		input.addEventListener('input', () => { box.value = from(input.value); show(); change(box.value); });
		box.set(value);
		return box;
	};

	// 軸と薄いグリッド。x と y は { min, max, ticks: [[値, 文字]], label, log }。
	let charts = 0;
	const chart = (svg, { height, x, y, left = 62, right = 14, top = 30, bottom = 44 }) => {
		const width = Math.max(240, Math.round(svg.getBoundingClientRect().width || 600));
		svg.replaceChildren();
		svg.classList.add('k-chart');
		svg.setAttribute('viewBox', `0 0 ${width} ${height}`);
		svg.style.height = `${height}px`;
		const scale = ({ min, max, log }, from, to) => { const f = log ? Math.log10 : Number, a = f(min), b = f(max); return (v) => from + ((f(v) - a) / (b - a)) * (to - from); };
		const c = { svg, width, height, left, right: width - right, top, bottom: height - bottom };
		c.x = scale(x, c.left, c.right);
		c.y = scale(y, c.bottom, c.top);
		c.invert = (px, py) => { const back = ({ min, max, log }, u) => { const f = log ? Math.log10 : Number, v = f(min) + (f(max) - f(min)) * Math.min(1, Math.max(0, u)); return log ? 10 ** v : v; }; return [back(x, (px - c.left) / (c.right - c.left)), back(y, (c.bottom - py) / (c.bottom - c.top))]; };
		c.add = (tag, attributes, text, parent = svg) => { const e = node(tag, attributes, text); parent.append(e); return e; };
		for (const [v, text] of y.ticks) {
			c.add('line', { class: 'k-grid', x1: c.left, x2: c.right, y1: c.y(v), y2: c.y(v) });
			c.add('text', { x: c.left - 7, y: c.y(v) + 4, 'text-anchor': 'end' }, text);
		}
		let last = -Infinity;
		for (const [v, text] of x.ticks) {
			const at = c.x(v), half = [...text].reduce((sum, ch) => sum + (ch.charCodeAt(0) > 255 ? 12 : 7), 0) / 2;
			c.add('line', { class: 'k-grid', x1: at, x2: at, y1: c.top, y2: c.bottom });
			const middle = Math.min(width - half - 1, Math.max(half, at));
			if (middle - half < last + 8) continue;
			c.add('text', { x: middle, y: c.bottom + 17, 'text-anchor': 'middle' }, text);
			last = middle + half;
		}
		c.add('path', { class: 'k-axis', fill: 'none', d: `M${c.left} ${c.top}V${c.bottom}H${c.right}` });
		c.add('text', { x: 0, y: 13 }, t(y.label));
		c.add('text', { x: (c.left + c.right) / 2, y: height - 6, 'text-anchor': 'middle' }, t(x.label));
		const id = `k-clip-${++charts}`;
		c.add('rect', { x: c.left, y: c.top, width: c.right - c.left, height: c.bottom - c.top }, null, c.add('clipPath', { id }));
		c.area = c.add('g', { 'clip-path': `url(#${id})` });
		c.line = (points, { color, dash = 'none', width: w = 2.2, opacity = 1 }) => {
			let d = '', pen = 'M';
			for (const p of points) { if (!p || !(Number.isFinite(p[0]) && Number.isFinite(p[1]))) { pen = 'M'; continue; } d += `${pen}${c.x(p[0]).toFixed(1)} ${c.y(p[1]).toFixed(1)}`; pen = 'L'; }
			return c.add('path', { d, fill: 'none', stroke: color, 'stroke-width': w, 'stroke-dasharray': dash, 'stroke-linejoin': 'round', opacity }, null, c.area);
		};
		c.dot = (vx, vy, color, r = 5) => c.add('circle', { cx: c.x(vx), cy: c.y(vy), r, fill: color, stroke: 'var(--k-bg)', 'stroke-width': 2 });
		return c;
	};

	// 図の中の点を、押す・なぞる・矢印キーで動かす。move(x, y) は図の中の座標(画素)。
	const drag = (svg, move, nudge) => {
		svg.style.touchAction = 'pan-y';
		const send = (e) => { const r = svg.getBoundingClientRect(); move(e.clientX - r.left, e.clientY - r.top); };
		svg.addEventListener('pointerdown', (e) => { if (e.button) return; svg.setPointerCapture(e.pointerId); send(e); });
		svg.addEventListener('pointermove', (e) => { if (svg.hasPointerCapture(e.pointerId)) send(e); });
		const ways = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, 1], ArrowDown: [0, -1] };
		svg.addEventListener('keydown', (e) => { const way = ways[e.key]; if (way) { e.preventDefault(); nudge(...way); } });
	};

	// 点の並び。いちばん近い点の中身をツールチップに出し、左右のキーでも 1 点ずつ見る。points: { x, y(画素), text }
	const inspect = (svg, points) => {
		let at = -1;
		const ring = node('circle', { r: 9, fill: 'none', stroke: 'var(--k-ink)', 'stroke-width': 1.5, visibility: 'hidden' });
		svg.append(ring);
		const show = (i) => {
			at = i;
			const p = points[i], r = svg.getBoundingClientRect();
			ring.setAttribute('cx', p.x); ring.setAttribute('cy', p.y); ring.setAttribute('visibility', 'visible');
			showTip(p.text, r.left + p.x, r.top + p.y);
			svg.setAttribute('aria-valuetext', p.text);
		};
		const near = (e) => { const r = svg.getBoundingClientRect(); let best = -1, most = 1200; points.forEach((p, i) => { const d = (p.x - e.clientX + r.left) ** 2 + (p.y - e.clientY + r.top) ** 2; if (d < most) { most = d; best = i; } }); if (best >= 0) show(best); else hide(); };
		const hide = () => { ring.setAttribute('visibility', 'hidden'); hideTip(); };
		Object.assign(svg, { onpointermove: near, onpointerdown: near, onpointerleave: hide, onblur: hide, onkeydown: (e) => { const step = { ArrowLeft: -1, ArrowRight: 1 }[e.key]; if (step && points.length) { e.preventDefault(); show((at + step + points.length) % points.length); } } });
	};

	const table = (heads, rows) => {
		const row = (cells, tag) => { const tr = make('tr'); cells.forEach((cell, i) => { const e = make(i && tag !== 'th' ? 'td' : 'th', '', ...[cell].flat()); e.scope = tag === 'th' ? 'col' : 'row'; if (e.tagName === 'TD') e.removeAttribute('scope'); tr.append(e); }); return tr; };
		return make('table', 'k-table', make('thead', '', row(heads, 'th')), make('tbody', '', ...rows.map((r) => row(r, 'td'))));
	};

	// 幅が変わったら描き直し、枠の高さを中身に合わせる。
	const onWidth = (element, draw) => { let width = 0; new ResizeObserver(() => { const w = Math.round(element.getBoundingClientRect().width); if (w && w !== width) { width = w; draw(); } }).observe(element); };
	// 画素の座標で描く絵。paint(幅) は、幅が変わるたびに中身を作り直す。返り値を呼ぶと描き直す。
	const stage = (svg, height, paint) => {
		const draw = () => { const w = Math.max(240, Math.round(svg.getBoundingClientRect().width)); svg.setAttribute('viewBox', `0 0 ${w} ${height}`); svg.style.height = `${height}px`; svg.replaceChildren(); paint(w); };
		onWidth(svg, draw);
		return draw;
	};
	const glyph = (name, x, y, color = 'var(--k-muted)') => { const e = icon(name); for (const [k, v] of Object.entries({ x: x - 9, y: y - 9, width: 18, height: 18 })) e.setAttribute(k, v); e.style.color = color; return e; };
	const fit = () => { if (window.name === 'omni-eye-view') return; try { if (window.frameElement) window.frameElement.style.height = `${Math.ceil(document.body.getBoundingClientRect().height) + 2}px`; root.style.overflowY = window.frameElement ? 'hidden' : ''; } catch { /* 別の出どころのページでは、指定された高さのまま。 */ } };
	addEventListener('DOMContentLoaded', () => { new ResizeObserver(fit).observe(document.body); fit(); });

	// 操作の板(figure-dock.js)がない図にも、同じ数え方で番号を付ける。
	addEventListener('DOMContentLoaded', () => {
		if (!outer || document.querySelector('[data-dock]')) return;
		const at = [...outer.querySelectorAll('iframe.omni-interactive')].indexOf(window.frameElement) + 1, title = document.querySelector('h1');
		if (at && title) title.dataset.kNo = t([`図 ${at}`, `Figure ${at}`]);
	});

	window.OmniFigure = { ja, t, make, node, icon, key, FORMATS, AU, LY, num, power, len, range, percent, info, attachTip, header, seg, action, fold, panel, read, verdict, ruler, chart, drag, inspect, table, onWidth, stage, glyph };
})();
