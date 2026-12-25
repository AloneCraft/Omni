// 文書の検証。
//   node Documentation/Tools/docs.mjs validate            検証する(エラーがあれば失敗)
//   node Documentation/Tools/docs.mjs validate --release   公開前の検証(準備中のページが残っていても失敗にする)
//   node Documentation/Tools/docs.mjs status               ページの状態を集計する
//
// 検証する項目(番号は DevelopmentDocs/Plans/0.1.0/UserDocumentation.md の「検証」の表と対応する):
//   V01 一覧(manifest)の形: id の重複、題、担当の区分、教材の参照
//   V02 根拠のファイル(sources)が存在する
//   V03 ページのファイルがある・余分なファイルが無い・id が一致する・id が重複しない
//   V04 状態: 準備中(stub)なのに本文がある/本文が無いのに準備中でない/検証済みに検証の記録が無い
//   V05 リンク切れ(ページ、見出し)と、画像・動画・操作できる図の参照切れ
//   V06 使われていない素材(Shared の下)、作成済みなのに無い教材
//   V07 存在しない API への参照(`型.メンバー` の形の短いコード)
//   V08 版数(Unity、URP)が正本のファイルと一致する
//   V09 C# のコード例の構文
//   V10 準備中のページの一覧(--release では失敗)
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { knownUnityVersions, knownUrpVersions, loadFacts } from '../lib/facts.mjs';
import { FEASIBILITY, MEDIA_KINDS, STATUSES, TIERS, loadManifest, pagePath } from '../lib/manifest.mjs';
import { codeBlocks, firstHeading, headings, inlineCode, isExternal, isStubBody, maskCode, references, splitFrontmatter } from '../lib/markdown.mjs';
import { apiDir, docsDir, posix, publicApiLockPath, repoRel, repoRoot, toolsDir } from '../lib/paths.mjs';

// Unity にも同じ名前の型があるので、単純名だけでは Omni の型と決められないもの。
const AMBIGUOUS_TYPE_NAMES = new Set(['Transform', 'Math', 'Vector3', 'Quaternion', 'Matrix3x3']);

// Unity の基底クラス(Object、Component、Behaviour、MonoBehaviour、ScriptableObject)から受け継ぐメンバー。
// 抽出は Omni のソースだけを見るので、これらは公開 API の写しに出ない。
const UNITY_INHERITED_MEMBERS = new Set([
	'enabled', 'isActiveAndEnabled', 'gameObject', 'transform', 'name', 'tag', 'hideFlags',
	'GetComponent', 'TryGetComponent', 'GetComponents', 'GetComponentInChildren', 'GetComponentInParent',
	'GetInstanceID', 'GetEntityId', 'ToString', 'StartCoroutine', 'StopCoroutine', 'Invoke', 'CompareTag',
]);

function* walk(dir) {
	if (!fs.existsSync(dir)) return;
	for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
		const p = path.join(dir, e.name);
		if (e.isDirectory()) yield* walk(p);
		else yield p;
	}
}

class Report {
	errors = [];
	warnings = [];
	error(code, where, message) {
		this.errors.push({ code, where, message });
	}
	warn(code, where, message) {
		this.warnings.push({ code, where, message });
	}
}

/** 全言語の全ページ(一覧にあるもの + 自動生成のもの)を読む。 */
export function loadPages(manifest) {
	const pages = [];
	for (const lang of manifest.languages) {
		const langDir = path.join(docsDir, lang);
		const known = new Map(manifest.pages.map((p) => [pagePath(lang, p), p]));
		for (const file of walk(langDir)) {
			if (!file.endsWith('.md')) continue;
			const rel = posix(path.relative(langDir, file));
			const isNote = rel.includes('/_notes/');
			const text = fs.readFileSync(file, 'utf8').replace(/\r\n/g, '\n');
			const { data, body } = splitFrontmatter(text);
			pages.push({ lang, file, rel, isNote, data, body, text, page: known.get(file) ?? null, generated: data.generated === true });
		}
	}
	return pages;
}

