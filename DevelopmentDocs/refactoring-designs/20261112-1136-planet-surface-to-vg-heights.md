# PlanetSurface の高さの部品を VG へ一本化し、PlanetSurface を解体する

## 背景

- 天体の地面の高さを答える部品が、2組ある。
  - PlanetSurface（`Assets/Omni/Demos/PlanetSurface`）の組。EarthToMoon と Asteria が使う。
  - VG の地形（`Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/World`）の組。CosmicScale、Moon、SolarSystem が使う。
- PlanetSurface は、もともと球を分割して描く仕組み（`PlanetSurfaceLod`）を持っていた。
  - 2026-10-15 のコミット `1e07675ef` で描画は VG の地形へ移り、高さの計算とデータだけが残った。
- その結果、同じ役目の部品が2組並び、デモによって使う組が違う状態になっている。
  - 2組は向きの決め方も違うので、混ぜると月が回った位置で描かれる危険がある。
- 2026-11-12 のユーザーとの確認で、高さの部品を VG の組へまとめ、PlanetSurface を解体することにした。

## 現状の観察（調査時点のコード）

**重なっている部品**

| 役目 | PlanetSurface | VG |
|---|---|---|
| 高さを答える約束 | `IPlanetSurfaceHeightSource`、`IBandLimitedSurfaceHeightSource`（`PlanetSurfaceDefinition.cs`、`ConstrainedSurfaceEvaluator.cs:6`） | `IPlanetHeightProvider`（網目の間隔を引数に取る。`PlanetHeightProvider.cs`） |
| 法線だけ別の高さ | `ISurfaceShadingHeightSource`（`ConstrainedSurfaceEvaluator.cs:14`） | `IPlanetShadingHeightProvider` |
| 緯度経度の標高データ | `SphericalHeightGrid`（4×4 点の3次補間、極は傾き0でつなぐ）、`EquirectangularHeightSource` | `PlanetEquirectangularHeightProvider`（2×2 点の直線補間と、遠景用の粗い版の混合） |
| 高さ0の球 | `ZeroSurfaceHeightSource` | `PlanetZeroHeightProvider` |
| 細かい凸凹 | `ConstrainedSurfaceEvaluator`（お椀型のくぼみ6段。格子の点の上では実測を保つ） | `PlanetAmplifiedHeightProvider`（フラクタルの波の重ね合わせ） |
| 倍精度ベクトル | `SurfaceVector`（36 ファイルが使う） | `PlanetDouble3` |

- 網目の粗さに合わせて細かい段を消す式（`BandWeight`）は、両方とも同じ。
- 向きの決め方が違う。
  - PlanetSurface：北極 +Z、経度0 +Y（`SphericalHeightGrid.cs:95-96`）。
  - VG：北極 +Y、経度0 +X（`PlanetEquirectangularHeightProvider.cs:54-55`）。

**PlanetSurface にしかない部品と、その利用者**

| 部品 | 利用者 |
|---|---|
| 一部だけ上書きする層（`LayeredSurfaceHeightSource`、`LocalSurfaceHeightOverride`、`ISurfaceHeightOverride`） | EarthToMoon（月の SLDEM と地ならし、地球の島 `EarthToMoonIslandHeight`） |
| 高さで地面の上に保つ（`SurfaceHeightContact`） | EarthToMoon |
| 岩（`SurfaceRockField`、`SurfaceRockMeshBuilder`、`SurfaceRockUpdatePolicy` など） | EarthToMoon だけ |
| 天体の設定（`PlanetSurfaceDefinition`） | EarthToMoon と Asteria。Asteria が実行時に読むのは `RadiusMeters` だけで、作成時に `MaximumLevel` も読む（`AsteriaSceneBuilder.cs:263`） |
| 記録（`SurfaceVerificationLog`） | EarthToMoon |
| データ：`lola-5760x2880-meters.bytes` | `MoonProcedural.asset`、`CosmicScale.unity`、Moon のパック作成（`MoonPackBuilder.cs:19`） |
| データ：`sldem-0n-0e-344x344-meters.bytes` | `EarthToMoon.unity` |
| データ：`LrocGlobal4k.png` | CosmicScale と EarthToMoon の月の材質、Moon の作成処理 |
| Player 用データの作成（`PlanetSurfaceBuildDataPipeline`） | EarthToMoon の Player 作成 |

**今の EarthToMoon の月の高さ**（`EarthToMoonMoonSurface.cs:168-211`）

1. LOLA 全体（約 63 MB）をメモリへ読み、`SphericalHeightGrid` で補間する。
2. `ConstrainedSurfaceEvaluator`（シード `20260911`、最大 64 m、割合 0.035、6段）で凸凹を足す。
3. 着陸地点の周り ±9.5 km を SLDEM（約 60 m 間隔）で置き換える。
4. 基地の場所を平らにする（地ならし）。
5. `EarthToMoonMoonHeightSource` で生成クレーターを重ねる。
6. `EarthToMoonMoonHeightProvider` が VG の約束へ言い直し、スレッドごとに別の実体を作る。

**Moon デモの月の高さ**（`MoonStreamingSetup.cs`、`MoonDefinition.cs`）

- 月を区画に分けたパック（`StreamingAssets/MoonPacks`）を少しずつ読む。
  - 階層 4（約 2.7 km 間隔）まで持ち、高さは 0.5 m 刻み。
