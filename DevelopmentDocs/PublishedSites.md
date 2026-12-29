# 公開先の台帳

どの内容を、どこへ、どう公開しているか。公開や差し替えをしたら、この表を同じ作業で直します。確かめた日付のない行は、確かめていません。

このリポジトリは公開です。アカウントの ID、メール、パスワード、トークンは書きません。

## 方針

- 利用者に見せる住所は **`alonecraft.com` だけ**にします。別の住所(`*.workers.dev`、`*.github.io`)は、利用者へ案内しません。
- 住所(URL)を変えません。配信元を替えるときも、同じ URL のまま替えます(DNS が Cloudflare にあるため、できます)。
- 説明書、デモ、製品ページなどの**配信は Cloudflare に一本化**しています(2026-11-29)。ソースコードのリポジトリは GitHub に置きます(配信とは別です)。
- 同じ内容を複数の場所に置きません。置き場を替えたら、古い場所は転送だけにするか、消します。
- 公開先の画面には、文書の「下書き」の札を出しません(`status: draft` は、元のファイルに残します)。

## 名前の管理と配信元

| 役目 | どこ | 確かめた日 |
| --- | --- | --- |
| `alonecraft.com` の名前の管理(DNS) | Cloudflare(ネームサーバーは `max.ns.cloudflare.com`、`kayleigh.ns.cloudflare.com`) | 2026-11-29 |
| `alonecraft.com` の住所の向き先 | Cloudflare Workers(独自ドメイン)。応答の送り主は `cloudflare` | 2026-11-29 |
| 配信元(中身を置く場所) | Cloudflare Workers の静的アセット(アプリ名 `alonecraft-site`)。公開は、`AloneCraft/AloneCraft.github.io` の `main` への push で動く | 2026-11-29 |

資格情報(Cloudflare の API トークンとアカウント ID)は、`AloneCraft/AloneCraft.github.io` の Actions Secrets(`CLOUDFLARE_API_TOKEN`、`CLOUDFLARE_ACCOUNT_ID`)に入っています。値は、ここにも、どこにも書きません。

## 公開の一覧

すべて同じ Worker(`alonecraft-site`)が配信します。組み立ては `AloneCraft/AloneCraft.github.io` の `.github/workflows/deploy.yml` です。

