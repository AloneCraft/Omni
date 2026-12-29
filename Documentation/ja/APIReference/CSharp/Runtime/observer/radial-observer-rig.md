---
id: "api.type.Omni.Observer.RadialObserverRig"
generated: true
description: "RadialCamera が見ている変形後の世界を、別のカメラ（観察の枠）から外側へ引いて見るための Rig です。"
---
# RadialObserverRig

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Observer.RadialObserverRig.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Observer` |
| アセンブリ | `Omni.RadialObserver` |
| ソース | `Assets/Omni/Core/Runtime/Observer/RadialObserverRig.cs` |
| 継承・実装 | `MonoBehaviour` |
| Add Component | `Omni/Radial Observer Rig` |
| 属性 | `[ExecuteAlways]` `[DisallowMultipleComponent]` `[DefaultExecutionOrder(100)]` |

```csharp
public sealed class RadialObserverRig : MonoBehaviour
```

`RadialCamera` が見ている「変形後の世界」を、別のカメラから外側へ引いて見るための Rig です。観察の枠の Camera を、ソースの `RadialCamera` をワープの中心とする観察者として登録し、Scene View の比較表示と同じ約束で描かせます。対象だけを中心 C の周りへ圧縮し、観察の Camera の視点は物理の位置のままにします。

- 通常は Omni Manager の「観察カメラを置く」で、Prefab ごと置きます(選択中の GameObject があれば、その子に置きます)。構成、操作、守ることは [Radial 観察カメラ](../../../../02_UserGuide/observer-camera.md) を見てください。
- Rig の原点が中心 C に当たる有限の描画の空間です。Rig 自体は動きません。
- カメラまでの距離は、境界球などから求めず、`DistanceInScale` × S の固定の距離です。S は Radial の尺度（`RadialSettings.RadialScale`）で、現在は定数 1 です。
- 既定では Play Mode でだけ動きます。Edit Mode で動かすには `RunInEditMode` をオンにします。

枠の配置は [ObserverLayoutPreset](./observer-layout-preset.md) と [ObserverCorner](./observer-corner.md)、枠ごとの設定は [RadialObserverSlot](./radial-observer-slot.md) を見てください。

[枠の配置を操作する](./observer-layout-preset.md)と、選んだ隅から周回枠と固定枠がどの向きに広がるか確かめられます。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=observer&amp;type=radial-observer-rig" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=observer&type=radial-observer-rig)

## Inspector の項目

- **Source** (`m_Source`、`RadialCamera`)  
  ワープの中心と曲線を借りる `RadialCamera` です。未設定のときは MainCamera の `RadialCamera`、無ければ Scene の中の `RadialCamera` を探します（自動で探すのは 0.5 秒に 1 回です）。見つからないときは Console に警告を出します。ソースが無効なときは、警告と画面の右下の表示で知らせます。どちらの場合も枠を消します。
- **Distance In Scale** (`m_DistanceInScale`、`float`、範囲 5–200、既定値 `40f`)  
  中心 C から観察のカメラまでの距離を、Radial の尺度 S の何倍にするかです（5〜200）。S は現在 1 なので、描画の空間での距離はこの値と同じになります。
- **Layout** (`m_Layout`、`ObserverLayoutPreset`、既定値 `ObserverLayoutPreset.OrbitWipe`)  
  枠の並べ方です。値は [ObserverLayoutPreset](./observer-layout-preset.md) を見てください。
- **Corner** (`m_Corner`、`ObserverCorner`、既定値 `ObserverCorner.BottomRight`)  
  枠を寄せる画面の隅です。値は [ObserverCorner](./observer-corner.md) を見てください。
- **Orbit Wipe Area** (`m_OrbitWipeArea`、`float`、範囲 0.05–1、既定値 `0.3f`)  
  `OrbitWipe` の周回の枠の一辺です。画面の幅・高さに対する比で、0.05〜1 に丸めます。
- **Grid Area** (`m_GridArea`、`float`、範囲 0.1–1、既定値 `0.6f`)  
  `FixedGrid` と `Combined` が占める範囲の一辺です。画面の幅・高さに対する比で、0.05 以上に丸めます。上限は `FixedGrid` で 1、`Combined` で 0.8 です（`Combined` は横幅がこの値の 1.25 倍になるため）。
- **Base Depth** (`m_BaseDepth`、`float`、既定値 `10f`)  
  観察の枠の `Camera.depth` の基準です。各枠の depth は、この値に枠の番号を足した値になります。主カメラの depth より大きくします。
- **Include Unwarped Culling Volume** (`m_IncludeUnwarpedCullingVolume`、`bool`、既定値 `true`)  
  オンにすると、観察のカリングに通常の視錐台も含めます。Scene View の比較表示と同じ設定です。登録の時点で読むので、変更はソースの登録をやり直したときに効きます。
- **Run In Edit Mode** (`m_RunInEditMode`、`bool`)  
  オンにすると、Edit Mode（Play していないとき）でも枠を登録して表示します。オフの Rig は Edit Mode で何も変えません。
- **Focus** (`m_Focus`、`global::UnityEngine.Transform`)  
  すべての枠が共有する注視点の Transform です。Rig の直下の子にします。Rig は毎フレーム、この Transform の `localPosition` を、平滑化しながら中心 C（Rig の原点）へ動かします。未設定のまま動かすと Console にエラーを出します。
- **Slots** (`m_Slots`、`RadialObserverSlot[]`、既定値 `Array.Empty<RadialObserverSlot>()`)  
  観察の枠（[RadialObserverSlot](./radial-observer-slot.md)）の配列です。Rig はこの配列の枠の Camera を登録し、配置し、有効・無効を切り替えます。

## プロパティ

### Focus

```csharp
public global::UnityEngine.Transform Focus { get; }
```

注視点の Transform（`m_Focus`）を返します。

### ActiveSource

```csharp
public RadialCamera ActiveSource { get; }
```

今観察しているソースの `RadialCamera` を返します。見つからない間と、ソースが無効な間は `null` です。

### DistanceInScale

```csharp
public float DistanceInScale { get; set; }
```

中心からカメラまでの距離を、S の何倍にするかを取得・設定します。設定した値は、Inspector の範囲（5〜200）には丸めません。0 以下や有限でない値は、枠を作るときに 40 として扱います。

### RunInEditMode

```csharp
public bool RunInEditMode { get; set; }
```

Edit Mode でも動かすかを取得・設定します。Edit Mode でオフにすると、次の更新で登録を外して枠を消します。

### Layout

```csharp
public ObserverLayoutPreset Layout { get; set; }
```

枠の並べ方を取得・設定します。次の更新から配置に反映します。

### Corner

```csharp
public ObserverCorner Corner { get; set; }
```

枠を寄せる画面の隅を取得・設定します。次の更新から配置に反映します。

## メソッド

### TryGetFrame

```csharp
public bool TryGetFrame(out ObserverFrame frame)
```

直近の更新で求めた枠取りの結果（`ObserverFrame`）を返します。ソースが見つからない、またはソースの Logical の位置を解決できなかったときは `false` を返します。`ObserverFrame` は、注視点 `Focus`（常に原点）、カメラの距離 `FixedDistance`（`DistanceInScale` × S）、近い・遠いクリップを決めるための半径 `BoundingRadius`（距離の 0.4 倍）を持ちます。

### Configure

```csharp
public void Configure(global::UnityEngine.Transform focus, RadialObserverSlot[] slots, RadialCamera source = null)
```

注視点、枠の配列、ソースの `RadialCamera` をコードから設定します。Prefab の生成とテスト用です。`slots` が `null` なら空の配列にします。`source` を省略すると、ソースを自動で探します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
