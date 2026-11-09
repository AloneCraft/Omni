# SolarSystem Jobs＋Burst の過去比較（2026-11-01）

Windows Editor `6000.6.6f1`、D3D12、RTX 4060 Ti の I/O 改善前の限定比較。現候補・Player・WebGPU の受入ではない。元の画像16枚、動画、各 Run の生データは `TestResults/SolarSystem/burst-close-frame/resume-20261101-0433/` に保持する。収録原記録の SHA-256 は[台帳](sha256.json)。

## 性能の別 Run

[分析](acceptance-analysis.json)に、退避改善後の水星の順方向・逆方向と全８惑星の別 Run を記録する。1920×1080、自然 dt、画像保存なし。全８惑星は Legacy 126.293 秒・CPU 323.531 秒、Jobs＋Burst 131.688 秒・CPU 197.266 秒。CPU は減ったが全体実時間は増え、水星近接 frame の悪化条件も残るため無条件の性能合格ではない。各 Run ID と段階別値は分析を参照。

[水星順方向のソース指紋](source-mercury-forward.json)、[逆方向](source-mercury-reverse.json)、[全８惑星](source-all-eight.json)は各265ファイルのハッシュ集合が一致する。2026-11-10 の作業ツリーでは13件が異なり、現在の候補の測定として流用しない。

## 品質・地形 Gate の別 Run

[品質判定と16枚のハッシュ](quality-verification.json)は別実行、固定15 fps。代表として水星の[Legacy原画像](legacy-mercury.png)・[Jobs原画像](jobs-mercury.png)、火星の[Legacy原画像](legacy-mars.png)・[Jobs原画像](jobs-mars.png)を残す。両経路の非同期細分化は同一ではなく、画素完全一致は合格条件ではない。残りの原画像・動画は元 Run に残す。品質 Run と性能 Run の同一ソース指紋は確認できていない。

[地形 Gate の XML](terrain-gate-145.xml)は145成功・失敗0。これも別実行であり、性能 Run と同一ソースの証拠ではない。後続の bounded local I/O の採用判断では性能受入を `Unavailable` とし、既定を Legacy とした（[後続判断](../20261101-streaming-decision/README.md)）。
