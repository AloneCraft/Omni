# SolarSystem 地表データ(M2 の元データ選定、2026-10-24)

SolarSystem の地表(軌道から地上数 m まで)は、天体ごとに高さの pack(`.otp`)と色の pack を VG の球地形へ供給する。
設計は [SolarSystemDesign.md](SolarSystemDesign.md) の「地表」の節、計画は `~/.claude/plans/pool-phobos-solarsystem-universesandbox-merry-crayon.md`(M2)。
このページは「どの元データを、どの階層まで、どの条件で使うか」の現在の判断を持つ。取得は利用者の承認を受けてから行う(`Tools/Get-SolarSystemOriginal.py` の `approval=required` と `--approve <id>`)。

## pack の階層と必要な元データの細かさ

1 つの Cell は 64×64 quad(`PlanetLayerSource.CellQuads`)で、階層 L の格子の間隔は `(π/2)·R / 2^L / 64`。
元データは「この間隔より細かければよい」。それ以上に細かい DEM(例: SLDEM2015 の 59 m)は pack に入る前に捨てられるので、巨大な取得に見合わない。足元の細部は VG の増幅(Moon と同じ 2 層の手続き)が作る。

| 天体 | R (km) | L5 | L6 | L7 |
|---|---|---|---|---|
| 月 | 1737.4 | 1.33 km | 0.67 km | 0.33 km |
| 水星 | 2439.4 | 1.87 km | 0.94 km | 0.47 km |
| 火星 | 3389.5 | 2.60 km | 1.30 km | 0.65 km |
| 金星 | 6051.8 | 4.64 km | 2.32 km | 1.16 km |
| 地球 | 6371.0 | 4.89 km | 2.44 km | 1.22 km |
| ケレス | 469.7 | 0.36 km | 0.18 km | 0.09 km |

pack の容量(高さ+色)は半径によらず、L4 ≈ 31 MB、L5 ≈ 125 MB、L6 ≈ 500 MB、L7 ≈ 2 GB(1 ファイル 100 MB を超えるので catalog の分割が要る)。

## 候補と利用条件

利用条件は 2026-10-24 に各提供元のページで確認した内容。サイズは提供元の表示か HTTP HEAD(取得なし)で確かめた値、「(推定)」は自分の計算で未確認。

| 天体 | 層 | 元データ | 間隔 | サイズ | 利用条件・出典 | 階層 |
|---|---|---|---|---|---|---|
| 月 | 高さ | LRO LOLA GDR `LDEM_64.IMG`(PDS) | 473.8 m | 506.2 MB(HEAD で確認、2 つの配信元で一致) | NASA のデータ(米国政府の著作物)。出典: LOLA Team / PDS Geosciences Node | L6 |
| 月 | 高さ(任意) | SLDEM2015(LOLA + かぐや TC、±60°)。USGS 版は 22 GB、PGDA は 128/256 ppd の FLOAT_IMG | 59〜237 m | 22 GB(USGS 512 ppd) | USGS: Public domain。「LOLA Team と JAXA の SELENE/かぐや Team を credit」、Barker et al. 2016 を引用。JAXA DARTS の方針は利用手続き不要(HDTV 画像を除く)で、再配布の条件は FAQ に無い | L7 以上で、±60° だけ。L6 には不要 |
| 水星 | 高さ | USGS MESSENGER Global DEM 665 m v2(`Mercury_Messenger_USGS_DEM_Global_665m_v2.tif`) | 665 m | 506 MB(ScienceBase の表示) | USGS: Public Domain | L6 |
| 火星 | 高さ | MGS MOLA MEGDR 64 ppd(PDS)または USGS MOLA DEM 463 m | 926 / 463 m | 未確認 | NASA PDS / USGS(米国政府) | L6 |
| 金星 | 高さ | USGS Magellan Global Topography 4641 m(GTDR v2) | 4641 m | 未確認(小さい) | USGS(米国政府)。値は半径 − 6051000 m の DN | L5 |
| ケレス | 高さ | USGS Dawn FC2 HAMO Global DTM 137 m | 137 m | 未確認 | NASA/DLR の Dawn データ(USGS 配信)。DLR の出典を表示 | L6 |
| 地球 | 高さ | ETOPO 2022(60 秒) | 1.85 km | 未確認 | NOAA(米国政府)。取得前に確認 | L6 |
| 地球 | 高さ(使わない) | JAXA ALOS AW3D30(30 m、23,993 タイル) | 30 m | 非常に大きい | JAXA: 商用・非商用とも無償。ただしダウンロードには登録(アカウント作成)が要り、再配布・派生物の条件がページに無い。L6 では 30 m の細かさが使えない。領域限定の高い階層を作るときに再検討 | – |

