---
id: quickstart.index
status: draft
description: The steps to install Omni, compare standard and logarithmic rendering in the same Scene, and place your own object.
translationOf: 8bc0100fbe40634f
---
# Quick Start at a glance

In this Quick Start, you install Omni, switch the sample Scene to logarithmic rendering, and place your own object 1 light year away. At the end, nearby objects and distant celestial bodies are visible on the same screen. If you follow the steps in order, you get the same result.

## Steps

| Step | Page | What you do |
| --- | --- | --- |
| 1 | [Check your environment](check-environment.md) | Check the Unity, URP and Graphics API versions and settings in the Editor |
| 2 | [Install](install.md) | Install the Omni package and the samples from the Package Manager |
| 3 | [Initial setup](initial-setup.md) | Set the URP Renderer to Forward+ (recommended) |
| 4 | [Open the sample scene](sample-scene.md) | Import the Quick Start and open `QuickStart.unity` |
| 5 | [Open the Omni Manager](omni-manager.md) | Open the Omni Manager from the Omni Overlay in the Scene View |
| 6 | [Switch to logarithmic rendering (convert materials)](switch-to-radial.md) | Press the switch button, review the changes and apply them |
| 7 | [Check that your shaders are supported](supported-shaders.md) | Check for any Materials that could not be converted |
| 8 | [Set up the camera](camera.md) | Check the logical near and logical far values of `RadialCamera` |
| 9 | [Place objects](place-objects.md) | Add a Logical Transform to a sphere and place it 1 light year away |
| 10 | [Check the result](check-result.md) | Press Play and check that near and distant objects are visible at the same time |

The time it takes depends on your computer and on the number of Shaders that need converting. The first switch takes longer than later ones, because Omni imports the bundled logarithmic versions and converts any Shaders they do not cover. This page does not promise a specific time.

## What you see at the end

- A 2 m sphere, a hill 10 km away, a body 1 million km away and a body 1 light year away all appear in the Game View at the same time.
- With standard rendering, distant bodies are not drawn correctly. With logarithmic rendering, they are drawn at their true distances and apparent sizes.
- The sphere you place yourself also appears 1 light year away.

## Before you start

- Prepare a project that uses URP (Universal Render Pipeline) in Unity 6.7 (`6000.7.1f1` or later).
- The packages are on GitHub Releases. Quick Start is included in `Omni-<version>.tgz`.

EarthToMoon, SolarSystem and CosmicScale are available in the optional Samples `.unitypackage`. See [Large demos](install.md#large-demos) for prerequisites and installation order.

## If something goes wrong

- If the screen differs from what a step describes, read the "If something goes wrong" section of that page.
- If rendering is not what you expect, go to [Troubleshooting](../Support/Troubleshooting/index.md).

## Related

- [About Omni](../00_Overview/index.md)
- [Supported environments](../00_Overview/requirements.md)
- [User guide](../02_UserGuide/index.md)
