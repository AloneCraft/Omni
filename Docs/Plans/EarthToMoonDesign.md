# Earth to Moon デモ設計

## 範囲

Earth to Moon は、旧デモの見た目を全面刷新したデモである。赤道の島から軌道エレベーターで宇宙へ上がり、静止軌道で乗り換えて月面へ降りるまでを、Logical 座標と Radial 表示で連続的に扱う。Scene は `Assets/Omni/Demos/EarthToMoon/EarthToMoon.unity`。Scene、Runtime/Editor asmdef、テストが現在の実装状態の根拠であり、本書は構造と運用上の制約だけを記載する。

2026-09-25 に受入(P11 WebGPU、P12 DX12)を通り、ユーザー判断で製品デモ(Build Settings の先頭、`OmniProductDemo.ScenePath`)にした(当時の名前は Earth to Moon 2)。2026-09-30 に旧デモを削除し、この名前(Earth to Moon)へ改めた。旧デモと共有していた部品(`Omni.PlanetSurface.Runtime`、月面の定義・材質・基礎データ、`SurfaceDetail.compute`、Starfield などの材質、音源)は `Assets/Omni/Demos/PlanetSurface/` とこのフォルダーへ移した。性能計測 Player(`OmniPerformancePlayerBuilder`)と検証用の `open-earth-to-moon-scene` は、この Scene を使う。

## 構成

- 実装は `Omni.EarthToMoon.Runtime` / `Omni.EarthToMoon.Editor` asmdef（namespace `Omni.EarthToMoon`）に置く。演出計算（Math、TetherModel、RideModel、Director、HUD など）は旧デモ（Assembly-CSharp）の fork で、旧デモは削除済みである。
- `EarthToMoonTetherModel` と、月側（本編 240 秒以降）の `EarthToMoonRideModel` は、旧デモと同じ値だった（旧デモとのパリティテストで固定していたが、旧デモの削除で外した）。地球側は、アンカー経度とパッド標高の分だけ意図的に異なる。
- 倍精度と Logical Scalar の相互変換は `EarthToMoonScalarConversion` を使う。Radial.Runtime の同等 API は internal だからで、internal 実装との一致をテストで確認する。
- 地球は `EarthToMoonEarthSurface` が VG の地形で表示する(2026-11-12 から高さは VG の部品で組み立て、PlanetSurface と `Configuration/EarthSurface.asset` は使わない)。高さは NASA/GEBCO の陸標高(海面=0、デモ共通の `Demos/Shared/Earth/Data/earth-gebco08-2880x1440-meters.bytes`、VG の `PlanetEquirectangularHeightProvider` で補間し、地球の天体座標から `PlanetAxisMappedHeightProvider` で向きを合わせる)に島の上書き層(VG の重ね書き層 `PlanetLayeredHeightProvider`)を重ねたもの、表示は `Shaders/EarthSurfaceLit.shader`(昼・夜の街明かり・陸海の反射差・雲の被覆・島)。天体座標(+Z北極、+Y経度0)はアンカー経度を親空間の+Zへ向ける回転で置く。施設パッドは海抜12m(`EarthPadElevation`)で、`EarthPoint` の高さ0はこの面である。地表に貼った雲画像は、画素までの距離15〜60kmで消す(近くでは地面の模様に見えるため。雲の立体表現はP7)。
- 月面の高さ(2026-11-12 から): 月全体の標高は Moon デモと同じパック(`StreamingAssets/MoonPacks`、階層 4 まで。設定は `Demos/Shared/Moon/Configuration/MoonStreamingSettings.asset` を共有)を少しずつ読む。その上に、到着地点の SLDEM(`Data/sldem-0n-0e-344x344-meters.bytes`、±9.5 km)、細部と砂の凸凹(月の共通の値 `Omni.Demos.Bodies.BodySurfaceProfiles.Moon`。Moon デモと同じ)、SLDEM の範囲で SLDEM が表せる長い波を引く処理(`PlanetDetailBandSuppression`)、基地の地ならし、生成クレーター(`EarthToMoonMoonHeightSource`)を重ねる(`EarthToMoonMoonSurface.CreateHeightSource`)。接地と岩の問い合わせは、細かい格子が届いていない所を常駐する粗い層(階層 3、`ResidentCellHeights`)で答える。月のローカル座標は VG の向き(+X が 0N/0E、+Y が北極)で、`MoonRoot` の回転は `EarthToMoonRideModel.MoonBodyRotation`。設計は `Docs/refactoring-designs/20261112-1136-planet-surface-to-vg-heights.md`。
- 構造物(地上アンカー、テザー、クライマー、軌道施設、輸送船、月面到着施設)は旧デモの Primitive 部品を使わず、`EarthToMoonMeshKit` のローポリ手続きメッシュで生成する(`EarthToMoonSceneBuilder.Structures.cs`)。材質は `Tools/PrepareEarthToMoonSurfaces.py` が Poly Haven(CC0)から生成した PBR テクスチャ(`Textures/Structures`)を使う。地上フレームのキャビン通過域(x=4〜8m)と、冒頭の降下経路・搭乗路(方位270度±12度)は空ける。`EarthToMoonMeshKit.Ring` の切り欠きは区間単位なので、基部の16角形の環では236.25〜303.75度が抜ける。塔の芯の搭乗路側の面(247.5〜292.5度)は斜材を50mまで省き、その両側のフィン2枚も同じ高さまで省く(厚さ18mのフィンは芯の近くで重なり、省かないと搭乗路と冒頭の降下経路をふさぐ。`EarthToMoonWalkSurfaceTests.EarthAnchor` が生成メッシュで確認する)。塔は100m単位のモジュールに分ける。
- Scene 内の Renderer が使う材質は、BRG sidecar 登録済みの Earth to Moon 共有材質か、`EarthToMoon/Materials` 配下の専用生成物だけとする。`EarthToMoonValidation` がこれを検査する。

## データと時間

- 地上アンカーは太平洋赤道（緯度 0、経度 -150）の架空の火山島に置く。局所フレーム `EarthPoint` は経度に依存しない。経度が影響するのは、地球テクスチャや太陽との向きの対応だけである。
- 本編は 360 秒、11 章。上昇区間（28〜125 秒）の高度は、節点（床、1 km、30 km、200 km、静止軌道）を log(高度+10) 上の単調 3 次 Hermite でつなぐ。節点ごとに停止せず、雲の層（2 km）は章 2、カーマン線（100 km）は章 3 の中で通過する。
- 上昇中は、水平線の見下ろし角だけ視線を下げる。これで地球の縁と、暗くなっていく空が画面に残る。
- 月側確認区間（85 秒）は、本編の 265〜360 秒を圧縮したもの。
- 姿勢は build が 120 Hz でベイクする。カメラは `Timeline/<Journey|LunarGate>PoseBake.asset`（git 管理）、乗り物（地上キャビン・月側キャビン・輸送船）は `Timeline/<Journey|LunarGate>Rides.asset`（2026-10-09 から git 管理外、`.meta` も）。Rides は約 64 MB と 15 MB のテキストで、`EarthToMoonRideModel` から決定的に作れるので、Editor が無いときに固定 GUID（コードの定数が正本）で作り直す（`EarthToMoonRideBakeAssets`: 起動・ドメイン再読み込みの後、`EarthToMoonSceneBuilder.Build()` と `EarthToMoonPlayerBuilder` の前、Player ビルドの前処理。EarthToMoon を含むビルドは参照が欠けていれば失敗させる）。作り直した Rides は今の生成器の出力になるので、カメラの PoseBake も同じ生成器の出力でなければならない（`EarthToMoonRideBakeTests`）。食い違うと輸送船の中でカメラと船が数 cm ずれて振動する（2026-10-15 に Journey の 180 秒付近で確認、最大 0.033 m）。食い違ったら automation の `rebuild-camera-bakes`（`EarthToMoonSceneBuilder.RebuildCameraBakes`。Scene と Timeline は変えずカメラ側だけ書き直す）で直す。管理から外したのは、再生成できる生成物を管理しない方針（[OmniUniversalInvariants](../OmniUniversalInvariants.md)）による。なお Rides は Git LFS ではなく通常の Git のファイルで、履歴の容量への影響は小さい（圧縮後で1版あたり約 0.6 MB と 0.07 MB。作業ツリーでは約 79 MB）。
- Timeline のアセット（`Timeline/Journey.playable`・`LunarGate.playable`）が再生の正本（2026-11-15）。標準の Timeline と同じく、クリップを動かす・伸ばすと再生が変わる。カメラは焼き込みのクリップの中の時刻（Clip In・速さを含む）で読む（`PoseBakeTrack`。以前はクリップを動かしても絶対時刻で読んでいた）。字幕の章はクリップ（`EarthToMoonPresentationPlayableClip`、章番号 `m_Chapter`）の時刻と章番号から決まり、HUD は `EarthToMoonDirector.TryChapterAt` で引く（クリップの間の隙間は前の章のまま。最後のクリップが終わった後は、その次の章＝最後の章「自由に観察」。本編と月側確認区間の両方。クリップに章 10 は要らない）。build は、クリップが無いときだけ章の定義（`EarthToMoonRideModel.ChapterTimes`）から作り、あれば置き方を変えない（焼き込みの中身だけ作り直す）。カメラの動きは通過点のキーにしない。式（`EarthToMoonRideModel.Evaluate`）が動く船・扉と連動しているので、標準の Unity でいうリグの動きを焼き込んだクリップ（録画）として扱う。乗り物・照明・音（`EarthToMoonRideRig`・`EarthToMoonPhaseLighting`・`EarthToMoonJourneySound`）はまだ Timeline のトラックではなく、Timeline の時刻で式・焼き込みを読む（カメラのクリップを動かしても追従しない）。

## 地上アンカーの島

