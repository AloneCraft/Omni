// Omni のドキュメントの閲覧サイト(Astro + Starlight)。
// 本文は ../../<言語>/ にあり、docs.mjs stage が src/content/docs へ写す。ここを直接は編集しない。
//   DOCS_BASE: 公開する場所のパス(既定は /)。例: /omni/docs/
//   DOCS_SITE: 公開する場所のホスト(既定は https://alonecraft.com)
import { unified } from '@astrojs/markdown-remark';
import starlight from '@astrojs/starlight';
import { defineConfig } from 'astro/config';
import rehypeKatex from 'rehype-katex';
import remarkMath from 'remark-math';
import sidebar from './src/generated/sidebar.json' with { type: 'json' };

const base = process.env.DOCS_BASE ?? '/';
const site = process.env.DOCS_SITE ?? 'https://alonecraft.com';

export default defineConfig({
	site,
	base,
	// 数式($…$ と $$…$$)を KaTeX で組むため、remark/rehype の処理系を使う。
	markdown: {
		processor: unified({ remarkPlugins: [remarkMath], rehypePlugins: [rehypeKatex] }),
	},
	integrations: [
		starlight({
			title: { ja: 'Omni ドキュメント', en: 'Omni Documentation' },
			defaultLocale: 'ja',
			locales: {
				ja: { label: '日本語', lang: 'ja' },
				en: { label: 'English', lang: 'en' },
			},
			customCss: ['katex/dist/katex.min.css', './src/styles/docs.css'],
			sidebar,
			tableOfContents: { minHeadingLevel: 2, maxHeadingLevel: 3 },
			pagination: true,
		}),
	],
});
