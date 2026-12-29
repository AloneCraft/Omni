// 動く図(Shared/Interactive)の操作部を、1 枚の板にまとめて画面の下へ浮かべる共通の部品。
// 使い方: 操作部の要素に data-dock を付け、本体の最後でこのファイルを読む。付けた順に板へ移る。
//   data-dock-host       板を入れる場所。なければ main、main もなければ body。
//   data-dock-with="id"  その id の要素が隠れている間は、操作部も隠す。
// 決まり(製品の「図で分かる」ページの guide-kit.js と同じ):
//   - 浮かぶ板は、いつも 1 枚だけ。いちばん大きく見えている図の板が浮かび、図の終わりで図に収まる。
//   - 板は題の右の矢印で畳める。畳んだままでも、図の中は直接動かせる。
//   - 図と板に同じ番号を出し、操作で変わった所を同じ色で囲む。
// 図は枠(iframe)の中にあるので position: sticky が効かない。親のページでの枠の位置から、板を持ち上げる量を求める。
(() => {
	'use strict';
	const marked = [...document.querySelectorAll('[data-dock]')];
	// ほかのページが絵だけを使うとき(radial-world-explorer の説明を見る)は、板を作らない。
	if (!marked.length || window.name === 'omni-eye-view') return;

	let frame = null, outer = window;
	try { if (window.frameElement) { frame = window.frameElement; outer = window.parent; } } catch { /* 別の出どころのページへ埋め込まれた場合。枠の終わりに置く。 */ }
	const foreign = window.parent !== window && !frame;
	const root = document.documentElement;
	// 枠の高さは中身に合わせて伸ばす(下の place)。高さが合った後もブラウザーが縦の棒を残すことがあるので、初めから出さない。
	if (frame) root.style.overflowY = 'hidden';
	const host = document.querySelector('[data-dock-host]') ?? document.querySelector('main') ?? document.body;
	const heading = document.querySelector('h1, h2');

	const style = document.createElement('style');
	style.textContent = `
	.fd { --fd-ink: light-dark(#10151b, #eaf0f6); --fd-bg: light-dark(#fff, #18212b); --fd-soft: light-dark(#e9eef4, #2c3a49); --fd-line: light-dark(#d5dbe3, #586a7b); }
	:root { --fd-accent: light-dark(#1b6c99, #62b0dc); }
	.fd { position: relative; z-index: 20; box-sizing: border-box; margin-top: 14px; padding: 0 12px 10px; max-height: var(--fd-max, none); overflow-y: auto; font: 14px/1.5 system-ui, -apple-system, 'Segoe UI', 'Hiragino Sans', 'Noto Sans JP', 'Yu Gothic UI', sans-serif; color: var(--fd-ink); background: var(--fd-bg); border: 1px solid var(--fd-line); border-top-width: 2px; border-radius: 0 0 8px 8px; }
	.fd-active .fd { border-color: var(--fd-accent); }
	.fd-up .fd { box-shadow: 0 -6px 16px rgb(0 0 0 / 0.18); }
	.fd-active::after { content: ''; position: fixed; inset: 0; z-index: 21; border: 2px solid var(--fd-accent); border-radius: 6px; pointer-events: none; }
	.fd-head { position: sticky; top: 0; z-index: 1; display: flex; align-items: center; gap: 8px; margin: 0 -12px 6px; padding: 2px 12px; background: var(--fd-soft); font-size: 13px; }
	.fd-head span:nth-child(2) { flex: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
	.fd-head span:nth-child(3) { flex: none; font-weight: 700; }
	.fd-no, [data-fd-no]::before { display: inline-block; padding: 0 8px; border-radius: 4px; background: var(--fd-soft, light-dark(#e9eef4, #2c3a49)); font-size: 13px; font-weight: 700; letter-spacing: 0; line-height: 1.6; }
	[data-fd-no]::before { content: attr(data-fd-no); margin-right: 8px; vertical-align: 0.1em; }
	.fd-active .fd-no, .fd-active [data-fd-no]::before { background: var(--fd-accent); color: light-dark(#fff, #10151b); }
	.fd-head button { flex: none; display: grid; place-items: center; width: 32px; height: 24px; padding: 0; border: 0; background: none; color: inherit; cursor: pointer; }
	.fd-head button::before { content: ''; width: 8px; height: 8px; border: solid currentColor; border-width: 0 2px 2px 0; transform: translateY(-2px) rotate(45deg); }
	.fd-folded .fd-head button::before { transform: translateY(2px) rotate(-135deg); }
	.fd-folded { padding-bottom: 0; } .fd-folded .fd-head { margin-bottom: 0; } .fd-folded > :not(.fd-head) { display: none !important; }
	.fd-wide { overflow-x: auto; }
	.fd-help { margin: 6px 0 0; min-height: 1.5em; font-size: 12px; color: light-dark(#55606d, #bac9d9); }
	.fd-changed { outline: 3px solid var(--fd-accent) !important; outline-offset: 2px; border-radius: 4px; }
	.fd [data-dock] { margin: 6px 0 0; padding: 0; background: none; border: 0; max-width: none; }
	.fd [data-dock][hidden] { display: none !important; }
	.fd small { display: none; }
	.fd label select { margin-left: 8px; }
	.fd input[type=range] { min-width: 0; margin: 0; }
	/* 名前とつまみを 1 行に並べ、板の背を低くする。 */
	.fd .controls:not(#controls) { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 300px), 1fr)); gap: 3px 22px; }
	.fd .controls > div:not(.hidden), .fd [data-dock=line] { display: grid; grid-template-columns: minmax(0, 1.1fr) minmax(0, 1fr); align-items: center; gap: 2px 10px; }
	.fd .controls > div > .presets { grid-column: 1 / -1; margin: 0; }
	@media (max-width: 480px) { .fd { font-size: 13px; padding-inline: 8px; } .fd-head { margin-inline: -8px; padding-inline: 8px; } .fd button { padding: 2px 7px; } }
	`;
	document.head.append(style);

	const make = (tag, name, ...children) => { const e = document.createElement(tag); e.className = name; e.append(...children); return e; };
	const isJa = () => /[ぁ-んァ-ヶ一-龠]/.test(heading?.textContent ?? '');
	const no = make('span', 'fd-no'), title = make('span', ''), where = make('span', ''), help = make('p', 'fd-help'), fold = make('button', '');
	fold.type = 'button';
	where.setAttribute('aria-live', 'polite');
	const dock = make('div', 'fd', make('div', 'fd-head', no, title, where, fold), ...marked);
	dock.setAttribute('role', 'group');
	host.append(dock);

	// 狭い画面で図ごと横へずれると板も見切れるので、広い表は表だけを横に送る。
	for (const table of document.querySelectorAll('table')) {
		if (dock.contains(table)) continue;
		const wide = make('div', 'fd-wide');
		table.replaceWith(wide);
		wide.append(table);
	}

	// 隠れている場面の操作部は、板でも隠す。
	for (const item of marked) {
		const owner = document.getElementById(item.dataset.dockWith ?? '');
		if (!owner) continue;
		const follow = () => { item.hidden = owner.hidden; };
		new MutationObserver(follow).observe(owner, { attributeFilter: ['hidden'] });
		follow();
	}

	// つまみの説明は、いま触っている 1 つだけを板の下に出す。
	const notes = [...dock.querySelectorAll('small')];
	if (notes.length) {
		dock.append(help);
		let current = notes[0];
		const shown = (note) => note.parentElement.getClientRects().length > 0;
		// 同じ文を書き直すと、下の見張りが自分の書き直しに反応し続けて止まらなくなる。
		const show = () => {
			if (!shown(current)) current = notes.find(shown) ?? current;
			const text = shown(current) ? current.textContent : '';
			if (help.textContent !== text) help.textContent = text;
		};
		const pick = (e) => {
			const box = e.target.closest?.('[data-dock] > div') ?? e.target.closest?.('[data-dock]');
			const note = box?.querySelector('small');
			if (note) { current = note; show(); }
		};
		for (const type of ['pointerover', 'pointerdown', 'focusin']) dock.addEventListener(type, pick);
		new MutationObserver(show).observe(dock, { subtree: true, childList: true, characterData: true, attributeFilter: ['class', 'hidden'] });
		show();
	}

	const frames = () => [...outer.document.querySelectorAll('iframe.omni-interactive')];
	const label = () => {
		const text = heading?.textContent ?? '', at = frame ? frames().indexOf(frame) + 1 : 0;
		const name = at ? `${isJa() ? '図' : 'Figure'} ${at}` : '';
		if (title.textContent !== text) title.textContent = text;
		if (no.textContent !== name) no.textContent = name;
		no.hidden = !name;
		no.style.display = name ? '' : 'none';
		if (name && heading) heading.dataset.fdNo = name;
		dock.setAttribute('aria-label', isJa() ? '操作' : 'Controls');
		const folded = dock.classList.contains('fd-folded');
		fold.setAttribute('aria-expanded', String(!folded));
		fold.setAttribute('aria-label', isJa() ? '操作の板' : 'Control panel');
		fold.title = isJa() ? (folded ? '操作の板を開く' : '操作の板を畳む') : (folded ? 'Show controls' : 'Hide controls');
	};
	fold.addEventListener('click', () => { dock.classList.toggle('fd-folded'); label(); });
	if (heading) new MutationObserver(label).observe(heading, { subtree: true, childList: true, characterData: true });
	label();

	// どの図の板を浮かべるかは、どの枠でも同じ計算で決める。
	let lift = 0;
	const inView = (r) => Math.min(r.bottom, outer.innerHeight) - Math.max(r.top, 0);
	const choose = () => {
		if (!frame) return true;
		const used = outer.omniDockUsed;
		if (used?.isConnected && used.omniDockRest) {
			const r = used.getBoundingClientRect();
			if (inView(r) > 0 && r.top + used.omniDockRest.bottom <= outer.innerHeight + 1 && r.top + used.omniDockRest.top >= 0) return used === frame;
		}
		let best = null, most = 0;
		for (const f of frames()) { const seen = inView(f.getBoundingClientRect()); if (seen > most + 1) { best = f; most = seen; } }
		return best === frame;
	};
	const place = () => {
		const height = outer.innerHeight, floats = !foreign && height > 416;
		dock.style.setProperty('--fd-max', floats ? `${Math.round(height * 0.46)}px` : 'none');
		// 中身より低い枠は、枠の中で送ることになり、板も隠れる。中身の高さまで伸ばす。
		if (frame && root.scrollHeight > root.clientHeight + 1) frame.style.height = `${root.scrollHeight + frame.offsetHeight - frame.clientHeight}px`;
		const box = dock.getBoundingClientRect(), rest = { top: box.top + lift, bottom: box.bottom + lift };
		if (frame) frame.omniDockRest = rest;
		const active = !foreign && choose();
		root.classList.toggle('fd-active', active);
		const top = frame ? frame.getBoundingClientRect().top + frame.clientTop : 0;
		const room = rest.top - host.getBoundingClientRect().top - 90;
		const next = active && floats ? Math.round(Math.max(0, Math.min(room, top + rest.bottom - height))) : 0;
		if (next !== lift) { lift = next; dock.style.transform = lift ? `translateY(${-lift}px)` : ''; }
		root.classList.toggle('fd-up', lift > 0);
	};
	let waiting = false;
	const later = () => { if (!waiting) { waiting = true; outer.requestAnimationFrame(() => { waiting = false; place(); }); } };
	if (!foreign) {
		outer.addEventListener('scroll', place, { passive: true });
		outer.addEventListener('resize', later);
		outer.addEventListener('omni-dock', later);
	}
	new ResizeObserver(later).observe(dock);
	new ResizeObserver(later).observe(host);
	const use = () => { if (frame && outer.omniDockUsed !== frame) { outer.omniDockUsed = frame; outer.dispatchEvent(new outer.Event('omni-dock')); } };
	document.addEventListener('pointerdown', use);
	document.addEventListener('focusin', (e) => { if (e.target.matches(':focus-visible')) use(); });

	// 変わった所を囲む。描き直しても中身が同じ所は、変わったことにしない。
	const kinds = 'canvas, svg, img, table, output, .verdict, .err, .facts, [aria-live], p[id]';
	// 端を切る箱(overflow)の中の絵は、囲みが欠けないように箱のほうを囲む。
	const boxOf = (p) => p.closest('.stage, .graph, .plot, .fd-wide') ?? (getComputedStyle(p.parentElement).overflow !== 'visible' ? p.parentElement : p);
	const parts = () => [...document.querySelectorAll(kinds)].filter((p) => !dock.contains(p) && !p.parentElement.closest(kinds) && p.getClientRects().length);
	const look = (p) => {
		// WebGL の絵は後から読めないので、操作したら変わったと見なす。
		if (p.tagName === 'CANVAS') return p.getContext('2d') ? p.toDataURL() : {};
		return p.tagName === 'IMG' ? p.src : p.innerHTML;
	};
	let before = new Map(), until = 0, frameId = 0, timer = 0;
	const compare = () => {
		frameId = 0;
		const changed = parts().filter((p) => { const now = look(p), was = before.get(p); before.set(p, now); return now !== was; }).map(boxOf);
		if (!changed.length) return;
		changed.forEach((p) => p.classList.add('fd-changed'));
		const line = dock.getBoundingClientRect().top, top = frame ? -frame.getBoundingClientRect().top : 0;
		const rects = changed.map((p) => p.getBoundingClientRect());
		const seen = rects.some((r) => r.bottom > top + 20 && r.top < line - 20);
		const ja = isJa();
		where.textContent = seen ? '' : rects.every((r) => r.bottom <= top + 20) ? (ja ? '↑ 上の絵が変わりました' : '↑ Changed above') : (ja ? '↓ 下の絵が変わりました' : '↓ Changed below');
		clearTimeout(timer);
		timer = setTimeout(() => { document.querySelectorAll('.fd-changed').forEach((p) => p.classList.remove('fd-changed')); where.textContent = ''; }, 1500);
	};
	for (const type of ['input', 'click']) {
		dock.addEventListener(type, () => { if (performance.now() > until) before = new Map(parts().map((p) => [p, look(p)])); until = performance.now() + 1500; }, true);
		// 図は次の描画の合図で描くことがあるので、その 1 つ後に比べる。
		dock.addEventListener(type, () => { frameId ||= requestAnimationFrame(() => requestAnimationFrame(compare)); });
	}

	place();
	dispatchEvent(new Event('resize')); // 枠の高さを、板を移した後の中身に合わせ直させる。
})();
