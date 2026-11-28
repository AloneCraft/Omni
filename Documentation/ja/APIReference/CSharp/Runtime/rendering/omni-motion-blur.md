---
id: "api.type.Omni.Rendering.OmniMotionBlur"
generated: true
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

## Inspector の項目

- **Intensity** (`intensity`、`ClampedFloatParameter`、既定値 `new ClampedFloatParameter(0f, 0f, 1f)`)  
  (説明はまだありません)
- **Clamp** (`clamp`、`ClampedFloatParameter`、既定値 `new ClampedFloatParameter(0.05f, 0f, 0.2f)`)  
  (説明はまだありません)
- **Quality** (`quality`、`MotionBlurQualityParameter`、既定値 `new MotionBlurQualityParameter(MotionBlurQuality.Low)`)  
  (説明はまだありません)

## メソッド

### IsActive

```csharp
public bool IsActive()
```

(説明はまだありません)

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