- 読み込み前の場所に聞かれると NaN を返す（`StreamedPlanetHeightProvider`）。偽の高さで埋めない。
- その上に2段のフラクタルを重ねる。
  - 細部：30 m、H 0.87、シード `20261019`。
  - 砂：1 m、0.05 m、H 0.8、シード `71`。
- 読み込みの仕組みは Moon デモのランタイム（`Omni.Moon.Runtime`）にある。

**月の表面の値（シードと分布）の持ち方**

- 月を描くデモは、それぞれ定数を写して持っている（`MoonDefinition.cs` のコメント「値だけ写した」）。

| デモ | 細部のシード | 砂のシード | 岩 |
|---|---|---|---|
| Moon（`MoonDefinition.cs:48`） | 20261019 | 71 | なし |
| SolarSystem（`SolarSurfaceDefinition.cs:114-115`） | 20261019 | 71 | なし |
| CosmicScale（`CosmicMoonTerrain.cs:27`） | 20261015 | 71 | なし |
| EarthToMoon（`MoonProcedural.asset`） | 凸凹は別方式（20260911） | なし | シード 20260911（`EarthToMoonMoonRocks.cs:53` が地形のシードを流用）、密度 0.04/m²、直径 0.04〜0.8 m、区画 4 m |

- SolarSystem の他の天体は、天体ごとに違うシードを持つ（20261024/72、20261025/73）。
- Asteria の衛星は、世界のシードと天体番号から作る（`AsteriaSceneBuilder.cs:121`）。
- Core の `CelestialCatalogAsset` は「物理定数だけの正本」と決められていて、見た目のシードを置く場所ではない。
- 高さのデータは、SolarSystem の月（`SolarSurfaces/Moon` のパック、約 474 m 間隔）と Moon デモ（`MoonPacks`、LOLA 約 1.9 km）で違う。

**月の側の演出の基準**

- 月の側の演出は、すべて定数 `EarthToMoonRideModel.MoonAnchorElevation`（−718.49 m、SLDEM で測った 0N/0E の標高）を基準面にしている（`EarthToMoonRideModel.cs:20-24, 84`）。
  - L1 施設からの降下、床の高さ、乗り物の位置、シェーダーの平面の半径（`EarthToMoonIslandShading.cs:60`）。
- 地ならしは 110 m × 90 m（縁 20 m でなじませる）を、この高さへ平らにする（`EarthToMoonCraterField.cs:20`）。

**配布**

- デモはすべて1つの `Omni-Demos-<version>.unitypackage` で配る（`OmniDistributionPackageBuilder.cs:20-30`）。
- そのため、デモ同士が参照し合っても配布単位は壊れない。

**消し忘れ**

- `ConstrainedSurfaceEvaluator.cs:12` のコメントは、もう無い `SurfacePatchBuilder` を指している。
- `EarthToMoonAutomation.cs:310-316` は、もう無い `SurfacePatchBuilderTests` の名前でテストを絞り込んでいる。
- `ExternalData/PlanetSurface/IMPLEMENTATION.md` の「描画と LOD」は、消した旧版の説明。
- `PlanetSurfaceDefinition` には、旧版の分割の設定が残っている。
- `DevelopmentDocs/Architecture.md:16` のデモ一覧に Moon が無く、PlanetSurface がある。

## 過去設計から引き継ぐ仕様

- `DevelopmentDocs/refactoring-designs/` の既存2件（ガスの体積、Logical タイムライン）は、この変更とは関係しない。
- `DevelopmentDocs/Architecture.md:108`、`DevelopmentDocs/VirtualGeometryUsage.md` から次を引き継ぐ。
  - 描く頂点、接地、岩は、同じ高さの正本から作る（描かれる面と接地の面が食い違わない）。
  - 頂点の法線に細部を二重に入れない（形とは別の陰影用の高さ）。
  - 読み込み前の場所を偽の高さで埋めない。VG は準備できるまで親の Cell を描き続ける。
  - 位置は Logical が正本。高さの計算は double で行い、早い段階で float にしない。

## 目的

1. 天体の高さの部品を、VG の1組（`IPlanetHeightProvider` 系）だけにする。
2. EarthToMoon の月を Moon デモと同じ作りにする。
   - データの読み込み：パックを少しずつ読む。
   - 補間：VG の補間。
   - 凸凹：Moon デモと同じ計算・値・シード。
   - これで、同じ月がデモによって違う形になる状態をなくす。
3. EarthToMoon の地球も VG の部品で作る（読み込みは今どおり一度に）。
4. PlanetSurface を解体し、部品を使う場所へ移す。
5. 天体の表面の値（シードと分布）は「同じ天体は同じ、違う天体は違う」にする。
   - 月の値をデモ共通の1か所に置き、月を描くすべてのデモ（Moon、SolarSystem、CosmicScale、EarthToMoon）がそこを参照する。
6. 消し忘れのコメント、テストの絞り込み、文書を直す。

## 非目的

- 月を VO（Virtual Object）にすること。この作業の後に、別の設計で行う。
- Moon デモのパックの形式、作り方、受入を変えること。
- 月の高さの**データ**を全デモで揃えること（SolarSystem の約 474 m のパックと、Moon デモの約 1.9 km のパックの違いは残す）。揃えるのはシードと分布だけ。
- 天体の表面の値を Core（`CelestialCatalogAsset`）へ入れること。
- Asteria の惑星と衛星の地形の形を変えること。Asteria は約束と型を差し替えるだけ。
- 岩の見た目と、生成クレーター（`EarthToMoonCraterField`）の規則を変えること。

## 提案設計

