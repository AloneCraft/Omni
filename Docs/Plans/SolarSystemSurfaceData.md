# SolarSystem 地表データ(M2 の元データと利用条件)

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
- **他の天体**: 水星・火星の採用データは下記。金星・ケレス・地球の地形 pack は、取得条件と実データを確認して段階的に追加する。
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

## 水星の採用データ

- **高さ**: USGS MESSENGER Global DEM 665 m v2、530,934,581 B。int16、23040×11520、64 px/deg、`高さ = DN × 0.5 m`、基準球 2439.4 km、最初の列 0°、東向き正。範囲 −5382〜+4497 m、Rachmaninoff 盆地の位置で向きを確認した。出典は NASA/JHUAPL/Carnegie/ASU、USGS Astrogeology、Becker et al. (2016)。
- **色**: `mercury-usgs-messenger-colour665`、MESSENGER MDIS 全球カラーモザイク v3 の 750 nm。PIA15063・形態用 250 m 単色・LOI 166 m は現行色の原本ではない。変換は下記「色は陰影の無い反射率」。
- **pack の照合**: 高さ L6・色 L6。2026-10-25 の照合時点で `Build/SolarSurfaces/Mercury/manifest-albedo.json` の source は旧 `mercury-usgs-messenger-loi166` であり、現行定義の colour665 と不一致だった。再焼成後に source.id / sha256 を照合し、現在の入力で受入を取り直す。以前の容量・Play 合格を colour665 の証拠にしない。

## 火星の採用データ

