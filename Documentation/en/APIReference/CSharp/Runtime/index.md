---
id: api.csharp-runtime
status: draft
description: The list of public runtime types.
translationOf: 67ed054f80ae5770
---
# C# Runtime API

These are the public runtime types, usable in a built Player as well. The per-category lists are generated from the source code.

For how the scope is decided, see [How to read the API reference](../../index.md).

<!-- BEGIN GENERATED:api-index (generated; do not edit) -->
### Components

| Type | Kind | Description |
| --- | --- | --- |
| [RadialCamera](./components/radial-camera.md) | Class | A component on a Camera that holds the logical Near and logical Far for Radial (logarithmic) rendering. |
| [RadialSettings](./components/radial-settings.md) | Struct | A struct that holds the Radial (logarithmic) mapping settings and computes the same mapping as the GPU on the CPU. |
| [RadialCameraToggle](./components/radial-camera-toggle.md) | Class | A component that switches a RadialCamera on and off during Play or in a Player, to compare standard and logarithmic rendering from the same viewpoint. |
| [RadialSwitchExcludedCamera](./components/radial-switch-excluded-camera.md) | Class | A marker Component that excludes a Camera from the switch to logarithmic rendering. |
| [Logical Transform](./components/logical-transform.md) | Class | The component that is the source of truth for a pose, holding Logical position, rotation and signed XYZ scale in fixed point. |
| [TransformHierarchy](./components/transform-hierarchy.md) | Class | A static class that checks the hierarchy rule of Logical Transforms. |
| [DetachResult](./components/detach-result.md) | Struct | An immutable value that reports the result of detaching or baking a Logical Transform. |
| [DetachStatus](./components/detach-status.md) | Enum | The categories of the result of detaching or baking a Logical Transform. |
| [NavigationBounds](./components/navigation-bounds.md) | Class | A Component that declares the size Scene View uses for approach and flight on an object without a Renderer. |
| [RadialIdentityWarp](./components/radial-identity-warp.md) | Class | A component that draws the Renderer or Terrain on the same GameObject with the identity mapping while keeping the Radial shader. |
| [RadialRigidAnchor](./components/radial-rigid-anchor.md) | Class | A component that maps only one central point of the Renderer on the same GameObject and draws it with its shape preserved. |
| [RadialSceneBatchRendererExclusion](./components/radial-scene-batch-renderer-exclusion.md) | Class | A marker component that removes its MeshRenderer from Scene BRG's automatic collection and draws it on the normal Radial MeshRenderer path. |
| [OmniNearPatch](./components/omni-near-patch.md) | Class | A Component for near-patch extraction: it cuts out the part of a long triangle near the camera and draws it finely. |

### Lighting

| Type | Kind | Description |
| --- | --- | --- |
| [OmniLightProbeSpace](./lighting/omni-light-probe-space.md) | Class | A component that maps a display root moved for display to the Light Probe space baked near the origin. |
| [OmniLightProbeSpaceRequirement](./lighting/omni-light-probe-space-requirement.md) | Class | A marker component that stores in the scene that a display root needs an explicit mapping to the baked Light Probe space. |
| [OmniAdaptiveProbeVolumeSpace](./lighting/omni-adaptive-probe-volume-space.md) | Class | A component that reflects the translation of a display root in URP's APV worldOffset. |
| [OmniAdaptiveProbeVolumeSpaceRequirement](./lighting/omni-adaptive-probe-volume-space-requirement.md) | Class | A marker component that stores in the scene that a display root needs an explicit mapping to the baked APV space. |
| [OmniLightingSpace](./lighting/omni-lighting-space.md) | Class | A component that converts, from scripts, between huge Logical positions and positions in the finite space used by baked lighting data. |
| [OmniVirtualShadowDynamicCaster](./lighting/omni-virtual-shadow-dynamic-caster.md) | Class | A marker Component that makes Virtual Shadows redraw the shadows of moving or changing objects right away. |
| [OmniVirtualShadowsSceneSwitch](./lighting/omni-virtual-shadows-scene-switch.md) | Class | A marker Component that turns on Virtual Shadows in this Scene even when it is off by default. |

