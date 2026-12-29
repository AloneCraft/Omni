---
id: developer.runtime-api
status: draft
description: "Logical Transform をコードから足す方法(Transform.AddTo)、位置の読み書き、Scalar の計算と Try で始まる API の使い方を、公開 API のコード例で示します。"
---
# Runtime API の使い方

Logical 座標を扱う公開 API は、`Omni.Logical` 名前空間にあります。このページは、Logical Transform を足す、位置を読み書きする、`Scalar` で計算する、の 3 つをコード例で示します。型ごとの詳しい仕様は、API リファレンスのページを見てください。

## 要点

- Logical Transform をコードから足すときは、`Omni.Logical.Transform.AddTo(gameObject)` を使います。`AddComponent<Omni.Logical.Transform>()` を直接呼ぶと、Editor が確認の画面を出して止まることがあります。
- 位置・回転・Scale は、`Scalar`・`Position3`・`Quaternion` のまま読み書きします。`float` へ変えるのは、描画や Unity の API へ渡す場面だけにします。
- 範囲を超えるかもしれない演算は、すべて `Try` で始まるメソッドです。結果は `bool` で受け、失敗したときの扱いを決めます。
- `Omni.Logical.Transform` は Unity の `Transform` と同じ名前です。`using L = Omni.Logical;` のように別名を付けます。

<iframe class="omni-interactive" src="../../Shared/Interactive/api-map/index.html?area=runtime" title="コードから位置を扱う流れ" loading="lazy" height="360"></iframe>

図が表示されない場合は、[操作できる図を単独で開きます](../../Shared/Interactive/api-map/index.html?area=runtime)。

## Logical Transform を足す

`Transform.AddTo` は、GameObject に `Omni.Logical.Transform` を足して返します。

- すでに付いていれば、それを返します。
- 親に Logical Transform が無ければ、根から順に足してから、対象に足します。
- 対象が `null` なら、`ArgumentNullException` を投げます。

```csharp
using UnityEngine;
using L = Omni.Logical;

public static class LogicalSetup
{
    public static L.Transform Attach(GameObject target)
    {
        return L.Transform.AddTo(target);
    }
}
```

:::caution[AddComponent を直接呼ばないでください]
親に `Omni.Logical.Transform` が無い GameObject へ、`AddComponent<Omni.Logical.Transform>()` を直接呼ぶと、Editor が「親オブジェクトに LogicalTransform がありません。ルートまでアタッチしますか?」という確認の画面を出します。この画面が出ると、バッチ実行、テスト、自動操作が止まります。コードからは `Transform.AddTo` を使ってください。
:::

Logical Transform の置き方の規則(Logical Transform と通常の Transform を交互に入れ子にしないなど)は、[Logical Transform](../02_UserGuide/logical-transform.md) と [TransformHierarchy](../APIReference/CSharp/Runtime/components/transform-hierarchy.md) を見てください。

`AddTo` は新規作成時に Unity のローカル姿勢を取り込みます。非アクティブな GameObject でも、戻り値に論理位置やスケールを設定できます。初回の有効化やその後の再有効化では、保持した論理値を Unity 側に反映します。

## 位置を読み書きする

位置・回転・Scale の正本は、Logical Transform の値です。Unity の `Transform` は、そこから作る表示用の写し(Proxy)です。

| やりたいこと | 使うもの |
| --- | --- |
| world の位置・回転・Scale を読む | `Transform.TryGetWorld`、`Transform.TryGetWorldTrs` |
| world の位置・回転・Scale を決める | `Transform.SetWorld` |
| world の差分だけ動かす | `Transform.TranslateWorld` |
| ローカルの値を読み書きする | `Transform.LocalPosition`、`LocalRotation`、`LocalScale` |
| Unity の `Transform` を合わせる | `Transform.SyncUnityTransform()` |

コードから値を書き換えても、Unity の `Transform` はすぐには変わりません。見た目や Unity の API(物理、`transform.position` の読み取りなど)へ反映したいときは、`SyncUnityTransform()` を呼びます。

