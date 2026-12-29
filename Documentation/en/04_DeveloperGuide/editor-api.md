---
id: developer.editor-api
status: draft
description: "Three tasks shown with editor API code examples: preparing the logarithmic variants from a build script, reading and writing the recorded rendering mode, and automating the capture for an issue report."
translationOf: 2e13d8fd59110ced
---
# Using the editor API

This guide illustrates three public APIs commonly used from editor scripts: `OmniRadialBuildPreparation`, which prepares the logarithmic variants before a build; `OmniRenderingModeSettings`, which reads and writes the rendering mode; and `OmniIssueReport`, which automates the capture for an issue report. This page shows how to use each with code examples.

## Key points

- When you call `BuildPipeline.BuildPlayer` directly from CI or a script, call `OmniRadialBuildPreparation.Prepare` before it.
- Read the record of the rendering mode (standard or logarithmic) with `OmniRenderingModeSettings.Mode`, and write it with `SetMode`. It does not convert materials or do other switching work. It only records the mode and applies the adding and removing of `RadialCamera`.
- You can automate the capture for an issue report with `OmniIssueReport.CaptureComparison`. Call it from the Editor's main thread.
- These are editor-only. You cannot call them from player code.

<iframe class="omni-interactive" src="../../Shared/Interactive/api-map/index.html?area=editor" title="From editor setup to build" loading="lazy" height="360"></iframe>

If the figure does not appear, [open the interactive figure on its own](../../Shared/Interactive/api-map/index.html?area=editor).

## Prerequisites

- All three are in editor assemblies. `OmniRadialBuildPreparation` is in the Omni.Editor assembly (namespace Omni.Editor.Build). `OmniRenderingModeSettings` and `OmniIssueReport` are in the Omni.Manager assembly (namespaces Omni.Editor.Manager and Omni.Editor.Manager.Issues). When you call them from your own asmdef, add references to that asmdef.
- The logarithmic variants of the standard URP shaders are bundled for each combination of versions. To use them, Omni places them in `Assets/Radial` in your environment. Put `Assets/Radial` under version control ([Files Omni creates in your project](../APIReference/Configuration/project-files.md)). In a project or CI work tree fetched without it, you need to prepare them before the build.

## Prepare the logarithmic variants from a build script

`OmniRadialBuildPreparation.Prepare(scenePaths)` does the following before a build that needs logarithmic rendering.

1. It recreates, with the same GUIDs, the logarithmic shaders and the Omni copies of Materials that Materials, Scenes, or Prefabs refer to but that no longer exist.
2. It checks the logarithmic variants of the standard URP shaders and prepares any that are missing. Bundled variants are used as they are.
3. It writes the conversion-guarantee result (guaranteed, validated only, or unconvertible) to the build log, one line for each family.
4. If a variant cannot be created, or any result is "unconvertible", it throws `BuildFailedException`. This is a state in which the build must not start.

Omni decides whether logarithmic rendering is needed. For a build that does not use logarithmic rendering, `Prepare` does nothing.

| Argument | Content |
| --- | --- |
| `scenePaths` | The paths of the scenes to build. If `null` or empty, the scenes enabled in Build Settings are used |

When you use Build or Build And Run in Build Settings, Omni calls `Prepare` automatically. Only when you call `BuildPipeline.BuildPlayer` yourself do you need to call `Prepare` beforehand. If you start a build with something missing and without going through `Prepare`, Omni's build check stops the build and shows the reason.

```csharp
using System;
using Omni.Editor.Build;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

public static class CiBuild
{
    // Example: unity -batchmode -projectPath . -executeMethod CiBuild.Windows -quit
    public static void Windows()
    {
        string[] scenes = { "Assets/Scenes/Main.unity" };

        try
        {
            OmniRadialBuildPreparation.Prepare(scenes);
        }
        catch (BuildFailedException exception)
        {
            UnityEngine.Debug.LogError(exception.Message);
            EditorApplication.Exit(1);
            return;
        }

        var options = new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = "Builds/Windows/Game.exe",
            target = BuildTarget.StandaloneWindows64,
        };

        BuildReport report = BuildPipeline.BuildPlayer(options);
        if (report.summary.result != BuildResult.Succeeded)
        {
            EditorApplication.Exit(1);
        }
    }
}
```

For the checks before a build and the environments the player supports, see [Building a player](../02_UserGuide/build.md).

## Read and write the record of the rendering mode

`OmniRenderingModeSettings` records the mode chosen with "Standard Rendering / Logarithmic Rendering" in the Omni Manager in `ProjectSettings/Omni/RenderingMode.json`.

| Member | Content |
| --- | --- |
| `OmniRenderingModeSettings.Mode` | The recorded mode. `Unset` (there is no record, or it cannot be read), `Standard`, or `Logarithmic` |
| `OmniRenderingModeSettings.AutoApplyActive` | `true` while the automatic adding of `RadialCamera` is working |
| `OmniRenderingModeSettings.SetMode(mode)` | Records the mode and applies it right away to the loaded scenes |
| `OmniRenderingModeSettings.Suspend()`, `Resume()` | Stop and restore the automatic adding for a while. The calls are counted, so call `Resume` the same number of times |

