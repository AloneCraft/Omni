# GPU選択の誤差優先採用

## 背景

承認済みG2（`VirtualGeometryNaniteMigration.md` §3.4）のGPU細分化を進める。既存の1 roundは、準備済みの子4つへの交換と不足する子の要求を、入力順のprefixで予算内に収める。全階層controllerへ進む前に、分割と要求の両方へ画面上の誤差の優先度を接続する。

## 現状の観察

**追加前の問題**: `VirtualGeometryTerrainSelect.compute` の `BlockScan` は採用数を決め、`Scatter` はeligibleの入力順に採用する。`GenerateHints` の誤差はGPU上にあるが、採用順へ届いていない。要求容量を超えた場合も入力順なので、誤差の大きい未生成の親が後方にあると要求が出せない。

## 過去設計から引き継ぐ仕様

- 子4つが揃うまで準備済みの親を残す。予算は兄弟単位で守る。
- Atomicの実行順で予算を奪い合わない。同じ入力には同じ結果を返す。
- 接地固定、継ぎ目許可、世代・pool epochの照合を維持する。
- CPUは粗いアンカー、GPUはその下を選ぶ。通常frameの全cut readbackやCPU全件sortを最終経路へ入れない。

## 目的

eligibleな分割のうち画素誤差が最大のものから予算を配る。同様に、不足する子の要求を親の画素誤差順で容量内へ採用する。同値なら元の入力順とする。配列の物理順を並べ替えず、既存の被覆を保つscatterを利用する。

## 非目的

この部品だけでは全階層controller、合流、辺・角の修復、GPU描画、Display写像のGPU化は完成しない。現在の1 round APIの4096入力上限を、CPU準備・全候補readbackを残したまま本番規模へ引き上げない。

## 提案設計

非負で有限なfloatのビット列の順序を使い、採用境界の誤差をGPUで求める。上位4 bitから8回、16 bucketのhistogramを縮める。各workgroupで16カウンタにまとめ、32 bit atomicで加算する。全要素をsortした配列は作らない。

境界より大きい誤差は全採用する。境界と同じものはprefixで先頭から残り枠だけを採用する。分割のeligibleと要求maskをそれぞれfilterした後、既存のprefix/scatterを再利用する。総eligible数・総要求数とoverflowの診断は、filter前の値を保持する。要求を省いたことを無要求と報告しない。

既存の48 B evaluation、8 B prefix/block表を使い回す。追加データは16要素のhistogram 64 Bとstateの拡張16 Bの論理サイズ80 B。driverによる割当単位と管理の追加量は別途測る。既存の単独frontier kernel/8 word state契約は変更せず、選択round専用の拡張stateを使う。各dispatchは同じsnapshot commandへ記録し、CPU readbackを挟まない。

## 影響範囲

新しいpriority computeとdispatch helper、CPUの独立sort参照、既存 `PlanetGpuSelectionOperation` の記録手順とstate容量、および対象テスト。既存のScene・Material・Moon/SolarSystem資産と旧frontierは変更しない。

## 移行手順

1. Tempのステージで実装し、Runtime/Testsのコンパイル、CPU参照、不変条件、DXC/FXCを確認する。
2. Editor再開の許可・共有利用を確認した後に最小差分を適用する。現在のsource/XMLを先に保存する。
3. GPUの単体照合と実mirrorの複数node・予算/要求容量試験、VG/streaming回帰を行う。
4. 全階層controllerとGPU描画へ接続し、実場面でCPU/GPU時間とメモリを測る。

## テスト計画

独立なCPU sortをoracleとし、eligibleでない大きな誤差、同値、0/負の0、微小値、最大有限値、予算0/全件、要求容量0/overflow、workgroup境界を検査する。GPUでは選択mask・要求mask・総数・canaryを比較する。高誤差が入力の末尾にあるケースは、旧入力順では誤ることを明示する。slot世代・親の維持は既存の実snapshot試験と組み合わせる。

## リスクと対策

**Hypothesis**: 全配列sortより転送量を減らせるが、複数dispatchの固定費がWebGPUでは大きい可能性がある。4 msを満たすとは宣言しない。優先度処理を含む時間と要求待ちを別々に測り、必要なら同じ採用契約でhistogramをまとめる。無期限の待機やCPU全件sortで代替しない。

## 未決事項

実Native/WebGPU時間、全階層の反復回数、合流と予算の戻し方、GPU draw recordと寿命の統合は続く作業。未検証範囲を本部品の成功へ含めない。

## 合意状態

ユーザー承認済みのG2と「一般化できる改善を実装する」指示に沿う具体化。新しい製品設定・外部形式は導入しない。Editor起動の許可を受けて6ファイルを適用した。Unity D3D12で全VG702成功・失敗0・計測用スキップ1とstreaming249成功を確認した。全階層controller・通常描画・WebGPUは未了。

## 現在の検証範囲

ステージは `Temp/GeomorphVerification/GpuPriority/`。RuntimeとTestsのコンパイル、CPU参照7件と既存frontier回帰15件、実mirrorのUnity試験2件が成功した。Unity D3D12の全VGは702成功・失敗0・計測用スキップ1、streamingは249成功。CPU sort参照はTests側に置き、本番CPU処理へ追加しない。

EditorのGPU試験ではウィンドウを前面にして処理が進む条件を確認する。背景の実行ではreadbackのtimeoutを観測したが、Editorの進行と競合するGPU処理の原因分離は未完了。timeoutを延長して合格にはしない。再構築の試験では、新poolの未生成snapshotをyield前に取り、旧通知を待つ間に生成が進むことと区別する。失敗を含む切り分け履歴は `gpu-priority-readback-investigation.json` に保存した。診断コードはAssetsから削除済みである。

Editorを使わない単独D3D12実行では、実priority kernelと既存LocalScan/BlockScanの10ケースが独立CPU stable sortと一致した。高誤差が入力末尾にある場合、同値、容量0/全件、有限floatの端、途中workgroup、65,537 nodeまでを含む。分割mask・要求mask、filter前の総数、buffer末尾のcanaryを検査した。DXC cs_6_0とFXC cs_5_0の10エントリーもwarning-as-errorで成功した。

GPU時間はRTX 4060 Tiの単独computeで約0.1〜0.2 msの範囲（各条件1回の記録）。Shaderのコンパイル、入力upload、CPU command記録、Unity内の選択/描画とreadbackを含むフレーム時間ではない。WebGPU、実場面の4 msやfpsの受入には使わない。59 dispatchの固定費も実Unity/WebGPUで測る。

単独再実行: `Tools/Invoke-VgGpuPriorityOffline.ps1` と `python Tools/Verify-VgGpuPriorityNative.py`。適用前の結果は `TestResults/Geomorph/20261025-135846/gpu-priority-native-evidence.json` と `gpu-priority-staged-evidence.json` に固定する。適用記録は `gpu-priority-native-application.json`。適用後のUnity検証とsource hashの正本は `gpu-priority-unity-evidence.json`。現在の選択roundは誤差優先で分割と要求を採用する。
