# 自作Shaderを対数描画に対応させるガイド

自分で書いたShader（ShaderLab／HLSL、Shader Graph）をOmniの対数描画（Radial）で正しく描くための手引きです。
次の順に読んでください。

1. 「どの方法を選ぶか」（振り分け表）で、自分のShaderの種類を確かめる。
2. 手書きShaderなら「手書きShaderの書き方」、Shader Graphなら「Shader Graphの書き方」を読む。
3. 変換できないときは「変換できないときの対処」。最後の手段として、AIに書き換えさせる方法があります。Omni ManagerのShadersタブから依頼する方法は「ManagerからAIに変換を依頼する」、手で貼るプロンプトは別紙`CustomShaderAiPrompt.md`です。
4. どの方法でも、最後に「対数に対応したと判断する方法」で確かめる。**変換が通ったことと、対数で正しく描けることは別です。Consoleに診断が無いことは、ワープされたことの証拠になりません。生成されたShaderを開いて確かめてください。**

## このガイドの前提

- 対象は Unity 6000.6／URP 17.6 の **Forward と Forward+** です。Deferred、2D、Built-in Render Pipeline、HDRP の Shader は対象外です。Radialの複製Pass（URPのForward、DepthOnly、DepthNormalsの複製）は Shader Model 4.5 を必要とします（契約の一覧は`ShaderApi.md`）。
- 「変換」とは、対数への切替（Omni Manager上部の「対数レンダリング（Logarithmic Rendering）」）のときにOmniが、元のShaderを書き換えずに、Radial対応の写しを生成することです。Shader・Shader Graphの写しは`Assets/Radial/User/`以下へ（先頭の`Assets/`か`Packages/`を外した相対パスで）、差し替え先になるURPのPassファイルの複製は論理パスを保って`Assets/Radial/Hlsl/`以下へ生成されます。元のファイルは変わりません。標準へ戻すと元のShaderへ戻ります。
- 「変換保証」の判定（保証済み／検査のみ合格／変換不能）が付く対象は、標準のURP Shader 17本とSSAO、URP同梱のShader Graph 5本とDecal、VFX資産、そして TMP_SDF-URP の Shader Graph の一部です。TMP_SDF-URP は、ugui 2.6.0 の原本（Lit／Unlit）と本文が一致する写しだけが判定の対象になり、編集した写しや別の版は自作と同じ扱いで、判定が付きません。このうち「保証済み」になりうるのは、標準のURP ShaderLab 17本、Shader Graph 5本、VFX資産で、Decal、SSAO、TMP_SDF-URP は現在の保証表では「検査のみ合格」止まりです。TextMesh Pro の ShaderLab 版（`TextMeshPro/…`）は変換せず拒否します。**自作のShaderとShader Graphには、この変換保証の判定は付きません。** 代わりに、Omni ManagerのShadersタブが自作Shaderを機械判定して、状態アイコンで示します（「ManagerからAIに変換を依頼する」）。ただし機械判定の合格は、対数で正しく描けることの証明ではないので、対策したあとの確認は、この文書の最後の手順で利用者が行います。
- この文書は、変換器・検証器・生成器のコードと、既存の文書・テストの読み取りから書いています。Unityで一つ一つ動かして確かめたものではありません。「（推測）」は、読み取りからの導出で、実機で確かめていないことです。Shader Graphの画面の名称や操作は、版によって変わるので、Unityで確かめてください。取りこぼしがあるかもしれないので、最後の確認手順を省かないでください。
- Omni Managerの表示は、既定ではEditorの言語に従います。この文書では、日本語の名称に英語の名称を添えます。

## 変換が足すもの

変換が足すものは、Shaderの形と、ワープが実際に注入されたかどうかで変わります。

| Shaderの形 | 足されるもの |
| --- | --- |
| 手書きのPass（`.shader`の中で、URPのPassファイルをincludeしない） | 頂点のワープ。`TransformObjectToHClip`と`GetVertexPositionInputs`に加えて、法線（`GetVertexNormalInputs`、`TransformObjectToWorldNormal`、`TransformObjectToWorldDir`）と視線（`GetWorldSpaceViewDir`、`GetWorldSpaceNormalizeViewDir`）を返す関数も、Radial用の関数へマクロで差し替わります（法線は論理基底、視線は物理視線。これらを使うと、標準と値が変わります）。**基本の`_RadialGlobal_*`（9個）と、各SubShaderの`OmniRadial`タグは、注入の有無にかかわらず足されます。** **ワープが1つ以上のPassに注入されたときに限り**、`_RadialGlobal_UseRadialTransform`を含む転送用のPropertyと、Scene Viewの選択（Picking／SceneSelection）用のPassが足されます。選択用のPassは、注入されたPassを持つSubShaderの、同じ`LightMode`のPassが無い側だけに足され、自分でRadialの深度を書きます。**プログラムを持つ手書きのPassには、画素ごとの深度は足されません**（プログラムを持たない固定機能のPassには、下の表のとおり、深度のプログラムが足されます）。 |
| `.shader`の`HLSLPROGRAM`／`HLSLINCLUDE`に直接書いた`#include`でURPのPassファイル（`LitForwardPass.hlsl`、`UnlitForwardPass.hlsl`、`DepthOnlyPass.hlsl`、各`DepthNormals`など）を読むPass | その`#include`が、Radial版（複製）へ差し替わります。複製は`Assets/Radial/Hlsl/`以下に、元の論理パスを保って生成されます。画素ごとの深度（`SV_Depth`）が入ります（DepthOnly／DepthNormalsも含みます）。物理照明の書き換えは、Lit・SimpleLit・BakedLitのForward、ParticlesのLit・SimpleLitのForward、SpeedTree 7・8、TerrainLitのPassに入ります。UnlitForwardPassとParticlesUnlitには、照明の書き換えは入りません（位置は物理（world）位置に、視線と法線は論理座標に揃えられます）。頂点のワープも、同じように入ります。ただし、Particleの選択・Picking用の`ParticlesEditorPass.hlsl`には、頂点の写像だけが入り、画素ごとの深度（`SV_Depth`）は入りません（`ShaderApi.md`のPickingの深度の契約とは食い違う、未解決の箇所です）。複製対象のURPのPassファイルを`Assets/`または`Packages/`の論理パスで書いたPassでは、`#pragma target`が4.5未満なら4.5へ引き上げられます。相対パスで書いたPassでは、この引き上げは行われないので、`#pragma target 4.5`を自分で書いてください。 |
| 自作の`.hlsl`の中でURPのPassファイルをincludeしている形 | 差し替わりません。この形は、頂点のワープが部分的にしか入らないことがあり、警告の有無も書き方で変わるため、**勧めません**。URPのPassファイルは`.shader`の中で直接includeしてください。 |
| Shader Graph（Lit／Unlit）の物体用Pass | Graphの頂点位置へのワープ、`_RadialGlobal_*`のProperty、View Directionノードの論理視線への差し替え（Lit・Unlit）、Lit Graphで、EmissionブロックがあるときのPBR用の論理視線、Scene Depthの置き換え（条件は下の「Shader Graphの書き方」）。メッシュの面の写像後の深度（`SV_Depth`）は、Graphのノードで指定する深度ではなく、描いたメッシュの面から決まり、Forward、Unlit、DepthOnly、DepthNormals、Scene選択・Pickingのパスに入ります。ShadowCasterとMetaには、ワープも`SV_Depth`も入りません。MotionVectorsとGBufferには、ワープは入りますが`SV_Depth`は入りません。MotionVectorsの現在と前フレームの位置は、手書きShaderと同じ写像後の位置から作ります。このため、MotionVectorsのPassで動くCustom Functionの中では、`UNITY_PREV_MATRIX_M`、`_PrevViewProjMatrix`、`_NonJitteredViewProjMatrix`を直接使わないでください（Omniが別の計算へ差し替えているので、違う値になります）。 |
| 色を書かない固定機能（Stencil専用など） | 頂点と画素ごとの深度のプログラム |
| `LightMode`が`UniversalGBuffer`のPass（手書きShaderLabの場合） | `LightMode`が`OmniRadialUnsupportedGBuffer`へ変わります（Deferredは対象外です）。Shader Graph（Lit）のGBuffer Passは改名されず、そのまま残ります。 |
| MotionVectorsのPass | そのPass自身にワープが注入され、URPの`ObjectMotionVectors.hlsl`（`ShaderLibrary/`、またはURP 17.7の`Shaders/Utils/`）をincludeしている場合、そのincludeが差し替わります。URPのそれ以外の場所にある同名のファイルは、変換のエラーになります（Radial＋Scene BRGの画像では未検証です） |

