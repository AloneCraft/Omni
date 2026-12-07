# 共有EditorでのSolarSystem地表検証

`SolarSystemLiveCheck` は開いているEditorでSolarSystemをPlay撮影し、終了後に元のシーン構成へ戻す開発用の受付です。Editorの起動・終了、`AssetDatabase.Refresh`、バッチ用の `RunCommandLine` は呼びません。Windows/WebGPU Playerの受入とは別の検証です。

## 開始条件と操作

EditorがPlay・compile・update中でなく、ロード済みシーンに未保存変更がなく、Domain Reload無効の設定であることが必要です。条件が違えば開始を拒否し、設定変更や未保存作業の保存・破棄はしません。BRG sidecarが既に準備済みの状態で使います。BRG側が自動再生成を必要とする場合のRefreshまで禁止・置換する仕組みではありません。実行区間のEditorログを必ず確認してください。

受付の起動確認は `Temp/SolarLive/ready.txt`、実行中の要求は `active.json`、完了は `complete-<id>.json` です。要求は直列に送ります。

```powershell
python Tools/RunSolarLiveCheck.py Moon --output TestResults/SolarSystem/<RunId>/Moon
python Tools/VerifySolarSurfacePlay.py TestResults/SolarSystem/<RunId>/Moon
```

対象は `Moon`・`Mercury`・`Mars`。出力先は空の `TestResults/SolarSystem` 配下に限定します。開始時メモリ80%以上は開始せず、実行中88%以上または上限時間に達したら自分の要求だけをキャンセルします。Editorは終了しません。

10固定姿勢と4着陸姿勢のPNG、描画セル・生成待ち・pool・照明・地面輝度のレポートを保存します。着陸中の動画素材は `video/frame-*.png`。RenderPipelineの対象Cameraの描画完了時に記録し、`Time.captureFramerate=30` は終了時に元へ戻します。動画の30 fpsはオフライン撮影の時刻設定であり、実行性能の測定値ではありません。

検査器は空画像、診断色、描画セル、着陸完了、最後と固定地上姿勢の地面輝度比0.6〜1.2などを検査します。固定姿勢と着陸の地点・太陽方向は違うため、比が1であることは要求しません。PNGも目視します。

正常終了・失敗ともにカメラの描画先、撮影時刻設定、生成RenderTexture、元のシーン構成と選択を復元します。ホストの入力を妨げないよう、ウィンドウの前面化やフォーカス復元は行いません。終了時に未保存シーンが生じていれば破棄せず、復元失敗として記録します。予期しないassembly reloadでも自動でPlayを再開せず、中断として復元します。

## 8惑星の連続探索と実入力

```powershell
python Tools/RunSolarExploration.py Venus --output TestResults/SolarSystem/<RunId>/Venus
python Tools/RunSolarExploration.py Earth --manual --output TestResults/SolarSystem/<RunId>/manual
python Tools/RunSolarExploration.py All --regression --output TestResults/SolarSystem/<RunId>/regression
python Tools/RunSolarExploration.py All --output TestResults/SolarSystem/<RunId>/final
python Tools/EncodeSolarExploration.py TestResults/SolarSystem/<RunId>/final
```

探索はJPEG連続画像とmotion.csvを同じCamera描画終了フレームで記録する。settled/pending（全生成の完了）と、navigationReady/notReady/droppedClusters/describeFailed/drawn（カメラ進行・描画の完全性）を分けて照合する。

火星の砂塵はdustActive/dustReady/dustAlive/dustOpacityを同じCSVへ記録する。粒子数は非同期GPU readbackのため先頭に遅れることがあり、画像への寄与と併用して確認する。専用Graphの再生成と1/1000/1000000倍・原点/1e20mの比較手順は[SolarMarsDust.md](SolarMarsDust.md)。

manualは実入力を受け、自動ツアーを開始しない。終了はactive.jsonの自分のIDだけを照合してcancel.txtへfinish:<ID>を書く。完了応答だけで実入力合格にはせず、OS入力・表示・Logical状態を別に残す。UIは1280x720と1920x1080などの実画面/レイアウト値を比べ、EditorのGame View画像の縮小倍率とは分ける。

