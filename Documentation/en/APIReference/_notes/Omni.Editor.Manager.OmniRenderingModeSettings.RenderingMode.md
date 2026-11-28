---
description: "The enum that holds the rendering mode recorded in the project: unset, standard, or logarithmic."
---
`RenderingMode` is the value used to record, in the project, the rendering mode you chose with the switch in Omni Manager. [OmniRenderingModeSettings](api:Omni.Editor.Manager.OmniRenderingModeSettings) stores it in `ProjectSettings/Omni/RenderingMode.json`.

When logarithmic is recorded, RadialCamera is added to Cameras again when a Scene opens, when Play starts, and at Player Build. Standard does not automatically remove RadialCamera from saved Scenes.

<!-- members -->

### Unset

No rendering mode has been recorded yet. Nothing is applied automatically.

### Standard

Standard (Unity rendering) was chosen and recorded. RadialCamera is not removed automatically, so saved Scenes are not broken.

### Logarithmic

Logarithmic (Radial) was chosen and recorded. RadialCamera is added again automatically when a Scene opens, when Play starts, and at Player Build.
