---
id: developer.external-draw-paths
status: draft
description: "Omni が集める Renderer の外で描く経路(GPU 駆動の独自の描画など)を ExternalDrawPaths でつなぐ手順と、その経路が持たないもの(Picking、比較表示、影)を示します。"
---
# 独自の GPU 描画とつなぐ

Omni は、Scene の Renderer、Terrain、BRG(Batch Renderer Group)を集めて、対数の写像をかけて描きます。**その外で描く経路**(Compute Shader で作ったバッファーを使う GPU 駆動の描画、`Graphics.RenderMeshIndirect` を使う描画など)は、Omni が見つけられません。この経路を、公開の入口 `ExternalDrawPaths` でつなぐ方法を示します。

## 要点

- 独自のカメラ用の値の書き込みは作りません。`ExternalDrawPaths.Register` で、必要な条件を登録します。
- 登録のしかたは 2 つあります。**条件だけを登録して、描画は自分で積む**方法と、**描画する関数を登録して、Omni に呼んでもらう**方法です。
- 外部の経路は、比較表示の変形前、Wireframe、対応点の線、Picking、Omni が管理する影を**持ちません**(現時点)。
- Scene View の比較表示が実物を隠しているときは、描いてはいけません。Omni は外部の経路の描画を止められないので、`ExternalDrawPaths.SuppressesComparisonTargets` を読んで、自分で従います。

<iframe class="omni-interactive" src="../../Shared/Interactive/api-map/index.html?area=rendering&amp;mode=1" title="独自の描画をカメラの描画へつなぐ" loading="lazy" height="360"></iframe>

図が表示されない場合は、[操作できる図を単独で開きます](../../Shared/Interactive/api-map/index.html?area=rendering&mode=1)。

## 前提

