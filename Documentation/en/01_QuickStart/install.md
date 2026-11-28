---
id: quickstart.install
status: draft
description: How to install the Omni package and the samples from .tgz files with the Package Manager, import the Quick Start, and open the demo project.
translationOf: 2fa2ea64fc7ac49a
---
# Install

Install Omni from `.tgz` files with the Package Manager. Install the Omni package first, and then the samples.

## What you need

Download the following two files from GitHub Releases. `<version>` is the release version.

| File | Package name | Contents |
| --- | --- | --- |
| `Omni-<version>.tgz` | `com.omni.rendering` | The Omni package |
| `Omni.Samples-<version>.tgz` | `com.omni.rendering.samples` | Samples for the Quick Start |

- The samples depend on the Omni package of the same version. Always install the package first.
- `Omni.Experimental-<version>.tgz` contains experimental features that are not officially supported. This Quick Start does not use it.
- URP, Input System, Timeline, Visual Effect Graph, Cinemachine and uGUI are installed automatically as dependencies of the Omni package.

## Steps

### 1. Install the Omni package

1. Open `Window > Package Manager`.
2. Press `+` in the upper left, and select `Add package from tarball...`.
3. In the file dialog, select `Omni-<version>.tgz`.
4. Wait until the import and compilation finish.
5. Set the list in the upper left of the Package Manager to `In Project`, and check that `Omni` appears in the list.

### 2. Install the samples package

1. Press `+` in the Package Manager, and select `Add package from tarball...`.
2. Select `Omni.Samples-<version>.tgz`.
3. Check that `Omni Samples` appears in the list.

### 3. Import the Quick Start

1. Select `Omni Samples` in the Package Manager list.
2. Open the `Samples` tab on the right.
3. Press `Import` for `Quick Start`.
4. Check that `Assets/Samples/Omni Samples/<version>/Quick Start` was created in the Project window.

For what to do after the import, continue with [Open the sample scene](sample-scene.md).

## Open the demo project

The demos (EarthToMoon, SolarSystem and CosmicScale) are large, so they are distributed as Unity projects, not as packages.

1. Download `Omni.Demo-<version>.zip` from GitHub Releases.
2. Extract the zip file.
3. In Unity Hub, add the extracted folder as a project and open it. Use the Unity version listed under "Version used for development and testing" in [Check your environment](check-environment.md).

- The project's `Packages` folder contains the `.tgz` of the Omni package. You do not need to install it again in the Package Manager.
- The demos are in `Assets/Samples/Omni/<version>/Demos`.
- The demos are also saved in the standard rendering state. After you open a Scene, switch it with the same steps as in [Open the Omni Manager](omni-manager.md) and [Switch to logarithmic rendering (convert materials)](switch-to-radial.md).

The contents of the demos are described in [Demo overview](../00_Overview/demos.md).

## If something goes wrong

- If compilation errors appear in the Console after the import, check the URP and Unity versions in [Check your environment](check-environment.md).
- If the Package Manager shows that `Omni Samples` is missing a dependency, check that you first installed the `.tgz` of the Omni package with the same version.
- To check that rendering is as expected in your project, use the [Verification Hub](../02_UserGuide/verification-hub.md).

## Related

- [Contents of the distribution](../00_Overview/packages.md)
- [Check your environment](check-environment.md)
- [Initial setup](initial-setup.md)
