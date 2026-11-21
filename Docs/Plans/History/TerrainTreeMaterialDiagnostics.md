# Terrain の木の Material 診断

状態: 修正候補を限定検証中。Terrain の複数 mesh LOD を保持する候補は EditMode の対象２件で成功し、通常 Pass の独立検査を加えた候補は実描画の距離切替にも成功した。下記の回帰と一般化は未了。

6.6.8 の全29サンプル先行変換で Fantasy が失敗した理由を[受領記録96](../../../TestResults/SampleProjects/20261106-fantasy-loader-failure-96/audit.json)で確認した。`Loader.unity` は記録上 Camera・Renderer が０で、切替対象の Camera・Material・VFX がないという事前検証エラーが、変換・再変換・再入の３工程に記録された。復元は Completed、入力元は不変だった。この Scene の実行時ロード先や動的生成物は未検証であり、単に空 Scene として除外したり受入済みにしたりせず、実際の遷移と対象を確認する。これは過去の Core `3aaa7f…` の結果で、現行候補での再現は未確認。

入力元6.6.8の静的追跡では、Loader Scene のコンポーネント GUID `469508434b803884f86a5989866fa0e7` は `RuntimeLoader.cs` に対応する。スクリプトは Editor ではパネルのフェードのみを開始して終了し、Player では Build Settings の index 1 以降の Scene を順番に Additive ロードする。一方、入力元の Build Settings は VFXTestScene、Demo、SampleScene の順で、Loader Scene 自体は含まれない。この構成で Loader が実際に起動する経路はまだ確認できない。受入では Build Settings の変更前後と起動 Scene、Additive でロードされる全 Scene、および復元を確認し、Renderer 不在という理由だけで Loader の実行時挙動を合格にしない。

共有 `_maintenance/run_conversion.py` の現行コードには、この Loader のGUID、Overlay、対象なし、事前検証・復元、Camera／Renderer／Material不在を確認して変換工程を評価する専用分岐が既にあり、`test_native_profiles.py` に負例を含む単体テストもある。これは別作業の既存実装であり、ここでは変更・実行していない。過去の先行受領記録にはその後の分岐を適用できないため、現行ランナーとCoreでの受入、およびPlayerの起動・Scene遷移は別途必要である。

木３本の４条件画像で使った Core `3807bf…` と現行 source の描画関連７ファイルを[照合83](../../../TestResults/SampleProjects/20261106-tree-candidate-source-audit-83/audit.json)したところ、投影・深度等６ファイルは一致したが `RadialLodGroupPresentation.cs` は異なる。差分には Terrain の生成 LOD 登録と評価の変更が含まれる。比較は７ファイルに限られ、生成 Shader や環境の一致は調べていない。したがって以前の４条件画像は現行 source 全体の受入証拠にはできず、現行候補で再撮影が必要である。

[差分95](../../../TestResults/SampleProjects/20261106-lod-source-diff-95/lod.diff)は撮影時パッケージのSHAを照合して保存した。通常のLODレコードの評価本体は `ApplyRecord` に移され、生成LODの別登録と `Refresh`／`ClearAll` の扱いが追加・変更されている。これは静的な差分であり、撮影Sceneで生成LODが存在したか、状態遷移を含む実行結果が同等かは示さない。現行候補の画像・巨大座標・複数Cameraを再検証する必要がある。

一方、下記の実 TerrainLayer 試験51に使った Core `57942d…` では、同じ７ファイルすべてが現行 source と一致することを[照合84](../../../TestResults/SampleProjects/20261106-terrain-candidate-source-audit-84/audit.json)した。試験51では Terrain の木を含む対数近距離と巨大座標の画像が一致したが、同じ試験で地面の明るさの差は残る。限定されたファイルの一致は全 Core・生成 Shader・Player の一致を示さない。

