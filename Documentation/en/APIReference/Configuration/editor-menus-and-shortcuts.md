---
id: api.editor-ui
status: draft
description: A list of the Add Component items, Create menu items, shortcuts, and Scene View Overlays that Omni adds to the Unity Editor. The content matches the attributes in the source.
translationOf: a16ecf7a4c2229cf
---
# Menus and shortcuts

This is a list of the menus, shortcuts, and Overlays that Omni adds to the Unity Editor. Menu paths and shortcut IDs stay in English regardless of the display language of the Editor.

## Key points

- **The Window menu has no user-facing Omni items.** You open the Omni Manager from the Omni Overlay in the Scene View.
- There are 8 shortcuts. Except for `F`, no default keys are assigned.
- Under `Omni` in Add Component, there are 14 parts. Other parts are added by typing the type name in the search field.
- Experimental features add separate items to the `Assets` menu and the `Create` menu ([Experimental feature menus](#experimental-feature-menus)).

## Windows and Overlays

### Omni Overlay

This is an Overlay in the Scene View. Its name is "Omni", and it is shown by default.

If you cannot see the Overlay, turn on "Show Overlays" in the Overlays menu of the Scene View, and show "Omni".

The Omni Overlay has the following fields.

| Field | Details |
| --- | --- |
| Omni Manager | Checking it opens the Omni Manager window (unchecking closes it) |
| Debug | Checks diagnostics such as the drawing range, Near, and the state of the mapping, for each Scene View. Collapsed |
| Controls and Display | Settings for the display language of Omni, flying, approaching, the right-button look-around reference, the grid, and so on. Collapsed |

Choose the display language of Omni in "Language" at the top of "Controls and Display". The default, "Auto", follows the language of the operating system, not the language of the Unity Editor. If the Editor and the operating system use different languages, choose the language here.

The values in "Controls and Display" are saved in `ProjectSettings/OmniEditorSettings.asset` ([Files Omni creates in your project](project-files.md)).

### Omni Verification Overlay

This Overlay appears in the Scene View only while a verification Scene is open. Its name is "Omni Verification". It contains switching between standard and logarithmic rendering, operations specific to the Scene, and the operation that opens the verification list (Hub). It does not appear during Play.

### Solar System Overlay (demo)

This Overlay can be used when the SolarSystem demo is open. Its name is "Solar System", and it opens the celestial catalog. It is not shown at first. Show it from the Overlays menu. It is included only in the demo project.

### Omni Manager

The Omni Manager window is opened by the "Omni Manager" checkbox in the Omni Overlay. It does not appear in the Window menu. The buttons at the top of the window are as follows.

| Button | Details |
| --- | --- |
| Place Observer Camera | Places the Prefab of an observer camera (Radial Observer Rig) in the Scene. If Cinemachine is not installed, a screen appears that asks you to confirm the installation |
| Report Issue | Starts taking a screenshot for reporting a drawing problem |

"Place Observer Camera" can be undone with Undo. If a GameObject is selected, the camera is placed as its child.

## Shortcuts

These are the items that appear in the Shortcuts (Shortcut Manager) under the Edit menu. You can change the keys in the Shortcut Manager. All of them work in the Scene View context.

| ID | Default key | Action |
| --- | --- | --- |
| `Omni/Frame Logical Selection` | F | Frames the selected object in Logical coordinates |
| `Omni/Editing/OrbitLeft` | None | Rotates the viewpoint 15° to the left, keeping the focus point and distance |
| `Omni/Editing/OrbitRight` | None | Likewise, rotates 15° to the right |
| `Omni/Editing/OrbitUp` | None | Likewise, rotates 15° upward |
| `Omni/Editing/OrbitDown` | None | Likewise, rotates 15° downward |
| `Omni/Editing/Closer` | None | Multiplies the distance to the focus point by 5/6. In orthographic projection, multiplies the displayed range by 1/1.2 |
| `Omni/Editing/Further` | None | Multiplies the distance to the focus point by 6/5. In orthographic projection, multiplies the displayed range by 1.2 |
| `Omni/Editing/Restore` | None | Goes back one step to the viewpoint from before focusing |

### When they work

None of the shortcuts work while:

- The Scene View does not have keyboard focus.
- A field where you type text is active.
- A mouse drag is in progress.
- A flying operation is in progress.

`Omni/Frame Logical Selection` is a shortcut in the Scene View context, so it takes priority over the Unity-wide shortcut that uses the same F key.

`Omni/Editing/*` has the following additional conditions.

| ID | Condition |
| --- | --- |
| All | In the logarithmic Scene View of Omni, when the viewpoint is centred on the Scene View itself |
| `OrbitLeft`, `OrbitRight`, `OrbitUp`, `OrbitDown`, `Restore` | Not in 2D mode, and not while rotation is locked |
| `Restore` | When there is a focus history |

The reason `Omni/Editing/*` has no default keys assigned is to give priority to Unity's existing keys. When you assign keys, choose combinations that do not overlap with existing keys.

## Add Component

The following parts appear under `Omni` in Add Component.

| Path | Part | Details | Required |
| --- | --- | --- | --- |
| `Omni/Logical Transform` | [Omni.Logical.Transform](../CSharp/Runtime/components/logical-transform.md) | Holds the Logical coordinates (the source of truth for position, rotation, and scale) | None |
| `Omni/Navigation Bounds` | [NavigationBounds](../CSharp/Runtime/components/navigation-bounds.md) | Attached to objects without a Renderer. Declares the size used as the basis for approaching and flying in the Scene View | None |
| `Omni/Radial Camera Toggle` | [RadialCameraToggle](../CSharp/Runtime/components/radial-camera-toggle.md) | Switches logarithmic drawing on and off with an on-screen button, a key, or the API | None |
| `Omni/Radial Switch Excluded Camera` | [RadialSwitchExcludedCamera](../CSharp/Runtime/components/radial-switch-excluded-camera.md) | Excludes this camera from the targets of switching to logarithmic rendering | None |
| `Omni/Near Patch (Long Triangles)` | [OmniNearPatch](../CSharp/Runtime/components/omni-near-patch.md) | Compensates near the viewpoint for objects with very long triangles. Added automatically when you enter a large scale factor in the Inspector of the Logical Transform | None |
| `Omni/Rendering/Virtual Shadows Dynamic Caster` | [OmniVirtualShadowDynamicCaster](../CSharp/Runtime/lighting/omni-virtual-shadow-dynamic-caster.md) | Tells the virtual shadow map that this object moves | None |
| `Omni/Rendering/Virtual Shadows Scene Switch` | [OmniVirtualShadowsSceneSwitch](../CSharp/Runtime/lighting/omni-virtual-shadows-scene-switch.md) | Uses the virtual shadow map in this Scene | None |
| `Omni/Radial Observer Rig` | [RadialObserverRig](../CSharp/Runtime/observer/radial-observer-rig.md) | A group for observer cameras that view the compressed world from another place | None |
| `Omni/Radial Observer Slot` | [RadialObserverSlot](../CSharp/Runtime/observer/radial-observer-slot.md) | Settings for one observer slot | None |
| `Omni/Radial Observer Orbit` | [RadialObserverOrbit](../CSharp/Runtime/observer/radial-observer-orbit.md) | Moves the Cinemachine virtual camera of an observer slot | Cinemachine 3.0.0 or later, Input System 1.0.0 or later |
| `Omni/Radial Observer Channel Guard` | [RadialObserverChannelGuard](../CSharp/Runtime/observer/radial-observer-channel-guard.md) | Makes the virtual camera of an observer slot be picked up only by the Brain of that slot | Cinemachine 3.0.0 or later, Input System 1.0.0 or later |

The following three are parts of verification Scenes. They are not used in ordinary works.

| Path | Part |
| --- | --- |
| `Omni/Verification/Functions Verification Launcher` | FunctionsVerificationLauncher |
| `Omni/Verification/Verification Motion` | OmniVerificationMotion |
| `Omni/Verification/Verification Scene Controls` | OmniVerificationSceneControls |

`RadialObserverOrbit` and `RadialObserverChannelGuard` are compiled only when both Cinemachine and Input System are installed. If either is missing, they do not appear in the menu.

### Parts that do not appear in the menu

The following parts have no menu item. Add them by typing the type name in the search field of Add Component.

| Part | Category |
| --- | --- |
| [RadialCamera](../CSharp/Runtime/components/radial-camera.md) | Component |
| [RadialIdentityWarp](../CSharp/Runtime/components/radial-identity-warp.md) | Component |
| [RadialRigidAnchor](../CSharp/Runtime/components/radial-rigid-anchor.md) | Component |
| [RadialSceneBatchRendererExclusion](../CSharp/Runtime/components/radial-scene-batch-renderer-exclusion.md) | Component |
| [OmniLightingSpace](../CSharp/Runtime/lighting/omni-lighting-space.md) | Lighting |
| [OmniLightProbeSpace](../CSharp/Runtime/lighting/omni-light-probe-space.md) | Lighting |
| [OmniLightProbeSpaceRequirement](../CSharp/Runtime/lighting/omni-light-probe-space-requirement.md) | Lighting |
| [OmniAdaptiveProbeVolumeSpace](../CSharp/Runtime/lighting/omni-adaptive-probe-volume-space.md) | Lighting |
| [OmniAdaptiveProbeVolumeSpaceRequirement](../CSharp/Runtime/lighting/omni-adaptive-probe-volume-space-requirement.md) | Lighting |
| [BakePlaybackController](../CSharp/Runtime/sequencer/bake-playback-controller.md) | Sequencer |

## Create menu

Under `Omni` in the Create menu of the Project window (Assets > Create), the following assets appear.

| Path | Asset | Default file name |
| --- | --- | --- |
| `Omni/Celestial/Catalog` | [CelestialCatalogAsset](../CSharp/Runtime/celestial/celestial-catalog-asset.md) | `CelestialCatalog` |
| `Omni/Radial Shader Substitutes` | [OmniRadialShaderSubstitutes](../CSharp/Editor/conversion/omni-radial-shader-substitutes.md) | `OmniRadialShaderSubstitutes` |
| `Omni/Custom Shader Conversion Confirmations` | [OmniCustomShaderConversionConfirmations](../CSharp/Editor/conversion/omni-custom-shader-conversion-confirmations.md) | `OmniCustomShaderConversionConfirmations` |
| `Omni/Radial Graph Warning Acknowledgements` | [OmniRadialGraphWarningAcknowledgements](../CSharp/Editor/conversion/omni-radial-graph-warning-acknowledgements.md) | `OmniRadialGraphWarningAcknowledgements` |

- `OmniRadialShaderSubstitutes` is a table that registers URP Shaders to use in place of Shaders that Omni cannot convert.
- The bottom two are tables that record results that a person has checked. The Omni Manager creates them in `Assets/Settings/Omni` automatically when needed. You do not need to create them by hand ([Files Omni creates in your project](project-files.md)).

There are also verification items in Create (`Omni/Comparison Test Axis`, `Omni/Verification/Effect Profile`, `Geometry Profile`, `Shader Profile`, and `VFX Profile`). These are tools for verification Scenes and are not used in ordinary works.

The Moon demo also includes `Omni/Moon/Streaming Settings` (it is only in the demo project).

## Experimental feature menus

**Experimental features are not officially supported.** The names and locations of the menus may change. They appear only when Omni Experimental is installed.

| Path | Details |
| --- | --- |
| `Assets/Create/Omni Experimental/Procedural Tree` | A definition of a procedurally generated tree (ProceduralTreeSpecies) |
| `Assets/Create/Omni Experimental/Procedural Plant` | A definition of a procedurally generated plant (ProceduralPlantSpecies) |
| Under `Assets/Create/Omni Experimental/Procedural Tree Preset/` | Creates a definition with default values for each tree name (spruce, larch, beech, birch, maple) |
| Under `Assets/Create/Omni Experimental/Procedural Plant Preset/` | Creates a definition with default values for each plant name (pasture grass, alpine flowers, ferns) |
| `Assets/Omni Experimental/Procedural Tree/シーンに置く` | Places a tree in the Scene from the selected tree definition |
| `Assets/Omni Experimental/Procedural Tree/ベイク` | Bakes the selected tree definition into a Prefab |
| `Assets/Virtual Geometry Shaderを作成` | Creates a Shader for VirtualGeometry (`.vgshader`) from the selected Shader |
| `PcgWfc/PcgWfc Preview` in Add Component | A part for checking the result of procedural generation (PcgWfc) |

"Place in Scene" and "Bake" can be used only when a tree definition is selected.

## Source basis

| Content | File | Attribute or function |
| --- | --- | --- |
| Overlay | `Assets/Omni/Core/Editor/Overlay/OmniSceneOverlay.cs`, `Assets/Developer/Verification/Core/Editor/OmniVerificationSceneControlsEditor.cs`, `Assets/Omni/Demos/SolarSystem/Editor/SolarCatalogSceneViewHost.cs` | `[Overlay]` |
| Omni Manager checkbox and foldouts | `Assets/Omni/Core/Editor/Overlay/OmniSceneOverlay.cs` | `ManagerToggleName`, `DebugFoldoutName`, `SettingsFoldoutName` |
| Place Observer Camera button | `Assets/Omni/Core/Editor/Manager/OmniManagerWindow.cs`, `Assets/Omni/Core/Editor/OmniRadialObserverMenu.cs` | `DrawTabActions`, `CreateRig` |
| Shortcuts | `Assets/Omni/Core/Editor/SceneViewNavigation/OmniEditingShortcuts.cs`, `Assets/Omni/Core/Editor/Viewport/Logical/SceneViewViewportController.cs` | `[Shortcut]`, `Execute`, `FrameSelectionShortcut` |
| Amount of viewpoint operations | `Assets/Omni/Core/Editor/Viewport/Logical/SceneViewEditingNavigation.cs` | `StepEditingDistance`, `RotateEditingView`, `RestoreEditingView` |
| Add Component | Each part in `Assets/Omni/Core/Runtime` | `[AddComponentMenu]` |
| Parts that need Cinemachine | `Assets/Omni/Core/Runtime/Observer/Cinemachine/Omni.RadialObserver.Cinemachine.asmdef` | `defineConstraints` |
| Create | `Assets/Omni/Core/Converter`, `Assets/Omni/Core/Runtime/Celestial/Runtime/CelestialCatalogAsset.cs`, `Assets/Developer/Verification/Core` | `[CreateAssetMenu]` |
| Experimental feature menus | `Assets/Omni/Experimental/Core/Nature`, `Assets/Omni/Experimental/Core/VirtualGeometry/Editor/Shaders/VirtualGeometryShaderImporter.cs`, `Assets/Omni/Experimental/Core/PcgWfc/Preview/PcgWfcPreview.cs` | `[MenuItem]`, `[CreateAssetMenu]`, `[AddComponentMenu]` |

## Related

- [User Guide: Omni Manager](../../02_UserGuide/omni-manager.md)
- [User Guide: Scene View](../../02_UserGuide/scene-view.md)
- [User Guide: Observer camera](../../02_UserGuide/observer-camera.md)
- [Files Omni creates in your project](project-files.md)
- [Ask AI to convert a Shader](../../04_DeveloperGuide/ai-shader-conversion.md)
