---
id: guide.build
status: draft
description: The preparation done automatically before a Player build that uses Logarithmic Rendering, the preparation needed when you call BuildPipeline.BuildPlayer directly, the conditions under which a build stops, and how to read the messages.
translationOf: c46db2b9cf639f62
---
# Building a player

A Player build that uses Logarithmic Rendering automatically makes the logarithmic shaders before the build. When the preparation cannot be done, or when there is an unsupported setting, it shows the reason and **stops before the build starts** (Fail Closed).

## Purpose

To make sure the Player for Logarithmic Rendering is built with the correct logarithmic shaders and settings.

## When to use

- When you build a Scene that uses Logarithmic Rendering into a Player.
- When a build has stopped and you want to read the reason.
- When you call `BuildPipeline.BuildPlayer` from your own build script.

## Which builds are covered

Only builds that use Logarithmic Rendering are covered. For example, when a Scene to be built has an enabled `RadialCamera`, or when the Omni Manager has Logarithmic recorded. A Scene that has only disabled `RadialCamera` (the state after returning to Standard Rendering, with Standard recorded) is treated as not using logarithmic rendering.

**Omni does not take part in builds that do not use logarithmic rendering.** It does no preparation and no checks. The Player of that build is drawn with Unity's Mesh Renderer. The exception is a build with **Include Scene BRG in standard Windows x64 Player builds** enabled. It draws with Scene BRG, and Omni checks its compatibility and shader variants ([Omni Manager Scene BRG](omni-manager-scene-brg.md)).

## Steps

### A normal build

With "Build" and "Build And Run" in Build Settings, the preparation is done automatically.

1. In Build Settings, select the Scenes to build and select the build target (platform).
2. Press "Build" or "Build And Run".
3. Before the build, Omni checks that the logarithmic variants of the standard URP shaders are present in `Assets/Radial` and prepares any that are missing. Bundled variants are used as they are. The conversion-assurance verdict appears in the build log, one line per family.
4. If the preparation cannot be done, the reason is shown in the Console as `[Omni][Build Preparation]`, and the build does not start.

### When you call `BuildPipeline.BuildPlayer` from a script

In a script that calls `BuildPipeline.BuildPlayer` directly, call `OmniRadialBuildPreparation.Prepare()` before it. The argument is the list of paths of the Scenes to build. If you omit it, the enabled Scenes in Build Settings are used.

```csharp
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build.Reporting;
using Omni.Editor.Build;

public static class MyBuild
{
    public static void Build()
    {
        var scenes = new List<string> { "Assets/Scenes/Main.unity" };

        // Prepare the logarithmic shaders. If they cannot be prepared, BuildFailedException is thrown.
        OmniRadialBuildPreparation.Prepare(scenes);

        var options = new BuildPlayerOptions
        {
            scenes = scenes.ToArray(),
            locationPathName = "Builds/Main.exe",
            target = BuildTarget.StandaloneWindows64,
        };
        BuildReport report = BuildPipeline.BuildPlayer(options);
    }
}
```

If you start a build without calling the preparation, the build stops at its start in these cases: the logarithmic versions of the standard shaders are not all in place, or a Scene or other file in the build refers to a logarithmic shader or an Omni copy of a Material that no longer exists. The message says "Call OmniRadialBuildPreparation.Prepare() before building, or build from Build Settings".

## Conditions under which a build stops

