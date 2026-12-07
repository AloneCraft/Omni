---
description: "Flags that say what an external drawing path needs from Omni's per-camera preparation."
---
The value returned by the function you pass to [ExternalDrawPaths.Register](api:Omni.ExternalDrawPaths). It is a `[Flags]` enum, so values can be combined. `SceneViewContent` includes what `CameraPacket` does. For usage, see [Connecting your own GPU drawing](doc:developer.external-draw-paths).

| What your draw path needs | Return value |
| --- | --- |
| Prepare camera drawing data | `CameraPacket` |
| Also prepare Scene View content | `SceneViewContent` (includes camera packet preparation) |

<!-- members -->

### None

Nothing is needed for this camera. Omni does no preparation for the external path.

### CameraPacket

Enables the per-camera values (the shader's `_OmniRadialCamera_*`). Request this so objects on the external path can read the camera values the logarithmic mapping needs.

### SceneViewContent

Declares that you submit real geometry to the Scene View. Drawing from the external path is enabled even in a Scene View that has no Omni Renderer. `CameraPacket` is enabled as well.