- **配置契約**(`EarthToMoonIslandLayout`): 島座標はパッド中心を原点とする東・北の弧長(海面の球面上)と海抜。高さ格子は 2049 四方・5 m 間隔(±5120 m)。パッドは半径 920 m を海抜 12 m ちょうどにし、外側 200 m で地形へつなぐ。計画の 700 m より広いのは、既存の基礎とエプロン(半径 900 m)と外周スカートを覆うためである。
- **生成**(`EarthToMoonIslandGenerator`、Editor、UnityEngine 非依存): seed 固定の決定論的生成。東寄りの盾状火山(山頂約 770 m、カルデラ、放射状の尾根、2 本の溶岩流)、西の海岸平野とスコリア丘、風上(東)の海崖、風下(西北西)の湾と遠浅の砂浜、礁湖(水深 3〜8 m、離礁あり)、裾礁の輪(西で沖約 1.5 km、湾の正面に水道)、外洋斜面(-4500 m へ漸近)。山体は 10 m 格子で粒子による水食をかけ、侵食差分をぼかして堆積を 4 m までに抑える(抑えないと平野に放射状の筋が出た)。生成規則を変えたら `GeneratorVersion` を上げる。hash は実行環境(Editor の Mono と .NET)で末尾の丸めが異なりうるので、Editor で生成した値を正とする。
- **生成物**: `Data/island-heights-2049.bytes`(float32)と `Data/island.json`(生成規則の版・seed・hash)。build は記録と一致すれば生成と焼き込みを省き、冪等性を保つ。
- **高さ**(`EarthToMoonIslandHeight`): 共有 core の `LocalSurfaceHeightOverride` を使い、地球の `LayeredSurfaceHeightSource` の全置換層として重ねる(共有 core は変更しない)。格子は Catmull-Rom で補間し、パッドは補間と無関係に解析的に 12 m へ揃える。海専用の LOD を持たない(海の節)ため、海底は海面 0 で頭打ちにし、地表そのものが海面を兼ねる。
- **遠景**(`EarthToMoonIslandTextureBaker`): 2048 四方のアルベド(sRGB、A=重ねる重み)、マスク(砂・岩・植生・サンゴ、残りは土)、高さ(R16)を焼く。陸は近景 6 層の平均アルベドをマスクで混ぜた色、水域は水柱の吸収(減衰係数 0.35/0.065/0.035 m⁻¹)を通した海底の色で、深さ 25〜60 m で地球の昼画像へ戻す。
- **近景**(`Shaders/Common/E2IslandSurface.hlsl`、600 m 以内): 砂・濡れ砂・玄武岩・サンゴ礫・草地・土の 6 層(Poly Haven CC0、`Tools/PrepareEarthToMoonIsland.py` がテクスチャ配列と平均アルベドを出力)。上面は hex tiling、側面は 1 方向投影で、重みの大きい 2 層を高さで混ぜる。濡れ砂は海抜 0.3〜0.9 m。近景は各層の平均が遠景の色と一致するよう作ってあり、AO は掛けない(掛けると距離で明るさが跳ぶ)。水面の滑らかさは外洋と同じ値にする。
- **画素の島座標**: `EarthToMoonIslandShading`(EarthRoot)がカメラごとにカメラの島平面座標を double から求めて渡し、シェーダーは画素の Logical カメラ相対位置を足す。巨大な絶対座標を float にしないため、足元でも数 mm の精度になる。Logical 視点を解決できないカメラには無効値を渡し、島を描かない(現状、Scene View のカメラは地球中心付近に解決され、島が描かれない)。

## 海

- 海は地表(海抜0)をそのまま海面として、`EarthSurfaceLit` の ForwardLit で水の画素だけを塗り替える(`Shaders/Common/E2Ocean.hlsl`)。形状は変えない(頂点変位なし)。計画の「海専用の2つ目の PlanetSurfaceLod」は、当時の低高度の LOD 崩れ(のちに BRG の描画束の取り違えと判明し解決。既知の問題の節)と、CPU 予算が2倍になるため採らなかった(2026-09-25 のユーザー判断)。そのため水中の海底は見えず、水深は色で表す。
- 波: 貿易風 7 m/s(東風、波は西へ進む)の Pierson–Moskowitz スペクトルから、波長 60〜0.5 m の Gerstner 波 16 本の法線を解析的に求める(有義波高 約1 m、ピーク波長 約41 m)。島座標が有効な範囲(島から 40 km 以内)だけで使い、位相は周期の小数部で持って float の精度を保つ。礁湖(水深 12 m より浅い島の水域)は礁に守られるので振幅を 1/4 にする。
- 粗さ: 画素 6 つより細かい波は法線から外し、その傾きの分散を粗さへ移す(ちらつき防止)。解像しない細かい波の分散は Cox–Munk(平均二乗傾き 0.039)との差 0.022 として足す。遠方と島座標が無効な画素は全分散になり、太陽の照り返しの広がりが風速から決まる(P3 の固定値 `_OceanSmoothness` は水には使わない)。
- 泡: 汀線の寄せ波(海抜 -0.7〜0 m、約 9 秒周期で前後)、礁の外縁の砕波(周囲 60 m に -15 m より深い外洋がある浅い礁だけ)、白波(Gerstner のヤコビアン)。汀線と礁の泡は、粒を画素の大きさに応じて平均へ寄せ、画素が 20〜80 m より大きい遠方では消す(既知の問題の「水平線の帯の点」)。
- 空の映り込み: Skybox は星空なので、大気の SkyView LUT をフレネル反射で足す(大気の節)。

## 照明（意図的な非物理）

地球アンカー（面法線 +Z）と月アンカー（面法線 -Z）は向きが逆なので、一つの太陽で両方を良い角度に照らすことはできない。そこで `EarthToMoonPhaseLighting` は、島では朝の高度 35 度、月面では高度 12 度に太陽を置き、地球が画面外になる本編 205〜235 秒で方向を補間する。これは演出上の選択であり、天文暦に基づく太陽位置ではない。

Radial 描画では Unity のフォグを使わない。空気遠近は大気合成パスが担う。

## 大気

- `EarthToMoonAtmosphere`(Main Camera)が、カメラ描画の開始時にそのカメラの Renderer へだけ全画面パスを追加する(共有の URP Renderer 資産は変更しない)。パスは不透明描画の後(`BeforeRenderingTransparents`)に `Shaders/AtmosphereComposite.shader` を描く。
- 大気モデルは `Shaders/Common/E2AtmosphereCommon.hlsl`(単位 km)と、同じ定数・式の double 参照実装 `EarthToMoonAtmosphereModel`。Rayleigh・Mie(晴れた海洋性大気)・オゾンの単一散乱に、Hillaire(2020)の多重散乱 LUT による 2 次以上の散乱を足す(参照実装は単一散乱と透過率だけ)。
- LUT(`Shaders/AtmosphereLut.shader`、compute を使わないフラグメントパス): 透過率 LUT(256×64、Bruneton 2017 の写像、起動時 1 回)、多重散乱 LUT(32×32、横は太陽の天頂角の余弦、縦は高度、透過率 LUT の直後に 1 回。球面 64 方向×20 段で 2 次散乱 L2 と次数間の移行率 f_ms を等方位相で平均し、Ψ=L2/(1−f_ms)。地面は反射率 0.3 の Lambert で、雲を含む地球の平均)と SkyView LUT(192×108、カメラ位置で毎フレーム、地平線付近へ解像度を寄せる Hillaire 2020 の写像)。大気の値と LUT は global(`_E2AtmSun`・`_E2AtmPlanet`・`_E2AtmCamera`・`_E2TransmittanceLut`・`_E2MultiScatteringLut`・`_E2SkyViewLut`)で、地表と海も読む。Main Camera 以外のカメラには無効値を渡す。
- 合成: 深度はカメラの深度アタッチメントを明示的に読み、`OmniRadialScreenToPhysicalCameraRelative` で物理距離へ戻す(`_CameraDepthTexture` の複製は、このタイミングで束縛されていなかった)。視線方向は写像の前後で同じ。20 km 超で地球へ当たる画素は、球との解析交点距離を使う。カメラが大気の中にあれば空の画素は SkyView LUT から描く。宇宙からは地球の縁の細い光を解像するため、空もレイマーチする。形のある画素と雲の手前の空気遠近は、カメラが大気の中にあり 200 km 以内なら froxel から引き、それ以外(大気の外、200 km 超)は画素ごとに 32 段のレイマーチ。太陽方向の透過率は LUT から引く。
- 空気遠近の froxel: 合成シェーダーの Pass 1 が毎フレーム、画面 32×32・奥行き 32 段の格子点までの散乱光と透過率を 32 段で積分し、256×128 のアトラス(8×4 枚、RGBA16F を 2 枚、Render Graph の一時テクスチャ)へ書く。奥行きの段 k の距離は 200 km·((k+1)/32)² で、合成は隣の 2 段を線形補間する(距離 0 は散乱 0・透過 1)。Editor の Game View(約 73 万画素)で、合成・froxel 生成・コピーの合計は S1 0.25 ms、S3 0.19 ms、C1 0.47 ms(画素ごとのレイマーチでは 0.77、0.64、1.17 ms)、1080p 換算で約 0.6、0.5、1.3 ms。画素ごとのレイマーチとの差は、時間で動く海面を除いて 1〜3/255。`atm-debug:9` で画素ごとのレイマーチに切り替えて比べられる。GPU 時間は Play 中に `gpu-sample:<フレーム数>`(Recorder)で測る。
- 太陽光: `EarthToMoonPhaseLighting` が、カメラ位置での透過率(参照実装)を光の色と強さに入れ、島の基準(海抜 0、高度 35 度)の輝度で正規化する。大気の上では少し明るく白く、低い太陽では暗く赤くなる。画素ごとの透過率の違い(遠方の地表の夕焼け)は未対応。
- 空の環境光: SkyView LUT を 8 フレームごとに非同期で読み戻し、SH L2 へ投影して `RenderSettings.ambientProbe` に入れる(下半球には海の拡散反射率 0.06 の地面を足す)。月面へ近づくにつれて月面の一定の環境光へ移す。`AddDirectionalLight` の強さの定数倍は、一様な白い空の投影で較正する。
- 海の映り込みも SkyView LUT から引く(LUT の基準がないカメラだけ太陽高度からの近似色)。
- 透明物(窓ガラス)は大気の後に描かれるため、拡散色を暗くして映り込みだけを残す。

## 雲

