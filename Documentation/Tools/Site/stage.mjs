// サイト用に、本文と素材を写す(編集用の構成 → 閲覧サイトの構成)。
//   Documentation/<言語>/**.md          → Site/src/content/docs/<言語>/<URL の形>.md
//   Documentation/Shared/**             → Site/public/shared/**
//   一覧(manifest)と公開 API の定義   → Site/src/generated/sidebar.json(左の目次)
// 写すときに行うこと:
//   - 1 行目の見出しを題(frontmatter の title)へ移す
//   - ページどうしの相対リンクと、素材への参照を、サイトの URL へ書き換える
//   - 準備中・下書きのページへ、その旨の表示を足す
//   - パンくず(いまいる場所)を本文の先頭へ足す
//   - 補足の節(根拠にしたソース、実装の式など)は、見出しを残して中身を畳む
// 出力先は毎回作り直す(手で直さない)。
import fs from 'node:fs';
import path from 'node:path';
import YAML from 'yaml';
import { loadPages } from '../DocumentationValidator/validate.mjs';
import { loadManifest } from '../lib/manifest.mjs';
import { firstHeading, isExternal, rewriteReferences, withoutFirstHeading } from '../lib/markdown.mjs';
import { docsDir, posix, publicApiPath, siteDir } from '../lib/paths.mjs';

const TEXT = {
	ja: {
		home: 'ホーム',
		stubBanner: 'このページは準備中です。',
		stubBody: '> このページはまだ書かれていません。',
		stubBadge: '準備中',
		draftBadge: '下書き',
		draftNote: '<small>このページは下書きです。記述と現在の実装との照合が済んでいない箇所があります。</small>',
	},
	en: {
		home: 'Home',
		stubBanner: 'This page is not written yet.',
		stubBody: '> This page has not been written yet.',
		stubBadge: 'Planned',
		draftBadge: 'Draft',
		draftNote: '<small>This page is a draft. Some statements have not yet been checked against the current implementation.</small>',
	},
};

// はじめに読まなくてよい補足の節。見出し(目次とリンク先)は残し、中身だけを畳む。元の文章は変えない。
const SUPPLEMENTS = {
	ja: { open: '開いて読む', titles: ['根拠にしたソース', '実装の式', '記号', 'ほかの機能との関係', '設定を変えたときの結果'] },
	en: {
		open: 'Show',
		titles: ['Sources', 'Implementation formulas', 'The forms the implementation evaluates', 'Symbols', 'Relationship to other features', 'Relation to other features', 'What happens when you change a setting', 'Result of changing the settings'],
	},
};

