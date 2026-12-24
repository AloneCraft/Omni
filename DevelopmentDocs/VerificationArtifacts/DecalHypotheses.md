# デカール表示欠落の調査記録

1回の欠落につき、仮説は最大4つまで順に検証する。同じ欠落を再現する操作は、その調査の続きとして扱う。

1. 描画が欠けたシーン、Unity／URP、Renderer、描画バックエンド、カメラ、尺度、直前の操作順を記録する。可能なら投影の色と床の実深度を計測する。独立 ID 描画だけで床の本描画が存在したと判断しない。
2. 下の記録を検索し、まだ試していない仮説を1つ選ぶ。比較する基準、変える条件、何が観測されれば仮説を支持または反証できるかを実行前に書く。既報の Unity の不具合を参照する場合は、報告のリンクと今回一致する条件を記す。
3. 既存の最小の回帰や撮影を使って測る。Renderer の切り替えを調べる場合は、切り替え前後の Renderer と実行順、再ロードの有無を残す。BRG では、対象カメラの Entity ID、バックエンド世代、カリング順、描画コマンドと画像を照合する。
4. 結果を「支持」「反証」「未再現」「判定不能」のいずれかで記録する。同じ仮説を後日再試行できるのは、前回の判定に影響する条件や観測方法に差がある場合。その差を実行前に記す。
5. 一時変更を元に戻し、その確認結果を記録する。仮説が支持されたら修正し、元の条件で欠落が解消したことを確認する。欠落が残る場合は、その結果を踏まえて次の仮説を1つ選ぶ。未再現や判定不能も実験1件として数える。
6. 解決した時点、4件に達した時点、または現在の条件で判定できる仮説が尽きた時点で、その回の調査を終える。解決していなければ未解決と明記し、元の不合格と再現ケースを保持して、欠落に依存しない検証・移植を続ける。影響する描画経路の合否判定は保留する。
7. 次に欠落を観測したら、同じ症状の記録を見直す。今回試せなかった着眼点も、次回に判定できる条件が揃えば使える。

| 判定 | 記録する根拠 |
| --- | --- |
| 支持 | 投影の有無や有効画素数が、条件変更によって事前の予測どおりに変化した。 |
| 反証 | 欠落を観測でき、仮説を区別できる条件を揃えたうえで、予測と異なる結果が出た。 |
| 未再現 | 実験で欠落を再現できなかった。元の欠落は未解決とする。 |
| 判定不能 | 実行できなかった、途中終了した、または描画の有無を判定できる証拠が得られなかった。理由と残った観測を書く。 |

## 記録の形式

1回ごとに次の形式で追記する。画像とログは元の実行結果へのリンクで参照し、画像やログが後から使えない場合にも判断を再利用できるよう、再現手順と主要な観測値は本文に残す。

```markdown
### 欠落の日時または実行 ID・実験番号（1〜4）・仮説の短い見出し

- **症状**。対象シーン、描画経路、欠落箇所。
- **仮説**。今回試す原因を一つ。
- **変更条件**。Unity／URP、基準、変更点、再現手順、事前の判定条件。
- **判定**。支持／反証／未再現／判定不能と、判断に使った観測値。
- **証跡**。結果、画像、ログへのリンク。得られなかった場合は理由。
- **復元と残件**。戻した変更と確認結果、未解決の点。
- **次回の手がかり（任意）**。今回の観測から得た未検証の着眼点。
```

## 実行記録

### 2026-11-18 標準列だけ床と投影が消える（実験1）

