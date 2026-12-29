---
id: developer.sequencer-api
status: draft
description: "Pose Bake(焼き込んだカメラと光源の姿勢)をコードから作る・読む・検証する方法と、Logical の経路(ILogicalPath、LogicalPathPlayer)の使い方を、コード例で示します。"
---
# Sequencer をコードから使う

Omni の Sequencer は、演出のカメラと光源の姿勢を、Logical のまま扱います。このページは、**Pose Bake**(姿勢を等間隔の時刻で焼き込んだデータ)をコードから作る・読む・検証する方法と、**Logical の経路**(`ILogicalPath`、`LogicalPathPlayer`)の使い方を、コード例で示します。操作と考え方は [Sequencer と Pose Bake](../02_UserGuide/sequencer.md) を見てください。

## PoseBakeSampler の時刻を変える

時刻を中点に合わせてみてください。位置とクリップ距離では、同じ2サンプル間でも中間値が異なります。その後でコード例の時間範囲を読むと、端で返る値も追えます。

<iframe class="omni-interactive" src="../../Shared/Interactive/rendering-examples/index.html?case=pose" title="PoseBakeSampler の時刻を変える" loading="lazy" height="585"></iframe>

[図を別のタブで開く](../../Shared/Interactive/rendering-examples/index.html?case=pose)

## 要点

- Pose Bake は `PoseBake`(`ScriptableObject`)です。サンプルの列を、`PoseBakeChannel` に Logical の固定小数点のまま持ちます。
- Omni 0.1 には、`PoseBake` を作る画面やメニューはありません。`PoseBakeChannel` にサンプルを書き、`PoseBake.SetData` で設定して、スクリプトで Asset として保存します。
- 任意の時刻の姿勢は、`PoseBakeSampler` で、Logical のまま補間して読みます。
- 使えない焼き込みは、`PoseBake.TryValidate` が理由(`PoseBakeRejection`)を返します。
- Logical の経路は、名前空間 Omni.Sequencer.Path の型です。コード上は `public` ですが、API リファレンスにはまだ載っていません。

## 前提

- Pose Bake の型は、アセンブリ Omni.Sequencer.Runtime の、名前空間 `Omni.Logical` にあります。Timeline のトラックは、Omni と同じ版の Omni Timeline(`com.alonecraft.omni.timeline`)と、Unity の Timeline(`com.unity.timeline`)が要ります([導入手順](../01_QuickStart/install.md))。
- 空間の値は、`Scalar`・`Position3`・`Quaternion` のまま保存します。`float` や `double` にしません。`double` を使うのは、時刻(最初のサンプルの時刻と間隔)だけです。画角、クリップ、光の強さと色は、空間の量ではないので `float` です。

## 焼き込んだ姿勢を読む

### 使える焼き込みかを確かめる

再生の前に、`PoseBake.TryValidate` で、そのまま使えるかを確かめます。

| 引数 | 内容 |
| --- | --- |
| `expectedSceneGuid` | 現在の Scene の GUID。空なら照合しません |
| `expectedSourceGuid` | 焼いたシーケンス(Timeline のアセット)の GUID。空なら照合しません |
| `expectedContentHash` | シーケンスの内容のハッシュ。空なら照合しません |
| `rejection`(出力) | 使えない理由 |

固定小数点の構成(総ビット数、小数部のビット数)は、いつも照合されます。構成の違う Omni の版で作った焼き込みを使わないためです。構成は Omni の版ごとに固定で、設定では変わりません。

`PoseBakeRejection` の主な値です(全部は API リファレンスを見てください)。

| 値 | 意味 |
| --- | --- |
| `None` | 使える |
| `MissingAsset` | 焼き込みが割り当てられていない |
| `FormatVersionMismatch` | データの形式の版が違う |
| `PrecisionMismatch` | 焼いたときと、固定小数点の構成が違う |
| `SceneMismatch`、`SourceMismatch`、`ContentHashMismatch` | 焼いた元と、いまの Scene・シーケンス・内容が違う |
| `EmptySamples` | サンプルが無い、または配列の長さが食い違っている |
| `ChannelUnavailable` | 求めた種類のデータをチャンネルが持っていない |
| `InterpolationFailed` | 値の復元、または補間が失敗した |

### 任意の時刻の姿勢を読む

手順は、次の 3 つです。

1. `PoseBake.TryGetChannel(targetPath, out channel)` で、対象のチャンネルを引く。
2. `PoseBakeSampler.TryResolveSample(bake, time, out index, out next, out fraction, out rejection)` で、前後のサンプルと、区間の中の比率を求める。範囲の外の時刻は、端のサンプルに寄せられます(失敗しません)。
3. `PoseBakeSampler.TrySamplePosition`、`TrySampleRotation` などで、補間した値を読む。位置と回転は Logical のまま補間します。

