---
description: "この Scene では、既定が無効でも Virtual Shadows を使う、という目印の Component です。"
---
`OmniVirtualShadowsSceneSwitch` は、この Component がある Scene で、Renderer の Virtual Shadows(仮想シャドウマップ)を使うための目印です。OmniVirtualShadowsFeature の既定が無効でも、有効な Component が 1 つでもあれば使われます。

- Inspector の **Add Component** で、**Omni > Rendering > Virtual Shadows Scene Switch** から足します。1 つの GameObject に 1 つだけ付けられます。
- すべての Scene で使うときは、Component ではなく、Feature の「全ての Scene で使う」をオンにします。
- 設定する項目はありません。有効な Component の数だけを、Feature が見ます。使い方の全体は [影](doc:guide.shadows) を見てください。

<!-- members -->

### ActiveCount

今有効な Component の数です。Feature は 1 以上かどうかを見ます。Component が有効になると 1 増え、無効になると 1 減ります(0 より小さくはなりません)。
