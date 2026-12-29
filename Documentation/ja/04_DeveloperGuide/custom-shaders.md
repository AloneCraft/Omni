---
id: developer.custom-shaders
status: draft
description: "自分で書いたシェーダー(手書きの ShaderLab / HLSL)を Omni の対数描画に対応させる規則、方法の選び方、変換できないときの対処、対応できたかの確かめ方。"
---
# 独自のシェーダーを対応させる

自分で書いたシェーダーを対数描画(Radial)で正しく描くための手引きです。結論を先に書きます。

- 新しく作るなら、**Shader Graph を第一選択**にします([Shader Graph と連携する](shader-graph.md))。
- 手書きなら、URP のクリップ座標を作る関数(`TransformObjectToHClip`、`GetVertexPositionInputs`)を**そのまま呼ぶ**形に書きます。Omni の変換器が、その呼び出しに写像を差し込みます。
- **変換が通ったことと、対数で正しく描けることは別です。** Console に診断が無くても、ワープされた証拠にはなりません。生成されたシェーダーを開いて確かめます(後の「対応できたかを確かめる」)。

## 前提

- 対象は URP の **Forward と Forward+** です。Deferred、2D、Built-in Render Pipeline、HDRP のシェーダーは対象外です。
- 「変換」は、対数への切替のときに Omni が元のシェーダーを書き換えずに、Radial 対応の**写し**を生成することです。元のファイルは変わりません。標準レンダリングへ戻すと元のシェーダーへ戻ります。
  - シェーダーと Shader Graph の写しは `Assets/Radial/User/` の下へ、URP の Pass ファイルの複製は `Assets/Radial/Hlsl/` の下へ作られます。
- 自作のシェーダーには、標準の URP シェーダーにあるような「変換保証」の判定が付きません。代わりに Omni Manager の Shaders タブが機械判定を行い、状態アイコンで示します([AI にシェーダーの変換を依頼する](ai-shader-conversion.md))。機械判定の合格も、見た目の正しさの証明ではありません。
- 座標の約束: 写像前(論理空間)の値は巨大になり得ます。シェーダーの中で、位置・視線・距離を扱うときは、その値が写像前か写像後(描画空間)かを意識してください。`GetVertexPositionInputs` が返す `positionWS` は、Radial では**写像後の、カメラからの相対位置**で、物理的なワールド位置ではありません。

## どの方法を選ぶか

