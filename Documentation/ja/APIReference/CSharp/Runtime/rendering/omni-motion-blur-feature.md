---
id: "api.type.Omni.Rendering.OmniMotionBlurFeature"
generated: true
description: "奥行きを見る動きのぼかし(OmniMotionBlur)を、ポストエフェクトの前に 1 回の全画面処理で描く Renderer Feature です。"
---
# OmniMotionBlurFeature

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Rendering.OmniMotionBlurFeature.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Rendering` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Render/OmniMotionBlurFeature.cs` |
| 継承・実装 | `ScriptableRendererFeature` |

```csharp
public sealed class OmniMotionBlurFeature : ScriptableRendererFeature
```

`OmniMotionBlurFeature` は、URP の Renderer に追加する Renderer Feature です。[OmniMotionBlur](./omni-motion-blur.md) の Volume が有効な Game のカメラだけで、ポストエフェクトの前に、付けたマテリアルを 1 回の全画面処理で描きます。

- マテリアルは Fullscreen の Shader Graph(URP 標準の深度の書き方)で、`DrawProcedural` の Pass が必要です。マテリアルが無いときや Pass が見つからないときは、何もしません。
- シェーダーへは、元の色を `_BlitTexture`、動きを `_MotionVectorTexture`、深度を `_CameraDepthTexture`、強さ・上限・標本数を `_BlurSettings`(x が強さ、y が上限、z が標本数)で渡します。
- Radial で描くときは、Omni の切り替え(Renderer Feature が持つマテリアルも対象)が、変換した Graph へ差し替えます。
- URP の Motion Blur と同じく、Scene View などではなく、Game のカメラ(Post Processing が有効なもの)だけで働きます。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=rendering&amp;type=omni-motion-blur-feature" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=rendering&type=omni-motion-blur-feature)

## Inspector の項目

- **Blur Material** (`blurMaterial`、`Material`)  
  描くマテリアルです(Fullscreen の Shader Graph)。Inspector で設定します。マテリアルの値は書き換えず、入力は毎回 `MaterialPropertyBlock` で渡します。

## 定数

### DebugIntensity

```csharp
public const float DebugIntensity = 1f
```

`DebugExaggerate` が `true` のときに使う強さの定数で、1 です(1 フレームの動きの全長)。

### DebugClamp

```csharp
public const float DebugClamp = 0.05f
```

`DebugExaggerate` が `true` のときに使う上限の定数で、0.05(画面の 5%)です。

### DebugSamples

```csharp
public const int DebugSamples = 16
```

`DebugExaggerate` が `true` のときに使う標本数の定数で、16 です。

## 静的フィールド

### DebugExaggerate

```csharp
public static bool DebugExaggerate
```

確認用の強調で、Editor のメニューから切り替えます。`true` のあいだは、Volume の値の代わりに、強さ 1、上限は画面の 5%、標本数 16 を使います。製品の見た目には使いません。

### DebugReplacementShader

```csharp
public static Shader DebugReplacementShader
```

確認用の差し替えです。Editor の自動操作から設定します。`null` でなければ、付けたマテリアルの代わりに、この Fullscreen の Shader Graph で描きます(変換前と変換後の Graph を見比べるときなど)。製品の見た目には使いません。

## メソッド

### Create

```csharp
public override void Create()
```

Renderer Feature の初期化です。描画の Pass を作ります。Unity が呼ぶので、自分で呼ぶ必要はありません。

### AddRenderPasses

```csharp
public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
```

カメラごとに、描画の Pass を Renderer へ追加します。Unity が呼ぶので、自分で呼ぶ必要はありません。Game のカメラで Post Processing が有効、`OmniMotionBlur` が有効(`intensity` が 0 より大きい)、描くマテリアルに `DrawProcedural` の Pass がある、がすべて成り立つときだけ追加します。実際の描画では、動きのベクトルと深度が使えないとき(描画先が画面そのものの場合を含む)は、何もしません。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
