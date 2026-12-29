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
以下の3箇所は Fantasy 原本側の調査対象です。正式受入には未改修原本を使います。変更の影響を切り分ける場合は、隔離した診断用コピーに限って `TestResults/RawReview103-668/gemini-final-612/patches/02-fantasy-original-fixes.patch` または以下の手動修正を使い、原本での正式結果と別に記録します。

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

### 2.3 受入ハーネスでの APV 読み込みの調査（C6）
- Demo のベイクには Adaptive Probe Volumes の46セルが入っています。過去の Windows Player の独立起動では、撮影前に実時間で4秒待機した条件でも、標準同士で202,534画素、対数同士で最大269,223画素の差が報告されました。撮影時に必要なセルの転送が間に合わなかった可能性があり、撮影フレームでの APV の状態を調べています。
- 参考パッチ `03-sample-harness-apv-wait.patch` は不採用です。Core RP 17.6.0 と17.7.0の内部プロパティ `hasUnloadedCells` を直接参照してコンパイルに失敗します。公開 API への100セルの設定は上限10に丸められ、共有設定を変更します。
- 6.6.12f1 の標準 Windows Player では、4起動とも4秒時点で Demo の46セルが読み込み済みでした。通常起動間の RGB 差16超は10,958画素、追加待機を指定した起動間は16,805画素でした。通常起動間で Animator の再生位置と一部の VFX の生存粒子数が異なりました。
- 同じ対数 Windows Player の通常2起動では、4秒待った撮影時に Demo の46セル中20・22セルが読み込み済みでした。診断用の追加待機を指定した2起動では約7.4秒で46セルに到達し、撮影時の GPU セル索引の内容は両回とも標準と一致しました。対数同士の RGB 差16超は16,093画素から617画素に減り、921画素の上限以内になりました。平均 ΔE00 0.3683、最大 ΔE00 26.7225 は上限を超えました。この追加待機は隔離診断で使用し、正式ハーネスの待機条件は維持します。

---

## 3. 既存候補での診断結果

コミット `fb0025e5b` に入った変更は、**C1** の LODGroup 管理 Renderer の BRG 除外、**C3** の分離投影と `mappedCulling` の維持、**C9** の負スケールの `FlipWinding`、**C10** の Native Terrain 判定です。以下は各 Run で使用した旧候補と条件に対応する診断結果です。正式な互換性判定には、新しい署名済み Core の同一 SHA-256 にひも付く版別結果が必要です。

C9 の追加修正 `8cd37cc2c` は、常駐中にスケールの符号が反転したとき、Renderer の所有権を保ったまま描画の巻き順を更新します。6.6.12f1 の EditMode でこの切り替えを確認し、近景で正から負と負から正への両方を撮影しました。

### 3.1 Unity 6000.6.12f1 Editor Game View（640×360、Physical Camera、`t=1s/2s`）
- **`Demo.unity`**:
  - 修正前（`s612product` 相当）: RGB `>16` = `1,192 px (0.517%)`、`mean ΔE00 = 0.35783`、`max = 24.017`（6 項目すべて不合格）。
  - 修正後（`gemini-final-612`, Core `a99913dd...`）: RGB `>16` は34画素で上限230画素以内。平均 ΔE00 は0.03084、ΔE00 1・2・5以上の画素率は基準内。**最大 ΔE00 は17.741で上限12.788を超え、数値判定は不合格**。岩肌の影と Terrain 輪郭で差が解消したという診断報告がある。
- **標準復元 (`restore`)**: Demo の2時点、VFXTestScene、SampleScene の計4画像は標準の元 PNG と一致。Loader は有効な Game Camera がなく、Editor の画像判定は `Unavailable`。
- **対数再適用 (`reenter`)**: `Demo` は RGB `>16` が35画素、平均 ΔE00 が0.03089で基準内。最大 ΔE00 は17.741で不合格。通常変換と同じ7画素が上限を超過した。
- **`SampleScene.unity`**: Editor の記録は全工程で RGB `>16` の差が0画素。撮影ログの active Renderer は0件で、画像一致だけでは被写体の描画を立証できない。

