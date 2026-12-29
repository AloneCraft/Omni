---
id: guide.camera
status: draft
description: "RadialCamera の論理 Near・論理 Far と View Scale、Inspector の診断の読み方、RadialCameraToggle による標準と対数の切り替え、切り替えから外すカメラ、複数のカメラの扱い。"
---
# カメラの管理

対数レンダリングでは、Camera に `RadialCamera` を付けます。RadialCamera は、どこまでの距離を描くか(論理 Near と論理 Far)を持ち、そこから写像の強さ(View Scale)が決まります。

## 目的

Camera ごとに、描く距離の範囲と、近くをどれだけ大きく描くかを決めます。Play 中に、同じ視点のまま、標準と対数を見比べる Component も、このページで説明します。

## 使う場面

- 近くの物が切れたり、遠くの物が描かれなかったりするとき。
- Camera の Near を変えたいとき。
- Play 中や Player で、標準と対数を見比べたいとき。
- 標準の Unity のままの Camera を、同じ Scene に残したいとき。

## 操作

### RadialCamera を付ける

通常は、付ける必要はありません。Omni Manager で対数レンダリングへ切り替えると、Omni が、対象の Camera へ追加して有効にします([Omni Manager の全体](omni-manager.md))。標準へ戻すと、無効になります。自分で付けた RadialCamera は、削除されません。

コードから付けるときは、`RadialCamera.GetOrAdd(camera)` を使います。Camera を削除すると、Editor では RadialCamera も一緒に削除されます。

```csharp
using Omni;
using UnityEngine;

Camera camera = Camera.main;
RadialCamera radial = RadialCamera.GetOrAdd(camera);
```

### 論理 Near と論理 Far を変える

1. RadialCamera の付いた Camera を選びます。
2. Inspector の「Clipping Planes」で、「Near」と「Far」に、メートルで入力します。

Near と Far には、数値のほかに、式も入力できます(例: `0.3`、`1e3`、`2 * pi`)。
「論理 Far を 930 億光年に設定」を押すと、現在のカメラの論理 Far にその距離を設定できます。
対応する透視カメラの対数描画では、Omni が論理 Far と View Scale から描画用の Far を決めます。点光源や補助描画がさらに遠い範囲を必要とする場合は、その範囲も含めます。

### 標準と対数を見比べる(RadialCameraToggle)

1. RadialCamera を持つ Camera へ、`Omni/Radial Camera Toggle`(Add Component)を付けます。
2. Play します。画面の左上のボタン、キー(既定は F8)、または API で、標準と対数を切り替えます。

切り替わるのは、RadialCamera の有効と無効だけです。無効のとき、Radial の Material は、写像をかけずに描かれるので、標準と同じ見た目になります。Play 中の変更は、Play の終了で元に戻り、Scene には保存されません。

```csharp
using Omni;
using UnityEngine;

var toggle = Camera.main.GetComponent<RadialCameraToggle>();
toggle.SetRadialEnabled(false); // 標準描画にする
```

### 切り替えから外す Camera

標準の Unity のまま描く Camera を残したいときは、その Camera に、`Omni/Radial Switch Excluded Camera`(`RadialSwitchExcludedCamera`)を付けます。子の Camera も、対象から外れます。この Camera には、RadialCamera が付かず、標準の Unity のまま描きます。標準と Omni を、同じ Scene で並べて比べるときに使います。設定の項目はありません。

## 設定項目

### RadialCamera

| 項目 | 意味 | 既定値 | 範囲 |
| --- | --- | --- | --- |
| Near | 論理 Near。Camera の Near の面が、論理空間で何 m を表すか | 付けた Camera の Near(Unity の既定なら 0.3 m) | 正の値。0 は Camera の Near、負の値は 0.3 m として扱う |
| Far | 論理 Far。これより遠い物は描かない | Logical の上限(約 3.96×10²⁸ m)。Omni Manager が自動で付けたときは、元の Camera の Far | Near より大きい正の値。0 以下は、既定値へ丸められる |

- Near と Far は、論理空間の距離で、単位は m です。Unity の Camera の「Clipping Planes」(描画空間)とは、別の値です。
- Far が Near 以下だと、描く範囲が空になります。Inspector に、「Far は Near より大きくしてください。」と警告が出ます。

### View Scale (M)

M は、RadialCamera の入力欄ではありません。Camera の Near と、論理 Near から、自動で決まります。

$$
M = \frac{\text{Camera の Near}}{\text{論理 Near}}
$$

- M は、写像へ渡す前の距離に掛かる倍率です。論理 Near を小さくするほど、M は大きくなり、近くを大きく描きます。
- 圧縮は、論理の距離がおよそ $1/M$ のところから始まります。
- M = 1 でも、写像は恒等になりません。原点の近くの傾きは、$M / \ln 2$ です。
- 既定では、Camera の Near が 0.3 m で、論理 Near も 0.3 m なので、M = 1 です。

![視錐台の上半分を横から見て、論理 Near の平面と、ハードウェアの Near が実際に切る位置を比べた図。](../../Shared/Diagrams/logical-near-and-camera-near.svg)

写像の式と、M の意味は、[放射対数写像の定義](../05_TechnicalReference/radial-mapping.md)にあります。

### Inspector の診断

RadialCamera の Inspector の「診断情報」は、読み取り専用です。実際に効いている値が出ます。

