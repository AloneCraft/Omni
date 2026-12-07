# VG・VO・Streaming のアーキテクチャ整理（設計書）

状態: 合意済み（2026-10-21）、段階 1 を実施し、2026-11-14 に本線（0.1.0）へ取り込んだ（取り込み後の Unity での確認は「本線への取り込み」の節）。正本の計画はこの文書。各段階で、実施の結果と設計の変更をこの文書へ書き足す。

## 背景

Virtual Geometry（VG）と Virtual Object（VO）は、Nanite を超える設計を目指して作った。cluster の DAG に加えて、惑星の Cell、Logical 精度、Radial、異種の表現の段、ストリーミングを持つ。
一方で、移植（AloneCraft/VirtualGeometry から Omni へ、2026-10-15〜）と機能の追加を急いだため、利用者から見て分かりにくい構造になった。

`Omni.Streaming` は 2026-10-19 に、長期利用のランタイムとして設計を見直した（`DevelopmentDocs/Plans/0.1.0/StreamingRuntime.md`）。この文書は、同じ考え方を VG・VO 全体に当てはめる。
- 公開の差し込み口は、実装が 2 つ以上あるものだけにする。
- 不変条件を明文化し、テストを根拠に結び付ける。
- デモの事情はデモ側に置く。

## 現状の観察（2026-10-21、HEAD fd8d4456）

### 構造
- VG の Runtime は 1 アセンブリ（`Omni.VirtualGeometry.Runtime`）にまとまっている。中身はビルド済みメッシュ、描画、惑星の World、Omni 接続、VO。
- 公開型は約 126、namespace のルートは 5 種類（`VirtualizedGeometry`、`VirtualGeometry.World`、`VirtualGeometry.Omni`、`VirtualGeometry.Streaming`、`Omni.VirtualObject`）。`VirtualGeometry.Omni` があるため、`global::Omni` と書く必要がある。
- AloneCraft/VirtualGeometry（`G:\Unity\6.6\VirtualGeometry`、2026-10-14 で停止）は core / world / object / omni の 4 パッケージに分かれ、「core は Omni に依存しない」としていた。Omni への移植で、この分割が失われた。

### 描画経路（2026-10-20〜21 の改修で 1 本になった）
- 平面の Cell は、共有の単位格子の page の instance として描く。球の Cell は、Layer の pool の頂点を使う動的な page として描く。
- どちらも `IVirtualGeometryDrawable` / `IVirtualGeometryDrawableProvider`（internal）を通り、ビルド済みメッシュと同じ選択 compute、batch、2 パスの HZB で描かれる（29722802 ほか）。
- 経路は 1 本になったが、形の種類によって規則が分かれている。

| 観点 | ビルド済みメッシュ | 地形の Cell |
|---|---|---|
| 頂点 | 16 B(UV の範囲が狭いとき)または 20 B に圧縮 | 平面は 20 B、球は 32 B の pool |
| 材質の解決 | `VirtualGeometryMaterials.TryResolve` | `TryResolveSource`（camera ごと・段ごとに呼ぶ） |
| 影 | VG 自身の cluster で落とす | 落とさない（影の段が `VirtualGeometryRenderer` へ cast している） |
| GPU 予算 | `VirtualGeometryGpuBudget` と `VirtualGeometryPagePool` | 球の pool（約 140 MiB）と `CellTileCache` は予算の外 |
| 描けない理由 | Renderer に保存 | Layer、Planar、PreCull にそれぞれ別に保存 |

### 差し込み口と重複
- 公開 interface は 14 個。実装が 0〜1 個のものが残っている（`IVirtualGeometryInstancePlacement` 0、`IVirtualGeometryCompatibleRenderFeature` 0、`IVirtualGeometryPageUploader` 1、`IPlanetCellHeightSource` 1、`IVirtualRepresentationFrame` 1）。
- 配置の概念が 3 つある。
  - `IVirtualGeometryInstancePlacement`: 実装 0 件。ビルド済みメッシュを Radial の空間に置く実装は無い。
  - `IPlanetPlacement`: 実装 2 件。
  - internal の `VirtualGeometryDrawPlacement`: 上の 2 つの行き先。
- 式の重複: MaximumScale は 6 か所（1 つは未使用）、射影の倍率は 4 か所、画面誤差の式は 3 種類（cluster、Cell、VO）。
- CPU 参照の `VirtualGeometryLodSelector` は chain 方式だけを持つ。既定の独立判定（B+H、dd8f9dbb）を、CPU 参照で試験できていない。

### 層の循環
- core の `VirtualGeometryClusterSource` が World の `PlanarGridPage` を参照する。`PlanarGridPage` は格子の定数を `PlanetLayerSource.CellQuads` から借り、`PlanetLayerSource` は `ClusterSource` の派生。
- World と VO も互いに参照している（`PlanetCellSelector` → `VirtualObjectSelector.LinearScreenSize`、`VgCellRepresentation` → `IPlanetCellResidency`）。
- World は、core の internal 型 9 種に依存している（`IVirtualGeometryDrawable`、`VirtualGeometryDrawPlacement`、`VirtualGeometryGpuPage` など）。

### 計測専用のコードが製品にある
- ソフトウェアラスタの pass と compute（`VirtualGeometryRenderFeature.SoftwareRaster.cs`、Resources の `VirtualGeometrySoftwareRaster.compute`。全 Player に入る）。static の buffer が解放されない。
- 試作の名前のまま既定で有効なフラグ（`VirtualGeometryDiagnostics.IndependentCut`）と、static で書き換えられる診断値。毎フレームの文字列の連結（`LastRecordInfo`、`CellTiles.LastWrites`）。

### 名前と実態の食い違い
改修の前の名前が残り、実際の役割と合わないものが 8 分類にわたってある（旧 cluster 経路の残り、平面も使う Planet、役割が変わった Source、試作の名前のまま既定の動作、同じ名前で別のもの、別の名前のファイルに入っている型、shader の名前、Streaming）。例: `PlanarGridPage` は平面専用ではなく、球も `CreateDynamic` で使う「Cell の単位格子の形」。一覧と新しい名前は「名前の整理」の節。

