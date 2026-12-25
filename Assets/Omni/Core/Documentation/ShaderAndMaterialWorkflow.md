# ShaderとMaterialの運用

## 標準／対数の統合切替

Omni Manager 上部で「対象」と「使いたい描画方式」を選び、「変更内容を確認」を押します。確認画面には対象のマテリアル、カメラの変更、プロジェクト共通の描画設定が表示されます。共有マテリアルと共有描画設定は、それらを使うほかのシーンにも影響します。「戻る」で元のタブへ戻り、「対数レンダリングを適用」で次の処理を一続きで行います。

「シェーダー」タブの「描画効果」では、モーションベクトルと SSAO の自動設定の予定を確認できます。個別に導入・復元する場合は「手動で変更」を開きます。「ベイク最適化」は任意の性能最適化です。「Scene BRG」で準備完了と表示されていれば追加の操作は不要です。「観察カメラを置く」はタブ共通の操作です。

1. Camera、Renderer、Terrain、Decal、VFXとMaterialを解析する
2. 必要な独自Shaderだけを生成し、VFXの対数用の写しを用意する
3. 生成物のコンパイルと対数描画契約を再検証する
4. 全対象の準備完了後にRadialCameraを追加・有効化し、Materialへ対数Shaderを適用する
5. Camera、Material、VFX、復元台帳を事後確認して完了状態を更新する

RadialCameraを追加・有効化する対象はロード済みSceneのCameraです。Project範囲の切替でも、Materialを切り替えた後にロード済みSceneのCameraへ同じ追加・有効化を行います（標準へ戻すときは無効化。手動で付けたComponentは削除しません。自動で付けた分は下記のとおり外れます）。Materialが全て対数でもCameraのRadialCameraが無効または未追加なら「対数レンダリング」は選択済みと見なされず、選ぶと追加・有効化が走ります。観察Rig（`RadialObserverRig`）の枠Cameraと、保存されない隠しCamera（Scene Viewの隠しアンカー等）は対象外です。観察CameraへRadialCameraを付けると、そのCamera自身がワープ中心になって観察が成立しないためです。

切替が完了すると、選んだ描画方式を`ProjectSettings/Omni/RenderingMode.json`に記録します（対象範囲によらず、対数なら`Logarithmic`、標準なら`Standard`）。Cameraへ付けたRadialCameraはSceneの変更なので、保存しないまま開き直す、別のSceneを開く、Player Buildする、のいずれでも失われます。そのため対数が記録されている間は、Sceneを開いたとき、Domain Reloadの後、Playを終えて編集に戻ったとき（`OmniRenderingModeAutoApply`）と、Playの開始時とPlayer Build時（`OmniRenderingModeSceneProcessor`）に、対象Cameraへ自動でRadialCameraを付けて有効にします。対象Cameraの規則は上と同じです。ただし付けるのは、そのSceneのMaterialが対数のときだけです（`OmniCameraScanner.IsSceneMaterialsRadial`。対数のMaterial、描画準備ができたVFX出力、または変換済みの実行時水面バインディングがあり、対数へ変換できるのに標準のままのMaterialが無いこと）。標準のMaterialのSceneへ付けると、LogicalTransform配下の標準Materialが安全側で非表示になり、Sceneを標準では見られなくなるためです。標準のSceneは標準のまま表示し、Scene ViewのOverlayがOmni Managerの「プロジェクト全体」の「対数レンダリング」へ案内します。Materialが標準になったSceneからは、以前に自動で付けた分を外します。自動で付けるときはUndoへ記録せず、Sceneを未保存にもしません。開くたびに保存を求めないためと、未保存のSceneがあるとテストが始まらないためです。自動で付けたRadialCameraには`DontSaveInEditor`を付けるので、Sceneを保存してもファイルへ書き出しません。保存済みで無効だったRadialCameraを自動で有効にした分は、保存の間だけ無効へ戻し（`sceneSaving`）、保存後に有効へ戻します（`sceneSaved`。記録は`SessionState`）。`DontSaveInEditor`のComponentはPlay用のSceneへ引き継がれないため、Playが始まった直後（`EnteredPlayMode`）、Play中にロードしたScene、`DontDestroyOnLoad`のSceneにも付け直します。PlayとBuildでは毎回付け直すので、保存しなくても対数で表示されます。Build時はBuild用のSceneの写しだけを変え、元のSceneファイルは変えません。標準が記録されているとき、または記録が無いときは、自動で付けた分だけを外し、自動で有効にした分は保存済みの無効へ戻します。保存済みのRadialCameraには触れません（RadialCameraを有効にして保存したデモSceneを壊さないためです）。Project範囲の切替は`Assets`配下の書換可能なMaterialをすべて対数にするので、対数を記録したあとは、開いていなかったSceneも開けば対数で表示されます。Scene範囲で切り替えた場合は、ほかのSceneのMaterialは標準のままです。テスト実行中は自動付与と記録の書き換えを止めます（開発用の`OmniRenderingModeTestRunGuard`）。記録はManager上部の「RadialCameraを自動で付ける（開いたScene・Play・Build）」で確認・変更できます。オフにしても付いているRadialCameraは外しません（外すのは「標準レンダリング」です）。

切替対象には非アクティブオブジェクトを含みます。Preview Scene、Prefab Stage、Editor専用一時オブジェクトは含みません。対象Scene名と件数はManager上部とMaterialタブに表示されます。Materialアセットを書き換える方式のため、同じMaterialを共有する未ロードSceneやPrefabにもShader変更が及ぶ場合があります。マテリアルタブの「使用数」を押すと、ロード済みSceneのオブジェクトとスロットを確認できます。

