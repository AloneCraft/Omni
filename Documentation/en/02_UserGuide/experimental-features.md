---
id: guide.experimental-features
status: draft
description: Experimental features (VirtualGeometry, Streaming, VirtualObject, PcgWfc, ProceduralTree, Exploration and others) are not officially supported. How to install them, the entry point of each feature, the packages needed, and the limits.
translationOf: cfeabb693852aaf5
---
# Experimental features

**Experimental features are not officially supported.** They are distributed together with Omni itself, but are not included in the official product. We do not promise bug fixes or compatibility across versions. The API and behavior (including namespaces, type names and locations) may change. Some of them may be taken into Omni itself in the future, but not all.

Use this page as a clue for understanding what is happening inside the demos and for trying things in your own project. It is not a guaranteed specification.

## Purpose

The experimental features are mechanisms for showing logarithmic rendering effectively, and demos that use them. Ways of showing things such as drawing universe-sized terrain down to fine detail, showing structures that spread endlessly in the void, and moving tens of thousands of blocks in front of you need mechanisms outside Omni itself. They are distributed together with the demos.

## When to use

- When you want to know the mechanisms of the distributed demos (Moon, EarthToMoon, SolarSystem, CosmicScale and so on).
- When you try large terrain or procedural generation in your own project.
- When you want to handle product features and experimental features separately.

## List

| Feature | What it can do | Packages needed (other than URP and Mathematics) | Demos that use it |
| --- | --- | --- | --- |
| VirtualGeometry | Draws celestial-scale terrain and high-polygon models, with the GPU choosing only the detail the screen needs | Burst, Collections, VFX Graph | Moon, EarthToMoon, SolarSystem, CosmicScale, Earth |
| Streaming | Fetches data such as measured elevations only as needed (a file on Windows, HTTP on Web) | None | Moon, EarthToMoon, SolarSystem |
| VirtualObject | Switches the way of drawing (point, ground, rock and so on) by how many pixels an object covers on screen | VFX Graph | VoidMegastructure |
| PcgWfc | The base of procedural generation that places things from rules. The same version and seed always give the same result | Burst, Collections | VoidMegastructure, VoidDebris |
| VoidMegastructure (demo) | A huge structure in the void that is continuous from a 10 km distant view down to 0.5 m chips | Burst, Collections | The demo itself |
| VoidDebris (demo) | Cuts out a part of the huge structure and flies tens of thousands of blocks in front of you with DOTS | Entities, Unity Physics, Burst, Input System | The demo itself |
| ProceduralTree | Makes trees and grass from numeric assets, and bakes them into Prefabs | None | Earth |
| Exploration | Searching for, selecting and moving to celestial bodies (the celestial catalog screen of SolarSystem) | None | SolarSystem |
| DOTS Radial (research demo) | Tries a path to draw objects drawn with DOTS with logarithmic rendering | Entities, Entities Graphics | The research demo itself |

Streaming is included as part of VirtualGeometry. DOTS Radial is a research demo that explores what lies beyond Omni 0.1 stopping logarithmic rendering for DOTS.

## How to install

The experimental features are distributed as a package separate from Omni itself (`com.alonecraft.omni`): `com.alonecraft.omni.experimental` (display name "Omni Experimental"). Use the same version as Omni itself.

1. Install Omni itself first.
2. In Package Manager, use "Add package from tarball" and choose `Omni.Experimental-<version>.tgz`. Choose the one with the same version as Omni itself.
3. The mechanism parts (VirtualGeometry and so on) are compiled when installed.
4. For the demos, select "Omni Experimental" in Package Manager and import them from the "Samples" tab. They are imported into `Assets/Samples/Omni Experimental/<version>/`.
   - "Void Megastructure and Debris": the VoidMegastructure and VoidDebris Scenes are included.
   - "DOTS Radial Research": the Scenes of the DOTS research demo are included.

The tens of thousands of blocks of VoidDebris, and the DOTS demo, need Entities, Unity Physics and Entities Graphics. In a project that does not have them, that part is not compiled. No error appears; it just does not run. When you use it, add the following in Package Manager.

- `com.unity.entities`
- `com.unity.physics` (for VoidDebris)
- `com.unity.entities.graphics` (for the DOTS demo)

The range that was checked is as follows (Unity `6000.6.8f1`, an empty project, Editor batch run). In every combination (Omni itself only, Omni itself and Experimental, with Samples imported, with Entities and so on added), no compile errors or warnings appeared. The four demo Scenes opened without missing scripts. Playing and drawing were not done in this check. This is a record from a version earlier than the currently supported one (`6000.7.1f1`).

The assemblies (asmdef) of the experimental features are not referenced automatically (`autoReferenced: false`). To use them from your own scripts, add them explicitly to the Assembly Definition References of the asmdef on the using side.

## Entry point of each feature

### VirtualGeometry

It draws by choosing on the GPU, for each small chunk of triangles (a cluster), the detail the screen needs. The default screen error is 2 pixels.

