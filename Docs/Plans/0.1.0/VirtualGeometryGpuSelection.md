# VG の GPU 選択: 実snapshotと選択round

上位仕様は [VirtualGeometryNaniteMigration.md](VirtualGeometryNaniteMigration.md) §3.4 の承認済みG2（CPUの粗いアンカー＋GPUでの細分化）。この文書はそのデータ契約を具体化する。基礎部品に続き、実Layerのslot/readyとconsumer別GPU表の差分接続もAssetsへ適用した。実snapshot上のGPU誤差判定・分割1回・実Layerへの子の要求も接続した。既存EditorのD3D12で新しい11件と、全VG702成功・失敗0・計測用スキップ1、ストリーミング249全成功を確認した。自動描画の選択は引き続きCPUで、誤差優先採用も接続済みだが、全階層のcontroller・GPU描画への統合は残る。

## 識別子

- `PlanetCellKey` と同じface・level・X/Y各96 bitを保持する。位置のfloat近似をidentityに使わない。
- structured buffer上で32 B（8 uint）。Xの下位から3 word、Yの下位から3 word、face3 bit＋level7 bit、予約word（0）。残りのmetadata bitも0とする。
- CPUの既存keyとの変換境界ではulongを使える。GPUに対応する親子・包含・hashの演算はuint32だけで行う。32/64/96 bitの境界でshift32の暗黙の挙動を使わない。
- keyの形式は96段を表せるが、実際の生成の最大階層は既存の `PlanetCellFrame.MaximumLevel`（94）を維持する。

## 常駐表

- keyからslotとその世代を引く。slotだけを信頼せず、pool世代（epoch）も確認する。
- 検証用snapshotのentryは48 B（key32 B＋slot・slot generation・pool epoch・occupiedの4 uint）。表は2の累乗のopen addressingとし、CPUで構築する参照版を先に検証する。
- `Absent`、`Pending`、`Ready`、`Stale`、`Invalid`を区別する。未準備を準備済みとして扱わない。
- GPU生成が完了したslot世代は別のuint配列で確認する。CPUが所有するkey/slot表とGPUが更新する生成完了状態を同じflagへ上書きしない。
- lookupの最大probe数は、構築時に実際の全entryの最大変位から決める。全resident keyを取り出せることをテストし、固定回数での無言の取りこぼしを避ける。
- 本番のCPU更新は上位設計どおり差分。snapshotの全再構築・全転送を毎frameの方式へ採用しない。構築とlookupのコスト・メモリ・probe分布を分けて測定する。

### Layerの実slotとの接続

常駐表の入力を通常のLayerの割当・生成完了・CPU接地昇格・退避へ接続する。毎frame全slotを走査せず、割当とreadyの変更をdirty slotへ集める。各consumerのmirrorは独立したproducer/ackを持ち、初回だけ全表を初期化し、その後は52 Bの表差分と8 Bのready世代差分を転送する。CPU更新中に古い転送のackが届いても新しい変更を消さない。

GPUがsnapshotを読む間はそのLayerのslot退避を保護し、容量不足の要求は捨てずに次の更新へ残す。読み戻しの完了で保護を返す。Rebuild/OnDisableでは旧mirrorのbufferを即時解放せず、callback後に解放する。新しいLayer世代へ古い結果を公開しない。通常frameへ同期readbackやWaitAllRequestsを入れない。

GPU選択controllerへ続ける際は、このsnapshotを同じcommandの誤差評価・cut更新へ渡す。初期の粗い被覆には接地の強制細分化を含め、以後の細分化をCPUの全走査で作り直さない。カメラ移動直後に旧視錐台の可視集合だけを描かない。選択GPU bufferから描画record/共有indexへ進み、通常frameの全cut readbackとCellごとのLogical配置を残さない。既存のCPU準備にも大きな超過があるため、選択だけのGPU化で4 msを達成したとはしない。

通常のHeightTerrainSourceで、生成待ち→CPU/GPU ready、CPU接地昇格、slot再利用、consumer別の差分、読取り中Rebuild、callback例外と再入後の資源保護を実GPUで確認した。接地登録だけでbaseのreadyが変わらない場合も、旧/新pinned slotをdirtyにし、接地用には未準備な量子化頂点の世代をGPUへ残さない。

