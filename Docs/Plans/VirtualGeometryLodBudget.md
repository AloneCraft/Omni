# VGの予算に応じた閾値倍率

上位設計は [VirtualGeometryNaniteMigration.md](VirtualGeometryNaniteMigration.md) §3.9・3.10。ユーザー承認済みの全体倍率を、選択とgeomorphへ同じ値で渡す。2026-10-25にステージ実装した後、ユーザーの許可に従ってAssetsへ適用し、既存EditorでComponent境界の試験も成功した。既定はFixedで、実frameの計測値を報告する所有者と適正予算、Adaptiveの映像・性能はまだ受入していない。

## 契約

- `TargetPixels` は利用側が決めた基準値。予算制御はこの値を書き換えず、`EffectiveTargetPixels = TargetPixels × LodBudgetMultiplier` を選択へ渡す。倍率の範囲は1〜2。
- geomorphの誤差に対する閾値も、同じ選択器の有効な値を使う。選択だけへ倍率を掛けて形の遷移をずらさない。
- モードの既定は `Fixed`。写真・動画・受入の比較は固定モードで行う。環境別の1/2/4 pxという既定値は測定後に決めるため、この制御では変更しない。
- `Adaptive` は、利用側が計測したframe時間、常駐量、生成待ちの「測定値÷予算」を `ReportLodBudgetSample` へ報告して使う。VGのdraw callbackの回数をframe時間や経過時間の代わりに数えない。
- `null` は欠測。監視中のいずれかが欠測なら、余裕があると仮定して細かく戻さない。取得できた別の監視値が1を超えれば粗くする。監視しない項目はsignal maskで明示する。非有限値・負数は受け付けない。
- Layerごとにframeの最初の選択で倍率を確定し、同じframeの別Camera・prepass・forwardでは更新しない。最初の選択後に届いた報告は次frameへ持ち越す。利用側は全Cameraの必要量を集約して報告する。
- 倍率が変われば選択の描画cacheを無効化する。選択数・描画容量の連動、子が揃うまで親を残す処理、接地の固定は既存の経路を通し、この制御でcutやslotを直接削除しない。
- Camera診断には基準pixels、有効pixels、倍率、そのframeに適用したモードを残す。要求された次frameのモードと混同しない。

## 反応速度のステージ設定

監視値の最大をp、倍率をmとする。超過中は `m ← min(2, m × p^(Δt/(2×0.25 s)))`。不足時の増加を速くする一方、frame rateそのものには依存させない。

すべての監視値が0.8以下で1秒続いた後だけ、`m ← max(1, m × 0.95^Δt)` として戻す。0.8〜1の間または欠測では倍率を維持し、回復を始めるまでの1秒を数え直す。回復の5%/秒は上位設計の指定。0.8、1秒、増加側0.25秒は実機の応答を測るためのステージ設定で、品質・fpsを満たす既定値として確定していない。

## 検証範囲

CPU10ケースは、各予算の単独超過、固定への復帰、欠測、監視項目の明示、回復速度、30/120 fpsの経過時間一致、同frameの再呼出し、dead band、倍率上下限、無効入力を検査する。`PlanetLodBudgetTests-offline.txt` が実行結果。

Layerの基準値・選択器の有効値・frame内の固定と翌frameのモード変更を確認するUnity Componentテスト1ケースも用意した。こちらはオフラインではコンパイルのみで、実行していない。

別のCPU被覆12ケースでは、実際の選択器をN=8/64、E1/E2、基準TargetPixels=1/2/4で動かし、倍率を上げた後に固定へ戻した。各条件で子がすべて準備済みの場合と、一部の子が生成待ちの場合を検査した。カリングを無効にし、選択集合が重複のない親子関係を保ち、各cube面を192 bit面積で過不足なく覆い、全Cellが準備済みで、`PlanetCellDrawBudget.MaximumSelectableCells` 以下になることを確認した。視錐台外の除去、実際の高さ・継ぎ目・描画の穴率の証拠ではない。結果は `PlanetBudgetCoverageTests-offline.txt`。

実測値を集める所有者、GPU時間の取得、poolと生成待ちの適正予算、複数Layerの合計、frame応答、ポップ・泳ぎ、WebGPUの4 ms予算は未検証。現在のsceneで自動調整が働いている、またはfpsが改善したという結果ではない。

計算単体のMono測定では、20万呼出しを6回行い、初回を除く中央値で固定約10 ns/回、超過約63 ns/回、回復約58 ns/回。ウォームアップ後のスレッド割り当ては0 Bだった。計測値の収集、Layer/Camera準備、選択、GPU、frame全体の時間は含まない。再実行は `Tools/Invoke-VgLodBudgetBenchmark.ps1`、結果は `lod-budget-cpu-benchmark.txt`。
