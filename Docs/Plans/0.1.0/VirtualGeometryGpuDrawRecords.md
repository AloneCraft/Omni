# GPU選択から共有index描画recordへの接続

## 背景と現状

G2とGPU描画の承認済み設計を具体化する。現在の `TryCollectIndexed` は選択した全CellにLogicalの原点差とmorphを求め、CPU配列からslotと64 Bの `PlanetClusterRecord` を転送する。`PlanetIndexedGraph` はCPUのSelectedCountも必要とする。選択だけGPU化しても、この全件準備と読み戻しを残すとmain threadの予算を達成できない。

## 引き継ぐ契約と目的

既存の64 B record、共有index、Forward/Depth/DepthNormalsの頂点復号を維持し、GPU cutからrecordとslotを直接作る。選択数はGPUの状態から読む。CPUは粗いアンカーと接地の正確な差を準備し、通常クラスタごとのLogical差と全cut readbackを行わない。

## データ契約

- 描画アンカー96 B: 既存PlanetGpuAnchor 64 B、持ち上げたアンカー原点−描画原点と高さ16 B、CPUの単位方向16 B。アンカー以下10段を上限にする。既知の深いLogical丸め問題を解決したとは扱わない。
- slot geometry64 B: Cell局所bounds、HeightShift/QuadArc/予約/flags、親原点−自分の原点、slot世代/pool epoch/親slot+1/親世代。割当・生成完了・親の世代変更時に差分更新する。親のkey一致はproducerが検査する。
- 接地原点32 B: CPUがLogicalで求めたCell原点−描画原点、slot世代/pool epoch/view/anchor revision。camera相対から再び引き算せず、このfloatをそのままrecordへ書いてbit一致を保つ。
- morphの四隅16 B/候補: 同じcutに対して上流で確定した割合を渡す。未解決の辺・角をこのwriterで0へ隠さない。接地/固定nodeの非ゼロmorphは拒否する。

球面の持ち上げ差は、`sphereOffset*(1+childShift/R)+anchorDirection*(childShift-anchorShift)` とする。小さい単位方向の差を直接引かず、共通の大きな持ち上げも打ち消してから足す。平面ではXZの子領域差とYの持ち上げ差を使う。CPU参照と実GPUで位置・morph・paddingを比較する。

## 状態と公開

GPU stateは20 uint。0〜7は既存frontier、8〜11はpriority scratch、12〜15はpool epoch/view/cut/anchor revision、16〜19はrecordのstatus/有効数/公開可否/要求数。入力数はstate[5]であり、CPUの上限はdispatch容量にだけ使う。

Reset→Write→Finalize→Commitを同じsnapshot/queueに記録する。Writeのstorage bindingは最大8本へ収める。key、アンカー範囲、slot/親のready世代、接地原点のstamp、有限値を照合する。全候補が有効な場合だけCommitでactive record/slot/stateを更新する。無効な候補の部分描画や、容量超過の黙った切捨てをしない。

失敗時に残るactive集合は旧stampのままである。別viewの古いrecordをそのまま描いてよいという意味ではない。controllerは同じviewで旧準備済みcutを再投影するか、現在viewの粗い被覆を準備してから描く。slot/親・geometry・exact原点は描画完了まで保護する。現行mirrorのreadback保護だけで描画の寿命を保証したとはしない。

recordの出力はCamera/frameごとのGraph transient資源とし、冒頭でactive stateを空にする。現在viewの粗い被覆を先に書き、細かい候補のCommit失敗時もその同じviewのrecordを残す。前frameの原点を新しいviewへ流用しない。持続するのはcontroller側のcut keyであり、recordの座標は各frameにGPUで再投影する。input cut/morphの実容量と出力容量は別に検査する。

## 描画への移行

importした外部GraphicsBufferはURPのGraph descriptorを保持しない。`PlanetGpuRecordBuffer.Import` で実資源のcount/strideとhandleをまとめて渡し、生成したGraph bufferは `Created` でdescriptorから同じ契約へ変換する。recordの入力容量はこの契約で検査し、importしたhandleへ `GetBufferDesc` を呼ばない。Graph出力のdescriptor検査は維持する。

GPU countを読むcullは、CPUに既知の容量を上限として走査する。skirt領域の開始は容量×grid cluster数へ固定する。GPUの実選択数をCPUへ戻してMaterialPropertyBlockを書き換えない。Graphでは選択state、record、slot、bounds、可視一覧、引数を同じimport handleで受け渡し、書込みから描画までの依存を宣言する。旧経路は維持する。

cullはpool epoch/view/anchor revisionの一致を必須にする。同じviewの準備済みcutは、最新要求とcut stampが違っても描ける。新しい候補が拒否された際に同じviewの粗い被覆を消さない。別view・別poolのactive stateは描かない。

## 検証と未了範囲

ABI、球面6面・平面、N8/16、親/接地、stamp変更、不正入力、部分workgroup、容量を検査する。CPUのLogicalな原点差と比較し、接地はbit一致を検査する。GPU上のcountとrecordからcull/引数までを比較する。単独D3D12の成功はUnity RenderGraph、全階層controller、辺・角の解決、実画面の穴率、WebGPU、4 msの受入ではない。

合意範囲は承認済みG2・CPU接地維持・GPU駆動描画の具体化。ユーザーはEditorを1つ起動して検証することを許可した。ステージの単独検証、Assets適用、実場面の受入を分けて記録する。