- **症状**。`Decal_ProjectedChecker → Texture_FloorUvAtHighViewScale → Decal_CheckerFootprint` の直後、Edit Mode の Game View では標準列に床・投影のどちらも写らず、青い画素は0でした。別撮りの同じ標準カメラでは投影34,515画素でした。再生成後の開き直しから Play 復帰まで後続の5段階は合格しました。
- **仮説**。通常表示で標準カメラのターゲットに床が描かれず、パネルには空のターゲットが届く。
- **変更条件**。同じ順序を実行し、不足を検出した直後、比較用の `Camera.Render` を呼ぶ前に標準・対数の RenderTexture を読み取ります。標準ターゲットの床・投影が0なら仮説を支持します。標準ターゲットに絵があれば、表示側を次の調査対象とします。
- **判定**。未再現。診断を取り込んだ後、同一 Material の Shader 往復回帰を直前に実行し、元の順序で3シーンを開きました。Game View の最初の撮影で青の画素数は標準142,817、対数143,373、CPU 143,317。欠落時のみ働くターゲット診断の出力は得られませんでした。
- **証跡**。[元の6段階](../../TestResults/DecalRendererSwitch/20261118-160607-430/results.json) · [Game View の欠落](../../Logs/ExampleComparison/Decal_CheckerFootprint/Capture-20261118-160621/game-view-unmatched.png) · [別撮り画素数](../../Logs/ExampleComparison/Decal_CheckerFootprint/Capture-20261118-160621/result.txt)
- **復元と残件**。元のシーンの一覧と順序、選択、Scene View の姿勢と論理位置を復元しました。診断取り込みに伴う Domain Reload で Scene View の Entity ID は変わりました。今回の欠落の原因は未確定です。症状が再発したときのためにターゲット診断は残しています。 [再実行の Game View](../../Logs/ExampleComparison/Decal_CheckerFootprint/Capture-20261118-161056/game-view.png) · [青画素数](../../Logs/ExampleComparison/Decal_CheckerFootprint/Capture-20261118-161056/game-view-decal-pixels.txt)

### 2026-11-19 最初の比較世代で標準の描画先が単色になる

実 Editor の接続試験で `Decal_CheckerFootprint` を追加し、3列のカメラとマウント済み Image がそれぞれ同じ RenderTexture を参照していることを確認した。最初の標準列は全画素が左下の画素と同じ RGBA だった。元の試験はここで停止し、画素の色、対数・CPU の画素数、通常の Game View を記録していない。11月18日の通常表示の欠落との因果関係は未確定。[最初の試験](../../TestResults/DecalSwitchDesign/20261119-stages/03-current-display.xml)

標準の初回描画終了時点ですでに単色なのかを調べるため、同じ試験に初回の `endCameraRendering` での同期読み取りを加えた。この回は3列の前景を確認してパネル再生成まで進み、取り外し済み Image のプロパティを書き換える別の例外で停止した。描画中の読み取りを加えると同期条件が変わるため、初回の単色化は判定不能。以後の本試験では初回描画中の観測を外し、異常を検出した後に各列を保存する。[観測を追加した試験](../../TestResults/DecalSwitchDesign/20261119-stages/03-column-observation.xml)

2026年11月19日の元の3シーン順、シーン再生成、再生成後の往復、別 Renderer からの復帰、Play、Edit 復帰では、いずれも最初の通常画面で3列の床と投影を確認した。6枚の Game View は全 RGBA が一致した。比較用の標準 Image に黒テクスチャを注入した対照では、描画先に床と投影が残ったまま標準列だけ欠落した。11月18日の自然欠落時の記録にはこれらの観測がなく、今回の注入で当時の原因は同定できない。[6段階の結果](../../TestResults/DecalSwitchDesign/20261119-stages/05-live-integration.json)・[画像の全画素比較](../../TestResults/DecalSwitchDesign/20261119-stages/05-image-comparison.json)・[故障注入時の表示と描画先](../../TestResults/DecalGameViewEvidence/20261118-183504-635-d79e708769d74b26bc9136f1d3de6fbc/injected/game-view-decal-first-failure.json)

### 2026-11-18 床 UV 回帰の直後に Forward+／BRG の床が消えるか

