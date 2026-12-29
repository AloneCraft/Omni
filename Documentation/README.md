# Omni 利用者向けドキュメント

Omni の利用者(購入を検討する人から、描画の技術者まで)に向けた文書の正本です。日本語と英語で、同じ構成を持ちます。

開発用の内部文書は `DevelopmentDocs/` にあります。この `Documentation/` には、利用者に見せるものだけを置きます。
設計の理由と作成計画は [DevelopmentDocs/Plans/0.1.0/UserDocumentation.md](../DevelopmentDocs/Plans/0.1.0/UserDocumentation.md) にあります。

## 構成

| 場所 | 中身 | 手で直すか |
| --- | --- | --- |
| `docs.manifest.yaml` | 全ページと全教材の一覧(題、並び、何を書くか、根拠のファイル、担当の区分) | 直す(設計の正本) |
| `glossary.yaml` | 用語の対訳と定義 | 直す |
| `ja/`、`en/` | 本文。2 つの言語は同じフォルダ構成・同じファイル名 | 直す |
| `ja/APIReference/_notes/`、`en/APIReference/_notes/` | API の説明文(型・メンバーごと) | 直す |
| `ja/APIReference/**`、`en/APIReference/**` のうち `generated: true` のページ | API リファレンス | **直さない**(自動生成) |
| ページの中の `<!-- BEGIN GENERATED:… -->` から `<!-- END GENERATED:… -->` まで | 一覧や表 | **直さない**(自動生成) |
| `Shared/` | 言語に依らない素材(`Images`、`Diagrams`、`Animations`、`Videos`、`Interactive`、`CodeSamples`) | 直す |
| `Tools/` | 骨格の作成、API リファレンスの生成、検証、閲覧サイトの組み立て | 直す |
| `Tools/ApiGenerator/public-api.yaml` | 正式な公開 API の範囲 | 直す |
| `Tools/ApiGenerator/api/public-api.json` | 公開 API の構造の写し | **直さない**(自動生成) |

章は次の 8 つです。どの章からでも読み始められるように書きます。

| フォルダ | 章 | 読者 |
| --- | --- | --- |
| `00_Overview` | 製品紹介(Level 0) | 購入を検討する人、Unity を始めたばかりの人 |
| `01_QuickStart` | クイックスタート(Level 1) | 初めて使う人 |
| `02_UserGuide` | ユーザーガイド(Level 2) | 一般の Unity 開発者 |
| `03_AdvancedGuide` | 応用ガイド(Level 3) | ゲームやシミュレーションを作る人 |
| `04_DeveloperGuide` | 開発者ガイド(Level 4) | プログラマー、シェーダーを書く人 |
| `05_TechnicalReference` | 技術仕様(Level 5) | 描画の技術者 |
| `APIReference` | API リファレンス | 開発者全般 |
| `Support` | FAQ、トラブルシューティング、対応表、既知の問題、変更履歴、移行、用語集 | すべての人 |

## 道具の使い方

Node.js(24 以上)と .NET SDK(10 以上)が要ります。最初に 1 回、依存を入れます。

```bash
npm ci --prefix Documentation/Tools
```

入口は 1 つです。命令の一覧は `help` で出ます。

```bash
node Documentation/Tools/docs.mjs help
```

| 命令 | すること |
| --- | --- |
| `scaffold` | 一覧(manifest)から、全言語の全ページの骨格を作る・題をそろえる |
| `api` | ソースから API リファレンスを作る |
| `fragments` | ページの中の自動生成の部分(対応表の版、変更履歴、用語集)を作る |
| `validate` | 文書を検証する |
| `translation` | 日本語と英語の対応を検証する |
| `stamp <id>` | 英語のページへ「いまの日本語から訳した」印を付ける |
| `status` | ページの状態を集計する |
| `impact <git の範囲>` | 変更されたファイルを根拠にしているページを一覧する |
| `build` | 閲覧サイトを組み立てる(`Tools/Site/dist`) |
| `serve` | 組み立てたサイトを手元で見る |
| `export-site <フォルダ>` | 公開先のサイト(`AloneCraft/AloneCraft.github.io`)の中へ、本文・素材・目次を書き出す |
| `check` | `scaffold --check`、`api --check`、`fragments --check`、`validate`、`translation` をまとめて実行する |

コミットの前に `check` を通します。公開の前には `check --release` と `api --strict` を通します。

### 公開(alonecraft.com)