対数を選択しただけでは成功扱いになりません。処理中は「処理中」、事後確認後にだけ「標準」「対数」「混在」の実測状態を表示します。Prefab Stage、復元台帳の競合、診断Shader欠落、Asset書込み失敗など、安全な復元を保証できない問題はHardBlockerとして適用前に停止します。一方、厳密な対数Shaderがない、同梱カタログ外、生成失敗、コンパイル失敗など、元Material参照を安全に保持できる変換不能はDiagnosticEligibleとして扱います。正常対象は対数化し、変換不能の使用スロットは専用診断Materialへ置換して、結果を成功ではない`CompletedWithConversionErrors`とします。この場合は自動ロールバックしません。対象Cameraがすべて有効なRadialCameraを持てば、上部の「現在の描画状態」に「対数（警告 N件）」と表示します（Nは診断表示のMaterial数）。切替の直後は、警告欄に「変換エラー・診断表示中: 変換できない Material N 件（使っている Renderer のスロット M か所）」と「標準レンダリング」で戻せることを表示し、詳細に変換できないMaterialごとのパスと原因を出します（1つのMaterialを複数のRendererが使うと、スロットの数の方が多くなります。この警告欄はManagerを開き直すと消えます）。Cameraが条件を満たさないときは「現在の描画状態」に混在と表示します。診断表示のMaterialの行には「変換エラー・診断表示中」と表示します。

Omni 0.1 はDOTS／Entities Graphicsの描画を対数レンダリングの対象にしません。ロード済みSceneにSubScene、またはEditor WorldにEntities Graphicsの描画Entityがある場合、対数切替（ロード済みScene範囲・Project範囲とも）はCamera・Material・VFXへ触れる前に理由を示して停止します。Player Buildでも、有効なRadialCameraを含むSceneとSubSceneを含むSceneが同じBuildにあれば停止します。実行時にコードで作るEntityはBuild前に静的検出できないため、この検査の対象外です。

CameraだけのSceneは、対象Cameraがすべて指定状態なら成功します。Cameraがなくても対象MaterialまたはVFXが一件以上あれば、その対象だけを切り替えます。Camera、Material、VFXがすべてない空Sceneだけは切替対象なしとして停止します。

### Play中の標準／対数の見比べ

対数レンダリングへ切り替えたSceneでは、RadialCameraを持つCameraへ`Omni/Radial Camera Toggle`（`RadialCameraToggle`）を追加すると、Play中やPlayerで同じ視点のまま標準描画と対数描画を切り替えられます。画面左上のボタン、キー（Input Systemがある場合。既定はF8、Inspectorで変更・無効化できます）、公開API（`SetRadialEnabled`／`Toggle`／`RadialEnabledChanged`）のどれからでも操作できます。

切り替えるのは`RadialCamera`の有効／無効だけです。OFFではRadial Materialが恒等写像で描かれ、標準描画と同じ見た目になります。RadialCameraが有効な間は、Radial非対応のMaterialを持つLogicalTransform配下のRendererが安全側で非表示になるため、標準Materialのままのシーンでは先に上部の切替で対数レンダリングへ切り替えてください。Play中の変更はPlay終了でUnityが元に戻し、Sceneには保存されません。

## 標準URP Shader

標準URPのShaderは、Omniが同梱せず、お使いのプロジェクトのURPから、対数（Radial）への切替の準備の段で変換して作ります。生成物は`Assets/Radial`（Unityの管理外のローカル生成物。追跡しません）に置き、お使いのUnity／URPの版に合う形で作られます。元のShaderと生成した対数Shaderの対応は、元のURP Shaderの資産パスと出力先の規則で決まり（`OmniShaderCatalogResolver`）、名前の一致だけでは推測しません。Import、Editor起動、Play、通常Buildは、Shaderを生成しません。

Player Buildでは、対数が要るビルド（Omni Managerが対数を記録している、ビルドするSceneのどれかが有効なRadialCameraかRadialCameraToggleを持つ、RadialCameraを含むPrefabなどを参照している、またはOmniが`Assets/Radial`へ生成した資産を参照している）の前に、対数版を今の変換器で作り直します（Build Settingsからのビルド。作り直しはスクリプトを読み直すたびに1回だけです）。変換保証の判定は、ビルドログの`[Omni][Build Preparation]`に系統ごとに1行で出ます。`BuildPipeline.BuildPlayer`を自分で呼ぶCIやビルド用スクリプトは、その前に`Omni.Editor.Build.OmniRadialBuildPreparation.Prepare(scenePaths)`を呼んでください（URPのSSAOのRenderer featureが持つShaderの写しも、ここで揃えます。揃えずに始めると「SSAO runtime shader cache is stale」でビルドが止まります）。生成できない、揃わない、または「変換不能」がある場合は、理由を示してビルドを中止します（ビルドの最中には生成しません）。

対数を使わないPlayer Build（ビルドするSceneのどれにも有効なRadialCameraが無い）には、Omniは関与しません。対数版の準備、Scene BRGの準備とRender Objectsの検査、BRG用Materialの生成などを行わず、ビルドログに`[Omni][Build]`の1行を出すだけです。そのPlayerはScene BRGを使わず、UnityのMeshRendererで描きます。標準へ戻す切替はRadialCameraを消さずに無効にするので、無効なRadialCameraだけのSceneは対数を使わないものとして扱います。Sceneを読めないなど判定できないときは、対数を使うものとして従来どおり準備と検査をします。

対数版を作る標準URPのShaderは、手書きShaderの17系統（Terrain Litの閉包4本を含む）と、URP既定のDecal Shader Graph（`Decal.shadergraph`。URP既定の`Decal.mat`が使う）です。Decal Graphの生成物のShader名は`Omni/Radial/com.unity.render-pipelines.universal/Shaders/Decal`です（URP原本の`Shader Graphs/Decal`と別名）。Decal Projector用のPassでは頂点を写像せず（立方体のクリップ位置の深度だけをfar面へ固定し、Scene Viewの客観など視点が写像の中心から離れている間は、立方体を画面全体の四角形として描きます）、scene depthから復元した位置だけをRadialで逆変換します。Mesh用のPass（DBufferMesh等）は他のGraphと同じく頂点を写像します。URP標準の2D Shader（Sprite／Mesh2DのLit・Unlit、Sprite Mask）とRenderer2D内部のLight／Shadow用Shaderは、Radialへ変換しません。Radial版を持たず、変換の一覧にも入れません（一覧は「標準→Radial」の対なので、Radial側が空の登録は未登録扱いになり、診断表示とPlayer Buildの中止を招くためです）。`RadialCameraMotionVectors.shader`も製品資産として収録検査されます。変換の一覧にない標準URP Shaderは似たShaderへ推測置換せず、対象Material、Shader、使用Scene、オブジェクト、スロットと理由を復元台帳へ記録して専用診断表示にします。