export function foldSupplements(body, lang) {
	const { open, titles } = SUPPLEMENTS[lang];
	const out = [];
	let folded = false;
	let fence = null;
	const close = () => {
		if (!folded) return;
		while (out.at(-1) === '') out.pop();
		out.push('', '</details>', '');
		folded = false;
	};
	for (const line of body.split(/\r?\n/)) {
		const mark = /^\s*(```+|~~~+)/.exec(line)?.[1];
		if (mark && !fence) fence = mark;
		else if (mark && mark.startsWith(fence)) fence = null;
		// 次の見出し(# か ##)か、末尾の下書きの注の区切りで、畳む範囲を終える。
		if (!fence && (/^##? /.test(line) || line === '---')) close();
		out.push(line);
		if (!fence && line.startsWith('## ') && titles.includes(line.slice(3).trim())) {
			out.push('', '<details class="omni-fold">', `<summary>${open}</summary>`, '');
			folded = true;
		}
	}
	close();
	return out.join('\n');
}

function walk(dir, out = []) {
	if (!fs.existsSync(dir)) return out;
	for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
		const p = path.join(dir, e.name);
		if (e.isDirectory()) walk(p, out);
		else out.push(p);
	}
	return out;
}

function withTrailingSlash(s) {
	return s.endsWith('/') ? s : `${s}/`;
}

export function run() {
	const manifest = loadManifest();
	const base = withTrailingSlash(process.env.DOCS_BASE ?? '/');
	// DOCS_PREFIX: 言語の後ろへ付ける道すじ(例: omni/docs)。別のサイトの中へ置くときに使う。
	//   ページは <言語>/<prefix>/<URL> に、素材は <prefix>/shared/ に出る。
	const prefix = (process.env.DOCS_PREFIX ?? '').replace(/^\/+|\/+$/g, '');
	const pre = prefix ? `${prefix}/` : '';
	const prefixSegments = prefix ? prefix.split('/') : [];
	// DOCS_HIDE_DRAFT=1: 「下書き」の札と注を、サイトへ出さない(表示だけ。元のファイルの status は変えない)。
	const hideDraft = process.env.DOCS_HIDE_DRAFT === '1';
	const contentDir = path.join(siteDir, 'src', 'content', 'docs');
	const generatedDir = path.join(siteDir, 'src', 'generated');
	const sharedOut = path.join(siteDir, 'public', ...prefixSegments, 'shared');
	for (const dir of [contentDir, generatedDir, sharedOut]) fs.rmSync(dir, { recursive: true, force: true });
	fs.mkdirSync(generatedDir, { recursive: true });

	// 言語のフォルダからの相対パス(.md) → サイトの中の場所(言語を除く。前後の / なし)。
	const sectionsByDir = [...manifest.sections].sort((a, b) => b.dir.length - a.dir.length);
	function urlForRel(rel) {
		const known = manifest.byRel.get(rel);
		if (known) return known.url;
		const section = sectionsByDir.find((s) => s.dir !== '' && rel.startsWith(`${s.dir}/`));
		if (!section) return null;
		const segments = rel.slice(section.dir.length + 1).replace(/\.md$/, '').split('/').map((s) => s.toLowerCase());
		if (segments.at(-1) === 'index') segments.pop();
		return [section.slug, ...segments].join('/');
	}

	const pages = loadPages(manifest).filter((p) => !p.isNote && (p.page || p.generated));
	const titles = new Map(); // `${lang}:${rel}` -> 題
	for (const p of pages) titles.set(`${p.lang}:${p.rel}`, firstHeading(p.body) ?? p.rel);

	let written = 0;
	for (const p of pages) {
		const t = TEXT[p.lang];
		const url = urlForRel(p.rel);
		if (url === null) throw new Error(`${p.lang}/${p.rel}: サイトの中の場所を決められません`);
		const langDir = path.join(docsDir, p.lang);

		let body = withoutFirstHeading(p.body);
		body = rewriteReferences(body, (target) => {
			if (isExternal(target) || target.startsWith('#') || target.startsWith('mailto:')) return null;
			const [pathAndQuery, anchor] = target.split('#');
			const [rawPath, query] = pathAndQuery.split('?');
			const absolute = path.resolve(path.dirname(p.file), decodeURIComponent(rawPath));
			const fromDocs = posix(path.relative(docsDir, absolute));
			if (fromDocs.startsWith('Shared/')) return `${base}${pre}shared/${fromDocs.slice('Shared/'.length)}${query ? `?${query}` : ''}${anchor ? `#${anchor}` : ''}`;
			const fromLang = posix(path.relative(langDir, absolute));
			if (fromLang.startsWith('..') || !fromLang.endsWith('.md')) return null; // 検証器(V05)が報告する。
			const targetUrl = urlForRel(fromLang);
			if (targetUrl === null) return null;
			return `${base}${p.lang}/${pre}${targetUrl ? `${targetUrl}/` : ''}${anchor ? `#${anchor}` : ''}`;
		});

		body = foldSupplements(body, p.lang);

		const status = p.generated ? 'generated' : p.data.status;
		const frontmatter = { title: titles.get(`${p.lang}:${p.rel}`), editUrl: false };
		if (p.data.description) frontmatter.description = p.data.description;
		if (status === 'stub') {
			frontmatter.banner = { content: t.stubBanner };
			frontmatter.sidebar = { badge: { text: t.stubBadge, variant: 'caution' } };
			body = `${t.stubBody}\n`;
		} else if (status === 'draft' && !hideDraft) {
			// 下書きの札と注。公開サイトへ出すとき(DOCS_HIDE_DRAFT=1)は付けない。元のファイルの status は変えない。
			frontmatter.sidebar = { badge: { text: t.draftBadge, variant: 'note' } };
			body = `${body.trimEnd()}\n\n---\n\n${t.draftNote}\n`;
		}

		// パンくず: ホーム › 章 › (分類) › いまのページ
		const crumbs = [`<a href="${base}${p.lang}/${pre}">${t.home}</a>`];
		const section = p.page?.section ?? sectionsByDir.find((s) => s.dir !== '' && p.rel.startsWith(`${s.dir}/`));
		if (section && section.dir !== '') {
			const sectionIndex = `${section.dir}/index.md`;
			if (p.rel !== sectionIndex) crumbs.push(`<a href="${base}${p.lang}/${pre}${section.slug}/">${section.title[p.lang]}</a>`);
			// 章の下のフォルダに index があれば、それも挟む(API リファレンスとサポート)。
			const parts = p.rel.slice(section.dir.length + 1).split('/');
			for (let depth = 1; depth < parts.length; depth++) {
				const dirIndex = `${section.dir}/${parts.slice(0, depth).join('/')}/index.md`;
				if (dirIndex === p.rel || !titles.has(`${p.lang}:${dirIndex}`)) continue;
				crumbs.push(`<a href="${base}${p.lang}/${pre}${urlForRel(dirIndex)}/">${titles.get(`${p.lang}:${dirIndex}`)}</a>`);
			}
		}
		if (url !== '') body = `<nav class="omni-breadcrumb" aria-label="breadcrumb">${crumbs.join(' › ')}</nav>\n\n${body}`;

		const out = path.join(contentDir, p.lang, ...prefixSegments, ...(url === '' ? ['index.md'] : [...url.split('/'), 'index.md']));
		fs.mkdirSync(path.dirname(out), { recursive: true });
		fs.writeFileSync(out, `---\n${YAML.stringify(frontmatter, { lineWidth: 0 }).trimEnd()}\n---\n\n${body}`);
		written++;
	}

	// 素材
	let assets = 0;
	const sharedDir = path.join(docsDir, 'Shared');
	for (const file of walk(sharedDir)) {
		if (path.basename(file) === '.gitkeep' || posix(file).includes('/_src/')) continue; // _src は素材の元(図を作るスクリプトなど)。
		const out = path.join(sharedOut, path.relative(sharedDir, file));
		fs.mkdirSync(path.dirname(out), { recursive: true });
		fs.copyFileSync(file, out);
		assets++;
	}

	// 左の目次
	const api = YAML.parse(fs.readFileSync(publicApiPath, 'utf8'));
	// 並べる先が別のサイトの中(prefix あり)のときは、目次の slug にも prefix を付ける。ホームは prefix そのもの。
	const item = (page) => ({ slug: page.url === '' ? prefix || 'index' : `${pre}${page.url}` });
	const generatedItem = (rel) => ({ slug: `${pre}${urlForRel(rel)}` });
	const group = (title, items, collapsed = true) => ({ label: title.ja, translations: { en: title.en }, collapsed, items });
	const sidebar = [];
	for (const section of manifest.sections) {
		const sectionPages = manifest.pages.filter((p) => p.section === section);
		if (section.dir === '') {
			for (const p of sectionPages) sidebar.push({ label: p.title.ja, translations: { en: p.title.en }, ...(prefix ? { slug: prefix } : { link: '/' }) });
			continue;
		}
		let items = [];
		if (section.groups?.length) {
			for (const g of section.groups) {
				const inGroup = sectionPages.filter((p) => p.group === g.id);
				if (inGroup.length) items.push(group(g.title, inGroup.map(item), false));
			}
			items.push(...sectionPages.filter((p) => !p.group).map(item));
		} else {
			// 章の下のフォルダ(APIReference/CSharp/Runtime、Support/Troubleshooting など)ごとにまとめる。
			const byDir = new Map();
			for (const p of sectionPages) {
				const dir = p.file.includes('/') ? p.file.slice(0, p.file.lastIndexOf('/')) : '';
				if (!byDir.has(dir)) byDir.set(dir, []);
				byDir.get(dir).push(p);
			}
			for (const [dir, list] of byDir) {
				if (dir === '') {
					items.push(...list.map(item));
					continue;
				}
				const index = list.find((p) => p.file === `${dir}/index`);
				const children = list.map(item);
				// 自動生成のページ(API リファレンス)を、同じフォルダの下へ足す。
				if (section.id === 'api') {
					const area = (api.csharp ?? []).find((a) => a.dir === dir);
					if (area)
						for (const category of area.categories ?? [])
							children.push(
								group(
									category.title,
									(category.types ?? []).map((t) => {
										const slug = t.slug ?? t.type.split('.').at(-1).replace(/<.*>/, '').replace(/([a-z0-9])([A-Z])/g, '$1-$2').replace(/([A-Z]+)([A-Z][a-z])/g, '$1-$2').toLowerCase();
										return generatedItem(`${section.dir}/${dir}/${category.id}/${slug}.md`);
									}),
								),
							);
					for (const page of api.pages ?? []) if (page.out.startsWith(`${dir}/`)) children.push(generatedItem(`${section.dir}/${page.out}.md`));
				}
				if (children.length === 1) items.push(children[0]);
				else items.push(group(index ? index.title : { ja: dir, en: dir }, children));
			}
		}
		sidebar.push(group(section.title, items, section.level !== 0 && section.level !== 1));
	}
	fs.writeFileSync(path.join(generatedDir, 'sidebar.json'), `${JSON.stringify(sidebar, null, '\t')}\n`);
	fs.writeFileSync(path.join(generatedDir, 'site.json'), `${JSON.stringify({ product: manifest.product, productVersion: manifest.productVersion, languages: manifest.languages }, null, '\t')}\n`);

	console.log(`サイト用に写しました: ページ ${written} 個、素材 ${assets} 個(base = ${base})。`);
	return 0;
}
