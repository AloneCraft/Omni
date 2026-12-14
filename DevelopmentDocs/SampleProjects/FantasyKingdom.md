# Fantasy Kingdom 3D Sample Project 1.1.0（コーパス ID: `fantasy`）

## 1. 概要・対象シーン

- **公式プロジェクト**: Unity Technologies 公式 `Fantasy Kingdom 3D Sample Project 1.1.0`（Asset Store 配布 `.unitypackage`、検証原本アーカイブ SHA-256 `60347d0576dbb7d36ee568a98b503d09254075b76aa873997f0ae1ab11ab4c34`）
- **主な使用機能**: URP Forward+、Adaptive Probe Volumes (APV)、VFX Graph（煙・雲・水しぶき・鳥・葉）、SpeedTree 8/9 & CustomTree、Shader Graph（水面・草・Fullscreen Fog 2 種）、Cinemachine、GPU Resident Drawer (GRD)、STP (Spatial-Temporal Post-Processing)、Terrain
- **確認済み環境**: Unity `6000.6.8f1` / `6000.6.12f1`、URP `17.6.0`、Windows x64 / D3D12
- **対象シーン（4 シーン）**:
  1. `Assets/ThirdParty/FantasyKingdom/Scenes/Loader.unity`（ブートストラップ UI・カメラ 0・加算ロード元）
  2. `Assets/ThirdParty/FantasyKingdom/Art/FX/VFX_Files/VFXTestScene.unity`
  3. `Assets/ThirdParty/FantasyKingdom/Scenes/Demo.unity`（主検証シーン）
  4. `Assets/ThirdParty/FantasyKingdom/Scenes/SampleScene.unity`

---

## 2. 再インポート時の必須手順・原本修正点

公式パッケージを再インポートすると、以下の環境設定漏れ・原本スクリプト不具合が**毎回再発**します（Omni を導入していない純粋な標準 Unity でも発生します）。

### 2.1 インポート直後の必須設定（URP パイプライン割当）
- `Tools/SampleProjectAcceptance/SampleAcceptance.cs` の `PrepareFantasyLoaderPipeline` と同等の設定が必要です。
- Quality Tiers（`Mobile Low` / `Mobile High` / `PC Low` / `PC High`）に対して、それぞれ `Assets/ThirdParty/FantasyKingdom/URP/Settings/{Mobile Low,Mobile High,Desktop Low,Desktop}.asset` を割り当て、`GraphicsSettings.defaultRenderPipeline` を現在の品質レベルと一致させます。
- 各 Renderer 資産に `HeightFog` と `CubeMapFog`（いずれも `FullScreenPassRendererFeature`）が有効かつ材質割当済みであることを確認します。
- Omni の一括変換時は、`Loader.unity` にカメラと Renderer が存在しないため、受入ツールでは `-acceptanceDeferFantasyLoader 1` を指定して他シーンを先に変換します。

### 2.2 原本スクリプト不具合の修正手順（Play Mode / Windows Player で公平比較する場合）
以下の 3 箇所は **Fantasy 原本側の不具合** であり、Omni の汎用コードへは混入していません。公式サンプルを再インポートしたあと、Player 比較や長時間 Play Mode 検証を行う場合は、`TestResults/RawReview103-668/gemini-final-612/patches/02-fantasy-original-fixes.patch` または以下の手動修正を適用してください。

1. **`Assets/ThirdParty/FantasyKingdom/Scripts/Fog/FogController.cs`**（**原因 C4**: 最大約 92 万画素の全面明度差）
   - **症状**: `LerpFogMaterialsForFreeCam`（L175–191）の `while (time < LerpTime)` ループ終了後、レンズと Volume には終点値を代入する一方、`HeightPass.passMaterial` と `CubePass.passMaterial` には `t = 1` を書き込まず終了するため、直前の `Time.deltaTime` 刻みに依存した途中値（例: `CubeMapFog` 係数 `0.00051` や `0.00151`、本来は `0.0003`）が残留します。また `StartLerpFog`（L133）で `StopCoroutine(LerpFogMaterialsForFreeCam(...))` と新しい `IEnumerator` を渡しており既存コルーチンが止まりません。`ZoomDone`（L116–127）にも霧材質の終点反映がありません。
   - **修正**:
     - `StartLerpFog`: `StopCoroutine(lerpRoutine);` に変更する。
     - `LerpFogMaterialsForFreeCam` の `while` 直後に以下を追加:
       ```csharp
       HeightPass.passMaterial.Lerp(fromHeight, toHeight, 1f);
       CubePass.passMaterial.Lerp(fromCube, toCube, 1f);
       ```
     - `ZoomDone` で `args.data.HeightFogMaterial` / `args.data.CubeMapFogMaterial` を `CopyPropertiesFromMaterial` で終点反映する。