function checkManifest(manifest, report) {
	const ids = new Set();
	const rels = new Set();
	const usedMedia = new Set();
	for (const section of manifest.sections) {
		if (!section.pages?.some((p) => p.file === 'index')) report.error('V01', section.id, '章に index のページがありません');
		const groupIds = new Set((section.groups ?? []).map((g) => g.id));
		for (const page of section.pages ?? []) {
			const where = page.id ?? `${section.id}/?`;
			if (!page.id) report.error('V01', where, 'id がありません');
			if (ids.has(page.id)) report.error('V01', where, 'id が重複しています');
			ids.add(page.id);
			const rel = `${section.dir}/${page.file}`;
			if (rels.has(rel)) report.error('V01', where, `置き場所が重複しています: ${rel}`);
			rels.add(rel);
			for (const lang of manifest.languages) if (!page.title?.[lang]) report.error('V01', where, `title.${lang} がありません`);
			if (!TIERS.includes(page.tier)) report.error('V01', where, `tier が不正です: ${page.tier}`);
			if (!page.brief) report.error('V01', where, 'brief(何を書くか)がありません');
			if (!page.sources?.length) report.error('V01', where, 'sources(根拠のファイル)がありません');
			if (page.group && !groupIds.has(page.group)) report.error('V01', where, `group が章の groups にありません: ${page.group}`);
			if (page.feasibility && !FEASIBILITY.includes(page.feasibility)) report.error('V01', where, `feasibility が不正です: ${page.feasibility}`);
			for (const m of page.media ?? []) {
				usedMedia.add(m);
				if (!manifest.mediaById.has(m)) report.error('V01', where, `教材が media に定義されていません: ${m}`);
			}
			// V02: 根拠のファイル。別のリポジトリ(website:、document:)は再利用の元なので検査しない。
			for (const s of page.sources ?? []) {
				if (/^(website|document):/.test(s)) continue;
				if (!fs.existsSync(path.join(repoRoot, ...s.split('/')))) report.error('V02', where, `根拠のファイルがありません(移動か削除?): ${s}`);
			}
		}
	}
	const mediaIds = new Set();
	const mediaFiles = new Map();
	for (const m of manifest.media ?? []) {
		if (mediaIds.has(m.id)) report.error('V01', m.id, '教材の id が重複しています');
		mediaIds.add(m.id);
		if (!MEDIA_KINDS.includes(m.kind)) report.error('V01', m.id, `kind が不正です: ${m.kind}`);
		if (!TIERS.includes(m.tier)) report.error('V01', m.id, `tier が不正です: ${m.tier}`);
		if (!['planned', 'done'].includes(m.status)) report.error('V01', m.id, `status が不正です: ${m.status}`);
		if (!m.file?.startsWith('Shared/')) report.error('V01', m.id, 'file は Shared/ の下に置きます');
		if (!usedMedia.has(m.id)) report.warn('V01', m.id, 'どのページからも使われていない教材です');
		const exists = m.file && fs.existsSync(path.join(docsDir, ...m.file.split('/')));
		if (m.status === 'done' && !exists) report.error('V06', m.id, `作成済み(done)ですが、ファイルがありません: ${m.file}`);
		if (m.status === 'planned' && exists) report.warn('V06', m.id, `ファイルがあります。作り終えたら status を done にします: ${m.file}`);
		if (m.file) mediaFiles.set(m.file, m);
	}
	return { mediaFiles };
}

function checkFilesAndStatus(manifest, pages, report) {
	const seenIds = new Map();
	for (const lang of manifest.languages)
		for (const page of manifest.pages)
			if (!fs.existsSync(pagePath(lang, page))) report.error('V03', `${lang}/${page.rel}`, 'ページのファイルがありません(scaffold を実行する)');

	for (const p of pages) {
		const where = `${p.lang}/${p.rel}`;
		if (p.isNote) continue;
		if (!p.page && !p.generated) {
			report.error('V03', where, '一覧(manifest)に無いページです。一覧へ足すか、ファイルを消します');
			continue;
		}
		const id = p.data.id;
		if (!id) report.error('V03', where, 'frontmatter に id がありません');
		else {
			const key = `${p.lang}:${id}`;
			if (seenIds.has(key)) report.error('V03', where, `id が重複しています: ${id}(${seenIds.get(key)})`);
			seenIds.set(key, where);
		}
		if (p.generated) continue;
		if (id !== p.page.id) report.error('V03', where, `id が一覧と違います: ${id} ≠ ${p.page.id}`);
		if (firstHeading(p.body) !== p.page.title[p.lang]) report.error('V03', where, '1 行目の見出しが一覧の題と違います(scaffold を実行する)');

		// V04: 状態
		const status = p.data.status;
		if (!STATUSES.includes(status)) {
			report.error('V04', where, `status が不正です: ${status}`);
			continue;
		}
		const stubBody = isStubBody(p.body);
		if (status === 'stub' && !stubBody) report.error('V04', where, '本文があるのに status が stub です(書いたら draft にする)');
		if (status !== 'stub' && stubBody) report.error('V04', where, `本文が無いのに status が ${status} です(目次だけのページを完成扱いにしない)`);
		if (status !== 'stub' && /<!--\s*stub:/.test(p.body)) report.error('V04', where, '準備中の印(<!-- stub: … -->)が残っています');
		if (status === 'verified') {
			const v = p.data.verified;
			if (!v?.commit || !v?.date) report.error('V04', where, 'status が verified ですが、検証の記録(verified.commit と verified.date)がありません');
		}
		if (status !== 'stub' && !p.data.description) report.warn('V04', where, 'description(検索と一覧に出る 1 文)がありません');
	}
}

