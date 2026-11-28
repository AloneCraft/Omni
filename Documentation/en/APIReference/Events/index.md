---
id: api.events
status: draft
description: The events of the public API and the members that take callbacks.
translationOf: 5ed69e3539f59a08
---
# Events and callbacks

This lists the events of the public API and the members that take callbacks. The list is generated from the public API definition.

When and on which thread each one is called is described on the page of its type.

<!-- BEGIN GENERATED:api-index (generated; do not edit) -->
| Owner | Member | Kind | Signature |
| --- | --- | --- | --- |
| [RadialCameraToggle](../CSharp/Runtime/components/radial-camera-toggle.md) | [RadialEnabledChanged](../CSharp/Runtime/components/radial-camera-toggle.md#radialenabledchanged) | Event | `public event Action<bool> RadialEnabledChanged` |
| [OmniLightProbeSpace](../CSharp/Runtime/lighting/omni-light-probe-space.md) | [LightProbeSpaceChanged](../CSharp/Runtime/lighting/omni-light-probe-space.md#lightprobespacechanged) | Event | `public static event Action LightProbeSpaceChanged` |
| [ExternalDrawPaths](../CSharp/Runtime/rendering/external-draw-paths.md) | [Register](../CSharp/Runtime/rendering/external-draw-paths.md#register) | Callback | `public static ExternalDrawRegistration Register(in ExternalDrawSettings settings, Action<ExternalDrawContext> draw)` |
| [ExternalDrawPaths](../CSharp/Runtime/rendering/external-draw-paths.md) | [Register](../CSharp/Runtime/rendering/external-draw-paths.md#register) | Callback | `public static IDisposable Register(Func<ExternalDrawRequirements> provider)` |
| [OmniCustomShaderConversionConfirmations](../CSharp/Editor/conversion/omni-custom-shader-conversion-confirmations.md) | [Changed](../CSharp/Editor/conversion/omni-custom-shader-conversion-confirmations.md#changed) | Event | `public static event Action Changed` |
| [OmniRadialGraphWarningAcknowledgements](../CSharp/Editor/conversion/omni-radial-graph-warning-acknowledgements.md) | [Changed](../CSharp/Editor/conversion/omni-radial-graph-warning-acknowledgements.md#changed) | Event | `public static event Action Changed` |
<!-- END GENERATED:api-index -->