```csharp
using L = Omni.Logical;

public static class PoseBakeReader
{
    public static bool TryRead(
        L.PoseBake bake, string targetPath, double timeSeconds,
        out L.Position3 position, out L.Quaternion rotation, out float fieldOfView,
        out L.PoseBakeRejection rejection)
    {
        position = L.Position3.Zero;
        rotation = L.Quaternion.Identity;
        fieldOfView = 0f;

        if (bake == null)
        {
            rejection = L.PoseBakeRejection.MissingAsset;
            return false;
        }

        // Scene や内容の照合は、空文字なら省かれます
        if (!bake.TryValidate("", "", "", out rejection))
        {
            return false;
        }

        if (!bake.TryGetChannel(targetPath, out L.PoseBakeChannel channel))
        {
            rejection = L.PoseBakeRejection.ChannelUnavailable;
            return false;
        }

        if (!L.PoseBakeSampler.TryResolveSample(
                bake, timeSeconds, out int index, out int next, out L.Scalar fraction, out rejection))
        {
            return false;
        }

        if (!L.PoseBakeSampler.TrySamplePosition(channel, index, next, in fraction, out position) ||
            !L.PoseBakeSampler.TrySampleRotation(channel, index, next, in fraction, out rotation) ||
            !fraction.TryToFloat(out float t) ||
            !L.PoseBakeSampler.TrySampleFieldOfView(channel, index, next, t, out fieldOfView))
        {
            rejection = L.PoseBakeRejection.InterpolationFailed;
            return false;
        }

        rejection = L.PoseBakeRejection.None;
        return true;
    }
}
```

位置と回転の補間は、`Scalar` の比率(`fraction`)で行います。画角やクリップの補間は、`float` の比率を取ります。

Timeline の中で、時刻に対応するクリップを見つけて読むには、`PoseBakeTrack.TrySamplePose` が使えます。Play の外から、再生と同じ時刻の対応で読めます。

```csharp
using Omni.Logical;
using UnityEngine.Timeline;

public static class TimelinePoseProbe
{
    public static bool TryGet(
        TimelineAsset timeline, string channelPath, double seconds,
        out Position3 position, out Quaternion rotation, out PoseBakeRejection rejection)
    {
        // 照合の識別子を空にすると、照合しません
        return PoseBakeTrack.TrySamplePose(
            timeline, channelPath, seconds, "", "", "",
            out position, out rotation, out rejection);
    }
}
```

## Pose Bake を作る

Editor のスクリプトで、サンプルを書いて、Asset として保存します。

1. `PoseBakeChannel.CreateForBake(targetPath, kind, sampleCount)` で、チャンネルを作る。`kind` は `PoseBakeChannelKind.CameraPose`(カメラ)か `LightRotation`(主光源)。
2. サンプルごとに `WritePosition`、`WriteRotation`、`WriteDistance`、`WriteLookOffset`、`WriteCameraSettings`(カメラ)、または `WriteLightShading`(光源)で書く。
3. `PoseBake.SetData(...)` で、識別情報と、チャンネルを設定する。
4. `AssetDatabase.CreateAsset` で保存する。

カメラのチャンネルは、位置、回転、カメラの距離、注視点のオフセット、注視対象の索引、画角、クリップ範囲のすべてを持つ形でないと、`TryValidate` を通りません(`PoseBakeChannel.IsWellFormed`)。`CreateForBake` が配列をすべて作るので、使わない項目は 0 のままにします。

```csharp
#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using L = Omni.Logical;

public static class PoseBakeBuilder
{
    // 1 天文単位の距離を、10 秒で通り過ぎるカメラの例
    public static L.PoseBake Build(string assetPath)
    {
        const int count = 11; // 1 秒ごとのサンプル
        if (!L.Scalar.TryParse("149597870700", out L.Scalar au))
        {
            return null;
        }

        L.PoseBakeChannel channel = L.PoseBakeChannel.CreateForBake(
            "Main Camera", L.PoseBakeChannelKind.CameraPose, count);

        for (int i = 0; i < count; i++)
        {
            // 位置: 1 天文単位を 10 等分して進む
            if (!L.Scalar.TryFromDouble(i / (double)(count - 1), out L.Scalar t) ||
                !L.Scalar.TryMultiply(au, t, out L.Scalar x))
            {
                return null;
            }

            var position = new L.Position3(new L.Vector3(x, L.Scalar.Zero, L.Scalar.Zero));
            channel.WritePosition(i, position);
            channel.WriteRotation(i, L.Quaternion.Identity);
            channel.WriteDistance(i, L.Scalar.Zero);
            channel.WriteLookOffset(i, L.Vector3.Zero);
            channel.WriteCameraSettings(i, -1, 60f, 0.3f, 1000f); // 注視対象なし、画角 60 度、Near、Far
        }

        var bake = ScriptableObject.CreateInstance<L.PoseBake>();
        bake.SetData(
            sceneGuid: "", sourceGuid: "", sourceContentHash: "",
            bakedUtc: System.DateTime.UtcNow.ToString("o"),
            startTimeSeconds: 0.0, sampleIntervalSeconds: 1.0, sampleCount: count,
            targetIds: new string[0], channels: new[] { channel });

        AssetDatabase.CreateAsset(bake, assetPath);
        AssetDatabase.SaveAssets();
        return bake;
    }
}
#endif
```

