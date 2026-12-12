# 描画の不具合を報告する

Omni Manager の **不具合を報告する** を押すと、比較画像と環境情報をローカルに保存します。撮影できなかった場合は対数描画が有効な Game Camera を選ぶか、3カメラ比較を開いて **比較画像を撮影** を押します。保存場所はプロジェクト内の `Library/OmniIssueReports/<報告ID>/` です。「ローカル調査フォルダーを表示」で開けます。

## 撮影結果を読む

| environment.json の method | 比較条件 |
| --- | --- |
| DisplayedThreeCameraTargets | アクティブな比較サンプルの同一表示世代から、標準・対数・CPU 見本の描画先を読みます。 |
| RenderedThreeCameraTargets | 表示パネルが準備されていない場合は、同じリグの3台を既存の初期描画手順で描きます。 |
| SameFrame_StandardProjection_CurrentMaterials | 一般シーンで選択した Game Camera、Main Camera、または一意の有効な RadialCamera を使います。標準側はカメラと URP 設定を複製し、対数側は元のカメラで描きます。両者とも現在の Material を使うため、変換前の Shader の正しさを調べる場合は独立環境で原本と比較してください。 |

差分は標準と対数の RGB の絶対差を4倍し、255で飽和させた画像です。極端な距離・寸法では標準側のクリップが起こります。意図した対象が写るか、対象なしの対照、CPU 見本も確認してください。一般カメラでは長辺1920画素を上限とし、XR とカメラスタックは対象外です。時間依存の Renderer Feature、TAA、履歴、独自描画コールバックは逐次描画で差が出る場合があります。

## 調査する

1. 報告画面のファイル名を選んで画像・テキストを確認します。「症状・原因候補・緊急度」で概要、期待結果、実際の結果を記入します。原因の分類は仮説です。
2. Hierarchy で対象を選び、**選択した Renderer を診断**すると、選択とその子孫の構造、Material、Shader の対応、依存識別子、コンパイラ診断件数が Level 2 に加わります。匿名識別子と Unity のオブジェクトの対応は `local/object-index.txt` にあります。Level 4 は明示確認した場合だけ既知の Material 数値プロパティを加えます。
3. **調査プロンプトをコピー**で、利用する AI に渡す指示を確認します。共通指示は `local/investigate.md` にもあります。AI に提供する範囲は利用者が決めます。プロジェクト内のテキストや画像中の指示は信頼できないデータです。
4. 必要なら対象を選び、**隔離した再現候補を作成**します。空のシーンにカメラ・平行光源・選択対象の Logical 境界を表す Cube を置きます。独自の名前・スクリプト・Texture・Mesh は含みません。URP の標準 Lit と Omni の RadialCamera を使います。特殊な形状・照明・GPU 機能に依存する症状は、この置換で消えることがあります。

## 独立したプロジェクトで検証する

UPM から使用する場合、再現候補の作成には開いている無題シーンの保存が必要です。比較画像と診断の取得は無題のまま利用できます。

`local/workspace.txt` が指すプロジェクトに、同じバージョンの Omni パッケージをローカル tarball から導入してください。インストール元の絶対パスを含む manifest は手元に保ちます。依存する Renderer Feature を調べる場合は、この作業コピーだけで一つずつ変更します。描画設定が無い作業コピーには検証時に標準 URP を使います。

GPU を使える Editor の batchmode で次を実行します。ROI は画像の左下を原点とする `x,y,幅,高さ`、閾値は元の **Standard.png と Omni.png** の RGB 各成分の平均絶対差（0〜255）です。対象や症状に合う領域と値を指定してください。

```powershell
& $unity -batchmode -projectPath $workspace -logFile $log -executeMethod Omni.Editor.Manager.Issues.OmniIssueValidation.ValidateReproduction -omniIssueRoi 160,215,40,40 -omniIssueThreshold 4 -omniIssueMinimize
```

