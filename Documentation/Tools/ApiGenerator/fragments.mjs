// 手書きのページの中の、API 以外の自動生成の部分を作る。
//   compatibility-versions: 対応表の版の部分(ProjectVersion.txt、Packages/manifest.json、Packaging/packages.json、
//                           VersionedUrp~/Compatibility/*.json、UrpCompatibility.json から)
//   changelog:              変更履歴(リポジトリ直下の CHANGELOG.md から)
//   node Documentation/Tools/docs.mjs fragments [--check]
import fs from 'node:fs';
import YAML from 'yaml';
import { loadFacts, SHOWN_PACKAGES } from '../lib/facts.mjs';
import { replaceFragment } from '../lib/fragments.mjs';
import { loadManifest, pagePath } from '../lib/manifest.mjs';
import { glossaryPath, repoRel } from '../lib/paths.mjs';

const T = {
	ja: {
		dev: '開発と検証に使っている版',
		devNote: 'Omni をこの組み合わせで開発し、検証しています。',
		item: '項目',
		version: '版',
		minimum: 'パッケージが指定する最低の Unity',
		minimumNote: (v) => `\`${v}\` 以上の Unity へ導入できます。導入できることと、すべての機能が検証済みであることは別です。`,
		profiles: '同梱するシェーダー変換器',
		profilesNote: '変換器は、プロジェクトが解決した URP と関連パッケージの内容が一致する場合に使えます。「代表確認済み」は、Grass の検証用コピーで変換・復元と Direct3D 12 の代表描画を確認した状態です。全サンプルと Player の正式受入結果は別途確認します。',
		features: '変換の対象',
		verification: '代表描画',
		rendered: '確認済み',
		unverified: '記録なし',
		series: 'Unity と URP の系列(Unity 公式)',
		seriesNote: (d) => `Unity の版ごとに、対応する URP の系列が決まっています(${d} に確認)。`,
		source: '出典',
		observed: '手元で観測した組み合わせ(未対応の版を含む)',
		observedNote: '次は観測の記録で、対応を意味しません。',
		how: '観測の方法',
		optional: '(任意)',
	},
	en: {
		dev: 'Versions used for development and verification',
		devNote: 'Omni is developed and verified with this combination.',
		item: 'Item',
		version: 'Version',
		minimum: 'Minimum Unity version declared by the package',
		minimumNote: (v) => `The package can be installed into Unity \`${v}\` or newer. Being installable does not mean every feature is verified on that version.`,
		profiles: 'Bundled shader converters',
		profilesNote: 'A converter applies when the contents of the resolved URP and related packages match its requirements. “Verified” means conversion, restoration, and representative Direct3D 12 rendering were checked in the Grass test copy. Full corpus and Player acceptance are tracked separately.',
		features: 'Conversion targets',
		verification: 'Representative rendering',
		rendered: 'Verified',
		unverified: 'No record',
		series: 'Unity and URP series (from Unity)',
		seriesNote: (d) => `Each Unity version maps to a URP series (checked on ${d}).`,
		source: 'Source',
		observed: 'Combinations observed locally (including unsupported versions)',
		observedNote: 'These are observations only and do not imply support.',
		how: 'How it was observed',
		optional: '(optional)',
	},
};

function compatibilityVersions(facts, lang) {
	const t = T[lang];
	const out = [];
	out.push(`### ${t.dev}`, '', t.devNote, '', `| ${t.item} | ${t.version} |`, '| --- | --- |', `| Unity | \`${facts.unityDev}\` |`);
	for (const [id, label] of SHOWN_PACKAGES) {
		const version = facts.devPackages[id] ?? facts.profiles.flatMap((p) => p.dependencies ?? []).find((d) => d.name === id)?.version;
		if (!version) continue;
		const optional = !facts.coreDependencies.includes(id) && id !== 'com.unity.shadergraph' ? ` ${t.optional}` : '';
		out.push(`| ${label}${optional} | \`${version}\` |`);
	}
	out.push('', `### ${t.minimum}`, '', t.minimumNote(facts.unityMinimum), '');
	out.push(
		`### ${t.profiles}`, '', t.profilesNote, '',
		`| Unity | Universal RP | URP Config | Shader Graph | ${t.features} | ${t.verification} |`,
		'| --- | --- | --- | --- | --- | --- |',
	);
	const profiles = [...facts.profiles].sort((a, b) => a.profileId.localeCompare(b.profileId, 'en', { numeric: true }));
	for (const p of profiles) {
		const dep = (name) => p.dependencies?.find((d) => d.name === name)?.version ?? '';
		const configVersion = dep('com.unity.render-pipelines.universal-config');
		const verified = p.verification?.some((record) => record.status === 'rendered' && record.unityVersion === p.unityVersion);
		const features = (p.features ?? []).join(lang === 'ja' ? '、' : ', ');
		out.push(
			`| \`${p.unityVersion}\` | \`${dep('com.unity.render-pipelines.universal')}\` | ${configVersion ? `\`${configVersion}\`` : '—'} | \`${dep('com.unity.shadergraph')}\` | ${features} | ${verified ? t.rendered : t.unverified} |`,
		);
	}
	const c = facts.compatibility;
	out.push('', `### ${t.series}`, '', t.seriesNote(c.checkedOn), '', `| Unity | Universal RP | ${t.source} |`, '| --- | --- | --- |');
	for (const s of c.unityUrpSeries ?? []) out.push(`| ${s.unity} | ${s.urp} | <${s.source}> |`);
	if (c.localObservations?.length) {
		out.push('', `### ${t.observed}`, '', t.observedNote, '', `| Unity | Universal RP | ${t.how} |`, '| --- | --- | --- |');
		for (const o of c.localObservations) out.push(`| \`${o.unity}\` | \`${o.urp}\` | \`${o.source}\` |`);
	}
	return out.join('\n');
}

