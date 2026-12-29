---
id: "api.type.Omni.Logical.Transform"
generated: true
description: "Logical の位置・回転・符号付きの XYZ Scale を固定小数点で持つ、姿勢の正本の Component です。"
---
# Logical Transform

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Logical.Transform.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Logical` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Logical/Transform.cs` |
| 継承・実装 | `MonoBehaviour, Omni.Logical.ISceneViewPositionProvider, ISerializationCallbackReceiver` |
| Add Component | `Omni/Logical Transform` |
| 属性 | `[ExecuteAlways]` `[DisallowMultipleComponent]` |

```csharp
public sealed class Transform : MonoBehaviour, Omni.Logical.ISceneViewPositionProvider, ISerializationCallbackReceiver
```

`Omni.Logical.Transform`（Add Component の `Omni/Logical Transform`）は、位置・回転・Scale の正本です。位置と Scale は `Scalar`（Q95.96、192 bit）、回転は Q1.126（128 bit）の `Quaternion` で持ちます。Unity の Transform は、有限な値へ変換した表示用の写し（Proxy）です。

- 親子の合成は、直接の親にある `Omni.Logical.Transform` とだけ行います。階層の規則は [TransformHierarchy](./transform-hierarchy.md) を見てください。
- コードからプロパティを書き換えても、Unity の Transform はすぐには変わりません。合わせるときは `SyncUnityTransform()` を呼びます。Inspector での編集、Undo、有効化のときは Omni が合わせます。
- Edit Mode で、安全域の中にある物体の Unity の Transform を Scene View で動かすと、その値を `float` の精度で取り込みます。安全域の外では取り込まず、Logical の値で書き戻します。
- `Omni.Logical` の `Transform` は Unity の `Transform` と同じ名前です。`using L = Omni.Logical;` のように別名を付けると区別できます。

仕組みと例は [Logical 座標と Proxy](../../../../02_UserGuide/logical-transform.md) を見てください。

```csharp
using UnityEngine;
using L = Omni.Logical;

var logical = GetComponent<L.Transform>();
if (L.Scalar.TryParse("149597870700", out L.Scalar au) &&
    logical.SetWorld(new L.Position3(new L.Vector3(au, L.Scalar.Zero, L.Scalar.Zero)),
                     L.Quaternion.Identity, L.Vector3.One))
{
    logical.SyncUnityTransform(); // Unity の Transform（Proxy）を今の値に合わせる
}
```

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=components&amp;type=logical-transform" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=components&type=logical-transform)

## Inspector の項目

- **Position X** (`m_PositionX`、`ulong[]`、既定値 `new ulong[Omni.Logical.Precision.LimbCount]`)  
  ローカルの位置の X を、固定小数点の生のデータ（64 bit × 3）で保存します。Inspector では、この配列ではなく「位置」の欄で編集します。
- **Position Y** (`m_PositionY`、`ulong[]`、既定値 `new ulong[Omni.Logical.Precision.LimbCount]`)  
  ローカルの位置の Y の保存データです。形式は `m_PositionX` と同じです。
- **Position Z** (`m_PositionZ`、`ulong[]`、既定値 `new ulong[Omni.Logical.Precision.LimbCount]`)  
  ローカルの位置の Z の保存データです。形式は `m_PositionX` と同じです。
- **Rotation X** (`m_RotationX`、`ulong[]`、既定値 `new ulong[Omni.Logical.IntRaw128.LimbCount]`)  
  ローカルの回転（Quaternion）の X を、固定小数点の生のデータ（64 bit × 2）で保存します。Inspector では「Rotation」の欄（Euler 角）で編集します。
- **Rotation Y** (`m_RotationY`、`ulong[]`、既定値 `new ulong[Omni.Logical.IntRaw128.LimbCount]`)  
  ローカルの回転の Y の保存データです。形式は `m_RotationX` と同じです。
- **Rotation Z** (`m_RotationZ`、`ulong[]`、既定値 `new ulong[Omni.Logical.IntRaw128.LimbCount]`)  
  ローカルの回転の Z の保存データです。形式は `m_RotationX` と同じです。