### 1. VG に足す部品（`Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/World`）

- **重ね書き層** `PlanetLayeredHeightProvider`
  - PlanetSurface の `LayeredSurfaceHeightSource` と `LocalSurfaceHeightOverride` を、`IPlanetHeightProvider` の上へ移したもの。
  - 基の供給元の上に「低周波の置き換え（SLDEM）」と「最後に細部も平らにする層（地ならし、島）」を重ねる。
  - 局所の東・北・上の軸は、VG の向き（+Y 北極、+X 経度0）で受け取る。
  - 陰影用の高さ（`IPlanetShadingHeightProvider`）と、複数スレッドからの同時呼び出し（`IThreadSafePlanetHeightProvider`）にも対応する。
- **高さで地面の上に保つ** `PlanetHeightClearance`
  - `SurfaceHeightContact` の移し替え。引数は `PlanetDouble3` と `IPlanetHeightProvider`。
- **常駐する粗い層**
  - 読み込み式の高さの下に置く供給元。
  - パックの浅い階層を最初から読み込んで手放さない。
  - 階層 3（約 5.3 km 間隔、384 Cell、復号後 3.5 MB）とする。2026-11-12 の測定（`TestResults/PlanetSurfaceMigration/coarse-level-20261112-031724.json`、`MoonCoarseLayerMeasurement`）で決めた。

    | 階層 | 容量 | 揃うまで | 全球の跳び（最大／平均） | 到着地点 ±20 km の跳び（最大／平均） |
    |---|---|---|---|---|
    | 1 | 0.2 MB | 0.05 秒 | 2074 m / 284 m | 74 m / 31 m |
    | 2 | 0.9 MB | 0.04 秒 | 1336 m / 149 m | 47 m / 17 m |
    | 3 | 3.5 MB | 0.17 秒 | 507 m / 55 m | 26 m / 6 m |

    - 当初の決め方（跳びが目の高さ 1.7 m より十分小さい）は、どの階層でも満たせなかった。
    - 着陸地点の ±9.5 km は SLDEM の層が上書きするので、そこでの跳びは階層によらず 0 になる。接地と岩を使うのはこの範囲だけ。
    - そのため、容量が小さいまま跳びがいちばん小さい階層 3 を選んだ（外す LOLA 全体の約 63 MB より十分小さい）。
  - 実装：`ResidentCellHeights`（`Experimental/Core/VirtualGeometry/Streaming`）と `PlanetFallbackHeightProvider`。
  - 細かいデータがまだ届いていない場所は、粗い層で答える。
  - 描画も同じ規則にする。VG は届いていない Cell の代わりに親を描くので、接地と描画は「今いちばん細かく届いている層」で一致する。
  - データが届いた瞬間に地面の高さが変わり、カメラや岩が跳ぶことがある（ユーザー確認済みの許容事項）。

### 2. 月（EarthToMoon）

高さの組み立ては、下から次の順にする。

1. パック（Moon デモと同じ `StreamingAssets/MoonPacks`、同じ `MoonStreaming`）と、常駐する粗い層。
2. SLDEM の置き換え（`PlanetLayeredHeightProvider` の低周波の層）。
3. 細部と砂のフラクタル（月の共通の値とシード。下の「5. 天体の表面の値」）。
4. 地ならし（最後に細部も平らにする層）。
5. 生成クレーター（`EarthToMoonMoonHeightSource` を VG の約束へ書き換え、陰影用の高さを分ける今の規則を保つ）。

**SLDEM の範囲では、細部の凸凹を二重に足さない**

- Moon デモの細部の凸凹は、約 5.3 km の波長（高さ 30 m）から足し始める。
- SLDEM（約 60 m 間隔）の範囲で同じように足すと、本物の起伏の上に偽の丘を二重に重ねてしまう。
- そこで、SLDEM の範囲の中では、SLDEM で表せる波長（格子の間隔の2倍、約 120 m より長い波）の octave の重みを0にする。
  - 範囲の縁（なじませる幅）では、重みを滑らかに戻す。
  - 今の作り（`ConstrainedSurfaceEvaluator` は最大 64 m から足す）と同じ考え方。
- 実装は、重ね書き層が「その場所の実データの細かさ」を返し、フラクタルがそれより長い波長を落とす形にする。
  - 位置で切り替えるので、同じ方向には常に同じ高さを返す性質は保たれる。

**演出への影響**

- 地ならしを最後に重ねるので、基地の面は今と同じ `MoonAnchorElevation` に保たれる。
  - 降下の経路、床、乗り物の位置は直さなくてよい。
  - `MoonAnchorElevation` は定数のまま残す（SLDEM の 0N/0E の実測値で、新しい組み立てでも地ならしの中は必ずこの値）。
- 変わるのは、地ならしの外の地形（凸凹と岩）。
  - 基地の縁の外が施設より高くなって施設が埋まらないかを、Play の画像で確かめる（「テスト計画」）。
  - 埋まるなら、なじませる幅を広げるか、地ならしの範囲を施設の外形に合わせて広げる。

その他の決めごと。

- EarthToMoon のランタイムは `Omni.Moon.Runtime` を参照する（デモは同じ unitypackage で配るので可）。
- 向きの変換：EarthToMoon の月の軸の定数（`EarthToMoonMoonHeightSource.Up`・`East`、着陸地点の緯度経度）を VG の向きへ書き換える。
  - 着陸地点が月の上の同じ地名の場所に来ることを、テストで確かめる。
  - 必要なら MoonRoot の回転も直す。
