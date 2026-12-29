---
id: guide.shader-conversion
status: draft
description: "シェーダーの変換が利用者の目線で何をするか。いつ走るか、何を足すか、どこへ出るか、失敗したときどう見えるか。書き方の規則は開発者ガイドへ案内する。"
---
# シェーダーの変換

変換は、元の Shader を書き換えずに、対数レンダリングで使える写しを作る処理です。切り替えのときに、Omni が自動で行います。

## 目的

標準の Shader は、頂点を標準の位置に置いて描きます。対数レンダリングで描くには、その位置を、対数の写像で動かす必要があります。変換は、元の Shader へ、その処理を足した写しを作ります。

## 使う場面

- 切り替えで、何が作られるのかを知りたいとき。
- 自作の Shader が、変換できたかを確かめたいとき。
- 「変換不能」や、診断表示が出たときの、手がかりがほしいとき。

## 操作

通常は、何もしません。Omni Manager で対数レンダリングへ切り替えると、必要な Shader だけが、自動で作られます。手動の事前の生成は要りません。

1. Omni Manager の「切り替え先」で「対数レンダリング」を選び、「適用」を押します。
2. 確認の画面で内容を読み、「対数レンダリングを適用」を押します。
3. 作られた Shader の状態は、[Shaders タブ](omni-manager-shaders.md)で確かめます。

### いつ走るか

| 場面 | 変換 |
| --- | --- |
| 標準から対数への切り替え | 走る。必要な Shader だけ |
| 対数を使う Player のビルドの前 | 走る。足りない対数版を作る。同梱の対数版は、作り直さずに使う。直した自作の Shader は、先に「対数版を更新」で更新する |
| Asset の取り込み、Editor の起動、Play、対数を使わないビルド | 走らない |

対数を使うビルドとは、Omni Manager が対数を記録している、ビルドする Scene のどれかが有効な RadialCamera か RadialCameraToggle を持つ、または、Omni が `Assets/Radial` に作った Asset を参照している、のどれかに当たるビルドです。

`BuildPipeline.BuildPlayer` を、自分のスクリプトから呼ぶときは、その前に、`Omni.Editor.Build.OmniRadialBuildPreparation.Prepare` を呼びます(引数は、ビルドする Scene のパス。省略すると、Build Settings で有効な Scene)。ビルドのログの `[Omni][Build Preparation]` に、変換の保証の判定が、系統ごとに 1 行で出ます。

### どこへ出るか

| 作られる物 | 置き場 |
| --- | --- |
| 標準の URP の Shader の対数版 | `Assets/Radial` |
| 自作の Shader、Shader Graph の対数版 | `Assets/Radial/User` |
| 変換が要る、独自の HLSL | `Assets/Radial/Hlsl`(元の論理パスを保つ) |

- 元の Shader と HLSL のファイルは、書き換えません。変更していない Package の include は、複製せず、元の `Packages/...` を参照します。
- 標準へ戻すと、元の Shader へ戻ります。
- 生成した Shader と HLSL の GUID は、元の Asset の GUID から計算します。`Assets/Radial` を消して作り直しても、元のファイルを移動しても、同じ GUID になるので、参照は切れません。Omni が作る Material の複製も同じです。ただし、組み込みや Package の Material の複製に自分で加えた編集は、`Assets/Radial` を消すと失われます([マテリアルの管理](materials.md))。
- 対数のまま保存した Material が使う Shader が `Assets/Radial` に無いときは、対数へ切り替えるときと、ビルドの前に、作り直します。
- 生成した本文に、日時や、開発した機械の絶対のパスは入りません。
- 生成した物は、手で編集しません。自作の Shader の対数版への編集は、次の更新で上書きされます。同梱の対数版を編集すると、中身が合わないとして、切り替えやビルドの前に止まります。

## 設定項目

変換そのものには、設定の項目はありません。変換の対象を替える設定は、次の 2 つです。

| 項目 | 意味 | 既定値 | 範囲 |
| --- | --- | --- | --- |
| `OmniRadialShaderSubstitutes` | 変換できない Shader の代わりに使う Shader を、元と組にして登録する Asset。Project ウィンドウの Create > Omni > Radial Shader Substitutes で作る | 無し | 元(source)と代わり(substitute)の組 |
| Shader Graph の「確認済みにする」 | 視線の警告を、あなたの宣言で止める | なし | [Shaders タブ](omni-manager-shaders.md) |

## 設定を変えたときの結果

### 変換が足す物

![変換の前と後。左は元の Shader で、3 つの Pass(P1、P2、P3)がある。右は生成した写しで、W、D、L が各 Pass へ、S と G が追加される。](../../Shared/Diagrams/shader-conversion-before-after.svg)

図の P3 は、何も足されない Pass の例です(ShadowCaster など)。図の記号は、次のとおりです。足される物は、Shader の形と、変換が実際に注入できたかで変わります。

