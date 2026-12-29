---
id: "api.type.Omni.Observer.RadialObserverChannelGuard"
generated: true
description: "観察の枠の Virtual Camera を、その枠の Brain だけが拾うように、Cinemachine の Channel を分けます。"
---
# RadialObserverChannelGuard

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Observer.RadialObserverChannelGuard.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Observer` |
| アセンブリ | `Omni.RadialObserver.Cinemachine` |
| ソース | `Assets/Omni/Core/Runtime/Observer/Cinemachine/RadialObserverChannelGuard.cs` |
| 継承・実装 | `MonoBehaviour` |
| Add Component | `Omni/Radial Observer Channel Guard` |
| 属性 | `[DisallowMultipleComponent]` `[DefaultExecutionOrder(-50)]` |

```csharp
public sealed class RadialObserverChannelGuard : MonoBehaviour
```

観察の枠の Virtual Camera を、その枠の `CinemachineBrain` だけが拾うようにします。`CinemachineBrain` の Channel Mask は既定ですべてのチャンネルを含むので、Scene の別の Brain（ゲームの主カメラなど）が観察の Virtual Camera を拾うと、主カメラが観察の位置へ動いてしまいます。これを防ぐためのコンポーネントです。

有効になったとき、次を行います。

1. 枠の番号に対応する専用のチャンネル（Channel01〜05）を、Virtual Camera の Output Channel に設定します。
2. 枠の Brain の Channel Mask を、そのチャンネルだけにします。
3. その時点で Scene にある他の Brain（無効な GameObject の Brain を除く）の Channel Mask から、そのチャンネルを外します。

無効になったとき、3 で外した Brain にチャンネルを戻します。枠の Brain と Virtual Camera の設定は戻しません。

:::caution
有効になった後に作られた Brain は対象外です。その Brain の Channel Mask から、観察のチャンネルを外してください。
:::

Cinemachine と Input System が無い環境では、コンパイルの対象から外れます。詳しくは [Radial 観察カメラ](../../../../02_UserGuide/observer-camera.md) を見てください。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=observer&amp;type=radial-observer-channel-guard" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=observer&type=radial-observer-channel-guard)

## Inspector の項目

- **Slot** (`m_Slot`、`RadialObserverSlot`)  
  チャンネルを決める枠（[RadialObserverSlot](./radial-observer-slot.md)）です。`m_Slot`、`m_Brain`、`m_VirtualCamera` のどれかが未設定なら、何もしません。
- **Brain** (`m_Brain`、`CinemachineBrain`)  
  この枠の Camera の `CinemachineBrain` です。Channel Mask を枠の専用のチャンネルだけにします。
- **Virtual Camera** (`m_VirtualCamera`、`CinemachineCamera`)  
  この枠の `CinemachineCamera` です。Output Channel を枠の専用のチャンネルにします。

## 静的メソッド

### ChannelForSlot

```csharp
public static OutputChannels ChannelForSlot(int slotIndex)
```

枠の番号に対応する観察の専用のチャンネルを返します。枠 0 が Channel01、枠 4 が Channel05 です。番号は 0〜4 に丸めます。

## メソッド

### Configure

```csharp
public void Configure(RadialObserverSlot slot, CinemachineBrain brain, CinemachineCamera virtualCamera)
```

枠、Brain、Virtual Camera をコードから設定します。Prefab の生成とテスト用です。チャンネルの設定は、次に有効になったときに行います。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