| Condition | Clue in the message | How to fix |
| --- | --- | --- |
| The logarithmic variants of the standard URP shaders are not all in place | "The Player build was stopped because the logarithmic versions of the standard URP Shaders are incomplete" | Call `Prepare()`, or build from Build Settings |
| Materials, shaders or VFX that cannot be converted remain | "some items cannot be converted to logarithmic rendering", `[OmniShaderGen]` in the Console | Fix the cause in the Omni Manager. If you cannot, return to "Standard Rendering" |
| The conversion diagnostic display (yellow-and-black stripes) has not been restored | "Player Build was stopped because the diagnostic display of conversion errors has not been restored" (this message is shown in Japanese) | Return to the original with "Standard Rendering" |
| The build target or Graphics API is not supported | "Omni 0.1 does not support logarithmic rendering on ..." and so on | [Platform compatibility](platforms.md) |
| A Deferred / Deferred+ Renderer exists | "Omni supports only URP Forward and Forward+" | Set the Rendering Path to Forward+ (or Forward) ([Forward and Forward+](forward-and-forward-plus.md)) |
| A pipeline other than URP | "Omni Radial requires Universal Render Pipeline for Player builds." | Use URP |
| Strip Unused Variants is disabled | "Strip Unused Variants in URP Global Settings is disabled" (this message is shown in Japanese) | Enable it |
| BatchRendererGroup Variants does not become Keep All | "BatchRendererGroup Variants is ... the BRG variants will be removed from the Player" (this message is shown in Japanese) | Set it to Keep All in Project Settings > Graphics |
| Shader variants exceed the limit | "Shader variant limit exceeded" (this message is shown in Japanese; 65,536 per Pass and stage, 500,000 in total) | "Settings to keep the same across quality levels" in [Render pipeline settings](rendering-pipeline.md) |
| The override Pass of Render Objects does not meet the Scene BRG contract | "Omni stopped the Player build: ... Render Objects" | Disable that feature, or set Layer Mask to Nothing |
| BRG Materials are missing or outdated | "Open Omni Manager > Scene BRG, press "Generate Scene BRG sidecars" ..." | In the "Batched rendering (BRG)" tab of the Omni Manager, press "Generate for Build Settings Scenes…", then build again |
| A logarithmic Scene and a DOTS SubScene are in the same build | "cannot build logarithmic rendering together with DOTS SubScenes" | Separate the Scenes, or treat it as out of scope ([Limitations](limitations.md)) |

Messages appear in [the display language of Omni](../APIReference/Configuration/editor-menus-and-shortcuts.md#omni-overlay). The English clues above are the wording shown when the display language is English.

## Settings

There are no Omni-specific settings for builds in the Inspector. Use the following.

| Field | Meaning | Default | Range |
| --- | --- | --- | --- |
| The argument `scenePaths` of `OmniRadialBuildPreparation.Prepare` | The paths of the Scenes for which the logarithmic variants are prepared | `null` (the enabled Scenes in Build Settings) | A list of Scene paths |

## Result of changing the settings

- When you change the list of Scenes, the target of the preparation changes too. If you use only Scenes that do not use logarithmic rendering, no preparation is done.
- A build after the switch back to Standard Rendering is treated as a build that does not use logarithmic rendering, as long as there is only disabled `RadialCamera`.

## Relation to other features

- For target platforms, see [Platform compatibility](platforms.md); for URP settings, [Render pipeline settings](rendering-pipeline.md).
- How the logarithmic shaders are made is in [Shader conversion](shader-conversion.md).
- Include the generated files (`Assets/Radial`) in version control and backups. If they are lost, they are created again, always with the same GUIDs: logarithmic Shaders and Omni copies of Materials when you switch to logarithmic rendering, and bake data when you bake again.

## Notes

- When you call `BuildPipeline.BuildPlayer` directly, the build may stop if you do not call `Prepare()`.
- Even if the cause is the Renderer of a quality level you do not use, the build stops because of Deferred.
- For the range of acceptance on a Player, see the [compatibility table](../Support/Compatibility/index.md).

## Related

- [Platform compatibility](platforms.md)
- [Render pipeline settings](rendering-pipeline.md)
- [Forward and Forward+](forward-and-forward-plus.md)
- [Scene BRG](scene-brg.md)
- [Build and environment symptoms](../Support/Troubleshooting/build-and-platform.md)
- [OmniRadialBuildPreparation (API)](../APIReference/CSharp/Editor/build/omni-radial-build-preparation.md)
