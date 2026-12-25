---
id: advanced.index
status: draft
description: A list of the 12 tutorials in the Advanced Guide, sorted into those that need only the core package, those that use a demo as teaching material, those that need experimental features, and those still under verification. You can check up front what each tutorial can achieve.
translationOf: 3143235f68793b50
---
# Tutorials and what is feasible today

The Advanced Guide has 12 tutorials for people who build games and simulations. Each page is written in this order: the finished result, prerequisites, steps, why the settings are what they are, results, and notes.

Every tutorial begins with "What is feasible". Before you read one, use the table below to check whether you can try it in your environment.

## The four feasibility categories

| Category | Meaning |
| --- | --- |
| Core only | You can try the steps with only the features of the Omni core package (`com.alonecraft.omni`) |
| Demo as teaching material | The page explains how an Omni demo is built, then recreates the idea on a small scale with the core package only. Parts inside the demo are specific to the demo and are not public API |
| Needs experimental features | Needs the experimental features package (`com.alonecraft.omni.experimental`). **Experimental features are not officially supported** |
| Under verification | Describes only what was learned by reading the implementation. Anything not confirmed on a real device is marked "unverified" |

Experimental features can change in API and behavior. Bug fixes and compatibility across versions are not promised. For how to install them, see [Experimental features](../02_UserGuide/experimental-features.md).

For an existing project, follow [the demo installation steps](../01_QuickStart/install.md) and import `Omni-Demos-<version>.unitypackage`. To open the complete project instead, use `Omni.Demo-<version>.zip`. Open the Scene and [switch to logarithmic rendering](../01_QuickStart/switch-to-radial.md).

## The list

### Core only

| Tutorial | What you build |
| --- | --- |
| [Work with astronomical distances](astronomical-distances.md) | Enter distances in light years and astronomical units accurately, in the Inspector and in code |
| [Make giant and tiny objects coexist](giant-and-tiny.md) | Show a 30 nm shape and a 1 m sphere on the same screen. The relation between the logical near and View Scale |
| [Build a large world](large-world.md) | Assemble a room that keeps its shape 10 million m from the origin. The hierarchy rules for Logical Transform |
| [Migrate an existing project to Omni](migrate-existing-project.md) | Add Omni to an existing URP project and switch to Logarithmic Rendering. Common pitfalls |

### Demo as teaching material

| Tutorial | Demo used | Notes |
| --- | --- | --- |
| [Travel from the Earth to the Moon](earth-to-moon.md) | EarthToMoon | The steps on this page use only spheres, so you can try them with the core package only. The demo's ground uses the experimental VirtualGeometry |
| [Fly through Saturn's rings](saturn-rings.md) | SolarSystem | The distant rings can be built with the core package only. The nearby ice rocks are a demo-specific part that uses the experimental VirtualGeometry |
| [Compare the sizes of stars](star-size-comparison.md) | CosmicScale | The steps on this page use only spheres, so you can try them with the core package only |
| [Reproduce a solar eclipse](solar-eclipse.md) | SolarSystem | The eclipse shadow calculation is a demo-specific shader. In the steps, you set the demo's date and time and look at the result |

### Needs experimental features

Experimental features are not officially supported.

| Tutorial | Experimental features used |
| --- | --- |
| [Descend continuously from orbit to the surface](orbit-to-surface.md) | VirtualGeometry, Streaming (Moon demo) |
| [Build planet-scale terrain](planet-scale-terrain.md) | VirtualGeometry |
| [Work with procedural generation](procedural-generation.md) | PcgWfc, VirtualObject (VoidMegastructure demo) |

### Under verification

| Tutorial | Status |
| --- | --- |
| [Work with LOD](lod.md) | So far, reading the implementation shows that LODGroup switching appears to use the unmapped distance. Measurement on a real device is unverified. The experimental VirtualObject is introduced separately |

## Suggested reading order

If you are new, start with the ones that need only the core package.

1. [Work with astronomical distances](astronomical-distances.md): learn how to enter distances.
2. [Make giant and tiny objects coexist](giant-and-tiny.md): learn the logical near and View Scale.
3. [Build a large world](large-world.md): learn the hierarchy rules and the setups to avoid.
4. [Migrate an existing project to Omni](migrate-existing-project.md): try it in your own project.
5. Use the demo-as-teaching-material tutorials to learn how things are built.

## How the categories on this page are decided

The categories follow the verification result of each page. A procedure that needs experimental features is never described as core only. What has not been confirmed is described as not confirmed.

Every page is currently a draft (`draft`). Treat them as drafts until the steps have been checked against the implementation one by one and marked verified. Each example identifies demo captures and diagrams that illustrate the mechanism.

## Related

- [Advanced Guide](../index.md)
- [User Guide](../02_UserGuide/index.md)
- [Developer Guide](../04_DeveloperGuide/index.md)
- [About the demos](../00_Overview/demos.md)
- [Experimental features](../02_UserGuide/experimental-features.md)
