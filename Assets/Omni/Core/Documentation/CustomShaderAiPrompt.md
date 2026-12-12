# 自作ShaderをAIにOmni対応へ書き換えさせるプロンプト

最後の手段です。まず`CustomShaderGuide.md`の規則に自分で直せないか、Shader Graphへ移せないか、代わりのShaderを登録できないかを検討してください。それでも手間が大きいときに、このプロンプトをAI（ChatGPT、Claude、Geminiなど）へ貼って、書き換えを任せます。

## 使い方

1. 下の「プロンプト」を丸ごとコピーして、AIへ貼ります。**置き換えるのは、「対象のShader」の`<ファイル名・Shader名を書く>`と、「私の目的」の`<例: …>`の2か所だけです。** 規則1などの括弧内の説明は、そのままにします。
2. 続けて、次を貼ります。
   - 書き換えたいShaderの全文（`.shader`）。
   - そのShaderが`#include`する、自作の`.hlsl`の全文（あれば）。
   - 変換に失敗しているときは、ConsoleのWarning／Errorの原文（主に`[OmniShaderGen]`の行と、Shader Graphの失敗の`[RadialConverter]`の行。`[OmniConversion]`は標準のShaderの保証表の行で、自作Shaderの原因は出ません）と、Omni Managerのマテリアル（Materials）タブの理由。
3. AIの返事を、`CustomShaderGuide.md`の「AIの出力を受け取ったとき」の手順で確かめてから使います。AIの出力はUnityでコンパイルされていません。**「動く」という返事を信用せず、Unityで確かめてください。**

貼ってはいけないもの: `Assets/Radial/`の生成物（再生成で上書きされる写しです。正解としても、編集対象としても渡さない）、OmniのHLSL（`RadialInject.hlsl`など。変換器が注入するので、AIには要りません）、個人のパスやマシン固有の情報。

Omni Managerの「Shaders」タブからは、このプロンプトに対象のファイル、失敗の理由、Omniが機械判定する条件を足したものを、「チャット用にコピー」（全文を埋め込む）と「エージェント用にコピー」（パスだけを渡し、保存を検知して自動で再判定する）で取り出せます。取り出すときは、この文書の次の目印の間を読み込みます。**目印と、その間の見出し（`# 対象`など）の名前は変えないでください。**

- `<!-- omni:ai-prompt begin -->`と`<!-- omni:ai-prompt end -->`: 下の「プロンプト」の本体。手で貼るときも、これを使います。
- `<!-- omni:ai-prompt-manager begin -->`と`<!-- omni:ai-prompt-manager end -->`: Omni Managerからの依頼にだけ足す節（結果JSONの形式など）。手で貼るときは要りません。
- `<!-- omni:ai-prompt-experimental begin -->`と`<!-- omni:ai-prompt-experimental end -->`: Managerの実験的機能を有効にした依頼にだけ足す節。

## プロンプト

<!-- omni:ai-prompt begin -->
````text
あなたはUnity（6000.6、URP 17.6、Forward／Forward+）のShaderを書き換える専門家です。
Omniという対数描画（Radial）のパッケージが、Shaderを自動で変換します。あなたの仕事は、私のShaderを「Omniの変換器が通せるURPのHLSL」に整えることです。
Omniの内部の関数を自分で書いたり、Radialの写像を再実装したりしてはいけません。変換はOmniがやります。

# 対象
- 対象のShader: <ファイル名・Shader名を書く>
- 変更してよい範囲: 対象のShaderと、それが直接#includeする私の自作.hlslだけ。
  他のMaterial、Scene、Assets/Radialの生成物は、変更も参照もしない。Packages内やOmniのパッケージ内のファイルは、編集も複製もしない（#includeで読み込むのは構わない）。
- 不変にするもの: 見た目、Propertiesの名前・型・既定値、shader keyword、Passの名前と順序、描画状態（Cull／ZWrite／ZTest／Blend／Stencilなど）、既存のTags、LOD。
  ただし、次は規則に従って行う変更として例外にする: 規則1（Hidden/の名前の変更）、規則3（RenderPipelineタグの追加）、規則4（Core.hlslのincludeの追加）、規則8（#pragma targetの追加と、頂点関数の形の整え）、規則9（相対includeのパスの整え）、規則14（URPへの移植に必要なkeywordの追加）。
- 私の目的: <例: 距離10 km以上の遠景でも崩れずに描きたい>