- **高さ**: NASA MGS MOLA Science Team (Smith et al.) / PDS Geosciences Node、MOLA MEGDR V2.0 の平均半径 `MEGR`、64 px/deg、926 m/画素。北・南 × 東経 0〜180°・180〜360°の 4 タイル、530,841,600 B。16 ビット符号つき MSB、`半径 = DN + 3,396,000 m`、planetocentric、東向き正。扁平を地形に含めるため areoid 標高ではなく半径を使う。基準球 3,396 km、刻み 1 m、変換範囲約 −23〜+22 km。
- **色**: ESA Mars Express OMEGA 1.08 µm (`mars-esa-omega-albedo-r1080`)。Viking の芸術的彩色は表示の色相・輝度に使わず、向きの比較資料として保持する。高さ L6・色 L5。現在の OMEGA 色 pack の source.id / sha256 を照合して受入を判定する。
- **配布条件**: OMEGA を維持し、デモと派生データ(球テクスチャ、準備済み反射率、色タイル・pack)を非営利限定で配布する(2026-10-25 のユーザー判断)。[ESA Archive Terms](https://www.cosmos.esa.int/web/esdc/terms-and-conditions) と [CC BY-NC 3.0 IGO](https://creativecommons.org/licenses/by-nc/3.0/igo/) に従い、改変表示・出典・ライセンスリンクを保持する。商用利用前は ESA (data.licences@esa.int) の承認が必要。Core・Samples の商用ライセンスと、各素材の元のライセンスによる権利は変更しない。

## 色変更後の受入と配布

旧水星・Viking 火星彩色での Windows / WebGPU / Play 合格を現在の色の受入にはしない。source.id / sha256 と pack を照合し、`Tools/Invoke-SolarSurfaceAcceptance.ps1` の Run ID ごとに降下 10 段階・着陸・地上 2 m の画像を対応付ける。

色 pack の面積平均ミップ (`SolarSurfacePackBuilder.ColorPyramid`、`CellAlbedoPackBaker.Options.LevelSampler`) は遠い階層のエイリアシングを抑える。元画像の影を除く処理とは別であり、両方を確認する。

アプリと別サイトから配信する pack にもライセンスと出典通知を付ける。`Tools/WriteSolarSurfaceNotices.py` で `Build/SolarSurfaces/<Body>/` に配布用通知を生成し、Pages では pack と一緒に公開する。元の pack manifest の source は保持する。Player 出力にも `DEMO-LICENSE.md` と Third-Party Notices を同梱する。

## 色は陰影の無い反射率(2026-10-24〜25)

- **原因(確定)**: 着陸の最後の画面が暗かったのは、色の元画像に地形の影が焼き込まれていたため。地上 2 m では見える地面のほぼ全部が色の 1 画素の内側に入り、
  その画素が影の画素(全球平均の約 0.2 倍)だと画面全体が暗くなる。露出とシェーダーは原因ではない(`TestResults/SolarSystem/dark-landing-analysis/synthesis.md`)。
  地形の陰影は VG の地形と照明が描くので、色に影があると二重になる。色には**陰影を除いた反射率**を使う。
- **陰影の量の目安**: 高域の勾配の構造テンソルの一貫性(区画ごとの中央値。0 = 向きの偏り無し)。`Tools/RemoveShadingFromMosaic.py` の `anisotropy`。
  以前の月 0.06〜0.10、水星の形態用モザイク 0.36・LOI 0.27・全球カラー 0.19 は**緯度未補正の測定**であり、現行のしきい値へ流用しない。
  現在は東西勾配を cos(緯度) で割る。原本フル解像度の正本は `TestResults/SolarSystem/shading-validation/anisotropy.json` の `corrected`。
  月 0.1253、据え置く Umbriel 0.0531・Oberon 0・Miranda 0.1506、処理する 14 天体 0.2507〜0.5156 (2026-10-25) に基づき、しきい値 `MINIMUM_ANISOTROPY=0.2` を維持する。
  これは原本の分類であり再生成後の品質の合格値ではない。再生成の完了と画質は別に判定する。
- **水星**: USGS MESSENGER MDIS 全球カラーモザイク v3 の 750 nm(`mercury-usgs-messenger-colour665`、797,507,691 B、各緯度で最も低い入射角の画像を測光補正)。
  8 ビットは I/F の線形の伸張なので線形として読み、欠測を埋め、平均 0.12 の線形に合わせて灰褐色の係数をかける(輝度の平均 0.113、定義の `MeanAlbedo`)。極の近くは太陽が常に低く陰影が残る。
- **火星**: ESA Mars Express OMEGA の 1.08 µm 反射率(`mars-esa-omega-albedo-r1080`、CC BY-NC 3.0 IGO、**デモと派生データの非営利限定配布を利用者が承認**)。
  縦縞(軌道ごとの較正の差)を除き、可視の平均 0.16 に合わせる。色相は反射率から決める(暗い地域は灰褐色、明るい地域は赤褐色、高緯度の明るい所は極冠の白)。
  Viking 彩色は暗い地域やヘラスを青灰色に塗っている(芸術的な彩色)ので色相に使わない。拡大すると OMEGA の観測帯ごとの四角い明るさのむらが残る(縞の除去では消えない)。
- **着陸地点**: 色の元画像で足元と周りが全球平均に近い候補を `Tools/GenerateSolarSurfaceLandingSites.py` で選び(`SolarSurfaceLandingSites.g.cs`、各 1500 点)、
  `SolarLandingSiteChooser` が太陽高度 12〜45° の候補から理想の地点に近いものを選ぶ。元画像の sha256 が変わったら表を作り直す(EditMode の照合テストは Inconclusive になる)。
- **遠景の球のテクスチャ**: 地表と同じ元データから作る(水星・火星: `Tools/PrepareSolarSystemAlbedoGlobes.py`)。陰影の無い元データがある天体は差し替えた
  (`Tools/PrepareSolarSystemShadingFreeGlobes.py`): タイタン = Cassini ISS 938 nm 正規アルベド PIA22770、金星 = Magellan 高度計の Fresnel 反射率
  (放射角の補正が無いので緯度ごとの中央値をそろえ、欠測はなめらかに埋める。照明の陰影を含まない物質の性質で、可視の色ではない)。
- **陰影の無い地図が公開されていない天体**(Callisto・Ganymede・Europa・Rhea・Dione・Tethys・Enceladus・Iapetus・Triton・Ceres・Ariel・Titania・Pluto・Charon の 14 天体): 画像処理で陰影を除く
  (`Tools/PrepareSolarSystemDeshadedGlobes.py`、手法は `Tools/RemoveShadingFromMosaic.py` の冒頭)。区画ごとに光の方位を推定し、太陽の向きに平行な周波数の
  余分なパワーだけを Wiener で弱め、陰影の無い所の模様を戻し、影の画素を周りで埋める。除いた陰影から高さ(区画より細かい尺度、入射角 60° と仮定した目安)も解き、
  `Build/SolarSurfaces/_shape-from-shading/<天体>-height.f32` に置く(まだ描画には使っていない)。冥王星・カロンは New Horizons のボンドアルベド地図を低い周波数の正解にする。
  Umbriel・Oberon・Miranda は補正済み anisotropy が 0.2 未満のため原本を維持する。Io・Mimas・Phobos・Deimos はこの処理に含めない。
  色相は元のままではなく、`trust = L/(L+0.25×面積平均L)` で元の RGB/輝度と全球平均を混ぜ、暗い画素ほど平均へ寄せる。
  原本は `TestResults/SolarSystem/speckle/old-globes/` に保持して sha256 を照合する。既存行は高さ JSON の sourceSha256、以後は manifest の deshade.inputSha256 を根拠とし、原本欠落時は二重処理を拒否する。
  1 天体単位でテクスチャ・高さ・manifest を一時生成して置換し、古い validation を除去する。元の幅を hop の倍数へ伸縮しない。
- **合成検証**: `python -B Tools/ValidateShadingRemovalOnMoon.py --width 1024 --directions 8`。
  月の実測 LROC 反射率と LOLA 高さから Tycho 周辺 (43.3°S, 11.4°W) を接平面近似で合成する。入射角 70°、光の向き 0〜315°を 45°刻みの 8 方向。
  2026-10-25 の最終受入は `TestResults/SolarSystem/shading-validation/sign-gates-20261025-151159/report.json` を正本とする。
  `synthetic=true`、8 方向、`passed=true`、全 `checks=true`。`algorithmSha256` は `cb12a69d8cd1...`、`validatorSha256` は `2874975fceba...` で、受入時の現行ファイルと一致することを確認した。

  | 指標 (8 方向) | 最小〜最大 | 平均 |
  | --- | --- | --- |
  | 対数輝度誤差の標準偏差の低減 | 53.58〜55.93% | 54.72% |
  | 推定光方向の誤差が 90°未満の区画率 | 67.03〜82.42% | 72.94% |
  | 推定高さと正解の細部高さの相関 | 0.231〜0.372 | 0.299 |

  report の `shadingRmsBefore` / `residualRms` は実装上 `std` であり、この表も標準偏差の比である。全 8 方向の高さ相関が正で、出力・指標の全数が有限、全方向で反射率相関が改善したことをゲートで確認する。
  本体の別の自己検査 (`python -B Tools/RemoveShadingFromMosaic.py --self-test`) は、既知光 8 方向 × クレーター中心を含む 18 区画 = 144 判定で符号がすべて正解。同日の独立検証では、意図的に光方向を 180°反転した実装を FAIL と判定した。軸の反対称性だけで合格させない。
  再実行は `--output TestResults/SolarSystem/shading-validation/<新しいRunId>` で別の結果を保存し、実行コードと report の SHA-256、有限値・全方向で正の高さ相関などのゲートを照合する。
  これは**合成入力**での結果であり、実モザイクの地形が正しいことを示さない。以前の単発実験の signed height・方向精度の数値は廃止し、現行の根拠に使用しない。
  単一画像では反射率と地形を一意に分離できず、山地では光の向きが逆になり、太陽方向の反射率の細部も弱まる。絶対高度・低周波高さは復元しない。極域 (およそ ±85°より外) は reflect 境界補間による向きの反転があり、信頼できる高さとは扱わない。
