# SolarSystem Job＋Burst 最終版の比較検証

現在の採用状態は[Streaming frame改善](SolarSystemStreamingFrameStalls.md)を参照。近接性能の反復比較が未完了のため、現行のWindows Editor既定はLegacy。以下はI/O改善前の比較証跡である。

2026-11-01 JST。水星のA/B・逆順、全8惑星、別runの品質画像を確認した。CPU削減・数値同等性・解放・今回の画像比較は確認できたが、近接frame悪化なしの性能合格は未達。全体p95の改善を水星近接の合格へ読み替えない。

## 条件と証跡

- Unity 6000.6.6f1、Windowsの既存共有Editor、D3D12 / RTX 4060 Ti。既存Editorは終了・再起動していない。
- 117秒基準尺、1920×1080、prepared / visible / local / progressive、prewarm on。N・LOD・画質・単一pool・接地判定を維持。
- 性能runは画像なし・Profilerなし・自然dt。各caseのapp cacheは別、OS/shader cacheは維持。利用者cacheを削除していない。
- 品質runは別実行、1920×1080・固定15fps。性能値へ含めない。
- 正本は`TestResults/SolarSystem/burst-close-frame/resume-20261101-0433/`。`post-eviction-*`が追加修正後の最終比較。`source-snapshot.json`の対象C# sourceは比較中・終了時とも変化なし。既定caseのsummaryでJobs、asyncFramePreparation=true、framePreparationFailures=0、nativeBurstCompleted>0を確認した。
- 再開時の物理使用率は約72.5%。最初の水星Legacy完了直後だけ次caseが80%開始ガードで抑止されたため、wrapperにcase間の有限メモリ待機を追加し、未使用出力先で比較し直した。未開始caseはUnavailableとして保存し、合格へ数えていない。その後の最終性能runは物理peak最大67%、品質は最大70%、強制GC記録0。

## 今回の追加修正

pool満杯で1frame84〜92セルを退避する区間と約375〜392msのframeを観測した。要求ごとの全slot走査を、Flush内だけの候補heapへ置き換えた。最古touchedFrame・同値なら最小slotの順、root・当frame・必須セル・子を持つセルの保護は維持。採用時にversionを再確認し、子の退避で新たに葉になった親を追加する。他の退避経路は候補を失効させる。

固定地形Gateは145/145成功。追加2caseは旧greedyとの退避順一致、親の露出、当frameと必須セルの保護を実Layerで確認する。XMLは`terrain-gate-145.xml`。従来のNative・取消・世代・頂点/法線/bounds・Logical値・接地の検査も成功した。

## 水星：追加修正後

| 実行順 | 経路 | CPU秒 | 完了秒 | 準備停止秒 | Descend中央値ms | Descend p95 ms |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| Legacy→既定 | Legacy | 52.250 | 14.048 | 1.308 | 94.47 | 158.04 |
| Legacy→既定 | Jobs＋Burst | 28.188 | 15.295 | 0.892 | 97.17 | 178.64 |
| 既定→Legacy | Jobs＋Burst | 28.844 | 14.343 | 1.443 | 90.98 | 138.52 |
| 既定→Legacy | Legacy | 52.016 | 14.269 | 1.448 | 98.52 | 180.40 |

CPU削減は44.5〜46.1%を維持。要求割当のJobs累計は0.064〜0.119秒だった。一方、順方向Jobsは進行約6秒で約1.962秒、Observeで約1.041秒の長いframeを含み、同runのStreaming.Tick累計は3.997秒（Legacy1.012秒）。この2frameの退避増分は0。退避計算の改善だけでStreaming内の長時間を解決したと扱わない。Descend全体はデータ待ちの軽いframeも含むため、`acceptance-analysis.json`に移動中の進行位置別binも保存した。

## 全8惑星：追加修正後