- **症状**。固定デカール比較で、Forward+／BRG の原点・平行移動の両条件が投影0画素となった。Legacy 条件では投影が表示された。
- **仮説**。床 UV デモの回帰で Renderer を切り替えた後に残る状態が、次の Forward+／BRG の床と投影を欠落させる。
- **変更条件**。Unity 6000.6.8f1／URP 17.6.0／DX12 の同じ Editor で、固定デカール6条件の単独実行を基準とした。床 UV の専用回帰を直前に加え、再ロードなしで固定デカール6条件を実行した。Forward+／BRG の本描画で床または投影が欠ければ仮説を支持する。
- **判定**。未再現。床 UV は4件、後続の固定デカールは6件すべて合格。Forward+／BRG の原点・平行移動の両方で、尺度を変えた投影の比較対象は各89,548画素。区間中の Domain Reload は0件。この順序だけでは表示欠落を説明できない。
- **証跡**。[欠落した実行](../../TestResults/VerificationMigrationDependencies/20261118/decal-projection-isolation.json) · [単独実行の基準](../../TestResults/VerificationMigrationDependencies/20261118/decal-brg-repeat.json) · [床 UV の結果](../../TestResults/VerificationMigrationDependencies/20261118/decal-render-switch-hypothesis-floor-tests.txt) · [後続6条件の結果](../../TestResults/VerificationMigrationDependencies/20261118/decal-render-switch-hypothesis-projection-tests.txt) · [原点の画素測定](../../TestResults/DecalOctave/20261118-081415-056-ForwardPlus-origin-brg/result.json) · [平行移動の画素測定](../../TestResults/DecalOctave/20261118-081432-488-ForwardPlus-translated-brg/result.json) · [Editor ログ](../../TestResults/VerificationMigrationDependencies/20261118/decal-render-switch-hypothesis-editor.log)

### 2026-11-19 Forward+／BRG の床の色と Shader 往復後の深度

この試験は Projector を外し、実際に BRG から提出された床の市松の色と深度を調べる。Decal fixture が指定する URP と Forward+ Renderer を選んだ回は、初期 Lit の床の位置228,916画素すべてが黒だった。成功回と失敗回の初期の実深度・法線 EXR はそれぞれ同一で、有効深度236,270画素。失敗回では同じ Material の Shader を Unlit にし、Lit に戻すと有効深度が7,356画素に減った。BRG が提出したコマンドの材質 ID は各状態とも期待する sidecar に一致した。先に標準 Game View だけが欠けた2026年11月18日の事例との因果関係は未確定。[初期の床の全画素](../../TestResults/DecalSwitchDesign/20261119-stages/05-brg-initial-floor.json)・[失敗した往復](../../TestResults/DecalBrgRebuild/20261118-185529-393-same-material-shader/shader-order.txt)

**仮説1**　初期 Lit の黒い床を APV L1 の無効化で説明できる。元の URP 資産の一時コピーを対照に使い、Light Probe System のみ Legacy と Probe Volumes L1 に変えた。両方で同じ Forward+ Renderer を確認し、実際のグローバルキーワードも切り替わった。PNG、HDR 色、実深度、法線の各3枚は両群で SHA-256 が一致。初期の床はどちらも赤114,459・緑114,457画素で、Lit に戻した色・深度差は0。Legacy で正常に描画できたので、APV が正常表示の必要条件という仮説は反証された。Legacy のテスト全体は画像採取後に180秒制限を超えて失敗（224.979秒）、APV は36.460秒で合格した。[3状態の観測](../../TestResults/DecalSwitchDesign/20261119-stages/05-brg-probe-images.json)・[Legacy の NUnit 結果](../../TestResults/DecalSwitchDesign/20261119-stages/05-brg-probe-Legacy.xml)・[APV の NUnit 結果](../../TestResults/DecalSwitchDesign/20261119-stages/05-brg-probe-ApvL1.xml)・[診断の再実行用差分](../../TestResults/DecalSwitchDesign/20261119-stages/05-brg-probe-experiment.patch)

**仮説2**　元の URP 資産を選ぶと黒い床が再現し、その一時コピーなら描画できる。両方のコピーでの測定後に、最初の失敗と同じ元資産を選ぶ回帰を、同じ Editor、同じシーン、同じ Material の Shader 往復で再実行した。元資産でも BRG の市松が描かれ、Shader を替えた時に228,916画素が変化し、元に戻した差は色・実深度とも0。元資産を使うだけで欠落するという予測は外れた。Renderer インスタンスの内部状態と床を初めに失った理由は未確定。次回は失敗時のカラーと深度が分かれた段階で、実際の URP 描画要求と Forward カラーパスを観測する。[元資産での試験](../../TestResults/DecalSwitchDesign/20261119-stages/05-brg-shader-source-return.xml)・[カメラ出力の照合](../../TestResults/DecalSwitchDesign/20261119-stages/05-brg-probe-hashes.json)