```csharp
using Omni.Editor.Manager;
using UnityEditor;
using UnityEngine;

public static class RenderingModeCheck
{
    [MenuItem("Tools/My Project/Log Omni Rendering Mode")]
    private static void Log()
    {
        Debug.Log($"描画方式: {OmniRenderingModeSettings.Mode}");
    }
}
```

`SetMode` only records. It does not do the work of the Omni Manager's switch, such as converting materials or preparing shaders. To automate the switching of materials as well, you need the same procedure as the Omni Manager's switch. At present, the API reference has no public API that performs that procedure in one call.

```csharp
using Omni.Editor.Manager;

public static class RecordLogarithmicMode
{
    public static void Run()
    {
        // Record it, and automatically add RadialCamera to the Cameras of the loaded scenes
        OmniRenderingModeSettings.SetMode(OmniRenderingModeSettings.RenderingMode.Logarithmic);
    }
}
```

When you want to stop the automatic adding, for example while tests run, use `Suspend` and `Resume` as a pair.

```csharp
using Omni.Editor.Manager;

public static class WithoutAutoApply
{
    public static void Run(System.Action body)
    {
        OmniRenderingModeSettings.Suspend();
        try
        {
            body();
        }
        finally
        {
            OmniRenderingModeSettings.Resume();
        }
    }
}
```

## Automate the capture for an issue report

`OmniIssueReport` creates, from code, the same report as **Report Issue** in the Omni Manager. It saves the comparison images and the environment information in the project's `Library/OmniIssueReports/<report ID>/`. The report window provides the action for sending it to support. For the contents of a report and how to read it, see [Report an issue](../Support/Troubleshooting/report-an-issue.md).

| Member | Content |
| --- | --- |
| `OmniIssueReport.CaptureComparison(camera = null)` | Captures the standard, logarithmic, and difference images and the environment, and returns the report. If you pass `camera`, it makes a same-frame comparison of that Camera |
| `OmniIssueReport.Resume(id)` | Resumes a report on the same machine, after checking the fingerprint saved with it. Returns `null` if it is not found. Throws an exception if the fingerprint does not match |
| `OmniIssueReport.DirectoryPath` | Where reports are saved |
| `GetEnvironment()` | JSON of the environment and the rendering settings actually used |
| `GetAffectedRenderers(Renderer[])` | JSON of the anonymized structure of the selected Renderers, and of their shader support and dependencies |
| `CreateReproductionScene(Renderer[])` | Creates an anonymized scene and an independent work location from the selected range. Returns the path of the work location |
| `ImportValidation()` | Imports the validation result of the independent work location |
| `ExportDiagnosticPackage()` | Writes only the contents you have confirmed to a local submission folder (`OmniBugReport`). Returns its path |

```csharp
using Omni.Editor.Manager.Issues;
using UnityEditor;
using UnityEngine;

public static class IssueCaptureExample
{
    [MenuItem("Tools/My Project/Capture Omni Issue Report")]
    private static void Capture()
    {
        // Capture works only while the Editor is not updating or compiling
        OmniIssueReport report = OmniIssueReport.CaptureComparison(Camera.main);
        Debug.Log("保存先: " + report.DirectoryPath);
        Debug.Log(report.GetEnvironment());
    }
}
```

- **Call all of these from the Editor's main thread.**
- While the Editor is compiling or updating, `CaptureComparison` throws an exception. Wait, and then call it.
- Warnings and errors during the capture are recorded in the environment JSON as counts by kind.
- `ExportDiagnosticPackage` only writes locally. It does not send anything over the network, create an issue, or attach folders recursively. Before you submit, check that the images do not show customer names or the work of third parties.
- The passes that actually ran on the GPU, and the final shader variants, are outside what this API observes.

## Notes

- **These are editor-only.** Wrap them in `#if UNITY_EDITOR`, or put them in an Editor folder.
- **Do not call `Prepare` during a build.** Call it before the build starts.
- **`SetMode` and `Suspend` have parts that count the calls.** If you call `Suspend`, call `Resume` the same number of times. While it is suspended, `SetMode` does not change the record either.
- **This API does not necessarily reproduce every operation of the Omni Manager window.** The only entry points that are public are the ones written here.

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| Preparation before a build | `Assets/Omni/Core/Editor/Build/OmniRadialBuildPreparation.cs` | `Prepare`, `RegisterBuildPlayerHandler` |
| Recording the rendering mode | `Assets/Omni/Core/Editor/Manager/OmniRenderingModeSettings.cs` | `Mode`, `SetMode`, `Suspend`, `Resume` |
| Issue reports | `Assets/Omni/Core/Editor/Manager/IssueReporting/OmniIssueReport.cs` | `CaptureComparison`, `Resume`, `ExportDiagnosticPackage` |
| The procedure for issue reports | `Assets/Omni/Core/Documentation/IssueReporting.md` | "Editor API and AI" |

## Related

- [OmniRadialBuildPreparation (API reference)](../APIReference/CSharp/Editor/build/omni-radial-build-preparation.md)
- [OmniRenderingModeSettings (API reference)](../APIReference/CSharp/Editor/settings/omni-rendering-mode-settings.md)
- [OmniIssueReport (API reference)](../APIReference/CSharp/Editor/issue-reporting/omni-issue-report.md)
- [Building a player](../02_UserGuide/build.md)
- [Report an issue](../Support/Troubleshooting/report-an-issue.md)
- [Build your own editor extensions](editor-extensions.md)