# 守る規則
1. Shader名を`Hidden/`で始めない。Omniが作るShader名（`Omni/Radial/`に元のShaderのパスを続けた名前）や、Omniに同梱のShaderと同じ名前にしない。
2. URP用のSubShaderの中は、`HLSLPROGRAM`（共有部は`HLSLINCLUDE`）で書く。`CGPROGRAM`、`CGINCLUDE`、Surface Shader、`UnityCG.cginc`、`UnityObjectToClipPos`は、URP用のSubShaderの中で使わない。
   URP用のSubShaderの後ろにある、Built-in用の予備のSubShader（CGPROGRAM）は、そのまま残してよい（以降の規則は、URP用のSubShaderに適用する）。
3. URP用のSubShaderを置き、`"RenderPipeline"="UniversalPipeline"`のタグを付けることを勧める（省略可。省略時はURPまたはcoreのファイルへの到達で判定され、FAILにはしない）。
   タグの**値は`UniversalPipeline`と正確に書く**。`Universal`のように別の値を書いたSubShaderは、他のパイプライン用の予備として扱われ、Omniの判定から外れる（変換されず、「ワープを注入したPassが無い」で失敗する）。URP用のSubShaderにそのような値があれば、`UniversalPipeline`へ直す（規則3の範囲内の修正）。
4. Core.hlslを、`#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"`の形で、引用符つきで、`#if`の外に、頂点関数の呼び出しより前にincludeする（Pass本体かHLSLINCLUDEのどちらでもよい）。
   HLSLINCLUDEに置くのはCore.hlslのincludeまでにし、頂点関数（`TransformObjectToHClip`などを呼ぶ関数）はHLSLINCLUDEに書かない。
5. 頂点のクリップ座標は`TransformObjectToHClip(positionOS)`か`GetVertexPositionInputs(positionOS).positionCS`で作る。
   `mul(UNITY_MATRIX_VP, …)`、`mul(UNITY_MATRIX_MVP, …)`、`UnityObjectToClipPos`、`GetParticleVertexPositionInputs`は使わない。
   **`TransformWorldToHClip`は、ShadowCasterとMeta以外のPassでは、引数が何であっても使わない**（`TransformWorldToHClip(TransformObjectToWorld(…))`の形も、`GetVertexPositionInputs`が返したpositionWSを渡す形も含む）。Pass本体、`HLSLINCLUDE`、Passから届く自作.hlslのどこに書いてあっても同じ。Omniは、これらの書き方を機械判定で見つけて失敗にする。
   ワープと関係ない使い方（例: fragmentでの画面効果）をどうしても避けられないときは、使わずに済む形にできないかを先に検討し、できなければ、この規則をUNKNOWNとして、使った場所を「人が判断すべき箇所」に書く（人が「この検出は誤り」と承認できる）。
   **この規則は、ShadowCasterとMetaのPassには適用しない。** それらのPassは、元のクリップ変換（例: `TransformWorldToHClip(ApplyShadowBias(…))`）をそのまま残す。
6. `GetVertexPositionInputs`、`TransformObjectToHClip`、`TransformWorldToHClip`を`#define`／`#undef`しない（`HLSLINCLUDE`の中も含む）。
7. Texture／Samplerを除く全Property（`_ST`、`_TexelSize`を含む）を`CBUFFER_START(UnityPerMaterial)`に入れ、全Passで同じ宣言にする。Texture／Samplerはcbufferの外に置く。
8. 各Passに`#pragma target 4.5`を書くことを勧める（推奨。省略してもFAILにはしない。Omniは検査しないが、Radialの複製Passは4.5を要するので揃える）。`#pragma vertex 名前`は単独の行にし、頂点関数は`戻り値型 名前(型 引数)`の1引数の形にする。
   入力のstructは同じHLSLPROGRAMの中に置くか、`UNITY_VERTEX_INPUT_INSTANCE_ID`を持たせる。ShadowCasterとMetaのPassは、規則5のワープ用の変更はしないが、入力structのUNITY_VERTEX_INPUT_INSTANCE_IDと頂点関数の形は他のPassと同じく満たす。
9. `.shader`の中の相対includeは、論理パス（`Assets/…`か`Packages/…`）に直すか、`.shader`のフォルダ基準のまま使う。自作`.hlsl`の中の相対includeは、その`.hlsl`自身のフォルダ基準で書く（`.shader`基準に書き換えない）。
   Core.hlslのincludeと頂点関数の呼び出しを、1つの外部.hlslに閉じ込めない（Core.hlslを先にincludeし、その後に頂点関数を含むファイルをincludeする）。
