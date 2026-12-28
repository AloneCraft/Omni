# 検証済み公式・外部サンプルプロジェクト一覧（再インポート手順・保証範囲・限界）

このフォルダーは、Omni の互換性・描画同等性テストで実際にインポート・検証した公式および外部サンプルプロジェクト（全 29 コーパス・251 シーン枠）について、**公式パッケージを再インポートしても同じ手順で再現・修正できるように**、プロジェクトごとの注意点・原本修正点・保証範囲・既知の不具合・限界を整理した正本です。

- 外部サンプルの導入規約（既定パス維持・GUID 非破壊・`Assets/Radial` 分離）は [ExternalVerificationProjects.md](../ExternalVerificationProjects.md) を参照してください。
- 共通の検証導線と採点基準は [Verification.md](../Verification.md) および `Tools/SampleProjectAcceptance/visual-policy.json`（RGB `>16` ≤ 0.1%、CIEDE2000 5 指標上限）を正本とします。
- 実行履歴・Run ID・生データ台帳は `TestResults/SceneParity-20261208/29サンプル.md` および `251シーン受入台帳.csv` に記録されています。

## プロジェクト別ドキュメント一覧（17 文書 / 29 コーパス / 251 シーン枠）

| 公式・外部プロジェクト名 | コーパス ID | シーン枠 | 再インポート時の主な注意点・修正点 | 文書 |
| --- | --- | ---: | --- | --- |
| Fantasy Kingdom 3D Sample Project 1.1.0 | `fantasy` | 4 | 品質別 URP 割当、原本 `FogController` / `RuntimeLoader` / `StatsCanvasController` 不具合、`VFXTestScene` 床素材欠落、APV 待機 | [FantasyKingdom.md](FantasyKingdom.md) |
| Unity URP 3D Sample Template | `base` | 5 | `QualityInitialization.cs`（OpenGL 用 "PC Low" 参照）、`Terminal` の固定時刻、`Oasis` 反射プローブ | [URP3DSample.md](URP3DSample.md) |
| URP Package Samples 17.6.0 | `urp` | 18 | `PackageSamplesURPAsset` 切替、`Forward+` メモリ上切替、`3DText.shader` 代替、`KeepFrame`/`TrailEffect`/`GlitchEffect` | [URPPackageSamples.md](URPPackageSamples.md) |
| Cinemachine 6.6.0 Samples | `cinemachine`, `cmnosprite`, `cmnosprite660` | 53 (19+17+17) | 2D/3D 混在、5 シーン境界の既承認 8 画素 ΔE00 許容 | [CinemachineSamples.md](CinemachineSamples.md) |
| URP ConversionTests（11 構成） | `convdecal`, `convssao`, `convfplus`, `convfwd`, `convlarge`, `convrg`, `convsss`, `convsssfp`, `convsssfwd`, `convsssoff`, `convxr` | 124 | `Decals`/`SSAO` の URP Package Samples 依存参照、`GlitchEffect`/`LargeWorld`/`PaintSplat` | [URPConversionTests.md](URPConversionTests.md) |
| Shader Graph 17.6.0 Samples | `shadergraph` | 10 | HDRP 4・Built-in 1 シーンは対象外（欠落スクリプトあり）、`TerrainURP` 対数化欠落 | [ShaderGraphSamples.md](ShaderGraphSamples.md) |
| Visual Effect Graph 17.6.0 Learning Templates | `vfx` | 2 | HDRP 1 シーンは対象外、Play Mode 遷移時間と TAA 履歴固定 | [VFXGraphLearningTemplates.md](VFXGraphLearningTemplates.md) |
| Unity Toon Shader 0.16.1-preview (URP) | `toon` | 18 | `MirrorTest` の鏡面 UV、`KageBall` 輪郭投影。0.15.1-preview は URP 17.7 で使えない | [UnityToonShader.md](UnityToonShader.md) |
| Measured Materials Library URP | `mml` | 2 | Windows 260 文字超の長いパスでの Mono I/O 注意 | [MeasuredMaterialLibraryURP.md](MeasuredMaterialLibraryURP.md) |
| URP Water System 3.0.0 | `water` | 1 | 初回インポート後の `WaterSystemSettings.asset` リソース生成（`PrepareWaterBaseline`）必須 | [URPWaterSystem.md](URPWaterSystem.md) |
| URP Renderer Shader User Value Samples | `rsuv` | 2 | `Agora` の `BodyRSUV` 乱数シード固定（`SampleRsuvInput`）と個体状態一致確認 | [RendererShaderUserValueSamples.md](RendererShaderUserValueSamples.md) |
| URP Fullscreen Fog Sample | `urpfog` | 2 | `TransparentScene` の Base/Overlay ターゲット共有と Overlay 有無対照 | [URPFog.md](URPFog.md) |
| Volumetric Fog Tests | `volumetric` | 2 | 透視・正投影とも霧の有無対照が必要 | [VolumetricFogTests.md](VolumetricFogTests.md) |
| Grass Instancer (Terrain Tools) | `grass` | 1 | Play Mode / Player の通常視点と近接視点、影・アスペクト比一致、シェーダー再インポート後の Compute バッファ | [GrassInstancer.md](GrassInstancer.md) |
| Per-Object Outline RenderGraph | `outline` | 1 | 不透明面とマスクの深度統一、輪郭有無対照、境界 6 画素の ΔE00 限界 | [PerObjectOutlineRenderGraph.md](PerObjectOutlineRenderGraph.md) |
| Shading Rate / MDI / LOD Demo | `shadingrate` | 2 | `LOD.unity` の `GrassLOD1.obj` 間接描画用材質を通常 Unlit 材質へ置換する前処理必須 | [ShadingRateDemo.md](ShadingRateDemo.md) |
| Keijiro Duotone | `duotone` | 4 | 外部 `jp.keijiro.*` パッケージ依存、全 4 シーン Editor 検証済み | [Duotone.md](Duotone.md) |

## 共通の記載ルール

各文書では以下を明確に区別して記載しています。

1. **再インポート時の手順・原本修正点**: 公式パッケージを再インポートした直後に必ずやり直す必要がある設定・前処理・原本バグパッチ。
2. **Omni 側で修正・保証した範囲**: 実際に検証済みの Unity / URP バージョン、シーン、Editor / Player 範囲、標準復元・再適用の結果。
3. **既知の不具合・限界・未検証**: 公式原本の欠陥、Unity / URP の仕様差、対数描画の数値・設計上の限界、および未完了の正式受入範囲。