自前の深度計算（レイマーチなど）や、Shaderが読む深度バッファの値の補正は、手書きShaderには足されません。

## どの方法を選ぶか（振り分け表）

新しく効果を作るなら、**Shader Graph（Lit／Unlit／Fullscreen／Decal）を第一選択**にしてください。Shader Graphの変換は、Graphの構造への機械的な注入（頂点位置、視線）で済み、手書きShaderLabに多い次の失敗が起きにくいためです: 自前の行列計算に変換が届かない、条件付きincludeで届かない、自作のLitが照明の契約を証明できず拒否される。ただし、この勧めは文書の記述と失敗の種類の数からの判断で、変換の成功率を実測して比べた記録はありません。

| 自作Shaderの種類 | 選ぶ方法 | 理由・注意 |
| --- | --- | --- |
| URPのHLSLPROGRAM（Unlit、エフェクト系）。Core.hlslをincludeし、頂点を`TransformObjectToHClip`／`GetVertexPositionInputs`で作り、Texture／Sampler以外の全PropertyがUnityPerMaterial内 | 自動変換に任せる。確認だけ行う | 頂点のワープと選択用のPassが付きます。画素ごとの深度は付きません。大きな1枚の面は崩れることがあります |
| URPのHLSLだが、頂点を自前の行列で作る（`mul(UNITY_MATRIX_VP, …)`、`mul(UNITY_MATRIX_MVP, …)`、`TransformWorldToHClip(TransformObjectToWorld(…))`） | 書き方を直す（下の規則5へ） | 自前の行列で作ったクリップ座標は、ワープされません。Consoleに警告が出ることがありますが、**出ないことも多く**（下の「静かに残る場合」）、特に`TransformWorldToHClip`の形は警告が出ません |
| インラインの自作URP Lit（照明を`.shader`の本文で自分で計算、または`UniversalFragmentPBR`などを自分で呼ぶ） | URPのPassファイルをincludeする形へ直す、Shader GraphのLitへ移す、またはUnlitで書く | `UniversalFragmentPBR`、`UniversalFragmentBlinnPhong`、`LightingPhysicallyBased`を自分で呼ぶと、自作の`.hlsl`の中でも拒否されます。点光源（`GetAdditionalLight`）や影（`TransformWorldToShadowCoord`、引数のある`GetMainLight`）を自分で使う照明も同じです。影なしの`GetMainLight()`だけなら変換できます。 |
| URP用のSubShaderを持つShaderに、Built-in用の予備のSubShader（CGPROGRAM）が後ろに付いている | そのまま使える（URP側のPassが規則を満たすこと） | 予備のSubShaderは、検証を通り、ワープされずに残ります |
| CGPROGRAM／Surface Shader／`UnityCG.cginc`だけのBuilt-in形式 | Shader Graphへ移す（第一選択）。重ければAIに別名のURP HLSLを書かせ、代わりのShaderとして登録する | 拒否されます。元のShaderは変更されません |
| 色を書く固定機能（`SetTexture`、`Lighting`、`Color`、`Fog`、`GrabPass`） | 同じPropertiesと描画状態のURP HLSL Shaderを別に作り、代わりのShaderとして登録する | 拒否されます |
| 色を書かない固定機能（Stencil専用など。全PassがColorMask 0で、下の条件を満たす） | 自動変換に任せる。確認だけ行う | 変換器が頂点と深度のプログラムを足します。ステンシルの位置の実描画は、まだ実機で確かめていません |
| 画素ごとの深度が必須（レイマーチ、体積、殻メッシュの光線追跡） | Shader GraphのFullscreen（Depth Write）を検討する。足りなければ上級経路（Radialの変換を手で実装する経路。`CustomShaderAiPrompt.md`の「上級経路について」を参照。人が責任を持って書く） | 利用者自身のPassが計算する深度は、手書きの変換では足されません。Lit／UnlitのGraphも、ノードで画素ごとの深度を指定できません |
| 手書きShaderでSceneの深度バッファ（`SampleSceneDepth`など）を読む | Shader GraphのScene Depthノードで作る | 手書きShaderの深度の読み取りは補正されません。Radialの深度バッファには、写像後の深度が入ります（不整合になる可能性が高いです。推測） |
| 手書きの全画面（ポスト／Blit） | URPのポスト用ヘッダ（`PostProcessing/Common.hlsl`など）を使う形は、Shader GraphのFullscreenへ移す。Core.hlslとフック名だけで書いた全画面Passは変換されてワープが入りますが、診断は出ないので、見た目の確認が必要です | `Blit.hlsl`だけの形は警告だけで、ワープされません。ポスト用ヘッダに届くPassは変換されません |
| 2D、Deferred専用、HDRP／他パイプライン専用 | 対応できません。Deferred専用のURP自作Shaderだけは、実験的機能（β）でAIにForward Passを足させる試みができます（「ManagerからAIに変換を依頼する」の「Deferredの実験（β）」） | 対象外です。HDRPとBuilt-in形式はサポート外で、AIも書き換えず報告するだけです |
| TextMesh ProのShaderLab（`TextMeshPro/…`。既定の3Dの文字は、切り替えのときにOmniの対数用の文字Shaderへ自動で替わります） | TMP_SDF-URPのLit／UnlitのShader Graphを使う、または代わりのShaderを登録する | 変換せず、案内つきで拒否されます |

## 手書きShaderの書き方

Omniの変換は、URPが頂点位置を作る関数（`TransformObjectToHClip`、`GetVertexPositionInputs`）の呼び出しに、対数のワープを差し込む方式です。**その関数経由で頂点を作っていれば、自動で変換できます。**

### 必ず守る

1. Shader名を`Hidden/`で始めない。内部の道具として扱われ、変換の対象外になります（代わりのShaderにも使えません）。また、変換が作るShaderの名前（`Omni/Radial/`で始まる名前）や、Omniに同梱のShaderと同じ名前を避けてください。標準のURP Shaderから作る対数版と同じ内部名で別のGUIDのShaderを参照するMaterialは、切替で拒否されます。それ以外の名前の衝突は検出されません。
2. 描画コードは`HLSLPROGRAM`（共有部は`HLSLINCLUDE`）で書く。URP用のSubShaderの中では、`CGPROGRAM`、`CGINCLUDE`、Surface Shader（`#pragma surface`）、`UnityCG.cginc`、`UnityObjectToClipPos`を使いません。（`UnityObjectToClipPos`はURPのHLSLには定義が無く、使うと通常はコンパイルエラーになります。）
3. URP用のSubShaderを置き、`"RenderPipeline"="UniversalPipeline"`を付けることを勧めます。タグを省くこともできます。その場合の判定は、いずれかのPassのincludeがURPまたはcoreのパッケージのファイルに届くかで行われ、届かないHLSLは拒否されます（フック名の`#define`／`#undef`があるHLSLは、届いたものとして扱われ、拒否されずにError診断付きで生成されることがあります（稀な形））。Core.hlslに届かず、`Blit.hlsl`など別のcoreのファイルだけに届くPassでは、警告だけで通り、ワープはされません。Built-in用の予備SubShaderを後ろに並べるのは構いません。
4. Core.hlslを、`#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"`の形で、**引用符つきで、`#if`の外に**、頂点関数の呼び出しより前にincludeする。Pass本体でも`HLSLINCLUDE`でも構いません（Core.hlslを無条件に含むURPのヘッダ、例えば`LitInput.hlsl`経由でも認識されます）。`<…>`の形や、`#if`の中だけのincludeは認識されません。`HLSLINCLUDE`に置くのはCore.hlslのincludeまでにし、頂点関数（`TransformObjectToHClip`などを呼ぶ関数）は`HLSLINCLUDE`に書かないでください（推測。`HLSLINCLUDE`の中の関数本体は、差し替えより前に展開されるため、ワープされないおそれがあります。この形のテストはまだありません）。
5. 頂点のクリップ座標は`TransformObjectToHClip(positionOS)`か`GetVertexPositionInputs(positionOS).positionCS`で作る。ただし、`ShadowCaster`と`Meta`のPassはワープの対象外で、元のクリップ変換（例: `TransformWorldToHClip(ApplyShadowBias(…))`）をそのまま残してください。次の書き方はワープされません: `mul(UNITY_MATRIX_VP, …)`、`mul(UNITY_MATRIX_MVP, …)`、`UnityObjectToClipPos`、`TransformWorldToHClip(TransformObjectToWorld(…))`。**`TransformWorldToHClip`は、変換が「頂点関数の呼び出し」として数えるのに、手書きのShaderでは再定義しないので、診断なしでワープされないまま残ります。** `GetParticleVertexPositionInputs`は使わないでください。URP自身のParticleのPassでは、Omniが専用の書き換えで`GetVertexPositionInputs`へ置き換えて変換しますが、その書き換えは自作のShaderには適用されず、マクロも届かないため、ワープされないおそれがあります（推測）。
6. `GetVertexPositionInputs`、`TransformObjectToHClip`、`TransformWorldToHClip`を`#define`／`#undef`しない。Pass本体、またはそのPassがincludeするファイルに書くと、そのPassへの注入が止まり、ConsoleにErrorが出ます（Shader全体の生成は続き、そのPassはワープされません）。`HLSLINCLUDE`の中の`#define`は検出されないので、どこにも書かないでください。
7. Texture／Sampler以外の全Property（`_ST`、`_TexelSize`を含む）を`CBUFFER_START(UnityPerMaterial)`に入れ、全Passで同じ宣言にする（Texture／Samplerは、URPの形のとおり、cbufferの外に置きます）。外に置くと、Scene BRG（BatchRendererGroup）で描画されないことがあります（Unity側の挙動で、Omniは検出しません。変換の準備でも検出されません）。描画されないときは、Materialのプロパティの配置を確かめてください。