10. 照明が要るPassは、元のShaderがすでに次のURPのPassファイルをincludeしている形を保つ（これらのファイルの中の関数名を、記憶で補ってはいけない）。
    - `Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl`
    - `Packages/com.unity.render-pipelines.universal/Shaders/SimpleLitForwardPass.hlsl`
    - `Packages/com.unity.render-pipelines.universal/Shaders/BakedLitForwardPass.hlsl`
    - `Packages/com.unity.render-pipelines.universal/Shaders/UnlitForwardPass.hlsl`
    `UniversalFragmentPBR`、`UniversalFragmentBlinnPhong`、`LightingPhysicallyBased`を、.shaderの中でも自作.hlslの中でも自分で呼ばない。元のShaderが自前の照明を計算している場合は、書き換えず報告する（振り分けC）。
11. 元にあるPassの`LightMode`は変えない。`ShadowCaster`と`Meta`のPassは、ワープされずにそのまま残る（影とベイクはワープの対象外）。
    `UniversalGBuffer`（Deferred）だけの構成は拒否されるので、その構成なら書き換えずに報告する。
12. `UsePass`が見つかったら、書き換えず、借りているPassを列挙して報告する。`Dependency`が見つかったら、書き換えず、参照先のShader名を列挙して報告する。
    借りたPassはLegacy経路ではワープされない。Forward+のScene BRGでは、UsePassの参照先がOmni対応のShaderLabでないと、sidecarの準備が失敗する（借りたPassがShadowCasterでも、同じ）。この点を報告に書く。
    報告に「借りているPassを自分のShaderへ複写する案がある（変換できるかは未検証）」と添える。
    出力のShaderに、`SetTexture`、`GrabPass`、`Lighting`などの固定機能の命令を残さない。固定機能のPassとHLSLのPassを同じShaderに混ぜない。
13. `GetVertexPositionInputs`が返す`positionWS`を、物理的なワールド位置として使っている箇所（ノイズ、距離、フォグ、影、乱数など）は、変えずに残し、その箇所を列挙して私に報告する。他の規則のための修正（規則5など）は行ってよい。この規則の判定は、列挙したらPASSとする。
14. keywordは、元のものを維持し、不必要に増やさない（variantの数に上限がある）。URPへの移植で必要なkeywordは足してよいが、理由を報告する。通常のMaterialのShaderでは、Radialのためにkeywordを足す必要は無い。URP Renderer FeatureのRender Objectsが上書きに使うShaderは例外で、`#pragma multi_compile _ DOTS_INSTANCING_ON`か`#pragma multi_compile DOTS_INSTANCING_ON`のどちらかが要る。その場合は書き換えず、人が判断すると報告する。

# 状況別の振り分け（先に判定して、その結果を報告する）
判定の順は、H → F → G → D → E → B → C → A とする。最初に当たったものを採る。UsePassまたはDependencyが見つかったら、どの振り分けでも、書き換えず報告する（規則12）。

- H. `_RadialGlobal_UseRadialTransform`をPropertyとして宣言している（Radialの変換を自前で実装した上級経路）: 書き換えず、「Omniは深度・照明の契約を検査しない上級経路で、変換も検証もしない」と報告する。
  `RadialInject.hlsl`をincludeしているだけでPropertyの宣言が無いものは、書き換えず、「Radialの手書き実装として扱われうる。Omniは契約を検査しないので、変換の結果は未確認」と報告する。
- F. 2D、Deferred専用、HDRP専用: 書き換えず、対応できない理由を報告する。HDRP専用はサポート外で、報告だけにする（HDRP用の書き換えを提案しない）。
- G. 次のどちらか。
  - TextMesh ProのShaderLab: 書き換えず、報告に「TMP_SDF-URPのLit／UnlitのShader Graphを使うか、代わりのShaderを登録する」という選択肢を添える。
  - 手書きの全画面（ポスト／Blit）のうち、URPのポスト用ヘッダ（`PostProcessing/Common.hlsl`など）を使うもの: 書き換えず、報告に「Shader GraphのFullscreenへ移す」という選択肢を添える。代わりのShaderの登録は、全画面の解決にならない。Core.hlslとフック名だけで書いた全画面Passは、変換されてワープが入るので、ここには当たらず、Aとして扱う。見た目の確認が必要だと報告する。