function checkReferences(manifest, pages, mediaFiles, report) {
	const usedShared = new Set();
	const anchorCache = new Map();
	const anchorsOf = (file) => {
		if (!anchorCache.has(file)) {
			const body = splitFrontmatter(fs.readFileSync(file, 'utf8').replace(/\r\n/g, '\n')).body;
			const set = new Set(headings(body).map((h) => h.slug));
			for (const m of body.matchAll(/<a\s+id="([^"]+)"/g)) set.add(m[1]);
			anchorCache.set(file, set);
		}
		return anchorCache.get(file);
	};

	for (const p of pages) {
		if (p.isNote) continue; // 説明文のリンク(doc: と api:)は、生成のときに検査する。
		const where = `${p.lang}/${p.rel}`;
		const langDir = path.join(docsDir, p.lang);
		for (const ref of references(p.body)) {
			const at = `${where}:${ref.line}`;
			if (/^(doc|api):/.test(ref.target)) {
				report.error('V05', at, `doc: と api: の形のリンクは説明文(_notes)だけで使えます。相対パスで書きます: ${ref.target}`);
				continue;
			}
			if (isExternal(ref.target) || ref.target.startsWith('mailto:')) continue;
			const [pathAndQuery, anchor] = ref.target.split('#');
			const rawPath = pathAndQuery.split('?')[0];
			if (rawPath === '') {
				if (anchor && !anchorsOf(p.file).has(decodeURIComponent(anchor))) report.warn('V05', at, `このページに無い見出しを指しています: #${anchor}`);
				continue;
			}
			if (rawPath.startsWith('/')) {
				report.error('V05', at, `絶対パスのリンクは使えません。相対パスで書きます: ${ref.target}`);
				continue;
			}
			const target = path.resolve(path.dirname(p.file), decodeURIComponent(rawPath));
			const targetRel = posix(path.relative(docsDir, target));
			if (targetRel.startsWith('..')) {
				report.error('V05', at, `Documentation の外を指しています(サイトから開けません): ${ref.target}`);
				continue;
			}
			if (!fs.existsSync(target)) {
				report.error('V05', at, `${ref.kind === 'link' ? 'リンク' : '素材'}の先がありません: ${ref.target}`);
				continue;
			}
			if (targetRel.startsWith('Shared/')) {
				usedShared.add(targetRel);
				continue;
			}
			if (!posix(path.relative(langDir, target)).startsWith('..')) {
				if (fs.statSync(target).isDirectory()) report.error('V05', at, `フォルダではなく、ページのファイル(.md)を指します: ${ref.target}`);
				else if (posix(target).includes('/_notes/')) report.error('V05', at, `説明文(_notes)はページではありません: ${ref.target}`);
				else if (anchor && target.endsWith('.md') && !anchorsOf(target).has(decodeURIComponent(anchor))) report.warn('V05', at, `リンク先に無い見出しを指しています: ${ref.target}`);
				continue;
			}
			report.error('V05', at, `別の言語のページか、文書の外のファイルを指しています: ${ref.target}`);
		}
	}

	// V06: 使われていない素材。操作できる図は、フォルダの index.html が使われていれば、同じフォルダのファイルも使用中とする。
	// 使われている図が <script src="…"> で読む共通の部品(figure-dock.js)も、使用中とする。
	const sharedDir = path.join(docsDir, 'Shared');
	for (const page of [...usedShared].filter((f) => f.startsWith('Shared/Interactive/') && f.endsWith('.html'))) {
		const html = fs.readFileSync(path.join(docsDir, page), 'utf8');
		for (const [, src] of html.matchAll(/<script src="([^":]+)"/g)) {
			const part = path.posix.join(path.posix.dirname(page), src);
			if (fs.existsSync(path.join(docsDir, part))) usedShared.add(part);
			else report.error('V05', page, `図が読む部品がありません: ${src}`);
		}
	}
	const usedDirs = new Set([...usedShared].filter((f) => f.startsWith('Shared/Interactive/')).map((f) => path.posix.dirname(f)));
	for (const file of walk(sharedDir)) {
		const rel = posix(path.relative(docsDir, file));
		if (path.basename(file) === '.gitkeep' || path.basename(file) === 'README.md') continue;
		if (rel.includes('/_src/')) continue; // 図を作るスクリプトなど、素材の元。サイトへは写さない。
		if (usedShared.has(rel) || [...usedDirs].some((d) => rel.startsWith(`${d}/`))) continue;
		if (rel.startsWith('Shared/CodeSamples/')) continue; // コード例はページへ写して使う(参照ではない)。
		const declared = mediaFiles.get(rel) ?? [...mediaFiles.values()].find((m) => m.kind === 'interactive' && rel.startsWith(`${path.posix.dirname(m.file)}/`));
		if (declared) report.warn('V06', rel, `一覧にある教材ですが、まだどのページからも参照されていません(${declared.id})`);
		else report.warn('V06', rel, '使われていない素材です(ページから参照するか、消します)');
	}
	// 一覧で「作成済み」の教材が、実際にページから参照されているか。
	for (const m of manifest.media ?? []) {
		if (m.status !== 'done') continue;
		const used = usedShared.has(m.file) || (m.kind === 'interactive' && [...usedShared].some((f) => f.startsWith(`${path.posix.dirname(m.file)}/`)));
		if (!used) report.warn('V06', m.id, `作成済みの教材が、どのページからも参照されていません: ${m.file}`);
	}
}

