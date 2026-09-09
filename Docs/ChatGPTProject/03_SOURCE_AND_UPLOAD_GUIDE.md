# Omni — 情報源と追加アップロードガイド

更新日: 2026-08-29

## 情報源の優先順位

ChatGPTが情報の矛盾を見つけた場合は、原則として次の順に信頼します。

1. 現在のC#、HLSL、ShaderLab、asmdef、Unity設定
2. 現在のテストコードと、同じworking copyで再実行したテスト結果
3. `git diff`と直近コミット
4. 日付と状態区分が明確な設計書
5. 追記型の引き継ぎログ、過去の実験記録
6. ファイル名やコメントだけからの推測

文書と実装が異なる場合は、勝手にどちらかを正しいと決めず、`Confirmed / Inferred / Unknown`を分けます。

## 最初にアップロードする5ファイル

- `00_START_HERE.md`
- `01_ARCHITECTURE_AND_WORKFLOWS.md`
- `02_CURRENT_STATUS_AND_DECISIONS.md`
- `03_SOURCE_AND_UPLOAD_GUIDE.md`
- `04_PROJECT_INSTRUCTIONS.md`

`04_PROJECT_INSTRUCTIONS.md`の本文は、ファイルとして置くだけでなくProject Instructionsにも貼り付けてください。

## 論点別の追加ソース

### Logical数値・Transform

- `Assets/Omni/Runtime/Core/Omni.Logical.Scalar.cs`
- `Assets/Omni/Runtime/Core/Omni.Logical.IntRaw.cs`
- `Assets/Omni/Runtime/Core/Omni.Logical.Position3.cs`
- `Assets/Omni/Runtime/Core/Omni.Logical.Vector3.cs`
- `Assets/Omni/Runtime/Omni.Logical.Transform.cs`
- `Docs/Unity座標とLogical座標が一致しない件について.md`

### Radial描画・Camera・Near Clip

- `Assets/Omni/Runtime/RadialCamera.cs`
- `Assets/Omni/Runtime/Render/RadialGlobalRenderSystem.cs`
- `Assets/Omni/Runtime/Render/Omni.Logical.RenderPose.cs`
- `Assets/Omni/Runtime/Sharders/RadialWarp.hlsl`
- `Assets/Omni/Runtime/Sharders/RadialInject.hlsl`
- `Docs/LogicalNearClip仕様.md`
- `Docs/対数(Radial)ビューで巨大な球のper-vertexワープが崩れて見える根本原因と、却下済みの誤仮説.md`

### Material・Shader・VFX変換

- `Assets/Omni/Converter/RadialMaterialConverter.cs`
- `Assets/Omni/Converter/RadialMaterialApplier.cs`
- `Assets/Omni/Converter/RadialSceneMaterialState.cs`
- `Assets/Omni/Editor/Manager/RadialRenderingSwitch.cs`
- `Assets/Omni/Editor/Manager/OmniShaderGenerator.cs`
- `Assets/Omni/Converter/OmniShaderGraphInjector.cs`
- 関連Tests

VFX関連は未追跡ファイルを含むため、相談時には必ず`git status --short`も添付してください。

### Bake・Culling・Batch Rendering

- `Assets/Omni/Editor/Manager/RadialBaker.cs`
- `Assets/Omni/Runtime/Bake/Omni.Rendering.Radial.BakeData.cs`
- `Assets/Omni/Runtime/Bake/RadialBakeSpatialIndex.cs`
- `Assets/Omni/Runtime/Render/RadialCullingSystem.cs`
- `Assets/Omni/Runtime/Render/RadialIndexedRendererCulling.cs`
- `Assets/Omni/Runtime/BatchRendering/RadialBatchRendererAdapter.cs`
- 関連TestsとProfiler出力の要約

### Galaxy

- `Assets/Scenes/Galaxy/Scripts/GalaxyDirector.cs`
- `Assets/Scenes/Galaxy/Scripts/GalaxyShowDefinition.cs`
- `Assets/Scenes/Galaxy/Scripts/GalaxyShot.cs`
- `Assets/Scenes/Galaxy/Scripts/GalaxyMath.cs`
- `Assets/Scenes/Galaxy/Tests/`

### Saturn

