# Virtual Geometry（VG）と Virtual Object（VO）の使い方・引き継ぎ

別のチャット（別の Claude Code セッション）が、VG と VO を **使う側として組み込む**、または **開発を続ける** ための入口です。
作業ツリーは `G:\Unity\6.6\Omni`（ブランチ `0.1.0`。正本は `origin/0.1.0`）。コードの詳しい構成は `Assets/Omni/Experimental/Core/VirtualGeometry/README.md`、試験と計測は `Assets/Developer/Prototypes/VirtualGeometry/README.md`。
実験段階（Experimental）の機能で、API と動作環境は保証しません。

地形のクラスタ移行は進行中です。`PlanetHeightTerrainSource.GridQuads` は8/16/64（既定64）、`PlanetLayerSource.IndexedTerrain` は共有index描画への明示的な切替（既定OFF）です。共有indexには `.vgshader` のImporter側の `IndexedTerrain` も必要で、アンカー共通の材質プロパティ契約を満たさないLayerは従来描画を使います。同じ頂点間隔には64→8で最大・接地LODを3段深くします。`CellHeights` の従来の固定67×67格子は64用です。8/16で使用する供給元は `IPlanetGridHeightSource` を実装し、正本のframeと指定の格子数に対応するhaloを返します。`StreamedCellHeightSource` はこの契約に対応しています。Moonは担当との調整まで切り替えません。コードの適用・コンパイルと一部のネイティブ描画は確認済みですが、画像・性能・WebGPUの受入は継続中です（[実装設計](Plans/0.1.0/VirtualGeometryIndexedTerrain.md)）。

GPU生成と非同期完了管理も適用済みです。`PlanetHeightTerrainSource.GpuGenerationShader` へ生成kernelを明示指定すると、対応したN=8/16の入力をGPUで生成します。零高さ・増幅ノイズ・画素陰影の分離を共通Runtimeで扱い、他の基の高さは `IPlanetGpuHeightInputSource` の係数契約で接続します。ストリーミング実データも、各primary tileの双三次補間の係数として接続済みです。cube面を跨ぐ細かいCellは非線形の座標写像を保つためCPU生成を使います。未対応の供給元は理由を残してCPU生成を使い、入力待ちでは親を維持します。生成中のslotは再利用せず、完了結果の世代・要求番号・status・boundsを確認してから公開します。接地領域はCPU生成を維持し、GPU生成済みの場所へ接地が移動した後の頂点bit一致も確認済みです。直近のストリーミング試験は249成功、地形側World試験は561成功・失敗0（計測用1件スキップ）。直近の全VG回帰は760成功・失敗0・計測用1件スキップで、追跡したソース/DLLの指紋は実行前後で同一でした。通常描画のGPU record/countと資源保持は明示指定で接続済みです。GPU全階層選択と、実デモの画像・性能・WebGPUの最終受入は未完了です。shader未指定とN=64は従来CPUで、デモの既定は変更していません。材質変位・色tile・映像・WebGPUの受入は残ります（[GPU高さ生成の詳細](Plans/0.1.0/VirtualGeometryGpuHeightGeneration.md)）。

共有indexの描画数は `TryGetIndexedDrawDiagnostics(camera, out sample, out error)` から取得します。`CollectDrawDiagnostics` が有効なForward batchだけで、120 frame以上の間隔・同時1件の非同期読取りを行います。返値trueかつerrorがnullのとき、sampleのFrame・SelectedCells・GridInstances・SkirtInstances・SubmittedTrianglesを参照できます。古いsampleと現在の選択を混同せず、未取得/失敗を0三角形の成功として扱いません。これはdrawへ提出した三角形数で、画素被覆やfpsではありません。CameraDiagnosticsも `drawPath=indexed` を明示し、旧可視index容量の値を混ぜません。