function checkApiReferences(pages, report) {
	if (!fs.existsSync(publicApiLockPath)) {
		report.warn('V07', 'public-api.json', '公開 API の写しがありません(docs.mjs api を実行する)。API の参照は検査していません');
		return;
	}
	const lock = JSON.parse(fs.readFileSync(publicApiLockPath, 'utf8'));
	const byFull = new Map(lock.types.map((t) => [t.fullName, t]));
	const bySimple = new Map();
	for (const t of lock.types) {
		const simple = t.name.replace(/<.*>/, '');
		if (!bySimple.has(simple)) bySimple.set(simple, []);
		bySimple.get(simple).push(t);
	}
	// メンバーか、入れ子の型(型の中で宣言した enum など)か、Unity から受け継ぐメンバーなら通す。
	const hasMember = (type, name) =>
		type.members.some((m) => m.name.replace(/<.*>/, '') === name) || byFull.has(`${type.fullName}.${name}`) || UNITY_INHERITED_MEMBERS.has(name);

	for (const p of pages) {
		if (p.generated) continue;
		const where = `${p.lang}/${p.rel}`;
		for (const c of inlineCode(p.body)) {
			// `型.メンバー`、`型.メンバー(...)`、`名前空間.型`、`名前空間.型.メンバー` の形だけを見る。
			const text = c.text.replace(/\(.*\)$/, '').replace(/<[^>]*>/g, '').trim();
			if (!/^[A-Z][\w]*(\.[A-Za-z_][\w]*)+$/.test(text)) continue;
			// ファイル名(Omni.png、Omni.Core.asmdef など)は型ではない。
			if (/\.(png|jpe?g|gif|webp|svg|webm|mp4|md|json|ya?ml|txt|unity|prefab|asset|mat|shader|hlsl|cginc|shadergraph|shadersubgraph|vfx|asmdef|asmref|cs|dll|tgz|zip|unitypackage|html|po|uss|uxml)$/i.test(text)) continue;
			const parts = text.split('.');
			if (parts[0] === 'Omni') {
				// 完全名: いちばん長く一致する型を探す。
				let found = null;
				let rest = [];
				for (let n = parts.length; n >= 2 && !found; n--) {
					found = byFull.get(parts.slice(0, n).join('.')) ?? null;
					rest = parts.slice(n);
				}
				if (!found) {
					// 名前空間だけ(Omni.Logical など)は型ではないので通す。
					const isNamespace = lock.types.some((t) => t.fullName.startsWith(`${text}.`));
					if (!isNamespace) report.error('V07', `${where}:${c.line}`, `公開 API に無い型です(内部の型か、名前の誤り): ${c.text}`);
				} else if (rest.length === 1 && !hasMember(found, rest[0])) {
					report.error('V07', `${where}:${c.line}`, `公開 API に無いメンバーです: ${c.text}`);
				}
				continue;
			}
			if (parts.length !== 2 || AMBIGUOUS_TYPE_NAMES.has(parts[0])) continue;
			const candidates = bySimple.get(parts[0]);
			if (!candidates) continue; // Omni の公開の型ではない(Unity の型など)。
			if (!candidates.some((t) => hasMember(t, parts[1]))) report.error('V07', `${where}:${c.line}`, `公開 API に無いメンバーです: ${c.text}`);
		}
	}
}