- **Rotation W** (`m_RotationW`、`ulong[]`、既定値 `new ulong[Omni.Logical.IntRaw128.LimbCount]`)  
  ローカルの回転の W の保存データです。形式は `m_RotationX` と同じです。
- **Scale X** (`m_ScaleX`、`ulong[]`、既定値 `new ulong[Omni.Logical.Precision.LimbCount]`)  
  ローカルの Scale の X を、固定小数点の生のデータ（64 bit × 3）で保存します。符号付きです。Inspector では「Scale」の欄で編集します。
- **Scale Y** (`m_ScaleY`、`ulong[]`、既定値 `new ulong[Omni.Logical.Precision.LimbCount]`)  
  ローカルの Scale の Y の保存データです。形式は `m_ScaleX` と同じです。
- **Scale Z** (`m_ScaleZ`、`ulong[]`、既定値 `new ulong[Omni.Logical.Precision.LimbCount]`)  
  ローカルの Scale の Z の保存データです。形式は `m_ScaleX` と同じです。

## プロパティ

### HasDetectedConflictingWriter

```csharp
public bool HasDetectedConflictingWriter { get; }
```

Omni が書いた後に、ほかの経路でこの Unity の Transform が書き換えられたことを検出していれば `true` です。このプロパティは Editor と Development Build にだけあります。それ以外のビルドで使うコードは `#if UNITY_EDITOR || DEVELOPMENT_BUILD` で囲んでください。

### LocalPosition

```csharp
public Omni.Logical.Vector3 LocalPosition { get; set; }
```

ローカルの位置です。固定小数点のまま読み書きします。

### LocalRotation

```csharp
public Omni.Logical.Quaternion LocalRotation { get; set; }
```

ローカルの回転です。設定した値は正規化して持ちます。正規化できない値を設定すると、単位の回転（Identity）になります。

### LocalScale

```csharp
public Omni.Logical.Vector3 LocalScale { get; set; }
```

ローカルの符号付きの XYZ Scale です。固定小数点のまま読み書きします。

### IsPoseNeutralizedForFiniteProxy

```csharp
public bool IsPoseNeutralizedForFiniteProxy { get; }
```

直前の `SyncUnityTransform()` で、安全域の外にあったために、Unity の Transform が正本ではない値（精度を落とした値、Camera の原点の Proxy、またはプレースホルダ）になっていれば `true` です。安全域の外かどうかは、Unity の Transform の値ではなく、このプロパティで判断してください。

### IsUnityTransformPlaceholder

```csharp
public bool IsUnityTransformPlaceholder { get; }
```

直前の `SyncUnityTransform()` で、Unity の Transform にプレースホルダ（位置 0・Scale 1）を書いていれば `true` です。`IsPoseNeutralizedForFiniteProxy` が `true` で、こちらが `false` なら、精度を落とした値が入っています。

## 静的メソッド

### AddTo

```csharp
public static Omni.Logical.Transform AddTo(global::UnityEngine.GameObject target)
```

コードから `Omni.Logical.Transform` を足すための入口です。`AddComponent` を直接呼ばず、こちらを使ってください。親に Logical Transform が無ければ、根から順に確認の画面を出さずに付けてから、`target` に付けます。すでに付いていれば、それを返します。`target` が `null` のときは `ArgumentNullException` を投げます。

## メソッド

### TryGetWorld

```csharp
public bool TryGetWorld(out Omni.Logical.Position3 worldPosition, out Omni.Logical.Quaternion worldRotation, out Omni.Logical.Scalar worldScale)
```

親を合成した world の位置と回転、および Scale を返します。`worldScale` は、world の Scale の XYZ の絶対値の最大です。軸ごとの値が要るときは `TryGetWorldTrs` を使います。計算できないときは `false` を返します。

### TryGetWorldTrs

```csharp
public bool TryGetWorldTrs(out Omni.Logical.Position3 worldPosition, out Omni.Logical.Quaternion worldRotation, out Omni.Logical.Vector3 worldScale)
```

