# Asteria の惑星・衛星の地表を汎用メッシュ VG へ移す

## 背景
- Asteria の惑星(`AsteriaPlanetSurface`)と衛星(`AsteriaMoonSurface`)の地表は、旧来の Cell 方式(`PlanetHeightTerrainSource`)で描いている。
- Earth(`EarthSurfaceSetup`)は、汎用メッシュ VG(`PlanetMeshGeometrySource` と `VirtualGeometryGeometryRenderer`)で描いている。他のデモも汎用経路へ揃える方針である。
- 2026-11-21 に利用者が範囲を決めた: 「惑星・月の地表を汎用メッシュ VG へ: Earth と同じ経路に移します」。

## 現状の観察
- Fact: `AsteriaPlanetSurface` は Planet に付いた `PlanetHeightTerrainSource` を `Configure(heights,radius,24,4f)` で設定し、`BuildMillisecondsPerFrame` を 4 ms にしている。衛星は最大階層 22。
- Fact: 高さは `AsteriaHeightSource` / `AsteriaMoonHeightSource`(どちらもスレッドから呼べる高さ供給)。汎用経路は `IThreadSafePlanetHeightProvider` を受け取れる。
- Fact: Earth は `new PlanetMeshGeometrySource(heights,null,null,placement,radius,maxLevel,key=>QuadArc(level))` と `VirtualGeometryGeometryRenderer.Configure(source,material,PoolCapacity,TargetPixels,maximumDrawGroups:)` で接続する。`_PlanetCellUp`/`_PlanetCellQuad`/`_PlanetCellRef` は `PlanetMeshGeometrySource.TryPlace` が自分で材質へ書く。
- Fact: Asteria のシェーダー(`AsteriaSurface.shader` から作る `AsteriaTerrain.vgshader`)は `_PlanetCell*` を読まず、`input.positionOS` を使う。Earth のシェーダーは `input.cellOS` と `_PlanetCellUp` を使う。
- Fact: 利用側は少ない。`AsteriaAutomation.cs`(516-517、613-630、1257)、`AsteriaWebEntry.cs:105`、`AsteriaTerrainDiagnostics.cs`、`AsteriaSceneBuilder.cs`(323-327)だけが `Terrain`/`Diagnostics` を使う。Asteria は接地の高さ問い合わせ(`TrySampleHeight`、`SetContactRegions`)を使っていない。
- Hypothesis(未確認): 汎用経路でも `positionOS` が旧経路と同じ意味(惑星中心の object 空間)で届く。これが成り立たないと、陰影や位置の模様がずれる。

## 過去設計から引き継ぐ仕様
- `DevelopmentDocs/Plans/0.1.0/MoonGenericMeshMigration.md`: 局所化は Logical の差分の後に行う。隣り合う group が準備できる前に被覆を交換しない。描画が終わる前に slot を再利用しない。CPU の合格を GPU・画像・Player の合格とみなさない。
- `20261113-2000-face-plane-mesh-space-precision.md`: Cell の頂点は面平面の局所原点から出す。巨大な絶対値を早く float にしない。
- `DevelopmentDocs/Plans/0.1.0/EarthDesign.md`: 惑星は汎用 VG の producer。地面の高さは描画の三角形と同じ根拠で扱う。
- Asteria 固有: 材質の RenderQueue・Keywords・Pass・プロパティと、`AsteriaSceneBuilder` が作る GUID・Scene 参照を保つ。

## 目的
- 惑星と衛星の地表を、Earth と同じ汎用メッシュ VG 経路で描く。
- 見た目(色、陰影、Radial 対応、深度)と撮影・受入の待ちの判定を保つ。

## 非目的
- 峡谷・都市・中継など、メートルのしきい値で動く部品(`AsteriaCanyon`、`AsteriaLayeredCity`、`AsteriaRelay`)の VO 化。
- 他のデモ(EarthToMoon、CosmicScale、SolarSystem、Moon)の移行。
- シェーダーの見た目の変更、品質設定の調整。

## 提案設計
1. 地表の部品を共通化する小さな型 `AsteriaSurfaceGeometry`(Runtime/Planet)を作る。入力は高さ供給・半径・最大階層・材質・`OmniPlanetPlacement`・`VirtualGeometryGeometryRenderer`。中で `PlanetMeshGeometrySource` を作り、`MaximumPublicationRegions`、`Configure` を Earth と同じ形で呼ぶ。
2. `AsteriaPlanetSurface` と `AsteriaMoonSurface` は、`PlanetHeightTerrainSource` の代わりに Planet/衛星 GameObject の `VirtualGeometryGeometryRenderer` を使う。公開する形(`Diagnostics`、`OverrideUpdateBudget`、`HeightSource`、`Configure`)は保つ。`Terrain` プロパティは、型が変わるため `Renderer`(`VirtualGeometryGeometryRenderer`)へ替える。
3. `AsteriaTerrainDiagnostics.Read` は `VirtualGeometryGeometryRenderer` の `DeepestSelectedLevel`、`DrawnCount`、`PendingGeneration` から作る。Game Camera 限定の値は `SelectedForCamera`(Camera 別)で読む(別 Camera が全体の値を上書きする問題は既知。`vg-test-last-selection-is-global`)。
4. `AsteriaSceneBuilder`: `PlanetHeightTerrainSource` を `VirtualGeometryGeometryRenderer` に置き換える。材質は `AsteriaTerrain.vgshader` のまま使い、まず Cell 原点の意味が合うかを実機で確かめる(未決事項 1)。
5. 1 フレームの生成予算(`BuildMillisecondsPerFrame`)は汎用経路にない。`OverrideUpdateBudget` は、汎用側が持つ予算(worker 数、1 フレームの登録数)の変更へ対応づける。対応できないときは、撮影の待機(`AsteriaAutomation`)が既存の `Diagnostics.IsSettled` だけで待てることを確かめ、`OverrideUpdateBudget` は互換のため残して何もしない旨を明記する(未決事項 2)。