### JAXA データについて(「JAXA のほうが精密なら使う」への現時点の答え)

- 月の SLDEM2015(かぐや TC + LOLA)は LOLA より細かいが、細かさは 59〜237 m で、L6 の pack の間隔(0.67 km)より 3 倍以上細かい。L6 では LOLA `LDEM_64` と見た目が変わらず、22 GB を取る理由が無い。L7(0.33 km)でも `LDEM_128`(237 m、2 GB)で足りる。
- 精密さが効くのは、領域限定の高い階層(アポロ 11 号の着陸地点など)を足すとき。そのときは SLDEM2015 のタイルを使い、「NASA LOLA Team と JAXA SELENE/かぐや Team」を表示する。
- 地球の AW3D30 は、登録が要ること(アカウントの作成は私は行えない)と、全球 L6 では細かさが使えないことから、全球の pack には使わない。

## 取得の手順

1. `ExternalData/SolarSystem/sources.json` に `use=surface-height`、`approval=required` の項目を置く(URL、利用条件、出典、バイト数、形式)。
2. 利用者の承認の後、`python -I Tools/Get-SolarSystemOriginal.py --approve <id>` で取得し、sha256 を記録する。承認の無い項目は取得も検査の失敗もしない(「PENDING」と表示)。
3. `Tools/PrepareSolarSurfaces.py` が「天体固定の半径 − 基準球」の float32 正距円筒に直す(三軸楕円体の分を含める)。
4. `Editor/SolarSurfacePackBuilder.cs` が定義に従って `CellHeightPackBaker` / `CellAlbedoPackBaker` を呼び、`Build/SolarSurfaces/<天体>/` と `manifest.json` を出す。

## 進捗(2026-10-24)

- **月の高さ(済み)**: LOLA `LDEM_64.IMG`(承認の後に取得、sha256 `1c495869…bdd6`、`sources.json` に記録)→ `Tools/PrepareSolarSurfaces.py moon --check`(Moon デモの既存の格子と相関 0.99986、鏡像 0.466 で向きを確認)→ `SolarSurfacePackBuilder`(batch: `-executeMethod Omni.SolarSystem.Editor.SolarSurfacePackBuilder.BuildCommandLine -solarSurfaceBody=Moon -solarSurfaceLevel=6`)で
  階層 0〜6 を焼いた。6 面 195 MB(1 ファイル 30〜36 MB)、焼成 66 秒。`Build/SolarSurfaces/Moon/` に pack と `manifest.json`(sha256・元データの sha256・出典)。月の定義は階層 6、読み込み先 `Build/SolarSurfaces/Moon`。
- **確認**: batch Play 確認(12R〜地上 2 m の 10 段階 + 着陸)が合格(描画の割合は L4 と同水準、未準備 0、高さが pack から届いた Cell は 222 → 982、着陸の最後 2 m)。EditMode 135/135(定義の整合と pack の manifest 照合の 2 件を追加。色も焼いてあれば manifest-albedo.json と各ファイルの sha256 を照合する)。
  Windows・WebGPU の Player 受入は、M2 のまとまりの後に L6 で取り直す(今の Player の合格は階層 4 の pack)。
- **月の色(済み)**: NASA SVS 4720 の 16k(`lroc_color_16bit_srgb_16k.tif`、承認の後に `--only moon-lroc-svs4720-16k` で取得、sha256 は sources.json の記録と一致)→ `Tools/PrepareSolarSurfaces.py moon --albedo --check`(Moon デモの 4k との相関 0.9982、鏡像 0.498、平均の明るさ 0.514)→
  `SolarSurfacePackBuilder.BuildAlbedo`(`-solarSurfaceAlbedoLevel=5`)で階層 0〜5 を焼いた。6 面 68.3 MB(1 面 11.9 MB)、85 秒。元の画像が 667 m/画素で階層 5 の 1 画素(666 m)と等倍なので、階層 6 は焼かない(情報が増えず容量が 4 倍になる)。深い Cell は階層 5 の色を引き継ぐ。
  manifest は層ごと(`manifest-height.json`、`manifest-albedo.json`)。月の pack は高さ 195 MB + 色 68 MB = 263 MB。画面(orbit-0.3R)は以前の L4 より、クレーターの縁や噴出物の筋が細かく見える。
