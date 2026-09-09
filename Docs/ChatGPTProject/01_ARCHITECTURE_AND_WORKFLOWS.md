# Omni — アーキテクチャと主要ワークフロー

更新日: 2026-08-29  
記述区分: 実装から確認できる構造を中心にした要約

## 技術スタック

| 項目 | 現在値 | 根拠 |
| --- | --- | --- |
| Unity | 6000.5.10f1 | `ProjectSettings/ProjectVersion.txt` |
| Render Pipeline | URP 17.5.0 | `Packages/manifest.json` |
| Input | Input System 1.20.0 | `Packages/manifest.json` |
| 主な追加Package | Cinemachine 3.1.6、Splines 2.9.0、Timeline 1.8.13、VFX Graph 17.5.0 | `Packages/manifest.json` |
| テスト | Unity Test Framework 1.7.0 / NUnit | `Packages/manifest.json`、各Tests asmdef |
| 主言語 | C#、HLSL、ShaderLab、Shader Graph | `Assets/Omni/` |

`Assets/Omni`には305個のC#ファイルがあり、調査時点でテスト系93、Runtime非テスト82、Editor非テスト119でした。これは規模の目安であり、生成コードや分類境界により変動します。

## 中核となる概念

### Logical座標

`Omni.Logical.Scalar`、`Omni.Logical.Position3`、`Omni.Logical.Vector3`、`Omni.Logical.Quaternion`などが、通常のUnity `float`座標とは別の論理空間を表します。

- `Omni.Logical.Scalar`は独自のraw整数表現と固定小数点精度を使います。
- `Omni.Logical.Transform`は論理TRSとUnity `Transform`の橋渡しをします。
- `float`への変換は表示や物理Proxyなど有限範囲の境界でのみ行い、論理状態の正本にはしません。
- 桁落ちを伴う変換や、絶対world座標を不用意にGPUへ渡す設計は避ける必要があります。

主な根拠:

- `Assets/Omni/Runtime/Core/Omni.Logical.Scalar.cs`
- `Assets/Omni/Runtime/Core/Omni.Logical.Position3.cs`
- `Assets/Omni/Runtime/Omni.Logical.Transform.cs`
- `Docs/Unity座標とLogical座標が一致しない件について.md`

### Radial投影とカメラ相対描画

`RadialCamera`がNear/Farや投影モードを持ち、`RadialGlobalRenderSystem`がカメラごとの描画パケットを解決し、Renderer、Terrain、MaterialPropertyBlock、Shader側へ必要な情報を渡します。

Radial変換は、広大な論理距離を有限の表示空間へ写像します。画面上の位置、深度、法線、カリング、Scene Viewの選択やPickingを同じ契約に揃える必要があり、単純な頂点位置変更だけでは完結しません。

主な根拠:

- `Assets/Omni/Runtime/RadialCamera.cs`
- `Assets/Omni/Runtime/Render/RadialGlobalRenderSystem.cs`
- `Assets/Omni/Runtime/Render/RadialCullingSystem.cs`
- `Assets/Omni/Runtime/Sharders/RadialWarp.hlsl`
- `Assets/Omni/Runtime/Sharders/RadialInject.hlsl`

### Bake、カリング、Batch Rendering

静的な論理Boundsと遠距離グループはBakeデータへ変換され、カメラごとの可視性判定に使われます。大量のリング粒子などは`BatchRendererGroup`ベースのAdapterへ渡す経路があります。

主な根拠:

- `Assets/Omni/Editor/Manager/RadialBaker.cs`
- `Assets/Omni/Runtime/Bake/Omni.Rendering.Radial.BakeData.cs`
- `Assets/Omni/Runtime/Bake/RadialBakeSpatialIndex.cs`
- `Assets/Omni/Runtime/Render/RadialIndexedRendererCulling.cs`
- `Assets/Omni/Runtime/BatchRendering/RadialBatchRendererAdapter.cs`
- `Assets/Scenes/Saturn/Scripts/Runtime/SaturnRadialBatchContentProvider.cs`

### 既存アセットのRadial対応