## 現在の単独検証

`Temp/GeomorphVerification/GpuDrawRecords/` にrecord生成、GPU countのcull、RenderGraphの記録/描画APIをステージ実装した。9ファイルをAssetsへ適用し、現行Unity/URPでコンパイルした。Graphの実GPU接続2件は0.307秒で成功し、GPU count・接地のbit一致・未準備/容量超過候補の拒否と同じviewの粗いfallbackを確認した。Unity D3D12の全VG705成功・失敗0・計測用スキップ1、streaming249成功も確認した。

単独ハードウェアD3D12で、936組のLogical参照（球面6面・平面、N8/16/64、半径/一辺128〜1e19、子階層74まで）を検査した。公開939回は936組に空集合とcull guardの2条件を加えた数。候補拒否15条件、cull/indirect引数954回も成功した。接地原点1,642点はbit一致。通常原点の各成分の誤差は最大0.0034405 quadだった。画素誤差の測定ではない。

旧CPU countを0にしてもGPU countから引数を作ること、容量基準のskirt領域、別viewの拒否、同じviewの準備済みcutの維持、input容量がoutput容量より小さい場合、transient初期化とbuffer末尾のcanaryを検査した。入力データはRunごとの新しいディレクトリに作り、export件数とNative件数を照合する。

GPUのframe内record資源は論理サイズで `132×capacity+24 B`（candidate/active record、slot、active header）。geometry64 B/slot、接地原点、cut、state、driverの割当量は別に数える。Nativeの成功は実場面のメモリ・4 ms・fps・映像・WebGPUの受入ではない。

単独の再実行は `python Tools/Verify-VgGpuDrawRecords.py` と `Tools/Verify-VgGpuDrawRecordsManaged.ps1`。AssetsのUnity接続は `run-virtual-geometry-tests:VirtualGeometry.World.Tests.PlanetGpuDrawRecordGraphTests` で実行する。適用前ステージの証拠と、適用後のsource/XMLを区別する。結果は `TestResults/Geomorph/20261025-135846/gpu-records-native-evidence.json`、`gpu-records-staged-evidence.json`。実Layerのgeometry/親/接地のCPU差分producerは [実装・検証済み](VirtualGeometryGpuGeometryProducer.md)。GPUでの差分適用APIも接続し、実sourceからrecordまで検証した。持続するbuffer管理と全階層controller、GPU morph/辺・角、slotの参照/退避と描画完了までの寿命、既存RenderFeatureからの実配線は残る。

適用後の正本は `TestResults/Geomorph/20261025-135846/gpu-records-unity-evidence.json`、`gpu-records-full-vg.xml`、`gpu-records-streaming.xml`。import後に修正したGraph入力契約と試験の後始末は、現在のsource hashと元の適用hashを両方記録する。適用前の `gpu-records-staged-evidence.json` は当時のステージ証拠であり、現在のGraph sourceを実行した証拠として使わない。

## active描画から寿命追跡へのGPU接続

通常描画接続では、active Slotsのuint（4 B）を寿命追跡のuint2（slot、世代、8 B）として解釈しない。専用Graph passがactive headerのepoch/view/anchor revisionと公開状態を照合し、geometryの世代を用いてprimaryと親の参照を生成する。親なしはprimaryを重複して記録し、親がある場合はmorph係数にかかわらず保護する。追加資源は最大16 B/active容量と8 Bのheaderで、既存recordの64 B ABIを変えない。CPUへの全cut readbackは追加しない。

header不正はepoch不一致、slot/世代不正は不正参照として既存lifetime Markへ渡す。部分的に妥当な参照があってもSafetyを立て、そのframeでの退避を拒否する。同じviewの粗いfallbackはcut stampが最新候補と異なり得るため、cut stampは非零を要求し、要求stampへの一致を強制しない。

実GPUで、親とprimary両方の使用frame、親なし、空cut、部分workgroup、不正header、slot/親世代の異常による退避停止を検証する。入力は既存PlanetGpuRecordBufferとし、出力をpool.MarkUsageへ接続できる型で返す。これは通常Featureとcontrollerの配線の前提であり、pass単独成功を移行完了としない。

### 使用参照passの実装と検証

`PlanetGpuRecordUsageGraph` と `VirtualGeometryTerrainUsage.compute` を適用した。追加3試験（7条件）、実record producer接続2試験、実Layerのpool接続6試験が成功した。coarse fallbackは最新候補とcut stampが違っても同一viewなら使用参照を生成できる。全VG759成功・失敗0・計測skip1、World560成功・失敗0・skip1、streaming249成功。361入力のソース/DLL指紋は前後同一だった。正本は `TestResults/Geomorph/20261025-135846/gpu-record-usage-unity-evidence.json` と対応XML。通常Featureとcontrollerの配線、実画像・性能・WebGPUは別の受入として残す。

検証中に、新passの値の比較前だけでなく未変更のrecord試験にもGPU readback timeoutが出た。SRP提出だけのdriverは333/297 frameを処理しても十分でなく、PlayerLoop更新要求の追加でも改善しなかったため、その追加は撤回した。検証driverに非同期のGL.Flushを加えた条件では既存2件、新3件、統合2件と6件、上記の全体回帰が成功した。15秒の待機期限や通常Runtimeは変えていない。前面状態・driverの内部状態を完全に切り分けたとはせず、失敗XMLと比較条件を保存する。