### デモとの境界
- ライブラリにデモの事情が入っている: 月の半径の既定値（`PlanetHeightTerrainSource.cs:21`）、Development 専用の `PlanetLonLat.hlsl`（Resources）、開発ツール向けの JSON（`StreamingRuntime.cs:133`）、Development の asmdef 名を挙げた InternalsVisibleTo。
- 汎用の部品がデモに取り残されている: host の組み立て（Moon と StreamingInspector）、地形とストリーミングの配線（`MoonStreamingSetup`）、タイルの HLSL（`MoonTerrainPass.hlsl`）、高さの積み重ね（2 重）、LOLA の読み込み（2 重）、`SerializedObject("poolCapacity")` の書き換え（6 重）、描けない理由の監視（4 重）、VO の画素の計算（4 重）。
- 「デモどうしはコードを共有しない」方針（`MoonDefinition.cs:6` など）があるので、共有したい部品はライブラリへ上げるしかない。

### 利用者の手順と配布
- Renderer Feature は手で（またはコードで）追加する。描けないときに Console に何も出ない。`VirtualGeometryRenderer` の設定は Inspector に出ない。地形の高さはコードの `Configure` でしか渡せない。
- 配布: Experimental には収録の規則が無く、VG を使うデモは書き出せない。compute は `Assets/` からの絶対パスで include している。

## 過去設計から引き継ぐ仕様

- **Streaming**（`DevelopmentDocs/Plans/0.1.0/StreamingRuntime.md`）: 公開の差し込み口は 4 つ（`IByteSource`、`ICatalog`、`IContentStore`、`IPayloadDecoder`）、不変条件 I1〜I5。この整理では変えない。
- **VO**（`DevelopmentDocs/Plans/0.1.0/AsteriaVirtualObject.md`）: 不変条件 1〜6（画素基準の選択、新しい表現を先に出す、決定論、Logical が正本、Radial の有無で同じ空間契約、Fail Closed）。
- **VG**: DAG の誤差は単調で、親は子の 1.25 倍以上（`VirtualGeometryBuilder.MinimumErrorGrowth`）。cut は閉包を取り、重なりも穴も作らない。子が揃うまで親を描く。対応外の環境では描かず理由を残す。
- **World**（AloneCraft/VirtualGeometry `Requirements/PlanetWorld.md` §4）: 位置の正本は Logical。float にするのはカメラ相対へ正規化した後だけ。高さの状態 Ready / Pending / Unavailable / NotProvided を混ぜない。
- **実装しない判断**（`DevelopmentDocs/Plans/History/VirtualGeometryRemainingWork.md`）: R6 visibility buffer、R7 ソフトウェアラスタ、S3 GPU 四分木選択は、計測の結果いまは実装しない。試作は計測の再現のために残す。
- **VO の部分置換**（2026-10-20 のユーザー判断）: 方法 2（クリップ領域＋置換アセット）。実装は後回し。

## 目的

1. VG を「形・もの・置き方」の 3 つの概念で説明できるようにする。「Nanite を超える」部分（World、Radial、Streaming、VO）は、その上に載る層として説明する。
2. 層ごとにアセンブリを分け、依存を下向きだけにする（循環を無くす）。
3. 公開の差し込み口を、実装が 2 つ以上あるものだけにする。
4. 名前を実態に合わせ、1 つの語彙にそろえる。
5. デモの事情をライブラリの外へ出し、デモに散らばった汎用の部品をライブラリへ上げる。
6. 利用者が Inspector だけで組めるようにする。描けないときは理由を見せる。
7. 配布できる形にする（相対 include、Development への参照なし、層ごとの asmdef）。

## 非目的

- 選択の性能の改善（BVH など。`DevelopmentDocs/Plans/0.1.0/VirtualGeometrySelectionRedesign.md` の案 C）。
- Core 側の重複（URL クエリ、Web probe、Player ビルド、深度の HLSL）の共通化。
- PlanetSurface（Demos）の契約を World に統一すること（2026-11-12 に完了。PlanetSurface は解体し、高さの部品は World の `IPlanetHeightProvider` の組だけになった）。
- 配布の書き出しへの収録（パッケージ名、版、`packages.json`）。
- VO の部分置換の実装（欄の予約だけ行う）。

## 提案設計

### 形・もの・置き方

| 概念 | 意味 | 実装 | 公開の形 |
|---|---|---|---|
| 形（Page） | cluster の DAG。頂点・index・誤差・境界 | 取り込んだ `.vgpage`、メモリで組む Cell の単位格子、Layer の pool の頂点を使う動的な page | 読み取り専用のデータと、メモリで組む page の工場 `VirtualGeometryPages` |
| もの（Drawable） | この frame に描く instance | `VirtualGeometryRenderer`（1 個）、平面と球の Cell（camera ごとに多数） | `IVirtualGeometryDrawable` / `IVirtualGeometryDrawableProvider` |
| 置き方（Placement） | camera ごとの姿勢、cull の空間、頂点の倍率と基点 | Transform（既定）、Logical/Radial、Cell ごとの配置 | `IVirtualGeometryPlacement` を 1 つだけ公開し、結果は `VirtualGeometryPose` |

- `IVirtualGeometryInstancePlacement` は削除し、`IPlanetPlacement` は「Cell ごとに Pose を返す」実装にまとめる。
- ビルド済みメッシュを Radial の空間に置くことは、統一した配置の Radial 実装で可能になる（AloneCraft/VirtualGeometry の `OmniVirtualGeometryPlacement` を移植する必要は無い）。
- `VirtualGeometryPose` に、instance ごとのクリップ領域の欄を予約する（VO の部分置換のため。使うのは後）。

### 層とアセンブリ

依存は下向きだけ。asmdef の参照は推移しないので、使う層をすべて直接参照する。