| 指標 | Legacy | 既定Jobs＋Burst | 変化 |
| --- | ---: | ---: | ---: |
| 訪問数 | 8 | 8 | 両経路完走 |
| 総CPU秒 | 323.531 | 197.266 | -39.03% |
| 平均使用コア相当 | 2.562 | 1.532 | Editor全体のCPU |
| frame中央値ms | 25.844 | 26.627 | +3.03% |
| frame p95 ms | 103.336 | 93.572 | -9.45% |
| 準備停止秒 | 5.777 | 4.346 | -24.77% |
| 実時間秒 | 126.293 | 131.688 | +4.27% |

| Descend | Legacy中央値ms | Jobs中央値ms | Legacy p95 ms | Jobs p95 ms | 初回必須準備 Legacy / Jobs秒 |
| --- | ---: | ---: | ---: | ---: | ---: |
| Mercury | 79.91 | 93.34 | 131.99 | 196.23 | 1.199 / 1.188 |
| Venus | 72.60 | 74.91 | 107.79 | 103.51 | 1.373 / 0.480 |
| Earth | 90.66 | 70.56 | 154.40 | 101.68 | 0.970 / 0.351 |
| Mars | 107.84 | 111.16 | 180.16 | 270.08 | 2.280 / 2.198 |

ガス4惑星のDescend中央値は両経路約25〜27ms。全8のStreaming.Tick累計はLegacy3.431秒、Jobs14.061秒。別の先行runでMarsの進行0秒・stream.waitに17.1秒停止を観測したが、最終再比較のMars停止は2.19秒で、17秒は再現しなかった。この原因を退避へ帰属させない。Host.Tick内のcatalog Pump・store照会/検証・decode・evict等のどこが長いかは追加観測が必要で、decodeだけが原因とはまだ断定しない。

CPU/並列marker・セル別待ちの累計をwall時間へ足さない。GPU timingが0の自然dt runをGPU実時間0と解釈しない。

## 安全・メモリ・画像

- 最終3組の性能比較は全case終了code0、Native owners / payload / worker残留0、sceneRestored=true。Scene dirty=false、Play/Profiler停止も終了後に確認。
- 全8の着地時クリアランスはLegacy約2.0020〜2.0061m、Jobs約2.0007〜2.0043m。固体惑星ObserveのnotReady・dropped・describeFailedは全case0。
- Jobs Native payload peakは15,552,384 bytes（約14.83MiB）で16MiB以内。これは配列payloadの値であり、Job metadata・worker stack・catalog・Editor全体の常駐量を含む追加実メモリの総量とは呼ばない。
- `quality-legacy-all` / `quality-default-all` は各8枚、動画1852 / 1873frame。全16 PNGを目視した。全画像magenta 0.00%、surface failureなし。固体ObserveのnotReady / droppedClusters / describeFailedは0。終了時の資源残留0、Scene復元成功。
- 水星・金星・火星の地表、地球の海面は両経路で描画された。今回新たな目立つ穴やマゼンタは見えない。MarsのbaselineにはLOD/色の切替が見える。非同期refinementが異なるため画素一致は要求しない。
- ガス近接の柱状・ディザ状の表現は両経路にある。Jobによる新規差は今回確認しなかったが、ガスの見た目全般の妥当性をこの比較で保証しない。画像だけからterrain residencyを断定しない。
- 画像・数値・receiptは`quality-verification.json`、性能と進行binは`acceptance-analysis.json`、処理別集計は各matrixの`analysis.json`を参照する。

## 採用判定

この比較時点の既定設定はWindows Editor / Burst有効時Jobs、Burst無効時Legacyだった。その後の未検証時の採用規則に従い、現在はLegacy既定へ戻した。Player・汎用sourceはLegacyのまま。CPU削減・数値/資源/接地と今回の画像比較は確認できたが、「水星近接frame悪化なし」「全体実時間短縮」は未達なので、無条件の性能合格は付けない。CPU削減を維持しつつStreaming.Tickの長いframeを別の改善として扱う。117秒基準尺を変えず、約2分の実時間を保証しない。
