---
id: "api.type.Omni.OmniNearPatch"
generated: true
description: "長い三角形の、カメラに近い部分を切り出して細かく描く、近傍切り出しの Component です。"
---
# OmniNearPatch

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.OmniNearPatch.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Render/OmniNearPatch.cs` |
| 継承・実装 | `MonoBehaviour` |
| Add Component | `Omni/Near Patch (Long Triangles)` |
| 属性 | `[DisallowMultipleComponent]` `[ExecuteAlways]` |

```csharp
public sealed class OmniNearPatch : MonoBehaviour
```

`OmniNearPatch` は、近傍切り出し(長い三角形のカメラに近い部分を切り出して細かく描く方式)の Component です。とても長い三角形(世界の辺が [LongEdge](./omni-near-patch.md#longedge) を超えるもの)を持つ物に付けます。

- 足す場所は 2 つです。Inspector の **Add Component** で **Omni > Near Patch (Long Triangles)** から足すか、MeshFilter を持つ物の Logical Transform の Inspector で **近傍切り出し(カメラの近くの長い三角形を CPU で切り出す)** をオンにします。Logical Transform に大きな倍率を入れたときは、長い三角形を持つ物へ自動で付きます。
- 描くたびに、視点を中心にした箱(一辺が 2 × [Reach](./omni-near-patch.md#reach))に入る部分を、CPU が double の精度で切り出します。それを、視点を原点にした小さな Mesh として描きます。float の頂点だけでは、視点の近くで面が欠けることがあるのを補うためです。
- 元の物はそのまま描きます。同じ面なので、重なっても見え方は変わりません。切り出した物は、Omni が作る隠れた Renderer です。
- 三角形は、Editor で Mesh から写して保存します([Bake](./omni-near-patch.md#bake))。Player で Mesh の Read/Write が無くても動きます。
- 保存できる三角形は [MaxTriangles](./omni-near-patch.md#maxtriangles) までです。それを超える Mesh には使えません。

```csharp
using Omni;
using UnityEngine;

var patch = gameObject.AddComponent<OmniNearPatch>(); // 有効になるときに自動で Bake します
patch.Reach = 100000f;    // 視点からこの距離(m)の箱を作り直す
patch.LongEdge = 100000f; // これより長い辺の三角形だけが対象
```

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=components&amp;type=omni-near-patch" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=components&type=omni-near-patch)

## Inspector の項目

- **Reach** (`m_Reach`、`float`、既定値 `100000f`)  
  Inspector に出る値で、視点からこの距離(m)の箱に入る部分を作り直します。既定は 100,000 m です。コードからは [Reach](./omni-near-patch.md#reach) で読み書きします。
- **Long Edge** (`m_LongEdge`、`float`、既定値 `1.0e5f`)  
  Inspector に出る値で、世界での辺の長さがこれ(m)を超える三角形だけを作り直します。既定は 100,000 m です。コードからは [LongEdge](./omni-near-patch.md#longedge) で読み書きします。

## 定数

### MaxTriangles

```csharp
public const int MaxTriangles = 65536
```

保存できる三角形の数の上限で、65,536 です。これを超える Mesh は対象にできません。

## 静的プロパティ

### PatchRenderers

```csharp
public static System.Collections.Generic.IReadOnlyList<Renderer> PatchRenderers { get; }
```

今ある Patch の Renderer の一覧です。Patch は隠れているので、選択の候補を集めるときに足すために使います。

## プロパティ

### Reach

```csharp
public float Reach { get; set; }
```

視点を中心に切り出す箱の、片側の距離(m)です。箱の一辺は 2 × この値です。1 より小さい値を入れると 1 になります。

### LongEdge

```csharp
public float LongEdge { get; set; }
```

作り直す対象にする、三角形の辺の長さ(世界、m)です。これを超える辺を持つ三角形だけが対象です。1 より小さい値を入れると 1 になります。

### IsBaked

```csharp
public bool IsBaked { get; }
```

保存した三角形が、今の MeshFilter の Mesh のものなら `true` です。MeshFilter や Mesh が無いとき、保存が空のとき、Mesh を差し替えたときは `false` です。

## 静的メソッド

### IsPatchRenderer

```csharp
public static bool IsPatchRenderer(Renderer renderer)
```

その Renderer が、視点の近くを作り直した Patch(Omni が作る隠れた Renderer)なら `true` です。

### TryGetPatchOwner

```csharp
public static bool TryGetPatchOwner(Renderer renderer, out GameObject owner)
```

Patch の Renderer なら、元の GameObject を `owner` に入れて `true` を返します。選択のときに、Patch ではなく元の物を選ぶために使います。

## メソッド

### Bake

```csharp
public bool Bake()
```

MeshFilter の Mesh の三角形を写して保存し、成功すると `true` を返します。Editor では Read/Write の無い Mesh も読めます。MeshFilter や Mesh が無い場合、Player で読めない Mesh、三角形が 0 個または [MaxTriangles](./omni-near-patch.md#maxtriangles) を超える Mesh は、写さずに `false` を返します。三角形でない submesh は無視します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
