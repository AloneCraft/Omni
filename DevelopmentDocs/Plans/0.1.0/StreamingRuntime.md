# ストリーミング ランタイム(Omni.Streaming)

VG の Cell をはじめ、任意のデータを「取得元・粒度・保存先をスクリプトで決めて」ストリーミングする長期利用のランタイム。
状態: Experimental(`Assets/Omni/Experimental/Core/VirtualGeometry/Streaming/Common/`)。2つ目の利用者で差し込み口が裏付けられるまで、公開する差し込み口の変更は一度だけ許す。
最初の利用者は `Moon.unity`(計画: `DevelopmentDocs/Plans/0.1.0/MoonDesign.md`)。このランタイムは GitHub・Pages・CORS・Range・WebGPU の事情を一切知らない。それらはデモの設定(プロファイル)の話。

## 構成

| アセンブリ | 依存 | 役割 |
|---|---|---|
| `Omni.Streaming.Core` | なし(`noEngineReferences`) | キー・内容ID・host(調停)・ストア・カタログ・擬似回線。Unity 無しで `dotnet test` できる |
| `Omni.Streaming.Formats` | Core | コンテナ形式 `.otp` の読み書き(`PackWriter`、`PackCatalog`、`PackFile`) |
| `Omni.Streaming.Unity` | Core, Formats, UnityEngine | `HttpByteSource`(UnityWebRequest の Range)、`StreamingBehaviour`(Tick を回す)、`StreamingDefaults`、`FileSystemSync`(WebGL の保存) |

## 不変条件(利用者への保証。`Development/Tests/EditMode/Streaming/` のテストが根拠)

- I1 決定性: ストリーミングは「いつ」届くかだけを変え、「何が」得られるかは変えない。同じ内容IDなら同じ結果(回線の遅延・帯域・失敗が違っても最終の中身は同じ)。
- I2 状態の明示: `Unknown / Absent / Pending / Resident / Failed / Unavailable`。`Absent`(カタログが「無い」と答えた)と `Unavailable`(答えられない・取得手段が無い)を混ぜない。偽の値で埋めない。
- I3 予算の厳守: 同時要求数・取得中のバイト数・展開後のメモリ・1フレームの展開(始めた展開は止めないので、超過は最大で1件分)。
- I4 整合性: 内容IDの照合に失敗した中身は利用者へ渡さない(取得時と、`RequiresVerification` なストアからの取り出し時)。
- I5 中核はスレッドを要求しない: `Tick(FrameBudget)` だけで進む。取得元が別スレッドで完了してもよい(`IsDone` を安全に公開すること)。

## 使い方(要点)

```csharp
var config = new StreamingHostConfig {
    Catalog = catalog,                 // ICatalog: キー → 内容ID・場所・種別・存在
    Source  = source,                  // IByteSource: 範囲を取る(Http / File / Memory / 独自)
    Store   = new TieredStore(new MemoryStore(64<<20), diskStore),   // IContentStore(省略可)
    Options = StreamingDefaults.Options(),                             // 値で持つ設定。すべて上書き可
};
config.Decoders.Add(myDecoder);        // IPayloadDecoder: 種別ごとの展開
var host = new StreamingHost(config);

IInterestWriter interest = host.CreateInterest();   // 利用者ごと。毎フレーム「欲しいキーと優先度」を宣言
interest.Begin(); interest.Want(key, priority); interest.End();

host.Tick(new FrameBudget(3.0));                     // StreamingBehaviour が Update で呼ぶ
if (host.TryAcquire(key, out PayloadLease lease)) using (lease) { var payload = lease.Payload; }
```

- 関心は宣言型。外れたキーの取得中の要求は `CancelGraceTicks` 後に取り消す。複数の利用者の宣言は優先度の最大値で合成する。
- 隣り合う範囲は1回の取得にまとめる(範囲取得ができる取得元のみ。`MaximumCoalesceGap`、`MaximumCoalescedBytes`)。同じ内容IDは1回だけ取得する。
- 取得の失敗は指数バックオフで `MaximumRetries` 回まで再試行。展開の失敗は再試行しない(`Invalidate` まで `Failed`)。
- `Preload(keys)`: メモリに余裕があるときの一括読み込み。`DeliverContent`: サーバーが送り込む型の取得元が内容を渡す口(`IInterestObserver` で関心の変化を受け取れる)。
- 差し込み口(実装が2つ以上あるものだけを公開): `IByteSource`、`ICatalog`、`IContentStore`、`IPayloadDecoder`。優先度・先読み・品質は、関心を出す利用者の責務。

