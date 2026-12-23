# H2 の WebGPU 単独試験

このフォルダーは Unity がインポートしない。隔離プロジェクトの既定の Assembly-CSharp から製品の internal API を参照する。元のプロジェクトでビルドターゲットを切り替えない。

## 隔離プロジェクトの準備

空の `TestResults/D32Lab/WebProbe` に次のファイルを用意する。以降のパスは隔離先のルートを基準とする。

1. 元と同じ位置に `ProjectSettings/ProjectVersion.txt` をコピーする。
2. `Packages/manifest.json` の dependencies は元のプロジェクトの `com.unity.modules.*`、`com.unity.burst`、`com.unity.mathematics`、`com.unity.ugui`、`com.unity.render-pipelines.universal`、`com.unity.render-pipelines.universal-config` を同じ版で使用する。`com.unity.profiling.core` は元の packages-lock.json の解決済みの版を使う。
3. 元と同じ位置に Assets/Omni/Core/Runtime をコピーする。CameraToggle、Celestial、Observer、Sequencer とそれぞれのフォルダーの .meta は除く。BatchRendering は含める。WebBrgAccess.cs.txt を隔離先の同 Runtime/BatchRendering/WebBrgAccess.cs として置く。製品側のアセンブリには追加しない。
4. このフォルダーの H2WebProbe.cs、H2WebLargeWorld.cs、H2WebBrg.cs、WebReachSearch.cs、H2WebTiming.cs、H2WebProbe.shader、Editor フォルダーと、共通の Assets/Developer/Verification/Core/Runtime/DepthErrorMetric.cs と同じディレクトリの DepthPhaseSummary.cs を隔離先の Assets 直下へコピーする。H2WebTiming.jslib は Assets/Plugins/WebGL にコピーする。FloatingOriginShift を参照するため、Assets/Developer/H2Probe のシーン、材質、スクリプトを .meta ごと同じ相対パスへコピーする。
5. 実シーン測定では Assets/Radial/Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader と、そこから参照する Assets/Radial/Hlsl の通常版・FacePlane 版の HLSL を .meta ごと同じパスへコピーする。Assets/Omni/Core/Editor/Build/OmniFacePlaneShaderStripper.cs も隔離側の Assets/Editor へコピーする。生成物は製品の変換器で生成したものを使う。

## LargeWorld の固定位置検査

ビルド引数に `-webLargeWorld` を追加すると `Build/WebLarge` へ出力する。通常の単独試験とは別の出力先を使う。`depth-webgpu` の入力にも `Build/WebLarge` を指定する。シーンは隔離先の LargeWorld を開いて H2WebProbe.unity として保存する。元のプロジェクトの描画設定やシーンは変更しない。

128地点の E25 を測るときは `-webLargeWorld -webPhase d32` のように1方式を指定する。方式は standard（標準D32）、standard24、standard16、d16、d24、d32。固定位置の6方式は毎回検査する。対象方式の固定位置測定後、各地点で単独2色と両描画順の重なりを調べる。各画素で両順とも奥の色になる数を reversed として記録する。位相の探索判定には地点ごとの両順平均を等しく重み付けして用いる。

実行後に `depth-webgpu-phase <probe.log> d32` で対象方式、位相格子、各反復の128入力、画素数、統計値、探索区間を再検査する。標準D16で理論上クリア値の範囲に入った場合は ClearCodeLimit とし、統計の実測値は出さない。ここでの入力はカメラのパケットまたはビュー行列であり、GPUに保存された深度番号の個数は測っていない。

### 製品 Scene BRG の二枚板

元プロジェクトで製品の変換器が生成した `Assets/Radial/BRG/Shaders/8d940fafb1a6b824a8cf668743f6b92f_BRG.shader` と .meta を同じ相対位置にコピーする。隔離側の Graphics Settings で BatchRendererGroup Variants を Keep All（m_BrgStripping が2）に設定する。標準側は通常 Renderer。H2 を描くときだけ両順用の4組の材質とシーン対応表を使って製品 Scene BRG に登録する。登録と材質の準備は開発用で、出荷ビルドの自動変換処理は対象に含まない。

