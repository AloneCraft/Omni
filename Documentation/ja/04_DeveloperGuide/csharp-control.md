---
id: developer.csharp-control
status: draft
description: "C# から Camera へ RadialCamera を付ける、View Scale と Far を変える、対数描画を実行中に切り替える方法を、公開 API のコード例で示します。"
---
# C# から Omni を制御する

Camera への `RadialCamera` の追加、View Scale の変更、対数描画と標準描画の切り替えは、すべてコードからできます。このページは、そのための公開 API とコード例をまとめます。型ごとの詳しい仕様は、各 API リファレンスのページを見てください。

## Near を動かして、切る位置を確かめる

コードから Near を変える前に、図で Near を動かして、実際に切る位置がどう変わるかを確かめてください。次のコード例で、どの呼び出しがどの値を基準にするかを追えます。

<iframe class="omni-interactive" src="../../Shared/Interactive/view-scale-explorer/index.html" title="Near を動かして、切る位置を確かめる" loading="lazy" height="820"></iframe>

[図を別のタブで開く](../../Shared/Interactive/view-scale-explorer/index.html)

## 要点

- Camera に付けるのは `RadialCamera.GetOrAdd(camera)` です。`AddComponent` を直接呼ぶより、すでに付いていれば再利用してくれる点が安全です。
- View Scale は `SetViewScale` で決めます。内部では、論理 Near を `Camera の Near ÷ M` に書き換えます。
- 実行中の切り替えは `RadialCameraToggle` を使います。`RadialCamera` を無効にすると、対数版の Material は標準描画と同じ見た目で描かれます。

## 前提

- 対象は、対数版へ切り替え済みの Scene です。Material が標準のままだと、`RadialCamera` が有効な間は、Radial に対応しない Material は安全のために描かれません([RadialCameraToggle の説明](../APIReference/CSharp/Runtime/components/radial-camera-toggle.md))。
- 通常は、Omni Manager で対数描画へ切り替えると `RadialCamera` が付きます([標準描画と対数描画を切り替える](../01_QuickStart/switch-to-radial.md))。このページの方法は、スクリプトで Scene を作る場合や、実行中に挙動を変えたい場合に使います。
- 名前空間は `Omni` です。`Logical` の型は `Omni.Logical` にあります。`Omni.Logical.Transform` は Unity の `Transform` と同じ名前なので、`using L = Omni.Logical;` のように別名を付けると読み間違えません。

## Camera へ RadialCamera を付ける

`RadialCamera.GetOrAdd` は、Camera に `RadialCamera` が付いていればそれを返し、無ければ追加して返します。Camera が `null` なら `null` を返します。

```csharp
using Omni;
using UnityEngine;

public sealed class RadialCameraSetup : MonoBehaviour
{
    private void Start()
    {
        Camera camera = Camera.main;
        RadialCamera radial = RadialCamera.GetOrAdd(camera);
        if (radial == null)
        {
            return; // Camera が見つからなかった
        }

        Debug.Log($"論理 Near = {radial.EffectiveNearClip}, 論理 Far = {radial.EffectiveFarClip}");
    }
}
```

Scene 内の `RadialCamera` を探すときは、`RadialCamera.FindAll` か `RadialCamera.FindAny` を使います。`FindObjectsByType<RadialCamera>` は使いません。Omni Manager が Edit Mode で自動で付けた `RadialCamera` は、Unity の `FindObjectsByType` では見つからないためです。この 2 つは Camera を列挙して `RadialCamera` を取るので、見落としません。

```csharp
using System.Collections.Generic;
using Omni;
using UnityEngine;

public static class RadialCameraLister
{
    public static void Print()
    {
        var found = new List<RadialCamera>();
        RadialCamera.FindAll(found); // 呼ぶ前に found を空にしてください(この関数は空にしません)
        foreach (RadialCamera radial in found)
        {
            Debug.Log(radial.name);
        }
    }
}
```

## View Scale を変える

View Scale $M$ は、Camera の Near を論理 Near で割った値です。式は [放射対数写像の定義](../05_TechnicalReference/radial-mapping.md) にあります。コードからは 2 つの入口があります。

| やりたいこと | 使うもの | 説明 |
| --- | --- | --- |
| $M$ を数値で指定する | `RadialCamera.SetViewScale(float)` | 論理 Near を `Camera の Near ÷ M` にします。正で有限でない値を渡すと、等倍($M = 1$)にします |
| $M = 1$ に戻す | `RadialCamera.SetIdentityViewScale()` | `SetViewScale(1f)` と同じです。**写像が恒等になるわけではありません**。原点の近くの傾きは $1/\ln 2$ のままです |
| 論理 Near を直接決める | `RadialCamera.nearClip` | 論理 Near(m)です。`Omni.Logical.ScalarField` なので、`Scalar` を代入できます |
| 現在の $\log_2 M$ を読む | `RadialCamera.EffectiveLog2ViewScale` | 値を実際に実体化せず、`log2(Camera の Near) − log2(論理 Near)` で求めます |

```csharp
using Omni;
using UnityEngine;
using L = Omni.Logical;

public static class ViewScaleExample
{
    public static void Apply(Camera camera)
    {
        RadialCamera radial = RadialCamera.GetOrAdd(camera);
        if (radial == null)
        {
            return;
        }

        // 方法 1: M を数値で指定する(Camera の Near の面が、論理で Near ÷ 10⁸ m を表す)
        radial.SetViewScale(1e8f);
        Debug.Log(radial.EffectiveLog2ViewScale); // 約 26.58

        // 方法 2: 論理 Near を直接決める(1 nm)
        if (L.Scalar.TryParse("1e-9", out L.Scalar nm))
        {
            radial.nearClip = nm;
        }
    }
}
```