## 影響範囲
- `Development/Asteria/Runtime/Planet/AsteriaPlanetSurface.cs`、`Runtime/Moons/AsteriaMoonSurface.cs`、`Runtime/Core/AsteriaTerrainDiagnostics.cs`、`Runtime/Narrative/AsteriaWebEntry.cs`
- `Development/Asteria/Editor/AsteriaSceneBuilder.cs`、`AsteriaAutomation.cs`、`Asteria.unity`(再生成)
- `Development/Tests/EditMode/Asteria/` の関連テスト
- 文書: `DevelopmentDocs/Plans/0.1.0/AsteriaVirtualObject.md`、`DevelopmentDocs/VirtualGeometryUsage.md`、`DevelopmentDocs/Verification.md`

## 移行手順
1. 衛星 1 つ(最も小さい)で、`AsteriaSurfaceGeometry` を試作し、同じ姿勢の画像を旧経路と並べて比べる(陰影・位置の模様・深度)。
2. 惑星へ広げる。`AsteriaTerrainDiagnostics`、自動操作、Web 入口を直す。
3. `AsteriaSceneBuilder` を直し、Scene を作り直す(GUID と Scene 参照を保つ)。
4. 旧経路の部品(`PlanetHeightTerrainSource`)が Asteria から参照されないことを確かめる。

## テスト計画
- 段階別: コンパイル → Asteria の EditMode テスト → 汎用 VG の短い回帰 → Scene を開いた Play の撮影。
- 新規: `AsteriaSurfaceGeometry` が高さ供給・半径・最大階層を正しく渡すこと、`Diagnostics` が Game Camera の値で作られること。
- 実画面: 惑星の遠景・低空・地表、衛星の遠景・地表を、移行前の画像と並べ、背景だけの一致を合格にしない(対象が描かれていることを確認)。
- 実行後は `Logs/Editor.log` のエラーと警告を、変更が原因・もとから・環境由来に分けて報告する。

## リスクと対策
- 材質の位置の意味が違い、陰影がずれる: 手順 1 の画像比較で確認し、違えば `AsteriaSurface.shader` 側を `cellOS` と `_PlanetCellUp` に合わせる(Earth の形)。
- 汎用経路は連続メッシュ(つなぎ目の共有)のため、準備・登録の負荷が旧経路と違う: 負荷と GC を移行前後で測る。
- 撮影の待ちが変わる: `Diagnostics.IsSettled` の定義を保ち、撮影の回帰を流す。

## 未決事項
(解決済み。下の「実装の結果」を参照)

## 合意状態
- [x] 範囲: 惑星・衛星の地表を汎用メッシュ VG へ(利用者、2026-11-21)
- [x] この設計書の内容(本書)への合意(利用者、2026-11-21)

## 実装の結果(2026-11-21)
- `AsteriaSurfaceGeometry`(配線)を足し、惑星・衛星の部品と診断、Builder、`status` の表示を汎用経路へ替えた。シェーダー(`AsteriaTerrain.vgshader`)は変更なし。
- 未決 1(`positionOS`): 惑星の遠景(Cell 階層 1)・低空(14)・地表近く(22)、衛星の遠景・200 km・4 km・50 m を撮影し、色・陰影・昼夜の境が自然に描かれることを目で確かめた。移行前の同じ撮影の画像は残っていないため、画素の差分比較は未実施。
- 未決 2(`OverrideUpdateBudget`): 汎用側に 1 フレームの作成時間の予算は無い。メソッドは互換のために残し、引数の検査だけ行う(撮影は `Diagnostics.IsSettled` だけで 5〜8 秒で収束した)。
- 設計時に見落とした点: Earth と同じ pool(3,072 Cell)を 3 つの地表が取り合い、VG の GPU 予算(1 GiB)を超えて、共有フレームの確保が失敗し、何も描かれなかった(`DrawError` は出ない)。惑星 1,536、衛星 640 Cell に下げて解消した。確保の失敗が無言になる点は、汎用 VG 側の課題(今回は変更しない)。
- 検証: 実コンパイル成功、Asteria の EditMode テスト 473 件合格・1 件失敗(`.meta` の GUID 重複。Radial と VersionedUrp~ の重複で、今回の変更の前からある)。
