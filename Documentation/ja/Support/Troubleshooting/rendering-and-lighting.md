---
id: support.troubleshooting-rendering
status: draft
description: "光が当たらない、ビルドが止まる、Light Probe の明るさが違う、大きな面が近くの物体を覆う、巨大な球が角ばる、の原因と直し方。"
---
# 描画と照明の症状

描画と照明で「不具合かもしれない」と感じやすい 5 つの症状を、原因と直し方つきで並べます。標準の Unity でも同じ挙動のものは、Omni 側では直しません。そのため、回避の方法を書いています。

## 見た目の暗さを距離の取り違えと切り分ける

同じ形を左右に描き、光源までの距離を比べます。この図で再現する暗さと、以下の Renderer 設定や光源の上限による症状を分けて調べます。

<iframe class="omni-interactive" src="../../../Shared/Interactive/lighting-space/index.html" title="見た目の暗さを距離の取り違えと切り分ける" loading="lazy" height="820"></iframe>

[図を別のタブで開く](../../../Shared/Interactive/lighting-space/index.html)

## Forward のとき、点光源・スポットライトとその影が当たらない

- **症状**: URP の Renderer を Forward にすると、点光源とスポットライト、およびその影が、一括描画(Scene BRG)の物体に当たりません。メインの平行光(とその影)だけ当たります。
- **原因**: Forward は、点光源やスポットライトを「物体ごとのライト一覧」でシェーダーへ渡します。BatchRendererGroup で描く物体には、この一覧がありません。Forward+ は、画面を区切って光を割り当てる方式なので、一覧が要りません。
- **確かめ方**: URP 資産の Renderer の Rendering Path が Forward か確かめます。Forward のカメラがあるあいだ、Omni は Scene BRG を止めて通常の Renderer(Legacy)で描きます。通常の描画では、点光源・スポットライトとその影が当たります。
- **直し方**: 一括描画の速さと全部の光が欲しいときは、Rendering Path を **Forward+** にします。Forward のままでよいなら何もしなくて構いません。ただし、通常の描画は反射と Light Probe の選び方が標準とずれることがあります。
- **標準の Unity では**: 同じです。Omni を通さない素の BatchRendererGroup で標準の URP/Lit を描いても、Forward では点光源とスポットライトが当たりませんでした(検証 Scene `ForwardLightingPaths`、Unity 6000.6.4f1、URP 17.6)。通常の描画を 1 としたときの光の寄与は、次のとおりです。

  | Renderer | メインライト | 点光源 | スポットライト |
  | --- | --- | --- | --- |
  | Forward | 0.95(当たる) | 0.00(当たらない) | 0.00(当たらない) |
  | Forward+ | 0.95(当たる) | 0.97(当たる) | 0.93(当たる) |

  影も同じで、Forward では点光源とスポットライトの影が出ません。

詳しくは [Forward と Forward+](../../02_UserGuide/forward-and-forward-plus.md) を見てください。

## Deferred／Deferred+ の Renderer を使うとビルドが止まる

- **症状**: RadialCamera を含む Scene の Player Build が、Deferred または Deferred+ の Renderer を理由に止まります。使っていない品質レベルの Renderer が原因でも止まります。
- **原因**: URP は、Deferred の Renderer が 1 つでもあると、使っていなくても全 Shader に GBuffer の Pass を入れ、Shader variant(組み合わせ違いの版)を増やします。Omni の 0.1 は、Forward と Forward+ だけに対応します。
- **確かめ方**: 止まったときのメッセージに、直す URP 資産(Renderer と資産のパス)と品質レベルが出ます。
- **直し方**: ビルド対象の品質レベルが参照する URP 資産の Renderer を、Forward か Forward+ にします。
- **標準の Unity では**: Deferred 自体は標準でも使えます。使えないのは、Omni の対数描画との組み合わせです。

## 表示の Root を移すと、Light Probe の照明が標準と違う