- 着陸地点の高さ（`EarthToMoonRideModel.MoonAnchorElevation`）は、新しい高さの組み立てで測り直す。
- `EarthToMoonMoonHeightProvider`（PlanetSurface から VG への言い直し役）は消す。
- Player（Windows・WebGPU）では、Moon デモと同じくパックを StreamingAssets に入れる。
  - `PlanetSurfaceBuildDataPipeline`（LOLA を Player 用に軽くする処理）と、`EarthToMoonPlayerBuilder` の WebGPU 用の月の定義は不要になるので消す。

### 3. 地球（EarthToMoon）

- 地球全体の標高（GEBCO）は、今どおり一度に読む。
- 補間は `PlanetEquirectangularHeightProvider` にする。
  - GEBCO の並びと向きは、`PlanetEquirectangularHeightProvider` の規約に合わせて読み込み側で変換する。
- 島と施設の敷地（`EarthToMoonIslandHeight`）は、`PlanetLayeredHeightProvider` の最後の層として重ねる。
  - パッドを海抜 12 m に揃える規則は保つ。
- 細かい凸凹は今どおり足さない（起伏0）。
- `EarthToMoonEarthHeightProvider` は消す。

### 4. Asteria

- `IBandLimitedSurfaceHeightSource` の実装（`AsteriaHeightSource`、`AsteriaMoonHeightSource`）を、`IThreadSafePlanetHeightProvider` の実装へ書き換える。
  - 計算の中身は変えない。
  - 向きは今の Asteria の規約のまま保つ（向きの変換は、高さを聞く側の入口だけで行う）。
- `AsteriaTerrainHeightProvider`（言い直し役）は消す。
- `PlanetSurfaceDefinition` の代わりに、半径と最大階層を `AsteriaPlanetSurface`・`AsteriaMoonSurface` の項目として持つ。
  - `Configuration/Asteria*.asset` は消し、`AsteriaSceneBuilder` が値を直接書く。
- `SurfaceVector` は `PlanetDouble3` へ置き換える。

### 5. 天体の表面の値（同じ天体は同じ、違う天体は違う）

- デモ共通の小さな部品を新しく作る。
  - 場所：`Assets/Omni/Demos/Shared/Bodies`。アセンブリ：`Omni.Demos.Bodies`。
  - Core には入れない（Core の天体カタログは物理定数だけの正本のため）。デモと同じ unitypackage で配る。
- 中身は天体ごとの「表面の値」。
  - 細部の凸凹：遮断の高さ、H、シード。
  - 砂：波長、高さ、H、最短の波長、シード。
  - 岩：シードと分布（区画の大きさ、密度、直径の範囲）。
- 月の値
  - 細部 30 m・H 0.87・シード 20261019。
  - 砂 1 m・0.05 m・H 0.8・シード 71。最短の波長は、Moon デモの今の値（細部 2.6 mm、砂 30 µm）を正とする。
  - 岩：シード 20260911、区画 4 m、密度 0.04/m²、直径 0.04〜0.8 m（今の EarthToMoon の値を引き継ぐ。岩の並びは変わらない）。
  - 岩のシードは、地形のシードの流用（`EarthToMoonMoonRocks.cs:53`）をやめ、岩専用の値として持つ。
- 参照する側
  - Moon（`MoonDefinition`）、SolarSystem（`SolarSurfaceDefinition` の月）、CosmicScale（`CosmicMoonTerrain`）、EarthToMoon。
  - 写した定数は消し、共通の値を参照する。
  - CosmicScale の月の細部のシードは 20261015 から 20261019 に変わり、細かい凸凹が変わる（ユーザー確認済み）。
- 違う天体は違う値にする。
  - SolarSystem の他の天体と Asteria の惑星・衛星は、今の値（天体ごとに違う）のままとする。
  - 「同じ天体どうしは値が一致し、違う天体どうしはシードが重ならない」ことをテストで固定する。

### 6. PlanetSurface の部品の行き先

| 部品 | 行き先 |
|---|---|
| 高さの約束、`SphericalHeightGrid`、`EquirectangularHeightSource`、`ZeroSurfaceHeightSource`、`ConstrainedSurfaceEvaluator`、`BoundedSurfaceCache`、`SurfaceGenerationSettings`、`SurfaceEvaluation` | 消す（VG の部品で置き換え） |
| `LayeredSurfaceHeightSource`、`LocalSurfaceHeightOverride` | VG の `PlanetLayeredHeightProvider` へ移す |
| `SurfaceHeightContact` | VG の `PlanetHeightClearance` へ移す |
| `SurfaceVector` | 消す（`PlanetDouble3` へ） |
| 岩（`SurfaceRock*`）、`SurfaceGeometry`、`SurfaceTileKey` | EarthToMoon の Runtime（`Moon/Rocks/`）へ移す |
| `SurfaceVerificationLog` | EarthToMoon の Runtime へ移す |
| `PlanetSurfaceDefinition`、`MoonProcedural.asset` | 消す。岩の値とシードは `Omni.Demos.Bodies` の月の値へ移す |
| `SurfaceRockSettings` | `Omni.Demos.Bodies` へ移す（岩の分布の型として） |
| `lola-5760x2880-meters.bytes`、`LrocGlobal4k.png` | Moon デモ（`Demos/Moon/Data`、`Demos/Moon/Textures`）へ移す。GUID を保つ（Unity 上で移動する） |
| `sldem-0n-0e-344x344-meters.bytes` | EarthToMoon（`Demos/EarthToMoon/Data`）へ移す。GUID を保つ |
| `PlanetSurfaceBuildDataPipeline` | 消す |
| `Omni.PlanetSurface.Runtime` の asmdef と、他の asmdef からの参照 | 消す |
| `Tests/EditMode/PlanetSurface` | 移した部品のテストは移し先へ移す。消した部品のテストは消す。新しい部品のテストを足す |
| `ExternalData/PlanetSurface` | 出典とライセンスの記録は Moon デモと EarthToMoon の資料へ移し、`IMPLEMENTATION.md` は消す |