- 時刻は、`startTimeSeconds` と `sampleIntervalSeconds`(秒)で決めます。最後のサンプルの時刻は、`PoseBake.EndTimeSeconds` で読めます。
- `PoseBake.SetData` は、「ベイカーからのみ呼ぶ想定」のメソッドです。上のように、自分でベイカーを書くときに使います。
- 識別情報(Scene、シーケンス、内容のハッシュ)を空にすると、`TryValidate` はその照合を省きます。Scene やシーケンスが変わったときに、古い焼き込みを使い続けないようにしたいときは、焼くときの値を入れて、再生のときに同じ値を渡してください。

## 再生の状態を見る

Timeline の `PoseBakeTrack` と `LightBakeTrack` が、焼き込みを再生します。トラックは、再生の毎フレーム、`TryValidate` で焼き込みを確かめます。使えないときは、対象に何も書かず、理由を報告します。代わりの動きは、自分で用意します(`PoseBakeRejection` の説明)。

`BakePlaybackController`(`MonoBehaviour`)は、トラックの結果を集めます。

| メンバー | 内容 |
| --- | --- |
| `BakePlaybackController.ConfigureExpectations(sceneGuid, sourceGuid, contentHash)` | 照合に使う識別情報を設定する |
| `BakePlaybackController.AllChannelsApplied` | すべてのチャンネルで、焼き込みを適用できたか |
| `BakePlaybackController.FirstRejection` | 最初に使えなかった理由 |
| `BakePlaybackController.ChannelStates` | チャンネルごとの状態(`TargetPath`、`Applied`、`Rejection`) |
| `BakePlaybackController.ExternalOverride` | 外部の都合で、焼き込みの適用を止める。`PoseBakeRejection.None` で解除 |
| `BakePlaybackController.ResetReports()` | 報告を消す |

```csharp
using Omni.Logical;
using UnityEngine;

public static class BakeDiagnostics
{
    public static void Print(BakePlaybackController controller)
    {
        if (controller.AllChannelsApplied)
        {
            Debug.Log("すべてのチャンネルで、焼き込みを適用できた");
            return;
        }

        Debug.Log("最初の理由: " + controller.FirstRejection);
        foreach (BakePlaybackController.ChannelState state in controller.ChannelStates)
        {
            Debug.Log($"{state.TargetPath}: applied={state.Applied}, rejection={state.Rejection}");
        }
    }
}
```

## Logical の経路(API リファレンス未収載)

名前空間 Omni.Sequencer.Path の型は、Logical の経路を扱います。コード上は `public` ですが、API リファレンスにはまだ載っていません。**将来の版で形が変わる可能性があります。**

| 型 | 内容 |
| --- | --- |
| `ILogicalPath` | 経路。`Duration`(長さ、秒)と、`TryEvaluate(seconds, out LogicalPathIntent)`(その時刻の意図)を持つ |
| `LogicalPathIntent` | 経路の「意図」。基準の種類(`LogicalPathAnchorKind`)、配置(`LogicalPathPlacement`: 基準からのオフセット、または表面からの高度)、回転、画角 |
| `ILogicalPathGate` | 進む許可を出す。`Request(path, pathSeconds, requestedSeconds)` が、許可した秒数か、失敗の理由を返す |
| `LogicalPathPlayer` | 経路を進める。`Advance(deltaSeconds)` で時間を進め、`Elapsed`、`Finished`、`Failure`、`TryCurrentIntent` を読む |
| `LogicalPathKeypointPlanner` | 経路から、要点を選ぶ |

`LogicalPathPlayer` は、経路を、ゲートの許可の範囲で進めます。許可が出ない(失敗を返す)と、プレイヤーは止まり、`Failure` に理由が入ります。