- **症状**: 表示用の Root を、Light Probe を焼いた位置から移動した Scene で、Light Probe で照らす物体の明るさが標準と変わります。
- **原因**: Light Probe の補間を、焼成した空間の位置へ戻す処理は、Scene BRG で描く MeshRenderer にだけ入っています。通常の描画(Legacy)は、Unity 標準の補間のままです。
- **確かめ方**: その物体が Scene BRG で描かれているか、Omni Manager の「一括描画(BRG)」タブで確かめます。
- **直し方**: Light Probe で照らす物体がある Scene では、Scene BRG(Forward+)で描きます。Reflection Probe を焼くときも、Omni の Scene BRG で焼きます。表示 Root を移動する Scene では、Player Build の前に Root と焼成空間の対応を検査し、合わなければ止めます。Light Probe まわりの対応の拡張は ver0.2 の予定です(計画であり、今は未実装です)。
- **ベイクする場所**: Lightmap・Light Probe・Reflection Probe は、原点の近く(安全域 1 万 m の内側)に置いた配置で焼きます。Unity のベイクは Unity の Transform(float)の位置で計算するので、原点から遠い場所で焼くと位置が丸まり、光の位置や影がずれます。焼いた後に表示用の Root で遠い場所へ動かすのは問題ありません。
- **標準の Unity では**: 標準では、そもそも Root を動かす使い方をしないため起きません。Omni 固有です。

詳しくは [Light Probe](../../02_UserGuide/light-probes.md) を見てください。

## とても大きな 1 枚の面が、近くの物体を覆う

- **症状**: Unity 標準の Plane を 50 倍にした床のような、とても大きな面が、近くの物体や台を覆います。何も映らなくなることもあります。
- **原因**: 三角形 1 つが、写像が大きく曲がる範囲(論理距離で約 1/M より先)にまたがると、頂点ごとの写像では被覆と深度が崩れます。
- **確かめ方**: 検証 Scene `Fixtures/Depth/D04_HugeFloorLimit` で、分割数による違いを調べられます。
- **直し方**: 大きな面は、細かく分割して作ります。ある Scene の床では、200×200 に分けると標準と同じ絵になりました。
- **標準の Unity では**: 起きません。Omni(Radial)固有で、既知の制約として扱っています。

### とても長い物の限界

DX12 の Scene BRG では、奥行きを面と視線の交点から作り(交点方式)、面までの距離を Mesh の座標で測ります(変換した URP の Lit などの通常の描画も、同じ方式です。次の値は Scene BRG で測った物です)。小さな Mesh を Logical の倍率で伸ばした柱は、長さ 10²¹ m まで正しく描けます。次の物は崩れます(検証 Scene `Fixtures/Depth/D06_FacePlanePrecisionLimit`、2026-11-13 に Edit Mode で確認)。

- 長さ 10²⁴ m 以上の柱。細い線になる、または描かれません。
- 頂点を Mesh の原点から 10⁸ m 以上ずらした Mesh。float の刻みで太さが潰れます。原点から遠い位置は Mesh に焼き込まず、Logical の位置で置きます。
- 長さ 10⁹ m 以上の柱を傾けたもの。近づくと被覆が壊れ、画面の広い範囲を覆います。頂点の位置が float なので、遠い頂点を結ぶ辺の位置が「長さ × 約 6×10⁻⁸」だけずれます。長く傾いた物は分割します。

## 木星・土星級の巨大な球が、角ばって見える

- **症状**: 木星や土星級の巨大な球に近づくと、球が箱のように角ばって見えます。
- **原因**: 圧縮の、遠近方向と横方向の倍率の比が、距離で大きく変わります。頂点ごとにワープする方式では、これを数学的に避けられません。
- **確かめ方**: 球が十分に細かく分割されていても角ばるなら、この症状です。
- **直し方**: 確立した回避策はありません。既知の限界として受け入れてください。形を保つ別の方式は、独立した球どうしの間隔がずれるため、間隔の正確さを優先して採用していません。
- **標準の Unity では**: 起きません。Omni 固有です。

## 関連

- [トラブルシューティング](index.md)
- [表示されない・変わらない](not-visible.md)
- [Forward と Forward+](../../02_UserGuide/forward-and-forward-plus.md)
- [Light Probe](../../02_UserGuide/light-probes.md)
- [技術仕様: 限界](../../05_TechnicalReference/limits.md)
- [既知の問題](../KnownIssues/index.md)
- [不具合を報告する](report-an-issue.md)