2. **`Assets/ThirdParty/FantasyKingdom/Scripts/RuntimeLoader.cs`**（**原因 C5a**: `Loader` 画面の暗幕残留）
   - **症状**: `FadePanel`（L45–51）が `while (time < 1)` 終了後に `group.alpha = 0f;` を設定しないため、`alpha = 0.045〜0.068` の半透明フェード幕が残留します。
   - **修正**: `while` ループ直後に `group.alpha = 0f;` を追加する。

3. **`Assets/ThirdParty/FantasyKingdom/Scripts/StatsCanvasController.cs`**（**原因 C5b**: 共有 URP アセット破壊と APV 例外）
   - **症状**: `OnDestroy()`（L144–152）が共有の `UniversalRenderPipelineAsset` へ `urp.gpuResidentDrawerMode = GPUResidentDrawerMode.InstancedDrawing;` および `urp.renderScale = renderScale;`（0.5）を強制上書きします。シーン遷移を跨いで GRD 設定が変わると URP `ProbeVolumeBakingSet.ResolveSharedCellData` で `ArgumentException: An item with the same key has already been added. Key: 38` が発生してクラッシュする場合があります。
   - **修正**: `OnDestroy()` 内の `urp.gpuResidentDrawerMode` と `urp.renderScale` の書き換えを削除する。

### 2.3 受入ハーネス側の注意点（APV 非同期ストリーミング待機: **原因 C6**）
- Fantasy は Adaptive Probe Volumes（46 セル、`CellProbeOcclusionData.bytes` 含む）を使用します。URP は 1 フレームあたり少数セルずつしか GPU へ転送しないため、固定 4 秒実時間待機（`SamplePlayerAcceptance.cs` L1209）では低 FPS 起動時に転送未完了のまま撮影され、**純粋な標準 Unity 同士でも 202,534 画素（対数側で最大 269,223 画素）**の影抜け・青み明度上昇が発生します。
- 撮影前に `ProbeReferenceVolume.instance.SetNumberOfCellsLoadedPerFrame(100)` と `while (apv.hasUnloadedCells) yield return null;` を待つことで全起動で解消します（参考パッチ: `03-sample-harness-apv-wait.patch`）。

---

## 3. Omni 側で修正済み・保証できた範囲

Omni Core コミット `fb0025e5b`（ランタイム 4 件修正: **C1** `LODGroup` BRG 除外、**C3** 狭近クリップ分離投影＋`mappedCulling` 維持、**C9** BRG 負スケール `FlipWinding`、**C10** `HasContainingCullingOverride` 時の Native Terrain 許可）および既存の Fullscreen `Linear01`・BRG `UserPropertyMetadata`・VFX 専用セマンティクス修正により、以下を検証・保証しています。

### 3.1 Unity 6000.6.12f1 Editor Game View（640×360、Physical Camera、`t=1s/2s`）
- **`Demo.unity`**:
  - 修正前（`s612product` 相当）: RGB `>16` = `1,192 px (0.517%)`、`mean ΔE00 = 0.35783`、`max = 24.017`（6 項目すべて不合格）。
  - 修正後（`gemini-final-612`, Core `a99913dd...`）: **RGB `>16` = `34 px (0.015%)`（基準 230 px 合格、97.1% 削減）**、`mean ΔE00 = 0.03084`（合格）、`≥1 = 0.00338`（合格）、`≥2 = 0.00084`（合格）、`≥5 = 0.00023`（合格）。岩肌影ずれ 119 px → **0 px**、Terrain 輪郭差 849 px → **0 px**。
- **標準復元 (`restore`)**: 全 4 シーン撮影で **0 画素差 / `ΔE00 = 0.00000`（完全復元）**。
- **対数再適用 (`reenter`)**: `Demo` = **35 画素 (0.015%)**、`mean ΔE00 = 0.03089` で再現確認（A→B→A→B 往復完了）。
- **`SampleScene.unity`**: 全工程 **0 画素差 / `ΔE00 = 0.00000`（完全合格）**。

