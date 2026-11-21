# VGのGPU高さ生成の実装詳細

## 背景と引き継ぐ仕様

上位設計は `VirtualGeometryNaniteMigration.md` §3.7と段階6。GPU高さ生成と接地領域のCPU維持は承認済み。本書はその実装詳細であり、検証前の新経路を既定にしない。kernelと入力の基礎部品はAssetsへ適用し、既存EditorのD3D12で専用8件が成功した。生成入口の完了管理もAssetsへ適用し、CPU21件・Component9件・実dispatch/readback GPU2件・更新後の生成GPU4件の計36件が既存Editorで成功した。通常の地形からGPU生成を依頼する共通入力とdispatchも明示指定の経路として接続済み。Streaming専用アダプターも接続済みで、デモの既定配線は未変更。Editorの再起動や別Editorの起動は行わない。

## 現状の観察

- `PlanetCellMeshBuilder` は外周1周を含む(N+3)²点の球面位置・高さを求め、中心差分で法線を作る。skirtを含むpool頂点は(N+1)(N+5)個。
- `StreamedPlanetHeightProvider` はcube面の64 quadの高さ格子をCatmull-Romで補間する。格子には外周1周があり、4×4参照が外へ出る箇所は端の値で止める。細かいCellへ固定64 quadの配列をそのまま渡せない。
- `VirtualGeometryClusterSource` は、その生成試行でCPU uploadを完了したslotだけを即時readyへ変える。GPU生成のleaseがあるslotは非同期完了後の世代・要求番号・status・boundsの検査まで未readyを保つ。

## 目的と影響範囲

CPUで頂点ごとのbicubicと多数octaveのノイズを評価する負担を減らす。RuntimeのGPU生成入力・kernel・slot完了管理、Streamingのimmutableな係数snapshot、HeightTerrainSourceの経路選択を対象とする。Moon固有の材質・sceneは担当調整まで変更しない。

## 入力の設計

1. **基の高さ**: source格子のbicubicを、対象Cellの中心を変数原点にした三次多項式へ変換する。16係数をfloatで渡す。生成taskでは基の高さの中心を参照高さとして係数を作り、「基の中心＋CPUで求めたノイズ中心−HeightShift」はtaskの別の値にする。大きな絶対高さをGPUで引き算しない。patchごとに整数の格子範囲を持ち、haloを含む全点を重複なく覆う。
2. **格子境界**: 同じsource補間区間に入る対象列・行をまとめ、必要な4×4の値から係数を作る。端のclampはCPUと同じ。snapshotは係数をコピーするため、作成後はsource格子の寿命に依存しない。入力が格子のhalo外、非有限、またはpatch数予算外なら未対応として返す。親を消さず、準備済みのCPU経路を維持する。
3. **ノイズ**: octaveの整数latticeと中心端数をCPUで求め、小さな球面差からGPUで評価する。長波長の中心値と点の値をfloatで単純に引くと微小な傾きが消えるため、中心からの値の差を安定に評価する。中心値・全体のHeightShiftとの差はCPUで保持し、GPUは変化分を加える。格子の位相、seed、帯域重みは既存のCPU定義を使う。
4. **球面位置**: `sphereOffset × (1 + HeightShift/R) + relativeHeight × direction` を使う。CPUの差の式と照合し、巨大な絶対座標のfloat化をしない。

## 生成と公開

