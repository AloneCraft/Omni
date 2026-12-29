---
id: "api.type.Omni.RadialIdentityWarp"
generated: true
description: "同じ GameObject の Renderer または Terrain を、Radial の Shader のまま恒等の写像で描く Component です。"
---
# RadialIdentityWarp

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.RadialIdentityWarp.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Render/RadialIdentityWarp.cs` |
| 継承・実装 | `MonoBehaviour` |
| 属性 | `[ExecuteAlways]` `[DisallowMultipleComponent]` |

```csharp
public sealed class RadialIdentityWarp : MonoBehaviour
```

`RadialIdentityWarp` は、URP の元の Shader、Radial の恒等、Radial の対数を、同じカメラ・同じフレームで並べて比べるための部品です。同じ GameObject の Renderer または Terrain に効きます。設定の項目はありません。

- 恒等の Renderer は、実際の Transform と Unity の Bounds で描きます。Culling は URP と同じ判定です。
- [Scene BRG](../../../../02_UserGuide/scene-brg.md) の対象から外し、Renderer ごとの経路（MaterialPropertyBlock）で描きます。Scene BRG には、Instance ごとに恒等の写像へ切り替える仕組みが無いためです。
- Terrain では、保存しない複製を作らず、Terrain の本来の描画へ恒等の値を渡します。
- 有効と無効を切り替えると、描画の対象を次の更新で選び直します。

写像を変える部品の全体は [Radial の写像と View Scale](../../../../05_TechnicalReference/radial-mapping.md) を見てください。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=components&amp;type=radial-identity-warp" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=components&type=radial-identity-warp)

## 静的メソッド

### IsApplied

```csharp
public static bool IsApplied(Renderer renderer)
```

`renderer` と同じ GameObject に、有効な `RadialIdentityWarp` があれば `true` を返します。GameObject が非アクティブなとき、Component が無効なとき、`renderer` が `null` のときは `false` です。

```csharp
public static bool IsApplied(Terrain terrain)
```

`terrain` と同じ GameObject に、有効な `RadialIdentityWarp` があれば `true` を返します。GameObject が非アクティブなとき、Component が無効なとき、`terrain` が `null` のときは `false` です。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
