# Moon デモ(月のデータのストリーミング)

月の高さのデータをネットワークから取得し、全球から地面まで連続して詳細化しながら、距離と角度を変えて周回する。ストリーミングが成立していることを、HUD(届いたデータの数・通信量・要求数・キャッシュの当たり)と通信ログで示す。
状態: **実装中**(2026-10-19)。ストリーミングのランタイム(`Omni.Streaming`、`Docs/Plans/StreamingRuntime.md`)、VG との接続(高さ・色)、Windows(DX12)での Play 確認は実装・検証済み。地面の POM は Editor(D3D12)で実装・撮影済み(下の「地面の POM」)。WebGPU の Chrome での通し再生(Range 206・キャッシュ)は確認済み(下の「WebGPU の確認」)。公開は済み(Pages・Release、下の「公開」。再生: https://alonecraft.github.io/Moon/WebGPU/index.html)。

## 範囲

VGのクラスタ移行は [共有indexの実装設計](VirtualGeometryIndexedTerrain.md) に従う。共通側は共有インデックスと N=8/16/64 に対応している。Moon の固定高さ格子と Cell ごとの色タイルを切り替えるには、格子の契約と色タイルを渡す材質アダプターの確認が必要になる。Moonの `GridQuads` は64、共有indexはOFFを維持し、材質担当との調整・同条件の写真と動画・接地確認を経てから切り替える。CosmicScaleでのネイティブ成功をMoonの受入結果とは扱わない。

- 月 1 つ。VG の地形(`PlanetHeightTerrainSource`)で描き、球のメッシュを持たない。位置・姿勢は Logical、描画の配置は `OmniPlanetPlacement`。
- 色も pack から届く(Cell ごとの BC1 タイル、階層 0〜4、1 タイル 128 画素 + 余白 2)。タイルは GPU の `Texture2DArray`(768 slice)に置き、Cell の draw の値(`_PlanetTileSlice`、`_PlanetTileMap`)で shader に渡す。自分のタイルが届くまでは最も近い祖先のタイル、無ければ灰色(偽の画像で埋めない)。pack より深い階層は階層 4 のタイルを拡大して使う(地表の細かな凹凸は「メッシュより細かい凹凸」を参照)。
- 高さは pack(`.otp`)から届く。実データの階層(`MoonDefinition.PackMaximumLevel` = 4、1 quad ≈ 2.7 km)より細かい階層は、増幅ノイズ(波長 5 km 付近の細部、波長 1 m 以下の砂)で作る(CosmicScale の月と同じ規則)。 焼き込み格子の間は `StreamedPlanetHeightProvider` が Catmull–Rom 双三次補間で高さを求める。双一次補間で格子点ごとに傾きが跳び、遠方の丘の陰影に格子が見える問題を避けるためである。
- 近接時の最大地形階層は `MoonDefinition.MaximumLevel = 30`。高さのシフト閾値は `HeightShiftThresholdMeters = 0` とし、Cell 原点を地表高へ寄せる。周回カメラの Logical near は `MoonOrbitTour.NearMeters` で求め、0.1 mm と高度の 1% の大きい方を使う。
- 地形の細分化は、画面上の quad 一辺の大きさを基準にする。`MoonDefinition.TargetPixels` の既定値は 4 画素で、これを超える quad を細分化する目安として使う。
- カメラは台本(`MoonOrbitTour`、約 3 分)で、全球 → 斜め/極 → 降下 → 接地 → 上昇 → 遠景、と距離(5,000 km〜2 m)と俯角(6〜90°)を変えて回る。地面に近い区間は、地形の高さが届くまで時刻を止めて待つ(偽の地面を作らない)。
- 取得元は設定(`MoonStreamingSettings`)で決める: URL なら HTTP の Range、フォルダならファイル。ストアはメモリ + ディスク(persistentDataPath。ブラウザでは IndexedDB を背にしたファイルシステム)。擬似回線(遅延・帯域)を HUD のボタンで切り替えられる。

## 構成

`Assets/Omni/Demos/Moon/`
- `Runtime/`: `MoonDefinition`(定数)、`MoonStreamingSettings`/`MoonStreaming`(設定と組み立て)、`MoonStreamingSetup`(月の GameObject に接続)、`MoonWebProbe`(Web 版だけ、状態を 1 秒ごとにコンソールへ)、`MoonWebQuery`(Web 版の URL のクエリ `moon-packs`・`moon-lane` で取得元とレーンを上書き。取得元は `./`・`../` の相対 URL も可)、`MoonSun`、`MoonOrbitTour`(台本と内挿 `MoonTourMath`)、`MoonHud`。
- `Editor/`: `MoonPackBuilder`(LOLA → 6 面の高さの pack)、`MoonAlbedoPackBuilder`(LROC → 6 面の色の pack)、`MoonSceneBuilder`(`Moon.unity`)、`MoonPlayerBuilder`(WebGPU の Player。pack は含めず相対 URL にする)、`MoonPlayCheck`(batch で Play し、周回の主な段階を撮って通信・Cell・タイルを記録。`-moonDebugViews` で診断の表示)、`MoonAlbedoPackCheck`(色の pack のタイルと元の画像の比較)。メニュー `Window/Omni Development/Moon/…`、batch は `-executeMethod`。
- `Shaders/`: `MoonTerrain.shader` + `.vgshader`(VG 用に複製される)、`Common/MoonDepthInvariance.hlsl`、`Common/MoonTerrainPass.hlsl`。深度の不変条件は Core の RadialInject.hlsl に共有し、MoonDepthInvariance.hlsl は既存の custom shader 用の互換委譲とする。照明は `_MoonSun`(URP のライトの位置は使わない)。
- `Configuration/MoonStreamingSettings.asset`、`Materials/MoonTerrain.mat`、`Moon.unity`。

ランタイム側(このデモの外): `Assets/Omni/Experimental/Streaming/`(Core・Formats・Unity)、`Assets/Omni/Experimental/VirtualGeometry/Streaming/`(`CellHeightGrid`、`StreamedCellHeightSource`、`StreamedPlanetHeightProvider`、`CellHeightPackBaker`、`StreamedTerrainConnector`、色: `CellTileCache`、`StreamedCellTileSource`、`CellAlbedoPackBaker`)。VG 本体には `PlanetCellMeshBuilder.BuildFromHeights/GridDirections`、`IPlanetCellHeightSource`(`PlanetHeightTerrainSource.CellHeights`)を足した。

### 高さの届き方
1. VG の選択が Cell を要求すると、`PlanetHeightTerrainSource` が `IPlanetCellHeightSource` に格子の高さ(外周 1 周を含む 67×67)を問い合わせる。
2. `StreamedCellHeightSource` は階層が pack の範囲内なら、その Cell の格子(`CellHeightGrid`)を `StreamingHost` に宣言する。届くまで Pending(選択は親の Cell を描き続ける)、届けば `BuildFromHeights` で頂点を作る。
3. 階層が pack より深い Cell は、階層 4 の祖先の格子を確保(pin)してから、`StreamedPlanetHeightProvider`(格子の双一次補間)+ 増幅で作る。確保した格子の外は NaN を返し、Cell は作られない。
4. pack に無い Cell、取得に失敗した Cell は Unavailable(作らない)。

## データと出典

- 元: `Assets/Omni/Demos/PlanetSurface/Data/lola-5760x2880-meters.bytes`(NASA LRO LOLA、SVS 4720、5760×2880、約 1.9 km/画素)。色は `Textures/LrocGlobal4k.png`(NASA LRO LROC)。NASA の公開データ。出典は HUD に表示する。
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

周回の 10 段階(全球・高軌道・斜め・極・Tycho への接近・降下・低空・接地・上昇・遠景)すべてで、ストリーミングが 3 秒以内に落ち着いた(Pending 0、未準備の Cell 0)。当時の待機判定は子 Cell の生成待ちや選択階層の安定を確認していない。親 Cell を描画できる状態と、選択階層の細分化が完了した状態は区別する。通信は合計 **172 回の要求、5.72 MB**(Range の結合で 597 回分を束ねた)、色のタイルは最大 304 / 768 slice が GPU に常駐。全球では実データの月が連続して見え(元の画像との差は BC1 の量子化誤差のみ)、地面に近づくと Cell が細かくなる。2 回目の実行(ディスクキャッシュあり)の要求減、擬似回線、Web は未確認。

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

- **色の解像度**: 色の細部は LROC 4k(約 11 画素/度)で頭打ち。テクセルが画素より小さくなるまでの詳細化は、より細かい元(LROC 16k = 953 MB)の取得(ユーザーの承認が要る)と、階層 5 以上の色タイルが要る。今の地面に近い区間は、色が拡大されて平坦に見え、色タイルの解像度はこのままで、POM は地表の凹凸と陰影を補う。
- **POM**: 実装済み(下の「地面の POM」)。Player・WebGPU・実 GPU の時間は未測定。
- **WebGPU 実機**: ローカルと公開サイト(GitHub Pages)での通し再生は確認済み(「WebGPU の確認」「公開」)。Firefox・Safari、キャッシュが効かなかった 1 回の原因(syncfs の直列化後は再発していないが、原因とは確定していない)、遅い回線での接地の待ちは未了。Pages で Chrome の HTTP キャッシュが同時 Range 要求と干渉して失敗する件は未対策(「公開」)。
- **公開**: 済み(2026-10-19、下の「公開」)。Actions は未設定。
- HUD の見た目の確認と、Windows Player ビルドでの確認。

## 粗層の地形変位と視差の切り替え

Moon の既定は地形変位で、粗層の高さを `MoonPomDisplacementProvider` から Cell の頂点と接地に使う。山谷の既定範囲は 3 cm（`MoonDefinition.DisplacementRangeMeters`）。このモードの既定では POM を無効にする。

`-moonPomOnly` または URL の `moon-displace=0` は地形変位を無効にし、POM の経路を使う。地形変位を使う状態で `-moonPomWithDisplacement` または URL の `moon-pom=1` を指定すると POM も併用する。以下の POM の説明は視差を有効にした場合の契約である。

地形変位に使う山谷の差は、起動引数 `-moonDisplaceRange <m>` または URL の `moon-displace-range=<m>` で指定できる。指定できる範囲は 0 m より大きく 1 m 以下で、範囲外や数値として読めない場合は既定の 3 cm を使う。

## 地面の POM(視差オクルージョンマッピング)

`MoonPomMapping` は着地点（緯度 −43.28°、経度 −11.38°）を基準とした等角の立体射影で、粗層の高さテクスチャの座標を求める。基準点での粗層の周期は 2.048 m。

POM 有効時の各層の設定は `MoonDefinition` に置く。高さテクスチャは `MoonStreamingSetup` が Resources から読む。

| 層 | 周期 | 深さ | 距離フェード |
| --- | --- | --- | --- |
| 粗層 | 2.048 m | 3 cm | 12〜40 m |
| 細層 | 64 mm | 1 mm | 0.8〜2.5 m |
| 微層 | 4 mm | 0.1 mm | 5〜20 cm |

目的: 地面の近く(目の高さ 0.3〜30 m)で、頂点が表せない細部を足して平坦に見えるのを直す。根拠は `Docs/Plans/PomSpike.md`(Radial 下でも成立。方式 2 = 論理視線で追跡し、交点から `OmniRadialResolveFragmentDepth` で SV_Depth を書く)。

### 高さの出どころ: 小さな高さテクスチャ(手続きノイズを shader に置かない)

決めた: `MoonPomHeightBuilder` が Editor で作る、継ぎ目なく繰り返す高さテクスチャ(RHalf、1024²、1 周期 2.048 m = 2 mm/テクセル、ミップ全段)。`Assets/Omni/Demos/Moon/Resources/MoonPomHeight.bytes`(生のバイト列)から実行時に Texture2D を作り、global `_MoonPomHeight` にする。無ければ POM は無効(Fail Closed)。

理由:
- VG の細部は `PlanetAmplifiedHeightProvider`(double、惑星座標÷波長 ≈ 10⁹ 周期)で、float の GPU(WebGPU は f64 なし)では同じ位相を再現できない。手続きノイズを shader に置いても頂点側のノイズとは別物になる。
- POM は 1 画素あたり最大 128 層 × 2 回(DepthOnly と ForwardLit)追跡する。テクスチャ 1 回の読み込み/層に対し、手続きの勾配ノイズは octave 数倍の演算になる。
- ミップで遠方の帯域制限が自動で効く(手続きは octave の重みを手で付ける必要がある)。
- WebGPU: `SAMPLE_TEXTURE2D_LOD` をループ内で使う(画面微分に依存しない)。RHalf(r16float)は WebGPU の基本機能で filterable。R32F(スパイクの形式)は拡張が要るので使わない。R16 unorm も拡張が要るので使わない。
- POM の高さバイト列は Resources から読み、実行時に Texture2D を生成する。`MoonStreamingSettings` は同名の独立した C# ファイルに定義され、設定 asset は有効な MonoScript 参照を持つ。Editor で Scene 再読み込みを無効にした場合は、Awake より設定の復元が遅れる場合に備え、Start でも未初期化時だけ初期化する。

中身(実寸 m の高さ場を作ってから 0〜1 に正規化): 半径 3〜16 cm の小クレーター 600 個(累積数 ∝ r⁻²、深さ/直径 ≈ 0.18 × 風化 0.4〜1、縁の盛り上がり)+ 周期的な勾配ノイズ(波長 4 mm〜0.5 m、Hurst 0.55)。正規化前の山谷の差は 8.76 cm（`MoonDefinition.PomPhysicalRangeMeters`）。粗層の視差追跡に使う深さは `PomDepthMeters` の 3 cm とし、元の高さ場の範囲とは区別する。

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
- 粗層の視差追跡が有効な場合、深さ 3 cm・距離 12〜40 m・谷の暗さ 0.5 は、見た目で決めた初期値(`MoonDefinition.Pom*`、`-moonPomDepth`)。調整の余地がある。
- 縮尺が 1 でない惑星(`transform` のスケール)での深さの単位。Moon は 1 を仮定。

検査用の引数(`MoonPlayCheck`): `-moonGround`(姿勢を固定して 7 か所を撮る。`-moonPose a,b` で選ぶ)、`-moonPom off`、`-moonPomDepth <m>`、`-moonPomSteps <n>`、`-moonPomShadow off`、`-moonRadial off`、`-moonView <mode>`(8 = 交点の高さ、9 = 重み・座標系・有効)、`-moonBackground magenta`(穴の検出)、`-moonOut <folder>`。実行: `Tools/Invoke-MoonBatch.ps1 -Method Omni.Moon.Editor.MoonPlayCheck.RunCommandLine -LogName <名> -moonGround …`。

## メッシュより細かい凹凸

`MoonTerrainPass.hlsl` の `MoonDetailGradient` は、Cell の quad 間隔に対してメッシュで表現できない短波長の凹凸を、ForwardLit の法線へ補う。カメラ距離から求めた画素の大きさに応じて、画素より細かな帯域の寄与を滑らかに落とす。位置と深度へ反映する成分は `MoonPomTrace` が扱い、頂点法線の補間で弱くなった分の補いは陰影にだけ使う。

`MoonCellProperties` は、地形メッシュと同じ増幅層（細部・砂）の格子を Cell ごとに `_PlanetNoise{0,1}{A,B,C,D}` へ書く。シェーダーは `PlanetGradientNoise.hlsl` で両層の勾配を評価する。

`MoonStreamingSetup.DetailEnabled` は、細部ノイズを法線と POM の変位に加える処理を切り替える。`DetailCompensate` は頂点法線で弱まった勾配の補正を切り替え、`DetailMinimumWeight`（既定値 0.12）は法線に加える帯域の重みの下限を定める。`PomResidualPixelScale`（既定値 1）は POM の変位に加える帯域の最短波長を調整する。

POM に加える細部ノイズの変位は、球面の接平面から測った視線角が約 8.6° 以下なら 0、約 23.6° 以上なら全量とする。その間では視線と球面法線の内積に応じて重みを変え、変位の上限と実際の高さの差から求める探索開始面の補正量に、その重みを掛ける。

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
- 今ある補完: 高さの増幅(波長 5 km 付近から、振幅 30 m、Hurst 0.87)と砂(波長 1 m 以下、5 cm)。**無いもの**: 数 100 m〜数 km のクレーター(メッシュ・法線)、色の細部、中間の法線。降下(高度 1.5 km、1 画素 2 m)の画像で見える矩形の濃淡の段と平坦さは、この空白と、タイル境界・祖先タイルの代替(`drawn exact/coarser/none`)の見え方による。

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
