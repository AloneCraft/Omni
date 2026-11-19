# Decal_CheckerFootprint の撮影判定に使う回帰画像

Unity 6000.6.8f1、URP 17.6、Direct3D12、Edit Mode の実行から保存した PNG です。`DecalCaptureReplayTests` は通常の Game View の青画素を撮影時と同じ C# コードで数え、撮影用画像と合わせて `result.txt` の判定を確認します。

| 入力 | 元の撮影 | Game View の青画素（標準、対数、CPU） | 期待する判定 |
| --- | --- | --- | --- |
| `game-view-unmatched.png` | `Capture-20261118-160621` | 0、143,373、143,317 | 不合格 |
| `game-view.png` | `Capture-20261118-161056` | 142,817、143,373、143,317 | 合格 |

`standard.png`、`logarithmic.png`、`cpu-reference.png` は両方の撮影で同一の別撮り画像です。どちらも別撮りの投影判定は合格し、標準・対数・CPU の青画素は 34,515、34,638、34,638 です。欠落例の通常表示では8サンプル連続で標準が0画素でした。元の判定と検証手順は [デカール表示欠落の調査記録](../DecalHypotheses.md#2026-11-18-標準列だけ床と投影が消える実験1) を参照してください。

起動中の Editor で回帰画像を採点するには、`Tools/Invoke-OmniOpenEditorCommand.ps1` に `-Command 'run-verification-editmode-tests:Omni.Verification.Tests.DecalCaptureReplayTests'` を渡します。保存済みの撮影ディレクトリがあれば `Tools/Invoke-OmniDecalRendererSwitchRegression.ps1 -ReplayCapture <撮影ディレクトリ>` で外側の回帰判定を Unity の起動なしで再生できます。再生は元の画像や測定を変更せず、合否を `TestResults/DecalRendererSwitch/<run>/results.json` に保存します。
