---
id: guide.sequencer
status: draft
description: How to bake the poses of the camera and lights of a fixed performance, as Logical values, into a time-sampled series (PoseBake), and play them with the Timeline PoseBakeTrack and LightBakeTrack.
translationOf: 6f23744bfe7684da
---
# Sequencer and Pose Bake

`PoseBake` is an asset that bakes the poses of a fixed performance, as a series of samples at evenly spaced times, keeping them as Logical coordinates. You play it with the Timeline `PoseBakeTrack` and `LightBakeTrack`.

## Read a value between samples

Scrub across the two samples, then just past each endpoint. Compare how the Timeline position and clip distance behave before baking your own data.

<iframe class="omni-interactive" src="../../Shared/Interactive/rendering-examples/index.html?case=pose" title="Read a value between samples" loading="lazy" height="585"></iframe>

[Open the interactive example on its own](../../Shared/Interactive/rendering-examples/index.html?case=pose)

## Purpose

If a performance is fixed, processing such as finding the targets, redoing the parent-child composition, rebuilding the camera's distance and look-at point, and working out the direction of the main light is decided by time alone. If you bake it, you do not need to compute these every frame during playback.

`PoseBake` is not specific to a particular Scene. Any Scene that moves `Omni.Logical.Transform` and `Light` can use the same format.

## When to use

- When you play with Timeline a camera performance that moves over huge distances.
- When you move the direction of a main light such as the sun to match the performance.
- When you do not want to evaluate the performance every frame.

## What you need

It uses Unity's Timeline (`com.unity.timeline`). Install the matching Omni Timeline extension. It brings in Unity Timeline as a dependency.

**There is no Editor window or menu for making a `PoseBake`.** You make a `PoseBake` with a script (see "Bake with a script" below).

## Components

All the types are in the `Omni.Logical` namespace.

| Type | Role |
| --- | --- |
| `PoseBake` | An asset (ScriptableObject) that holds the series of samples and the information used to check whether it can be used |
| `PoseBakeChannel` | The time series of samples for one target (a camera, a main light and so on) |
| `PoseBakeTrack` | A Timeline Track that moves `Omni.Logical.Transform` with the baked poses |
| `LightBakeTrack` | A Timeline Track that moves a `Light` with the baked rotation, intensity and color |
| `PoseBakeClip` | A Clip that holds which channel of which `PoseBake` drives a section of time |
| `BakePlaybackController` | A Component that gathers, in one place for the whole sequence, whether the baked data could be used |
| `PoseBakeSampler` | A function that finds the value at any time from the series of samples |
| `PoseBakeRejection` | The reason the baked data could not be used |

For API details, see [`PoseBake`](../APIReference/CSharp/Runtime/sequencer/pose-bake.md) and others.

## What is saved

| Value | How it is saved |
| --- | --- |
| Position, camera distance, look-at offset | As Logical values. They are not made `float` or `double` |
| Rotation | Logical Quaternion |
| Field of view, clip range, light intensity, color | `float` (they are not spatial quantities) |
| Time | The time of the first sample and the interval (seconds, `double`), and the number of samples |
| Information for checking | The GUID of the baked Scene, the GUID of the sequence (the Timeline asset), the content hash, the format version, the fixed-point configuration |

There are two channel kinds (`PoseBakeChannelKind`).

| Kind | Values it holds |
| --- | --- |
| `CameraPose` | Position, rotation, field of view, clip range, the index of the look-at target, camera distance, look-at offset |
| `LightRotation` | Rotation, intensity, color. It has no position (the shading of a Directional Light is decided by the direction alone) |

## Bake with a script

1. Create a channel. This is `PoseBakeChannel.CreateForBake(targetPath, kind, sampleCount)`. `targetPath` is a stable identifier that points to the target, such as `"Camera"` or `"KeyLight"`.
2. Write the values for each sample. For `CameraPose`, use `WritePosition`, `WriteRotation`, `WriteCameraSettings`, `WriteDistance` and `WriteLookOffset`; for `LightRotation`, use `WriteRotation` and `WriteLightShading`.
3. Create a `PoseBake`, set the checking information, the times and the channels with `SetData`, and save it as an asset. `SetData` also records the current format version and the fixed-point configuration.

```csharp
using UnityEditor;
using UnityEngine;
using L = Omni.Logical;

static class MyShowBaker
{
    // EvaluateShow is the user's function that evaluates the performance from a time.
    public static L.PoseBake Bake(
        double duration, string sceneGuid, string timelineGuid, string contentHash, string path)
    {
        const int rate = 120;
        double interval = 1.0 / rate;
        int count = (int)(duration * rate) + 1;

        var camera = L.PoseBakeChannel.CreateForBake(
            "Camera", L.PoseBakeChannelKind.CameraPose, count);
        for (int i = 0; i < count; i++)
        {
            EvaluateShow(i * interval, out L.Position3 position, out L.Quaternion rotation);
            camera.WritePosition(i, position);
            camera.WriteRotation(i, rotation);
            camera.WriteCameraSettings(i, 0, 55f, 0.03f, 1000f);
        }

        var bake = ScriptableObject.CreateInstance<L.PoseBake>();
        bake.SetData(
            sceneGuid, timelineGuid, contentHash, System.DateTime.UtcNow.ToString("o"),
            0.0, interval, count, new[] { "MyTarget" }, new[] { camera });
        AssetDatabase.CreateAsset(bake, path);
        return bake;
    }

    static void EvaluateShow(double time, out L.Position3 position, out L.Quaternion rotation)
    {
        // The user's evaluation of the performance
        position = L.Position3.Zero;
        rotation = L.Quaternion.Identity;
    }
}
```

