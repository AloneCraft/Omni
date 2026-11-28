---
description: "奥行きを見る動きのぼかし(OmniMotionBlur)を、ポストエフェクトの前に 1 回の全画面処理で描く Renderer Feature です。"
---
`OmniMotionBlurFeature` は、URP の Renderer に追加する Renderer Feature です。[OmniMotionBlur](api:Omni.Rendering.OmniMotionBlur) の Volume が有効な Game のカメラだけで、ポストエフェクトの前に、付けたマテリアルを 1 回の全画面処理で描きます。

- マテリアルは Fullscreen の Shader Graph(URP 標準の深度の書き方)で、`DrawProcedural` の Pass が必要です。マテリアルが無いときや Pass が見つからないときは、何もしません。
- シェーダーへは、元の色を `_BlitTexture`、動きを `_MotionVectorTexture`、深度を `_CameraDepthTexture`、強さ・上限・標本数を `_BlurSettings`(x が強さ、y が上限、z が標本数)で渡します。
- Radial で描くときは、Omni の切り替え(Renderer Feature が持つマテリアルも対象)が、変換した Graph へ差し替えます。
- URP の Motion Blur と同じく、Scene View などではなく、Game のカメラ(Post Processing が有効なもの)だけで働きます。

<!-- members -->

### DebugExaggerate

確認用の強調で、Editor のメニューから切り替えます。`true` のあいだは、Volume の値の代わりに、強さ 1、上限は画面の 5%、標本数 16 を使います。製品の見た目には使いません。

### DebugIntensity

`DebugExaggerate` が `true` のときに使う強さの定数で、1 です(1 フレームの動きの全長)。

### DebugClamp

`DebugExaggerate` が `true` のときに使う上限の定数で、0.05(画面の 5%)です。

### DebugSamples

`DebugExaggerate` が `true` のときに使う標本数の定数で、16 です。

### DebugReplacementShader

確認用の差し替えです。Editor の自動操作から設定します。`null` でなければ、付けたマテリアルの代わりに、この Fullscreen の Shader Graph で描きます(変換前と変換後の Graph を見比べるときなど)。製品の見た目には使いません。

### blurMaterial

描くマテリアルです(Fullscreen の Shader Graph)。Inspector で設定します。マテリアルの値は書き換えず、入力は毎回 `MaterialPropertyBlock` で渡します。

### Create

Renderer Feature の初期化です。描画の Pass を作ります。Unity が呼ぶので、自分で呼ぶ必要はありません。

### AddRenderPasses

カメラごとに、描画の Pass を Renderer へ追加します。Unity が呼ぶので、自分で呼ぶ必要はありません。Game のカメラで Post Processing が有効、`OmniMotionBlur` が有効(`intensity` が 0 より大きい)、描くマテリアルに `DrawProcedural` の Pass がある、がすべて成り立つときだけ追加します。実際の描画では、動きのベクトルと深度が使えないとき(描画先が画面そのものの場合を含む)は、何もしません。