### 書き方の指針

- `#pragma target 4.5`を各Passに書くことを勧めます。Omniは、Omniが複製するURPのPassファイル（Forward・DepthOnly・DepthNormals・Particles・SpeedTree・TerrainLitの一覧）を論理パスで含むPassに限り、そのPass本文の4.5未満の`#pragma target`を4.5へ引き上げます（4.5以上は変えません）。それ以外のPass（ShadowCasterやMetaなどの一覧外のPassを含む）の`#pragma target`には触れず、検査もしません（省略してもFAILにはなりません）。Scene BRG用の写しでは、Shader全体の2.0〜4.0の指定が4.5へ置き換わるので、自前のPassも4.5になります（Radialの複製Passが4.5を必要とするため）。
- `#pragma vertex 名前`は単独の行に書く。頂点関数は`戻り値型 名前(型 引数)`の1引数の形にする。入力のstructは同じ`HLSLPROGRAM`の中に置くか、`UNITY_VERTEX_INPUT_INSTANCE_ID`を自分で持たせます（Scene BRG用の書き換えがこの形を前提にします）。
- 自前の`#include`は、`Assets/…`か`Packages/…`の論理パスで書くのが確実です。`.shader`の中の相対パスは、変換が論理パスへ書き換えます。自作`.hlsl`の中の相対パスは、そのファイル自身のフォルダを基準に解決されます（書き換えられません）。自作のHLSLは複製されず、元のファイルがそのまま使われます。
- Core.hlslのincludeと頂点関数の呼び出しを、1つの外部`.hlsl`に閉じ込めない（Core.hlslを先にincludeし、その後に頂点関数を含むファイルをincludeします）。挿入位置が無くなり、そのPassはワープされません。
- 照明が要るPassは、`.shader`の中で、URPの`LitForwardPass.hlsl`／`SimpleLitForwardPass.hlsl`／`BakedLitForwardPass.hlsl`／`UnlitForwardPass.hlsl`（と、対応する`DepthOnlyPass.hlsl`／`DepthNormals`）を直接includeする構成にします（自作`.hlsl`経由では、差し替わりません）。照明が不要なら、Unlitで書いてください。自作の照明へ正しい位置は渡せないので、点光源や影を自分で計算するPassは拒否されます。影なしの`GetMainLight()`のように、位置を使わない照明は変換できます。
- `GetVertexPositionInputs`が返す`positionWS`は、Radialでは「カメラ相対の、写像後の値」で、物理的なワールド位置ではありません。ノイズ、距離、フォグ、影、乱数など、ワールド位置に依存する計算に使っていたら、人が確認してください（自動では直せません）。法線・視線の関数（上の表）の値も、標準と変わります。
- `ShadowCaster`と`Meta`の`LightMode`のPassは、ワープされず、そのまま残ります（影とベイクはワープ対象外です）。`UniversalGBuffer`だけの構成（Deferred）は拒否されます。その他の`LightMode`（独自の名前を含む）のPassは、通常のPassとして注入の対象です。
- `#pragma multi_compile`／`shader_feature`の組を増やしすぎない（Radialの Player Build は、1つのPass・stageあたり8,192、累計100,000のvariantで止まります）。
- `UsePass`と`Dependency`で別のShaderを借りない。借り先が標準のURP Shaderなど対数版でない`UsePass`は、借りたPassを変換の外に置き、ワープされずに描かれます（Legacy経路）。`Dependency`は、参照先のShaderを複製しないため、その参照先で描かれる部分が未ワープになりえます（標準のTerrainLitは、閉包生成器が参照を書き換えるので対象外です。自作のShaderが別のShaderを参照する場合の話です）。どちらも情報のログ（Debug.Log）が1件出ます。Scene BRG（Forward+）では、`UsePass`の参照先がOmniの対数ShaderLabなら参照がBRG版へ書き換えられ、そうでなければsidecarの準備が失敗し、Scene BRGタブに失敗が出ます（URPのLitのShadowCasterを借りているShaderも、この失敗に当たります）。借りるPassは、自分のShaderへ複写してください（複写して変換できることは、この文書では確かめていません。推測）。
- プログラムを持つPassと、プログラムを持たない固定機能のPassを、同じShaderに混ぜない。固定機能側は警告なしで、ワープされないまま残ります。
- 1枚の大きな面が大きく歪むと、被覆と深度が崩れることがあります（推測。実験の記録はありません）。面を分割して作るのが安全です。

### 固定機能のShaderが自動で変換される条件

次の**すべて**を満たすときだけ、変換器がプログラムを足して変換します。満たさなければ、理由つきで拒否されます。

- すべてのPassが色を書かない（`ColorMask 0`の定数）。
- 命令は、描画の状態（`Cull`、`ZWrite`、`ZTest`、`ZClip`、`Offset 0, 0`、`Blend`、`BlendOp`、`ColorMask`、`AlphaToMask Off`、`Conservative`、`Stencil`）と`Name`／`Tags`／`LOD`だけ。
- `LightMode`は無指定か、`SRPDefaultUnlit`／`UniversalForward`／`UniversalForwardOnly`。`RenderPipeline`タグは無いか、URP。`Category`は使わない。

### 代わりのShaderを登録する

変換できないShader（色を書く固定機能、Built-in形式など）は、同じ見た目を作るURP HLSL Shaderを別に書き、**代わりのShader**として登録できます。

1. 元のShaderと同じ、全Propertyを同名・同型（FloatとRangeは同種）で宣言したURP HLSL Shaderを別名で作る。名前を`Hidden/`で始めない。通常のURP検証（上の規則）を満たす。
2. `Create > Omni > Radial Shader Substitutes`で資産を作り、元（source）と代わり（substitute）を登録する。
3. 対数へ切り替える。Omniは代わりのShaderからRadial版を生成し、元のShaderは変更しません。標準へ戻すと元のShaderへ戻ります。

**この登録が効くのは、`Assets/`か`Packages/`にある自作のShader（固定機能の`.shader`など）だけです。** Unityに内蔵のShader（`Legacy Shaders/…`、`Library/unity_builtin_extra`にあるもの。例: `Legacy Shaders/Particles/Alpha Blended`）を使うMaterialは、切替が内蔵Shaderの対応表（カタログ）だけを調べ、この登録を見ません。Boat Attack の移行試験（2026-10-11）で、登録しても診断表示のままになることを確かめました。このMaterialは、URP HLSLで同じPropertyを持つShaderを書き、**Material側のShaderをそのShaderへ置き換えて**ください（Materialがプロジェクトの`Assets/`にある場合）。Built-in形式の扱いは「サポート外」で、AI変換依頼の対象にもなりません。

## Shader Graphの書き方

