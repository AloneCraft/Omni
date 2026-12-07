# SolarSystem ローカル I/O と既定 backend の判断（2026-11-01）

Windows Editor・ローカル pack を対象とする当時の[判断](adoption-decision.json)と[実装検証](implementation-verification.json)。bounded local I/O を採用し、既定 backend は Legacy、Jobs＋Burst は明示指定とした。性能の採用判定は `Unavailable` のままで、近接・全８惑星の専有比較と品質画像は未完了。Player・WebGPU や現在の候補全体の受入を示さない。

- 機能回帰: [結果 XML](functional-results.xml)、[集計](functional-controller.json)、[起動条件](functional-owner.json)。211 成功・失敗 0。
- 地形回帰: [結果 XML](terrain-results.xml)、[集計](terrain-controller.json)、[起動条件](terrain-owner.json)。145 成功・失敗 0。両者は別実行。

実装検証の `sourceSha256` 13 件は 2026-11-10 の作業ツリーと一致したが、うち `SolarExplorationProfiler.cs` と `SolarSystemLiveCheck.cs` は未追跡。13 件は候補全体の完全な指紋でもなく、２実行と現在の Git HEAD の完全一致を示さない。収録ファイルの原本ハッシュは[台帳](sha256.json)。元ログ・計測・画像は `TestResults/SolarSystem/streaming-stalls/` に保持する。