通常文字・ボタンは18px以上、ボタンは38px高で縮小しない。情報パネルの探索/閉じるは常設の行、その他の操作は横スクロール、詳細は縦スクロールで到達する。下部は132pxで操作説明を折り返し、ゲージ長とスクロール領域の表示範囲を画面へ合わせる。

品質未受入の記録はEncodeSolarExploration.py --diagnosticで明示し、短い原因比較用の抜粋と完成版のワンカット動画を混同しない。

## 画像なしのツアー計測

`python Tools/RunSolarExploration.py All --profile --output TestResults/SolarSystem/<RunId>` は実Game Cameraの描画終了時に数値だけを記録します。画像読み戻し・圧縮・保存、描画先やcaptureFramerateの変更は行いません。captureFramerateが0以外なら開始を拒否します。実際の描画解像度を記録するため、--previewとの併用はできません。

`profile.csv`は段階別の実時間/進行時間、移動速度、現在cut、pool/色/予測診断を記録します。`profile-samples.csv`は各将来Viewの必須/任意、選択数・祖先/兄弟込み必要数・不足数・選択制限・予約制限を記録します。`profile-summary.json`は初回描画待ち・測定時間・最終描画から計測終了までと段階別の時間、frame中央値/p95を分けます。`startupSeconds`はツアー開始時のProfiler生成から最初の対象Camera描画まで、`finalizationSeconds`は最終描画から計測終了までで、Editor起動やScene復元の時間は含みません。集計/比較は `python Tools/SummarizeSolarExplorationProfile.py <RunDir> [--compare <BeforeRunDir>]`。未完走の総時間を改善率として比較しません。

同じ位置で必須不足数の過去最良値も30秒改善しなければ診断終了します。pool使用数の振動や生成/退避の累計増加だけで待機を延長しません。Camera描画が30秒ない場合も計測不能として終了します。総上限は1200秒です。全8惑星の完了は`complete.json`の結果と`profile-summary.json`の`visited=8`を併せて確認します。

Editorが閉じているときだけ、所有batchで `-executeMethod Omni.SolarSystem.Editor.SolarSystemLiveCheck.StartBatchProfile -solarProfileOutput <absolute-empty-output> -solarProfileBody All` を使えます。-quit/-nographicsは付けず、起動したbatchだけが終了時にExitします。共有Editorの受付はEditorを終了しません。Editor起動や管理コード初期化に達しない実行はUnavailableで、性能値/Unity回帰の合格とは扱いません。

所有batchのCLIは`Tools/RunSolarOwnedBatchProfile.py`。共有EditorのlockとSolarLive要求がある場合は起動せず、PID・開始UTC・引数・専用ログを保存します。タイムアウト・88%のメモリ上限では所有要求を取消し、所有batchの終了を確認します。backend・sampling・scheduling・bounds・motion-policy・検証cacheを明示指定できます。

controller-memory.csvにはPC全体の物理メモリ使用率と所有UnityのPrivate Bytes / Working Set、controller-status.jsonには終了code・上限理由を残します。`--terrain-gate`はSolarSystemシーンを開かず固定の地形EditModeセットを実行し、results.xmlの件数と結果を判定します。メモリ取消でXMLがない場合はUnavailableです。

共有メモリ規約の更新に従い、88%到達では所有SolarLive要求の取消を繰り返し確認し、アプリの強制終了は行いません。要求未受付・EditModeテスト等で取消できない区間は所有プロセスの自然終了を待ち、新しい重い検証は開始しません。独立した有限timeoutは別に記録します。`--capture`は1920×1080・固定15fpsの品質撮影で、性能比較には使用しません。

利用者指示により所有batchには`-solarOwnedGcLogPath`を付け、PC全体が80%を超えたらmanaged GCを強制実行します。1秒間隔で観測し、継続した圧迫では最短30秒間隔。callbackはUnity APIを使わず、Domain Reload / Editor終了で停止します。`*-unity-gc.csv`にGC時間、物理メモリ・managed・Private Bytes・Working Setの前後値と最終世代のcollection countを保存します。GC停止時間も実時間とp95へ含まれます。Native配列・GPU・使用中cacheをこの処理で破棄せず、88%取消を維持します。GCが発生したrunと発生しなかったrunの差をbackendの効果と断定しません。