GPU選択の前提となる実slotの常駐/ready表も接続しました。`PlanetLayerSource.TryProbeGpuResidency` でconsumer別snapshotを照合し、初回以外は変更した表entryとready世代だけを転送します。接地登録、生成完了、退避/再利用、Rebuildとreadbackの寿命をNative8件で確認済みです。さらに `TryRefineGpuSelection` で、実snapshotのE1/E2・視錐台/地平線判定、予算内の分割1回、不足する子の実要求を接続しNative11件を確認しました。自動描画の集合は引き続きCPUで、全階層のGPU制御・優先度整列・GPU描画と実frame時間は未受入です（[GPU選択の接続状況](Plans/0.1.0/VirtualGeometryGpuSelection.md)）。

N=8/16・共有indexでは `PlanetHeightTerrainSource.PackedTerrain`（既定false）で混合poolを使えます。非接地は12 B、CPUアンカーと接地は元の32 Bを別枠に保持します。`ExactTerrainSlots`（既定1024、root6個を含む）で別枠を指定し、接地から外れたslotは圧縮へ戻して再利用します。容量不足を準備済みにせず、親を維持して `PackedStorageReason` へ理由を出します。自身・親・skirtの復号とCPU接地bit一致はNativeで確認済みです。対応したGPU入力は最大256要求分の一時bufferで生成し、同じqueueで圧縮poolへ書きます。112 B/要求の完了結果とslot表を照合してから公開します。CPUアンカーと接地は元の32 Bを維持します。動画・安定した画質/性能・WebGPUの受入は残ります（[混合poolの詳細](Plans/0.1.0/VirtualGeometryPackedTerrain.md)）。


GPU描画用の寿命管理は別段階として接続中です。共通のslot/世代/epoch表へ複数viewの使用frameを記録し、退避予約でreadyを0にします。同じ世代のgeometry差分でreadyを復活させず、旧世代・旧予約の取消を拒否するGPU試験を確認しました。pool再構築時の旧bufferも、生成と読取りの両方が完了するまで保持する契約を追加し、圧縮/従来poolで確認しました。実Layerの候補作成と、GPU承認後のCPU再検査・解放・取消も接続しました。使用/接地/親子関係が変われば解放せず、pool世代と予約番号の古い返答を拒否します。永続表の所有者と全camera後のdispatcherも実装し、実SRPのcamera終了後の提出、最後のworkまでの保持、終了時drainを対象試験で確認しました。通常RenderFeatureからこの所有者を使う配線と、view専用の描画資源の保持は未了です（[GPU寿命契約](Plans/0.1.0/VirtualGeometryGpuSlotLifetime.md)）。


## 0. 3 行でまとめ

- **VG** = GPU で cluster の LOD を選んで描く仕組み。入口は 2 つ。**①ビルド済みメッシュ**（モデルの Import 設定にチェックを入れるだけ）、**②実行時に作る地形**（球・平面の Cell を CPU で作って描く）。
- **VO** = 画面上の大きさ（画素）で「どの表現で描くか」を選ぶ層。段の表現は GameObject / VFX / Script / プロシージャルメッシュ / VG の Cell。
- どちらも **Logical（Q95.96）座標が正本**。巨大な座標を早い段階で `float` にしない。

## 1. 前提（満たさないと VG は描かず、理由だけ残して止まる）

- 描画は Windows の **DX12** と **WebGPU**。URP の **Forward / Forward+**、**MSAA なし**、互換でない Renderer Feature なし。Depth Priming と Depth Prepass では、ビルド済みメッシュは Proxy で描き、地形の Cell は VG の深度の pass で描く。
- 使う URP の Renderer に **Virtual Geometry の Renderer Feature** が要る。Editor のコードなら 1 行:

```csharp
VirtualizedGeometry.Editor.VirtualGeometryRendererSetup.EnsureFeature(universalRendererData);
```

  （手作業なら、Renderer の「Add Renderer Feature」から `Virtual Geometry` を足し、Depth Copy の shader に `Hidden/Universal Render Pipeline/CopyDepth` を入れる。）
- 満たさないときの理由は、地形なら `UnsupportedReason(camera)`（球・平面とも）、ビルド済みメッシュなら `VirtualGeometryRenderer.DiagnosticReason` に入る（Console には出ない）。

