---
id: developer.logical-and-render-coordinates
status: draft
description: "Logical の位置を描画の位置へ写す・戻す方法(RadialSettings.TryMap、TryUnmap)と、描画中のカメラの情報を読む方法(RadialViewRegistry)を、コード例と float へ早く変えない規則で示します。"
---
# 論理座標と描画座標を扱う

Omni には、2 つの座標があります。**論理座標**(写像前)は、Logical 座標のとおりの位置です。**描画座標**(写像後)は、対数の写像をかけたあとの、カメラからの相対位置です。このページは、2 つの間をコードで行き来する方法と、`float` へ変えるときの規則を示します。

## 要点

- 論理座標は `Scalar`・`Position3`・`Vector3` で持ちます。描画座標は `float3` で持ちます。
- 論理の相対位置を描画の相対位置へ写すのは `RadialSettings.TryMap`、戻すのは `TryUnmap` です。距離だけなら `TryMapDistance` と `TryUnmapDistance` です。
- 写像するのは、**カメラ(写像の中心)からの相対位置**です。絶対位置は写像しません。
- 描画中のカメラの写像の中心・設定・Near・Far は、`RadialViewRegistry.TryGetCurrent` で読みます。
- 巨大な絶対座標は、早く `float` へ変えません。Logical のまま差を求めてから、変えます。

### 同じ格子を横から見て、写像による変形を比べる

![論理空間の正方格子、頂点ごとの写像、原点だけを写像して形を保つ方式の比較](../../Shared/Diagrams/rigid-anchor-grid.svg)

3枚とも、図の左側にあるRadial Cameraの視点から格子へ向かう方向を、横から見た模式図です。下の矢印は左がカメラに近く、右が遠いことを示します。オレンジ色のひし形は**格子を置いた物体のローカル原点**です。写像後の2枚は、この原点を揃え、同じ倍率で拡大して見比べています。

| 図中のラベル | 何が見えているか |
| --- | --- |
| **Logical** | 写像前。格子は正方形です。 |
| **Per vertex** | 「頂点ごとに」という意味です。各頂点をカメラからの距離で写像すると、格子の手前と奥で縮む割合が違い、横に詰まります。図はその変形を横から示したものです。Unityの客観カメラでも、写像された形を外側から観察できます。 |
| **Rigid anchor** | 物体の原点を写像し、その原点で決めた一つの倍率を全頂点に使った結果です。格子の形が保たれます。この近似をRenderer単位で選ぶ部品が [RadialRigidAnchor](../APIReference/CSharp/Runtime/components/radial-rigid-anchor.md) です。 |

## 同じ点を、論理空間と描画空間で見る

**`E` は視点の位置、`P` は対象物体の点の位置です。** 左は写像前の論理空間で、両方ともワールド原点からの絶対座標です。`p = P − E` が視点から点への変位（向きと長さ）、`d = |p|` がその長さ、つまり距離です。右は同じ点を写像した結果で、視点が原点 `(0, 0, 0)` です。変位 `p′` の向きはそのままで、長さは `d` から `F(d)` になります。

<iframe class="omni-interactive" src="../../Shared/Interactive/coordinate-notation/index.html" title="論理空間と描画空間の記号を図で確かめる" loading="lazy" height="640"></iframe>

[座標図を単独で開く](../../Shared/Diagrams/coordinate-spaces.svg)

たとえばカメラが `E = (1000, 0, 0) m`、物体の点が `P = (1003, 4, 0) m` なら、`p = (3, 4, 0) m`、距離 `d = 5 m` です。`û = (0.6, 0.8, 0)` は長さを1にそろえた向きで、描画にはその向きへ `F(5)` だけ進んだ点 `p′` を使います。この例のカメラは、視点と写像の中心が一致しています。観察カメラで両者が分かれる場合は [座標空間](../05_TechnicalReference/coordinate-spaces.md) を参照してください。

図の下段は、同じ計算をCPUからGPUへ渡す流れです。