Editor側は、既存Material、手書きShader、Shader Graph、Terrain、VFXを検査し、Radial対応版の生成、適用、復元、検証を行います。

- `RadialMaterialConverter`: MaterialとShader Graphの変換
- `RadialMaterialApplier`: Sceneへの適用と復元
- `OmniShaderGenerator` / `OmniShaderGraphInjector`: Shader生成・注入
- `RadialRenderingSwitch`: Unity描画とRadial描画の切替、失敗時Rollback
- `OmniGuidManifest`: 再生成物のGUID安定化
- `OmniValidator`: SceneやMaterialの不整合検出

生成物を削除して再生成した場合もScene参照を壊さないことが重要な不変条件です。

## モジュール構成

| Assembly | 主責務 |
| --- | --- |
| `Radial.Runtime` | Logical数値、Transform、RadialCamera、描画、カリング、Bakeランタイム |
| `Omni.BatchRendering.Runtime` | BatchRendererGroup、GPUレイアウト、view単位の描画 |
| `Omni.Celestial.Core` | 天体カタログとSaturn ring snapshot |
| `Omni.Sequencer.Runtime` | Logical pose/lightのBakeとTimeline連携 |
| `Omni.Converter` | Material、Shader Graph、VFXのEditor変換 |
| `Omni.Editor` | Scene View、Navigation、Overlay、設定、診断 |
| `Omni.Manager` | 統合管理UI、生成、適用、切替、検証、性能計測 |
| `Omni.Galaxy.Runtime/Editor/Tests` | Galaxyデモの定義、Director、表示、検証 |
| `Omni.Saturn.Core/Runtime/Editor/Tests` | Saturnデモの純粋計算、実行、Editor生成、各テスト層 |

## 主要ワークフロー

```text
[Authoring / Existing URP Assets]
            |
            v
[Scan] -> [Convert / Inject] -> [Generated Assets + GUID Manifest]
            |                              |
            +----------> [Apply / Revert] -+
                                           |
                                           v
[Logical World] -> [Bake / Runtime Registry] -> [Camera-relative Radial packet]
                                                       |
                         +-----------------------------+------------------+
                         v                             v                  v
                 [Renderer/Terrain]            [BRG/GPU batches]   [Scene View]
                         |                             |                  |
                         +--------------> [URP / HLSL] <-----------------+
                                                |
                                                v
                                      [Image + Depth + Diagnostics]
```

### デモ実行

- Galaxyは`GalaxyShowDefinition`、`GalaxyShot`、`GalaxyDirector`を中心に、既存の太陽系デモとカメラ演出を構成します。
- SaturnはCoreの純粋計算、RuntimeのDirector・ring renderer・batch provider、Presentationの字幕・音声・フレームを分離しています。
- Saturn設計はGalaxyを正本として再利用しつつ、極端なリング粒子数と複数スケール帯の検証を追加する方針です。

## 設計上の不変条件

1. Logical値を通常のUnity `float` world値へ早期に潰さない。
2. Radial有効時と無効時の両方で、同じShader契約が安全に縮退する。
3. Camera、Game View、Scene View、Picking、Depth、Shadow、Cullingの空間規約を揃える。
4. Generated assetsのGUIDとScene参照を再生成後も維持する。
5. 既存Materialの質感、RenderQueue、Keywords、Pass、プロパティを可能な限り保持する。
6. Galaxyの既存挙動を保護し、Saturn固有機能を共通基盤へ無条件に逆流させない。
7. 正しさの判定は静止画の色差だけに依存せず、深度、論理値、カメラ別状態、可視集合、性能Counterも使う。

## 現時点での境界

- Omniの中核はゲーム固有ルールではなく、極端スケールを扱うUnity基盤です。
- Galaxy/Saturnは基盤のConsumerであり、同時に回帰検証用の代表Sceneです。
- `Assets/SharedAssets`や各デモのArt資産は依存素材であり、Omni中核の設計正本ではありません。
- `Assets/Omni/Generated`は派生成果物です。設計判断では生成器とmanifestを先に確認します。

