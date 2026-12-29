---
id: support.changelog
status: draft
description: The list of changes in each Omni version.
translationOf: 1b5801a4db7016e8
---
# Changelog

These are the changes in each Omni version. This page is generated from `CHANGELOG.md` in the repository.

For the steps to take when upgrading, see the [Migration guide](../Migration/index.md).

<!-- BEGIN GENERATED:changelog (generated; do not edit) -->
## [0.1.0]

First formal public release. It replaces the 0.1.0 released on GitHub on 2026-10-08 (`com.omni.rendering`).

- Omni Core (`com.alonecraft.omni`): Logical coordinates (fixed-point position, rotation and scale), the Radial (logarithmic) projection for the Scene View, Game View and Player, Scene BRG batching, the shader and material converter, and the Omni Manager.
- Quick Start is available on the Samples tab of the Asset Store Core package. GitHub Releases can also provide it as Omni Samples (`com.alonecraft.omni.samples`).
- The demo download (`.unitypackage`, distributed separately from the Asset Store package under a non-commercial license) adds EarthToMoon, SolarSystem and CosmicScale to an existing project. Before importing it, install Core, the matching Omni Timeline (`com.alonecraft.omni.timeline`) and Omni Experimental (`com.alonecraft.omni.experimental`) packages, and Cinemachine.
- The package declares Unity 6000.7.1f1 as its minimum installation version and depends on URP 17.7, Input System 6.7, VFX Graph, and Unity.Mathematics. Timeline and Cinemachine are optional integrations. The editor Console and Omni Manager warn when the installed Unity and URP combination has no matching formal acceptance record.
- Newer Unity or URP / Shader Graph / VFX Graph versions than the conversion rules were verified for (for example Unity 7.0) are not supported yet. Omni warns about them at editor start (once per version combination), in the Omni Manager notice panel, and before a switch to Radial; when a conversion fails on such a version, the failure detail now says the installed version is newer than the verified range.
- License: Omni is proprietary software under the Omni Commercial License (`LICENSE.md`, included in each package).

### Changes since the GitHub release of 2026-10-08

The earlier GitHub release of 0.1.0 used the package name `com.omni.rendering` and required Unity 6000.6. This version replaces it.

