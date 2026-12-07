# 3カメ比較テスト

Unity の **Window → Omni Developer → 配布前のテスト → 3カメ比較テスト** で軸と値を選び、生成方式を指定します。生成したケースの件数と網羅数を確認し、選択したケースまたは全件を実行します。`選択ケースを表示` は同じ条件を一時シーンへ適用します。

## 軸のシーン

| シーン | 観測する条件 |
| --- | --- |
| [Axes_Cameras.unity](../Assets/Developer/Verification/Core/Examples/Axes_Cameras.unity) | 標準 Unity、Omni 対数、CPU で10 m先の対象を表示 |
| [Axes_Distance.unity](../Assets/Developer/Verification/Core/Examples/Axes_Distance.unity) | 1,000 m先の対象が標準列のクリップ範囲外にある状態 |
| [Axes_Size.unity](../Assets/Developer/Verification/Core/Examples/Axes_Size.unity) | 25 mmの幅と位置を3列で比較 |
| [Axes_Length.unity](../Assets/Developer/Verification/Core/Examples/Axes_Length.unity) | 1 mの縦寸法と位置を3列で比較 |
| [Axes_RenderingFeature.unity](../Assets/Developer/Verification/Core/Examples/Axes_RenderingFeature.unity) | 青い対象と背後の受け面に落ちる影 |
| [Axes_ShadowMethod.unity](../Assets/Developer/Verification/Core/Examples/Axes_ShadowMethod.unity) | 仮想シャドウマップが青い対象から受け面に落とす影 |
| [Axes_Motion.unity](../Assets/Developer/Verification/Core/Examples/Axes_Motion.unity) | 青い対象の横移動と、初期位置に戻ったときの3列の一致 |
| [Axes_Placement.unity](../Assets/Developer/Verification/Core/Examples/Axes_Placement.unity) | 視点を固定したまま、右へずらした青い対象の位置と輪郭を3列で比較 |
| [Axes_AdaptiveProbeVolumes.unity](../Assets/Developer/Verification/Integration/Examples/Axes_AdaptiveProbeVolumes.unity) | ベイク済み APV による暖色・寒色の間接光と球の輪郭 |

シーンを開くと `3Cameras` と接続し、Play 前の Game View に表示します。別の値は比較テストウィンドウで選びます。軸を固定する場合は、値を1つ選びます。

距離は対象の中心までのメートル値、サイズは幅、長さは高さです。奥行きは幅の40%です。選ばなかった寸法や距離は固定画角に収まるよう補います。両寸法の距離に対する比が `0.014` 以上 `0.58` 以下の組を測定します。影とデカールは現行の光源と投影体に合わせて距離を1〜30 mに制限します。

## 判定と結果

青い対象の有無、投影中心、寸法と輪郭を CPU の見本と照合します。標準カメラの範囲は 3 cm〜100 m で、完全に範囲外の条件では標準列から対象が消えることを確認します。両 GPU 列は24ビット深度と8ビットステンシルを使います。通常範囲では標準・対数の色差、デカールでは3列の橙の投影範囲、影では両 GPU 列の影あり・なしの差を判定します。

結果は `TestResults/ComparisonAxes/<run>/results.json` に保存します。入力、判定、測定値、Console メッセージに加え、ケースごとに3列を並べた `comparison.png` と `difference.png` を保存します。差画像には左から標準・対数、標準・CPU、対数・CPU の RGB 差を4倍して表示します。ケース結果から参照できる `image-comparison.txt` に各組の輪郭と色の測定値を記録します。撮影後に判定でエラーが出た場合も、この証跡は結果から参照できます。`Camera.Render` の時間は Editor の経過時間です。

通常描画の軸ケースでは、比較専用の Forward Renderer が同じ描画の URP カメラ深度をコピーします。CPU が求めた対象の画面上の範囲の中央3×3画素から、CPU の光線がメッシュに当たった位置を選び、標準と対数それぞれの描画時投影を使って予測した深度と照合します。対象全体が標準の描画範囲外なら、その列では背景の深度を期待します。各画素の CPU 視点奥行き、予測値、GPU 値、24ビットの量子化段階に換算した最大誤差を `StandardDepth` と `LogarithmicDepth` に保存します。許容値は GPU の写像・投影の丸めを含めて64段階です。対象が標準 Near 面をまたぐ位置や、読み戻し・測定点が得られないケースは、その列で測れなかった理由を記録します。

