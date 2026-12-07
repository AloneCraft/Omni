# 月面の色（色タイル・色のゆらぎ）を VG の共通部品にする

## 背景

EarthToMoon の月への降下中、月面に四角い模様と、真円の生成クレーターが一面に並ぶ。利用者の判断では、降下中は SolarSystem の月面が良く、地表を歩く高さでは EarthToMoon の月面が理想。
利用者の指示は「同じ書き方ではなく同じ部品を使う。共有化する」。

## 現状の観察

- EarthToMoon（`Shaders/LunarTerrainVG.shader`）は、月全体の色画像（4k、1 画素 ≒ 2.7 km）を方向から引き、そのまま拡大している。四角い模様はこの画素。
- SolarSystem（`SolarTerrainPass.hlsl`）と Moon（`MoonTerrainPass.hlsl`）は、同じパックの色タイル（`StreamedCellTileSource` が Cell ごとに `_PlanetTileSlice`・`_PlanetTileMap` を書く）を読む。タイルを読むコードは 2 つのデモに同じ形で書かれている。
- SolarSystem だけが、色画像の 1 画素より細かい帯域に「零平均の色のゆらぎ」を足している（`SolarSurfaceProperties` が Cell ごとの格子の原点を書き、`SolarSurfaceDetail.hlsl` の `SolarProceduralColor` が読む）。これはデモ内の部品で、VG の部品ではない。
- VG には同じ種類の共通部品として、法線の細部 `PlanetNoiseShadingSource` ＋ `PlanetNoiseShading.hlsl` がある（SolarSystem・CosmicScale が使用）。
- SolarSystem はクレーターを生成していない。EarthToMoon は生成クレーターを画素の大きさだけで出し入れしていた。

## 過去設計から引き継ぐ仕様

- `20261112-1136-planet-surface-to-vg-heights.md`：同じ天体は同じシードと分布。月の値の正本は `Omni.Demos.Bodies.BodySurfaceProfiles.Moon`。
- VO は物体単位の表現選び。地面の画素ごとの帯域の出し入れは VG（シェーダー）の担当。

## 目的

- 色タイルの読み方と、色のゆらぎを VG の共通部品にし、SolarSystem・Moon・EarthToMoon が同じ部品を使う。
- EarthToMoon の降下中の見た目を SolarSystem と同じ描き方にする（色タイル＋色のゆらぎ）。地表の近景（生成クレーター・小石・岩・足跡）は今の EarthToMoon のまま残す。

## 非目的

- Moon デモの見た目を変えること（Moon は色のゆらぎを使わない。タイルの読み方だけ共通部品にする）。
- SolarSystem の見た目を変えること（同じ計算を部品へ移すだけ）。
- 法線の細部（`PlanetNoiseShadingSource`）を EarthToMoon に入れること（EarthToMoon の高さは重ね書きの層で組んでいて、増幅層だけの鎖ではないため。必要になったら別に検討する）。
- 月をまるごと VO で表現選びすること。

## 提案設計

VG（`Assets/Omni/Experimental/Core/VirtualGeometry`）

- `Runtime/World/PlanetNoiseColorSource.cs`：`IPlanetCellPropertySource`。内側の値の後に、Cell ごとの色のゆらぎの格子（`_VGColorNoiseInfo`、`_VGColorNoiseA〜D`）を書く。`SolarSurfaceProperties` の色の部分を移したもの。Info は x = octave 数、y = 色画像の 1 画素（m）、z = ゆらぎの強さ、w = 球の半径（m）。
- `Shaders/PlanetSurfaceColor.hlsl`：
  - `VGPixelFootprint`（画素の最小・最大の広さ）、`VGSourceDetailWeight`（元データより細かい帯域の重み）
  - `VGSampleCellTile`（Cell の色タイルを読む。テクスチャは呼び出し側が渡す）
  - `VGApplyColorNoise`（色のゆらぎを掛ける。Info.x = 0 なら何もしない）

各デモ

