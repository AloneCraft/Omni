---
id: advanced.lod
status: draft
description: "Unity の LODGroup が対数レンダリングでどの距離で切り替わるかを、実装を読んで分かった範囲で説明する。実機で確かめていないことは未検証と書く。実験的機能の VirtualObject は別枠で紹介する。"
---
# LOD と連携する

実現できる範囲: **検証中(verify)**。このページには、実装を読んで分かったことだけを書きます。実機で確かめていないことは「未検証」と書き、正しいとは言いません。

知りたいことは 1 つです。**Unity の LODGroup は、対数レンダリングで、どの距離で切り替わるのか。** 物理の距離(写像前)か、写像後の距離か、です。

結論を先に書きます。

| 項目 | 状態 |
| --- | --- |
| LODGroup の切り替えに、写像前の距離(論理の距離)が使われる | **実装を読むと、そう読める。実機では未検証** |
| 巨大な座標(安全域の外)にある LODGroup へ、正しい相対の距離と大きさが渡される | 実装があり、単体の試験がある。試験は、このページの作成では実行していない |
| Scene BRG 有効時の LODGroup | 自身または祖先の `LODGroup` に登録された Mesh Renderer は Scene BRG の自動登録から除外され、通常の描画で Unity の LOD 選択と CrossFade が働く |
| 実機で、切り替わる距離を測った結果 | **未検証**(測定していない) |

## 切替距離を試す前に、2種類の距離を見分ける

同じ物体を主観と客観で確認します。この図は距離の違いを説明するものです。LODGroup が実際にどこで切り替わったかは、下の色分けした LOD の手順で測ります。

<iframe class="omni-interactive" src="../../Shared/Interactive/radial-world-explorer/index.html" title="切替距離を試す前に、2種類の距離を見分ける" loading="lazy" height="820"></iframe>

[図を別のタブで開く](../../Shared/Interactive/radial-world-explorer/index.html)

## 実装から分かったこと

### 1. Omni は、LODGroup に論理の距離と大きさを渡す

対数レンダリングのカメラごとに、Omni は、Logical Transform の下にある LODGroup の次の 2 つの値を、描画の間だけ書き換えます。描画の後に、元の値へ戻します。

- 参照点(`localReferencePoint`): カメラから見た、論理の相対位置を表す点へ。
- 大きさ(`size`): Logical の倍率(Scale)を掛けた直径へ。

LOD の選択と、LOD どうしのなめらかな切り替え(cross fade)は、Unity が行います。Omni は、LOD の番号や、作った人の設定を変えません。

渡す値は、論理の空間(写像前)の、カメラからの相対位置です。写像後の位置ではありません。ただし、距離が 65,536 m を超えるときは、距離と大きさを同じ割合で縮めて、float の 2 乗がオーバーフローしないようにします。透視投影では、距離と大きさを同じ割合で縮めても、画面に対する大きさの比は変わらないので、Unity の LOD の閾値は変わりません。

### 2. この処理が働く条件

次のすべてを満たす LODGroup にだけ働きます。

- LODGroup の親に、Logical Transform がある。
- その Logical Transform の Unity の Transform が、表示用の写しに置き換えられている。つまり、位置が安全域(既定は原点から 1 万 m)を超えている。
- LODGroup が有効で、GameObject がアクティブ。
- カメラが対数レンダリングで描かれている(RadialCamera が有効)。

### 3. 働かない場合

- **Logical Transform の下に無い LODGroup。** Omni は何もしません。Unity が、Unity の Transform の値で選びます。
- **安全域の内側にある LODGroup。** Unity の Transform の値が、正しい位置を表すので、Omni は書き換えません。Unity が、Unity の Transform の値で選びます。

どちらの場合も、Unity の Transform の値は、写像前の物理の位置です。写像は、頂点を描くときに、シェーダーが行います。

### 4. Terrain の木

Terrain の木(LODGroup を持つもの)は、Omni が描画の準備で作る LODGroup が、同じ処理の対象になります。

### 5. 単体の試験

`RadialLodGroupPresentationTests` が、次を確かめるように書かれています(このページの作成では実行していません)。

- 10²¹ m 離れた場所でも、参照点と大きさが、相対の値に変わる。
- 非一様な Logical の Scale(2、3、4 倍)を含む大きさが、最大の倍率で掛かる(20 が 80 になる)。
- 描画の後に、元の参照点と大きさ、cross fade の設定が戻る。
- Logical の位置と Scale の raw の値が変わらない。

## 実装から読める、切り替わる距離(仮説)

上の実装から、次を仮説として置きます。**実機で確かめていません。**