- 2.5D の二重殻(`Shaders/Common/E2Clouds.hlsl`): 積雲(高度 2 km、厚さ 1 km)と巻雲(高度 8 km、薄い筋)。大気合成が視線と殻の交点で雲の色と不透明度を求め、形のある画素より手前の層だけを奥から順に重ねる(色 = 背景 ×(1−α) + α ×(雲までの散乱光 + 透過率 × 雲の色))。カメラが積雲の層の中(2〜3 km)にいるときは、その層は描かない。
- 被覆率: Blue Marble の雲画像(8k)に、200 m〜5 km の細部(Worley と値ノイズ)を足す。地上アンカーから 30 km 以内は晴天積雲(被覆率 0.5、細部のしきい値を通ると見た目は 2〜3 割)で上書きする。
- 照明: 擬似的な厚み、Beer–Powder、前方散乱と後方散乱の位相関数、透過率 LUT。雲の色の基準は主光源の色をカメラ位置の透過率で割った大気の外の太陽の色。
- 雲の影: 地表と海のシェーダーが、太陽方向に積雲の殻まで進んだ点の密度から影を求め、発光以外の反射光を暗くする。構造物には落とさない(制限)。
- 地表に貼った雲画像は、雲の殻を描くカメラ(Main Camera)では描かない。Scene View では従来どおり貼った雲を使う。
- 体積雲(島の近くの立体的な積雲、DX12 の拡張)は既定で有効(`EarthToMoonAtmosphere.m_CloudVolume`、`EarthToMoonSceneBuilder` が設定)。WebGPU では常に描かない。Editor の Play 中は `cloud-volume:0/1`、Player の受入では `e2-cloudvolume=0/1` で切り替えられる。構成: 64³ の 3D ノイズ(`Editor/EarthToMoonCloudNoise.cs`、R=Perlin-Worley、GBA=8/16/32 周期の Worley、周期 1 で継ぎ目なし)を build が `Textures/Clouds/CloudNoise64.asset` へ生成し、高度 1.9〜3.4 km の層をアンカーから 40 km 以内で描く。区域内では殻の積雲を消す。
  - 描画: 合成とは別の Pass 2(`AtmosphereVolume`、`Shaders/Common/E2CloudVolume.hlsl`)で半解像度の 2 枚(R16G16B16A16 に不透明度を掛けた色、R16 に雲の距離 km)へ描く。2x2 画素のうち最も遠い形状まで積分し、合成は中心と斜め 4 点(全解像度の 1 画素ずつ)で軽くぼかして読み、形状より奥の雲は重ねない(ぼかしは段の縞を隠す画素ごとの揺らぎの網点状のむらを抑える)。Pass 2 は Blit の頂点シェーダーの uv から視線を作るので `Blitter.BlitTexture` で描く(`DrawProcedural` で直接描くと `_BlitScaleBias` が設定されず、画面全体が 1 本の視線の値になっていた)。Render Graph のパス名は "EarthToMoon Atmosphere Volume"(`gpu-sample` の対象)。合成パスは `#pragma use_dxc` で DXC を使う(体積のループを入れると FXC のシェーダーコンパイラが落ちた)。
  - レイマーチ: 層を横切る視線は 24 段の等間隔(最大 60 km)、カメラが層の中にいるときは 40 段で間隔を 2 乗で広げ、区域の半径 40 km までを進む(等間隔では近くの雲の塊を取りこぼした)。各段は太陽方向 2 点の光学的厚さ、Beer–Powder、二重の位相関数。縁を削る細かい Worley は 10〜20 km で平均値へ移す(削るのを途中でやめると、そこから先の雲が急に濃くなり、C1 で円弧状の帯になった)。
  - 地表の影: 殻と同じく、太陽方向で層の中央 1 点の密度(描画と同じく縁を削ったもの)と層を斜めに通る長さから求める(4 点の積分では朝の低い太陽で島全体が影になった)。影の位置は見えている雲と一致し、低い太陽の方向へずれる。S3 の足元は積雲の影に入る(平均輝度 0.60 → 0.45)。
  - 費用(1080p の D3D12 Player、静止 1000 フレームの GPU 平均の差、2026-09-26): S1・W1・S3 で約 +0.75 ms、C1 はほぼ 0。
  - 残る点: カメラが層の中にいるとき(S1、上昇中の数秒)、水平線近くの雲に斜めの縞がわずかに残る。雲の色は殻と同じく低い太陽で暖色になる。

## 歩行モード(P10)

- 自由カメラ中に G で歩行と浮遊を切り替える(`EarthToMoonWalker`、Demo Director)。近い方の天体の地表から 2 km 以内なら、真下の歩行面へ降りて目線 1.7 m で歩く。海の上、塔の柱・フィン・テザーの真上では歩き始めない(HUD に理由を出す)。
- 歩き 1.4 m/s、Shift で 4 m/s、Space で跳ぶ(初速 2.6 m/s)。重力は地球 9.81、月 1.62 m/s²で、月面では歩くと小さく跳ねる(初速 1.1 m/s)。右ドラッグで見回し、水平線は常に水平(見上げ・見下ろしは 85 度まで)。Unity の物理は使わない。
- 接地は描画と同じ高さ正本(`EarthToMoonEarthSurface`/`EarthToMoonMoonSurface` の `SetParentSpaceSurfaceClearance`)へ double で投影する。施設は `EarthToMoonWalkSurface` の柱状の塊(上面の高さ付き)で表し、形は Builder の生成と同じ寸法・同じ切り欠き規則にする。段差 0.5 m より高い塊は壁で、地形の標高が海面以下の所へは進まない。頭上に浮いた部材と移動体(客室・船)は含めない。
- 姿勢は `EarthToMoonDirector.MoveFree` で書き、歩行中は Director の自由移動(WASD/QE)を止める。「演出へ復帰」は歩いた経路も逆にたどる。
- 一歩の受け入れと上下の動きは `EarthToMoonWalker.StepFeet`(実行時と受入テストで共通)。受入(P10)は、地球の施設と月面の到着施設の7か所から合計 1 万歩以上の乱歩で、毎歩、足元が歩行面より下にならず、乗れない塊に入らず、目線が地形から 1.7 m 以上あること(`EarthToMoonWalkerTests.StepFeet`)。

## ポストエフェクトと露出

- Main Camera だけがポストエフェクトを描く(`renderPostProcessing`)。Scene のグローバル Volume(`Configuration/PostProcess.asset`、`EarthToMoonSceneBuilder.PostProcess.cs`)で ACES、Bloom(しきい値 1.0、強度 0.3)、弱い Vignette(0.15)、露出(`ColorAdjustments.postExposure`)を掛ける。SSAO・被写界深度・モーションブラーは使わない。共有の URP 資産は変更しない。
- 露出は `EarthToMoonPhaseExposure` が毎フレーム決める。目標 EV は、カメラから地球と月の地表までの距離の対数比で、近い方の天体の値へ滑らかにつなぐ(章や時刻ではなく位置で決めるので、自由カメラでも同じ規則)。変化は 1 フレームあたり 0.1 EV 以下で、シークなどで時刻が 1 秒を超えて飛んだときだけ目標へ合わせる。
- 値は、ポストエフェクトなしの固定ショットと中間調を合わせて決めた(地球 EV 0.2: S1 の島の中央値 137、基準 136。月 EV 0.5: S8 の月面の中央値 96、基準 95)。当初の地球 EV 0.6 は明るすぎて画面が白っぽかった。
- ポストエフェクトなしでは空と地平線の霞は 1 を超えて白く飛んでいた。ACES では同じ霞が明るい灰色になる(露出や Bloom を変えても変わらない。Bloom は画面の明るさにほとんど効かない)。

## 資産とライセンス

- 製品デモに含めてよいのは、CC0、NASA/NOAA の公開データ、手続き生成物、リポジトリ内のスクリプトから再生成できる生成物だけである。フォントは同梱しない(WebGPU 版の HUD は英語のみ。2026-09-25 に同梱した日本語フォントは、2026-10-10 のユーザー判断で削除した)。
- Quixel（Fab）の素材は `Assets/Omni/Development/LocalOnly/Fab/` のローカル上書き層にだけ置く。製品パスからは参照しない。`Assets/Omni` は配布パッケージの対象だからである。
- 出典とライセンスは `ExternalData/EarthToMoon/sources.json`(元データ: URL、ライセンス、帰属、sha256)と `derived.manifest.json`(生成物: 加工条件、sha256)で管理する。元データは `Tools/Get-EarthToMoonOriginal.py` で `ExternalData/EarthToMoon/Originals/`(Git管理外)へ取得・検証し、地球テクスチャは `Tools/PrepareEarthToMoonEarth.py`、島の近景レイヤーは `Tools/PrepareEarthToMoonIsland.py` で生成する。島の高さ格子と焼き込みテクスチャは build が生成し、`Data/island.json` に記録する。

## 月面の足元

