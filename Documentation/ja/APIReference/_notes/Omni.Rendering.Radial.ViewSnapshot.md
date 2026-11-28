---
description: "1 回のカメラ描画に対応する、Radial のビューの状態(写像の中心、目の位置、錐台、Near・Far、GPU 用の値)を持つ読み取り専用の値です。"
---
`ViewSnapshot` は、Omni が 1 台のカメラを描く準備のときに作る、変更できない値です。BRG や外部の描画経路は、`Shader.SetGlobal*` で書かれた値を読み直さず、[RadialViewRegistry.TryGetCurrent](api:Omni.RadialViewRegistry) で取り出したこの値を使います。

位置と距離は、名前ごとに空間が違います。`WarpCenter`、`Eye`、`NearClip`、`FarClip` と錐台は **Logical 空間(写像前)** の値です。`RenderNearClip`、`RenderFarClip`、`GpuFrame` は **描画空間(写像後)** の値です。座標の違いは [座標空間](doc:technical.coordinate-spaces) を見てください。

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

<!-- members -->

### CameraInstanceId

このビューのカメラの `EntityId` です(`Camera.GetEntityId()`)。

### ViewId

BRG のカリングが渡す `BatchCullingContext.viewID` に対応する `EntityId` です。

### ViewKey

`ViewId` を `EntityId.ToULong` で整数にした、BRG 用のビューの鍵です。

### FrameRevision

`RadialViewRegistry` が公開のたびに付ける、増えていく番号です。`Matches` で、同じ描画の値かどうかを確かめるのに使います。

### UnityFrameIndex

この値を公開した Unity のフレーム番号です。`TryGetCurrent` は、これが現在のフレームと同じ値だけを返します。

### ViewKind

ビューの種類です(`Camera`、`SceneView`、`Preview`、`Reflection`、`Other`)。BRG が描くのは `Camera` だけで、それ以外はカリングを省いて全部を表示する側へ倒します。

### WarpCenter

Radial の写像の中心です。Logical 空間(写像前)の位置で、距離はこの点から測ります。通常は描画するカメラの位置ですが、観察カメラのときは、描画するカメラの目と別の位置になります。

### Frustum

BRG の CPU のカリングへ渡す、Logical 空間の視錐台です。原点は `Eye` と同じで、`WarpCenter` ではありません。

### Eye

描画するカメラの目の位置です。Logical 空間(写像前)の値で、錐台の原点と同じです。`WarpCenter` とは別の値で、観察カメラでは一致しません。

### NearClip

論理 Near です。Logical 空間の距離(m)です。CPU の除外に使う場合は、安全のために小さい側へ丸めた値が入っています。

### FarClip

論理 Far です。Logical 空間の距離(m)です。

### RenderNearClip

描画空間(写像後)の Near です。Unity の描画の距離の単位です。

### RenderFarClip

描画空間(写像後)の Far です。Unity の描画の距離の単位です。

### Settings

CPU 側で写像を計算するための設定です。型は [RadialSettings](api:Omni.RadialSettings) です。

### GpuFrame

BRG 用のシェーダーや外部の描画経路へ渡す、カメラ相対の GPU 用の値です。型は [GpuFrame](api:Omni.Rendering.Radial.GpuFrame) です。

### IsRadialActive

このカメラで Radial の写像が有効なら `true` です。`false` のカメラでは、写像せずに相対位置をそのまま描きます。

### IsEyeAtWarpCenter

描画するカメラの目が写像の中心にあるなら `true` です。位置を比べて決めるのではなく、Radial の元(自己中心か、観察カメラか)の関係から決まります。

### IsFailOpen

カリングができないため、全部を表示する側へ倒す必要があるときに `true` です。

### IsBatchCameraView

BRG が描いてよい通常のカメラなら `true` です。`ViewKind` が `Camera` で、`IsCullingDataUsable` も `true` のときです。

### IsCullingDataUsable

正確なカリングに必要な入力がすべてそろっているなら `true` です。`IsFailOpen` が `false`、錐台と `GpuFrame` が使える、論理と描画の Near・Far が正の有限な値、がすべて成り立つときです。

### CanUseShellCulling

Radial の殻(距離の範囲)による厳密な除外を使ってよいなら `true` です。`IsCullingDataUsable`、`IsRadialActive`、`IsEyeAtWarpCenter` がすべて `true` のときです。観察カメラでは、目からの距離だけでは見えるかどうかを証明できないので `false` です。

### CanUseConeCulling

通常の視錐台の側面の平面で除外してよいなら `true` です。`IsCullingDataUsable` が `true` で、写像が無効、または目が写像の中心にあるときです。観察カメラで写像が有効なときは、写像後に見える範囲が通常の錐台と一致しないので `false` です。

### ViewSnapshot

ビューの状態の草案を作ります。`FrameRevision` と `UnityFrameIndex` は、公開のときに `RadialViewRegistry` が付けるので、作った直後は 0 と −1 です。通常は、Omni が作ったものを `TryGetCurrent` で受け取り、自分では作りません。

### Matches

`viewId` と `frameRevision` が、この値の `ViewId` と `FrameRevision` に一致するなら `true` です。