| アセンブリ（フォルダ） | 答える問い | 依存 |
|---|---|---|
| `Omni.Streaming.*`（`Experimental/Streaming`） | データはいつ届くか | なし |
| `Omni.VirtualGeometry.Runtime`（`VirtualGeometry/Runtime`） | 形・もの・置き方を GPU で選んで描く | URP。段階 8 以降は `Omni.Streaming.Core` |
| `Omni.VirtualGeometry.World`（`VirtualGeometry/World`） | 広い世界をどう分けるか（Cell の木、高さの Field、Layer、接地、Cell の頂点の pool） | Runtime、Radial.Runtime（Logical の型）、Mathematics |
| `Omni.VirtualGeometry.Radial`（`VirtualGeometry/Radial`） | Omni の空間にどう置くか | Runtime、World、Radial.Runtime |
| `Omni.VirtualGeometry.Streaming`（`VirtualGeometry/Streaming`） | 届いたデータをどう世界へ渡すか | Runtime、World、Radial.Runtime、Omni.Streaming.* |
| `Omni.VirtualObjects`（`VirtualGeometry/VirtualObject`） | この物を何で表すか | Runtime、World、Radial.Runtime、VFX |
| `Omni.VirtualGeometry.Editor`（`VirtualGeometry/Editor`） | 取り込み・shader 変換・設定 | 上のすべて |

- namespace は asmdef 名にそろえる。`*.Omni` という namespace は作らない。
- VO の namespace を複数形の `Omni.VirtualObjects` にするのは、段階 9 で作る `VirtualObject` コンポーネントと名前が衝突しない（CS0118）ようにするため。
- Development の VG の namespace は `Omni.Development.VirtualGeometry*` にする。
- `OmniRuntimeShaderLookup` の宣言は、core が Omni を参照できないので、例外として Radial の層に置く（宣言が core の shader 名を網羅していることを試験する）。

### 差し込み口の規則

| 区分 | 対象 |
|---|---|
| 公開する | `IVirtualGeometryDrawable`/`Provider`、`IVirtualGeometryPlacement`、`IVirtualRepresentation`、`IGameObjectSource`、`IPlanetHeightProvider` 系、`IPlanetCellPropertySource`（合成の部品を足す）、`IPlanetCellResidency`（段階 4 で、平面の実装に意味を持たせるか、internal にするかを決める）、Streaming の 4 つ |
| 削除する | `IVirtualGeometryInstancePlacement` |
| internal にする | `IPlanetCellHeightSource`（`CellHeights` も）、`IVirtualGeometryPageUploader` と `VirtualGeometryStreamingController`、`IVirtualRepresentationFrame` |
| 例外 | `IVirtualGeometryCompatibleRenderFeature`（利用者が自分の Feature の互換を宣言するための印。実装は利用者側） |

internal にするときは、それを使っている public なメンバーも一緒に internal にするか、シグネチャを変える（例: `VgCellRepresentation` のコンストラクタは public な `PlanetLayerSource` を受け取る）。

### 名前の整理

改修の前の名前が残り、同じ語が別の意味で使われている（2026-10-21 の名前の監査）。例: `Page` は「形」「配信の単位」「pool の大きさの方針」「pack の目録」の 4 つ、`Layer` は 3 つ、`Slot` は 6 つの意味で使われている。次の用語集にそろえる。

#### 用語集

| 語 | 意味 | 型の例（新しい名前） |
|---|---|---|
| Page（形） | 階層つきの cluster 群。取り込んだメッシュと Cell の単位格子 | `VirtualGeometryPage`、`VirtualGeometryGpuPage`、`CellGridPage` |
| Chunk（配信の単位） | Page の一部を読み込んで常駐させる単位（今の streaming の「page」） | `ChunkDescriptor`、`ChunkState`、`PhysicalChunk`、`IChunkStore`、`_VGChunkTable` |
| Drawable（もの） | 描画が 1 instance として扱うもの | `IVirtualGeometryDrawable`、`CellDrawable` |
| DrawableProvider | camera ごとに Drawable を差し込むもの。Provider はこの意味だけに使う | `IVirtualGeometryDrawableProvider` |
| Placement（置き方） | 空間に置く差し込み口 | `IVirtualGeometryPlacement`、`OmniPlacement` |
| Pose（姿勢） | Placement が camera ごとに返す結果 | `VirtualGeometryPose` |
| CameraView / CullSpace | camera の視点 / cull を行う空間 | `VirtualGeometryCameraView`、`VirtualGeometryCullSpace` |
| Cell | 四分木の 1 マス。平面と球で共通 | `CellKey`、`CellCoordinate`、`CellSelector`、`CellAnchor`、`ICellResidency` |
| Cell grid | 1 Cell の格子（N×N quad と skirt）の規約と単位格子の page | `CellGridLayout`、`CellGridPage` |
| Cell vertex pool | Cell ごとに違う頂点を slot に持つ GPU の pool | `CellVertexPool`、`_VGPoolVertices`、`_VGCellClusterBounds`、`_VGCellSlot` |
| Terrain | 地形のコンポーネント（Cell を選び、置き、描く） | `PlaneTerrain`、`SphereTerrain` |
| Planet / Sphere | 球だけに当てはまるもの（半径、緯度経度、地平線） | `PlanetLonLat`、`PlanetContactRegion` |
| Source | 地形へのデータの入力だけに使う | `ICellHeightGridSource`、`ICellPropertySource` |
| HeightField | 方向から高さを返す関数 | `ISphereHeightField` |
| Proxy / Fallback | Proxy = 低密度のメッシュ（asset）、Fallback = Proxy で描いている状態 | `ProxyMesh`、`IsFallbackVisible`、`forceFallback` |
| Slot | pool と batch の中の番号だけに使う。材質は `MaterialIndex`、texture array は `Slice` | |
| Channel | 配信データの種類（高さ、色）。今の `StreamKey.Layer` | |
| Tile | Streaming 側の四分木のマス（VG の Cell と同じ）。pack の目録は `LeafDirectory` | `TileId` |
| SecondPass | 遮蔽判定の 2 パス目（URP の Deferred と紛らわしいので Deferred と呼ばない） | `SelectSecondPass` |
| RefineMode | 細分化の方式（Independent / IndependentHysteresis / Chained）。既定は設定に置く | `_VGRefineMode` |

#### 改名表（主なもの。参照数は `.cs` の出現数で 本体/デモ/テスト/開発）