- 月面は `Shaders/LunarSurfaceLit.shader`(`Materials/LunarSurface.mat`)で描く。`Assets/Omni/Demos/PlanetSurface/Shaders/ProceduralSurface.shader` の複製で、パス構造・Radial 契約・PlanetSurface の詳細は原本と同じ。原本と共有の `MoonProcedural.mat` は変更しない(材質はビルダーが値とキーワードを写して作る)。
- 近景(`Shaders/Common/E2LunarSurface.hlsl`。詳細層・足跡・轍・小石・岩の質感は 600 m 以内、小クレーターは後述のとおり距離によらない): 月面座標(到着施設を原点とする東・北)は島と同じく、カメラの月面座標(double から)と画素の Logical カメラ相対位置の和。詳細層(`Tools/PrepareEarthToMoonMoon.py`、Poly Haven CC0)は、基本のレゴリス(3 m、hex tiling)、細かい粒(0.6 m、30 m 以内)、塵に覆われた面(2 m、数十 m の斑)、足跡(2 m)、轍(2 m)。素材の色のばらつきは小さい(0.3〜1.6%)ので、色は持たずに平均 1 の輝度比を遠景の月面画像に掛ける。
- 微小な自己影: 高さを太陽方向へ 2.5 cm ずつ 4 回たどり、太陽の高度角より高い所があれば影にする(太陽高度 12 度で 2 cm の凹凸が約 10 cm の影)。基準点とたどる先は同じ読み方(hex なし)の高さにそろえる(そろえないと黒い斑になった)。
- 踏み荒らし: 到着施設の周り 128 m に足跡(形を主に、色は半分)と轍を混ぜ、0.92 倍に暗くする。
- 光: 主光源の拡散項を Lambert から Lunar-Lambert(McEwen 1991)と Hapke の衝効果に置き換える(UniversalFragmentPBR の結果との差を足す)。間接光は原本の一律 0.12 倍を使わず、`EarthToMoonPhaseLighting` の月面の環境光(照り返し相当の 0.025)をそのまま使う。影の中は直射の約 7.5% になる。
- **月の描画は VG（Virtual Geometry）の地形（2026-10-15。地球も同日に VG へ移行し、旧 `PlanetSurfaceLod` は削除した）**: `MoonRoot` に `PlanetHeightTerrainSource` と `OmniPlanetPlacement` を付け、`EarthToMoonMoonSurface` が高さの正本（上の「月面の高さ」）を渡す(2026-11-12 から言い直し役 `EarthToMoonMoonHeightProvider` は無い。高さの正本は状態を持たず、Cell を作るワーカースレッドから同時に呼べる)。描く頂点・歩行の接地・岩が同じ高さの正本を使う。材質は `LunarTerrain.mat`（`LunarTerrainVG.vgshader`。`LunarSurfaceLit` から `PlanetSurface` の分割専用の層（SurfaceMorph・SurfaceDetail・微小粒・法線 atlas）を外した版。UV は Cell の原点の方向と物体空間の位置から画素ごとに求める）。準備前の低分割の球 `MoonFallback_*` は無い。近くの岩（描画距離 150 m）は地形とは別に `MoonRocks`（デモ共通。`Demos/Shared/Moon/Runtime`） が 2 つの Mesh で描く。月の準備の判定は `EarthToMoonMoonSurface.Diagnostics.IsSettled`（選ばれた Cell がすべて描けて、作成中の Cell が無い）。VG は Windows の DX12 と WebGPU で動く（WebGPU: Chrome、Mobile High、2026-10-15 の受入ショット S8 が合格。`Experimental/VirtualGeometry/README.md`）。描画 Feature（Virtual Geometry）は `PC_High_Renderer` と `Mobile_High_Renderer` の両方に必要で（`apply-moon-terrain` が足す。無い Renderer では月が描かれず、`EarthToMoonMoonSurface` が約 5 秒後に警告を出す）、月の Cell の pool は 3072（Scene の `poolCapacity`。2026-11-13 の降下の記録では 330 秒で使い切る。WebGPU は VG が上限に収まる数へ減らす）。保存済みの Scene の月だけを更新するコマンドは automation の `apply-moon-terrain`（`EarthToMoonSceneBuilder.ApplyMoonTerrain`。島の元データが無く `Build()` が走らない環境でも使える）。以下の月面 LOD に関する記述（予算・追いつき・FastRefinement・葉の数）は、地球のものを除き旧方式（2026-10-15 より前）のもの。
- **月の Cell の生成の速さと台本の先読み（2026-11-13）**: 降下（本編 300〜330 秒）では高度が約 2 秒ごとに半分になり、見える Cell（約 100〜150 個）が 2 秒ごとに 1 段細かいものへ替わる。1 Cell の高さの計算は約 47 ms（SLDEM・地ならし・クレーター）。
  - ワーカーの数は `EarthToMoonMoonSurface.TerrainWorkerCount()`（論理コア数の半分、2〜16）を起動時に設定する。Scene に保存された `workerCount: 6` は使わない（6 では追いつかず、作成待ちが最大 125 個、Cell の待ち時間の合計 1,591 秒。設定後は 48 個、146 秒）。
  - 台本どおりに再生している間は、`EarthToMoonDirector.UpdatePrefetch` が 1 秒先と 2 秒先のカメラの視点（`EarthToMoonDirector.TrySampleCamera`、再生と同じ Timeline のアセットの焼き込み）で見える Cell を、0.1 秒ごとに低い優先度で頼む（`EarthToMoonMoonSurface.Prefetch` → VG の `PlanetLayerSource.Predict`。今見えている Cell の要求より後に回り、pool の 1 割まで）。自由視点・戻り・シーク中・準備中は取り消す。先の視点が月面から 2,000 km より遠いときは頼まない。
  - 先読みは生成済みの Cell の 1 段先までに限る（`PredictionLevelsBeyondGenerated = 1`）。月の高さの正本は Cell ごとの高さの範囲を返さないので、まだ作っていない Cell は起伏の振幅いっぱいの範囲で選ばれる。カメラが振幅より地表に近いと、その範囲がカメラを含んで最も細かい段まで選び、描画の約 6 倍（約 750 個、4〜5 段深い）を頼んで作成待ちを増やした（限る前に実測）。
  - 効果（Editor、`descent:300:330:2`、2 回ずつ）: 描画が細かくしたいのに Cell が無くて待った数（`PlanetLayerSource.VisibleWaitingCells`、2 秒ごとの平均の合計）は先読みなし 181・218 → あり 16・17、最大 64・69 → 11・13。作る Cell は約 2,510 → 約 3,280（+31%）、30 秒間のフレーム数は 907・825 → 833・798。先読みする時刻を 0.5・1・2・4 秒先にすると、待ちは 72 へ減るだけで、作る Cell が約 5,000、フレーム数が 707 に下がった。静止画では先読みの有無の差はほとんど見えない（粗い Cell が残る時間が短くなる差）。
  - Windows Player（2026-11-13、`--modes descent --extra "-e2-descent 300:330:2"`、先読みなしは `-e2-prefetch 0`、2 回ずつ。`d3d12-2026-11-13T00-24-52-389Z`・`00-29-35-959Z` がなし、`00-27-34-157Z`・`00-31-24-440Z` があり）: 待った数の合計は 76.7・75.9 → 2.7・2.0、最大 34・34 → 5・8。平均の frame 時間は 16.82・17.12 ms → 17.09・17.28 ms（+0.2〜0.3 ms）。利用者が再生を見て、先読みなしはガタつき、ありは滑らかと確認した。312〜320 秒の frame 時間（24〜28 ms）は先読みの有無によらない。降下の記録（`report.json` の `descent`）には撮影ごとの `frames`・`frameMsAverage`・`waitAverage`・`waitMax` が出る。
  - 降下の記録の名前を `nopf` で始めると先読みを止める（比較用）。記録には `pf,`（先読みの未作成数・所有数）と `wait,`（上の待ちの数）の行が出る。
- 岩(E2): Poly Haven のスキャン岩 moon_rock_01〜07(glTF)から、20 面体の 12 頂点をそれぞれの方向でスキャン面まで伸ばした型を作る(`Tools/PrepareEarthToMoonRocks.py`、円錐 35 度内の支持距離の 70 パーセンタイル。最遠点では 1 点に引っ張られてピラミッド状に尖った)。岩の部品は 1 個 60 頂点の固定レイアウトなので、面の構成を変えずにそのまま入る。`SurfaceRockMeshBuilder.ShapeTemplates`(2026-11-12 から EarthToMoon の `Runtime/Moon/Rocks`。opt-in、既定 null で従来の 20 面体)で使い、岩の分布とシードは月の共通の値(`BodySurfaceProfiles.Moon.Rocks`)、型の高さの 30〜50% を地面に埋める。描画距離は EarthToMoon のプロファイルだけ 150 m(既定 80 m)。
- 岩の大きさの分布(N(>D) ∝ D^-2.5)と密度は、共有の月面定義(`MoonProcedural.asset`)の岩設定にあり、変えると Earth to Moon に影響するので従来のまま。
- 小石(S8 の「数 cm の土塊と小石」): 1 個ずつのメッシュにはせず(数 cm の小石を 1 m² に数個置くと数万個になる)、近景のシェーダーで小クレーターと同じく法線と太陽方向の影だけで表す(`E2LunarPebbles`)。1〜32 cm を 1 オクターブずつ 5 段、累積分布 N(>D)=4e-4 D^-2.5(個/m²、2 cm 以上で約 7 個/m²)。形は平面が楕円のドーム(高さ/直径 0.2〜0.35、縦横比 1〜1.6、向きはランダム)で、輪郭は方位の揺らぎで角ばらせ、明るさは 0.8〜1.25 倍(暗い玄武岩〜明るい角礫岩)。太陽の反対側の地面へ、中心を通る断面の最高点と太陽の傾きから解析的に影を落とす(影を落とす小石は太陽側にあるので、探す範囲を太陽側へずらす)。1 段の直径が 3〜8 画素より小さい段は消す。
- 岩の材質: 岩は `LunarSurfaceLit` の `_E2LunarRock=1` の複製材質で描く(`EarthToMoonMoonSurface.RockFlagProperty`、`MoonRocks`（デモ共通。`Demos/Shared/Moon/Runtime`） が複製する)。岩には地面の平面投影(クレーター・足跡)を掛けず、月面座標の 3 面投影で基本のレゴリスの凹凸(0.5 m)を読み、側面は新しい岩の面として地面の 1.15 倍、上を向いた面は積もった塵として地面と同じ明るさにする。岩のメッシュは UV1 を持たないが、BRG 経路で欠けた頂点属性の読み値は 0 にならなかった(観測)ので、頂点属性では見分けない。
- 共有 core の追加（2026-10-04、CosmicScale の冒頭の月）: 標高 0 の正本 `ZeroSurfaceHeightSource`。基礎の標高データを持たない定義は、記憶の予算で 1×1 として数える（EarthToMoon の定義はデータを持つので値は変わらない）。
- 実データ(標高): 全球は LOLA 16 ppd(約 1.9 km)。到着地点の周りは SLDEM2015(約 59 m/画素、344x344 格子)を ±9.5 km(フェザー 1.5 km)で低周波の基準として使う(以前は ±256 m だけで、格子の大半を使っていなかった)。範囲の差(SLDEM-LOLA)は平均 -1 m、標準偏差 19 m で、差の大半は LOLA の解像度では見えない実際のクレーター(到着地点の北約 4 km の直径約 2 km・深さ約 400 m のクレーターと、その東の二次クレーターの列、直径 300〜600 m のもの多数)。
- クレーターの分担(2026-09-26 のユーザー判断「写真のクレーターと生成した近くの小クレーターを同じにする。大きさで役割を分ける」):
  - 写真と標高で分かる大きさ(到着地点 ±9.5 km では直径 250 m 以上、それ以外は数 km 以上)は実データの凹みで見せる。写真にない大きなクレーターを乱数で足さない。
  - 生成クレーター(E3)はそれより小さいものだけ。中心が SLDEM の範囲(重み 0.5 以上)にある直径 250 m 以上の生成クレーターは置かない。クレーターごとに中心の位置で決める(画素ごとに決めると、範囲の境目で半分だけ薄いクレーターになった)。
  - 写真(SVS CGI Moon Kit の LROC カラー)に焼き込まれた地形の陰影は、標高の勾配への回帰で測ると到着地点の周り(緯度 ±10 度、経度 ±30 度)で輝度の 0.13〜0.54% と小さい(`Tools/MeasureEarthToMoonMoonShading.py`)。2% を超える区画は緯度 40 度以上だけで、凹みが見えるほど近づく場所ではないので、写真は変えない(実時間の照明と陰影が二重にならない)。