親を合成した world の位置、回転、符号付きの XYZ Scale を返します。演算が範囲を超える、親の基底から Scale を分解できない、親の深さが 256 を超える、などのときは `false` を返します。

### TryGetWorldAffine

```csharp
public bool TryGetWorldAffine(out Omni.Logical.Position3 worldPosition, out Omni.Logical.Matrix3x3 worldBasis)
```

親を合成した world の位置と、回転・非均一の Scale・Shear を含む 3×3 の基底を返します。`TryGetWorldTrs` の Scale は基底を分解した値で、Shear を表せません。Shear を含む姿勢を正確に扱うときは、こちらを使います。

### SetWorld

```csharp
public bool SetWorld(in Omni.Logical.Position3 worldPositionFixed, in Omni.Logical.Quaternion worldRotation, in Omni.Logical.Vector3 worldScaleFixed)
```

world の位置・回転・Scale を指定し、親を考慮したローカルの値にして設定します。回転を正規化できない、親の Scale が 0 などで逆変換できない、演算が範囲を超える、のどれかのときは、何も変えずに `false` を返します。Unity の Transform は変えないので、必要なら `SyncUnityTransform()` を呼びます。

### TranslateWorld

```csharp
public bool TranslateWorld(in Omni.Logical.Vector3 worldDelta)
```

world の差分 `worldDelta` を、親の基底でローカルの差分にしてから位置に足します。巨大な絶対位置を `float` にせずに動かせます。親の基底を逆変換できない、または結果が範囲を超えるときは、何も変えずに `false` を返します。

### CaptureFromTransform

```csharp
public bool CaptureFromTransform(global::UnityEngine.Transform source)
```

`source` のローカルの位置・回転・Scale（`float`）を、この Logical Transform のローカルの値として取り込みます。取り込む値は `float` の精度です。値が有限でない、または回転を正規化できないときは、何も変えずに `false` を返します。`source` が `null` なら `ArgumentNullException` を投げます。

### SyncUnityTransform

```csharp
public void SyncUnityTransform()
```

ローカルの Logical の値を、Unity の Transform（Proxy）へ書きます。安全域の外でも、`float` で表せる間はその値を書きます（正本としては扱いません）。world の値が 10¹⁸ m を超えるなど `float` で表せないときは、位置 0・Scale 1 のプレースホルダを書きます。`RadialCamera` を持つ Camera が安全域の外にあるときは、位置を原点にし、回転だけを合わせます。値が同じなら書きません。

### IsInForbiddenHierarchyPlacement

```csharp
public bool IsInForbiddenHierarchyPlacement()
```

禁止の配置（Logical Transform → 通常の Transform → Logical Transform）にあれば `true` を返します。`TransformHierarchy.IsValid` と同じ判定です。

### TryBakeToUnityTransformLossy

```csharp
public bool TryBakeToUnityTransformLossy(out Omni.Logical.DetachResult result)
```

今のローカルの値を、Logical Transform を残したまま Unity の Transform へ書きます。位置または Scale が `float` で表せないときは、何も変えずに `false` を返し、`result.Status` は `FloatRangeExceeded` です。

### TryDetach

```csharp
public bool TryDetach(out Omni.Logical.DetachResult result)
```

今のローカルの値を Unity の Transform へ書いてから、この Logical Transform を削除します。直接の子の Logical Transform は 1 段上の親へ移し、world の姿勢を保ちます。Edit Mode では Undo できます。失敗したときは Scene を元のままにして `false` を返し、理由を `result.Status`（[DetachStatus](./detach-status.md)）で返します。

### OnBeforeSerialize

```csharp
public void OnBeforeSerialize()
```

Unity の保存の処理から呼ばれます。何もしません。直接呼ぶ必要はありません。

### OnAfterDeserialize

```csharp
public void OnAfterDeserialize()
```

Unity の読み込みの処理から呼ばれます。読み込んだ個体であることを記録します。直接呼ぶ必要はありません。Add Component で新しく作った個体だけが、有効化のときに Unity の Transform の値を取り込みます。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