**仮説3**　原本の Decal fixture で、直前に `DecalMatrixTests.SameProjectorAndCamera_ReturnToTheSameFloorAndDecal` を実行すると、次の BRG の Lit で床が欠ける。復元した原本では最初のこの順序で初期・復帰 Lit の有効深度が各7,356画素（目印のみ）、中間 Unlit が236,270画素（床あり）となった。復帰差0でも赤・緑が各0のため不合格とした。18:55 の失敗で初期 Lit の床の深度が残った事例とは観測が異なる。同じ原本で直接 BRG を実行し、次に同じ行列試験 → BRG を再度実行した。どちらの BRG も初期・復帰 Lit で赤114,459・緑114,457画素を描き、復帰差0。行列試験が直前だったことだけでは再現しない。実際のコマンドと材質 ID は各段で取得できている。再発時の識別点は提出された実行時 Lit sidecar の各 Pass 有効値とローカルキーワード。元の Material の診断にはこの実行時の値は含まれない。[失敗時の3段](../../TestResults/DecalBrgRebuild/20261118-193600-034-same-material-shader/shader-order.txt)・[直接対照](../../TestResults/DecalSwitchDesign/20261119-stages/07-brg-direct-control.xml)・[同じ行列の対照](../../TestResults/DecalSwitchDesign/20261119-stages/07-matrix-before-brg.xml)・[行列直後の BRG](../../TestResults/DecalSwitchDesign/20261119-stages/07-brg-after-matrix.xml)

**仮説4**　床が消えた Lit と表示された Lit で、BRG が実行した描画パス、variant のキーワード、または深度状態が異なる。Frame Debugger 無効の対照と、同じ行列試験直後の有効時の Shader 往復を採取した。判定不能。今回は両方で床が表示され、保存済み失敗回には draw 単位の記録がなかった。成功時の初期・復帰 Lit はともに SubShader 0 の `DepthNormals`（Pass 4、LessEqual、ZWrite 有効）と `ForwardLit`（Pass 0、Equal、ZWrite 無効）を実行した。両パスで `DOTS_INSTANCING_ON`、ForwardLit では `_CLUSTER_LIGHT_LOOP` とローカルの `_ENVIRONMENTREFLECTIONS_OFF` も有効。各段で実イベントを選び直した後の全画素の色・深度は、選択前と一致した。この欠落の仮説検証は4件に達した。[実イベントと失敗・成功の比較](../../TestResults/DecalBrgDraw/20261119-0026-astra/RESULT.md)

### 2026-11-19 Forward+／BRG の追加調査（仮説5〜8）

同じ Material の Lit → Unlit → Lit の往復について、依頼により4件追加した。仮説5〜7は、Unity 6000.6.8f1／URP 17.6.0／DX12 が撮影した失敗2回（18:55、19:36 UTC）と成功1回（19:38 UTC）の全9状態を同じ測定法で再解析したもの。Projector は無効で、測定対象は受け側の床。元の失敗と画像は保持した。[18:55 の生データ](../../TestResults/DecalBrgRebuild/20261118-185529-393-same-material-shader)・[19:36 の生データ](../../TestResults/DecalBrgRebuild/20261118-193600-034-same-material-shader)・[成功対照](../../TestResults/DecalBrgRebuild/20261118-193803-328-same-material-shader)

**仮説5　失敗時は別カメラのスロットか異なる写像中心を参照している。反証（記録された範囲）。** 各状態でカメラ Component Entity ID と BRG が読み戻した packet の view ID を照合し、成功対照の同じ段と比較した。9/9で自カメラの slot 1、バイトオフセット 1,170,720。写像中心、視点、写像係数、3行の基底もログの表示精度で一致した。この測定は指定スロットの GPU バッファーを読み戻す。失敗 draw が実際にバインドしたバッファーと数値の下位ビットは未採取。[9状態のカメラと packet](../../TestResults/DecalBrgDraw/20261119-additional-four/05-camera-packet.json)

**仮説6　カリング結果から床のインスタンスが落ちるか、可視インデックスの順序が変わる。反証（提出時）。** バックエンド世代ごとにカリング後の描画コマンドを成功対照と照合した。9/9で sequence 1、1コマンド、batch 2、mesh 1、可視範囲 0+2、インデックス順は 1,0。登録メッシュも全件 Plane の submesh 0。19:36 の失敗では、この同じ提出内容で Unlit の床だけが描けた。GPU が読み出したインスタンスデータ本体は当時の採取対象外。[提出されたコマンドと登録](../../TestResults/DecalBrgDraw/20261119-additional-four/06-visible-instances.json)