N=8/16では、1 taskを64 threadのworkgroupとし、haloを含む位置・陰影用の接線成分・高さ差を共有メモリに置いてから法線を作る。`vec3`配列へ翻訳された場合の16 B strideへ依存しないよう、共有配列はscalarの配列にする（[WGSLの配列配置](https://www.w3.org/TR/WGSL/#alignment-and-size)）。N=16で頂点出力cache・高さ範囲も含む宣言上の合計は15,992 B。DXC reflectionでも確認した。16 KiB以内だが、UnityのWebGPU変換・実行は未確認。N=64はこのkernelの対象外で既存CPU経路を残す。

陰影位置を接線成分Tと、共通の中心方向cに沿う高さ差hへ分ける。法線は `cross(dv,du) + hv*cross(c,du) + hu*cross(dv,c)`。大きな高さ勾配を含む2つの位置ベクトルの外積で、同じ方向の大きな項どうしを相殺しない。既存CPUの中心差分と同じ式を展開したもので、形の省略や別の法線へ置き換える処理ではない。

生成済みとして公開する条件は、入力の準備、頂点・boundsの有限値、slot世代の一致、生成commandの順序が成立したこと。kernelの結果にはslot・slot version・status・pool epoch・要求番号を返す。同じ割当で再試行した場合も、古い結果バッファの内容を採用しない。要求番号はuintで、既存48 B結果の高さ範囲zwへ上下16 bitずつ正確なfloat整数で返す。番号が一周する前に新しい要求を止める。非同期readbackの結果が古い世代なら破棄し、子4つが準備できるまでは親を描く。接地で固定する領域はGPUへ渡さずCPU生成と同じ頂点を維持する。readyのslotへのGPU上書きは、別slotでの準備・切替がない限り行わない。

## 移行と検証

まずbicubic snapshotとGPUの係数評価を実装し、元のCatmull-Romとの差を独立なCPU参照で測る。次にノイズの安定な差、球面位置・法線・skirt・boundsを実装する。その後にslot完了管理とHeightTerrainSourceへ接続し、Streamingアダプターを加える。

CPU/HLSLのABI、N=8/16のhalo・境界・clamp・高い基準高さでの微小変化、無効入力と全範囲被覆を確認する。GPU実行ではCPU生成との位置差（Cellサイズの1e-5以下）・法線差（0.05度以下）、生成待ち・slot再利用・失敗時の親維持、接地保護を確認する。最後に同条件の画像・動画とWebGPUのmain thread/GPU時間を測る。

## 未決事項と合意状態

上位設計のGPU生成を進める方針は承認済み。patch数・生成batch数・一回の転送量は測定で決める。snapshotのCPU一致だけでGPU生成や実機性能の完了と扱わない。アンカーとLogicalの深い階層の精度問題も、別途未解決として維持する。

## 現在の検証結果

中心を変数原点にしたbicubic snapshotとHLSL評価を実装した。CPU7ケースが成功し、N=8/16/64のhalo全点、source格子境界とclamp、source配列の再利用後の不変、無効入力時に部分結果を返さないこと、80 BのABIを確認した。ランダムな量子化格子の補間差は最大約1.54e-6 m。約100万mの基準高さに微小な傾きを重ねた合成例では、絶対高さのfloat同士の引算の誤差約1.25e-5 mに対し、中心差の係数は最大約1.91e-11 mだった。

安定なノイズの差と生成kernelを追加した。CPU計28ケース、DXC3エントリーが成功。生成kernelは32 B頂点、skirt、既存pageと同じcluster構成のbounds、全slotのbounds・高さ範囲・statusを出力する。CPUのfloat模擬と既存のdoubleメッシュ生成の比較では、半径128 m/1,737,400 m、N=8/16、階層0/8/20/26の6条件・全6面で、位置差最大約2.32e-6 quad、法線差最大約2.94e-5度だった。これは試した条件でのCPU比較であり、全階層や実GPUの精度保証ではない。

実GPU向けの8ケースは、Assetsへの適用後に既存EditorのD3D12で全成功した。初回は微小角の組込みtanが0となり、N=8/16の法線が無効になる2ケースが失敗した。共通の微小角多項式へ変えた後、6面・疎なslotの位置と法線・別の陰影高さ・cluster boundsがCPUと一致し、bicubic、ノイズ差、無効入力時の書込み防止も成功した。slot完了管理は後述の生成入口へ接続済み。通常の地形のlive dispatchは後述の明示指定で接続済み。Streamingアダプター、接地の実描画比較は含まない。実GPU結果は `gpu-foundations-native-after-small-angle.xml`、Editor外の結果は `gpu-generation-offline-verification.json` と `gpu-*-cpu-tests.txt`。WebGPUは未検証。

### ノイズの値の差

同じlattice箱の中では、quinticの差を直接求めれば、中心端数へ微小な変位を足して丸める必要がない。F(t)=6t⁵−15t⁴+10t³の差は、d×{30t²(t−1)²+d×[30t(2t²−3t+1)+d×(60t²−60t+10+d×(30t−15+6d))]}。cornerの重みの差とgradientへの変位の内積から、Perlin値の差を求める。

箱をまたぐ場合は、変位線分をlattice境界で区切って差を足す。差のclampも、近い2値を引き直さずに扱う。1軸±16 lattice、最大52区間を契約とし、範囲外・非有限値・未完了は失敗として差を公開しない。生成時の帯域制限で残るoctaveについて、この変位範囲を満たす入力だけを用意する。

独立なdecimal参照とのCPU12ケースが成功した。1e-12〜1e-4 latticeの微小変位では、変位の大きさで割った最大誤差は約4.1e-7。最大16 latticeの複数境界通過では、ノイズ値の最大絶対差は約4.98e-7。uint2による符号・carryを含むHLSLもコンパイルし、専用のGPU値の一致2件も成功した。live生成の負荷は未検証。

## 次の接続で守る境界

### 非同期生成のslot所有権

GPUが書き込んでいるslotは、要求が不要になってもfence完了まで再利用しない。CPU側のleaseはpool epoch・slot・割当version・dispatch serialを保持する。versionが同じまま再試行してもserialが違えば古い完了通知を採用しない。完了後にだけ、成功ならready、失敗なら再要求、解放済みなら物理slotの返却へ進める。poolを作り直した場合は古いlease群が終わるまで古いbufferを保持し、新しいpoolへ完了を流用しない。

接地が生成中のslotへ移動した場合はCPUへの昇格を記録し、GPUの成功をそのままreadyへ公開しない。書込み完了後にCPUの正本を配置してから公開する。接地がGPU生成済みのreadyなslotへ入った場合もCPUへ昇格させ、CPUの頂点を配置するまでは接地用のreadyを返さない。生成待ちの描画は親で覆う。親がないrootは常駐CPUアンカーとしてGPU生成へ渡さない。既にreadyなslotをGPUがその場で書き換える経路は作らず、別slotで用意して切り替える。完了の処理はpending要求が空でも毎frame行う。この所有権とbuffer保持は既存の生成入口へ接続済み。

lease、ClusterSource入口、Layerのslot世代・接地・boundsとの接続をAssetsへ適用した。既存EditorのD3D12でCPU21件、Component9件、実dispatch/readback GPU2件、要求番号の書戻しを加えた生成GPU4件の計36件がすべて成功した。全VGは608件中607成功・失敗0・スキップ1（明示的に有効化する粒度計測）。結果は `TestResults/Geomorph/20261025-135846/gpu-lifecycle-full-vg.xml` と `gpu-lifecycle-native-evidence.json`。実GPUによる旧poolの生成完了と、新poolへ公開しないことを確認したが、Domain Reload中や通常描画中の寿命、Streaming入力、地形でのCPU接地のbit一致と映像は未検証である。

`VirtualGeometryClusterSource` の即時ready化は、GPU生成のreadback完了を待つ経路と分ける。pendingが空でも完了を処理し、slot/pool世代が変わった結果を採用しない。生成に失敗した要求をpendingから失ったままにしない。生成中に入力のslot versionが変わったときも、古い結果を捨てて現在の割当を再要求し、未readyのまま放置しない。

Streamingアダプターでは、sourceの主tileをまたぐhaloとcube面境界に注意する。元のCPUが隣tile/面を選ぶ点を、単に元tileのhaloで代用するとbicubicのclampや補間座標が異なる。入力snapshotを同じ区間に分けるか、未対応としてCPUの同じ経路へ明示的に戻す。接地領域が移動してGPU生成済みのCellへ入る場合は、CPU頂点の準備・上書き完了と古いGPU結果の無効化をそろえる。slotのCPU昇格・準備状態・地形の実GPU生成は接続・試験済み。Streaming専用アダプターも接続・試験済み。接地移動を含む実映像とWebGPUの検証は残る。

## 通常の地形からGPU生成へ渡す接続

`PlanetHeightTerrainSource.GpuGenerationShader` へ生成kernelを明示指定する方式を適用した。未指定とN=64は従来CPUを維持する。N=8/16で、root・接地・CPUへの昇格対象を除き、入力の準備→所有権の取得→同一graphics queueのdispatch→非同期readback→検査後のready公開をつなぐ。準備中の入力とGPUの書込み中を区別し、書込み中のCell数には上限を設ける。通常frameの同期readbackは行わない。Editorのdomain破棄と終了時だけ、残ったreadbackの完了を待つ。

元の高さは `IPlanetGpuHeightInputSource` からimmutableな係数と形・陰影それぞれの中心高さを取得する。Pendingは入力待ちとして親を維持し、未対応の供給元は理由を記録してCPU経路を使う。零高さ、増幅層の連鎖、画素陰影の分離は共通Runtimeで写像する。ノイズのseed・帯域重み・中心lattice・形と陰影への寄与はCPUの供給元に従う。半径が違う増幅層もlattice変位の倍率に反映する。高さ全点をCPUで生成してからGPUへ送る方式にはしない。

生成batchは入力・係数・octave・結果のbufferを所有し、結果のcallbackが終わるまで保持する。queueへの投入前の失敗は予約を戻し、投入APIの例外は追加の完了readbackをqueue末尾へ置く。完了を確認できない場合はslotとbufferを保持してエラーを明示し、未確認の書込み先を使い回さない。GPU結果が検査に失敗した割当は理由を記録し、CPUで再生成する。

この接続をAssetsへ適用した。Editor外の入力6件、UnityのShader APIを使う入力2件、通常のHeightTerrainSourceからの実GPU生成・CPUとの一致・接地移動・Rebuild・未対応/入力待ちの6件が、既存EditorのD3D12で全成功した。全VGは623件中622成功・失敗0・計測用スキップ1。結果は `gpu-live-full-vg.xml` と `gpu-live-native-evidence.json`。接地がGPU生成済みのCellへ移動した後、CPUで作った接地の全頂点と描画poolのbit一致を確認した。SceneのGPU指定は既定nullで、デモはまだ従来CPU生成を維持する。Streamingアダプターは後述の接続まで完了。Moonの材質変位、実映像、WebGPUの受入は残る。

| N | 6面・形と画素陰影の分離あり/なしの最大位置差（quad単位） | 最大法線差（度） |
|---|---|---|
| 8 | 0.000001299 | 0 |
| 16 | 0.000003683 | 0.019783 |

比較対象は同じ供給元を使うCPUの実builderであり、物理的な真値の精度や実画像の差を表さない。法線の角度はUnityのfloat演算で求めた。

Editor外のCPU入力準備だけの計測（既にあるLogical frame、256 Cell、増幅2層、ウォーム3回中央値）では、N=8は2.3977 ms（9.37 μs/Cell）、N=16は2.5651 ms（10.02 μs/Cell）。同条件のCPUメッシュ生成は246.45/806.17 ms。入力の確保量は256 Cellあたり最大約1.49/1.52 MB。Logical frame作成、ストリーミング係数、割当・退避、GPU upload、dispatch/readback、選択・描画を含まず、4 msのframe予算やWebGPUの性能の証拠ではない。`gpu-live-input-benchmark.txt` を参照する。

初回の623件ではなく622件の実行は7失敗だった。EditModeの更新8回でもTime.frameCountが0のままだったため、制御試験がyieldを新しい描画frameと誤認していた。製品側のframe制限は維持し、試験の生成ステップを明示し、同一frameの複数contextで二度生成しない回帰を追加した。現在の結果はその修正後の623件。経緯とprobeは `gpu-live-control-frame-fix.json` に保存し、制御試験を実frame時間の証拠に使わない。

## ストリーミング格子とGPU係数の接続

**Decision**: `IPlanetGridHeightSource` はCell frameとNを受け、halo全体を供給する。既存の64格子の契約は維持する。N=8のkey階層Lは元の64格子のL−3、N=16はL−2と同じquad間隔なので、粗い段の実データはその階層を参照する（rootでは0）。データの最大階層より細かい段は、最大階層の主tileをhaloまで確保してからNotProvidedを返し、CPU/GPU共通の高さ供給元へ委ねる。入力待ちに別の高さを作らない。

**Fact**: Nを小さくすると物理的なhaloが広がり、元の64格子の外周1サンプルでは足りない。元tileの端でclampする代用は、隣の主tileを使うCPUの関数と一致しない。新しい可変格子では、cube面も含め各点の主tileを確保してから値を返す。64格子の既存経路は元の関数へ委譲する。

**Decision**: GPUの双三次係数は主tileごとの整数矩形に分け、各tile固有のclampを維持する。`PlanetGpuCubicHeight.TryBuildRegion` はhalo内の部分矩形を覆い、重複・未被覆を試験する。係数はCPUのdoubleの中心高さを引いた後にfloatへ変換し、snapshotは元のpinの寿命へ依存しない。N=16の最初の細かい段では100 patchになるため、地形側の上限を128とする。

**Decision**: cube面をまたぐfine Cellは、隣面への座標写像が2変数の三次式ではないため、理由を記録してCPUで同じ関数を生成する。地形を隠す条件分岐ではなく、現在の係数形式の表現範囲の境界である。粗い段と接地もCPUを維持する。face-crossingをGPUで扱うには別の評価形式と実測が必要で、全域GPU化を宣言しない。

**Fact**: Runtime/Streaming/Testsを組んだコンパイルとEditor外8件が成功し、Assetsへ適用した。実pack・host・6面・tileの辺/隅・深いCell・pin解放後のsnapshot・coarse haloを含む。CPUサンプラーと係数の最大差は試した範囲で約8.9e-12 mだった。これはGPUの精度・映像・性能の証拠ではない。実GPUの8/16格子と移動した接地の2件も成功。新しい10件を含むstreaming回帰247件が全成功し、適用前の237件から失敗を増やしていない。VG全体も622成功・失敗0・計測用スキップ1。結果は `gpu-streaming-native.xml`、`gpu-streaming-full-vg.xml`、`gpu-streaming-native-evidence.json`。

CellHeightsがReadyにした粗い入力はCPUの配列から描画する。NotProvidedだけをGPU入力準備へ渡す。前frameで準備したGPU入力も次のframeで再選択するよう、CellHeightsの問い合わせ前に一時的なready候補をクリアする。GenerationBudget=1の試験で、複数frameをまたぐ入力のbacklogを検査する。

ストリーミングを接続した実GPUの位置差は、CPUの実builderに対してN=8・L26で最大0.000001167 quad、N=16・L5で0.000002471 quadだった。移動した接地のtriangle soupと描画poolの全対応頂点はbit一致した。GenerationBudget=1で複数の生成ステップを通る試験を含む。これらはD3D12の生成値の証拠であり、Sceneの画質・fps・WebGPUの受入ではない。

## 有限値判定の保証

**Fact**: 生成kernelには `isfinite` が最適化で省略され得る警告2件と、bounds用loop変数の競合の警告1件があった。修正前にNaN・正負無限大・有限な係数/中心高さの演算overflowをN=8/16で入力し、実GPUの10ケースはすべて失敗statusを返した。この範囲でreadyの誤公開は再現していない。

**Decision**: `PlanetGpuFinite.hlsl` の指数bit検査でNaN/無限大を分類し、生成とノイズ差分の両方で使う。float値を比較する `isfinite` の最適化前提へ依存させない。衝突するloop変数も固有名へ変更した。警告を抑制するpragmaや、入力を捨てて見た目だけ隠す処理は追加しない。

**Fact**: 修正後の同じ10ケースと全VG632成功・失敗0・計測用スキップ1、ストリーミング247全成功を確認し、この生成kernelの3警告は再発しなかった。後続の描画数診断を含む現行の結果は、全VG651成功・失敗0・計測用スキップ1とストリーミング247全成功。正本は `indexed-diagnostics-native-evidence.json`。`gpu-generation-finite-before.json`、`gpu-generation-finite-vg.xml` は判定変更時の履歴証拠として保持する。WebGPUの実行は未検証。

## 圧縮poolとの組合せ

共有indexの混合pool（非接地12 B、接地/CPUアンカー32 B）へGPU生成も接続した。`PackedTerrain=true` の対応入力は、最大256要求分の32 B scratchへ生成し、同じqueueのPackでword poolと64 B/slot表へ保存する。112 B/要求の非同期完了で、resultとmetadataのslot/世代/pool epoch/要求番号/address/formatを照合する。CPU側のmetadataを受理してから元のleaseを完了し、readyを公開する。旧poolはcallbackまで保持し、新しいpoolへ結果を混ぜない。接地/CPUアンカーと未対応入力はCPU生成。現行の全VGは693成功・失敗0・計測用スキップ1、ストリーミング249全成功。noise/実データとCPUの一致、圧縮からCPU接地へのbit一致、生成中Rebuild、不正入力の未公開を確認した。出力接続時点は `packed-gpu-native-evidence.json`、常駐表の接続時点は `residency-live-native-evidence.json`、現在のコードと回帰は `gpu-round-native-evidence.json`。待機fast path後の全回帰も成功した。実映像・frame時間・WebGPUの受入は残る。
