---
description: "A Component that declares the size Scene View uses for approach and flight on an object without a Renderer."
---
`NavigationBounds` is a Component for objects that have no Renderer (for example, terrain whose vertices are generated on the GPU). It declares in the Inspector the size that Scene View uses as the reference when you approach or fly around the object.

- Add it from the Inspector: **Add Component** > **Omni > Navigation Bounds**. A GameObject can have only one.
- An object without a Renderer is treated in Scene View as a small point at its position. Even if it is hundreds of kilometers wide, one mouse wheel step can make a large jump. With this Component, the box you declare sets the object's size.
- It does not affect runtime display or Logical Transform. Only Scene View navigation uses it. For Scene View, see [Scene View](doc:guide.scene-view).

```csharp
using Omni.Logical;
using UnityEngine;

var bounds = gameObject.AddComponent<NavigationBounds>();
bounds.Center = Vector3.zero;
bounds.Size = new Vector3(400000f, 20000f, 400000f); // m
```

<!-- members -->

### m_Center

The center shown in the Inspector. It is a local-space value in meters; the default is (0, 0, 0). From code, read and write it through [Center](api:Omni.Logical.NavigationBounds.Center).

### m_Size

The size shown in the Inspector. It is a local-space value in meters; the default is (1, 1, 1). From code, read and write it through [Size](api:Omni.Logical.NavigationBounds.Size).

### Center

The center of the box in this GameObject's local space, in meters.

### Size

The size of the box in local space, in meters. A negative value is treated as invalid.

### TryGetNavigationLocalBounds

Returns the local-space box (center and size). It always returns `true` and does not validate the values. Scene View navigation calls it to learn the object's size.
