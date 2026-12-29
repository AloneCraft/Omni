---
id: "api.type.Omni.Rendering.OmniMotionBlur"
generated: true
description: "手前と奥を区別して動きのぼかしをかける、Volume の設定です。"
---
# OmniMotionBlur

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Rendering.OmniMotionBlur.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Rendering` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Render/OmniMotionBlur.cs` |
| 継承・実装 | `VolumeComponent` |
| 属性 | `[Serializable]` `[VolumeComponentMenu("Omni/Motion Blur (Depth Aware)")]` `[SupportedOnRenderPipeline(typeof(UniversalRenderPipelineAsset))]` |

```csharp
public sealed class OmniMotionBlur : VolumeComponent
```

`OmniMotionBlur` は、[OmniMotionBlurFeature](./omni-motion-blur-feature.md) が読む Volume の設定で、Volume のメニューでは「Omni/Motion Blur (Depth Aware)」です。URP の Motion Blur は手前と奥を区別せずに混ぜるので、速く流れる背景の色を、ほとんど動かない手前の物が拾い、縁の外へもやが出ます。この設定は奥行きを見てそれを避けます。

URP の Motion Blur と併用しないでください(二重にぼかします)。強さ・上限・品質の意味は URP の Motion Blur と同じです。この Volume は URP のパイプライン(`UniversalRenderPipelineAsset`)だけが対象です。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=rendering&amp;type=omni-motion-blur" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=rendering&type=omni-motion-blur)

## Inspector の項目

- **Intensity** (`intensity`、`ClampedFloatParameter`、既定値 `new ClampedFloatParameter(0f, 0f, 1f)`)  
  ぼかす長さです。1 フレームの間の動きに対する割合(シャッターの開き)で、0 から 1、既定は 0 です。0 のあいだは、このぼかしは働きません。
- **Clamp** (`clamp`、`ClampedFloatParameter`、既定値 `new ClampedFloatParameter(0.05f, 0f, 0.2f)`)  
  ぼかす全体の長さの上限です。画面の大きさに対する割合(UV)で、0 から 0.2、既定は 0.05(画面の 5%)です。
- **Quality** (`quality`、`MotionBlurQualityParameter`、既定値 `new MotionBlurQualityParameter(MotionBlurQuality.Low)`)  
  標本の数です。Low は 8、Medium は 12、High は 16 で、既定は Low です。多いほどなめらかですが、重くなります。

## メソッド

### IsActive

```csharp
public bool IsActive()
```

`intensity` が 0 より大きいなら `true` です。`false` のとき、[OmniMotionBlurFeature](./omni-motion-blur-feature.md) は何も描きません。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