- `Docs/Plans/SaturnDemoDesign.md`
- `Docs/Plans/SaturnDemoBaselineProtection.md`
- `Assets/Scenes/Saturn/Scripts/Core/`
- `Assets/Scenes/Saturn/Scripts/Runtime/SaturnDirector.cs`
- `Assets/Scenes/Saturn/Scripts/Runtime/SaturnRadialBatchContentProvider.cs`
- `Assets/Scenes/Saturn/Scripts/Runtime/SaturnRingRenderer.cs`
- `Assets/Scenes/Saturn/Tests/`
- `Assets/Scenes/Saturn/Tests.Gpu/`
- `Assets/Scenes/Saturn/Tests.PlayMode/`
- `Assets/Scenes/Saturn/Tests.Presentation/`

### Editor UX・Scene View

- `Assets/Omni/Editor/Manager/OmniManagerWindow.cs`
- `Assets/Omni/Editor/Overlay/`
- `Assets/Omni/Editor/Viewport/`
- `Assets/Omni/Editor/SceneViewNavigation/`
- `Assets/Omni/Editor/SceneViewOrtho/`
- `Docs/Unity Scene View スケール非依存ナビゲーション最終仕様書.md`

## 安全に追加できる設定ファイル

- `ProjectSettings/ProjectVersion.txt`
- `Packages/manifest.json`
- 必要なasmdef
- 対象SuiteのテストXMLから、秘密情報と不要なstack traceを除いた要約

## 原則アップロードしないもの

| 対象 | 理由 |
| --- | --- |
| `ProjectSettings/ProjectSettings.asset` | 組織ID、クラウドID、プラットフォーム設定、資格情報になり得る値を含むため |
| `.git/` | 履歴DBやローカル情報であり、検討資料として不要 |
| `Library/`、`Temp/`、`obj/` | 再生成可能で巨大、キャッシュや一時情報を含む |
| `UserSettings/`、`.vs/` | 個人環境の設定を含む |
| Scene/Prefab一式 | 巨大なYAMLで信号対雑音比が低い。特定問題に関係する抜粋だけ使う |
| `Assets/Omni/Generated/`一式 | 派生成果物。生成器とmanifestを先に確認する |
| 画像・Profiler capture・ログ一式 | 必要な比較画像と要約だけ選び、パスや環境情報を確認する |
| ライセンス対象の第三者Art/Package | 再配布条件と共有範囲が不明なまま外部共有しない |

ChatGPTの個人向けプランで使用する場合は、データコントロール設定と共有範囲も確認してください。共有Projectでは、参加者がファイルを閲覧・ダウンロードできます。

## 主要ソースマップ

| 関心事 | 最初に見るsymbol |
| --- | --- |
| Logical数値 | `Omni.Logical.Scalar`, `Omni.Logical.IntRaw`, `Omni.Logical.Precision` |
| 論理階層 | `Omni.Logical.Transform`, `Omni.Logical.TransformHierarchy` |
| Camera設定 | `RadialCamera`, `RadialSettings` |
| Camera別描画 | `RadialGlobalRenderSystem.ApplyForCamera` |
| カリング | `RadialCullingSystem`, `RadialIndexedRendererCulling` |
| Render pose | `Omni.Logical.RenderPose`, `Omni.Logical.RenderProxyRegistry` |
| Bake | `RadialBaker`, `Omni.Rendering.Radial.BakeData`, `RadialBakeSpatialIndex` |
| 大量描画 | `RadialBatchRendererAdapter`, `IRadialBatchContentProvider` |
| 変換 | `RadialMaterialConverter`, `RadialMaterialApplier` |
| Unity/Radial切替 | `RadialRenderingSwitch` |
| 検証・復旧 | `OmniValidator`, `OmniRepairDanglingMaterials`, `OmniGuidManifest` |
| Galaxy | `GalaxyDirector`, `GalaxyShowDefinition` |
| Saturn | `SaturnDirector`, `SaturnDefinition`, `SaturnRadialBatchContentProvider` |

## 文書の鮮度に関する注意

- `Docs/session-handoff-prompt.md`は2026-08-01以降の重要な障害履歴を含みますが、冒頭の残課題が後続セクションで解決されている場合があります。全文を時系列で読む必要があります。
- `Docs/RadialGenerator_v1.md`〜`v3.md`は設計の変遷確認に使い、現行APIの正本にはしません。
- `Docs/Plans/SaturnDemoDesign.md`は高密度な設計資料ですが、working copyでも変更中です。
- テストXMLは実行時点の証拠です。コード変更後は再実行結果を優先します。