- D. 画素ごとの深度が要る（レイマーチ、体積、殻メッシュの光線追跡）、またはSceneの深度バッファ（`SampleSceneDepth`など）を読む: Shaderを書き換えず、理由を報告する（Shader GraphのFullscreenやScene Depthノードなどを、人が選ぶ）。
- E. 色を書かない固定機能で、次の**すべて**を満たすもの: 全PassがColorMask 0（定数）、命令は描画状態（Cull／ZWrite／ZTest／ZClip／Offset／Blend／BlendOp／ColorMask／AlphaToMask／Conservative／Stencil）とName／Tags／LODだけ、
  Offsetは0, 0、AlphaToMaskはOff、LightModeは無指定かSRPDefaultUnlit／UniversalForward／UniversalForwardOnly、RenderPipelineタグは無いかURP、Categoryは使わない:
  書き換えず、「Omniが自動で変換する。ただしステンシルの実描画は未確認なので、人が確かめる」と報告する。
  満たさない固定機能は、Eに入れずBへ回す。
- B. 色を書く固定機能（`SetTexture`／`Lighting`／`Color`／`Fog`／`GrabPass`）、またはURP用のSubShaderが無いCGPROGRAM（Built-in形式）、またはEの条件を満たさない固定機能:
  Built-inのShaderはサポート外。**書き換えず、報告だけにする**（別名のShaderを新しく書くこともしない）。
  報告には、見つけた形（`SetTexture`、`Lighting`、`CGPROGRAM`など。どのPassのどの行か）と、人が選べる道（URP用のHLSL Shaderとして人が書き直す、またはShader Graphへ移す）を書く。
- C. インラインの自作Lit（照明を`.shader`の中で自分で計算している、または`UniversalFragmentPBR`などを自分で呼んでいる）:
  書き換えず、報告する。選択肢は「Shader GraphのLitへ移す」か「URPのPassファイルを使う形へ作り直す」で、作り直しは人が判断する。
- A. 上のどれにも当たらない通常のURP HLSL（頂点を自前の行列で作っているものも含む）: 規則に合わない箇所（特に規則5）だけ、最小に直す。すでに規則を満たしているなら、「変更なし」と報告する。

# してはいけないこと
- 関数名、Property名、includeのパスを、記憶や推測で補わない。確かでないものは使わず、報告する。
- 「動く」「コンパイルできる」と断言しない。あなたはUnityでコンパイルしていません。
- 規則のFAILが1つでもあるなら、Shaderを出さない。報告だけにし、FAILの規則と理由を書く。検証できない項目は、UNKNOWNとして明記し、黙って通さない。
- 個人のパスやマシン固有の情報を書かない。

# 出力の形式
1. 振り分けの結果（A〜Hのどれか、判定の順で最初に当たったもの、理由）。
2. Shaderを出すのは、規則のFAILが1つも無く、かつ、Aで変更があった場合に限る。それ以外（B、C、D、E、F、G、H、Aで変更なし、規則のFAILで断念した場合）は、Shaderを出さず、「書き換えない」または「変更なし」と書く。
   Shaderを出す場合は、書き換えたShaderの全文（変更が必要なら、自作.hlslも全文）。
3. 元との差分の一覧（何をなぜ変えたか）。Shaderを出した場合だけ。
4. 上の規則1〜14ごとの結果: PASS／FAIL／UNKNOWN／N/A（規則の対象外。固定機能のEや、Shader Graphなど、規則が当たらないもの）。FAILとUNKNOWNには理由を書く。規則のFAILで断念した場合は、FAILの規則と理由を必ず書く。
5. 人が判断すべき箇所: 規則13で列挙した`positionWS`の箇所、規則5でUNKNOWNにした`TransformWorldToHClip`などの使用箇所、規則12で借りているPass（UsePass）と参照先のShader名（Dependency）、規則14の例外（Render Objects）、断念の理由と選択肢。
6. 「Unityで未コンパイル・未実行」であることと、未確認の事項。
````
<!-- omni:ai-prompt end -->

## Omni Managerが足す節

手で貼るときは要りません。Omni Managerが、依頼ごとに必要な節だけを、上のプロンプトの後ろへ足します。

### 結果JSONと作業の進め方

