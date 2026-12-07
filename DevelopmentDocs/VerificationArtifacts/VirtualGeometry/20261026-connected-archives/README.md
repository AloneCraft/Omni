# 独立 archive 接続の CPU 契約（2026-10-26）

対象は当時のブランチ `0.1.0`、開始 HEAD `27ce45848d14d47ed933a43ff6a1b878f8263a09`。共通 local frame・格子と明示境界を持つ有限集合の CPU 診断であり、Unity Editor・GPU・実描画は実行していない。現候補の受入や異なる frame 間の接続へ一般化しない。

- [報告書](Report.md) と [完了記録](completion.json): CPU 270 成功・失敗 0。32 archive の球面試験で、接続点同士の差 0 に対して元形状からの最大境界変位は地球半径換算で約 170.15 m。
- [既存診断ログ](baseline-diagnostic.txt): 112 成功・失敗 0。Git 内では `.txt` 名だが、原本の `.log` と同じバイト列。
- 対象別の結果 XML: [suite](suite-results.xml)、[read](read-results.xml)、[sphere-read](sphere-read-results.xml)、[stream](stream-results.xml)、[logical](logical-results.xml)、[compatibility](compatibility-results.xml)。既存 Unity native Mesh 依存の 1 件は CPU suite に含まれない。

各ファイルの SHA-256 は `TestResults/ChatConsolidation/20261026-163640/preservation.json` の原本・保全コピーと照合した。入力・追加ログ・生成 archive は同じ保全先に残している。
