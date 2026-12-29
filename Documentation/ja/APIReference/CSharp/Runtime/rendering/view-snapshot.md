---
id: "api.type.Omni.Rendering.Radial.ViewSnapshot"
generated: true
description: "1 回のカメラ描画に対応する、Radial のビューの状態(写像の中心、目の位置、錐台、Near・Far、GPU 用の値)を持つ読み取り専用の値です。"
---
# ViewSnapshot

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Rendering.Radial.ViewSnapshot.md に書く。 -->

| | |
| --- | --- |
| 種類 | 構造体 |
| 名前空間 | `Omni.Rendering.Radial` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Rendering/Radial/ViewSnapshot.cs` |

```csharp
public readonly struct ViewSnapshot
```

`ViewSnapshot` は、Omni が 1 台のカメラを描く準備のときに作る、変更できない値です。BRG や外部の描画経路は、`Shader.SetGlobal*` で書かれた値を読み直さず、[RadialViewRegistry.TryGetCurrent](./radial-view-registry.md) で取り出したこの値を使います。

位置と距離は、名前ごとに空間が違います。`WarpCenter`、`Eye`、`NearClip`、`FarClip` と錐台は **Logical 空間(写像前)** の値です。`RenderNearClip`、`RenderFarClip`、`GpuFrame` は **描画空間(写像後)** の値です。座標の違いは [座標空間](../../../../05_TechnicalReference/coordinate-spaces.md) を見てください。

```csharp
using Omni;
using Omni.Rendering.Radial;
using UnityEngine;