## 2. ビルド済みメッシュ（高ポリゴンのモデルを VG で描く）

### 手順

1. FBX / OBJ など Unity 標準のモデルを取り込む。
2. そのモデルを選び、Inspector 最上部の **「Virtual Geometry」にチェック**を入れる（「詳細」でクラスタの三角形数・親が束ねる数・1 段ごとの三角形の割合・位置の精度を変えられる）。
3. 取り込みのたびに自動で、メッシュを cluster の階層（DAG 風の LOD 木）へ変換し、`Library/VirtualGeometry` に page を書く。Inspector の下に「LOD 15 段、最も細かい段 299,208 三角形、離れたときの代替表示 472 三角形」のように結果が出る。
4. モデルを Scene へドラッグすると、代替 Mesh（Fallback）を持つ `MeshFilter` / `MeshRenderer` と、**非表示の `VirtualGeometryRenderer`** を持つ GameObject ができる。

![モデルの Import 設定にある Virtual Geometry](Images/VirtualGeometry/importer-inspector.png)

### 知っておくこと

- `VirtualGeometryRenderer` は **Inspector に出さない**（`AddComponentMenu("")`）。設定はコードから触る。主な項目:
  `lodErrorThresholdPixels`（許容する画面誤差。既定 2 px）、`lodHysteresis`（既定 0.1）、`UseVirtualShadows`（主光源の影を VG 自身で落とす。既定 true）、`SetCullingSettings(frustum, occlusion)`、`SetStreamingConfiguration(mode, settings)`、`SetDebugView(view)`。
- `MeshFilter` に入る代替 Mesh は、影・当たり判定・カリング・VG が使えないときの表示を受け持つ（UE5 の Fallback Mesh 相当）。
- 材質は URP の **Lit / Simple Lit / Complex Lit / Unlit** がそのまま使える（VG 用の pass を足した版が自動で使われる。Player ビルドでは `OmniRuntimeShaderLookup` で shader を残している）。半透明・SkinnedMesh・MSAA・XR・Deferred は非対応（Proxy で描く）。
- 影は **主光源（Directional）だけ** VG 自身の cluster で落とす。Spot / Point の影は代替 Mesh のまま。
- 遮蔽は 2 パス（前フレームに見えた cluster を先に描き、その深度から HZB を作って残りを判定）。
- 同じ page を描く instance は 1 つの batch にまとまり、階層選択は 1 回の dispatch で処理される。
- ビルド済みメッシュの GPU geometry は、全 asset を合わせて上限がある（`VirtualGeometryGpuBudget`。Windows 1 GiB、WebGL 256 MiB。足りないと pool を縮め、root page も入らなければ Proxy へ退避）。
- Player ビルドは、Scene が参照する page を StreamingAssets へ自動で入れる（WebGL は HTTP Range で読む）。

### 見本

`Assets/Developer/Prototypes/VirtualGeometry/Demo/MeshPlayer.unity`（起伏のある球 30 万三角形。OBJ は `precision-check:build-mesh-player` で作り直す）。

| Editor（Game View） | Player（Windows D3D12 / WebGPU の受入の画像） |
|---|---|
| ![Editor の Game View](Images/VirtualGeometry/mesh-game-view.png) | ![Player 受入の撮影](Images/VirtualGeometry/mesh-player-capture.png) |

## 3. 実行時に作る地形（平面・球）

球の地形には、階層間で位置と法線を親の面へ寄せる `PlanetLayerSource.Geomorph` を試作しています。既定は false です。検証起動時だけ `-vgGeomorph on|off` で切り替えられます。接地 Cell と親が未準備の Cell は変形しません。Moon は shader の細部補償との調整前なので無効のままです。画像・性能・変形後のカリング・水密性は検証中で、既存 skirt を残しています。受入状況は [移行設計](Plans/0.1.0/VirtualGeometryNaniteMigration.md) §2.3.4 を参照してください。