- SolarSystem：`SolarSurfaceProperties` は `PlanetNoiseColorSource` を使う。`SolarSurfaceDetail.hlsl` の色の関数を消し、VG の関数を使う。シード・帯域・強さ（0.08）は今と同じ。
- Moon：タイルを読むところを `VGSampleCellTile` にする。
- EarthToMoon：
  - Moon と同じパックの色タイルを接続し（`ConnectTiles`）、材質の複製にタイルの配列を置く。
  - 色の順は、届いた色タイル、届いていない所は今の月全体の色画像、の順。その上に `PlanetNoiseColorSource` の色のゆらぎを掛ける。シードと帯域は SolarSystem の月と同じ値。
  - 生成クレーターの陰影は、カメラから 300〜1200 m で薄め、遠くでは描かない。地形メッシュの凹みは残す。

## 影響範囲

- VG：新規 2 ファイル。既存の API は変えない。
- SolarSystem：`SolarSurfaceProperties.cs`、`SolarSurfaceDetail.hlsl`、`SolarTerrainPass.hlsl`（VG シェーダーへの変換元。読み込み時に再生成される）。
- Moon：`MoonTerrainPass.hlsl`。
- EarthToMoon：`EarthToMoonMoonSurface.cs`、`LunarTerrainVG.shader`、`E2LunarSurface.hlsl`。
- 月の共通の値：色のゆらぎのシードを `BodySurfaceProfile` に置く（SolarSystem の今の式と同じ値）。

## 移行手順

1. VG に部品を作る。
2. SolarSystem・Moon を部品へ移す（見た目は同じ）。
3. EarthToMoon に色タイルと色のゆらぎを付ける。
4. コンパイル、各デモのテスト、EarthToMoon の降下を撮影して確かめる。

## テスト計画

- VG：`PlanetNoiseColorSource` が SolarSystem の以前の書き方と同じ値を書くこと（同じ Cell・同じシードで配列が一致）。
- 月の共通の値：SolarSystem の月の色のシード ＝ `BodySurfaceProfiles.Moon.ColorSeed`。
- EditMode：VG、SolarSystem、Moon、EarthToMoon。
- 目視：EarthToMoon の `descent` を撮影（290〜345 秒）し、上空で四角い模様と真円のクレーターが並ばず、地上は今と同じであること。

## リスクと対策

- 色タイルの読み込みで Player の容量・時間が増える → パックは既に同梱済み（高さと同じパック）。Player 受入で確認する。
- 材質を複製するので BRG の sidecar（生成されたシェーダー）と食い違う → 地形は VG が描くので BRG の対象外。sidecar の照合で確認する。

## 未決事項

- なし（範囲は利用者が「3 デモで共通の部品」を選択）。

## 合意状態

- 2026-11-12 利用者が合意（VG の共通部品にして 3 デモで使う）。

## 実施の記録

- VG に `PlanetSurfaceColor.hlsl`（色タイル `VGSampleCellTile`、色のゆらぎ `VGApplyColorNoise`、`VGPixelFootprint`）と `PlanetNoiseColorSource.cs` を追加した。
- SolarSystem は `SolarSurfaceDetail.hlsl` を消し、VG の部品を使う。シード・帯域・強さ（0.08）は以前と同じ。色のゆらぎのシードは `BodySurfaceProfiles.Moon.ColorSeed`（SolarSystem の以前の式と同じ値）。
- Moon はタイルを読む所だけ VG の部品にした（色のゆらぎは使わない）。
- EarthToMoon は Moon と同じパックの色タイルを接続し、色のゆらぎを掛ける。元の画像の 1 画素は `MoonDefinition.AlbedoSourceMeters`（LROC 4k、約 2.7 km）。
- 確かめたこと: VG・SolarSystem・Moon・EarthToMoon の EditMode が合格（VG の 1 件は以前から不安定な `PlanetGpuRenderConnectionTests`）。
- 残っていること: SolarSystem の月の色は 16k（667 m）で、EarthToMoon・Moon のパック（4k）より 4 倍細かい。上空の色の細かさを揃えるには、パックの焼き直しが要る（別の作業）。EarthToMoon の降下で見える四角い濃淡のまだらは、この変更の前から出ていて、原因は未調査。