- **他の天体(未了)**: 水星・金星・ケレス・火星・地球は、上の表の元データを承認の後に取得する(火星と地球はサイズと利用条件を先に確認)。
- **実行の注意**: batch の Unity は、別の Editor がメモリを大きく使っている間(80% 以上)は始めない。メモリ逼迫の間は D3D12 の「Unrecoverable GPU device error」が出て Editor が落ちた(メモリが空いてからの再実行は通った)。

## 月の色(候補と判断、2026-10-24)

色の pack は Cell ごとに 128×128 画素(BC1)。階層 6 の 1 Cell は約 42.6 km なので **1 画素 ≈ 333 m**(階層 5 は 666 m)。元の画像が赤道で何 m/画素かが、焼ける階層の実質の上限を決める。
色 pack の容量は階層 5 で約 71 MB、階層 6 で約 285 MB(6 面で。1 ファイルは 100 MB 未満)。

| 候補 | 画素・間隔 | サイズ(HTTP HEAD で確認) | 条件・出典 | 判断 |
|---|---|---|---|---|
| NASA SVS 4720「CGI Moon Kit」2025 版、16-bit sRGB 16k(`lroc_color_16bit_srgb_16k.tif`) | 16384×8192、667 m/画素 | 953,573,340 B(sources.json に登録済み、`moon-lroc-svs4720-16k`) | NASA の資料(NASA Media Guidelines)。出典: NASA/GSFC/ASU、LROC WAC の Hapke 正規化モザイク(643/566/415 nm を RGB に)、ビジュアライザー Ernie Wright(USRA)。SVS は「見た目のための調整で科学用ではない」と注記。±70° の外は LOLA の単色アルベドで補う | **推奨(第 1 段)**: 今の 4k と同じ系統で、階層 5 に実質等倍、階層 6 は 2 倍に引き伸ばす。階層 6 まで焼いても破綻しない |
| 同、フル解像度 16-bit sRGB(`lroc_color_16bit_srgb.tif`) | 非公表(27360×13680 とみられる、約 400 m/画素) | 2,618,490,100 B | 同上 | 階層 6 にほぼ等倍。サイズが大きい(第 2 段で、16k の見た目に不満があれば) |
| 同、2019 版 `lroc_color_poles.tif`(24-bit) | 27360×13680、約 400 m/画素 | 518,090,428 B | 同上(2019 版) | 2025 版と色調・補正が違う。サイズは小さいが、系統が変わるので第 1 段には使わない |
| LROC WAC 形態モザイク 100 m(USGS) | 109164×54582、100 m/画素、1 バンド(643 nm) | 約 5.96 GB(ラベルから計算) | USGS: Public Domain、LROC/ASU を表示 | 大きすぎる上に単色。使わない |
| かぐや MI 全球反射率(JAXA/USGS) | 237 m、750 nm の単色 | 未確認 | JAXA の利用条件(再配布の記述が見つからない)。出典: JAXA、SELENE/かぐや Team | 色が無く、条件も曖昧。使わない |

階層 5(666 m/画素)より細かい色は、今の VG の増幅(足元の細部)がシェーダー側の細部で補う。

## 水星(2026-10-24)

- **高さ(取得・変換済み、焼成中)**: USGS MESSENGER Global DEM 665 m v2(`Mercury_Messenger_USGS_DEM_Global_665m_v2.tif`、530,934,581 B、承認の後に `--only mercury-usgs-messenger-dem665` で取得、sha256 `defce776…cbea`)。
  int16、23040×11520、64 px/deg、`高さ = DN × 0.5 m`(基準球 2439.4 km)、最初の列が経度 0°(東向き正)。Pillow が読めない符号つき 16 ビットなので `PrepareSolarSurfaces.py` に非圧縮 TIFF の strip の読み取りを足した。
  確認: 範囲 -5382〜+4497 m(公表の最低・最高と一致)、最低点は 27.6°N 57.0°E(Rachmaninoff 盆地、文献の 27.6°N 57.6°E と一致。経度の向きと 180° のずれが無いことの確認)。階層 6(1 quad 約 0.94 km)まで焼く(665 m より粗い)。
  利用条件: USGS Astropedia、Access constraints なし、Use constraints「Please cite authors」。出典: USGS Astrogeology / NASA / JHUAPL / Carnegie / ASU、Becker et al. 2016(LPSC 47)。