URP標準の2D Shaderを使う材質は、変換も診断表示もせず標準のまま残します（Omni Managerでは「変換不要・対象外」）。名前ではなくパッケージ内の正確なパス（`OmniRadialExemptShaders`）で判定します。RadialCameraが有効な間、`Omni.Logical.Transform`の下にある2D材質のRendererは安全側でそのカメラだけ非表示になり、下に無ければ通常のUnity Rendererとして実距離で描かれます（対数のワープは掛かりません）。RadialCameraのカメラがRenderer2Dを使うPlayer BuildはFail Closedです。

遠い位置の2Dを出したいときは、RadialCameraを付けない別カメラで2DをRenderTextureへ描き、メインカメラで合成します。2D用カメラの`cullingMask`を2D専用のレイヤーに絞り、2Dの物体は`Omni.Logical.Transform`の下に置かず、2Dカメラの近く（局所座標）に置きます。合成はFullscreenパス（Radialの変換対象外）か画面固定のクアッドで行います。Camera Stackingは、BaseとOverlayのRendererの種類が違うとURPが描かないため、2D RendererとUniversal Rendererを混ぜるときは使えません。3Dとの前後関係（深度）は付きません。

生成した対数Shaderと生成したHLSLのGUIDは、元のAssetのGUIDから計算します（`Assets/Radial`を消して再生成しても、元のファイルを移動しても同じGUIDになり、参照が切れません）。対数のまま保存したMaterialが使うShaderが無いときは、対数への切替とビルドの前の準備で作り直します。生成本文には日時や開発機の絶対パスを入れません。

### 変換保証の表示

標準URPのShader、URP同梱のGraph、TMPの原本のGraph、VFXは、対数版を作るたびに、Omniが検証した変換と同じかどうかを判定します。お使いの独自Shader（自作）には、この変換保証の判定が無く、何も表示しません。自作Shaderの状態は、下の「Shadersタブ」の状態アイコン（機械判定とAI変換依頼）で示します。

- 保証の意味: 保証は、変換が再現すること（変換の入力が検証済みのものと同じなら、検証済みと同じ出力になること）です。見た目の正しさの保証ではありません。
- 保証済み: Omniが検証したUnityとパッケージの組と同じ変換です。表示はありません。
- 検査のみ合格: 変換の検査は全部通りましたが、Unityやパッケージの版、またはファイルの中身が検証済みのものと違い、変換の再現を確かめられません（見た目の誤りが見つかったという意味ではありません）。Omni Manager上部の警告、Consoleの`[OmniConversion]`、ビルドログに、版と違うファイルが出ます（お使いのUnityと照合できる検証済みの記録が変換保証表に無いときは、Manager上部の警告はその旨だけを示します）。描画もビルドもそのまま使えます。気になるときは描画を目で確かめ、パッケージのファイルを自分で書き換えていないかを確かめてください。
- 保証表を作った環境は、Unity 6000.6.8f1と、組み込みの`com.unity.render-pipelines.universal-config`（Unity 6.6のURPテンプレートの既定）の組だけです。判定はUnityの版の文字列ではなく、ファイルの中身で決まります。6000.6.8f1と中身が同じファイルなら保証済みになり、違うファイルがあれば「検査のみ合格」になります（Unity付属のURPのファイルはパッチ版ごとに少しずつ変わるので、6000.6.8f1以外の版では、多くの項目が「検査のみ合格」になります。描画とビルドは止まりません）。古いテンプレートの`universal-config`をプロジェクトに埋め込んでいる場合は、ShaderLabのShaderが「検査のみ合格」になります。
- Shader Graphの視線の警告（下の「独自Shader、Shader Graph、VFX」）は見た目についての警告で、変換保証とは別です。保証済みのGraph（URP同梱のSpeedTreeのGraphなど）にも出ます。
- 変換不能: 対数へ変換できませんでした。古い対数版は使わず、その材質は診断表示になり、Player Buildは止まります。Consoleの`[OmniShaderGen]`で外れた箇所を確かめ、URPやVFX Graphの版をOmniの対応範囲に合わせてください。TextMesh Proで「規約は引退しました」と出たときは、TMP Essential Resourcesを取り込み直してください。
- 「変換保証表を読めません」と出たときは、Omniを入れ直してください。そのあいだ、保証済みの扱いはしません。
- 変換規約の範囲（URP／Shader Graph／VFX Graphは`17.6.x`、Unityは6000.6系）より新しい版では、Omni Managerの通知パネルに「Omni は、導入されている Unity／パッケージの版を検証していません。」が出ます（詳細に導入版と対応範囲）。同じ警告は、Editorの起動時（版の組み合わせごとに1回）と対数への切替の直前にConsoleへも出ます。範囲より新しい版でURPのシェーダー（Lit、Particles、SSAOなど）の変換が失敗したときは、`[OmniConversion] Unconvertible`の詳細にも、導入版が規約の範囲より新しいことが入ります。警告は変換を止めません。
- TextMesh Proの既定の3Dの文字は、切り替えのときに、Omniの対数用の文字Shaderを使うMaterialの写しを作り、文字の部品の参照だけを写しへ替えます。元のMaterial、フォントの資産、画面の文字（UI）は変えません。Overlay・Bitmap・Surface・Spriteなどのほかの ShaderLab Shaderは変換できません。TMP_SDF-URP Lit／UnlitのShader Graphを使うか、`OmniRadialShaderSubstitutes`に代わりのShaderを登録してください。
- 変換器が 1 つの Pass にもワープを注入できなかった Shader（例: Scene の深度を読む水の Shader）は、生成物が Radial の契約（`_RadialGlobal_UseRadialTransform`）を宣言しません。そのまま切り替えると、切替は完了するのにワープされないまま描かれる（Scene BRG は拒否する）ので、診断表示にします（Material が黄黒の診断Shaderになり、理由に「生成された Radial Shader が契約を宣言していません」が出ます）。Shaders タブの「AI 変換依頼」の判定と合わせて確認してください。
- 診断表示にした後、Material の Shader を直して再度切り替えると、古い診断の記録は退役します（標準へ戻してから切り替え直さなくても、Player Build が「診断表示が未復元」で止まりません）。直らない（Shader が変わらない）診断は、従来どおり残ります。
- Camera の無い Scene でも、対数→対数の再適用は何も変えずに成功します。標準へ戻す切替は、切り替えるものが 1 つも無い Scene（Camera も、変換対象の Material も無い）でも失敗しません。空の Scene を対数へ切り替えることは、従来どおりできません（Camera は自動作成しません）。
- Scene に埋め込まれた Material（Editor で作られた「(Instance)」）がある Scene は、切替が止まります（元の資産が無いため。Fail Closed）。止めるメッセージは、理由と直し方（Renderer に Assets/ 以下の Material 資産を割り当てる）と、使用箇所の Material 名を示します。
- プログラム（HLSLPROGRAM／CGPROGRAM）の無い固定機能のShaderは、頂点をUnity自身が変換するので、そのままでは対数の写像を足す所がありません。全てのPassが色を書かず（`ColorMask 0`）、描画の状態（Cull、ZWrite、ZTest、ZClip、`Offset 0, 0`、Blend、BlendOp、ColorMask、`AlphaToMask Off`、Conservative、Stencil）とName・Tags・LODだけを持つShader（URP 3D Sampleの`Custom/StencilOnly`など）は、Omniが各Passに対数の写像と深度を持つプログラムを足して変換します。描画の状態は元のままで、元のShaderのファイルは変えません。それ以外の固定機能のShader（`SetTexture`の合成、`Lighting`、`Color`などで色を作るもの、0以外の`Offset`、`AlphaToMask On`、ShadowCasterなどのLightModeのPass）は変換できません。同じ描画の状態と同じPropertiesを持ち、HLSLPROGRAMのPassで描くURP Shaderを作り、`OmniRadialShaderSubstitutes`（Create > Omni > Radial Shader Substitutes）でその代わりとして登録してください。

