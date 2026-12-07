# 月のクレーターを VG の共通部品にし、3 つのデモの月で共有する

## 背景

EarthToMoon の降下中の月面に、真円の穴が等間隔に並んでいて不自然。利用者は嫦娥 3 号の着陸地点の写真（地表・高度 7.9 m・99 m・150 km）を基準に「わざとらしくない自然な地表」を求め、さらに「これは 3 つのシーンの月で共有する」と指示した。
対象は EarthToMoon・Moon・SolarSystem の月。地表を歩く高さの見た目は、今の EarthToMoon が理想。

## 現状の観察

- クレーターを作るのは EarthToMoon だけ（`EarthToMoonCraterField.cs`（CPU、地形の凹み・接地）と `E2LunarCraters.hlsl`・`E2LunarSurface.hlsl`（GPU、陰影））。
- 置き場所は、到着施設を原点とする ±60 km の平面座標（東・北）。月全体には置けないので、Moon・SolarSystem では使えない。
- 1 マスに 1 個・中心はマスの中央半分・深さは全部くっきり・真円・影はほぼ真っ黒、のため水玉模様に見える（計画の比較表を参照）。
- VG には、月全体の座標を精度を落とさずに shader へ渡す仕組みがある（`PlanetNoiseLattice`: Cell の原点の格子番号を 48 ビットで渡し、細かい段は shader が 2 倍を繰り返して作る。`PlanetGradientNoise.hlsl` の 64 ビットの格子と hash）。法線の細部（`PlanetNoiseShadingSource`）と色のゆらぎ（`PlanetNoiseColorSource`）が既にこれを使っている。

## 過去設計から引き継ぐ仕様

- `20261112-1136-planet-surface-to-vg-heights.md`: 同じ天体は同じシード・分布。月の正本は `BodySurfaceProfiles.Moon`。高さは VG の部品（`IPlanetHeightProvider` の層）で組む。
- `20261112-1700-planet-surface-color-shared.md`: 地面の画素ごとの帯域の出し入れは VG の部品（VO ではない）。
- EarthToMoon のクレーターの決まり（`DevelopmentDocs/Plans/0.1.0/EarthToMoonDesign.md` E3）: 分布は Gault の平衡分布＋大きいものは生成分布、実データ（SLDEM）で分かる直径 250 m 以上は実データの範囲に置かない、到着施設の近くに大きなものを置かない、造成面には出さない、地形メッシュが表せる大きさだけ凹ませ陰影は shader で 1 回だけ付ける。

## 目的

- クレーターを VG の共通部品にし、EarthToMoon・Moon・SolarSystem の月が同じ部品・同じシード・同じ分布で使う。
- 見た目を写真に近づける（大半は浅くなだらかな窪み、くっきりしたものと黒い影は少数の新しいものだけ、少し歪んだ形、新しいものの周りに明るい輪、小さなものまで連続して見える）。

## 非目的

- 月以外の天体へのクレーター（部品は天体を問わないが、値を決めるのは月だけ）。
- EarthToMoon の色の元画像の焼き直し（4k → 16k）。
- WebGPU・Player の受入（見た目が決まった後に行う）。

## 提案設計

### 置き方（月全体、3 次元の格子）

- 段ごとに、1 辺 4dMin（dMin = 0.5 m × 2^段、11 段で直径 0.5 m〜約 1 km）の 3 次元の格子を月の中心に固定して置く。格子の番号は `PlanetGradientNoise` と同じ 64 ビットの整数、hash も同じ関数。
- 各マスに候補の点を 1 つ（マスの中央半分の乱数の位置）。候補の点の月面からの高さ s = |q| − R が [−マス/2, マス/2) のときだけクレーターにする。月面を通るマスの層 1 枚分だけが残るので、面積あたりの数は今と同じ（平衡分布）。
- クレーターの中心は候補の点の真下の月面。画素との距離は、月面に沿った距離（接平面へ射影した距離）で測る。
- 画素に届くのは、各軸で近い側の 2 マスずつ（2×2×2 = 8 マス）。今の 2×2 = 4 マスから倍になる。

