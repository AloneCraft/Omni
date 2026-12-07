# Solar System デモ設計

## 範囲

Solar System は、太陽・8 惑星・月と 19 の衛星・準惑星 3 つ(ケレス、冥王星、冥王星の衛星カロン)(計 32 天体)・土星の環を**実寸**(距離も半径も実測値)で置き、実際の日時の配置から軌道運動させるデモである。Scene は `Assets/Omni/Demos/SolarSystem/SolarSystem.unity`。球形天体の遠景は球体を使い、地表対応の天体は接近すると地形へ切り替える。Phobos・Deimos・Mimasは実形状メッシュを使い、同じ三角形から接地を求める。地表の供給元と受入範囲は `SolarSystemSurfaceCoverage.md` を参照する。天体とカメラの位置は Logical(`Omni.Logical.Scalar`、メートル)が正本で、Radial 表示で巨大な距離を描く。Scene、Runtime/Editor asmdef、テストが現在の実装状態の根拠であり、本書は構造と運用上の制約だけを記載する。

2026-09-26 のユーザー判断で、製品デモとして並存させる(`OmniProductDemo.SolarSystemScenePath`)。Build Settings には登録しない(先頭は Earth to Moon のまま)。表示は日本語と英語(OS の言語、`solar-lang=ja|en` で上書き)。

## 構成

- asmdef は 3 つ。`Omni.SolarSystem.Ephemeris`(`Runtime/Ephemeris`、`noEngineReferences`、倍精度の暦だけ)、`Omni.SolarSystem.Runtime`(`Runtime`)、`Omni.SolarSystem.Editor`(`Editor`)。テストは `Assets/Omni/Development/Tests/EditMode/SolarSystem`(`Omni.SolarSystem.Tests`)。
- Scene は `SolarSystemSceneBuilder.Build()` が役割 ID(`SolarSystemGeneratedRole`)ごとの差分で生成・更新する(GUID を保つ。MenuItem は持たない)。`LogicalWorld`(Logical Transform、原点 = 太陽中心)の直下に 32 天体と `Main Camera`、土星の子に環(Unity Transform の葉)。ルートに `SolarSystem Director`、`SolarSystem Shading`(照明と影の入力)、`SolarSystem HUD`、`Post Process`(Directional Light は使わない)。生成時の天体姿勢は 2026-09-26 00:00 UTC の暦で、Play 開始時に天体を起動時刻へ置き直す。通常起動では太陽から開始する。
- 1 フレームの処理は `SolarSystemDirector.Update`(実行順 −100)が一括で行う: 時計 → 暦 → 天体の Logical 位置と姿勢の書き込み → カメラ → 照明の対象(見かけ最大の天体、露出用)。その後に `SolarSystemShading`(実行順 −90、ExecuteAlways)が天体ごとの太陽方向・放射照度・掩蔽体を shader の global 配列へ書く。ラベルは HUD の `LateUpdate`。
- Logical と倍精度の変換は `SolarSystemScalarConversion`(`EarthToMoonScalarConversion` と同じ規約を小数ビット数で一般化し、回転成分は float を経由せず小数 126 bit へ丸める)。内部実装との一致をテストで固定する。

- Play停止中のGame Viewは既存のHUDとカタログで天体を表示し、表示区分を選択できる。選択時にカメラが夜側にある場合は太陽方向の成分を反転して昼側を見せ、その後の周回・ズームは手動で調整できる。編集時の選択や視点はPlay開始時の天体を変更しない。表示設定と大きさ比較は一時プレビューとし、比較は保存・Play開始・Scene終了時に天体とカメラの元の姿勢を戻す。比較中は天体を同じ向き・強さで照らし、終了後は通常の太陽光へ戻す。

- HUDはPanelRendererのUIリロード通知でコードから構築する。SolarSystemPanelを使用し、ルート交換時はHUDとカタログのViewを再接続する。無効化時はイベントと入力抑止を解除する。既存SceneのHUD単独移行は`migrate-hud-panel-renderer`、通常のScene生成も同じ移行処理を使用する。共通カタログUIはSceneBuilderが既存HUD上のSolarCatalogRuntimeHostへ配線する。プログラムの選択同期だけでは移動しない。天体ボタンの確定は全体表示と地表・安全な近景を切り替える（操作の正本はSolarSystemScalableExploration）。通常の接近は8秒、降下は14秒（地形の準備待ちの間は進みが止まる。別扱い）。Runtimeの土星近景は環面へ接近し、粒のそばを約30 m/秒で通過してから雲頂外の安全高度へ向かう30秒の経路。輪の近くでは自由飛行も減速し、輪の回転に追随する。近接するGame cameraには環面付近の手続き氷岩を表示する。描画品質・Scene View・Playerの受入は別途確認する。通常起動は太陽から始め、明示preset/tour起動は従来の操作として適用する。

## データと出典

