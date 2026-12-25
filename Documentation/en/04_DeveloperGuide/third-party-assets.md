---
id: developer.third-party-assets
status: draft
description: How to make the shaders and Materials of other assets work with logarithmic rendering (substitute shaders, registering a source of external Materials), and the combinations that have been confirmed. An asset that has not been confirmed is not described as supported.
translationOf: b1f406c72fa53819
---
# Working with third-party assets

This page describes how to use assets from the Asset Store and elsewhere with Omni's logarithmic rendering. The conclusions come first.

- Whether an asset can work with logarithmic rendering depends on **what kind of shaders the asset uses**. It does not depend on the asset's name.
- There are two ways to support it. Pass the shaders through the converter, or register a **substitute shader**.
- **An asset that has not been confirmed is not described as supported.** Only those in the table "Combinations that have been confirmed" on this page have been confirmed.

## Tell whether it can be supported

Look at the asset's shaders in the following order. The detailed rules are in [Make your own shaders work](custom-shaders.md).

| The asset's shader | Result |
| --- | --- |
| A standard URP shader, or a Shader Graph bundled with URP | Can be converted (covered by the guarantee table) |
| Hand-written HLSL for URP (includes `Core.hlsl` and builds vertices with URP functions) | Leave it to automatic conversion, and check |
| Shader Graph (URP Lit, Unlit, Fullscreen, Decal) | Can be converted ([Working with Shader Graph](shader-graph.md)) |
| Built-in style (CGPROGRAM, Surface Shader), fixed-function that writes color | Cannot be converted. Use Shader Graph or a substitute shader |
| Default TextMesh Pro text (`Distance Field`, `Mobile/Distance Field`) | Switches automatically to Omni's logarithmic text shader ([TextMesh Pro text](../02_UserGuide/shader-graph.md#textmesh-pro-text)) |
| Other TextMesh Pro ShaderLab (Overlay, Bitmap and so on) | Not converted; rejected. Use TMP_SDF-URP's Shader Graph, or register a substitute shader |
| HDRP-only, 2D, Deferred-only | Cannot be supported |

For a Shader Graph from an asset's `Packages/`, a copy is created under `Assets/Radial/Packages/<package name>/`.

## Method 1: register a substitute shader

For a shader that cannot be converted, write a URP HLSL shader with the same appearance yourself and register it as a **substitute shader**.

1. Create a URP HLSL shader under another name that declares every Property of the original shader with the same name and the same type.
2. Create an asset with `Create > Omni > Radial Shader Substitutes`, and register the original and the substitute.
3. Switch to logarithmic rendering.

The registration works only for shaders in `Assets/` or `Packages/`. It does not work for Materials that use shaders built into Unity. For details, see [Using the shader conversion and injection system](shader-injection.md).

## Method 2: register a source of external Materials

Switching to logarithmic rendering collects Materials from the Renderers, Terrain, and Decal Projectors of loaded Scenes. **Persistent Materials that cannot be seen** from a Scene (dependency Materials of a closed SubScene, or Materials of an owner that creates Entities in code at run time) cannot be collected.

To make such Materials a target of the switch, register a **source of external Materials**.

```csharp
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

public sealed class MyMaterialSource : Omni.Converter.IOmniExternalMaterialSource
{
    public Material[] Materials;

    public IEnumerable<Material> EnumerateMaterials() => Materials;
}

// Register only in the Editor. To unregister, Dispose the returned handle.
// IDisposable handle = Omni.Converter.OmniExternalMaterialSources.Register(new MyMaterialSource { Materials = materials });
#endif
```

- A source implements `IOmniExternalMaterialSource` and returns the persistent Materials to make targets of the switch with `EnumerateMaterials()`. `null` and duplicates are removed. Materials that are not persistent (such as ones created inside a Scene) are not targets.
- You register with `OmniExternalMaterialSources.Register(source)`, and an `IDisposable` for unregistering is returned.
- This type is in an Editor assembly (`Omni.Converter`). It is not in the official public API in the API reference. It may change.

## Combinations that have been confirmed

What has been confirmed is limited to what has a basis in Omni's verification Scenes and automated tests.

| Target | State | Basis and conditions |
| --- | --- | --- |
| The SpeedTree Graphs bundled with URP (`SpeedTree8_PBRLit`, `SpeedTree9_URP`) | Supported ("guaranteed" in the conversion-guarantee table) | The guarantee table was made in one environment: Unity 6000.6.8f1 and the built-in universal-config. A view-direction warning inside a Sub Graph appears separately |
| The ShaderLab shaders of SpeedTree 7 and SpeedTree 8 bundled with URP | A target of conversion (the physical-lighting rewrite is applied) | Check the guarantee-table verdict in the Manager's display. They do not go into Scene BRG's batched drawing, and are drawn by normal drawing |
| TMP_SDF-URP's Lit / Unlit Shader Graphs | Supported (validated only) | Only copies whose body matches the original of ugui 2.6.0 qualify. Edited copies or other versions are treated like your own shaders |
| Default TextMesh Pro 3D text | Supported | Replaced with a copy of the material that uses Omni's logarithmic text shader. The original material and UI text do not change |
| Other TextMesh Pro ShaderLab (Overlay, Bitmap and so on) | Not supported | Not converted; rejected |
| Individual Asset Store assets | **Not verified** | None of Omni's verification Scenes use individual assets. Support for individual assets has not been confirmed |

"Guaranteed" means that the conversion is reproducible. It is not a guarantee that the appearance is correct. Even for what has been confirmed, check it on a real screen at long distance.

## Steps to check an Asset Store asset

1. Classify the asset's shaders using the method above.
2. If the conversion does not go through, register a substitute shader, or replace the Material's shader with a URP HLSL one.
3. Check the state and diagnostics in the Shaders tab and the Materials tab of the Omni Manager.
4. Place the object outside the real-coordinate sphere, and compare it with a reference object in the standard URP Lit ("Confirm that it works" in [Make your own shaders work](custom-shaders.md)).
5. Keep the result as a record for your own environment. You cannot say in general that an asset you have checked is "supported".

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| The source of external Materials | `Assets/Omni/Core/Converter/OmniExternalMaterialSources.cs` | `IOmniExternalMaterialSource`, `OmniExternalMaterialSources.Register`, `Enumerate` |
| Substitute shaders | `Assets/Omni/Core/Converter/OmniRadialShaderSubstitutes.cs` | `TryGetSubstitute` |
| The range of support, how TMP is handled | `Assets/Omni/Core/Documentation/CustomShaderGuide.md` | "Assumptions of this guide" |
| The guarantee table, SpeedTree Graphs, TMP | `DevelopmentDocs/RadialGenerator.md` | "Conversion guarantee" |
| How SpeedTree is handled in Scene BRG | `Assets/Omni/Core/Documentation/KnownBehaviours.md` | "SpeedTree does not go into batched drawing (Scene BRG)" |

## Related

- [Make your own shaders work](custom-shaders.md)
- [Using the shader conversion and injection system](shader-injection.md)
- [Working with Shader Graph](shader-graph.md)
- [Working with ECS (DOTS)](ecs.md)
- [Supported shaders](../01_QuickStart/supported-shaders.md)