**仮説7　失敗時にも暗い市松があり、色の閾値または PNG への変換で消える。反証。** 成功時の線形 EXR の赤・緑から床228,916画素の座標を固定し、失敗時の浮動小数点 RGB を同じ位置のまま各フレームの背景色と比較した。18:55 の初期 Lit は、床の全画素が背景と完全一致し、同じ全画素に有効な実深度があった。19:36 の復帰 Lit は228,914画素が背景と完全一致し、残り2画素のみ有効深度。いずれも床領域内の非有限 RGB は0。成功時は初期・復帰とも背景との一致が0画素で、赤114,459／緑114,457画素。深度は診断画像の G チャンネル（reversed Z、閾値 1e-7）を用いた。2種類の失敗の違いは HDR と実深度の段階ですでに存在する。[チャンネル別の全画素測定](../../TestResults/DecalBrgDraw/20261119-additional-four/07-linear-rgb.json)・[再測定スクリプト](../../TestResults/DecalBrgDraw/20261119-additional-four/compare_linear.py)

**仮説8　Depth Priming を Forced にすると、Lit のカラーがプリパス深度との Equal テストに落ち、床が消える。反証（Forced 単独条件）。** 既存 Editor で一時コピーの Forward+ Renderer を Forced → Disabled → Forced とし、各条件で同じ Material の Lit → Unlit → Lit を実行した。最初の部分試行は、実描画前に URP が Renderer を置き換えたため検査で停止。比較に使った本試行では対象カメラの45回のコールバックで同じ Renderer を確認した。Frame Debugger の実イベントでは、復帰 Lit の ForwardLit が Equal／ZWrite 無効 → LessEqual／ZWrite 有効 → Equal／ZWrite 無効と切り替わった。DepthNormals は3条件とも LessEqual／ZWrite 有効。床の深度は9状態すべて228,916画素、画面全体の有効深度は236,270画素。対応する Shader の段で HDR と深度のハッシュも3条件間で一致した。Forced のみで常に消えるという予測は外れたが、欠落した過去のフレームでどの draw が深度を書いたかは未確定。[実パスと全画素の比較](../../TestResults/DecalBrgDraw/20261119-0108-priming/comparison.json)・[完走した試験](../../TestResults/DecalBrgDraw/20261119-0108-priming/run2.xml)・[部分試行](../../TestResults/DecalBrgDraw/20261119-0108-priming/first-partial.xml)

一時コピーで得た3群同士の比較と、過去の元資産との比較には差がある。元資産の成功回に対して、一時コピーの復帰 Lit は深度 EXR が一致し、床の色は228,916画素中228,883画素で異なった（RGB の最大絶対差 0.187988）。いずれも床の市松は見えており、コピーと履歴の間には Depth Priming 以外の条件差があり得る。色差の原因と過去の消失との関係は未確定。[元資産との色差](../../TestResults/DecalBrgDraw/20261119-0108-priming/clone-vs-historical-color.json)・[調査区間の Console](../../TestResults/DecalBrgDraw/20261119-0108-priming/console.json)

診断終了後は試験コード、QualitySettings、元 Renderer、Decal シーンの SHA-256 が開始時と一致し、復元コンパイルも成功した。未保存シーンは0件。並行作業を含む終了時に、開いていた2シーンの列挙順が入れ替わっていた。アクティブシーンは開始時と同じ。別撮影処理の例外を含む Editor ログは実行区間ごと保存した。[復元照合](../../TestResults/DecalBrgDraw/20261119-0108-priming/restoration.json)・[実行ログ](../../TestResults/DecalBrgDraw/20261119-0108-priming/console-slice.log)

### 2026-11-19 元パイプラインでの実イベント採取（追加実験1）

