---
id: api.csharp-editor
status: draft
description: "Editor の公開の型の一覧。"
---
# C# Editor API

Unity Editor の中だけで使える公開の型です。ビルドスクリプトや、自作の Editor 拡張から使います。分類ごとの一覧は、ソースコードから自動で作っています。

範囲の決め方は [API リファレンスの読み方](../../index.md) を見てください。

<!-- BEGIN GENERATED:api-index (自動生成。手で直さない) -->
### ビルド

| 型 | 種類 | 説明 |
| --- | --- | --- |
| [OmniRadialBuildPreparation](./build/omni-radial-build-preparation.md) | クラス |  |

### 設定

| 型 | 種類 | 説明 |
| --- | --- | --- |
| [OmniRenderingModeSettings](./settings/omni-rendering-mode-settings.md) | クラス | Omni Manager の切替で選んだ描画方式（対数／標準）を、プロジェクトに記録する Editor の静的クラスです。 |
| [OmniRenderingModeSettings.RenderingMode](./settings/omni-rendering-mode-settings-rendering-mode.md) | 列挙型 |  |

### 照明の準備

| 型 | 種類 | 説明 |
| --- | --- | --- |
| [OmniLightProbeSpaceAuthoring](./lighting/omni-light-probe-space-authoring.md) | クラス |  |
| [OmniAdaptiveProbeVolumeSpaceAuthoring](./lighting/omni-adaptive-probe-volume-space-authoring.md) | クラス |  |

### シェーダーの変換

| 型 | 種類 | 説明 |
| --- | --- | --- |
| [OmniRadialShaderSubstitutes](./conversion/omni-radial-shader-substitutes.md) | クラス |  |
| [OmniCustomShaderConversionConfirmations](./conversion/omni-custom-shader-conversion-confirmations.md) | クラス |  |
| [OmniRadialGraphWarningAcknowledgements](./conversion/omni-radial-graph-warning-acknowledgements.md) | クラス |  |

### 不具合の報告

| 型 | 種類 | 説明 |
| --- | --- | --- |
| [OmniIssueReport](./issue-reporting/omni-issue-report.md) | クラス |  |
<!-- END GENERATED:api-index -->
