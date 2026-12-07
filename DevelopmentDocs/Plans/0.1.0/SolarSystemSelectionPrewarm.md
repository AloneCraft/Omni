# SolarSystem 選択直後の先行準備

## 背景
利用者は、天体へ移動している時間も生成に使えるはずではないかと指摘し、「それを妥協案として実装計画立てて」と依頼した。本書は、現在の表示・単一地形pool・移動の安全判定を維持して、次の天体のデータ準備を前倒しする仕様である。

## 原因と変更後の仕様
- 選択からWarm範囲へ入るまでの間にデータ準備が行われていなかった。現在は `SolarSystemDirector.Select` が同じ選択も含めて任意の `ISolarSurfacePrewarm` へ通知し、JumpTo/TravelTo/探索/Transferでも要求と到着方向を更新する。
- `SolarSurfaceController.Update` はWarm範囲で `BeginSession` を呼ぶ。現在は戻り値をStarted/Pending/Failedに分け、workerがHostの操作を終了するまで非同期のPendingを返す。
- 地形poolは同時に1天体。新workerは高さ・色・目録の取得/検証/デコードだけを進め、VGメッシュ生成とGPU転送は従来の地表開始処理で行う。
- ローカルのFileByteSource、FileStore初期化、Host.Tickは同期処理だが、対応する先行準備では専用workerから呼び出す。SystemClockとCPUデコーダーを用い、workerからUnity APIを呼ばない。
- 先行取得だけでは生成待ちは解消しない。元の診断runでは降下進行2.6359秒に実時間216.37秒を要し、取得済み高さを持つ未生成ジオメトリが存在した。現在も実測結果を完走時間と区別する。

## 過去設計から引き継ぐ仕様
`SolarSystemTourPacing.md`、`SolarSystemContinuousExploration.md`、`SolarSurfacePredictiveStreaming.md` と共通不変条件を引き継ぐ。Logical座標、実高さと未知高さの安全上界、色upload完了、Camera/地表session世代、既存の最大LODと誤差設定を維持する。117秒は基準尺であり、実測完走時間ではない。

## 目的
選択後・移動中の時間に、次の1天体の目録・必要な高さ・色を取得しデコードする。到着時に同じ準備済みデータを引き継ぎ、取得待ちを減らす。クリック処理やCameraの移動を同期I/O・未完了Task待ちで止めない。

## 非目的
地形poolの二重化、全惑星や全球の最高LODの事前生成、画質設定の引下げ、理想LOD未完成のまま進行を許す新しい親fallback判定、CPU生成スケジューラの変更は含めない。初期導入は今回計測しているWindows Editor/ローカルpack経路を対象とし、HTTP/WebGPUで同じworker処理をそのまま動かさない。

## 実装仕様
### 1. 選択・移動意図を先行準備へ伝える
`ISolarSurfaceProbe` と同じ依存方向に、任意インターフェース `ISolarSurfacePrewarm` を使用する。具体的なSurface実装をRuntimeから参照しない。

- 選択変更時は対象天体のrootの高さ・色と目録を準備する。
- GoTo/JumpTo、探索、ツアーのTransfer開始では、同じ選択の再移動も含めて準備要求を更新する。
- 到着方向・経路が確定したら、天体固定座標の到着方向に対応する高さ・色セル、祖先、境界用の小さい近傍集合へ対象を絞る。高さ・色それぞれのpack最大階層を使用し、中心/祖先の後に最大3×3相当の近傍を既存Cube変換で選ぶ。32MiBの推定decoded量と256キーの上限に入らない近傍は要求しない。
- 現在使用中の天体には別Hostを作らない。地表定義のない天体は既存経路を継続する。

### 2. 次の1天体だけを非同期に準備する
`SolarSurfacePrewarm` の所有者に、対象body・定義/取得元のrevision・要求世代・到着方向・Streaming・関心集合・worker・取消状態を持たせる。

Unity設定・実パス・cachepath・予算をmain threadでsnapshotし、その後は専用workerがローカルHostの構築、ファイル取得、目録解析、整合検証、デコードを単独所有する。Unity API、GameObject、Material、Texture、GPU操作はworkerへ渡さない。未完了Taskの `.Wait()` / `.Result` でmain threadを待たせない。

先行準備の予算はdecoded 32MiB、encoded memory cache 16MiB、in-flight 8MiB、同時要求2件。desktop既定の大きい予算を先行準備へ流用しない。目録・pool・一時bufferを含む追加実メモリを別途測定する。要求集合が予算を超えればrootと到着方向を優先し、範囲を広げない。

### 3. 現表示を維持し、到着時に所有権を引き継ぐ
現在のSession・Host・地形poolは移動中も維持する。旧poolが必要な間、次天体のVGメッシュやGPU色配列を別poolで作らない。

`BeginSession` はbody・定義・取得元が一致する準備済みStreamingを引き継ぐ。worker停止とHost所有権移転の完了を確認してから、既存Connector/Driverを接続する。同じHostをworkerとmain threadから同時にTickしない。

