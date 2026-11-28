// 日本語(元の言語)と英語(翻訳)の対応の検証。
//   node Documentation/Tools/docs.mjs translation            検証する
//   node Documentation/Tools/docs.mjs translation --release   公開前の検証(未翻訳と古い翻訳も失敗にする)
//   node Documentation/Tools/docs.mjs stamp <id>...           英語のページへ「いまの日本語の版から訳した」印を付ける
//   node Documentation/Tools/docs.mjs stamp --all             訳してあるすべてのページへ印を付ける(内容を確かめた後だけ使う)
//
// 検証する項目:
//   T01 ページの欠落(片方の言語にしか無い)
//   T02 未翻訳(日本語は書いてあるのに、英語が準備中)
//   T03 古い翻訳(日本語が、訳したときから変わっている)。英語の frontmatter の translationOf に、訳した元の指紋を持つ
//   T04 状態の逆転(日本語が準備中なのに、英語が書いてある)
//   T05 構成の不一致(見出しの並び、コード例、図と表の数、リンク先)
//   T06 API の説明文(_notes)の欠落と、メンバーの見出しの不一致
//   T07 用語(glossary.yaml の avoid にある言い方を使っている)
import fs from 'node:fs';
import path from 'node:path';
import YAML from 'yaml';
import { stripFragments } from '../lib/fragments.mjs';
import { loadManifest, pagePath } from '../lib/manifest.mjs';
import { codeBlocks, contentHash, headings, isStubBody, joinFrontmatter, maskCode, references, splitFrontmatter, withoutFirstHeading } from '../lib/markdown.mjs';
import { docsDir, glossaryPath, repoRel } from '../lib/paths.mjs';

function read(file) {
	const text = fs.readFileSync(file, 'utf8').replace(/\r\n/g, '\n');
	return { text, ...splitFrontmatter(text) };
}

/** 元の言語の本文の指紋。題(一覧から作る)と自動生成の部分は含めない。 */
export function sourceHash(body) {
	return contentHash(stripFragments(withoutFirstHeading(body)));
}