| 自作シェーダーの種類 | 選ぶ方法 | 理由・注意 |
| --- | --- | --- |
| URP の HLSL(Unlit、エフェクト系)で、頂点を `TransformObjectToHClip` か `GetVertexPositionInputs` で作る | 自動変換に任せ、確認だけ行う | 頂点の写像と Scene View の選択用 Pass が付く。普通の書き方の Pass には、画素ごとの深度も付く(頂点を動かす、ジオメトリシェーダーを使う、自分で `SV_Depth` を書く、などの Pass には付かない) |
| URP の HLSL で、頂点を自前の行列(`mul(UNITY_MATRIX_VP, …)` など)で作る | 書き方を直す | 自前の行列で作ったクリップ座標は写像されない。警告が出ないことも多い |
| 照明を自分で計算する自作 Lit(`.shader` の本文でも、自作 `.hlsl` でも) | URP の Pass ファイルを include する形へ直す、Shader Graph の Lit へ移す、または Unlit で書く | `UniversalFragmentPBR`、点光源、影など、位置を使う照明を自分で呼ぶと拒否される。影なしの `GetMainLight()` だけなら変換できる |
| CGPROGRAM、Surface Shader、`UnityCG.cginc` だけの Built-in 形式 | Shader Graph へ移す。重ければ別名の URP HLSL を書き、代わりのシェーダーとして登録する | 拒否される。元のシェーダーは変わらない |
| 色を書く固定機能(`SetTexture`、`Lighting`、`Fog`、`GrabPass`) | 同じ Properties の URP HLSL を別に作り、代わりのシェーダーとして登録する | 拒否される |
| 色を書かない固定機能(Stencil 専用など) | 自動変換に任せ、確認だけ行う | 変換器が頂点と深度のプログラムを足す。条件は後の節 |
| 画素ごとの深度が要る(レイマーチ、体積) | Shader Graph の Fullscreen(Depth Write)を検討する | 手書きの変換は、利用者の Pass が計算する深度を足さない |
| 手書きのシェーダーで `SampleSceneDepth` を使う | 物理距離が必要なら変換済み Shader Graph の Scene Depth（Eye）を使う | H2 有効時、標準の読み取り用コピーは写像後の透視深度。手書きの読み取りには Graph の物理距離への変換が入らない |
| 手書きの全画面(ポスト、Blit) | URP のポスト用ヘッダを使う形は Shader Graph の Fullscreen へ移す | ポスト用ヘッダに届く Pass は変換されず、素通りする |
| 2D、Deferred 専用、HDRP 専用 | 対応できない | 対象外 |
| TextMesh Pro の ShaderLab(`TextMeshPro/…`。既定の 3D の文字は[自動で替わる](../02_UserGuide/shader-graph.md#textmesh-pro-の文字)) | TMP_SDF-URP の Lit / Unlit の Shader Graph を使うか、代わりのシェーダーを登録する | 案内つきで拒否される |

## 手書きシェーダーの書き方

Omni の変換は、URP が頂点位置を作る関数の呼び出しに、対数の写像を差し込む方式です。その関数経由で頂点を作っていれば、自動で変換できます。

## 頂点が見えるのに、変換漏れに気づけるか

Unlit の頂点を Far 面の奥まで動かし、標準と Omni を切り替えてください。次に「ただ縮めた場合」で写像の入口を逃した頂点を見ます。近くでは区別しにくかった理由が分かったら、下の Pass 一覧で、自分の Pass が呼ぶ関数と include を照合します。Lit を選ぶと、同じ位置でも照明には別の値を渡す理由を試せます。

<iframe class="omni-interactive" src="../../Shared/Interactive/shader-conversion/index.html?shader=Unlit" title="頂点が見えるのに、変換漏れに気づけるか" loading="lazy" height="830"></iframe>

[頂点の実験を単独で開く](../../Shared/Interactive/shader-conversion/index.html?shader=Unlit)

### 必ず守る

1. シェーダー名を `Hidden/` で始めない。内部の道具として扱われ、変換の対象外になります(代わりのシェーダーにも使えません)。`Omni/Radial/` で始まる名前や、Omni に同梱のシェーダーと同じ名前も避けます。
2. 描画コードは `HLSLPROGRAM`(共有部は `HLSLINCLUDE`)で書く。URP 用の SubShader の中で、`CGPROGRAM`、`CGINCLUDE`、Surface Shader、`UnityCG.cginc`、`UnityObjectToClipPos` を使いません。
3. URP 用の SubShader を置き、`"RenderPipeline"="UniversalPipeline"` を付けることを勧めます。Built-in 用の予備の SubShader を後ろに並べるのは構いません。
4. `Core.hlsl` を、`#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"` の形で、**引用符つきで、`#if` の外に**、頂点関数の呼び出しより前に include する。`<…>` の形や、`#if` の中だけの include は認識されません。
5. 頂点のクリップ座標は `TransformObjectToHClip(positionOS)` か `GetVertexPositionInputs(positionOS).positionCS` で作る。次の書き方は**写像されません**: `mul(UNITY_MATRIX_VP, …)`、`mul(UNITY_MATRIX_MVP, …)`、`UnityObjectToClipPos`、`TransformWorldToHClip(TransformObjectToWorld(…))`。
   - 特に `TransformWorldToHClip` の形は**警告が出ないまま**写像されずに残ります。
   - ただし `ShadowCaster` と `Meta` の Pass は写像の対象外です。元のクリップ変換をそのまま残します。
6. `GetVertexPositionInputs`、`TransformObjectToHClip`、`TransformWorldToHClip` を `#define` / `#undef` しない。書くとその Pass への注入が止まり、Console にエラーが出ます。
7. Texture と Sampler 以外の全 Property(`_ST`、`_TexelSize` を含む)を `CBUFFER_START(UnityPerMaterial)` に入れ、全 Pass で同じ宣言にする。外に置くと、Scene BRG で描画されないことがあります。

### 書き方の指針

- `#pragma target 4.5` を各 Pass に書くことを勧めます。Omni は、複製する URP の Pass ファイルを論理パスで含む Pass に限り、4.5 未満の指定を 4.5 へ引き上げます。それ以外の Pass には触れません。
- `#pragma vertex 名前` は単独の行に書く。頂点関数は `戻り値型 名前(型 引数)` の 1 引数の形にする。
- 自前の `#include` は、`Assets/…` か `Packages/…` の論理パスで書くのが確実です。
- Core.hlsl の include と頂点関数の呼び出しを、1 つの外部 `.hlsl` に閉じ込めない。挿入位置が無くなり、その Pass は写像されません。
- 照明が要る Pass は、`.shader` の中で URP の `LitForwardPass.hlsl` などを直接 include する構成にする。自作 `.hlsl` 経由では差し替わりません。照明が不要なら Unlit で書きます。
- `positionWS` に依存する計算(ノイズ、距離、フォグ、影、乱数)は、人が確認する。Radial の `positionWS` は写像後の値です。
- `UsePass` と `Dependency` で別のシェーダーを借りない。借りた Pass は写像されずに描かれることがあります。借りる Pass は、自分のシェーダーへ複写します。
- プログラムを持つ Pass と、持たない固定機能の Pass を、同じシェーダーに混ぜない。固定機能側は警告なしで写像されません。
- `#pragma multi_compile` / `shader_feature` の組を増やしすぎない(Player Build は、1 つの Pass・stage あたり 65,536、累計 500,000 の variant で止まります)。
- 1 枚の大きな面が大きく歪むと、被覆と深度が崩れることがあります。面を分割して作ります。

### 色を書かない固定機能が自動で変換される条件

次の**すべて**を満たすときだけ、変換器が頂点と深度のプログラムを足して変換します。満たさなければ理由つきで拒否されます。

- すべての Pass が色を書かない(`ColorMask 0` の定数)。
- 命令が、描画の状態(`Cull`、`ZWrite`、`ZTest`、`ZClip`、`Offset 0, 0`、`Blend`、`BlendOp`、`ColorMask`、`AlphaToMask Off`、`Conservative`、`Stencil`)と `Name` / `Tags` / `LOD` だけ。
- `LightMode` は無指定か、`SRPDefaultUnlit` / `UniversalForward` / `UniversalForwardOnly`。

ステンシルの位置の実描画は、まだ実機で確かめていません。

## 変換できないときの対処

次の順に試します。

1. Shader Graph へ移す(新しく作るなら第一選択)。
2. 上の規則に直す。
3. **代わりのシェーダー**を登録する(次の節)。
4. AI に書き換えさせる(最後の手段)。[AI にシェーダーの変換を依頼する](ai-shader-conversion.md)を見てください。
5. 対応できないと受け入れる(2D、Deferred 専用、HDRP 専用、Built-in 固有の機能)。

拒否の文とその意味は [Shader Injection API](../APIReference/ShaderInjection/index.md) にまとめてあります。

### 代わりのシェーダーを登録する

1. 元のシェーダーと同じ全 Property を、同じ名前・同じ型(Float と Range は同種)で宣言した URP HLSL シェーダーを、別名で作る。名前は `Hidden/` で始めない。
2. `Create > Omni > Radial Shader Substitutes` で資産を作り、元(source)と代わり(substitute)を登録する。
3. 対数へ切り替える。Omni は代わりのシェーダーから Radial 版を生成します。

詳しい仕様は [シェーダーの変換・注入の仕組みを使う](shader-injection.md) にあります。

この登録が効くのは、`Assets/` か `Packages/` にある自作のシェーダーだけです。Unity に内蔵のシェーダー(`Legacy Shaders/…` など)を使う Material には効きません。その場合は、URP HLSL で同じ Property を持つシェーダーを書き、**Material 側のシェーダーをそれに置き換えます**。

## 対応できたかを確かめる

自作シェーダーには変換保証の判定が付かないので、利用者が確かめます。**単独の確認では弱く、複数がそろったときに「対応した」と言えます。**

### 静的な確認

1. **Console を見る。** 生成の直後に、`[OmniShaderGen]` と `[RadialConverter]` の行に、自分のシェーダーの Warning / Error が 0 件であること。`.shader` を直したときは、Shaders タブの「対数版を更新」を押すか、切替をやり直します。`.shadergraph` を直したときは、`Assets/Radial/User/` の下の該当ファイルを消してから、切替をやり直します(どちらも、編集しただけでは作り直されません)。
2. **生成物を開く。** `Assets/Radial/User/` の下の、元の Assets からの相対パスの `.shader` を開き、次を見ます。
   - 頂点関数を呼ぶ各 Pass(`ShadowCaster` と `Meta` を除く)に、`#define OMNI_RADIAL_EXPECT_ACTIVE 1` と `RadialVertexInject.hlsl` の include が 1 つずつあること。
   - Properties に `_RadialGlobal_UseRadialTransform` があること(無ければ、注入された Pass が 1 つも無いことを示します)。
   - `UsePass`、自前のクリップ変換、`TransformWorldToHClip` で頂点を作る Pass が残っていないこと。
3. **Omni Manager を見る。** Materials タブで自作 Material の状態が「対数」であり、切替失敗の通知が無いこと。

### 描画の確認

4. 物体の**実座標圏の外**(既定は原点中心の各軸 ±10,000 m)へ置き、位置、見かけの大きさ、前後関係、明るさを、標準の URP Lit の同じ色の基準球と比べる。自作の側だけが消える・欠ける・色や明るさが違うなら、未対応です。
5. **近距離の一致は合格ではありません。** 写像は向きを変えずに距離だけを縮めるので、ワープされていないシェーダーでも近距離では一致して見えることがあります。
6. 比べる画像の両方に、対象が実際に描かれていること。背景だけの一致は証拠になりません。
7. 標準の Lit メッシュと交差させ、深度の穴やちらつきが無いこと。
8. Scene View で実際にクリックして選択でき、ホバーの輪郭と位置が一致すること。
9. 影がカメラの移動で滑らないこと。
10. Forward と Forward+、Scene View / Game View / Player で繰り返す。
11. Player Build が止まらず、実際の Player でも同じ物体が正しく描かれること。

## 製品が判定しないこと

- 自作シェーダーに「保証済み」「検査のみ合格」の判定は出ません。
- 手書きの照明のうち、URP の関数を使わない物は検出できません。自分の Property に入れた光源の位置から計算する照明などです。URP の照明の関数は、include の先まで調べます。
- 自作シェーダーの画像を自動で採点する入口はありません。目で比べる手作業で、数値の許容値も定めていません。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| 変換が足すもの、規則、静的・描画の確認 | `Assets/Omni/Core/Documentation/CustomShaderGuide.md` | 「手書きShaderの書き方」「対数に対応したと判断する方法」 |
| 変換の経路、固定機能の変換、代わりのシェーダー | `DevelopmentDocs/RadialGenerator.md` | 「変換経路」「固定機能」 |
| 代わりのシェーダーの検査 | `Assets/Omni/Core/Converter/OmniRadialShaderSubstitutes.cs` | `TryGetSubstitute`、`Select`、`TryMatchProperties` |
| 頂点の関数の差し替え | `Assets/Omni/Core/Runtime/Sharders/RadialVertexHooks.hlsl` | `GetVertexPositionInputs`、`TransformObjectToHClip` の `#define` |

この文書の規則は、旧文書と変換器のコードの読み取りから書いています。一つ一つを Unity で動かして確かめ直してはいません。

## 関連

- [Shader Graph と連携する](shader-graph.md)
- [HLSL の関数を使う](hlsl-functions.md)
- [シェーダーの変換・注入の仕組みを使う](shader-injection.md)
- [AI にシェーダーの変換を依頼する](ai-shader-conversion.md)
- [Shader Injection API](../APIReference/ShaderInjection/index.md)
- [シェーダーの変換(ユーザーガイド)](../02_UserGuide/shader-conversion.md)
- [深度の保存形式と読み取り用コピー](../05_TechnicalReference/depth.md)