### 精度（CPU と GPU の一致）

- CPU は double で月の中心からの位置を使う。
- GPU は Cell の原点の格子番号と端数を `PlanetNoiseLattice` と同じ形で受け取り、画素の Cell からの相対位置（float）を足す。s は「画素の高さ + 候補の点への差の上向きの成分 + 曲率の補正（距離² / 2R）」で求める。閾値のごく近く（誤差 1 mm 程度）だけ CPU と GPU で有無が分かれ得るので、一致のテストはその点を除いて比べる。

### 形・古さ・明るさ（今の計画の 2〜5 を共通部品で実装）

- 古さの分布: 新しい約 5%（深さ/直径 0.15〜0.2、縁と内側の段差あり）、中くらい約 25%（0.06〜0.15）、古い約 70%（0.015〜0.06、縁のないなだらかな窪み）。
- 形のゆがみ: 楕円（長短比 1〜1.2）とふちの緩い欠け（3 つ山の波、±6%）。
- 影: 境目を柔らかく（今の 0.004r → 0.03r）。黒い影が出るのは深い新しいものだけ。
- 明るさ: 新しいものの内側をわずかに明るく、縁から 2r まで明るい噴出物の輪（最大 +25%）。
- 描く細かさ: 画面で 3〜8 画素から描く（今は 4〜12）。

### 部品（VG、`Assets/Omni/Experimental/Core/VirtualGeometry`）

- `Runtime/World/PlanetCraterField.cs`: クレーターの定義（置き方・形・高さ）。CPU の正本。
- `Runtime/World/PlanetCraterHeightProvider.cs`: `IPlanetHeightProvider` の層。土台の高さにクレーターの凹みを足す。メッシュの間隔で表せる大きさだけ（今の `GeometryWeight` と同じ帯域制限）。陰影用の高さ（`SampleShadingHeightMeters`）にはクレーターを入れない（陰影は shader で 1 回だけ）。
- `Runtime/World/PlanetCraterShadingSource.cs`: `IPlanetCellPropertySource`。Cell ごとに、最初の段の格子番号と端数・シード・除外の範囲を書く（`_VGCraterInfo` など）。
- `Shaders/PlanetCraters.hlsl`: GPU 版。画素ごとに法線の勾配・明るさの比・太陽の影を返す。呼び出し側が掛ける重み（造成面などで 0）を受け取る。
- 除外の範囲（デモが渡す、任意）: 「中心がこの円（方向と半径）の中にある、直径がこれ以上のクレーターは置かない」を最大 4 つ。EarthToMoon は SLDEM の範囲（直径 250 m 以上）と到着施設の周り（直径 32 m 以上）に使う。今の EarthToMoon は四角い範囲だが、円に置き換える（範囲の角だけ少し変わる）。

### 共通の値

- `BodySurfaceProfiles.Moon` にクレーターの値（シード、段の数、平衡分布の上限 64 m など）を置き、3 デモが参照する。

### 各デモ

- EarthToMoon: `EarthToMoonCraterField` と `E2LunarCraters.hlsl` を消し、高さの層とシェーダーを共通部品に替える。造成面の重み・除外の範囲は今の決まりを渡す。クレーターの位置は今と変わる（格子が平面から月全体に変わるため）。足元の見た目は分布と形が同じなので、印象は保つ。
- Moon: 高さの層に `PlanetCraterHeightProvider` を足し、`MoonTerrainPass.hlsl` の法線・明るさにクレーターを足す。
- SolarSystem: 月の高さの層に足し、`SolarTerrainPass.hlsl` で月のときだけクレーターを足す（定義が月だけにある）。

## 影響範囲

- VG: 新規 4 ファイル、`PlanetNoiseLattice` の分割関数を内部で共有。
- EarthToMoon: `EarthToMoonMoonSurface.cs`、`EarthToMoonMoonHeightSource.cs`、`E2LunarSurface.hlsl`、`LunarTerrainVG.shader`、消す `EarthToMoonCraterField.cs`・`E2LunarCraters.hlsl`、テスト。
- Moon: `MoonStreamingSetup.cs`、`MoonTerrainPass.hlsl`。
- SolarSystem: `SolarSurfaceController.cs`・`SolarSurfaceProperties.cs`、`SolarTerrainPass.hlsl`。
- 描画の負荷: 1 画素で調べるマスが倍。画面の大きさで段を止めるので、実際に回る段は数段。Player の受入で確かめる。