1. **CPUの `P`、`E`、`p`。** それぞれの `Q95.96 × 3` は、符号1ビット・整数部95ビット・小数部96ビットの値を、X・Y・Zに1個ずつ持つという意味です。まずこの精度で `P − E` を求めます。
2. **GPUへ渡す `m · 2ᵉ`。** 差だけを、3成分の浮動小数点の仮数 `m` と、3成分で共有する2の指数 `e` に分けます。上の例では `m = (0.75, 1, 0)`、`e = 2` で、各成分を4倍すると元の差になります。
3. **GPUの `p′` と `SV_Position`。** GPUは写像した位置 `p′` にカメラの回転 `R` と投影行列 `P_proj` を適用して、描画に使うクリップ座標 `SV_Position` を作ります。下に分かれる照明用の枝は、写像前の差から物理位置 `p_phys` を作ります。

| | 論理座標(写像前) | 描画座標(写像後) |
| --- | --- | --- |
| 型 | `Omni.Logical.Scalar`、`Position3`、`Vector3` | `float3`(`Unity.Mathematics`) |
| 精度 | Q95.96 の固定小数点(192 bit) | `float`(単精度) |
| 単位 | m | Unity の距離の単位 |
| 何を表すか | Scene の位置 | 写像したあとの、カメラからの相対位置 |
| どこで使うか | `Omni.Logical.Transform`、CPU の判定 | GPU の描画、Proxy |

写像の式と、$M$(View Scale)の意味は、[放射対数写像の定義](../05_TechnicalReference/radial-mapping.md) を見てください。`TryMap` は、その式を CPU で計算します。向きを保ち、距離だけを写します。

## 論理の位置を描画の位置へ写す

写像の中心(通常はカメラの位置)からの相対位置を求めて、`RadialSettings.TryMap` へ渡します。`RadialSettings` は、`RadialSettings.FromDriver(radialCamera)` で `RadialCamera` の現在値から作ります。

```csharp
using Omni;
using Unity.Mathematics;
using UnityEngine;
using L = Omni.Logical;

public static class MapExample
{
    public static bool TryMapToRender(
        Camera camera, L.Transform target, out float3 mapped)
    {
        mapped = float3.zero;
        RadialCamera radial = camera.GetComponent<RadialCamera>();
        L.Transform eye = camera.GetComponent<L.Transform>();
        if (radial == null || eye == null)
        {
            return false;
        }

        // 1. 論理座標のまま、カメラから見た相対位置を求める
        if (!eye.TryGetWorld(out L.Position3 eyePosition, out _, out _) ||
            !target.TryGetWorld(out L.Position3 targetPosition, out _, out _) ||
            !L.Position3.TryDifference(targetPosition, eyePosition, out L.Vector3 relative))
        {
            return false;
        }

        // 2. 写像する。入力は写像前の相対位置、出力は写像後の相対位置
        RadialSettings settings = RadialSettings.FromDriver(radial);
        return settings.TryMap(relative, out mapped);
    }
}
```

`TryMap` が `false` を返すのは、入力や結果が有限でないときです。失敗したときの `mapped` は 0 です。

## 描画の位置を論理の位置へ戻す

`TryUnmap` は、描画座標の相対位置を、論理の相対位置へ戻します。`TryMap` の逆です。結果は `Omni.Logical.Vector3` です。写像の中心の位置へ足すと、論理の絶対位置になります。

```csharp
using Omni;
using Unity.Mathematics;
using L = Omni.Logical;

public static class UnmapExample
{
    public static bool TryUnmapToLogical(
        RadialSettings settings, in L.Position3 center, float3 mapped,
        out L.Position3 position)
    {
        position = L.Position3.Zero;
        return settings.TryUnmap(mapped, out L.Vector3 relative) &&
               L.Position3.TryAdd(center, relative, out position);
    }
}
```

戻した位置の精度は、描画座標が `float` であることで決まります。遠い物体ほど、写像で距離が圧縮されているので、`float` の 1 刻みに対応する論理の距離が大きくなります。**戻した値を、元の位置の正本として保存しないでください。** 正本は Logical Transform の値です。