先行準備の関心集合は新Connectorが必要データを確保するまで保持し、その後解除する。VGメッシュ生成・GPU uploadは既存の地表開始経路で行う。到着までに準備が終わらなくても、同期完了待ちや同じ天体の二重ロードを行わず、既存の安全な待機へ接続する。

### 4. 取消・ローカル地形・非対応経路
選択変更・解除・移動取消・OnDisableで古い要求を取り消す。世代の違う遅延結果を適用しない。workerがHostを操作している間はmain threadから破棄せず、解放完了後に最新の1要求だけを開始する。HostだけでなくStreaming wrapper、catalog側の要求、取得元、関心集合まで所有権を追跡して解放する。

Earthのローカル標高は、Unity資産から必要なbytesをmain threadで取得した後、配列変換等の純粋処理をworkerで準備して引き継ぐ。Venusの手続き定義は軽量な供給元準備を使い、架空のpackを作らない。HTTP/UnityWebRequestはmain threadとの橋渡しが別途必要なので、初期版の対象外として既存動作を維持する。

## 影響範囲
主な変更は `SolarSurfaceContracts.cs` の任意境界、Director/Cameraの移動意図通知、Surfaceの新しい先行準備所有者、`SolarSurfaceStreaming` の設定snapshotと所有権移転、`SolarSurfaceController.BeginSession/EndSession`。既存StreamingHostを共有可変状態にせず、生成・描画の共通VG方式は変更しない。

## 実装・検証手順
1. 先行準備状態機械と疑似取得元で、開始・取消・世代・所有権移転を先に検証する。
2. ローカルStreaming構築をUnity依存のsnapshotと純粋処理へ分ける。使用するclock/decoder/storeのworker可否を確認する。
3. 選択・移動通知と小さい要求集合を追加する。現表示を維持したまま取得が始まることを記録する。
4. BeginSessionへの引継ぎと取消・破棄を接続し、再読込/二重Tick/資源残留がないことを検証する。
5. 同じ117秒設定のまま先行準備off/onを比較し、全8惑星の自然時間実測を行う。
6. データ待ちが減っても生成待ちが残る場合は数値で切り分け、生成入力の振分け・必須への優先度昇格・準備済み区間の移動を別の変更として判断する。共有された性能改善案の重複計算削減、既存GPU生成の比較、Jobs/Burst/SIMDは、その後に同じ品質で効果を分離して検討する。一括導入や新しい合格時間の確約にはしない。

## テスト計画
- 選択直後に要求が登録され、Warm範囲到達前にroot/到着方向のデータが準備される。
- 連続A→B→C選択、同一天体への再移動、選択解除、移動取消、取得失敗、定義変更、Play/Domain Reloadで古い結果が混入しない。
- 同時workerは最大1。Hostの二重操作と二重破棄がなく、引継ぎ後に同一payloadを再取得しない。
- GPU/地形poolは同時1天体。選択しただけで現在の地形や表示が消えない。
- 取得済みとupload済みを区別し、既存の描画・接地判定、画質設定、誤差、最大LODを維持する。
- 冷cache/温cache、到着前準備完了/未完了、Cube面境界、Earth/Venus/pack天体を確認する。

計測は画像保存なし・自然dt・同じ実解像度で行い、選択、要求登録、初回取得、デコード完了、引継ぎ、初回描画、各段階開始/終了を同じRun IDに記録する。セル/世代と必須・任意の区分を残し、データ待ち、入力準備待ち、worker投入待ち、実計算、GPU upload/完了待ち、移動許可待ちを分ける。必須/遠方の経路計画CPU時間、worker稼働数、frame中央値/p95、追加メモリも観測する。停止・取消runの総時間を完走の改善率にしない。開始時メモリ80%未満、実行中88%で所有要求を取消し、Editor自体は停止しない。

## リスクと対策
先行準備だけではVGメッシュ生成とGPU upload待ちは残るため、全体約2分の達成は実測で判断する。同期FileStoreの起動や取得をクリック処理へ移すだけの変更は採用しない。準備のために現表示の資源を奪わず、完了しない取消を解放済みとみなさない。

## 対応範囲と計測上の制約
clockはSystemClock、既存高さ/色codecはUnity API非依存のworker経路を使用する。catalogも取得元の追跡wrapperを通し、終了時に未回収要求を取消する。予算上限はdecoded32MiB/encoded16MiB/in-flight8MiB、取得2件。目録とbuffer poolの追加実メモリ、HTTPの通信/main thread bridge、VGメッシュの先行生成は今後の計測・判断対象とする。

## 合意状態
利用者の明示的な実装指示に基づき実装。選択/移動通知、worker単独所有、ローカルHostとEarth/Venus供給元の引継ぎ、予算復帰、取消、検証用cacheとon/off指定を追加した。親fallbackによる移動判定変更は適用しない。全8惑星の性能受入は数値計測の結果で別に判断する。