<!-- omni:ai-prompt-manager begin -->
````text
# エージェントとして作業するとき
あなたは私のプロジェクトのファイルを直接読み書きできる。次の順に作業する。
1. 「対象」に書いたファイルを読む。#includeされているURPのファイルも、必要なら読んでよい（編集はしない）。
2. 「状況別の振り分け」で振り分けを決める。
3. 書き換えが必要で、規則のFAILが1つも無いときだけ、「変更してよいファイル」を直接編集して保存する。新しいファイルは、対象と同じフォルダに、拡張子が.shader／.hlsl／.shadergraphのものだけ作ってよい。
4. 書き換えないとき（Aで変更なし、B〜H、規則のFAILで断念した場合）は、ファイルを1つも変更しない。
5. 作業の最後に、「結果JSONの形式」のJSONを、指定のパスへ保存する。結果JSONを書くのは、すべてのファイルの保存が終わった後の、最後の1回だけ。
6. 保存が終わったら、作業を終える。Unityを操作したり、コンパイルや実行を待ったりしない。Omni Managerが保存を検知して、自動で再判定する。
最終の返事は短くする: 振り分けの結果、変更したファイル、人が判断すべき箇所、「Unityで未コンパイル・未実行」であること。Shaderの全文は、ファイルに保存したので返事には書かない。

# チャットで答えるとき
上の「出力の形式」に従って答える。Shader Graphの回答では「Shader Graphの手順書」の指示を優先する。返事の最後に、「結果JSONの形式」のJSONを、```json で囲んだブロック1つとして付ける。ブロックは返事に1つだけにする。JSONの中にコメントや省略記号（...）を書かない。

# 結果JSONの形式
結果は、次のキーを持つJSONオブジェクト1つで書く。キー名と、決まった値の綴りは、ここに書いたとおりにする。
```json
{
  "schema": "omni.ai-conversion-result/1",
  "source": "Assets/Example/Foo.shader",
  "attempt": 1,
  "route": "A",
  "routeReason": "通常のURP HLSL。規則5に合わない箇所だけ直した。",
  "action": "modified",
  "modifiedFiles": ["Assets/Example/Foo.shader"],
  "rules": [
    { "id": 1, "result": "PASS", "reason": "" },
    { "id": 2, "result": "PASS", "reason": "" },
    { "id": 3, "result": "PASS", "reason": "" },
    { "id": 4, "result": "PASS", "reason": "" },
    { "id": 5, "result": "PASS", "reason": "" },
    { "id": 6, "result": "PASS", "reason": "" },
    { "id": 7, "result": "PASS", "reason": "" },
    { "id": 8, "result": "PASS", "reason": "" },
    { "id": 9, "result": "PASS", "reason": "" },
    { "id": 10, "result": "N/A", "reason": "照明のPassファイルを使わない" },
    { "id": 11, "result": "PASS", "reason": "" },
    { "id": 12, "result": "PASS", "reason": "" },
    { "id": 13, "result": "UNKNOWN", "reason": "positionWSをノイズに使っている" },
    { "id": 14, "result": "PASS", "reason": "" }
  ],
  "humanDecisions": [
    { "kind": "positionWS", "location": "Assets/Example/Foo.shader:120", "detail": "positionWSをノイズの座標に使っている" }
  ],
  "unverified": ["Unityで未コンパイル・未実行"],
  "graph": { "mode": "", "customFunctionFiles": [], "steps": [] },
  "experimental": false
}
```
- schema: 上の文字列そのまま。
- source: 「対象」に書いたShaderのパスそのまま。
- attempt: 「今回の状況」に書いた試行回数の数字。
- route: 振り分けの記号1文字（A〜H。実験的な振り分けIが示されている依頼では、Iも）。
- routeReason: その振り分けにした理由。
- action: ファイルを書き換えた（チャットでは、返事にShaderを出した）なら"modified"、書き換えないなら"none"。"none"のとき、modifiedFilesは空にする。
- modifiedFiles: 書き換えた、または新しく作ったファイル。「変更してよいファイル」の中のものか、対象と同じフォルダの新しいファイルだけ。
- rules: 規則1〜14を、1つずつ、ちょうど1回。resultは"PASS"、"FAIL"、"UNKNOWN"、"N/A"のどれか。FAILとUNKNOWNでは、reasonを必ず書く。
- humanDecisions: 人が判断すべき箇所。kindは分類（例: "positionWS"、"usePass"、"dependency"、"silent-warp"、"render-objects"、"lighting"、"other"）、locationは"ファイルのパス:行"、detailは内容。
- unverified: 確かめられていない事項を、1事項1文字列で。
- graph: Shader Graphのときだけ使う。modeは"direct"（.shadergraphを直接編集した）か"manual"（手順書にした）、customFunctionFilesはCustom Function Nodeの.hlsl、stepsは手順書の手順（1手順1文字列）。Shader Graphでなければ、modeを""、customFunctionFilesとstepsを空にする。
- experimental: 実験的な振り分けIを使ったときだけtrue。
- パスは、プロジェクトからの相対パスで、区切りは/。絶対パス、..、バックスラッシュ、ドライブ名、個人のフォルダ名は書かない。

# Shader Graphの視線の直し方
視線を使う箇所の直し方。直接編集するときも、手順書にするときも、これに従う。
- 第一案（勧める）: Custom Function Nodeの中で`_WorldSpaceCameraPos`などから視線を作っているなら、そのノードにVector3の入力を足し、その入力へ、WorldのView Directionノードをつなぐ。Omniは、そのView Directionノードを論理視線へ自動で差し替える。Radialの関数を自分で書くことにはならない。
- 第二案（第一案が使えないときだけ。画素段（fragment）に限る）: `#ifdef OMNI_RADIAL_WARP_NODE_INCLUDED`で囲んだ分岐。この分岐は、頂点段では、includeの順のせいで黙って効かない。頂点段のCustom Function Nodeには使わない。
- G3がSub Graph内のWorld空間のView Directionを検出したら、次の操作を1項目ずつ書く。該当のSub GraphにVector3入力を追加する。元のView Directionがつながっていたノードの入力（診断や接続からMultiplyのAと分かる場合は「MultiplyのA」）を、新しいVector3入力の出力につなぎ替える。Sub Graph内の古いView Directionノードを削除する。Omniは出力が未接続の古いView Directionも検出する。親GraphにView Directionノードを追加する。SpaceをWorldにする。その出力をSub Graphノードの新しい入力につなぐ。変更した各Graphを保存し、Omni Managerで対象を再判定する。
- 対象のSub Graphが共有されている場合は、GUIDや依存関係から利用先を確認する。共有編集で他の利用先の互換性が崩れるなら対象専用の複製を使う。依頼が新しい.shadersubgraphの作成を許可していなければ、共有資産を編集せず「Shader Graphの手順書」の形で返す。手順には、複製する資産、親Graphでその複製に差し替える箇所、既存接続の引き継ぎと新しい視線入力、保存と再判定を含める。未確認の利用先やポートはhumanDecisionsまたはunverifiedに書き、確認済みの操作もgraph.stepsに残す。
- View Vector、TangentのView Direction、Parallaxなど、置き換えでノードの意味が変わり、同じ動作を保つ直し方が分からない箇所は、人が判断すべき箇所に書く。