| 分類 | 今の名前 | 実態 | 新しい名前 | 参照数 | 段階 |
|---|---|---|---|---|---|
| 旧 cluster 経路の残り | `VirtualGeometryClusterSource` | Cell の頂点の pool。描画しない | `CellVertexPool`（World） | 6/0/0/0 | 2 |
| | `maximumDrawSlots` | 使われていない | 削除（builder 5 本の `FindProperty` も） | 3/1/0/0 | 1 |
| | `VirtualGeometryClusterView` | camera の視点 | `VirtualGeometryCameraView` | 17/0/3/0 | 3 |
| | `VirtualGeometryClusterShaders` | HZB の compute を読むだけ | `VirtualGeometryHzbShader` | 7/0/0/0 | 3 |
| | `VirtualGeometryGridLayout` | Cell の格子の規約。index のテンプレートは本番で未使用 | `CellGridLayout`（テンプレートは削除） | 17/0/3/0 | 1（削除）・3（改名） |
| | `VirtualGeometryPackedVertex` | 圧縮していない 32 B の頂点（名前と逆） | `VirtualGeometryVertex` | 90/0/30/0 | 3 |
| | `TryResolveSource` | VG の pass を持つ `.vgshader` の材質だけを通す | 段階 6 で `TryResolve` に統一 | 4/0/3/7 | 6 |
| | `GpuMaximumLevel` | Logical で Cell の中心を作れる最大の階層（GPU とは無関係） | `MaximumCellLevel` | 8/0/0/3 | 3 |
| | `OnCellDrawn`、`SkipDraw`、`UsesCellProperties`、`RequestRegeneration` | 上書きするクラスが 0 のフック | 削除 | — | 1 |
| 平面も使う Planet | `PlanetCellKey`、`PlanetCellCoordinate`、`PlanetCellSelector`、`PlanetSelectionView`、`IPlanetCellResidency` | 平面と球に共通の Cell | `CellKey`、`CellCoordinate`、`CellSelector`、`CellSelectionView`、`ICellResidency` | 157/4/261/4 ほか | 3 |
| | `PlanetCellFrame` | Cell の原点と方向（Logical） | `CellAnchor` | 66/0/81/0 | 3 |
| | `PlanetCellDrawSet` | 平面と球の Cell を drawable として渡す | `CellDrawableSet` | 31/0/0/0 | 2 |
| | `IPlanetPlacement`、`PlanetPlacementFrame`、`StandardPlanetPlacement`、`OmniPlanetPlacement` | 地形の Cell の置き方（平面にも使う） | 統一した `IVirtualGeometryPlacement` に吸収、`OmniPlacement` | 16/14/7、2/17/2/16 | 2 |
| | `_PlanetCellUp`、`_PlanetCellQuad`、`_PlanetCellRef` | 両方の地形が書く shader の値 | `_VGCellUp`、`_VGCellQuad`、`_VGCellRef` | 19 ファイル（.mat には無い） | 3 |
| | `PlanarGridPage` | 平面と球が共有する Cell の単位格子の page | `CellGridPage`（core の `VirtualGeometryPages`） | 15/0/21/0 | 2 |
| | `PlanetDouble3`、`PlanetTriangleSoup` | 汎用の倍精度ベクトルと三角形の集まり | `Double3`、`TriangleSoup` | 114/2/10/0、9/3/15/0 | 3 |
| 役割が変わった Source | `PlanetHeightTerrainSource` | 製品の球の地形のコンポーネント | `SphereTerrain` | 7/46/15/28 | 3 |
| | `PlanetLayerSource` | 球の選択・退避・drawable の供給。具象は 1 つ | `SphereTerrain` に統合 | 18/2/8/3 | 3 |
| | `PlanarTerrainSource` | 平面の地形のコンポーネント | `PlaneTerrain` | 2/0/12/31 | 3 |
| | `poolCapacity`（平面） | 選択数の上限の計算にだけ使う | `selectionCellBudget`（`[FormerlySerializedAs]`） | builder 6 本 | 3 |
| | `IPlanetHeightProvider`、`IPlanetCellHeightSource` | 方向から高さを返す関数 / Cell の格子の入力 | `ISphereHeightField`、`ICellHeightGridSource` | 20/8/1/0、5/0/2/0 | 3 |
| | `StreamedTerrainConnector` | 球の地形専用の接続 | `SphereTerrainStreamingConnector`（自分のファイルへ） | 1/4/0/0 | 3 |
| 試作の名前で既定の動作 | `VirtualGeometryDiagnostics.IndependentCut`、`_VGIndependentCut` | 製品の既定の細分化の方式 | 設定の `RefineMode`、`_VGRefineMode` | 2/0/0/1 | 1 |
| | `AssetBuilderVersion`、`CanUseIndependentCut` | 版番号を能力の印として使う（単位格子は版 12 を偽る） | `SupportsIndependentRefinement` | 6/8 | 1 |
| | `*Deferred`（`SelectDeferred` など） | 遮蔽判定の 2 パス目 | `*SecondPass` | 4/8/4/1 | 3 |
| | `VirtualGeometryLodSelector` | CPU の参照実装（テストだけが使う） | `VirtualGeometryCpuReferenceSelector` | 1/0/13/0 | 1 |
| 同じ名前で別のもの | `VirtualGeometryAssetBuild.BuilderVersion`（13）と `VirtualGeometryPageCodec.BuilderVersion`（3） | 変換器の版 / `.vgpage` の書式の版 | `ConverterVersion`、`PageFormatVersion` | 本体 11 | 3 |
| | streaming の「page」（`PageState` など） | 配信の単位 | `Chunk`（用語集） | `PageState` だけで 85 | 3 |
| | `VirtualGeometryPagePool` | pool の大きさの方針 | `VirtualGeometryPoolSizing` | 9/0/12/3 | 3 |
| | `VertexBase` / `BoundsBase` | 要素の offset / Cell の slot 番号 | `VertexOffset` / `CellSlot` | 11/8 | 2 |
| | `forceProxy` ほか Proxy と Fallback の混在 | Proxy = 資産、Fallback = 状態 | `forceFallback`（`[FormerlySerializedAs]`）など | — | 3 |
| shader と compute | `_VGVertices` / `_VGVerticesPacked` / `_VGVertexFormat` | 32 B の pool の頂点 / 20 B の圧縮頂点 / 形式の切替 | `_VGPoolVertices` / `_VGCompressedVertices` / `_VGVerticesCompressed` | 4/4/5 | 3 |
| | `_VGDynamicBounds`、`LoadDynamic` | Cell の pool の cluster の境界 | `_VGCellClusterBounds`、`LoadWithCellPool` | 3/5 | 2 |
| Streaming | pack の `Leaves*` と `Page*` の混在 | PMTiles の葉の目録 | `LeafDirectory`（バイナリは変えない） | 12 | 3 |
| | `StreamKey.Layer` | データの種類 | `Channel` | — | 3 |
| | `StreamKey` のコメント「平面は Face=0」 | VG の平面は Face=2 を流用 | コメントを直し、`CellKey.PlaneRootFace` を正本にする | — | 1 |
| namespace | `VirtualizedGeometry` / `VirtualGeometry.*` の綴りの揺れ | — | `Omni.VirtualGeometry.*` | — | 3 |
| | `VgCellRepresentation` | 地形の Cell の常駐を待つ VO の表現 | `TerrainCellRepresentation` | 2/0/5/3 | 3 |

