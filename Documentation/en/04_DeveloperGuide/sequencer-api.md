---
id: developer.sequencer-api
status: draft
description: How to create, read, and validate a Pose Bake (baked poses of cameras and lights) from code, and how to use Logical paths (ILogicalPath, LogicalPathPlayer), shown with code examples.
translationOf: 95d78010a3240093
---
# Using the Sequencer from code

Omni's Sequencer handles the poses of the cameras and lights in a performance in Logical form. This page shows, with code examples, how to create, read, and validate a **Pose Bake** (data in which poses are baked at evenly spaced times) from code, and how to use **Logical paths** (`ILogicalPath`, `LogicalPathPlayer`). For the operations and the ideas behind them, see [Sequencer and Pose Bake](../02_UserGuide/sequencer.md).

## Change the PoseBakeSampler time

Set time to the midpoint. Position and clip distances use different interpolation rules. Then inspect the time range in the code example to predict the returned endpoints.

<iframe class="omni-interactive" src="../../Shared/Interactive/rendering-examples/index.html?case=pose" title="Change the PoseBakeSampler time" loading="lazy" height="585"></iframe>

[Open the interactive example on its own](../../Shared/Interactive/rendering-examples/index.html?case=pose)

## Key points

- A Pose Bake is a `PoseBake` (a `ScriptableObject`). It keeps a series of samples in `PoseBakeChannel` as Logical fixed-point values.
- Omni 0.1 has no window or menu for creating a `PoseBake`. You write samples into a `PoseBakeChannel`, set them with `PoseBake.SetData`, and save them as an Asset with a script.
- You read the pose at any time with `PoseBakeSampler`, which interpolates in Logical form.
- For a bake that cannot be used, `PoseBake.TryValidate` returns the reason (`PoseBakeRejection`).
- Logical paths are types in the namespace Omni.Sequencer.Path. They are `public` in the code, but are not yet in the API reference.

## Prerequisites

- The Pose Bake types are in the assembly Omni.Sequencer.Runtime, in the namespace `Omni.Logical`. The Timeline track needs Omni Timeline (`com.alonecraft.omni.timeline`) of the same version as Omni, and Unity's Timeline (`com.unity.timeline`) ([Install](../01_QuickStart/install.md)).
- Spatial values are saved as `Scalar`, `Position3`, and `Quaternion`. Do not make them `float` or `double`. `double` is used only for time (the time of the first sample and the interval). Field of view, clip, and the intensity and color of light are not spatial quantities, so they are `float`.

## Read baked poses

### Check that a bake is usable

Before playback, check with `PoseBake.TryValidate` that it can be used as it is.

| Argument | Content |
| --- | --- |
| `expectedSceneGuid` | The GUID of the current Scene. If empty, it is not checked |
| `expectedSourceGuid` | The GUID of the baked sequence (the Timeline asset). If empty, it is not checked |
| `expectedContentHash` | The hash of the sequence's content. If empty, it is not checked |
| `rejection` (output) | The reason it cannot be used |

The fixed-point configuration (the total number of bits and the number of fractional bits) is always checked. This is so that a bake made with an Omni version of a different configuration is not used. The configuration is fixed in each Omni version and cannot be changed in settings.

These are the main values of `PoseBakeRejection` (for all of them, see the API reference).

| Value | Meaning |
| --- | --- |
| `None` | Can be used |
| `MissingAsset` | No bake is assigned |
| `FormatVersionMismatch` | The version of the data format differs |
| `PrecisionMismatch` | The fixed-point configuration differs from when it was baked |
| `SceneMismatch`, `SourceMismatch`, `ContentHashMismatch` | The Scene, sequence, or content it was baked from differs from the current one |
| `EmptySamples` | There are no samples, or the lengths of the arrays do not match |
| `ChannelUnavailable` | The channel does not have the requested kind of data |
| `InterpolationFailed` | Restoring a value, or interpolating, failed |

### Read the pose at any time

The steps are these three.

1. Look up the target channel with `PoseBake.TryGetChannel(targetPath, out channel)`.
2. With `PoseBakeSampler.TryResolveSample(bake, time, out index, out next, out fraction, out rejection)`, find the samples before and after, and the ratio within the interval. A time outside the range is clamped to the end sample (it does not fail).
3. Read the interpolated values with `PoseBakeSampler.TrySamplePosition`, `TrySampleRotation`, and so on. Position and rotation are interpolated in Logical form.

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

        // Checks of the Scene and the content are skipped when the string is empty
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

