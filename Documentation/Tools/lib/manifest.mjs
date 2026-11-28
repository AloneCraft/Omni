// docs.manifest.yaml(全ページ・全教材の一覧)を読む。
import fs from 'node:fs';
import path from 'node:path';
import YAML from 'yaml';
import { docsDir, manifestPath } from './paths.mjs';

export const TIERS = ['S', 'A', 'B', 'C'];
export const STATUSES = ['stub', 'draft', 'verified'];
export const MEDIA_KINDS = ['svg', 'screenshot', 'gif', 'video', 'interactive', 'scene', 'code'];
export const FEASIBILITY = ['core', 'demo', 'experimental', 'verify', 'unsupported'];

/** ページの URL(サイト内の相対。前後の / なし)。index はフォルダの URL にする。 */
export function pageUrl(sectionSlug, file) {
	const segments = file.split('/').map((s) => s.toLowerCase());
	if (segments.at(-1) === 'index') segments.pop();
	return [sectionSlug, ...segments].filter(Boolean).join('/');
}

export function loadManifest() {
	const raw = YAML.parse(fs.readFileSync(manifestPath, 'utf8'));
	const pages = [];
	for (const section of raw.sections ?? []) {
		let order = 0;
		for (const page of section.pages ?? []) {
			pages.push({
				...page,
				section,
				order: order++,
				// dir が空の章(ホーム)は、言語のフォルダの直下に置く。
				rel: section.dir ? `${section.dir}/${page.file}.md` : `${page.file}.md`,
				url: pageUrl(section.slug, page.file),
			});
		}
	}
	const byId = new Map(pages.map((p) => [p.id, p]));
	const byRel = new Map(pages.map((p) => [p.rel, p]));
	const mediaById = new Map((raw.media ?? []).map((m) => [m.id, m]));
	return { ...raw, pages, byId, byRel, mediaById };
}

/** 言語ごとのページの実ファイルの場所。 */
export function pagePath(lang, page) {
	return path.join(docsDir, lang, ...page.rel.split('/'));
}