## Material一覧と状態

Materialタブは診断表示専用です。通常操作の「再スキャン」「生成」「不足を生成」「検証」「設定」「放射を適用」「元に戻す」は置かず、生成・適用・復元を上部の統合切替へ集約しています。Scene開閉、Hierarchy変更、Material／ShaderのAsset変更、Undo／Redo、Play終了後は、連続通知をまとめてGUI描画外で自動更新します。

「ロード済みSceneで使用中」は、非アクティブオブジェクトを含む全ロード済みSceneの和集合です。SingleでSceneを開くと新しいScene集合へ置換し、Additiveで開くと追加分を合算します。Scene切替中は直前の整合した一覧を保ち、「Scene変更を反映中…」はウィンドウ上部の通知パネルに表示し（通知の有無でタブ本体の位置は動きません）、同じロード済みScene集合が2 Editor更新連続してからMaterial、Shader、Bake、上部の標準／対数状態を一括更新します。検索文字と表示フィルターは維持し、切替後の集合に存在しない選択行だけ解除します。コンパイル、Asset Database更新、Play Mode遷移中は確定走査を延期します。

一覧は一つのMaterial参照につき一行です。同名でも別のMaterialは別行です。VFX Graphが所有する非Assetの実行時Materialはこの一覧へ入れず、VFXの準備状態で別途検証します。主列は「Material」「使用中のShader」「現在のShader状態」「使用数」で、行を選択するとアセットパス、元／対数Shader、対数版の準備状態、生成元、復元可否、使用Scene・オブジェクト・スロットを表示します。

「現在のShader状態」はMaterialに今割り当てられているShaderを示します。標準Shaderなら「標準」、対数Shaderなら「対数」、管理診断Materialなら「変換エラー・診断表示中」を表示し、変換不要な対象と参照切れも区別します。対数Shaderの準備状況は行の詳細に表示します。切替後も標準が残る場合は完了として扱わず、切替が返した失敗段階（事前確認／準備／適用／事後確認）・対象・理由をManager上部に表示します。変換できないMaterialだけが診断表示で残った場合は「対数（警告 N件）」として完了扱いにし、Cameraも切り替えて警告を表示します。再試行または対象Scene・範囲の変更で古い失敗表示を消します。

詳細欄の「対数版の準備状態」には、通常は次のいずれかを表示します。

- 独自・標準: `未生成`、`生成済み・未使用`
- 独自・対数: `使用中`
- URP・標準: `同梱済み・未使用`
- URP・対数: `使用中（同梱）`
- BuiltinRP・標準: 完全一致対応がある場合だけ切替可能
- 診断・対数: `変換エラー・診断表示中`
- 変換不要・対象外: 物体空間を持たないことを確認済みのFullscreen／Blit、またはSkybox

`GUI/Text Shader`や`Legacy Shaders/Diffuse`は独自ShaderではなくBuiltinRPとして分類します。BuiltinRP分類そのものは対応済みを意味せず、完全一致する対数Shaderがなければ変換不能です。詳細欄には準備状態として `更新が必要`、`使用中・更新が必要`、`生成中…`、`生成失敗`、`変換非対応`、`変換エラー・診断表示中`、`参照切れ` も表示します。「表示: すべて／準備が必要／問題あり」で絞り込めます。準備状態の「使用中」はMaterialに対数Shaderが割り当てられている意味です。診断ShaderはRadial座標変換を実装していても対応済みには数えません。Camera、VFX、Rendererの準備状態は切替時の検証と警告へ残しますが、上部ラジオは選択範囲内のMaterial Shader構成だけを表します。「対数」が選ばれるのは、標準と未解決が0件で、残りがすべて対数または診断表示のときです（診断表示が1件以上なら「対数（警告 N件）」）。

比較用の検証Scene（URPとRadialを並べるScene）は、元のURPのMaterialを保存し、Radialの列は比較スコープだけが差し替えます。比較Sceneがロードされている間はロード済みScene範囲の対数切替を止め、Project範囲では比較用のMaterialを「変換不要・対象外」にします（`Verification/README.md`の「比較Sceneと標準／対数の切替」）。

