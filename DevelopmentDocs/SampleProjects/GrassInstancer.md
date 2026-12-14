# Grass Instancer (Terrain Tools)（コーパス ID: `grass`）

## 1. 概要・対象シーン

- **サンプル概要**: Compute Shader / GPU Instancing による大規模草描画サンプル（`Assets/GrassInstancer/Scenes/SampleScene.unity`、1 シーン、依存: `com.unity.terrain-tools`）

| コーパス ID | シーンパス | 前回整理 | 現行/追跡の状況 | 備考・対象外理由 |
| --- | --- | --- | --- | --- |
| `grass` | `Assets/GrassInstancer/Scenes/SampleScene.unity` | 不合格 | 人間確認待ち | 標準との画像比較で許容画素数を超過した |

## 2. 再インポート時の注意点・必須手順

- **再インポート・シェーダー再取り込み時の注意点**:
  - 草は Play Mode / Windows Player で `GrassInstancerController.Update` から Compute Dispatch で描画されるため、EditMode 静止画だけでは草の実描画を保証できません。**Editor Play Mode および Windows Player での通常視点・近接視点の両方**を検証する必要があります。
  - 撮影時は **アスペクト比（16:9 等）と影設定・固定時刻を Editor と Player で一致**させてください（過去に Editor 4:3 vs Player 16:9 の不一致で影寄与が 769,168 px vs 3,009 px と大きく食い違った事例あり）。
  - 診断で草シェーダーを差し替え／再インポートした直後の Play Mode で `argsBuffer` / `chunkBuffer` / `_DepthTexture` の Compute エラーが 15 件出た事例があります（クリーンビルドの標準・対数 Player では 0 件）。再インポート後は必ずクリーンな状態で再起動・再検証してください。

## 3. 保証できた範囲

- **Editor 静止画（640×360、4 工程）**: 変換・再変換・標準復元・再適用すべて RGB `>16` = **0 画素**。
- **Editor Play Mode（1280×720、`s668-grass-visual`）**: 影あり通常視点は **55 画素（合格）**。近接視点の草非表示対照は 1 画素、影無効対照は 237 画素。
- **隔離 Windows Player（1280×720）**: 通常視点 **55 画素**、近接視点 **237 画素**（ともに上限 921 画素以内）、DX12 `ShadowCaster` バリアント保持・Compute エラー 0 件を確認。

## 4. 既知の不具合・限界・未検証

- **Editor Play Mode 近接視点（影あり）**: `1,115 画素`（上限 921 画素超過で不合格）。影条件とアスペクト比を揃えた最新ハーネス・統合候補での再測定、および正式 Windows Player（標準＋対数 2 ビルド）受入が未完了。
- **シェーダー再インポート直後の Compute バッファ喪失**: 診断時の直接原因は未確定（クリーンビルドでは発生せず）。

## 5. 関連証跡

- 全体台帳: `TestResults/SceneParity-20261208/29サンプル.md` / `251シーン受入台帳.csv`
- 外部検証プロジェクト導入契約: [ExternalVerificationProjects.md](../ExternalVerificationProjects.md)