## コンテナ形式 `.otp` 版 1.0

PMTiles v3(先頭の目録・Hilbert 順の ID・同一内容の run-length 共有)と 3D Tiles の考え方を取り込んだ独自形式。1ファイル = 1層 × 1面(`AnyFace` も可)。

- 並び: 固定 128 byte のヘッダー、根の目録、付随情報、葉の目録(ページごとに Deflate)、中身の本体(ID順)。ヘッダー+根の目録+付随情報が 16 KiB 以内なら、先頭の1回の取得で初期化できる(足りなければ根・付随情報を別に取る)。
- マスの ID = 階層ごとの先頭 `(4^L−1)/3` + その階層内の Hilbert 順の位置(`TileId`)。ID が連続するマスは空間でも近い(1回の範囲取得でまとまって取れる)。
- 目録の項目(48 byte): 先頭ID・連続数・長さ・オフセット・内容ID(128 bit)・種別。同じ中身が連続するマスは1項目、離れていても同じ中身は本体に1回だけ保存。目録に無いマスは `Absent`。
- ページは CRC-32 で検査。ヘッダーは CRC-32 つき。上位の主版・知らない必須機能(機能フラグの上位16bit)は拒否、知らない任意機能(下位16bit)は読める。
- 付随情報はタブ区切りの `key\tvalue` の行(出典・半径・量子化など。JSON に依存しない)。
- 書き出し: `PackWriter.AddTile` を ID の昇順に呼ぶ(Hilbert 順で階層ごとに回せばよい)。書き出しは決定的(同じ入力なら同じバイト列)。

## 検証

- 中核・形式: `Omni.Streaming.Tests`(`run-streaming-tests`)。同じソースを `dotnet test`(Unity 無し)でも通す。
- 記録の寿命: 関心から外れたキーの記録は `RecordRetentionTicks` の後に消える(常駐中・取得中・展開待ちを除く。目録の答え待ちのまま外れたキーも消える)。非同期 cache(`IAsyncContentStore`)の読込は、関心から外れた次の tick で取り消して読込枠と I/O 予約を返す(枠は取得の同時数と共有し、受け取られない読込が残ると全キーの cache 読込が止まる)。再び欲しがられたら読み直す。統計の pending は「いま作業中」の数を表す。
- 擬似回線: `ImpairedByteSource`(遅延・帯域・失敗率・必ず失敗させる回数)と `ManualClock` で、降下の再現を決定的にできる。デモの回線制限にも使える。

## 試験台(Streaming Inspector、`Assets/Developer/Prototypes/StreamingInspector/`)

Moon に依存せず、`Omni.Streaming` の状態を見て、条件を変えて試すシーン(`StreamingInspector.unity`、`Menu Inventory` の「ストリーミングの検証シーンとパックを生成」)。製品には入らない(Development 配下)。