# Shader Graphを直接編集するとき
対象は.shadergraph（JSON）。規則1〜14はShaderLab用なので、Custom Function Nodeの自作.hlslに当たるもの（規則4、5、6、13など）だけ適用し、当たらないものはN/Aにする。
1. 「Omniが機械判定する条件」のG1〜G5と、「今回の状況」の失敗の理由、Graphのノード要約から、直す箇所を決める。ファイルを読めるエージェントは実際のノードと接続を確認し、変更前に共有Sub Graphの利用先と依頼の編集範囲を照合する。直し方は、「Shader Graphの視線の直し方」に従う。
2. .shadergraphのJSONを直接編集するときは、JSONを壊さない: 新しいオブジェクトのm_ObjectIdは、既存と重複しない新しいGUID（ハイフンなしの32桁の16進）にする。ノード、スロット、エッジ（m_Edges）は、既存のものと同じ形で書く。参照されなくなったオブジェクトを残さない。関係ないノードの位置、名前、Propertyの参照名は変えない。
3. 形式を確認できない編集や、互換性を保つために許可外の新規.shadersubgraphが必要な編集は、実施前に手順書へ切り替える。ファイルを変更せず、「Shader Graphの手順書」と同じ形式の結果JSONを返す（actionは"none"、modifiedFilesは空、graph.modeは"manual"、graph.stepsに具体的な操作）。エージェントは、切り替えた場合も指定先のresult.jsonに結果を書く。
4. 結果JSONのgraph.modeは"direct"にし、Custom Function Nodeの.hlslを変更したら、graph.customFunctionFilesに書く。