- LOD の切り替えは、写像前の、見かけの大きさで決まる。Unity の LOD は、LODGroup の大きさを、カメラからの距離と視野角で割った値(画面に対する相対の高さ)で選びます。
  $$ h \approx \frac{\text{size}}{2\,d\,\tan(\text{fov}/2)} $$
  $d$ は論理の距離、size は Logical の Scale を掛けた直径です。$h$ が LOD の閾値(`screenRelativeTransitionHeight`)を下回ると、次の LOD へ移ります。`QualitySettings.lodBias` があるときは、その分、距離が見かけ上変わります。
- 写像は、目からの向きを変えず、距離だけを対数で写します。そのため、物体の見かけの角度の大きさは、ほぼ保たれます。写像前の大きさで LOD を選ぶと、画面での大きさに近い基準になります。この点も、実機では確かめていません。

## 確かめる手順(結果は未取得)

自分の環境で確かめるなら、次の手順を使います。この手順の結果は、このページには載せていません。

1. LODGroup を持つ GameObject を作ります。LOD 0、1、2 に、色の違う Mesh(たとえば赤、緑、青の球)を割り当てます。
2. GameObject に `Omni/Logical Transform` を付けます。
3. 1 つ目は原点の近く(安全域の内側)、2 つ目は原点から 10 万 m 以上離れた場所(安全域の外側)に置きます。
4. 対数レンダリングへ切り替え([対数レンダリングへ切り替える](../01_QuickStart/switch-to-radial.md))、カメラを近づけながら、色が変わる距離を記録します。
5. 上の式で求めた距離と、比べます。2 つの置き場所で、同じ距離で切り替わるなら、仮説と合います。
6. Scene BRG を使う Scene(Forward+)でも、同じ結果になることを確かめます。`LODGroup` の Renderer は Scene BRG から外れ、どちらの Scene でも通常の描画になるためです。

## 別枠: 実験的機能の VirtualObject

**実験的機能は正式にはサポートしません。** API と挙動は変わることがあります。

VirtualObject(VO)は、物体が画面の上で何画素に見えるかで、描き方の段を切り替える実験的機能です。LODGroup とは別の仕組みです。

- 段ごとに、上がる画素の大きさ(`enterPixels`)を決めます。遠くでは点、近づくと地表、降りると岩、のような切り替えです。
- 距離ではなく画素で決めます。位置は Logical 座標を正本にして、カメラとの差を固定小数点で引いてから double にします。写像は向きを変えないので、標準描画でも対数描画でも、段の並びは同じです。
- 次の段の準備ができるまで、前の段を描き続けるので、切り替えの瞬間に何も見えなくなることはありません。
- 段の揺れ止め(`hysteresis`)の既定は 1.25 です。
- VirtualObject は、Inspector で段の一覧を作る `VirtualObjectBehaviour` と、コードで使う `VirtualObjectSelector` が入口です。

入れ方と使い方は[実験的機能](../02_UserGuide/experimental-features.md)の VirtualObject の節にあります。VoidMegastructure デモ(`Assets/Samples/Omni Experimental/<版>/Void Megastructure and Debris/VoidMegastructure/VoidMegastructure.unity`)が、区画ごとに VO を 1 つ使っています。

## 設定の理由

| 設定 | 値 | そうする理由 |
| --- | --- | --- |
| LOD の入力を写像前にする | 論理の相対位置と大きさ | Unity の LOD は、Unity の Transform を使う。Unity の Transform は、巨大な座標で精度を失うので、Omni が相対の値を渡す |
| 距離と大きさを同じ割合で縮める | 65,536 m を超えるとき | float の 2 乗のオーバーフローを避ける。大きさの比は変わらない |
| LOD の番号と設定を変えない | 描画の間だけ書き換え、後で戻す | 作った人の LOD 設定を壊さない |

## 結果

- このページは、LOD の切り替えが写像前の距離で行われることを、**実装を読んで読み取った**ところまでです。
- 実機での測定は、まだありません。測定したら、このページの「未検証」を更新します。

## 注意

- LODGroup を Logical Transform の下に置かないと、Omni は、巨大な座標でも相対の値を渡しません。大規模なワールドでは、Logical Transform の下に置きます([大規模なワールドを作る](large-world.md))。
- 2D(Sprite など)は、対数レンダリングの対象外です。
- DOTS / Entities Graphics の物体は、Omni 0.1 の対数レンダリングの対象外です。
- Mesh Renderer は、自身または祖先の `LODGroup` の LOD 一覧に含まれると、Scene BRG の自動登録から除外されます。Unity の LOD 選択と CrossFade は通常の描画経路で働きます。[Scene BRG(一括描画)](../02_UserGuide/scene-brg.md)

## 関連

- [チュートリアルの一覧と実現できる範囲](index.md)
- [大規模なワールドを作る](large-world.md)
- [実験的機能](../02_UserGuide/experimental-features.md)
- [Scene BRG(一括描画)](../02_UserGuide/scene-brg.md)
- [Radial の写像と View Scale](../05_TechnicalReference/radial-mapping.md)