`targetIndex` in `WriteCameraSettings(index, targetIndex, fieldOfView, nearClip, farClip)` is an index into the table of look-at target IDs (`targetIds`) that you pass to `SetData`.

## Play with Timeline

1. Attach `BakePlaybackController` to the GameObject of the `PlayableDirector`.
2. Add a `PoseBakeTrack` to the Timeline and bind the `Omni.Logical.Transform` to move. For a light, add a `LightBakeTrack` and bind the `Light`.
3. Place a `PoseBakeClip` on the Track, and set the `PoseBake` in Bake and the channel identifier in Channel Target Path. If the Clip has no identifier, the Channel Target Path of the Track is used.

The playback rules are as follows.

- The baked data is looked up with the time of the sequence. Dragging a Clip does not invalidate the baked data.
- Clips do not blend or loop (`ClipCaps.None`). It switches at the boundary of shots. The Clip with the largest weight is used.
- At a time outside the baked range, it stays at the sample at the end.
- Positions are interpolated linearly as Logical values, and rotations with normalized linear interpolation. The clip range is interpolated logarithmically.
- `PoseBakeTrack` writes to the position and rotation of `Omni.Logical.Transform` and synchronizes them to the Unity Transform. A Timeline Animation Track that writes the Unity Transform directly cannot be used, because it conflicts with the Logical Transform values.
- `LightBakeTrack` writes the rotation of the `Light` Transform, the intensity (only when greater than 0) and the color.

The mixer that `PoseBakeTrack` creates writes the field of view and the clip range to the camera only when the `Camera` property is set. The standard `PoseBakeTrack` does not set this property, so the standard Track writes only the pose.

## When it cannot be used

Every frame, the Track checks whether the baked data can be used. When it cannot, it does not write to that target, and reports the reason to `BakePlaybackController`. Deciding on an alternative pose so that an image can still be shown when there is no data is up to the user who runs the performance.

| Member of `BakePlaybackController` | Content |
| --- | --- |
| `AllChannelsApplied` | `true` if one or more channels have reported and the baked data could be applied to all of them |
| `FirstRejection` | The first reason for a channel to which it could not be applied |
| `ChannelStates` | The latest state of each channel (for diagnosis) |
| `ExternalOverride` | Stops applying the baked data for outside reasons. Release it with `PoseBakeRejection.None` |
| `ConfigureExpectations` | Sets the Scene, the sequence and the content hash to check against. Empty values are not checked |
| `ResetReports` | Discards the reports. Call it just before switching performances or seeking |

If you decide separately for each camera and each light, you get a mismatched image, such as the camera using baked data while only the light uses another computation. While `AllChannelsApplied` is `false`, move all the targets by the same method.

### Reasons it could not be used (`PoseBakeRejection`)

These are the reasons the Track judges by itself.

| Value | Meaning |
| --- | --- |
| `MissingAsset` | No `PoseBake` is set in the Clip |
| `FormatVersionMismatch` | The format version of the data differs from the current implementation |
| `PrecisionMismatch` | The fixed-point configuration differs between when it was baked and now. It is not used without repacking the values |
| `SceneMismatch` | The baked Scene differs from the current Scene |
| `SourceMismatch` | The baked sequence (Timeline) is different |
| `ContentHashMismatch` | The sequence or the placement changed after baking |
| `EmptySamples` | There are no samples, or the array length does not match the declaration |
| `TimeOutOfRange` | There is no valid Clip |
| `ChannelUnavailable` | The specified channel is not in the `PoseBake` |
| `TargetUnresolved` | No write target is bound to the Track |
| `InterpolationFailed` | Restoring or interpolating the Logical values failed |

The following values are reasons you use by setting them in `ExternalOverride`.

| Value | Meaning |
| --- | --- |
| `UserCameraOverride` | The user operated the camera, so it cannot be overwritten with the performance's pose |
| `ObserverEyeRequired` | The difference of the observer's viewpoint is needed. The baked data is absolute Logical coordinates, so it cannot be used |
| `TargetMoved` | The position of the target differs between when it was baked and now |

## Settings

| Field | Meaning | Default | Range |
| --- | --- | --- | --- |
| Bake (`PoseBakeClip`) | The `PoseBake` to play | None | A `PoseBake` asset |
| Channel Target Path (`PoseBakeClip`, `PoseBakeTrack`) | The identifier of the channel to drive | Empty | The `targetPath` used when baking |
| The bind target of the Track | The target to write to | None | `PoseBakeTrack`: `Omni.Logical.Transform`, `LightBakeTrack`: `Light` |

## Result of changing the settings

- If you edit the Scene or the Timeline and the content hash changes, it becomes `ContentHashMismatch`, and the baked data is not used. Bake again.
- If the Channel Target Path is not in the `PoseBake`, it becomes `ChannelUnavailable`.

## Relation to other features

- The target to move is `Omni.Logical.Transform` ([Logical Transform](logical-transform.md)).
- For the relation to the observer camera, see [Observer camera](observer-camera.md).

## Notes

- The baked data is absolute Logical coordinates, so it cannot be used as it is when the viewpoint is separate, as with an observer camera (`ObserverEyeRequired`).
- Omni 0.1 has no window for making a `PoseBake`.

## Related

- [Logical Transform](logical-transform.md)
- [Observer camera](observer-camera.md)
- [PoseBake (API)](../APIReference/CSharp/Runtime/sequencer/pose-bake.md)
- [PoseBakeTrack (API)](../APIReference/CSharp/Runtime/sequencer/pose-bake-track.md)
- [LightBakeTrack (API)](../APIReference/CSharp/Runtime/sequencer/light-bake-track.md)