`TryProbeGpuResidency(consumer, queries, callback, out reason)` はこのsnapshotの照合入口である。初回以外は同じ表を差分更新し、読取り中のCPU更新はslotごとの最新値をqueueへ残す。ackの後に次の差分へ移すので、初期化の完了前に変更が来ても全表再送を繰り返さない。`ReleaseGpuResidencyConsumer` で不要なconsumerを外す。`GpuResidencyStorageBytes` は現在登録中のconsumerが持つ表/ready/statusの量で、取消後にcallback待ちの旧buffer、batch入力とreadback出力、頂点poolは含まない。

callbackはsnapshot時点の結果で、現在の描画cutの公開許可ではない。接地/視点/予算の変更と現在のreadyを、cut公開時にも照合する必要がある。GPUの誤差・可視性判定、分割1回の予算と要求は以下へ接続済み。Display写像自体、全階層のcontroller、優先度整列と描画完了までのslot保護は残る。GPU選択全体やframe時間の受入、写真・動画・WebGPUの実行は未了。常駐表の接続時点は `residency-live-native-evidence.json`、現在のコードと回帰は `gpu-round-native-evidence.json`。

## 子の準備と親へのフォールバック

4つの子すべてのkeyが一致し、epochとslot世代が有効で、生成完了世代も一致する場合だけ細分化できる。いずれかが未準備なら、準備済みの親を描き、足りない子の要求を出す。選択・描画・生成のGraph依存と、frame間の常駐更新が必要である。識別子やlookupだけの成功で、この不変条件のGPU実行まで証明したとはしない。

### 実snapshot上の選択round

resident/ready差分の適用と同じcommandで、E1/E2・視錐台・地平線の判定、子4つの確認、安定prefixによる予算内の交換、不足する子の要求を行う。mirrorの読取り保護はその完了まで保つ。接地登録が変わったときは、pool epochが同じでも旧roundを採用しない。

この接続では、CPUで準備したcamera相対boundsと、必要なら既存Display写像の結果をGPU判定の入力にする。Logicalの絶対位置をGPUのfloatへ変換しない。継ぎ目の分割許可は呼出し側が明示し、未許可なら親を維持する。接地で固定したnodeは分割しない。GPUで得た要求は実Layerの要求queueへ戻す。

1 roundの成功は、全階層のcontroller、優先度整列、GPUの描画record、Display写像自体のGPU化、4 msの受入を意味しない。初期のcoarse cutからroundを繰り返す制御とGPU描画へ接続した後に、同条件の映像と時間で判断する。通常frameの全cut readbackは最終方式へ残さず、ここでは接続・被覆検証のために候補と要求を読み戻す。

`TryRefineGpuSelection(consumer, cut, controls, view, leafBudget, requestCapacity, callback, out reason)` が実Layerの入口である。入力は重複・祖先の重なりがない1〜4096 nodeで、GPU結果の世代、現在のready、接地token、誤差設定・予算の変更を検査してから、不足する子を実際の要求queueへ入れる。同じconsumerがreadback待ちなら、Logical差分とDisplay写像を再計算する前に待機理由を返す。callbackの候補を自動描画cutへ差し替える処理はまだ接続しない。

Native11件ではN=8/16で、GPU要求→子のGPU生成→次roundの親から子4つへの交換を確認した。CPU接地の固定、接地登録・Rebuild・設定変更後の旧結果拒否、要求overflow時の親維持、継ぎ目許可なし、無効geometry/世代/予算の非公開、同じconsumerの待機中にDisplay写像を実行しないことも検査した。E1/E2の透視・平行投影・事前に写像したDisplay入力と地平線のCPU参照との差は、この試験範囲で最大相対約2.34e-7。実場面の画素誤差・性能の受入ではない。

8カーネルはDXC cs_6_0とFXC cs_5_0をwarning-as-errorで通過した。storage bindingは最大7本、shared memoryは最大2048 Bで、64 bit atomicを使わない。これだけでWebGPUの変換と実行を証明しない。

## 検証範囲

CPUでは既存96 bit座標とBigIntegerを独立な参照にし、親子・祖先・包含・格納配置、hashの固定ベクトル、collision、pending、stale epoch、slot再利用を検査する。GPU側は同じuint32表現をHLSLへ実装し、DXCで構文・型・ABIを確認する。D3D12の基礎実行一致は確認済みで、実Layer接続も以下のNative試験で検査する。WebGPUは別の受入に残る。

## 残る接続

