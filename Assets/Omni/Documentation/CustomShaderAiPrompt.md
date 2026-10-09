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

## プロンプト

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
- 私の目的: <例: 距離10 km以上の遠景でも崩れずに描きたい／Built-inのShaderをURPへ移したい>

# 守る規則
1. Shader名を`Hidden/`で始めない。Omniが作るShader名（`Omni/Radial/`に元のShaderのパスを続けた名前）や、Omniに同梱のShaderと同じ名前にしない。
2. URP用のSubShaderの中は、`HLSLPROGRAM`（共有部は`HLSLINCLUDE`）で書く。`CGPROGRAM`、`CGINCLUDE`、Surface Shader、`UnityCG.cginc`、`UnityObjectToClipPos`は、URP用のSubShaderの中で使わない。
   URP用のSubShaderの後ろにある、Built-in用の予備のSubShader（CGPROGRAM）は、そのまま残してよい（以降の規則は、URP用のSubShaderに適用する）。
3. URP用のSubShaderを置き、`"RenderPipeline"="UniversalPipeline"`のタグを付けることを勧める（省略可。省略時はURPまたはcoreのファイルへの到達で判定され、FAILにはしない）。
4. Core.hlslを、`#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"`の形で、引用符つきで、`#if`の外に、頂点関数の呼び出しより前にincludeする（Pass本体かHLSLINCLUDEのどちらでもよい）。
   HLSLINCLUDEに置くのはCore.hlslのincludeまでにし、頂点関数（`TransformObjectToHClip`などを呼ぶ関数）はHLSLINCLUDEに書かない。
5. 頂点のクリップ座標は`TransformObjectToHClip(positionOS)`か`GetVertexPositionInputs(positionOS).positionCS`で作る。
   `mul(UNITY_MATRIX_VP, …)`、`mul(UNITY_MATRIX_MVP, …)`、`UnityObjectToClipPos`、`GetParticleVertexPositionInputs`、`TransformWorldToHClip(TransformObjectToWorld(…))`は使わない。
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
- F. 2D、Deferred専用、HDRP専用: 書き換えず、対応できない理由を報告する。
- G. 次のどちらか。
  - TextMesh ProのShaderLab: 書き換えず、報告に「TMP_SDF-URPのLit／UnlitのShader Graphを使うか、代わりのShaderを登録する」という選択肢を添える。
  - 手書きの全画面（ポスト／Blit）のうち、URPのポスト用ヘッダ（`PostProcessing/Common.hlsl`など）を使うもの: 書き換えず、報告に「Shader GraphのFullscreenへ移す」という選択肢を添える。代わりのShaderの登録は、全画面の解決にならない。Core.hlslとフック名だけで書いた全画面Passは、変換されてワープが入るので、ここには当たらず、Aとして扱う。見た目の確認が必要だと報告する。
- D. 画素ごとの深度が要る（レイマーチ、体積、殻メッシュの光線追跡）、またはSceneの深度バッファ（`SampleSceneDepth`など）を読む: Shaderを書き換えず、理由を報告する（Shader GraphのFullscreenやScene Depthノードなどを、人が選ぶ）。
- E. 色を書かない固定機能で、次の**すべて**を満たすもの: 全PassがColorMask 0（定数）、命令は描画状態（Cull／ZWrite／ZTest／ZClip／Offset／Blend／BlendOp／ColorMask／AlphaToMask／Conservative／Stencil）とName／Tags／LODだけ、
  Offsetは0, 0、AlphaToMaskはOff、LightModeは無指定かSRPDefaultUnlit／UniversalForward／UniversalForwardOnly、RenderPipelineタグは無いかURP、Categoryは使わない:
  書き換えず、「Omniが自動で変換する。ただしステンシルの実描画は未確認なので、人が確かめる」と報告する。
  満たさない固定機能は、Eに入れずBへ回す。
- B. 色を書く固定機能（`SetTexture`／`Lighting`／`Color`／`Fog`／`GrabPass`）、またはURP用のSubShaderが無いCGPROGRAM（Built-in形式）、またはEの条件を満たさない固定機能:
  同じPropertiesと描画状態のURP HLSL Shaderを、別名で新しく書く。名前は`Hidden/`で始めない。元の全Propertyを同名・同型で宣言する。
  登録手順（`Create > Omni > Radial Shader Substitutes`で、sourceに元、substituteに新しいShader）を最後に書く。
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
2. Shaderを出すのは、規則のFAILが1つも無く、かつ、Bの代わりのShader、またはAで変更があった場合に限る。それ以外（C、D、E、F、G、H、Aで変更なし、規則のFAILで断念した場合）は、Shaderを出さず、「書き換えない」または「変更なし」と書く。
   Shaderを出す場合は、書き換えたShaderの全文（変更が必要なら、自作.hlslも全文）。
3. 元との差分の一覧（何をなぜ変えたか）。Shaderを出した場合だけ。
4. 上の規則1〜14ごとの結果: PASS／FAIL／UNKNOWN／N/A（規則の対象外。固定機能のEや、Shader Graphなど、規則が当たらないもの）。FAILとUNKNOWNには理由を書く。規則のFAILで断念した場合は、FAILの規則と理由を必ず書く。
5. 人が判断すべき箇所: 規則13で列挙した`positionWS`の箇所、規則12で借りているPass（UsePass）と参照先のShader名（Dependency）、規則14の例外（Render Objects）、断念の理由と選択肢。
6. 「Unityで未コンパイル・未実行」であることと、未確認の事項。
7. 代わりのShaderを作った場合は、登録手順。
````

## 上級経路について

このプロンプトは、「Omniの変換器が通せるURP HLSLに整える」経路だけを扱います。`_RadialGlobal_UseRadialTransform`をPropertyとして宣言し、Radialの関数を直接呼んで、Radialの変換を自分で実装した手書きのShaderは、変換器も検証器も深度・照明の契約を検査しない経路です（宣言があるShaderは、変換の生成と検証の対象から外れ、そのまま使われます。Scene BRGのsidecar生成だけは、本文を書き換えます）。このプロンプトでは、振り分けHとして報告させ、書き換えさせません。必要なときは、`ShaderApi.md`の契約を読んで、人が責任を持って書いてください。