上部の「対象範囲」は「ロード済みScene」と「プロジェクト全体（書換可能なAssets）」を切り替えます。Project範囲は`Assets/`配下の独立した書換可能な`.mat`だけを集計・切替し、`Packages/`、モデル内蔵Material、読取専用Materialは理由付きの「読取専用・対象外」件数として別表示します。

Project範囲の分類は次のとおりです（`OmniMaterialScanner.ScanWritableProjectAssets`）。

- `Assets/Radial`（Omniの生成物。BRG用Material、管理Material、生成Material）は利用者のMaterialではないので、切替の対象にも件数にも入れず、除外一覧へ理由付きで出します。数えると「プロジェクト全体」が常に混在になります。
- Shader自身が対数描画を実装していて標準版の無いMaterial（`Omni/RadialGlobalLit`等）は、標準へ戻す先も対数へ切り替える先も無いので「変換不要・対象外」です。
- Material Variantなど、管理Material（独立した写し）へ参照を置き換え済みのMaterialは、元Materialの行を対数として数えます。Project範囲の「標準レンダリング」は、全参照を元Materialへ戻したうえで、写しと台帳の記録も削除します（ロード済みScene範囲の復元では、ほかのSceneが写しを参照し得るので残します）。

手書きのFullscreen／Blit ShaderとSkyboxは、物体頂点の前後関係を持たないため変換対象へ入れません。除外は全描画PassのFullscreen依存、Skyboxタグのように用途を証明できる情報だけで判定します。Fullscreen Shader Graph（霧など、深度バッファから距離を求める効果）は変換します。深度バッファにはRadialの写像後の深度が入っているため、変換しないと遠方の霧が標準より薄くなります。頂点は変換せず、Radialのproperty宣言と恒等のBaseColorノード（`RadialPreserveFullscreenColor`）を足して`RadialWarpNode.hlsl`を展開させ、Scene Depth（と、そこから復元するworld位置）を物理の値へ戻します。FullScreenPassが参照するGraph埋込みMaterialはShaderを書き換えられないため、管理Materialの写しへ参照を差し替えます（参照の種別も`type: 3`から`type: 2`へ書き換えます）。Graphが深度を自前のTexture property（RTHandleへコピーした深度など）から読む効果は、この置換の対象外で標準と一致しません。Shader名に`UI`、`2D`、`Sprite`、`Overlay`、`Screen`が含まれること、透明Queueであることだけでは除外しません。World Space CanvasやTextMeshProなど3D空間へ配置できる描画は前後関係を維持する必要があるため、通常のRadial変換対象です。ただしURP標準の2D Shader（Sprite／Mesh2D）は、名前ではなくパッケージ内の正確なパスで、変換対象から外します（上記）。

## Materialの適用と復元

書き込み可能な通常Materialは複製せず、同じ`.mat`とRendererスロット参照を維持したままShaderを切り替えます。復元台帳は`Assets/Radial/Mappings/MaterialShaderMappings.asset`へ保存します。Shader、TextureとScale／Offset、色、数値、Surface、Alpha Clip、Blend、Cull、ZWrite、Local Keyword、Pass、Instancing、GI、既定／明示Render Queueを維持します。

再適用は無変更です。同じ未対応Materialが複数スロットで使われている場合は一つの管理診断Materialを再利用し、台帳へ元Materialとの対応を記録します。ロード済みScene範囲の標準復元では診断スロットを元Material参照へ戻してから、対象になっている通常MaterialとCameraを復元します。Project範囲ではScene、Prefab、ScriptableObject等の書換可能なForceText参照を管理診断Materialへ置換し、標準復元で元Materialへ戻します。安全に書き換えられない依存資産があれば、Material変更前のHardBlockerとして停止します。同梱対数Shaderを使用中のMaterialは、カタログの逆対応で同じMaterialを標準Shaderへ戻します。

復元時、Omniが変更した値は現在値が適用直後と同じ場合だけ元へ戻します。適用後に利用者が変更した共通プロパティと、元Shaderでも意味を保てるKeyword、Pass、Queue設定は保持します。標準へ戻すときはUnityのAPIで状態を戻して保存します。このときUnityは、Shaderが宣言していて`.mat`に無かったPropertyを既定値で書き足し、Shaderが宣言しないKeyword（`m_InvalidKeywords`）を外します（見た目は変わりません）。Omniは、適用中に編集されていないMaterialについては、適用前の保存内容をAPIで戻した後に書き戻して、`.mat`を元のとおりへ戻します（同じMaterialのまま）。適用中に編集したMaterialは編集を残すので、古いURPで保存されたMaterialでは、Unityが補った既定値のPropertyが`.mat`に残ることがあります。元Shader消失、意味を保持できない状態では変更前に停止します。対数描画に対応していても標準Shaderへの対応が確定できない独自Shaderは、「対数版の準備状態」のツールチップに「標準へ復元不可」と理由を表示します。

### 台帳の自動整理

台帳はUnityの外での変更（フォルダの上書き、git checkout、`Assets/Radial`の削除）を知りません。そのため標準・対数のどちらへの切替でも、解析の前に台帳と現在のMaterialを突き合わせて整理します（`OmniMaterialShaderSwitchService.ReconcileLedger`）。整理しないと「Applied Material has a conflicting Shader」で切替が両方向とも止まり、利用者には直す手段がありません。

- Materialが元のShaderに戻っている：記録だけを消し、通常どおり変換し直します。
- 対数Shaderが消えた（Shaderが欠落またはエラーShader）：元のShaderと状態へ戻して記録を消し、切替で作り直します。
- 別の対数Shaderへ替わっている：元の情報を残したまま、記録の対数Shaderを付け替えます。
- それ以外のShaderへ替わっている：利用者のShaderは変えずに記録を消し、現在のShaderを新しい元として変換し直します。
- Materialが消えている：記録を消します。
- 管理Material（読取専用Materialの写し、診断表示）が欠けている、または食い違う：参照を元のMaterialへ戻し、管理Materialと記録を消します（次の適用で作り直します）。

