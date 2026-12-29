---
id: quickstart.check-environment
status: draft
description: Where to check the Unity version, the URP version and the Render Pipeline Asset in the Editor before you install Omni.
translationOf: c4a3560f1674999a
---
# Check your environment

Before you install Omni, check the Unity, URP and Input System versions and the rendering settings. This page only describes where to look in the Editor. For the full list of supported environments, see [Supported environments](../00_Overview/requirements.md).

## Required environment

| Item | Required version | Version used for development and testing |
| --- | --- | --- |
| Unity | `6000.7.1f1` or later in the 6000.7 series | `6000.7.1f1` |
| Universal Render Pipeline (URP) | `17.7.0` | `17.7.0` |
| Input System | `6.7.0` or later | `6.7.0` |
| Main verification environment | Windows Editor and Windows Player | |

- Core depends on Visual Effect Graph. Install Timeline or Cinemachine when using the corresponding integration.
- Entities and Entities Graphics are optional. DOTS checks are enabled only when they are installed.
- With a newer Unity or URP than the versions above, the place where Omni rewrites URP Shaders may not match, and conversion may stop. To switch to logarithmic rendering, the versions must match a bundled converter. The only converter now is for `6000.7.1f1` with `17.7.0`. Unity 6.6 or earlier and Unity 7.0 are not supported.

## Steps

### 1. Check the Unity version

1. Open `Help > About Unity` from the Unity Editor menu.
2. Check that the version string is `6000.7.1f1` or later in the 6000.7 series.

You can also check the Unity version of a project in the Installs list in Unity Hub.

### 2. Check the URP version

1. Open `Window > Package Manager`.
2. Set the list in the upper left to `In Project`.
3. Select `Universal RP` in the list, and check that the version on the right is `17.7.0`.

If `Universal RP` is not in the list, the project does not use URP. Create a new project from the URP template, or install `Universal RP` in the Package Manager.

### 3. Check the Render Pipeline Asset

1. Open `Edit > Project Settings`, and select `Graphics`.
2. Check that the URP asset (`Universal Render Pipeline Asset`) is set in the render pipeline asset field.
3. Next, select `Quality`. If you set a different asset for each quality level, check that the asset for the level you use is also a URP asset.

If the field shows `None`, the project uses the built-in render pipeline. Omni requires URP, so create a URP asset and set it.

### 4. Check the Graphics API (only when you build)

You can do this step later if you only test in the Editor. When you build a Player, check the following.

1. Open `Edit > Project Settings > Player`.
2. Select the tab for the build target, and check `Graphics APIs` under `Other Settings`.
3. For Windows, Direct3D 12 is the verified API. For Web, use only WebGPU (turn off Auto Graphics API and remove WebGL 2 from the list).

Android, iOS, WebGL 2 and OpenGL ES 3.0 do not support Omni's logarithmic rendering. A build of a Scene that contains a RadialCamera stops. For details, see [Supported environments](../00_Overview/requirements.md).

## If something goes wrong

- If you install Omni on a newer version than the verified versions, a warning that starts with `[Omni]` is printed once to the Console when the Editor starts. Warnings also keep appearing in the Omni Manager notifications. On a version with no matching converter, the switch to logarithmic rendering does not start. Use the verified versions of Unity and URP ([Omni Manager overview](../02_UserGuide/omni-manager.md)).
- For where to change the rendering settings, see [Initial setup](initial-setup.md).

## Related

- [Install](install.md)
- [Supported environments](../00_Overview/requirements.md)
- [Compatibility table](../Support/Compatibility/index.md)
- [Platform compatibility](../02_UserGuide/platforms.md)