### Observer camera

| Type | Kind | Description |
| --- | --- | --- |
| [RadialObserverRig](./observer/radial-observer-rig.md) | Class | A rig that views the warped world seen by a RadialCamera from outside, through separate cameras (observer slots). |
| [RadialObserverSlot](./observer/radial-observer-slot.md) | Class | Settings for one observer slot: its Camera, layout slot index, kind, angles and field of view. |
| [RadialObserverOrbit](./observer/radial-observer-orbit.md) | Class | Drives the Cinemachine Virtual Camera of one observer slot every frame: distance, angles and clip range. |
| [RadialObserverChannelGuard](./observer/radial-observer-channel-guard.md) | Class | Separates Cinemachine channels so that an observer slot's Virtual Camera is picked up only by that slot's Brain. |
| [ObserverSlotKind](./observer/observer-slot-kind.md) | Enum | Whether an observer slot orbits or keeps a fixed angle. |
| [ObserverLayoutPreset](./observer/observer-layout-preset.md) | Enum | How the observer slots are arranged. |
| [ObserverCorner](./observer/observer-corner.md) | Enum | The screen corner the observer slots are placed against. |

### Logical types

| Type | Kind | Description |
| --- | --- | --- |
| [Scalar](./logical/scalar.md) | Struct | A Q95.96 (192-bit) fixed-point number used for positions, distances and scale. |
| [ScalarField](./logical/scalar-field.md) | Struct | A wrapper that lets Unity serialization save a Scalar. |
| [RotationScalar](./logical/rotation-scalar.md) | Struct | A Q1.126 (128-bit) fixed-point number used for each component of a Quaternion. |
| [Vector3](./logical/vector3.md) | Struct | A vector of three Scalar values, used for differences, directions and scale. |
| [Position3](./logical/position3.md) | Struct | A position in Logical coordinates, kept distinct from difference vectors (Vector3). |
| [Quaternion](./logical/quaternion.md) | Struct | A high-precision quaternion of four RotationScalar values, used for rotations in Logical coordinates. |
| [Matrix3x3](./logical/matrix3x3.md) | Struct | A 3×3 matrix of nine Scalar values, used for bases that combine rotation, scale and shear. |
| [Math](./logical/math.md) | Class | Constants and functions for Scalar: absolute value, rounding to integers, square root, powers and more. |
| [Precision](./logical/precision.md) | Class | Constants that describe the fixed-point formats of Logical coordinates (Q95.96 and Q1.126). |

### Unit types

| Type | Kind | Description |
| --- | --- | --- |
| [Angle](./units/angle.md) | Struct | A wrapping angle that splits one turn into 2⁶⁴ steps (turns in Q0.64). |
| [AngularVelocity](./units/angular-velocity.md) | Struct | An angular velocity in fixed point. Input and output are in rad/s; the stored value is in turns/s. |
| [Duration](./units/duration.md) | Struct | A time in seconds, stored in fixed point with 64 fractional bits. |
| [TimeScale](./units/time-scale.md) | Struct | A time scale factor, stored in fixed point with 96 fractional bits. |
| [UnitInterval](./units/unit-interval.md) | Struct | A ratio from 0 to 1, stored in fixed point with 126 fractional bits. |
| [Mass](./units/mass.md) | Struct | A mass in kg, stored as a decimal coefficient of up to 38 digits and a decimal exponent. |
| [Energy](./units/energy.md) | Struct | An energy in J, stored as a decimal coefficient of up to 38 digits and a decimal exponent. |
| [GravitationalParameter](./units/gravitational-parameter.md) | Struct | A gravitational parameter μ (m³/s²), stored as a decimal coefficient of up to 38 digits and a decimal exponent. |

### Rendering integration

