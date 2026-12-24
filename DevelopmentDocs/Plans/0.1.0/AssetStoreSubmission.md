# Asset Store への提出

Omni を Unity Asset Store で配信するための条件、今の状態、本人が行う手順、掲載文の下書きをまとめます。条件は [Submission Guidelines](https://assetstore.unity.com/publishing/submission-guidelines)（最終更新 2026-10-23、2026-12-24 に確認）を元にしています。提出の前に原文を読み直してください。

## 出す物

| 商品 | 形式 | 備考 |
| --- | --- | --- |
| Omni Core（`com.omni.rendering`） | UPM（署名つき `.tgz`） | 変換器とシェーダーは `~` で終わるフォルダーにある。`.unitypackage` にはこのフォルダーが入らないので、UPM が前提 |
| Omni Experimental、デモ | 別扱い | デモは非商用ライセンスなので、有料商品には入れない |

UPM での配信には、発行者の本人確認が必要です（[UPM publishing](https://assetstore.unity.com/publishing/upm-publishing)）。公式の文書では UPM の配信を beta と書いているページもあります。提出の画面で、UPM が選べることを先に確かめてください。

## 条件と今の状態

| 条件（節） | 状態 |
| --- | --- |
| Unity 2022.3 以上、URP か HDRP に対応（1.3） | 満たす（URP）。0.1.0 の対応は Unity 6.7 系だけに決めた。最低の版などの設定は、6.7.1f1 のフォルダーへ移した後に直す |
| パッケージ由来のエラー・警告が無い（1.1.b） | 正式な受入で確認する。6000.7 の静的変数の警告は、配布の形（`.tgz`）では出ない見込み（下の「静的変数の警告」） |
| 最新の Editor で非推奨 API の警告が無い（2.5.i） | 6.7.1 で出ていた 4 箇所は直した。新しい候補で確認する |
| Domain Reload を無効にした Play に対応（2.5.h） | 開発プロジェクトは無効の設定で使っている。専用の試験はしていない |
| コードに名前空間（2.5.a） | 満たす（例外は、名前で読み込む変換器の入口 1 種類） |
| Unity の内部 API をリフレクションで呼ばない（2.5.g） | **満たさない**。使っている製品コードは、VFX Graph の取り込みと読み取りだけになった（2026-12-25）。ほかに、古い変換器の写し（`VersionedUrp~/Converter` と `ConverterSources~` の `OmniShaderGraphLegacyUpgrader.cs`）が配布物に入る。一式の作り直しで消す。審査で指摘される可能性がある。置き換えの計画と進み具合は [CoreReflectionRemoval.md](CoreReflectionRemoval.md) |
| メニューは Window か Tools の下（2.5.1.a） | 満たす（独自の最上位メニューは無い。`Assets/Create/Omni` のみ） |
| パスは 150 文字未満（2.1.e） | 満たす（最長 145 文字）。UPM にも適用される（`Packages/` の後ろから数える）。下の「長いパス」 |
| `package.json` の必須項目（5.2.e、5.2.i） | `author` を足した（2026-12-24）。値は `Packaging/packages.json` の `publisherName`（今は `AloneCraft`）。発行者名と同じにする |
| 大きさ（1.1.f） | ガイドラインは UPM を 700 MB まで、検証の道具の説明は 550 MB までと書いている。小さい方に合わせる |
| 文書（2.3） | 詳しい文書は必須。オフラインの文書は「強く推奨」で、必須になる分類は書かれていない。英語で書く決まりは見つからなかった。同梱の `Documentation` は日本語だけ。英語版は `Documentation/en` にあるが、同梱していない |
| 第三者ライセンスの表記（1.2.a） | Core の分だけに分けた（2026-12-24）。URP 由来の派生物は Unity Companion License |
| GPL・帰属表示が必要なライセンスを含まない（1.2.b） | Core には含まない |
| AI の利用の開示（1.6） | 下の下書きを使う。**必須** |
| 正式な受入（社内の条件） | 未実施。署名した Core が必要 |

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

- `com.omni.rendering/` から数えた最長は、187 文字から 145 文字になりました。150 文字以上は 190 件から 0 件になりました。
- 全 423 件の中身と、目録(`manifest.json`)の中の名前とハッシュは変わりません。
- 上限を超えると、試験 `UrpProfileTests.BundledProfiles_StayBelowTheAssetStorePathLimit` が失敗します。
- 短い保存先での変換と描画は、一式を作り直した後の受入で確かめます。

## 本人が行うこと

1. 発行者アカウントを作り、本人確認を済ませる（組織の場合は DUNS と公開サイトが必要）。支払いと税の情報も登録する。発行者名が `AloneCraft` でないときは、`Packaging/packages.json` の `publisherName` と `OmniDistributionPackageBuilder.cs` の `PublisherName` を同じ名前に直す。
2. Unity Hub から、署名に使う組織のメンバーとしてサインインした Editor で、このプロジェクトを開く。
3. 署名つきの書き出しを実行する（`Tools/Invoke-OmniOpenEditorCommand.ps1` の `export-omni-asset-store-core-signed`、または Omni Developer の配布タブ）。組織 ID は `Packaging/packages.json` の `signingOrganizationId`。
4. 受入と clean import の結果を確認する。Asset Store Publishing Tools の Validator も、種類に UPM を選んで実行する。
5. 価格、対応版の表記、商品画像、動画を決める。
6. Publisher Portal で下書きを作り、アップロードして提出する。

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

Limitations: Deferred renderers, mobile platforms, WebGL 2, HDRP, Built-in and Entities Graphics are not supported. Custom shaders may not be convertible. Some lighting paths are limited. See the documentation for the full list.

## AI の開示の下書き（英語）

`AI description` 欄に書きます。実際の使い方に合わせて直してください。

> AI coding assistants (Anthropic Claude and OpenAI Codex) were used to write and review source code, shaders, tests and documentation of this package. The publisher reviews and tests the results.

## 商品画像・動画

必要な寸法と枚数は、Publisher Portal の画面で確認します（ガイドラインの本文では確認できませんでした）。画像は実際の描画を使います。