| 住所 | 内容 | 内容の正本 | 状態 |
| --- | --- | --- | --- |
| `alonecraft.com/`、`/Omni/`、`/Omni/story/` と各英語版 | ブランドのトップ、Omni の製品ページと対数描画の開発史 | `AloneCraft/AloneCraft.github.io`(`main`) | 2026-12-30 に [`8ad52ce` を配信](https://github.com/AloneCraft/AloneCraft.github.io/actions/runs/52548277189)。製品ページと図の案内ページの対応版を Unity 6000.7 にし、公開中の v0.1.0 が 6000.6 向けであることを添えた。本番で日英の表示を確認。2026-12-16 に [`02876e7` を配信](https://github.com/AloneCraft/AloneCraft.github.io/actions/runs/49589036701)。日英の製品ページ、記事、言語切替リンク、銀河画像を確認。 |
| `alonecraft.com/ja/omni/docs/`、`/en/omni/docs/` | **Omni の文書**。製品紹介、ユーザーガイド、技術仕様、API リファレンスなど。日英 432 ページ。「下書き」の札は出さない | `AloneCraft/Omni` の `Documentation/`。Omni 側で `node Documentation/Tools/docs.mjs export-site <公開先>` を実行し、公開先で `npm run build` と `npm run check:links` を通して、`main` へ入れる(手順は `Documentation/README.md` の「公開」) | 2026-12-30 に [`8ad52ce` を配信](https://github.com/AloneCraft/AloneCraft.github.io/actions/runs/52548277189)。Omni の `07802285c` の文書と図を全体で書き出した。対応環境、材質の図、型のページの図、なくなった `RadialGlobalLit` のページの転送を本番で確認。2026-12-29 に [`e3155e9` を配信](https://github.com/AloneCraft/AloneCraft.github.io/actions/runs/52492823025)。図1(`radial-world-explorer`)のファイルだけを差し替え、本番で新しい内容を確認。このときは、公開先で直接足した見た目の指定を残すため、全体の書き出しをしなかった(指定は、のちに元の `docs.css` へ移した)。2026-12-16 に [`02876e7` を配信](https://github.com/AloneCraft/AloneCraft.github.io/actions/runs/49589036701)。日英の対応環境・対応表、旧 requirements の転送案内、Moon の Range 応答 (206) を確認。2026-12-07 に [`a635776` を配信](https://github.com/AloneCraft/AloneCraft.github.io/actions/runs/47750633261)。LargeWorld の薄板について日英の深度ページとチャートを本番で確認し、チャートの SHA-256 が配信コミットと一致。既存の Near/Far の転送と Moon の Range 応答 (206) も確認。前回の全体照合は [`b606c78` の公開キャプチャの点検記録](VerificationArtifacts/UserDocumentation/20261207-screenshot-review.md) を参照。 |
| `alonecraft.com/ja/omni/docs/` の古い URL(`getting-started/*`、`concepts/*`、`guides/*`)と、`/ja/omni/reference/*`、`/en/…` の同じ物 | 旧 Omni の文書と旧リファレンス | `src/generated/omni-old-redirects.json` | 新しい文書のページへの転送だけ(162 件) |
| `alonecraft.com/Document/Omni/` | 旧入門リファレンスの古い URL 944 件 | `redirects/document-omni.json`(`scripts/make_document_redirects.py` が、転送ページを組み立てのときに作る) | 新しい文書への転送だけ。旧リポジトリ `AloneCraft/Document` から、2026-11-29 に移した |
| `alonecraft.com/AIGameEngine/` | AIGameEngine の Web 版 Studio | `AloneCraft/AIGameEngine` の指定のコミット(`deploy.yml` が組み立てる) | 現役 |
| `alonecraft.com/Moon/` | Moon の WebGPU デモ(NASA LRO の高さと色のデータを、HTTP Range で取る) | `AloneCraft/Moon`(`deploy.yml` が、指定のコミットを取り出して `dist/Moon/` へ写す)。設計は開発用の `MoonDesign.md` に記録 | 現役。データの取得(Range)は、Worker(`worker/index.js`)が 206 で返す(2026-11-29 に確かめた) |
| `alonecraft.github.io/omni-streaming-spike-test/` | ストリーミングの試験(Range の取得を測った) | — | **無い**。リポジトリが存在せず、公開も 404(2026-11-29 に確かめた)。経緯は開発用の `StreamingSpike.md` に記録 |

## Omni の報告窓口

| 役目 | 入口 | 状態 |
| --- | --- | --- |
| 公開サポート用メール | `support@alonecraft.com` | Cloudflare Email Routing の転送ルールが有効。2026-12-08 にテストメールの受信を確認。 |
| Omni Editor の報告受付 | `reports.alonecraft.com/v1/reports` | Cloudflare Workers の専用 Worker `omni-issue-relay`。2026-12-08 に本番 HTTPS で受付番号の返却と、Cloudflare Email Sending 経由で日本語本文・PNG 添付が受信トレイに届くことを確認。 |

報告用 Worker のソースと配置手順は [Cloudflare の報告受付手順](../Tools/OmniIssueRelay/README.md) にあります。

## 公開や差し替えをしたときの手順

1. 内容を直したリポジトリで、検査を通します。文書なら `node Documentation/Tools/docs.mjs check --release` と `api --strict` です。
2. 公開先のブランチで、組み立てとリンク検査が通ることを確かめます。公開(Cloudflare への展開)は、`main` への push のときに動きます。ブランチから試すには `gh workflow run deploy.yml --ref <ブランチ>` です(`main` 以外から展開すると、本番の `alonecraft.com` にも出ます。注意)。
3. 公開サイトで、ページ、古い URL の転送、素材、Moon の Range を確かめます。
4. この台帳の該当の行(状態、日付、コミット)を直して、コミットします。
5. 古い場所を残さないようにします。置き場を替えたなら、古い場所は転送だけにするか、消します。

## 配信の履歴

- 2026-11-29: 配信を GitHub Pages から Cloudflare Workers へ移した。`alonecraft.com` の A レコード(GitHub Pages の IP 4 つ)を消し、Worker の独自ドメインを付けた。戻すには、A レコード 4 つ(`185.199.108.153` から `185.199.111.153`)を入れ直し、公開を GitHub Pages へ戻す必要がある(いまは、その公開の段が無い)。

- 2026-11-30: 旧入門リファレンスのリポジトリ `AloneCraft/Document` を削除した(元に戻せない)。古い本文(コミット `d4dafcf` まで)は、このリポジトリの履歴にだけあったので、読めなくなった。転送は `AloneCraft/AloneCraft.github.io` が動かしている。
- 2026-11-30: Cloudflare Workers の `moon`(`moon.kazuhiro-youtube.workers.dev`)を削除した(元に戻せない)。`alonecraft.com/Moon/` と二重だったため。

## 片付けの候補(未実施)

- `AloneCraft/AloneCraft.github.io` の GitHub Pages は、GitHub の決まりで止められません(`<利用者名>.github.io` のリポジトリは常に有効)。新しい内容は出ません。`AloneCraft/Moon` の Pages は、2026-11-29 に止めました。
- 使わなくなった Cloudflare の API トークン(`upload` など)は、Cloudflare の画面で消します。