### 3.2 Windows x64 D3D12 Player（1280×720、`t=1s`）
- **通常変換・ビルド・独立起動**: `convert` / `restore` / `reenter` / `build` / 独立 2 起動の全ログで C# エラー 0・Shader エラー 0・新規例外 0。
- **Scene BRG と Legacy の同等性（C1 + C9 修正後）**: 鏡像岩柱 `(780..960, 580..720)` が完全復帰し、4,410 件の `LODGroup` 重複描画が解消。公平条件での `対数 BRG vs 対数 Legacy` 差は **3,246 px (0.352%)** となり、純粋標準 Unity の再起動ノイズ（**3,532 px**）未満へ収束。
- **未改修原本での改善**: `s612f4(標準)` 対 `gemini-final-612(対数)` で `Demo` `137,480 → 98,479 px`（同一起動間差 `877,835 → 3,738 px`）、`Loader` `119,956 → 88,003 px`、`SampleScene` **0 px（合格）**。
- **公平条件（C4/C5/C6 整合・GRD=OFF 統一、`gemini-p2-b5-c9c10`）**: `Demo` `std vs radial BRG` = **13,777 px (1.495%)**, `lumaMean = +0.02`。
- **`VFXTestScene.unity` の対数カメラ・VFX 変換**: `VFX_ChimneySmoke` / `VFX_Clouds` / `VFX_CloudsWisp` の専用セマンティクス変換成功、`Main Camera` で `radialCameraObserved=true / radialCameraEnabled=true` を確認。

---

## 4. 既知の不具合・限界・対象外

| 区分 | 内容 | 影響と扱い |
| --- | --- | --- |
| **公式原本の素材欠落（C8）** | `VFXTestScene.unity` の `Plane` が参照する材質 GUID `17b0187c8b12d474fb6aeb1aa150a790`（Local File ID `239378781582670930`）が公式アーカイブに存在しない | `Hidden/InternalErrorShader`（未変換）となり Editor `97,494 px` / Player `390,916 px` / `Loader` `20,794 px` のマゼンタ差を生む。**素材欠落のため判定不能（`Unavailable`）**。 |
| **Unity GRD と Omni MPB の構造非対称（C2）** | `Desktop.asset` の `GPUResidentDrawerMode=InstancedDrawing` は標準 Unity 同士でも `GRD=OFF` と 21,000〜34,000 px 異なる。Omni は `_RadialGlobal_UseRadialTransform=-1` の MPB を付与するため Unity GRD 対象外となり CPU 経路（`GRD=OFF` 相当）へ退避する | 未改修の標準 Player（GRD=ON）と対数 Player を直接比較すると 21k〜34k px の差が構造的に残る。また `GPU Occlusion Culling` は Radial 写像と非併用（既知ログ通知）。 |
| **Editor 残差 7 画素の `max ΔE00` 超過** | Editor Demo 34 画素のうち 7 画素（`0.003%`、噴水広場周辺の花草・葉と Terrain 交差部）で `max ΔE00 = 17.741`（上限 12.788）が残る | 24-bit 対数深度（`SV_Depth`）と標準 24-bit 線形深度の 1-ULP 境界反転による数値限界（物理透視ラスタ全展開でも不変）。RGB および CIEDE2000 他 4 指標は合格。 |
| **Player 遠方 Terrain の LOD 差** | Player の Gameplay Camera は `camFar = 500m < Terrain 最遠 916.75m` のため、宇宙・遠方 Terrain 可視性の不変条件を守り `RadialTerrainPatchRegistry` (LOD0) を維持する | 標準（Native Terrain `heightmapPixelError=8`）との間で画面上端に約 9,000 px の輪郭差が残る。 |
| **純粋標準 Unity の再起動揺らぎ（C7）** | SpeedTree C++ 風・TAA・LOD CrossFade により、C4/C5/C6 をすべて整合した純粋標準 Unity の独立再起動でも `3,034〜3,532 px (0.33〜0.38%)` 変動する | Player の現行 RGB 上限 `921 px (0.1%)` を純粋標準 Unity 自身が満たせないため、Player 自動採点は揺らぎ下限を考慮する必要がある。 |

---

## 5. 関連証跡

- 調査台帳: `TestResults/SceneParity-20261208/29サンプル.md`
- 比較 WebP: `TestResults/Review103-668/WebP/いくつかの手法/Gemini-FantasyParity/`
- 分離パッチ一式: `TestResults/RawReview103-668/gemini-final-612/patches/`（`01-omni-core-product-fixes.patch`, `02-fantasy-original-fixes.patch`, `03-sample-harness-apv-wait.patch`）
- ランタイム製品コミット: `fb0025e5b`（EditMode 76/76 合格、宇宙スケール 8/8 合格）