#### ファイルと型を 1 対 1 にする

1 つのファイルに複数の公開型がある所を分ける（段階 3）。特に次の 3 つ。
- `VirtualGeometryGpuPage` の本体は `VirtualGeometryRenderer.cs` にある。
- `VirtualGeometryStreamingController.cs` には 7 型がある。
- `StreamedTerrainConnector` と `StreamingBehaviour` は MonoBehaviour なのに、別の名前のファイルに入っている（Scene に保存すると script の参照が切れる）。

#### 移行の規則

- コンポーネントのクラスとファイルは、.meta ごと移す。GUID が保たれ、Scene の参照は壊れない（`[SerializeReference]` は使っていないので `[MovedFrom]` は要らない）。
- シリアライズされたフィールドの名前を変えるときは `[FormerlySerializedAs]` を付け、builder の `FindProperty("…")` の文字列も同じコミットで直す。
- shader の global 名は .mat に保存されていないので、テキストの置換で足りる（デモの .shader / .hlsl / .vgshader と `RadialMoonGrid.shader`）。
- `FindKernel` と `Resources.Load` の文字列、cache の鍵、Web の probe の JSON キーは、検索で洗い出して同じコミットで直す。

### 不変条件（テストで固定する）

- VG
  - DAG の誤差は単調で、親は子の 1.25 倍以上。
  - cut は閉包を取り、重なりも穴も作らない。CPU 参照は既定の B+H を実装し、GPU の cut と集合で一致する。
  - 子が揃うまで親を描く（Fail Closed）。
  - VG で描くものは、形の種類によらず同じ規則に従う（材質の解決、描けない理由、予算、影の可否は設定で決め、型の分岐で決めない）。
- World、VO、Streaming: 上の「過去設計から引き継ぐ仕様」のとおり。
- 層（新設の `VirtualGeometryLayeringTests`）
  - asmdef の参照が上の表のとおりで、循環が無い。
  - ライブラリが Development と Demos を参照しない。InternalsVisibleTo は、同じパッケージの下流の層とテストのアセンブリにだけ渡す。
  - shader と compute の include に `Assets/` からの絶対パスが無い。compute のコンパイルエラーが 0。
  - ライブラリに個人のパスが無い。
  - 計測専用のコードと compute が、製品のアセンブリと Resources に無い。
  - `OmniRuntimeShaderLookup` の宣言が、core の shader 名を網羅している。

## 影響範囲

- ライブラリ: `Assets/Omni/Experimental/Core/VirtualGeometry/**`、`Assets/Omni/Experimental/Core/VirtualGeometry/Streaming/Common/Unity/**`。
- 利用者（asmdef の参照、namespace、名前）: Demos の Moon、EarthToMoon、CosmicScale。Development の Asteria、VirtualGeometry（Demo、Editor、Tests、StreamingTests）、StreamingInspector。テストの `Omni.Moon.Tests`、`Omni.Asteria.Tests`、`Omni.Demo.Tests`（`CosmicSceneLayoutTests:74-75` の型名の文字列）。
- ゲートと道具: `OmniOpenEditorAutomation.cs:1210-1329`（アセンブリ名と namespace のフィルター、`:1316` のリフレクションの型名）、追跡外の `Tools/*.ps1`（`Build-PrecisionPlayer.ps1` など）。
- 文書: `DevelopmentDocs/Architecture.md`、`DevelopmentDocs/Verification.md`、`DevelopmentDocs/VirtualGeometryUsage.md`、`DevelopmentDocs/Plans/0.1.0/StreamingRuntime.md`、`DevelopmentDocs/Plans/History/VirtualGeometryRemainingWork.md`、`DevelopmentDocs/Plans/0.1.0/AsteriaVirtualObject.md`、各 README、`DevelopmentDocs/CurrentWork.md`。
- 生成物: デモの `.vgshader` 6 個と Resources の 4 個は、importer の版を上げると再生成される。資産の `m_EditorClassIdentifier` の文字列は、次に保存したときに更新される（受入の検索の対象外）。

## 移行手順

各段階で、検証 → 関連文書の更新 → パス指定のコミット、の順に進める。段階 1〜5 は挙動を変えない。段階 6 以降は挙動を変えるので、1 項目ずつ測ってコミットする。着手の前に毎回、HEAD と対象パスの `git status` を確かめ、他のセッションの差分があるファイルには触らない。

