#!/usr/bin/env node
// Omni の利用者向けドキュメントの道具の入口。
//   node Documentation/Tools/docs.mjs <命令> [オプション]
// 命令の一覧は help を参照。各命令は、失敗したら 0 以外で終わる。
import { spawnSync } from 'node:child_process';
import path from 'node:path';
import { siteDir, toolsDir } from './lib/paths.mjs';

const HELP = `使い方: node Documentation/Tools/docs.mjs <命令> [オプション]

  scaffold [--check]        manifest から全ページの骨格を作る・そろえる
  api [--check] [--no-extract]
                            ソースから API リファレンスを作る(--check は差分があれば失敗)
  fragments [--check]       手書きのページの中の自動生成の部分(対応表、変更履歴)を作る
  validate [--release]      文書を検証する(リンク、画像、API の参照、未完成のページなど)
  translation [--release]   日本語と英語の対応を検証する
  stamp <ページの id>...     英語のページへ「いまの日本語の版から訳した」印を付ける
  status                    ページの状態(準備中・下書き・検証済み)を集計する
  impact <git の範囲>        変更されたファイルを根拠にしているページを一覧する(例: impact HEAD~1..HEAD)
  stage                     サイト用に本文と素材を写す
  build                     サイトを組み立てる(stage を含む)
  serve [--port N]          組み立てたサイトを手元で見る
  export-site <フォルダ>     公開先のサイト(AloneCraft.github.io)の中へ、本文・素材・目次を書き出す(公開の準備)
  check [--release]         scaffold --check、api --check、fragments --check、validate、translation をまとめて実行する
`;

const [command, ...args] = process.argv.slice(2);

async function main() {
	switch (command) {
		case 'scaffold':
			return (await import('./Scaffold/scaffold.mjs')).run(args);
		case 'api':
			return (await import('./ApiGenerator/render.mjs')).run(args);
		case 'fragments':
			return (await import('./ApiGenerator/fragments.mjs')).run(args);
		case 'validate':
			return (await import('./DocumentationValidator/validate.mjs')).run(args);
		case 'translation':
			return (await import('./TranslationValidator/validate.mjs')).run(args);
		case 'stamp':
			return (await import('./TranslationValidator/validate.mjs')).stamp(args);
		case 'status':
			return (await import('./DocumentationValidator/validate.mjs')).status(args);
		case 'impact':
			return (await import('./DocumentationValidator/impact.mjs')).run(args);
		case 'stage':
			return (await import('./Site/stage.mjs')).run(args);
		case 'build': {
			const staged = await (await import('./Site/stage.mjs')).run(args);
			if (staged !== 0) return staged;
			return astro(['build']);
		}
		case 'serve':
			return (await import('./Site/serve.mjs')).run(args);
		case 'export-site':
			return (await import('./Site/export.mjs')).run(args);
		case 'check': {
			const release = args.includes('--release') ? ['--release'] : [];
			const steps = [
				['scaffold --check', async () => (await import('./Scaffold/scaffold.mjs')).run(['--check'])],
				['api --check', async () => (await import('./ApiGenerator/render.mjs')).run(['--check', ...args.filter((a) => a === '--no-extract')])],
				['fragments --check', async () => (await import('./ApiGenerator/fragments.mjs')).run(['--check'])],
				['validate', async () => (await import('./DocumentationValidator/validate.mjs')).run(release)],
				['translation', async () => (await import('./TranslationValidator/validate.mjs')).run(release)],
			];
			let failed = 0;
			for (const [name, step] of steps) {
				console.log(`\n── ${name} ──`);
				const code = await step();
				if (code !== 0) failed++;
			}
			console.log(failed === 0 ? '\nすべての検査に合格しました。' : `\n${failed} 個の検査が失敗しました。`);
			return failed === 0 ? 0 : 1;
		}
		case undefined:
		case 'help':
		case '--help':
			console.log(HELP);
			return 0;
		default:
			console.error(`不明な命令: ${command}\n\n${HELP}`);
			return 2;
	}
}

function astro(astroArgs) {
	const bin = path.join(toolsDir, 'node_modules', 'astro', 'bin', 'astro.mjs');
	const result = spawnSync(process.execPath, [bin, ...astroArgs], { cwd: siteDir, stdio: 'inherit' });
	return result.status ?? 1;
}

process.exitCode = await main();
