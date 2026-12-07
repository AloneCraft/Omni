# PageDesign リポジトリの作成(依頼文)

この文書は、別の AI(Codex など)や別のセッションに渡す依頼文です。`AloneCraft/PageDesign` を作り、AloneCraft の各ページのデザイン(CSS だけでなく、考え方も)を、1 か所にまとめて共有できるようにします。

## 依頼文(ここから渡す)

GitHub の `AloneCraft` に、新しいリポジトリ `PageDesign` を作り、最初の版(`v0.1.0`)まで進めてください。作業の前に、`G:\AI\Skills\AI_RULES.md` と、作業するリポジトリの `AGENTS.md` を読み、日本語で報告してください。経過の報告、コマンドの説明、コミットメッセージも日本語で書きます。コミットメッセージの件名は「何をしたか」、本文は「困りごと」「変更」「確認」の順にします。

### 目的

AloneCraft には、デザインを持つものが複数あります(`alonecraft.com` のブランドページ、Omni の文書、操作できる図、これから作る別のプロジェクト)。今は、見た目の決まりが各リポジトリに散らばり、操作できる図だけがサイトの色と別です。見た目の決まりと、その考え方を、`PageDesign` に集め、各プロジェクトがそこを参照して、一貫させます。

「デザイン」は、CSS だけではありません。**考え方(思想)を先に書き、CSS はそこから作ります。** CSS だけを共有すると、色は同じでも、作り方がばらばらになるからです。

### 守ること

- リポジトリは**公開**で作ります(`AloneCraft` の多くのリポジトリは公開で、サイトの組み立てが、トークン無しで取り込めるため)。公開してよい内容だけを書きます。アカウントの ID、メール、パスワード、トークン、個人の名前を、書きません。
- **発明しない**。今ある実物(下の「材料」)から、考え方と決まりを抜き出します。実物に無い決まりを、確かな物として書きません。実物から読み取れなかったことは、「未決」と書いて、一覧にします。
- 事実と仮説を分けます。確かめていないことは、確かめていないと書きます。
- **他のリポジトリを、この作業の中では変えません。** `AloneCraft/AloneCraft.github.io` は、Cloudflare への移行の最中で、別の作業と衝突します。参照するための変更は、最後の「次の作業」に手順だけ書きます。
- 考え方の文書は「草案」と明記します。決めるのは、リポジトリの持ち主です(あなたの仕事は、実物から下書きを作るところまでです)。

### 材料(読んで、そこから作る)

- `AloneCraft/AloneCraft.github.io`(公開リポジトリ)
  - `src/styles/starlight.css`、`src/styles/site.css`: 今のドキュメントとブランドページの色と形。
  - `astro.config.mjs`: Starlight の設定。
- `G:\Unity\6.6\Omni`(`AloneCraft/Omni`、ブランチ `0.1.0`)
  - `Documentation/Tools/Site/src/styles/docs.css`: Omni の文書の見た目(アクセントの色、パンくず、図の枠、表の折り返し、数式)。
  - `Documentation/README.md`: 文書の書き方の規則。
  - `Documentation/Shared/Interactive/*/index.html`: 操作できる図(11 個)。図ごとに、色とフォントを自分で持っています。見た目の共通部分(明るい表示の色、言語の切替ボタン、高さの調整 `fitFrame`)を、ここから抜き出します。
  - `DevelopmentDocs/PublishedSites.md`: 公開先の台帳。
- これまでの方針(実物から読み取れる範囲で、考え方の柱にする): 事実と仮説を分ける、確かめていないことは確かなものとして書かない、専門用語を避けて平易な日本語で書く、困りごと→原因→直し方→確かめ方の順で説明する、図は「結果」と「原因」の両方が見えるようにする、操作できる図を積極的に使う、状態(準備中・下書き・検証済み)を正直に出す。

### 作る構成(案。実物に合わせて直してよい)