| 段階 | 内容 |
|---|---|
| 0 | この設計書。基準（テストの完全修飾名と件数、撮影と数値）の記録 |
| 1 | 掃除: 計測専用のコードを製品から出す（`OMNI_VG_PROTOTYPES`、compute を Development へ、static の buffer の解放）。フラグを Feature のデバッグ設定へ。CPU 参照に B+H。式を `VirtualGeometryScreenSize` に集約（bit 単位で一致を試験）。死んだコードと古い記述の削除（`maximumDrawSlots`、使われないフック、格子の index テンプレート）。試作の名前のまま既定の動作になっているものを正しい名前に（`RefineMode`、`SupportsIndependentRefinement`、`VirtualGeometryCpuReferenceSelector`）。`PlanetLonLat.hlsl` を Development へ |
| 2 | 形・もの・置き方の契約: Drawable と Pose の公開、配置の統一、`VirtualGeometryPages` と `CellGridPage`、`ClusterSource` を World の `CellVertexPool` へ（循環を断つ）、`CellDrawableSet`、`VertexOffset` / `CellSlot`、影の段が drawable を受け取る |
| 3 | 層とアセンブリの分割（3a フォルダと asmdef、3b namespace・改名表の残り・文字列、3c テストの分割、3d 相対 include と `VirtualGeometryLayeringTests`、3e ファイルと型を 1 対 1 に）。コンパイルの確認は複製プロジェクトの batchmode（新しい asmdef には csproj が無いので offline_compile では確かめられない） |
| 4 | 差し込み口の規則の適用。公開のビルド API とデバッグ設定の API を用意してから、Editor の InternalsVisibleTo（Development 向け）を外す |
| 5 | デモから汎用の部品を上げる（`StreamingHostBuilder`、`PlanetStreamingProfile`、`StreamedPlanetTerrain`、タイルの HLSL、地形の設定 API、健全性の監視、VO の画素の計算など）。利用者を切り替える |
| 6 | 形の種類による非対称をなくす: 材質の解決、描けない理由を 1 か所に、GPU 予算に球の pool と `CellTileCache` を入れる、地形の影を設定で選べるように（既定は今と同じ）、prepass の GPU 選択の再利用 |
| 7 | 利用者の入口: Inspector、HelpBox と Console（理由ごとに 1 回）、Feature の追加ボタン、`PlanetTerrain` の設定資産、月の半径の既定値を中立に、ビルド済みメッシュの Radial 配置の受入 |
| 8 | VG の page の取得を Omni.Streaming へ載せ替える（File、Web、WebArchive の page store を削除） |
| 9 | 階層型 VO の移植（`com.virtualgeometry.object`）。統合する表現の契約を、着手前にこの文書へ書く |
| 10 | 文書の整合 |

## テスト計画

- **基準（段階 0）**: 次を記録する。
  - テストの完全修飾名と件数: `run-virtual-geometry-tests`、`run-virtual-object-tests`、`run-streaming-tests`、`Omni.StreamingInspector.Tests`、`OmniProductSceneLayoutTests`、`OmniEditorPolicyTests`、`OmniRuntimeShaderLookupsTests`、`CosmicSceneLayoutTests`。
  - 撮影と数値: `precision-check:{moon,plane,vo,plane-scale,plane-far,plane-center}`、`-precision-acceptance {mesh,plane,moon}`（Windows）、`MoonPlayCheck`、`StreamingInspectorPlayCheck`、EarthToMoon と Asteria の Play、CosmicScale の terrainstate。対象が描かれていることを確認したものだけを基準にする。
- **各段階**: 基準のゲートを再実行し、完全修飾名と件数を比べる。段階 3 で namespace が変わった後は、旧名から新名への対応表を通して比べる（対応表の無い比較は `Unavailable`）。消えたテストが無いこと、足したテストが実行されたことを確かめる。
- **挙動を変えない段階（1〜5）**: 段階 0 と、境界の値・画素数・描いた Cell の数が一致すること。背景だけが一致する画像は根拠にしない。
- **挙動を変える段階（6〜8）**: Windows と WebGPU の Player の受入を通す。
- **コンパイルの成功**: 最新の `Tundra build success` が、最新の `error CS` より後にあること。

## リスクと対策

- **他のセッションとの衝突**: VG は複数のセッションが同時に触る。段階 3 の名前の変更は、他のセッションの手元を壊すので、ほかに VG を触るセッションが無いときに行い、`DevelopmentDocs/VirtualGeometryUsage.md` を同じコミットで直す。
- **名前の変更で静かに壊れるもの**: 型名の文字列、リフレクション、namespace のフィルター、追跡外の ps1。段階 3 で、旧い名前の検索が 0 件であること（資産の `m_EditorClassIdentifier` を除く）を受入にする。
- **計測の再現性**: 試作を define で外した後も、計測台がその define を有効にすれば再現できることを確かめる（`-swraster` の bench）。
- **基準の汚れ**: 共有 Editor は作業ツリーをそのままコンパイルするので、他のセッションの未コミットの差分が基準に混ざりうる。基準は、対象パスに他のセッションの差分が無い HEAD で取る（下の「段階 0 の記録」）。

## 未決事項

- [x] chain 方式は製品の設定の選択肢として残す（段階 1 で決定。下の「段階 1 の記録」）。
- [ ] `IPlanetCellResidency` を平面にも意味のある契約にするか、internal にするか（段階 4）。
- [ ] prepass の段で、同じ frame の GPU 選択を再利用するか（段階 6。計測で決める）。

## 合意状態

- 2026-10-20〜21、ユーザーと合意した判断:
  1. 手本は Streaming（差し込み口と不変条件）と VO（Inspector の段リスト）の両方。
  2. 正本は Omni 0.1.0 だけ。AloneCraft/VirtualGeometry は参照専用。
  3. 階層型 VO は、整理の後の段階で移植する。
  4. 配布できる形まで仕上げる（書き出しへの収録は別）。
  5. デモから上げる重複は VG・VO・Streaming に関わるものだけ。
  6. VG の page の取得は、整理の後で Omni.Streaming へ載せ替える。
  7. 段階ごとに、検証が通ったらパスを指定してコミットする（push はしない）。
  8. 名前と実態の食い違い（`PlanarGridPage` など）も、整理の対象に含める（2026-10-21）。

## 段階 0 の記録

- 2026-10-21: この設計書を作成（ac91d401）。
- 作業の場所: 別のセッションが同じ作業ツリー（`G:\Unity\6.6\Omni`）で VG の中核を編集し続けていたので、ユーザーの判断で、分離した worktree（`G:\Unity\6.6\OmniVgArch`、ブランチ `vg-arch-stage1`、5e638ae7 から）で進め、終わったら 0.1.0 へ取り込む。git 管理外の生成物（Library、`Assets/Radial`、`Assets/StreamingAssets`、EarthToMoon の Timeline、MeshPlayer の OBJ、`ProjectSettings/Omni/RenderingMode.json`）は複製した。
- 基準（5e638ae7、worktree、batchmode `-force-d3d12`。結果は worktree の `TestResults/VgArchitecture/runs/baseline-*`）:
  - VG・Streaming 系（`Omni.Development.VirtualGeometry.Tests`、`Omni.Streaming.Tests`、`Omni.Development.VirtualGeometry.Streaming.Tests`、`Omni.Moon.Tests`、`Omni.StreamingInspector.Tests`）: 421 件中 418 件合格。失敗 3 件は `PlanarTerrainMeshPathTests` の `Source_*`（「`VirtualGeometry/Universal Render Pipeline/Lit` に VG pass がありません」）。batchmode の描画デバイス（D3D11）を疑ったが、`-force-d3d12` でも同じ失敗だったので否定された。原因は未特定で、HEAD の時点からある失敗として扱う。
  - 方針（`OmniProductSceneLayoutTests`、`OmniEditorPolicyTests`、`OmniRuntimeShaderLookupsTests`、`CosmicSceneLayoutTests`）: 17 件中 16 件合格。失敗 1 件は `ProductCode_DoesNotRegisterDebugMenus`（Asteria の `Omni/Asteria/Kit/Rebuild Catalog`。VG とは無関係）。
  - Player の受入は、既知の値（平面の境目 Left_embed10 0.002545 mm・Right_embed10 −0.015336 mm、月の全景の画素数 837,702 / 23,680 / 17,730 / 41,455、`Assets/Developer/Prototypes/VirtualGeometry/README.md`）を基準にする。