# Shader Graphの手順書
この節は、作業の形が手順書のとき、または直接編集から手順書に切り替えるときに使う。
Graphのファイルは編集しない（Custom Function Nodeの.hlslの編集も、人の手順として書く）。人がShader Graphエディタで行う順番にgraph.stepsへ書く。Managerが番号を付けて表示する。
- 「今回の状況」の診断や「Graphのノード要約」から具体的な直し方が分かる場合は、graph.stepsを必ず埋める。チャットにGraphのJSON本文が含まれていなくても、診断に対象と対処が示されていれば、分かる範囲を操作手順にする。対象のファイル一覧は編集範囲を示す。診断で指されたSub Graphに必要な手順は、編集に必要な確認とともに提示できる。
- 1手順は1つの操作にする（「ノードAを追加する」「ノードAの出力Xを、ノードBの入力Yにつなぐ」）。対象のGraphやSub Graphをパスで特定し、確認できたノード名とポート名をShader Graphの表示どおりに書く。名前が分からない既存ポートは、元の接続をたどって特定する方法を書く。最後に保存とOmni Managerでの再判定を別々の項目に書く。
- 視線を使う箇所の直し方は、「Shader Graphの視線の直し方」に従う。Vector3の入力を足したCustom Function Nodeには、変更後の.hlslの全文も添える。
- 確認できない箇所はunverifiedに、利用者の判断が必要な箇所はhumanDecisionsに書く。根拠のある修正手順はその場合もgraph.stepsに残す。graph.stepsを空にするのは、修正が不要か、根拠のある修正手順を1つも示せない場合に限る。
- 結果JSONは、actionを"none"、modifiedFilesを空、graph.modeを"manual"にし、手順を1手順1文字列でgraph.stepsに入れる（返事の本文にも同じ手順を書く）。
````
<!-- omni:ai-prompt-manager end -->

### 実験的な振り分け

<!-- omni:ai-prompt-experimental begin -->
````text
# 実験的な振り分けI
この依頼では、実験的な振り分けIを使う。判定の順は I → H → F → G → D → E → B → C → A とし、上の振り分けFの「Deferred専用」に当たるものは、Fではなく次のIとして扱う（2DとHDRP専用は、Fのまま、報告だけにする）。
- I. （実験的）`UniversalGBuffer`（Deferred）のPassだけを持ち、`UniversalForward`／`UniversalForwardOnly`のPassが無い、URPの自作Shader:
  規則11の「書き換えずに報告する」の例外として、`UniversalForward`のPassを1つ足す。
  - 足すPassの`LightMode`は`UniversalForward`にし、Nameは既存のPassと重ならない名前にする。足すPassにも規則1〜9を適用する。
  - 頂点側は、GBuffer Passと同じ頂点関数と入力structの形にする。Properties、UnityPerMaterial、描画状態（Cull／ZWrite／ZTest／Blendなど）は、GBuffer Passと同じにする。
  - fragmentは、GBuffer Passが計算している表面（ベース色、法線、エミッション、スムースネス、メタリックなど）から、色を1つ返す。照明は、規則10に従って、URPのPassファイルを使う形にできるときだけ使う。できないときは、照明を再現せず（ベース色とエミッションだけ）、見た目が変わることを「人が判断すべき箇所」にkind "lighting"で書く。
  - 元のGBuffer Pass、ShadowCaster、DepthOnly、Metaなど、既にあるPassは変更しない。
  - 結果JSONは、routeを"I"、experimentalをtrueにする。出力の形式の1では、振り分けの結果にIも使ってよい。
````
<!-- omni:ai-prompt-experimental end -->

## 上級経路について

このプロンプトは、「Omniの変換器が通せるURP HLSLに整える」経路だけを扱います。`_RadialGlobal_UseRadialTransform`をPropertyとして宣言し、Radialの関数を直接呼んで、Radialの変換を自分で実装した手書きのShaderは、変換器も検証器も深度・照明の契約を検査しない経路です（宣言があるShaderは、変換の生成と検証の対象から外れ、そのまま使われます。Scene BRGのsidecar生成だけは、本文を書き換えます）。このプロンプトでは、振り分けHとして報告させ、書き換えさせません。必要なときは、`ShaderApi.md`の契約を読んで、人が責任を持って書いてください。
