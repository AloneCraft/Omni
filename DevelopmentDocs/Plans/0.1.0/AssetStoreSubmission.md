# Asset Store への提出

Omni を Unity Asset Store で配信するための条件、今の状態、本人が行う手順、掲載文の下書きをまとめます。条件は [Submission Guidelines](https://assetstore.unity.com/publishing/submission-guidelines)（最終更新 2026-10-23、2026-12-24 に確認）を元にしています。提出の前に原文を読み直してください。

## 出す物

| 商品 | 形式 | 備考 |
| --- | --- | --- |
| Omni Core（`com.alonecraft.omni`） | UPM（署名つき `.tgz`） | 変換器とシェーダーは `~` で終わるフォルダーにある。`.unitypackage` にはこのフォルダーが入らないので、UPM が前提 |
| Omni Experimental、デモ | 別扱い | デモは非商用ライセンスなので、有料商品には入れない |

UPM での配信には、発行者の本人確認が必要です（[UPM publishing](https://assetstore.unity.com/publishing/upm-publishing)、[登録の手順](https://docs.unity.com/en-us/asset-store/publishing/upm-packages/apply)）。登録の審査は、通常 5〜7 営業日です。

## 条件と今の状態

| 条件（節） | 状態 |
| --- | --- |
| Unity 2022.3 以上、URP か HDRP に対応（1.3） | 満たす（URP）。0.1.0 の対応は Unity 6.7 系だけに決めた。最低の版は 6000.7.1f1 に設定した（2026-12-25） |
| パッケージ由来のエラー・警告が無い（1.1.b） | 正式な受入で確認する。6000.7 の静的変数の警告は、配布の形（`.tgz`）では出ない見込み（下の「静的変数の警告」） |
| 最新の Editor で非推奨 API の警告が無い（2.5.i） | 6.7.1 で出ていた 4 箇所は直した。新しい候補で確認する |
| Domain Reload を無効にした Play に対応（2.5.h） | 開発プロジェクトは無効の設定で使っている。専用の試験はしていない |
| コードに名前空間（2.5.a） | 満たす（例外は、名前で読み込む変換器の入口 1 種類） |
| Unity の内部 API をリフレクションで呼ばない（2.5.g） | 製品コードからは無くした。最後に残っていた VFX Graph の分は、公開の機能だけで作る写しに替えた（2026-12-25）。配布物に入る変換器の写しも、一式の作り直しで新しくした（2026-12-28）。置き換えの計画と進み具合は [CoreReflectionRemoval.md](CoreReflectionRemoval.md) |
| メニューは Window か Tools の下（2.5.1.a） | 満たす（独自の最上位メニューは無い。`Assets/Create/Omni` のみ） |
| パスは 150 文字未満（2.1.e） | 満たす（最長 146 文字）。UPM にも適用される（`Packages/` の後ろから数える）。下の「長いパス」 |
| パッケージの名前（5.1.b、[下書きの作成](https://docs.unity.com/en-us/asset-store/publishing/upm-packages/create-draft)） | 名前は `com.alonecraft.omni` に変えた。`alonecraft.com` の登録と確認が残る。下の「パッケージの名前」 |
| 分析データの収集は事前の同意が必要（1.5.e） | 自動の収集はない。外へ送るのは「報告を送信」を押したときだけ（送り先は `reports.alonecraft.com`）。審査の扱いは未確認なので、掲載文に書く |
| `package.json` の必須項目（5.2.e、5.2.i） | `author` を足した（2026-12-24）。値は `Packaging/packages.json` の `publisherName`（今は `AloneCraft`）。発行者名と同じにする |
| 大きさ（1.1.f） | ガイドラインは UPM を 700 MB まで、検証の道具の説明は 550 MB までと書いている。小さい方に合わせる |
| 文書（2.3） | 詳しい文書は必須。オフラインの文書は「強く推奨」で、必須になる分類は書かれていない。英語で書く決まりは見つからなかった。英語の案内 `Documentation/OmniGuide.en.md` を足した（2026-12-25）。導入から制限までを 1 冊にまとめたもの。ほかの同梱文書は日本語で、詳しい英語版は `Documentation/en` にある |
| 第三者ライセンスの表記（1.2.a） | Core の分だけに分けた（2026-12-24）。URP 由来の派生物は Unity Companion License |
| GPL・帰属表示が必要なライセンスを含まない（1.2.b） | Core には含まない |
| 同梱の規約（`LICENSE.md`） | ストアの規約（3.8）も逆解析を禁じている。`LICENSE.md` には、ソースを読む・直すことを例外にした節を足した（2026-12-26）。通常の資産に独自の規約を付ける決まりは、ガイドラインに見つからなかった。ストアで買った人に、どちらの規約が優先するかは未確認。提出のときに Unity へ確かめる |
| AI の利用の開示（1.6） | 下の下書きを使う。**必須** |
| 正式な受入（社内の条件） | 未実施。署名した Core が必要 |

### パッケージの名前

2026-12-25 に公式の手順で確認しました。

- 名前は `com.発行者.製品` の形です。先頭の `com.発行者` は、登録のときに決めます。
- 発行者の部分は、本人確認した氏名か、持っているドメインです。ドメインは DNS の記録で確認します。`example.com` なら `com.example` です。
- 登録した名前空間を変えるときは、Unity サポートへの連絡が必要です。

名前は `com.alonecraft.omni` です。`alonecraft.com` を登録する前提で、元の名前から変えました。登録と確認は本人が行います。別の発行者名で登録するときは、もう一度変えます。

もう一度変えるときは、一式の作り直しの前に変えます。変える所は次のとおりです。

- 定数 `OmniProductPaths.PackageName`、`Packaging/packages.json`、`OmniDistributionPackageBuilder.cs`、`OmniWaterSurfaceConverter.cs`
- 同梱の束（`VersionedUrp~` の 98 件）と草のひな型。中に `Packages/<パッケージの名前>/` の道が書いてある
- Timeline と Experimental の名前と依存、利用者向けの文書

名前の長さが変わるので、長いパスの試験も流し直します。

### 公開ずみの GitHub 版 0.1.0

GitHub の公開リポジトリに、`v0.1.0` のタグとリリースがあります（2026-10-08 に公開。2026-12-28 の時点でダウンロードは 0 回）。中身は古い名前 `com.omni.rendering` と Unity 6000.6 用で、提出する 0.1.0 とは別物です。

- 名前が違うので、Package Manager の中では衝突しません。
- 提出する `package.json` の `changelogUrl` は `v0.1.0` のタグを指すので、今のままでは古い変更履歴が開きます。
- 提出する版は 0.1.0 のままにします（2026-12-30 に本人が決定）。提出の前に、古いリリースとタグを消し、提出版の中身で `v0.1.0` を付け直します。消すのは、本人の確認を取ってからです。

### 静的変数の警告（UAL0010・UAL0013）

6000.7.1f1 は、静的変数の後始末を決める属性がない型に警告を出します。6000.6.12f1 の記録には見当たりません。開発プロジェクトを全体コンパイルすると、Core だけで型ごとに 193 件、メンバーごとに 1,173 件です（2026-12-24、重複を除いた数）。

静的変数を 1 つ持つ小さなパッケージを、6000.7.1f1 の空のプロジェクトへ入れて比べました。

| 入れ方 | 警告 |
| --- | --- |
| `Assets` に置く | 出る |
| `Packages` に直接置く | 出る |
| 手元のフォルダーを参照する | 出る |
| `.tgz` を入れる（署名なし。Omni の配布の形） | 出ない |

- `.tgz` でも同じ検査は動きますが、Editor のログには出ませんでした。
- Core そのものの `.tgz` では、まだ確かめていません。正式な受入の clean import で確認します。
- 審査の担当者が、中身を `Packages` や `Assets` へ展開して調べると、警告が見えます。その扱いは未確認です。

### 長いパス

2026-12-25 に直しました。`VersionedUrp~/Shaders/URP` の保存先で、`Packages/com.unity.render-pipelines.universal/` を `Urp/` と短くしました。

- パッケージの名前から数えた最長は、187 文字から 145 文字になりました。150 文字以上は 190 件から 0 件になりました。
- その後、名前を `com.alonecraft.omni` に変えたので、最長は 146 文字です。
- 全 423 件の中身と、目録(`manifest.json`)の中の名前とハッシュは変わりません。
- 上限を超えると、試験 `UrpProfileTests.BundledProfiles_StayBelowTheAssetStorePathLimit` が失敗します。
- 短い保存先での変換と描画は、一式を作り直した後の受入で確かめます。

### デモの声（青山龍星）

[ViRVOX の規約](https://virvoxproject.wixsite.com/official/voicevoxの利用規約)を 2026-12-27 に確認しました。Core には声が入っていないので、Core の提出には影響しません。

- 使う人が法人、個人事業主、または法人と契約している個人のときは、収益の有無に関係なく、事前に「ななはぴ」への申請が必要です。連絡先は規約のページにあります。
- 権利表示は省略できません。今の表示は `VOICEVOX:青山龍星` です。
- 声のファイルを素材として配るときは、受け取る人にも権利表示の義務を伝えます。デモの `Third-Party Notices` に書いてあります。
- 声を使って新しい音声モデルを学習することなどは禁止です。

**申請が要る立場なら、許可が出るまで、声の入ったデモ（CosmicScale）を配りません。**

### 配る物に影響しないと確かめたこと

- **開発用の Renderer**: 開発プロジェクトの `PC_High` と `Mobile_High` には、試験用の Renderer が 2 個入っている。この 2 つの設定は、どの配布物にも入らない。デモは `Packaging/demo-project` の設定を使う。影響は、開発プロジェクトで対数の Player を作ると製品の検査で止まることだけ。デカールと照明の試験がこの 2 個を使うので、0.1.0 では残す。
- **高さ 50 m の暗い粒**: `Earth.prefab` を地面の近くで見ると、岩・草・雪の境目に出る。原因は未確認。この Prefab を置いた場面は、開発用の `Assets/Developer/Prototypes/Earth/Earth.unity` だけで、配るデモの場面には無い。Core にも入らない。Prefab と素材はデモの配布物に入るので、自分で地面の近くに置いた人には見える。

## 本人が行うこと

上から順に行います。場所は、このリポジトリのフォルダーから書いています。

### A. いつでも始められること（日数がかかる）

| 順 | すること | 使う物・決める物 |
| --- | --- | --- |
| 1 | [Publisher Portal](https://publisher.unity.com/) で発行者アカウントを作る。支払いと税の情報を入れる | 発行者名。`AloneCraft` でないときは、`Packaging/packages.json` の `publisherName` と `Assets/Developer/Editor/ShaderManufacturing/OmniDistributionPackageBuilder.cs` の `PublisherName` を直す必要があるので、先に知らせる |
| 2 | 本人確認を済ませる。組織なら DUNS 番号と公開サイトも要る | 本人の書類 |
| 3 | UPM での配信を申し込み、名前空間 `com.alonecraft` を登録する。`alonecraft.com` の持ち主であることを DNS の記録で示す | `alonecraft.com` の DNS の管理画面。審査は 5〜7 営業日。別の名前にするときは、パッケージの名前から作り直すので、先に知らせる |
| 4 | ストアの規約と、同梱の `LICENSE.md` の内容を確かめる。どちらが優先するかを Unity に尋ねる | 上の表の「同梱の規約」 |
| 5 | 価格を決める | ― |
| 5b | 提出の前に、GitHub の古い `v0.1.0` のリリースとタグを消し、提出版の中身で付け直す | 上の「公開ずみの GitHub 版 0.1.0」。版は 0.1.0 のままに決めた（2026-12-30） |

### B. 署名（一式の作り直しの後。受入の前）

| 順 | すること | 使う物 |
| --- | --- | --- |
| 6 | Unity Hub に、署名に使う組織のメンバーとしてサインインする。Hub から 6000.7.1f1 で、このプロジェクトを開く | 組織 ID は `Packaging/packages.json` の `signingOrganizationId` |
| 7 | `Packaging/Export-OmniSignedCore.ps1` を実行する。Editor の **Window → Omni Developer → 配布** の「Omni 本体のみを書き出す」でもよい | できる物は `TestResults/Distribution` の `.tgz` と、同じ版の `.package-manifest.json`。この `.tgz` の SHA-256 を受入で使う |

署名の後に中身を変えたら、署名からやり直します。受入に合格した `.tgz` と同じ SHA-256 の物だけを提出します。

### C. 提出（受入に合格した後）

| 順 | すること | 使う物 |
| --- | --- | --- |
| 8 | Asset Store Publishing Tools を入れ、`Window > Tools > Asset Store > Validator` を、種類に UPM を選んで実行する。結果にエラーがあれば止める | 合格した `.tgz` |
| 9 | 商品画像と動画を用意する | 寸法と枚数は Portal の画面で確かめる。実際の描画を使う。アイコンの元は `DevelopmentDocs/Branding/AloneCraftIcon.svg` |
| 10 | 説明文を自分の言葉で見直す | 下の「掲載文の下書き」と「AI の開示の下書き」 |
| 11 | Portal で下書きを作る。「単一パッケージ」を選ぶ | ― |
| 12 | Editor の `Window > Tools > Asset Store > Uploader` の UPM のタブから送る | 合格した `.tgz` |
| 13 | Portal で、パッケージ、説明、AI の開示、価格、画像、動画を入れる。規約を読んで同意し、提出する。承認の後すぐ公開するか、自分で公開するかを選ぶ | 審査は 5 営業日以上 |

### D. デモを配るときだけ

声の入ったデモ（CosmicScale）は、上の「デモの声」の申請が要るかを先に決めます。申請が要る立場なら、許可が出てから配ります。

## 掲載文の下書き（英語）

審査は、AI だけで書いた説明文を拒否することがあります（3.1.a）。提出の前に、自分の言葉で見直してください。数値と対応版は、受入の結果に合わせて直します。

**Title**: Omni — Logarithmic Large-World Rendering for URP

**Short description**: Keep objects from very small to astronomical scales in one scene and one camera, using 192-bit logical coordinates and logarithmic distance compression in URP.

**Description**:

Omni stores positions and orientations in high-precision logical coordinates and converts them to display coordinates just before drawing. Distances from the camera are compressed logarithmically, so near and far objects can be drawn in the same view while their on-screen shape is kept.

Included:
- High-precision Transform (position, rotation, scale) and logarithmic projection for Scene View, Game View and Player
- Omni Manager: converts your Materials and Shaders for logarithmic rendering and switches back to standard rendering
- Scene BRG batching and a Quick Start sample

Requirements: Unity 6.7 (URP). Windows (Direct3D 12) and Web (WebGPU) are build targets.

Problem reports: the Omni Manager can send a rendering report to the publisher (reports.alonecraft.com). Nothing is sent until you review the contents and confirm.

Third-party notices: this package includes components under the Unity Companion License. See Third-Party Notices.txt in the package.

Limitations: Deferred renderers, mobile platforms, WebGL 2, HDRP, Built-in and Entities Graphics are not supported. Custom shaders may not be convertible. Some lighting paths are limited. See the documentation for the full list.

## AI の開示の下書き（英語）

`AI description` 欄に書きます。実際の使い方に合わせて直してください。

> AI coding assistants (Anthropic Claude and OpenAI Codex) were used to write and review source code, shaders, tests and documentation of this package. The publisher reviews and tests the results.

## 商品画像・動画

必要な寸法と枚数は、Publisher Portal の画面で確認します（ガイドラインと UPM の手順のページには書かれていませんでした。2026-12-25 に確認）。画像は実際の描画を使います。