## 段階 1 の記録（ブランチ `vg-arch-stage1`）

| コミット | 内容 | テスト |
|---|---|---|
| 0c1a206f | 1a: 画面上の大きさの式を `VirtualGeometryScreenSize` に集約（MaximumScale 6 か所、射影の倍率 4 か所、VO の式）。World から VO への依存がなくなった。旧い式との bit 一致のテスト 5 件 | 423/426（失敗は基準の 3 件） |
| 6236d55f | 1b〜1d: `VirtualGeometryRefineMode` を Feature の設定に（既定は変えない）。page は `SupportsIndependentRefinement` を持つ（版番号を印に使わない）。計測の切替は公開しない `VirtualGeometryMeasurement` へ。ソフトウェアラスタの試作は `OMNI_VG_PROTOTYPES` のときだけ組み込み、compute は `Development/VirtualGeometry/Prototypes/Resources` へ（static の buffer の解放漏れも直した）。CPU 参照は `VirtualGeometryCpuReferenceSelector` に改名し、独立判定を実装。近づいて離れる経路の全フレーム・常駐 3 通りで、既定の B+H と Chained が同じ cut になる | 425/428（同上） |
| f9c24bf5 | 1e: 使われていない `maximumDrawSlots`・フック 4 つ・`LastSkippedCells` の削除、`PlanetLonLat.hlsl` を Development へ（相対 include）、削除済みの部品やデモを指すコメントの修正、README と Usage.md の食い違いの修正 | 425/428、方針 16/17（同上） |

- 決めたこと: Chained は製品の設定の選択肢として残す（変換器の版が古い asset は常にこの方式で描くため。既定の B+H と同じ cut になることを試験で固定した）。
- 先送り: `VirtualGeometryGridLayout` の index のテンプレートは、テストが単位格子の page の正しさの比較に使っているので、段階 3 で `CellGridLayout` に改名するときに、テスト側へ移す。
- Windows D3D12 の Player の受入（段階 1 の後、f9c24bf5。専用 clone `G:\Unity\6.6\OmniVgArchPlayer` でビルド、223.1 MB、約 46 分。結果は worktree の `TestResults/VgArchitecture/player/`）: 平面・月・メッシュとも `PASSED`。平面の境目は Left_embed10 0.002545 mm、Right_embed10 −0.015336 mm、Right_embed30 −0.031618 mm、Right_embed100 −0.015160 mm、Right_embed300 −0.021135 mm で、基準と小数 6 桁まで同じ。月の全景の画素数は 837,702 / 23,680 / 17,730 / 41,455 で完全に一致し、隙間 0 mm、描いた Cell は 68 / 228 / 342 で未準備 0。メッシュは `decision=virtual`、常駐 146 page、描いた cluster 247、2 パス遮蔽と「遮蔽なし」の撮影も通る。
- WebGPU（Chrome 155、RTX 4060 Ti。`Tools/Build-PrecisionPlayer.ps1 -Target webgpu`、97.4 MB、`Tools/Serve-MoonWeb.py` と `Tools/Invoke-PrecisionBrowser.mjs`。結果は worktree の `Logs/Precision/Web/`）: 平面・月・メッシュとも `RESULT=PASSED`。平面の画像測定は WebGPU に同期の読み戻しが無いため行わず（Windows で測る仕様）、描画 Cell と階層は確認（Right_1 76 Cell … Right_100000 127 Cell、未準備 0）。月の全景の画素数は 837,702 / 23,680 / 17,730 / 41,455 で Windows と同じ。メッシュは常駐 66→136 page で要求 0 まで精細化し `decision=virtual`。コンソールのエラーは、平面の「Texture Readback is not supported」（読み戻しを使う測定の宣言された未対応）だけ。
- 未実施: EarthToMoon・CosmicScale・Asteria の Play。
- `PlanarTerrainMeshPathTests` の 3 件の失敗: 同梱の Lit の VG shader は見つかるが、その shader に `VirtualGeometryForward` の pass が無い（`FindPass` が −1）。取り込みのエラーは無い。batchmode に固有かどうかは未確認（画面つきの Editor では通ると別セッションが報告）。原因の切り分けは未了。

### 本線への取り込み（2026-11-14）

段階 1 の枝は 2026-10-21 に本線から分かれ、その後に本線側で VG を変えたコミットが 31 件あった。取り込みでは 10 ファイルが食い違い、次のように合わせた。本線の動作は変えていない。