- 小クレーター(E3): 月面座標の ±60 km に、直径 0.5 m〜約 1 km を 1 オクターブずつ 11 段置く(場の定義は `Shaders/Common/E2LunarCraters.hlsl` と、同じ定義を double で評価する `Runtime/Moon/EarthToMoonCraterField.cs`)。直径 128 m 未満は Gault(1970)の平衡分布 N(>D)=10^-1.1 D^-2(個/m²)、それより大きいものは平衡に達していないので生成分布(累積 D^-3。海の実測密度 N(>0.5 km)≈0.03 個/km² に合わせる)。オクターブ内の直径も D^-2 に従う。形は椀(深さ/直径 0.2〜0.04、劣化度は古い側へ寄せて中央値約 0.075)と縁の盛り上がり(外側は r^-3、1.2r〜2r で滑らかに 0)を滑らかな最小でつなぎ、新しいもの(約 1 割)は内側に段差を持ち、内側がわずかに明るい。
  - 形状: 地形メッシュは、直径がメッシュ間隔の 6〜12 倍以上のクレーターを実際に凹ませる(`EarthToMoonMoonHeightSource`、メッシュ間隔で帯域制限。LOD が細かくなるほど小さいクレーターまで凹み、分割の補間 0.12 秒で滑らかに現れる)。接地・岩・カメラの拘束も同じ高さ正本を使う。間隔 0 の問い合わせ(接地・岩)のクレーターは最も細かいメッシュの間隔(DX12 0.25 m、WebGPU 0.5 m)として扱い、描画される最も細かい地表と一致させる。造成面(55x45 m、フェザー 20 m)の上には凹みも陰影も出さない。
  - 陰影: 法線・輝度・太陽方向の影は、シェーダーが全段を画素ごとに 1 回だけ付ける。影は、太陽への半直線が縁を出る点の高さと太陽の傾きの比較で解析的に決める(椀は下に凸なので出口だけで決まる。6 段の探索では影が階段状になった)。
  - 陰影を二重にしない: 土台の法線にはクレーターを入れない。頂点法線は共有 core の opt-in `ISurfaceShadingHeightSource`(`SurfacePatchBuilder` が、実装する源では頂点法線を形状とは別の高さから求める)でクレーターなしの高さから求め、法線 atlas(`SampleHeightBlend` と自然地形)にもクレーターを入れない。シェーダーの解析的な勾配は凹んだ形そのものの法線なので、凹みと陰影は同じクレーター 1 つを表す。
  - 平面座標: 月の中心から見た方向で決める((東,北)=R_s×(方向・東, 方向・北)、R_s は到着地点の月面半径)。シェーダーは画素の月面座標 (e,n,z) から (e,n)/sqrt((1+z/R_s)²+(e²+n²)/R_s²) で同じ値を求める(float の誤差は 60 km で約 6 mm)。高さによらないので、凹みの出現や LOD の補間で高さが変わってもクレーターは滑らない。
  - 不変条件: 同じクレーターは高度によらず同じ位置・形に見える。陰影はカメラからの距離では消さず、1 段の直径が画素の 4〜12 倍より小さい段だけを消す(画面上の大きさだけで出し入れする)。降下中は大きい段から順に現れ、同じクレーターの上に小さい段が加わっていく。CPU とシェーダーの場の一致は `EarthToMoonCraterFieldTests`(GPU で評価して比べる)、凹みと法線の分担は `EarthToMoonMoonHeightSourceTests` と `SurfacePatchBuilderTests.ShadingHeightSource_NormalsUseShadingHeightAndPositionsUseShape` が確かめる。
  - 理由: 以前は近景の層と一緒に距離 150〜450 m で消していたため、降下中に高度約 450 m で小クレーターが一斉に現れ、高度 1〜30 km では実測地形(SLDEM 約 59 m/画素、LROC 画像)がぼやけるだけでクレーターがなく、上空から見えていた地形とつながらなかった(`e2-acceptance=descent` の記録で確認)。
  - 費用: セル(直径の下限の 4 倍)に最大 1 個、中心はセルの中央半分に置き、影響半径を 2r に限るので、画素に届くのは 2x2 のセルだけ(以前の 6 段 x 3x3 より少ない)。直径 32 m 以上の段は、到着施設から影響半径+100 m 以内に置かない(実際の着陸地点も大きなクレーターを避けて選ぶ。施設から 100 m 以内の画素ではその段を丸ごと飛ばす)。範囲の端(45〜60 km)では薄める。月の裏側は高さ(到着面から -20 km 未満)で除く。静止 S8 の p95 は 3x3 のまま 11 段にすると 25.1 ms、2x2 で 18.6〜20.0 ms(変更前 19.2 ms)。CPU の評価は 1 点あたり約 1〜4 µs(.NET 8、メッシュ間隔による)。
- 【旧方式。2026-10-15 に削除。現在は VG の Cell 選択】月面の表面 LOD の更新予算: 要求階層より 2 段以上遅れている間は、フレーム時間の 2 割(既定の 2 ms 以上、上限 10 ms)を更新予算にする(`EarthToMoonMoonSurface.CatchUpBudget`)。遅れていなければ既定の 2 ms。割合で決めるので、フレームレートの高い Player(約 100 FPS)では 2 ms のままで、低い環境ほど 1 フレームに多く進め、実時間あたりの細分化の速さをそろえる(理由は既知の問題の「月への降下で表面 LOD が追いつかない」)。

## 月面の足元の目標(S8)

ユーザー提供の参照写真を基準とする。目の高さ約1.6m、見下ろし15〜25度で次が見分けられること。

- 足跡: ブーツ長約30cm、靴底の溝の間隔約2〜3cm。縁は崩れる。
- 地面の粒度: 細かいレゴリスに、数cmの土塊と小石が混じる。
- 小クレーター: 直径約1〜2m、同心円状の縁と内側の段差。
- 照明: 低い太陽による長く硬い影。影側はほぼ黒で、照り返しがわずかにある。
- 地平線: 数km先で曲率により切れる。

参照写真の地球は合成で大きく描かれている(視直径約15度)。デモは実寸(約1.9度)を保ち、大きく見せる場合は画角で寄せる。

## 確認

- Editor の操作は `Tools/Invoke-EarthToMoon.ps1` から `Temp/EarthToMoon/request.txt` 経由で行う。コマンドは `build`（役割 ID ごとの差分生成、冪等）、`validate`（配線と材質の検査）、`test`（`Omni.EarthToMoon.Tests` と関連する契約テスト）、`capture:<秒>:<名前>`（Main Camera を 1920x1080 で `Logs/EarthToMoon/Captures/` へ保存）、`play`、`stop`、`seek:<秒>`。
- Edit Mode の撮影には、Play 開始時に初期化される要素（月面・地球の表面 LOD など）が写らない。受入画像は Play 中に撮る。
- 受入の固定ショットは Play 中に `shot:<Sxx>`(`EarthToMoonShots`、現在は S1 島の空撮、S3 湾の砂浜の足元、S8 月面の足元、海の確認用 W1、雲の確認用 C1)で撮り、`Logs/EarthToMoon/Acceptance/<Sxx>.png` へ保存する。自由カメラを指定姿勢に置き、対象の天体の表面 LOD が落ち着く(作業段階が idle、または葉の数が 5 秒変わらない)まで待つ。待機中だけ対象の天体の LOD の更新予算を 40 ms に上げ、`PlanetSurfaceLod.FastRefinement` で補間なしに細分化を重ねる(収束後の形状は予算に依存しない)。月面も予算を上げないと、岩や詳細の生成が地形の作業を数秒止めた間に「葉の数が 5 秒変わらない」が成立し、level 2 のまま撮れた。応答の `surfaceReady` と `level` で収束の有無を確認する。
- 歩行モードの受入(Play 中): `walk-place:<earth|moon>:<x>:<z>:<高さ>`(施設の局所座標へ自由カメラを置き、局所 -z を向ける)、`walk-start`、`walk-stop`、`walk-move:<前>:<右>:<秒>:<走り0|1>`(キー入力の代わりに移動入力を与える。毎フレームの更新と接地は実キーと同じ経路)、`walk-jump`、`walk-state`(足元の高さ、接地、局所座標、歩行面の高さ、目線の地表クリアランス)。形の食い違いの診断に `walk-ray:<earth|moon>:<x>:<y>:<z>:<dx>:<dy>:<dz>`(施設の生成メッシュとの交差)と `walk-look`(Logical のカメラから視野の格子方向へ、読み込み中の全メッシュとの交差)を使う。どちらも Logical の形を測るもので、描画空間の形は測らない。
- 表示の不具合は段階 Scene で層ごとに切り分ける(`EarthToMoonStageBuilder`、`Assets/Omni/Development/Tests/Fixtures/EarthToMoonStages/Scenes/`)。E00 は本番 Scene の地上ステーション一式・Main Camera(大気合成なし)・太陽の複製で、地球表面 LOD、大気、HUD、Timeline、月を含まない。`stage-build:E00`(本番 Scene から作り直す)、`stage-play:E00`、`stage-pose:<x>:<y>:<z>:<yaw度>`(Main Camera を地上フレームの局所座標へ置く)、`stage-grab:<名前>`。層の切り替えには `hide:<名前>:<0|1>`(名前が一致する Renderer を隠す。Scene BRG では効かないので `brg:0` と組み合わせる)、`enable:<型名>:<0|1>`(Behaviour の有効・無効)、`mesh-upload:<名前>`(CPU 側のデータから GPU へ送り直す)を使う。
- 月への降下の記録(Play 中): `descent:<開始>:<終了>:<刻み>:<名前>[:<月面 LOD の予算 ms>]`。本編 230 秒から通常の速さで再生し、決めた本編時刻ごとに Game View の画面(`Logs/EarthToMoon/Captures/descent_<名前>_<時刻>.png`)と、月面 LOD の深さ・葉の数・作業段階・atlas の公開数・更新時間・分割の回数、カメラの地表からの高さ、画面中央の画素の大きさ(m)を `descent_<名前>.txt` に残す(Player の受入の `descent` と同じ手順。利用者が Editor で見る細分化の途中の絵を記録する)。予算の指定はシークで準備中の待機が終わった後に設定する(シークは予算を既定値へ戻す)。`moon-budget:<ms>` は月面 LOD の予算を変える(0 で既定値)。`lunar-debug:<N>` は月面の生成クレーターの診断表示(0=通常、1=生成クレーターなし、2=段の重みの合計、3=月面座標の有効フラグ)。
- Play 中の診断専用コマンド: `fallback-active:<0|1>`(LOD 準備前の代替表示を非アクティブにする)、`warp:<0|1>`(Radial の写像の切り替え)、`brg:<0|1>`(Scene BRG と通常 Renderer の切り替え)、`grab:<名前>`(シークせず今のカメラを撮る)。写像なし・通常 Renderer では地球の表面 LOD が描かれないため、低高度の比較には使えない。status は代替表示の状態、島のカメラ座標、LOD の作業段階と予算、フレーム数を出す。
- 動画の録画(Editor の Play、Unity Recorder): 地形(表面 LOD)は Play 後に実行時生成され、設計時に保存する物は無い(経路が毎フレーム別の葉の集合を要り、表示パッチは上限 2048 で入れ替わるので、1 つの状態では 360 秒を覆えない)。通常の再生は準備(`WarmupLevelDeficit` 段手前で開始)の後も細分化が続くため、そのまま録ると粗い地形が写りうる。録画は Director の**ロックステップ**(`SetRecordingLockstep`)で行う。
  - ロックステップ中は準備中の幕を出さず、地球と月の更新予算を 40 ms・補間なし(`FastRefinement`)にし、毎フレームの `LateUpdate`(姿勢の適用の後)で両方の `PlanetSurfaceLod.Tick()` を `IsSettled`(解放・分割・遷移・岩・法線 atlas の作業が空で、選択が分割も統合も要求しない。表示パッチ数が上限で分割できない場合も真)まで同じフレームの中で繰り返す。1 フレームの上限は実時間 5 秒で、超えたら未収束として数えて続ける。Recorder は 60 fps 固定(`captureDeltaTime`)なので、待っても演出の時間は 1/60 秒ずつ進み、重複フレームは出ない。
  - 録画ツール(手元専用、git 管理外の `Assets/Samples/Recorder/OmniRecording/OmniSceneRecording.cs`)は `Temp/OmniRecording/request.txt` に `record:earthtomoon` を書くと、Scene を開いて Play し、演出 0 秒で止めたまま開始位置の表面 LOD が 5 フレーム続けて収束する(上限 600 秒)のを待ってから録画を始め、本編の終わり(360 秒、自由カメラへ入る直前)で止める。出力は ProRes 422 HQ のマスター `Recordings/EarthToMoon_ProRes.mov`(1920×1080、60 fps、音声あり)。結果は `Temp/OmniRecording/response.txt` で、`lockstep frames=… waitedFrames=… unsettledFrames=… maxWaitSeconds=… totalWaitSeconds=…` に収束の統計が出る。`unsettledFrames` が 0 でなければ、そのフレームは収束前の地形が写っている。
  - 配布用の形式はマスターから直接作る(圧縮済みの動画から作ると二重圧縮で劣化する): H.266 は `Tools/Convert-OmniVideoToH266.ps1 -Source <mov> -Qp 16 -Preset medium`(libvvenc、10 bit、`EarthToMoon_h266.mp4`。CosmicEvents の ProRes の先頭 2 秒の実測で medium は 62 秒、slow は約 180 秒、QP 16 のサイズ差は 2% 未満。360 秒へ外挿すると medium で約 3 時間、slow で約 9 時間なので、画質は QP で決め preset は medium にする)、H.265 は `Tools/Convert-OmniVideoToH265.ps1 -Source <mov>`(libx265、10 bit、CRF 14、slow、`EarthToMoon_h265.mp4`)。H.266 は Windows 標準のプレーヤーやブラウザで再生できないことが多い(VLC・mpv は可)。
  - YouTube の対応形式一覧(ProRes、DNxHR、CineForm、HEVC など)に H.266 は無い。H.266 が受理されない場合は H.265 版か ProRes マスターを上げる。