固定位置の検査は `-webLargeWorld -webBrg` でビルドし、`depth-webgpu-brg <Build/WebLarge> <新規証跡ディレクトリ>` で実行する。描画順の変更時には対応する材質に切り替え、バックエンドを再構築する。H2_WEB_BRG_DRAW にカメラ、世代、前後のカリング連番、可視数、コマンド数、常駐数、所有状態を記録する。各単独描画と両順描画の検査に使い、切替時の負荷は定常描画時間に含めない。

製品の自動登録は非アクティブな壁なども列挙する。隔離用のシーンで二枚板以外に RadialSceneBatchRendererExclusion を付けている。可視スロットは Unity 6 の Direct コマンドに必要なゼロ要素を含む。単独時は2スロット・1コマンド、両方で4スロット・2コマンド。スロット数を実物体数として読まない。

- 位相測定では `-webBrg -webPhase d32` のように形式を指定し、depth-webgpu-brg で毎地点の所有とカリングも検査する。-webLargeWorld は併用する。
- 固定すき間は `-webLargeWorld -webBrg -webReach h2` を使う。
- 計時では `-webLargeWorld -webBrg -webTiming` と、さらに -webReverse を付けた試行を別々にビルドする。それぞれ `depth-webgpu-brg-time <Build/WebLarge> <新しい証跡ディレクトリ>` で検査する。画像、timing.csv に加え、brg.csv は各80フレームの相対座標転送バイト数、姿勢解決回数、常駐更新数、全件転送回数、Renderer 走査数を示す。relativeBytes はキュー書き込み量の内訳なので合算しない。
- frames.csv は発行フレームごとの CPU 時間・対象キュー送信の GPU 時間と、ブラウザーでの発行時刻 issueUnixMs を示す。旧ログには時刻がないため NA になる。80フレームずつ回収する Console の出力時刻を発行時刻として扱わない。
- 深度付き描画パスを個別に調べる場合は `depth-webgpu-brg-time <Build/WebLarge> <新しい証跡ディレクトリ> --passes` を使う。timestamp-query 対応が必要。passes.csv の passIndex は各フレームで1280×720の深度を使ったパスの記録順（0始まり）。時間差0は NA。計時を追加した試行は通常計時と分けて比較する。再集計は `depth-webgpu-time-report <probe.log> <新しい出力先>` を使う。
- segments.csv は1回の対象送信を深度付きパスの前・本体・間・後に分ける。送信内の時間差が0なら NA を出力する。全区間のタイムスタンプ差の合計と送信時間を照合する。パス間にも他の描画や待機が入り得る。
- commands.csv は深度付き描画とその前後に発行された描画先・コピーなどをコマンドバッファの送信順に記録する。render.csv は各描画の本体と間隔を記録し、gap はパス外の時間を表す。ドライバー内部の作業内容は分からない。旧ログに記録のない CSV は生成しない。

### 通常 Renderer の計時

`-webLargeWorld -webTiming` で計時用にビルドする。順序を逆にする試行ではさらに `-webReverse` を付ける。各グループで D32、D24、D16 の順、逆順では D16、D24、D32 の順。固定位置で6方式の描画を検査し、各形式の検査と次の形式の検査の間に測る。-webPhase や -webReach との併用はできない。

```text
depth-webgpu-time <Build/WebLarge> <新しい証跡ディレクトリ>
depth-webgpu-time-report <probe.log> <再集計先>
```

計時用のページだけで Unity が取得したデバイスの timestamp-query を要求し、1280×720 の深度付き描画を含むキュー送信の前後にタイムスタンプを付ける。取得できない時間は欠測。GPUQueue.writeBuffer の呼出回数と要求量は、そのフレーム全体を対象とする。CPU はカメラ描画コールバック間。Web版では GC.GetAllocatedBytesForCurrentThread が未実装のため GC 列は NA。画像の読戻し、タイムスタンプの回収、ログ出力は各80フレームの計時終了後に行う。

出力の index.html は静止・平行移動・回転別の比較。timing.csv の round は 0～2 が個別の測定回、-1 がその3回をまとめた値。H2_WEB_TIME_UPLOAD はウォームアップ後の80フレームに製品コードが H2 表を更新した総バイト数。カウンターのない以前のログは未取得として表示する。H2_WEB_TIME_CAPS の RawBuffer は BRG の必要条件のひとつ。実際に BRG が所有して描いた証拠にはならない。

### 固定すき間の平均誤表示率25%到達距離

