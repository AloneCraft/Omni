# Shading Rate / MDI / LOD Demo（コーパス ID: `shadingrate`）

## 1. 概要・対象シーン

- **サンプル概要**: Variable Rate Shading / Multi-Draw Indirect (MDI) / LOD 検証サンプル（全 2 シーン: `Assets/ThirdParty/ShadingRateDemo/Scenes/LOD.unity`, `MDI-Demo.unity`）

| コーパス ID | シーンパス | 前回整理 | 現行/追跡の状況 | 備考・対象外理由 |
| --- | --- | --- | --- | --- |
| `shadingrate` | `Assets/ThirdParty/ShadingRateDemo/Scenes/LOD.unity` | 不合格 | 合格 | 画像の一致を記録したが、保存画像の追加検証で草の寄与は0画素だった |
| `shadingrate` | `Assets/ThirdParty/ShadingRateDemo/Scenes/MDI-Demo.unity` | 不合格 | 人間確認待ち | 標準との画像比較で許容画素数を超過した |

## 2. 再インポート時の注意点・必須手順

- **`LOD.unity` の再インポート必須修正（`PrepareLodMeshMaterial`）**:
  - **症状**: 原本の `LOD.unity` では静的メッシュ `Assets/ThirdParty/ShadingRateDemo/Grassland/Mesh/GrassLOD1.obj` に、本来 `MDI-Demo` 用の間接描画バッファを前提とする材質（GUID `37232c80c4211a34d8ec9a528f03bce2`）が誤って割り当てられており、単独シーンでは草が描画されません（過去、未描画のまま 0 画素一致で誤合格した事例あり）。
  - **必須手順**: `Tools/SampleProjectAcceptance/SampleAcceptance.cs` の `PrepareLodMeshMaterial` を実行（または手動で以下を実施）：
    1. `Universal Render Pipeline/Unlit` で `Assets/ThirdParty/ShadingRateDemo/Grassland/Materials/GrassLOD1Mesh.mat` を作成。
    2. `_BaseMap` に草インポスターテクスチャ（GUID `1d951b04c5faa4f3b802456ca3029612`）、`_Cull = Off`、`_AlphaClip = 1`、`_Cutoff = 0.4`、`_ALPHATEST_ON`、`RenderType = TransparentCutout`、`renderQueue = AlphaTest` を設定。
    3. `LOD.unity` 内の `GrassLOD1.obj` の `MeshRenderer.sharedMaterial` を差し替えて保存する。
- **`MDI-Demo.unity` の注意点**: 古い生成物を再利用すると `116,715 画素差` が出るため、必ず最新変換器で同一 GUID へ正規再生成します。

## 3. 保証できた範囲

- **標準撮影（実描画寄与の確認）**:
  - `MDI-Demo.unity`: 草の寄与 120,246 px、トラクターの寄与 8,741 px、再表示 0 px 差、草 19 株の LOD 切替（4.8m で LOD0 / 20.8m で LOD1）を確認。正規再生成後の対数比較は **224 画素**（上限 230 以内）、標準復元 **0 画素**。
  - `LOD.unity`: 上記材質補正後、標準で草の寄与 **29,294 画素** と再表示の完全一致を確認。

## 4. 既知の不具合・限界・未検証

- **`LOD.unity` 補正後の対数化・復元・Windows Player**: 材質補正済みコピーでの対数化・標準復元・Windows Player の正式受入が未完了（台帳上 `LOD.unity` は「人間確認待ち」）。

## 5. 関連証跡

- 全体台帳: `TestResults/SceneParity-20261208/29サンプル.md` / `251シーン受入台帳.csv`
- 外部検証プロジェクト導入契約: [ExternalVerificationProjects.md](../ExternalVerificationProjects.md)
