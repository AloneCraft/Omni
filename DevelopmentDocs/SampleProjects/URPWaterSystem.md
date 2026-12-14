# URP Water System 3.0.0（コーパス ID: `water`）

## 1. 概要・対象シーン

- **公式プロジェクト**: Unity 公式 `com.unity.urp-water-system` 3.0.0 サンプル（`WaterEffectBuffers.unity`、1 シーン）

| コーパス ID | シーンパス | 前回整理 | 現行/追跡の状況 | 備考・対象外理由 |
| --- | --- | --- | --- | --- |
| `water` | `Assets/Samples/URP Water System/3.0.0/Water Effects Buffers/WaterEffectBuffers.unity` | 不合格 | 判定不能（標準撮影） | 画像の一致を記録したが、水面の表示対照で寄与を確認できなかった |

## 2. 再インポート時の注意点・必須手順

- **初回インポート直後の必須前処理（`PrepareWaterBaseline`）**:
  - **症状**: 新規インポート直後は `WaterManager` がリソース未生成の `Assets/Resources/WaterSystemSettings.asset` を参照してしまい、標準描画で水面が描画されません（過去、水面非描画のまま画像一致 0 画素で誤合格しかけた実績あり）。
  - **必須手順**: 撮影・変換の前に `Tools/SampleProjectAcceptance/SampleAcceptance.cs` の `PrepareWaterBaseline()`（`BakeWaterResources()` 実行後、`Assets/Resources/WaterSystemSettings.asset` の `_resources.ValidateResources() == true` を検証して保存）を必ず実行してください。
- **実描画寄与の確認**: 水面を非表示にした対照で画素変化（Windows Player で 77,554 画素変化）があることを必ず確認します。

## 3. 保証できた範囲

- **Play Mode / Windows Player 個別検証**:
  - 修正済み候補の個別試験で 6 条件すべて標準と対数の差 **0 画素** で合格。
  - Windows Player で水面非表示対照を実施し、標準・対数ともに **77,554 画素** の描画寄与を確認。

## 4. 既知の不具合・限界・未検証

- **正式統合候補での再測定**: 追跡台帳では導入前標準の撮影条件不足により「判定不能（標準撮影）」が残っています。最新統合候補で導入前標準の再撮影・通常切替・標準復元・Windows Player（標準＋対数の 2 ビルド）の正式受入が必要です。

## 5. 関連証跡

- 全体台帳: `TestResults/SceneParity-20261208/29サンプル.md` / `251シーン受入台帳.csv`
- 外部検証プロジェクト導入契約: [ExternalVerificationProjects.md](../ExternalVerificationProjects.md)
