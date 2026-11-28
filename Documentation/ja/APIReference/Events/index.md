---
id: api.events
status: draft
description: "公開 API のイベントと、コールバックを受け取るメンバーの一覧。"
---
# イベントとコールバック

公開 API のうち、イベントと、コールバックを受け取るメンバーの一覧です。一覧は、公開 API の定義から自動で作っています。

呼ばれるタイミングとスレッドは、それぞれの型のページに書きます。

<!-- BEGIN GENERATED:api-index (自動生成。手で直さない) -->
| 持ち主 | メンバー | 種類 | シグネチャ |
| --- | --- | --- | --- |
| [RadialCameraToggle](../CSharp/Runtime/components/radial-camera-toggle.md) | [RadialEnabledChanged](../CSharp/Runtime/components/radial-camera-toggle.md#radialenabledchanged) | イベント | `public event Action<bool> RadialEnabledChanged` |
| [OmniLightProbeSpace](../CSharp/Runtime/lighting/omni-light-probe-space.md) | [LightProbeSpaceChanged](../CSharp/Runtime/lighting/omni-light-probe-space.md#lightprobespacechanged) | イベント | `public static event Action LightProbeSpaceChanged` |
| [ExternalDrawPaths](../CSharp/Runtime/rendering/external-draw-paths.md) | [Register](../CSharp/Runtime/rendering/external-draw-paths.md#register) | コールバック | `public static ExternalDrawRegistration Register(in ExternalDrawSettings settings, Action<ExternalDrawContext> draw)` |
| [ExternalDrawPaths](../CSharp/Runtime/rendering/external-draw-paths.md) | [Register](../CSharp/Runtime/rendering/external-draw-paths.md#register) | コールバック | `public static IDisposable Register(Func<ExternalDrawRequirements> provider)` |
| [OmniCustomShaderConversionConfirmations](../CSharp/Editor/conversion/omni-custom-shader-conversion-confirmations.md) | [Changed](../CSharp/Editor/conversion/omni-custom-shader-conversion-confirmations.md#changed) | イベント | `public static event Action Changed` |
| [OmniRadialGraphWarningAcknowledgements](../CSharp/Editor/conversion/omni-radial-graph-warning-acknowledgements.md) | [Changed](../CSharp/Editor/conversion/omni-radial-graph-warning-acknowledgements.md#changed) | イベント | `public static event Action Changed` |
<!-- END GENERATED:api-index -->