手続きの細部の陰影を Cell の階層から切り離す `PlanetNoiseShadingSource` も追加しています。`Create(元の高さ供給元, cache容量)` で増幅層の鎖を分離し、返された供給元を `PlanetHeightTerrainSource.Configure` と `CellProperties` の両方へ渡します。形の高さと上界は元の供給元へ委譲し、頂点法線は増幅前の基の高さから作ります。対応する shader は `PlanetNoiseShading.hlsl` を使い、画素が地表を覆う大きさで octave の勾配を連続的に弱めます。法線へ同じ細部を二重に足しません。最大 64 octave、各層は同じ半径を使う契約です。各 octave の格子原点は独立して保持し、Cell ごとの値は容量付き LRU で再利用します。

初回の接続先は CosmicScale の月でしたが、2026-11-19 に CosmicScale の月はデモ共通の月の Prefab（`LunarTerrainVG`）へ置き換え、この陰影は使わなくなりました。今の利用者は SolarSystem の地表（`SolarSurfaceProperties`）です。他の材質へ使うときも、Forward と DepthNormals の両方に同じ陰影の関数を接続します。既存の残差補償を持つ Moon デモには接続していません。実画像・動画と性能の比較は進行中です。

平面（`PlanarTerrainSource`）と球（`PlanetHeightTerrainSource`）は、どちらも **Cell の四分木を CPU で選ぶ**。平面は、選んだ Cell を **共有の単位格子（メッシュ版 VG の page）の instance** として描く（頂点は Cell ごとに作らず、描くときに Cell の大きさを掛ける。材質の uv は Cell ごとの [0,1] で、面全体の uv にはならない）。球は、頂点を CPU で作って Layer の頂点の pool へ写し、同じ単位格子の階層で Cell ごとの instance として描く（`DevelopmentDocs/Plans/0.1.0/VirtualGeometryTerrainMigration.md` の S2）。Cell の原点は Logical で正確に求め、頂点は Cell の原点からの相対位置なので、一辺が 2^25 m の平面でも精度が保たれる。

### 平面の組み立て（Scene の GameObject に 3 つ付ける）

1. **Logical Transform**（位置は Logical が正本）
2. **Planar Terrain Source**
3. **Omni Planet Placement**（Omni の Logical 座標と Radial の cull に乗せる）

![PlanarTerrainSource の Inspector（VirtualObjectLadder の床）](Images/VirtualGeometry/planar-terrain-inspector.png)

| 項目 | 意味 |
|---|---|
| Material | `.vgshader`（元の shader に VG の pass を足した shader）で作った材質。例 `RadialMoonGrid.vgshader` |
| Pool Capacity | 選ぶ Cell の数の上限の基（上限は pool × 0.2）。平面は Cell ごとの頂点を持たないので、slot はこの上限の計算にだけ使う |
| Target Pixels | 1 quad を何画素にするかの目標（細分化の基準） |
| Hysteresis / Maximum Level | 細分化の往復を防ぐ余裕 / 四分木の最大の深さ |
| Skirt Quads / Horizon Culling | 継ぎ目を隠す skirt の深さ（quad 数）/ 地平線より向こうを落とす |
| 範囲（extent） | 平面の一辺（m）。既定 2^25 m |