所有batchの子プロセス環境だけ`UNITY_MCP_DISABLE_BATCH=1`を指定します。これは導入済みUnity AI MCPの`UnityMCPBridge.IsAllowedInBatchMode`が提供する無効化経路で、通常Editorの設定を保存・変更しません。検証の受付は既存のファイルIPCを使います。自動接続・認証による起動時の干渉を除くもので、地形の性能改善とは分けて扱います。

所有batchは要求受付前に空シーンで初回Play / Exitを行い、起動時の同期再コンパイルを計測へ混ぜません。この準備だけSessionStateでReloadを跨ぎ、2分で終了しなければUnavailableです。元シーンがない所有batchは終了時に空シーンへ戻します。計測開始後の予期しないReloadは中断として復元し、測定を再開しません。共有Editorの開始動作は変えません。

batchmodeにはGame Viewの自動描画がないため、所有batchだけ1920×1080のRenderTextureをCameraへ設定し、URPの`RenderPipeline.StandardRequest`を各実frameに1回送ります。画像のreadback・圧縮・保存と固定dtは使いません。RTは終了時に復元・解放します。共有Editorのprofileは従来どおり既存描画先を使います。所有batch同士の3経路を比較し、共有Editorの絶対frame時間と混同しません。解像度はProfiler生成時ではなく、最初の実Camera描画終了で確定します。

## 選択直後の先行準備の比較

`--profile --prewarm off|on --cache-root <検証専用cache>` で先行準備の有無を比較する。cacheは各Run用の新しいディレクトリを指定し、利用者の既存cacheを削除しない。`--cache-root`を省くと既定（`persistentDataPath/OmniStreaming`）を使う（空の指定を今いるフォルダーとして扱わない）。Source/設定/出発位置/実解像度を揃え、最初の同じ時間範囲と同じ段階を比較する。

`prewarm-events.csv` はStopwatch ticks、body、eventを記録する。requested→worker-started→first-fetch-completed→first-decoded→decoded-ready→handoff-requested→transferredを照合し、移動中の先行準備と引継ぎを確認する。ticksは同じプロセスのStopwatch.Frequencyで秒へ変換する。これはdata準備の観測であり、geometry/GPUの準備完了や全ツアー性能の合格とは分ける。

`Tools/Invoke-OmniOpenEditorCommand.ps1 -Command run-solar-prewarm-tests` は疑似待機と小さい実packで先行準備の所有権・取消・データ再利用を検証する。結果XMLのクラスは `Omni.SolarSystem.Tests.SolarSurfacePrewarmTests`。実OSクリックの回帰を直接API試験で代替しない。

## 回帰テスト

`Temp/SolarLive/request.json` に次の形式を原子的に配置すると、公開 `TestRunnerApi` で `Omni.Demo.Tests` の `Omni.SolarSystem` と `Omni.DemoScenes` を同期実行します。`id` は要求ごとに新しい英数字・ハイフンの値、`output` は空の絶対パスです。

```json
{"id":"unique-request-id","action":"editmode","output":"G:/Unity/6.6/Omni/TestResults/SolarSystem/<RunId>/regression"}
```

`results.xml` と `complete.json` を確認します。テスト数・完全修飾名もXMLで確認し、受付の終了だけを合格としません。

## 受付コードの配置・コンパイル

初回導入や変更時は `Tools/PrepareSolarLiveCheck.py` でAssets外のステージへ生成し、共有側へ配置する前に `Tools/offline_compile.py` で確認します。既存ファイルとの差分を照合して配置後、対象ファイルだけを `AssetDatabase.ImportAsset` で取り込み、既存の `diagnostic-force-script-compilation` コマンドでコンパイルを要求します。最新 `Tundra build success` を確認します。

Unity MCPの `Unity_RunCommand` は提出コードの前に内部でRefreshを呼ぶため、この経路には使いません。AutoRefresh内部カウンターの補正もしません。コンパイル時の既存Editor基盤assertionと、撮影区間の描画・ログ結果は別に記録します。

## H.265動画

```powershell
python Tools/EncodeSolarLiveVideo.py TestResults/SolarSystem/<RunId>
```

3天体の画像検査を再実行し、素材フレーム数を確認してから、接近・着陸・出典表示を単一のHEVC動画にします。`ffprobe.json` でHEVC・1280×720・尺を確認します。近景の細部には手続き生成が含まれることと、OMEGAのCC BY-NC 3.0 IGOの出典・加工を表示します。デモと派生データは非営利配布です。