| Entry point | Component to use | Suited for |
| --- | --- | --- |
| An imported model | `VirtualGeometryRenderer` | FBX or OBJ with millions of triangles |
| Terrain made at run time | `PlanarTerrainSource` (flat), `PlanetHeightTerrainSource` (sphere) | The surface of the Moon or a planet, a wide floor |
| A procedurally made Mesh | `VirtualGeometryGeometryRenderer` | Things whose shape is made by code, such as the ground surface of the Earth |

1. In the URP Renderer, add `Virtual Geometry` from "Add Renderer Feature". For the Depth Copy shader, enter `Hidden/Universal Render Pipeline/CopyDepth`.
2. Open the Moon demo (`Assets/Samples/Omni/<version>/Demos/Moon/Moon.unity`) and switch to logarithmic rendering, and the terrain is drawn.

Examples of limits: if there is even one Renderer Feature whose compatibility has not been checked, VirtualGeometry does not draw. An imported model does not support transparency, Skinned Mesh or Deferred. If you exceed the amount that can be drawn in one frame (16 Mi index by default), black holes may open without any warning.

### Streaming

This is the part that fetches data. You decide with a script where to fetch from, in what unit, and where to store it. The Moon, EarthToMoon and SolarSystem demos use it for the elevation of the Moon.

### VirtualObject

Attach `VirtualObjectBehaviour` to a GameObject and make a list of levels in the Inspector. For each level, decide the pixel size at which it goes up and what to draw (a GameObject, VFX or a script). The VoidMegastructure demo uses it.

### PcgWfc

If you attach `PcgWfcPreview` to an empty GameObject, it draws the cells, the placed points and the areas where nothing is placed, in the Scene. What exists now is the mechanism for deciding places and placing things (PCG). The mechanism for filling a grid by rules between neighbors (WFC) does not exist yet.

### VoidMegastructure and VoidDebris (demos)

- If you open `Assets/Samples/Omni Experimental/<version>/Void Megastructure and Debris/VoidMegastructure/VoidMegastructure.unity` and press Play, a structure is built around the origin, and it becomes finer as you approach.
- If you open `Assets/Samples/Omni Experimental/<version>/Void Megastructure and Debris/VoidDebris/VoidDebris.unity` and press Play, a mass of blocks is made. It is not cut out automatically in the Editor. In a Player, every 6 seconds, or on click, it cuts out a sphere in front and flies it.

### ProceduralTree

1. In the Project window, use Create > Omni Experimental > Procedural Tree Preset to make a tree type (spruce, larch, beech, birch, maple). For grass, it is Procedural Plant Preset.
2. When you select the asset, a sample appears in the Inspector. Changing the seed (the source of the random numbers) changes the shape.
3. Place it with "Place in Scene", and with "Bake" write out the Mesh, images, Material and Prefab into `<name>_Baked/` next to the asset.

### Exploration

These are C# components, independent of Unity and of the Scene, that handle searching a list of celestial bodies, selection, history (back and forward) and movement instructions (see everything, approach, descend). The celestial catalog of the SolarSystem demo uses them.

### DOTS Radial (research demo)

- `Assets/Samples/Omni Experimental/<version>/DOTS Radial Research/Dots/DotsRadialResearchBase.unity` lines up the logarithmic variants of 17 kinds of standard URP 3D shaders, using DOTS rendering data.
- `Assets/Samples/Omni Experimental/<version>/DOTS Radial Research/Dots/DotsRadialRouteComparison.unity` compares the same objects drawn with GameObjects and drawn with DOTS.

**Omni 0.1 stops logarithmic rendering of objects drawn with DOTS and Entities Graphics** (it stops before the switch and before a Player build). This demo is for exploring what lies beyond that.

## Settings

The settings of the experimental features differ by feature and may change. They are not listed on this page. The main fields are in `Documentation/ExperimentalFeatures.md`, which is included with Omni itself.

## Result of changing the settings

The result of each setting is not guaranteed.

## Relation to other features

- Handle them as separate features, without mixing them with the features of Omni itself ([Scene BRG](scene-brg.md), [Terrain and vegetation](terrain.md) and so on).
- "Experimental" in the compatibility table is the name for the state of being distributed but not officially supported ([compatibility table](../Support/Compatibility/index.md)).

## Notes

- They are not officially supported. We do not promise to respond to bug reports or to keep compatibility.
- Operation of the DOTS demo in a Player and on Web has not been checked.
- If you use the non-DOTS version of the same logarithmic shader during the same Editor session, the DOTS exhibit turns magenta. Restarting the Editor brings it back.
- In a Web (WebGPU) Player, it has been confirmed that memory inside Unity grows slightly with each camera render (about 0.9 MB/minute at 60 fps; behavior outside Omni).

## Related

- [Limitations](limitations.md)
- [Compatibility table](../Support/Compatibility/index.md)
- [Celestial catalog](celestial-catalog.md)
- [Platform compatibility](platforms.md)
