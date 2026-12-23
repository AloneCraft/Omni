# 相対座標計算のワーカー数と配列配置

[RelativeWorkerCost.cs.txt](RelativeWorkerCost.cs.txt) は開発用の隔離試験である。高精度座標の差、相対位置と指数の符号化、逆基底を使った物体空間の視点の上位・下位を計算する。試験で描画コマンドは発行しない。GPU 計測や転送量の比較には [実シーンの記録](../../../../../../DevelopmentDocs/VerificationArtifacts/LargeWorld/H2CoordinateChanges.md) を使う。

## 試験の準備

1. Unity 6000.6.12f1、Burst 2.0.0、Omni.Manager.Tests のある隔離プロジェクトを使う。ワーカー数を変更するので普段開いている Editor では実行しない。
2. `Assets/Developer/Tests/EditMode/OmniManager/Logical/RelativeWorkerCost.cs` としてこのソースを置く。隔離プロジェクトの `Assets/Omni/Core/Runtime/Logical/Scalar.cs` には [CpuRelativeJob.patch](../../../../../../DevelopmentDocs/VerificationArtifacts/LargeWorld/CpuRelativeJob.patch) のうち Scalar.cs の 2 箇所の変更のみを適用する。固定小数点の定数の構築で、初期化が完了していない別の静的定数を参照する経路を除く。製品の Scalar.cs は変更しない。
3. BackgroundOps でプロジェクト、Library、GPU を排他し、バッチで EditMode 試験を実行する。試行名を共通にして、起動 spec、結果 JSON、Unity ログ、テスト XML と測定 CSV を同じフォルダーに置く。出力 CSV は新規ファイルを指定する。テスト名は `Omni.Logical.RelativeWorkerCost.Compare`。Windows の引数例を次に示す。

```text
-batchmode -force-d3d12 -force-gfx-direct -projectPath <隔離プロジェクト>
-runTests -testPlatform EditMode -testFilter Omni.Logical.RelativeWorkerCost.Compare
-testResults <試行名>.xml -logFile <試行名>.log
-disableManagedDebugger -shadercompiler-process-count 1
-worldCount 100000 -worldOutput <試行名>.csv -relativeRounds 24
```

最初は `-worldCount 1000 -relativeRounds 4` で経路だけを確認する。本計測は `-reverseStudy` の有無を変え、別の試行名で測る。反復回数は 4 の正の倍数とする。指定件数までの 1、95、1,000、10,000、100,000 件を小さい順に処理する。ワーカー設定の順、計算方式の順、配列配置の比較順を逆にできる。カメラ位置は 2 巡ごとに切り替え、各カメラでどちらの配列配置も先と後を経験する。

## 座標差の範囲と復帰

同じ準備で `-testFilter Omni.Logical.RelativeWorkerCost.RelativeLimitsAndRecovery` を指定すると、計時せずに境界だけを調べる。`-worldCount`、`-worldOutput`、`-relativeRounds` は不要。実行方式や配列の配置を変えたときにも、同じスロットで範囲外の入力と有効な入力を連続して処理する。

Q95.96 の符号付き整数の端、2 のべき乗の前後、各軸と 3 種の基底を含む。試験用の整数を 192 ビットの符号なしビット列にしてから 64 ビットずつ切り出し、入力と期待値の両方で元の符号付き整数へ戻ることを確かめる。差は `BigInteger` で求め、表現範囲を超えた場合の失敗と、差を表現できても面交点用の視点を計算できない場合を別々に数える。GPU 用に準備する値は既存の逐次符号化と全成分のビットを照合する。

性能の集計には `Compare` だけを起動した試行を使う。境界試験と同じ起動で実行した回帰の CSV は集計対象にしない。

## 計測の読み方