- Targetは**Universal**にし、LitかUnlitで作る（画面全体はFullscreen、投影はDecal）。Universalの Material が Canvas／UI、Sprite 系、およびHDRPやBuilt-in専用のTargetは変換されず、診断表示になります。対数を使うPlayer Buildは、変換の診断が残っている（診断の記録が1件でもある、またはBuild Sceneに診断用のShaderを使うMaterialがある）と止まります。標準レンダリングのビルドは、この検査の対象外です。
- Lit Graphは**Emissionブロックを消さない**。消しても変換は止まらず、警告も出ませんが、頂点のワープは入ったままで、PBR用の論理視線だけが注入されず、物理の視線のまま残ります。FullscreenとDecalについては、次を満たさないと変換が止まります。Fullscreenは**Base Colorブロック（内部名 BaseColor）を消さない**。Depth Writeを有効にしたときは、その Depth Write Mode（Eye／Linear01／Raw）に対応する深度のブロックも消さない。Decalは、Graph SettingsのActive Targetsを**Universal 1つ（Material=Decal）**にし、Affect BaseColorかAffect Emissionのどちらかを有効にする（Alphaブロックは1つだけ）。
- **Lit／Unlitの場合**、視線は**View Directionノード**（Object／View／World／Absolute World）で取る。変換のとき、論理視線へ自動で差し替えます。視線が未接続の`Fresnel Effect`、`Reflection Probe`、`Sample Reflected Cubemap`には、共有の論理視線がつながります。FullscreenとDecalのGraphでは、差し替えも警告もありません。位置と視線は利用者が確認してください。
- Lit／Unlitで、次の使い方は直せず、**警告**になります: TangentスペースのView Direction、`View Vector`、`Parallax Mapping`／`Parallax Occlusion Mapping`、Sub Graphの中（入れ子を含む）の視線。Sub GraphにはVector3の入力を足し、親のView Directionをつないでください。Sub Graphの警告は、Assetsの下と、プロジェクトのPackages直下に実体がある埋め込みPackageの中のSub Graphが対象です。Registry由来のPackage（URP同梱のGraphなど）の中のSub Graphは読めず、警告は出ません。警告の「確認済みにする」は、利用者の宣言で、検証ではありません。Sub Graphを直しても確認済みは外れません。
- 頂点の変形は**Object空間のまま**計算する。Worldへ出してObjectへ戻す往復は、Unityのfloat行列を通り、巨大な座標で精度が壊れます。位置が要る計算は、`Position(Object)`を第一選択にしてください。
- 次のノードは、**静的な検査も警告もありません**。使うなら、必ず遠距離の実画面で確かめてください: `Position`（World／Absolute World／View）、`Camera`、`Object`、`Transform`、`Screen Position`、`Scene Color`、Custom Functionの中身、`Fog`。
- 奥行きは**Scene Depthノード**で読む。Scene Depth（と、`SampleSceneDepth`）を物理の深度へ戻す置き換えは、Fullscreenでは、Scene Depthノードが無くても働きます。Lit／Unlitでは、Graphが深度テクスチャを要求するとき（Scene Depth、Scene Depth Difference、URPの`Fetch Scene Depth`、深度を使うSub Graphがあるとき）だけ働きます。`Fetch Scene Depth`ノード自身の読み取りは置き換えませんが、同じGraphの他の深度の読み取りは置き換えられます。Custom Functionは深度を要求する側のノードではないので、Scene Depth系のノードが無いLit／Unlitでは、Custom Functionの中の`SampleSceneDepth`は置き換えられません。ShadowCasterとMetaは対象外で、DecalのProjector Passでは置き換えが除外されるので（メッシュ用のPassでは働きます）、Scene Depthの値は物理の深度になりません。深度をRTHandleなどへコピーした自前のTexture propertyから読むと、物理の深度へ戻せず、標準と一致しません。Custom Functionの中で`SampleSceneDepth`を使うなら、Scene Depthノードの出力を引数としてCustom Functionへ渡すのが確実です（Lit／Unlitでは置き換えの順は保証されません）。Fullscreenでは、変換器がCustom Function（File）のHLSLを置き換えの後で読み込ませるので、HLSLの中の`SampleSceneDepth`と`LinearEyeDepth(raw, _ZBufferParams)`も物理の距離を返します。何も描かれていない画素の距離はRadial Cameraの論理のFar Clip（`farClip`）です。霧のように距離で決まる効果を標準のCameraのfarに合わせたいときは、`farClip`を設定します。
- Lit／UnlitのGraphは、ノードで画素ごとの深度（SV_Depth）を指定できません。深度は、描いたメッシュの面から決まります。殻のメッシュに光線追跡で描く効果（ブラックホール、体積）は、殻の中の物体との前後を誤るおそれがあります（推測。再現の記録はありません）。FullscreenのDepth Writeを使うか、他の物体と重ならない大きさにしてください。
- Custom Function: 重い処理は`Type=File`で書き、位置・視線・法線・深度・時間は入力ノードから引数で渡す。関数名は`関数名_float`にし、Graphの精度を`Single`にする。時間などをグローバルで渡すときは、Graphのプロパティとして宣言し、そのプロパティの**Scope（範囲）を Global** にします（既定は Per Material です。プロパティ設定のインスペクターの表示は、Scope を変えても Show In Inspector のまま残るとは限りません。Unityの画面での挙動は、実機で確かめてください）。Custom Functionには引数で渡します（Materialのプロパティにする方法もあります）。HLSLの中で`GetWorldSpaceViewDir`などを直接読まない。Radialのincludeは、`SampleSceneDepth`のほかに、`GetWorldSpaceViewDir`、`GetVertexPositionInputs`、`TransformObjectToHClip`などもマクロで置き換えますが、Custom FunctionのHLSLに効くかはincludeの順に依存し、置き換え後の値も論理視線とは限りません。
- Shader Graph 10より前のMaster Node形式は変換できません（理由と直し方を出して止まります）。Shader Graphの画面で開いて保存し直してから変換してください。パッケージの中のGraphは、`Assets`へ複製してから保存し直します。

## 変換できないときの対処

次の順に試します。

1. **Shader Graphへ移す**（新しく作るなら第一選択）。
2. **規則に直す**（上の「手書きShaderの書き方」）。
3. **代わりのShaderを登録する**（上の「代わりのShaderを登録する」）。
4. **AIに書き換えさせる**（最後の手段。Omni Managerから依頼するか、`CustomShaderAiPrompt.md`のプロンプトを手で貼る）。
5. **対応できない**と受け入れる（2D、Deferred専用、HDRP専用、Built-in固有の機能）。

### 変換を拒否する文

次の文が出たとき、そのShaderは変換されず、対数への切替のときは、診断（診断Material）になります。表の文は英語の原文です。Omniの表示言語は、既定ではEditorの言語に従い、日本語のEditorでは、訳のある文は日本語で表示されます。訳のある文は日本語で出ますが、項目名（例: `Sidecar=`）は英語のまま残ることがあります。その場合は、大文字と小文字を区別しない検索で`sidecar`や`固定機能`の語でも探せます。

**訳が無く、日本語のEditorでも英語のまま出る文**は、表の「（日本語の訳はありません）」の行と、下の「その他の拒否文」のほか、次のものです: `Could not validate the Shader before Omni conversion`（変換の途中で例外が出たとき）、`[OmniShaderGen] Terrain Shader closure:`（TerrainLitの閉包が揃っていないとき）、`[OmniShaderGen] Radial Lit sidecar generation failed for …`（URPのPassファイルの複製を作れなかったとき）、`[Omni] Conversion aborted before writing assets because unsupported Shader inputs were found:`（診断情報（Diagnostics）ウィンドウの見出し）。この一覧は主要なもので、すべてとは限りません。

Consoleで探すには、行頭が`[OmniShaderGen]`の行が主な出力先です（切替でShaderを生成したとき）。`[RadialConverter]`は、Shader Graph変換の失敗と視線の警告のほか、マテリアルの複製・生成の失敗や、「Radial版のShaderが未生成のため元のShaderのままコピーした」という警告にも付きます（英語の原文は`Radial shader not yet generated`）。`[Omni] Conversion aborted…`の見出しは、Shadersタブの「診断情報（Diagnostics）」ボタンで単一のShaderを検査したときの診断ウィンドウの報告文に出ます（Consoleには出ません）。