- 天体画像は NASA・USGS・ESA の資料を加工する。取得元・利用条件・帰属・sha256 は `ExternalData/SolarSystem/sources.json`、加工条件は `derived.manifest.json` に記録する。原本は `ExternalData/SolarSystem/Originals/`(Git 管理外)。全天体共通の正距円筒(画素中心、u=0.5 が経度 0、東へ u が増える、上が北)へ変換する。
- **配布条件**: OMEGA を維持し、デモと派生データは非営利限定で配布する(2026-10-25 のユーザー判断)。[ESA Space Science Archives Terms](https://www.cosmos.esa.int/web/esdc/terms-and-conditions) と [CC BY-NC 3.0 IGO](https://creativecommons.org/licenses/by-nc/3.0/igo/) に従い、出典・改変表示・ライセンスリンクを保持する。商用利用前は ESA (data.licences@esa.int) の承認が必要。デモ ZIP の `LICENSE.md` は専用の `Packaging/DEMO-LICENSE.md`、`CORE-LICENSE.md` と同梱 Core は従来の商用ライセンスを維持する。Core・Samples の商用利用権と、第三者素材の元のライセンスによる独立した権利は変更しない。

| 天体 | 現在の元データ | 加工 |
| --- | --- | --- |
| 地球 | EarthToMoon の昼・夜・陸海・雲の画像を参照で共用 | 取り込み設定は維持。霞は shader で足す |
| 月 | NASA/GSFC/ASU、SVS 4720、Hapke 正規化 LROC | 球は 8192 px、地表色は 16-bit sRGB 16k から生成 |
| 水星 | USGS MESSENGER 全球カラーモザイク v3 の 750 nm、`mercury-usgs-messenger-colour665` | 線形 I/F から灰褐色へ表示変換。PIA15063・形態用 250 m・LOI は現行色の原本ではない |
| 金星 | USGS Magellan Fresnel 反射率 4641 m | 最初の列 −180°、反射率 = DN × 0.005 − 0.005、DN=0 は欠測。緯度の中央値を補正し欠測を埋める。可視光画像ではない |
| 火星 | ESA Mars Express OMEGA 1.08 µm | 観測帯の縞を減らし、反射率から表示用の色相を作る。Viking 彩色・VTAD は現行色の原本ではない。CC BY-NC 3.0 IGO |
| タイタン | NASA/JPL-Caltech/Univ. Arizona、Cassini ISS PIA22770、938 nm 正規アルベド | 最初の列 0°から共通の経度規約へ巻き、表示用の色に変換 |
| 木星 | NASA/JPL/Space Science Institute、Cassini PIA07782 | 両端を含む格子を画素中心の 4096×2048 へ |
| 太陽・土星と環・天王星・海王星 | NASA VTAD 3D モデルの内蔵画像 | モデル UV から再投影 |
| 衛星・ケレス・冥王星・カロン | USGS 探査機モザイク、一部 VTAD、冥王星・カロンの New Horizons Bond アルベド | 陰影除去は下記の 14 天体。Bond は撮影域の低周波の基準。未撮影域は推定 |

- VTAD の立方体アトラスはモデル系統で写像が違う。太陽・土星はメッシュ UV に焼かれた画像を光線とメッシュの交点で再投影する(`Tools/SolarSystemReprojection.py`)。天王星・海王星は内蔵の正距円筒を使用する。環は土星モデルのストリップ(4096×16、u=半径、内縁 1.232・外縁 2.331 赤道半径)。
- 再投影器の合成自己テスト、木星の Cassini 図・旧火星の Viking 図との相関検査は、初期生成経路の検査であり、現行 OMEGA/Fresnel の検証済み証拠にはしない。
- **生成元の扱い**: 以前のテクスチャは git 履歴から取得する。記録中の `PrepareSolarSystemBestMaps.py` は現存せず、これを再現手順にはしない。現行の水星・火星は `PrepareSolarSystemAlbedoGlobes.py`、タイタン・金星は `PrepareSolarSystemShadingFreeGlobes.py`、陰影除去は `PrepareSolarSystemDeshadedGlobes.py`。Tools はローカル専用で新規 clone に含まれない。
- 暦と自転の表は `Tools/GenerateSolarSystemModelData.py` が一次資料から生成する(`Runtime/Ephemeris/*.g.cs`、手で編集しない): JPL「Approximate Positions of the Major Planets」の Table 1(`https://ssd.jpl.nasa.gov/planets/approx_pos.html`、`txt/p_elem_t1.txt` は 404)、NAIF `pck00011.tpc`(IAU WGCCRE 2015)。月は JPL Horizons の地心ベクトル(1800〜2050 年、6 時間刻み)へ当てはめた三角級数で、`Tools/FitSolarSystemMoonSeries.py` が `MoonSeriesTable.g.cs` を生成する(入力は `ExternalData/SolarSystem/Originals/Horizons/` にキャッシュ、Git 管理外)。
- テストの正解値は `Tools/Get-SolarSystemHorizonsReference.py` で JPL Horizons API から取り、`Data/horizons-reference.json` に固定する(日心・地心の J2000 黄道ベクトル 450 件、太陽直下点 27 件)。

## 時刻

- 時計の正本は J2000.0 TT からの経過時間を Q63.64 秒で持つ `Omni.Units.Duration`(`SolarSystemClock`)。毎フレーム「実時間の差分 × 時間倍率」を固定小数点で足す。倍率は停止と ±{1 秒/秒, 1 日/時(24 倍), 1 分, 1 時間, 1 日, 1 週, 1 月, 1 年}/秒。既定は 24 倍(2026-09-27 のユーザー判断: 地球が実時間の 1 時間で 1 回自転する速さ。他の天体は実際の周期の比で回り、公転も 24 倍)。
- UTC と TT は IERS の閏秒表で変換する(TT−UTC = 69.184 s、2017 年以降)。1972 年より前は 42.184 s に固定し、TDB と TT は同一視する(どちらも暦モデルの誤差より十分小さい)。
- デモ全体の有効範囲は 1900〜2050 年(`SolarTime.ValidFromUtc/ValidToUtc`。惑星の Standish Table 1 と月の級数は 1800〜2050 年、衛星の暦が 1900〜2050 年なので全天体に共通する範囲)。範囲を出たら端で止め、HUD に表示する(Fail Closed)。範囲の内側へ向かう操作でだけ再開できる。
- 起動時刻は現在の UTC。起動引数・URL クエリ `solar-epoch=<ISO 8601>`、`solar-timescale=<倍率>`、Scene の上書き値で固定できる(受入は固定時刻・倍率 0)。

## 暦

- 惑星は Standish Table 1(J2000 の平均黄道・春分点)を Kepler 方程式(Newton 法、|ΔE| < 1e-14、16 回で収束しなければ例外)で解く。地球 = 地球月系の重心 − 月の地心ベクトル × μ(μ は共有カタログの地球と月の質量から)。月は日付の平均黄道の黄経・黄緯・距離を Delaunay 引数(D, M, M', F)の三角級数(黄経 100 項・黄緯 50 項・距離 60 項、`MoonSeriesTable`)で求め、歳差回転(Meeus 第21章、`Precession`)で J2000 黄道へ戻す。軌道線は位置と速度(級数の中心差分)から求めた接触楕円(`OrbitEllipse.FromState`)。Logical では地球の位置に地心ベクトルを足して置く(地球と月の相対位置が巨大な日心座標の丸めを受けない)。
- 倍精度の刻みは 30 AU で約 1 mm、1 AU で 30 µm で、暦モデルの誤差より 9〜12 桁小さい。評価の直後に Logical へ移し、カメラと天体の差は Logical で引いてから倍精度にする。
- Horizons との差(2026-09-26 の実測、1850〜2050 年と 2016〜2026 年の月次): 水星 11.7″/3,095 km、金星 18.3″/9,691 km、地球 21.5″/15,486 km、火星 66.6″/70,717 km、木星 309″/1,149,805 km、土星 610″/4,395,661 km、天王星 103″/1,388,879 km、海王星 45″/1,099,284 km、月 13.1″/23.9 km(三角級数、2016〜2026 年の月次 132 件。当てはめに使っていない時刻での最大は経度 17.6″・緯度 16.6″・距離 9.5 km で、生成時のゲートは 60″/50 km)。テストの閾値はこの最大値の約 1.3 倍で、公称誤差は JPL の記載を参照。
- 衛星 19 個(`SolarBody` の 10〜28。火星 2、木星 4、土星 7、天王星 5、海王星 1。月は上の三角級数)の惑星中心位置は `SatelliteEphemeris`(`SatelliteElementsTable.g.cs`、`Tools/FitSolarSystemSatelliteElements.py` が Horizons の惑星中心ベクトルへ当てて生成)。基準面は JPL 衛星平均要素の Laplace 面の極(天王星は自転軸)を当てはめで微調整した面で、窓の中心を 4 年間隔(1900〜2052 年)に置き、幅 8 年の窓ごとに a・e・i 一定、近点黄経と昇交点黄経が一定の速さで歳差し、平均経度が 2 次で進む楕円を最小二乗で当てはめて、隣り合う 2 窓の位置を Hann 窓の重みで混ぜる(連続)。全期間 1 本の式では、共鳴する系(Mimas–Tethys の秤動、Enceladus–Dione、ガリレオ衛星)で数千〜数万 km 外れたため区間ごとにした。範囲は 1900〜2050 年(Horizons は 1800 年や 2200 年まで持つ衛星もあるが、Triton が 1800-01-02 から)。JPL 平均要素の周期 P は衛星ごとに近点月と恒星月が混在していて使えず、歳差の初期値は距離 r と面外成分 z のスペクトルから推定する。
- 衛星の暦には、窓ごとの歳差楕円に**摂動項**を足してある: 同じ惑星系の衛星の平均経度と、太陽の見かけの平均経度(惑星の日心平均経度、Standish の表)の整数係数の組合せ ψ = c₀·λ_自身 + Σ c·λ_相手を引数とし、軌道方向・動径方向へ sin/cos を足す(窓ごとに係数が違う、1 衛星あたり最大 6 項)。引数は全窓の残差から貪欲法で選び(残差の二乗和を全体の 2% 以上減らす項だけ)、係数は基本パラメータと同時に当てはめる。Ganymede では Io・Europa・Callisto との組合せ(Laplace 共鳴の会合項)が選ばれ、rms が 1,084 km から 96 km になった。
- 衛星の誤差(Horizons の独立した 24 時点、1903〜2049 年、最大値、2026-10-02): Phobos 3.3 km、Deimos 17 km、Io 69 km、Europa 416 km、Ganymede 175 km、Callisto 290 km、Mimas 298 km、Enceladus 916 km、Tethys 55 km、Dione 182 km、Rhea 55 km、Titan 121 km、Iapetus 2,314 km、Miranda 89 km、Ariel 64 km、Umbriel 123 km、Titania 116 km、Oberon 171 km、Triton 0.2 km。摂動項の導入前(最大値): Europa 1,289 km、Ganymede 1,422 km、Enceladus 1,038 km、Iapetus 1,570 km、Oberon 1,043 km、Titania 848 km、Miranda 632 km、Mimas 641 km。Enceladus(惑星系の半径 252 km に対し約 3.6 倍)と Iapetus は、項数を 9・閾値 0.4% まで緩めても改善が小さく(Enceladus 453→447 km)、同じ形の項では頭打ち。改善するなら、近点・昇交点の経度を含む引数(共鳴の秤動)を候補へ加える。
- GM は NAIF `gm_de440.tpc`(`BodyGmTable.g.cs`、`BodyGm`)。衛星の接触楕円の中心天体の GM は親の惑星と衛星の GM の和。

- 直径・質量・環の寸法の正本は共有カタログ(`CelestialCatalogRuntime`、`SaturnRingSnapshotProvider`)で、時間で変わる近似モデル(Standish、月、IAU の自転)は出典付きのデモ内生成データとする。カタログのスキーマは拡張しない。形は IAU の三軸半径で、体積平均直径はカタログと 0.1% 以内(検査で確認)。

## 自転と座標

- 姿勢は IAU WGCCRE 2015 の自転モデルを周期項まで評価する(周期項を省くと火星の極で 1.6°、月の自転角で 3.6° ずれる)。天体固定座標から J2000 黄道へ R = Rx(−ε)·Rz(α₀+90°)·Rx(90°−δ₀)·Rz(W)、ε = 84381.448″。
- Unity 座標は黄道の y と z を入れ替えたもの(X = 春分点、Y = 黄道北、Z = 黄経 90°)。天体の Mesh ローカルは天体固定座標の y と z を入れ替えたもの(X = 本初子午線、Y = 北極、Z = 東経 90°)で、回転は入れ替えで挟む(行列式 +1 の真の回転)。LocalScale = (2a, 2c, 2b)。
- Horizons の太陽直下点との差は全天体で経度 0.2° 以内・緯度 0.06° 以内(光行時間込み)。地球は IAU の簡易モデル(W を TDB で評価)で約 0.13° の差がある。

## 描画

- 球は共有の 1 メッシュ(512×256 分割、UInt32 索引、`SolarSystemMeshBuilder`)。巨大な球の角張り(`DevelopmentDocs/UserBugHunt.md` の既知の限界)は、この分割数と下記のカメラ設定では出ない: 満ちた円板の輪郭と暦の楕円体の差は、木星と太陽の高度 3〜0.02 赤道半径で最大 1.3 px(画素の量子化と同程度、2026-09-26、`sweep:`)。
- 材質は `Shaders/SolarBodyLit.shader`(不透明、keyword なし)と `Shaders/SolarRing.shader`(環、半透明)で、パス構造・Radial 契約・BRG の約束は EarthToMoon の `LunarSurfaceLit` と同じ(全パスで `UnityPerMaterial` を同一にし、頂点関数は 1 引数)。深度を書くパス(ForwardLit・DepthOnly・DepthNormals)は Core の `RadialInject.hlsl` の `precise` な共通関数（`Common/SolarDepthInvariance.hlsl` は旧APIの互換委譲）でクリップ座標と `SV_Depth` を一致させ、Picking と SceneSelection は製品の `RadialPickingPass.hlsl` を使う。材質の種類は `_SolarBody.y`: 0 拡散面、1 太陽(発光と周縁減光)、2 地球(昼夜、街明かり、陸海の反射差、雲、霞、縁の青い輝き)、環は `SolarRing`。材質に置くのは `_SolarBody`(添字と種類)、`_SolarRadii`(Mesh ローカル軸ごとの半径)、`_SolarEarth` など定数だけ。
- ポストエフェクトは Main Camera だけで、Scene の Volume が ACES と Bloom(しきい値 1、強度 0.35)を掛ける。背景は実在の恒星を画面の 1 画素の点で描くスカイボックス(デモ共通の `Demos/Shared/Sky/Shaders/SolarSky.shader`、材質 `Demos/Shared/Sky/Materials/SolarSky.mat`。作る道具は SolarSystem の `SolarSkyAuthoring`)。星は CosmicScale の階層デモと同じ BSC5(肉眼で見える約 9,100 個、`Demos/Shared/Sky/Data/HierarchyStars.bytes`)で、方向は J2000 の黄道座標(Y = 黄道北、X = 春分点。天体の暦と同じ軸)。最寄りの恒星でも約 27 万 AU 先なので無限遠として扱い、視点を動かしても星は動かず、カメラの向きを変えたときだけ画面上で動く。方向と明るさ・色の表(`Data/SolarSkyCells.asset`、`SolarSkyStars.asset`。計算で作るデータなので、NASA の写真だけを置く `Textures/` とは分けている)は `SolarSkyAuthoring` が作り(`sky-build` コマンド、Scene の build でも作る)、表の作り方と HLSL の引き方が一致することは `SolarSkyTests` が実際に描いて確かめる。天の川の淡い光は描かない(星の点だけ)。

## 照明

- URP の主光源・Directional Light は使わない。`SolarSystemShading`(`SolarShadingModel` の純計算)が毎フレーム 1 回、受光天体ごとに「太陽方向(天体固定座標=Mesh ローカル)、放射照度、太陽の角半径、掩蔽体(最大 4、受光天体中心からの Mesh ローカル座標とメートルの半径)」を global 配列(`_SolarSun`、`_SolarSunWorld`、`_SolarOcc`、添字は `SolarBody`)へ入れ、`SolarBodyLit` が画素ごとに受光天体の天体固定座標(メートル)で計算する。画素の位置は `OmniRadialDepthPosition` の同次座標から復元した単位球の object 座標を直径(2a, 2c, 2b)でスケールしたもの。
- 太陽円板の可視率は、円板の重なり面積(角半径 r₁ の太陽円板のうち、角半径 r₂ の掩蔽体に隠されない割合)。分離なら 1、掩蔽体が太陽を覆えば 0(皆既)、小さければ金環、重なりの途中は半影。複数の掩蔽体は積で合成する。CPU の参照実装は `SolarShadingModel.DiscVisibleFraction`、HLSL は `SolarDiscVisibleFraction`(同じ式)。2027-08-02 の皆既日食(地表に本影と広い半影)と 2028-12-31 の皆既月食(月が地球の本影の中)を暦から再現するテストで固定している。
- 強さは既存の圧縮した逆二乗 I = I₁AU·(1AU/d)^(2(1−c))、I₁AU = 2、c = 0.75(`SolarSystemLighting.IntensityFor`、海王星で地球の約 0.18 倍)。拡散光は albedo × I × max(N·L, 0) × 可視率 + 弱い環境光。`SolarSystemLighting` は照明の対象(見かけが最大の天体、露出と状態表示用)の選択に残す。
- 環は近景のVG実メッシュ、中景の球面法線を復元する2D粒、遠景の `SolarRing` で構成する。同じ固定fieldの断面積と半径をmipへ集約し、共通の球面反射・透過を評価する。土星(回転楕円体)の本影は維持する。自由飛行、Game View編集、Scene Viewは専用Travel状態に依存しない。生成・境界・検証は `SaturnRingDistanceRendering.md` を参照する。
- 土星本体への環の影: `SolarBodyLit` が、太陽へ向かう光線が環の面(Mesh ローカルの Y=0)を横切る位置を環の内縁 0・外縁 1 の座標にし(`SolarRingCoordinate`、CPU は `SolarShadingModel.RingCoordinate`)、環の画像(`_RingMap`、`SaturnRing.png` のアルファ)の不透明度だけ太陽光を弱める。土星の材質の `_SolarRing`(x=内縁、y=外縁、z=1)がこの影を有効にする。
- 皆既月食の赤銅色: 月(`_SolarBody.z=1`)は、掩蔽体(地球)の円板の縁の近くから本影の中心へ向かって弱まる屈折光(重み 0.25〜1、`SolarRefractedWeight`)を、太陽が見えるときの 4%(`SOLAR_REFRACTED_BRIGHTNESS`)で、赤い色(1.0, 0.30, 0.08)で足す。本影を 2% 広げる近似ではなく、地球の円板の縁の大気を通った光を重みで表す(皆既中の月は直接光の約 1%、露出の計算にも入る `EffectiveSunFraction`)。
- 影の検証(2026-10-02): global の `_SolarShadowsOff`(検証用、既定 0)を 1 にすると掩蔽・環の影・土星の本影・屈折光が切れる。影ありと影なしの同じ画面の画素ごとの輝度比(アルベド・雲・模様に依らない)を、暦から CPU で求めた予測 (I·c·f + 周囲光)/(I·c + 周囲光) と比べる(`SolarSystemShadowCheck`)。受入ショット E1(2027-08-02 10:07 UTC の皆既日食の最大、地球)、E2(2028-12-31 16:52 の皆既月食の最大、月、赤み)、E3(2026-10-03 21:22 のイオの影、木星)、R2(環が開いた 2017-10-15 の土星の南半球への環の影)が、予測との一致 97% 以上・影の中の画素 150 以上を要求する。時刻は `python Tools/Invoke-SolarSystemOfflineEphemeris.py events` が暦から求める(食の軸と地球・月の中心の距離の極小、衛星の影が木星の中心近くを通る時刻)。Editor の `shot:E1` で一致は 1.000(E1 の影の中 4.3 万画素、R2 は 6.8 千画素)。

## カメラと操作

- 連続探索と着陸では、実Game Cameraの有効な描画cutをNavigationReady、全生成仕事の完了をSettledとして分け、次LODの生成待ちだけでカメラを加減速させない。詳細は [SolarSystemContinuousExploration.md](SolarSystemContinuousExploration.md)。
- HUDは固定ピクセル方式とし、日時・時間操作を左下、技術情報・計測・大きさ比較・8惑星ツアーを右下へ配置する。幅不足時は各操作列を横スクロールする。右上の「表示」「操作」「about」はそれぞれ独立したパネルを開き、Esc・背景クリックで閉じる。操作ガイドと出典は各パネル内で確認する。
- 8惑星ツアーのボタンは開始時に操作・説明、ラベル、軌道線、計測線を一時的に隠す。キー押下またはクリックで表示を戻してもツアーは続き、復帰入力は解放まで他の操作へ渡さない。表示後の停止ボタン、完了または失敗で終了する。Hとラベル・軌道線の設定は保持する。

- `RadialCamera` は製品の写像（Smooth Log、S = 1。線形域は無い）で、論理 near 3 cm(M = 10)、far は `Scalar.MaxValue`(太陽系全体)。透視投影、FOV 50°。
- 自由飛行(WASD/QE、右ドラッグで視点、ヨー軸は黄道北、ホイールで速度係数 ×1.65、Shift ×8)。速度は最寄りの天体の表面までの高度 × 係数(既定 0.5)。数字キー 1〜8(水星〜海王星)・9(月)・0(太陽)で 2.5 秒かけて移動し(距離は対数、方向は球面線形で天体に対して補間)、到着後は追従する。到着位置は赤道半径の 4 倍(土星は 7 倍)、昼側を位相角 25°・黄道から 10° 上で見る。Esc で自由飛行へ戻る。Shift+0 は太陽全体、Shift+1〜8 はその惑星の軌道全体(遠日点距離 a(1+e) の円)が画面に収まる遠景へ同じ補間で移動し、到着後は太陽を追従する(HUD の Overview の行も同じ)。遠景は黄道から 55° 上、方位は今のカメラの方位を保ち、縦横の狭い方の半画角に 1.15 倍の余白で収める。実寸なので遠景では惑星は画素未満になり、点のマーカーとラベルで位置を示す。
- 軌道線(既定で表示、O キーと HUD の「Orbit lines」で切り替え): 各天体の現在の要素で固定した楕円(惑星は日心で地球は地球月系の重心の軌道、月は地心)を `SolarSystemEphemeris.Orbit` から取り、ラベルと同じく中心天体とカメラの差を Logical で求めてから倍精度で点を足して透視投影し、UI Toolkit の Painter2D で HUD の下層に描く(`SolarSystemOrbitProjection`)。天体の位置は楕円の現在の離心近点角の点と一致する(同じ要素・同じ式、テストで固定)。点は 1 周 360 等分に加え、現在位置の前後で刻みを半分ずつ 44 段細かくする(等分だけでは地球の軌道の弦が地球半径より大きく外れる)。カメラの後ろは近接面で切り、手前の天体の円板に隠れる点で線を切る。3D の線を使わないのは、天文単位の座標を float の頂点にできず、Radial の描画経路に線の検証がないため。黄道面の近くから見ると、他の惑星の軌道は画面を横切る線として見える。
- 追従は並進だけ(慣性系)で、カメラ = 天体の Logical 位置 + オフセットを Logical で足すので、時間倍率が高く天体が高速に動いても天体に対して揺れない。
- 全天体について中心から赤道半径 × 1.02 より内側へ入らない。追従していない状態で天体が近づくと押し出される。
- 3D画面上の天体を直接操作する場合（カタログの天体ボタンとは別）: 左クリックで天体を選択(情報パネルが開く)、選択中の天体のクリック・ダブルクリック・F でその天体へ移動して追従、空クリックで選択を解除。左ドラッグ(6 画素以上動かす)で選択中の天体のまわりを現在位置から周回し(黄道北まわりのヨーとカメラの右軸まわりのピッチ、極の 1° 以内へは入らない)、ホイールは追従中は天体との距離(1 段あたり 1.2 倍、表面には入らない)、自由飛行中は移動速度の係数。右ドラッグは見回し(位置は変えない)、右クリックも選択。Tab / Shift+Tab は選択中(無ければ追従中)の惑星系の衛星を順に選んで移動(衛星の無い天体は木星系)、Home は太陽、Esc は選択があれば選択だけを外し無ければ追従を解除、H は UI を隠す、F3 は技術情報オーバーレイ、M は音楽のミュート、`,` `.` は時間倍率、`/` 逆行、UIへキーボード入力中でないときのSpaceは時間の停止・再開、Backspace 現在時刻、L ラベル、O 軌道線、数字キー 1〜8 惑星・9 月・0 太陽(選択も変わる)。選択は `SolarSystemPicking`(天体の中心の画面位置を中心に、見かけの半径(最小 14 画素)の円板の内側、重なれば手前、UI がポインタを覆っているときや画面の外は Unavailable で空クリック Miss と区別)。入力の読み取り中に `JumpTo` すると直後の `Update` が積まれた要求を消すので、ジャンプは入力スナップショットへ入れる。
- 左の共通カタログは一覧と検索を表示し、選択した天体の名前・種別・半径・地形の由来は右隣の詳細パネルに表示する。未選択時は詳細パネルを隠す。天体一覧と詳細は必要に応じて縦スクロールし、ユーザー操作は背景のカメラや天体へ伝播させない。天体名とマーカーは初期非表示とし、有効な投影位置が確定した要素だけを表示する。選択操作の正本は [SolarSystemScalableExploration.md](SolarSystemScalableExploration.md)。
- 言語とフォント: 文言は `SolarSystemStrings`(日英、完全性は `SolarSystemInteractionTests` で検査)を通し、既定は実行環境の言語(Editor は Editor の言語、Player は OS の言語、`OmniL10n.IsJapaneseEnvironment`)、`solar-lang=ja|en`(起動引数・URL クエリ)で上書き。`SolarSystemFonts` は同梱 Noto Sans CJK JP Regular（SIL OFL 1.1、原本とライセンスを保持）から動的SDFを作り、日本語と英語をEditor/Windows/WebGPUで表示する。言語はプルダウンで切り替える。BGM は `Audio/claimed_by_the_void_loop.mp3` をループ再生する。Editor・Windowsでは開始時から再生し、Webではブラウザの自動再生制限により最初のキー・クリック・タッチ入力を待つ。`solar-music=0` で無効。
- 衛星のラベルとマーカーは、親から 28 画素以上離れたとき、または惑星系を選択・追従しているときだけ出し、衛星の軌道線は見かけの半径が 12 画素以上のときだけ描く。

## 暦で確かめる天文現象

- 決まった日時と視点へ飛ぶ「名場面」(と、それを放置中に順に流す自動ツアー `solar-tour=1`)は 2026-11-12 のユーザー判断で取り除いた(見た目で皆既月食が起きないうえ画面がぶれる、木星に落ちるイオの影の位置が分からない、場面として面白くない)。日時の指定は `epoch:`・`solar-epoch=`、視点は天体ボタン・`jump:`・`pose:`・受入ショットで行う。
- `SolarSystemEventTests` が、公表されている天文現象をその時刻の暦と影の計算で確かめる(時刻は `python Tools/Invoke-SolarSystemOfflineEphemeris.py events` が暦から探した値: 食の軸と中心の距離の極小、衛星の影が木星の中心近くを通る時刻、環の傾き B=0 の時刻、木星と土星の角距離の極小、火星の距離の極小、金星と太陽の角距離の極小): 皆既日食(2027-08-02)の最大で地球に太陽円板の可視率 2% 未満の点があり 3 時間前には影が無いこと、皆既月食(2028-12-31)で月が本影に入ること、イオの影(2026-10-03)で木星に可視率 10% 未満の点があること、2025-03-23 の環の傾きが 0.05° 未満(半年後は 1° 超)、木星と土星の角距離 0.09〜0.11°(公表値 0.102°)、火星の距離が公表値 5575.8 万 km の 0.2% 以内(前後 1 か月はもっと遠い)、金星が通過の前後で太陽の円板の内外にあること。これは暦と影の計算の検査で、画面の見え方(月食の色・影の見つけやすさ・ぶれ)は確かめない。

## 計測と大きさ比較

- 計測(HUD の「計測」ボタン、`SolarSystemMeasure`): 続けて 2 つの天体をクリックすると(選択も移動もしない)、中心どうしの距離・表面どうしの距離(赤道半径の球とみなす)・光が中心から中心へ進む時間(距離 / 299,792,458 m/s、ミリ秒〜日)を左上に出し、2 つの表面を結ぶ線を画面に描く。距離は Logical の差を取ってから倍精度にする。線は近接面(1 m)と画面で切り(カメラの後ろの天体でも手前の端点から描ける)、Painter2D で毎フレーム投影し直す。2 つ揃った後のクリックは新しい 1 つ目、同じ天体は 2 つ目に選べない。Esc で終わる。既知の値で確かめる: 月までの光 1.28 秒、近日点(2026-01-04)の太陽〜地球 0.983 au・約 491 秒。
- 大きさ比較(HUD の「大きさ比較」ボタンで 3 つの組を順に切り替え、Esc で戻る、`SolarSystemCompare`): 実寸のまま X 軸に沿って一列に並べる(距離は実際ではない): 太陽と惑星(109 倍の差)、惑星と月(大きさ順)、大きな衛星と水星・地球(大きさ順、ガニメデとタイタンは水星より大きい)。隣との隙間は半径の和の 10% + 最大半径の 3%、土星は環の外縁(2.34 倍)まで幅に数え、カメラは行全体(左右 5% の余白)と最大の天体(下の HUD の分を除いた高さ)が収まる距離に置く。`SolarSystemSimulation.SetDisplayPoses` が暦の位置の代わりに表示用の位置を返し(天体・ラベル・ピッキング・カメラが同じ位置を見る)、組に無い天体はカメラの後ろ(4×10¹³ m)へ置く。照明は暦の太陽方向が意味を持たないので `SolarShadingModel.ComputeUniform` が全天体を手前の左上から同じ強さで照らし、掩蔽体は入れない(日食・環の影は出さない)。時間は止め、開始前のカメラ(`SolarSystemCameraController.Save/Restore`)と停止状態を Esc で戻す。軌道線は隠し、計測は始められない。ジャンプ・天体ボタンでも戻る。
- 検査: `SolarSystemCompareMeasureTests`(距離・光の時間・投影の切り・指定の順・組の定義と大きさ順・隣と重ならず視野に収まる 3 解像度・表示位置の置換と復元・カメラの保存復元・一様な照明)、Player・WebGPU の `compare`(組ごとに全天体が画面に入り、画素半径 / 実半径が 3% 以内で揃い、描画画素数が円板面積の和の 0.5〜2 倍、終えると位置・カメラ・停止が戻る)と `measure`(地球〜月・太陽〜地球の距離が暦から独立に求めた値と合い、光の時間 × 光速 = 距離)、実入力(`Tools/Invoke-SolarSystemEditorInput.ps1`: 計測ボタン→天体のクリック→Esc、大きさ比較ボタン→Esc で元のモードと追従先に戻る)。実入力のボタンの位置は状態の `HudButtons` から読む(行が状態で動くため)。

## 確認コマンド

- 暦の Editor なしの評価: `python Tools/Invoke-SolarSystemOfflineEphemeris.py`(Unity 同梱の .NET 8 で `Runtime/Ephemeris` を直接コンパイルし、惑星・月・衛星の Horizons との誤差、衛星の同期自転、接触楕円を表示)。
- データ: `python Tools/Get-SolarSystemOriginal.py [--verify-only]`、`python -B Tools/PrepareSolarSystemTextures.py [--self-test]`、`python -B Tools/GenerateSolarSystemModelData.py`、`python -B Tools/Get-SolarSystemHorizonsReference.py [--refresh]`、`python -B Tools/FitSolarSystemMoonSeries.py`、`python -B Tools/FitSolarSystemSatelliteElements.py --emit`(衛星は Horizons から約 100 万行を取得し数十分かかる)。
- Editor(`Tools/Invoke-SolarSystem.ps1`、`Temp/SolarSystem/request.txt`): `build`、`validate`(読み取り専用の検査: 階層・直径・材質・カメラ・照明・Build Settings 未登録・テクスチャの sha256 と出典記録)、`test`(`Omni.SolarSystem.Tests` と `OmniProductSceneLayoutTests.ProductDemoScenesAreAllowListedAndStandardShadersStayInVerification`、結果 XML は `Logs/SolarSystem/Tests/last.xml`)、`open`、`play`、`stop`、`status`(時計・カメラの Logical raw 値)、`epoch:`、`timescale:`、`jump:`、`free`、`pose:`、`labels:`、`shots`/`shot:<Id>`(受入ショット)、`sweep:<天体>`(輪郭の調査)、`grab:`、`gameview-rect`。
- 受入ショット(`SolarSystemShots`): 各天体を赤道半径の 3 倍・太陽を背にして撮り、黒背景・ポストエフェクトなしの線形値で円板の中心と等価半径を投影の予測と比べる(中心 3 px、半径は極半径比 −3%〜+3%。背景だけの画像は不合格)。R1 は環が開いた 2017-10-15 の土星、C1 は高度 0.1 赤道半径の木星。
- 実入力(`Tools/Invoke-SolarSystemEditorInput.ps1 -UnityPid <PID> [-MarsButtonX -MarsButtonY]`): Game View へ Editor の焦点(`focus-verification-game-view`)と子ウィンドウの OS 焦点を与え、SendInput で操作し、`status` の前後を比べる。Input System はキーを生入力のスキャンコードで識別し、マウスの移動量を相対移動から取るので(観測)、キーはスキャンコード付き、右ドラッグとホバーは相対移動で送る。共通の `Tools/Invoke-OmniUserQaInput.ps1` も 2026-09-27 に同じ送り方へ直した(Play 中の SolarSystem で数字キー 5 のジャンプと右ドラッグの視点回転が届くことを確認)。結果は `TestResults/SolarSystem/EditorInput/<RunId>/result.json`。
- Player: `Tools/Build-SolarSystemPlayer.ps1 -Target Windows|WebGPU` が複製プロジェクト(`F:\Unity\OmniE2BuildWin`、`F:\Unity\OmniE2Build`)を同期してバッチモードで `SolarSystemPlayerBuilder` を呼ぶ(Windows は D3D12 と PC High だけ、WebGPU は WebGPU 単独・gzip と展開のフォールバック・Mobile High・200 MB 未満、Scene で使わないシェーダーを外し、BRG sidecar と SSAO の cache を照合)。受入は `node Tools/Invoke-SolarSystemPlayer.mjs`(shots・static・tour、`Logs/SolarSystem/Player/<RunId>/`)と `node Tools/Invoke-SolarSystemBrowser.mjs`(`Logs/SolarSystem/WebGPU/<RunId>/`)。

## 受入の結果(2026-10-02)

値は現時点の検証例で、恒久的な閾値ではない。

- EditMode: `Omni.SolarSystem.Tests` 91 件がすべて成功(暦・衛星・影・名場面・計測・大きさ比較・文言・フォント・ショットの定義)。
- Editor の Play: 受入ショット 35/35(円板の中心・半径、影ショット E1・E2・E3・R2 は影ありと影なしの輝度比が暦の予測と 100% 一致)、実入力 22/22(`TestResults/SolarSystem/EditorInput/`)。
- Windows D3D12 Player(`Tools/Invoke-SolarSystemPlayer.mjs`、1920x1080、NVIDIA RTX 4060 Ti、PC High、BRG Active 30 件、`Logs/SolarSystem/Player/d3d12-2026-10-01T18-06-50-976Z/`): 全モード合格(ショット 35、名場面 11、大きさ比較 3 組、計測、Player 側のエラー 0)。静止 1000 フレームの p95 は地球 4.34 ms・木星 4.16 ms(従来 4.26 ms 前後、p99 4.5 ms)、29 天体 × 4 秒の巡回(30347 フレーム)は p95 4.51 ms・p99 4.86 ms。出力 367 MB(IL2CPP のシンボルの控えは数えない)。
- 自転と公転(`python Tools/Invoke-SolarSystemOfflineEphemeris.py rates`): 29 天体の自転周期が公表値と 1% 以内(天王星の衛星は IAU の北極の取り方で符号が逆、海王星は IAU 現行値 15.97 時間、フォボスは 1 周期の平均)、惑星・月・衛星 27 個の公転周期ぶんの累積角が 360°(±0.3%、月は 1°)。時間倍率は時計の段(1 秒/秒・1 日/時・1 分/秒・10 分/秒・1 時間/秒・1 日/秒…)から選ぶ。1 日/秒では地球の自転(360.9856°/日)が画面の更新と重なり止まって見える。
- WebGPU(Chrome、NVIDIA Lovelace、1280x720、`Logs/SolarSystem/WebGPU/chrome-2026-10-01T18-41-27-033Z/`): 出力 47 MB(200 MB 未満)、ショット 35・名場面 11・大きさ比較 3 組がすべて合格、NaN/Inf 0、コンソールのエラー 0、静止 1000 フレームの平均 8.33 ms(画面の更新周期で頭打ち)。
- クリーン import(`Tools/Invoke-OmniCleanImportAcceptance.ps1`、URP テンプレートの新規プロジェクトへ配布パッケージ 1312 資産を取り込み): コンパイルエラー 0、欠落した参照 0、Hub の Smoke 成功、SolarSystem の Smoke(Scene を開き 600 フレーム再生、Director 開始・29 天体・BRG Active 30 件・Play 後のエラー 0)成功。最初の実行で、Earth と Moon の材質が削除済みの旧テクスチャを `_MainTex` に残して「欠落した参照」になっていたのを見つけ、ビルダーが `_BaseMap` と同じ画像で上書きするよう直した(開発プロジェクトでは見えない不具合)。
- 地球の海: 昼の画像(EarthDay8k、Blue Marble)は大気を除いた地表の反射率で、海はほぼ黒い。宇宙から見た海が青いのは大気のレイリー散乱の光路輝度なので、`SolarBodyLit` が線形の (0.02, 0.045, 0.12) を screen 合成で足す。海面には太陽の照り返し(Blinn-Phong、フレネル反射率 0.02、指数 4000、上限 6)、陸海マスクで陸は照り返さない。

## 小天体・準惑星・高解像度の表面(2026-10-08)

- **32 天体**: 29 に、`SolarBody` の 29〜31 として冥王星・カロン・ケレスを足した(影の配列の上限 32 ちょうど)。IAU の自転・半径・GM は `GenerateSolarSystemModelData.py` が pck00011 / gm_de440 から生成(`GM_DWARFS`)。`SolarBodies.Dwarfs` = ケレス・冥王星、`IsSatellite(Charon)` は true(親 = 冥王星)、`SolarBodies.Satellites`(19、衛星の暦の表の並び)にはカロンを含めない。
- **準惑星の暦**: ケレスと冥王星系の重心は `Tools/FitSolarSystemDwarfElements.py` が Horizons の日心ベクトル(5 日間隔)へ 1 年ごとの窓で Standish 形式の 12 要素(a, e, I, L, ϖ, Ω と変化率)を当て、`DwarfElementsTable.g.cs` に出す。`DwarfEphemeris` が Hann 窓で混ぜる。独立標本(2.5 日ずらし)の誤差: 冥王星系の重心 rms 1,514 km / 最大 3,054 km、ケレス rms 3,454 km / 最大 17,850 km。線形の要素を 10 年窓で当てると誤差が 100 万 km になる(短周期の摂動を表せない)ので窓を 1 年にした。
- **カロン**: 冥王星の赤道面の円軌道(半長軸 19,596 km)で、向きは冥王星の経度 0° の方向(同期自転、IAU の本初子午線の定義)。冥王星 = 重心 − μ·r(μ = GM_カロン/(GM_冥王星+GM_カロン) = 0.1085、約 2,126 km)、カロン = 冥王星 + r。Horizons のカロンとの差: 向き 1.2〜1.6°(約 500 km)、距離 3 km 以内。情報パネルの誤差は 700 km と出す。
- **小天体の層との重なり**: 小天体の表(`MinorBodies.bytes`、再生成しない)に冥王星・カロン・ケレスの行が残るので、`SolarMinorBodySystem` が `look.w = 1` で隠す(点も軌道線も描かず、選べない)。冥王星の衛星(ニクス、ヒドラ…)の親は詳しく描く冥王星の中心。
- **ラベル**: 準惑星と名高い小惑星・TNO 14 個(エリス、ハウメア、マケマケ、ゴンゴン、クワオアー、オルクス、セドナ、アロコス、ベスタ、パラス、ヒギエア、ジュノー、エロス、ヘクトル)の名前を、`SolarMinorBodySystem.TryScreenPoint` の位置へ控えめな色で出す(全小天体の投影は毎フレームやらない)。
- **高解像度の表面**: 現在の色は上表と `SolarSystemSurfaceData.md` を正本とする。画像処理による陰影除去は Callisto・Ganymede・Europa・Rhea・Dione・Tethys・Enceladus・Iapetus・Triton・Ceres・Ariel・Titania・Pluto・Charon の 14 天体。Umbriel・Oberon・Miranda は緯度補正済み anisotropy がしきい値 0.2 未満のため据え置く。Io・Mimas・Phobos・Deimos はこの処理に含めない。冥王星・カロンの Bond アルベドは撮影域の低周波へ使い、未撮影の南側は推定である。
- **画質の選択**: 元の画像は落とさず、品質設定の `QualitySettings.globalTextureMipmapLimit`(`SolarSystemDirector.TextureQuality`、0 = 最高、1〜3 で 1/2、1/4、1/8)で GPU が持つ最大のミップを選ぶ。HUD の画像品質プルダウンで選ぶ。取り込みの最大は 16384(元画像が上限を兼ねる)、WebGL は 2048。終了時に起動時の値へ戻す。
- **近づく演出**(`SolarSystemApproach`、天体再確定による安全な近景への移動、自動化 `approach:<Body>`): 画像の 1 テクセルが画面の 1 画素を超えて拡大されない高さで止まる。高さ = (2πR ÷ 読み込まれた画像の幅) ÷ (2·tan(視野/2) ÷ 画面の高さ)。画像の幅は `texture.width >> globalTextureMipmapLimit`、視野と画面の高さは今のカメラの値で、降下の途中で品質を変えると止まる高さが追従する。実測(1920×1080、視野 50°): 火星 3,016 km(8192 px)、品質 1 で 6,033 km、品質 2 で 12,066 km。月 1,543 km、冥王星 1,055 km、ケレス 480 km、カロン 538 km。経路は太陽の側(昼の面)から位相角 70°→32°、仰角 30°→8° で回り込み、距離は対数で 8 秒かけて縮める。操作で外れる。
- **大きさ比較**: Dwarfs(準惑星・衛星・月・水星の 8 天体)を足した。

## 地表(軌道から地上数 m まで、2026-10-22。M1 = 月)

NASA Eyes on the Solar System のように、天体を選んで飛び、ホイールで軌道から地上の目の高さ(2 m)まで連続して近づく。現在は球形24体の実測・画像推定・手続き地形と、実形状3体の接地を分けて接続する。画像推定の高さは実測DEMと呼ばず、未校正・観測域不明を表示する。小天体の地表provider未対応や太陽・巨大惑星の安全な近景は、固体への着陸と区別する。現在の探索操作・分割配信は `SolarSystemScalableExploration.md`、地表の契約は `SolarSystemSurfaceCoverage.md` を正本とする。公開先へのアップロードは承認範囲に含めない。

- **構成**(`Runtime/Surface`、asmdef `Omni.SolarSystem.Surface`。Runtime 側は VG を知らず、`ISolarSurfaceProbe` / `ISolarBodyFrames`(`Runtime/Camera/SolarSurfaceContracts.cs`)だけを置く): `SolarSurfaceDefinition`(天体ごとの半径・pack・階層・VG の値・増幅・切替の高度・出典。月は `SolarSurfaceCatalog`)、`SolarSurfaceStreaming`(Moon の `MoonStreaming` を定義でパラメータ化した写し。pack の半径・Cell の格子の数を定義と照合し、違えば地形を有効にしない)、`SolarSurfaceController`(1 つだけの地表リグ = LogicalWorld 直下の倍率 1 の L.Transform + `PlanetHeightTerrainSource` + `OmniPlanetPlacement` を、近づいた天体へ付け替える。pool を持つのはその 1 天体だけ)、`SolarSurfaceSwitch`(純粋な状態機械)。
- **メッシュ球との切替**: 高度 < 10R で地形を有効にし(Warm)、メッシュ球を地面の最も低い所より内側へ縮めて両方描く(地形が届いた所は深度で地形が勝ち、穴も z-fighting も出ない)。6 面のルート・描いた Cell・照明の入力が 10 フレーム揃ったら、メッシュ球を描かない(Near)。14R より遠ざかる・大きさ比較・対象の変更で、メッシュ球を先に出してから地形を外す。照明の入力(`_SolarShadingValid`)が無い間は、地形だけにしない(Fail Closed。地形の shader は診断色)。
- **照明**: `SolarTerrainLit`(`.vgshader`)は、天体固定座標の `_SolarSun[天体]`・食・屈折光(`SolarShading.hlsl`、`SolarBodyLit` の拡散と同じ式)だけを使い、Radial のラスタ位置と物理の照明を混ぜない。地形の物体空間は Cell の原点からの差。色は Cell ごとのタイル(`_SolarTerrainTiles`、Material ごと。Moon の `_MoonTiles` のような global は使わない)。水星・火星・月・エウロパ・ガニメデ・カリスト・エンケラドス・テティス・ディオーネでは、描画に必要な色タイルと祖先タイルがまだ使えない間、条件が一致すればその天体の球に設定された全球色地図を暫定表示する。色タイルが使えるときはタイルを優先し、対応しない材質や画像では従来の未着色表示と診断を維持する。全球画像は近距離タイルの詳細や GPU 上の一致を保証しない。
- **カメラ**(`SolarSystemCameraController`): 地形の天体では、ホイールが地面からの高度を対数で変え(1.25 倍/段)、下限は目の高さ。最低高度・周回の角度・移動の速さを地面基準にする(地面がまだ届かない所は、取りうる最大の半径で止める)。高度 < 1R では天体固定座標でカメラを保持し(天体と一緒に回る。1.5R で解除)、地面が足元で流れない。上の向きは鉛直。
- **入口**: 天体ボタンの再確定（地表対応の同一対象では全体表示と地表を交互に選ぶ）、`SolarSystemDirector.BeginLanding`(自動化 `land:<Body>[:lat:lon]`)。軌道から目の高さまで 14 秒で降り、現在描画するcutが有効でない間(`ISolarSurfaceProbe.NavigationReady`)は進みを止める(準備できた区間までだけ進める。`ISolarSurfaceMotion`を持たない地表のみ`SolarLandingProgress`が同じく止める)。将来LODの生成待ちと分け、観察の完了には`Settled`を使う。地面の近くでは、小天体の点と軌道線を隠す(巨大な距離を圧縮した描画が空に筋になるため)。
- **露出**: 地面の近く(< 1R)では、露出に地表の色の平均反射率(`SolarSurfaceDefinition.MeanAlbedo`。月は LROC の画像の線形の平均 0.51)を使う(表の月の反射率 0.12 のままだと、約 2 EV 持ち上がって地面が白く飛ぶ)。
- **色と着陸地点**: 地表の色(と遠景の球のテクスチャ)は**陰影を除いた反射率**を使う(地形の陰影は VG の地形と照明が描く。色に影があると二重になり、地上 2 m で影の 1 画素に降りると画面全体が暗くなる)。月は Hapke 正規化の LROC、水星は MESSENGER の全球カラーモザイク 750 nm、火星は OMEGA 1.08 µm(色相は反射率から)。陰影の無い地図が公開されていない天体の球のテクスチャは、画像処理で陰影を除く(`Tools/PrepareSolarSystemDeshadedGlobes.py`)。着陸地点は、色の元画像で足元と周りが全球平均に近い候補(`SolarSurfaceLandingSites.g.cs`)から、太陽高度 12〜45° で理想の地点に近いものを `SolarLandingSiteChooser` が選ぶ。元データ・手順・検証の数値は `SolarSystemSurfaceData.md` の「色は陰影の無い反射率」。
- **検証**: EditMode(`SolarSurfaceTests`)と、batch の Play 確認(`SolarSystemSurfacePlayCheck`: 月を 12R から地上 2 m まで 10 段階と着陸。結果は `TestResults/SolarSystem/surface-play*/`)。保存した Scene の RadialCamera が有効であること(`DemoSceneRadialCameraTests`。無効だと遠方が Camera の far で切られ何も描かれない。fbdd4d21 の正規化で 5 シーンが無効になっていた)。
- **Playerの受入導線**: Windows(D3D12・PC High)とWebGPU(Chrome・Mobile High)は別々に記録する。既存Editorのビルド入口で成果物をまとめて作り、反復ごとにビルドする旧通しスクリプトを通常確認に使わない。`Invoke-SolarSurfaceBrowser.mjs` はローカル・外部chunk・実形状を分け、`Invoke-SolarMeshWindows.mjs` は実形状の10段階と2m着陸、`Invoke-SolarSystemPlayer.mjs --modes stress` は100対象と再訪・所有資源を検査する。これらのwrapperはビルドしない。Farの対象画素は同Camera・同frameの対象あり／なし差分と投影円板を照合し、暗い色を明るさだけで未描画と判定しない。非同期読み戻し寿命と画素中心は `SolarSystemCaptureReadback.md` に従う。packをPlayer本体に埋め込まず、旧Range取得とmanifestのHTTP200 chunk配信を区別する。保存済みの古いビルド結果を新source全体の合格に拡張しない。最新の代表ケース・全体確認・未実行／Unavailableは統合台帳と各runの結果に記録する。重い処理は直列で実行し、起動前80%未満・処理中90%未満のメモリ条件を守る。

## 地球の地表（デモ共通の地球の高さ、2026-11-20）

地球を選んで「地表へ」（`BeginLanding(Earth)`）を選ぶと、地球の地面の高さが、GEBCO08 の格子（約 14 km）だけでなく、デモ共通の地球（`Demos/Shared/Earth`、`EarthDesign.md`）の高さになる。アルプス（北緯 45〜48・東経 6〜12）の中は実在の標高（90 m と 30 m の格子と、湖と川）で、格子より短い起伏を手続きで足す。降りる場所は、地点を指定しなければ、ベルニナの谷の森（北緯 46.488・東経 9.905）。その時刻に太陽高度が 8 度以上のときだけで、夜なら今までの昼側の地点（太陽高度 25 度）。

- **差し込み口**: `ISolarEarthHeightFactory`（`Runtime/Camera/SolarSurfaceContracts.cs`）。`SolarSurfaceController` は地球の中身を知らず、この取り決めだけを見る。実装は `SolarSharedEarthHeights`（`Runtime/Surface`、`Omni.Earth.Runtime` を参照）。事前準備（別スレッド）と、事前準備を通らない開始（メインスレッド）の両方で、GEBCO08 の格子の代わりにこれを使う。資産（標高 4 つ）が Scene に渡っていない・標高が合わない・半径が地球の定義と違うときは、今までの GEBCO08 のまま。
- **資産の配線**: `SolarSurfaceController.ConfigureEarthRegion`。`SolarSystem.unity` への配線は、開いている Editor で `wire-solarsystem-earth`（`Tools/Invoke-OmniOpenEditorCommand.ps1`）、batchmode で `-executeMethod Omni.SolarSystem.Editor.SolarSharedEarthWiring.WireCommandLine`。Scene の変更は資産 4 つの参照だけ（保存し直したとき、使われていない古い項目 `maximumDrawSlots` の行が消える。意味は変わらない）。
- **座標**: SolarSystem の天体固定座標（X が本初子午線、Y が北極、Z が東経 90 度）と、地球の高さの座標（緯度 = asin(y)、経度 = atan2(z, x)）は同じ決まり。変換は要らない。
- **入っていない物**（今回の範囲外。別の仕事）:
  - 降りる場所の周りの侵食（GPU の計算。別スレッドの事前準備から呼べない）。溝と尾根の形は、侵食前の実在の標高 + 手続きの起伏。
  - 地表の岩・森の木（`GroundScatter`。BRG の登録と、カメラ・太陽の口が要る）。
  - 地球の地表のシェーダー（雪・岩肌・霞・大気・雲）。材質は SolarSystem の `SolarTerrainLit`（衛星画像の色）のまま。大気・雲・日食の影は、SolarSystem の今の表現。
- **確かめたこと**（開いている Editor、EditMode）: SolarSystem の地表の試験 42 件、着陸の外形 2 件、近づく 8 件、地球の試験 77 件（工場が実際の資産でアルプスの実在の標高を返すこと、半径違いと取り消しで作らないことを含む）、層の決まり 6 件、Scene の配置 8 件がすべて合格。
- **確かめていないこと**: SolarSystem を実際に再生して、地球へ降りた絵（画面のある Editor が開いていて、バッチの撮影が始められなかった。再生は前に固まった実績がある）。受入の撮影（Player・WebGPU）。事前準備を通る開始と通らない開始の見た目の一致。pack の検証（`SolarSurfaceStreaming.ValidateHeights`）は、地球のような局所地形（`LocalTerrain`）は `BeginLocalSession` の経路に入って通らない、とコードから読めた（実行しての確認はしていない）。

## 既知の制限

- 月の級数と衛星の暦は Horizons の DE 暦への当てはめで、惑星摂動・衛星どうしの摂動の小さな項は含まない(誤差は上記、最大でもイアペトス 2.3 千 km・エンケラドス 0.9 千 km)。デモ全体の有効範囲は 1900〜2050 年(端で時間が止まる)。
- ガス惑星と太陽の模様の経度は任意(木星の大赤斑も実際には移動する)。水星の色は 750 nm 反射率に灰褐色を掛けたもので自然色写真ではない。ミマスの極の向きは画像の上を北と仮定している。
- 影は掩蔽(日食・月食・衛星の影、半影つき)・土星の環と本体の影・月の屈折光まで。環の厚み・惑星の大気による影の縁のぼけ・複数回の反射は描かない。大きさ比較の間は暦の影を出さない(一様な照明)。
- 高い時間倍率では自転や公転が 1 フレームで大きく進み、車輪の逆回りのように見える(1 日/秒以上)。
- 2026 年の土星は春分(2025 年)の直後で環がほぼ真横を向き、暗く細く見える(正しい挙動)。
- 大きさ比較でラベルが重なる(惑星どうしが数画素の間隔)。HUD の下のバーは 2 段（操作・説明）。天体の選択は左の天体ツリー（太陽系 ▸ 内惑星・外惑星・準惑星 ▸ 惑星 ▸ 衛星。球で描かない小天体は点で表示）で行う。
- 編集中（Play していない時）は静的な UI だけを組む（`[ExecuteAlways]`）。時刻・状態は「—」「編集中」の固定表示、操作ボタンは無効。値と操作は Play 中だけ動く。
