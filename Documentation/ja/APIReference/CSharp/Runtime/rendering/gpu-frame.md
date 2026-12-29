---
id: "api.type.Omni.Rendering.Radial.GpuFrame"
generated: true
description: "シェーダーが写像と目の位置を解くための、カメラ相対の GPU 用の値です。"
---
# GpuFrame

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Rendering.Radial.GpuFrame.md に書く。 -->

| | |
| --- | --- |
| 種類 | 構造体 |
| 名前空間 | `Omni.Rendering.Radial` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Rendering/Radial/ViewSnapshot.cs` |

```csharp
public readonly struct GpuFrame
```

`GpuFrame` は、1 台のカメラの写像の設定と、目の位置、向きをまとめた値です。すべて有限な `float` です。[ViewSnapshot](./view-snapshot.md) の `GpuFrame` から読み、[RadialGlobalRenderSystem.WriteGpuFrameParameters](./radial-global-render-system.md) で `MaterialPropertyBlock` へ書きます。

目の位置は、巨大な絶対座標ではなく、写像の中心からの相対位置を **仮数と 2 の指数** に分けた形で持ちます(`EyeRelative` と `EyeRelativeExponent`)。写像の式は [Radial の写像](../../../../05_TechnicalReference/radial-mapping.md) を見てください。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=rendering&amp;type=gpu-frame" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=rendering&type=gpu-frame)

## フィールド

### Mode

```csharp
public readonly float Mode
```

写像をするかどうかです。`0` は写像する(Smooth Log)、`−1` は写像しません。

### Log2ViewScale

```csharp
public readonly float Log2ViewScale
```

View Scale *M* の 2 を底とする対数(log₂ *M*)です。*M* そのものは巨大になり得るので、対数のまま渡します。

### EyeRelative

```csharp
public readonly Vector4 EyeRelative
```

写像の中心から見た、目の相対位置の仮数です。実際の位置は `EyeRelative.xyz × 2^EyeRelativeExponent` です(写像前の Logical 空間)。`w` が 1 のときは自己中心の Orbit の写像前の表示の残りを表し、0 のときは通常の観察カメラの目を表します。

### EyeRelativeExponent

```csharp
public readonly float EyeRelativeExponent
```

`EyeRelative` に掛ける 2 の指数です。

### ViewRow0

```csharp
public readonly Vector4 ViewRow0
```

位置を含まない view 行列(回転だけ)の第 0 行です。

### ViewRow1

```csharp
public readonly Vector4 ViewRow1
```

位置を含まない view 行列(回転だけ)の第 1 行です。

### ViewRow2

```csharp
public readonly Vector4 ViewRow2
```

位置を含まない view 行列(回転だけ)の第 2 行です。

## コンストラクター

### GpuFrame

```csharp
public GpuFrame(float mode, float log2ViewScale, Vector4 eyeRelative, float eyeRelativeExponent, Vector4 viewRow0, Vector4 viewRow1, Vector4 viewRow2)
```

7 つの値から `GpuFrame` を作ります。通常は Omni が作った値を使うので、自分で作る必要はほとんどありません。非有限の値を渡しても作れますが、`IsFinite` が `false` になり、BRG は全部を表示する側へ倒します。

## プロパティ

### IsFinite

```csharp
public bool IsFinite { get; }
```

すべての値が有限なら `true` です。`false` のとき、BRG は全部を表示する側へ倒します。

### IsUsable

```csharp
public bool IsUsable { get; }
```

構築済みで各値が有限なら、シェルの判定に使えます。既定値や非有限の入力では、BRG は全部を表示する側へ倒します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
