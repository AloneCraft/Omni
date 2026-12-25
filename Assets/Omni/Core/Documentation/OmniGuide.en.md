# Omni User Guide

Omni draws objects from very small to astronomical scales in one scene with one camera, in the Universal Render Pipeline (URP). This guide covers everything you need to start, offline. The other files in this folder contain further detail in Japanese.

Contents: [How it works](#how-it-works) · [Requirements](#requirements) · [Install](#install) · [Quick Start](#quick-start) · [Place your own objects](#place-your-own-objects) · [Set up the camera](#set-up-the-camera) · [Scene View](#scene-view) · [Materials and Shaders](#materials-and-shaders) · [Build a Player](#build-a-player) · [Use Omni from C#](#use-omni-from-c) · [Files Omni creates](#files-omni-creates) · [Limitations](#limitations) · [Troubleshooting](#troubleshooting) · [Report a problem](#report-a-problem) · [Uninstall](#uninstall)

## How it works

Standard Unity has two problems in a very large world. Omni solves them separately.

| Problem | What you see | What Omni does |
| --- | --- | --- |
| Positions become coarse far from the origin | Objects shake and shapes break up | `Logical Transform` holds position and scale as 192-bit fixed-point numbers. The Unity Transform becomes a display copy |
| Near and far objects do not fit in one depth range | Depth order breaks, or far objects are clipped | `RadialCamera` compresses the distance from the eye logarithmically. The direction does not change, so objects keep their position on screen |

- Position and scale have a range of about ±3.96 × 10^28 m and a resolution of 2^-96 m. The resolution is the same at every distance from the origin.
- Omni does not change Unity physics. PhysX still works with `float` values.

## Requirements

| Item | Requirement |
| --- | --- |
| Unity | Unity 6.7 (6000.7) |
| Render pipeline | URP 17.7, Forward+ (recommended) or Forward |
| Editor | Windows |
| Build targets | Windows with Direct3D 12, and Web with WebGPU only |

URP, Input System, Visual Effect Graph and uGUI are installed as dependencies. Timeline, Cinemachine and Entities are optional.

Omni makes logarithmic versions of Shaders for your exact Unity and URP versions. If no matching converter exists, Omni does not switch to logarithmic rendering, and the Omni Manager shows the reason.

## Install

1. Open a project that uses URP. In `Edit > Project Settings > Graphics`, check that a `Universal Render Pipeline Asset` is set.
2. Install Omni from the Package Manager. If you have a `.tgz` file, use `+ > Add package from tarball...`.
3. Select the Renderer asset that your URP asset uses, and set `Rendering Path` to `Forward+`. If each quality level has its own URP asset, do this for all of them.
4. In the Package Manager, select `Omni`, open the `Samples` tab, and import `Quick Start`.

With Forward, Omni still works, but it turns off its batched drawing (Scene BRG).

## Quick Start

The sample has four spheres, 10 m, 10 km, 1 million km and 1 light year away. Each diameter is 0.2 times its distance, so all four look the same size.

1. Open `Assets/Samples/Omni/<version>/Quick Start/QuickStart.unity`. It is saved in standard rendering, so the distant spheres are not drawn correctly yet.
2. In the Scene View, find the overlay titled `Omni` and turn on its `Omni Manager` checkbox. If you cannot see the overlay, open the `Overlays` menu of the Scene View and turn on `Show Overlays` and `Omni`.
3. In the Omni Manager, set `Target scope` to `Open Scenes`, set `Switch to` to `Logarithmic Rendering`, and press `Apply`.
4. Review the changes, then press `Apply Logarithmic Rendering`. The first time, Omni may compile a converter. The switch continues by itself after that.
5. Press Play. All four spheres are visible at the same time.

To go back, set `Switch to` to `Standard Rendering` and apply. Omni restores the original Shaders of your Materials.

The change of the camera belongs to the Scene. After a switch, Omni adds a `RadialCamera` automatically when you open a Scene, enter Play mode or build. To store it in the Scene file, add the component by hand and save.

## Place your own objects

1. Create an object at the root of the Hierarchy, for example a Sphere.
2. Add the component `Omni/Logical Transform`.
3. Enter `Position`, `Rotation` and `Scale` in the `Logical Transform`, in metres. Scientific notation such as `9.4607304725808e15` works.
4. Give the object a logarithmic Material. The simplest way is to apply `Logarithmic Rendering` again in the Omni Manager. While `RadialCamera` is enabled, an object under a `Logical Transform` with a standard Material is hidden.

Edit the `Logical Transform`, not the Unity Transform. All parents of a `Logical Transform` need one too. The Editor asks before it adds them.

## Set up the camera

`RadialCamera` has two settings.

| Setting | Meaning | Default |
| --- | --- | --- |
| Near | The logical distance, in metres, that the near clip plane of the Camera represents. A smaller value magnifies the area close to the camera | 0.3 |
| Far | The farthest logical distance to draw | The largest value (effectively unlimited) |

These are distances in the logical world. `Clipping Planes` of the Unity Camera are distances after compression, so the numbers are different. The two fields accept expressions such as `1e-9`, `10^15` or `2 * pi`, but no units.

With `S = 1`, a logical distance `d` is drawn at `d' = S × log2(1 + d × M / S)`. `M` is the near clip plane of the Camera divided by the logical Near. Objects closer than about `S / M` keep their shape almost unchanged. More distant objects are compressed more strongly.

## Scene View

The `Omni` overlay lets each Scene View work in logical coordinates.

| Operation | Result |
| --- | --- |
| F, or double-click in the Hierarchy | Moves close to the selected object. Press again to switch between a near and a far view |
| Mouse wheel | Moves closer or away. One step is proportional to the distance |
| Middle button drag | Pans |
| Alt + left button drag | Orbits around the point of interest |
| Right button, with W A S D Q E | Looks around and flies. With an object selected, the speed matches the distance to its surface |

The coordinate fields of the overlay accept units such as `nm`, `km`, `au`, `ly` and `pc`. Put a space before the unit: `1 m` is 1 metre.

## Materials and Shaders

Omni makes a logarithmic copy of a Shader and points the Material to it. It never edits your original Shader files.

- **Standard URP Shaders**, such as Lit, Simple Lit, Unlit, Baked Lit, Particles and Terrain Lit, are supported.
- **Your own Shaders and Shader Graphs** are converted when you switch, if their structure allows it.
- **A Shader that cannot be converted** is drawn with yellow and black stripes and a red X. Omni does not replace it with a similar Shader. Open the `Materials` tab of the Omni Manager and set `Display` to `Problems` to read the reason.
- **To choose a replacement yourself**, create `Create > Omni > Radial Shader Substitutes` in the Project window. Register the original Shader and the Shader to use instead.

Your own Shader has the best chance if it uses the URP functions `GetVertexPositionInputs` or `TransformObjectToHClip` for the vertex position. Shaders that write clip-space positions by hand often cannot be converted.

## Build a Player

A build from Build Settings prepares the logarithmic Shaders automatically. If something is missing or not supported, the build stops at the start and the Console shows the reason.

- **Web:** in the Player settings, turn off `Auto Graphics API` and leave only `WebGPU` in the list. The browser must support WebGPU.
- **Your own build script:** call `Prepare` before `BuildPipeline.BuildPlayer`.

```csharp
using Omni.Editor.Build;
using UnityEditor;

public static class MyBuild
{
    public static void Build()
    {
        string[] scenes = { "Assets/Scenes/Main.unity" };
        OmniRadialBuildPreparation.Prepare(scenes);

        BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = "Builds/Main.exe",
            target = BuildTarget.StandaloneWindows64,
        });
    }
}
```

## Use Omni from C#

```csharp
using Omni;
using UnityEngine;
using L = Omni.Logical;

public sealed class OmniSetup : MonoBehaviour
{
    [SerializeField] private GameObject m_Target;

    private void Start()
    {
        // Adds Logical Transform. Missing parents get one too, without a dialog.
        L.Transform logical = L.Transform.AddTo(m_Target);

        // Returns the existing RadialCamera, or adds one.
        RadialCamera radial = RadialCamera.GetOrAdd(Camera.main);
        if (radial != null && L.Scalar.TryParse("1e-9", out L.Scalar oneNanometre))
        {
            radial.nearClip = oneNanometre;
        }
    }
}
```

- Use `AddTo` and `GetOrAdd` instead of `AddComponent`.
- `Omni.Logical.Transform` has the same name as the Unity type, so an alias such as `L` helps.
- To switch between logarithmic and standard rendering while playing, add `Omni/Radial Camera Toggle` to the camera. The default key is F8.

## Files Omni creates

| Location | Contents | Version control |
| --- | --- | --- |
| `Assets/Radial` | Logarithmic Shaders, Materials and records for restoring them | Include |
| `ProjectSettings/Omni` | The chosen rendering mode, and the GUIDs of the generated Materials and bake records | Include |

Updating the package does not overwrite these files. Keep `ProjectSettings/Omni/Generated.manifest.json`. With it, Omni can generate Materials again with the same GUIDs, and your Scenes keep their references. The GUIDs of generated shaders are computed from the original shaders, so they stay the same without this file.

## Limitations

| Not supported | Result |
| --- | --- |
| Deferred and Deferred+ | The build stops |
| Android, iOS, tvOS, visionOS, WebGL 2, OpenGL ES 3.0, OpenGL on macOS | The build stops |
| Direct3D 11 | Not supported, but the build does not stop |
| macOS (Metal), Linux and consoles | Not verified |
| HDRP and the Built-in Render Pipeline | Not supported |
| Logarithmic drawing of Entities Graphics (DOTS) | Switching stops |
| Sprites and other 2D drawing | They stay standard. Under a `Logical Transform` they are hidden |
| Special TextMesh Pro Shaders (Overlay, Bitmap, Surface, Sprite). Default 3D text switches automatically | Use the Shader Graph version, or register a substitute |

- Split very large single surfaces and very long objects into smaller pieces. Otherwise they can cover nearby objects or break apart.
- Very large spheres can look angular from close by.
- Bake lightmaps and probes near the origin.
- Terrain with five or more layers is drawn in the standard way.

## Troubleshooting

| Symptom | What to do |
| --- | --- |
| Nothing appears, or an object is missing | Check that `RadialCamera` is enabled and that the Material is logarithmic (`Materials` tab) |
| Yellow and black stripes with a red X | The Shader could not be converted. Read the reason in the `Materials` tab |
| `Apply` is not available | Press `Reasons and fixes` in the Omni Manager |
| Point lights, spotlights or their shadows are missing | Set the `Rendering Path` of the URP Renderer to `Forward+` |
| A Material change does not show | In the `Batched rendering (BRG)` tab, generate the BRG Materials again |
| Play stops right after the first switch | Press Play again |
| The Scene is standard again after reopening | Add `RadialCamera` by hand and save the Scene |
| The build stops | Read the message in the Console. It names the setting or the asset to fix |

## Report a problem

Press `Report Issue` at the top of the Omni Manager. Omni captures standard and logarithmic images with information about your environment, and saves them in `Library/OmniIssueReports` in your project.

Nothing is sent until you press `Send report`. Review the text and the attachments first. Images can show your work.

## Uninstall

1. In the Omni Manager, set `Target scope` to `Project-wide (writable Assets)`, and apply `Standard Rendering`. Check that your Materials use the standard Shaders again.
2. Remove the `RadialCamera` and `Logical Transform` components that you added, and save the Scenes.
3. Remove Omni in the Package Manager.
4. Check that nothing in your project refers to `Assets/Radial`, then delete `Assets/Radial` and `ProjectSettings/Omni`.

## Licenses

See `Third-Party Notices.txt` in the package root and the `Licenses` folder next to this file.