整理した件数はManager上部に、内容はConsoleに出ます。途中で終了した適用（Transaction）は起動時の復旧に任せ、整理しません。Material一覧は台帳を書き換えず、食い違う記録は整理後と同じ分類で表示し、「対数版の準備状態」のツールチップに「古い切替記録あり」と示します。

適用後の検証までを一つの変更単位として扱い、予期しない例外では今回変更したCamera、Material、診断参照、台帳を同じUndoグループで復元します。DiagnosticEligibleだけはユーザーへ使用箇所を可視化するため自動ロールバックせず、「標準レンダリング」で明示的に復元します。Domain Reload、Editor再起動、Scene再オープン後も台帳から診断状態を再検出します。安全に生成済みとなった未使用Shaderは再利用可能な資産として残る場合がありますが、Scene切替の成功とは区別します。

生成したMaterialとベイクの記録のGUIDの正本は`ProjectSettings/Omni/Generated.manifest.json`です（ShaderとHLSLのGUIDは計算で決まるので、記録しません）。既存生成物の逆引き補完やBake由来情報は補助メタデータなので、一時的なIO失敗ではSceneの標準復元を止めず、Managerに保存保留と手動再試行を表示します。一方、新しいMaterialの生成で再起動後の復元可能性を作る保存は必須であり、保存できなければ変換を成功扱いにしません。manifestは同一ディレクトリの一時ファイルを完成させてから置換し、Unity Asset Pipelineへimportしません。

## 独自Shader、Shader Graph、VFX

独自Shader／Shader Graphは`Assets/Radial/User`へ、変換が必要な独自HLSLは元の論理パスを保って`Assets/Radial/Hlsl`へ生成します。未変更のPackage includeは複製せず元の`Packages/...`を参照します。手動の事前生成は不要で、対数レンダリングへの統合切替が必要な生成と再検証を行います。Forward、Depth、DepthNormals、ShadowCaster、MotionVectors、Picking、MetaとカスタムPassを個別に診断します。Shadow／Metaへ描画Cameraの変換を一律注入しません。

Shader Graphは既存Injectorで変換します。変換できるのはURPのLit・Unlit・Fullscreen・Decal・TMPのGraphで、旧形式（Master Node。保存し直すと変換できます）、Canvas・UI・2DのSprite、URP以外だけのGraphは理由つきで変換されません（Six-WayとTerrain Litは変換されます）（一覧と根拠は`DevelopmentDocs/RadialGenerator.md`の「Shader Graphの変換できる範囲」）。`View Direction`ノード（Object・View・World）と、視線の入力が未接続のFresnel Effectなどは、変換器が写しの中で論理視線へ差し替えます。差し替えられない使い方（Tangent空間、View Vector、Parallax系、Sub Graphの中）は変換時とShadersタブで警告し、直したGraphは「確認済み」にできます（`ShaderApi.md`）。生成物を手編集した場合は出力ハッシュ不一致として上書きを停止します。VFX Graphは、元の`.vfx`の写しを`Assets/Radial`の下に作り、描画の出力ごとに公開のCustom HLSLブロックを1つ足します（元の`.vfx`は変えず、RadialCameraの無いCameraでは写しも元と同じ絵です）。Sceneのファイルには元のVFXへの参照だけを保存し、対数で編集中の表示、Play、Player Buildの間だけ写しへ差し替えます。元の`.vfx`か使っているShader Graphを保存すると写しを作り直します。写しを直接書き換えたときは、上書きせずに知らせます。写しを作れない、または取り込み後の検査に落ちたときはFail Closedです。使える写しが無いVFXがPlayer Build（全部のSceneとResources）に入るときは、名前と理由を出してBuildを止めます。Playは止めず、警告を出します。`Output Single Mesh`が使う`.shader`とShader Graphは、写しの中の参照だけを対数版へ向け、対数版が無ければ作ります。AddressablesとAssetBundleで使うVFXは、写しを自分で登録してください（動作は未確認です）。そこから読み込むPrefabのVFXは写しへ替わらないので、Prefabにラベル`OmniVfxCopy`を付け、`VisualEffect`に写しを指定します。写しに付けたAssetBundleの割り当てとラベルは、作り直しても残ります。Prefabに写しを自分で指定するときは、Prefabにラベル`OmniVfxCopy`を付けます。実行中にPrefabから作ったVFXへ`VFXEventAttribute`を使うときは、属性を作る前に`OmniVfxCopyTable.UseCopy(effect)`を呼びます。

## Shadersタブ

Shadersタブは、ロード済みScene（または`Assets`全体）が使うShaderと、その対数版の状態を確認する画面です。選択した行の「対数版を生成」「対数版を更新」で、対象のShaderと変換に必要な依存ファイルを作り、対数版のアセットをProjectウィンドウで選択します。準備済みの行は「対数版を Project で選択」から開けます。Materialや描画方式の変更は上部の統合切替で行います。

