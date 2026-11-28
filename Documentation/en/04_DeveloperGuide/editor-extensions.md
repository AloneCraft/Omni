---
id: developer.editor-extensions
status: draft
description: The result of checking in the implementation whether Omni's Editor has official extension points that users may use, and how to build your own EditorWindow with the public API. Adding Manager tabs and similar things is not officially possible at present.
translationOf: 1e48888226363c85
---
# Build your own editor extensions

**Conclusion: Omni 0.1 has no official Editor extension points for users.** There is no entry point for adding a tab to the Omni Manager, and none for replacing the Scene View display. What you can do is build your own `EditorWindow` or menu item that calls Omni's public API. This page shows what was learned from checking the implementation, and what you can do.

The content of this page was confirmed by reading the source. We have not confirmed it by actually building it into another project and running it (not verified).

## Key points

- There are no official extension points. The Editor types listed in the API reference are only for builds, rendering-mode settings, lighting preparation, assets for registering shader conversions, and issue reports.
- Users cannot add tabs to the Omni Manager. The list of tabs is fixed inside the window.
- The state of the Scene View display can be read through a `public` type in the code, but it is not an official public API.
- From your own `EditorWindow`, you can call the types in the API reference.

## What was checked

| What was checked | What was found | Verdict |
| --- | --- | --- |
| The Omni Manager's tabs (`IOmniManagerTab`) | The interface is `public`, but `OmniManagerWindow` creates a fixed set of four tabs (Materials, Shaders, Bake, Scene BRG) in `OnEnable`. There is no registration entry point for adding a tab | No extension point |
| The `Editor/Manager/Extensions` folder | It is empty (only a `.meta`) | No extension point |
| The state of the Scene View display (`OmniViewState`, `OmniViewStateRegistry`) | The classes are `public`. But they are not in the API reference, and are not a public API with a promise of stability | Not official |
| Editor settings (`OmniEditorSettings`) | It is `internal`. Other assemblies cannot use it | Cannot be used |
| The Manager window (`OmniManagerWindow`) | `Open()` and `OpenAndHighlight(string)` are `public`. But they are not in the API reference | Not official |
| The Editor types listed as public API | `OmniRadialBuildPreparation.Prepare`, `OmniRenderingModeSettings`, `OmniIssueReport`, `TryEnsureContract` for lighting preparation, and three assets for registering conversions | May be used |

### About the Manager's tabs

The source's description of `IOmniManagerTab` says "to add a new tab, add it to `OmniManagerWindow.s_Tabs`". But the current `OmniManagerWindow` has no member named `s_Tabs`. The array of tabs is created inside `OnEnable` as `new IOmniManagerTab[] { ... }`, and it is internal to the window. So this description does not match the current implementation. **Users should not read this description as a guide to an extension point.**

## What you can do: your own window using the public API

From your own `EditorWindow`, you can call the types in the API reference.

- `OmniRenderingModeSettings`: read and write the record of the rendering mode.
- `OmniRadialBuildPreparation`: prepare the logarithmic variants before a build.
- `OmniIssueReport`: automate the capture for an issue report.
- `RadialCamera`, `RadialCameraToggle`, and the `Omni.Logical` types: operating the scene's cameras and Logical Transforms.

For how to use them, see [Using the editor API](editor-api.md) and [Control Omni from C#](csharp-control.md).

```csharp
#if UNITY_EDITOR
using Omni;
using Omni.Editor.Manager;
using UnityEditor;
using UnityEngine;

public sealed class MyOmniPanel : EditorWindow
{
    [MenuItem("Tools/My Project/Omni Panel")]
    private static void Open()
    {
        GetWindow<MyOmniPanel>("Omni Panel");
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("描画方式の記録", OmniRenderingModeSettings.Mode.ToString());

        using (new EditorGUI.DisabledScope(Camera.main == null))
        {
            if (GUILayout.Button("Main Camera に RadialCamera を付ける"))
            {
                RadialCamera.GetOrAdd(Camera.main);
            }
        }
    }
}
#endif
```

- When you put your own code in your own `asmdef`, add references to the Omni.Manager (Editor) and Radial.Runtime (Runtime) assemblies. Without the references, the `Omni` types are not visible.
- Put Editor code in an `Editor` folder, or in an `asmdef` with `includePlatforms: Editor`.

## When you use entry points that are not official

`OmniViewState`, `OmniViewStateRegistry`, and `OmniManagerWindow.Open` are `public` in the code. For example, it looks as if you can get the display state of each Scene View with `OmniViewStateRegistry.GetOrCreate(sceneView)` and read and write `SceneViewMode` and `ComparisonMode`.

However, use them only after you understand the following points.

- They are not in the API reference. **Names and behavior may change in a future version.**
- The state is tied to values saved in the Editor session for each Scene View. The effect on display updates and saving when you rewrite it from outside has not been confirmed (not verified).
- Even if a problem occurs, it may not be covered by support.

## Notes

- **There is no way to add a tab to the Omni Manager.** Build your own `EditorWindow` separately.
- **Do not use the types in the namespace Omni.Editor.State as an official API.**
- **Do not rewrite assets that Omni generated (such as `Assets/Radial`) from your own code.** The converter recreates them.

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| The tab interface | `Assets/Omni/Core/Editor/Manager/OmniManagerTab.cs` | `IOmniManagerTab` |
| That the list of tabs is fixed | `Assets/Omni/Core/Editor/Manager/OmniManagerWindow.cs` | `OnEnable`, `m_Tabs`, `Open`, `OpenAndHighlight` |
| That the extension-point folder is empty | `Assets/Omni/Core/Editor/Manager/Extensions` | (only `Extensions.meta`) |
| The state of the Scene View display | `Assets/Omni/Core/Editor/State/OmniViewState.cs`, `OmniViewStateRegistry.cs` | `OmniViewStateRegistry.GetOrCreate`, `OmniViewState` |
| Internal settings | `Assets/Omni/Core/Editor/State/OmniEditorSettings.cs` | `internal sealed class OmniEditorSettings` |
| The scope of the official public API | `Documentation/Tools/ApiGenerator/public-api.yaml` | The `Editor` section of `csharp` |

## Related

- [Using the editor API](editor-api.md)
- [Using the runtime API](runtime-api.md)
- [Omni Manager](../02_UserGuide/omni-manager.md)
- [Scene View](../02_UserGuide/scene-view.md)
- [API reference (Editor)](../APIReference/CSharp/Editor/index.md)