```csharp
using UnityEngine;
using L = Omni.Logical;

public static class PlaceAtOneAstronomicalUnit
{
    public static bool Run(GameObject target)
    {
        L.Transform logical = L.Transform.AddTo(target);

        // 1 天文単位(m)。文字列から作ると、float を経由しません
        if (!L.Scalar.TryParse("149597870700", out L.Scalar au))
        {
            return false;
        }

        var position = new L.Position3(new L.Vector3(au, L.Scalar.Zero, L.Scalar.Zero));
        if (!logical.SetWorld(position, L.Quaternion.Identity, L.Vector3.One))
        {
            return false; // 親の Scale が 0 などで、ローカルの値にできなかった
        }

        logical.SyncUnityTransform(); // Unity の Transform(Proxy)を今の値に合わせる
        return true;
    }
}
```

`SetWorld` は、親を考慮したローカルの値に直して設定します。失敗したとき(回転を正規化できない、親の Scale が 0 で逆変換できない、結果が範囲を超える)は、何も変えずに `false` を返します。

### 巨大な位置を float にせずに動かす

`TranslateWorld` は、world の差分を足します。絶対位置を `float` に落とさずに動かせます。

```csharp
using UnityEngine;
using L = Omni.Logical;

public static class MoveByLogicalDelta
{
    public static bool Step(L.Transform logical)
    {
        // 前へ 1 mm
        if (!L.Scalar.TryParse("0.001", out L.Scalar mm))
        {
            return false;
        }

        var delta = new L.Vector3(L.Scalar.Zero, L.Scalar.Zero, mm);
        if (!logical.TranslateWorld(delta))
        {
            return false;
        }

        logical.SyncUnityTransform();
        return true;
    }
}
```

### 2 つの位置の差を求める

2 つの位置の差は、`Position3.TryDifference(left, right, out Vector3)` で、Logical のまま求めます。`left − right` です。結果が小さければ、`Vector3.TryToFloat3` で `float` へ変えても精度は十分です。

```csharp
using UnityEngine;
using L = Omni.Logical;

public static class DistanceExample
{
    public static bool TryGetDistance(L.Transform a, L.Transform b, out L.Scalar distance)
    {
        distance = L.Scalar.Zero;
        if (!a.TryGetWorld(out L.Position3 pa, out _, out _) ||
            !b.TryGetWorld(out L.Position3 pb, out _, out _))
        {
            return false;
        }

        return L.Position3.TryDifference(pa, pb, out L.Vector3 difference) &&
               L.Vector3.TryLength(difference, out distance);
    }
}
```

## Scalar で計算する

`Scalar` は、Q95.96 の固定小数点数です(192 bit)。範囲は約 ±3.96×10²⁸ m、分解能は $2^{-96}$ m です。

- **演算子は比較(`==`、`<` など)だけです。** 四則演算は `Scalar.TryAdd`、`TrySubtract`、`TryMultiply`、`TryDivide` などの静的メソッドで行います。
- **`Try` で始まるメソッドは、範囲を超えると `false` を返し、`out` の値を `Zero` にします。** 結果を折り返したり、上限へ丸めたりしません。
- **加算と減算は、丸めずに正確です。** 乗算、除算、平方根、文字列や `float`・`double` からの変換は、分解能へ最近接偶数で丸めます。
- 絶対値、`Min`、`Max`、`Clamp`、丸めなどは、`Omni.Logical.Math` にあります。

```csharp
using UnityEngine;
using L = Omni.Logical;

public static class ScalarExample
{
    public static void Run()
    {
        if (!L.Scalar.TryParse("149597870700", out L.Scalar au) || // 1 天文単位(m)
            !L.Scalar.TryParse("1e-9", out L.Scalar nm))             // 1 nm
        {
            return;
        }

        // 1 天文単位に 1 nm を足しても、失われません
        if (L.Scalar.TryAdd(au, nm, out L.Scalar sum) &&
            L.Scalar.TrySubtract(sum, au, out L.Scalar back))
        {
            Debug.Log(back == nm); // True
        }

        // 範囲を超える演算は false を返します
        Debug.Log(L.Scalar.TryAdd(L.Scalar.MaxValue, L.Scalar.One, out _)); // False

        // 割り算は 0 で割れません
        Debug.Log(L.Scalar.TryDivide(au, L.Scalar.Zero, out _)); // False

        // Math の補助
        if (L.Math.TryAbs(nm, out L.Scalar abs))
        {
            Debug.Log(abs == nm); // True
        }
    }
}
```

