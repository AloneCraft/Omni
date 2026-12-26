---
id: support.glossary
status: draft
description: "Omni の言葉、Unity の言葉、描画の言葉の定義と、日本語と英語の対訳。"
---
# 用語集

この文書で使う言葉の定義です。日本語と英語の対訳も、この表に従います。

Editor の画面に出る言葉は、画面の表記のまま書いています。

<!-- BEGIN GENERATED:glossary-terms (自動生成。手で直さない) -->
### Omni の言葉

| 用語 | 英語 | 意味 |
| --- | --- | --- |
| <a id="fail-closed"></a>**Fail Closed** | fail closed | 正しく描けると確かめられない経路では、もっともらしい絵を出さずに止まる方針。 |
| <a id="logical-transform"></a>**Logical Transform** | Logical Transform | Logical 座標を持つコンポーネント(Omni.Logical.Transform)。Add Component では Omni/Logical Transform。 |
| <a id="logical-coordinates"></a>**Logical 座標** | Logical coordinates | Omni が位置・回転・Scale の正本として持つ高精度の座標。位置は 192 bit の固定小数点(Q95.96)で持つ。 |
| <a id="omni-manager"></a>**Omni Manager** | Omni Manager | 描画方式の切替、Material とシェーダーの状態、Scene BRG、ベイクを扱う Editor のウィンドウ。 |
| <a id="proxy"></a>**Proxy(表示用の写し)** | proxy | Unity の Transform に入る有限な精度の値。Logical 座標から作る表示用の写しで、正本ではない。 |
| <a id="radial"></a>**Radial** | Radial | Omni の対数の描画方式の、コード上の名前。目からの向きは変えず、距離だけを対数で写す。画面の表記は「対数レンダリング」。 |
| <a id="scene-brg"></a>**Scene BRG** | Scene BRG | Scene の Renderer を、Unity の BatchRendererGroup でまとめて描く Omni の経路。 |
| <a id="view-scale"></a>**View Scale (M)** | View Scale (M) | 写像へ渡す前の距離に掛ける倍率。M = Camera の Near ÷ 論理 Near。写像の曲がり始めは論理距離で約 1/M。 |
| <a id="batched-rendering"></a>**一括描画** | batched rendering | 多くの Renderer をまとめて描くこと。Omni では Scene BRG が受け持つ。 |
| <a id="observer-camera"></a>**観察カメラ** | observer camera | 写像後の世界を、外から見下ろすカメラ(RadialObserverRig)。Omni Manager の「観察カメラを置く」で置く。 |
| <a id="validated-only"></a>**検査のみ合格** | validated only | 変換の保証の段階のひとつ。変換と検査は通ったが、この版の入力での描画の確認の記録が無い。描画は使える。 |
| <a id="mapping"></a>**写像** | mapping | 論理の距離を描画の距離へ写す関数。Omni の写像は F(d) = log2(1 + d·M) の 1 つだけ。 |
| <a id="diagnostic-display"></a>**診断表示** | diagnostic display | 変換できない Material を、黄色と黒の斜線に赤い X で描く表示。どこで使われているかを見つけるためのもの。 |
| <a id="logarithmic-rendering"></a>**対数レンダリング** | Logarithmic Rendering | Omni Manager で選ぶ描画方式のひとつ。Material を対数版のシェーダーへ切り替え、Radial の写像で描く。 |
| <a id="ledger"></a>**台帳** | ledger | ベイクの記録などの GUID を、パスごとに記録したファイル(ProjectSettings/Omni/Generated.manifest.json)。 |
| <a id="center-under-clip"></a>**中心の under-clip** | Center Under-clip | 画面の中央で、クリップの位置が論理 Near よりわずかに手前へずれる量。四隅で切りすぎないよう、ハードウェアの Near を安全側へ倒すために生じる。 |
| <a id="standard-rendering"></a>**標準レンダリング** | Standard Rendering | Omni Manager で選ぶ描画方式のひとつ。Unity 標準(URP)のシェーダーのまま描く。 |
| <a id="mapped-space"></a>**描画空間(写像後)** | render space (mapped) | 写像をかけた後の空間。GPU がラスタライズに使う。遠くほど縮む。単位は Unity の距離の単位。 |
| <a id="conversion-guarantee"></a>**変換の保証** | conversion guarantee | Omni が、シェーダーごとに対数版の変換と描画をどこまで確かめたかを示す段階(保証済み、検査のみ合格、変換不能)。記録は保証表(guarantee table)にある。 |
| <a id="unconvertible"></a>**変換不能** | unconvertible | 変換の保証の段階のひとつ。対数版を作れない。その Material は診断表示になる。 |
| <a id="guaranteed"></a>**保証済み** | guaranteed | 変換の保証の段階のひとつ。保証表に、この版の入力で描画を確かめた記録がある。 |
| <a id="logical-far"></a>**論理 Far** | logical far | 論理空間で、これより遠い対象を描かない距離(RadialCamera の farClip)。 |
| <a id="logical-near"></a>**論理 Near** | logical near | Camera の Near の面が、論理空間で何 m を表すか(RadialCamera の nearClip)。 |
| <a id="unmapped-space"></a>**論理空間(写像前)** | logical space (unmapped) | 写像をかける前の空間。物体の本当の位置と大きさを表す。単位は m。 |

### 描画の言葉

| 用語 | 英語 | 意味 |
| --- | --- | --- |
| <a id="linear-depth-interpolation"></a>**奥行き線形補間** | linear depth interpolation | 頂点で写像した奥行きを、三角形の中でそのまま線形に補間する方式。 |
| <a id="log-depth-interpolation"></a>**奥行き対数補間** | logarithmic depth interpolation | 頂点で求めた位置を三角形の中で補間し、画素ごとに写像して奥行きを作る方式。 |
| <a id="near-patch-extraction"></a>**近傍切り出し** | near-patch extraction | 長い三角形の、カメラに近い部分だけを切り出して細かく描く方式(Omni Near Patch)。 |
| <a id="face-plane-method"></a>**交点方式** | face-plane method | 画素ごとに、視線と面の交点から奥行きを作る方式。とても長い三角形でも奥行きが崩れにくい。 |
<!-- END GENERATED:glossary-terms -->