Position and rotation are interpolated with a `Scalar` ratio (`fraction`). The interpolation of field of view and clip takes a `float` ratio.

To find and read the clip that matches a time inside a Timeline, you can use `PoseBakeTrack.TrySamplePose`. From outside Play, you can read with the same time mapping as playback.

```csharp
using Omni.Logical;
using UnityEngine.Timeline;

public static class TimelinePoseProbe
{
    public static bool TryGet(
        TimelineAsset timeline, string channelPath, double seconds,
        out Position3 position, out Quaternion rotation, out PoseBakeRejection rejection)
    {
        // If you leave the identifiers for checking empty, it does not check
        return PoseBakeTrack.TrySamplePose(
            timeline, channelPath, seconds, "", "", "",
            out position, out rotation, out rejection);
    }
}
```

## Create a Pose Bake

In an Editor script, write the samples and save them as an Asset.

1. Create a channel with `PoseBakeChannel.CreateForBake(targetPath, kind, sampleCount)`. `kind` is `PoseBakeChannelKind.CameraPose` (a camera) or `LightRotation` (the main light).
2. For each sample, write with `WritePosition`, `WriteRotation`, `WriteDistance`, `WriteLookOffset`, `WriteCameraSettings` (camera), or `WriteLightShading` (light).
3. Set the identification information and the channels with `PoseBake.SetData(...)`.
4. Save with `AssetDatabase.CreateAsset`.

A camera channel does not pass `TryValidate` unless it has all of position, rotation, camera distance, the look-at offset, the look-at target index, field of view, and clip range (`PoseBakeChannel.IsWellFormed`). `CreateForBake` creates all the arrays, so leave unused items at 0.

```csharp
#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using L = Omni.Logical;

public static class PoseBakeBuilder
{
    // An example of a camera that passes a distance of 1 astronomical unit in 10 seconds
    public static L.PoseBake Build(string assetPath)
    {
        const int count = 11; // One sample every second
        if (!L.Scalar.TryParse("149597870700", out L.Scalar au))
        {
            return null;
        }

        L.PoseBakeChannel channel = L.PoseBakeChannel.CreateForBake(
            "Main Camera", L.PoseBakeChannelKind.CameraPose, count);

        for (int i = 0; i < count; i++)
        {
            // Position: advance by one tenth of 1 astronomical unit each step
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
            channel.WriteCameraSettings(i, -1, 60f, 0.3f, 1000f); // No look-at target, field of view 60 degrees, Near, Far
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

- Time is set with `startTimeSeconds` and `sampleIntervalSeconds` (seconds). You can read the time of the last sample with `PoseBake.EndTimeSeconds`.
- `PoseBake.SetData` is a method meant to be "called only from a baker". Use it as above when you write your own baker.
- If you leave the identification information (the Scene, the sequence, the content hash) empty, `TryValidate` skips that check. If you do not want an old bake to keep being used after the Scene or the sequence changes, put in the values from when you baked, and pass the same values at playback.

## See the playback state

The Timeline's `PoseBakeTrack` and `LightBakeTrack` play back the bake. On every frame of playback, the track checks the bake with `TryValidate`. When it cannot be used, the track writes nothing to the target and reports the reason. Prepare any alternative motion yourself (see the description of `PoseBakeRejection`).

`BakePlaybackController` (a `MonoBehaviour`) collects the results of the tracks.

| Member | Content |
| --- | --- |
| `BakePlaybackController.ConfigureExpectations(sceneGuid, sourceGuid, contentHash)` | Sets the identification information used for checking |
| `BakePlaybackController.AllChannelsApplied` | Whether the bake could be applied on all channels |
| `BakePlaybackController.FirstRejection` | The first reason it could not be used |
| `BakePlaybackController.ChannelStates` | The state of each channel (`TargetPath`, `Applied`, `Rejection`) |
| `BakePlaybackController.ExternalOverride` | Stops the application of the bake for external reasons. Release it with `PoseBakeRejection.None` |
| `BakePlaybackController.ResetReports()` | Clears the reports |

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

## Logical paths (not in the API reference)

The types in the namespace Omni.Sequencer.Path handle Logical paths. They are `public` in the code, but are not yet in the API reference. **Their shape may change in a future version.**

| Type | Content |
| --- | --- |
| `ILogicalPath` | A path. It has `Duration` (the length, in seconds) and `TryEvaluate(seconds, out LogicalPathIntent)` (the intent at that time) |
| `LogicalPathIntent` | The "intent" of a path. The kind of anchor (`LogicalPathAnchorKind`), the placement (`LogicalPathPlacement`: an offset from the anchor, or an altitude above a surface), the rotation, and the field of view |
| `ILogicalPathGate` | Gives permission to advance. `Request(path, pathSeconds, requestedSeconds)` returns the number of seconds permitted, or the reason for failure |
| `LogicalPathPlayer` | Advances a path. It advances time with `Advance(deltaSeconds)`, and you read `Elapsed`, `Finished`, `Failure`, and `TryCurrentIntent` |
| `LogicalPathKeypointPlanner` | Chooses key points from a path |

`LogicalPathPlayer` advances a path within the range the gate permits. If no permission is given (a failure is returned), the player stops and the reason is put in `Failure`.

```csharp
using Omni.Sequencer.Path;
using L = Omni.Logical;