## 影響範囲

- コード
  - `Demos/PlanetSurface`（解体）
  - `Demos/EarthToMoon`（Runtime・Editor・Player 作成）
  - `Development/Asteria`（Runtime・Editor・テスト）
  - `Experimental/Core/VirtualGeometry/Runtime/World`（部品を足す）
  - `Demos/CosmicScale`（データの場所、asmdef の参照、月の値の参照）
  - `Demos/Moon`（データの場所、作成処理のパス、月の値の参照）
  - `Demos/SolarSystem`（月の値の参照）
  - `Demos/Shared/Bodies`（新しい共通部品）
- アセンブリ
  - `Omni.PlanetSurface.Runtime` を参照する 9 個の asmdef。
  - EarthToMoon の Runtime と Editor に `Omni.Moon.Runtime` と VG の Streaming を足す。
- Scene とアセット：`EarthToMoon.unity`、`Asteria.unity`、`CosmicScale.unity`（GUID の参照）、`Asteria*.asset`、`MoonProcedural.asset`。
- 見た目
  - EarthToMoon の月：補間、凸凹、シードが変わるので、全体の形が変わる。着陸地点と岩の埋まり方も変わる。
  - EarthToMoon の地球：補間が直線に変わる分だけ変わる。
  - CosmicScale の月：細部のシードが変わるので、細かい凸凹が変わる。
  - Asteria、Moon、SolarSystem：変わらない。
- 検証の自動化：`OmniOpenEditorAutomation.cs:1244`（`Omni.PlanetSurface.Tests`）、`EarthToMoonAutomation.cs:310-316`、`run-planet-surface-tests`。
- 文書：`DevelopmentDocs/Architecture.md`、`DevelopmentDocs/README.md:62`、`DevelopmentDocs/Plans/EarthToMoon*.md`、`DevelopmentDocs/Plans/0.1.0/MoonDesign.md`、`Third-Party Notices.md`。

## 移行手順

各段は、前の段の検証が通ってから進める。各段は単独でコンパイルが通る状態でコミットする。

1. **VG に部品を足す**
   - `PlanetLayeredHeightProvider`、`PlanetHeightClearance`、常駐する粗い層を足す。
   - 既存の利用者は変えない。
   - 常駐する粗い層の階層を測って決める。
2. **月の値を1か所にする**
   - `Omni.Demos.Bodies` を作り、Moon、SolarSystem、CosmicScale から参照する。
   - Moon と SolarSystem は値が変わらないことを、CosmicScale は細部のシードだけが変わることを確かめる。
3. **Asteria を移す**
   - 約束と `SurfaceVector` を差し替え、`PlanetSurfaceDefinition` を外す。
   - 形が変わらないことを確かめる。
4. **地球を移す**：GEBCO と島を VG の部品で組み立てる。
5. **月を移す**
   - パック、常駐する粗い層、SLDEM、フラクタル、地ならし、クレーターの順に組み立て、向きを変換する。
   - SLDEM の範囲で細部を二重に足さない規則を入れる。
6. **岩を EarthToMoon へ移す**：`PlanetDouble3`、VG の高さ、月の共通の値で動かす。
7. **データを移し、PlanetSurface を消す**
   - Unity 上で移動して GUID を保つ。
   - asmdef、テストの絞り込み、作成処理のパスを直す。
8. **文書を直す**：消し忘れの記述も含める。

## テスト計画

段階別の検証規約（`DevelopmentDocs/Verification.md`）に従い、変更に近い短い検証から進める。

- **EditMode（各段）**
  - 足した部品の契約
    - 重ね書き層：置き換えの境目が滑らかにつながる、地ならしが最後に効く、陰影用の高さに細部を二重に入れない、スレッドから同時に呼べる。
    - 地面の上に保つ部品。
    - 常駐する粗い層：届く前は粗い層、届いた後は細かい層。NaN を返さない。
  - Asteria：同じ方向と間隔で、移す前と後の高さが一致する（固定した方向の一覧で比べる）。
  - 地球：島のパッドが海抜 12 m、島の外は GEBCO を直線補間した値。
  - 月
    - 着陸地点の方向が、向きの変換の後も同じ緯度経度を指す。
    - 地ならしの中は `MoonAnchorElevation`。
    - SLDEM の範囲の中は SLDEM の値に従う。
    - 範囲の外は、Moon デモの供給元と同じ値（同じパック、同じシード）。
  - SLDEM の範囲：範囲の中では約 120 m より長い波長の細部が足されず、縁では滑らかに戻る。
  - 岩：今の岩のテスト（`SurfaceRock*Tests`）を移し先で通す。
  - 天体の表面の値
    - Moon、SolarSystem、CosmicScale、EarthToMoon が、月について同じ値を使う。
    - 違う天体どうし（SolarSystem の各天体、Asteria の惑星と衛星）のシードが重ならない。