- **水星の結果(2026-10-24、済み)**: 高さ L6 は 6 面 173 MB(75 秒)、色 L6 は 6 面 273 MB(240 秒、1 ファイル 47.8 MB)、合計 446 MB。色は承認の後、手元の 250 m 単色モザイクを使った
  (既存のデモ画像との相関 0.9924、半周ずらすと 0.145、DEM との位置合わせは 0 画素のずれで最良、平均の反射率 0.112)。batch Play 確認(`-surfaceBody Mercury`)が合格(12R〜地上 2 m の 10 段階と着陸、最後の高度 2 m、診断色 0%、未準備 0)。水星は `Ready=true`。
  水星の Windows・WebGPU の Player 受入は、月と合わせて M2 のまとまりの後に取り直す(Player の受入は今は月だけの作り)。
- **色の候補(参考、決定は上の結果)**: 水星の定義は最初 `Ready=false` にしていた。候補:

  | 候補 | 画素・間隔 | サイズ | 条件・出典 | 判断 |
  |---|---|---|---|---|
  | USGS MESSENGER MDIS 全球モザイク 250 m(単色 750 nm、`Mercury_MESSENGER_mosaic_global_250m_2013.tif`、sources.json の `mercury-usgs-messenger-250m`) | 61324×30662、8 ビット、250 m/画素 | 1,880,562,441 B(**取得済み**、sha256 検証済み) | USGS Astropedia、Use constraints「Please cite authors」。出典: MESSENGER Team / ASU / USGS(NASA の資料) | **推奨**: 新しい取得は要らない。階層 6(468 m/画素)に十分細かい。単色なので、水星の自然な色味(わずかに赤みのある灰色)の固定の色をかけて色にする |
  | USGS MESSENGER MDIS MD3 全球カラー 665 m | 23040×11520、8 ビット 3 バンド | 760 MB | Access constraints なし、Use constraints「Please cite authors」。1000/750/430 nm を R/G/B に割り当てた**偽色**(強調) | 自然色ではない。色味の変化(地質の違い)を足したいときだけ(第 2 段) |
  | USGS MESSENGER MDIS Enhanced Color 全球 665 m | 23040×11520、8 ビット 3 バンド | 759 MB | 同上。主成分分析と帯域比による**強調色** | 同上 |

  色 pack(階層 6)の容量は約 285 MB(焼いた結果は 273 MB)。

## 火星(2026-10-24、済み)

- **結果**: 5 件(合計 567.5 MB)を承認の後に `--only` で 1 件ずつ取得し、sha256 を `sources.json` に記録した。高さは 4 タイルを 1 枚にして `PrepareSolarSurfaces.py mars` で変換(範囲 -23,218〜+21,341 m、最高点 17.4°N 226.6°E = オリンポス山、北極側 -19,794 m が南極側 -13,725 m より低い = 実際の南北の差と同じ向き)、
  色は `PrepareSolarSurfaces.py mars --albedo --check`(デモの既存の火星画像との相関 0.944、鏡像 0.19、半周 0.10、上下反転 0.17。別の画像なので月・水星より低く、下限は 0.9)。
  焼成: 高さ L6 は 6 面 154.9 MB(68 秒、刻み 1 m)、色 L5 は 6 面 68.3 MB(53 秒)、合計 223 MB。batch Play 確認(`-surfaceBody Mars`)が合格(12R〜地上 2 m の 10 段階と着陸、最後の高度 2 m、診断色 0%)、EditMode 139/139。火星は `Ready=true`。
  観察(未確認): 月以外(水星・火星)の着陸の最後の画面が暗い(平均の明るさ 29〜45。月は約 120)。着陸地点は太陽高度約 25° で、前景が影になる傾きの地形に当たっていた(火星の画面では遠くの斜面だけが明るい)。着陸地点の選び方か露出の追従の問題かは、今後確かめる。
  大気(霞・空の色)は M4、Windows・WebGPU の Player 受入は M2 のまとまりの後。
- **調査の記録(承認を求めたときの内容)**:

階層 6 の 1 quad は約 1.30 km(高さ)、色の 1 画素は階層 5 で約 1.30 km、階層 6 で約 650 m。

- **高さ**: MGS MOLA MEGDR の「平均半径」(`MEGR`)64 pixel/degree(926 m/画素、`MEGDR V2.0`)、NASA PDS Geosciences Node。4 タイル(北緯 0〜90°・南緯 0〜-90° × 東経 0〜180°・180〜360°)、1 タイル 132,710,400 B(HTTP HEAD で確認)、**合計 530,841,600 B(506.2 MiB)**。
  16 ビット符号つき(MSB)、`半径 = DN + 3,396,000 m`、planetocentric、経度は東向き正。標高(areoid 基準)ではなく**半径**を使うのは、火星の扁平(極の半径が赤道より約 20 km 短い)を高さに含め、メッシュ球との切替で極付近が跳ばないようにするため。
  基準球を 3,396 km にすると標高の範囲は約 -23〜+22 km で、0.5 m の刻みの int16(±16.4 km)に収まらないので、火星の刻みは 1.0 m(±32.8 km)にする(実測の範囲は変換の後に確認する)。
  利用条件: NASA の PDS のデータ(米国政府の著作物)。出典: NASA MGS MOLA Science Team(Smith et al.)、PDS Geosciences Node。
  より細かい 128 pixel/degree(463 m)もあるが、階層 6(1.30 km)には 926 m で足りる。