**Cell の選択（`PlanetCellSelector`）の約束（2026-10-21）**
- 選ぶ Cell の数の上限は pool × 0.2（`MaximumSelectedCells`。バランス補正で最大 1.25 倍）。**この上限は描画の容量と一緒に決まる**（`PlanetCellDrawBudget`）: 描く Cell は簡略化されず 1 Cell が 27,648 index を要り、描画の共有の可視 index buffer（既定 16 Mi index = 約 607 Cell）を超えた cluster は黙って捨てられて画面に穴（背景の黒）が開く。`PlanetLayerSource`・`PlanarTerrainSource` は、選びうる Cell の最大数（上限 × 1.25 + 接地の領域）に合わせて buffer を広げる（機器の上限: WebGPU 32 Mi index、それ以外 256 Mi index = 1 GiB、約 9,700 Cell）。上限に収まらない上限は下げる（粗い親を描き続ける。穴にはしない）。Editor では `PlanetLayerSource.CollectDrawDiagnostics`（既定 true）が 120 frame ごとに溢れた cluster の数（`DroppedClusters`、0 が正常）を読み戻し、あれば警告する。TargetPixels を下げて Cell が増えるときは、pool と `SelectedBudgetFraction` を上げる（上限の分だけ描画の buffer も増える: 1 Cell あたり約 110 KB）。主カメラと俯瞰など、**カメラごとに別に選ぶが pool は共有**する。pool は「カメラ数 × 上限 × 約 1.4 + 接地の領域の固定分」を目安にする（足りないと `StarvedRequests` が増え、`PlanetLayerSource` が警告を出す。以前は数えるだけで気づけなかった）。
- **誤差の定義(2026-10-24、既定は E2)**: `PlanetLayerSource.ErrorMetric`。`ProjectedArea`(E2、既定)は、quad の一辺の画素数に sqrt(視線と地面のなす角の正弦、下限 0.1)を掛ける(斜めに見る地面の奥行き方向の縮みを半分見込む)。`QuadSize`(E1)は従来(角度を見ない)。Moon の stand8・4 px で、選ぶ Cell が 611 → 346、描画時間 25 → 15.5 ms、画像の差は小さい(目の高さ 1 cm の足元では小石の影が少し減る)。起動引数 `-vgErrorMetric quad|area` が優先する(検証用)。写像(Display)つきの俯瞰カメラと正射影は E1 のまま。詳細と測定は `DevelopmentDocs/Plans/0.1.0/VirtualGeometryNaniteMigration.md` §2.3.1。
- 細分化は **画面の誤差の大きい Cell から順**（最良優先）。上限に達したら残りは粗いまま描く。粗さは誤差の小さい所へ寄る（深さ優先だった頃は、先に訪れた枝が上限を使い切り、後の枝が誤差によらず粗いまま残って、平らな粗い面が見えた）。接地の領域（`ContactRegions`）は誤差によらず先に確定し、上限の対象外。
- **Radial で圧縮した空間を別のカメラ（俯瞰）が見る**ときは、`IPlanetPlacement` が描画空間の写像（`IPlanetDisplayMapping`。`OmniPlanetPlacement` が `RadialSettings.TryProject` で作る）を渡し、選択は写像後の距離・大きさで誤差を求め、そのカメラの実際の視錐台（側面 4 枚）で cull する（従来は全面を通し、実距離で誤差を求めていた）。俯瞰の Logical eye は、warp 中心からの差が描画空間の位置（Unity の m）そのままの点で、写像した位置ではない。写せない Cell は落とさず従来の方法に戻す。接地の領域の降り道の先読み（`SetContactRegions` の prefetch）は、pool の 1/4 を超えるなら使わない（領域の点が面の中心だと、Cell の角が全階層で 4 本の鎖に分かれて 408 slot になり、WebGPU の約 900 slot では選択の slot を圧迫するため。月で、Windows の 3072 では使い、900 では領域の 76 slot だけ）。大きい Cell の cull の半径は、点ごとの圧縮の違いを見込んだ必ず囲める値（`cullRadius`）にする（小さく見積もると、面が欠ける）。
- **将来の視点の先読み**（`PlanetLayerSource.Predict`、`PredictionEnabled` を true にした利用者だけ）: 描画の選択・履歴を変えずに、将来の視点で要る Cell を低い優先度で頼む（pool の 1 割まで）。まだ作っていない Cell は高さの範囲が分からず、起伏の振幅いっぱいの範囲で選ばれるので、カメラが振幅より地表に近いと最も細かい段まで選んでしまう。Cell ごとの高さの範囲を返せない供給元（`UseLocalHeightBounds` が使えない）では、`PredictionLevelsBeyondGenerated` で生成済みの Cell から先の段数を限る（EarthToMoon は 1。既定の負の値は制限なし）。描画が細かくしたいのに Cell が無くて待った数は `VisibleWaitingCells`（診断用）で測れる。