### float・double との変換

| 変換 | メソッド | 失敗するとき |
| --- | --- | --- |
| `float` → `Scalar` | `Scalar.TryFromFloat` | NaN、無限大、範囲外 |
| `double` → `Scalar` | `Scalar.TryFromDouble` | NaN、無限大、範囲外 |
| 文字列 → `Scalar` | `Scalar.TryParse` | 書式が違う、範囲外 |
| `Scalar` → `float` | `Scalar.TryToFloat` | (範囲は `float` に収まります。有効桁は 2 進 24 桁に丸まります) |
| `Scalar` → `double` | `Scalar.TryToDouble` | (有効桁は 2 進 53 桁に丸まります) |

`float` へ変える前に、変えてよい値かを考えてください。巨大な位置を `float` にすると、小さな差が消えます。差を求めてから変える([論理座標と描画座標を扱う](logical-and-render-coordinates.md#float-へ早く変えない))のが原則です。

### Inspector に出す

`MonoBehaviour` のフィールドに `Scalar` を持たせたいときは、`Omni.Logical.ScalarField` を使います。Unity の保存に対応した入れ物で、`Scalar` との間に暗黙の変換があります。

```csharp
using UnityEngine;
using L = Omni.Logical;

public sealed class OrbitRadius : MonoBehaviour
{
    [SerializeField] private L.ScalarField m_Radius = L.ScalarField.FromString("149597870700");

    public L.Scalar Radius => m_Radius; // 暗黙の変換
}
```

## 注意

- **`Scalar` は構造体で、演算子は比較だけです。** `a + b` とは書けません。コンパイルが通らない場合は、`TryAdd` などへ書き換えます。
- **失敗を無視しないでください。** `Try` の戻り値を見ずに `out` の値を使うと、`Zero` を使うことになります。
- **`Omni.Logical.Transform` の値を書き換えたら、`SyncUnityTransform()` を呼びます。** 呼ばないと、Unity の `Transform` が古いままです。
- **world の値が $10^{18}$ m を超えるなど、`float` で表せないとき、`SyncUnityTransform()` は Unity の `Transform` へ正本ではない値(プレースホルダなど)を書きます。** この状態は `IsPoseNeutralizedForFiniteProxy` と `IsUnityTransformPlaceholder` で確かめられます。
- **非 kinematic の `Rigidbody` や `CharacterController` と同じ GameObject に置かないでください。** 両方が Transform の書き手になり、衝突します([物理演算と連携する](physics.md))。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| 専用の入口と、親を先に足す理由 | `Assets/Omni/Core/Runtime/Logical/Transform.cs` | `AddTo`、`AttachTransformToAncestors` |
| 位置の読み書き | `Assets/Omni/Core/Runtime/Logical/Transform.cs` | `TryGetWorld`、`SetWorld`、`TranslateWorld`、`SyncUnityTransform` |
| 位置と差 | `Assets/Omni/Core/Runtime/Logical/Position3.cs` | `TryDifference`、`TryAdd`、`TryToFloat3` |
| `Scalar` の演算と変換 | `Assets/Omni/Core/Runtime/Logical/Scalar.cs` | `TryAdd`、`TryMultiply`、`TryDivide`、`TryParse`、`TryFromFloat`、`TryToFloat` |
| `Math` の補助 | `Assets/Omni/Core/Runtime/Logical/Math.cs` | `TryAbs`、`Min`、`Max` |
| コードから足すときの規則 | `AGENTS.md` | 「LogicalTransform をコードから足すとき」 |

## 関連

- [Logical Transform(API リファレンス)](../APIReference/CSharp/Runtime/components/logical-transform.md)
- [Scalar(API リファレンス)](../APIReference/CSharp/Runtime/logical/scalar.md)
- [Position3](../APIReference/CSharp/Runtime/logical/position3.md)、[Vector3](../APIReference/CSharp/Runtime/logical/vector3.md)、[Math](../APIReference/CSharp/Runtime/logical/math.md)
- [Logical Transform](../02_UserGuide/logical-transform.md)
- [論理座標と描画座標を扱う](logical-and-render-coordinates.md)
- [C# から Omni を制御する](csharp-control.md)
