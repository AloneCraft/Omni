// docs.manifest.yaml から、全言語の全ページの骨格を作る・そろえる。
// - 無いページは「準備中(stub)」として作る。
// - あるページは、frontmatter の id と、1 行目の見出し(# 題)を manifest に合わせる(本文は変えない)。
// --check を付けると書き換えず、ずれがあれば失敗する。
import fs from 'node:fs';
import path from 'node:path';
import { loadManifest, pagePath } from '../lib/manifest.mjs';
import { docsDir, repoRel } from '../lib/paths.mjs';
import { firstHeading, joinFrontmatter, splitFrontmatter } from '../lib/markdown.mjs';

const STUB_NOTE = {
	ja: '<!-- stub: このページは準備中です。書くときはこの行を消し、frontmatter の status を draft にします(Documentation/README.md の「ページを書く」)。 -->',
	en: '<!-- stub: This page is not written yet. To write it, remove this line and set status to draft in the frontmatter (see "Writing a page" in Documentation/README.md). -->',
};

const SHARED_DIRS = ['Images', 'Diagrams', 'Animations', 'Videos', 'Interactive', 'CodeSamples'];

export function scaffold({ check = false } = {}) {
	const manifest = loadManifest();
	const changes = [];

	for (const dir of SHARED_DIRS) {
		const full = path.join(docsDir, 'Shared', dir);
		if (!fs.existsSync(full)) {
			changes.push(`作成: ${repoRel(full)}/`);
			if (!check) {
				fs.mkdirSync(full, { recursive: true });
				fs.writeFileSync(path.join(full, '.gitkeep'), '');
			}
		}
	}

	for (const lang of manifest.languages) {
		for (const page of manifest.pages) {
			const file = pagePath(lang, page);
			const title = page.title?.[lang];
			if (!title) throw new Error(`${page.id}: title.${lang} がありません`);

			if (!fs.existsSync(file)) {
				changes.push(`作成: ${repoRel(file)}`);
				if (!check) {
					fs.mkdirSync(path.dirname(file), { recursive: true });
					fs.writeFileSync(file, joinFrontmatter({ id: page.id, status: 'stub' }, `# ${title}\n\n${STUB_NOTE[lang]}\n`));
				}
				continue;
			}

			const original = fs.readFileSync(file, 'utf8');
			const { data, body } = splitFrontmatter(original);
			let nextBody = body;
			const nextData = { ...data };
			if (nextData.id !== page.id) nextData.id = page.id;
			if (!nextData.status) nextData.status = 'stub';

			const heading = firstHeading(body);
			if (heading === null) nextBody = `# ${title}\n\n${body.replace(/^\n+/, '')}`;
			else if (heading !== title) nextBody = body.replace(/^#\s+.*$/m, `# ${title}`);

			// 直すのは id、status(無いとき)、見出しだけ。frontmatter の書き方の違い(引用符など)は差分にしない。
			if (data.id === page.id && data.status && heading === title) continue;
			// id と status を先頭に置く(差分を読みやすくするため)。
			const ordered = { id: nextData.id, status: nextData.status };
			for (const [k, v] of Object.entries(nextData)) if (!(k in ordered)) ordered[k] = v;
			changes.push(`更新(id・見出し): ${repoRel(file)}`);
			if (!check) fs.writeFileSync(file, joinFrontmatter(ordered, nextBody));
		}
	}
	return changes;
}

export function run(args) {
	const check = args.includes('--check');
	const changes = scaffold({ check });
	for (const c of changes) console.log(c);
	if (check && changes.length > 0) {
		console.error(`骨格が manifest とずれています(${changes.length} 件)。node Documentation/Tools/docs.mjs scaffold を実行してください。`);
		return 1;
	}
	console.log(check ? '骨格は manifest と一致しています。' : `骨格: ${changes.length} 件を作成・更新しました。`);
	return 0;
}
