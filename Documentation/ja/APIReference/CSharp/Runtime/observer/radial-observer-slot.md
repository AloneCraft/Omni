---
id: "api.type.Omni.Observer.RadialObserverSlot"
generated: true
description: "観察の枠 1 つの設定です。Camera と、レイアウトの上の枠の番号、種類、角度、画角を持ちます。"
---
# RadialObserverSlot

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Observer.RadialObserverSlot.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Observer` |
| アセンブリ | `Omni.RadialObserver` |
| ソース | `Assets/Omni/Core/Runtime/Observer/RadialObserverSlot.cs` |
| 継承・実装 | `MonoBehaviour` |
| Add Component | `Omni/Radial Observer Slot` |
| 属性 | `[DisallowMultipleComponent]` |

```csharp
public sealed class RadialObserverSlot : MonoBehaviour
```

観察の枠 1 つの設定です。枠の Camera と、レイアウトの上の枠の番号を持ちます。画面の上の配置と表示・非表示は [RadialObserverRig](./radial-observer-rig.md) が決め、カメラの距離と角度は [RadialObserverOrbit](./radial-observer-orbit.md) が Cinemachine で動かします。

同梱の Prefab の枠は次のとおりです。

| 番号 | 枠 | 種類 | Yaw | Pitch |
| --- | --- | --- | --- | --- |
| 0 | Orbit | `Orbit` | 0 | 25 |
| 1 | Front | `Fixed` | 0 | 0 |
| 2 | Right | `Fixed` | 90 | 0 |
| 3 | Top | `Fixed` | 0 | 89 |
| 4 | Iso | `Fixed` | 45 | 35.264 |

平行投影の Camera は使いません。Radial は平行投影では常に恒等の写像になり、変形後の世界を見られないためです。平行投影の Camera を設定すると、Inspector で値を変えたときに Console に警告を出します。詳しくは [Radial 観察カメラ](../../../../02_UserGuide/observer-camera.md) を見てください。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=observer&amp;type=radial-observer-slot" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=observer&type=radial-observer-slot)

## Inspector の項目

- **Camera** (`m_Camera`、`Camera`)  
  この枠の Camera です。この Camera に `RadialCamera` を付けないでください。付いている Camera は、Rig が警告を出して登録しません。
- **Index** (`m_Index`、`int`、範囲 0–RadialObserverLayout.SlotCount - 1)  
  レイアウトの上の枠の番号です（0〜4）。0 が周回の枠、1〜4 が固定の枠（Front、Right、Top、Iso）の位置です。
- **Kind** (`m_Kind`、`ObserverSlotKind`、既定値 `ObserverSlotKind.Orbit`)  
  枠の種類です。`Orbit` は自動で周回し、マウスで操作できます。`Fixed` は角度を固定します。
- **Yaw** (`m_Yaw`、`float`、範囲 -180–180)  
  固定の枠の水平角（度、−180〜180）です。Cinemachine の OrbitalFollow の水平軸の値として使います。`Orbit` の枠では使いません。
- **Pitch** (`m_Pitch`、`float`、範囲 -89–89)  
  固定の枠の仰角（度、−89〜89）です。Cinemachine の OrbitalFollow の垂直軸の値として使います。`Orbit` の枠では使いません。
- **Field Of View** (`m_FieldOfView`、`float`、範囲 5–120、既定値 `50f`)  
  この枠のカメラの垂直の画角（度、5〜120）です。

## プロパティ

### Camera

```csharp
public Camera Camera { get; }
```

この枠の Camera を返します。未設定なら、この GameObject とその子から（無効な子も含めて）最初の Camera を探して覚えます。

### Index

```csharp
public int Index { get; }
```

レイアウトの上の枠の番号を返します。

### Kind

```csharp
public ObserverSlotKind Kind { get; }
```

枠の種類を返します。

### Yaw

```csharp
public float Yaw { get; }
```

固定の枠の水平角（度）を返します。

### Pitch

```csharp
public float Pitch { get; }
```

固定の枠の仰角（度）を返します。

### FieldOfView

```csharp
public float FieldOfView { get; }
```

画角（度）を返します。

## メソッド

### Configure

```csharp
public void Configure(Camera camera, int index, ObserverSlotKind kind, float yaw, float pitch, float fieldOfView)
```

Camera、枠の番号、種類、水平角、仰角、画角をコードから設定します。Prefab の生成とテスト用です。枠の番号は 0〜4 に丸めます。ほかの値は丸めません。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