- **症状**。通常の Forward+／BRG 回帰の01:58 UTCの実行で、初期 Lit の床は深度だけを出し、中間 Unlit と復帰 Lit では色・深度とも欠けた。比較対象は Projector を無効にした床。
- **仮説**。Frame Debugger を構えた描画でも元の URP 資産であれば欠落を観測できる。前回の恒久診断は一時コピーの Renderer で動かすため、元資産とコピーの違いを含んでいた。
- **変更条件**。Unity 6000.6.8f1／URP 17.6.0／DX12。最初に元の URP 資産・Forward+ Renderer を使ったまま Frame Debugger を有効にし、同じ Material の Lit → Unlit → Lit を実行した。直後に同じ元資産で Frame Debugger 無効の通常回帰を1回実行した。各段で HDR、実深度、法線および BRG のカメラ情報を比較した。
- **判定**。未再現。どちらも全3段で床228,914画素に市松と深度があり、3段の HDR、実深度、法線の9ファイルは条件間で SHA-256 が一致した。元資産の診断では Lit の `DepthNormals` は LessEqual／ZWrite 1、`ForwardLit` は Equal／ZWrite 0。個別イベント選択後の完全描画は診断の最初の画像と一致した。欠落回の実イベントは引き続き未取得。
- **証跡**。[診断 XML](../../TestResults/DecalBrgDraw/20261119-original-pipeline/SurfaceChecker_BrgRecordsOriginalPipelineDrawEvents.xml)・[通常回帰 XML](../../TestResults/DecalBrgDraw/20261119-original-pipeline/SurfaceChecker_BrgReturnsToSameImageAfterShaderChange.xml)・[条件間の画像ハッシュ](../../TestResults/DecalBrgDraw/20261119-original-pipeline/image-comparison.json)・[復帰 Lit の実イベント](../../TestResults/DecalBrgRebuild/20261119-022539-589-original-pipeline-draw-events/returned-event.txt)
- **復元と残件**。品質設定、元 Renderer、シーン資産の SHA-256 は開始時と一致。元のシーン構成と選択を保持した。次に再現した際の診断入口として、元資産の専用試験を残した。[Editor 終了時の状態](../../TestResults/DecalBrgDraw/20261119-original-pipeline/editor-after.json)・[Console](../../TestResults/DecalBrgDraw/20261119-original-pipeline/console-slice.log)

### 2026-11-19 元 Material のパスコンパイル状態の照合（追加実験2）

- **仮説と判定条件**。01:58 UTC の失敗では、元 Lit Material の `ScenePickingPass` がコンパイル済みを返さず、直後の成功ではコンパイル済みを返した。この値が失敗条件であれば、保存済みの別の初期 Lit の失敗でも同じ値になるはず。
- **判定**。反証。保存済みの初期 Lit 7回（失敗3回、成功4回）を照合した。古い2回の失敗では `ScenePickingPass` がコンパイル済みを返しており、同じ `ForwardLit`・`DepthNormals`・`ScenePickingPass` の値の組で成功した回もあった。この記録は元 Material の状態で、BRG が実行した sidecar の variant は未観測。[色・深度と元 Material のパス状態](../../TestResults/DecalBrgDraw/20261119-original-pipeline/source-pass-control.json)

### 2026-11-19 元の通常 Game View で3シーンを切り替えた確認

Projector を切った BRG の床試験とは別に、表示機能を使う `Decal_ProjectedChecker → Texture_FloorUvAtHighViewScale → Decal_CheckerFootprint` の順を通常の Editor で実行した。最初の採取で標準・対数・CPU の床は108,674／108,408／108,174画素、青い投影は142,817／143,373／143,317画素。GPU の深度は D24S8。欠落は未再現で、同一フレームの欠落診断は発動しなかった。品質設定・例示シーンの SHA-256、シーン構成、選択、Scene View は実行前後で一致した。[通常 Game View](../../Logs/ExampleComparison/Decal_CheckerFootprint/Capture-20261119-024721/game-view.png)・[採点結果](../../TestResults/DecalRendererSwitch/20261119-024722-036-2e18ebfe870c4193b1858be5d784a83a/results.json)

### 2026-12-15 PaintSplat（URP 17.7.0 / 6000.7.0f1）部分欠落の根本原因特定と製品修正

