---
id: developer.csharp-control
status: draft
description: How to add RadialCamera to a Camera, change View Scale and Far, and switch logarithmic rendering at run time, shown with public-API code examples.
translationOf: 6e476a2d3f985584
---
# Control Omni from C#

Adding `RadialCamera` to a Camera, changing View Scale, and switching between logarithmic and standard rendering can all be done from code. This page collects the public APIs and code examples for these tasks. For the detailed specification of each type, see its API reference page.

## Move Near and check where it clips

Before setting Near in code, move it in the diagram and check how the place where clipping happens changes. Then trace which value each call in the example uses as its reference.

<iframe class="omni-interactive" src="../../Shared/Interactive/view-scale-explorer/index.html" title="Move Near and check where it clips" loading="lazy" height="820"></iframe>

[Open the interactive example on its own](../../Shared/Interactive/view-scale-explorer/index.html)

## Key points

- To add `RadialCamera` to a Camera, use `RadialCamera.GetOrAdd(camera)`. It is safer than calling `AddComponent` directly, because it reuses a `RadialCamera` that is already there.
- Set View Scale with `SetViewScale`. Internally, it rewrites the logical near to `Camera near ÷ M`.
- To switch at run time, use `RadialCameraToggle`. When `RadialCamera` is disabled, materials with logarithmic variants are drawn with the same appearance as standard rendering.

## Prerequisites

- The target is a scene that has been switched to the logarithmic variants. If the materials are still standard, then while `RadialCamera` is enabled, materials that do not support Radial are not drawn, for safety ([RadialCameraToggle reference](../APIReference/CSharp/Runtime/components/radial-camera-toggle.md)).
- Normally, switching to logarithmic rendering in the Omni Manager adds `RadialCamera` ([Switch between standard and logarithmic rendering](../01_QuickStart/switch-to-radial.md)). Use the methods on this page when you build a scene with a script, or when you want to change behavior at run time.
- The namespace is `Omni`. The `Logical` types are in `Omni.Logical`. `Omni.Logical.Transform` has the same name as Unity's `Transform`, so give it an alias such as `using L = Omni.Logical;` to avoid misreading.

## Add RadialCamera to a Camera

`RadialCamera.GetOrAdd` returns the `RadialCamera` on the Camera if there is one. If not, it adds one and returns it. If the Camera is `null`, it returns `null`.

```csharp
using Omni;
using UnityEngine;

public sealed class RadialCameraSetup : MonoBehaviour
{
    private void Start()
    {
        Camera camera = Camera.main;
        RadialCamera radial = RadialCamera.GetOrAdd(camera);
        if (radial == null)
        {
            return; // The Camera was not found
        }

        Debug.Log($"論理 Near = {radial.EffectiveNearClip}, 論理 Far = {radial.EffectiveFarClip}");
    }
}
```

To find the `RadialCamera` components in a scene, use `RadialCamera.FindAll` or `RadialCamera.FindAny`. Do not use `FindObjectsByType<RadialCamera>`. A `RadialCamera` that the Omni Manager added automatically in Edit Mode is not found by Unity's `FindObjectsByType`. These two methods enumerate the Cameras and take their `RadialCamera`, so they do not miss any.

```csharp
using System.Collections.Generic;
using Omni;
using UnityEngine;

public static class RadialCameraLister
{
    public static void Print()
    {
        var found = new List<RadialCamera>();
        RadialCamera.FindAll(found); // Empty found before calling (this function does not empty it)
        foreach (RadialCamera radial in found)
        {
            Debug.Log(radial.name);
        }
    }
}
```

## Change View Scale

View Scale $M$ is the Camera near divided by the logical near. The formula is in [The radial logarithmic mapping](../05_TechnicalReference/radial-mapping.md). From code there are two entry points.

| What you want to do | What to use | Description |
| --- | --- | --- |
| Set $M$ as a number | `RadialCamera.SetViewScale(float)` | Sets the logical near to `Camera near ÷ M`. If you pass a value that is not positive and finite, it uses 1x ($M = 1$) |
| Return to $M = 1$ | `RadialCamera.SetIdentityViewScale()` | Same as `SetViewScale(1f)`. **This does not make the mapping the identity.** The slope near the origin stays $1/\ln 2$ |
| Set the logical near directly | `RadialCamera.nearClip` | The logical near (m). It is an `Omni.Logical.ScalarField`, so you can assign a `Scalar` |
| Read the current $\log_2 M$ | `RadialCamera.EffectiveLog2ViewScale` | Computed as `log2(Camera near) − log2(logical near)`, without actually materializing the values |

```csharp
using Omni;
using UnityEngine;
using L = Omni.Logical;

public static class ViewScaleExample
{
    public static void Apply(Camera camera)
    {
        RadialCamera radial = RadialCamera.GetOrAdd(camera);
        if (radial == null)
        {
            return;
        }

        // Method 1: set M as a number (the Camera's near plane stands for near ÷ 10⁸ m in logical space)
        radial.SetViewScale(1e8f);
        Debug.Log(radial.EffectiveLog2ViewScale); // About 26.58

        // Method 2: set the logical near directly (1 nm)
        if (L.Scalar.TryParse("1e-9", out L.Scalar nm))
        {
            radial.nearClip = nm;
        }
    }
}
```

