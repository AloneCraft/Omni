# SolarSystem：Job＋Burstの近接frame改善

## 目的と不変条件

水星近接時のframe回帰を解消し、CPU削減と必須準備待ちの改善を保ってWindows Editorの既定化を検証する。単一pool、N・最大LOD・TargetPixels・生成値・接地安全・117秒基準尺を維持する。既存の可視優先・局所bounds・段階的進行を画質低下で置き換えない。

## 観測と切り分け

前回の全8惑星はLegacy126.407秒 / CPU243.344秒に対しJob＋Burst124.139秒 / CPU147.141秒だった。水星単独のDescend中央値は91.490ms→120.108msで悪化し、固定時刻の品質画像でもJob＋Burstは描画セル数が多かった。これだけでは回収集中と描画増加のどちらが原因か確定できない。

現在のコードではNativeの入力投入・完了回収が複数のpumpから呼ばれ、明示的なframeごとの回収予算がない。これは候補であり、先にProfilerを別診断runで採取する。最初の30frame captureでは回収より割当の増加が大きかった。割当詳細は短い降下中に完了できる16frameへ絞り、座標・slot・eviction・予約登録を分ける。CPU Profilerを付けたrunを性能比較には使わない。GPU frame timingは正の実測が取れた場合だけ使う。

共有Editorの未保存Sceneは追加Sceneとして保持し、診断中の既存Camera/LightをPlay内だけ休止、終了時に元へ戻す。保存や破棄はしない。既存Editorの終了・再起動はしない。

## 手順と合格条件

詳細capture `frame-detail-jobs` は17frame。Allocation.Frameは11.553ms/frame、内訳LogicalCreate 11.109ms、HeightShift 0.361msだった。slot確保は0.008msで、当初の回収・eviction支配仮説をこの区間の根拠にはしない。

採用する変更は、Job backendの可視要求に対するLogical球面frameの非同期準備。Q95.96の既存`PlanetCellFrame.TryCreate`をそのまま最大1本のworkerで呼び、最大128件を保持する。高さprovider・selector cache・slot/poolはmain threadだけが操作する。main側は既存cacheを先に使い、完成した球面frameに現在の高さ補正を適用してからslotを割り当てる。接地必須経路は従来の同期Frame APIを保持する。生成世代の変更で古い準備を除去し、停止で未開始分を解放、実行中の純計算は終了後に捨てる。main threadは未完了Taskを待たない。未完成要求は受付へ保持し、明示`Request`を1回だけ送る既存利用者でも後続pumpで完了する契約を守る。選択変更で不要になった頂点生成は既存のdemand判定で省く。準備中は親の描画を保つ。

同じsourceでinline/workerを切り替え、frame・CPU・準備停止・最終画質を比較する。球面frameと高さ補正後のraw値の一致、128件/1worker、A→B世代の取消、破棄中の完了をテストする。高速化で別のmain処理が支配的になれば、その実測を根拠に次を判断する。

座標準備の移動後、`after-frame-worker-cpu`でmain回収のbounds再計算が2.62ms/frameだった。元のmanaged `Vector3.Min/Max` と `magnitude` の式・順序を保つ非Burst IJobを、頂点生成Jobに依存させる。最終handleはこのJobまでを含み、回収・取消・Retire・終了時解放は既存所有者が最終handleで判定する。Native配列は増やさない。Burst頂点生成のCPU削減を維持し、丸めの異なるboundsで安全判定を置き換えない。

1. 同条件のLegacy / Job＋Burstで入力・回収・GPU upload・選択・描画・frame待ちを記録する。
2. 原因候補を区別する最小実験を行い、支配区間へ最小の修正を入れる。
3. 数値・取消・世代・Native解放の短いGateを通す。
4. 水星を順序も変えて比較し、近接中央値/p95とCPU・必須準備待ち・描画品質を確認する。
5. 全8惑星と画像を別runで確認し、回帰がない範囲だけ既定化する。Burst無効・非対応provider/platformはLegacyの有界処理を維持する。

## 現在の実装・検証状態

### 2026-11-01再開時の追加観測と変更方針

メモリ回復後の最終版で水星A/B・逆順と全8惑星が完走した。逆順の水星でpool満杯時に1frame84〜92セルの退避があり、約375〜392msのframeと対応した。Selection.Flush累計は順方向の0.066秒に対し逆順1.136秒。通常退避は要求ごとに全3072slotと子の存在を走査するため、batchで繰り返す計算を削る。

通常退避の候補をFlush内だけの最小heapへ一度登録し、元の「最古のtouchedFrame、同値なら最小slot」の順を保持する。採用前にversion・使用状態・当frame保護・必須集合・子の存在を再確認し、葉を退避して親が新たに葉になったら候補へ追加する。必須・予測用の別退避が入れば候補を失効し次回再構築する。Flush終了時に破棄する。pool・生成要求・画質・退避の意味を変えず、計算の重複を減らす。旧greedy選択との退避順一致・親の露出・当frameと必須保護を実Layerで検査する。

全8惑星のMarsで観測した17.1秒停止は進行0秒のstream.wait、退避0であり別問題として扱う。退避改善がこれを解決すると主張せず、再比較とStreaming側の実測で切り分ける。

Logical座標のworker準備、非Burst bounds依存Job、Windows Editorの明示Jobs選択、検証CLIの`default`とinline/worker切替を実装した。近接反復比較が未合格のためWindows Editor・汎用source・Playerの既定はLegacy。固定地形Gateは145/145成功、追加10caseもXMLで実行を確認した。Native/世代/接地の既存検査とLogical全field一致を維持する。

座標準備だけの同一source順序違い比較（`mercury-forward` / `mercury-reverse`）ではCPU時間はLegacy55.1〜55.8秒、Jobs25.1〜29.1秒、停止はLegacy1.54〜1.62秒、Jobs0.74〜0.98秒。mainのSelection.Flushはinlineの累計0.995秒からworkerの0.074秒へ減った。Descend全体の中央値は初期データ待ち中の軽いframeに影響されるため、進行位置ごとの比較も併用する。各runはProfilerなし、GC記録0、1920×1080、画像なし自然dt、Native/worker残留0、sceneRestored=true。

2026-11-01 JST、メモリ回復後に水星A/B・逆順、全8惑星、両経路の品質画像16枚を完了した。最終の数値・画像・判定は[最終比較検証](SolarSystemJobsBurstFinalVerification.md)を正本とする。全8はCPU -39.03%、全体p95 -9.45%だが、実時間 +4.27%、水星近接p95の悪化条件が残るため無条件の性能合格は未達。数値・接地・資源解放・今回の画像比較は確認済み。前回のメモリ抑止は解消し、未開始runはUnavailableのまま保存する。

物理メモリ85%以上では新しい重い処理を開始せず、所有要求の正規取消を使う。80%超の所有Unity GCは記録し、異なるGC条件の結果をbackend効果として扱わない。source・実解像度・出発位置・基準尺・app cache条件を保存する。

現在の残作業と採用規則は`SolarSystemStreamingFrameStalls.md`を参照する。同期I/Oのmain thread停止を確認し有界I/Oへ移した。Jobsの再既定化は、排他条件を満たす順序交替6対と全8の採用基準を満たしてから行う。