### 3.2 Windows x64 D3D12 Player（1280×720、`t=1s`）
- **通常変換・ビルド・独立起動**: `convert` / `restore` / `reenter` / `build` / 独立 2 起動の全ログで C# エラー 0・Shader エラー 0・新規例外 0。
- **Scene BRG と Legacy の同等性（C1 + C9 修正後）**: 鏡像岩柱 `(780..960, 580..720)` が完全復帰し、4,410 件の `LODGroup` 重複描画が解消。公平条件での `対数 BRG vs 対数 Legacy` 差は **3,246 px (0.352%)** となり、純粋標準 Unity の再起動ノイズ（**3,532 px**）未満へ収束。
- **未改修原本での比較**: `s612f4(標準)` 対 `gemini-final-612(対数)` で `Demo` `137,480 → 98,479 px`（同一対数候補の独立起動間差 `877,835 → 3,738 px`）、`Loader` `119,956 → 88,003 px`。Demo と Loader は RGB 上限921画素を超過。SampleScene の RGB 差は0画素。
- **公平条件（C4/C5/C6 整合・GRD=OFF 統一、`gemini-p2-b5-c9c10`）**: `Demo` `std vs radial BRG` = **13,777 px (1.495%)**, `lumaMean = +0.02`。
- **`VFXTestScene.unity` の対数カメラ・VFX 変換**: `VFX_ChimneySmoke` / `VFX_Clouds` / `VFX_CloudsWisp` の専用セマンティクス変換成功、`Main Camera` で `radialCameraObserved=true / radialCameraEnabled=true` を確認。

---

## 4. 既知の不具合・限界・対象外

| 区分 | 内容 | 影響と扱い |
| --- | --- | --- |
| **公式原本の素材欠落（C8）** | `VFXTestScene.unity` の `Plane` が参照する材質 GUID `17b0187c8b12d474fb6aeb1aa150a790`（Local File ID `239378781582670930`）が公式アーカイブに存在しない | `Hidden/InternalErrorShader`（未変換）となり Editor `97,494 px` / Player `390,916 px` / `Loader` `20,794 px` のマゼンタ差を生む。**未補修の原本では、素材欠落のため判定不能（`Unavailable`）**。サンプル集の `6.7.1` は、同じ GUID の URP `Lit` 材質（既定値）を足し、場面の参照 1 行を直して補った。Unity 6000.7.1f1・D3D12・640×360 では、Omni 未導入で床が描け（隠すと 108,987 画素が変わる）、標準と対数の差は 0 画素。Player での確認は受入で行う。元の場面は `source/_archive/6.7.1-fantasy-missing-floor` にある。 |
| **Unity GRD と Omni MPB の構造非対称（C2）** | `Desktop.asset` の `GPUResidentDrawerMode=InstancedDrawing` は標準 Unity 同士でも `GRD=OFF` と 21,000〜34,000 px 異なる。Omni は `_RadialGlobal_UseRadialTransform=-1` の MPB を付与するため Unity GRD 対象外となり CPU 経路（`GRD=OFF` 相当）へ退避する | 未改修の標準 Player（GRD=ON）と対数 Player を直接比較すると 21k〜34k px の差が構造的に残る。また `GPU Occlusion Culling` は Radial 写像と非併用（既知ログ通知）。 |
| **Editor 残差 7 画素の `max ΔE00` 超過** | Editor Demo 34 画素のうち 7 画素（`0.003%`、噴水広場周辺の花草・葉と Terrain 交差部）で `max ΔE00 = 17.741`（上限 12.788）が残る | 24-bit 対数深度（`SV_Depth`）と標準 24-bit 線形深度の 1-ULP 境界反転による数値限界（物理透視ラスタ全展開でも不変）。RGB および CIEDE2000 他 4 指標は合格。 |
| **Player 遠方 Terrain の LOD 差** | Player の Gameplay Camera は `camFar = 500m < Terrain 最遠 916.75m` のため、宇宙・遠方 Terrain 可視性の不変条件を守り `RadialTerrainPatchRegistry` (LOD0) を維持する | 標準（Native Terrain `heightmapPixelError=8`）との間で画面上端に約 9,000 px の輪郭差が残る。 |
| **純粋標準 Unity の再起動揺らぎ（C7）** | SpeedTree C++ 風・TAA・LOD CrossFade により、C4/C5/C6 をすべて整合した純粋標準 Unity の独立再起動でも `3,034〜3,532 px (0.33〜0.38%)` 変動する | Player の現行 RGB 上限 `921 px (0.1%)` を純粋標準 Unity 自身が満たせないため、Player 自動採点は揺らぎ下限を考慮する必要がある。 |

---

## 5. 関連証跡

- 調査台帳: `TestResults/SceneParity-20261208/29サンプル.md`
- 比較 WebP: `TestResults/Review103-668/WebP/いくつかの手法/Gemini-FantasyParity/`
- 分離パッチ一式: `TestResults/RawReview103-668/gemini-final-612/patches/`（`01-omni-core-product-fixes.patch`, `02-fantasy-original-fixes.patch`, `03-sample-harness-apv-wait.patch`）
- ランタイム製品コミット: `fb0025e5b`。先行 EditMode は76/76合格。同じ実行ログに、検証用 `FacePlaneNearestVertexLit` の include 欠落による Shader エラーが6件ある。別の診断8項目のうち、GPU の非黒画素を観測したと明記された項目は CosmicScale の1件。