| 拒否文（要約） | 意味と対処 |
| --- | --- |
| `Built-in Render Pipeline Shader cannot be converted by Omni` | CGPROGRAM／Surface Shaderなど、Built-in形式の`.shader`です。Shader Graphか、代わりのShaderへ（日本語の訳はありません） |
| `non-URP render pipeline Shader cannot be converted by Omni` | `RenderPipeline`タグがURP以外のときです。タグが無いときは、URPにもcoreのパッケージにも届かないHLSLがこの拒否になります。URPのShaderへ（日本語の訳はありません） |
| `Built-in Render Pipeline or non-source Shader is not supported by Omni conversion.`（検証器の文）/ `[OmniShaderGen] Built-in Render Pipeline or non-source Shader cannot be converted.`（生成器の文） | Shaderのアセットのパスが空、または`.shader`／`.shadergraph`でないもの（Unity内蔵のShaderなど）です（日本語の訳はありません）。Assetsの下のMaterialが内蔵のShaderを使い、同梱の完全一致Shaderが無い場合に、切替の診断に`BuiltinRP未対応`と出ます |
| `Fixed-function Shader cannot be converted by Omni` | 固定機能の条件を満たしていません。理由が続きます（色を書く、`Offset`、`LightMode`、命令など） |
| `Custom inline URP Lit Shader cannot prove Omni physical lighting and depth contracts` | 照明を自分で計算するPassがあります。文に、Pass、関数、ファイルの名前が続きます。URPのPassファイルを`.shader`で直接includeする形か、Shader GraphのLitへ |
| `URP Forward pass cannot be converted because its Radial sidecar is unsupported` | URPのPassファイルの形が想定と違います。URPを17.6から更新していないか確認 |
| `TextMesh Pro ShaderLab shaders … cannot be converted` | TMP_SDF-URPのLit／UnlitのGraphを使うか、代わりのShaderを登録。前半の`… Shader cannot be converted by Omni. Material conversion was not started.`は日本語になりません（英語のまま出ます） |
| `Omni does not convert Hidden/ Shaders` | 名前を`Hidden/`以外へ。この文はConsoleではなく、切替の結果（Omni Managerに出る診断Materialの理由）に出ます |
| `Omni does not convert this Shader: it is an Omni-generated or bundled Omni Shader, or an asset owned by another tool.` | Omniの生成物・同梱のShader、または他ツールの資産は、変換の対象外です。切替の理由にだけ出ます（Consoleには出ません） |
| `[OmniShaderGen] Radial Lit sidecar generation failed for …` | URPのPassファイルの複製を作れなかったときの、Consoleのエラーです。「URP Forward pass」の行とは別の文です（日本語の訳はありません） |
| `[OmniShaderGen] Wrapper generation failed:` | 生成中に例外が出たときの、Consoleのエラーです |

その他の拒否文（いずれも日本語の訳はありません）: `URP Lit physical lighting contract is unavailable; conversion is aborted`（原因は次のどちらかです。(1) `UniversalGBuffer`だけで、`UniversalForward`／`UniversalForwardOnly`のPassが無い（Deferred専用）。(2) GBuffer Passの`LightMode`タグを特定できない。理由は文の末尾の`Error=`に出ます）、`ShaderLab could not be validated before Omni conversion`（ShaderLabの構文を読めません）、`ShaderGraph is not a URP Shader and cannot be converted by Omni`（URP以外のGraphです）。

### Pass単位の診断（変換は成功し、そのPassだけがワープされない）

次の診断は、拒否ではありません。Shaderは生成されます。日本語のEditorでは文面が訳されて出るので、括弧内の結果コード名でも探してください。Consoleには1つのShaderの診断がまとめて1件で出て、Errorに分類される診断が1つでもあると、Warningの診断もErrorのログの中に入ります。

| 診断（要約） | レベル | 条件と意味 |
| --- | --- | --- |
| `Unresolvable #include`（`FailedIncompleteIncludeGraph`） | Error | ガードを無条件のincludeで確定させるもの（Core.hlslなど）が1つも無く（無い、または`#if`の中だけにある）、解決できない無条件のincludeがあり、かつ他のincludeがURP／coreのファイルに届いているとき。Core.hlslが無条件に解決できているPassでは、その前後の未解決のincludeは、Omniの診断には出ません（Unityでコンパイルエラーになるかは、Unity上で未確認です（推測））。URP／coreのファイルに1つも届かないPassは、診断なしで残ります（下の「静かに残る場合」） |
| `A #define / #undef of the hijack target already exists`（`ConflictingHookRedefinition`） | Error | フック関数名を`#define`／`#undef`しています（規則6） |
| `Writes its own clip transform` / `There is no call to any hijack target`（`UnsupportedNoHookCallSite`） | Warning | Core.hlslの後ろに、頂点関数の名前（`GetVertexPositionInputs`／`TransformObjectToHClip`／`TransformWorldToHClip`）を含むものが**1つも**無いとき。ここでの「含む」は、自分のコードの呼び出しだけでなく、後ろにincludeするヘッダ（Core.hlslを含むURPのヘッダ）の中の定義も数えます。後ろにURPのヘッダをincludeしているだけでは、この警告が出ないことがあります。その場合、ヘッダの中で頂点関数を呼ぶ箇所はワープされますが、Pass自身が自前の行列で作るクリップ座標はワープされません（下の「静かに残る場合」）。Core.hlslと頂点関数を自作の`.hlsl`の中に閉じ込めた形は、この警告になります（ワープは入りません） |
| `No #include unconditionally establishing … was found`（`FailedNoGuardReached`） | Warning | Core.hlslを無条件にincludeしていません（規則4）。coreのファイルだけ（`Blit.hlsl`など）に届くPassも、これになります |

注入されたPassが**1つも無い**Shaderは、`_RadialGlobal_UseRadialTransform`が足されないため、Radialの契約を満たさず、マテリアル準備（`Generated Radial Shader is invalid`）とScene BRGの検証（`…has no supported Radial contract`）で失敗します。`OmniRadial`タグは付くので、タグだけで判定する描画の経路では、Radialとして扱われる部分が残ることがあります（推測）。RadialCameraが有効な表示では、Omni/Logical Transformの下にあるRendererが非表示になることがあります。1つ以上のPassが注入されたShaderでも、**注入されなかったPassだけが**ワープなしで描かれます。

### 静かに残る場合

次の場合は、**エラーも警告も出ずに**、ワープされないPassが残ります。Consoleが静かでも安心できません。

- 頂点を`TransformWorldToHClip(TransformObjectToWorld(…))`で作っているPass（規則5）。
- 頂点を自前の行列（`mul(UNITY_MATRIX_VP, …)`、`mul(UNITY_MATRIX_MVP, …)`）で作っていて、同じPassのどこかで、上の3つの頂点関数のどれかを別の目的で呼んでいる、またはCore.hlslの後ろにincludeしたURPのヘッダ（`Lighting.hlsl`、`Shadows.hlsl`、`SurfaceInput.hlsl`、`DeclareDepthTexture.hlsl`など）が頂点関数を参照しているPass。警告は出ず、自前の行列のクリップ座標だけがワープされません。
- Passのinclude先が、URPのパッケージ（`com.unity.render-pipelines.universal`）にもcoreのパッケージ（`com.unity.render-pipelines.core`）にも、1つも届かないPass（URPのPassとはみなされません）。URPのタグが付いていても、検証は通ります。coreのファイルだけに届くPassは、静かではなく、`FailedNoGuardReached`の警告が出ます。
- `LightMode`が`ShadowCaster`か`Meta`のPass（ワープ対象外です）。
- URPのポスト用ヘッダ（`PostProcessing/Common.hlsl`、`Debug/DebuggingFullscreen.hlsl`、coreの`ScreenCoordOverride.hlsl`）に届く全画面のPass（変換されず、素通りします）。
- プログラムを持たない固定機能のPassが、プログラムを持つPassと同じShaderにある。
- 別のShaderのPassを借りている（借り先が標準のURP Shaderなど対数版でない`UsePass`は、借りたPassがワープされません（Legacy経路）。`Dependency`は参照先を複製しないため、その参照先で描かれる部分は未ワープになりえます。どちらも情報のログ（Debug.Log）が1件出ます）。
- 自作の`.hlsl`の中でURPの照明のないPassファイル（`UnlitForwardPass.hlsl`など）をincludeしている形のうち、`.shader`本体で先にCore.hlslをincludeしているもの（警告は出ず、頂点のワープは入りますが、画素ごとの深度は入りません。勧めません）。照明のあるPassファイル（`LitForwardPass.hlsl`など）を同じ形でincludeすると、拒否されます。本体でCore.hlslをincludeせず、本体に頂点関数の呼び出しも無い形は、`UnsupportedNoHookCallSite`の警告が出て、ワープされません。

## ManagerからAIに変換を依頼する

自作Shaderの変換に失敗するとき、または変換は通ってもワープされないままになるときは、Omni Managerの「Shaders」タブからAIに書き換えを依頼できます。Omniがプロンプトを組み立てて渡し、AIが直したあとの結果をOmniが機械判定して、アイコンで示します。AIに許すのは「Omniの変換器が通せるURPのHLSLに整える」ことだけです。Radialの関数を自分で呼んで写像を再実装する上級経路は扱いません（`CustomShaderAiPrompt.md`の「上級経路について」）。プロンプトは日本語のみです。

この節の画面と動作は、コードの読み取りから書いています。実機のEditorでの見た目と操作は未確認です。

### 対象

対象は、利用者が編集できる自作Shaderです（`OmniCustomShaderJudge.IsUserOwnedCustom`）。