`alonecraft.com` は、別のリポジトリ `AloneCraft/AloneCraft.github.io`(Astro + Starlight)から、Cloudflare Workers の静的アセットとして配信されます。`main` へ push すると、GitHub Actions が組み立てて公開します。どこへ何を公開しているかの台帳は、[DevelopmentDocs/PublishedSites.md](../DevelopmentDocs/PublishedSites.md) です。公開の手順は次のとおりです。

1. `check --release` と `api --strict` を通します。
2. 公開先を取り出して、枝を切ります。
3. `node Documentation/Tools/docs.mjs export-site <公開先のフォルダ>` を実行します。ページは `src/content/docs/<言語>/omni/docs/` へ、素材は `public/omni/docs/shared/` へ、目次は `src/generated/omni-docs-sidebar.json` へ出ます。書き出す前に、その場所を消して作り直します(手で直しません)。公開サイトには、「下書き」の札と注を出しません(元のファイルの `status` は変えません。手元の `build` の表示は、今までどおり札が付きます)。
4. 公開先で `npm run build` と `npm run check:links` を通します。
5. 公開先で、枝を `main` へ入れます。

文書の見た目(公開先の `src/styles/omni-docs.css`)の元は `Tools/Site/src/styles/docs.css` です。書き出すたびに上書きするので、公開先では直さず、元を直します。

目次と数式の設定(`astro.config.mjs`)と、古い URL の転送(`src/generated/omni-old-redirects.json`)は、公開先の側で持ちます。

## ページを書く

### 1. 一覧から選ぶ

`docs.manifest.yaml` の対象のページを読みます。`brief` が書く内容、`sources` が根拠にするファイルです。

- `sources` のファイルを**実際に読んで**から書きます。記憶や旧文書だけで書きません。
- `website:` と `document:` は旧サイトの文書です。文章の再利用の元にできますが、根拠にはしません。必ず現在のコードと突き合わせます。

### 文の量

- 要点と図を先に置きます。同じことを 2 回書きません。
- 「根拠にしたソース」「実装の式」「記号」「ほかの機能との関係」「設定を変えたときの結果」の節は、閲覧サイトで中身が畳まれます(見出しは残ります)。見出しの名前を変えると畳まれなくなります(`Tools/Site/stage.mjs`)。
- 表の数値の列は右寄せ(`---:`)にします。

### 2. 日本語で書く

`ja/` のファイルを開き、`<!-- stub: … -->` の行を消して本文を書きます。frontmatter を次のようにします。

```yaml
---
id: guide.camera          # 変えない
status: draft             # stub → draft
description: "検索と一覧に出る 1 文。"
---
```

- 1 行目の見出し(`# 題`)は直しません。題を変えるときは `docs.manifest.yaml` を直して `scaffold` を実行します。
- 見出しは `##` から使います。

### 3. 状態を正しく付ける

| status | 意味 | 条件 |
| --- | --- | --- |
| `stub` | 準備中 | 本文が無い |
| `draft` | 下書き | 本文がある。実装との照合が済んでいない箇所がある |
| `verified` | 検証済み | 記述を実装と突き合わせた。`verified` に記録がある |

`verified` にするときは、突き合わせた時点と方法を書きます。確かめていない内容を `verified` にしません。

```yaml
status: verified
verified:
  commit: f71de82f4       # 突き合わせたコミット
  date: 2026-11-28
  method: "何と何を、どう突き合わせたか。確かめていない範囲も書く。"
```

### 4. 英語へ訳す

`en/` の同じファイルへ訳します。構成(見出しの並び、表、コード例、図、リンク)は日本語と同じにします。違ってよいのは、文と、コード例の中の注釈だけです。

訳し終えたら、印を付けます。

```bash
node Documentation/Tools/docs.mjs stamp guide.camera
```

日本語を後から直すと、`translation` が「古い翻訳」と報告します。英語を直してから、もう一度 `stamp` を実行します。

### 5. 検査する

```bash
node Documentation/Tools/docs.mjs check
```

## 書き方の規則

### 事実

- 実装されていない機能を、実装済みとして書きません。計画は計画と書きます。
- 対応を確かめていない環境を、対応済みと書きません。状態は 対応・部分対応・実験的・未対応・未検証 のどれかにします。
- 実測していない性能の数値を載せません。載せるときは、測定の条件(機種、版、Scene、Run ID)を一緒に書きます。
- 存在しない API を書きません。API リファレンスに無い型は、正式な公開 API ではありません。
- 内部の設計の情報を、理由なく載せません。利用者が使うのに必要な仕様だけを書きます。
- 実験的機能は、本体の機能と混ぜずに書き、正式にはサポートしないことを最初に書きます。

### 言葉

