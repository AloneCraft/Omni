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