- **症状**。`convdecal / PaintSplat`（Unity 6000.7.0f1 / URP 17.7.0 / D3D12）の対数撮影において、先行12シーン後および `BlobShadow → PaintSplat` 順では左右端の青いデカール 2 個が欠落（対 `formalStandard` = 6,012 画素差）、`BlobShadow` 抜きの先行11シーン（`Decals.unity` 含む）では 3 個が欠落（10,409 画素差）、単独実行では 6 個全表示（3 画素差）となった。
- **仮説**。先行シーンの描画により作成された `DecalRendererFeature.sharedDecalEntityManager` が、`PaintSplat` の `Renderer` 切替・`Dispose()` 時に既存 `DecalProjector.decalEntity` をリセットせず、新マネージャの `Get()` (`FindObjectsByType<DecalProjector>` 順) で再登録する際、古い `{index, version}` が新マネージャの先頭登録エンティティと偶然一致して `IsValid == true` と誤判定され、一部の `DecalProjector` が登録スキップされる。
- **変更条件と診断結果**。`f670paintdiag2`（Unity 6000.7.0f1 / 署名済み Core）にて `blob-before`、`blob-no-capture`（BlobShadow 撮影なし）、`blob-feature-off`（BlobShadow の `DecalRendererFeature` 無効）の 3 条件を比較し、`SharedDecalEntityManager` と全 `DecalProjector` の `{index, version}` を記録した。
- **判定**。**支持（100% 実測確定）**。
  - `blob-before`: `BlobShadow` で `mgrHash=-1599592848 (refCount=1)` が生成された後、`PaintSplat` 描画時（`end-camera`）に `mgrHash=-614600832` へ再生成され、既存投影体の旧 `decalEntity`（`{1,1}`, `{2,1}`）が新マネージャと衝突して `Decal Projector` と `Decal Projector (2)` が登録スキップされ 4/6 個のみ登録（正式不合格 PNG と SHA-256 `bf22bca2...` 完全一致、6,012 画素差）。
  - `blob-no-capture` / `blob-feature-off`: 新規マネージャで 6/6 個登録され、対 `formalStandard` = 3 画素差（単独実行と同一 SHA-256 `1e5fc81c...`）。
- **製品修正と検証**。
  - `Assets/Omni/Core/Runtime/Render/OmniDecalEntityGuard.cs` を新設し、`RadialGlobalRenderSystem`（`OnBeginContextRendering` / `OnBeginCameraRendering`）から URP `SharedDecalEntityManager` の世代変化を監視して旧 `decalEntity` 事前リセットおよび未登録投影体の再登録を実施。（2026-12-24 に、URP の内部を読まない形へ作り直した。今の形は [計画書の 7.4 節と 7.6 節](../Plans/0.1.0/CoreReflectionRemoval.md)）
  - あわせて Omni 全体のデカール監査で検出した 5 件の独立不具合（遠距離 `DecalProjector` の対数 Far カリング、正投影・鏡映カメラガード、`ScreenSpace/GBuffer Decal` の物理空間深度法線再構築、Mesh Decal の画素対数深度 `SV_Depth`、VFX Decal の非 Reversed-Z / `VFXSampleDepth` / Forward 検出 / 診断マスク、`RadialGlobalLit` / `RadialTerrainGrass` の `_WRITE_RENDERING_LAYERS` および `DepthNormals` 物理法線・OCT エンコード）を修正。
  - Unity 6000.6.12f1 EditMode 回帰テスト（`editmode-612-v3`: `DecalComprehensiveRegressionTests` / `OmniDecalFragmentPortTests` / `DecalMixedStateTests` / `RadialVfxShaderPatcherTests`）で 33/33 件合格。
  - Unity 6000.7.0f1 隔離検証（`f670decalfix4`）にて、`blob-before`（`convert` / `repeat` / `restore` / `reenter`）、`without-blob`、`alone` のすべてで 6/6 個全表示を回復（対数 4 条件すべて対 `formalStandard` 3 画素差・SHA-256 `1e5fc81c...`、復元 0 画素差）。
  - **残件**: 新発見デカール 4 条件の実 GPU 描画比較（`f670decalfix5 --phase suite`）は、ホスト上の `F:\OmniAcceptanceHost\AcceptedBackgroundOps\BackgroundOps.exe` 不在によりブロック・未実行。
- **証跡**。[f670paintdiag2 比較](../../TestResults/FantasyAcceptance-612-670/formal-signed/runs/f670paintdiag2/paint-splat-scene-order-comparison.json) · [editmode-612-v3 結果](../../TestResults/DecalComprehensive/editmode-612-v3/summary.json) · [f670decalfix4 PaintSplat 検証](../../TestResults/FantasyAcceptance-612-670/formal-signed/runs/f670decalfix4/paint-splat-fix-summary.json)

