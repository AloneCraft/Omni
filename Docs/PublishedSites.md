# 公開先の台帳

どの内容を、どこへ、どう公開しているか。公開や差し替えをしたら、この表を同じ作業で直します。確かめた日付のない行は、確かめていません。

このリポジトリは公開です。アカウントの ID、メール、パスワード、トークンは書きません。

## 方針

- 利用者に見せる住所は **`alonecraft.com` だけ**にします。別の住所(`*.workers.dev`、`*.github.io`)は、利用者へ案内しません。
- 住所(URL)を変えません。配信元を替えるときも、同じ URL のまま替えます(DNS が Cloudflare にあるため、できます)。
- 同じ内容を複数の場所に置きません。置き場を替えたら、古い場所は転送だけにするか、消します。
- 配信元を GitHub Pages から Cloudflare へ替えるかは、**検討中**です(2026-11-29)。リポジトリを非公開にするとき、または容量や転送量の上限に近づいたときに、1 回で移します。それまでは動かしません。

## 名前の管理と配信元

| 役目 | どこ | 確かめた日 |
| --- | --- | --- |
| `alonecraft.com` の名前の管理(DNS) | Cloudflare(ネームサーバーは `max.ns.cloudflare.com`、`kayleigh.ns.cloudflare.com`) | 2026-11-29 |
| `alonecraft.com` の住所の向き先 | GitHub Pages の IP(`185.199.108.153` から `185.199.111.153` の 4 つ)。Cloudflare を通さない(応答の送り主が `GitHub.com`) | 2026-11-29 |
| 配信元(中身を置く場所) | GitHub Pages(下の表)。一部が Cloudflare Workers | 2026-11-29 |

## 公開の一覧

| 住所 | 内容 | 配信 | リポジトリ(ブランチ) | 公開の流れ | 状態 |
| --- | --- | --- | --- | --- | --- |
| `alonecraft.com/` | ブランドのトップ、Omni の製品ページ、AIGameEngine の Studio | GitHub Pages | `AloneCraft/AloneCraft.github.io`(`main`) | `.github/workflows/deploy.yml`(`main` への push で、組み立てて公開する) | 現役 |
| `alonecraft.com/ja/omni/docs/`、`/en/omni/docs/` | **Omni の文書(新)**。製品紹介、ユーザーガイド、技術仕様、API リファレンスなど。日英 436 ページ | 同上 | 同上。内容の正本は `AloneCraft/Omni` の `Documentation/` | Omni 側で `node Documentation/Tools/docs.mjs export-site <公開先>` を実行し、公開先で `npm run build` と `npm run check:links` を通して、`main` へ入れる(手順は `Documentation/README.md` の「公開」) | 現役。2026-11-29 に公開(公開先のコミット `eb8c177`)。ページは「下書き」の表示 |
| `alonecraft.com/ja/omni/docs/` の古い URL(`getting-started/*`、`concepts/*`、`guides/*`)と、`alonecraft.com/ja/omni/reference/*`、`/en/…` の同じ物 | 旧 Omni の文書と旧リファレンス | 同上 | 同上(`src/generated/omni-old-redirects.json`) | 同上 | 新しい文書のページへの転送だけ(158 件) |
| `alonecraft.com/Document/Omni/` | **旧入門リファレンス**。古い URL 944 件 | GitHub Pages(別のプロジェクトサイト) | `AloneCraft/Document`(`main`) | `.github/workflows/pages.yml`(`tools/make_redirects.py` が、`redirects.json` から転送ページを作る) | 新しい文書への転送だけ。2026-11-29 に差し替え(コミット `a530289`)。古い本文は、直前のコミット `d4dafcf` までの履歴に残る |
| `alonecraft.com/AIGameEngine/` | AIGameEngine の Web 版 Studio | GitHub Pages(`deploy.yml` が、`AloneCraft/AIGameEngine` の指定のコミットから組み立てる) | `AloneCraft/AloneCraft.github.io` | `deploy.yml` | 現役 |
| `alonecraft.com/Moon/` | Moon の WebGPU デモ(NASA LRO の高さと色のデータを、HTTP Range で取る) | GitHub Pages(別のプロジェクトサイト。`main` のルート) | `AloneCraft/Moon`(`main`) | Pages の旧方式(`main` から) | 公開済み(2026-10-19)。設計は [Plans/0.1.0/MoonDesign.md](Plans/0.1.0/MoonDesign.md) |
| `https://moon.kazuhiro-youtube.workers.dev/` | Moon のデモ | **Cloudflare Workers**(アプリ名 `moon`) | `AloneCraft/Moon` と結び付いている | 手動で展開(Cloudflare の画面の表示) | 応答を確かめた(2026-11-29)。目的は確かめていない。`alonecraft.com/Moon/` と二重になっている |
| `alonecraft.github.io/omni-streaming-spike-test/` | ストリーミングの試験(Range の取得を測った) | GitHub Pages | `AloneCraft/omni-streaming-spike-test` | — | **無い**。リポジトリが存在せず、公開も 404(2026-11-29 に確かめた)。経緯は [Plans/History/StreamingSpike.md](Plans/History/StreamingSpike.md) |

## 公開や差し替えをしたときの手順

1. 内容を直したリポジトリで、検査を通します。文書なら `node Documentation/Tools/docs.mjs check --release` と `api --strict` です。
2. 公開先のブランチで、組み立てとリンク検査が通ることを確かめてから、`main` へ入れます。公開先の組み立ては、`main` 以外のブランチなら公開しません(試すには `gh workflow run deploy.yml --ref <ブランチ>`)。
3. 公開サイトで、ページ、古い URL の転送、素材を確かめます。
4. この台帳の該当の行(状態、日付、コミット)を直して、コミットします。
5. 古い場所を残さないようにします。置き場を替えたなら、古い場所は転送だけにするか、消します。

## 片付けの候補(未実施)

- `AloneCraft/Document` は、転送だけの中身です。消すと、`alonecraft.com/Document/…` の古い URL 944 件が、見つからない(404)になります。リポジトリの削除は、元に戻せません。
- Cloudflare Workers の `moon` は、`alonecraft.com/Moon/` と二重です。試験用なら、消すか、外から見えないようにします。