コードで作る例（`PrecisionSceneKit` / `VirtualObjectLadderSceneBuilder` も同じ）:

```csharp
var floor = new GameObject("VG の床");
floor.SetActive(false);
floor.AddComponent<global::Omni.Logical.Transform>();
var source = floor.AddComponent<VirtualGeometry.World.PlanarTerrainSource>();
floor.AddComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>();
source.Configure(extent: 1_000_000f, maximumLevel: 8, targetPixels: 16f);
source.Material = vgMaterial;
floor.SetActive(true);
```

### 高さを付ける（平面）

平面は高さ 0 のみ(高さのある平面は未実装。`IPlanarHeightField` と `SetHeightField` は、使われないため 2026-10-21 に削除した)。高さのある地形は、下の球(`PlanetHeightTerrainSource`)で描く。

### 球

`PlanetHeightTerrainSource` + `IPlanetHeightProvider`（高さの正本。CPU の double）。Cell の格子の高さを外から受け取る入口（`CellHeights`、ストリーミング）もある。月の例は `Assets/Omni/Demos/Moon`、`DevelopmentDocs/Plans/0.1.0/MoonDesign.md`。

### 高さを組み立てる部品（2026-11-12）

天体の高さの部品は VG の組（`Runtime/World`）だけです（旧 PlanetSurface は解体した。設計は `DevelopmentDocs/refactoring-designs/20261112-1136-planet-surface-to-vg-heights.md`）。

| 部品 | 役目 |
|---|---|
| `PlanetLayeredHeightProvider`・`PlanetLocalHeightOverride` | 一部だけ高さを書き換える層（局所の実測、施設の地ならし、島）。縁は滑らかに戻す。`ScatterWeight` で岩を置かない範囲も表す |
| `PlanetDetailBandSuppression` | 実データの範囲（`IPlanetRealDataRegion`）で、増幅の細部のうち実データが表せる長い波を引く（本物の起伏の上に偽の起伏を二重に足さない）。増幅の部品そのものは変えない |
| `PlanetHeightClearance` | 描画と同じ高さの正本で、位置を地面の上に保つ。高さが NaN（届いていない）なら判定しない |
| `PlanetAxisMappedHeightProvider` | 天体のローカル座標の向きが供給元と違うとき、方向を回してから聞く（例: 北極 +Z の地球 → 北極 +Y の正距円筒の供給元） |
| `PlanetFallbackHeightProvider`・`ResidentCellHeights`（Streaming） | 読み込み式の高さが届いていない所だけ、最初に読んで手放さない粗い層で答える（接地・岩の問い合わせ用。Cell を作る供給元には使わない） |

同じ天体の凸凹のシードと岩の分布は、デモ共通の `Omni.Demos.Bodies`（`Assets/Omni/Demos/Shared/Bodies`）を参照する。

![VG の平面（PlanePrecision シーン。右の面）](Images/VirtualGeometry/plane-vg-face.png)

## 4. Virtual Object（VO）

VO は「物体単位の表現」を決める層。VG はその中の cluster LOD だけを決める。

- **選択器** `VirtualObjectSelector(enterPixels[], hysteresis=1.25)`: 画面上の大きさ（画素）から段を選ぶ。段は昇順の閾値（段 0 は閾値なし）。表現が準備できていない間は上の段へ上がらず、今の段を描き続ける。
- **切替役** `VirtualObjectController`: 新しい表現を **先に出してから** 古い表現を外す。失敗したら **Fail Closed**（宣言した表現へ戻す）。
- **表現** `IVirtualRepresentation`（`IsReady` / `IsShown` / `Prepare` / `Show` / `Hide`）: 既製は `GameObjectRepresentation`、`VfxRepresentation`、`ScriptRepresentation`、`ProceduralMeshRepresentation`、`VgCellRepresentation`（VG の Cell）。毎フレームの世話が要る表現は `IVirtualRepresentationFrame`。
- **Scene で組む** `VirtualObjectBehaviour`: Inspector で「段のリスト」を編集する。
  - 段の項目: `enterPixels`（この段へ上がる画素。昇順）、`kind`（None / GameObject / Vfx / Script）、`prefab` / `vfx` / `script`、`destroyOnHide`。
  - 他: `hysteresis`（既定 1.25）、`radiusMeters`（大きさの供給元が無いときの外接球の半径）、`viewCamera`、`subject`（Logical Transform）。
  - プロシージャルメッシュや VG の地形のように関数や供給元が要る表現は、コードから `SetLevels(selector, representations)` で渡す。
