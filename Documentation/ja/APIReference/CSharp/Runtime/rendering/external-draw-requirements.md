---
id: "api.type.Omni.ExternalDrawRequirements"
generated: true
description: "外部の描画経路が、Omni のカメラの準備に求めることを表すフラグです。"
---
# ExternalDrawRequirements

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.ExternalDrawRequirements.md に書く。 -->

| | |
| --- | --- |
| 種類 | 列挙型 |
| 名前空間 | `Omni` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Render/ExternalDrawPaths.cs` |
| 継承・実装 | `byte` |
| 属性 | `[Flags]` |

```csharp
public enum ExternalDrawRequirements : byte
```

[ExternalDrawPaths.Register](./external-draw-paths.md) に渡す関数が返す値です。`[Flags]` なので、値は組み合わせられます。`SceneViewContent` は `CameraPacket` の内容も含みます。使い方は [独自の GPU 描画とつなぐ](../../../../04_DeveloperGuide/external-draw-paths.md) を見てください。

| やりたいこと | 関数が返す値 |
| --- | --- |
| カメラの描画データを用意する | `CameraPacket` |
| Scene Viewの描画内容も用意する | `SceneViewContent`（CameraPacketの準備を含む） |

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=rendering&amp;type=external-draw-requirements" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=rendering&type=external-draw-requirements)

## 値

| 名前 | 値 | 説明 |
| --- | --- | --- |
| `None` | `0` | このカメラでは何も求めません。Omni は、外部の経路のための準備をしません。 |
| `CameraPacket` | `1 << 0` | カメラごとの値(シェーダーの `_OmniRadialCamera_*`)を有効にします。外部の経路の物体が、対数の写像に必要なカメラの値を読むために求めます。 |
| `SceneViewContent` | `1 << 1` | Scene View へ実際の形(ジオメトリ)を出すことを宣言します。Omni の Renderer が無い Scene View でも、外部の経路の描画が有効になります。`CameraPacket` も同時に有効になります。 |

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