- 計測の切替: 本線が後から足した 4 つ（`ForceFloatUv`、`PackedGpuPool`、`GroupChunkPrune`、`NoDeltaIndex`）も `VirtualGeometryMeasurement` へ移した。`VirtualGeometryDiagnostics` に計測の切替は残っていない。
- 独立な細分化の印: 本線が後から足した page の作り手（`VirtualGeometryConnectedPool`、`VirtualGeometryGeometryPool`、`VirtualGeometrySharedGpuView`、単位格子の `CreateDynamic`）も `SupportsIndependentRefinement` を立てる。`AssetBuilderVersion` と `CanUseIndependentCut` は無くなった。
- CPU 参照（`VirtualGeometryCpuReferenceSelector`）: 段ごとの方式（Chained）は本線の共有選択器 `VirtualGeometryGroupSelection` で決め、独立な方式は段階 1 の実装で決める。本線の `VirtualGeometryConnection`（archive の接続）が段ごとの方式を呼ぶので、「テストだけが使う」ではなくなった。
- 球の誤差の式（`PlanetCellSelector`）: 式は `VirtualGeometryScreenSize.LinearPixels` を使い、本線が足した地平線近くの補正（視線と地面のなす角の正弦）はそのまま掛ける。
- 1e の削除のうち、本線が後から使い始めたものは残した: フック `SkipDraw` と `OnCellDrawn`（`PlanetLayerSource.Indexed.cs` が呼ぶ）、`RequestRegeneration`（`PlanetDeferredGenerationSourceTests` が使う）、`MoonDefinition.DrawSlots`（`MoonStreamingSetup` が別の用途で使う）。`maximumDrawSlots`、`UsesCellProperties`、`LastSkippedCells` は削除のまま（本線が後から足した `SolarSystemSceneBuilder` の書き込みも消した）。
- 本線が分かれた後に足した MaximumScale や射影の倍率の式の写しが、`VirtualGeometryScreenSize` を呼ぶ形になっているかは調べていない。

確認したこと（取り込みのコミット a7298bd2c）:

- Unity を使わない C# のコンパイル（本線の Editor が作ったプロジェクトファイルを取り込み後のソースに合わせて `dotnet build`。83 プロジェクト、エラー 0。`OMNI_VG_PROTOTYPES` を付けた場合もエラー 0）。
- 開いている Editor（Unity 6000.6.8f1）でのコンパイル: 取り込みの後の `Tundra build success`（111 項目を更新）があり、`error CS` は無い。
- VG の EditMode テスト一式（`run-virtual-geometry-tests`）: 983 件のうち合格 982、不合格 0、対象外 1。段階 1 で足した `VirtualGeometryScreenSizeTests` 5 件と `RefineModes_` 2 件、取り込みで手を入れた箇所のテスト（`PlanetDeferredGenerationSourceTests` 10 件、`SharedVertexGpuTests` 4 件、`VirtualGeometryPagePoolTests` 10 件、`IceMeshHierarchyCandidateTests` 1 件、`PlanarTerrainMeshPathTests` 10 件）が走って合格したことを、結果の XML で確かめた。

確認していないこと: Windows と WebGPU の Player の受入、デモ（EarthToMoon・SolarSystem・CosmicScale・Moon・Asteria）の Play、`OMNI_VG_PROTOTYPES` を付けた Unity でのコンパイル。上の「段階 1 の記録」の受入は取り込み前の枝での結果で、取り込み後の本線には当てはまらない。

### Core への移動（2026-11-14。2026-11-17 に取り消し）

利用者の判断（0.1 の前に Core へ入れる。API は変わることがあると書く）で、`Assets/Omni/Experimental/Core/VirtualGeometry` を `Assets/Omni/Core/VirtualGeometry` へ、VG が頼る `Assets/Omni/Experimental/Streaming` を `Assets/Omni/Core/Streaming` へ移した（`.meta` ごと `git mv`。GUID は変わらない）。

- 組み立ての単位の名前: `Omni.Experimental.VirtualGeometry.Runtime`／`.Editor`／`.Streaming` を `Omni.VirtualGeometry.Runtime`／`.Editor`／`.Streaming` にした（利用者の判断）。名前空間・型名は変えていない（段階 2 以降の名前の整理で行う）。
- 配布: `Packaging/packages.json` の `core.roots` と `OmniDistributionPackageBuilder.s_ProductRoots` に `VirtualGeometry`・`Streaming` を足し、本体の依存に `com.unity.burst` と `com.unity.modules.unitywebrequest` を足した。デモの別パッケージ（`demoSample`）の補助の範囲からは外した。
- シェーダー: 配布の道具はコードの拡張子の本文を書き換えないので、本体の VG のシェーダーの `#include "Assets/Omni/..."` を相対パスにした（10 か所）。`.vgshader` が埋め込む頂点入力の include は、取り込み役が GUID から実際の場所を求める。
- 確認: Unity のコンパイル成功。テストは、Streaming と Moon 296 件、Moon 96 件、配布の道具 13 件、製品の配置 8 件、include のパス 4 件、デモの Scene 7 件が全て合格。VG 983 件は合格 982・不合格 1（`PlanetGpuRenderConnectionTests` の段数 2。Editor で Moon の Scene を開いていると落ち、Hub を開いた状態では合格。移動とは関係が無い、テストが開いている Scene の影響を受ける問題）。Python の道具で本体のパッケージを作り、中の VG の `#include` が全て解決することを確かめた（配布物の道具の単体テスト 64 件も合格）。
- 確認していないこと: Windows・WebGPU の Player、パッケージを空のプロジェクトへ入れての取り込み、デモの Play。

### Core から Experimental へ戻す（2026-11-17）

利用者の判断（本体は小さく保ち、0.1 は本体だけを正式に配る。配布と版は 1 つのまま）で、上の 2026-11-14 の移動を取り消した。

- 場所: `Assets/Omni/Core/VirtualGeometry` → `Assets/Omni/Experimental/Core/VirtualGeometry`、`Assets/Omni/Core/Streaming` → `Assets/Omni/Experimental/Core/VirtualGeometry/Streaming/Common`（使うのが VG だけのため）、VO（`Runtime/VirtualObject`）→ `Assets/Omni/Experimental/Core/VirtualObject/Runtime`。`.meta` ごと移したので GUID は変わらない。組み立ての単位の名前も変えていない。
- VO と VG の依存を切った: VO は新しい組み立ての単位 `Omni.VirtualObject.Runtime`（参照は `Radial.Runtime` と VFX Graph だけ）。画面の大きさの式は VO の中に写しを持ち、VG の `VirtualGeometryScreenSize` と bit 単位で同じ値になることを試験（`VirtualObjectSelectorTests.ScreenSizeFormulasMatchVirtualGeometryBitForBit`）で守る。VG の地形の Cell を VO の段にする `VgCellRepresentation` は、両方を参照する橋渡し `Omni.VirtualGeometry.VirtualObjectBridge`（`Experimental/Core/VirtualGeometry/VirtualObjectBridge`）へ移した。
- 層の参照の向きと組み合わせは [Architecture](../../Architecture.md) の「層と組み合わせ」を正本とする。