The `Camera near` that `SetViewScale` uses is the current `Camera.nearClipPlane`. If you want to keep $M$ after changing the Camera near, call `SetViewScale` again after the change.

## Change the logical far

`RadialCamera.farClip` is the logical far (m). Objects farther than this are not drawn. The default is the maximum `Scalar` value (about $3.96\times10^{28}$ m), which is effectively unlimited. When Omni Manager adds the component automatically, it is the Far of the original Camera.

```csharp
using Omni;
using UnityEngine;
using L = Omni.Logical;

public static class FarClipExample
{
    public static void Limit(RadialCamera radial)
    {
        // Do not draw objects farther than 1,000 astronomical units
        if (L.Scalar.TryParse("1.496e14", out L.Scalar far))
        {
            radial.farClip = far;
        }
    }
}
```

## Switch logarithmic rendering at run time

`RadialCameraToggle` is a component that enables and disables `RadialCamera`, so you can compare standard and logarithmic rendering from the same viewpoint. It works during Play.

- It uses the `RadialCamera` on the same GameObject. To switch the `RadialCamera` of a different Camera, put that Camera in Target in the Inspector.
- By default, it shows a switch button at the upper left of the screen and also switches with the F8 key (when the Input System is available). The button display, the key, and the order are set with Inspector fields. There is no entry point to change them from code.

From code, use these members.

```csharp
using Omni;
using UnityEngine;

public sealed class RadialToggleExample : MonoBehaviour
{
    [SerializeField] private RadialCameraToggle m_Toggle;

    private void OnEnable()
    {
        m_Toggle.RadialEnabledChanged += OnChanged;
    }

    private void OnDisable()
    {
        m_Toggle.RadialEnabledChanged -= OnChanged;
    }

    // Can be called from anywhere, such as a button or key input. Returns true if it switched.
    public void SwitchNow()
    {
        m_Toggle.Toggle();
    }

    private void OnChanged(bool radialEnabled)
    {
        Debug.Log(radialEnabled ? "対数描画" : "標準描画");
    }
}
```

| Member | Description |
| --- | --- |
| `RadialCameraToggle.Target` | The `RadialCamera` to switch. `null` if none is found |
| `RadialCameraToggle.RadialEnabled` | `true` if logarithmic rendering is enabled |
| `RadialCameraToggle.SetRadialEnabled(bool)` | Sets the state. Returns `true` if there is a target and it could be put in the requested state |
| `RadialCameraToggle.Toggle()` | Flips the state |
| `RadialCameraToggle.RadialEnabledChanged` | An event raised when the state changes, with the new state as its argument |

You can also switch by changing `RadialCamera.enabled` directly, without `RadialCameraToggle` (the rendering side reads `enabled` on every draw for each Camera). In that case, however, `RadialEnabledChanged` is not raised.

In Edit Mode, the switch button is not created.

## Notes

- **A `RadialCamera` that Omni added automatically is not written to the scene file.** While logarithmic rendering is recorded, Omni adds it again, for example each time the scene is opened. A `RadialCamera` you add from code is an ordinary component, so it stays when you save the scene ([OmniRenderingModeSettings](../APIReference/CSharp/Editor/settings/omni-rendering-mode-settings.md)).
- **In the Editor, removing the Camera also removes the `RadialCamera` on the same GameObject.**
- **An orthographic Camera, and a Camera without `RadialCamera`, do not map.** They are drawn with the standard appearance ([The radial logarithmic mapping](../05_TechnicalReference/radial-mapping.md#when-nothing-is-mapped)).

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| Adding to a Camera and finding | `Assets/Omni/Core/Runtime/RadialCamera.cs` | `GetOrAdd`, `FindAll`, `FindAny` |
| View Scale and near/far | `Assets/Omni/Core/Runtime/RadialCamera.cs` | `SetViewScale`, `SetIdentityViewScale`, `nearClip`, `farClip`, `EffectiveLog2ViewScale` |
| Switching at run time | `Assets/Omni/Core/Runtime/CameraToggle/RadialCameraToggle.cs` | `SetRadialEnabled`, `Toggle`, `RadialEnabledChanged`, `Target`, `RadialEnabled` |
| Container for settings | `Assets/Omni/Core/Runtime/RadialSettings.cs` | `RadialSettings.FromDriver` |

## Related

- [RadialCamera (API reference)](../APIReference/CSharp/Runtime/components/radial-camera.md)
- [RadialCameraToggle (API reference)](../APIReference/CSharp/Runtime/components/radial-camera-toggle.md)
- [Using the runtime API](runtime-api.md)
- [Working with logical and render coordinates](logical-and-render-coordinates.md)
- [The radial logarithmic mapping](../05_TechnicalReference/radial-mapping.md)