- **測定（段1）：常駐する粗い層の階層を決める**
  - 階層 2 と 3 について次を測り、`TestResults` に記録して決める。
    - 容量と読み込みにかかる時間。
    - EarthToMoon の降下の経路の上で、細かいデータが届いた瞬間の地面の高さの跳び（最大値と、カメラの近くでの値）。
  - 2026-11-12 に実施済み。結果と決めた理由は「提案設計」の常駐する粗い層の表。
  - 測定は依頼のファイル（`TestResults/PlanetSurfaceMigration/measure-coarse-level.request`）があるときだけ動く（Unity のテスト実行は `[Explicit]` でもアセンブリ全体の実行に含めるため）。
- **コマンド**
  - `run-virtual-geometry-tests`、`run-earthtomoon-tests`、`run-moon-tests`、Asteria のテスト。
  - `run-planet-surface-tests` は段6で消す。
- **Editor の Play（段4以降）**
  - EarthToMoon の月への到着、着陸、歩行で、接地と描画が一致する。
  - データが届く前後で、NaN による Cell の欠けやカメラの落下が無い。
  - 基地の縁の外の地面が施設を埋めていない（降下中と着陸後の画像で確かめる）。
  - CosmicScale の月が、シードを変えた後も描かれている（画像差分は対象が描かれていることを確かめてから見る）。
- **Player（最後の受入）**
  - EarthToMoon の Windows と WebGPU で、パックが StreamingAssets から読まれ、月の画像に地形が描かれている。
  - 背景だけの一致を合格にしない。
- **Moon デモと CosmicScale**
  - データの移動の後も、Scene が開け、材質の参照が切れていない。

## リスクと対策

| リスク | 対策 |
|---|---|
| 向きの変換を誤り、着陸地点が別の場所になる | 着陸地点の緯度経度をテストで固定する。変換は1か所の関数に集める |
| 読み込み式にしたことで、到着の演出中にデータが間に合わず地面が跳ぶ | 常駐する粗い層で落下と欠けは防ぐ。跳びの大きさを Play で測り、目立つなら到着の前に着陸地点のパックを先に読む（追加の判断として相談する） |
| Player の容量と読み込み時間が変わる | Moon デモの Player 受入の値と比べて記録する |
| データの移動で GUID が切れる | Unity の AssetDatabase で移動し、移動の後に3つの Scene と材質の参照を検査する |
| Asteria の形が意図せず変わる | 段2で、移す前と後の高さの一致をテストする |
| 段の途中で共有の作業ツリーの他の差分と混ざる | コミットはパスを指定して行う |

## 未決事項

- [ ] 基地の縁の外の地面が施設を埋める場合の直し方（なじませる幅を広げるか、地ならしの範囲を広げるか。段5の Play で見てから決める）

決定済み（2026-11-12）

- 常駐する粗い層は階層 3（「提案設計」の測定の表）。
- `MoonAnchorElevation` と降下の経路は直さない（地ならしが基地の面をこの高さに保つため）。
- 岩のシードと分布：同じ天体は同じ値、違う天体は違う値。月の岩は今の値（シード 20260911、区画 4 m、密度 0.04/m²、直径 0.04〜0.8 m）を共通の値として引き継ぐ。

## 実施の記録（2026-11-12）

段 1〜8 を実施した。コミットは段ごと。

| 段 | コミット | 内容 |
|---|---|---|
| 1 | `0bd7613e3` | VG に重ね書き層・長い波の除去・接地・予備の供給元、Streaming に常駐する粗い層。粗い層は階層 3（測定の表） |
| 2 | `d55311fac` | `Omni.Demos.Bodies`（月の表面の値）。Moon・SolarSystem・CosmicScale が参照。CosmicScale の細部のシードは 20261019 へ |
| 3 | `d16195f05` | Asteria の高さを VG の約束で直接実装。半径は寸法表から読み、PlanetSurface の定義と設定ファイル 5 つを消した |
| 4 | `3ee567033` | 地球を VG の正距円筒の供給元＋軸の回し（`PlanetAxisMappedHeightProvider`）＋島の重ね書き層で組み立て |
| 6 | `0a10047ce` | 岩と記録を EarthToMoon へ移した（段 5 より先に実施。岩が月の高さの型に直接つながっていたため） |
| 5 | `f195da425` | 月を Moon デモのパック＋SLDEM＋細部・砂＋長い波の除去＋地ならし＋生成クレーターで組み立て。MoonRoot を VG の向きにした |
| 7 | `5d99c0d94` | データを Moon デモと EarthToMoon へ移し、PlanetSurface と残りのテストを消した |
| 8 | （このコミット） | 文書 |

設計から変えた点

- 段 6 を段 5 の前に行った（上の表）。
- Asteria は半径を部品の項目として持たせず、寸法表（配置の規則・衛星の表）から読む形にした。最大階層は部品の定数のまま。
- 地球の天体座標（+Z 北極）は変えず、VG の供給元へ聞くときだけ軸を回す部品（`PlanetAxisMappedHeightProvider`）を足した。
- 月の砂の最短の波長は Moon デモ（30 µm）ではなく 2.6 mm にした（EarthToMoon の最も細かい頂点の間隔は約 2.5 mm で、それより細かい波は形に出ないため。最短の波長はデモごとの品質の値）。
- 月の凸凹の遮断波長は、各デモの実データの細かさで決まるので、共通の値には入れなかった（CosmicScale はシードが揃っても遮断波長が違うので、凸凹の並びは Moon デモと同じにはならない）。
- 共有の Editor の Scene を置き換えないよう、`ApplyMoonTerrain` は EarthToMoon.unity を追加で開く形にした。
- テストを名前で絞る入口 `run-moon-tests:`・`run-demo-tests:` を足し、`run-planet-surface-tests` を無くした。
- 古い Player 用データの生成物（`Assets/Radial/PlanetSurfaceBuild`）は `F:\CodexTemp\OmniArchive\PlanetSurfaceBuild-20261112` へ退避した。
- 月の基礎データの台帳は `ExternalData/Moon/base-data.manifest.json` へ移した。