- 位置は **Logical が正本**: 対象とカメラの差を固定小数点で引いてから double にし、大きさは `INavigationBoundsSource`（無ければ `radiusMeters`）の外接球から求める。Radial の写像は向きを変えないので、標準描画でも対数描画でも段の列は同じ。

下の図は、`VirtualObjectLadder` の 7 つの台のうち 3 つ（上から GameObject、ProceduralMesh、Script）で、カメラを遠い方から近づけたときの表現の切替（左 = 遠い、右 = 近い）。

![VO の距離掃引](Images/VirtualGeometry/vo-sweep-sheet.png)

見本は `Assets/Developer/Prototypes/VirtualGeometry/Demo/VirtualObjectLadder.unity`（7 台: GameObject、VFX、ProceduralMesh、Script、VgCell、Fail Closed、ヒステリシス）。段の列の合格基準は「上りは非減少、下りは非増加」。

## 5. 動作確認のコマンド（Editor は前面）

共有 Editor へは `Tools/Invoke-OmniOpenEditorCommand.ps1 -Command <名前>`（`Tools` は追跡しないローカル専用）。

| 目的 | コマンド |
|---|---|
| VG の EditMode テスト一式 | `run-virtual-geometry-tests` |
| VO のテスト | `run-virtual-object-tests` |
| 平面・月・VO の Play 検証 | `precision-check:plane` / `precision-check:moon` / `precision-check:vo`（結果は `TestResults/VirtualGeometry/PrecisionScenes/<名前>/result.txt`） |
| Player の受入（Windows / WebGPU） | `Tools/Build-PrecisionPlayer.ps1 -Target windows|webgpu`（隔離クローンでビルド）→ `-precision-acceptance moon|plane|mesh` |
| ビルド済みメッシュの計測台 | `Development/VirtualGeometry/Editor/MeshBench.cs`（`Assets/Developer/Prototypes/VirtualGeometry/README.md`） |

C# を共有 Editor へ入れる前に `python Tools/offline_compile.py <csproj> [新規 .cs …]` で `errors=0` を確かめる。`Tundra build success` が最新の `error CS` より後にあることを確認する。

## 6. 現在の状態（2026-10-20）

計画（`C:\Users\kazuh\.claude\plans\quizzical-honking-wreath.md`、Nanite 相当のメッシュ VG）の段階ごと:

| 段階 | 状態 |
|---|---|
| R-1 土台、R0 計測台、R1 選択の固定費削減 | 完了 |
| R2 形式（頂点の圧縮 32 B→20 B、WebGPU の Range 読み） | **一部**。**共有 page pool（固定長 page、全 asset 共通）は未着手**（format の作り直しが要る） |
| R3 2 パス遮蔽 + HZB | 完了（Radial の HZB は消費者が無いので見送り） |
| R4 手続き Producer | **一部**。球・平面とも CPU 生成へ統一し、旧 GPU 生成を削除した。**球と平面を 1 つのクラスにまとめる作業、地形を共通 pool の形式にして 935 slot の不足を解く作業、遠景メッシュの Library キャッシュは未着手** |
| R5 VG の影 | 完了 |
| R6 visibility buffer、R7 ソフトウェアラスタ | 計測の結果、見送り（描画 0.1–0.4 ms に対し選択 0.6–1.8 ms） |

