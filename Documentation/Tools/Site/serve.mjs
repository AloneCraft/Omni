// 組み立てたサイト(Site/dist)を手元で見るための小さなサーバー。インターネットは要らない。
//   node Documentation/Tools/docs.mjs serve [--port 4321]
// DOCS_BASE を付けて組み立てた場合は、同じ DOCS_BASE を付けて起動する。
import fs from 'node:fs';
import http from 'node:http';
import path from 'node:path';
import { siteDir } from '../lib/paths.mjs';

const TYPES = {
	'.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.mjs': 'text/javascript; charset=utf-8',
	'.css': 'text/css; charset=utf-8', '.json': 'application/json; charset=utf-8', '.svg': 'image/svg+xml',
	'.png': 'image/png', '.jpg': 'image/jpeg', '.jpeg': 'image/jpeg', '.webp': 'image/webp', '.gif': 'image/gif',
	'.webm': 'video/webm', '.mp4': 'video/mp4', '.woff2': 'font/woff2', '.woff': 'font/woff', '.ttf': 'font/ttf',
	'.wasm': 'application/wasm', '.xml': 'application/xml', '.txt': 'text/plain; charset=utf-8', '.ico': 'image/x-icon',
	'.pf_meta': 'application/octet-stream', '.pf_index': 'application/octet-stream', '.pf_fragment': 'application/octet-stream', '.pagefind': 'application/octet-stream',
};

export function run(args) {
	const dist = path.join(siteDir, 'dist');
	if (!fs.existsSync(dist)) {
		console.error('組み立てた結果がありません。先に node Documentation/Tools/docs.mjs build を実行してください。');
		return 1;
	}
	const portIndex = args.indexOf('--port');
	const port = portIndex >= 0 ? Number(args[portIndex + 1]) : 4321;
	const base = (process.env.DOCS_BASE ?? '/').replace(/\/?$/, '/');

	const server = http.createServer((req, res) => {
		let pathname = decodeURIComponent(new URL(req.url, 'http://localhost').pathname);
		if (!pathname.startsWith(base)) {
			res.writeHead(302, { Location: base });
			res.end();
			return;
		}
		let file = path.join(dist, pathname.slice(base.length));
		// dist の外へ出るパスは受け付けない。
		if (!path.resolve(file).startsWith(path.resolve(dist))) {
			res.writeHead(403);
			res.end();
			return;
		}
		if (fs.existsSync(file) && fs.statSync(file).isDirectory()) file = path.join(file, 'index.html');
		if (!fs.existsSync(file)) {
			const notFound = path.join(dist, '404.html');
			res.writeHead(404, { 'Content-Type': TYPES['.html'] });
			res.end(fs.existsSync(notFound) ? fs.readFileSync(notFound) : 'Not found');
			return;
		}
		res.writeHead(200, { 'Content-Type': TYPES[path.extname(file).toLowerCase()] ?? 'application/octet-stream' });
		fs.createReadStream(file).pipe(res);
	});
	server.listen(port, '127.0.0.1', () => console.log(`http://localhost:${port}${base} で見られます(止めるには Ctrl+C)。`));
	return new Promise(() => {});
}