## Player確認の制約

既存 `Invoke-SolarSurfaceAcceptance.ps1` は別Editorがない複製プロジェクトでの実行が前提です。共有Editorを維持する条件ではそのまま実行しません。既存PlayerBuilderはsidecar照合・共有資産保存を行い、配布対象外のMoonPacksがStreamingAssetsにあれば失敗します。共有Moon資産の移動やビルド基盤の変更は、この撮影経路に含めません。Editorでの合格をWindows/WebGPUの合格として報告しないでください。

## 地形のJob/Burst比較

`--profile --terrain-backend default|legacy|jobs|jobs-managed --seconds <観測秒>` を使用する。`jobs-managed` は同じNative/Job入出力のBurstなし対照で、Editor全体のBurst設定は変更しない。`--height-sampling legacy|prepared`、`--generation-scheduling legacy|visible`、`--height-bounds global|local`で各改善を独立比較する。共有Editorのbackend既定はdefault（SolarSystemのWindows Editorは性能反復比較が未合格のためLegacy）。汎用sourceとPlayerの既定はLegacy。samplingはprepared、schedulingはvisible、height-boundsはglobal。`--frame-preparation inline|worker`でLogical座標準備を比較でき、既定workerはJob backendだけに適用する。実解像度はprofile-summary.jsonのwidth/heightを確認する。CLIのpreview指定寸法を性能runの実寸法と誤認しない。

`--seconds` の終了はexitCode=4の有限診断であり、完走ではない。app coldは新しい検証専用`--cache-root`を使う。OS cache / 利用者cacheを削除しない。開始時のメモリ80%未満、実行中85%で所有要求だけを正規取消し、終了receiptを確認する。所有測定中の80%以上ではUnity managed GCを30秒以上空けて実行し、gc-shared.csv（共有Editor）またはGCログ（所有batch）に記録する。GCの異なるrunを同一条件のbackend効果として扱わない。完了JSONのnativeOwners / nativePayloadBytes / terrainWorkerRequestsが0、sceneRestored=trueを確認し、既存Editorは停止しない。

`generation-timing.csv` はinstanceの累計を記録する。入力照会、入力検証、mainでの格子/組立、workerの投入待ち・高さサンプル・格子/組立、Nativeの投入/採用/失効/回収を分ける。cellBudgetWaitMs/cellDataWaitMs/cellAdmissionWaitMs/cellUnclassifiedWaitMsは、最初にpendingとして観測した時刻以降のセル別待ちの累計である。データの到着を照会する間隔も含むため通信時間そのものではなく、並行セルの合計をwall停止時間へ足さない。

`generation-job-markers.json` はProfilerRecorderが取得したJob内部のRing / HeightDetail / Assembleの実行区間（nanoseconds、呼出数、観測の有効性/周回、Native配列payloadのピーク）。Scheduleから回収までの時間とは分ける。入力準備、Native割当/コピー、CPUでのbounds確定、cluster bounds、GPU転送はこのカーネル時間へ含めない。

`generation-process-markers.json`は基底標高・陰影・noise、worker、Nativeコピー/回収、GPU書込み、色、可視/必須/任意選択、停止中poll、pool割当と描画保護集合、Director / Motion各区間を記録する。入れ子markerと複数threadの累計を合計してwall停止時間にしない。`generation-frame-timing.csv`はFrameTimingManagerとpsapiのprocess private / working set、managedメモリを保存する。GPU timingとメモリは取得可否も確認する。Editor全体のメモリ増分をNative payloadやこの変更だけの追加量と同一視しない。

GetProcessTimesでEditor全体のCPU時間を測り、summaryに`processCpuSeconds`・`meanProcessCpuCores`・`peakProcessCpuCores`・`logicalProcessors`・`jobWorkers`、段階別に`processCpuSeconds`を保存します。CPU時間は複数threadの合計で、経過秒とは分けます。各bodyの`requiredPreparationSeconds`はWarm範囲へ入ってから初回の必須地形と色が揃い移動可能になるまで。未取得はavailabilityと併記し、0秒の成功と扱いません。NativeのInputCopy / Schedule / OutputCopy / CpuBoundsも個別markerで記録します。CpuBoundsは元のmanaged式を使う非Burst依存Jobで、main回収時間と区別します。summaryのterrainBackend / asyncFramePreparation / framePreparationCompleted / framePreparationFailures / nativeBurstCompletedで実際の経路を確認します。

