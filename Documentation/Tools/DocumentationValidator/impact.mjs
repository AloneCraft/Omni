// 変更されたファイルを根拠(sources)にしているページを一覧する。
//   node Documentation/Tools/docs.mjs impact HEAD~1..HEAD    その範囲のコミットで変わったファイル
//   node Documentation/Tools/docs.mjs impact --staged        これからコミットするファイル
//   node Documentation/Tools/docs.mjs impact --working       作業中の変更(未コミット)
// 実装を変えたときに、直すべきページを見落とさないための道具。該当があっても失敗にはしない(--fail で失敗にする)。
import { spawnSync } from 'node:child_process';
import { loadManifest } from '../lib/manifest.mjs';
import { repoRoot } from '../lib/paths.mjs';

const API_SOURCES = ['Assets/Omni/Core/Runtime/', 'Assets/Omni/Core/Editor/', 'Assets/Omni/Core/Converter/', 'Assets/Omni/Core/RadialDiagnostics/'];

function changedFiles(args) {
	let gitArgs;
	if (args.includes('--staged')) gitArgs = ['diff', '--name-only', '--cached'];
	else if (args.includes('--working')) gitArgs = ['diff', '--name-only', 'HEAD'];
	else {
		const range = args.find((a) => !a.startsWith('--'));
		if (!range) return null;
		gitArgs = ['diff', '--name-only', range];
	}
	const result = spawnSync('git', ['-C', repoRoot, '-c', 'core.quotepath=false', ...gitArgs], { encoding: 'utf8' });
	if (result.status !== 0) throw new Error(result.stderr || 'git diff が失敗しました');
	return result.stdout.split('\n').map((l) => l.trim()).filter(Boolean);
}

export function run(args) {
	let files;
	try {
		files = changedFiles(args);
	} catch (e) {
		console.error(String(e.message ?? e));
		return 1;
	}
	if (files === null) {
		console.error('使い方: docs.mjs impact <git の範囲> | --staged | --working [--fail]');
		return 2;
	}
	const manifest = loadManifest();
	const hits = [];
	for (const page of manifest.pages) {
		const matched = new Set();
		for (const source of page.sources ?? []) {
			if (/^(website|document):/.test(source)) continue;
			for (const f of files) if (f === source || f.startsWith(`${source.replace(/\/$/, '')}/`)) matched.add(f);
		}
		if (matched.size) hits.push({ page, matched: [...matched] });
	}
	const docsChanged = new Set(files.filter((f) => f.startsWith('Documentation/')));
	const apiChanged = files.some((f) => API_SOURCES.some((p) => f.startsWith(p)) && /\.(cs|hlsl|shader)$/.test(f));

	console.log(`変更されたファイル: ${files.length} 個`);
	if (apiChanged) console.log('\n公開 API の元のソースが変わっています。node Documentation/Tools/docs.mjs api --check を実行してください。');
	let pending = 0;
	if (hits.length) {
		console.log('\n根拠のファイルが変わったページ(内容が今の実装と合っているかを確かめる):');
		for (const h of hits) {
			const touched = manifest.languages.filter((lang) => docsChanged.has(`Documentation/${lang}/${h.page.rel}`));
			const mark = touched.length === manifest.languages.length ? '更新済み' : touched.length ? `一部だけ更新(${touched.join(',')})` : '未更新';
			if (touched.length !== manifest.languages.length) pending++;
			console.log(`  [${mark}] ${h.page.id}  (${h.page.rel})`);
			for (const f of h.matched.slice(0, 5)) console.log(`      ← ${f}`);
			if (h.matched.length > 5) console.log(`      … ほか ${h.matched.length - 5} 個`);
		}
	} else console.log('\n根拠のファイルが変わったページはありません。');
	console.log(`\n確かめるページ: ${hits.length} 個(うち、同じ変更で文書を更新していないもの ${pending} 個)`);
	return args.includes('--fail') && pending > 0 ? 1 : 0;
}