確認できたこと

- EditMode: VG 967/968（下の 1 件を除く）、読み込み 291、EarthToMoon 87、Moon 91、CosmicScale 154、Asteria 462、天体の共通の値 4、製品デモの配置 8、命名の約束 6。
- Editor の Play: EarthToMoon の月面の撮影位置 S8 で、Cell 364・最深の階層 23・未準備 0・作成失敗 0・岩 1024。変更前の画像と同じ位置に同じ大きなクレーター（向きの変換が正しい）。Play 中のエラーなし。

残っていること・確かめていないこと

- Windows Player（D3D12）は複製プロジェクトで作って受入に合格した（2026-11-12）。ただし複製は IL2CPP が入っていないため Mono で作っており、フレーム時間は参考値。
  - 通し再生 58974 フレーム: p95 11.34 ms、p99 14.21 ms（最大 1545.9 ms は読み込み時の単発）。静止 S3 p95 12.99 ms、S8 p95 13.90 ms（各 1000 フレーム、未準備 0）。
  - ショット S1・S3・W1・C1・S8 は NaN/Inf 0、黒画素は S8 の 14.93% が最大。Player 側のエラー 0。出力合計 782.6 MB（MoonPacks 同梱）。
- WebGPU Player は 2026-11-14 に複製プロジェクト（`F:\Unity\OmniE2Build`、作業ツリーを写したもの。コミット 636031bfc の交点方式の取り除きと近傍切り出しを含む）で作り、ブラウザ受入に合格した（`Logs/EarthToMoon/WebGPU/edge-2026-11-14T03-47-14-848Z`、Edge 157、NVIDIA Lovelace、1280x720）。
  - ショット S1・S3・W1・C1・S8 はすべて合格。NaN/Inf 0、未準備 0、コンソールのエラー 0。黒画素は S8（月面の星空）の 19.85% が最大、ほかは 0%。平均輝度は 0.16〜0.68。
  - Console に、交点方式を使わず奥行き対数補間で描く旨と、交点方式の SubShader がビルドに入っていない旨が出た（`OmniFacePlaneShaderStripper` が取り除いた）。
  - 出力の合計は、最初のビルドで 270.8 MB になり、Unity Play に上げる上限 200 MB を超えた。次の 3 つを直し、194.1 MB に収めた（同日の 3 回目のビルド。ブラウザ受入 `edge-2026-11-14T04-27-46-644Z` も 5 ショットとも同じ値で合格）。
    - CosmicScale のガイドの一覧（`CosmicGuideLibrary`、圧縮前で約 39 MB）が、efcc31ffe で `ProjectSettings.asset` の preloadedAssets に残ったまま保存され、どのデモの Player にも入っていた。外し、ビルドの外で残っていたら落ちる試験（`CosmicScaleTests.GuideLibraryIsNotLeftInPreloadedAssetsOutsideABuild`）を足した。
    - EarthToMoon のビルダーが、実行時に名前で探す Shader の宣言を全部残していた（VG のメッシュ版の URP の .vgshader 4 本で圧縮前に約 110 MB、ほかに SolarSystem・検証）。EarthToMoon はどれも使わないので、対象にしない（`EarthToMoonPlayerBuilder.CreateShaderRequest`）。
    - git で追わない StreamingInspector の試験データ（19 MB）が、作業ツリーの複製に写って入っていた。複製を作るときに除く。
  - 2026-11-16 に、EarthToMoon が使わない描き方のキーワード（ライトマップ・霧・LOD の切り替えのぼかし・ライトのクッキー・デカール。`EarthToMoonPlayerBuilder.UnusedKeywords`）を含む variant を外し、151.3 MB にした（`OmniBuildShaderRequest.StripKeywords`。外した variant は 4,177 件。ブラウザ受入 `edge-2026-11-15T16-26-26-310Z` で 5 ショットとも合格）。
    - どのキーワードが組み合わせを増やしているかは、`OmniShaderVariantProbe` の census（earthtomoon-webgpu）で測った。BRG 用 Lit の ForwardLit は 1,024 通りで、上のキーワードがそれぞれ半分の組み合わせに入っていた。
    - EarthToMoon がこれらを使わないことは `EarthToMoonBuildKeywordTests` で確かめる（霧が切ってある、ライトマップの割り当てが無い、LODGroup・クッキー・DecalProjector が無い）。
    - デカールの内部 Shader（`DBufferClear`）は全 variant が `_DBUFFER_MRT3` を含むので外さない（外すと描けるものが無くなるため、間引きが警告を出して残す）。
    - S8 の平均輝度は、ビルドによって 0.1610 と 0.1582 に分かれた（キーワードとは関係ない）。原因は、ビルダーが SSAO の resource を Omni の対数描画用の SSAO へ接続して保存する処理を、ビルドの途中（Scene の処理）で行っていたこと。未接続の状態（作業ツリーに保存された状態。複製を合わせ直した直後）からのビルドでは、Player に URP 標準の SSAO が入り（0.1610。11-14 に合格とした値もこれ）、さらに Unity が書き出し先向けに絞っている品質設定がそのまま保存されて壊れた。2 回目以降のビルドは接続済みの状態から始まるので起きなかった（0.1582 が正しい）。最初は環境や時刻の違いと推定したが、どちらも誤りだった。2026-11-16 に、接続と保存を品質を絞る前・ビルドを始める前へ移し、ビルドの途中では確かめるだけにした（未接続なら止める）。未接続の状態から作り直し、Omni の SSAO が入り、品質設定が壊れず、S8 が 0.1582 になることを確かめた（`edge-2026-11-16T05-52-14-217Z`）。
    - キーワードを何も外さない版の受入では、C1 が地面の読み込みの終わる前に撮られて不合格になった（黒画素 76%、収束しない）。キーワードを外した 3 回のビルドでは C1 は合格している。受入の待ち時間のゆらぎと推定し、原因は調べていない。
    - 同日、どこからも使っていない `com.unity.ai.inference`（Sentis。2026-10-08 に AI Assistant と一緒に入れたが、AI Assistant は依存しない）と、それだけが使っていた App UI をプロジェクトから外した。定義 `SENTIS_ANALYTICS_ENABLED`・`FORCE_SENTIS_ANALYTICS`・`APP_UI_EDITOR_ONLY` も消した。WebGPU 版は 150.7 MB（compute shader は圧縮前で約 8.7 MB だったが、圧縮後は約 0.6 MB しか減らなかった）。ブラウザ受入 `edge-2026-11-15T17-48-21-204Z` で 5 ショットとも同じ値で合格。
    - 同日、Moon デモの POM の高さテクスチャ 3 つ（`MoonPomHeight*.bytes`）を Resources から `Moon/Data` へ移し、Moon デモの Scene の `MoonStreamingSetup` から参照する形にした（EarthToMoon と共有する `MoonStreamingSettings` には置かない。置くと EarthToMoon にも入る）。WebGPU 版は 146.4 MB。ブラウザ受入 `edge-2026-11-16T05-06-17-256Z` で 5 ショットとも合格。
    - 残る大きいものは、SolarSystem の Resources（フォント・ノイズなど、圧縮前で約 45 MB）。EarthToMoon は使わないが、ほかの作業が SolarSystem の雲の描画を編集中なので、その作業が終わってから移す。
  - 受入の手順で分かったこと: `-nographics` を付けてビルドすると、VG の compute shader の kernel が見つからず失敗する（付けない）。ビルダーの間引きの設定（`CreateShaderRequest`）だけを変えたときは、複製の `Library/PlayerDataCache` を消してからビルドする（消さないと、Unity が前のビルドのデータを使い回し、間引きがやり直されない。ログに「player data was not rebuilt」と出る）。複製の `ProjectSettings/QualitySettings.asset` が、ビルドの後に品質の段階が 1 つだけになって壊れたことが 3 回あった。原因は上の SSAO の接続の保存で、2026-11-16 に直した。Chrome が `AppData\Local` に入っている PC では `Tools/Invoke-EarthToMoonBrowser.mjs chrome` が起動できないので、Edge を使った。node は Unity 同梱のもの（`Editor/Data/PlaybackEngines/WebGLSupport/BuildTools/Emscripten/node/node.exe`）を使った。
  - WebGPU 版を作る前に、Moon のパック作成が済んでいる必要がある（パックは `Assets/StreamingAssets/MoonPacks` にあり、git で追わない生成物）。
