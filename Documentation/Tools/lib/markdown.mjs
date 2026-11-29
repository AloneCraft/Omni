// Markdown の最小限の読み書き(frontmatter、見出し、リンク)。サイトの処理系には依存しない。
import crypto from 'node:crypto';
import YAML from 'yaml';

const FRONTMATTER = /^---\r?\n([\s\S]*?)\r?\n---\r?\n?/;

/** frontmatter と本文に分ける。frontmatter が無ければ data は空。 */
export function splitFrontmatter(text) {
	const normalized = text.replace(/^﻿/, '');
	const match = FRONTMATTER.exec(normalized);
	if (!match) return { data: {}, body: normalized, hasFrontmatter: false };
	return {
		data: YAML.parse(match[1]) ?? {},
		body: normalized.slice(match[0].length),
		hasFrontmatter: true,
	};
}

export function joinFrontmatter(data, body) {
	const yaml = YAML.stringify(data, { lineWidth: 0 }).trimEnd();
	return `---\n${yaml}\n---\n${body.startsWith('\n') ? body.slice(1) : body}`;
}

/** 本文の最初の見出し(# 題)。無ければ null。 */
export function firstHeading(body) {
	for (const line of maskCode(body).split('\n')) {
		const m = /^#\s+(.+?)\s*$/.exec(line);
		if (m) return m[1];
		if (line.trim() !== '' && !line.startsWith('<!--')) return null;
	}
	return null;
}