- 共通の証拠規則は [Verification](../Verification.md) を参照する。

## Player の受入(P11 WebGPU、P12 DX12)

- 受入は Player の中で `EarthToMoonPlayerAcceptance` が行う。起動引数(Windows: `-e2-acceptance <モード> -e2-output <フォルダー>`)か URL のクエリ(WebGL: `?e2-acceptance=<モード>`)があるときだけ動き、通常の再生には影響しない。モードはカンマ区切りで順に実行する。
  - `shots`: 固定ショット(`EarthToMoonShots.Ids`、Editor の `shot` と同じ姿勢と収束条件)を撮り、PNG と画素の統計(NaN/Inf の数、黒い画素の割合、平均輝度)を残す。半精度の読み戻しに対応していれば線形の値で NaN/Inf を数える。
  - `through`: 最初から再生し、準備(冒頭の LOD 待ち)の後から本編の終わりまでのフレーム時間(p50/p95/p99/最大、30 秒ごとの区間、FrameTimingManager の GPU 時間)を記録する。
  - `static`: S3 と S8 で表面 LOD を収束させ、通常の更新予算へ戻してから静止した 1000 フレームを記録する。
  - `descent`(診断用、合否の判定なし): 月への降下を本編 230 秒から通常の速さで再生し、決めた本編時刻ごとに画面と月面 LOD の状態(深さ、葉の数、高度)を残す。固定ショットと違い、再生中に利用者が見る細分化の途中の絵を記録する。時刻は `e2-descent=<開始>:<終了>:<刻み>` で変えられる。固定ショット(特に S8)の後に続けて撮ると、月面 LOD が S8 で細分化済みのまま降下が始まり、初めて降下するときの絵にならない(2026-09-25 の記録は D270 で既に深さ 14)。初めての降下を見るときは `descent` だけで起動する。
  - 固定ショットは `camera.Render` の画像(`<ショット>.png`)に加え、実際に表示された画面(`<ショット>.screen.png`、Windows だけ)も残す。撮ったときのカメラの地表からの高さ(`altitudeMeters`、描画と同じ高さの正本から)も記録する。診断用ショットの U1(地面の下に置き、自由カメラが地表の上へ戻ることを確かめる)と M1〜M5 は `e2-shots` で指定する。
  - 診断用の起動引数(Windows は `-名前 値`、WebGL はクエリ): `e2-shots=M1,M2`(撮るショットを選ぶ。月への降下の確認用に M1〜M5 がある)、`e2-static=C1,S1`(静止の計測のショット)、`e2-brg=0`、`e2-warp=0`、`e2-post=0`、`e2-ssao=0`、`e2-atmosphere=0`、`e2-cloudvolume=0/1`、`e2-atmdebug=N`(大気の合成の診断表示。Editor の `atm-debug` と同じ)、`e2-lunardebug=N`(月面の生成クレーターの診断表示。Editor の `lunar-debug` と同じ)、`e2-descent=<開始>:<終了>:<刻み>`、`e2-prefetch=0`(降下の台本の先読みを止める)。`Tools/Invoke-EarthToMoonPlayer.mjs` は `--extra "<引数>"` で渡す。
  - 実行中は垂直同期とフレーム数の制限を外す(フレーム時間を実際の負荷として測るため)。結果は `report.json` と `complete.json`(最後に書く)で、Windows ではフォルダーへ、WebGL では `globalThis.earthToMoonArtifacts` へ書く。ログは日本語。
- Player は `EarthToMoonPlayerBuilder` で作る。共有 Editor のビルド対象を切り替えないよう、プロジェクトの複製(`F:\Unity\OmniE2Build`、`F:\Unity\OmniE2BuildWin`)を `-buildTarget WebGL`/`Win64` のバッチモードで開いて `-executeMethod Omni.EarthToMoon.Editor.EarthToMoonPlayerBuilder.BuildWebGpuCommandLine`(または `BuildWindowsCommandLine`)を呼ぶ。出力は `Build/EarthToMoon/WebGPU` と `Build/EarthToMoon/Windows`、内訳は `build-report.json`。
  - Windows は D3D12 単独、フレーム時間の統計を有効にする。
  - WebGPU は WebGPU 単独(WebGL2 への切り替えなし)、Brotli と展開のフォールバック(配信側の設定に依存しない。Unity Play とローカルの検証用サーバーの両方で動かすため)。出力の合計は Unity Play へ上げられるよう 200 MB 未満とし、超えたら失敗にする。
  - WebGL の対象には品質レベルが全部（2026-10-01 からは Mobile High と PC High の2つ）入り、URP はその URP 資産の和でシェーダーの組み合わせを残す。WebGPU 版はビルドの間だけ WebGL の品質を Forward+ の Mobile High(HDR、描画解像度 0.8 倍、影 1 段 1024)だけにする(Low 系の Renderer は 2026-09-29 に Deferred から Forward+ へ変えた)。Omni のビルド検査は、Web では WebGPU だけの設定を必須にする(`OmniBuildTargetCapabilityValidator`)。
  - BRG sidecar の依存ハッシュ(`AssetDatabase.GetAssetDependencyHash`)はビルド対象で変わるので、ビルドの前に Scene を開いて照合し直す(作り直した直後はシェーダーの取り込み後にハッシュが確定するため、変更がなくなるまで繰り返す)。
  - Omni は SSAO の Renderer feature の shader cache を描画の直前に同期するが、バッチモードでは描画が起きず、ビルド検査で「SSAO runtime shader cache is stale」になる。ビルド中だけ、検査(callbackOrder -300)の直前に同期し直す(`EarthToMoonBuildSsaoSynchronizer`、-400)。
  - Scene で使わないシェーダーの組み合わせを外す(`OmniBuildShaderScope`、開発用ビルドだけ、両方のビルド)。プロジェクトの Resources などから Terrain、Particles、SpeedTree、ComplexLit、SimpleLit、TextMeshPro の URP Lit などの Radial 版と元の URP 版が入り、WebGPU 版では圧縮前で約 150 MB を占めていた。Scene の依存(と WebGPU 版で差し替える月の定義の依存)にあるシェーダーとその BRG 版(`Omni/Generated/BRG/<元のシェーダーの GUID>`)、`Hidden/` で始まる内部用、Unity 内蔵、既定の材質で使われうる URP の Lit と Unlit は残す。