function checkVersions(manifest, pages, report) {
	const facts = loadFacts();
	const unity = knownUnityVersions(facts);
	const urp = knownUrpVersions(facts);
	// 過去の実測の記録に出る版など、一覧(manifest)で理由を付けて認めた版。
	for (const v of manifest.extraVersions?.unity ?? []) unity.add(v.version);
	for (const v of manifest.extraVersions?.urp ?? []) urp.add(v.version);
	for (const p of pages) {
		if (p.generated) continue;
		const where = `${p.lang}/${p.rel}`;
		p.body.split('\n').forEach((line, i) => {
			for (const m of line.matchAll(/\b[67]000\.\d+\.\d+[abf]\d+\b/g))
				if (!unity.has(m[0])) report.error('V08', `${where}:${i + 1}`, `Unity の版が正本のファイルにありません: ${m[0]}(知っている版: ${[...unity].join(', ')})`);
			for (const m of line.matchAll(/\bURP[ `]*(\d+\.\d+(?:\.\d+)?)/g))
				if (!urp.has(m[1])) report.error('V08', `${where}:${i + 1}`, `URP の版が正本のファイルにありません: ${m[1]}`);
		});
	}
	return facts;
}

function checkSamples(pages, report) {
	const samples = [];
	for (const p of pages) {
		if (p.generated) continue;
		for (const b of codeBlocks(p.body)) {
			if (!['csharp', 'cs', 'c#'].includes(b.lang)) continue;
			samples.push({ id: `${p.lang}/${p.rel}:${b.line}`, code: b.code });
		}
	}
	if (samples.length === 0) return { count: 0, checked: true };
	const dll = path.join(apiDir, 'Extract', 'bin', 'Release', 'net10.0', 'ApiExtract.dll');
	if (!fs.existsSync(dll)) {
		report.warn('V09', 'コード例', `C# のコード例 ${samples.length} 個の構文を検査していません(docs.mjs api を 1 回実行すると検査できます)`);
		return { count: samples.length, checked: false };
	}
	// 検査を同時に何本も動かしても互いに上書きしないよう、プロセスごとに別のファイルにする。
	const input = path.join(toolsDir, '.cache', `samples-${process.pid}.json`);
	fs.mkdirSync(path.dirname(input), { recursive: true });
	fs.writeFileSync(input, JSON.stringify(samples));
	const result = spawnSync('dotnet', [dll, '--check-samples', input], { encoding: 'utf8' });
	fs.rmSync(input, { force: true });
	if (result.error) {
		report.warn('V09', 'コード例', `dotnet を実行できないため、C# のコード例 ${samples.length} 個の構文を検査していません`);
		return { count: samples.length, checked: false };
	}
	for (const line of (result.stderr ?? '').split('\n')) {
		const m = /^(.+?:\d+): (.+)$/.exec(line.trim());
		if (m) report.error('V09', m[1], `C# のコード例に構文の誤りがあります: ${m[2]}`);
	}
	return { count: samples.length, checked: true };
}

export function summarize(manifest, pages) {
	const table = new Map(); // section -> lang -> status -> count
	const stubs = [];
	for (const p of pages) {
		if (!p.page || p.isNote) continue;
		const status = p.data.status ?? '?';
		const key = p.page.section.id;
		if (!table.has(key)) table.set(key, {});
		const row = table.get(key);
		row[p.lang] ??= {};
		row[p.lang][status] = (row[p.lang][status] ?? 0) + 1;
		if (status === 'stub') stubs.push(p);
	}
	return { table, stubs };
}

function printStatus(manifest, pages) {
	const { table, stubs } = summarize(manifest, pages);
	console.log('章                       言語  準備中  下書き  検証済み');
	for (const section of manifest.sections) {
		const row = table.get(section.id) ?? {};
		for (const lang of manifest.languages) {
			const c = row[lang] ?? {};
			console.log(`${section.dir.padEnd(24)} ${lang}    ${String(c.stub ?? 0).padStart(4)}    ${String(c.draft ?? 0).padStart(4)}      ${String(c.verified ?? 0).padStart(4)}`);
		}
	}
	const source = manifest.sourceLanguage;
	const byTier = {};
	for (const p of stubs.filter((s) => s.lang === source)) byTier[p.page.tier] = (byTier[p.page.tier] ?? 0) + 1;
	console.log(`\n準備中のページ(${source}): ${stubs.filter((s) => s.lang === source).length} 個。担当の区分ごと: ${TIERS.map((t) => `${t}=${byTier[t] ?? 0}`).join(' ')}`);
	const mediaPlanned = (manifest.media ?? []).filter((m) => m.status !== 'done');
	console.log(`未作成の教材: ${mediaPlanned.length} 個(全 ${(manifest.media ?? []).length} 個)`);
	return stubs;
}

export function status() {
	const manifest = loadManifest();
	printStatus(manifest, loadPages(manifest));
	return 0;
}

export function run(args) {
	const release = args.includes('--release');
	const manifest = loadManifest();
	const report = new Report();
	const { mediaFiles } = checkManifest(manifest, report);
	const pages = loadPages(manifest);
	checkFilesAndStatus(manifest, pages, report);
	checkReferences(manifest, pages, mediaFiles, report);
	checkApiReferences(pages, report);
	const facts = checkVersions(manifest, pages, report);
	if (!facts.releasedVersions.includes(manifest.productVersion) )
		report.error('V08', 'docs.manifest.yaml', `productVersion ${manifest.productVersion} の節が CHANGELOG.md にありません`);
	const samples = checkSamples(pages, report);

	const stubs = printStatus(manifest, pages);
	if (release) for (const p of stubs) report.error('V10', `${p.lang}/${p.rel}`, '準備中のページが残っています');

	// --pages id1,id2: 指定したページ(両方の言語)の指摘だけを出し、合否もそれだけで決める(分担して書くとき用)。
	const pagesArg = args.find((a) => a.startsWith('--pages='))?.slice('--pages='.length);
	let errors = report.errors;
	let warnings = report.warnings;
	if (pagesArg) {
		const rels = pagesArg
			.split(',')
			.map((id) => manifest.byId.get(id.trim()))
			.filter(Boolean)
			.flatMap((p) => manifest.languages.map((lang) => `${lang}/${p.rel}`));
		const mine = (x) => rels.some((r) => x.where === r || x.where.startsWith(`${r}:`));
		errors = errors.filter(mine);
		warnings = warnings.filter(mine);
		console.log(`\n(--pages: ${rels.length / manifest.languages.length} ページの指摘だけを出します)`);
	}
	const print = (list, label) => {
		const sorted = [...list].sort((a, b) => a.code.localeCompare(b.code) || a.where.localeCompare(b.where));
		for (const x of sorted) console.log(`${label} ${x.code} ${x.where}: ${x.message}`);
	};
	console.log('');
	print(warnings, '警告');
	print(errors, 'エラー');
	console.log(`\n検証: ページ ${pages.filter((p) => !p.isNote).length} 個、C# のコード例 ${samples.count} 個${samples.checked ? '' : '(未検査)'}。エラー ${errors.length} 件、警告 ${warnings.length} 件。`);
	return errors.length === 0 ? 0 : 1;
}