| 項目 | 意味 |
| --- | --- |
| 小数部ビット数 | 固定小数点の小数部のビット数 |
| 固定小数点の最小単位 | 表せる最小の長さ |
| View Scale (M)、log2(View Scale) | M と、その log2 |
| View Scaleの算出元 | M = Camera Near ÷ Logical Near |
| Camera Near Clip、Logical Near、Camera Far Clip | Camera の Near と Far、論理 Near |
| Camera Near Clip の論理距離、Camera Far Clip の論理距離 | Camera の実際のクリップ面が、論理空間で何 m に当たるか。設定した Near と Far と食い違うと、設定より手前で切れます |
| 論理Near Clip平面 | 論理 Near の距離 |
| Safe Render Near(内部値) | 実際に投影に入る描画の Near |
| クリップ方式 | 「Hardware平面が論理値と一致」(平行投影)、または「保守的」(透視投影) |
| Frustum Corner cos | 視錐台の角の、視線との角度の余弦 |
| 中心の under-clip | 画面の中央で、Near より手前の形が、わずかに残る割合 |
| 自動描画 Far（基準値） | 論理 Far を写像した距離に余裕を加えた値。光源などの追加要件と投影の上限は描画時に適用される |
| 適用された描画 Far（直前のフレーム） | Omni が直前の描画で投影を上書きした場合に、その Far を表示する |
| 圧縮が始まる論理距離(S / M) | 圧縮が始まる距離 |
| 使用中の Camera | 対象の Camera |

#### 中心の under-clip

対数の写像は、ごく近い範囲も圧縮するので、論理 Near の面を、1 枚のハードウェアの Near の面では、そのまま表せません。Omni は、四隅で切りすぎないように、ハードウェアの Near を安全な側に置きます。このため、描画で切りすぎることはありませんが、画面の中央では、論理 Near より少し手前の形が残ります。その割合が「中心の under-clip」です。変換した URP の Lit などは、画素ごとに論理 Near で切るので、残りません。平行投影では、写像がかからないので、面が一致します。

### RadialCameraToggle

| 項目 | 意味 | 既定値 | 範囲 |
| --- | --- | --- | --- |
| Target | 切り替える RadialCamera。空なら、同じ GameObject の RadialCamera | 空 | RadialCamera |
| Show Button | Play 中に、画面の左上へボタンを出すか | オン | オン、オフ |
| Theme | ボタンの UI Toolkit のテーマ | なし | ThemeStyleSheet |
| Sorting Order | ボタンの並び順。大きいほど手前 | 1000 | 整数 |
| Toggle Key | 押すたびに切り替えるキー。Input System がある場合だけ出る。`None` ならキーを使わない | F8 | Key |

ボタンには、「対数レンダリング: ON」か「対数レンダリング: OFF」と出ます。対象が無いときは、「RadialCameraが見つかりません」と出て、押せません。ボタンは、Play 中だけ作られます。

## 設定を変えたときの結果

- **Near を小さくする。** M が大きくなり、近くが大きく描かれます。圧縮が始まる距離は、近くなります。
- **Near を大きくする。** M が小さくなります。
- **Far を小さくする。** それより遠い物が描かれなくなります。
- **RadialCamera を無効にする。** 写像がかからず、標準と同じ見た目になります。

## ほかの機能との関係

- **複数の Camera。** 論理 Near、論理 Far、View Scale は、Camera ごとに持ちます。ある Camera の描画で一時的に変えた投影は、その Camera の元の値へ戻ります。別の Camera の状態を共有しません。
- **観察カメラ。** 観察カメラへは、RadialCamera を付けません([観察カメラ](observer-camera.md))。Omni Manager も、付けません。
- **Scene View。** Scene View は、Scene の RadialCamera の設定を借りて描きます([Scene View の操作](scene-view.md))。
- **平行投影の Camera。** 写像は、いつも恒等になります。
- **Logical Transform。** RadialCamera が写像をかける対象は、[Logical Transform](logical-transform.md) の下の物です。

## 注意

- 標準の Material のまま、Logical Transform の下に置いた物は、RadialCamera が有効な Camera の画面には表示されません。先に、対数へ切り替えます。
- 保存しないまま、Scene を開き直す、別の Scene を開く、ビルドする、のいずれでも、Omni Manager が自動で付けた RadialCamera は、Scene に保存されません。対数レンダリングを記録している間は、開くとき、Play のとき、ビルドのときに、Omni が付け直します。
- 切り替えの対象にならない Camera は、保存されない隠しの Camera(Scene View の内部の Camera など)、観察 Rig の枠の Camera、`RadialSwitchExcludedCamera` を付けた Camera です。
- 論理 Near が 0 以下だと、写像が成り立ちません。0 のときは Camera の Near、負の値のときは 0.3 m として描かれます。

## 関連

- [RadialCamera の API](../APIReference/CSharp/Runtime/components/radial-camera.md)
- [RadialCameraToggle の API](../APIReference/CSharp/Runtime/components/radial-camera-toggle.md)
- [View Scale と Near・Far](../05_TechnicalReference/view-scale-and-clipping.md)
- [放射対数写像の定義](../05_TechnicalReference/radial-mapping.md)
- [観察カメラ](observer-camera.md)
- [Omni Manager の全体](omni-manager.md)