- 描画は、URP の Forward または Forward+ です。
- 外部の経路の物体には、対数に対応したシェーダーが要ります。物体ごとの値(`RadialInject.hlsl` の非 DOTS の経路)から、写像・深度・物理の照明の値を解きます。シェーダーの対応は [独自のシェーダーを対応させる](custom-shaders.md) を見てください。
- 写像する Camera には `RadialCamera` が付いている必要があります([C# から Omni を制御する](csharp-control.md))。

| 誰が実際の描画を呼ぶか | 有効化時に登録するもの | 無効化時 |
| --- | --- | --- |
| 自分の描画経路 | カメラに必要な条件を返す関数 | 返された登録を `Dispose()` |
| Omniに描画段階を選んでもらう | 描画設定と `Draw(context)` | 返された登録を `Dispose()` |

## 方法 1: 条件を登録して、描画は自分で積む

`ExternalDrawPaths.Register(Func<ExternalDrawRequirements>)` は、カメラごとの準備への参加を登録します。戻り値の `IDisposable` を `Dispose` すると、解除されます(何度 `Dispose` しても問題ありません)。

`ExternalDrawRequirements` の値は 3 つです。

| 値 | 意味 |
| --- | --- |
| `None` | このカメラでは何もしない |
| `CameraPacket` | カメラごとの値(`_OmniRadialCamera_*`)を有効にする |
| `SceneViewContent` | Scene View へ実際の形を出すことを宣言する。`CameraPacket` も有効になる |

- 関数は、カメラごとにメインスレッドで呼ばれます。軽く、例外を出さない関数にしてください。例外を出すと、ログが出て、その登録は自動で解除されます。
- BRG 用の「カメラ相対のインスタンスデータ」は、要求できません。
- `null` を渡すと、`ArgumentNullException` です。

```csharp
using System;
using Omni;
using UnityEngine;
using UnityEngine.Rendering;

public sealed class MyGpuDraw : MonoBehaviour
{
    private IDisposable m_Registration;

    private void OnEnable()
    {
        // Omni の Renderer が無い Scene View でも、Radial のカメラの値と描画を有効にしてもらう
        m_Registration = ExternalDrawPaths.Register(() => ExternalDrawRequirements.SceneViewContent);
        RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
    }

    private void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
        m_Registration?.Dispose();
        m_Registration = null;
    }

    private void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
    {
        // 比較表示が実物を隠す指示を出しているカメラには、描かない
        if (ExternalDrawPaths.SuppressesComparisonTargets(camera))
        {
            return;
        }

        // ここで、自分の描画(ScriptableRenderPass の登録など)を積む
    }
}
```

### 物体ごとの値を書く

外部の経路の物体は、描画のたびに、物体ごとの値を `MaterialPropertyBlock` へ書きます。

| 手順 | API |
| --- | --- |
| 描画中のカメラの情報を読む | `RadialViewRegistry.TryGetCurrent(camera.GetEntityId(), out ViewSnapshot)` |
| 物体の論理の姿勢を作る | `RenderPose.TryCreate(position, basis, precisionGuaranteed, out RenderPose)` |
| 写像の中心と、物体の姿勢から、物体ごとの変換を作る | `DrawTransform.TryCreate(in Position3, in RenderPose, out DrawTransform)` |
| 変換を書く | `RadialGlobalRenderSystem.WriteRadialTransformParameters(block, in drawTransform)` |
| カメラの値を書く | `RadialGlobalRenderSystem.WriteGpuFrameParameters(block, in viewSnapshot.GpuFrame)` |

`DrawTransform` は、カメラ相対の位置と基底を、仮数と 2 の指数に分けた値です。Scene や Prefab には保存されません。

```csharp
using Omni;
using Omni.Rendering.Radial;
using UnityEngine;
using L = Omni.Logical;

public static class ExternalDrawValues
{
    // pose は、描く物体の論理の姿勢です。block は、毎回使い回せます。
    public static bool TryWrite(
        Camera camera, in L.RenderPose pose, MaterialPropertyBlock block)
    {
        // 現在のフレームに公開された値だけを返します。false なら、このフレームは描きません
        if (!RadialViewRegistry.TryGetCurrent(camera.GetEntityId(), out ViewSnapshot view) ||
            !view.IsRadialActive)
        {
            return false;
        }

        if (!DrawTransform.TryCreate(view.WarpCenter, pose, out DrawTransform drawTransform))
        {
            return false;
        }

        block.Clear();
        RadialGlobalRenderSystem.WriteRadialTransformParameters(block, drawTransform);
        RadialGlobalRenderSystem.WriteGpuFrameParameters(block, view.GpuFrame);
        return true;
    }

    // 論理の位置から、姿勢を作る(回転なし、拡大なし)
    public static bool TryCreatePose(in L.Position3 position, out L.RenderPose pose)
    {
        return L.RenderPose.TryCreate(position, L.Matrix3x3.Identity, true, out pose);
    }
}
```

`TryGetCurrent` が `true` を返す時点は、そのカメラの描画の準備が済んだあとです。`beginCameraRendering` で、自分の処理を Omni の処理の前に呼ぶ形になっていないかは、確かめてください(順序は保証されていません。未検証です)。`false` のときは、描かずに次のフレームを待ちます。URP の `ScriptableRenderPass` の `RecordRenderGraph` の中で読むと、準備のあとに呼ばれます。

## 方法 2: 描画する関数を登録して、Omni に呼んでもらう

`ExternalDrawPaths.Register(in ExternalDrawSettings, Action<ExternalDrawContext>)` は、描画する関数を登録します。Omni が、カメラと描画の段階を選んで、関数を呼びます。

- 登録するときに、所有者、物体の論理の姿勢、論理の AABB、レイヤー、提出する段階(`ExternalDrawStage`: `DepthNormals`、`OpaqueColor`)、対応する投影(`ExternalDrawProjection`: `Standard`、`Radial`)を渡します。
- カメラの Culling Mask に、指定のレイヤーが含まれていないと、呼ばれません。論理の AABB が、そのカメラの範囲の外なら、呼ばれません。
- 呼ばれるときの `ExternalDrawContext` に、カメラ、`ViewSnapshot`(`View`)、登録した設定、現在の段階、描画命令の提出先(`Commands`)が入っています。
- 戻り値の `ExternalDrawRegistration` で、`Update(settings)`(設定の更新。所有者は変えられません)と `Dispose()`(解除)ができます。
- 関数が例外を出すと、ログが出て、その登録は解除されます。
- 対象は、Game View と Scene View の Forward または Forward+ です。
- 登録が 1 つ以上あるあいだ、条件 `SceneViewContent` が自動で登録されます。

```csharp
using System;
using Omni;
using UnityEngine;
using L = Omni.Logical;

public sealed class MyManagedDraw : MonoBehaviour
{
    [SerializeField] private Mesh m_Mesh;
    [SerializeField] private Material m_Material;

    private ExternalDrawRegistration m_Registration;
    private MaterialPropertyBlock m_Block;

    private void OnEnable()
    {
        m_Block = new MaterialPropertyBlock();

        // 物体の論理の姿勢と、変位を含む論理の AABB(Extents は半分の大きさ)を作る
        var logical = L.Transform.AddTo(gameObject);
        if (!logical.TryGetWorld(out L.Position3 position, out _, out _) ||
            !L.RenderPose.TryCreate(position, L.Matrix3x3.Identity, true, out L.RenderPose pose) ||
            !L.Scalar.TryParse("100", out L.Scalar half) ||
            !L.Aabb.TryCreate(position, new L.Vector3(half, half, half), out L.Aabb bounds))
        {
            return;
        }

        var settings = new ExternalDrawSettings(
            this, pose, bounds, gameObject.layer,
            ExternalDrawStage.OpaqueColor,
            ExternalDrawProjection.Standard | ExternalDrawProjection.Radial);

        m_Registration = ExternalDrawPaths.Register(settings, Draw);
    }

    private void OnDisable()
    {
        m_Registration?.Dispose();
        m_Registration = null;
    }

    private void Draw(ExternalDrawContext context)
    {
        if (!context.View.IsRadialActive)
        {
            return; // 写像しないカメラの描き方は、ここでは省略
        }

        if (!Omni.Rendering.Radial.DrawTransform.TryCreate(
                context.View.WarpCenter, context.Settings.Pose,
                out Omni.Rendering.Radial.DrawTransform drawTransform))
        {
            return;
        }

        m_Block.Clear();
        RadialGlobalRenderSystem.WriteRadialTransformParameters(m_Block, drawTransform);
        RadialGlobalRenderSystem.WriteGpuFrameParameters(m_Block, context.View.GpuFrame);

        // 描画命令は、Unity の RasterCommandBuffer のものを積みます
        context.Commands.DrawMesh(m_Mesh, Matrix4x4.identity, m_Material, 0, 0, m_Block);
    }
}
```

:::note[この方法の型について]
`ExternalDrawSettings`、`ExternalDrawContext`、`ExternalDrawRegistration`、`ExternalDrawStage`、`ExternalDrawProjection` は、コード上は `public` ですが、API リファレンスにはまだ載っていません(載っているのは `Register` と `SuppressesComparisonTargets` までです)。この方法は、将来の版で形が変わる可能性があります。
:::

## 外部の経路が持たないもの

現時点で、外部の経路は次を**持ちません**。これらを外部の経路でも扱う共通の入口は、まだありません。

| もの | 内容 |
| --- | --- |
| 比較表示の変形前の表示 | Scene View の比較表示の「変形前」を、外部の経路は自動では描きません |
| Wireframe | 外部の経路では描きません |
| 対応点の線 | 外部の経路の点を、Omni は知りません |
| Picking | クリックでの選択は、`Unavailable` になります |
| Omni が管理する影 | 外部の経路の物体は、Omni の影を落としません |

比較表示の変形前の表示と、対応点の線を、外部の経路が自分で扱うための入口が 3 つあります(`DrawsStandardComparison`、`CreateStandardComparisonFrame`、`RegisterComparisonPoints`。どれも `ExternalDrawPaths` のメンバー)。ただし、API リファレンスにはまだ載っていません。使うなら、同じ形のまま残る保証がないことを前提にしてください。

## 注意

- **`SuppressesComparisonTargets` が `true` のカメラには、描かないでください。** Omni の Renderer、Terrain、BRG は Omni が隠しますが、外部の経路は止められません。シェーダーが対数かどうかによらず、Renderer の収集の外で描く経路は、すべて従う必要があります。
- **`Register` の戻り値を、`Dispose` し忘れないでください。** 解除しないと、描画の準備に参加し続けます。
- **すでに GPU が参照しているバッファーは、`Dispose` したあとも、使い終わるまで持っていてください。**
- **シェーダーが対数に対応していない物体は、`RadialCamera` が有効な間、正しく写りません。** 対応の方法は、[独自のシェーダーを対応させる](custom-shaders.md) を見てください。
- **独自の「カメラ用の値の書き込み」を作らないでください。** 登録を通すと、Omni が管理します。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| 条件の登録と解除、比較表示の抑止 | `Assets/Omni/Core/Runtime/Render/ExternalDrawPaths.cs` | `Register`、`ExternalDrawRequirements`、`SuppressesComparisonTargets`、`DrawsStandardComparison`、`RegisterComparisonPoints` |
| 関数を登録して呼んでもらう形 | `Assets/Omni/Core/Runtime/Render/ExternalDrawPaths.Managed.cs` | `Register`、`ExternalDrawSettings`、`ExternalDrawContext`、`ExternalDrawRegistration`、`ScheduleManagedDraws` |
| 公開の入口と、持たないもの | `Assets/Omni/Core/Documentation/ShaderApi.md` | 「外部描画経路」 |
| 物体ごとの値 | `Assets/Omni/Core/Runtime/Rendering/Radial/DrawTransform.cs`、`Assets/Omni/Core/Runtime/Render/RadialGlobalRenderSystem.cs` | `DrawTransform.TryCreate`、`WriteRadialTransformParameters`、`WriteGpuFrameParameters` |
| 追加された時期 | `CHANGELOG.md` | `ExternalDrawPaths.Register` の項目 |

## 関連

- [ExternalDrawPaths(API リファレンス)](../APIReference/CSharp/Runtime/rendering/external-draw-paths.md)
- [ExternalDrawRequirements(API リファレンス)](../APIReference/CSharp/Runtime/rendering/external-draw-requirements.md)
- [RadialViewRegistry(API リファレンス)](../APIReference/CSharp/Runtime/rendering/radial-view-registry.md)
- [論理座標と描画座標を扱う](logical-and-render-coordinates.md)
- [独自のシェーダーを対応させる](custom-shaders.md)
- [既存の描画の仕組みと統合する](renderer-features.md)