```csharp
using Omni.Sequencer.Path;
using L = Omni.Logical;

// 時刻 0 秒から 10 秒まで、原点から前へ向かって進む経路(例)
public sealed class StraightPath : ILogicalPath
{
    public double Duration => 10.0;

    public bool TryEvaluate(double seconds, out LogicalPathIntent intent)
    {
        intent = default;
        if (!L.Scalar.TryFromDouble(seconds * 100.0, out L.Scalar z))
        {
            return false;
        }

        var offset = new L.Vector3(L.Scalar.Zero, L.Scalar.Zero, z);
        intent = LogicalPathIntent.AtOffset(
            LogicalPathAnchorKind.Absolute, 0, offset, L.Quaternion.Identity);
        return true;
    }
}

// すべての要求を、そのまま許可するゲート(例)
public sealed class AllowAllGate : ILogicalPathGate
{
    public LogicalPathPermit Request(ILogicalPath path, double pathSeconds, double requestedSeconds)
    {
        return LogicalPathPermit.Allow(requestedSeconds);
    }
}

public static class PathPlayerExample
{
    public static void Run()
    {
        var player = new LogicalPathPlayer(new StraightPath(), new AllowAllGate());
        while (!player.Finished)
        {
            player.Advance(1.0 / 60.0);
            if (player.TryCurrentIntent(out LogicalPathIntent intent))
            {
                // intent.Offset などを使って、カメラを動かす
            }
        }
    }
}
```

- `LogicalPathPlayer` は、コンストラクターで、経路とゲートを受け取ります。どちらかが `null` なら、例外です。
- 経路の評価に失敗すると、`LogicalPathKeypointPlanner.Plan` が例外を投げます(コンストラクターが呼びます)。`TryEvaluate` は、経路の全域で `true` を返す形にしてください。
- 経路の意図を、実際の Logical の姿勢へ解く部分(`ILogicalPathResolver`)は、使う側が作ります。基準が表面の場合(`AtSurface`)は、基準の天体の情報が要ります。

## 注意

- **Pose Bake は、固定の演出のためのものです。** ユーザーがカメラを操作しても、自動では止まりません。止めたいときは、`ExternalOverride` に `PoseBakeRejection.UserCameraOverride` を設定します。
- **Observer(観察カメラ)の視点の差分が要る状態では、焼き込みは使えません。** 焼き込みは、絶対の Logical 座標です(`ObserverEyeRequired`)。
- **固定小数点の構成が違う Omni の版で作った焼き込みは、`PrecisionMismatch` で使えません。** 焼き直してください。
- **`PoseBakeChannel` の `Write` 系は、ベイカー向けです。** 再生中の値を、書き換えるためには使いません。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| 焼き込みのデータと検証 | `Assets/Omni/Core/Runtime/Sequencer/Logical/PoseBake.cs` | `SetData`、`TryGetChannel`、`TryValidate`、`CurrentFormatVersion` |
| チャンネルの読み書き | `Assets/Omni/Core/Runtime/Sequencer/Logical/PoseBakeChannel.cs` | `CreateForBake`、`WritePosition`、`WriteRotation`、`WriteCameraSettings`、`IsWellFormed` |
| 時刻から姿勢を読む | `Assets/Omni/Core/Runtime/Sequencer/Logical/PoseBakeSampler.cs` | `TryResolveSample`、`TrySamplePosition`、`TrySampleRotation`、`TrySampleFieldOfView` |
| 使えない理由 | `Assets/Omni/Core/Runtime/Sequencer/Logical/PoseBakeRejection.cs` | `PoseBakeRejection` |
| 再生の状態 | `Assets/Omni/Core/Runtime/Sequencer/Logical/BakePlaybackController.cs` | `AllChannelsApplied`、`FirstRejection`、`ChannelStates` |
| Timeline からの読み取り | `Assets/Omni/Core/Runtime/Sequencer/Timeline/Logical/PoseBakeTrack.cs` | `TrySamplePose` |
| Logical の経路 | `Assets/Omni/Core/Runtime/Sequencer/Path/LogicalPath.cs` | `ILogicalPath`、`LogicalPathPlayer`、`LogicalPathIntent`、`ILogicalPathGate` |

## 関連

- [Sequencer と Pose Bake](../02_UserGuide/sequencer.md)
- [PoseBake(API リファレンス)](../APIReference/CSharp/Runtime/sequencer/pose-bake.md)
- [PoseBakeChannel](../APIReference/CSharp/Runtime/sequencer/pose-bake-channel.md)、[PoseBakeSampler](../APIReference/CSharp/Runtime/sequencer/pose-bake-sampler.md)、[PoseBakeRejection](../APIReference/CSharp/Runtime/sequencer/pose-bake-rejection.md)
- [BakePlaybackController](../APIReference/CSharp/Runtime/sequencer/bake-playback-controller.md)
- [Runtime API の使い方](runtime-api.md)
