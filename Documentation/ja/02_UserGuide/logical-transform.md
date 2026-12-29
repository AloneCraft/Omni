---
id: guide.logical-transform
status: draft
description: "Logical Transform の使い方。位置・回転・Scale の編集、数値の入力の規則、親子関係の規則、Unity の Transform が表示用の写し(Proxy)であること、コードから足す方法。"
---
# Logical Transform

Logical Transform は、物の位置・回転・Scale の正本を、高い精度で持つ Component です。Unity の Transform は、そこから作った表示用の写し(Proxy)になります。

![Logical Transform が正本で、Unity の Transform は表示用の写し。1 は 192 bit の固定小数点の正本、2 は 32 bit の float の写し。右の目盛りは、写しが正本として扱える範囲(10 の 4 乗 m)を表す。](../../Shared/Diagrams/logical-and-proxy.svg)

**親子の例。** 回転なし、Scaleが1の親をX = 100 mに置き、子のローカルXを2 mにすると、子のワールドXは102 mです。親だけを101 mへ動かすと子は103 mです。子に保存した2 mは変わりません。

## 目的

Unity の Transform は、位置を 32 bit の `float` で持ちます。原点から遠くなるほど、表せる位置の間隔が粗くなり、物が震えたり、置けなくなったりします。たとえば、原点から 10 km で約 1 mm、1,000 km で約 6 cm、1 天文単位で約 16 km の間隔です。

Logical Transform は、位置を 192 bit の固定小数点で持ちます。原点からの距離によらず、分解能は同じです。

| 値 | 形式 | 範囲と分解能 |
| --- | --- | --- |
| 位置と Scale | Q95.96(192 bit の固定小数点) | およそ ±3.96×10²⁸ m。分解能は 2⁻⁹⁶ m(約 1.26×10⁻²⁹ m) |
| 回転 | Q1.126(128 bit の固定小数点)の Quaternion | 回転の丸めが位置に与える誤差は、保存の丸めだけなら、距離のおよそ 2×10⁻³⁸ 倍。正規化や補間の後は、およそ 10⁻²⁸ 倍以下 |

形式は固定で、設定では変わりません。

GameObject や Logical Transform を無効にしてから有効に戻しても、論理位置、回転、スケールは保たれます。たとえば 50 km 先にある 2 枚の板の間隔が Unity の単精度座標に収まらなくても、再有効化でその間隔が失われることはありません。

## 使う場面

- 太陽系や銀河の規模で、物を置くとき。
- 非常に小さい物と非常に大きい物を、同じ Scene に置くとき。
- 原点から遠い場所の物を、震えずに動かすとき。

近くだけの Scene でも、Omni の対数描画に載せる物には、Logical Transform を付けます。

## 操作

### Component を足す

1. 物の GameObject を選び、Inspector の「Add Component」から「Omni/Logical Transform」を選びます。
2. 親に Logical Transform が無いと、「ルートまでアタッチしますか?」の確認が出ることがあります。Logical Transform は、親から順に付けるのが決まりです。

![Logical Transform を付けた直後の Inspector。上の Transform は読み取り専用で「この Transform は LogicalTransform によって管理されています」と出る。下の Logical Transform に、位置、Rotation、Scale の欄がある。](../../Shared/Images/place-inspector-added.png)

コードから足すときは、`Omni.Logical.Transform.AddTo(gameObject)` を使います。祖先に Logical Transform が無いときは、根から順に、確認の画面を出さずに付けます。`AddComponent` を直接呼ぶと、確認の画面が出て、自動の処理が止まることがあります。

```csharp
using UnityEngine;
using L = Omni.Logical;

L.Transform logical = L.Transform.AddTo(gameObject);
```

### 位置・回転・Scale を編集する

Inspector の「Logical Transform」で編集します。

1. 「位置」の X、Y、Z に、数値を入れて Enter を押します。
2. 「Rotation」は、Unity 標準と同じ、角度(度)の欄です。
3. 「Scale」は、X、Y、Z に数値を入れます。左の鍵のボタンを押すと、1 つの軸を変えたとき、同じ倍率が、ほかの軸にも掛かります。

- X、Y、Z の文字の上を左ボタンでドラッグすると、値を動かせます(Unity 標準の Transform と同じ操作です)。
- 複数の物を選ぶと、同じ欄で、まとめて編集できます。文字で入れた値は、全部の物に同じ値を書きます。ドラッグは、先頭の物を基準にした差を、全部の物へ足します。
- 編集は、Undo できます。

### 数値の入力の規則

| 欄 | 受け付ける入力 |
| --- | --- |
| 位置、Scale | 10 進数と科学表記(例: `149597870700`、`1.496e11`)。式は受け付けません |
| RadialCamera の Near と Far | 数値に加えて、式。`+ - * / ^`、かっこ、定数(`pi`、`tau`、`e`、`phi`、`sqrt2`)、関数(`abs`、`sqrt`、`floor`、`ceil`、`round`、`min`、`max`、`clamp`、`lerp`) |