- 用語は `glossary.yaml` に従います。新しい用語は、先に `glossary.yaml` へ足します。
- Editor の画面に出る言葉は、翻訳カタログ(`Assets/Omni/Core/Localization~/ja.po`)の表記に合わせます。日本語は `msgstr`、英語は `msgid` です。
- 数式や図で使う記号は、最初に出る本文の文で何を表すかを説明します。説明と図の点・線・範囲を引き出し線などで対応付け、図の対象には本文・式と同じ記号を置きます。図のラベルは記号を基本とし、意味の説明は各言語の本文に置きます。日英で記号の大文字・小文字、添字、プライム、単位、指し示す対象を照合します。両言語が同じ図と接続先を参照する構成を使います。
- 操作手順に使う画面キャプチャは、その手順を案内する版の実画面で確かめます。ボタン名・配置・操作順が変わったら撮り直し、同じ画像を参照する日英の本文、代替テキスト、注釈も一緒に確認します。撮影に使ったUnity・URPの版、対象シーン、タブや選択状態を記録します。デモの紹介画像や過去の検証を示す画像は、本文で何を撮影したものか分かるようにします。
- 写像前(論理空間)と写像後(描画空間)を、必ず区別して書きます。
- 奥行きの方式の呼び名は、交点方式・奥行き対数補間・奥行き線形補間・近傍切り出し を使います。新しい呼び名を作りません。

### リンクと素材

- ページどうしのリンクは、**相対パスで `.md` のファイルを指します**(例: `../02_UserGuide/camera.md#見出し`)。サイトの URL は書きません。
- 別の言語のページへはリンクしません。
- 素材は `Shared/` に置き、相対パスで参照します(例: `../../Shared/Images/x.png`)。素材は 2 つの言語で共有します。文字を入れる図は、記号と数値だけにするか、言葉を本文の側へ出します。
- 素材を足したら、`docs.manifest.yaml` の `media` の `status` を `done` にします。
- Unity Editor の画面は、実際の画面を撮ります。模型の絵や概念図を、実際の画面として載せません。

### 数式

`$…$`(文の中)と `$$…$$`(独立した式)で書きます。定義の式と実装の式を区別します([技術仕様の読み方](ja/05_TechnicalReference/index.md))。

### コード例

- C# は ` ```csharp `、HLSL は ` ```hlsl ` で囲みます。C# のコード例は、`validate` が構文を検査します。
- 公開 API だけを使います。短いコード(`` `RadialCamera.GetOrAdd` `` のような `型.メンバー` の形)は、`validate` が公開 API にあるかを検査します。
- `Omni.Logical.Transform` をコードから足す例は、`AddComponent` ではなく `Omni.Logical.Transform.AddTo(GameObject)` を使います。

### 操作できる図

`Shared/Interactive/<名前>/index.html` に、1 つの HTML として置きます。外部のファイルは読みません(共通の部品 `../figure-kit.js` と `../figure-dock.js` だけは読みます)。見本は `Shared/Interactive/largeworld-plate-gap/` です。

```html
<iframe class="omni-interactive" src="../../Shared/Interactive/<名前>/index.html" title="題" loading="lazy" height="760"></iframe>

図が表示されない場合は、[操作できる図を単独で開きます](../../Shared/Interactive/<名前>/index.html)。
```

- 新しい図と作り直す図は、`<head>` の最初で `<script src="../figure-kit.js"></script>` を読み、色・軸・操作部品をそこから使います。言語、明暗、枠の高さも、この部品が埋め込み先のページに合わせます。
- 見た目の決まりは、どの図でも同じです。
  - 色は意味で決めます。青 = Omni、橙 = 標準。深度の形式は D16 = 緑・短い点線、D24 = 紫・実線、D32 = 濃いピンク・長い点線です。図の中に色の値を直接書かず、`--k-*` と `FORMATS` を使います。
  - 軸は `chart` で描きます。薄いグリッドを付け、軸の名前は縦軸が左上、横軸が下の中央です。1 つの単位で足りる軸は、単位を軸の名前に 1 回だけ書きます。桁が大きく変わる長さの軸は、目盛りに単位を付けます。
  - 長さは `len`、割合は `percent`、表は `table` で書きます。数値は右寄せです。文字は 12 px より小さくしません。
  - 選ぶ操作は `seg`、桁が大きく変わる量は目印つきの `ruler`、点は絵の上で直接動かします(`drag`)。矢印キーでも動かせるようにします。
  - 図の中の文は、読み取りに要る物だけにします。条件・注意・計算の前提は `info` の備考へ入れます。
  - いつも同じ値の設定(View Scale 1 など)は、図に出しません。
