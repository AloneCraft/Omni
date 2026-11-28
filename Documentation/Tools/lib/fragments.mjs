// 手書きのページの中の「自動生成の部分」を入れ替える。
// 部分は <!-- BEGIN GENERATED:名前 … --> と <!-- END GENERATED:名前 --> で囲む。
export const FRAGMENT_NOTE = {
	ja: '自動生成。手で直さない',
	en: 'generated; do not edit',
};

function beginPattern(name) {
	return new RegExp(`<!-- BEGIN GENERATED:${name.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}(?: [^>]*)? -->`);
}

function endMarker(name) {
	return `<!-- END GENERATED:${name} -->`;
}

/** 部分を入れ替えた文を返す。印が無ければ末尾へ足す。 */
export function replaceFragment(text, name, content, lang = 'ja') {
	const begin = `<!-- BEGIN GENERATED:${name} (${FRAGMENT_NOTE[lang] ?? FRAGMENT_NOTE.ja}) -->`;
	const end = endMarker(name);
	const block = `${begin}\n${content.trim()}\n${end}`;
	const beginMatch = beginPattern(name).exec(text);
	if (!beginMatch) return `${text.trimEnd()}\n\n${block}\n`;
	const endIndex = text.indexOf(end, beginMatch.index);
	if (endIndex < 0) throw new Error(`自動生成の部分 ${name} の終わりの印がありません`);
	return text.slice(0, beginMatch.index) + block + text.slice(endIndex + end.length);
}

/** 部分の中身を返す。無ければ null。 */
export function readFragment(text, name) {
	const beginMatch = beginPattern(name).exec(text);
	if (!beginMatch) return null;
	const end = endMarker(name);
	const endIndex = text.indexOf(end, beginMatch.index);
	if (endIndex < 0) return null;
	return text.slice(beginMatch.index + beginMatch[0].length, endIndex).trim();
}

/** 自動生成の部分を取り除いた文(手書きの部分だけを比べるときに使う)。 */
export function stripFragments(text) {
	return text.replace(/<!-- BEGIN GENERATED:[^>]*-->[\s\S]*?<!-- END GENERATED:[^>]*-->/g, '');
}