## 移行手順

1. VG の部品と CPU/GPU の一致テストを作る（EarthToMoon にはまだつながない）。
2. EarthToMoon を部品へ移し、古い定義を消す。降下と地上を撮って比べる。
3. Moon・SolarSystem に足す。それぞれ着陸の画を撮る。
4. 文書（`EarthToMoonDesign.md` の E3、`VirtualGeometryUsage.md`）を直す。

## テスト計画

- VG: CPU と GPU の高さ・勾配の一致（閾値のごく近くを除く）、面積あたりの数が平衡分布に合う、古さの割合（5% / 25% / 70%）、除外の範囲、帯域制限（間隔が粗いと凹みが入らない）、マスの境目で高さが連続する。
- EarthToMoon・Moon・SolarSystem の EditMode。
- 撮影: EarthToMoon の降下（290〜345 秒）と地上（S3・S8）、Moon と SolarSystem の月の着陸の画。写真（高度 99 m・150 km の LRO 画像）と同じくらいの範囲で並べる。

## リスクと対策

- 描画の負荷が増える → 段の数を画面の大きさで止める。重ければ、新しくない窪み（70%）は影の計算を省く。
- CPU と GPU で閾値の近くだけ有無が分かれる → 影響は 1 mm 程度の帯だけ。テストで割合を確かめる。
- EarthToMoon の足元のクレーターの位置が変わる → 利用者に撮影で確かめてもらう。

## 未決事項

- なし（利用者の確認待ち）。

## 合意状態

- 2026-11-12 利用者が合意（この設計で進める）。

## 実施の記録

- VG に `PlanetCraterField`（CPU の正本）、`PlanetCraterHeightProvider`（高さの層、任意の重み付き）、`PlanetCraterShadingSource`（Cell ごとの値）、`PlanetCraters.hlsl`（GPU 版）を追加した。`PlanetNoiseLattice` の格子の分割関数を内部で共有した。
- 月の値は `BodySurfaceProfiles.Moon.Craters`（シード 20261112、11 段、最小直径 0.5 m、平衡分布の上限 64 m）。
- EarthToMoon: `EarthToMoonCraterField`・`EarthToMoonMoonHeightSource`・`E2LunarCraters.hlsl` を消し、平面座標と造成面の決まりを `EarthToMoonMoonFrame`・`E2LunarPlane.hlsl` に残した。高さは造成面の地ならしの後にクレーターの層を重ね、造成面の重み（`NaturalWeight`）を CPU と shader の両方に渡す。置かない範囲は、SLDEM の範囲（半径 8750√2 m、直径 250 m 以上、影響半径込み）と施設の周り（100 m、直径 32 m 以上、影響半径込み）。
- Moon: 増幅の層の上にクレーターの層を重ね、`MoonTerrainPass.hlsl` で陰影を足す。
- SolarSystem: 月だけ、増幅の層の下（実データの直上）にクレーターの層を置く（画素法線の部品が増幅の層を一番上に要るため）。`SolarTerrainPass.hlsl` で陰影を足す。
- 影は、境目を 0.1r に柔らかくし、崩れ具合の 2 乗で弱める（はっきりした影は新しいものだけ）。
- 確かめたこと: VG 975 件中 973 件合格（新しい 6 件は全部合格、CPU と GPU の一致を含む。落ちた 1 件は以前から不安定な `PlanetGpuRenderConnectionTests`）、EarthToMoon 93、Moon 91、SolarSystem 483、天体の共通の値 5。EarthToMoon の降下（高度 109 m）は LRO の写真に近く、足元（S8）は以前の見え方を保った。
- 残っていること: 高度 2.7 km ではくぼみの陰影がまだ強め。Moon と SolarSystem の月の見た目は撮っていない。描画の負荷（Player）は測っていない。