- `SoA` は Position3 と PreparedBasis を別の配列に置く。座標の軸ごとの分割はしない。`AoS` はこの 2 つを同じ構造体に置く。同一の Job がレイアウトを選び、出力は共通。両入力を比較用に同時に確保する。実際の製品に 2 配列分の追加が必要とは限らない。
- Array と BurstRun の submit は逐次処理全体を含む。ManagedJob と BurstJob の submit は Schedule 呼び出し、complete は直後の Complete 呼び出しと完了までの経過時間。ワーカーの CPU 時間を足し合わせた値や、他処理と並行させた場合の待ち時間は測っていない。
- 監査で両カメラの全件の固定小数点の差と出力 4 ベクトルのビットを照合する。計時中は raw 出力を省き、計時の外で各回の 1 件の出力と実行経路を検査する。結果を記録する処理と主スレッド GC の計測区間は別。最初の 4 巡を除く。
- 順番付きの CSV には 2 種類の配列の時間を別々に残す。対応する同じ反復内の差は SoA から AoS を引く。計測順で結論が反転する場合は区別する。p95、p99 は (件数 − 1) × p の位置で線形補間する。
- この試験では常駐番号は連続とし、視点高低までの出力を CPU 配列に書く。変更検出、Transform 階層、可視性、実カメラのパケット番号の間接参照、描画用バッファへのコピーと転送、GPU 負荷は含まない。

## 常駐番号ごとの部分更新

同じ準備でテスト名を `Omni.Logical.RelativeWorkerCost.ResidentOrder` に替える。母集団は 1,000～100,000 件。最初は 1,000 件・4 回、続いて 100,000 件・24 回を `-reverseStudy` の有無で別の CSV に出す。この試験はワーカー数を変更しない。

- 更新率は千分率の permille、更新件数は selected。prefix は先頭から連続、spread は全体に等間隔、shuffled は spread の番号を固定の乱数種で並べ替えたもの。0 件では Job を発行しない。番号の生成・一意性の検査と選択リストの転記は計時外。
- 2 つのカメラ領域を確保する。逐次 Run と並列 Schedule の実行順、割り当て先、更新率と配置の比較順を 2 起動で入れ替える。先頭の 4 回は未選択の領域を含めて全件を検査する。続く各回は指数変化の件数と実行経路、更新した 1 件を検査する。選択対象がないときは値の照合を先頭 4 回のみ行う。
- 各行の submitMs、completeMs、flagsMs を加算してから、同一起動・更新率・配置・実行方式ごとに分位点を計算する。flagsMs は更新対象の指数変化のフラグを調べる時間。転送範囲の作成や SetData は含めていない。mainBytes は計測中の主スレッドの GC 割り当て。

## ResidentOrder の再集計

```text
dotnet Developer/bin/CoordinateStudy/net10.0/Omni.Developer.Cli.dll cpu-relative-order <試行フォルダー> <新規出力先> <試行名> [追加の試行名 ...]
```

`resident-order.csv` に試行ごとに 54 行を出す。各行は同じ更新率、配置、逐次または並列でまとめた結果。exponentsOnMove はカメラを切り替えた回に指数が変わった件数で、同じカメラを続けた回は 0 件であることを確認する。フラグの件数から実際の GPU 転送量は求められない。

## Compare の再集計

```text
dotnet Developer/bin/CoordinateStudy/net10.0/Omni.Developer.Cli.dll cpu-relative-workers <試行フォルダー> <新規出力先> <試行名> [追加の試行名 ...]
```

`runs.csv` は検証件数、設定、準備時間、入力と出力の 1 件のバイト数、`timings.csv` は設定ごとの所要時間と GC、`paired.csv` は同一反復の差と順序別の中央値を持つ。各起動の結果は混ぜない。

`index.html` を開くと、ネットワーク接続なしで同じ集計を比較できる。測定と物体数は上下の表に共通。上段ではバッチ件数と分位点、下段ではワーカー設定と入力の配置を切り替える。ワーカー設定は Unity が返した設定値で、同時に稼働したスレッドの実測数は示していない。