if (RadialViewRegistry.TryGetCurrent(camera.GetEntityId(), out ViewSnapshot view) &&
    view.IsRadialActive)
{
    // view.WarpCenter(Logical)からの相対位置を作って、写像する
}
```

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=rendering&amp;type=view-snapshot" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=rendering&type=view-snapshot)

## フィールド

### CameraInstanceId

```csharp
public readonly EntityId CameraInstanceId
```

このビューのカメラの `EntityId` です(`Camera.GetEntityId()`)。

### ViewId

```csharp
public readonly EntityId ViewId
```

BRG のカリングが渡す `BatchCullingContext.viewID` に対応する `EntityId` です。

### ViewKey

```csharp
public readonly ulong ViewKey
```

`ViewId` を `EntityId.ToULong` で整数にした、BRG 用のビューの鍵です。

### FrameRevision

```csharp
public readonly ulong FrameRevision
```

`RadialViewRegistry` が公開のたびに付ける、増えていく番号です。`Matches` で、同じ描画の値かどうかを確かめるのに使います。

### UnityFrameIndex

```csharp
public readonly int UnityFrameIndex
```

この値を公開した Unity のフレーム番号です。`TryGetCurrent` は、これが現在のフレームと同じ値だけを返します。

### ViewKind

```csharp
public readonly Omni.Rendering.Radial.ViewKind ViewKind
```

ビューの種類です(`Camera`、`SceneView`、`Preview`、`Reflection`、`Other`)。BRG が描くのは `Camera` だけで、それ以外はカリングを省いて全部を表示する側へ倒します。

### WarpCenter

```csharp
public readonly Omni.Logical.Position3 WarpCenter
```

Radial の写像の中心です。Logical 空間(写像前)の位置で、距離はこの点から測ります。通常は描画するカメラの位置ですが、観察カメラのときは、描画するカメラの目と別の位置になります。

### Frustum

```csharp
public readonly Omni.Rendering.Radial.Frustum Frustum
```

BRG の CPU のカリングへ渡す、Logical 空間の視錐台です。原点は `Eye` と同じで、`WarpCenter` ではありません。

### NearClip

```csharp
public readonly Omni.Logical.Scalar NearClip
```

論理 Near です。Logical 空間の距離(m)です。CPU の除外に使う場合は、安全のために小さい側へ丸めた値が入っています。

### FarClip

```csharp
public readonly Omni.Logical.Scalar FarClip
```

論理 Far です。Logical 空間の距離(m)です。

### RenderNearClip

```csharp
public readonly float RenderNearClip
```

描画空間(写像後)の Near です。Unity の描画の距離の単位です。

### RenderFarClip

```csharp
public readonly float RenderFarClip
```

描画空間(写像後)の Far です。Unity の描画の距離の単位です。

### Settings

```csharp
public readonly RadialSettings Settings
```

CPU 側で写像を計算するための設定です。型は [RadialSettings](../components/radial-settings.md) です。

### GpuFrame

```csharp
public readonly Omni.Rendering.Radial.GpuFrame GpuFrame
```

BRG 用のシェーダーや外部の描画経路へ渡す、カメラ相対の GPU 用の値です。型は [GpuFrame](./gpu-frame.md) です。

### IsRadialActive

```csharp
public readonly bool IsRadialActive
```

このカメラで Radial の写像が有効なら `true` です。`false` のカメラでは、写像せずに相対位置をそのまま描きます。

### IsEyeAtWarpCenter

```csharp
public readonly bool IsEyeAtWarpCenter
```

描画するカメラの目が写像の中心にあるなら `true` です。位置を比べて決めるのではなく、Radial の元(自己中心か、観察カメラか)の関係から決まります。

### IsFailOpen

```csharp
public readonly bool IsFailOpen
```

カリングができないため、全部を表示する側へ倒す必要があるときに `true` です。

## コンストラクター

### ViewSnapshot

```csharp
public ViewSnapshot(EntityId cameraInstanceId, EntityId viewId, Omni.Rendering.Radial.ViewKind viewKind, in Omni.Logical.Position3 warpCenter, in Omni.Rendering.Radial.Frustum logicalFrustum, in Omni.Logical.Scalar logicalNearClip, in Omni.Logical.Scalar logicalFarClip, float renderNearClip, float renderFarClip, in RadialSettings settings, in Omni.Rendering.Radial.GpuFrame gpuFrame, bool isRadialActive, bool isEyeAtWarpCenter, bool isFailOpen)
```

ビューの状態の草案を作ります。`FrameRevision` と `UnityFrameIndex` は、公開のときに `RadialViewRegistry` が付けるので、作った直後は 0 と −1 です。通常は、Omni が作ったものを `TryGetCurrent` で受け取り、自分では作りません。

## プロパティ

### Eye

```csharp
public Omni.Logical.Position3 Eye { get; }
```

描画するカメラの目の位置です。Logical 空間(写像前)の値で、錐台の原点と同じです。`WarpCenter` とは別の値で、観察カメラでは一致しません。

### IsBatchCameraView

```csharp
public bool IsBatchCameraView { get; }
```

BRG が描いてよい通常のカメラなら `true` です。`ViewKind` が `Camera` で、`IsCullingDataUsable` も `true` のときです。

### IsCullingDataUsable

```csharp
public bool IsCullingDataUsable { get; }
```

正確なカリングに必要な入力がすべてそろっているなら `true` です。`IsFailOpen` が `false`、錐台と `GpuFrame` が使える、論理と描画の Near・Far が正の有限な値、がすべて成り立つときです。

### CanUseShellCulling

```csharp
public bool CanUseShellCulling { get; }
```

Radial の殻(距離の範囲)による厳密な除外を使ってよいなら `true` です。`IsCullingDataUsable`、`IsRadialActive`、`IsEyeAtWarpCenter` がすべて `true` のときです。観察カメラでは、目からの距離だけでは見えるかどうかを証明できないので `false` です。

### CanUseConeCulling

```csharp
public bool CanUseConeCulling { get; }
```

通常の視錐台の側面の平面で除外してよいなら `true` です。`IsCullingDataUsable` が `true` で、写像が無効、または目が写像の中心にあるときです。観察カメラで写像が有効なときは、写像後に見える範囲が通常の錐台と一致しないので `false` です。

## メソッド

### Matches

```csharp
public bool Matches(EntityId viewId, ulong frameRevision)
```

`viewId` と `frameRevision` が、この値の `ViewId` と `FrameRevision` に一致するなら `true` です。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
