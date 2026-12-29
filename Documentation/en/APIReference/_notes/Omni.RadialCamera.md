---
description: "A component on a Camera that holds the logical Near and logical Far for Radial (logarithmic) rendering."
---
`RadialCamera` is a data holder that you put on a Camera. Its only settings are the logical Near (`nearClip`) and the logical Far (`farClip`). There is only one mapping curve, and the View Scale *M* is determined by `Camera Near ÷ nearClip`.

- Normally, Omni adds it when you switch to logarithmic rendering in Omni Manager ([Switch between standard and logarithmic rendering](doc:quickstart.switch-to-radial)). To add it from code, use `RadialCamera.GetOrAdd(camera)`.
- In the Editor, removing the Camera on the same GameObject also removes the `RadialCamera`.
- When it is disabled, Radial Materials are drawn with the identity mapping and look the same as standard rendering. To switch during Play, use [RadialCameraToggle](api:Omni.RadialCameraToggle).

For the mapping formula and *M*, see [The Radial mapping and View Scale](doc:technical.radial-mapping). For how Near and Far work and the Inspector diagnostics, see [Near and far](doc:technical.view-scale-and-clipping). To compute the same mapping on the CPU, use [RadialSettings](api:Omni.RadialSettings).

```csharp
using Omni;
using UnityEngine;

Camera camera = Camera.main;
RadialCamera radial = RadialCamera.GetOrAdd(camera);
radial.SetViewScale(1e8f); // the Camera's Near plane represents Near ÷ 10⁸ m in logical space
float log2M = radial.EffectiveLog2ViewScale; // about 26.58
```

<!-- members -->

### DefaultNearClip

The default logical Near, 0.3 m. It matches the default Near of a Unity Camera.

### DefaultFarClip

The default logical Far, the maximum of `Scalar` (about 3.96×10²⁸ m).

### nearClip

The logical Near (m). It sets how many meters in logical space the Camera's Near plane represents. A smaller value makes *M* larger and draws nearby objects larger. The test uses a plane perpendicular to the camera's forward direction. In the Inspector, this is Near under Clipping Planes.

### farClip

The logical Far (m). Objects farther than this are not drawn. It is used both for the CPU test and for the hardware Far that is set only while rendering. In the Inspector, this is Far under Clipping Planes.

### EffectiveNearClip

The logical Near used for rendering. When `nearClip` is 0, returns the authored Near of the Camera on the same GameObject. Returns `DefaultNearClip` when `nearClip` is negative or the Camera's Near cannot be used.

### EffectiveFarClip

The logical Far used for rendering. Returns `DefaultFarClip` when `farClip` is 0 or less.

### EffectiveLog2ViewScale

log2(*M*). It is computed as the difference between the log2 of the Camera's authored Near and the log2 of `EffectiveNearClip`. It uses the authored Near, not the Near that Omni temporarily changes during rendering. Returns 0 when there is no Camera on the same GameObject, the Camera's Near is 0 or less, or the result is not finite.

### SetIdentityViewScale

Sets *M* = 1. Same as `SetViewScale(1f)`. The mapping does not become the identity; the slope near the origin stays 1/ln 2.

### SetViewScale

Sets *M* by making the logical Near equal to "Camera Near ÷ `viewScale`". If `viewScale` is not positive and finite, it is treated as 1. If there is no Camera, the Camera's Near is 0 or less, or the result cannot be represented as a `Scalar`, `nearClip` is set to `DefaultNearClip`. Not recorded in Undo.

### GetOrAdd

Returns the `RadialCamera` of `camera`, adding one if there is none. Returns `null` if `camera` is `null`.

### FindAll

Adds the `RadialCamera` components in the Scene to `results`. It does not clear `results` first; it only appends. It does nothing if `results` is `null`. `inactive` chooses whether inactive GameObjects are included. It also finds a `RadialCamera` that Omni Manager attached automatically in Edit Mode (one that is not saved).

### FindAny

Returns the first `RadialCamera` found, in the same range as `FindAll`, or `null` if there is none. Which one comes first is not defined, so do not use it when you need a specific camera.
