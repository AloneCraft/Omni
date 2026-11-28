---
description: "A marker Component that excludes a Camera from the switch to logarithmic rendering."
---
`RadialSwitchExcludedCamera` marks a Camera (and its child Cameras) as excluded from the switch to logarithmic rendering. A Camera with this marker does not get [RadialCamera](api:Omni.RadialCamera) and keeps drawing as standard Unity.

- Add it from the Inspector: **Add Component** > **Omni > Radial Switch Excluded Camera**. A GameObject can have only one.
- Use it in comparison Scenes that show standard Unity and Omni side by side in one Scene. For the switching steps, see [Switch between standard and logarithmic rendering](doc:quickstart.switch-to-radial).
- It has no settings. Only its presence matters.

<!-- members -->