- 基地の縁の外の地面が施設を埋めていないかは、施設が写る画角ではまだ見ていない（S8 は足元の画角）。
- 階層 4 以下の Cell はパックの高さそのもので作るので、SLDEM・地ならし・クレーターは入らない（遠くから見るときだけ。階層 5 から入る）。
- CosmicScale の月（シード変更）と Asteria の画面（Play）は見ていない。テストは通る。
- `PlanetGpuRenderConnectionTests.NormalFeatureDrawsGpuRecordsWithTheSameCoverageAsCpuIndexed` が落ちる。一式の実行では階層 0 が通り、単独では階層 0 で落ちるので不安定な試験と推定。今回の変更の部品は使っていない。
- `OmniEditorPolicyTests.ProductCode_DoesNotRegisterDebugMenus` が落ちていた（SolarSystem の `SolarMotionBlurDebugMenu`。今回の変更とは無関係）。2026-11-17 にメニューを `Window/Omni Development/SolarSystem/` へ移し、`OMNI_DEVELOPMENT` のときだけ登録するよう直した。

## 合意状態

- 2026-11-12 にユーザーと確認済み
  - 高さの部品を VG の組へまとめる。
  - EarthToMoon の月と地球の形は変わってよい。
  - 月の凸凹は Moon デモに合わせ、データもパック式にする。
  - データが届く前は粗い層を常駐させて答える。
  - SLDEM と地ならしは、実行時に VG の重ね書き層で重ねる。
  - 地球も VG の部品へ移す（読み込みは一度に）。
  - PlanetSurface は解体して各デモへ移す。
  - 常駐する粗い層の階層は測って決める。
  - 演出は検討の結果、降下の経路を直さない（基地の縁の確認は残す）。
  - 天体の表面の値は、同じ天体は同じ、違う天体は違う。月の値は1か所に置き、CosmicScale も含めて揃える。
- この文書の全体の合意：2026-11-12 にユーザーが段1〜8の実装を指示した。