隔離先の Assets に WebReachSearch.cs もコピーする。固定位置と128地点で共通の描画処理から参照するため、距離探索を指定しない場合も必要。`-webLargeWorld -webReach h2` と `-webLargeWorld -webReach standard` を別々にビルドし、各ビルド直後に depth-webgpu でそれぞれ別の証跡フォルダーに保存する。-webPhase は併用しない。

```text
depth-webgpu-reach <標準のprobe.log> standard
depth-webgpu-reach <H2のprobe.log> h2
depth-webgpu-reach-chart <出力先> <標準のprobe.log> <H2のprobe.log> [H2 BRGのprobe.log]
```

各30条件の距離・実間隔・重なり・描画順ごとの誤表示・両端・終了理由を再検査する。チャートは同じデバイスの両ログがそろったときに作る。距離に合わせて視線方向を含む三軸の寸法と画面内位置を調整する。非単調な局所境界、float 入力の消失、重なり不足、初点での超過、Far 余裕限界を区別する。TheoreticalClearLimit は標準 D16 の理論上のクリア範囲への到達を示す。保存された深度番号は色から特定できない。

元の FloatingOriginShift で原点を移した後、50 km の赤・青の板を使う。URP Forward+、1280×720、MSAA なし。標準 Lit、変換 Lit の順に各3形式を測定する。各板単独の赤と青が重なる領域を求め、手前を先に描いたときの奥の色の画素数を wrongA、逆順を wrongB とする。固定位置の平均誤表示率は (wrongA + wrongB) / (2 × overlap)。測定成立の判定は精度合格を意味しない。

すき間0で描画順の入れ替えを確認し、元のすき間 0.05078125 m で両順の画像を保存する。探索は25%以下の点と25%を超える点を絞り込む。入力限界、上限2,500 m まで交差なし、区間確定を分けて記録する。画像は `depth-webgpu-images <証跡フォルダー>/probe.log <出力フォルダー>` で両順別に4段階 WebP に変換する。CLI は6方式の対照、各点の誤表示率、探索区間、PNG の順序と長さを検査する。

形式の判定には Unity の要求・選択・ターゲット・RenderGraph の activeDepthTexture と、同一カメラの深度タグを照合する。ブラウザー内部の D24 相当形式の物理ビット幅は判定できない。固定位置の検査は128地点の統計 E25、製品 BRG や速度の検証を兼ねない。

## 実行条件

BackgroundOps の Unity バッチで次の引数を使う。出力は `Build/WebGPU`。WebGPU 以外の API への切り替えは許可しない。

```text
-batchmode -nographics -buildTarget WebGL -projectPath <隔離先の絶対パス> -executeMethod Omni.Verification.Editor.H2WebGpuBuilder.Build -quit -logFile <ログの絶対パス>
```

BackgroundOps の別の CLI タスクで `dotnet <Omni.Developer.Cli.dll> depth-webgpu <隔離先>/Build/WebGPU <新規証跡フォルダー>` を実行する。対象 GPU と出力先を排他指定し、ブラウザーの制限時間は 4 分なのでタスク側にそれ以上の時間を確保する。Edge は専用の edge-profile でヘッドレス起動し、ビルドを埋め込んだ一時 HTML をローカルで開く。probe.log はブラウザー内の記録、edge.log は標準エラー出力。プロファイルは証跡と一緒に公開しない。

実 GPU の証拠には H2_ADAPTER の vendor と fallback、および Unity の H2_WEB_DEVICE を照合する。WebGPU の API 名だけでハードウェア実行を判定しない。

ブラウザーのログで H2_WEB_DEVICE、各形式の H2_WEB_RESULT、H2_WEB_COMPLETE を確認する。H2_WEB_UNAVAILABLE、H2_WEB_READ_FAILED、完了行がない場合はその形式の成功を主張できない。D24 は Unity が報告した形式を記録する。ブラウザー内部の物理的なビット数は判定できない。

検査は 50 km の手前の面とその奥の面を交互の順序で描く。間隔は D32 で 5 cm、D24 で 1 m。右端の 2 列には奥の面だけを描く。全 32 画素の色と、深度アタッチメントを読み直した符号の最大誤差 1 以内を検査する。任意の三角形や URP カメラの深度コピー、製品の描画時間は検査しない。
