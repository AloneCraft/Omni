---
id: "api.type.Omni.Logical.PoseBakeSampler"
generated: true
description: "焼いたサンプル列から、任意の時刻の値を Logical のまま求める関数です。"
---
# PoseBakeSampler

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Logical.PoseBakeSampler.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Logical` |
| アセンブリ | `Omni.Sequencer.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Sequencer/Logical/PoseBakeSampler.cs` |

```csharp
public static class PoseBakeSampler
```

焼いたサンプル列（[PoseBake](./pose-bake.md) と [PoseBakeChannel](./pose-bake-channel.md)）から、任意の時刻の値を Logical のまま求める静的な関数の集まりです。Scene にも Component にも触れないので、Edit Mode のテストからそのまま使えます。実行時のメモリの確保はありません。

使い方は 2 段です。

1. `TryResolveSample` で、時刻から前後のサンプルの索引と区間の中の比率を求めます。
2. `TrySample*` に索引と比率を渡して、値ごとに補間します。

```csharp
using L = Omni.Logical;

if (L.PoseBakeSampler.TryResolveSample(bake, time, out int i, out int next, out L.Scalar t, out var rejection) &&
    L.PoseBakeSampler.TrySamplePosition(channel, i, next, t, out L.Position3 position) &&
    L.PoseBakeSampler.TrySampleRotation(channel, i, next, t, out L.Quaternion rotation))
{
    // position と rotation を使う
}
```

`float` の比率を取る関数（画角、クリップの範囲、光）には、`t` を `float` にして（`t.TryToFloat(out float f)`）渡します。焼いた範囲の外の時刻は棄却せず、端のサンプルで止まります。範囲の端や丸めでわずかに外へ出た瞬間だけ別の経路に切り替わると、絵が跳ねるためです。詳しくは [Sequencer と Pose Bake](../../../../02_UserGuide/sequencer.md) を見てください。

**2点だけで試す。** 時刻0秒と1秒の位置Xをそれぞれ2 mと6 mにした等間隔の記録なら、0.5秒の位置は4 mです。最後より後を読むと6 mのままです。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=sequencer&amp;type=pose-bake-sampler" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=sequencer&type=pose-bake-sampler)

## 静的メソッド

### TryResolveSample

```csharp
public static bool TryResolveSample(Omni.Logical.PoseBake bake, double timeSeconds, out int index, out int nextIndex, out Omni.Logical.Scalar fraction, out Omni.Logical.PoseBakeRejection rejection)
```

時刻 `timeSeconds`（秒、シーケンスの時刻）から、区間の始まりのサンプルの索引 `index`、終わりの索引 `nextIndex`、区間の中の比率 `fraction`（0〜1 の Logical の値）を求めます。最初のサンプルより前は先頭、最後のサンプルより後は末尾に止まり、そのとき `index` と `nextIndex` は同じで、`fraction` は 0 です。`bake` が `null` なら `MissingAsset`、サンプルの数か間隔が 0 以下なら `EmptySamples`、比率を Logical の値にできなければ `InterpolationFailed` を `rejection` に入れて `false` を返します。

### TrySamplePosition

```csharp
public static bool TrySamplePosition(Omni.Logical.PoseBakeChannel channel, int index, int nextIndex, in Omni.Logical.Scalar fraction, out Omni.Logical.Position3 value)
```

前後のサンプルの位置を、Logical のまま線形に補間します。`channel` が `null`、位置のサンプルが無い、索引が範囲の外、または補間が範囲を超えたときは `false` を返します。`index` と `nextIndex` が同じか、比率が 0 なら、補間せずに `index` の値を返します。

### TrySampleRotation

```csharp
public static bool TrySampleRotation(Omni.Logical.PoseBakeChannel channel, int index, int nextIndex, in Omni.Logical.Scalar fraction, out Omni.Logical.Quaternion value)
```

前後のサンプルの回転を、正規化した線形補間（nlerp）で補間します。読めないとき、または正規化できないときは `false` を返します。`index` と `nextIndex` が同じか、比率が 0 なら、補間も正規化もせずに `index` の値を返します。

### TrySampleDistance

```csharp
public static bool TrySampleDistance(Omni.Logical.PoseBakeChannel channel, int index, int nextIndex, in Omni.Logical.Scalar fraction, out Omni.Logical.Scalar value)
```

前後のサンプルのカメラの距離を、Logical のまま線形に補間します。読めないとき、または補間が範囲を超えたときは `false` を返します。

### TrySampleLookOffset

```csharp
public static bool TrySampleLookOffset(Omni.Logical.PoseBakeChannel channel, int index, int nextIndex, in Omni.Logical.Scalar fraction, out Omni.Logical.Vector3 value)
```

前後のサンプルの注視点のオフセットを、Logical のまま線形に補間します。読めないとき、または補間が範囲を超えたときは `false` を返します。

### TrySampleFieldOfView

```csharp
public static bool TrySampleFieldOfView(Omni.Logical.PoseBakeChannel channel, int index, int nextIndex, float fraction, out float value)
```

前後のサンプルの画角（度）を、`float` で線形に補間します。画角は空間の量ではないので、`float` のまま扱います。読めないときは `false` を返します。

### TrySampleClipRange

```csharp
public static bool TrySampleClipRange(Omni.Logical.PoseBakeChannel channel, int index, int nextIndex, float fraction, out float nearClip, out float farClip)
```

前後のサンプルの近いクリップと遠いクリップを補間します。クリップの距離は桁で変わるので、線形ではなく対数で補間します。どちらかの値が 0 以下なら線形の補間にします。読めないときは `false` を返します。

### TrySampleLightShading

```csharp
public static bool TrySampleLightShading(Omni.Logical.PoseBakeChannel channel, int index, int nextIndex, float fraction, out float intensity, out Color color)
```

前後のサンプルの光の強さと色を、線形に補間します。読めないときは `false` を返し、`intensity` は 0、`color` は白です。

### TryFractionTo

```csharp
public static bool TryFractionTo(double fraction, out Omni.Logical.Scalar result)
```

0〜1 の `double` の比率を、Logical の値へ取り込みます。0 以下は 0、1 以上は 1 にします。`float` 1 回で受けると仮数が 24 ビットに落ちるので、上位と残差の 2 つの `float` に分けて取り込み、約 48 ビットの分解能を保ちます。取り込めないときは `false` を返し、`result` は 0 です。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
