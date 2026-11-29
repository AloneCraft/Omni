// 文書を、別の Astro + Starlight のサイト(公開先)の中へ書き出す。
//   node Documentation/Tools/docs.mjs export-site <公開先のフォルダ>
// 公開先の構成(AloneCraft.github.io)を前提にする。
//   ページ  → <公開先>/src/content/docs/<言語>/omni/docs/**
//   素材    → <公開先>/public/omni/docs/shared/**
//   目次    → <公開先>/src/generated/omni-docs-sidebar.json
//   見た目  → <公開先>/src/styles/omni-docs.css
// 書き出す前に、公開先の src/content/docs/<言語>/omni/docs と public/omni/docs を消して作り直す(手で直さない)。
// 公開先の astro.config.mjs(目次・数式の設定)と、古い URL の転送は、公開先の側で持つ。
import fs from 'node:fs';
import path from 'node:path';
import { siteDir } from '../lib/paths.mjs';
import { run as stage } from './stage.mjs';

const PREFIX = 'omni/docs';

function copyDir(from, to) {
	fs.mkdirSync(to, { recursive: true });
	for (const e of fs.readdirSync(from, { withFileTypes: true })) {
		const a = path.join(from, e.name), b = path.join(to, e.name);
		if (e.isDirectory()) copyDir(a, b);
		else fs.copyFileSync(a, b);
	}
}

export function run(args) {
	const target = args[0];
	if (!target || !fs.existsSync(path.join(target, 'astro.config.mjs'))) {
		console.error('使い方: docs.mjs export-site <公開先のフォルダ>(astro.config.mjs があるフォルダ)');
		return 2;
	}
	process.env.DOCS_BASE = '/';
	process.env.DOCS_PREFIX = PREFIX;
	process.env.DOCS_HIDE_DRAFT = '1'; // 公開サイトには、下書きの札を出さない(元のファイルの status は変えない)
	const code = stage();
	if (code !== 0) return code;

	const contentRoot = path.join(siteDir, 'src', 'content', 'docs');
	for (const lang of ['ja', 'en']) {
		const dest = path.join(target, 'src', 'content', 'docs', lang, ...PREFIX.split('/'));
		fs.rmSync(dest, { recursive: true, force: true });
		copyDir(path.join(contentRoot, lang, ...PREFIX.split('/')), dest);
	}
	const sharedDest = path.join(target, 'public', ...PREFIX.split('/'), 'shared');
	fs.rmSync(sharedDest, { recursive: true, force: true });
	copyDir(path.join(siteDir, 'public', ...PREFIX.split('/'), 'shared'), sharedDest);

	fs.mkdirSync(path.join(target, 'src', 'generated'), { recursive: true });
	fs.copyFileSync(path.join(siteDir, 'src', 'generated', 'sidebar.json'), path.join(target, 'src', 'generated', 'omni-docs-sidebar.json'));
	fs.copyFileSync(path.join(siteDir, 'src', 'styles', 'docs.css'), path.join(target, 'src', 'styles', 'omni-docs.css'));
	console.log(`書き出しました: ${target}`);
	return 0;
}