主なコミット（`0.1.0`。push はしていない）: `007fadf6`（影）、`7d82ad2e`（2 パス遮蔽）、`08a421e1`（バッチ選択）、`95ce71e9`（頂点圧縮）、`9c1e8db1`（選択の高速化と R6/R7 計測）、`9bcaa07f` / `3ade68eb`（Player 対応と受入）、`7fc4b1a9`（GPU 上限）、`61a94be2` / `10070309`（平面の CPU 生成と旧 GPU 経路の削除）。

検証の記録: EditMode 187/187、`precision-check:plane` PASSED（境界のずれ約 0.02 mm）、Player 受入 `mesh` は Windows D3D12 と WebGPU で合格。平面の Player 受入（Windows）は 10070309 の後に再実行する予定だった（ビルド中だった）。

## 7. 続きを始める人への注意

- **作業ツリーは並行セッションと共有**。`git status` の差分を自分の成果と思わない。コミットは **パス指定**（`git commit -- <path>`）。他のセッションの未コミット差分（CosmicScale、Moon、Development のシーンなど）には触らない。push はユーザーが指示したときだけ。
- 共有 Editor が応答しないときは、**モーダル**（「シーンが外部で変更されました」など）を疑う。`Invoke-OmniUserQaInput.ps1 -UnityPid <pid> -Action shot` で画面を撮って確かめ、`click` でリロードを押す。Editor が前面でないと自動化要求が進まないことがある。
- 重い処理（Player ビルド、全 Scene の検証）は CPU を論理コアの半分、メモリ 80% 未満で行う。メモリが 80% を超えるなら待つ。
- 次にやる順の候補: ①Windows Player の平面受入の再確認、②球と平面の生成の流れ（球は Cell の高さをワーカーで非同期に作り、平面は同期）を揃えて 1 つの Producer にする、③共有 page pool（固定長 page の形式を決めてから）。
- 文書・コメントは **日本語**、ファイルはドライブつきのフルパスで示す。事実と推測を分けて報告する。

GPUが公開したactive描画のslotから、primaryとmorph親の世代付き使用参照をGPUで生成するpassも適用しました。実record生成からの接続と、実Layerの共有poolで使用中slotの退避を防ぐ接続を検証済みです。通常RenderFeatureへの配線は `GpuTerrainRecords`（既定OFF）で使用できます。現在のCPU cutを準備済みseedに使い、GPU全階層controllerへの置換は未完了です。正本は `TestResults/Geomorph/20261025-135846/gpu-record-usage-unity-evidence.json`。

通常GPU record経路には、`IndexedTerrain` と対応材質の全Terrain passが必要です。metadata/完了通知/有限entryの予算待ちでは現在viewのCPU indexed描画を維持します。GPU候補拒否時は同じviewのseedを残します。単色球の実Feature試験でDepth/Forward・非圧縮/圧縮・2 camera・再構築・切替が成功しました。実デモの画質やCPU選択4 msを証明する試験ではありません（`gpu-render-connection-unity-evidence.json`）。

GPU recordのanchorは祖先で共有する方式へ進めた。各nodeから最大10階層以内、誤差比較済みの74階層までで共有し、75以深はセル自身のanchorを維持する。ring entryのanchor bufferは共有数に合わせた2冪容量で、GPU読者が0の場合だけ拡張交換する。単色球の子階層ケースでは24セルを5 anchorへまとめ、anchor uploadは2304→480 B、buffer容量は128→8要素になった。画像差0画素とGPU公開・Depth/Forward・複数camera・切替/再構築の試験を保っている。CPU選択・seed/morph/exactのuploadは残るため、フレーム時間の改善や4 msの受入を示す数値ではない。正本は `gpu-shared-anchors-unity-evidence.json`。

GPU record描画でも、`CollectDrawDiagnostics` を明示したForwardに対して選択数と三角形数を非同期取得できる。GPU active header 24 Bと間接引数40 Bを同じcommand streamで読み、view/epoch/anchor stampとtopology上限を検査する。通常フレームでは待たない。`TryGetIndexedDrawDiagnostics` はCamera単位の過去sampleとframeを返す。録画の固定fpsと性能値を混同せず、計測は録画停止中に行う。
