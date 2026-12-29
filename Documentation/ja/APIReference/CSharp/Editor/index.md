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
| [OmniRadialBuildPreparation](./build/omni-radial-build-preparation.md) | クラス | 対数が要る Player ビルドの前に、対数版の Shader が揃っているかを確かめ、足りない物を用意する Editor 用の入口です。 |

### 設定

| 型 | 種類 | 説明 |
| --- | --- | --- |
| [OmniRenderingModeSettings](./settings/omni-rendering-mode-settings.md) | クラス | Omni Manager の切替で選んだ描画方式（対数／標準）を、プロジェクトに記録する Editor の静的クラスです。 |
| [OmniRenderingModeSettings.RenderingMode](./settings/omni-rendering-mode-settings-rendering-mode.md) | 列挙型 | プロジェクトに記録する描画方式(未設定、標準、対数)を表す列挙型です。 |

### 照明の準備

| 型 | 種類 | 説明 |
| --- | --- | --- |
| [OmniLightProbeSpaceAuthoring](./lighting/omni-light-probe-space-authoring.md) | クラス | 表示 Root に、Light Probe 空間の設定を一度に構成する Editor 用の静的クラスです。 |
| [OmniAdaptiveProbeVolumeSpaceAuthoring](./lighting/omni-adaptive-probe-volume-space-authoring.md) | クラス | 表示 Root に、URP の APV(Adaptive Probe Volume)の worldOffset と Light Probe 空間の設定を一度に構成する Editor 用の静的クラスです。 |

### シェーダーの変換

| 型 | 種類 | 説明 |
| --- | --- | --- |
| [OmniRadialShaderSubstitutes](./conversion/omni-radial-shader-substitutes.md) | クラス | Omni が変換できない Shader の代わりに使う、URP の Shader を登録する表(Asset)です。 |
| [OmniCustomShaderConversionConfirmations](./conversion/omni-custom-shader-conversion-confirmations.md) | クラス | 自作 Shader の AI 変換の結果を「確認済み」にした記録と、機械判定の検出を「誤り」と承認した記録を持つ表(Asset)です。 |
| [OmniRadialGraphWarningAcknowledgements](./conversion/omni-radial-graph-warning-acknowledgements.md) | クラス | 視線の警告が出る Shader Graph を、あなたが確かめて「確認済み」にした記録を持つ表(Asset)です。 |

### 不具合の報告

| 型 | 種類 | 説明 |
| --- | --- | --- |
| [OmniIssueReport](./issue-reporting/omni-issue-report.md) | クラス | 描画の不具合の報告(標準と対数の比較画像、環境、匿名の診断)を、ローカルでまとめる Editor 用の入口です。 |
<!-- END GENERATED:api-index -->
