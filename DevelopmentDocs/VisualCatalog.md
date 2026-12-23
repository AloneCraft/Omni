# 標準描画と対数描画の比較記録

## 共通の入口

プロジェクト直下で実行する。結果の入口は `TestResults/Omni/index.html`。ページ、画像、証跡はフォルダーごと保管する。既存の署名済み受入と撮影ジョブの作業先は維持し、終了後に結果を取り込む。正式受入の手順は [CoreAcceptance](CoreAcceptance.md)、各段階の検証は [Verification](Verification.md) に従う。

```powershell
dotnet run --project Developer/Omni.Developer.Cli.csproj -- acceptance catalog self-test
dotnet run --project Developer/Omni.Developer.Cli.csproj -- acceptance catalog sync
dotnet run --project Developer/Omni.Developer.Cli.csproj -- acceptance catalog record <入力JSONのパス>
dotnet run --project Developer/Omni.Developer.Cli.csproj -- acceptance catalog verify
```

- `sync` は旧比較、Precision1216 の完了記録、承認資料、既存の Runs を集計して共通ページを再生成する。旧版を移行済みの場合、再集計には元の Precision1216 と FantasyAcceptance-612-670、そこから参照する旧版の PNG が必要。閲覧と verify は移行先の記録を使う。
- `record` は標準・対数の独立した 640 × 360 PNG を一組登録する。Python から既存の sample_visual を呼び、例外適用前の CIEDE2000 を再計算する。同じ ID で別内容を上書きできない。再測定には別の ID を付ける。標準と対数を同じファイルから作らない。
- `verify` は索引・ページ・実行記録の SHA-256、表示画像の RGB、証跡、移行元の各項目と全超過座標、897 工程の対応、193 行の参照訂正を点検する。元の撮影や全画像の色差計算は再実行しない。
- `compact-1216` は対象の旧 HTML の SHA-256 と再構築した内容が一致する場合に限り、旧ページを新ページへの転送に置き換える。他の撮影先には適用しない。

## 試験の分け方

同じ時点の同じ面を比較する。画素差を調べる前に両側で対象を描画した証跡を取る。対象を非表示にした対照、ID マスクなどで対象画素を特定する。背景の一致や画面全体の変化だけから対象の描画を断定しない。

| kind | 対象 |
| --- | --- |
| accuracy | 条件を合わせた色差 |
| visibility | 論理 Far、物理境界、可視性 |
| regression | 修正前後の比較 |
| diagnostic | 介入、条件不足、原因調査 |
| time | 時間・再現性 |
| restore | 再適用・復元 |
| performance | 性能試験に付随する比較画像。処理時間の原本は phase-timings |

## 入力 JSON

- `runId` は比較ごとに一意な英小文字・数字・ハイフン・下線の 1～80 文字。先頭は英小文字か数字。`name`、`kind`、`condition`、`standard`、`radial` を指定する。パスは絶対パスまたはプロジェクト直下からの相対パス。
- `left` と `right` にそれぞれ実測した条件を入れる。比較項目は unity、urp、core、scene、camera、position、rotation、fov、near、logicalFar、physicalFar、width、height、renderScale、hdr、msaa、aa、pipeline、lighting、fog、time、seed。core は候補の SHA-256。条件が不明なら空のオブジェクトにする。
- `presence` は runId、a、b、standardPixels、radialPixels。a と b は上から行順に並べた RGB 各 8 bit の SHA-256 小文字。画素数は対象の描画証跡に基づき、証跡の場所を note に記す。集計器は値と画像の対応を調べる。マスクの意味や対象物の正しさは試験側で検証する。
- 現行の精度欄は kind が accuracy、phase が current、条件一致、両側の対象画素数が正のときだけ使用する。caseId は版をまたいで追跡するシーン・カメラ・試験条件ごとに設定し、capturedAt はタイムゾーン付き撮影日時を指定する。同一 caseId の中で Unity と URP の版が一致する撮影は、撮影時刻が最新のものを採る。修正前は phase を before にする。
- cause、fix、regression、note は根拠があるものだけ記入する。数値判定、目視承認、画素許容、原因、修正、回帰、正式判定は別項目。旧承認を新しい実行へ移さない。新規登録だけでは正式合格にならない。

## 保存と整理

- Runs/<runId>/comparison.json が新規の入力と結果。Catalog/Comparisons.json の xyRuns は超過画素の先頭インデックスと連続長の繰り返し。インデックスは y × 640 + x。
- Objects/SHA256 は RGB ごとの表示用 PNG をローカルで読めるようにした JS。Catalog/Pairs は標準・対数の順を保持し、同じ組の全記録を参照する。画像をまとめても目視判定は各記録に残る。
- Catalog/Steps は元の工程、Archive は訂正前後の参照、Jobs は終了と片付けの ID を照合したジョブ。Runs の legacy- で始まる値は索引用の識別子で、元ジョブ ID の証明には使わない。
- Catalog/Approvals は旧台帳、Decisions は画像別の承認・許容範囲、Issues は原因と適用条件。Catalog/Evidence の hash に対応する Evidence/<hash> が取り込み時点の原本。承認の照合時には元の対象、条件、工程も確認する。
- Catalog/Storage の potentialBytes は同じ RGB を持つ保護対象の参考容量。異なる撮影、署名、ファイル形式、参照元があるため、削除可能容量には数えない。作業中の結果や他の報告書のリンク先を削除しない。

## RGB の全差分と比較動画

初期表示の「現行の残存誤差」には、条件が一致した現行候補の撮影で RGB が 1 画素以上異なる記録を、画素の許容判定にかかわらず表示する。「保存済み修正後の残存誤差」では、同じ標準画像で修正前後を比較できる保存済み回帰の差を参照できる。修正前、旧資料、診断も試験目的から選べる。

`catalog sync` は全ペアの RGB を許容座標で除外せず集計する。Comparisons.json の rgb は equal、different、fraction、peak、point（最大絶対差の先頭画素。完全一致は null）、mae、rmse、signedSum（対数から標準を引いた R、G、B の合計）、regions を含む。平均絶対差と RMSE の分母は全画素数の 3 倍。新規測定の deltaCounts は ΔE00 がそれぞれ 1、2、5 以上の画素数。

`Objects/Rgb/<pair>.json` には 8 近傍の各領域について画素数、左、上、右、下の順に保存する。座標の両端を含む。WebP は標準、対数、不一致全点（白）、最大差の全点（赤）の順で各 1 秒。全フレームを復号して RGB と不透明度を照合する。

同じ標準画像と同じ対象の比較元を `beforeRun` で明示すると、標準、変更前、変更後、変更後の全不一致の動画を追加する。changeCounts は消失、新規、縮小、拡大、不変、両方一致の順。大きさは各画素の最大チャンネル絶対差で、同じ大きさでも符号や色が変わる場合がある。撮影条件の同一性は登録側で検証する。改善見込み potential と影響対象数 reach は根拠がある場合のみ数値を入力し、note に理由を書く。欠落値は並べ替えの末尾に置く。撮影日時はファイルの更新日時で補わない。