同じ候補アーカイブ全体の[パス照合86](../../../TestResults/SampleProjects/20261106-terrain-package-source-audit-86/audit.json)では1,953ファイル中1,920が同じパス・内容で一致した。21ファイルは内容が異なり、12ファイルは同じ Core パスにない。同じパスにあるアーカイブ内 Runtime ファイルはすべて一致した。未発見12件には配布時の metadata と版別フォルダーへ移した６件が含まれ、[移動先との照合](../../../TestResults/SampleProjects/20261106-terrain-package-source-audit-86/moved-files.json)では５件が一致し、固定機能変換器本体は変更済み。source 側に新規追加されたファイルや生成物はこの照合の対象外であり、現行 Core の再撮影・受入の代わりにはならない。

- [修正前後の LOD 比較](../../../TestResults/SampleProjects/20261106-terrain-lod-current-42-result/comparison.json): 修正前は複数 LOD を拒否し、候補は２件合格。LOD 子のオフセットによる木の距離判定も対象。
- [最初の実描画](../../../TestResults/SampleProjects/20261106-terrain-lod-gpu-43-result/comparison.json): 標準の木あり／距離外の差は 5,747 画素。対数では０画素。変換時の植生 Material 準備が、既に対数へ切り替わった Shader の再生成を拒否した。
- [既存 Material を認める修正後の実描画](../../../TestResults/SampleProjects/20261106-terrain-binder-gpu-44-result/comparison.json): 標準は合格、対数は再び０画素。植生準備は `ShaderUtil.ShaderHasError` が true として既存 Shader を拒否した。両実行で専用コピーの全入力は復元された。

同じ実行のログには `CustomTree` の DOTS instancing 用コンパイルで定数バッファ宣言が重複したエラーがある。Scene BRG はこの木を DirectDraw に振り分けている。[診断46](../../../TestResults/SampleProjects/20261106-terrain-pass-diagnostics-46-result/results/speedtree/terrain-pass-after-switch.json)では実際の Material の DOTS キーワードは無効で、記録済み Error はこの宣言重複１種類だった。[診断47](../../../TestResults/SampleProjects/20261106-terrain-clone-diagnostics-47-result/results/speedtree/terrain-clone-diagnostics.json)では、元と内容ハッシュが同じ別の Shader Graph を取り込み、同じ Material キーワードで URP の10 Pass を同期コンパイルした。別資産の Error は前後とも０、元 Shader の Error は消去されず保持された。専用コピーの全入力は復元済み。これは確認した Shader とキーワードの結果であり、他の Shader や設定の無条件の正常性は示さない。

現在の候補は、既存の対数 Material に蓄積された Shader エラーがある場合、Shader Graph に限り同一内容の一時コピーの通常 URP Pass を検証する。元とコピーの診断は消去せず、検証不能・エラー・一時資産の削除失敗では停止する。[実描画48](../../../TestResults/SampleProjects/20261106-terrain-pass-gpu-48-result/comparison.json)では、Terrain の木ありと距離外の差は標準近距離 5,747、対数近距離 4,547、共通巨大座標 4,547 画素。距離を戻した画像はいずれも閾値超の差０で、対数近距離と巨大座標は RGBA 全画素一致した。影は設定上有効だが、この試験は影だけを除く対照を撮影していないため影の実描画の合格には数えない。２つの PlayMode テストは合格し、入力は復元された。通常 Pass の実エラーを拒否する負例、LOD 遷移、影のみの比較、Player と配布受入は未了。

[影対照50](../../VerificationArtifacts/TerrainTree/20261106-shadow-control-50/README.md)では木のあり／なしと影のあり／なしの差の差を測り、標準近距離 2,477、対数近距離と共通巨大座標が各1,415画素で木に依存する影の寄与を観測した。影を戻した画像は閾値超の差０で、入力を復元した。ただしこの fixture は TerrainLayer 未設定で、標準ではチェック柄、対数では暗い単色になり、標準対対数の RGB差 > 16 は69,689画素。別プロセス間の風時刻差もある。未設定時の標準代替表示と実 TerrainLayer を設定した地形を切り分けるまで Terrain 表面の表示は合格としない。通常 Pass の負例、LOD遷移、Player も未了。