- `Assets/`の下と、埋め込み／ローカルpackage（Package Managerの`source`がEmbeddedかLocal）の`.shader`と`.shadergraph`。
- 次は対象外です: 変換保証表で分類済みの標準URPなどのShader、同梱カタログの対になるShader、変換の対象外のShader（生成物の`Assets/Radial`、Omni本体のRadialとSharders）、Omni本体とデモのShader、埋め込み／ローカル以外のpackage。
- Radialの変換を自前で宣言したShader（`_RadialGlobal_UseRadialTransform`をPropertyに持つ上級経路。`Assets/`の下にあっても同じ）も対象外です。Shadersタブでは「Native」と表示され、AI変換の判定（J1〜J6）は出ません。Omniは、このShaderの深度・照明の契約を検査しません。

対象のShaderの行だけに、状態アイコンと「AI 変換依頼」の欄が出ます。Materialsタブで選んだMaterialの元のShaderが対象のときは、詳細欄に「ShadersタブでAI変換を依頼」ボタンが出て、Shadersタブの該当行へ移ります（一覧に無ければ「Assets全体」で走査し直します）。Manager上部の通知には、依頼中と未確認が1件以上あるとき「AI依頼中 n件 / 変換済み・未確認 n件」が出ます。

### 状態アイコン

アイコンは Shaders タブの「状態」列の右端に出ます。アイコンにポインターを合わせると、AI 依頼と機械判定の状態を確認できます。現在の依頼の手順書を取り込むと、一覧に「修正手順を受信」と表示されます。視線の警告は「問題」列に表示され、再判定で視線の問題が解消すると消えます。

| アイコン | 状態 | 意味 |
| --- | --- | --- |
| 赤（×） | 変換不能 | 機械判定が失敗していて、AIへの依頼は無い |
| 黄（回転） | AI依頼中 | 依頼のあとで元がまだ変わっておらず、AIの結果も来ていない。または、元が変わったあとの再判定を待っている |
| 文書 | 修正手順を受信 | 現在の依頼の手順書を取り込んだ。選択行の「修正手順を見る」から手順を開ける |
| 灰 | AI判定: 対応不可 | AIが「書き換えない」と答え、元は依頼のときのまま。理由は詳細欄に出る |
| 赤（×）と数字 | AI修正後も変換不能（n回目） | 元が変わったあとの判定が失敗した |
| 青（○） | 変換済み・未確認 | 機械判定に合格したが、確認済みの記録が無い。または確認のあとで内容が変わった |
| 緑（✓） | 確認済み | 合格し、「確認済みにする」を押したときの内容と一致している |

- 実験的な経路（下の「Deferredの実験」）の依頼には「β」が付きます。
- アイコンが無いのは、まだ判定していない、または事前の検査だけが合格している状態です（下の「判定の流れ」）。
- 機械判定が最終です。依頼のあとでも、今の内容に対する判定が合格なら、AIの結果の有無にかかわらず青（または緑）になります。

### 機械判定が見るもの

ShaderLabは、次をこの順に判定します。

- J1: ShaderLabとして読め、Omniの形の検査（Shader名、Pass、Core.hlslのinclude、相対includeなど）を通る。
- J2: Omniの変換器がShaderを変換し、ShadowCasterとMeta以外の全Passへワープが差し込まれる。差し込めないPass、黙って効かないPassがあれば失敗。`UsePass`と`Dependency`があれば失敗。固定機能だけのShaderは、変換された固定機能のPassがあること。
- J3: ShadowCasterとMeta以外のPassで、`mul(UNITY_MATRIX_VP, …)`、`mul(UNITY_MATRIX_MVP, …)`、`UnityObjectToClipPos`、`GetParticleVertexPositionInputs`、`TransformWorldToHClip`を使っていない（コメントと文字列は除く。Pass本体、`HLSLINCLUDE`、Passから届く自作`.hlsl`が対象）。ワープと無関係な使い方の誤検出は、行ごとに「誤検出として承認」できる。
- J4: Omniの変換の生成が成功する。
- J5: 生成されたShaderが、変換器の出力と一致する。
- J6: 生成されたShaderが、Unityで全Passの頂点とfragmentを既定のkeywordでコンパイルできる。

Shader Graphは、G1（Shader Graphとして読め、形の検査を通る）、G2（対数描画用の変換、つまりGraphへの注入に成功する）、G3（変換器が直せない視線の使い方の警告が残っていない。「確認済み」にした警告は残っていても通る）、G4（生成物がコンパイルできる）を満たすと合格です。G5（Custom Functionの自作`.hlsl`が`_WorldSpaceCameraPos`などを直接読む）は警告だけで、合否に入りません。

**機械判定の合格は、対数で正しく描けることの証明ではありません。** 変換とコンパイルが通り、既知の未ワープの書き方が無い、という確認です。見た目は、後の「対数に対応したと判断する方法」で人が確かめます。

### 判定の流れ

- Shadersタブを開く・更新すると、対象のShaderごとに元の指紋を調べ、判定が今の内容に対するものでなければ、軽い事前判定（ShaderLabはJ1〜J3、Shader GraphはG1、G3、G5）を順番に行います。事前判定は生成もコンパイルもしません。失敗は確定で、赤になります。**合格しても「変換済み」にはならず**、詳細欄の見出しが「完全な判定は未実施（事前の検査は合格）」になり、アイコンは出ません。
- 完全な判定（生成とコンパイルを含む）は、詳細欄の「再判定」、検出の承認・取り消し、AIの保存を検知したあとの再判定で行います。大きなShaderでは数十秒かかることがあり、進捗バーで中断できます。中断すると結果は「不明」で、失敗として保存しません。完全な判定の合格だけが「変換済み」になります。コンパイルを飛ばした合格（テスト用）も「変換済み」にしません。
- 判定は、GUIの描画中には走りません。コンパイル中、アセットの更新中、Play中は、終わるまで待ちます。
- 判定の結果と、依頼・結果JSON・退避は、Gitの外の`UserSettings/Omni/AiConversion/<元のShaderのGUID>/`に保存します（`request.json`、`judge.json`、`result.json`、`snapshots/<試行回数>/`）。

### 依頼の手順

1. 一覧で対象のShaderの行を選びます。詳細欄の「AI 変換依頼」に、状態、最初の失敗、検出（承認のボタンつき）、判定の詳細（折りたたみ）が出ます。
2. 「チャット用にコピー」か「エージェント用にコピー」を押します。確認のダイアログに、プロンプトに含めるファイルの一覧、含めなかったファイル（AIに見せてはいけない場所のもの）、警告（個人のパスらしき文字列、合計200KB超など）が出ます。「コピー」を押すと、依頼を記録し、AIに変更を許すファイルを退避して、プロンプトをクリップボードへ入れます。プロンプトは、`CustomShaderAiPrompt.md`の規則と振り分けに、対象、今回の状況（Unity／URPの版、試行回数、最初の失敗を含む判定の失敗、2回目以降は前回の結果JSON）、Omniが機械判定する条件、ヒントを足したものです。
   - **チャット用**: 対象と、それが届く自作includeの全文を埋め込みます（Shader Graphは全文でなく、ノード、Custom Function、Sub Graph、プロパティの要約）。AIのチャットに貼ります。
   - **エージェント用**: ファイルはプロジェクト相対パスだけで示します。ファイルを直接編集できるAIエージェントがこのプロジェクトで作業し、最後に結果JSONを`UserSettings/Omni/AiConversion/<元のShaderのGUID>/result.json`へ1回だけ書きます。
3. エージェントの場合、Omniが変更を見張ります。`AssetPostprocessor`が見張る対象（依頼のときに挙げたファイルと、対象と同じフォルダの新しい`.shader`／`.hlsl`／`.shadergraph`。`Assets/Radial`は無視）の変更を積み、依頼中だけ約1秒ごとに`result.json`と見張る対象の更新時刻を見ます。最後の変更から約3秒静かになったら、完全な判定を始めます。Unityが背面のときは、更新時刻が変わったファイルをOmniが1つずつ`ImportAsset`で取り込みます。`result.json`は、更新時刻が1回の見張りの間変わらなくなってから取り込みます（書きかけを読まないため）。
4. チャットの場合は、AIが出したShaderを自分でファイルへ反映し、返事の最後の```` ```json ````ブロックを、詳細欄の「AIの返事を取り込む」へ貼って「貼り付けた返事を取り込む」を押します（返事の全文を貼っても、最初の`{`から最後の`}`までと```` ```json ````で囲んだブロックから探します）。エージェントの結果を今すぐ読むときは「result.jsonを読む」です。
5. 取り込む前に、結果JSONを検査します。`schema`、`source`（依頼した対象と同じ）、`attempt`（今回の依頼の試行回数）、`route`（A〜I。Iは実験的機能を有効にした依頼だけ）、`action`（`modified`か`none`）、`modifiedFiles`（依頼で許したファイル、または対象と同じフォルダの新しい`.shader`／`.hlsl`／`.shadergraph`。絶対パスと`..`は不可）、規則1〜14が1つずつあること。通らないときは理由を出して取り込みません。
6. 判定が合格すると青になります。見た目を確かめてから「確認済みにする」を押すと緑になります。