- 解析できない入力は、欄の値を変えずに、無視されます。
- 長さの単位(km や光年)の記号は、入力できません。m で入れます。
- 式の結果は、数値だけが保存されます。式そのものは保存されません。

### Unity の Transform の欄

Logical Transform を付けた物では、Unity の Transform の Inspector は、読み取り専用になります。「この Transform は LogicalTransform によって管理されています。」と出ます。位置・回転・Scale は、Logical Transform の欄で編集してください。

![位置の Z に 1 光年、Scale に 1892146094516160 を入れた後の Inspector。Logical Transform の欄に値が入り、安全域の外なので精度を落とした値が Transform に入っている旨の表示が出る。](../../Shared/Images/logical-transform-inspector.png)

## 設定項目

Inspector に出る項目です。

| 項目 | 意味 | 既定値 | 範囲 |
| --- | --- | --- | --- |
| 位置 | 親から見た位置。X、Y、Z | Add Component で付けたとき、Unity の Transform の位置を取り込む | ±3.96×10²⁸ m の範囲 |
| Rotation | 親から見た回転。角度(度)で表示する | Add Component で付けたとき、Unity の Transform の回転を取り込む | Quaternion として保存される |
| Scale | 符号つきの XYZ の Scale | Add Component で付けたとき、Unity の Transform の Scale を取り込む | ±3.96×10²⁸ の範囲 |
| 近傍切り出し(カメラの近くの長い三角形を CPU で切り出す) | MeshFilter がある物にだけ出る。100 km より長い三角形の、カメラの近くの部分を、CPU が切り出して、欠けないようにする | オフ。Scale を変えて、100 km より長い三角形を持つようになったときは、自動で付く | オン、オフ |

保存されるデータは、固定小数点の生のデータ(位置は 64 bit × 3、回転は 64 bit × 2 が 4 つ、Scale は 64 bit × 3)です。Inspector は、その生のデータではなく、上の欄で編集します。

## 設定を変えたときの結果

- 位置を変えると、Unity の Transform は、Omni が合わせます(`SyncUnityTransform`)。Inspector での編集、Undo、有効にしたときも、同じです。
- 近傍切り出しをオンにすると、`OmniNearPatch` が足されます。
- 親の Logical Transform を動かすと、子の位置は、親との合成で決まります。

### 親子関係の規則

Logical Transform の祖先に、別の Logical Transform があるときは、それが直接の親でなければなりません。

| 階層 | 扱い |
| --- | --- |
| Logical Transform → 通常の Transform → 通常の Transform | 可 |
| Logical Transform → Logical Transform(直接の親子) | 可 |
| Logical Transform → 通常の Transform → Logical Transform | 禁止 |

禁止の階層では、間の通常の Transform の変換が、Logical の合成から抜けます。一方、Unity の階層はそれを適用するので、Logical の値と描画の位置がずれます。Inspector に「階層が不正です(LogicalTransform → 通常Transform → LogicalTransformの再開)」と出て、Console にエラーが出ます。禁止の階層にある Logical Transform は、親との合成をやめ、自分の値だけで位置を決めます。

### Unity の Transform は写し(Proxy)

Unity の Transform に入る値は、Logical の値の大きさで変わります。

| Logical の値 | Unity の Transform に入る値 |
| --- | --- |
| 安全域の中(既定は 10,000 m) | Logical の値を `float` にした値 |
| 安全域の外で、`float` で表せる | 精度を落とした値。正本としては扱わない |
| world の位置が 10¹⁸ m を超える、または `float` で表せない | 位置 0、Scale 1 のプレースホルダ |

安全域は固定で、利用者が変える設定はありません。安全域の外では、Inspector に次のどちらかが出ます。

- 「Transform: 実座標圏(物体)外のため、精度を落とした実値が入っています。」
- 「Transform: 実座標圏(物体)外かつ表現不能のため、プレースホルダ(位置0・スケール1)です。」

RadialCamera を持つ Camera が安全域の外にあるときは、Unity の Camera の位置を原点に置き、回転だけを合わせます。描画は、Logical の位置から、カメラ相対で作ります。

Edit Mode で安全域の中にある物体の Unity Transform を編集すると、前回の書き込みから変わった位置とスケールの各軸を `float` の精度で取り込みます。回転はクォータニオン全体で扱います。たとえば回転だけを変えたときは、論理位置の細かい桁も残ります。安全域の外では Logical の値を書き戻し、Console に警告を出します。

