---
id: "api.type.Omni.Rendering.Radial.ViewSnapshot"
generated: true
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

## フィールド

### CameraInstanceId

```csharp
public readonly EntityId CameraInstanceId
```

(説明はまだありません)

### ViewId

```csharp
public readonly EntityId ViewId
```

(説明はまだありません)

### ViewKey

```csharp
public readonly ulong ViewKey
```

(説明はまだありません)

### FrameRevision

```csharp
public readonly ulong FrameRevision
```

(説明はまだありません)

### UnityFrameIndex

```csharp
public readonly int UnityFrameIndex
```

(説明はまだありません)

### ViewKind

```csharp
public readonly Omni.Rendering.Radial.ViewKind ViewKind
```

(説明はまだありません)

### WarpCenter

```csharp
public readonly Omni.Logical.Position3 WarpCenter
```

(説明はまだありません)

### Frustum

```csharp
public readonly Omni.Rendering.Radial.Frustum Frustum
```

(説明はまだありません)

### NearClip

```csharp
public readonly Omni.Logical.Scalar NearClip
```

(説明はまだありません)

### FarClip

```csharp
public readonly Omni.Logical.Scalar FarClip
```

(説明はまだありません)

### RenderNearClip

```csharp
public readonly float RenderNearClip
```

(説明はまだありません)

### RenderFarClip

```csharp
public readonly float RenderFarClip
```

(説明はまだありません)

### Settings

```csharp
public readonly RadialSettings Settings
```

(説明はまだありません)

### GpuFrame

```csharp
public readonly Omni.Rendering.Radial.GpuFrame GpuFrame
```

(説明はまだありません)

### IsRadialActive

```csharp
public readonly bool IsRadialActive
```

(説明はまだありません)

### IsEyeAtWarpCenter

```csharp
public readonly bool IsEyeAtWarpCenter
```

(説明はまだありません)

### IsFailOpen

```csharp
public readonly bool IsFailOpen
```

(説明はまだありません)

## コンストラクター

### ViewSnapshot

```csharp
public ViewSnapshot(EntityId cameraInstanceId, EntityId viewId, Omni.Rendering.Radial.ViewKind viewKind, in Omni.Logical.Position3 warpCenter, in Omni.Rendering.Radial.Frustum logicalFrustum, in Omni.Logical.Scalar logicalNearClip, in Omni.Logical.Scalar logicalFarClip, float renderNearClip, float renderFarClip, in RadialSettings settings, in Omni.Rendering.Radial.GpuFrame gpuFrame, bool isRadialActive, bool isEyeAtWarpCenter, bool isFailOpen)
```

(説明はまだありません)

## プロパティ

### Eye

```csharp
public Omni.Logical.Position3 Eye { get; }
```

(説明はまだありません)

### IsBatchCameraView

```csharp
public bool IsBatchCameraView { get; }
```

(説明はまだありません)

### IsCullingDataUsable

```csharp
public bool IsCullingDataUsable { get; }
```

(説明はまだありません)

### CanUseShellCulling

```csharp
public bool CanUseShellCulling { get; }
```

(説明はまだありません)

### CanUseConeCulling

```csharp
public bool CanUseConeCulling { get; }
```

(説明はまだありません)

## メソッド

### Matches

```csharp
public bool Matches(EntityId viewId, ulong frameRevision)
```

(説明はまだありません)

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
