---
description: "The Editor entry point that checks the logarithmic Shaders and prepares any that are missing before a Player build that needs them."
---
`OmniRadialBuildPreparation` is an Editor-only static class. Before a Player build, it makes sure the logarithmic versions of the standard URP Shaders exist in your environment. The logarithmic versions are bundled, but they are used from Assets/Radial. A project or CI work tree fetched without Assets/Radial under version control needs preparation before the build.

- For normal builds (Build Settings, Build And Run), Omni calls [Prepare](api:Omni.Editor.Build.OmniRadialBuildPreparation.Prepare) automatically. When CI or a demo builder calls `BuildPipeline.BuildPlayer` directly, call it yourself first.
- Whether logarithmic is needed is decided by any of these: Omni Manager has logarithmic recorded, a Scene being built has an enabled RadialCamera or similar, or something references the generated files in Assets/Radial. A Scene that cannot be judged is treated as needing logarithmic. A build that does not use logarithmic is left alone.
- If a build starts without preparation while something is missing, the build stops and shows the reason. Nothing is generated during the build.
- Call it on the Editor main thread.

```csharp
using Omni.Editor.Build;
using UnityEditor;

OmniRadialBuildPreparation.Prepare(new[] { "Assets/Scenes/Main.unity" });
BuildPipeline.BuildPlayer(options);
```

For the steps, see [Build](doc:guide.build).

<!-- members -->

### Prepare

Before a build that needs logarithmic, checks the logarithmic Shaders and prepares any that are missing. The bundled versions of the standard URP Shaders are used as they are. Existing logarithmic versions of your own Shaders are not updated, so update them first if you changed the originals. It writes the conversion guarantee verdicts (guaranteed, inspection only passed, unconvertible) to the build log as one line per family under `[Omni][Build Preparation]`, and aligns the shader cache of loaded SSAO Features with the shared resource. It throws `BuildFailedException` when generation fails, when any item is unconvertible, or when things still do not match after generation; do not start the build in that case. "Inspection only passed" does not stop it. It does nothing if logarithmic is not needed. `scenePaths` is the Scenes to build; if omitted or empty, the Scenes enabled in Build Settings are used.