// コード例は、注釈(コメント)の言葉だけが言語で違ってよい。
function codeSignature(code) {
	return code
		.replace(/\/\*[\s\S]*?\*\//g, '')
		.replace(/\/\/.*$/gm, '')
		.replace(/^\s*#(?!\s*(pragma|define|include|if|ifdef|ifndef|else|elif|endif)\b).*$/gm, '')
		.replace(/\s+/g, ' ')
		.trim();
}

function structure(body) {
	const clean = stripFragments(body);
	const masked = maskCode(clean);
	return {
		headings: headings(clean).map((h) => h.depth),
		// プログラムのコードは注釈以外の中身を比べる。text など言葉で書いた図は、言語ごとに違ってよいので種類だけを比べる。
		code: codeBlocks(clean).map((b) => (['', 'text', 'txt', 'plain', 'plaintext'].includes(b.lang) ? `${b.lang}:(言葉)` : `${b.lang}:${codeSignature(b.code)}`)),
		// 見出しのアンカー(# の後ろ)は言語ごとに違ってよいので、ページの部分だけを比べる。
		// アンカーが実在するかは validate の V05 が確かめる。
		refs: references(clean).map((r) => r.target.split('#')[0] || '#').sort(),
		tables: (masked.match(/^\|\s*:?-{3,}/gm) ?? []).length,
		math: (masked.match(/\$\$/g) ?? []).length,
	};
}

function compareStructure(ja, en) {
	const problems = [];
	if (ja.headings.join(',') !== en.headings.join(',')) problems.push(`見出しの並びが違います(日本語 ${ja.headings.length} 個、英語 ${en.headings.length} 個)`);
	if (ja.code.length !== en.code.length) problems.push(`コード例の数が違います(日本語 ${ja.code.length}、英語 ${en.code.length})`);
	else ja.code.forEach((c, i) => c !== en.code[i] && problems.push(`${i + 1} 番目のコード例の中身が違います(違ってよいのは注釈だけ)`));
	if (ja.refs.join('\n') !== en.refs.join('\n')) {
		const missing = ja.refs.filter((r) => !en.refs.includes(r));
		const extra = en.refs.filter((r) => !ja.refs.includes(r));
		problems.push(`リンク・素材の先が違います(英語に無い: ${missing.slice(0, 3).join(', ') || 'なし'}、英語だけにある: ${extra.slice(0, 3).join(', ') || 'なし'})`);
	}
	if (ja.tables !== en.tables) problems.push(`表の数が違います(日本語 ${ja.tables}、英語 ${en.tables})`);
	if (ja.math !== en.math) problems.push('数式の数が違います');
	return problems;
}

export function run(args) {
	const release = args.includes('--release');
	const manifest = loadManifest();
	const source = manifest.sourceLanguage;
	const targets = manifest.languages.filter((l) => l !== source);
	const errors = [];
	const warnings = [];
	const soft = (code, where, message) => (release ? errors : warnings).push({ code, where, message });
	const hard = (code, where, message) => errors.push({ code, where, message });
	const counts = { translated: 0, untranslated: 0, stale: 0, bothStub: 0 };

	const glossary = fs.existsSync(glossaryPath) ? (YAML.parse(fs.readFileSync(glossaryPath, 'utf8')).terms ?? []) : [];

	for (const target of targets) {
		for (const page of manifest.pages) {
			const where = `${target}/${page.rel}`;
			const srcFile = pagePath(source, page);
			const dstFile = pagePath(target, page);
			if (!fs.existsSync(srcFile) || !fs.existsSync(dstFile)) {
				hard('T01', where, `ページが片方の言語にしかありません(${fs.existsSync(srcFile) ? target : source} に無い)`);
				continue;
			}
			const src = read(srcFile);
			const dst = read(dstFile);
			const srcStub = isStubBody(src.body);
			const dstStub = isStubBody(dst.body);
			if (srcStub && dstStub) {
				counts.bothStub++;
				continue;
			}
			if (srcStub && !dstStub) {
				hard('T04', where, `${source} が準備中なのに、${target} に本文があります(元の言語を先に書く)`);
				continue;
			}
			if (!srcStub && dstStub) {
				counts.untranslated++;
				soft('T02', where, '未翻訳です');
				continue;
			}
			counts.translated++;
			const expected = sourceHash(src.body);
			if (!dst.data.translationOf) hard('T03', where, `訳した元の印(translationOf)がありません。内容を確かめてから docs.mjs stamp ${page.id} を実行します`);
			else if (dst.data.translationOf !== expected) {
				counts.stale++;
				soft('T03', where, `${source} が、訳したときから変わっています。訳を直してから docs.mjs stamp ${page.id} を実行します`);
			}
			for (const problem of compareStructure(structure(src.body), structure(dst.body))) hard('T05', where, problem);

			// T07: 用語。使わないと決めた言い方が本文にあれば警告する(コードの中は見ない)。
			for (const [lang, doc] of [[source, src], [target, dst]]) {
				const text = maskCode(doc.body).toLowerCase();
				for (const term of glossary)
					for (const bad of term.avoid?.[lang] ?? [])
						if (text.includes(bad.toLowerCase())) warnings.push({ code: 'T07', where: `${lang}/${page.rel}`, message: `用語集で使わないと決めた言い方があります: 「${bad}」→「${term[lang]}」` });
			}
		}

		// T06: API の説明文
		const srcNotes = path.join(docsDir, source, 'APIReference', '_notes');
		const dstNotes = path.join(docsDir, target, 'APIReference', '_notes');
		const list = (dir) => (fs.existsSync(dir) ? fs.readdirSync(dir).filter((f) => f.endsWith('.md')) : []);
		const members = (file) => [...read(file).body.matchAll(/^### (.+)$/gm)].map((m) => m[1].trim()).sort();
		for (const f of list(srcNotes)) {
			const where = `${target}/APIReference/_notes/${f}`;
			if (!fs.existsSync(path.join(dstNotes, f))) {
				soft('T06', where, 'API の説明文が未翻訳です');
				continue;
			}
			const a = members(path.join(srcNotes, f));
			const b = members(path.join(dstNotes, f));
			const missing = a.filter((x) => !b.includes(x));
			const extra = b.filter((x) => !a.includes(x));
			if (missing.length) soft('T06', where, `説明の無いメンバーがあります(${source} にはある): ${missing.slice(0, 5).join(', ')}${missing.length > 5 ? ' …' : ''}`);
			if (extra.length) hard('T06', where, `${source} に無いメンバーの説明があります: ${extra.slice(0, 5).join(', ')}`);
		}
		for (const f of list(dstNotes)) if (!fs.existsSync(path.join(srcNotes, f))) hard('T06', `${target}/APIReference/_notes/${f}`, `${source} に無い説明文です`);
	}

	const print = (list, label) => {
		for (const x of [...list].sort((a, b) => a.code.localeCompare(b.code) || a.where.localeCompare(b.where))) console.log(`${label} ${x.code} ${x.where}: ${x.message}`);
	};
	print(warnings, '警告');
	print(errors, 'エラー');
	console.log(
		`\n翻訳: 訳済み ${counts.translated}(うち古い ${counts.stale})、未翻訳 ${counts.untranslated}、両方とも準備中 ${counts.bothStub}。エラー ${errors.length} 件、警告 ${warnings.length} 件。`,
	);
	return errors.length === 0 ? 0 : 1;
}

export function stamp(args) {
	const manifest = loadManifest();
	const source = manifest.sourceLanguage;
	const targets = manifest.languages.filter((l) => l !== source);
	const all = args.includes('--all');
	const ids = args.filter((a) => !a.startsWith('--'));
	if (!all && ids.length === 0) {
		console.error('使い方: docs.mjs stamp <ページの id>... | --all');
		return 2;
	}
	let count = 0;
	for (const page of manifest.pages) {
		if (!all && !ids.includes(page.id)) continue;
		const src = read(pagePath(source, page));
		for (const target of targets) {
			const file = pagePath(target, page);
			const dst = read(file);
			if (isStubBody(dst.body)) {
				if (!all) console.error(`${target}/${page.rel}: 準備中のページには印を付けません`);
				continue;
			}
			const hash = sourceHash(src.body);
			if (dst.data.translationOf === hash) continue;
			fs.writeFileSync(file, joinFrontmatter({ ...dst.data, translationOf: hash }, dst.body));
			console.log(`印を付けた: ${repoRel(file)}`);
			count++;
		}
	}
	const unknown = ids.filter((id) => !manifest.byId.has(id));
	for (const id of unknown) console.error(`一覧に無い id です: ${id}`);
	console.log(`${count} 個のページへ印を付けました。`);
	return unknown.length ? 1 : 0;
}