- WebGPU 版の縮退(Unity Play 用に 200 MB 未満): 品質は Mobile High(上記)、体積雲はシェーダーで常に無効、月の定義はビルド用の Scene のコピーだけで WebGPU 用(`MoonProcedural.WebGpu`、標高 2880x1440・アルベド 2k。Earth to Moon の WebGPU 版と共有)へ差し替える(`EarthToMoonWebGpuSceneDegrader`)。縮めた月の細部は表面 LOD の手続き的な詳細(`SurfaceDetail.compute`)と着陸地点付近の地域標高(SLDEM)が補う。テクスチャは取り込み設定の WebGL 用の上限(地球 2048、島と月の細部 4096、構造物 1024)を使う。
  - 大きさ(2026-09-25): 何も外さないと 229.4 MB(データ 219 MB、うちシェーダーが圧縮前 338 MB、月の標高 63 MB)。シェーダーを外し月を差し替えて 156.6 MB。照明の材質の発光を正しく保つようにした(下の「材質の検証」)ことで発光ありの組み合わせが入り 173.2 MB(Radial Lit とその BRG 版が圧縮前 129 MB と 79 MB)。残りの大きなものは Ride の焼き込み(24 MB)、島と地球の標高(各 16 MB)。
  - WebGPU では地表(`EarthSurfaceLit` とその BRG 版)のパイプライン作成が検証で拒否され、地表が描かれなかった(S1 は全面が黒、S3 と W1 は地面が黒)。島の高さテクスチャ(R16 UNorm。WebGPU の標準は r16unorm を扱えない)が補間できない種類として束ねられていた。WebGL 向けだけ RHalf で取り込む(`EarthToMoonSceneBuilder.Island.cs`、Windows は R16 のまま)と検証のエラーは 0 件になった。大気の透過率 LUT(32bit 浮動小数)は原因ではなかった(16bit にしても同じ結果で、変更は取り消した)。受入のレポートは地表が読むテクスチャの実際の形式を `textureFormats` に残す。
  - WebGPU では URP の Lit を元にした材質(構造物、旧来の代替メッシュ)が NaN を出し、ブルームで島や施設の周りが白く飛び、宙に浮いた黒い板が見えた。原因は空の環境光の読み戻しで、SkyView LUT(16bit 浮動小数)を 32bit 浮動小数へ変換しながら読み戻すと WebGPU では値が壊れ、環境光(ambient probe)が NaN になっていた。半精度のまま読み戻して自分で変換し、有限でない値があれば捨てて前回の環境光を使う(`SkyAmbientRejected`)ようにして、ポストエフェクトなしでも NaN は 0 個になった。切り分けは受入の診断用のクエリ(`e2-post=0` で NaN を見える化、`e2-ssao=0`、`e2-brg=0`、`e2-atmosphere=0`)で行った。
  - 【旧方式。2026-10-15 に削除】WebGPU の表面 LOD の標準予算(`SurfaceQualityProfile.WebGpu()`、表示パッチ 512)では、地上の足元(S3)で地面が縦の筋に崩れた(葉 510、深さ 13/20)。地球だけ表示パッチを 2048、CPU と GPU の予算を 256 MB にする(`EarthToMoonEarthSurface.EarthProfile`、共有の予算は変えない)と筋は消えた(葉 2046、深さ 14/20)。仕組みは未確定(自己中心の写像は頂点の画面上の位置を保つので、三角形の輪郭は頂点ごとの圧縮では変わらない。候補は三角形の中の深度・varying の補間(同次の重み)、near での clip、WebGPU 固有の要因。DX12 は同じ上限で深さ 20/20)。見積もりは格子 16 分割、アルベドは WebGL 向けの上限(2048)で CPU 約 170 MB、GPU 約 160 MB(`EarthToMoonEarthSurfaceTests`)。表示パッチを増やした分だけ重くなり、月面の HUD の表示で 85 FPS から 40 FPS 前後になった(WebGPU の目標は 30 FPS)。
  - WebGPU 版のブラウザ証跡(2026-09-25、`Logs/EarthToMoon/WebGPU/chrome-2026-09-25T12-37-33-136Z/`、Chrome、NVIDIA Lovelace、1280x720): 173.2 MB、コンソールのエラー 0 件、固定ショット 5 枚は NaN/Inf 0 個・黒つぶれなし、HUD の日本語を表示。
  - 再確認(2026-09-26、点状のノイズと月面のクレーターの修正と体積雲の半解像度パスの後、`chrome-2026-09-25T16-47-45-299Z`): 175.3 MB、コンソールのエラー 0 件、固定ショット 5 枚は NaN/Inf 0 個。
  - 体積雲を既定で有効にした後(2026-09-26、`chrome-2026-09-26T00-09-39-589Z`): 175.2 MB、コンソールのエラー 0 件、固定ショット 5 枚は NaN/Inf 0 個(WebGPU では体積雲を描かないので値は変わらない)。
  - 月のクレーターの分担・凹みと月面 LOD の追いつき予算の後(2026-09-26、`chrome-2026-09-26T14-08-50-725Z`): 177.1 MB、コンソールのエラー 0 件、固定ショット 5 枚は NaN/Inf 0 個。地球側の 4 枚(S1・S3・W1・C1)の平均輝度は変わらない。S8 は凹みで椀の内側の見え方が変わり、平均輝度 0.1685→0.1747、黒い画素 22.6%→17.7%。
  - WebGPU は同期の読み戻し(`ReadPixels`)に対応しないので、受入の撮影は `AsyncGPUReadback` で半精度の線形値を読む。
  - HUD の言語は実行環境に従う(`EarthToMoonText`、`OmniL10n.IsJapaneseEnvironment`): Editor は Editor の言語、Player は OS の言語、Web(WebGPU)は英語のみ。起動引数 `e2-lang=ja|en`(`-e2-lang=en` でも可)で上書きできる(Web は引数に関わらず英語)。Unity の Web プレイヤーはブラウザ・OS のフォントを読めず、フォントも同梱しないため。日本語のときだけ OS のフォント(Yu Gothic、Meiryo)、英語は Unity 内蔵のフォントを使う。表示は、Timeline の字幕のクリップの章番号から `EarthToMoonRideModel.Title/Caption` で引く。英語の文字列は ASCII だけにする(`EarthToMoonHudTests` が検査)。
- Windows 版は、既定では Standalone の品質(PC Low と PC High)の URP 資産の機能を合わせたシェーダーの組み合わせが入り、Radial Lit の ForwardLit が 9216 通りになって Omni の上限(8192)で止まった(当時は PC High に開発用の Renderer が入り、PC Low は Deferred だった)。ビルドの間だけ Standalone の品質を PC High だけにする(512 通り)。2026-10-01 に PC Low を削除したので、Standalone の品質は元から PC High だけになった。
- P12 の計測(2026-09-25、`Logs/EarthToMoon/Player/d3d12-2026-09-25T10-24-07-645Z/`、D3D12、1920x1080 のウィンドウ、垂直同期なし、NVIDIA Lovelace): 通し再生 77258 フレーム、平均 4.68 ms、p95 11.43 ms、p99 13.41 ms(合格)、20 ms 超 4 フレーム、最大 1805.9 ms(300〜330 秒の区間)。この 1.8 秒の停止は exe の初回起動だけで起き、2 回目の起動では通し再生を 2 回続けても最大 25.4 ms と 16.8 ms(`d3d12-2026-09-25T10-33-23-132Z`)だった(未切り分け)。Player を新しい場所へ複製して起動しても再現しなかった(最大 30 ms、`d3d12-2026-09-25T12-43-50-528Z`。共有 Editor を開いたままの計測で、p95 は 13.33 ms)。新しくビルドした exe の初回だけの事象で、再現する手段がない。区間の p95 は冒頭 0〜60 秒が 13.3〜13.6 ms、上昇中は 3〜8 ms、月面到着(330 秒〜)が 14.8 ms。静止 1000 フレームは S3 が p95 14.44 ms、S8 が p95 19.18 ms(GPU 律速)。固定ショット 5 枚は NaN/Inf 0 個、黒つぶれなし。値は現時点の検証例である。
  - 再計測(2026-09-26、点状のノイズと月面のクレーターの修正後、`Logs/EarthToMoon/Player/d3d12-2026-09-25T16-16-41-403Z/`): 通し再生 81952 フレーム、p95 10.29 ms、p99 13.90 ms、20 ms 超 3 フレーム、最大 312.9 ms(300〜330 秒の区間、初回起動の事象と同じ区間)。月面到着後の区間 p95 16.07 ms。静止 S3 p95 13.55 ms、S8 p95 19.90 ms。固定ショット 5 枚は NaN/Inf 0 個。
  - 体積雲を既定で有効にした後(2026-09-26、`d3d12-2026-09-25T23-35-36-109Z`、共有 Editor が動いていて計測は数 ms ぶれた): 通し再生 p95 11.56 ms、p99 14.96 ms(合格)、静止 S3 p95 16.70 ms、S8 p95 23.04 ms、固定ショット 5 枚は NaN/Inf 0 個。同じ負荷で体積雲なしと続けて測った静止の p95 は S3 14.78 ms、S8 21.53 ms で、差の大半は機械の負荷による。
  - 月のクレーターの分担・凹みと月面 LOD の追いつき予算の後(2026-09-26、`d3d12-2026-09-26T13-19-44-515Z`、他セッションの Player の受入が並行していた): 通し再生 p95 11.28 ms、p99 13.88 ms(合格、月への降下の区間 300〜330 秒は p95 7.84 ms)、静止 S3 p95 15.17 ms、S8 p95 21.72 ms、固定ショット 5 枚は NaN/Inf 0 個。S3 はこの変更と無関係で、S8 と S3 の差(6.55 ms、以前 6.35 ms)から、クレーターの変更の費用は約 0.2 ms。初めての降下(`descent` だけで起動、`d3d12-2026-09-26T13-17-10-285Z`)は、月面 LOD の最深階層が要求の 3〜4 段以内で、312 秒に 12/15、334 秒に 20/20。
- ブラウザの証跡は `node Tools/Invoke-EarthToMoonBrowser.mjs`(自前で起動した Chrome で `?e2-acceptance=shots` を開き、`Logs/EarthToMoon/WebGPU/<RunId>/` へ回収する。合格はアダプターがあり、Player 側の受入が完了し、コンソールのエラーが 0 件、全ショットで NaN/Inf が 0 個・黒い画素が 5 割未満・平均輝度が 0.02 より大きいこと)、DX12 の計測は `node Tools/Invoke-EarthToMoonPlayer.mjs`(`Logs/EarthToMoon/Player/<RunId>/`、通し再生の p95 ≤ 16.7 ms・p99 ≤ 20 ms と静止 1000 フレーム)で行う。値は現時点の検証例で、恒久的な閾値ではない。

## 既知の問題

- **月への降下で表面 LOD が追いつかず、「読み込み途中」の絵とクレーターの急な増加が出る(解決済み、2026-09-26)**: ユーザー報告(Editor の Play)。遠景の月が青白くまだらに見え、到着施設の真上からの降下では地面がぼやけたまま小さなクレーターが少しだけ見え、その後クレーターが急に大きく・多くなった。Editor の降下の記録(`descent`)では、月面 LOD の最深階層が着陸まで 1〜2(要求は 20)のままで、分割は約 6 秒に 1 回だった。1 辺約 100 km のパッチの弦は実際の地表より数百 m 下にあり、その上に描いた小クレーターは遠くにあるように小さく見え、細分化で地表が急に近づいたときにクレーターが大きく・多くなった。地形の作業は毎フレーム既定の予算(2 ms のうち生成に 0.6 ms)に張り付いており、Editor の低いフレームレート(16〜25 FPS)では降下の速さ(296〜312 秒に高度 440 km→1.6 km)に対して細分化の量が桁で足りなかった。予算を 10 ms にすると、同じ Editor で最深階層は 314 秒に 12/16、341 秒に 20/20 まで追いつき、遠景の月は灰色になり、クレーターは降下とともに少しずつ増えた。修正は、遅れている間だけフレーム時間の 2 割を予算にすること(月面の足元の節)。修正後は、Editor の Play(既定の設定、約 15 FPS)でも最深階層は要求の 3〜4 段以内(314 秒に 12/16、334 秒に 19/20)で、Player の初めての降下も同じく 3〜4 段以内(312 秒に 12/15、334 秒に 20/20)。1〜4 段の遅れでは、パッチの弦と地表の差は高度の 0.1% 未満で、見た目には出ない。Player の受入の `descent` は S8 の後に撮っていたため、月面 LOD が細分化済みで、この遅れが記録に出ていなかった。

- **自由カメラが島の地面の中へ入る(解決済み、2026-09-26)**: 自由カメラで島の陸へ降りると地面の中へ入り、地表を下から見て、パッチの縁のスカートやテクスチャが縦縞の壁に見えた(ユーザー報告の画像)。地球の近くの自由カメラは平均半径 +0.25 m の外側だけを保証していた(`EarthToMoonDirector.KeepOutsideEarth`、地表 LOD 導入時に置き換える予定のまま残っていた)。修正は、月と同じく描画と同じ地表(島と海面、`EarthToMoonEarthSurface` の高さの正本)から目の高さ(1.7 m)以上に保つこと。診断用ショット U1(湾の 30 m 内陸で地面の 10 m 下に置く)で、修正前はカメラが地表の 1.37 m 下に残り、修正後は 1.70 m 上へ戻る。