- **色**: USGS Astropedia「Mars Viking Colorized Global Mosaic」の **1 km の JPEG**(`mars_viking_mdim21_clrmosaic_1km.jpg`、約 21340×10670、**36,708,552 B**(HTTP HEAD で確認))。
  利用条件: Access constraints「Public domain」、Use constraints「None」。出典: USGS Astrogeology Science Center / NASA Ames(Viking Orbiter の MDIM 2.1 に、NASA Ames が Viking の色を重ねた)。**芸術的な彩色であり、自然色ではない**(USGS の説明)。
  中央経度 0°・東向き正なので、最初の列は経度 -180°(私たちの規約と同じ)。
  フル解像度(232 m)は **12,742,411,029 B(約 11.9 GiB)**で大きすぎるので使わない(階層 6 の色にも 650 m で足りる)。手元の単色 MDIM 2.1(232 m、4.25 GB、未取得)も使わない。
- **容量の見込み**: 高さ L6 約 195 MB + 色 L5 約 71 MB(1 km の元画像は階層 5 に等倍、階層 6 は 1.5 倍の引き伸ばしで容量が 4 倍になる)で約 270 MB。
- **取得の対象(承認が要る)**: 合計 567.5 MB。高さ 4 タイル(`mars-mola-megr90n000gb`、`-megr90n180gb`、`-megr00n000gb`、`-megr00n180gb`)と色 1 件(`mars-usgs-viking-mdim21-colour-1km`)。`sources.json` に `approval=required` で登録済み。

## Player 受入の結果(2026-10-24、月・水星・火星)

- **Windows**(D3D12、RTX 4060 Ti): 3 天体とも 10/10 段階合格、着陸の最後の高度 2.000 m(月 35.1 秒、水星 29.7 秒、火星 31.0 秒)、エラー 0。pack 合計 932 MB(月 263 + 水星 446 + 火星 223)を `StreamingAssets/SolarSurfaces/<天体>` に置いた。
- **WebGPU**(Chrome、NVIDIA、Mobile High): 3 天体とも合格、着陸の最後の高度 2 m(月 42.8 秒、水星 41.4 秒、火星 43.5 秒)、コンソールのエラー 0、pack は Range の 206 のみ(月 412 件、水星 505 件、火星 355 件、404・416 は 0)、pool は 935/935、ビルドは pack 抜きで約 92 MB。
  初回の WebGPU では水星の orbit-4R が「描画 20% 以上」で落ちた(小さい天体の円板が画面の約 8%)。画像は正しかったので、判定を 1R より近い段階だけに限り、ビルドし直して 3 天体とも通した。
- **観察(未対応)**: ①水星・火星の着陸の最後の画面が暗い(平均の明るさ 29〜45。月は約 120)。②水星の軌道からの画面で日向側にごま塩状のざらつき。色 pack の焼成が Cell の画素ごとに 1 点しか色を拾わず、面積で平均していない(遠い階層で情報を落とす)ためと推定。
  → **修正済み(2026-10-24)**: 原因はエイリアシングと確定(元画像を先に 16 分の 1 に面積平均して焼くとざらつきが消える実験、円板内の細かい凹凸の強さ 33.6 → 16.4)。
  焼成に元画像の 2×2 平均のミップを足し(`SolarSurfacePackBuilder.ColorPyramid`、`CellAlbedoPackBaker.Options.LevelSampler`)、階層の画素の大きさに合うミップを引くようにした(階層が深く元の画素より細かい所は従来と同じ 1 点の補間)。
  結果: 水星の軌道 4R の凹凸の強さ 33.6 → 13.5(ざらつきが消えた)、月は 1 画素あたり平均 0.13 の差で変わらず。色を焼き直し(水星 L6 273 MB、月 L5 68 MB、火星 L5 68 MB、サイズは同じ)、
  EditMode 141/141・VG Streaming 48/48、Windows・WebGPU の受入を新しい pack で取り直して月・水星・火星とも合格(Player の作り直しは不要)。