- Omni Core: Textures no longer show blurred dots along triangle edges in Logarithmic Rendering. Previously, objects drawn by Scene BRG or with `OmniNearPatch` could pick a coarse mip level at those edges.
- Omni Core: Terrain detail meshes with "Use GPU Instancing" off and the Vertex Lit render mode are now drawn like standard URP: per-vertex lighting from the main texture only, and no shadow casting. This changes how they look. Turn on "Use GPU Instancing" to keep using the Prefab's Material. Switch the Scene to Logarithmic Rendering again to apply it.
- Omni Core: Omni now stops the shader switch and Player builds when the active bundled shader copies were made for a different Unity or package version, instead of using them silently.
- Omni Core: Converting a custom shader no longer overwrites files that belong to the active bundled shader copies.
- Omni Core: After you edit a custom Shader Graph, Omni now shows that its logarithmic version needs updating and recreates it at the next switch to Logarithmic Rendering. Previously, the old version stayed in use until you deleted it.
- Omni Core: Ambient occlusion with the GTAO method now reconstructs distances correctly in Logarithmic Rendering.
- Omni Core: The `Omni/RadialGlobalLit` shader is no longer included in the package.
- Omni Core: The terrain grass shader no longer has the planet albedo array options (`_PLANET_ALBEDO_ARRAY`).
- Omni Core: The display language of Omni now follows the operating system instead of the Unity Editor. Choose another language in "Language" under "Controls and Display" in the Omni Overlay.
- Omni Core: Long Profiler captures now stop with a message when the Profiler keeps too few frames. Increase Frame Count in Preferences > Analysis > Profiler.
- Omni Core: Scene View flight is now driven entirely by Omni. It follows the `3D Viewport/Fly Mode` shortcut bindings, stops when the window loses focus or Esc is pressed, and moves toward the key pressed last when opposite keys are held.
- Omni Core: A Scene View selection is now revealed only in the Hierarchy window used last, even when that window is locked.
- Omni Core: Shader Graphs saved before Shader Graph 10 (Master Node format) are no longer upgraded automatically. Open the Graph in the Shader Graph window and save it again before converting it.
- Omni Core: VFX Graph effects are now drawn in Logarithmic Rendering with a copy that Omni creates under `Assets/Radial`. The original `.vfx` is not modified, and Scenes keep their references to it. Player builds stop when a VFX in the build has no usable copy. Code that reads `VisualEffect.visualEffectAsset` gets the copy; call `OmniVfxCopyTable.UseCopy` before creating a `VFXEventAttribute` for a VFX instantiated at run time.
- Omni Core: Custom shaders that include HLSL files from another folder under `Assets` now convert correctly for Scene BRG. Previously, the relative include path was not adjusted and the BRG version failed to compile.
- Omni Core: Scene BRG now starts in the Editor when a Scene uses a shader without a `LightMode` tag, such as a stencil-only shader. Previously, one such shader stopped Scene BRG for the whole Scene.
- Omni Core: Converted URP shaders (Lit, Complex Lit, Simple Lit, Unlit and Baked Lit) and converted Lit and Unlit Shader Graphs now write correct object motion vectors with URP 17.7. Previously, effects that read motion vectors, such as Motion Blur and TAA, received wrong values for these objects in Logarithmic Rendering.
- Omni Core: Texture grass and Billboard grass on a Terrain now receive URP Fog in Logarithmic Rendering, no longer disappear from behind when Depth Priming is on, and write an opaque alpha to the camera image.
- Omni Core: Default TextMesh Pro 3D text now switches to Logarithmic Rendering automatically. Omni uses a copy of the text Material with its own logarithmic text shader; the original Material, the font asset and UI text are not modified. Previously, this text could not be converted and stopped Player builds.
- Omni Core: The GUIDs of converted shaders are now computed from the GUID of the original shader. Previously, a project opened without `Assets/Radial` and the `Library` folder (for example, a new clone) got new GUIDs, and Materials saved in Logarithmic Rendering lost their shader. Missing converted shaders are now created again when you switch to Logarithmic Rendering and before a Player build.
- Omni Core: Switching to Logarithmic Rendering now changes only the shader of a Material. Returning to Standard Rendering restores the `.mat` file exactly, unless you edited the Material in between; your edits are kept. Omni no longer stores a record for each Material, so you can return to Standard Rendering after deleting `Assets/Radial` or opening the project on another computer. If you switched a project to Logarithmic Rendering with an earlier version of Omni, switch it to Standard Rendering before you update.
- Omni Core: A project that has already converted URP shaders such as Lit can now switch to the bundled URP shaders. Omni backs up the converted shaders and replaces them. If Materials still use converted shaders from an earlier version of Omni, Omni asks you to switch to Standard Rendering first.
- Omni Core: Custom shaders that compute lighting with a position themselves (for example `UniversalFragmentPBR`, point lights or shadows) are now also rejected when the lighting is in an included file or in one of several Passes. Omni shows the Pass, function and file. Previously, some of these shaders were converted with wrong lighting.
- Omni Core: Stacked cameras that share depth now use the same depth range. Previously, objects in an Overlay camera could be hidden incorrectly when only one of the cameras rendered shadows.
- Omni Core: `ExternalDrawPaths.Register` lets render paths outside the collected Renderers (for example GPU-driven custom draws) join the per-camera preparation without writing their own camera packet.
- Omni Core: Scene BRG now follows changes that scripts and animations make at run time. `Renderer.enabled` and the values of shared Materials are applied while the Renderer stays in batched rendering. A Renderer whose Material, Mesh, Layer or shadow casting changes, or that receives a MaterialPropertyBlock, returns to normal rendering by itself. Previously, these changes did not appear. `Renderer.forceRenderingOff` is still not applied; use `Renderer.enabled`.
- Omni Core: A Renderer that uses a Material created at run time (for example with `Renderer.material`) no longer stops Scene BRG for the whole Player. Only that Renderer uses normal rendering.
- Omni Core: A Renderer with more Materials than its Mesh has Submeshes now draws all of them. It uses normal rendering by itself. Previously, Scene BRG did not draw the extra Materials.
- Omni Core: Scene BRG no longer draws Submeshes that have no Material, which matches normal rendering. Previously, it drew them with the last Material.
- Omni Core: Changing the original Material asset at run time now also changes Renderers with a Logical Transform in normal rendering. Previously, they kept the values from when they were first drawn.
- Omni Core: In the Editor, Scene BRG now prepares the shader keywords that each Material uses before it draws. Previously, normal maps, emission, occlusion or lightmaps could be missing from the first image drawn with a new combination of keywords.
- Omni Core: An out-of-date bake no longer hides objects that should be visible. Previously, static objects moved, resized or reordered after baking could disappear.
- Omni Core: URP Depth of Field, Motion Blur, Lens Flare occlusion and Screen Space Reflection (Opaques Only) now look almost the same as in standard rendering when Logarithmic Rendering is on. Previously, they read the logarithmic depth, so focus distance, blur and reflections were wrong. The Scene View and stacked cameras that share depth are not covered.
- Omni Core: Unity Toon Shader 0.16.1-preview now converts to Logarithmic Rendering, including outlines and the sample mirror. Toon objects no longer disappear when Depth Priming is on, outlines no longer cover the object, and additional lights shade like standard rendering in Forward+.
- Omni Core: Custom shaders based on the older URP Lit pass with a clear coat now write the same per-pixel depth as URP Lit in Logarithmic Rendering. Previously, surfaces that overlap closely could show through each other.
- Omni Core: SpeedTree (`.st9`) trees no longer disappear after switching to Logarithmic Rendering for the first time. Previously, they stayed invisible until the Unity Editor was restarted.
- Omni Core: Opaque objects no longer pick up the directional light color that Unity sets for the sky when Logarithmic Rendering is on. Previously, custom shaders that read `_LightColor0` or `_WorldSpaceLightPos0` could show a different color than in standard rendering.
- Omni Core: Terrain detail meshes with "Use GPU Instancing" on are now drawn one by one in Logarithmic Rendering, so shaders that use the object position (for example grass that shrinks with distance) look like standard URP. Previously, most of this grass could be missing.
- Omni Core: Textures on a Terrain that uses the URP Terrain Lit shader now line up with standard rendering in Logarithmic Rendering. Previously, they could shift slightly inside each terrain triangle.
- Omni Core: Shader Graph terrains no longer cover objects in front of them beyond the Base Map Distance when Logarithmic Rendering is on.
- Omni Core: VFX Graph outputs that use Shader Graph now compute depth per pixel in Logarithmic Rendering, like the other VFX outputs. Previously, particles close to each other could be drawn in the wrong order.
- Omni Core: The shader variant limits of Player builds are higher: 65,536 (was 8,192) for one shader, pass and stage, and 500,000 (was 100,000) for the whole build. Previously, builds with common URP settings could stop.
- Omni Core: In Forward rendering, distant opaque objects no longer disappear when the camera far clip plane is much farther than the shadow distance and Logarithmic Rendering is on.
- Omni Core: In Forward rendering with Logarithmic Rendering, the lights and probes chosen for an object no longer change with the distance between the camera and the world origin.
- Omni Core: Semi-transparent blending in the opaque queue (for example the clipped outlines of Unity Toon Shader) now matches standard rendering where only the sky is behind the object. Omni draws the sky after opaque objects again, as URP does.
- Omni Core: Scene BRG no longer reports a missing `UnityCG.cginc` for converted shaders that also contain a Built-in Render Pipeline version, such as Unity Toon Shader.
<!-- END GENERATED:changelog -->