### 誤差による優先採用のステージ

[誤差優先採用](VirtualGeometryGpuPriority.md)をAssetsへ適用し、Unity D3D12で全VG702成功・失敗0・計測skip1、streaming249成功を確認した。全配列をCPUへ戻してsortせず、GPUで分割と要求の採用境界を求める。単独D3D12の10ケースは成功した。実mirrorのUnity2件も成功した。通常描画や全階層controllerの受入ではない。正本は `gpu-priority-unity-evidence.json`。

### GPU描画recordのステージ

[GPU cutから描画record](VirtualGeometryGpuDrawRecords.md)では、GPU countとslot/アンカーcacheから既存64 B recordを生成し、CPU countを介さずcull/indirect引数へ渡す。単独D3D12とLogical参照936組の照合、同じviewのfallbackとstamp拒否は成功した。Graph APIはコンパイル済みで、実接続試験は適用後に行う。sourceのcache producer・全階層controller・参照/退避の寿命と実RenderFeatureへの配線は未了。

### 実GPUの微小角（確認済み）

実GPUでは組込み `tan` と `sin` が約9.54e-8 rad以下を0へ潰し、アンカー位置の一致試験を失敗させた。直接probeの値は `gpu-small-angle-probe.txt`。GPU生成の法線ゼロ化も同じ原因だった。`PlanetGpuSmallAngle.hlsl` で|x|≤1/8に `x*(1+x²*(1/3+x²*(2/15+x²*17/315)))` を使い、アンカーと生成の両方へ適用した。最初の省略項は約1.7e-10以下で、この区間のfloat丸めより小さい。

正負52角度（最大0.1 radから約7.9e-32 rad）でCPUのdouble `tan` への相対誤差2e-7未満をネイティブ回帰で確認し、既存の6面・深いkeyのCPU floatとの一致も成功した。Logicalの個別な子中心とアンカー相対式との差が深い階層で大きい問題は別であり、これを解決済みとはしない。結果は `gpu-foundations-native-after-small-angle.xml`。

GPU誤差判定・予算内の1 round・要求readbackとGPU生成のreadyは接続した。アンカー相対位置の実描画、優先度と全階層のcontroller、辺・角の整合、描画完了までの寿命は別の接続作業である。接地の固定を維持し、旧経路は上位仕様の段階5受入まで保持する。

## 分割1回分のGPU処理

入力は重複・祖先子孫の重なりのない準備済みのcutと、誤差・継ぎ目・接地から得た分割許可。各nodeを「自分1つ」または「準備済みの子4つ」へ置き換える。この処理だけで誤差評価や継ぎ目の解決が完了するとはしない。

- CPU/GPUの常駐表と生成完了世代は、分割の処理から新cutの描画完了まで同じsnapshotとして固定する。旧cutと親・参照する祖先のslotはその間に回収しない。世代の再利用を許す制御と接続するまでは、単独のlookup成功をframe全体の保証にしない。
- GPUの実行順で予算を奪い合うatomic ticketは採用せず、入力順に安定したprefix sumで採用する分割を決める。子4つへの交換は+3なので、採用数は `floor((min(予算,出力容量)-入力数)/3)` 以下。scatter位置もprefixから求め、容量を超える要素を黙って捨てない。
- 入力順は優先度を反映する必要がある。分割1回の安定性は、CPUのbest-first選択との同一性、最終的な画質、全体のLODバイアスを代替しない。
- 子の要求も親ごとの4 bit maskをprefixで詰める。queueが満杯ならoverflowを明示し、親は描ける状態を保つ。Pendingは二重要求しない。
- 入力親が未準備・世代不一致、入力数が予算/容量より多い、出力の整合が壊れた場合は新cutを公開しない。既存の準備済みcutを保護したままcontrollerが次の更新を行う。pool epochまで変わった旧cutをそのまま描けるとは約束しない。
- 1回の分割は被覆と選択数上限を保つ。角のmorph競合や辺の2:1は別の許可条件として解決し、許可未確認のnodeは親を維持する。

分割の基礎実装は `Runtime/World/Gpu` と `VirtualGeometryTerrainSelect.compute` にある。CPU参照の独立した面積・重複oracle、予算境界、生成待ち、世代変更、要求overflowを検査する。実snapshotのroundはReset→GenerateHints→Evaluate→LocalScan→BlockScan→Scatter→Finalize→PackRoundの順とし、各dispatchの依存を明示する。D3D12の実Layer接続は確認済み。誤差評価から自動描画までの統合は未了。