深度コピーには、従来の距離比較と同じ `AfterTransparents` を使います。対数列の期待値は、Radial が描画ごとに公開する写像済み Near/Far から計算します。URP の影処理で物理投影を使う場合にも、シェーダーが深度に使う範囲で予測します。Unity 6000.6.8f1／URP 17.6.0／DX12 では、1 mm・10 m・100 km の各9画素で対数列の最大誤差が0.47段階以下でした。10 m の標準列は0.09段階以下で、1 mm・100 km の標準列では背景深度を確認しました。 [代表5件の結果](../TestResults/ComparisonAxes/20261118-104600-c97d6678/results.json)

動き軸追加前のペアワイズでは、有効な62組を9ケースで網羅し、通常描画の深度判定は5件すべて合格しました。当時、URP カスケードは初回に両 GPU 列の対象が消え、失敗ケースだけを再実行すると表示されました。VSM は両 GPU 列で影ページが0件となり、失敗ケースの再実行でも再現しました。影専用 Renderer の深度コピー時点だけを変更しても VSM の結果は変わらず、その設定は元に戻しました。 [当時のペアワイズ結果](../TestResults/ComparisonAxes/20261118-104636-242d9698/results.json) [影2件の再実行](../TestResults/ComparisonAxes/20261118-104738-d6ac520f/results.json) [深度コピーの変更実験](../TestResults/ComparisonAxes/20261118-104857-f9de426d/results.json)

動き軸追加時のペアワイズでは、有効な100組を14ケースで網羅し、14件が合格しました。過去の9ケースを入力と順序を変えずに再実行した結果も9件合格でした。VSM 連続2回はどちらのケースでも両列30ページ、通常描画の次に行ったカスケードも正常でした。影の欠落を生じさせていた実装上の原因は未特定です。 [動き軸追加時のペアワイズ](../TestResults/ComparisonAxes/20261118-115512-101bb0f5/results.json) [過去の9ケースの再実行](../TestResults/ComparisonAxes/20261118-115645-be9c0a1b/results.json) [VSM 連続2回](../TestResults/ComparisonAxes/20261118-115615-fea2a129/results.json) [通常からカスケード](../TestResults/ComparisonAxes/20261118-115618-0c69ca23/results.json)

横方向の配置を含む全軸のペアワイズでは、有効な161組を19ケースで網羅しました。通常15件、影3件、デカール1件が合格しました。APV は距離・サイズ・長さの同時選択を許さないため、専用の組み合わせで検証します。 [配置軸追加後の全軸ペアワイズ](../TestResults/ComparisonAxes/20261118-121615-8c38bbb5/results.json)

Scene View の復元を検証した際、同じ19ケースの連続実行で影2件が再び失敗しました。VSM は両列0ページで、カスケードは両列で対象の輪郭が CPU と一致しませんでした。失敗した2件だけを同じ順序で実行すると、VSM は両列30ページで合格し、続くカスケードは失敗しました。失敗時の入力と証跡を保持しています。 [19ケースの再実行](../TestResults/ComparisonAxes/20261118-123159-316fb3bd/results.json) [影2ケースの切り分け](../TestResults/ComparisonAxes/20261118-123301-2583179b/results.json)

現行の Editor で保存済みの順序を再実行し、VSM の連続2回、通常描画の直後の URP カスケード、過去に失敗した2ケースだけの再実行がすべて合格しました。VSM は各実行で標準・対数とも30ページを使用しました。別の現行ペアワイズ実行では有効な165組を22ケースで網羅し、全件が合格しました。 [VSM の連続実行](../TestResults/ComparisonAxes/20261118-152851-6f001880/results.json) [通常描画からカスケード](../TestResults/ComparisonAxes/20261118-152907-86e0a511/results.json) [失敗だけの再実行](../TestResults/ComparisonAxes/20261118-152930-d75a60bb/results.json) [22ケースのペアワイズ](../TestResults/ComparisonAxes/20261118-151307-95d49826/results.json)