function changelog(facts) {
	// 先頭の題と前置き(リリースの手順の説明)は載せない。版ごとの節だけを写す。
	const start = facts.changelog.search(/^## /m);
	return start < 0 ? '' : facts.changelog.slice(start).trim();
}

const GLOSSARY = {
	ja: { categories: { omni: 'Omni の言葉', unity: 'Unity の言葉', rendering: '描画の言葉' }, term: '用語', other: '英語', meaning: '意味' },
	en: { categories: { omni: 'Omni terms', unity: 'Unity terms', rendering: 'Rendering terms' }, term: 'Term', other: 'Japanese', meaning: 'Meaning' },
};

function glossaryTerms(lang) {
	const t = GLOSSARY[lang];
	const other = lang === 'ja' ? 'en' : 'ja';
	const terms = YAML.parse(fs.readFileSync(glossaryPath, 'utf8')).terms ?? [];
	const out = [];
	for (const [category, title] of Object.entries(t.categories)) {
		const list = terms.filter((x) => x.category === category).sort((a, b) => a[lang].localeCompare(b[lang], lang));
		if (!list.length) continue;
		out.push(`### ${title}`, '', `| ${t.term} | ${t.other} | ${t.meaning} |`, '| --- | --- | --- |');
		for (const x of list) out.push(`| <a id="${x.id}"></a>**${x[lang]}** | ${x[other]} | ${x.definition[lang].replace(/\|/g, '\\|')} |`);
		out.push('');
	}
	return out.join('\n');
}

export function buildFragments() {
	const facts = loadFacts();
	const manifest = loadManifest();
	const result = [];
	for (const page of manifest.pages) {
		for (const name of page.generatedFragments ?? []) {
			for (const lang of manifest.languages) {
				let content;
				if (name === 'compatibility-versions') content = compatibilityVersions(facts, lang);
				else if (name === 'changelog') content = changelog(facts);
				else if (name === 'glossary-terms') content = glossaryTerms(lang);
				else throw new Error(`${page.id}: 不明な自動生成の部分: ${name}`);
				result.push({ lang, page, name, content });
			}
		}
	}
	return result;
}

export function run(args) {
	const check = args.includes('--check');
	const writes = new Map();
	for (const f of buildFragments()) {
		const file = pagePath(f.lang, f.page);
		if (!fs.existsSync(file)) {
			console.error(`エラー: ${repoRel(file)} がありません(先に scaffold を実行する)`);
			return 1;
		}
		const current = writes.get(file) ?? fs.readFileSync(file, 'utf8').replace(/\r\n/g, '\n');
		writes.set(file, replaceFragment(current, f.name, f.content, f.lang));
	}
	let changed = 0;
	for (const [file, content] of writes) {
		if (fs.readFileSync(file, 'utf8').replace(/\r\n/g, '\n') === content) continue;
		changed++;
		if (check) console.error(`差分: ${repoRel(file)}`);
		else fs.writeFileSync(file, content);
	}
	if (check && changed) {
		console.error('自動生成の部分が元のファイルと合っていません。node Documentation/Tools/docs.mjs fragments を実行してコミットしてください。');
		return 1;
	}
	console.log(check ? '自動生成の部分は元のファイルと一致しています。' : `自動生成の部分: ${changed} 個のページを更新しました。`);
	return 0;
}