## 距離だけを写す・戻す

向きが要らないときは、距離だけを写せます。

| 方向 | メソッド | 入力 | 出力 |
| --- | --- | --- | --- |
| 論理 → 描画 | `RadialSettings.TryMapDistance` | `Scalar` の距離(0 以上) | `float` の描画の距離 |
| 描画 → 論理 | `RadialSettings.TryUnmapDistance` | `float` の描画の距離(0 以上) | `Scalar` の論理の距離 |
| 倍率 | `RadialSettings.TryGetLog2Scale` | `Scalar` の距離 | 描画の距離 ÷ 論理の距離の $\log_2$ |
| 位置と倍率を同時に | `RadialSettings.TryProject` | 相対位置 | 描画の相対位置と、倍率の $\log_2$ |

```csharp
using Omni;
using UnityEngine;
using L = Omni.Logical;

public static class DistanceMapExample
{
    public static void Run()
    {
        var settings = new RadialSettings(0f); // log2(M) = 0、つまり M = 1

        if (L.Scalar.TryParse("1000", out L.Scalar km) &&
            settings.TryMapDistance(km, out float rendered))
        {
            Debug.Log(rendered); // 約 9.967(M = 1 で、論理の 1 km)

            if (settings.TryUnmapDistance(rendered, out L.Scalar back))
            {
                Debug.Log(back); // 約 1000
            }
        }
    }
}
```

`RadialSettings` のコンストラクターは、`log2(M)` を引数に取ります。$M$ そのものは渡しません。

## 描画中のカメラの情報を読む

描画中のカメラの写像の中心、設定、Near・Far、GPU へ渡す値は、`RadialViewRegistry.TryGetCurrent` で読めます。カメラの `EntityId`(`camera.GetEntityId()`)を渡します。

```csharp
using Omni;
using Omni.Rendering.Radial;
using UnityEngine;
using UnityEngine.Rendering;

public static class ViewSnapshotProbe
{
    public static void Start()
    {
        RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
    }

    public static void Stop()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
    }

    private static void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
    {
        // 現在のフレームに公開された値だけを返します。前のフレームの値なら false です
        if (!RadialViewRegistry.TryGetCurrent(camera.GetEntityId(), out ViewSnapshot view))
        {
            return;
        }

        Debug.Log(
            $"{camera.name}: 写像の中心 = {view.WarpCenter}, " +
            $"論理 Near = {view.NearClip}, 論理 Far = {view.FarClip}, " +
            $"Radial 有効 = {view.IsRadialActive}");
    }
}
```

`ViewSnapshot` の主な項目です。

| 項目 | 内容 |
| --- | --- |
| `WarpCenter` | 写像の中心の論理の位置(`Position3`) |
| `Eye` | 目の論理の位置(`Position3`) |
| `NearClip`、`FarClip` | 論理の Near・Far(`Scalar`) |
| `RenderNearClip`、`RenderFarClip` | 描画用の Near・Far(`float`) |
| `Settings` | そのビューの `RadialSettings`。`TryMap` に使える |
| `GpuFrame` | GPU へ渡す値(`GpuFrame`) |
| `IsRadialActive` | そのカメラで写像が有効なとき `true` |
| `IsEyeAtWarpCenter` | 目と写像の中心が同じとき `true`(観察カメラでは `false`) |
| `IsFailOpen` | カリングできないために、全部を表示する側に倒しているとき `true` |

- **前のフレームの値は返りません。** `TryGetCurrent` が `false` のときは、値が無いものとして扱ってください。
- **`TryGetCurrent` が `true` を返す時点は、そのカメラの描画の準備が済んだあとです。** `beginCameraRendering` の自分の処理が、Omni の処理の前に呼ばれるか後に呼ばれるかは、保証がありません(未検証)。`false` のときは何もしないで、次のフレームを待ってください。独自の描画を足すときは、[独自の GPU 描画とつなぐ](external-draw-paths.md) の登録を使うと、描画の準備のあとに呼ばれます。
- `RadialViewRegistry` の中で、API リファレンスに載っている入口は `TryGetCurrent` だけです。