/** 最初の見出し(# 題)を取り除いた本文。 */
export function withoutFirstHeading(body) {
	const lines = body.split('\n');
	const index = lines.findIndex((l) => /^#\s+/.test(l));
	if (index < 0) return body;
	lines.splice(index, 1);
	if (lines[index] !== undefined && lines[index].trim() === '') lines.splice(index, 1);
	return lines.join('\n');
}

/**
 * コード(``` の囲みと `…`)を同じ長さの空白へ置き換える。行の数と位置は変えない。
 * リンクや見出しを探すときに、コードの中の記号を拾わないため。
 */
export function maskCode(body) {
	const lines = body.split('\n');
	let fence = null;
	const out = [];
	for (const line of lines) {
		const m = /^(\s*)(`{3,}|~{3,})/.exec(line);
		if (fence) {
			if (m && m[2][0] === fence[0] && m[2].length >= fence.length) fence = null;
			out.push(' '.repeat(line.length));
			continue;
		}
		if (m) {
			fence = m[2];
			out.push(' '.repeat(line.length));
			continue;
		}
		out.push(line.replace(/`[^`\n]*`/g, (s) => ' '.repeat(s.length)));
	}
	return out.join('\n');
}

/** ``` の囲みのコードを順に返す({ lang, code, line })。 */
export function codeBlocks(body) {
	const lines = body.split('\n');
	const blocks = [];
	let current = null;
	lines.forEach((line, i) => {
		const m = /^(\s*)(`{3,}|~{3,})\s*([\w#+.-]*)/.exec(line);
		if (current) {
			if (m && m[2][0] === current.fence[0] && m[2].length >= current.fence.length && m[3] === '') {
				blocks.push({ lang: current.lang, code: current.lines.join('\n'), line: current.line });
				current = null;
			} else current.lines.push(line);
			return;
		}
		if (m) current = { fence: m[2], lang: m[3].toLowerCase(), lines: [], line: i + 1 };
	});
	return blocks;
}

/** `…` で囲んだ短いコードを返す({ text, line })。``` の囲みの中は除く。 */
export function inlineCode(body) {
	const result = [];
	let fence = null;
	body.split('\n').forEach((line, i) => {
		const m = /^(\s*)(`{3,}|~{3,})/.exec(line);
		if (fence) {
			if (m && m[2][0] === fence[0] && m[2].length >= fence.length) fence = null;
			return;
		}
		if (m) {
			fence = m[2];
			return;
		}
		for (const c of line.matchAll(/`([^`\n]+)`/g)) result.push({ text: c[1], line: i + 1 });
	});
	return result;
}

/** 見出しを順に返す({ depth, text, slug, line })。 */
export function headings(body) {
	const seen = new Map();
	const result = [];
	maskCode(body)
		.split('\n')
		.forEach((line, i) => {
			const m = /^(#{1,6})\s+(.+?)\s*#*\s*$/.exec(line);
			if (!m) return;
			// 見出しの文字はマスク前の行から取る(`code` を含む見出しのため)。
			const original = /^(#{1,6})\s+(.+?)\s*#*\s*$/.exec(body.split('\n')[i]);
			const text = (original ? original[2] : m[2]).replace(/`/g, '');
			let slug = slugify(text);
			const count = seen.get(slug) ?? 0;
			seen.set(slug, count + 1);
			if (count > 0) slug = `${slug}-${count}`;
			result.push({ depth: m[1].length, text, slug, line: i + 1 });
		});
	return result;
}

/** 見出しからアンカーを作る(github-slugger と同じ考え方: 小文字にし、記号を除き、空白を - にする)。 */
export function slugify(text) {
	return text
		.trim()
		.toLowerCase()
		.replace(/<[^>]+>/g, '')
		.replace(/[^\p{L}\p{M}\p{N}\p{Pc}\- ]/gu, '')
		.replace(/ /g, '-');
}

/**
 * 本文の参照を返す({ kind, target, line })。
 * kind: link([文](先))、image(![文](先))、html(<img|iframe|video|source|a の src/href>)。
 */
export function references(body) {
	const masked = maskCode(body);
	const result = [];
	masked.split('\n').forEach((line, i) => {
		for (const m of line.matchAll(/(!?)\[(?:[^\]\\]|\\.)*\]\(\s*<?([^)\s>]+)>?(?:\s+"[^"]*")?\s*\)/g)) {
			result.push({ kind: m[1] ? 'image' : 'link', target: m[2], line: i + 1 });
		}
		for (const m of line.matchAll(/<(img|iframe|video|source|a)\b[^>]*?\b(src|href|poster)\s*=\s*"([^"]+)"/gi)) {
			result.push({ kind: 'html', target: m[3], line: i + 1 });
		}
	});
	return result;
}

/**
 * 本文の参照の先を書き換える。fn(target, kind) が文字列を返したら、その値へ置き換える(null なら変えない)。
 * コード(``` の囲みと `…`)の中は変えない。
 */
export function rewriteReferences(body, fn) {
	let fence = null;
	return body
		.split('\n')
		.map((line) => {
			const m = /^(\s*)(`{3,}|~{3,})/.exec(line);
			if (fence) {
				if (m && m[2][0] === fence[0] && m[2].length >= fence.length) fence = null;
				return line;
			}
			if (m) {
				fence = m[2];
				return line;
			}
			// `…` の中は変えない。ただし、リンクの文字に `…` が入る行(例: [`PoseBake`(API)](x.md))の
			// リンクの先は書き換える。そのため、`…` を目印に置き換えてから書き換え、あとで戻す。
			const spans = [];
			const masked = line.replace(/`[^`\n]*`/g, (s) => `\u0000${spans.push(s) - 1}\u0000`);
			return masked
				.replace(/(!?\[(?:[^\]\\]|\\.)*\]\(\s*<?)([^)\s>]+)(>?(?:\s+"[^"]*")?\s*\))/g, (all, head, target, tail) => {
					const next = fn(target, head.startsWith('!') ? 'image' : 'link');
					return next == null ? all : `${head}${next}${tail}`;
				})
				.replace(/(<(?:img|iframe|video|source|a)\b[^>]*?\b(?:src|href|poster)\s*=\s*")([^"]+)(")/gi, (all, head, target, tail) => {
					const next = fn(target, 'html');
					return next == null ? all : `${head}${next}${tail}`;
				})
				.replace(/\u0000(\d+)\u0000/g, (_, i) => spans[Number(i)]);
		})
		.join('\n');
}

export function isExternal(target) {
	return /^(?:[a-z][a-z0-9+.-]*:|\/\/)/i.test(target);
}

/** 本文の指紋(翻訳が元の文に追いついているかを比べるために使う)。行末の空白と改行コードの違いは無視する。 */
export function contentHash(body) {
	const normalized = body
		.replace(/\r\n/g, '\n')
		.split('\n')
		.map((l) => l.trimEnd())
		.join('\n')
		.trim();
	return crypto.createHash('sha256').update(normalized, 'utf8').digest('hex').slice(0, 16);
}

/** 準備中のページかどうか(本文が見出しと印だけ)。 */
export function isStubBody(body) {
	const rest = withoutFirstHeading(body)
		.replace(/<!--[\s\S]*?-->/g, '')
		.trim();
	return rest.length === 0;
}
