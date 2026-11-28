// 道具が使う場所の定義。絶対パスは持たず、このファイルの位置から決める。
import path from 'node:path';
import { fileURLToPath } from 'node:url';

export const toolsDir = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
export const docsDir = path.resolve(toolsDir, '..');
export const repoRoot = path.resolve(docsDir, '..');
export const siteDir = path.join(toolsDir, 'Site');
export const apiDir = path.join(toolsDir, 'ApiGenerator');
export const apiCachePath = path.join(toolsDir, '.cache', 'omni.json');
export const publicApiLockPath = path.join(apiDir, 'api', 'public-api.json');
export const publicApiPath = path.join(apiDir, 'public-api.yaml');
export const manifestPath = path.join(docsDir, 'docs.manifest.yaml');
export const glossaryPath = path.join(docsDir, 'glossary.yaml');

/** Windows の区切りを / にそろえる(記録と比較のため)。 */
export function posix(p) {
	return p.replace(/\\/g, '/');
}

/** リポジトリ直下からの相対パス(/ 区切り)。 */
export function repoRel(p) {
	return posix(path.relative(repoRoot, p));
}
