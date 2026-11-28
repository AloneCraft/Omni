---
description: "A Component for near-patch extraction: it cuts out the part of a long triangle near the camera and draws it finely."
---
`OmniNearPatch` is the Component for near-patch extraction (a method that cuts out the part of a long triangle near the camera and draws it finely). Add it to an object that has very long triangles (triangles whose world edge is longer than [LongEdge](api:Omni.OmniNearPatch.LongEdge)).

- There are two places to add it. Use **Add Component** > **Omni > Near Patch (Long Triangles)** in the Inspector, or turn on **Near cut-out of long triangles** in the Inspector of the Logical Transform on an object that has a MeshFilter. When you enter a large scale in a Logical Transform, the Component is added automatically to objects that have long triangles.
- On every draw, the CPU cuts out, in double precision, the part inside a box centered on the viewpoint (each side is 2 × [Reach](api:Omni.OmniNearPatch.Reach)). It draws that part as a small Mesh with the viewpoint as its origin. This covers the case where float vertices alone leave gaps in the surface near the viewpoint.
- The original object is drawn as it is. It is the same surface, so overlap does not change how it looks. The cut-out piece is a hidden Renderer that Omni creates.
- The triangles are copied from the Mesh and saved in the Editor ([Bake](api:Omni.OmniNearPatch.Bake)). It works in a Player even if the Mesh has no Read/Write.
- It can save up to [MaxTriangles](api:Omni.OmniNearPatch.MaxTriangles) triangles. It cannot be used with a Mesh that has more.

```csharp
using Omni;
using UnityEngine;

var patch = gameObject.AddComponent<OmniNearPatch>(); // bakes automatically when enabled
patch.Reach = 100000f;    // rebuild the box within this distance (m) of the viewpoint
patch.LongEdge = 100000f; // only triangles with an edge longer than this are handled
```

<!-- members -->

### MaxTriangles

The upper limit of triangles that can be saved: 65,536. A Mesh with more triangles cannot be used.

### m_Reach

The Inspector value. The part inside a box at this distance (m) from the viewpoint is rebuilt. The default is 100,000 m. From code, read and write it through [Reach](api:Omni.OmniNearPatch.Reach).

### m_LongEdge

The Inspector value. Only triangles whose world edge is longer than this (m) are rebuilt. The default is 100,000 m. From code, read and write it through [LongEdge](api:Omni.OmniNearPatch.LongEdge).

### Reach

The half-size (m) of the box cut out around the viewpoint. Each side of the box is 2 × this value. A value below 1 becomes 1.

### LongEdge

The edge length (world, m) above which a triangle is rebuilt. Only triangles with an edge longer than this are handled. A value below 1 becomes 1.

### IsBaked

`true` when the saved triangles belong to the Mesh currently in the MeshFilter. It is `false` when there is no MeshFilter or Mesh, when nothing is saved, or when the Mesh has been replaced.

### Bake

Copies the triangles of the MeshFilter's Mesh, saves them, and returns `true` on success. In the Editor it can read a Mesh without Read/Write. It returns `false` without saving when there is no MeshFilter or Mesh, when a Player cannot read the Mesh, or when the Mesh has 0 triangles or more than [MaxTriangles](api:Omni.OmniNearPatch.MaxTriangles). Submeshes that are not triangles are ignored.

### IsPatchRenderer

`true` when the Renderer is a Patch, the hidden Renderer Omni creates to rebuild the part near the viewpoint.

### TryGetPatchOwner

If the Renderer is a Patch, puts the original GameObject in `owner` and returns `true`. Selection uses it to pick the original object instead of the Patch.

### PatchRenderers

The list of Patch Renderers that exist now. Patches are hidden, so this is used to add them when collecting selection candidates.