### オフライン結果（2026-10-25）

識別子15、差分表6、子の準備3、分割の被覆・予算15、アンカー5の計44ケースがEditor外で成功した。GPU関数は微小角の回帰を含む15件が既存EditorのD3D12で成功した。DXCでは微小角probeを含む14カーネルを検査する。分割カーネルのstorage bindingは最大7本（Scatter）で、32 bit atomicのみを使う。WebGPUでの変換・実行や、全体のframe時間の証拠ではない。

7万resident、131072 entry（48 B/entry）の参照snapshotは6,291,456 B。CPU測定で全再構築は約12 ms、全7万lookupは約6 ms、平均probe1.581、最大37だった（時間は実行ごとに変動する。詳細は結果ログ）。毎frameの全再構築には採用しない。GPU lookup・転送、その他のCPU処理との合計は未測定。

基礎部品のEditor外再実行: `Tools/Invoke-VgGpuSelectionOffline.ps1`。当時の測定は `gpu-selection-offline-verification.json`、`gpu-residency-cpu-benchmark.txt`。現在の正本は `gpu-round-native-evidence.json` と同名prefixのXML。前段の `gpu-round-before-pending-fastpath-*.xml` は当時の結果として固定する。

## アンカー相対位置の精度実験

G2の残りの前提である「アンカーの下10段のfloatで足りる」を、先に独立して測る。64 Bのアンカーはkey32 B、中心の正接・半径・角度幅16 B、球面原点からcameraまでのLogical差をfloatにした値16 Bとする。cube面の軸はkeyのfaceから求める。

子のkey全体をfloatに変換せず、アンカー以下の最大10 bitだけを使って中心の角度差を求める。球面位置も大きな絶対値の引き算にせず、既存 `SpherePoint` と同じ正接・正規化の差の式で計算する。CPUの独立な参照は、子自身の `PlanetCellFrame.SphereOrigin` とアンカーのLogical差である。誤差はmだけでなく、子のquadと画素に対する比で記録する。

これは位置の精度実験であり、高さ・bounds・Display写像・HZB・GPU誤差選択の実装ではない。深い階層や大きい半径ではLogical側の固定小数点の丸めも参照へ影響するため、結果を見てアンカーの更新条件と許容範囲を決める。

### 精度の結果と制約

**Fact（CPUでのfloat模擬）**: 半径128 m・月・地球・1e19 m、6面、端・内部、アンカー以下0/1/3/10段を比較した。アンカー階層0/8/26/64（子は最大74）の1152サンプルでは、Logicalから求めたcamera相対位置との差は最大0.000704 quad。cameraの高さは各子のquadの1000倍（射影倍率1000で約1 pxを想定した近接条件）とした。実画面を測った値ではない。

**Fact（適用上限の未解決点）**: アンカー階層80/84も含む1728サンプルでは、0.01 quadを超える192サンプルがあり、子の階層94で最大1.958 quadだった。一方、同じアンカーの `PlanetCellMeshBuilder.SpherePoint` の安定なdoubleの差の式との比較は全範囲で最大0.000626 quad。Logicalで子の中心を個別に作った値と、このdoubleの差の式との違いは最大1.958 quadだった。差の大半はfloatの相対位置計算以外で生じている。

**Hypothesis**: 深い階層での子の中心の個別計算に、Q95.96での正接・正規化・半径乗算の丸めが表れている。上限を94と定義しただけでは、全階層で0.01 pxの精度を保証できない。各演算の誤差の内訳は未確定。

**Guardrail**: 10段という深さだけを根拠にG2の全域での精度を宣言しない。GPUでの一致、必要な実階層の範囲、Logicalの丸めとアンカー更新条件、接地の固定と境界を確認してから接続する。未対応範囲を黙って公開しない。

証拠: `gpu-anchor-precision.csv`、`gpu-anchor-precision-summary.txt`（上記の同じ結果フォルダ）。CPUテストの成功数へ、深い階層の閾値違反の実験を合格として加えない。

## 常駐表の差分更新

全再構築がCPU予算を超えるため、privateなopen-address表をCPUで増分更新し、変わったentryだけをGPUへ送る。削除はbackshiftで後続を詰め、tombstoneを使わない。既存HLSLのempty/occupied契約を変えず、衝突とwrap-aroundを検査する。最大probeは削除時に小さくせず安全側の上界を保つ。