- **データ**: 合成の四分木(階層 0〜7、21,845 マス、約 9.6 MB の `.otp`)。中身はキー・版・CRC-32 を持つので、受け取った側が「このキーのものか」を検査できる。穴(Absent になる領域)、版 2(内容 ID が変わる更新)、登録のない層(Unavailable)、pack を読めない層(Unavailable)を持つ。
- **画面**: 全階層のキーの状態を 1 画素ずつ色分け(Pending は待機・転送中・展開待ちを別の色、常駐は「いま欲しい」と「キャッシュとして残っている」を別の色)。統計、時系列、転送ログ、不変条件の表示。ドラッグで視野、ホイールで拡大縮小、自動巡回、2 つ目の関心の書き手、ピン留め(lease を持つ)、一括読み込み。
- **条件の操作**: 遅延・帯域・失敗率、「次の N 回を必ず失敗」「次の N 回を破損」、同時要求数・転送中バイト・展開メモリ・フレーム CPU・結合の隙間・再試行・照合の有無、Invalidate・版更新・ストア消去・再起動・取得元(メモリ / 実ファイルか HTTP Range)。
- **不変条件の監視**(`InvariantMonitor`。判定は Unity なしで試験済みの `InvariantCheck`): I1 常駐した中身はキーのもの(毎フレーム 96 キーずつ全体を巡って再検査)、I2 穴でないマスを Absent と言わない、I3 転送中の数・バイト・展開メモリが上限以内(上限を下げた直後の超過は、収まるまで違反にしない)、I4 破損の注入数 = 整合性エラー数かつ展開器に壊れた中身が届かない、中身の寿命(lease 中は破棄されない、展開済みで破棄されていない数が常駐 + lease を超えない)。
- **台本**(`InspectorScenario`。HUD の「Run scripted check」、Web の `?inspector-script=1`、batch の `StreamingInspectorPlayCheck`): 1 コールドスタート → 2 移動と拡大 → 3 遅い回線 → 4 失敗と回復 → 5 破損の注入 → 6 Absent と Unavailable → 7 一括読み込み → 8 ピン留めと予算 → 9 データの更新 → 10 再起動(ディスクの当たり)。
- **確認(2026-10-19、Windows・D3D12、batch)**: 全 10 段階と不変条件が合格(終了コード 0。再検査した常駐中身は約 2,000 件、違反 0)。EditMode 30 件(`Omni.StreamingInspector.Tests`)。結果は `TestResults/Streaming/inspector/report.txt` と場面ごとの画像。起動: `-executeMethod Omni.StreamingInspector.Editor.StreamingInspectorPlayCheck.RunCommandLine`(`-inspectorSource real` で実ファイルの取得元)。
- **確認(2026-10-19、WebGPU・Chrome 155・実 GPU、`Tools/Build-StreamingInspectorPlayer.ps1` → `Tools/Serve-MoonWeb.py` → `Tools/Invoke-StreamingInspectorBrowser.mjs`)**: Brotli・decompressionFallback、SSAO なしの URP 資産、出力 18.7 MB(pack を含まない)。取得元メモリでも実ファイル(`?inspector-source=real`、HTTP Range)でも、台本の全 10 段階と不変条件が合格(違反 0)。実ファイルの 1 回の通しは 117 要求がすべて 206、合計約 1.1 MB(Chrome の計測 1,101,146 B)。自動巡回 45 秒(real)は 204 要求・すべて 206・約 0.67 MB、ページを再読み込みすると**内容の要求は 0**(ストアの当たり 994 件、IndexedDB に 1,000 件超)で、残る 5 要求は pack の目録(ヘッダー・索引。0-127 / 128-447 / 448-489 / 490-54955 / 109260-163588)だけ。同じ URL への Range の同時要求(遅延 150 ms の配信で 40 秒の自動巡回): `?inspector-lane=1` なしは完了 121 件・常駐 629、ありは完了 194 件・常駐 754(約 1.6 倍)。背面タブは `requestAnimationFrame` が約 0.6 fps まで落ちる。背面ポンプ(`WebBackgroundPump`、Worker のタイマー→`Module.SendMessage`、約 10 Hz、試験台のみ有効)の前は、25 秒背面で取得の完了 68 件・Pending が 285 まで積み上がり常駐 415 で止まったが、ポンプ後は同条件(遅延 150 ms・lane=1・25 秒背面)で完了 93 件・Pending は最大 2・常駐 708 まで進み、フレームは背面で約 0.5〜1 fps のまま(ポンプは約 10 回/秒)。Moon は既定 false のまま影響なし。`Omni.Streaming.Tests` に 2 件足し、EditMode 112 件が合格。UI(ホイールでズーム 0→0.25、ドラッグで視野の枠が移動、Zoom・同時要求数のスライダー、「Fail next 5」で失敗 5、「Damage next 3」で破損 3 を捕捉、Auto tour)は CDP の実マウス入力(`Tools/Invoke-StreamingInspectorUi.mjs`)で Web でも効くことを確認。 台本の結果(PASS/FAIL)は、Web の小さい canvas(960x600)だと右列の下(スクロールが要る)にしか出なかったので、左上の「INVARIANTS」の下に `SCRIPT: ALL PASSED (11 checks)` / `SCRIPT: FAILED (n of m)` を常時表示するようにした(`InspectorHud`)。
- **WebGPU で見つかった基盤の不具合(修正済み)**: `ImpairedByteSource` は、擬似回線の時刻に達しただけで完了(`IsDone`)としていて、下の取得元が非同期(HTTP)だと未完了のまま「失敗(error なし)」になった。遅延 0 の実ファイル取得で、すべての内容要求が 0 ms・0 B で失敗(サーバーは 206 を返しているのに)し、台本は第 5 段階で止まった(146/157 要求が失敗)。memory・file は下が即完了するので露見しなかった。`Sources.cs` で下の取得元の完了も待つよう直し、失敗の注入は下を待たず下の要求を捨てる。`Omni.Streaming.Tests` に 2 件追加(`PrimitiveTests`)。修正前は失敗・修正後は成功を、Unity 無しの `dotnet` で確認した。
- **追加の確認(2026-10-19)**:
  - **EditMode**: 複製プロジェクトの batch で `Omni.Streaming.Tests` 112 件が合格(`ImpairedSourceTests` の追加分と `BackgroundPumpTests` を含む)。
  - **Edge 155**(WebGPU): 取得元 memory・real とも全 10 段階合格(real は 116 要求すべて 206)。
  - **回線を絞った通し**(CDP で遅延 200 ms・500 KB/s、`?inspector-lane=1`): real で全合格(各段階 1〜5 秒台、段階 6 は 5.4 秒)。
  - **UI の操作の作用**(`Tools/Invoke-StreamingInspectorUi.mjs`、probe の数値): 「Update data to v2」で version 1→2・常駐 55→20・新しい内容 ID の取得でディスク 55→76 ファイル、「Restart」でディスクキャッシュが効き要求 0・ストア命中 20、「Cold restart」でディスク 76→20 ファイルに減り再取得、「Clear + invalidate」で再取得。
  - **背面ポンプの再測定**(最新ビルド、遅延 150 ms・lane=1・25 秒背面、3 回): 背面中の完了 97 / 86 / 82 件、Pending は最大 3、不変条件の違反 0、フレームは約 0.5〜0.6 fps のまま(ポンプは約 10 回/秒)。
  - **長時間(30 分、real、自動巡回)**: 約 3 分で世界の全 1,421 マスが常駐し、以後は要求なし。111〜125 fps で安定、違反 0(検査 215,548 フレーム)、IndexedDB に 1,677 キー。ブラウザのプロセスのメモリが待機中に緩やかに増えた件は、下の「75 分」「ネイティブ増加の原因の切り分け」で原因の層まで特定した。
  - **台本の変異確認**(`Tools/Invoke-StreamingInspectorMutation.ps1`、複製プロジェクトだけに意図的な不具合を入れ、batch の PlayCheck が不合格になるかを見る): M1 整合性検査を無効化 → 段階 5 が不合格、M2 再試行なし → 段階 4・5 が不合格、M3 展開した内容の改ざん → 不変条件 I1 違反で段階 2 以降が不合格、M4 基盤が同時要求の上限を破る → 段階 3 と I3 が不合格。変異なしの対照(M0)は全合格。**M4 は最初の台本では検出できなかった**(デスクトップは上限 12・実際の需要は最大 5 で、上限を破っても需要が上限に届かない)ので、段階 3 で同時数を 2 に下げてから需要をかける形へ強めた。
  - **Firefox 158**(WebGPU、WebDriver BiDi。`Tools/Invoke-StreamingInspectorFirefox.mjs`): 取得元 memory・real とも全 10 段階合格(real は 109 要求すべて 206)。再読み込み後は内容の要求 0・ストア命中 864 件(残る 5 件は目録の Range)。背面ポンプも動作(約 10 回/秒、25 秒で完了 5→100 件、常駐 116→706、Pending 0)。Safari は Windows で動かせないため未実施。
  - **Moon での背面ポンプ**(`MoonStreamingSetup` で有効化。WebGPU・Chrome、周回 168 秒、背面は開始 20 秒・30 秒間・同じ条件で既存ビルドと比較): 背面 — Pending の最大 35→6、背面中に開始した要求 101→120 件。前面 — 要求 902→894、常駐 1557→1560、周回の欠け(`[MoonGlitch]`)258→267(誤差の範囲)、待ち状態(waiting)の probe 0 のまま。前面ではポンプは 0 回(`pumpTicks` 0)。復帰時の二重 Tick: ポンプ直後(100 ms 以内)に Update が Tick した 2 回分の合計は最大 13 ms で、Update 単独の最大 15 ms を超えない(`FrameBudget` は 1.5 ms)。ポンプの Tick 自体は最大 16.8 ms(背面なので影響なし)。
  - **75 分(real、自動巡回、2 回目の計測。メモリの層を分けて記録)**: 約 3 分で全 1,421 マスが常駐し、以後は要求なし、111 fps 前後で安定、違反 0(検査 531,946 フレーム)。**ネイティブ確保だけが増える**: `Profiler.GetTotalAllocatedMemoryLong` 156→305 MB(約 1.7 MB/分で一定)、管理ヒープは 10〜12 MB で平坦(GC 回数 127 で安定)、JS ヒープも約 108 MB で平坦。ブラウザのプロセスのワーキングセットは OS の縮小で乱れて当てにならない。
  - **ネイティブ増加の原因の切り分け**(`?inspector-memdiag=<モード>`、`InspectorMemoryDiagnosis`。Editor の D3D12 では増えない: `StreamingInspectorMemoryProbe` で全部あり 0.00 MB/分): HUD の部品・監視・host を進める部品・ログのスタックトレースを止めても同じ約 1.55 MB/分。**画面(UIDocument)を止めたままカメラだけ描画しても 1.54 MB/分**(UI と無関係)。カメラの無効→有効の切替でも変わらず(1.56)、**カメラを止めると 0**。CPU を絞って 62 fps にすると 0.82 MB/分(1 フレームあたり約 230〜260 バイトで、フレーム数に比例)。**レンダーパイプラインを実行時に標準(URP でない)へ切り替えると 0.00 MB/分**(画面は描画され続け、切替時に約 7 MB が解放された)。結論: **URP の描画経路(WebGPU の Player)でカメラが 1 回描画するごとに約 250 バイトのネイティブメモリが溜まる**。Omni のコードや UI ではない。60 fps で約 0.9 MB/分(1 時間で約 54 MB)。エンジン内部(Unity 6000.6.6f1・URP 17.6.0)の挙動で、この環境では直せない(回避は未実装)。注意: 途中で「カメラのリセットで直る」と見えた測定は、無効にしたカメラを `Camera.main` で再有効化できず描画が止まっていた診断コードの誤りで、取り消した。