- つまみ・ボタン・選択は、絵の外に置く物をすべて `figure-dock.js` の板へ入れます。操作部の要素に `data-dock` を付け、本体の最後で `<script src="../figure-dock.js"></script>` を読みます。
  - 板は、操作している図の 1 枚だけが画面の下へ浮かびます。図の番号と、変わった所の囲みも、この部品が付けます。
  - 浮かぶ操作部と浮かばない操作部を混ぜません。読む人が、どこを動かすと何が変わるかを見失うためです。
  - 絵そのものを押す所(点を動かす、記号を選ぶ)は、絵の中に残します。
- 図の計算が実装と同じ式か、説明用の式かを、図の中に書きます。

操作できる図は、積極的に足します。数式や仕組みは、スライダーなどで動かして確かめられる形にすると伝わります。3D で見せる見本は `Shared/Interactive/radial-world-explorer/`(主観カメラと客観カメラを並べる図)です。作りたい図は、先に `docs.manifest.yaml` の `media` へ足します。

## 書いていて、製品の不具合を見つけたら

文書を書くために実装を読むと、製品の不具合や、既存の文書との食い違いが見つかることがあります。

- **製品のコードや挙動を、勝手に直しません。** 文書を書くことを理由に、公開 API や実行時の挙動を変えません。
- 見つけたら、[DevelopmentDocs/Plans/0.1.0/UserDocumentationFindings.md](../DevelopmentDocs/Plans/0.1.0/UserDocumentationFindings.md) へ、事実・仮説・修正案を書きます。事実と仮説は分けます。
- 作業の報告で、見つけたものと修正案を利用者へ伝えます。
- 文書のほうは、**今の実装のとおり**に書きます。不具合が直る前提では書きません。利用者に影響する未修正の不具合は、サポートの「既知の問題」にも書きます。

## ページの型

型ごとの雛形が `Tools/Templates/` にあります。

| 雛形 | 使う章 | 持つ項目 |
| --- | --- | --- |
| `feature-page` | ユーザーガイドの機能のページ | 目的、使う場面、操作、設定項目(意味・既定値・範囲)、変えたときの結果、ほかの機能との関係、注意、関連 |
| `tutorial-page` | 応用ガイド | 完成イメージ、前提、手順、設定の理由、結果、注意 |
| `technical-page` | 技術仕様 | 要点、記号、定義、実装の式、限界、根拠にしたソース、関連 |
| `troubleshooting-page` | トラブルシューティング | 症状、原因、確かめ方、直し方、標準の Unity との違い |

## API リファレンス

- 載せる範囲は `Tools/ApiGenerator/public-api.yaml` だけで決めます。C# で `public` であることと、正式な公開 API であることは別です。
- 型・メンバー・シグネチャは、ソースから自動で作ります。生成されたページは手で直しません。
- 説明は `<言語>/APIReference/_notes/<型の完全名>.md` に書きます。雛形は次で作れます。

```bash
node Documentation/Tools/docs.mjs api --scaffold-notes
```

- 説明文の中のリンクだけは、`doc:<ページの id>` と `api:<型の完全名>[.メンバー]` の形で書きます(生成のときに相対パスへ直ります)。
- ソースの説明コメント(`///`)は、雛形に下書きとして入ります。経緯などの内部の記述が混じるので、そのまま公開しません。
- 公開 API を変えたら `api` を実行し、生成物も同じコミットに入れます。`api --check` が、ソースと生成物の食い違いを検出します。

## 実装を変えたとき

実装の変更と文書の変更は、同じ作業として扱います。

1. 変更の前後で、影響するページを調べます。

   ```bash
   node Documentation/Tools/docs.mjs impact --working
   ```

2. 該当するページを直します。日本語を直したら、英語も直して `stamp` を実行します。
3. 公開 API、シェーダーのプロパティ、キーワードを変えたら `api` を実行します。
4. `check` を通します。

| 変えたもの | 直す文書 |
| --- | --- |
| 公開 API | API リファレンス(`api`)と、その API を使うページ |
| Editor の画面 | 操作の手順と、画面の画像 |
| 設定項目 | 設定リファレンス(`api`)と、説明文 |
| 写像・深度などの計算 | 技術仕様 |
| Unity・URP の対応 | 対応表(`fragments`)と、対応環境のページ |
| 不具合を見つけた | 既知の問題 |
| 不具合を直した | 既知の問題と、`CHANGELOG.md` |
| ファイルの移動・名前の変更 | `docs.manifest.yaml` の `sources` |