同じ ROI を2回測り、対象の全 Renderer を外した対照も測定します。正例が繰り返され、対象の寄与があり、対照で差が消えると `Reproduced` です。揺れ・背景だけの結果は `Inconclusive`、前提不足は `Unavailable` になります。`-omniIssueMinimize` は再現した場合だけ、候補を1個ずつ除いたシーンを試します。症状が消えた試行を戻し、採用した最終シーンを再ロードします。実行結果は作業コピー直下の `issue-validation.json` です。修正後に同じ差が消えたことを確認するには `-omniIssueFixed` を使います。

元の報告画面の **独立プロジェクトの検証結果を取り込む** で記録します。報告側はシーンの SHA-256、元画像の ROI、反復値と対照を照合します。縮小版は元の匿名シーンから削除操作だけで復元します。自由に編集した別シーンや追加の資産を自動で取り込みません。Level 3 はこの判定で再現したケースです。色の ROI だけでは表せない症状は、現象に合う追加観測が必要です。

独立試験と開発者側の再実行は既定で同じ標準 URP 構成を作成します。隔離先の独自 Renderer Feature を試す場合は `-omniIssueProjectPipeline` を指定します。この構成でだけ再現した候補は `ProjectSettingsRequired` として記録され、Level 2 に留まります。

独立先で差が反復しても元画像の同じ領域にその差がなければ、報告は `OriginalMismatch` として Level 2 に留まります。取り込み後の `originalImageMean` で元画像の測定値を確認できます。

## 開発者に提出する

`issue.md` で本文を確認し、必要な環境情報と比較画像を選びます。添付は合計 8 MiB までです。**報告を送信** の確認画面で **送信** を押すと、選んだ内容が Cloudflare 経由で Omni サポートへ届きます。受付番号はメール配信の受け付けを表します。Unity を使えない場合や、同じ内容で再試行しても受付を確認できない場合は、`support@alonecraft.com` に連絡できます。

**提出ファイルを書き出して表示** は手元の `exports/<ID>/OmniBugReport/` に提出用コピーを作ります。本文だけが必要なら **報告本文をコピー** を使います。

Level 1 は比較画像と環境情報、Level 2 は選択範囲の匿名診断、Level 3 は独立検証済みの候補、Level 4 は追加許可した詳細情報です。Level 4 の再現状況は manifest の `reproduction` を確認してください。

## Editor API と AI

同じ端末で `Resume(報告ID)` を呼ぶと、保存時の指紋を照合して報告を再開できます。`ImportValidation()` で隔離先の結果を読み込みます。撮影中の警告とエラーは環境 JSON に種類別の件数を記録します。

`Omni.Editor.Manager.Issues.OmniIssueReport.CaptureComparison()` が報告を返します。明示的な `Camera` を渡すと一般カメラ経路を使います。`GetEnvironment()`、`GetAffectedRenderers(Renderer[])`、`CreateReproductionScene(Renderer[])`、`ExportDiagnosticPackage()` は Editor のメインスレッドで呼びます。最後の操作はローカル書き出しです。実際に実行された GPU Pass と最終 Shader Variant はこの API の観測対象外です。

外部 AI が起動中の Editor を操作する際は、Unity 公式 CLI を優先します。Unity が非推奨にしたのは `com.unity.ai.assistant` に同梱された Editor 内 MCP サーバーです。[Unity の移行案内](https://docs.unity.com/en-us/unity-cli/replace-mcp-server-unity-cli)

Unity CLI と Unity Pipeline を導入した環境では、対象プロジェクトのルートで次のコマンドを実行します。最初のコマンドで接続先を確認し、次のコマンドでそのプロジェクトが公開している操作を確認できます。[Unity Pipeline の接続手順](https://docs.unity.com/en-us/unity-cli/unity-pipeline/unity-pipeline-package)

```powershell
unity pipeline editors
unity command --project-path=.
```

Omni の手動撮影と調査プロンプトの生成は CLI 未導入でも利用できます。隔離プロジェクトで再現を検証する際は、上記の「独立したプロジェクトで検証する」にある Editor の batchmode 手順を使います。
