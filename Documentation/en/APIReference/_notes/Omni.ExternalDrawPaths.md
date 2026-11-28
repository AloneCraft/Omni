---
description: "The public entry point that connects drawing paths outside Omni's Renderer, Terrain and BRG collection (such as custom GPU-driven drawing) to Omni's per-camera preparation."
---
`ExternalDrawPaths` is a static class for connecting drawing that Omni cannot find on its own, such as drawing that uses Compute Shader buffers or `Graphics.RenderMeshIndirect`. Do not write your own per-camera value writer. Register here instead.

There are two ways to register.

- **Register requirements only and queue the drawing yourself**: `Register(Func<ExternalDrawRequirements>)`.
- **Register a draw function and let Omni call it**: `Register(in ExternalDrawSettings, Action<ExternalDrawContext>)`.

An external path has no pre-transform comparison view, no wireframe, no correspondence lines, no picking (it reports `Unavailable`) and no Omni-managed shadows. Never draw into a camera where the Scene View comparison is hiding the real objects. Check with `SuppressesComparisonTargets`. For how to write per-object values and the full procedure, see [Connecting your own GPU drawing](doc:developer.external-draw-paths).

```csharp
using System;
using Omni;

// Ask Omni to enable the Radial camera values and drawing in the Scene View too
IDisposable registration =
    ExternalDrawPaths.Register(() => ExternalDrawRequirements.SceneViewContent);

// Unregister when you are done (calling Dispose more than once is fine)
registration.Dispose();
```

<!-- members -->

### Register(in ExternalDrawSettings, Action<ExternalDrawContext>)

Registers a draw function. Omni chooses the camera and the drawing stage and calls `draw`. Use `Update` on the returned `ExternalDrawRegistration` to change the settings and `Dispose` to unregister. It throws `ArgumentException` if `settings.Owner` is `null`, and `ArgumentNullException` if `draw` is `null`.

While at least one registration exists, `ExternalDrawRequirements.SceneViewContent` is registered automatically. If `draw` throws, Omni logs the error and removes that registration. The types for this method (such as `ExternalDrawSettings`) are not in the API reference yet, so their shape may change in a future version.

### SuppressesComparisonTargets

Returns `true` for a camera where the Scene View comparison is hiding the real Radial objects. An external path must not draw into a camera that returns `true`. Omni can hide its own Renderers, Terrain and BRG, but it cannot stop the drawing of an external path.

It returns `false` if `camera` is `null`, if the camera is not a Scene View camera, or if no Scene View information source is available. Read it per camera before you register drawing (for example in `beginCameraRendering`).

### Register(Func<ExternalDrawRequirements>)

Registers a function that returns what your external path needs. The function is called once per camera on the main thread, so keep it light and do not let it throw. If it throws, Omni logs the error and removes the registration automatically.

Calling `Dispose` on the returned `IDisposable` unregisters it (extra calls are ignored). It throws `ArgumentNullException` if `provider` is `null`. This registration cannot request the camera-relative instance data used by BRG.