- **地表の点状のノイズ(解決済み、2026-09-26)**: 陸と海に暗い点が散り、水平線に近いほど多かった。点はカメラの背景色(#314D79、Unity の既定)がそのまま残った穴だった(大気とポストエフェクトを切ると、RGB がちょうど (49,77,121) の画素が W1 の海面の約 9%)。既定のレンダラー(`PC_High_Renderer`、共有資産)は Depth Priming が Forced で、DepthOnly/DepthNormals で深度を先に書き、不透明物の Forward パスは ZTest Equal に強制される。`EarthSurfaceLit` と `LunarSurfaceLit` は各パスで SV_Depth(`OmniRadialResolveFragmentDepth`)を別々にコンパイルして求めるので、積和の融合や演算順の違いで 1 ulp ずれた画素だけ ForwardLit が描かれなかった(遠いほど深度の差が出やすい)。修正は、深度を書く 3 パス(ForwardLit、DepthOnly、DepthNormals)のクリップ座標・深度用の同次位置・SV_Depth を、Coreの `RadialInject.hlsl` の共通 `precise` 関数へ通すこと（`Shaders/Common/E2DepthInvariance.hlsl` は旧APIの互換委譲）。W1 の穴は 54,116 画素から 0 になった。
  - 切り分けで否定した仮説(再調査不要): 画面への出力経路(`camera.Render` の画像と画面のキャプチャ `<ショット>.screen.png` の両方に出る)、SSAO(`e2-ssao=0` で同じ。`EarthSurfaceLit` は SSAO を読まない)、SMAA などのポストエフェクト(`e2-post=0` で同じ)、太陽の影のアクネ(地球では太陽の影を切っている)、波の法線のエイリアス(波は遠方で外れている)、準備前の代替表示(局所海面・低分割の球)を BRG が描き続けていること(GameObject ごと隠しても同じ)。
  - PlanetSurface の `ProceduralSurface.shader` も同じ構造だが、変更しない方針なので直していない。島の塔など Radial Lit の構造物にも数画素の穴が残る(S1 で 10 画素)。
- **水平線の帯の点(解決済み、2026-09-26)**: 穴を直した後も、海の水平線の直下(W1 で 2.6〜18 km、約 10 行)に灰色の点が同じ並びで残った。点は遠方の外洋に誤って出た汀線・礁の泡だった。島の高さテクスチャを遠方の大きな微分で読むと粗い mip の平均水深が寄せ波の範囲(-0.7〜0 m)に入り、泡の粒(0.4〜1.4 m のノイズ)が km 間隔の画素でばらついた。泡の画素は空の映り込みを持たず、雲の影で暗くなるので、明るい霞の中の灰色の点に見えた。修正は、泡の粒を画素の大きさ(`island.footprint`)に応じて平均へ寄せ、画素が泡の帯(数十 m 幅)より大きい遠方(20〜80 m)では汀線・礁の泡を消すこと(`E2ShoreFoam`)。
  - 切り分け: 大気の合成の距離・空の判定は帯の中でも滑らかで、フロクセルを切っても点は残った(`e2-atmdebug=2/3/9`)。空の映り込みを外すと暗い点は消え、雲の影を外してもほぼ消えた。点の画素は映り込みが 0 で、陸ではなく泡が出ていた。雲の影を遠方で平均へ寄せる変更と、視線方向を画素ごとに復元する変更はどちらも効かず、取り消した。

- **低高度の巨大な面・画面の跳び(解決済み、2026-09-25、bd129360)**: 低高度で空や島を覆う巨大な面や縦縞の壁が出て、BRG の作り直しのたびに形が変わり、宇宙ではカメラが止まっていても世界が跳んで見えた。原因は Scene BRG の描画束のキーで、Mesh/Material の EntityId を `raw ^ (raw >> 32)` で 32 bit に畳んだ値を使うため、別の Mesh が構造的に同じキーになる(上位は 0x100 刻みの値、下位は番号)。`RadialSceneBatchBackend.CreateBatchArrays` は同じキーの参照を1つの描画束へまとめ、先頭の参照の Mesh で束全体を描いていた。地球 LOD では 2794 個の Mesh のうち 684 個がキーを共有し、4427 常駐のうち 351 個が別パッチの Mesh(最大 2000 km 級)で描かれていた。どれが先頭になるかは並べ替えで決まるので、作り直しのたびに絵が変わった。修正は同じキーの範囲を実際の Mesh/Material 参照ごとの描画束へ分けること(衝突のない範囲は従来どおり1つの束)。回帰テストは `RadialSceneBatchCoreTests.BatchArrays_同じキーでも別Meshは別の描画束になる`(修正前に失敗、修正後に成功)。修正後は S1(作り直し3回)・C1・W1・S3・S8 で、別 Mesh で描かれる常駐が 0 件になり、崩れは出ない。
  - 切り分けで否定した仮説(再調査不要): 通常描画経路への漏れ、作り直し時の精度保証なし判定、CPU/GPU の常駐データ・カメラ相対位置の誤り、カメラ slot の取り違え、Scene View との状態の混線(Game View だけでも再現)、粗いパッチの写像による折り返し(L1〜L13 を隠しても壁は残り、原因は描画束の取り違え)。
- 地球表面の旧 LOD(`PlanetSurfaceLod`)の表示パッチ上限・事前構築に関する項は、2026-10-15 の削除(地球も VG へ移行)で無効になったため除いた。
- **冒頭で地上ステーションが海の上に浮き、島がずれて見える(解決済み、2026-09-25)**: Play 開始直後は地球表面 LOD の細分化が追いつかず、冒頭の降下中も粗いパッチのまま描かれていた(予算 2 ms では Play 開始から 3.2 秒で level 1/16、7.3 秒で 2/19)。同じ時刻でも LOD が収束した後は正しく島のパッドに乗る。修正は、再生開始(Play 開始、最初から再生、区間の選択)の前に演出を 0 秒で止め、カメラに近い天体の表面 LOD が落ち着くまで待つこと(`EarthToMoonDirector` の待機。要求階層に達して作業が止まるか、要求階層まで 4 段以内に細分化するか、1段以上細分化したうえで葉の数が 2 秒変わらなければ再生を始める。上限 30 秒。完全な収束は待たない: 高度 3 km では細分化が表示パッチの上限近くまで続き、待機が上限まで延びて再生開始後の描画も重くなった)。待機中は画面を覆って「準備中」を出し、地球の更新予算を 40 ms に上げ、共有 core の `PlanetSurfaceLod.FastRefinement`(opt-in、既定 false)で補間なしに同じフレームで分割を重ねる(通常は分割1回ごとに補間時間 0.12 秒と子4枚の1フレーム1枚の公開を待つため、予算を上げても1回約 0.23 秒かかった)。Editor(約 25 FPS)で待機は約 7 秒(level 12/16、葉 267 枚)、再生開始後はパッドに正しく乗り、描画は 25〜27 FPS。
- **生成メッシュの GPU バッファが古いまま描かれる(解決済み、2026-09-25)**: build でメッシュの形を変えても、同じ Editor セッションでは古い形の部品が別の場所に描かれた(塔のフィンが搭乗路と冒頭の降下経路をふさぎ、搭乗路の途中で画面が近接面に埋まり、芯の入口の面に斜材が見えた)。Play の入り直しや資産の再インポートでは直らず、光線判定(`walk-ray`/`walk-look`)とテストは CPU 側のデータを見るので「開いている」と答えた。原因は `SaveAsset` が既存のメッシュ資産へ `EditorUtility.CopySerialized` で写していたことで、CPU 側のデータとファイルは更新されるが、読み込み済みの Mesh の GPU の頂点・索引バッファは送り直されない。部品の頂点数が規則的なので、新しい索引と古い頂点の組み合わせは崩れた形ではなく、部品がずれたもっともらしい形になった。修正は、メッシュだけ Mesh の API で写して送り直させること(`EarthToMoonSceneBuilder.CopyMesh`)。回帰テストは `EarthToMoonSceneBuilderTests.SaveAsset`(GPU の頂点バッファを読み戻して比べる。修正前に失敗、修正後に成功)。切り分けは段階 Scene E00(ステーションとカメラと太陽だけ)で、通常 Renderer にして塔のモジュールを隠すと消えること、CPU のデータから送り直すと正しい形になることで確定した。旧 Earth to Moon の builder にも同じ保存方法がある(変更しない)。
- **BRG の Fatal Fault(解決済み、2026-09-25)**: 静止軌道へシークすると LOD がパッチを大量に統合・破棄し、BRG が "Logical resident Renderer was destroyed after registration" で停止していた。原因は、登録解除(`RadialBatchRendererRegistry.Unregister`)が BRG の次の `Tick` まで保留される一方で、同じフレームのうちに `Destroy` された Renderer を、カメラ描画前の常駐データ更新(`UpdateResidents`)が参照したこと。共有 core の `PlanetSurfaceLod.DeferRendererDestruction`(opt-in、既定 false で Earth to Moon は従来どおり)で、登録解除したパッチの破棄を 30 フレーム遅らせ(その間は Renderer を無効化。3 フレームでは地球付近から月面へ移ったときに残った)、EarthToMoon の地球と月で有効にした。修正後は往復シークと月面への移動でも Fatal Fault は 0 件で、BRG の故障からの作り直し(`BackendUnavailable`)も起きない。BRG 側でも、保留中の削除を常駐データ更新の前に処理するのが本来の修正と考えられる。月面の空に出ていた面は、上の描画束の取り違えが原因だった。

## 未決定事項

- Windows 版の初回起動だけ、月への接近(300〜330 秒)で 1.8 秒止まった。exe を新しい場所へ複製しても再現しないので、原因を切り分けられていない。再現できたら、準備中の幕の間に GraphicsStateCollection でパイプラインを温めるか、月の資産を先に読み込む。
- PlanetSurface の EditMode テスト(`Omni.PlanetSurface.Tests`)を複製のバッチ実行で回すと 151 件中 146 件が成功し、5 件が失敗した(2026-09-25)。1 件は複製に `ExternalData` を写していないため。残り 4 件(`SurfaceMorphGpuTests` のシェーダーのパス数、`SurfaceRuntimeMaterialTests`)は、他セッションの作業中の `LitForwardPass.hlsl` を HEAD に戻しても失敗し、EarthToMoon の変更(PlanetSurface は C# の opt-in だけで、シェーダーは変えていない)とは関係しないと判断した。通常の Editor での最後の成功は 2026-09-15。通常の Editor で確かめる。

- 地上ステーションの建物内部の照明は APV のベイクで表す(開発中は不要。後で行う)。EarthToMoon 専用の URP 資産(Light Probe System=APV)へ Scene 単位で切り替え、製品の PC_High(Light Probe Groups、公式デモの移行確認用)は変えない。施設は局所座標(原点付近)で焼き、実行時は worldOffset で配置する(6371 km の絶対座標で焼くと float 精度で崩れる)。
- 海の頂点変位(波の形状)と水中の海底の見え方は再検討する。体積雲は既定で有効にした(大気の節)。層の中から見たときの水平線近くの縞がわずかに残る。