| 記号 | 足される物 | 内容 |
| --- | --- | --- |
| W | 頂点の写像 | 頂点の位置を作る関数(`TransformObjectToHClip`、`GetVertexPositionInputs`)の呼び出しに、対数の写像を差し込む。法線と視線を返す関数も、対数用の関数へ置き換わる |
| D | 画素ごとの深度 | 写像した後の深度を、画素ごとに書く(`SV_Depth`)。色、DepthOnly、DepthNormals の Pass に入る |
| L | 物理の照明 | 照明を、写像した後ではなく、本当の位置で計算する。Lit、SimpleLit、BakedLit、Particles の Lit と SimpleLit、SpeedTree 7 と 8、TerrainLit の Pass に入る |
| S | Scene の選択用の Pass | Scene View で、クリックで選ぶための Pass(Picking と SceneSelection) |
| G | プロパティ | `_RadialGlobal_` で始まる、対数の描画用のプロパティ |

そのほかの扱いです。

- ShadowCaster と Meta の Pass には、写像も深度も入れません。
- `UniversalGBuffer` の Pass(Deferred 用)は、`OmniRadialUnsupportedGBuffer` へ名前が変わります。Deferred は対象外です。
- 色を書かない固定機能の Shader(Stencil 専用など)は、各 Pass に、写像と深度のプログラムを足して変換します。色を書く固定機能の Shader は、変換できません。
- Shader Graph の Lit と Unlit は、頂点の位置と、View Direction ノードの論理の視線への差し替えが入ります。差し替えられない使い方は、警告になります([Shader Graph](shader-graph.md))。
- 自前の深度の計算(レイマーチなど)と、Shader が読む深度バッファの値の補正は、手書きの Shader には足されません。

### 失敗したときの見え方

| 見え方 | 意味 |
| --- | --- |
| 黄色と黒の斜線に、赤い X で描かれる(診断表示) | その Material の Shader は、変換できなかった。元の Material は保たれ、「標準レンダリング」で戻せる |
| Omni Manager の通知に「対数レンダリングへ切り替えました。変換できないMaterialは診断表示です」 | 切り替えは完了したが、診断表示の Material がある |
| Console の `[OmniShaderGen]` の行 | 外れた箇所の手がかり |
| Console の `[OmniConversion]` の行 | 変換の保証の判定 |
| 対数を使うビルドが止まる | 変換不能が残っている。診断表示の Material が、ビルドする Scene にある |

主な拒否の理由と、その直し方です。

| 理由 | 直し方 |
| --- | --- |
| Built-in Render Pipeline の Shader(CGPROGRAM、Surface Shader) | Shader Graph へ移す。または、代わりの Shader を登録する |
| URP 以外のパイプライン用の Shader | URP の Shader にする |
| 色を書く固定機能の Shader | 同じプロパティと描画状態の URP の Shader を作り、代わりとして登録する |
| 自作のインラインの Lit | URP の Pass のファイルを include する形へ直す。または Shader Graph の Lit へ |
| 名前が `Hidden/` で始まる | 名前を替える。内部の道具として扱われ、変換されない |
| Omni の生成物、同梱の Shader | 変換の対象外 |

### 変換は通ったのに、ワープされない場合

変換は成功しても、一部の Pass に、写像が入らないことがあります。次のような場合は、エラーも警告も出ずに、写像の無い Pass が残ります。Console に何も出ないことは、写像が入った証拠になりません。生成された Shader を開いて、確かめてください。

- 頂点を、自前の行列(`mul(UNITY_MATRIX_VP, ...)` など)で作っている Pass。
- URP の Pass のファイルに届かない Pass。
- `ShadowCaster` と `Meta` の Pass(写像の対象外です)。
- URP のポスト用のヘッダに届く全画面の Pass。

すべての Pass に、写像を注入できなかった Shader(例: Scene の深度を読む水の Shader)は、診断表示になります。

## ほかの機能との関係

- Material がどう替わるかは、[マテリアルの管理](materials.md)にあります。
- どの Shader に対応するかは、[シェーダーの管理](shaders.md)にあります。
- 自作の Shader を対数に対応させる書き方の規則は、開発者ガイドにあります: [自作シェーダーを対数に対応させる](../04_DeveloperGuide/custom-shaders.md)。AI に書き換えさせる方法は、[AI でシェーダーを変換する](../04_DeveloperGuide/ai-shader-conversion.md)にあります。
- 変換の仕組みは、技術仕様の[シェーダーの変換](../05_TechnicalReference/shader-conversion.md)にあります。

## 注意

- 対象は、Unity 6.7(6000.7)と URP 17.7 の Forward と Forward+ です。Deferred、2D、Built-in、HDRP の Shader は、対象外です。変換した Pass は、Shader Model 4.5 を必要とします。
- 「変換が通ったこと」と「対数で正しく描けること」は、別です。描画は、遠い距離の実際の画面で、確かめてください。
- 手書きの Shader の変換は、URP が頂点位置を作る関数の呼び出しへ、写像を差し込む方式です。その関数を通さずに頂点を作る Shader は、写像が入りません。
- Unity や URP が、Omni の検証した範囲より新しいと、書き換えの位置が合わず、変換が止まることがあります([シェーダーの管理](shaders.md))。

## 関連

- [シェーダーの管理](shaders.md)
- [Shaders タブ](omni-manager-shaders.md)
- [Shader Graph](shader-graph.md)
- [自作シェーダーを対数に対応させる](../04_DeveloperGuide/custom-shaders.md)
- [AI でシェーダーを変換する](../04_DeveloperGuide/ai-shader-conversion.md)