| Type | Kind | Description |
| --- | --- | --- |
| [ExternalDrawPaths](./rendering/external-draw-paths.md) | Class | The public entry point that connects drawing paths outside Omni's Renderer, Terrain and BRG collection (such as custom GPU-driven drawing) to Omni's per-camera preparation. |
| [ExternalDrawRequirements](./rendering/external-draw-requirements.md) | Enum | Flags that say what an external drawing path needs from Omni's per-camera preparation. |
| [RadialViewRegistry](./rendering/radial-view-registry.md) | Class | Exposes the Radial view state (ViewSnapshot) created for each camera render. |
| [ViewSnapshot](./rendering/view-snapshot.md) | Struct | A read-only value holding the Radial view state for one camera render: mapping center, eye position, frustum, near and far, and GPU values. |
| [GpuFrame](./rendering/gpu-frame.md) | Struct | Camera-relative GPU values a shader uses to resolve the mapping and the eye position. |
| [DrawTransform](./rendering/draw-transform.md) | Struct | A temporary display transform of one object, as seen from one Radial camera. |
| [RenderPose](./rendering/render-pose.md) | Struct | An object's world pose for rendering, held in Logical coordinates (position and basis). |
| [RadialGlobalRenderSystem](./rendering/radial-global-render-system.md) | Class | The public entry points that write the values Radial drawing needs into a per-object MaterialPropertyBlock. |
| [OmniMotionBlur](./rendering/omni-motion-blur.md) | Class | Volume settings for motion blur that tells foreground from background. |
| [OmniMotionBlurFeature](./rendering/omni-motion-blur-feature.md) | Class | A Renderer Feature that draws depth-aware motion blur (OmniMotionBlur) in one fullscreen pass before post-processing. |

### Sequencer

| Type | Kind | Description |
| --- | --- | --- |
| [PoseBake](./sequencer/pose-bake.md) | Class | An asset that stores the poses of a fixed sequence as evenly spaced time samples, kept in Logical form. |
| [PoseBakeChannel](./sequencer/pose-bake-channel.md) | Class | The time samples for one target (a camera, the main light, and so on). |
| [PoseBakeChannelKind](./sequencer/pose-bake-channel-kind.md) | Enum | What a single bake channel drives. |
| [PoseBakeSampler](./sequencer/pose-bake-sampler.md) | Class | Functions that compute values at any time from baked samples, staying in Logical form. |
| [PoseBakeRejection](./sequencer/pose-bake-rejection.md) | Enum | The reason baked samples were judged unusable. |
| [BakePlaybackController](./sequencer/bake-playback-controller.md) | Class | A component that collects, in one place for the whole sequence, whether baked data could be used. |
| [PoseBakeTrack](./sequencer/pose-bake-track.md) | Class | A Timeline track that drives an Omni.Logical.Transform with baked Logical poses. |
| [PoseBakeClip](./sequencer/pose-bake-clip.md) | Class | A Timeline clip that says which channel of which PoseBake drives one span of sequence time. |
| [LightBakeTrack](./sequencer/light-bake-track.md) | Class | A Timeline track that drives a Light with baked rotation, intensity and color. |

### Celestial catalog

| Type | Kind | Description |
| --- | --- | --- |
| [CelestialCatalogAsset](./celestial/celestial-catalog-asset.md) | Class | The single source asset for celestial physical constants (diameter, mass, axial tilt, orbital elements). |
| [CelestialBodyAuthoring](./celestial/celestial-body-authoring.md) | Class | The source values for one celestial body, stored in CelestialCatalogAsset. Numbers are kept as decimal strings. |
| [CelestialCatalogRuntime](./celestial/celestial-catalog-runtime.md) | Class | Provides the shared CelestialCatalogAsset in Resources as a validated snapshot. |
| [CelestialCatalogSnapshot](./celestial/celestial-catalog-snapshot.md) | Class | A validated, read-only celestial catalog created from a CelestialCatalogAsset. |
| [CelestialBodySnapshot](./celestial/celestial-body-snapshot.md) | Struct | Validated, immutable catalog values for one celestial body. |
<!-- END GENERATED:api-index -->