以前2件が失敗した19ケースを、ケースIDと順序を変えずに再実行すると全件が合格しました。各ケースの記録に警告・エラーはありませんでした。実行前からの Editor ログ確認区間には、論理カメラの位置変化に関する警告2件と Licensing の404が1件あり、位置変化と再実行との因果関係は未確認です。 [19ケースの記録順再実行](../TestResults/ComparisonAxes/20261118-153033-056816a6/results.json)

`Distance_LunarApproach` を開いたまま、同じ19ケースの直前・直後に Scene View の状態を読み取りました。19件すべてが合格し、アクティブシーン、シーン一覧、選択、各 Scene View の姿勢と論理ピボットの raw 値が一致しました。この区間の Editor ログでは位置変化の警告を再現せず、ほかの警告・エラーもありませんでした。 [再実行結果](../TestResults/ComparisonAxes/20261118-153410-760b8f7a/results.json) [実行前](../TestResults/ComparisonAxes/SceneViewRestore/20261118-order-warning/full-before.json) [実行後](../TestResults/ComparisonAxes/SceneViewRestore/20261118-order-warning/full-after.json)

`結果 JSON を開く` から記録を読み、`失敗を再実行` で `Failed` と `Error` を再現できます。網羅率は制約を満たす完全ケースへ補完可能な選択の組を分母とします。境界値は軸の選択肢に設定し、乱数ケースは指定シードで再現します。

一時シーンでの実行またはプレビューを閉じて元のシーンに戻るときは、ライトマップのモードとテクスチャ参照に加え、開いていた Scene View ごとの位置、回転、拡大率と投影モードを復元します。Omni の論理ピボットは固定小数点の値を保持し、シーンを戻す際の自動フレームで上書きされないようにします。比較中に別のシーンをアクティブにした場合は、そのシーンへの切り替えを尊重します。

Scene View の復元は、全ケースの実行を終えてから一度行います。元の `Lighting_BakedRoom` を開いた Edit Mode で、APV の6ケースがすべて合格した実行と、影2ケースが失敗した19ケースの再実行の両方で、シーン一覧、位置、回転、サイズと論理ピボットが実行前と一致しました。 [実行前](../TestResults/ComparisonAxes/SceneViewRestore/verify-before.json) [APV 実行後](../TestResults/ComparisonAxes/SceneViewRestore/verify-after-placement.json) [19ケース実行後](../TestResults/ComparisonAxes/SceneViewRestore/verify-after-replay.json)

ベイク済みの部屋を開いたまま行った以前の Pairwise では、対象の62ペアを網羅し、9ケースが合格しました。実行前後の3列画像も一致しました。 [実行結果](../TestResults/ComparisonAxes/20261118-055132-6212f689/results.json) [実行前](../Logs/ExampleComparison/Lighting_BakedRoom/Capture-20261118-055128/comparison.png) [実行後](../Logs/ExampleComparison/Lighting_BakedRoom/Capture-20261118-055142/comparison.png)

Unity 6000.6.8f1 の Pairwise 実行では7ケースが合格し、36組をすべて網羅しました。生成器単体では、36軸に各3値と1組の排他条件を与え、5,669組を43ケースで網羅しました。選択した5軸の3因子と4因子の網羅、乱数シードの再現、軸追加時の既存ケースの値の保持も確認しました。 [Unity の結果](../TestResults/ComparisonAxes/20261117-211116-fdb94ea2/results.json) [生成器単体の結果](../Logs/VerificationMigrationWork/CpuReferenceAudit/offline-compile-20261118/managed-checks.log)

## 軸の追加と制約

`Create > Omni > Comparison Test Axis` で軸アセットを作り、軸 ID、値 ID、既定値、設定項目と単体シーンを指定します。特定の値と併用できない選択肢は除外条件に設定します。追加の処理は `ComparisonAxisApplicator` を実装し、カメラの接続前に両列の対象へ適用します。必要な環境シーンは依存一覧に追加します。

APV はベイク済みセルが元シーンの GUID に対応するため、元の開発シーンを加算ロードします。「描画機能」の APV は単体、または「横方向の配置」と組み合わせて選べます。焼成範囲内の2球を、固定した視点からの前方距離の1.5%だけ左右に動かします。現行の13 m配置では移動量は左右とも19.5 cmです。距離・サイズ・長さの軸は、ベイク済みの対象と寸法を使うこの構成では選択対象から外してください。 [元の APV シーン](../Assets/Developer/Verification/Integration/Fixtures/Lighting/AdaptiveProbeVolumes.unity)

