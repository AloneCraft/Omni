---
id: "api.type.Omni.Editor.Manager.OmniRenderingModeSettings.RenderingMode"
generated: true
description: "プロジェクトに記録する描画方式(未設定、標準、対数)を表す列挙型です。"
---
# OmniRenderingModeSettings.RenderingMode

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Editor.Manager.OmniRenderingModeSettings.RenderingMode.md に書く。 -->

| | |
| --- | --- |
| 種類 | 列挙型 |
| 名前空間 | `Omni.Editor.Manager` |
| アセンブリ | `Omni.Manager` |
| ソース | `Assets/Omni/Core/Editor/Manager/OmniRenderingModeSettings.cs` |

```csharp
public enum RenderingMode
```

`RenderingMode` は、Omni Manager の切り替えで選んだ描画方式を、プロジェクトに記録するときの値です。[OmniRenderingModeSettings](./omni-rendering-mode-settings.md) が `ProjectSettings/Omni/RenderingMode.json` に保存します。

対数を記録すると、Scene を開いたとき、Play を始めたとき、Player Build のときに、Camera へ RadialCamera を付け直します。標準は、保存済みの Scene の RadialCamera を自動では外しません。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=editor&amp;type=omni-rendering-mode-settings-rendering-mode" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=editor&type=omni-rendering-mode-settings-rendering-mode)

## 値

| 名前 | 値 | 説明 |
| --- | --- | --- |
| `Unset` |  | 描画方式がまだ記録されていない状態です。何も自動では行いません。 |
| `Standard` |  | 標準(Unity の描画)を選んだことを記録した状態です。保存済みの Scene を壊さないため、RadialCamera は自動では外しません。 |
| `Logarithmic` |  | 対数(Radial)を選んだことを記録した状態です。Scene を開いたとき、Play を始めたとき、Player Build のときに、RadialCamera を自動で付け直します。 |

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
