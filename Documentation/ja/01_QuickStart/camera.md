---
id: quickstart.camera
status: draft
description: "Camera に付く RadialCamera の Inspector を見て、論理 Near と論理 Far だけを設定すればよいことを確かめる。"
---
# カメラを設定する

対数レンダリングで描く Camera には、`RadialCamera` が付きます。設定するのは、論理 Near と論理 Far の 2 つだけです。Quick Start は、既定のままで動きます。

## 指定した Near がどこで切れるかを見る

Quick Start の設定を変える前に、この図で Near を動かします。青い線が指定した Near、破線が実際に切る位置です。画面の中央では、指定した距離より少し手前まで描かれます。ただし、変換した URP の Lit などは、画素ごとに論理 Near で切るので、残りません。

<iframe class="omni-interactive" src="../../Shared/Interactive/view-scale-explorer/index.html" title="指定した Near がどこで切れるかを見る" loading="lazy" height="820"></iframe>

[図を別のタブで開く](../../Shared/Interactive/view-scale-explorer/index.html)

## 設定するもの

| 項目 | 意味 | 既定 |
| --- | --- | --- |
| Near(論理 Near) | Camera の Near Clip 面が表す、論理空間の距離。単位は m。小さいほど、近くが大きく拡大される | 付けた Camera の Near(Unity の既定は `0.3`) |
| Far(論理 Far) | 描く論理距離の上限。これより遠い物体は描かれない | 表現できる最大値(約 3.96 × 10^28 m)。実質、無制限。Omni Manager が自動で付けたときは、元の Camera の Far |

- どちらも、写像前の論理空間の距離です。Unity の Camera の `Clipping Planes` は、写像後の描画空間の距離で、別の値です。
- 倍率 M(View Scale)は、`Camera の Near Clip Plane ÷ 論理 Near` で自動で決まります。入力する欄はありません。
- 写像の式は 1 つだけです。曲線を選ぶ設定は、ありません。式は [放射対数写像の定義](../05_TechnicalReference/radial-mapping.md)にあります。

## 手順

### 1. RadialCamera を見つける

1. Hierarchy で `Main Camera` を選びます。
2. Inspector で `RadialCamera` のコンポーネントを探します。コンポーネントの左のチェックが入っていれば、有効です。

[対数レンダリングへ切り替える](switch-to-radial.md)を適用すると、Omni が `RadialCamera` を付けて有効にします。手で付けるときは、`Add Component` で `RadialCamera` を検索します。コードからは、`RadialCamera.GetOrAdd` を使えます。

### 2. Inspector を読む

`RadialCamera` の Inspector は、上から次の順です。

1. 写像の式の説明(`d' = S × log2(1 + d × M / S)`、`S = 1`)。
2. M の決まり方の説明。
3. `Clipping Planes` の `Near` と `Far`。
4. `診断情報`(読み取り専用)。

### 3. Near と Far を設定する

1. `Clipping Planes` の `Near` に、論理空間で見たい最も近い距離を m で入れます。
2. `Far` に、描きたい最も遠い距離を m で入れます。
3. Enter を押して確定します。

欄には、数値のほかに、式も入力できます(例: `1e-3`、`10^15`、`2 * pi`)。式は評価され、評価した数値だけが保存されます。評価に失敗すると、欄の下にエラーが出て、元の値が残ります。単位(`km` など)は、この欄では使えません。m に直して入れます。

| 入力の例 | 意味 |
| --- | ---: |
| `0.3` | 0.3 m |
| `1e-9` | 1 nm |
| `10^3` | 1 km |
| `9460730472580800` | 1 光年 |

Quick Start では、変更せずに、既定のまま使います。

### 4. 診断情報で、実際に効いている値を見る

`診断情報` には、`View Scale (M)`、`Camera Near Clip`、`論理 Near`、`圧縮が始まる論理距離（S / M）` などが並びます。

例えば、Camera の Near Clip Plane が `0.1`、論理 Near が `0.3` のとき、M は約 `0.33` です。圧縮は、論理距離がおよそ `S / M = 3 m` から始まります。

## うまくいかないとき

- `Far は Near より大きくしてください。` と出るときは、`Far` を `Near` より大きくします。描く範囲が空になっています。
- `Near`、`Far` が 0 以下のときも、警告が出ます。正の値にします。
- 設定した距離より手前で切れるように見えるときは、`診断情報` の `Camera Near Clip` と `論理 Near` を見ます。透視投影では、論理の Near 面は 1 枚のハードウェアの面で表せないので、画面の中央に Near より近い物体が少し残ります(`中心の under-clip`)。変換した URP の Lit などは、画素ごとに論理 Near で切るので、残りません。量は `診断情報` に出ます。

## 関連

- [物体を置く](place-objects.md)
- [カメラの管理](../02_UserGuide/camera.md)
- [View Scale と Near・Far](../05_TechnicalReference/view-scale-and-clipping.md)
- [RadialCamera(API)](../APIReference/CSharp/Runtime/components/radial-camera.md)