### 20261221-011305-052・実験1・PaintSplat の投影用 Shader Graph

- 症状。Unity 6000.6.12f1、URP 17.6.0、D3D12、通常 Renderer、Main Camera、Lit → PaintSplat の順。標準 → D24 → D32 の順に設定を複製して撮影。6個の投影器があり、標準画像の青い塗料が H2 D32 では消失した。D24 と D32 で PaintSplat_Graph が未変換。
- 仮説。撮影時にパッケージ外の投影用 Graph を標準のまま使い、H2 の深度を誤って解釈した。
- 変更条件。PaintSplat_Graph だけを正規変換器で解決して複製材質に割り当てる。撮影順とカメラを維持。標準で青い画素（B > R + 30 かつ G > R + 20）のうち両形式で回復する割合と投影位置を調べる。改善がなければ反証、変換不能なら判定不能とする。
- 基準証跡。TestResults/H2Samples/20261221-011305-052/PaintSplat/matched と TestResults/D32Lab/dxSamples3.log。
- 判定。支持。変換前は標準の青 85,603 画素のうち同位置が青だったのは D24 が 6,717、D32 が 0。正規変換器で複製材質を切り替えると両者とも青は 85,603 画素、同位置は 85,602 画素。ΔE00 が 5 以上の差は各 2 画素。床の実深度自体を原因とする判定はしていない。
- 再測定。TestResults/H2Samples/20261221-012442-987/PaintSplat/matched、TestResults/D32Lab/dxSamples4.log。原本のマテリアルやシーンを保存せず、生成した Graph を使う処理を撮影ランナーに残した。今回の欠落はここで調査終了。

### 2026-12-25 VFX Graph のデカールが対数カメラで見えない（実験1〜3、解決）

- **症状**。`Assets/Developer/Verification/Core/Generated/VFX/VFX_LitDecal.vfx` を、標準カメラと対数カメラで撮った。リポジトリの外の複製（Core と URP の Renderer だけ）、D3D12、時刻は固定。標準は 4,249 画素、対数は 0 画素。撮り直しても毎回同じ。Unity 6000.6.12f1／URP 17.6.0 と 6000.7.1f1／URP 17.7.0 の両方で起きる。
- **仮説1**。描き方（DBuffer か画面空間か）で変わる。どちらかで見えれば支持。**反証**。どちらも 0 画素。
- **仮説2**。受け面の位置の戻し方が違う。位置を固定した時に見えれば支持。**反証**。固定しても 0 画素。
- **仮説3**。H2 の深度配分では、体積の背面の深度を受け面と比べられず、`ZTest Greater` で捨てられる。古い配分に戻すか、背面を far 面へ固定すると見えれば支持。**支持**。古い配分で 3,888 画素、far 面へ固定すると H2 のまま 4,249 画素。
- **原因**。far 面へ固定する処理は `OmniVfxTransformPositionVFXToClip` だけにあった。VFX Graph の六面体の出力が使う `OmniVfxTransformPositionWorldToClip` にはなかった。
- **修正**。`RadialVfxInject.hlsl` の処理を `OmniVfxDecalVolumeToFarPlane` にまとめ、両方から呼ぶ。両方の入口を調べる試験 `Decal_体積の頂点をfar面へ固定する` を足した。
- **確認**。両方の版で、対数の画素数が標準と一致した（DBuffer 4,249、画面空間 4,220）。`RadialVfxPhysicalLightingContractTests` は 14 件合格。ほかの VFX 11 個は、6000.7 では色も深度も全画素で直す前と同じ。6000.6 では、標準カメラでも撮るたびに変わる重ねた板の色だけが違う。
- **復元と残件**。実験の変更は複製だけで行った。原点から約 640 万 m 離れたデカールは、直した後も 0 画素。標準カメラのその場所の絵は撮っておらず、原因は未確認。検証用の場面（VFX-012）、Player、配布物では、直した後の確認をしていない。
- **ほかの欠落との関係**。`DecalProjector` の欠落と、2026-11 の床の欠落は、この原因では説明できない。
- **証跡**。撮影と記録は `D:\CodexTemp\omni-reflection-survey\vfx` の `hook66`・`hook67`（`decal.txt`、`real-only`、`real-only-before`）。一時フォルダーなので、主な値は上に写した。