標準と対数で実際に読み込まれた Baking Set、セル、`worldOffset` を確認します。CPU は同じベイクの L1 係数を、球の表面位置と法線から評価します。採点は3列の輪郭と暖色・寒色の向きに加え、輪郭から1画素を除いた領域の CIEDE2000 色差を測ります。平均 ΔE が2以下で、ΔE が5以上の画素が2%以下なら色差は合格です。CPU はこのベイクの単一シナリオ・1セル1チャンク・L1 に対応します。GPU のサンプリングノイズ、特殊描画の深度判定、連続再生全体のちらつきは測定対象外です。

### 動きを組み合わせる

軸一覧の「動き」から「静止」または「横に往復」を選びます。横移動は通常描画の対象に適用できます。自動検証は 0〜1 秒を0.125秒間隔で指定し、Unity Editor の更新を挟んで撮影します。対数カメラの描画リビジョンが進んだことも確認します。各時刻で3列の輪郭と予測位置を照合し、移動の折り返しでは同じ位置を3回撮って、列ごとの画素変化を数えます。初期位置に戻した最後の画像も初期画像と比較します。結果 JSON の `MotionFrames` に時刻、予測・実測位置、画素差、描画リビジョン、画像パスを記録します。距離を組み合わせる代表試験は `run-comparison-axis-motion` です。

単体シーンの Play Mode では、比較の全列を0.5秒ごとに初期位置と移動先へ揃えます。Unity 6000.6.8f1／URP 17.6.0／DX12 では、1 mm・10 m・100 km の3ケースで予測8.01 pxに対する CPU の移動が8.00 pxで、復帰後の3列は初期画像と同一でした。単体シーンの Play Mode 撮影でも、中央行の青い対象が3列そろって x=180 px から188 pxへ移りました。 [動きの代表試験結果](../TestResults/ComparisonAxes/20261118-112458-e946323d/results.json) [単体シーンの測定](../TestResults/ComparisonAxes/MotionGate/play-centers.json)

更新後の自動検証では、1 mm・10 m・100 km のすべてで11回ずつの撮影が合格しました。対数カメラの描画リビジョンは毎回進み、横移動の最大誤差は0.01 px未満、同一位置と初期位置への復帰で各列の差は0画素でした。 [11回ずつの撮影結果](../TestResults/ComparisonAxes/20261118-113334-44a2673c/results.json)

GPU モーションベクトルは `Axes_Motion.unity` の Play 中に `capture-comparison-motion-vectors` で測ります。測定中は比較用 Renderer と MotionVectors を有効にした材質の一時コピーを使い、終了時に元に戻します。通常のカメラ描画から、往路・復路・各停止直後・継続静止の計5位相で色とベクトルを読みます。連続した2フレームで青い対象の変位を測り、中央画素に対象が描かれていることを確認してから判定します。 [停止直後を含む10点の実測](../TestResults/ComparisonAxes/GpuMotion-20261118-115443-b3ee5283/motion-vectors.json)

精密な Logical Transform を使う通常の MeshRenderer では、物体とカメラの組ごとに前フレームの位置・姿勢を保持し、MotionVectors のシェーダーが前フレームのワープ中心で符号化された値を読みます。連続するフレームの履歴があるときに読み、初回と履歴が途切れた直後は従来の再構成を使います。24ビット深度＋8ビットステンシルの DX12 で、修正前は対数列の往路・復路が0 pxでした。修正後は標準列 ±8.004 px、対数列 ±7.965 px（期待 ±8.009 px）で、静止は両列0 pxでした。 [修正前](../TestResults/ComparisonAxes/GpuMotion-20261118-114154-08245275/motion-vectors.json) [修正後](../TestResults/ComparisonAxes/GpuMotion-20261118-114956-da52c499/motion-vectors.json)

### カメラ別 GPU 時間