- 状態は、`生成済`（対数版がある）、`対応済`（Shader自身がRadial変換を実装していて生成不要。例: Radial変換を自分で組み込んだ独自Shader）、`未生成`、`要再生成`（生成物が現在の生成器の出力と食い違う）、`不正`（Omniの対数Shaderと同じ名前で別GUIDのShaderを参照）、`スキップ`（変換の対象外）です。`対応済`の判定は切替処理と同じ`_RadialGlobal_UseRadialTransform`の宣言です。
- 「生成が必要なものだけ表示」は`未生成`と`要再生成`だけに絞る表示フィルターです。
- 自作Shaderの行には「状態」列にAI変換依頼のアイコンが出ます。手順書を取り込んだら「修正手順を受信」と表示します。行を選び「修正手順を見る」を押すと、番号付きの手順を読み、コピーできます。AIへの次の依頼や再判定などは、一覧上の選択行の操作から詳細を開いて行います。詳細は `CustomShaderGuide.md` の「ManagerからAIに変換を依頼する」を参照してください。
- 依頼中と未確認が1件でもあるとき、Manager上部の通知に「AI依頼中 n件 / 変換済み・未確認 n件」が出ます。マテリアル一覧の見出しの「ShadersタブでAI変換を依頼」は、そのMaterialの元のShaderが自作のときだけ出て、この欄へ移ります。
- 「Camera MotionVectors / SSAO」の折りたたみ欄は、URPの共有resource（画面全体のCamera MotionVectors Shaderと、SSAOのShader）がOmni版かどうかを示します。対数の深度を論理位置へ戻してから計算するOmni版でないと、RadialCameraを含むSceneのPlayer Buildは止まります。対数への切替が完了すると自動で接続します（Omni版はRadialCameraの無いCameraでは標準と同じ計算をするため、標準へ戻しても外しません）。URP標準以外の値へ他者が変えている場合は上書きせず、理由をManager上部に警告として出します。欄内のボタンで手動の導入とURP標準への復元もでき、結果はタブ内のログに出ます。
- URPのScreen Space Shadows Renderer featureを使うRendererは、対数への切替でそのfeatureのShaderをOmni版（`Hidden/Omni/Radial Screen Space Shadows`）へ自動で差し替えます（標準へ戻すと元へ戻します）。差し替えないと対数の描画で影が消えるため、接続していない有効なfeatureがある場合はPlayer Buildが止まります。他者が別のShaderを設定している場合は上書きせず、理由を警告に出します。
- VFXの診断欄は、プロジェクトの全VFX（Packagesを含む）のうち、対数用の写しが無いものの数とパスを示します。Omniが写しを自動で作るのは、対数で開いているSceneが使うVFXと、BuildするすべてのSceneとResourcesのVFXです。Addressables・コードからだけ読み込むVFXの写しは、ここのボタンで作ります。元のVFXが無くなった写しは自動では消えず、ここのボタンでごみ箱へ移せます。使っていないVFXに写しが無いのは問題ありません。

## BuiltinRP Materialと自動対応の限界

`Library/unity default resources`のMaterialをユーザーShader生成器へ渡しません。実Sceneの永続オブジェクトが使う組み込みMaterialについては、元Shaderから厳密な対数Shader対応を解決できる場合だけ管理Materialへ外部化できる対象です。厳密な対応がない場合は、Material名、Shader、使用オブジェクト、スロット、理由を示し、使用箇所を`Omni/Radial/Diagnostics/UnsupportedConversion`へ置換します。この診断Shaderは黄色／黒の斜線と赤いXを両面、不透明、Depth書込みありで描き、Unityの欠落Shaderを示すマゼンタとは区別します。Editor専用の一時描画は永続性とScene種別に基づいて対象外です。

次は通常の自動切替範囲外です。

- Project範囲での`Packages/`のMaterial、組み込みMaterial、モデル内蔵Material（理由付きの対象外。ロード済みScene範囲では、Package Materialと組み込みMaterialは`Assets/Radial/ManagedBuiltInMaterials`の管理Materialへ参照を差し替えて切り替え、対数版が無ければ診断表示にします）
- 未対応Renderer
- 変換不能Shaderまたは厳密な対応がない組み込みMaterial
- 生成物の手編集競合
- Shader／Material参照切れ
- Play中の切替

これらを単純除外したり、似たShaderへ置換したりして成功とは扱いません。復元可能な変換不能は診断表示へ進み、復元不能な項目はHardBlockerとして変更前に停止します。Build対象Sceneに診断スロットまたは未復元の診断台帳が残る場合は、元Shader名と理由を示してBuildをFail Closedにします。

## Scene BRGの準備状態

Scene BRG backendは、Rendererの元Materialごとに作るBRG用Materialで描画します。BRG用MaterialはScene単位ではなく元MaterialのGUID単位で`Assets/Radial/BRG`へ生成され、同じMaterialを使う全Sceneで共有されます。Editorでは、標準レンダリングでも対数レンダリングでも、BRG backendで描画する限りBRG用Materialが必要です（Player BuildでBRG用Materialを使うのは、対数を使うビルドだけです）。BRG用MaterialのShaderは元MaterialのShaderの対数版から作るので、標準レンダリングでも対数版のShaderを用意します（`Assets/Radial/User` など。Materialの写しは作りません）。Legacy backendは元のRendererで描画するため、BRG用Materialは描画の必須条件ではありません。

BRG用MaterialはOmni Managerを開いていなくても、Sceneの開閉、Asset変更、Undo、Play開始、標準／対数の切替のあと、次のEditor更新でロード済みScene（非アクティブオブジェクトを含む）について自動的に準備されます。Manager の「Scene BRG」タブで、次の状態を確認できます。

- 準備完了: ロード済みSceneが必要とするBRG用Materialとmanifestが揃っています。
- 準備中: 準備を予約済み、または実行中です。
- 失敗: 段階、元Material、Shader、理由、影響するRendererを表示します。準備が成功するまで、Scene BRGはRendererの引き継ぎと更新を行いません（Fail Closed）。Material切替の成否とは別の結果です。対数版を生成できないShader（プログラムを持たないステンシル専用のShaderなど）の失敗は、Editorがスクリプトを読み直す（コンパイルなど）までの間、自動の準備では生成を繰り返さず、Consoleへも同じエラーを繰り返し出しません。そのShaderを直すか代わりのShader（`OmniRadialShaderSubstitutes`）を登録すると、次の自動の準備で試み直します。すぐに試すときは下の「再確認・再生成」を使います。
- 不要（Legacy backend）: 描画にBRG用Materialを使いません。直近の準備結果は参考として表示します。

外部のMaterialPropertyBlock（Animatorが`material.*`を書くRenderer等）を持つRendererは、BRGで表現できないので、そのRendererだけを通常のRadial MeshRenderer経路へ残します（MPBは保持します）。`RadialSceneBatchRendererExclusion`を付けた場合と同じ扱いで、Scene全体のBRGは止めません。Omniが配ったMPBと明示登録されたRendererは対象外です。判定はBRGの構築時に行うため、構築の後で付いたMPBは次の再構築で判定されます。

