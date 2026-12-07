# SolarSystem 段階的探索の過去観測（2026-10-31）

以下は Unity 6000.6.6f1、Direct3D 12、RTX 4060 Ti で記録された当時の結果。現候補の受入ではない。元画像・動画・生データは `TestResults/SolarSystem/jobs-burst-implementation/` に保持する。収録した原記録の SHA-256 は [台帳](sha256.json) を参照。

## ８惑星の自然時間計測

[分析](analysis.json)と[ソース指紋](source-snapshot.json)は、1920×1080・画像保存なし・自然 dt の各８惑星完走を記録する。Legacy は 126.407 秒（CPU 243.344 秒）、Jobs 管理は 127.168 秒（CPU 290 秒）、Jobs＋Burst は 124.139 秒（CPU 147.141 秒）。各 Run ID は分析に含む。指紋は 265 ファイルで、2026-11-10 の作業ツリーでは 20 件が異なる。現在の候補に結果を流用しない。

## 水星の別実行

別 Run の動画記録では初回を除く Legacy 202／202、Jobs 205／205 の simulation dt が約 1/15 秒だった（[フレーム条件](quality-frame-conditions.json)）。[Legacy 起動条件](legacy-owner.json)と [Jobs 起動条件](jobs-owner.json)を含め、[Legacy の原画像](legacy-near.png)と [Jobs＋Burst の原画像](jobs-near.png)、[Legacy 報告](legacy-report.txt)と[完了](legacy-complete.json)、[Jobs 報告](jobs-report.txt)と[完了](jobs-complete.json)を残す。両画像は地表を含み、当時の報告では `notReady=0`、地上高度約 2.001 m。撮影時の細分化は同一ではなく、画像や Run が上記の数値測定と同一候補であることは未確認。全動画や他の位置の描画をこの２枚で保証しない。

## 地形回帰の別実行

[結果 XML](terrain-results.xml) と [実行結果](terrain-controller.json) は 135 件成功・失敗 0 を記録する。上記の測定・画像とは別実行であり、同一ソース指紋は確認できていない。Player、WebGPU、現在の候補の正式受入には使わない。