// A path that advances forward from the origin, from 0 seconds to 10 seconds (example)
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

// A gate that permits every request as it is (example)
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
                // Use intent.Offset and so on to move the camera
            }
        }
    }
}
```

- `LogicalPathPlayer` takes a path and a gate in its constructor. If either is `null`, it throws an exception.
- If evaluating the path fails, `LogicalPathKeypointPlanner.Plan` throws an exception (the constructor calls it). Make `TryEvaluate` return `true` over the whole range of the path.
- The part that resolves the path's intent into an actual Logical pose (`ILogicalPathResolver`) is built by the user. When the anchor is a surface (`AtSurface`), information about the anchor body is needed.

## Notes

- **A Pose Bake is for fixed performances.** It does not stop automatically when the user operates the camera. To stop it, set `ExternalOverride` to `PoseBakeRejection.UserCameraOverride`.
- **A bake cannot be used when a viewpoint difference of an Observer (the observer camera) is needed.** A bake uses absolute Logical coordinates (`ObserverEyeRequired`).
- **A bake made with an Omni version of a different fixed-point configuration cannot be used because of `PrecisionMismatch`.** Bake again.
- **The `Write` methods of `PoseBakeChannel` are for bakers.** They are not for rewriting values during playback.

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| Bake data and validation | `Assets/Omni/Core/Runtime/Sequencer/Logical/PoseBake.cs` | `SetData`, `TryGetChannel`, `TryValidate`, `CurrentFormatVersion` |
| Reading and writing channels | `Assets/Omni/Core/Runtime/Sequencer/Logical/PoseBakeChannel.cs` | `CreateForBake`, `WritePosition`, `WriteRotation`, `WriteCameraSettings`, `IsWellFormed` |
| Reading a pose from a time | `Assets/Omni/Core/Runtime/Sequencer/Logical/PoseBakeSampler.cs` | `TryResolveSample`, `TrySamplePosition`, `TrySampleRotation`, `TrySampleFieldOfView` |
| Reasons it cannot be used | `Assets/Omni/Core/Runtime/Sequencer/Logical/PoseBakeRejection.cs` | `PoseBakeRejection` |
| Playback state | `Assets/Omni/Core/Runtime/Sequencer/Logical/BakePlaybackController.cs` | `AllChannelsApplied`, `FirstRejection`, `ChannelStates` |
| Reading from a Timeline | `Assets/Omni/Core/Runtime/Sequencer/Timeline/Logical/PoseBakeTrack.cs` | `TrySamplePose` |
| Logical paths | `Assets/Omni/Core/Runtime/Sequencer/Path/LogicalPath.cs` | `ILogicalPath`, `LogicalPathPlayer`, `LogicalPathIntent`, `ILogicalPathGate` |

## Related

- [Sequencer and Pose Bake](../02_UserGuide/sequencer.md)
- [PoseBake (API reference)](../APIReference/CSharp/Runtime/sequencer/pose-bake.md)
- [PoseBakeChannel](../APIReference/CSharp/Runtime/sequencer/pose-bake-channel.md), [PoseBakeSampler](../APIReference/CSharp/Runtime/sequencer/pose-bake-sampler.md), [PoseBakeRejection](../APIReference/CSharp/Runtime/sequencer/pose-bake-rejection.md)
- [BakePlaybackController](../APIReference/CSharp/Runtime/sequencer/bake-playback-controller.md)
- [Using the runtime API](runtime-api.md)
