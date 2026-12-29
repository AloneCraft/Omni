---
id: "api.type.Omni.RadialCameraToggle"
generated: true
description: "Play 中や Player で RadialCamera の有効と無効を切り替え、同じ視点で標準描画と対数描画を見比べる Component です。"
---
# RadialCameraToggle

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.RadialCameraToggle.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni` |
| アセンブリ | `Omni.RadialCameraToggle` |
| ソース | `Assets/Omni/Core/Runtime/CameraToggle/RadialCameraToggle.cs` |
| 継承・実装 | `MonoBehaviour` |
| Add Component | `Omni/Radial Camera Toggle` |
| 属性 | `[DisallowMultipleComponent]` |

```csharp
public sealed class RadialCameraToggle : MonoBehaviour
```

`RadialCameraToggle` は、`RadialCamera` を持つ Camera に付けて使います。画面のボタン、キー、API のどれからでも、[RadialCamera](./radial-camera.md) の有効と無効を切り替えます。

- 切り替えるのは `RadialCamera.enabled` だけです。無効のときは、Radial の Material が恒等の写像で描かれ、標準描画と同じ見た目になります。
- 対数描画に切り替えた Scene で使います。`RadialCamera` が有効な間、Radial に対応しない Material を持つ、`Omni.Logical.Transform` の下の Renderer は表示されません。標準の Material のままの Scene では、先に Omni Manager で対数描画に切り替えてください。
- ボタンは Play 中だけ作ります。Edit Mode では作りません。

使い方は [標準描画と対数描画を切り替える](../../../../01_QuickStart/switch-to-radial.md) を見てください。

```csharp
using Omni;
using UnityEngine;

var toggle = Camera.main.GetComponent<RadialCameraToggle>();
toggle.RadialEnabledChanged += enabled => Debug.Log($"Radial: {enabled}");
toggle.SetRadialEnabled(false); // 標準描画にする
```

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=components&amp;type=radial-camera-toggle" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=components&type=radial-camera-toggle)

## Inspector の項目

- **Target** (`m_Target`、`RadialCamera`)  
  切り替える `RadialCamera` です。空なら、同じ GameObject の `RadialCamera` を使います。
- **Show Button** (`m_ShowButton`、`bool`、既定値 `true`)  
  Play 中に、画面の左上に切替のボタンを出すかどうかです。ボタンには「対数レンダリング: ON」または「対数レンダリング: OFF」と出ます。対象が無いときは「RadialCameraが見つかりません」と出て、押せません。
- **Theme** (`m_Theme`、`ThemeStyleSheet`)  
  ボタンの UI Toolkit のテーマ（`ThemeStyleSheet`）です。文字と背景の色は、テーマによらず読める色を指定しています。
- **Sorting Order** (`m_SortingOrder`、`int`、既定値 `1000`)  
  ボタンのパネルの並び順です。値が大きいほど、ほかの UI Toolkit の画面より手前に出ます。
- **Toggle Key** (`m_ToggleKey`、`Key`、既定値 `Key.F8`)  
  押すたびに切り替えるキーです。`None` ならキーを使いません。この項目は、プロジェクトに Input System（`com.unity.inputsystem`）があるときだけあります。

## プロパティ

### Target

```csharp
public RadialCamera Target { get; }
```

切り替える `RadialCamera` です。`m_Target` が空なら、同じ GameObject の `RadialCamera` を探して覚えます。見つからなければ `null` です。

### RadialEnabled

```csharp
public bool RadialEnabled { get; }
```

対象の `RadialCamera` が有効（対数描画）なら `true` です。対象が無いときは `false` です。

## イベント

### RadialEnabledChanged

```csharp
public event Action<bool> RadialEnabledChanged
```

有効と無効が変わったときに、新しい状態（`true` が対数描画）で呼ばれます。状態が変わらない呼び出しでは呼ばれません。

## メソッド

### SetRadialEnabled

```csharp
public bool SetRadialEnabled(bool enabled)
```

`true` で対数描画、`false` で標準描画にします。対象の `RadialCamera` があれば `true` を返し、無ければ何もせずに `false` を返します。

### Toggle

```csharp
public bool Toggle()
```

対数描画と標準描画を入れ替えます。対象の `RadialCamera` が無ければ `false` を返します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
