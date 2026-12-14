# Shader Graph 17.6.0 Samples（コーパス ID: `shadergraph`）

## 1. 概要・対象シーン

- **公式プロジェクト**: Unity 公式 `com.unity.shadergraph` 17.6.0 Package Manager サンプル（FeatureExamples / ParticleShaders / ProductionReady / Terrain / UI、全 10 シーン）

| コーパス ID | シーンパス | 前回整理 | 現行/追跡の状況 | 備考・対象外理由 |
| --- | --- | --- | --- | --- |
| `shadergraph` | `Assets/Samples/Shader Graph/17.6.0/FeatureExamples/Scenes/BiRPFeatureExamplesScene.unity` | 未実行 | 対象外 | Built-in Render Pipeline sample outside URP support |
| `shadergraph` | `Assets/Samples/Shader Graph/17.6.0/FeatureExamples/Scenes/HDRPFeatureExampleScene.unity` | 未実行 | 対象外 | HDRP sample outside URP support |
| `shadergraph` | `Assets/Samples/Shader Graph/17.6.0/FeatureExamples/Scenes/URPFeatureExamplesScene.unity` | 未実行 | 合格（人間確認） | 標準工程が停止したため画像判定を実行できなかった |
| `shadergraph` | `Assets/Samples/Shader Graph/17.6.0/ParticleShaders/HDRP_Particles_Shaders.unity` | 未実行 | 対象外 | HDRP sample outside URP support |
| `shadergraph` | `Assets/Samples/Shader Graph/17.6.0/ParticleShaders/URP_Particles_Shaders.unity` | 未実行 | 合格 | 標準工程が停止したため画像判定を実行できなかった |
| `shadergraph` | `Assets/Samples/Shader Graph/17.6.0/ProductionReady/Scenes/HDRPProductionReadyShaders.unity` | 未実行 | 対象外 | HDRP sample outside URP support |
| `shadergraph` | `Assets/Samples/Shader Graph/17.6.0/ProductionReady/Scenes/URPProductionReadyShaders.unity` | 未実行 | 合格（人間確認） | 標準工程が停止したため画像判定を実行できなかった |
| `shadergraph` | `Assets/Samples/Shader Graph/17.6.0/Terrain/Scenes/TerrainHDRP.unity` | 未実行 | 対象外 | HDRP sample outside URP support |
| `shadergraph` | `Assets/Samples/Shader Graph/17.6.0/Terrain/Scenes/TerrainURP.unity` | 未実行 | 人間確認待ち | 標準工程が停止したため画像判定を実行できなかった |
| `shadergraph` | `Assets/Samples/Shader Graph/17.6.0/UGUIShaders/Scenes/UISampleScene.unity` | 未実行 | 合格 | 標準工程が停止したため画像判定を実行できなかった |

## 2. 再インポート時の注意点・必須手順

- **URP 対象外 5 シーンの除外が必須**:
  - 公式サンプルには **Built-in RP 1 シーン** と **HDRP 4 シーン** が混在し、URP プロジェクトへインポートすると HDRP 側で欠落スクリプト（3 / 3 / 18 / 3 件）が発生して標準工程が停止します。
  - 再インポート・検証時は `Tools/SampleProjectAcceptance/work_plan.py` の `UNSUPPORTED_SAMPLE_SCENES` に従い、以下 5 シーンを明確に対象外として除外してください：
    - `BiRPFeatureExamplesScene.unity`（Built-in RP）
    - `HDRPFeatureExampleScene.unity`（HDRP）
    - `HDRP_Particles_Shaders.unity`（HDRP）
    - `HDRPProductionReadyShaders.unity`（HDRP）
    - `TerrainHDRP.unity`（HDRP）

## 3. 保証できた範囲

- **Editor（URP 対象 5 シーン）**:
  - 独立した標準撮影の再現性とスクリプト欠落 0 件を確認済み。
  - 追跡計測では 4 シーン（`URPFeatureExamplesScene`, `URP_Particles_Shaders`, `URPProductionReadyShaders`, `UISampleScene`）が合格（機械 2 + 人間確認 2）。
  - 全 5 シーンで標準復元（`restore`）が全 RGB 一致することを確認。

## 4. 既知の不具合・限界・未検証

- **`TerrainURP.unity` の対数化地形欠落**: 署名済み候補 `877d7f5d...` の追跡計測で、対数化時に地形が欠落して **150,820 画素差** が発生（標準復元は全 RGB 一致）。`RadialTerrainPatchRegistry` と native Terrain 判定の切り分け、および今回の `C10` 適用後での再検証が未完了。
- **Windows Player**: 正式受入未完了。

## 5. 関連証跡

- 全体台帳: `TestResults/SceneParity-20261208/29サンプル.md` / `251シーン受入台帳.csv`
- 外部検証プロジェクト導入契約: [ExternalVerificationProjects.md](../ExternalVerificationProjects.md)
