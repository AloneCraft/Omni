---
id: api.csharp-editor
status: draft
description: The list of public editor types.
translationOf: cca5eff8092bdfb2
---
# C# Editor API

These are the public types available only inside the Unity Editor. Use them from build scripts and from your own editor extensions. The per-category lists are generated from the source code.

For how the scope is decided, see [How to read the API reference](../../index.md).

<!-- BEGIN GENERATED:api-index (generated; do not edit) -->
### Build

| Type | Kind | Description |
| --- | --- | --- |
| [OmniRadialBuildPreparation](./build/omni-radial-build-preparation.md) | Class | The Editor entry point that regenerates and aligns the logarithmic versions of the standard URP Shaders before a Player build that needs them. |

### Settings

| Type | Kind | Description |
| --- | --- | --- |
| [OmniRenderingModeSettings](./settings/omni-rendering-mode-settings.md) | Class | An Editor static class that records in the project the rendering mode (logarithmic or standard) chosen with the Omni Manager switch. |
| [OmniRenderingModeSettings.RenderingMode](./settings/omni-rendering-mode-settings-rendering-mode.md) | Enum | The enum that holds the rendering mode recorded in the project: unset, standard, or logarithmic. |

### Lighting setup

| Type | Kind | Description |
| --- | --- | --- |
| [OmniLightProbeSpaceAuthoring](./lighting/omni-light-probe-space-authoring.md) | Class | An Editor static class that sets up the Light Probe space on a display root in one step. |
| [OmniAdaptiveProbeVolumeSpaceAuthoring](./lighting/omni-adaptive-probe-volume-space-authoring.md) | Class | An Editor static class that sets up the URP APV (Adaptive Probe Volume) worldOffset and the Light Probe space on a display root in one step. |

### Shader conversion

| Type | Kind | Description |
| --- | --- | --- |
| [OmniRadialShaderSubstitutes](./conversion/omni-radial-shader-substitutes.md) | Class | A table (Asset) that registers a URP Shader to use in place of a Shader that Omni cannot convert. |
| [OmniCustomShaderConversionConfirmations](./conversion/omni-custom-shader-conversion-confirmations.md) | Class | A table (Asset) that records custom Shader AI conversions you marked as confirmed, and machine-check detections you approved as false alarms. |
| [OmniRadialGraphWarningAcknowledgements](./conversion/omni-radial-graph-warning-acknowledgements.md) | Class | A table (Asset) that records Shader Graphs with a view-direction warning that you checked and marked as acknowledged. |

### Issue reporting

| Type | Kind | Description |
| --- | --- | --- |
| [OmniIssueReport](./issue-reporting/omni-issue-report.md) | Class | The Editor entry point that gathers a rendering issue report (standard and logarithmic comparison images, environment, anonymous diagnostics) locally. |
<!-- END GENERATED:api-index -->
