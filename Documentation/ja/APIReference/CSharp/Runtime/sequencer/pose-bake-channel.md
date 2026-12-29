---
id: "api.type.Omni.Logical.PoseBakeChannel"
generated: true
description: "1 つの対象（カメラ、主光源など）の、時刻のサンプル列です。"
---
# PoseBakeChannel

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Logical.PoseBakeChannel.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Logical` |
| アセンブリ | `Omni.Sequencer.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Sequencer/Logical/PoseBakeChannel.cs` |
| 継承・実装 | `ISerializationCallbackReceiver` |
| 属性 | `[Serializable]` |

```csharp
public sealed class PoseBakeChannel : ISerializationCallbackReceiver
```

1 つの対象（カメラ、主光源など）の、時刻のサンプル列です。[PoseBake](./pose-bake.md) の中に保存します。

Logical の値は、サンプルごとの [ScalarField](../logical/scalar-field.md) ではなく、チャンネルごとの平らな `ulong` の配列に、固定小数点の raw の値（limb）のまま詰めます。シリアライズのたびの小さな配列の確保を避け、Asset の行数も小さくするためです。画角、クリップの範囲、光の強さ、色は空間の量ではないので、`float` と `Color` のまま持ちます。

持つ値は種類（[PoseBakeChannelKind](./pose-bake-channel-kind.md)）で決まります。

| 種類 | 持つ値 |
| --- | --- |
| `CameraPose` | 位置、回転、カメラの距離、注視点のオフセット、注視対象の索引、画角、クリップの範囲 |
| `LightRotation` | 回転、光の強さ、色 |

`CreateForBake` で作り、`Write*` でサンプルを書きます。`Write*` は索引を確かめません。範囲の外の索引や、その種類が持たない値を書くと例外になります。読むときは `TryRead*` か [PoseBakeSampler](./pose-bake-sampler.md) を使います。手順は [Sequencer と Pose Bake](../../../../02_UserGuide/sequencer.md) を見てください。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=sequencer&amp;type=pose-bake-channel" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=sequencer&type=pose-bake-channel)

## Inspector の項目

- **Target Path** (`m_TargetPath`、`string`、既定値 `""`)  
  対象を指す安定した識別子です（`"Camera"`、`"KeyLight"` など）。Clip と Track の Channel Target Path と照合します。
- **Kind** (`m_Kind`、`Omni.Logical.PoseBakeChannelKind`、既定値 `Omni.Logical.PoseBakeChannelKind.CameraPose`)  
  このチャンネルが動かす対象の種類です。
- **Sample Count** (`m_SampleCount`、`int`)  
  サンプルの数です。
- **Position Limbs** (`m_PositionLimbs`、`ulong[]`、既定値 `Array.Empty<ulong>()`)  
  位置のサンプルです。1 サンプルあたり X、Y、Z の 3 成分の raw の値を並べます。
- **Rotation Limbs** (`m_RotationLimbs`、`ulong[]`、既定値 `Array.Empty<ulong>()`)  
  回転のサンプルです。1 サンプルあたり X、Y、Z、W の 4 成分の raw の値（回転の 128 ビットの形式）を並べます。
- **Distance Limbs** (`m_DistanceLimbs`、`ulong[]`、既定値 `Array.Empty<ulong>()`)  
  カメラの距離のサンプルです。1 サンプルあたり 1 つの raw の値です。
- **Look Offset Limbs** (`m_LookOffsetLimbs`、`ulong[]`、既定値 `Array.Empty<ulong>()`)  
  注視点の Logical のオフセットのサンプルです。1 サンプルあたり 3 成分の raw の値です。
- **Target Indices** (`m_TargetIndices`、`int[]`、既定値 `Array.Empty<int>()`)  
  注視対象の索引のサンプルです。`PoseBake.TargetIds` の索引です。
- **Field Of View** (`m_FieldOfView`、`float[]`、既定値 `Array.Empty<float>()`)  
  画角（度）のサンプルです。
- **Near Clip** (`m_NearClip`、`float[]`、既定値 `Array.Empty<float>()`)  
  近いクリップの距離のサンプルです。
- **Far Clip** (`m_FarClip`、`float[]`、既定値 `Array.Empty<float>()`)  
  遠いクリップの距離のサンプルです。
- **Light Intensity** (`m_LightIntensity`、`float[]`、既定値 `Array.Empty<float>()`)  
  光の強さのサンプルです。
- **Light Color** (`m_LightColor`、`Color[]`、既定値 `Array.Empty<Color>()`)  
  光の色のサンプルです。

## プロパティ

### TargetPath

```csharp
public string TargetPath { get; }
```

対象を指す安定した識別子を返します。

### Kind

```csharp
public Omni.Logical.PoseBakeChannelKind Kind { get; }
```

このチャンネルが動かす対象の種類を返します。

### SampleCount

```csharp
public int SampleCount { get; }
```

サンプルの数を返します。

### HasPosition

```csharp
public bool HasPosition { get; }
```

位置のサンプルを、宣言した数だけ持つときに `true` を返します。サンプルの数が 0 なら `false` です。

### HasRotation

```csharp
public bool HasRotation { get; }
```

回転のサンプルを、宣言した数だけ持つときに `true` を返します。

### HasFieldOfView

```csharp
public bool HasFieldOfView { get; }
```

画角のサンプルを、宣言した数だけ持つときに `true` を返します。

### HasClipRange

```csharp
public bool HasClipRange { get; }
```

近いクリップと遠いクリップのサンプルを、どちらも宣言した数だけ持つときに `true` を返します。

### HasLightShading

```csharp
public bool HasLightShading { get; }
```

光の強さと色のサンプルを、どちらも宣言した数だけ持つときに `true` を返します。

### HasTargetIndices

```csharp
public bool HasTargetIndices { get; }
```

注視対象の索引のサンプルを、宣言した数だけ持つときに `true` を返します。

### HasDistance

```csharp
public bool HasDistance { get; }
```

カメラの距離のサンプルを、宣言した数だけ持つときに `true` を返します。

### HasLookOffset

```csharp
public bool HasLookOffset { get; }
```

注視点のオフセットのサンプルを、宣言した数だけ持つときに `true` を返します。

## 静的メソッド

### CreateForBake

```csharp
public static Omni.Logical.PoseBakeChannel CreateForBake(string targetPath, Omni.Logical.PoseBakeChannelKind kind, int sampleCount)
```

焼くときに、種類に合わせてサンプルの配列を確保したチャンネルを作ります。回転は両方の種類が持ちます。`CameraPose` は位置、距離、注視点のオフセット、注視対象の索引、画角、クリップの範囲を、`LightRotation` は光の強さと色を確保します。値はすべて 0 で始まります。

## メソッド

### OnBeforeSerialize

```csharp
public void OnBeforeSerialize()
```

何もしません。

### OnAfterDeserialize

```csharp
public void OnAfterDeserialize()
```

Unity が読み込んだ直後に呼びます。値ごとに 2 limb だった旧形式（Logical が 128 ビットだったころ）の位置、距離、注視点のオフセットを、同じ数値の今の形式へ広げます。回転の形式は変わっていないので、そのままです。

### WritePosition

```csharp
public void WritePosition(int index, in Omni.Logical.Position3 value)
```

`index` 番のサンプルの位置を書きます。`CameraPose` だけが持つ値です。

### WriteRotation

```csharp
public void WriteRotation(int index, in Omni.Logical.Quaternion value)
```

`index` 番のサンプルの回転を書きます。正規化はしません。

### WriteDistance

```csharp
public void WriteDistance(int index, in Omni.Logical.Scalar value)
```

`index` 番のサンプルのカメラの距離を書きます。`CameraPose` だけが持つ値です。

### WriteLookOffset

```csharp
public void WriteLookOffset(int index, in Omni.Logical.Vector3 value)
```

`index` 番のサンプルの注視点の Logical のオフセットを書きます。`CameraPose` だけが持つ値です。

### WriteCameraSettings

```csharp
public void WriteCameraSettings(int index, int targetIndex, float fieldOfView, float nearClip, float farClip)
```

`index` 番のサンプルの、注視対象の索引、画角（度）、近いクリップ、遠いクリップを書きます。`CameraPose` だけが持つ値です。

### WriteLightShading

```csharp
public void WriteLightShading(int index, float intensity, Color color)
```

`index` 番のサンプルの光の強さと色を書きます。`LightRotation` だけが持つ値です。

### TryReadPosition

```csharp
public bool TryReadPosition(int index, out Omni.Logical.Position3 value)
```

`index` 番のサンプルの位置を読みます。位置のサンプルが無いか、索引が範囲の外なら `false` を返し、`value` は原点です。

### TryReadRotation

```csharp
public bool TryReadRotation(int index, out Omni.Logical.Quaternion value)
```

`index` 番のサンプルの回転を読みます。保存した raw の値と一致させるため、正規化はしません。回転のサンプルが無いか、索引が範囲の外なら `false` を返し、`value` は恒等の回転です。

### TryReadDistance

```csharp
public bool TryReadDistance(int index, out Omni.Logical.Scalar value)
```

`index` 番のサンプルのカメラの距離を読みます。読めないときは `false` を返し、`value` は 0 です。

### TryReadLookOffset

```csharp
public bool TryReadLookOffset(int index, out Omni.Logical.Vector3 value)
```

`index` 番のサンプルの注視点のオフセットを読みます。読めないときは `false` を返し、`value` は 0 のベクトルです。

### TryReadTargetIndex

```csharp
public bool TryReadTargetIndex(int index, out int targetIndex)
```

`index` 番のサンプルの注視対象の索引を読みます。読めないときは `false` を返し、`targetIndex` は −1 です。

### TryReadFieldOfView

```csharp
public bool TryReadFieldOfView(int index, out float fieldOfView)
```

`index` 番のサンプルの画角（度）を読みます。読めないときは `false` を返し、`fieldOfView` は 0 です。

### TryReadClipRange

```csharp
public bool TryReadClipRange(int index, out float nearClip, out float farClip)
```

`index` 番のサンプルの近いクリップと遠いクリップを読みます。読めないときは `false` を返し、どちらも 0 です。

### TryReadLightShading

```csharp
public bool TryReadLightShading(int index, out float intensity, out Color color)
```

`index` 番のサンプルの光の強さと色を読みます。読めないときは `false` を返し、`intensity` は 0、`color` は白です。

### IsWellFormed

```csharp
public bool IsWellFormed()
```

宣言したサンプルの数と、配列の長さが合っているかを返します。サンプルの数が正で、回転と、その種類が持つすべての値の配列の長さが正しいときに `true` です。壊れたデータを途中まで読んで、別のサンプルの値を混ぜてしまうことを防ぎます。`PoseBake.TryValidate` がこれを使います。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