初回のGPU bufferは未初期化なので、最初のpatchは全entry（空も含む）を渡す。その後は変更位置をまとめる。patchの作成だけではdirtyを消さず、同じrevisionへのacknowledgeで消す。新しい変更の後に古いpatchのackが来ても、その変更を失わない。

同じpool epoch内でslotを複数のkeyに割り当てない。容量やslotが足りなければ既存の表を保ち、追加できない結果を返す。slot回収・親/旧cutの保護・GPU fenceを管理するpool controllerは別の責務であり、表の更新クラスだけで実現したとはしない。frameの選択・描画の間へpatchを挿入せず、前の利用が完了したbufferへ適用する。

CPUのDictionaryを独立な参照にして、衝突群の削除、slotの再利用、差分を適用した配列との完全一致、古いack、容量超過を検査する。7万常駐に対して少数だけ変わる条件で、更新CPU時間・patch byte数を全再構築と分けて測る。実Layerへの差分転送とmirrorの読取り寿命は上記8件で確認した。実際の選択cutと描画資源の寿命・性能は別に残る。

**ステージ結果**: 6つのCPUケースが成功し、2千回のランダムな更新・削除、配列末尾をまたぐ衝突群、別instanceのackの拒否を含む。7万常駐の千件を入れ替える最新7回の測定では、更新・patch・scatter packet作成の中央値0.8231 ms。初回2.7517 ms、以後0.79〜1.57 ms。同じ更新後のresident配列を全再構築すると13.05〜16.35 msだった。実frame時間、GPU転送、GCの長期的な影響は未測定。

差分はentry48 B＋転送先index4 Bの52 B packetにして1回で転送し、ResetPatch→ValidatePatch→ApplyPatchで反映する。最初の全packetは6,815,744 B、その後の上記測定は約103 kB（初回の入れ替えは157,560 B）。数千回の `SetData` を毎frame呼ぶ設計にはしない。範囲外、順序/重複、epoch等が不正なら検査dispatchで失敗させ、適用dispatchは全体を変更しない。この性質の実GPU4件もD3D12で成功した。GPU転送時間・描画との並行利用の寿命は別途測る。

1つのbuilderは1つのGPU表を想定する。複数bufferへ交互に更新する場合は、複製ごとのack/journalとGPU fenceを追加する。GPU利用中の表を同時に上書きせず、適用完了・検査成功を確認する前にdirtyを消さない。

証拠: `gpu-residency-delta-benchmark.txt`、`PlanetGpuResidencyBuilderTests-offline.txt`。差分computeはステージの `PlanetGpuResidencyApply.compute`。本番poolのslot/readyは差分接続済み。選択cutとRenderGraphの統合は未了。

## GPU描画recordの接続状況

[GPU描画record/Graph](VirtualGeometryGpuDrawRecords.md)の9ファイルを適用し、GPU count・接地原点・同じviewの粗いfallbackをUnityの実Graphで確認した。現在の全VGは705成功/失敗0/計測skip1、streaming249成功。これはrecord公開APIの確認で、通常のRenderFeatureはまだCPU選択を使う。sourceのgeometry差分、全階層controller、GPU morphとslotの描画寿命を接続してから実場面を測る。汎用メッシュとの境界は [共通クラスタ契約案](VirtualGeometryCommonClusterContract.md) に分け、全面統合済みとは扱わない。

[実Layerのgeometry差分producer](VirtualGeometryGpuGeometryProducer.md)も接続した。generationとreadyを同じpacketへまとめ、接地の正確なCPU頂点が揃うまでready=0を保つ。現在の全VGは715成功/失敗0/計測skip1、同じRuntimeのstreaming249成功。CPU journalと実source→GPU recordの照合までで、通常frameのGPU patch適用、全階層controller、描画の寿命と自動描画は未了。正本は `gpu-geometry-unity-evidence.json`。

geometry差分のGPU適用も同じGraphへ接続し、全VG717成功/失敗0/計測skip1、streaming249成功を確認した。packet全件検査の失敗はgeometry/readyの両方を保持し、後続recordの公開を止める。現在の正本は `gpu-geometry-upload-unity-evidence.json`。共有GPU資源の寿命、全階層controller、通常描画と実場面の受入は未了。