AIの結果JSONの規則ごとの結果（PASS／FAIL／UNKNOWN／N/A）は自己申告です。Omniは、取り込んだ結果ではなく、元のShader自身を機械判定します。

### 灰色の「AI判定: 対応不可」

AIが`action`を`none`と答え、修正手順が無く、元が依頼のときのままなら、灰色になります。詳細欄に、振り分け（route）、理由、FAILにした規則、人が判断すべき箇所が出ます。HDRP専用とBuilt-in形式（CGPROGRAMだけ、固定機能の色の計算など）は**サポート外**で、AIは書き換えず、見つけた形と人が選べる道（URP用のHLSL Shaderとして書き直す、またはShader Graphへ移す）を報告するだけです。2D、Deferred専用（実験的機能を使わないとき）、インラインの自作Lit、`UsePass`や`Dependency`を使うShaderなども、書き換えずに報告されます。

### 確認済みと、検出の承認

- 「確認済みにする」は、機械判定に合格した（青の）Shaderにだけ出ます。元の指紋と出力（生成物）の指紋を、プロジェクトのアセット`OmniCustomShaderConversionConfirmations`（表が無ければ`Assets/Settings/Omni/OmniCustomShaderConversionConfirmations.asset`に作ります）へ記録します。Gitで共有でき、Undoできます。
- 元のShader、Shaderが届くinclude、または生成物が変わると、指紋が合わなくなり、緑から青（変換済み・未確認）へ戻ります。生成物がまだ無い状態（clone直後）で確認済みにした記録は、元の指紋だけで比べます。
- 「確認を外す」は、緑のShaderを青へ戻します。
- 「誤検出として承認」は、J3の検出1件を、その検出箇所の指紋で承認します。同じコードにだけ効き、コードが変わると検出が戻ります。承認は確認済みと同じアセットに保存します。承認のあと、完全な判定をやり直します。「承認を取り消す」で戻せます。

### 退避から戻す

依頼のたびに、AIに変更を許すファイルの内容を退避します。「退避から戻す…」は、最後の依頼のときの状態へファイルを戻します。確認のダイアログに、ファイルごとの戻し方（上書き、書き戻し、AIが作ったファイルはUnityのごみ箱へ移す）と、AIの作業のあとに手で直したファイルの警告が出ます。戻すと依頼は取り下げられ、元の内容が判定し直されます。試行回数は退避の番号から続きます。

### Shader Graphの作業の形

- エージェントの1回目の依頼は、`.shadergraph`の直接編集を許します（JSONを壊さない、形式に自信がなければ編集しない、という指示が付きます）。
- チャットの依頼は常に手順書です。共有 Sub Graph を安全に編集できる範囲を超える場合は、エージェントも手順書に切り替えます。具体的な操作は結果JSONの`graph.steps`に入ります。取り込み後は行を選んで「修正手順を見る」を押します。ポップアップで番号付きの手順を読み、「手順をコピー」でクリップボードに入れます。
- 直接編集した依頼のあとの判定が失敗した（赤の数字つき）ときは、次のエージェント依頼を手順書にします。
- 視線の直し方は、Custom Function Nodeに`Vector3`の入力を足し、World空間のView Directionノードをつなぐ形を勧めます（Omniがそのノードを論理視線へ自動で差し替えます）。`#ifdef OMNI_RADIAL_WARP_NODE_INCLUDED`の分岐は、頂点段では効かないため、画素段に限る第二案です。

### Deferredの実験（β）

既定ではDeferred専用（`UniversalGBuffer`のPassだけを持つ）Shaderは、書き換えずに報告されます。詳細欄の「実験的: Deferred専用ShaderにForward Passを足す(β)」を有効にすると、プロンプトに実験的な振り分けIが加わり、AIが`UniversalForward`のPassを1つ足せるようになります。設定は利用者ごとです（EditorPrefs）。無効の間は、プロンプトにも結果JSONの検査にもIは現れません。この経路の依頼と結果には「β」が付きます。Omniが判定できるのは、変換とコンパイルが通ることだけで、Deferredの元と同じ見た目になることではありません。見た目は必ず人が確かめてから、確認済みにしてください。

## 対数に対応したと判断する方法

自作Shaderは変換保証表の対象外なので、変換保証としての「対数に対応した」判定はありません。Shadersタブの機械判定（前の節）は、変換とコンパイルが通ることと、既知の未ワープの書き方が無いことを自動で調べますが、対数で正しく描けることの証明ではありません。次の確認を、利用者が行います。**単独の確認では弱く、複数がそろったときに「対応した」と言えます。**

### 静的な確認

1. **Consoleを見る**。生成を走らせた直後のConsoleで、`[OmniShaderGen]`の行と、`[RadialConverter]`の行（Shader Graphの失敗・視線の警告、マテリアルの複製・生成の失敗、「Radial版のShaderが未生成のため元のShaderのままコピーした」警告を含みます）に、自分のShaderのWarning／Errorが0件であること。切替の失敗は`[RadialSwitch]`、`[OmniMaterialSwitch]`、`[Omni Material]`の行にも出ます。生成を走らせるには、`Assets/Radial/User/`以下の該当するファイルを消してから、Omni Manager上部で対数レンダリングへの切替をやり直します（Shaderを編集しただけでは、再生成されません。シェーダー（Shaders）タブに再生成の操作はなく、「要再生成」の表示が出るだけです）。`[OmniConversion]`は標準のShaderの保証表の行で、自作Shaderの原因は出ません。生成済みで再生成されない切替では、Passごとの診断は出ないので、0件は合格の根拠になりません。「静かに残る場合」は、0件でも安心できません。
2. **生成物を開く（手書きShaderLab）**。`Assets/Radial/User/`以下の、元のAssetsからの相対パスの`.shader`を開き、次を見る。
   - 頂点関数を呼ぶ各Pass（`ShadowCaster`と`Meta`を除く。`UniversalGBuffer`から改名されたPassを含む）に、`#define OMNI_RADIAL_EXPECT_ACTIVE 1`と`RadialVertexInject.hlsl`のincludeが1つずつあること。自前の行列だけで作ったクリップ座標は、これがあってもワープされません（Passの頂点関数の中が、`TransformObjectToHClip`か`GetVertexPositionInputs`で作られていること）。
   - Propertiesに`_RadialGlobal_UseRadialTransform`があること（無ければ、注入されたPassが1つも無いことを示します）。
   - Omniが足した`ScenePickingPass`／`SceneSelectionPass`が付いていること（足されるのは、ワープが注入されたSubShaderの、同じ`LightMode`のPassが無い側だけです。元のShaderがこれらのPassを持っているときは、足されず、元のPassに上の2行が付きます。Omniが足した2つのPassと、固定機能から変換したPassは、`RadialInject.hlsl`を使うので、上の2行はありません）。固定機能の変換結果は、元のPassが同じ番号のまま残り、`OmniFixedFunctionVertex`／`OmniFixedFunctionFragment`のプログラムが足され、描画の状態は元のままであることを確認します。
   - `UsePass`、プログラムの無い固定機能のPass、自前のクリップ変換、`TransformWorldToHClip`で頂点を作るPassが残っていないこと。
3. **生成物を開く（Shader Graph）**。Shader Graphの写しは`.shader`ではなく、同じ相対パスの`.shadergraph`（拡張子は保たれます）です。グラフの種類によって、足されるものが違います。Lit／Unlitには`RadialKeepObjectPosition`のCustom Functionノードが、Fullscreenには`RadialPreserveFullscreenColor`（Depth Writeを有効にしていれば`RadialFullscreenDepth`も）が、Decalには`RadialPreserveDecalAlpha`が足されていることを確かめます。`_RadialGlobal_*`のPropertyは、3種とも足されます。利用者のGraphは、生成物が無いとき、または古い注入（Decal／Fullscreen）のときに作り直されます。編集しただけでは再生成されません。作り直すには、`Assets/Radial/User/`以下の同じ相対パスのファイルを消してから、切替をやり直します（URP同梱のGraphとTMPの原本は、保証表の仕組みで現在の変換器により作り直されます）。視線の警告は、Shadersタブでいつでも見えますが、Consoleに出るのは生成時だけです。
4. **Omni Managerを見る**。マテリアル（Materials）タブで自作Materialの状態が「対数」（黄黒斜線の診断表示でない）、上部に切替失敗の通知が無く、Scene BRGタブの準備失敗が無いこと。Shader Graphは、変換時の視線警告（ConsoleとShadersタブ）が無いこと。これらは必要条件で、十分条件ではありません。

