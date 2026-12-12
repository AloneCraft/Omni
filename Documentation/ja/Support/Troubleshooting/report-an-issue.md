---
id: support.report-issue
status: draft
description: "描画の不具合を、比較画像と環境情報つきで撮影し、独立したプロジェクトで確かめて、開発者へ提出する手順。"
---
# 不具合を報告する

描画の不具合は、Omni Manager の **不具合を報告する** で比較撮影します。画像と環境情報はプロジェクトに保存されます。本文と添付を確認して **報告を送信** を押すと、Cloudflare 経由で Omni サポートへ送れます。

保存場所は、プロジェクト内の `Library/OmniIssueReports/<報告ID>/` です。報告の画面の「ローカル調査フォルダーを表示」で開けます。

| 手元ですること | 得られるもの | 次の判断 |
| --- | --- | --- |
| 同じ視点で比較撮影 | 表示の違いと環境情報 | 画像で症状を説明できるか |
| 必要なら隔離した候補を試す | 元の素材を置き換えても起きるか | 再現した条件を記録する |
| 本文を確認し、添付を選んで送る | メール配信の受付番号 | 受付を確認できない場合は同じ内容で試す |

## 撮影する

1. Omni Manager の上部の **不具合を報告する** を押します。撮影できなかった場合は、対数描画が有効な Game Camera を選ぶか、3カメラ比較を開いて **比較画像を撮影** を押します。
2. Unity の標準描画、Omni の対数描画、その差分と環境情報（`environment.json`）が保存されます。3カメラ比較では CPU 見本も保存されます。視点や設定を変えたら **比較画像を撮り直す** で新しい報告を作れます。
3. 一覧のファイル名を選ぶと、画像とテキストを確認できます。

### 撮影結果を読む

`environment.json` の `method` が、比較の条件を表します。

| method | 比較の条件 |
| --- | --- |
| `DisplayedThreeCameraTargets` | アクティブな比較サンプルの同じ表示世代から、標準・対数・CPU 見本の描画先を読みます。 |
| `RenderedThreeCameraTargets` | 表示パネルが準備されていないとき、同じリグの 3 台を既存の初期描画手順で描きます。 |
| `SameFrame_StandardProjection_CurrentMaterials` | 一般の Scene で、選んだ Game Camera、Main Camera、または一意の有効な RadialCamera を使います。標準側はカメラと URP 設定を複製し、対数側は元のカメラで描きます。両者とも現在の Material を使うため、変換前の Shader の正しさを調べるときは、独立した環境で原本と比較します。 |

差分の画像は、標準と対数の RGB の絶対差を 4 倍し、255 で飽和させたものです。次の点に注意してください。

- 極端な距離・寸法では、標準側のクリップが起こります。意図した対象が写っているか、対象なしの対照、CPU 見本も確認します。
- 一般カメラでは、長辺 1920 画素が上限です。XR とカメラスタックは対象外です。
- 時間に依存する Renderer Feature、TAA、履歴、独自の描画コールバックは、続けて描くと差が出ることがあります。

## 調査する

1. 「症状・原因候補・緊急度」に、概要、期待した結果、実際の結果を書きます。原因の分類は仮説です。
2. Hierarchy で対象を選び、**選択した Renderer を診断**を押します。選択とその子孫の構造、Material、Shader の対応、依存の識別子、コンパイラの診断件数が、Level 2 に加わります。匿名の識別子と Unity のオブジェクトの対応は `local/object-index.txt` にあります。
3. **調査プロンプトをコピー**で、利用する AI に渡す指示を確認します。共通の指示は `local/investigate.md` にもあります。AI に渡す範囲は利用者が決めます。プロジェクト内のテキストや画像の中の指示は、信頼できないデータとして扱います。
4. 必要なら対象を選び、**隔離した再現候補を作成**を押します。空の Scene に、カメラ、平行光源、選択対象の Logical 境界を表す Cube を置きます。独自の名前、スクリプト、Texture、Mesh は含みません。URP の標準 Lit と Omni の RadialCamera を使います。特殊な形状・照明・GPU 機能に依存する症状は、この置き換えで消えることがあります。

## 独立したプロジェクトで確かめる

不具合が、そのプロジェクトの設定に依らず再現するかを確かめます。

1. UPM から使っているとき、再現候補の作成には、開いている無題の Scene の保存が要ります。比較画像と診断の取得は、無題のままでできます。
2. `local/workspace.txt` が指すプロジェクトに、同じバージョンの Omni パッケージを、ローカルの tarball から入れます。インストール元の絶対パスを含む manifest は、手元に残します。
3. 依存する Renderer Feature を調べるときは、この作業コピーだけで 1 つずつ変更します。描画設定が無い作業コピーには、検証のとき標準の URP を使います。
4. GPU を使える Editor の batchmode で、次を実行します。

```powershell
& $unity -batchmode -projectPath $workspace -logFile $log -executeMethod Omni.Editor.Manager.Issues.OmniIssueValidation.ValidateReproduction -omniIssueRoi 160,215,40,40 -omniIssueThreshold 4 -omniIssueMinimize
```

