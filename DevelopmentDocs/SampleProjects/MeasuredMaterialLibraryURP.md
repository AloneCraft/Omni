# Measured Materials Library URP（コーパス ID: `mml`）

## 1. 概要・対象シーン

- **公式プロジェクト**: Unity 公式 `Measured Materials Library` URP 版（全 2 シーン: `AllMaterialsScene.unity`, `IndividualMaterialScene.unity`）

| コーパス ID | シーンパス | 前回整理 | 現行/追跡の状況 | 備考・対象外理由 |
| --- | --- | --- | --- | --- |
| `mml` | `Assets/ThirdParty/MeasuredMaterialLibraryURP/Measured Materials Library/URP/Sample Scenes/AllMaterialsScene.unity` | 合格 | 合格（人間確認） |  |
| `mml` | `Assets/ThirdParty/MeasuredMaterialLibraryURP/Measured Materials Library/URP/Sample Scenes/IndividualMaterialScene.unity` | 合格 | 合格 |  |

## 2. 再インポート時の注意点・必須手順

- **Windows パス長（260 文字制限）の注意**:
  - `Assets/ThirdParty/MeasuredMaterialLibraryURP/Measured Materials Library/URP/...` は階層が非常に深く、プロジェクト配置パスが長いと絶対パスが **262 文字** を超え、Unity 同梱 Mono のファイル I/O が元マテリアル読み取りに失敗して変換が停止した実績があります。
  - **対策**: プロジェクトのチェックアウト／作業コピーはできるだけ短いルートパス（例: `D:\Work\mml`）に配置してください（Omni 変換・復元側の拡張パス `\\?\` I/O 修正も実施済み・Mono 5 試験合格）。

## 3. 保証できた範囲

- **Editor（Unity 6000.6.8f1 / URP 17.6.0）**:
  - 前回正式および追跡計測の両方で **2/2 シーン合格**（`IndividualMaterialScene` 機械合格、`AllMaterialsScene` 人間確認合格）。
  - Core 導入前後の標準画像が両シーンとも全 RGB 一致を確認。

## 4. 既知の不具合・限界・未検証

- **長パス修正後候補での再測定・Windows Player**: 拡張パス I/O 修正を統合した最新候補での実描画・標準復元および Windows Player 正式受入は未完了。

## 5. 関連証跡

- 全体台帳: `TestResults/SceneParity-20261208/29サンプル.md` / `251シーン受入台帳.csv`
- 外部検証プロジェクト導入契約: [ExternalVerificationProjects.md](../ExternalVerificationProjects.md)
