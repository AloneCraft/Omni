# Moon デモ(月のデータのストリーミング)

> 2026-11-19 から、`Moon.unity` の月はデモ共通の月の Prefab(`Demos/Shared/Moon/Moon.prefab`、部品 `MoonSurface`、地表の描き方 `PlanetHeightTerrainSource`、シェーダー `LunarTerrainVG`)の写しで、Moon は差し込みの部品 `MoonStreamingSetup`(最大 30 段、頂点の変位、メッシュより細かい凹凸の法線)を足す。POM は使わない(利用者の判断: 比較の B)。太陽は URP の平行光源(`MoonSun` と `_MoonSun` は無くした)。比べる相手の `OldMoon.unity` と汎用メッシュの描き方の部品は消した。下の POM の節と旧シェーダー `MoonTerrain.shader` の記述は、置き換える前の記録で、文書の整理(段 4)で書き直す。

月の高さのデータをネットワークから取得し、全球から地面まで連続して詳細化しながら、距離と角度を変えて周回する。ストリーミングが成立していることを、HUD(届いたデータの数・通信量・要求数・キャッシュの当たり)と通信ログで示す。
状態: **実装中**(2026-10-19)。ストリーミングのランタイム(`Omni.Streaming`、`DevelopmentDocs/Plans/0.1.0/StreamingRuntime.md`)、VG との接続(高さ・色)、Windows(DX12)での Play 確認は実装・検証済み。地面の POM は Editor(D3D12)で実装・撮影済み(下の「地面の POM」)。WebGPU の Chrome での通し再生(Range 206・キャッシュ)は確認済み(下の「WebGPU の確認」)。公開は済み(Pages・Release、下の「公開」。再生: https://alonecraft.github.io/Moon/WebGPU/index.html)。

## 範囲

VGのクラスタ移行は [共有indexの実装設計](VirtualGeometryIndexedTerrain.md) に従う。共通側の共有index・N=8/16/64対応はAssetsへ適用しているが、Moonの固定高さ格子・Cellごとの材質タイルはまだ対応していない。Moonの `GridQuads` は64、共有indexはOFFを維持し、材質担当との調整・同条件の写真と動画・接地確認を経てから切り替える。CosmicScaleでのネイティブ成功をMoonの受入結果とは扱わない。

- 月 1 つ。VG の地形(`PlanetHeightTerrainSource`)で描き、球のメッシュを持たない。位置・姿勢は Logical、描画の配置は `OmniPlanetPlacement`。
- 色も pack から届く(Cell ごとの BC1 タイル、階層 0〜4、1 タイル 128 画素 + 余白 2)。タイルは GPU の `Texture2DArray`(768 slice)に置き、Cell の draw の値(`_PlanetTileSlice`、`_PlanetTileMap`)で shader に渡す。自分のタイルが届くまでは最も近い祖先のタイル、無ければ灰色(偽の画像で埋めない)。pack より深い階層は階層 4 のタイルを拡大して使う(色の手続きの細部は無い。形の細部は下の「メッシュより細かい凹凸」)。
- 高さは pack(`.otp`)から届く。実データの階層(`MoonDefinition.PackMaximumLevel` = 4、1 quad ≈ 2.7 km)より細かい階層は、増幅ノイズ(波長 5 km 付近の細部、波長 1 m 以下の砂)で作る(CosmicScale の月と同じ規則)。
- カメラは台本(`MoonOrbitTour`、約 3 分)で、全球 → 斜め/極 → 降下 → 接地 → 上昇 → 遠景、と距離(5,000 km〜2 m)と俯角(6〜90°)を変えて回る。地面に近い区間は、地形の高さが届くまで時刻を止めて待つ(偽の地面を作らない)。
- 取得元は設定(`MoonStreamingSettings`)で決める: URL なら HTTP の Range、フォルダならファイル。ストアはメモリ + ディスク(persistentDataPath。ブラウザでは IndexedDB を背にしたファイルシステム)。擬似回線(遅延・帯域)を HUD のボタンで切り替えられる。

## 構成

`Assets/Omni/Demos/Moon/`
- `Runtime/`: `MoonDefinition`(定数)、`MoonStreamingSettings`/`MoonStreaming`(設定と組み立て)、`MoonStreamingSetup`(月の GameObject に接続)、`MoonWebProbe`(Web 版だけ、状態を 1 秒ごとにコンソールへ)、`MoonWebQuery`(Web 版の URL のクエリ `moon-packs`・`moon-lane` で取得元とレーンを上書き。取得元は `./`・`../` の相対 URL も可)、`MoonOrbitTour`(台本と内挿 `MoonTourMath`)、`MoonHud`。
- `Editor/`: `MoonPackBuilder`(LOLA → 6 面の高さの pack)、`MoonAlbedoPackBuilder`(LROC → 6 面の色の pack)、`MoonSceneBuilder`(`Moon.unity`)、`MoonPlayerBuilder`(WebGPU の Player。pack は含めず相対 URL にする)、`MoonPlayCheck`(batch で Play し、周回の主な段階を撮って通信・Cell・タイルを記録。`-moonDebugViews` で診断の表示)、`MoonAlbedoPackCheck`(色の pack のタイルと元の画像の比較)。開発用の操作は `Window > Omni Development > Menu Inventory`、batch は `-executeMethod`。
- シェーダーと材質はデモ共通(`Demos/Shared/Moon/Shaders/LunarTerrainVG.shader` + `.vgshader`、`Materials/LunarTerrain.mat`)。照明は URP の主光源(Scene の平行光源)。2026-11-19 に Moon 専用の `MoonTerrain.shader`・`MoonTerrainPass.hlsl`・`MoonPom.hlsl`・`MoonTerrain.mat` を消した。
- `Materials/MoonSky.mat`、`Moon.unity`。読み込みの設定 `MoonStreamingSettings.asset` はデモ共通の `Demos/Shared/Moon/Configuration` にある(2026-11-19 に移した。EarthToMoon も使う)。

ランタイム側(このデモの外): `Assets/Omni/Experimental/Core/VirtualGeometry/Streaming/Common/`(Core・Formats・Unity)、`Assets/Omni/Experimental/Core/VirtualGeometry/Streaming/`(`CellHeightGrid`、`StreamedCellHeightSource`、`StreamedPlanetHeightProvider`、`CellHeightPackBaker`、`StreamedTerrainConnector`、色: `CellTileCache`、`StreamedCellTileSource`、`CellAlbedoPackBaker`)。VG 本体には `PlanetCellMeshBuilder.BuildFromHeights/GridDirections`、`IPlanetCellHeightSource`(`PlanetHeightTerrainSource.CellHeights`)を足した。

### 高さの届き方
1. VG の選択が Cell を要求すると、`PlanetHeightTerrainSource` が `IPlanetCellHeightSource` に格子の高さ(外周 1 周を含む 67×67)を問い合わせる。
2. `StreamedCellHeightSource` は階層が pack の範囲内なら、その Cell の格子(`CellHeightGrid`)を `StreamingHost` に宣言する。届くまで Pending(選択は親の Cell を描き続ける)、届けば `BuildFromHeights` で頂点を作る。
3. 階層が pack より深い Cell は、階層 4 の祖先の格子を確保(pin)してから、`StreamedPlanetHeightProvider`(格子の双一次補間)+ 増幅で作る。確保した格子の外は NaN を返し、Cell は作られない。
4. pack に無い Cell、取得に失敗した Cell は Unavailable(作らない)。

## データと出典

- 元: `Assets/Omni/Demos/Shared/Moon/Data/lola-5760x2880-meters.bytes`(2026-11-12 に旧 PlanetSurface から移し、2026-11-19 にデモ共通の Shared へ移した。EarthToMoon と CosmicScale も使う)(NASA LRO LOLA、SVS 4720、5760×2880、約 1.9 km/画素)。色は `Demos/Shared/Moon/Textures/LrocGlobal4k.png`(NASA LRO LROC)。NASA の公開データ。出典は HUD に表示する。
- 色の pack: 面ごとに 1 ファイル、階層 0〜4(各面 341 タイル)、**実測 6 ファイルで 17.07 MB**(1 タイル 8.7 KB の BC1。元の LROC 4k = 4096×2048 は階層 4 のタイルの 128 画素/Cell に対して約 2 倍の余裕がある)。
- pack: 立方体の面ごとに 1 ファイル(`moon-height-f0..5.otp`)、階層 0〜4 の全 Cell(各面 341 Cell)。高さは 0.5 m 刻みの int16 を左隣との差で並べて Deflate。**実測: 6 ファイルで 13.7 MB**(1 Cell あたり約 7 KB)。生成物なので `Assets/StreamingAssets/MoonPacks` は追跡しない(`.gitignore`)。
- 1 Cell の情報量は元データの分解能が決める: 予測器(左、平面、MED、平均、2 次)を実データで比べても、圧縮は 12% 縮む程度で、サイズはほぼ変わらない(2026-10-19 の実測)。サイズは階層ごとに約 4 倍(推定: 階層 5 で約 55 MB、6 で約 220 MB、7 で約 880 MB)。
- 実効の解像度の上限は、**元データ(LOLA 16ppd)で決まる**。GitHub の容量ではない。より細かい元(LOLA 64ppd = 531 MB、LROC 16k = 953 MB。`Tools/Get-PlanetSurfaceOriginal.ps1`)を使うと階層 6〜7 まで焼ける。そのときは pack が数百 MB になり、Pages の 1 サイト 1 GB に収まる範囲に Web 版を絞る。

## 確認(2026-10-19、Unity 6000.6.6f1、EditMode)

- ストリーミングの中核・形式・ファイルストア: `Omni.Streaming.Tests`(同じソースを `dotnet test` でも通す。Unity 無しで先に検証)。
- VG との接続(ビット一致、継ぎ目、深い Cell の補間、面・祖先の端、pin、Fail Closed、`PlanetHeightTerrainSource` の統合): `Omni.Development.VirtualGeometry.Streaming.Tests`。既存の VG のテスト 141 件に回帰なし。
- Moon の台本・設定・実際のプロファイルでの高さの到着: `Omni.Moon.Tests`。
- 色のタイル(符号化、キャッシュの slice、祖先への代替、タイルの画素の向きとメッシュの格子の向きの一致): `Omni.Development.VirtualGeometry.Streaming.Tests`。
- 上の 4 アセンブリ(`Omni.Streaming.Tests`、VG Streaming、`Omni.Moon.Tests`、既存の VG)で 301 件合格、`OmniProductSceneLayoutTests` 8 件合格(2026-10-19)。

### Play の確認(Windows・DX12、batch、`MoonPlayCheck`)

周回の 10 段階(全球・高軌道・斜め・極・Tycho への接近・降下・低空・接地・上昇・遠景)すべてで、ストリーミングが 3 秒以内に落ち着いた(Pending 0、未準備の Cell 0)。**注(2026-10-21)**: この判定は Cell の生成待ち(子の生成中は親を描き続けるので未準備に出ない)を見ておらず、画像は分割の途中だった。今の `MoonPlayCheck` は `PendingGeneration` 0 と、選んだ Cell の階層の構成が変わらないことも待つ(接地で約 18 秒)。通信は合計 **172 回の要求、5.72 MB**(Range の結合で 597 回分を束ねた)、色のタイルは最大 304 / 768 slice が GPU に常駐。全球では実データの月が連続して見え(元の画像との差は BC1 の量子化誤差のみ)、地面に近づくと Cell が細かくなる。2 回目の実行(ディスクキャッシュあり)の要求減、擬似回線、Web は未確認。

### WebGPU の確認(2026-10-19、Chrome 155、NVIDIA の WebGPU アダプター、1280×720、ローカルの Range サーバー)

構成: Unity 6000.6.6f1 で WebGPU 単独・Brotli(`decompressionFallback`)・VG 用の URP 資産(Forward+、Renderer は新規なので SSAO なし)でビルド(`Tools/Build-MoonPlayer.ps1`、`MoonPlayerBuilder`、複製プロジェクト `G:\Unity\6.6\OmniMoon`、約 30 分)。**出力は 18.5 MB**(wasm 11.4 MB、data 7.9 MB)で、pack(31 MB)は含めず、`Build/Moon/MoonPacks/` をページの隣に置いて相対 URL(`../MoonPacks/`)で Range 取得する。配信は `Tools/Serve-MoonWeb.py`(206 を返し、要求を記録)、計測は `Tools/Invoke-MoonBrowser.mjs`(自前で起動した Chrome。コンソールの `[MoonProbe]`、通信、画像、IndexedDB を回収)。Web 版だけ `MoonWebProbe` が 1 秒ごとに状態を JSON でコンソールへ出す。

- **通しで描かれた**: 全球 → 高軌道 → 斜め → 極 → Tycho 接近 → 降下 → 低空 → 接地(高度 2〜3 m)→ 上昇 → 遠景の 10 段階を、周回 168 秒の間、停止なしで描いた(Failed 0、Unavailable 0、fps の中央値 100、最小 21〜42)。接地では砂の凸凹と地平線、全球では実データの月。画像は `Logs/Moon/Web/*/shot-*.png`(追跡外)。
- **Range 206**: 冷たい実行(IndexedDB 空)で pack への HTTP 要求 **899 件がすべて 206**(`Content-Range` も読めた。200 や 416 は 0 件)、サーバー側の送信 12.38 MB。うち 48 件は pack の先頭・目録(128 B 級)、残り 851 件が Cell の取得(HUD の「Downloaded 11.7 MB in 851 requests, 711 merged」と一致)。同時要求のサーバー側最大は 6(pack が 12 ファイルなので、同じ URL への直列化は起きていない)。
- **通信量の増え方**: 周回の時刻ごとの累積(MB / 要求数): 高軌道 0.55 / 26、斜め 2.2 / 107、極 4.1 / 239、Tycho 接近 7.8 / 518、降下 7.9 / 521。**降下・低空・接地(階層 4 より深い区間)ではほぼ増えない**(pack の最深階層の取得は Tycho 接近までに済み、それより細かい所は手続き)。上昇・遠景で 12.3 MB まで増える。GPU の色タイルは最大 710 / 768 slice、描いた Cell は最大 387。
- **IndexedDB キャッシュ(リロード後)**: 同じプロファイルで再読み込みすると、全周回で **Unity の要求 851 → 0、受信 12.27 MB → 0 B、`storeHits` 0 → 1570**(HTTP の pack 要求は 899 → 48。目録の取得はキャッシュしない)。60 秒区間でも 428 → 26 件、6.6 MB → 0.35 MB(`storeHits` 756)。IndexedDB(`/idbfs`、`OmniStreaming/Moon`)に 1818 ファイルが残った。
- **レーン(`moon-lane=1`)の A/B**(遅延 100 ms のサーバー、経過 90 秒まで、各 1 回): 未処理(Pending)の最大が 34 → 10 に減った程度で、同時要求の最大は両方 6。pack を面ごとの 12 ファイルに分けたので、既定(オフ)で足りる。GitHub Pages では逆効果の可能性(`StreamingSpike.md`)のため既定はオフのまま。
- **取り消された要求**: 冷たい実行で 6 件が `net::ERR_ABORTED`(pack 5 件は関心から外れた Cell の取り消し、wasm 1 件は読み込みの切替)。失敗ではない。

#### 実機で見つけた不具合(WebGPU のビルドで発見)

- **`MoonStreamingSettings` が MonoScript に結び付いていなかった**: クラスが `MoonStreaming.cs` の中にあり、Unity は ScriptableObject のクラス名とファイル名が違うと `m_Script` を結べない。設定資産が `m_Script: {fileID: 0}` で、読み込みが null になり、`MoonStreamingSetup` は既定の設定へ黙って替えていた(これまでの Windows の batch Play も、設定資産ではなく既定値で動いていたと思われる。値の違いは同時要求数 6 と 4 など)。クラスを `MoonStreamingSettings.cs` に分け、資産の `m_Script` を結び直した。回帰: `MoonSettingsAssetTests`(`Omni.Moon.Tests` 28 件合格、複製プロジェクトの EditMode、2026-10-19)。ビルダーが「設定資産がありません」で止まって気づいた。

#### Cell が 1 フレームだけ丸ごと黒く抜ける(2026-10-19、WebGPU の Chrome、ユーザーの録画で発見)

- **症状**: 周回の序盤(全球〜高軌道。高度 約 800km より上)で、月の大きな Cell(画面の面積 1.5〜6.8%)が 1 フレームだけ真っ黒に抜ける(前後のフレームは正常)。ユーザーの録画の 139 フレーム目(高度 2,908km)、私の録画でも同じ現象を再現(経過 45 秒までに 1 周回あたり 4〜7 回、面積 1% 以上。計測は連続フレームの保存と、前後のフレームより暗い領域の検出)。
- **CPU 側の数には出ない**: 描画 Cell 数・選んだ Cell 数・未準備 Cell は減らず(`MoonWebProbe` の毎フレームの計数)、選択は通っているのに描かれない。
- **否定した原因**: プールの容量不足(その時点の使用 slot は 46/935 程度)。GPU のオクルージョンカリング(`moon-occlusion=0` で切っても 6〜10 回で減らない)。頂点の生成の順序(生成の命令は描画の前に実行する作りで問題なし)。
- **原因(コードと前後比較で確認)**: 色タイルの転送の順序。`CellTileCache.Store`(`SetPixelData`)は Cell の描画の最中(`WriteProperties`)に走り、Cell の draw にはその frame に新しい slice の番号をすぐ渡す。GPU への送り(`Texture.Apply`)は描画の後(`PublishInterest`、`endContextRendering`)。**新しいタイルを置いた frame の描画は、まだ中身が空(BC1 では黒)の slice を読む**ため、その Cell が 1 フレームだけ黒くなる。
- **修正**: `CellTileCache` は、`Store` で置いただけの slice(`Apply` の前)を `TryGetSlice` で返さない(`IsUploaded`)。`StreamedCellTileSource.TryResolve` は、その frame は祖先のタイル(無ければタイル無し)で描き、次の frame から新しい slice を使う。テスト: `CellTileTests.ATileThatJustArrivedIsNotHandedOutInTheFrameItWasPlacedAndIsUsedFromTheNext`、既存の 2 件(置いた直後に取れる前提)は `Apply` を挟む形に更新。`Omni.Development.VirtualGeometry.Streaming.Tests` / `Omni.Moon.Tests` / `Omni.Streaming.Tests` の EditMode(複製プロジェクト)は 180/180 合格(新規 1 件の実行を結果 XML で確認)。
- **効果(前後比較、同じ手順・同じ区間、各 4 回)**: 穴(面積 1% 以上)の数 修正前 4・6・6・7 → 修正後 **0・0・0・0**。しきい値を 0.2% に下げても 修正後 0 回(修正前 5・7・7・7)。
- **別の種類の欠け(未修正)**: 周回の後半(高度 約 37km 以下)では、プールが満杯(935/935 slot。WebGPU の頂点バッファ 128 MiB の上限で絞られた値)になり、退避が 1 周回で約 6,000 回。この区間で「描いた Cell・選んだ Cell が 1〜3 個だけ 1 フレーム減って次のフレームで戻る」ことが約 270 回/周回(約 17,000 フレーム中。3 回で 267〜280、再現性あり)。満杯になる前後(50〜70 秒)と上昇中(130〜150 秒)に集中。目標画素を 16 に粗くすると退避は約 6,070 → 約 4,100、減る回数は約 270 → 約 170 になるが 0 にはならない。これは CPU の選択の段で 1 Cell が落ちていて(選択数も同じだけ減る)、上の色タイルの問題とは別。原因は未特定。`PlanetLayerSource` / `PlanetCellSelector` は 1019汎用VG のセッションも変更中で(選ぶ Cell 数の上限 `MaximumSelectedCells`、3bdd9bad)、そちらと調整する。地面に近い区間の小さな Cell の穴は面積が小さく、前後比較の検出(接地付近は地面の細かい揺らぎの誤検出が多く、面積 0.5〜1% 以上に絞った)では拾えていない。この区間で修正後に黒い Cell が出ないかは、画像の検出では未確認。

#### WebGPU で未確認(事実として扱わない)

- **最初の再読み込みでキャッシュが 0 回だった実行が 1 回あった**(プロファイル A。全周回の冷たい実行の直後の再読み込みで `storeHits` 0、Unity の要求 851 件のまま)。同じ手順を 3 つの新しいプロファイル(B: 60 秒区間 2 回の再読み込み、C: 全周回)で繰り返すと、すべて効いた。原因は未特定。手がかりは、`FS.syncfs` が最大 10 本重なって走る警告(「N FS.syncfs operations in flight at once」)が冷たい実行で 19 件出ていたこと。そこで `OmniStreaming.jslib` の保存を同時 1 本に直列化した(実行中に呼ばれたら、終了直後にもう 1 回だけ走らせる)。**直列化後**は新しい 2 つのプロファイル(E・F)で「冷 → 温 → 温」を全周回で測り、重なり警告は 0 件、再読み込み 4 回すべてで Unity の要求 850 件 → 0、`storeHits` 1581〜1584 だった。**ただし直列化の前も 4 回中 3 回は効いていたので、これで A の失敗が直ったとは言えない**(重なり警告が消えたことだけが確認事項。失敗が再発するかは見続けるしかない)。
- ストリーミングが待機した(「Waiting for terrain」)回は、ローカル配信では 0 秒だった。遅い回線(HUD の Slow network ボタン、遅延 100 ms のサーバーでの接地区間)の待ちは測っていない。
- 本物のホスト(GitHub Pages、omni-data の Release)からの取得、Firefox・Safari、背面タブ、`pagehide` 時の保存、WASM ヒープ・IndexedDB の容量、見た目の Windows との比較、WebGPU での POM の時間は未測定。
- ビルドのログとブラウザのコンソールに `[Omni][Scene BRG] No active Scene BRG manifest entry is available.` が 1 回(このビルドは BRG sidecar が Disabled)。描画への影響は見えていない。

### 実機で見つけた不具合と原因(再発防止)

- **Cell の境界で色の明るさが段になる**(全球で、右側の Cell だけ別の場所の色): 色のタイルの slice を `SAMPLE_TEXTURE2D_ARRAY` へ **`(uint)` の動的な値で渡すと、D3D12 で奇数の slice が別の slice に化けた**。同じ shader で index を `round(float)` に替えただけで正しくなる(A/B で確認)。タイルの中身(CPU/GPU)、slice の割り当て、UV の写像は正しかった(診断: `-moonDebugViews`、`MoonAlbedoPackCheck`)。slice は float のまま渡す(`MoonTerrainPass.hlsl`)。
- **目録の答え待ちのまま関心から外れたキーが、Pending で残り続けた**(統計の pending が 3 のまま、Play の「落ち着いた」判定が時間切れ): `StreamingHost.Prune` が Pending を一律に残していた。取得も展開も始まっていない Pending の記録は、保持期間の後に消す(テスト `AKeyDroppedWhileItsCatalogAnswerWasPendingDoesNotStayPendingForever`)。

## 未了(正直な状態)

- **色の解像度**: 色の細部は LROC 4k(約 11 画素/度)で頭打ち。テクセルが画素より小さくなるまでの詳細化は、より細かい元(LROC 16k = 953 MB)の取得(ユーザーの承認が要る)と、階層 5 以上の色タイルが要る。今の地面に近い区間は、色が拡大されて平坦に見え、手続きの色の細部はまだ無い(形の細部は POM と「メッシュより細かい凹凸」)。
- **POM**: 実装済み(下の「地面の POM」)。Player・WebGPU・実 GPU の時間は未測定。
- **WebGPU 実機**: ローカルと公開サイト(GitHub Pages)での通し再生は確認済み(「WebGPU の確認」「公開」)。Firefox・Safari、キャッシュが効かなかった 1 回の原因(syncfs の直列化後は再発していないが、原因とは確定していない)、遅い回線での接地の待ちは未了。Pages で Chrome の HTTP キャッシュが同時 Range 要求と干渉して失敗する件は未対策(「公開」)。
- **公開**: 済み(2026-10-19、下の「公開」)。Actions は未設定。
- HUD の見た目の確認と、Windows Player ビルドでの確認。

## 星空・地平線・Timeline・HUD(2026-11-14、Editor の D3D12 で確認)

- **背景の星空**: 背景を黒一色から星空にした(`Materials/MoonSky.mat`)。SolarSystem・EarthToMoon と同じデモ共通の部品(`Demos/Shared/Sky` の `SolarSky.shader` と実在の恒星の表)で描く。向きは回転なし: 月の北極は黄道の北極から約 1.5 度しか傾いていないので、月のワールド(+Y = 月の北極)をそのまま黄道座標とみなす。経度 0 の真上にどの星が来るかは、月が約 27.3 日で一回転するので決まった値は無い。穴の検出(`MoonPlayCheck` の `-moonBackground magenta`)は、背景を単色に戻して行う。
- **地平線を見せる**: 周回の台本のまま下を向くと、地面だけで画面が埋まる区間があった(Tycho への接近から上昇まで)。台本の経路では、地平線(目から見た球の縁)が画面の上端より `MoonTourMath.SkyBandDegrees`(10 度)以上下に来るよう、下向きの角度を抑える(`HorizonPitchLimitDegrees`、`KeepHorizonInView`)。上限から 2 度以上離れた角度は変えないので、月の全体を見る高い所は台本のまま。検査用の固定の姿勢(`ManualPose`)は抑えない。HUD の数値と同じ姿勢を使う。地平線は平均の球で求めるので、Tycho の底のように周りが高い所では、縁の山が空の帯の一部を隠す(Play で撮った 12 枚では、どれも空が見えた)。
- **Logical の Timeline（アセットが正本、2026-11-15）**: 経路は `Timeline/MoonOrbitTour.playable` の `LogicalKeyframeTrack` のクリップ 1 本のキーが正本（標準の Animation クリップのキーと同じく、時刻と値がアセットにある）。キーは経由点 15 個で、チャンネルは `latitude, longitude, altitude, heading, pitch`（double）、名前は区間の名前。クリップを動かす・Clip In・速さ・キーの値（Inspector）を変えると、経路が変わる。経由点の間の補間（単調な 3 次エルミート、`MoonTourMath.Evaluate`）は周回の部品（リグ）が持つ。アセットが無い・不正なら、エラーを 1 回出して周回しない（コードの値へ戻らない）。既定値 `MoonTourDefaults` は、アセットを最初に作るとき（`MoonSceneBuilder.EnsureTimelineAsset`）だけ使う。再生位置は `LogicalTimelineClock` が持ち、地形待ちと減速はこれまでどおり `MoonOrbitTour` が決める。Timeline ウィンドウのスクラブは、高度を平均の半径から測った姿勢でカメラを動かし、プレビューを終えると元の値へ戻る（`ILogicalTimelinePreview` で Logical Transform・Transform・RadialCamera を登録）。
- **HUD**: 表示を UI Document から PanelRenderer(Unity 6.6 の後継の部品)へ移した。UI は PanelRenderer が作り直すたびに組み直す。
- **作り方**: 保存済みの Scene へは `Tools/Invoke-Moon.ps1 update-scenes`(Moon に星空・Timeline・HUD を当てて保存。地形などは作り直さない)。Edit Mode の確かめは `timeline-scrub:<秒>`。新しく作るときは `MoonSceneBuilder.Build` が同じ構成にする。
- **確認**: Moon の EditMode テスト 96 件合格(足したテスト: 地平線の帯、抑え方の性質、星空の材質と Scene、クリップの並び、Scene の Timeline と PanelRenderer)。Editor の D3D12 で Play し、20 秒ごとに 12 枚撮って(`Logs/Moon/SkyHorizon/`)、全景・接近・低空・1 cm・上昇の全てで星空と地平線と HUD を確かめた。Play 中の `[Moon]` のエラーは 0。Player(Windows・WebGPU)と `MoonPlayCheck` の batch は未確認。

## Edit Mode の本物の地形(2026-11-15)

利用者の指示: Timeline ウィンドウのスクラブで、Moon(汎用版)にも本物の地形(ストリーミングの高さと色)を見せる。以前は、汎用版の地形の部品(`VirtualGeometryGeometryRenderer`)と、それへ形と材質を渡す `MoonStreamingSetup` が Play の間しか動かず、Edit Mode では月が描かれなかった(星だけが動いた)。Surface 版(OldMoon)は、Edit Mode では高さ 0 の球だった。

- **始めと終わり**: `MoonStreamingSetup` を Edit Mode でも動かし(`[ExecuteAlways]`)、`OnEnable` でストリーミングと地形を用意し、`OnDisable` で全てを片付ける(ストリーミング、地形の接続、色のタイル、汎用版の GPU の資源)。`OnDisable` は、スクリプトの読み直し・Play へ入る・Scene を閉じるときに呼ばれるので、Editor に資源やスレッドを残さない。Play では今までどおり `Awake`/`Start` で用意する。
- **Scene を汚さない**: Edit Mode で足す部品(ストリーミングを進める `StreamingBehaviour`、高さと色をつなぐ `StreamedTerrainConnector`)は、隠した保存しない GameObject(`HideFlags.HideAndDontSave`)に置く。Scene に保存されず、変更扱いにもならない。
- **進め方**: Edit Mode の Update はフレームが回らないと呼ばれないので、読み込みや組み立ての途中(高さの要求が残っている、組み立てを待つ Cell がある、カメラが動いた直後)だけ、次のフレームを頼む(`EditorApplication.QueuePlayerLoopUpdate`)。落ち着いたら止まり、Editor を回し続けない。Core の `StreamingBehaviour`・`StreamedTerrainConnector`・`VirtualGeometryGeometryRenderer` も Edit Mode で動かす(どれも Scene に保存されず、用意する部品が足したときだけ動く)。
- **カメラの高さ**: スクラブの姿勢は、地形の高さが届いていれば Play と同じく地面から測る(低い区間が地面に埋まらない)。届いていなければ平均の半径から測って見せ、届いたら同じ時刻で置き直す。足元の精密な接地(Play の接地の待ち)は Edit Mode では行わない。
- **Edit Mode のカメラの置き場所(2026-11-24)**: 保存するカメラの姿勢は、周回の経路の始め(0 秒、高度約 5,000 km)にする(`MoonOrbitTour.PlaceAtRouteStartForEditing`。`MoonSceneBuilder.Build` と `update-scenes` が保存の前に呼ぶ)。以前は月の中心(原点)のまま保存されていて、Edit Mode では月を内側から見るので、Game View も Scene View(位置を同期)も星しか写らなかった(区画は描かれていたが、面が裏向きで見えない)。Play では今までどおり `Start` が経路の始めへ置き直す。試験は `MoonTourTimelineTests.TheEditModeCameraIsPlacedAtTheRouteStartOutsideTheMoon`。
- **止める口**: `MoonStreamingSettings` の Edit Mode の地形(既定で有効)を切ると、今までどおり Edit Mode では用意しない(重いとき・切り分け用)。
- **確認(2026-11-15、Editor の D3D12)**: 利用者が Editor を前面にして Moon でスクラブし、地形が出ることを確かめた。Edit Mode の用意の後、高さのタイル 807 件が届き、汎用版が Cell を描いた(診断の `Tools/Invoke-Moon.ps1 edit-state`)。Scene は変更扱いにならない。Play へ入ると Edit Mode の物を片付けて用意し直し(55 Cell を描いた)、Edit Mode へ戻るとまた用意する。OldMoon も同じく用意される。`run-moon-tests` 97 件が合格。
- **注意**: Edit Mode のフレーム(`Time.frameCount`)は、Editor が前面に無いと進まない(自動化で背面のまま操作したときは 0 のまま)。そのとき地形の要求も描画も進まないので、背面の自動化では Edit Mode の見た目を確かめられない。前面で読み込みが進んだ後なら、`edit-capture:<名前>`(カメラを RenderTexture へ描く)にも VG の月が写る(2026-11-24 に確かめた)。

## 【記録・2026-11-19 にやめた】地面の POM(視差オクルージョンマッピング)

> 利用者の判断(2026-11-19): POM は使わない。足元は「粗層を頂点の本物の高さにする変位」と「メッシュより細かい凹凸の法線」で描く(下の「粗層を Cell の頂点の本物の高さにする実験」で比べた B)。共通のシェーダーに POM は無く、Moon 専用の `MoonTerrain.shader`・`MoonPom.hlsl`・細層・微層のデータ(`MoonPomHeightFine/Micro.bytes`)・それを作る道具は消した。粗層(`MoonPomHeight.bytes`)は変位の高さ場として今も使う。この節と下の POM の記述は、やめた理由と測定の記録として残す(現行の仕様ではない)。


目的: 地面の近く(目の高さ 0.3〜30 m)で、頂点が表せない細部を足して平坦に見えるのを直す。根拠は `DevelopmentDocs/Plans/History/PomSpike.md`(Radial 下でも成立。方式 2 = 論理視線で追跡し、交点から `OmniRadialResolveFragmentDepth` で SV_Depth を書く)。

### 高さの出どころ: 小さな高さテクスチャ(手続きノイズを shader に置かない)

決めた: `MoonPomHeightBuilder` が Editor で作る、継ぎ目なく繰り返す高さテクスチャ(RHalf、1024²、1 周期 2.048 m = 2 mm/テクセル、ミップ全段)。`Assets/Omni/Demos/Moon/Resources/MoonPomHeight.bytes`(生のバイト列)から実行時に Texture2D を作り、global `_MoonPomHeight` にする。無ければ POM は無効(Fail Closed)。

理由:
- VG の細部は `PlanetAmplifiedHeightProvider`(double、惑星座標÷波長 ≈ 10⁹ 周期)で、float の GPU(WebGPU は f64 なし)では同じ位相を再現できない。手続きノイズを shader に置いても頂点側のノイズとは別物になる。
- POM は 1 画素あたり最大 128 層 × 2 回(DepthOnly と ForwardLit)追跡する。テクスチャ 1 回の読み込み/層に対し、手続きの勾配ノイズは octave 数倍の演算になる。
- ミップで遠方の帯域制限が自動で効く(手続きは octave の重みを手で付ける必要がある)。
- WebGPU: `SAMPLE_TEXTURE2D_LOD` をループ内で使う(画面微分に依存しない)。RHalf(r16float)は WebGPU の基本機能で filterable。R32F(スパイクの形式)は拡張が要るので使わない。R16 unorm も拡張が要るので使わない。
- POM の高さバイト列は Resources から読み、実行時に Texture2D を生成する。`MoonStreamingSettings` は同名の独立した C# ファイルに定義され、設定 asset は有効な MonoScript 参照を持つ。Editor で Scene 再読み込みを無効にした場合は、Awake より設定の復元が遅れる場合に備え、Start でも未初期化時だけ初期化する。

中身(実寸 m の高さ場を作ってから 0〜1 に正規化): 半径 3〜16 cm の小クレーター 600 個(累積数 ∝ r⁻²、深さ/直径 ≈ 0.18 × 風化 0.4〜1、縁の盛り上がり)+ 周期的な勾配ノイズ(波長 4 mm〜0.5 m、Hurst 0.55)。実寸の山谷の差は 8.8 cm、深さは `MoonDefinition.PomDepthMeters` = 3 cm に縮めて使う(アポロ 11 の足跡写真の土の質感に合わせた値。下の「実写との比較」。以前の 6 cm は暗い穴が多すぎた)。

**物理的に整合した細部ではない(正直な位置づけ)**: Moon の砂の増幅(`RegolithAmplitudeMeters` = 5 cm @ 波長 1 m、Hurst 0.8)のうち、頂点の間隔より細かい残差(`ResidualDetailMeters`)は、目の高さの近景で数 mm 以下で、視差としてはほぼ見えない(`ParallaxMeasure` の測定とも矛盾しない)。見える凹凸にするため、頂点側の増幅とは別に、cm〜10 cm 規模の小クレーターを足した「デザイン上の追加の起伏」である。CPU の地面の高さ(接地・`TrySampleHeight`)には入らない。差は面からの凹みだけ(最大 3 cm)で、凸は作らない(頂点の bounds の外に出さない)。平均で約 1.1 cm(1 − 平均の高さ 0.62 の 3 cm 分)面より沈むが、距離フェードで 0 に戻るので段は出ない。

### Cell に合わせた座標(基準点を使わない)

- Cell の物体空間は「Cell の原点からの差」で、軸は惑星の基底(Cell ごとの回転・縮尺は無い。`OmniPlanetPlacement.Describe` は惑星の基底を全 Cell に使う)。視線は `OmniRadialObjectToLogicalViewDirection`(面→目)を、`OmniRadialInverseDirection(OmniRadialBasis(), …)` で物体空間へ戻す(Radial 無効時は `TransformWorldToObjectDir`)。縮尺 1(物体空間の単位 = m)を仮定する。
- 頂点の UV は面の座標を float で持つので、深い階層(1 quad 2.5 mm)では 0.16 m 刻みに量子化され、使えない。そこで高さテクスチャの座標 w を、面の座標 (X+u)/2^L に比例させ(`w = 面の座標 × (π/2·R / 周期)`)、Cell の原点の w を double で求めて wrap した値(`_MoonPomPhase`)と、地面に沿った変位を w の差に直す双対基底(`_MoonPomDualU/V`、単位球面の値を shader が `_PlanetCellUp.w` で割る)を `MoonCellProperties`(既存の色タイルの供給元に重ねた `IPlanetCellPropertySource`)が Cell ごとに書く。隣の Cell・別の階層は同じ面の座標から出るので境界で連続する(`MoonPomMappingTests` で確認)。立方体の面の境界(辺)では連続しない(模様がそこで切れる。月全体で 12 本の線)。
  - 当初は VG の基準点(`SetReferencePoint`、`_PlanetCellRef`)を考えたが、周回の台本は接地後に数 km/s で動くので、固定の基準点では数百 km 離れて float の精度が尽きる。基準点方式は採らなかった。
- 追跡は面(補間した頂点の法線 n を通る平面)の下へ凹む高さ場として、線形探索(最大 128 層、仰角が高いほど減らす)+ 二分法 4 回。w は地面に沿った(up に垂直な)射影、潜る深さは n に沿って測る。浅すぎる視線は下降の速さを 0.04(約 2.3°)で頭打ちにする。
- 有効にするのは地面の近くだけ: 目から面までの論理距離で、深さを `PomFadeStartMeters`(12 m)から `PomFadeEndMeters`(40 m)にかけて 0 に落とす(0 になったら追跡しない)。高度でなく距離で決めるので、高度による急な切替は無い。
- 深度: 3 パス(ForwardLit・DepthOnly・DepthNormals)が同じ追跡関数を同じ入力で呼び、`precise` で揃える。LOD は画面微分でなく距離から決める(パスごとの微分の差で交点が変わり、Depth Priming の ZTest Equal で穴になるのを避ける)。交点で `OmniRadialResolveFragmentDepth`。POM が無効な画素は従来の頂点の補間した位置のまま。
- 見た目: 交点の高さ場の傾きを法線に足す、谷を暗く(`PomCavity` 0.5)、自己影(交点から太陽へ 12 歩、縁は深さの 1/8 で滑らか、太陽の向きが面に対して低いときは長さ 1 m で頭打ち)。DepthNormals の法線(SSAO 用)は面の法線のまま。

### 確認(2026-10-19、Unity 6000.6.6f1、Editor の D3D12、RTX 4060 Ti、batch。`TestResults/Streaming/moon-pom/`)

- 単体: `MoonPomMappingTests`(Cell の座標系が面の座標から決まる w を 2 mm 以内(許容 1e-3 周期)で再現・隣の Cell・別の階層と境界で連続・双対基底が地面の面内)を含む `Omni.Moon.Tests` 28 件合格。
- 画像(1280×720、姿勢固定の 7 か所、POM 有無): `compare/pom2-*.png`(左 OFF / 右 ON)。ON は目の高さ 1.7 m 以内で小クレーターの凹凸・谷の暗さ・影が出て、12〜40 m で滑らかに元の面へ戻る。**見た目の説得力は人の目の判断(画像を提示済み)。**
- 穴(Depth Priming): 背景を洋紅にして、地面の中に洋紅が残るかを数えた(`-moonBackground magenta`)。POM 有・無・Radial 有・無のどれも 7 姿勢で 0 画素(3 パスの追跡の一致と LOD の距離化が効いている。画面微分の LOD は使っていない)。
- 継ぎ目: `-moonView 8`(交点の高さ)で、Cell の境界(階層が変わる所を含む)に段・線は見えない。立方体の面の境界は今回の姿勢の近くに無く、未確認(原理上は連続しない)。
- 遠方のエイリアシング: 距離 12〜40 m で深さを 0 に落とし、LOD はテクセルと画素の比から決めるので、地平線側のちらつきは静止画では見えない(動画・動かしながらの確認は未了)。
- Radial 有効/無効: 無効(`RadialCamera.enabled = false`)でも描かれ、穴は 0。目の高さ 1 m 以上で姿勢が揃う look60/hover25 は、有効と無効の画像の平均絶対差が 0.9/0.01(8 ビット)。stand8・flight10 などは無効側のカメラの Unity Transform が惑星の大きさ(1.7×10⁶ m)の float で、地平線が傾き、遠方の Cell が消えるので、画像が一致しない(POM の有無とは無関係: POM 無しでも同じ。near 平面 0.3 m が目の高さ 0.3 m と重なる crawl3 は、POM 無しの無効側だけ地面が欠ける)。無効側は「描かれて穴が無い」までの確認で、画像の一致は look60/hover25/down85 だけ。
- 周回: 通常の周回(POM 有)は 10 段階すべて落ち着いた(最初の段階は 659 フレームで同数。時間は 4.1 s 対 3.0 s と環境の負荷で揺れる。他の段階は同等以下)。通信は 176 要求・5.73 MB。
- 時間(2560×1440、`camera.Render` を 30 回 × 5 組で読み戻して同期、最小値、POM 無し → 有り、影は有りの値): look60 6.97 → 7.22 ms、down85 4.81 → 6.04 ms(影を切ると 5.58 ms)、crawl3 24.13 → 25.48 ms。地平線の見える stand8・hover25 は CPU(VG の選択・カリング、約 22〜29 ms)が支配的で差が出ない。1 画素あたり最大 128 層の探索だが、面が最上面で平均の高さが 0.62 付近なので、平均は浅い層で当たって早く終わる。**SV_Depth による Early-Z の損失は、この shader が元々 3 パスとも SV_Depth を書いているため POM で増えていない(増えたのは追跡の演算とテクスチャ読み込み)。** ただし Editor・D3D12・1 GPU の値で、Player・他の GPU・WebGPU では未測定。

### 未検証(測っていない。事実として扱わない)

- **Player**(Windows ビルド)と **WebGPU**。WebGPU は RHalf(r16float、filterable)・ループ内の `SAMPLE_TEXTURE2D_LOD`・`precise` を使うが、コンパイルも実機の見た目も未確認。WebGL2/GLES は元から対象外。
- **立方体の面の境界**での模様の切れ(原理上は連続しない)。
- **動かしながら**の見た目(ちらつき、LOD の切り替わり、周回の接地付近の高速移動)。静止画のみ。
- 自己影の見た目の妥当性(12 歩・縁 1/8 深さの固定の設定。深い谷の影は真っ黒に近い: 大気が無く環境光が小さい設定のため。人の目の判断が要る)。太陽が低い向きでの縁の再現。
- SSAO(DepthNormals の法線は面のまま)、他の影(ShadowCaster)との相互作用。
- 目の高さ 0.3 m 未満(near 平面との関係)と、地面の近くの別のカメラ(Scene View)。
- 高さテクスチャの繰り返し(周期 2.048 m)の見え方: 最大のクレーターを半径 16 cm に抑えて目立たなくしたが、遠くから見た規則性は未評価。
- 距離 12〜40 m・谷の暗さ 0.5 は、見た目で決めた初期値(`MoonDefinition.Pom*`)。深さは実写に合わせた(下の「実写との比較」)。
- 縮尺が 1 でない惑星(`transform` のスケール)での深さの単位。Moon は 1 を仮定。

検査用の引数(`MoonPlayCheck`。メッシュより細かい凹凸の引数は上の節): `-moonGround`(姿勢を固定して 7 か所を撮る。`-moonPose a,b` で選ぶ)、`-moonPom off`、`-moonPomDepth <m>`、`-moonPomSteps <n>`、`-moonPomShadow off`、`-moonRadial off`、`-moonView <mode>`(8 = 交点の高さ、9 = 重み・座標系・有効)、`-moonBackground magenta`(穴の検出)、`-moonOut <folder>`。実行: `Tools/Invoke-MoonBatch.ps1 -Method Omni.Moon.Editor.MoonPlayCheck.RunCommandLine -LogName <名> -moonGround …`。

## メッシュより細かい凹凸(2026-10-21、Editor で確認、Player・WebGPU は未確認)

ユーザーの観察「近づくと時間とともに分割が見え、あるところで止まる」の原因と対処。

### 原因(測定)
- 分割は上限(L26)ではなく、目標の 4 画素で止まる(設計どおり)。Editor・D3D12・batch の `MoonPlayCheck` で、全段階で真下の quad が 2.3〜4.4 画素、starve 0(接地 3.2 m で L21 = 2 cm、低空 10 m で L20、降下 113 m で L16)。
- 止まって見えるのは、増幅(`PlanetAmplifiedHeightProvider`)が、波長が quad の 4 倍(約 16 画素)より短い octave をメッシュから落とし(`BandWeight`)、その帯域を描くものが無かったため。2026-10-19 の画像は足元が平らで遠くだけ起伏があった。
- 分割には時間がかかる(接地の姿勢で落ち着くまで約 18 秒)。Cell が切り替わると、落としていた帯域が急に現れる。

### 方式
- CPU の `PlanetGradientNoise` と同じ値を返す GPU 版 `Assets/Omni/Experimental/Core/VirtualGeometry/Shaders/PlanetGradientNoise.hlsl` を使う。格子番号は 64 ビット(uint2)。惑星の座標 ÷ 波長は 10^9 周期になるので、Cell の原点の格子番号と端数は CPU が double で求める(`PlanetNoiseLattice`、48 ビットを 24 ビット × 2 の float)。shader は原点からの差だけを float で足し、細かい octave は 2 倍を正確に繰り返して作る。
- `MoonCellProperties` が Cell ごとに、2 層(細部・砂)の格子(`_PlanetNoise{0,1}{A..D}`)を書く。
- **陰影**(ForwardLit): メッシュが落とした octave(重み 1 − BandWeight)と、頂点の法線(2 quad 幅の中心差分)が弱めた分(1 − BandWeight·sinc)の勾配を、法線へ足す。画素の大きさの 2〜4 倍の波長で消す。画素の大きさは「距離 × 画素の角度 × 伸び」で、伸びは球面の法線に対する視線の 1/cos(20 倍まで)。
- **POM**: 高さ場 = 小クレーターのテクスチャ + メッシュが落とした帯域(頂点で 0 にせず、位置だけで決める。ユーザーの決定)。帯域は画素ごとの面の変位として入れる。帯域の上界 bound だけ面を下げた所から、帯域の高さだけ戻した面で、テクスチャの凹みを探す。
  - 帯域どうしの遮り合いは表さない(層ごとに noise を評価すると負荷が数十倍)。
  - 視線が浅いとき(球面の法線に対して 8.6° 以下)は変位を入れず、23.6° 以上で全部入れる。
- 切り替え: `MoonStreamingSetup.DetailEnabled`、`DetailCompensate`、`DetailMinimumWeight`(既定 0.12)、`PomResidualPixelScale`。検査の引数は `-moonDetail off|nocomp`、`-moonDetailMinWeight`、`-moonPomResidualPixel`、`-moonPixels`(目標の画素)、`-moonPop`/`-moonPopSave`(固定した姿勢で分割の間の frame の変化)。

### 確認(Editor・D3D12・RTX 4060 Ti。VG は HEAD に、この作業のファイルを足した複製 `G:\Unity\6.6\OmniMoon`)
- GPU と CPU の一致: `PlanetGradientNoiseParityTests`(5 件)。最大の差は、値 1.25e-7、Cell の層の和 7e-6(相対)、隣の Cell・親の格子 8e-6。ハッシュの順を崩した変異で GPU の 2 件が落ちる。
- **注意(2026-10-21)**: 次の 3 つ(粗いメッシュとの比較、分割の途中の frame の変化、旧の穴・描画時間)は、`Moon.unity` が RadialCamera を無効で保存していた状態(`fbdd4d21` が無効で保存。20:15 に有効へ直した)の Editor で取ったもの。Radial なしの標準カメラで、実際の Moon の描画(Radial 有効)とは違う。Radial 有効での穴・描画時間は下に取り直した。
- 粗いメッシュ(目標 16 画素)と通常(4 画素)の見た目の差は、補完で 7 姿勢すべて縮む(低周波の差 look60 3.01 → 1.65、stand8 1.61 → 1.35、POM なし。Radial なし)。
- 分割の途中の frame の変化: 局所の大きな切り替わり(低周波 > 8)は、POM なしで 22 → 16 回。POM ありでは 46 → 47 回で変わらない。細かい粒の変化の合計は増える(細部が増えた分)。Radial なし。
- **Radial 有効**(Editor・D3D12、`-moonStepTimeout 150`): Depth Priming の穴は、洋紅の背景で 7 姿勢すべて 0 画素(地面の割合 62〜100%)。Radial 無効での 0 画素も同じ。
- **Radial 有効の描画時間**(2560×1440、`-moonTiming`、補完あり ÷ なし): stand8 20.7 / 15.6 ms、crawl3 21.1 / 16.1、crouch15 22.9 / 15.6、look60 18.9 / 12.5、down85 14.2 / 9.0、hover25 23.0 / 17.5、flight10 15.7 / 14.9。補完で +0.8〜+7.3 ms。Radial 有効では地面の近くで約 1,200 Cell を作る(Radial なしの約 300 に対して)。落ち着くまで 40 秒を超える姿勢がある(`MoonPlayCheck -moonStepTimeout`)。
- 遠くの丘の四角いモザイク(下の「遠くの丘のモザイク」)と、その修正の確認。
- 描画時間(2560×1440、Radial なし): 補完ありは補完なしより約 +5〜7 ms(別の Unity が動いていて、同じ条件でも 4 ms ほどばらつく)。noise の勾配を `switch` から分岐なしの式にして約 1.5 ms 減った。

### 踏んだ落とし穴
- 浅い視線で粒が乱れた: 画素の大きさを距離だけで見積もると、画素より細かい波長が残る。伸びを掛けて直した。
- POM に帯域を入れたら、引き伸ばし・段・横の筋が出た: 面を下げる量(bound)と変位の画素の大きさに、凹凸のある補間法線から求めた伸びを掛けていて、画素ごとに跳んだ。POM 側は伸びを掛けない画素の大きさにし、陰影側の伸びは球面の法線で決めて直した。勾配での外挿と、画素ごとの変位そのものは原因ではなかった(外しても残った)。

### 遠くの丘のモザイク(2026-10-22)
- 症状: Radial 有効の Moon で、遠くの丘(数 km 先)の陰影が、遠近で歪んだ四角いブロックのモザイクに見える(Windows の Player でも同じ)。
- **色ではない**: 診断表示(`-moonView 1`、照明なしの色)では、同じ範囲はなめらかな白(四角い継ぎ目なし)。モザイクは陰影、つまり形の法線にある。
- **原因**: 焼いた階層(L4、1 quad ≈ 2.7 km)より細かい Cell の高さを、確保した L4 の格子から**双一次**で補間していた(`StreamedPlanetHeightProvider.Interpolate`)。双一次は格子点で傾きが跳ぶので、格子の 1 マスずつが平らな面になり、陰影が四角く割れる。
- **修正**: 双三次(Catmull-Rom)で補間する。格子点では焼いた値を通り、傾きが連続する。確保した格子の外周 1 周の外へ出る 4×4 の参照だけ、端の値で止める。CPU の接地の問い合わせも同じ関数なので、描く頂点と一致したまま。
- 確認: `DeepCellStreamingTests.HeightsFinerThanTheBakedLevelHaveNoSlopeKinksAtTheGridNodes`(格子点の前後の傾きの跳びが、2 階差の 5% 未満)。線形へ戻した変異でこの 1 件だけ落ちる(49 件中)。既存の補間の精度の検査(解析的な高さとの差 1 m 未満)も通る。Editor の画像(Radial 有効、0.3 m の姿勢)で、遠くの丘の四角い継ぎ目が消えた。
- 範囲外: 100 m〜数 km のクレーターの層。丘がなめらかなだけで、のっぺりして見える帯域は残る(「低解像度の補完」の設計案)。

### 未了・未確認
- WebGPU(負荷を減らす必要がある)。動かしながらの見た目(静止画と、姿勢を固定した分割の途中の frame のみ)。
- Windows の Player(D3D12、Radial 有効): 周回 10 段階と固定 7 姿勢が描かれ、周回は 177 秒で完走(地形待ち 0 秒、取得失敗 0)。fps は 1 秒ごとの値で中央値 265、下位 5% が 66、最小が 2(最初の版。キャッシュが冷たい初回の実行)。接地は L24(1 quad 2.5 mm)まで分割。双三次の補間を入れて作り直した Player(同じ周回): fps は中央値 373、下位 5% が 95、最小が 60、遠くの丘の四角いモザイクは消えた(画像で確認。キャッシュが温まった 2 回目の記録で、取得 0)。最小 2 は、この版では出ていない(原因は特定していない)。初回の記録は 367 fps で周回が地形待ちのまま止まった(経路の下の高さ格子が、Cell を作り終えると確保が更新されず手放された。`StreamedCellHeightSource.RequestGridAt` を経路が毎 frame 呼ぶように直した。`ReadersKeepTheGridUnderAPointPinnedWithRequestGridAt`)。
- 全球〜高度 6 km 以上が真っ黒になる退行は、`fbdd4d21` が `Moon.unity` の RadialCamera を無効で保存したことが原因で、`Moon.unity` の 1 行で直った(別のセッション)。

## 目の高さ 1 cm までの接近と、実写との比較(2026-10-23、Editor・Windows Player・WebGPU)

### 接近(1 cm まで)
- 経路: Ground(2 m)→ Close(10 cm)→ Crawl(1 cm、10 秒)→ Crawl look(向きを変える)→ Rise(まっすぐ 20 m まで)。水平は動かさない(1 cm では地面が流れ去る)。
- `MoonDefinition.MaximumLevel` = 30(1 quad ≈ 0.04 mm。1 cm の目の 1 画素は約 0.0145 mm)。論理 near は `Max(0.1 mm, 高度 × 1%)`(以前の下限 5 cm では足元が切れた)。`HeightShiftThresholdMeters` = 0(接地付近の Cell は常に原点を持ち上げる)。
- 経路の速さは、細かい Cell が目標の階層に追いつくまで 0.15〜0.4 倍に落とす(止めない)。足元の格子は `RequestGridAt` で毎フレーム確保し続ける。
- 砂層は波長 30 µm まで(`RegolithMinimumWavelengthMeters`)、shader の octave は 16 まで。

### 【記録・やめた】地面の POM を 3 層に
- 粗層(周期 2.048 m、深さ 3 cm、12〜40 m でフェード。クレーターと小石)、細層(周期 64 mm、1024²、深さ 1 mm、0.8〜2.5 m でフェード。波長 1 mm 以上)、微層(周期 4 mm、512²、深さ 0.1 mm、5〜20 cm でフェード。粒だけの等方なノイズ)。座標は粗層の位相に整数倍率(32 倍・512 倍)を掛けて作る(位相の桁落ちは粗層と同じ)。
- 追跡は粗層の 128 層のあと、命中点の先を 16 層で刻み直す 2 段目で細層だけを足す。微層(深さ 0.1 mm)は追跡に入れず、陰影の法線にだけ使う。これは追跡コストを抑える選択であり、1 cm の視点で視差が知覚できないことを意味しない。粗層の LOD の下限は 2(`PomMinimumLod`、mm 級の高さを均す)。
- 斑点の原因(測定): 細層の深さが 5 mm のとき、1 cm の足元で画素単位の黒い斑点が出た。探索の層を 128 に増やしても変わらず、深さを 2 mm に下げると収まった(法線の傾きが深さに比例して強かった)。細層 1 mm・微層 0.1 mm で、アポロ 11 の基準に合った(下の「実写との比較」)。
- 輪(指紋のような同心円)の原因(測定): POM を全部切ると出ず、粗層の追跡の層数(256・32)・砂層の細部・高さの丸め(half のディザ)・微層の縁つきクレーターを変えても残った。細層の最も細かい octave(波長 0.25 mm、1 cm の目で 1 テクセルが約 4 画素)の勾配ノイズの等高線が、傾き約 14° の細かい輪になっていた。細層の最短の波長を 1 mm にして大きく減った(残りは暗い穴のまわりに小さく)。微層は粒だけ(縁つきクレーターなし)。高さの丸めは、丸める前に 1 ULP の三角分布の揺らぎ(ディザ)を足す(見える効果は測れなかったが、段の出方を散らすので残した)。

### アンチエイリアス
- 既定は SMAA(High)。`MoonOrbitTour.ApplyAntialiasing` が実行時に設定する(`Moon.unity` は触らない)。Web 版は URL の `moon-aa=none|fxaa|smaa`。
- 月の縁(黒い背景)の階段状のぎざぎざは、なしでは見え、FXAA・SMAA とも滑らかになった(Radial 有効の Editor)。FXAA は画面全体が少しぼける。MSAA はカメラが許可していないので試せていない(`-moonAA msaa4` は SMAA と同じ結果)。
- 描画時間への影響は測れていない(同じ設定で 35〜69 ms と揺れ、AA あり・なしに一貫した差が出なかった。GPU を他のプロセスと共有)。他のデモ(Asteria・SolarSystem・EarthToMoon・CosmicScale・CosmicHierarchy)の Scene 生成器は、すでに SMAA を設定している。

### HUD の計測表示
- 「Height above ground」(低い区間は地面から、高い区間は「Altitude (above mean radius)」)と、「Distance to ground at view centre (1 pixel = …)」(画面中央の視線が地形に当たるまでの距離と、そこでの 1 画素の地上の大きさ)。計算は `MoonTourMath.TraceGround`(球トレース)・`RaySphere`(単体テストあり)。視線が空・地平線の先・地形の高さが届いていないときは「--」。
- 中央の視線が遠くの丘に当たる構図(ほぼ水平の姿勢)では、距離は数 km になる(計算の誤りではない)。

### 実写との比較(基準: NASA アポロ 11 の足跡写真 AS11-40-5878)
- 基準は [NASA AS11-40-5878](https://science.nasa.gov/resource/apollo-11-bootprint/) の土の部分。NASA の説明は接写写真であることを示すが、カメラの地上高は示していないため、約 1.5 m と断定しない。従来の 0.27 / 7% は縮小したブラウザ画面の ROI 統計で、元写真を同じ物理寸法・露出・解像度で較正した値ではない。
- 指標: 土の部分の輝度の(標準偏差 ÷ 中央値)と、中央値の半分未満の画素の割合。基準は 0.25〜0.27 と 6〜7%。アポロ 17 の目の高さ約 1.7 m の写真は、平らで細部が少ない面(私たちの立ち姿 0.22・5.4% と整合)。
- 調整前(粗層 6 cm、細層 2 mm、微層 0.4 mm): 1.7 m の見下ろし 0.39・17%、5 cm 0.46・25%、1 cm 0.43・25%。
- 切り分け(Editor): 暗い画素の主因は粗層の深さ(3 cm で 1.7 m が 0.26・7%)。自己影・砂層の細部を切っても数値はほぼ動かない。足元の斑点は細層・微層の深さ(1 mm・0.1 mm で 1 cm が 0.28・10%、5 cm が 0.26・8%)。
- 調整後: 1.7 m の見下ろし 0.24〜0.25・6%、5 cm 0.26・8%、1 cm の見下ろし 0.28・10%。穴(洋紅の背景)は 0 画素。
- 残る差: ほぼ水平の 1 cm(`ant1`、地平線を含む)は 0.34・14〜15%(大きな地形の陰影が混ざるので単純には比べられない)。縦筋に見えた質感は、写像の歪み(直した)と、低い太陽が横から当たる陰影の見え方で、後者は地形の欠陥ではない(下の「座標の写像」)。小石は足した(下の「小石」)。基準は 1 枚のみ。

### 座標の写像(等角の立体射影)
- 以前の POM の座標は、立方体の面の座標に比例させていた。着地点(緯度 −43.28、経度 −11.38)は面の縁の近くで、縮尺が方向で 1.36 倍違い、約 8° ずれていた(模様が一方向に伸びた)。着地点を基準にした等角の立体射影(`MoonPomMapping`、基準は `MoonDefinition.PomChart*`)に替えた。縮尺は着地点で 1 周期 = 2.048 m、離れるとなだらかにずれる(100 km で 0.1%、40° 離れて 0.88 倍)。対蹠点だけが特異点(POM 無効)。立方体の辺をまたいでも連続する。1 次の近似の誤差は Cell の幅の 2 乗に比例し、POM が描かれる目から 40 m 以内の Cell(階層 18 以上)では 1 mm 未満。
- 効果の切り分け(測定): 真下の見下ろし(down85)の画像の横縦の輝度勾配比は 2.30 → 2.05 に少し減っただけ。カメラの向きを 20° → 110° → 200° と変えると、2.05 → 0.54 → 1.97 と太陽の向きに合わせて回った。Radial を切っても、POM を切っても、変わらない。縦筋に見えていたのは、低い太陽が横から当たる陰影の見え方(照明)が主因で、地形や POM の欠陥ではない(写像の歪みは実在したので直した)。

### 小石
- 粗層の高さテクスチャに、礫(半径 3〜10 mm、900 個)と小石(半径 1〜6 cm、55 個、半径 1 cm 以上が約 13 個/m²)を足した(累積数 N(>r) ∝ r^-2.5、半球に近い形で縁は角ばる)。正規化(0.1% と 99.9% で切る)のあとに足し、頂は面(= 1)で止まる。高さは半径の 1.0〜1.6 倍(深さを 3 cm に縮めて使うので、見える高さは約 1/3)。最初に実寸の 0.55〜1.0 倍で足したときは、全体の山谷の差(8.8 cm)に埋もれて見えなかった。

### 離れるときのガタつき
- 位置は Logical(Q95.96)と double の経路なので量子化していない。原因は周回の速さの調整(`RefinementPace`)で、倍率が 1・0.4・0.15 の間を毎 frame 跳び、離れるときにも効いていた。下降のときだけ待つ(`MoonTourMath.IsDescending`)・時定数 0.3 秒でなだらかにする(`SmoothPace`)に直した(単体テストあり)。実機の通し録画での確認は未了。

### 周回の経由点で止まる(2026-10-24)
- 症状(Web 版): カメラの動きが滑らかでない所がいくつもある。浮動小数の誤差ではない。
- **事実**(経路の内挿を Python に写して測定): `MoonTourMath.Evaluate` は区間ごとに時間へ smoothstep をかけていたので、**13 の経由点すべてで速度が 0 になり、止まっては動き出す**。経由点での見かけの動き(高度の対数の変化率・視線の回転)は、前後 2〜5 秒の 2〜10%(Ground 0.014 対 0.37、Close 0.025 対 0.42)。
- **修正**: 速度が経由点で連続する、単調な 3 次エルミート補間(Fritsch–Carlson の重みつき調和平均)にした。経由点の値・時刻は同じ、最低点(Crawl の 1 cm)など向きが変わる所では止まる、区間の外へ行き過ぎない。経度・向きは区間の始めの点の表記のまま。`MoonRouteSmoothnessTests`(4 件。経由点で隣の区間の遅い方の 0.8 倍以上の速さ、速度の連続、行き過ぎなし、1 cm の高さ維持)と既存の `MoonTourMathTests` が全通(複製の Editor、2026-10-24)。
- 未確認・残り: Web 版の実機での確認。ほかの候補(未測定): 地形の高さの待ちで時刻が止まる(`WaitingForTerrain`)、`RefinementPace` の倍率が下降中に 1・0.4・0.15 の間で動く、WebGPU の fps が 27〜40 の区間のフレーム間隔のばらつき、カメラの高さに帯域制限なしの地形の高さを足している(描くメッシュは帯域制限した高さなので、カメラが細部の凹凸の分だけ上下に揺れる可能性)。

### 粗層を Cell の頂点の本物の高さにする実験(ディスプレースメント)
- 実装: `MoonPomDisplacementProvider`(CPU の高さ場 `MoonPomHeightField`、GPU の trilinear と同じ式、メッシュの間隔の 2 倍の幅でミップを落とす)。起動引数 `-moonDisplace`(戻すのは `-moonPomOnly`)・URL の `moon-displace=1`、山谷の差は `-moonDisplaceRange`(実寸は 0.0876 m)。既定は変位(POM なし。`MoonDefinition.DisplacementDefault = true`、山谷の差 `DisplacementRangeMeters` = 3 cm)。従来の POM は `-moonPomOnly`・URL の `moon-displace=0`、変位と POM は `-moonPomWithDisplacement`・`moon-pom=1`。shader は粗層の追跡(視差)を省き、自己影・谷の暗さは残し、メッシュが既に持つ傾きは引いて足す(二重に入れない)。CPU の地面の高さにも入る。単体テスト 4 件。
- 実寸の山谷の差(8.8 cm)のままでは、1.7 m でコントラストが強すぎ(ばらつき 0.35〜0.48、基準 0.27)、5 cm では小石の縁が目の高さに近く山脈のように見える。POM と同じ 3 cm に揃えると基準に合う(1.7 m で 0.21〜0.28)。
- 採用の判断(2026-11-19、利用者): B(変位・POM なし、4 px)を採用した。月の共通の Prefab(`Demos/Shared/Moon/Moon.prefab`)の上に、Moon デモの差し込み `MoonStreamingSetup` が変位とメッシュより細かい凹凸の法線を足す。以前は「現行コードの既定は B だが、利用者が採用したものとして扱わない」としていた。低負荷の候補は B、足元の質感を残す候補は C。D・F の細分化だけで、POM の品質と性能を一律に上回るとは言えない。

#### 六構成の比較(2026-10-25 に既存の原報告と画像から再集計)

Editor / DX12 / RTX 4060 Ti / 1280×720。粗層の高さ範囲は 3 cm。各セルの「1.7 m / 1 cm」は `look60` / `ant1down`(両方ピッチ 60°)の順。カメラ高は CPU の高さ場に対する経路の指定値であり、POM の可視表面からの厳密なクリアランスではない。

| 構成 | 質感 1.7 m | 質感 1 cm | 描画最小 ms(1.7 m / 1 cm) | 描画時間換算 fps(同順) | 常駐 / 描画 Cell(1.7 m) | 準備 s(1.7 m / 1 cm) |
|---|---|---|---|---|---|---|
| A POMのみ 4 px | 0.242 / 5.0% | 0.251 / 7.7% | 9.27 / 9.50 | 107.9 / 105.3 | 802 / 173 | 19.90 / 15.20 |
| B 変位・POMなし 4 px | 0.214 / 4.5% | 0.255 / 8.0% | 7.35 / 8.23 | 136.1 / 121.5 | 802 / 174 | 17.82 / 19.58 |
| C 変位+POM 4 px | 0.278 / 7.8% | 0.255 / 7.8% | 10.17 / 10.07 | 98.3 / 99.3 | 802 / 174 | 22.02 / 18.42 |
| D 変位+POM 2 px | 0.277 / 7.8% | 0.263 / 8.5% | 14.75 / 12.70 | 67.8 / 78.7 | 1266 / 274 | 41.30 / 36.61 |
| E 変位・POMなし 2 px | 0.225 / 5.2% | 0.259 / 8.4% | 9.54 / 10.37 | 104.8 / 96.4 | 1266 / 274 | 30.75 / 28.77 |
| F 変位・POMなし 0.75 px | 0.247 / 6.8% | 0.262 / 8.6% | 28.53 / 16.81 | 35.1 / 59.5 | 2922 / 1158 | 105.36 / 69.32 |

- 質感は符号化済み RGB の輝度(0.2126 R + 0.7152 G + 0.0722 B)の標準偏差/中央値と、中央値の半分未満の画素率。ROI は横 10〜90%、縦 `look60` は 45〜100%、`ant1down` は 20〜100%、他は 62〜100%。光・露出・形・向きの区別ができない記述統計なので、写真への一致率や品質点数として使わない。元画像は無加工、比較パネルだけ縮小している。
- 時間は `camera.Render` と同期 readback を含む計測。fps は `1000 / 最小 ms` の換算であり、実行中の Player fps や GPU 単独時間ではない。A/B/E/F は交互 2 周の最小値、C/D は有効な 1 回だけ。従来の `timing/r1,r2` の C/D は `pom=False` で比較条件を満たさず、表から除外した。C/D の再測定は未了。
- 準備時間は各姿勢で落ち着くまでの時間。後の姿勢は先の姿勢の常駐データを使うため、独立したコールドロードの比較ではない。常駐 Cell と描画 Cell を区別する。WebGPU の現行プール 935 に F の 2922 Cell は収まらず、Editor の高密度構成を同じ品質で WebGPU に持ち込める保証はない。
- E の最初の `matrix/E_disp2_nopom` は時間切れで不採用。有効な静止画 2 姿勢は `timing/r1,r2/E_disp2_nopom` に存在する。C/D は `matrix2`、A/B/F は `matrix`。集計の生値・原報告への対応・比較画像は `TestResults/Moon/finish-20261025/{observations.json,selected-evidence.json,comparison.md,comparison-look60.jpg,comparison-ant1down.jpg}`。集計は `Tools/MoonCompareFinish/{analyze.py,report.py}` で再現できる。
- 動画と現行ビルドの再確認は進行中。旧 `video-out` の動画を、現在の経路・VG を確認済みの完成品として使用しない。

- 目標の画素数 TargetPixels の意味: quad の一辺が画面で何画素か(4 は縦横 4 画素)。階層は 2 倍刻みなので、実際の一辺は目標の半分から目標まで。メッシュが形として表せる最短の波長は 2 quad(目標 4 画素で 8 画素)。
- 4 未満(3・2・0.75)の比較: Cell 数は 4 px 比で約 2.5 倍(2 px)・約 10 倍(0.75 px、5 cm の姿勢で 19000〜22000 Cell)、Editor での生成の待ちは 15 秒 → 40〜90 秒 → 330〜760 秒。**どれも地面が帯状に黒く欠ける(3 px で約 5%、2 px で 36〜57%)**。POM のみ・2 px でも同じで、変位のせいではない。pool・描画スロット・選択の上限・GPU のカリング・生成の遅れは原因ではなく、4 px と 2 px で最も深い階層が同じ L22 のまま、各階層の Cell 数だけが増える。VG の選択側の問題と推定し、別の調査として依頼した(`moon-vg` セッションが SolarSystem の M1 のあとに引き受ける。依頼文はそのセッションに残してある)。
- 色: 色のタイルは階層 4 まで(1 画素約 1.3 km)で、それより深い Cell は祖先のタイルの一部を拡大しているだけ。1〜2 px の Cell では、画素ごとの texture の取得は新しい情報を足さない。頂点カラー(または Cell ごとの定数)にすれば、画素ごとの取得・Cell ごとのタイル番号と UV 変換・深い Cell の色の取得が要らなくなる(CPU が祖先のタイルから頂点ごとに読む必要がある)。未実装・未測定。

### 確認の結果
- Editor(2560×1440、1 cm): 描画時間は 30〜69 ms と揺れる(GPU を他のプロセスと共有。絶対値は信用できない)。
- Windows Player(1920×1080): 周回の fps は中央値 97(最小 30、下位 5% で 37)。撮影の待ち(`Settle`)の時間切れは、最終の構成では出なかった。途中の撮影で全ステップに時間切れが出た回があり、原因は `StreamingStats.Pending` が 1〜2 件残り続けることだった(存在しない色タイルの要求と推定)。待つ条件を「取得中が 0 で、Pending と届いた数が変わらない」に直した。
- WebGPU(Chrome 155、1280×780): 周回が通り(最終の構成は 1 周で完了)、Cell 不足(starved)は全区間で 0。pool(935)は South pole 以降は満杯で、描く Cell は約 230(Player は約 610)。fps は通常の区間が 83〜111、Low flight(2 m)が中央値 34、1 cm の Crawl が中央値 16〜26 で、60 fps には届かない。細層・微層を切ると足元が約 2 倍になる測定がある(1 cm の Crawl の上位 10% が 43 → 83 fps)。ただし再測定は、他のセッションの全ファイル検索(`find /`)や GPU の共有で揺れて、軽くした効果(微層を追跡から外す・細層の層数を 16 に)は確認できていない。出力は 51 MB(上限 200 MB)。
- WebGPU(既定をディスプレースメント・POM なしにした構成、Chrome 155、1280×780、2026-10-24): 周回が 1 周で完了、Cell 不足(starved)は全区間で 0。fps(中央値 / 上位 10%)は、Low flight(2 m)40 / 48、Ground 43 / 71、Close 77 / 83、Crawl(1 cm)26 / 83、Crawl look 50 / 77、Rise 83 / 100。POM の構成(Low flight 34・Ground 19〜28・Close 48〜67・Crawl 16〜26・Crawl look 26〜37・Rise 50〜56)より、地面の区間がおおむね 1.2〜2 倍に上がった(GPU の共有で揺れるので、向きの目安)。60 fps に届かない区間(Low flight・Ground の中央値、Crawl の中央値)は残る(負荷が高い間の測定)。低負荷(メモリ 36〜48%)での再測定では、Ground 83・Close 83・Rise 91 fps と 60 を超え、Low flight(2〜30 m、地平線を含む)の中央値 40 と、1 cm の Crawl の中央値 27(上位 10% は 83、10 サンプル)が残った。Low flight は、POM を外しても、メッシュより細かい凹凸の法線(`moon-detail=0`)・アンチエイリアス(`moon-aa=none`)を切っても改善せず(26〜38 fps、揺れの範囲)、原因は未特定(描く Cell が約 233、約 190 万三角形の頂点の処理が候補。VG の Nanite 方式への移行の設計で扱う)。Windows の Player は、低負荷で fps が中央値 169(最小 68、下位 5% で 94、POM の構成は中央値 97)。Rise の撮影の 1 枚で、画面の右下の隅に黒い三角形(Cell の欠け)が写った(1 回の撮影。続くか、変位かは未調査)。
- 実写との比較用の動画(Editor、10 fps・34 秒、構成ごと 1 本と並べた 1 本)は `TestResults/Moon/video-out/`(再生成は `moon-comparison-grid.mp4`)。撮影は `-moonTimes a:b:fps`・`-moonTotalTimeout` を使い、1 フレームずつ Cell が細かくなるのを待つ(実時間ではない)。
- 確認用スクリプトの注意: `Tools/Invoke-MoonBrowser.mjs` の `--until-elapsed` は周回の長さ(210 秒)より小さくする(212 を指定すると届かず時間切れで終わる)。
- EditMode(最終): Moon と Streaming が 183 件全通、VirtualGeometry が 278 件中 275 件(`PlanarTerrainMeshPathTests` の 3 件はコミット済みの状態でも失敗する既存の不具合で、この変更とは無関係。HEAD の複製で確認)。
- ビルド用の複製(`G:\Unity\6.6\OmniMoon`): Player のビルドは `Assets/StreamingAssets/MoonPacks` が複製に残っていると拒否する(消してから)。ビルドは複製の `QualitySettings` の描画パイプライン指定を空にしたまま終わることがあり、そのあとの Editor 実行では Cell が 1 つも作られない(`ProjectSettings` を本体から戻す)。

## 低解像度の補完(設計案、2026-10-19、未実装)

方針(ユーザーの指示): 手に入る範囲で実データの解像度を上げ、足りない分を手続きのテクスチャ・メッシュ・POM・ノーマルマップ・色で補う。実データの解像度と画面の解像度の関係(計算値、垂直画角 55°・720 画素なら 1 画素 = 高度 × 0.00145):

| 元データ | 地上の間隔 | 1 画素と同じになる高度 |
|---|---|---|
| LROC 4k(今の色) | 2.7 km | 約 1,840 km |
| LOLA 16 ppd(今の高さ) | 1.9 km | 約 1,310 km |
| LROC 8k(243 MB) | 1.3 km | 約 920 km |
| LROC 16k(953 MB) | 0.67 km | 約 460 km |
| LOLA 64 ppd(531 MB) | 0.47 km | 約 330 km |

- **周回の高度は 5,000 km から 2 m まで(6 桁超)。今のデータでは約 1,300 km 以下、最良のデータ(LOLA 64・LROC 16k)でも約 330〜460 km 以下は、データより画素が細かい。つまり降下の大半(対数で約 8 割)は、データを引き伸ばすか手続きで補う区間になる。** データの追加(階層 5〜6 の pack は推定 55〜220 MB)で押し下げられるのは境界の高度だけで、手続きの補完は必須。
- 今ある補完: 高さの増幅(波長 5 km 付近から、振幅 30 m、Hurst 0.87)と砂(波長 1 m 以下、5 cm)。**無いもの**: 数 100 m〜数 km のクレーター(メッシュ・法線)、色の細部。中間の法線は実装した(下の「メッシュより細かい凹凸」。メッシュが落とした増幅の帯域を同じ関数で画素に足す)。降下(高度 1.5 km、1 画素 2 m)の画像で見える矩形の濃淡の段と平坦さは、この空白と、タイル境界・祖先タイルの代替(`drawn exact/coarser/none`)の見え方による。

### 設計の原則

1. **画素の大きさ(地上の 1 画素の長さ p)で、特徴の波長 λ ごとに担当を決める**: λ ≥ 約 8 p はメッシュ(VG の Cell の頂点。目標 4 画素/quad)、1〜8 p は法線(shader)、1 p 未満は粗さと色の振幅へ畳んで消す(オクターブごとに滑らかにフェードして、切り替わりで跳ばない)。近距離(約 12 m 以内)の λ が深さに効く特徴は POM(別セッションの `PomSpike` と「地面の POM」)。
2. **低周波を変えない**: 手続きの寄与は平均 0(高さは足して、色は対数で掛けて平均 1)。実データの大きな地形・色(高さ・色のタイルの値)は動かさない。実データの階層より細かい波長だけ足す(今の増幅と同じ遮断波長の規則)。
3. **位置だけで決まる(決定的・継ぎ目なし)**: UV でなく月の局所の単位方向(3D)と半径方向の位置から作る。立方体の面の境界・LOD の境界・何度通っても同じ。乱数は整数ハッシュ(CosmicScale の月と同じ種の規則)。
4. **メッシュと法線が同じ関数**: 粗いオクターブはメッシュ(CPU の高さ提供)、細かいオクターブは同じ関数の勾配を shader で使い、境目のオクターブをクロスフェードする(段差・ポップを避ける)。CPU と GPU で同じ式が要るので、同じ入力での出力の一致を検査する(下の確認)。
5. **効果は画素の大きさで測る**: 手続きの寄与の分散・スペクトルを「実在の月(LOLA/LROC の高解像度の標本)」に合わせる。見た目が「それらしい」では判定にしない。

### 層(外から近くへ)

| 層 | 担当する特徴 | 担体 |
|---|---|---|
| 実データ | λ > 約 5 km(データを上げれば約 1 km) | pack の高さ・色タイル |
| クレーター | D = 100 m〜5 km | 高さ(メッシュ)+ 法線。個数は累積のべき乗分布(N(>D) ∝ D^-2 付近。実在の月の値に合わせて較正)、形は縁・皿・放出物のある断面、古いほどなだらかに(拡散) |
| 岩・小さな凹凸 | 1〜100 m | 法線(shader)+ 一部をメッシュ。実在の岩の分布は別に検討 |
| 砂(レゴリス) | 1 cm〜1 m | 今の高さ増幅 + POM(別セッション) |
| 色 | 全域 | 実データの色 × 手続きの輝度の揺らぎ。新しいクレーターは明るく(放出物の筋)、急斜面は明るく(新しい土が出る)、細かい斑は ±5〜8%(対数で平均 0)。タイルの輝度と階調はそのまま保つ |

### 進め方(提案、小さく検証しながら)

1. **色と法線の shader だけの補完**(データ追加なし。全高度で効く。画素の大きさでフェード)。降下の画像で効果が見える最短の手。タイル境界の段(祖先タイルとの輝度差)も、ここで同時に見直す。
2. **クレーターの層**(CPU の高さ提供へ。VG の Cell の生成時間 4 ms/フレームの予算を測る)。メッシュと法線の同一関数、境目のクロスフェード。
3. **データの引き上げ**: LOLA 64(531 MB)と LROC 16k(953 MB)を取得して階層 5〜6 の pack を焼く(推定 55〜220 MB。Pages の 1 サイト 1 GB に収める)。**取得は承認が要る**(外部のダウンロード、ローカルの SSD、LFS の容量)。
4. POM は `PomSpike`(別セッション)の結果へ接続。

### 確認(作る前に決めておく)

- 決定的か: 同じ位置・同じ種で何度でも同じ値(面の境界・LOD の境界を含む)。
- 低周波を保つか: 手続きありと無しの画像を同じ位置・同じカメラで撮り、ぼかした画像が一致する(色の平均・高さの平均)。
- ポップが無いか: 降下中のフレームで、LOD の切り替わり付近の画素の前後差が閾値以下。
- CPU と GPU の同一関数: 同じ入力での出力の差(オクターブごと)。
- 予算: WebGPU の 1 フレームの時間(中央値・最悪)と、Cell の生成時間。連続フレームでの「ある範囲が 1 フレーム消える」(後述の調査)が増えないこと。

## 公開(2026-10-19、ユーザーの承認のうえ実施)

- **リポジトリ**: <https://github.com/AloneCraft/Moon>(新規・公開。当初案の `omni-data` ではなく、ユーザーの指定で `Moon`)。`main` のルートを GitHub Pages で配信する。**再生**: <https://alonecraft.github.io/Moon/WebGPU/index.html>(WebGPU 必須)。内容(35 ファイル、約 52 MB、LFS なし): `WebGPU/`(再生用ビルド)、`MoonPacks/`(pack 12 個)、`README.md`、`NOTICE.md`(NASA LRO LOLA・LROC の出典、ビルドは閲覧用で再利用の許諾はしない)、`manifest.json`(サイズと SHA-256)、`index.html`(案内)、`.gitattributes`(`* -text`: 改行を変換しない)。コミットの作者はアカウントの noreply アドレス。
- **Release**: <https://github.com/AloneCraft/Moon/releases/tag/moon-data-v1>(pack 12 個、`moon-webgpu-20261019.zip`、`SHA256SUMS`)。Release の URL はブラウザからの直接取得(CORS・Range)の保証が無いので、実行時の取得は Pages から行い、Release は版の保管と配布用。
- **作り方**: ステージングは `Build/MoonPublish`(追跡外。`Build-MoonPlayer.ps1` の出力 `Build/Moon/WebGPU` と `Build/Moon/MoonPacks` から、`build-report.json` を除いて組み立てる)。公開前に、同じ内容を Pages 相当の設定のローカルサーバーで通し再生して確認した(206 が 899 件、失敗 0)。
- **公開サイトでの確認(Chrome 155、冷たいプロファイル)**: 周回 168 秒を完走。pack への HTTP 要求 約 900 件がすべて 206(`Content-Range` も読めた)、受信 12.27 MB。同じプロファイルで再読み込みすると、Unity の要求 0 件・`storeHits` 1576(HTTP の pack 要求は 48 件の先頭・目録だけ)。Pages の応答: `Access-Control-Allow-Origin: *`、`Cache-Control: max-age=600`、ETag、`.otp` の Content-Type は `application/vnd.oasis.opendocument.presentation-template`(拡張子からの推測で、Unity は見ない)。
- **公開サイト特有の失敗(未対策)**: 冷たい実行で、Chrome が `net::ERR_CACHE_OPERATION_NOT_SUPPORTED` で一部の Range 要求を失敗させる(Chrome の HTTP キャッシュが、同じ URL への同時の別範囲の要求と干渉する)。標準(レーン無し)の 3 回で Unity の失敗 2・11・1 件(要求 約 850 件中)、最後の周回の常駐 Cell は 1551〜1560(正常は 1562)で、画面は 10 段階とも描かれたが、失敗した Cell は、関心が外れた後だと再試行されないまま「保留」で残る(関心が続いていれば 0.5 秒後から指数で再試行される)。ローカルの `Cache-Control: no-store` では出ない。`?moon-lane=1`(同じ URL への同時要求を避ける)では 2 回とも失敗 0 だが、1 回目は遅かった(要求 664 件、常駐 1428。URL ごとに CDN の最初の取得がオリジンまで行くため)。**直すなら**: そのエラーのとき URL にレーンを付けて再試行する(`HttpByteSource`)、または同一オリジンの要求ヘッダー(`Cache-Control`)で HTTP キャッシュを避けられるかを調べる。どちらも未検証。
- **未確認**: 他のブラウザ(Firefox・Safari)、公開 URL の長期の安定(Pages の帯域制限: 月 100 GB の目安、転送が多いとき)、Actions(チェックサム検証など)。

## 既知の制約

- pack は階層 0〜Lmax の全 Cell を持つ約束。欠けた Cell は Unavailable(親から導く規則は無い)。
- VG は Experimental で、配布パッケージ未収録(CosmicScale/EarthToMoon と同じ)。DX12 と WebGPU(Forward+、Depth Priming 無効、MSAA なし)のみ。
- WebGL/WebGPU はワーカーが無いので、Cell の生成は main thread で 1 フレーム 4 ms の予算内に進む。