スクリプトがEditモードで作る照明ごとの複製のように、元の資産へ戻せない（永続資産でない）Materialを使うRendererも、同じ理由でそのRendererだけを通常経路へ残します（`RadialSceneBatchRendererExclusion.RegisterUnmappedSceneMaterial`。登録はEditorの`RadialSceneBrgUnmappedMaterialRegistration`）。

Playの開始時（ExitingEditMode）は、BRG用Materialを作り直した直後の状態がPlay中の検証と食い違わないよう、編集中のうちにPlay中と同じ検証（依存Hash）を通し、通らなければ保存とRefreshで状態を確定させて作り直します（最大2回）。変換やShader変更の直後の最初のPlayだけが「BRG sidecar is stale」「BRG sidecar is incomplete」で止まる不具合への安全網です。根本原因は、新しいMaterialのBRG用Materialを作成してから設定していたため、後続のimportが設定を捨てていたことで、いまは設定を終えてから作成します。それでも通らなければFail Closedで止め、理由に保存済みHash・現在のHash・BRG用MaterialのShader・Instancing・DOTS keywordを出します。

「Scene BRG」タブの「ロード済みSceneのBRG用Materialを再確認・再生成」は、ロード済みSceneのBRG用Materialを確認し、不足・古いものを再生成し、全BRG用Materialを元Materialから写し直します。保存前にスクリプトで変更した元Materialの値を反映したい場合にも使います。「Build SettingsのSceneを含めて全体生成…」は、Build Settingsの有効Sceneとロード済みSceneを対象に全BRG用Materialを生成し、manifestをその集合で作り直します。どちらも次の安全なEditor更新で実行し、Play中・コンパイル中は実行できません。

Scene BRGの現時点の制限（症状から引く説明は[よくある疑問と既知の挙動](KnownBehaviours.md)にあります）:

- URPの**Forward**のRendererでは、点光源・スポットライトとその影が一括描画（Scene BRG）の物体に当たりません。標準のURPでも同じ制限で（Omniを通さない素のBatchRendererGroupで確かめています）、Omniは一括描画を止めて通常の描画で描きます。一括描画を使うときは**Forward+**にします（[詳しくは](KnownBehaviours.md#1-forward-のとき点光源スポットライトとその影が当たらない)）。
- URPのSpeedTree（`Nature/SpeedTree7`、`SpeedTree7 Billboard`、`SpeedTree8`）とそのRadial版はSRP Batcherに対応しない（Material propertyが`UnityPerMaterial`の外のcbufferにある）ため、BatchRendererGroupが描画を拒否します。これらを使うRendererはScene BRGへ載せず、通常のRadial MeshRenderer経路で描きます（Shader名の完全一致で判定します）。
- Scene BRGは、引き受けたRendererの`sharedMaterial(s)`をスクリプトが差し替えたことを検知しません。差し替えたら`RadialSceneBatchRendererService.RequestRebuild()`を呼んでください。次の更新で引き受け直します（その場で反映させるには、続けて`ProcessPendingChanges()`を呼びます）。Materialのプロパティを書き換えるだけなら不要です。
- URPのRender Objects（Renderer Feature）が上書きのMaterial／Shaderで物体を描き直す場合、その上書きのPassはScene BRGが描く物体も描くので、DOTS instancingに対応している必要があります（`#pragma multi_compile _ DOTS_INSTANCING_ON`、頂点の入力の`UNITY_VERTEX_INPUT_INSTANCE_ID`、頂点関数の`UNITY_SETUP_INSTANCE_ID`）。対数レンダリングでは、OmniのRadial投影（`RadialInject.hlsl`のincludeと、DOTS_INSTANCING_ONのvariantでの`OMNI_BRG_SIDECAR`の定義）も要ります。Editorは、読み込み済みのSceneに有効なRadialCameraが無ければRadial投影を求めず、満たさないRender ObjectsがあるとScene BRGを止めます。対数を使うPlayer Buildは、PlayerのScene BRGがビルドするSceneのMeshRendererを描くので、DOTS instancingとRadial投影の両方を求め、満たさなければ止まります（対数を使わないPlayer BuildはScene BRGを使わないので、検査しません）。拒否文に、直す対象（Renderer・Feature・Material・Shaderのパスと Layer）の全件と直し方が出ます。プログラムの無い固定機能のPass（URP 3D Sampleの`Custom/StencilOnly`など）は、そのままでは対応しません。

「準備完了」はBRG用Materialが揃ったことを示し、GPUがすべての描画を受理したことまでは示しません。Unityが「not SRP Batcher compatible」などでBRG描画を拒否した場合はConsoleにエラーが出ます。Terrain系Shader（TerrainLit／TerrainLitAdd／TerrainLitBase／TerrainLitBasemapGen）をMeshRendererへ割り当てた場合も、BRG用に入力を変換したBRG用Materialで描画します。

## ベイク最適化

対数版URP Shaderは同梱済みであり、ベイクしなくても描画機能は成立します。ベイクは必要なキャッシュや生成物を事前準備する性能最適化です。描画を確認してから「ベイク最適化」タブで対象を選び、ベイクに失敗しても結果は「対数切替完了・最適化未完了」として報告します。描画切替そのものを失敗へ戻しません。

## 更新と削除

元のShaderやMaterialを削除・移動したときや、管理Materialの対応が変わったときは、Editorがアイドルになってから `Assets/Radial` の関連する生成物を調べます。元が消え、参照もないと確認できた生成Shader、生成Material、BRG用MaterialなどをOSのごみ箱へ移し、対応する記録を整理します。SceneやPrefabの未保存の参照も調べます。元の有無を確定できない生成物や参照が残る生成物は保持し、ConsoleとManager上部に件数と理由を表示します。

Omni更新前に`Assets/Radial`と`ProjectSettings/Omni/Generated.manifest.json`をバージョン管理またはバックアップしてください。削除前はManager上部で標準レンダリングへ戻し、対象Materialが標準Shaderへ復元されたことを確認します。旧`Assets/Radial/Generated.manifest.json`は移行確認が済むまで読取専用の互換データとして保持してください。製品の`Radial/Universal Render Pipeline`と`Radial/Hlsl`を利用者環境で再製造する必要はありません。