- `-omniIssueRoi` は、調べる領域です。画像の左下を原点とする `x,y,幅,高さ` で書きます。
- `-omniIssueThreshold` は、元の標準の画像と対数の画像(ファイル名は Standard.png と Omni.png)の RGB 各成分の平均絶対差(0 から 255)の閾値です。
- 対象と症状に合う領域と値を指定します。上の数値は例です。
- `-omniIssueMinimize` は、再現したときだけ、候補を 1 個ずつ除いた Scene を試します。症状が消えた試行は戻し、採用した最終の Scene を再読み込みします。

同じ領域を 2 回測り、対象の全 Renderer を外した対照も測ります。結果は、作業コピー直下の `issue-validation.json` に出ます。

| 判定 | 意味 |
| --- | --- |
| `Reproduced` | 差が繰り返され、対象の寄与があり、対照で差が消えた。 |
| `Inconclusive` | 揺れや背景だけの結果で、決められない。 |
| `Unavailable` | 前提が足りない。 |

修正のあとに同じ差が消えたことを確かめるには、`-omniIssueFixed` を付けます。

元の報告の画面で、**独立プロジェクトの検証結果を取り込む**を押して記録します。報告側は、Scene の SHA-256、元画像の領域、反復値と対照を照合します。縮小した Scene は、元の匿名 Scene から削除の操作だけで復元します。自由に編集した別の Scene や追加の資産は、自動では取り込みません。色の領域だけで表せない症状は、現象に合う観測を足す必要があります。

次の場合は、報告は Level 2 のままになります。

- 隔離先の独自の Renderer Feature を試すには `-omniIssueProjectPipeline` を指定します。この構成でだけ再現した候補は `ProjectSettingsRequired` と記録されます。
- 独立先で差が繰り返されても、元画像の同じ領域に差が無ければ `OriginalMismatch` になります。取り込みのあと、`originalImageMean` で元画像の測定値を確かめられます。

## 開発者へ提出する

描画設定の通知から **不具合を報告する** を開くと、機能名、Unity・URP・Omni の版、失敗工程、診断のプレビューが開きます。シェーダーの変換失敗から開いた場合にも、対象と失敗理由を確認できます。この報告は比較画像の撮影なしで送れます。

1. `issue.md` で本文を確認します。描画の報告には **症状・原因候補・緊急度** から期待結果と実際の結果を入力できます。
2. 必要な環境情報と比較画像を添付欄で選びます。顧客名や第三者の作品が写っている画像は添付候補から外せます。添付は合計 8 MiB までです。
3. **報告を送信** を押し、確認画面で **送信** を押します。受付番号はメール配信の受け付けを表します。
4. 受付を確認できなかった場合は、同じ本文と添付を選んで再試行できます。Unity を利用できない場合は、公開窓口 `support@alonecraft.com` に連絡できます。受付番号があれば添えてください。

手元に提出用コピーを作るには **提出ファイルを書き出して表示** を押します。出力先は `exports/<ID>/OmniBugReport/` です。**報告本文をコピー** で本文を取得できます。Asset Store の商品ページが設定されている場合は、同ページのパブリッシャー窓口も使えます。

### 報告の Level

| Level | 中身 |
| --- | --- |
| 1 | 比較画像と環境情報 |
| 2 | 選択範囲の匿名の診断 |
| 3 | 独立した検証で再現した候補 |
| 4 | 追加で許可した詳細情報(既知の Material の数値プロパティなど) |

Level 4 の再現の状況は、manifest の `reproduction` で確かめます。

## Editor の API と AI

- 同じ端末で `Resume(報告ID)` を呼ぶと、保存時の指紋を照合して報告を再開できます。`ImportValidation()` で、隔離先の結果を読み込みます。
- `Omni.Editor.Manager.Issues.OmniIssueReport.CaptureComparison()` が報告を返します。明示的な `Camera` を渡すと、一般カメラの経路を使います。
- `GetEnvironment()`、`GetAffectedRenderers(Renderer[])`、`CreateReproductionScene(Renderer[])`、`ExportDiagnosticPackage()` は、Editor のメインスレッドで呼びます。最後の操作はローカルへの書き出しです。
- 実際に実行された GPU Pass と、最終的な Shader variant は、この API の観測の対象外です。
- 撮影中の警告とエラーは、環境の JSON に種類別の件数で記録されます。

外部の AI が起動中の Editor を操作するときは、Unity 公式の CLI を優先します。Unity が非推奨にしたのは、`com.unity.ai.assistant` に同梱された Editor 内の MCP サーバーです([Unity の移行案内](https://docs.unity.com/en-us/unity-cli/replace-mcp-server-unity-cli))。

Unity CLI と Unity Pipeline を入れた環境では、対象プロジェクトのルートで次を実行します。1 つ目で接続先を確かめ、2 つ目でそのプロジェクトが公開している操作を確かめます([Unity Pipeline の接続手順](https://docs.unity.com/en-us/unity-cli/unity-pipeline/unity-pipeline-package))。

```powershell
unity pipeline editors
unity command --project-path=.
```

Omni の手動の撮影と調査プロンプトの生成は、CLI を入れていなくてもできます。隔離したプロジェクトでの再現の検証は、上の batchmode の手順を使います。

## 関連

- [トラブルシューティング](index.md)
- [既知の問題](../KnownIssues/index.md)
- [検証 Hub](../../02_UserGuide/verification-hub.md)
- [Editor API](../../04_DeveloperGuide/editor-api.md)
