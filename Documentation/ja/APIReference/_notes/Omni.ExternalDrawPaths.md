---
description: "Omni が集める Renderer・Terrain・BRG の外で描く経路(GPU 駆動の独自の描画など)を、Omni のカメラの準備へつなぐ公開の入口です。"
---
`ExternalDrawPaths` は、Compute Shader のバッファーを使う描画や `Graphics.RenderMeshIndirect` を使う描画のように、Omni が見つけられない描画を Omni につなぐ静的クラスです。独自の「カメラ用の値の書き込み」は作らず、ここへ登録します。

登録のしかたは 2 つあります。

- **要件だけを登録して、描画は自分で積む**: `Register(Func<ExternalDrawRequirements>)`。
- **描画する関数を登録して、Omni に呼んでもらう**: `Register(in ExternalDrawSettings, Action<ExternalDrawContext>)`。

外部の経路は、比較表示の変形前、Wireframe、対応点の線、Picking(`Unavailable` になります)、Omni が管理する影を持ちません。Scene View の比較表示が実物を隠しているカメラには、描いてはいけません。`SuppressesComparisonTargets` で確かめてください。物体ごとの値の書き方と全体の手順は [独自の GPU 描画とつなぐ](doc:developer.external-draw-paths) を見てください。

```csharp
using System;
using Omni;

// Scene View でも、Radial のカメラの値と描画を有効にしてもらう
IDisposable registration =
    ExternalDrawPaths.Register(() => ExternalDrawRequirements.SceneViewContent);

// 使い終わったら解除する(何度 Dispose しても問題ありません)
registration.Dispose();
```

<!-- members -->

### Register(in ExternalDrawSettings, Action<ExternalDrawContext>)

描画する関数を登録します。Omni が、カメラと描画の段階を選んで `draw` を呼びます。戻り値の `ExternalDrawRegistration` の `Update` で設定を更新し、`Dispose` で解除します。`settings.Owner` が `null` なら `ArgumentException`、`draw` が `null` なら `ArgumentNullException` です。

登録が 1 つ以上あるあいだは、`ExternalDrawRequirements.SceneViewContent` が自動で登録されます。`draw` が例外を出すと、ログが出て、その登録は解除されます。この方法の型(`ExternalDrawSettings` など)は、API リファレンスにまだ載っていないので、将来の版で形が変わる可能性があります。

### SuppressesComparisonTargets

Scene View の比較表示が Radial 側の実物を隠す指示を出しているカメラなら `true` を返します。外部の経路は、`true` のカメラへ描いてはいけません。Omni は Renderer・Terrain・BRG を自分で隠せますが、外部の経路の描画は止められないためです。

`camera` が `null`、Scene View ではないカメラ、または Scene View の情報の供給元が無いときは `false` です。描画を登録する前に(`beginCameraRendering` など)、カメラごとに読んでください。

### Register(Func<ExternalDrawRequirements>)

外部の経路が必要とする要件を返す関数を登録します。関数はカメラごとにメインスレッドで呼ばれるので、軽く、例外を出さない関数にしてください。例外を出すと、ログが出て、その登録は自動で解除されます。

戻り値の `IDisposable` を `Dispose` すると登録を解除します(複数回の `Dispose` は無視されます)。`provider` が `null` なら `ArgumentNullException` です。BRG 用の「カメラ相対のインスタンスデータ」は、この登録では要求できません。