静止して両列で対象が描かれる比較シーンを Play し、`capture-comparison-gpu-timing` を実行します。通常の3列を一度撮影した後、同じ RenderTexture に標準・対数カメラを交互に明示描画します。計測後に通常の比較画像との画素一致を確認します。Unity Recorder の3フレーム遅延に合わせて、各列のマーカーと計測カメラを送らないフレームを照合し、対応が取れたデータを使います。結果の `gpu-timing.json` にカメラ別 GPU 時間、CPU の描画要求時間、CPU 参照画像を生成した1回の経過時間、採用・除外したサンプルを保存します。これらは対象シーンの測定値です。 [Unity Recorder の仕様](https://docs.unity3d.com/ja/6000.0/ScriptReference/Profiling.Recorder-gpuElapsedNanoseconds.html)

`Axes_Cameras.unity` の10 mケースを Direct3D12、D24S8、360×480で2回測定しました。GPU 時間の中央値は両回とも標準0.00717 ms、対数0.01946 msでした。再測定では標準11点、対数16点を採用し、両列の通常画像と計測画像はそれぞれ画素差0でした。95パーセンタイルは試行間で変動しました。 [初回の測定](../TestResults/ComparisonAxes/GpuTiming-20261118-120414-843d78ba/gpu-timing.json) [再測定](../TestResults/ComparisonAxes/GpuTiming-20261118-120557-e5f97716/gpu-timing.json)

## 自動実行

起動中の Editor には `Tools/Invoke-OmniOpenEditorCommand.ps1` の `build-comparison-axes`、`run-comparison-axis-smoke`、`run-comparison-axis-pairwise` を使用できます。失敗だけの実行には `run-comparison-axis-failures:TestResults/ComparisonAxes/<run>/results.json` を渡します。

`run-comparison-axis-three-way` と `run-comparison-axis-four-way` は、距離・描画機能・シャドウ方式・動き・横方向の配置の5軸から、それぞれ3因子・4因子の有効な組を生成します。影のケースは既存の互換条件に従い、10 m の中央配置で実行します。共通の3列撮影と採点を通し、全ケースと網羅した組を `results.json` に保存します。

Unity 6000.6.8f1／URP 17.6.0／Direct3D 12 では、3因子の11ケースで56組、4因子の12ケースで42組をすべて網羅しました。初回と保存 JSON からの再実行は全件合格し、対応する比較 PNG も全件で一致しました。通常描画では対象の形状と実深度、影のケースでは両 GPU 列の影の存在と形状を既存の採点で確認しました。 [3因子の結果](../TestResults/ComparisonAxes/20261119-025605-e17bc17b/results.json)・[4因子の結果](../TestResults/ComparisonAxes/20261119-025643-0e4cc7c6/results.json)・[網羅・画像・再実行の照合](../TestResults/ComparisonAxes/20261119-higher-order-with-shadow/coverage-image-replay-audit.json)

デカールの登録回帰は `Tools/Invoke-OmniDecalRendererSwitchRegression.ps1` で確認できます。起動中の Editor で `Decal_ProjectedChecker → Texture_FloorUvAtHighViewScale → Decal_CheckerFootprint` を開き、デカール例を再生成した直後と、同じ順で開き直した後も採点します。この3シーンは現在同じ Renderer を使うため、`Lighting_SixWay` を描いてから戻り、撮影記録で Renderer が異なることも確認します。Play と Edit Mode 復帰直後を含む各段階で、標準・対数の青い投影画素を個別に数えます。Edit Mode では通常の Game View の両列にも青い投影が必要です。結果は `TestResults/DecalRendererSwitch/<run>/results.json` に保存します。

単体・組み合わせ・公開サンプルのいずれかでデカールが欠けたら、[デカール表示欠落の調査手順と記録](VerificationArtifacts/DecalHypotheses.md)に従います。発生ごとに最大4つの仮説を1つずつ試します。各結果と元の不合格を残し、解決できた時点か上限に達した時点で、欠落に依存しない作業へ進みます。

APV の単体シーン生成は `build-comparison-axis-apv`、採点は `run-comparison-axis-apv` です。元シーンの Legacy/APV 切り替えと位置移動は `capture-moving-apv-comparison` で確認します。

`run-comparison-axis-apv-placement` は通常描画と APV のそれぞれで左右・中央を生成します。6ケースすべてが合格し、APV 3ケースの平均 ΔE は標準・対数間で0.0012〜0.0015、GPU 各列と CPU の見本の間で0.947〜0.961でした。 [配置とのペアワイズ結果](../TestResults/ComparisonAxes/20261118-121550-e6b732b1/results.json)

APV 配置の初回試験では、画像保存直後に元の APV シーンの床がライトマップ配列の範囲外を参照し、Scene BRG の有効化が2回中止されました。比較用の一時シーンを閉じ、ローダーが開いた不要なベイクシーンを解除してから、元のシーンのライトマップ配列を復元する順序に変更しました。同じ6ケースを元のベイク済みの部屋を開いた状態で再実行し、6件合格、範囲外診断0件でした。実行前後の部屋は通常の画像判定に両方合格しました。床そのものを APV と Scene BRG の両方を使って描く構成は、別の比較対象です。 [修正後の6ケース](../TestResults/ComparisonAxes/20261118-122227-7afd3e23/results.json) [部屋の実行前画像](../Logs/ExampleComparison/Lighting_BakedRoom/Capture-20261118-122224/comparison.png) [部屋の実行後画像](../Logs/ExampleComparison/Lighting_BakedRoom/Capture-20261118-122238/comparison.png)

現行構成で APV の単体ケースが合格しました。平均 ΔE は標準・対数間で0.00155、標準・CPU 間と対数・CPU 間で約0.951でした。 [APV 単体試験](../TestResults/ComparisonAxes/20261118-115653-78f1f45c/results.json)

APV サンプルを Edit Mode で撮影するときは、通常の Game View の標準・対数・CPU 各列で暖色と寒色の画素数を別々に検査します。別撮りの比較に合格しても、Game View の1列が欠けた場合は撮影を不合格にします。旧画像では標準列の両色が0画素でした。現行サンプルでは全列の両色が最低1,228画素を超え、別撮りの輪郭距離 P95 は全組で0 px、前景内平均 ΔE₀₀ は標準・対数間で0.0014、各 GPU 列と CPU 間で約0.951でした。旧画像の欠落は今回の開き直しで再現せず、原因は未特定です。未保存の変更を持つシーンでの APV 比較も合格しました。 [旧画像と現行画像の対照](../TestResults/ComparisonAxes/APV-20261118-dirty-recheck/game-view-negative-control.csv) [現行 Game View](../Logs/ExampleComparison/Axes_AdaptiveProbeVolumes/Capture-20261118-154613/game-view.png) [3列の色画素数](../Logs/ExampleComparison/Axes_AdaptiveProbeVolumes/Capture-20261118-154613/game-view-apv-pixels.txt) [未保存保護の回帰試験](../TestResults/ComparisonAxes/APV-20261118-dirty-recheck/verification-test.xml)

### シャドウ方式を組み合わせる

軸一覧で「シャドウ方式」を有効にし、「URP カスケード」と「仮想シャドウマップ」を選びます。距離・サイズ・長さと併せて、ほかの軸と同じ手順でケースを生成・実行できます。各ケースは両 GPU 列に同じ方式を適用します。VSM のページはカメラごとに持ち、実行結果の `StandardVirtualShadowPages` と `LogarithmicVirtualShadowPages` で実際に使ったことを確認できます。現在は ShadowCaster の共通対象で成立する 1〜30 m のケースを生成します。「描画機能の既定」を含めると、影を使わない描画機能の組み合わせも生成できます。

VSM ケースの `virtual-shadow-state.txt` には、使用中の Pipeline、カメラ登録、要求パスへの到達、GPU 読み戻しと非空の要求の回数を列ごとに保存します。同じ10 mケースで、単独実行は両列30ページ、ペアワイズでは両列とも125回の読み戻しで非空の要求が0回でした。ペアワイズで強制 Depth Priming を外す実験では、標準列は39ページを使用し、対数列は0ページのままでした。設定を戻し、再現順序と観測値を保存しています。 [単独実行](../TestResults/ComparisonAxes/20261118-105501-b581995d/results.json) [ペアワイズ](../TestResults/ComparisonAxes/20261118-105521-682abe9e/results.json) [Depth Priming の変更実験](../TestResults/ComparisonAxes/20261118-105608-5f9a21a6/results.json)

VSM の影ページが成立しない場合や、影方式の Renderer で GPU 列が背景だけになった場合は、採点用画像と影ページ数を保存した後に URP のカメラ深度を読みます。 `shadow-depth/observation.txt` は、深度読み取りを追加した描画と元画像の色の一致を列ごとに示します。保存済み19ケースの再実行では VSM とカスケードの両方で、両 GPU 列の対象中央9画素はすべて背景深度の0でした。対象表面に期待した深度は中央で標準0.002762、対数0.011973でした。深度読み取りを追加しても色画像は両列で画素一致しました。 [実行結果](../TestResults/ComparisonAxes/20261118-123925-0321f57f/results.json) [VSM の深度](../TestResults/ComparisonAxes/20261118-123925-0321f57f/0006-7a32f57f3abf7033/shadow-depth/observation.txt) [カスケードの深度](../TestResults/ComparisonAxes/20261118-123925-0321f57f/0008-8da8121751dc24a7/shadow-depth/observation.txt)

影の2ケースで対象シーンと比較カメラを未使用のシーンカリングビットに切り替えた実験では、標準・対数・CPU のどの列にも画素差が出ませんでした。実験後は元のビットに戻しています。 [カスケードの対照](../TestResults/ComparisonAxes/20261118-110046-f0d63333/0006-5b4b50d6604c198e/scene-mask-control.txt) [VSM の対照](../TestResults/ComparisonAxes/20261118-110046-f0d63333/0008-28fe2f1c6a53bd8a/scene-mask-control.txt)

順序付き再実行で、同じ10 mの VSM ケースだけを2回並べても、初回は標準・対数とも30ページ、2回目は0ページとなりました。通常描画の次に URP カスケードを置いた場合も、カスケードの両 GPU 列で対象が欠落しました。 [VSM を2回実行する入力](../TestResults/ComparisonAxes/OrderedReplay/vsm-vsm/results.json) [VSM の結果](../TestResults/ComparisonAxes/20261118-111106-78090742/results.json) [通常描画の次にカスケードを実行した結果](../TestResults/ComparisonAxes/20261118-111103-b835adc1/results.json)

上の2順序を使い、ケース間に作業シーンの比較カメラを再接続する処理を延期する実験と、撮影を URP の `SingleCameraRequest` に替える実験を個別に行いました。いずれも VSM の2回目は0ページで、カスケードの両 GPU 列の描画も欠落しました。両実験の変更は戻しました。 [再接続を延期した VSM](../TestResults/ComparisonAxes/20261118-111537-50a92db2/results.json) [再接続を延期したカスケード](../TestResults/ComparisonAxes/20261118-111541-bf0f1161/results.json) [SingleCameraRequest の VSM](../TestResults/ComparisonAxes/20261118-111744-53084795/results.json) [SingleCameraRequest のカスケード](../TestResults/ComparisonAxes/20261118-111749-e4766127/results.json)

距離と長さを固定して両方式を実行する代表コマンドは `run-comparison-axis-shadow-method` です。

影の縁や接地部を詳しく調べるときは、[カスケード影の3列サンプル](../Assets/Developer/Verification/Core/Examples/Lighting_VirtualShadowDistance.unity) と [VSM の距離別測定](Plans/0.1.0/VirtualShadowMaps.md) を利用できます。CPU 列は光線で遮蔽を判定します。距離別測定の「縁のずれ」は、壁の上辺が落とす影の境界から求めた直線に対する最大偏差です。

保存済みの結果を開くと、結果一覧の「全件を記録順で再実行」から、前のケースの状態が後のケースに影響する条件を再現できます。「失敗を再実行」は元の順序を保って失敗・エラーだけを選びます。いずれも新しい結果に元の `results.json` を `ReplayOf` として記録します。全件の再実行では、元のケース入力、並び順、網羅対象を引き継ぎます。

開いている Editor では `run-comparison-axis-replay:<results.json の絶対パス>` で全件、`run-comparison-axis-failures:<results.json の絶対パス>` で失敗ケースを再実行できます。`run-comparison-axis-*` は保存した全ケースの判定を終了コードに反映します。全件合格は `0`、失敗またはエラーが1件以上なら `1`、残りの未実行・中断・測定不可は `2` です。失敗時の応答にも `results.json` のパスが残ります。

GPU を使える Unity を `-batchmode -executeMethod Omni.Verification.Editor.AxisTests.ComparisonAxisAuthoring.RunBatch` で起動する場合も、同じ終了コードを使います。元の順序で全件を実行するには `-omniComparisonReplay <results.json>`、失敗ケースだけを実行するには `-omniComparisonResults <results.json>` を追加します。

[設計](refactoring-designs/20261117-three-camera-axis-tests.md)