`python Tools/RunSolarTerrainBackendMatrix.py --output TestResults/SolarSystem/<RunId> --body All --seconds 360`は同じprogressive/local/prepared/visible設定・基準尺（2026-11-12以降は巡回157秒、土星の区間と最後の演出を含め234秒）でlegacy→jobs-managed→jobsを逐次実行します。各app cacheは別でOS cacheは維持し、source hashを照合します。`--owned-batch`はEditorが閉じている場合に限定します。1組の比較には実行順序とcold startupの影響があるため、小差を確実な改善と断定しません。

詳細CPU診断は所有中の要求IDと新規保存先を指定する。`capture-solar-generation-profiler:<SolarLive要求ID>:<TestResults/SolarSystem配下の新しい.data絶対パス>`を固定IPCコマンドで呼ぶ。5frame warmup / 60frame記録後にProfiler設定を戻す。`export-profiler:<.data絶対パス>`で集計する。これは別runで行い、性能比較中に動的スクリプトコンパイル / Domain Reloadを起こさない。

`Tools/Invoke-OmniOpenEditorCommand.ps1 -Command run-terrain-jobs-regression-tests` は新Job試験と既存の組立・接地・境界・GPU引継ぎ、必須予約、色、局所bounds、drawable cut、接地closureを含む明示セットを実行する。保存済み最新145件成功の結果は `TestResults/SolarSystem/streaming-stalls/p1-terrain-gate/results.xml`。追加テストは同じ明示filterへ含め、最新XMLの件数と完全修飾名を確認する。VG全体の途中終了をこの短いGateの成功で置き換えない。Solarの移動・探索は`run-solarsystem-interaction-tests`でも別に回帰する。

共有Editorの`--cpu-capture`は降下進行2秒から1frame warmup / 16frameの近接CPU captureを別runで取り、自動exportする。Profiler付きrunは性能比較へ入れない。未保存の単一Sceneは追加Sceneとして保持し、既存rootの有効状態をPlay内だけ休止して終了時に戻す。混在した未保存Sceneは破棄せず受付を拒否する。

品質撮影の寸法と固定rateは`--capture-width 1920 --capture-height 1080 --capture-rate 15`で指定できる。画像付きrunを自然dtの性能比較へ入れない。2026-11-01の最終比較と残るStreaming.Tickの長いframeは`DevelopmentDocs/Plans/History/SolarSystemJobsBurstFinalVerification.md`を参照する。

### ローカルI/Oと最終採用判定

Windows Editorのローカルpackは`--local-io worker`（既定）で有界I/Oを使い、`sync`は診断対照だけに使う。HTTP/WebGPU/content manifestは既存経路を維持する。`--streaming-trace`は共通Stopwatch時刻の固定bufferへ処理/待ちを記録し、`Tools/AnalyzeSolarStreamingTrace.py <output>`でframeと対応づける。trace-statusのcomplete/droppedを確認し、待ち・包含区間を加算しない。`--cpu-capture --cpu-capture-start 0`は降下開始から短いCPU captureを別runで採る。画像・詳細trace・CPU captureのrunは最終性能比較へ含めない。

`Tools/RunSolarTerrainAcceptance.py --stage near --output TestResults/SolarSystem/<RunId>/near`で水星/火星の順序交替各6対を実行する。合格後に`--stage all`を別出力先で実行する。Editorが閉じている場合だけ`--owned-batch`を付ける。別Unity検出時は新規開始を抑止し、開始後なら所有SolarLive要求だけを取消してUnavailableにする。source削除/変更・GC条件・実解像度・実backend・cleanupも判定する。出力先は空にし、取消/Unavailableを同じRun IDで撮り直さない。

Jobsを再び既定にする場合の合格条件は全8 CPU比70%以下、惑星別の移動中Descend/Observe中央値とp95・全8実時間比105%以内。全6対と順序別各3対の比率中央値を両方要求する。現在の採用決定は有界I/O有効・Legacy既定・Jobs明示選択で確定している。上記の反復比較は将来のJobs再既定化用であり、追加計測を現在の採用判断の条件にしない。採用状態は`DevelopmentDocs/Plans/History/SolarSystemStreamingFrameStalls.md`を参照する。