[実 TerrainLayer 51](../../VerificationArtifacts/TerrainTree/20261106-authored-layer-51/README.md)は Fantasy Kingdom の草地レイヤーと重み１を使用し、木・影の存在と距離変更からの復帰は確認できた。標準と対数の地面の明るさは依然異なり、RGB差 > 16 は木あり18,192画素、木なし18,227画素、最大差32 / 255。標準と対数は別プロセスなので風時刻や露出条件の影響を排除していない。対数近距離と巨大座標はRGBA全画素一致。次は同一プロセス・同時刻・同一 TerrainLayer と照明で、Material、ライト、影、霧と生成 Shader の値を記録し、原因候補を区別してから修正する。画像補正で差を隠さない。

[同一プロセスの地面対照52](../../../TestResults/SampleProjects/20261106-terrain-same-process-52-result/ground-observation.json)では、木を非表示にした近距離画像で RGB 差 > 16 は18,227画素、最大差32、100mではそれぞれ０画素、14だった。両画像の記録上のカメラ位置と時刻は一致し、Height Fog・Cubemap Fog・SSAOは有効、入力は復元された。両 Fog の Shader も標準版と対数版で異なり、Terrain Shader だけの差ではない。さらに Terrain Material と Shader が記録されておらず、実際に意図した描画経路を通った証拠としては不十分である。地面が暗くなる原因の確定には使わない。

[画像の空間再解析78](../../../TestResults/SampleProjects/20261106-terrain-ground-spatial-78/analysis.json)では、この18,227画素は画面座標 x=122〜838、y=345〜466 に集中し、全画素で対数側の赤と緑が標準側より小さい。100mでは閾値超は０画素だった。閾値を超えた画素のみの集計であり、差の原因や Terrain の直接表示範囲を示すものではない。53 の対象あり／なし対照と Shader 記録が引き続き必要である。

[描画状態の照合85](../../../TestResults/SampleProjects/20261106-terrain-render-state-audit-85/audit.json)では、記録された値のうち Material と条件名を除く差は Renderer Feature と影行列だった。影行列の要素差は最大約 `1.8e-7`、両 Fog は有効だが Shader 資産パスが異なる。未記録の Terrain Material や GPU variant は比較できず、この値だけで差の原因は決められない。

次の[観測用 fixture 53](../../../TestResults/SampleProjects/20261106-terrain-ground-observation-53/purpose.json)では Terrain Material・Shader・Camera 状態を記録し、標準と対数で異なる Shader を選択したことを検査する。未コンパイル・未実行であり、Terrain の表示範囲を確認する対照も必要である。以前の `-batchmode` と `CREATE_NO_WINDOW` を併用した Unity 起動でフォーカス移動が報告されたため、非干渉の起動を確認するまでこの fixture は登録しない。

[起動方式の予備確認](../../../TestResults/SharedStagedVerification/20261106-unity-hidden-startup/observation.json)では、対象 Unity.exe は Windows の GUI サブシステムであり、`CREATE_NO_WINDOW` は GUI アプリには適用されない。別の GUI プロセスが `AllocConsole` する小規模な対照では、`STARTF_USESHOWWINDOW` と `SW_HIDE` を指定するとコンソールは非表示で、416回の標本観測中に前面の変化はなかった。これは Unity の実行結果でも、標本間に瞬間的な切替がなかった証明でもない。Unity 本体と実描画での非干渉は未確認であり、BGO A/cli は `mayActivateWindow=true` を拒否するので、確認できないまま false と申告して実行しない。

[Unity 本体のバージョン表示56](../../../TestResults/SharedStagedVerification/20261106-unity-version-hidden-56.json)は `SW_HIDE` を指定して `-version` を実行し、`6000.6.6f1`・終了コード０・50標本中の前面変化０を記録した。Editor を開始しない軽量な起動なので、プロジェクト読み込み・コンパイル・GPU 実描画時の非干渉の証拠にはならない。

