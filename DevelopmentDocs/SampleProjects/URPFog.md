# URP Fullscreen Fog Sample（コーパス ID: `urpfog`）

## 1. 概要・対象シーン

- **サンプル概要**: URP Fullscreen Fog 検証プロジェクト（全 2 シーン: `Assets/URPFog/Scenes/SampleScene.unity`, `TransparentScene.unity`）
- **主な検証対象**: 全画面霧の透視深度復号、Base + Overlay カメラスタック、透過物への霧適用

| コーパス ID | シーンパス | 前回整理 | 現行/追跡の状況 | 備考・対象外理由 |
| --- | --- | --- | --- | --- |
| `urpfog` | `Assets/URPFog/Scenes/SampleScene.unity` | 不合格 | 合格（Editor・時刻固定1秒・4工程、Windows Player未実行） | 標準との画像比較で許容画素数を超過した |
| `urpfog` | `Assets/URPFog/Scenes/TransparentScene.unity` | 不合格 | 合格（Editor・時刻固定1秒・4工程、Windows Player未実行） | 標準との画像比較で許容画素数を超過した |

## 2. 再インポート時の注意点・必須手順

- **再インポート時の原本修正**: 不要。
- **撮影・検証の注意点**:
  - シェーダー時刻 1 秒を固定して撮影します。
  - `TransparentScene` では Base カメラと Overlay カメラが同じ描画先 `RenderTexture` を共有し、ターゲット復元が行われることを確認します。
  - 現行の正式判定では、**Overlay カメラを外したときに画像が変化し、戻すと復元する対照証跡**が必須です。

## 3. 保証できた範囲

- **Editor（時刻固定 1 秒・4 工程）**: `SampleScene`・`TransparentScene` ともに RGB `>16` = **0 画素** で合格（追跡計測）。
- **Windows Player（個別試験・署名済み `877d7f5d...`）**: 1 秒で `SampleScene`・`TransparentScene` ともに標準と対数の差 **0 画素**、Base/Overlay 描画とターゲット復元を確認。

## 4. 既知の不具合・限界・未検証

- **Overlay 非表示対照を含む正式 Windows Player 再測定**: 前回の個別 Player 試験には Overlay 無効化→復帰の対照証跡が含まれていないため、現行正式判定では `TransparentScene` が判定不能扱い。統合候補で標準・対数の両 Player ビルドを再実行する必要があります。

## 5. 関連証跡

- 全体台帳: `TestResults/SceneParity-20261208/29サンプル.md` / `251シーン受入台帳.csv`
- 外部検証プロジェクト導入契約: [ExternalVerificationProjects.md](../ExternalVerificationProjects.md)