## float へ早く変えない

論理座標を `float` へ変える場面は、3 つに限ります。

1. **描画・Proxy・GPU との境界。** 写像したあとの相対位置(`TryMap`)、または、カメラ相対にしたあとの小さな値です。
2. **カメラ相対にした、小さな差。** `Position3.TryDifference` で Logical のまま差を求めてから、`Vector3.TryToFloat3` で変えます。
3. **表示のための数値。** UI の文字など、精度が要らない場面です。

次の書き方は避けてください。

```csharp
// 悪い例: 絶対位置を先に float へ変えてから、差を求めている
if (a.TryToFloat3(out float3 fa) && b.TryToFloat3(out float3 fb))
{
    float3 difference = fa - fb; // 巨大な位置では、小さな差が消える
}
```

```csharp
// 良い例: Logical のまま差を求め、小さくなってから float へ変える
if (L.Position3.TryDifference(a, b, out L.Vector3 difference) &&
    difference.TryToFloat3(out float3 small))
{
    // small は、2 点の差としての精度を保っている
}
```

`float` の精度は、1 万 m で約 1 mm、10 万 m で約 7.8 mm、100 万 m で約 6.3 cm です。1 天文単位($1.5\times10^{11}$ m)では、1 刻みが約 16 km($2^{14}$ m)になります。Logical 座標が持つ分解能($2^{-96}$ m)を、`float` へ変えた時点で失います。

Unity の `Transform` が `float` で持つ値は、Logical Transform から作る Proxy です。Unity の `transform.position` を読んで計算に使うと、同じ問題が起こります。位置の正本は、`Omni.Logical.Transform` の値です。

## 注意

- **`TryMap` は、中心からの相対位置を入れます。** 絶対位置を入れても、意味のある結果にはなりません。
- **写像の中心は、カメラの位置とは限りません。** 観察カメラでは、写像の中心と目が別です。確かめるときは、`ViewSnapshot.WarpCenter` と `IsEyeAtWarpCenter` を読みます。
- **カメラごとに写像は別です。** カメラが複数あるときは、そのカメラの `RadialCamera` から作った `RadialSettings`(または、`ViewSnapshot.Settings`)を使います。
- **写像しないカメラ(`RadialCamera` が無い、無効、正投影)の `TryMap` は、使いません。** そのカメラでは、相対位置はそのまま描画に使われます。`IsRadialActive` で見分けます。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| 写す・戻す | `Assets/Omni/Core/Runtime/RadialSettings.cs` | `TryMap`、`TryUnmap`、`TryMapDistance`、`TryUnmapDistance`、`TryProject`、`TryGetLog2Scale`、`FromDriver` |
| 描画中のカメラの情報 | `Assets/Omni/Core/Runtime/Render/RadialViewRegistry.cs` | `TryGetCurrent` |
| 情報の中身 | `Assets/Omni/Core/Runtime/Rendering/Radial/ViewSnapshot.cs` | `WarpCenter`、`Settings`、`IsRadialActive`、`IsEyeAtWarpCenter` |
| 描画側へ渡す値 | `Assets/Omni/Core/Documentation/ShaderApi.md` | 「外部描画経路」 |
| 安全域(Proxy が要る範囲) | `Assets/Omni/Core/Runtime/Render/Logical/PhysicalSafety.cs` | `DefaultLimit` |

## 関連

- [放射対数写像の定義](../05_TechnicalReference/radial-mapping.md)
- [RadialSettings(API リファレンス)](../APIReference/CSharp/Runtime/components/radial-settings.md)
- [RadialViewRegistry(API リファレンス)](../APIReference/CSharp/Runtime/rendering/radial-view-registry.md)
- [Runtime API の使い方](runtime-api.md)
- [独自の GPU 描画とつなぐ](external-draw-paths.md)