fixture 53 の専用起動コードに `SW_HIDE` と、起動前から前面ウィンドウの所有 PID を標本観測する処理を追加した。対象 Unity の PID の前面化を検出した場合はそのプロセスだけを停止して後続を中断する。タイトルや入力内容は収集せず、他のプロセスを操作しない。前面変化の短い瞬間や子孫プロセスを見逃す可能性がある。[前面監視を付けたバージョン表示57](../../../TestResults/SampleProjects/20261106-unity-focus-guard-version-57.json)は正常終了し前面変化０だったが、変更後の fixture の Editor 初期化・実描画は未実行。起動条件の確認が済むまで BGO の spec は `mayActivateWindow=true` のままとし、登録しない。

別の原因候補として、URP 17.6 の TerrainLit は normal map を使わない分岐と per-pixel normal 分岐で、ピクセル位置から視線方向を正規化している。生成側の `HlslTerrainFamilyRewrite` はこの２箇所を頂点で計算・正規化した方向の補間へ置き換える。補間結果は一般に正規化済みにならず、物理位置から求めた方向とも一致しない。[隔離した生成物の候補54](../../../TestResults/SampleProjects/20261106-terrain-view-direction-control-54/comparison.json)は、この２箇所だけを既存の `OmniRadialReconstructLogicalViewDirection` に変更した未コンパイルのコピーである。人工的な三角形の数値例では方向差約5.73度、補間ベクトルの長さ約0.665だったが、実 Scene の形状・Shader variant による実測ではない。今回の地面差の原因と断定せず、意図した Material と Shader が使われた証拠、直接変更前後の画像、および霧など別要因の切り分けが必要である。

保存された Scene の Terrain は `m_DrawInstanced: 0` で、使用した草地 TerrainLayer には normal map が設定されている。実際の GPU keyword は未観測だが、通常の `_NORMALMAP` 分岐が選ばれる場合、候補54はその分岐を変更しない。URP 自体もこの分岐では頂点方向を補間するため、画素ごとの物理方向へ変更すれば標準と必ず一致するとは言えない。[候補55](../../../TestResults/SampleProjects/20261106-terrain-normalmap-view-control-55/comparison.json)には、その分岐だけを変えるコピーと３分岐を変えるコピーを分けて用意した。どちらも未実行であり、原因確定や合格には数えない。fixture 53には TerrainLayer の normal map、Material keyword、instancing の記録を追加したが、実 GPU variant の確認は別途必要である。

fixture 53 には、標準・対数それぞれの Terrain heightmap あり／なしの画像と、その画素差を記録する対照を追加した。背景だけを比較して合格にしないため、両経路で100画素を超える変化を要求し、終了時に元の表示状態を復元する。画素差には Terrain が影や SSAO に及ぼす影響も含まれるため、この数だけで直接見えている Terrain の画素を同定したとは扱わない。Unity では未コンパイル・未実行。

`drawHeightmap` 対照を含む fixture 53 は、過去の Unity 実行が残した参照を用いた [単独 C# コンパイル58](../../../TestResults/SampleProjects/20261106-terrain-observation-csharp-58-result/result.json)で成功した。Unity による import・実行は未確認のままである。

fixture 53 の標準 Shader 探索は一部の生成パスを汎用 Lit へ戻すため、単に標準側と対数側の Shader が異なることだけでは Terrain の正しい比較を保証できない。標準側は URP の `Terrain/TerrainLit.shader`、対数側はその `Assets/Radial/Packages/` の生成物であることを撮影前に要求する検査を追加し、[単独 C# コンパイル79](../../../TestResults/SampleProjects/20261106-terrain-observation-csharp-79/result.json)に成功した。実際にその資産が選ばれること、Unity 上の import・検査・描画は未実行である。

同じ fixture の近距離に、Height Fog と Cubemap Fog をそれぞれ一時的に切り替えた標準／対数の対照を追加した。各条件で影を有効に保ち、霧を戻した画像が元の画像と RGB 差２以内に戻ることを要求する。通常の撮影では両方の霧を有効に維持する。変更後の[単独 C# コンパイル80](../../../TestResults/SampleProjects/20261106-terrain-observation-csharp-80/result.json)は成功したが、切替・復帰・画像比較は Unity では未実行であり、霧の影響を確定したものではない。