```
PageDesign/
  README.md             何のリポジトリか、使い方(参照のしかた)、版の決まり
  PRINCIPLES.md         考え方(草案)。1 ページ。柱ごとに「なぜ」「具体例」「やらないこと」
  tokens/
    tokens.json         色、フォント、余白、角丸、明るい・暗い表示の対応(正本)
    tokens.css          tokens.json から作った CSS の変数(生成物。手で直さない)
  themes/
    docs.css            文書(Starlight)用のテーマ。トークンを使う
    site.css            ブランドページ用のテーマ。トークンを使う
  interactive/
    base.css            操作できる図の共通の見た目(トークン、明るい・暗い表示)
    frame.js            図の高さの調整(`fitFrame`。伸び続けない書き方)、言語の切替の共通部分
  scripts/
    build-tokens.mjs    tokens.json から tokens.css を作る
    check.mjs           検査(下の「完了の条件」)
  package.json          名前 @alonecraft/page-design、exports で上の CSS と JS を公開
  CHANGELOG.md          版ごとの変更
```

- 暗い表示と明るい表示の両方を、トークンで持ちます(今の図は明るい表示だけで、サイトを暗くしても図は明るいままです。ここを解消するのが目的の 1 つです)。
- 依存は増やしません。道具は、Node.js の標準だけで書きます。

### 手順

1. 材料を読み、今の色、フォント、余白、角丸、明るい・暗い表示の指定を一覧にします(出どころのファイルと行を付けて)。ばらばらな値(同じ役目で、色が違う物)も、一覧に出します。
2. `PRINCIPLES.md` を草案として書きます。実物から読み取れた柱だけを書き、読み取れなかったことは「未決の問い」の節に書きます。
3. `tokens/tokens.json` を作り、`scripts/build-tokens.mjs` で `tokens.css` を作ります。今のサイトの見た目を、**変えずに**再現できる値にします(見た目の変更は、この作業ではしません)。
4. `themes/` と `interactive/` を作ります。操作できる図の共通部分を、`interactive/` へ抜き出します(図そのものは、まだ書き換えません)。
5. `scripts/check.mjs` を書きます。
6. `README.md`(参照のしかた)、`CHANGELOG.md` を書きます。
7. GitHub で `AloneCraft/PageDesign`(公開)を作り、`main` へ最初のコミットを送ります。版 `v0.1.0` のタグを付けます。

参照のしかた(README に書く内容):
- 文書サイト(Astro)の場合: `package.json` に `"@alonecraft/page-design": "github:AloneCraft/PageDesign#v0.1.0"` のように、**タグを固定して**取り込みます。上げるときは、意図して上げます。
- HTML だけのページの場合: 配信の側で、版つきの住所(例: `/design/v0.1.0/tokens.css`)に置いて参照します(置き場は、Cloudflare への移行が終わってから決める)。
- 版の決まり: タグ `vMAJOR.MINOR.PATCH`。見た目や CSS の変数名が変わるときは MAJOR を上げます。

### 完了の条件

- `AloneCraft/PageDesign` が公開で存在し、`main` と `v0.1.0` のタグがある。
- `node scripts/build-tokens.mjs` で `tokens.css` が作れ、`node scripts/check.mjs` が通る。検査の中身:
  - `tokens.css` が `tokens.json` と一致している(手で直されていない)。
  - 明るい表示と暗い表示の両方に、同じ名前のトークンが全部ある。
  - `themes/`、`interactive/` が使うトークン名が、`tokens.json` に全部ある。
  - 秘密(トークン、メール、ID らしい文字列)が含まれていない。
- 一覧(手順 1)の出どころで、「今の見た目を変えずに再現できている」ことを確かめる。確かめ方: サイトの今のページ(例: `/ja/omni/docs/user-guide/fog/`)の主な色を、トークンから作った色と比べる(数値で)。
- `PRINCIPLES.md` に「草案」と書かれ、未決の問いの一覧がある。
- 他のリポジトリを変更していない。

### 報告に含めること

- 作った物の一覧(ファイル、コミット、タグ)。
- ばらばらだった値の一覧と、どう決めたか。
- 未決の問い(持ち主が決める物)。
- 検査の結果。
- 確かめていないこと。

### 次の作業(この依頼には含めない)

Cloudflare への移行が終わったあとで、別の作業として行います。

1. `AloneCraft/AloneCraft.github.io` が、`@alonecraft/page-design` をタグ固定で取り込み、`customCss` と `site.css` を置き換える。
2. Omni の `Documentation/Tools/Site`(組み立ての元)と、操作できる図 11 個が、`interactive/` を使う(暗い表示にも合わせる)。
3. 見た目が変わらないことを、画面を撮って前回と比べて確かめる。
4. 公開先の台帳(`DevelopmentDocs/PublishedSites.md`)に、`PageDesign` を足す。