`SetViewScale` が使う `Camera の Near` は、いまの `Camera.nearClipPlane` です。Camera の Near を変えたあとに $M$ を保ちたいときは、変えたあとで `SetViewScale` を呼び直してください。

## 論理 Far を変える

`RadialCamera.farClip` は、論理 Far(m)です。ここより遠い物体は描かれません。既定値は `Scalar` の最大値(約 $3.96\times10^{28}$ m)で、実質的に無制限です。Omni Manager が自動で付けたときは、元の Camera の Far が初期値になります。

```csharp
using Omni;
using UnityEngine;
using L = Omni.Logical;

public static class FarClipExample
{
    public static void Limit(RadialCamera radial)
    {
        // 1 天文単位の 1,000 倍より遠い物体は描かない
        if (L.Scalar.TryParse("1.496e14", out L.Scalar far))
        {
            radial.farClip = far;
        }
    }
}
```

## 対数描画を実行中に切り替える

`RadialCameraToggle` は、`RadialCamera` の有効と無効を切り替えて、同じ視点で標準描画と対数描画を見比べるための部品です。Play 中に動きます。

- 同じ GameObject の `RadialCamera` を使います。別の Camera の `RadialCamera` を切り替えたいときは、Inspector の Target に入れます。
- 既定では、画面の左上に切替ボタンを出し、F8 キーでも切り替えます(Input System があるとき)。ボタンの表示、キー、並び順は Inspector の項目で決めます。コードから変える入口はありません。

コードからは、次のメンバーを使います。

```csharp
using Omni;
using UnityEngine;

public sealed class RadialToggleExample : MonoBehaviour
{
    [SerializeField] private RadialCameraToggle m_Toggle;

    private void OnEnable()
    {
        m_Toggle.RadialEnabledChanged += OnChanged;
    }

    private void OnDisable()
    {
        m_Toggle.RadialEnabledChanged -= OnChanged;
    }

    // ボタンやキー入力など、好きな場所から呼べます。切り替えられたら true を返します。
    public void SwitchNow()
    {
        m_Toggle.Toggle();
    }

    private void OnChanged(bool radialEnabled)
    {
        Debug.Log(radialEnabled ? "対数描画" : "標準描画");
    }
}
```

| メンバー | 内容 |
| --- | --- |
| `RadialCameraToggle.Target` | 切り替える `RadialCamera`。見つからなければ `null` |
| `RadialCameraToggle.RadialEnabled` | 対数描画が有効なら `true` |
| `RadialCameraToggle.SetRadialEnabled(bool)` | 状態を指定します。対象があり、指定の状態にできたら `true` を返します |
| `RadialCameraToggle.Toggle()` | 入れ替えます |
| `RadialCameraToggle.RadialEnabledChanged` | 状態が変わったときに、新しい状態を渡して呼ばれるイベント |

`RadialCameraToggle` を使わずに、`RadialCamera.enabled` を直接変えても切り替わります(描画側は、Camera ごとの描画のたびに `enabled` を読みます)。ただし、その場合は `RadialEnabledChanged` が呼ばれません。

Edit Mode では、切替ボタンを作りません。

## 注意

- **Omni が自動で付けた `RadialCamera` は、Scene のファイルに書き出されません。** 対数描画が記録されている間、Omni が Scene を開くたびなどに付け直します。コードで付けた `RadialCamera` は通常のコンポーネントなので、Scene を保存すれば残ります([OmniRenderingModeSettings](../APIReference/CSharp/Editor/settings/omni-rendering-mode-settings.md))。
- **Camera を取り除くと、同じ GameObject の `RadialCamera` も Editor では一緒に消えます。**
- **正投影の Camera と、`RadialCamera` が付いていない Camera は、写像しません。** 描画は標準の見た目になります([放射対数写像の定義](../05_TechnicalReference/radial-mapping.md#写像しない場合))。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| Camera へ付ける・探す | `Assets/Omni/Core/Runtime/RadialCamera.cs` | `GetOrAdd`、`FindAll`、`FindAny` |
| View Scale と Near・Far | `Assets/Omni/Core/Runtime/RadialCamera.cs` | `SetViewScale`、`SetIdentityViewScale`、`nearClip`、`farClip`、`EffectiveLog2ViewScale` |
| 実行中の切り替え | `Assets/Omni/Core/Runtime/CameraToggle/RadialCameraToggle.cs` | `SetRadialEnabled`、`Toggle`、`RadialEnabledChanged`、`Target`、`RadialEnabled` |
| 設定の入れ物 | `Assets/Omni/Core/Runtime/RadialSettings.cs` | `RadialSettings.FromDriver` |

## 関連

- [RadialCamera(API リファレンス)](../APIReference/CSharp/Runtime/components/radial-camera.md)
- [RadialCameraToggle(API リファレンス)](../APIReference/CSharp/Runtime/components/radial-camera-toggle.md)
- [Runtime API の使い方](runtime-api.md)
- [論理座標と描画座標を扱う](logical-and-render-coordinates.md)
- [放射対数写像の定義](../05_TechnicalReference/radial-mapping.md)