- **未確認**: 公開サイト(GitHub Pages)での試験台の確認(Editor(D3D12)の batch で台本が通るので不要との判断。公開は承認待ち)。Safari。IndexedDB の容量上限に近い場合(試験台のキャッシュは約 128 MB)。上の URP のネイティブ増加が、Moon(VG・別の Renderer 設定)でも同じ量かどうかと、Unity 側の修正の有無(最小プロジェクトでの再現は未実施)。1 時間を超える Firefox・Edge の動作。
- **ランタイムに足した診断の口**: `StreamingHost.TryGetInfo`(転送中・展開待ちなど)、`StreamingHost.SetConcurrency`(実行中に同時数を変える)、`FileStore.Clear`。

## WebGPU(ブラウザ)での実測(`DevelopmentDocs/Plans/History/StreamingSpike.md`、2026-10-19)

- Range 付きの `UnityWebRequest` は 206 を返し、本文は要求範囲だけ。`DownloadHandler.nativeData` は WebGL で使える(`.data` は毎回コピーして GC が走る)。複数範囲(`Range: a-b, c-d`)は使えない(1 要求 1 範囲)。
- **同じ URL への Range 違いの同時要求は、ブラウザで直列に処理される**(Chrome のキャッシュのロックと思われる)。URL を変えれば並列になる: `HttpByteSource.LaneCount`(要求に `?omni-lane=N`)。面ごとの pack のように URL が分かれていれば不要。同時要求数の既定は 4(上限 6)。
- ブラウザの HTTP キャッシュは 206 を当てにできない(強い ETag のときだけ)。永続は自前の `FileStore`。
- `persistentDataPath` は IndexedDB を背にし、**`FS.syncfs` を呼ばないとリロードで消える**。`FileSystemSync` が約 2 秒のデバウンスで呼ぶ。
- Pages は範囲外の Range に 200 で全体を返す(416 ではない): `HttpByteSource` は 200 のとき、全体から要求範囲を切り出して使う(警告を 1 回出す)。
- タブが背面だと `requestAnimationFrame` とタイマーが約 1 fps に絞られ、host を進める `Update` も 1 fps になって、取得の完了の検出と次の要求の発行が 1 秒に数件まで落ちる。`StreamingBehaviour.BackgroundPump = true` なら、Web Worker のタイマー(絞られない)から約 10 Hz で `Module.SendMessage` 経由で主スレッドの host を進める(`WebBackgroundPump`)。host の `Tick` は通信と CPU の展開だけで GPU に触れない(Moon の展開器 `ImageTileDecoder`・`CellHeightGridDecoder` は純 C#、GPU への転送は `CellTileCache` と Cell の組み立てが Update 側)ので、**試験台と Moon は有効**。既定は false(展開で Unity の API を使う利用者向け)。Update の直後(50 ms 以内)は何もしない。2 秒ごとに診断 `[OmniStreamingPump]` を出す(更新・ポンプの回数、Tick の最大 ms)。

## 未実装・未確認(正直な状態)

- `HttpByteSource` と `FileSystemSync` を、Moon のビルドに組み込んだ形での WebGPU 実機確認(上の実測は、スパイクの最小ビルドでの値)。
- GPU での展開、WebGL 向け WebSocket 取得元、天体の階層マニフェストの入れ子は、差し込み口だけ(実装は後)。
- VG 側の接続(`IPlanetCellHeightSource`、`PlanetCellMeshBuilder.BuildFromHeights`)は VG の README を参照。