注意: シェーダー（Shaders）タブの状態は、生成済／未生成／要再生成／対応済／不正のどれかで、生成物の有無（「シーン使用中（Used in Scene）」の範囲では、現在の変換器の出力との一致も）と、Shader自身が`_RadialGlobal_UseRadialTransform`を宣言しているかで決まります。「要再生成」と「不正」は、「シーン使用中」の範囲でだけ判定されます（「Assets全体」では判定されません）。「不正」は、Omniの対数Shaderと同じ名前で別のGUIDのShaderをMaterialが参照している場合です。一覧から外れるのは、外部所有の資産、`Assets/Radial/`配下、同梱のOmni Shaderだけです。`Hidden/`のShaderや、変換できないShader（Built-in形式、URP以外のShader Graph）は一覧に出ますが、対数版が作られないため「未生成」として数えられます。変換できない理由は、生成を試したときのConsole（`[OmniShaderGen]`）と、「診断情報（Diagnostics）」で確かめます。Pass単位の結果ではなく、一部のPassだけが注入されたShaderも「生成済」に見えます。「対数」の表示は、マテリアル（Materials）タブの現在の状態です。 自作Shaderの行には、この状態の文字とは別に、機械判定の状態アイコンが出ます（前の節「ManagerからAIに変換を依頼する」）。

### 描画の確認

5. **物体の実座標圏の外で確かめる**。Omni/Logical Transformを付けた物体を、物体の実座標圏（実座標圏（物体）（Real-Space Extent (Object)）。Omniの安全域。既定は原点中心の各軸±10,000 m。物体のAABB全体で判定）を超える位置や大きさにして（Quick Startの1光年先の恒星サイズの球と同じ要領）、位置、見かけの大きさ、前後関係、明るさを、保証済みのURP Litの同じ色の基準球や、倍率違いの近景と比べる。自作の側だけが消える・欠ける・色や明るさが違うなら、未対応です。実座標圏は、Scene ViewのOmniオーバーレイの折りたたみ「操作・表示設定（Controls and Display）」の「実座標圏（物体）」の欄で変えられます（単位はメートルです）。**近距離の見た目が一致しても合格ではありません**: 写像は向きを変えずに距離だけを縮めるので、近距離は元の見た目に近く、ワープされていないShaderでも一致しえます（推測）。
6. **対象が描かれていることを先に確認する**。比較する画像の両方に、対象が実際に描かれていること。背景だけの一致は合格の証拠になりません。
7. **近距離の比較**。物体の実座標圏の中で、RadialCameraのあるCameraに`Omni/Radial Camera Toggle`を付け、Playのゲーム画面でF8（Input Systemがあるとき）のON／OFFを切り替えて、位置、遮蔽、照明、影が一致するか見る（Quick Startのシーンには、付いていません）。注意: OFFは「元のShader」ではなく、Radial版の恒等写像です。元のShaderを基準にしたいときは、Omni Managerを標準へ戻して、同じ視点で撮ります。
8. **深度と前後**。標準のLitメッシュと交差させ、背景色ちょうどの画素の穴やちらつきが無いこと。大きな1枚面は分割して確かめる。
9. **実入力の選択（Picking）**。Scene Viewで、Overlayが覆っていない場所をマウスでクリックして選択し、ホバーの輪郭が見えている位置と一致するか。`Selection.activeGameObject`の設定などで代用しない。
10. **影と動き**。影がカメラの移動で滑らないか、視野の端・遠方で欠けないか。MotionVectorsを使うShaderは、RadialとScene BRGの組み合わせで未検証です。合格にしないでください。
11. **経路を変えて繰り返す**。Forward+（Omni ManagerのScene BRGタブの状態（Status）が準備完了（Ready））とForward（Omni Managerのステータス行に、日本語では「Scene BRG: 不要 — Legacy backendは元のRendererで描画します。」、英語では「Scene BRG: not required — …」と出る場合。Scene BRGタブの状態欄は「不要（Legacy backend）」、英語では「Not required (Legacy backend)」）の両方、Scene View／Game View／Playerで、5〜10を繰り返す。ForwardとForward+で結果が割れた実績があります。Scene BRGの「準備完了」は、GPUが描画を受理した証拠ではありません。
12. **Player Build**。ビルドが「変換エラーの診断表示が未復元のためPlayer Buildを中止しました」で止まらないこと（止まったら、標準レンダリングへ戻します）。ビルドのログの`[Omni][Build Preparation]`の行は、標準URP系の保証判定の要約で、自作Shaderの結果は含みません。実際のPlayerで同じ物体を確かめる（受入の記録は、Windows（Direct3D 12）と、WebのWebGPUのデモだけです）。Render Objects（URP Renderer FeatureのOverride Material／Shader）で上書きに使うShaderは、Scene BRGと同じ要件（`#pragma multi_compile _ DOTS_INSTANCING_ON`か`#pragma multi_compile DOTS_INSTANCING_ON`、頂点入力の`UNITY_VERTEX_INPUT_INSTANCE_ID`、Radialの取り込み）を満たす必要があります。足りないと、Player Buildの検査で止まることがあります。

### AIの出力を受け取ったとき

AIが書き換えたShaderは、次を確認してから使います。AIの返事の規則ごとの結果（PASS／FAIL／UNKNOWN／N/A）は自己申告です。FAILが付いたShaderは使いません（プロンプトは、規則のFAILがあればShaderを出さない決まりです）。UNKNOWNの項目は、人が自分で確かめます。人が検索などで検算してください。元との差分（Propertiesの名前・型・既定値、keyword、Passの順序、描画状態、Tags）、禁止語の検索（`UNITY_MATRIX_VP`、`UNITY_MATRIX_MVP`、`UnityObjectToClipPos`、`UnityCG.cginc`、`UniversalFragmentPBR`、`UniversalFragmentBlinnPhong`、`LightingPhysicallyBased`、`SetTexture`、`GrabPass`、`UsePass`、`Dependency`、`GetParticleVertexPositionInputs`、`TransformWorldToHClip(TransformObjectToWorld`。`CGPROGRAM`は、URP用のSubShaderの中に無いことを見る。検索は、URP用のSubShaderの中だけで行う。URP用のSubShaderの後ろの予備のSubShader（Built-in用）に残る語は、除いて構わない）、Core.hlslをincludeしたあとに頂点関数を呼ぶこと、Texture／Sampler以外の全PropertyがUnityPerMaterial内にあること、`#pragma target 4.5`（推奨。省略は検査されません）。そのうえで、上の静的な確認と描画の確認を行います。AIは「動く」と断言できません。Unityでコンパイルして実行するまでは、未確認です。

## 現時点で製品が判定しないこと

- 自作ShaderとShader Graphに、変換保証の「保証済み」「検査のみ合格」の判定は出ません。Shadersタブの機械判定は別のもので、見た目を保証しません。
- Pass単位の注入結果は、Consoleのほか、Shadersタブの「AI 変換依頼」欄の判定の詳細（Passごとの結果）にも出ます。ただし、判定した自作Shaderだけです。URPのタグが付いたShaderは、1つもワープされていなくても、変換器の検証は通ることがありますが、機械判定のJ2とJ3は、ワープが注入されなかったPassと、既知の未ワープの書き方を失敗にします。
- Graphの`Position`（World／View）、`Camera`、`Transform`などのノードを検出する検査はありません。
- 手書きの自前の照明は、Passごとに、`#include`の先まで調べて判定します。位置を使うURPの照明の関数（`UniversalFragmentPBR`、`GetAdditionalLight`、`TransformWorldToShadowCoord`など）を、入口の関数から呼んでいれば拒否し、Pass、関数、ファイルの名前を理由に出します。どこからも呼ばれない関数は数えません。URPの関数を使わず、自分のPropertyの光源の位置などから計算する照明は、検出できません。
- 自作Shaderの近距離・遠距離の画像を自動で採点する入口はありません。目視で比べる手作業で、数値の許容値も定めていません。参考までに、URPに同梱のGraph 5本の採点は、遠い群が一致率0.9以上・P95 0.1以下・明るさの比が1±0.07以内、近い群が0.97以上・0.05以下・1±0.05以内です。これは自作の合格基準ではありません。

## 関連する文書

- `ShaderApi.md`: Radialの契約と対応する関数の一覧。
- `ShaderAndMaterialWorkflow.md`: 標準／対数の切替と、Shader／Materialの運用。
- `ShaderGraphSamples.md`: Shader Graphのサンプルと、画素ごとの深度の扱い。
- `CustomShaderAiPrompt.md`: 最後の手段として、AIにShaderを書き換えさせるときのプロンプト。Omni Managerからの依頼の元にもなります。