Play Mode ではこの自動取り込みは行いません。実行中に高精度で移動するには `LocalPosition` または `TranslateWorld` を使います。`CaptureFromTransform` を明示的に呼ぶと、位置、回転、スケールのすべてを Unity のローカル値から読み直します。

### Logical Transform が無い物体の位置の計算

Logical Transform を付けない物体も、対数の Material を使っていれば、対数で描かれます。ただし、位置の求め方が違います。どちらも最後は「目から物体までの差」を作り、それに対数の写像をかけます。違うのは、その差を作る材料です。

| 物体 | 位置の材料 | 差を作る場所 |
| --- | --- | --- |
| Logical Transform を付けた物体 | Logical の位置(192 bit) | CPU が、物体の中心と目の差を、`float` の仮数と指数に分けて渡す。GPU は頂点のずれを足すだけ |
| Logical Transform が無い物体 | Unity の Transform(`float`) | GPU が、Unity の座標を Logical の空間へ置き直してから、目との差を取る |

Logical Transform が無い物体は、GPU で次の順に計算します。

1. 頂点の位置を、Unity の Transform の行列で、Unity の world の位置にします。ここは標準の Unity と同じ `float` の計算です。
2. 「Unity の原点が、Logical の空間のどこにあるか」を、カメラごとに受け取ります。この値は、仮数と指数に分けた形です。
3. 1 と 2 を、指数をそろえて足します。これで、物体の位置が Logical の空間の位置になります。
4. 目の位置を、同じく指数をそろえて引きます。これが「目から物体までの差」です。
5. 差に、対数の写像をかけます。

$$
\boldsymbol{d} = (\boldsymbol{O} + M_{\text{Unity}}\,\boldsymbol{p}_{\text{物体}}) - \boldsymbol{E}
$$

$\boldsymbol{O}$ は Unity の原点の Logical の位置、$M_{\text{Unity}}$ は Unity の Transform の行列、$\boldsymbol{E}$ は目の Logical の位置です。$\boldsymbol{O}$ と $\boldsymbol{E}$ は仮数と指数で持つので、巨大な値どうしを `float` で引くことはありません。

このため、Logical Transform が無くても、カメラがどれだけ遠くにあっても、物体は正しい方向と距離に描かれます。一方で、手順 1 は `float` なので、物体の位置の細かさは Unity と同じです。Unity の原点から遠い物体ほど、位置が粗くなります。安全域(10,000 m)の中に置く物には問題になりません。それより遠くに置く物には、Logical Transform を付けてください。

次の図で、原点からの距離と物体の大きさを動かして、`float` の位置の粗さが形にどう出るかを確かめられます。

<iframe class="omni-interactive" src="../../Shared/Interactive/far-small-object/index.html" title="遠くに置いた小さな物は、どう見えるか" loading="lazy" height="820"></iframe>

図が表示されない場合は、[操作できる図を単独で開きます](../../Shared/Interactive/far-small-object/index.html)。

World 空間の Line Renderer、Trail Renderer、Particle System は、この計算を使いません。実装では、写像をかけず、Unity の `float` の位置のまま描く扱いです。描かれ方は確かめていません(未検証。[パーティクル](particles.md))。

## ほかの機能との関係

- 描画は、Logical の値のままカメラとの差を求めてから、有限の値へ変えます。巨大な絶対座標を、先に `float` へ落としません。
- RadialCamera は、Logical Transform を持つ物の描画に、対数の写像をかけます([カメラの管理](camera.md))。
- Scene View の座標の欄は、Logical の位置と角度を表示します([Scene View の操作](scene-view.md))。
- 仕組みは、[論理数値](../05_TechnicalReference/logical-numbers.md)と[座標空間](../05_TechnicalReference/coordinate-spaces.md)に書いています。

## 注意

- 安全域の外では、Unity の Transform の値から位置を判断しないでください。プレースホルダは位置 0 なので、値だけを見ると、安全域の中に見えます。状態は、`IsPoseNeutralizedForFiniteProxy` と `IsUnityTransformPlaceholder` で確かめられます。
- Logical Transform の `Transform` は、Unity の `Transform` と同じ名前です。`using L = Omni.Logical;` のように別名を付けると、区別できます。
- 標準の Material のまま、Logical Transform の下に置いた物は、RadialCamera が有効な Camera の画面には表示されません。
- 計算で溢れる可能性のある演算は、`Try` で始まる API で、範囲を超えると `false` を返します。黙って折り返したり、上限へ丸めたりしません。

## 関連

- [Logical Transform の API](../APIReference/CSharp/Runtime/components/logical-transform.md)
- [TransformHierarchy](../APIReference/CSharp/Runtime/components/transform-hierarchy.md)
- [カメラの管理](camera.md)
- [Scene View の操作](scene-view.md)
- [Logical と描画の座標(開発者ガイド)](../04_DeveloperGuide/logical-and-render-coordinates.md)
