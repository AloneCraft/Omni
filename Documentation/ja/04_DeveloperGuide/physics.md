---
id: developer.physics
status: draft
description: "Unity の物理(PhysX)と Logical 座標を一緒に使うときに、実装から分かっていること(Logical Transform と Rigidbody の衝突、安全域の中と外での Collider の扱い)と、まだ確かめていないことを分けて示します。"
---
# 物理演算と連携する

:::caution[検証中です]
このページは、**実装を読んで分かったことだけ**を書いています。物理演算と Logical 座標を組み合わせた実際の動きは、Editor と Player で確かめていません。確かめていない項目は「未検証」と書きます。
:::

Unity の物理(PhysX)は、`float` の座標で動きます。Omni は、位置の正本を Logical 座標で持ちます。この 2 つを一緒に使うときに、何が分かっていて、何が分かっていないかを示します。

## 論理位置から表示用 Transform まで

Collider が参照するのは Unity 側の Transform です。巨大な論理座標に物が見えていても、その場所で同じ精度の衝突が可能とは限りません。安全域の境界を以下で確認してください。

![論理位置から表示用 Transform まで](../../Shared/Diagrams/logical-and-proxy.svg)

## 要点

- **Logical Transform と、非 kinematic の `Rigidbody` を、同じ GameObject に置かないでください。** 両方が Transform の書き手になり、衝突します。Omni はエラーを出します。
- **`CharacterController` も、Logical Transform と同じ GameObject に置けません。**
- 位置が**安全域**(既定で、原点を中心に各軸 ±10,000 m の範囲)の中にある物体は、Unity の標準の Transform と Collider を使います。安全域の外の物体は、Omni が表示用の Proxy へ置き換え、**その物体の Collider を無効にします**。
- Omni は、物理の設定や `Rigidbody` を書き換えません(ソースを検索して確かめました)。
- 正式な「物理との連携」の API は、ありません。

## 前提

- Unity の `Transform` は、Logical Transform から作る**表示用の写し(Proxy)**です。`float` の精度です。物理が読み書きするのは、この写しです。
- 位置の正本は Logical Transform の値です。`float` の物理が、Logical の巨大な位置を正確に扱うことはできません([論理座標と描画座標を扱う](logical-and-render-coordinates.md#float-へ早く変えない))。

## 分かっていること

### Logical Transform と Rigidbody は同じ GameObject に置けない

Logical Transform を足すとき、または有効にするとき、同じ GameObject に次のものがあると、Omni が Console にエラーを出します。

| 同じ GameObject にあるもの | Omni の扱い |
| --- | --- |
| 非 kinematic の `Rigidbody` | エラー。`Rigidbody` を kinematic にするか、Logical Transform を外します |
| `CharacterController` | エラー。Logical Transform を外すか、`CharacterController` を別の GameObject へ移します |
| Cinemachine の `CinemachineBrain` と仮想カメラ | エラー。Cinemachine が動かすカメラには、Logical Transform を付けません |

理由は、1 つの Transform に書き手が 2 人いるからです。物理エンジンも Logical Transform も、Transform の値を書こうとします。

Omni Manager の検査(Validator)も、同じ組み合わせを、重大(Critical)として報告します。自動の修正はありません。

kinematic の `Rigidbody` は、このエラーの対象外です。ただし、kinematic の `Rigidbody` と Logical Transform を同じ GameObject に置いたときに、期待どおりに動くか(誰が Transform を書き、どう同期されるか)は、確かめていません(未検証)。

### 安全域の中と外

Omni は、物体の論理の範囲(AABB)が、安全域(既定は原点を中心に各軸 ±10,000 m)に収まっているかを調べます。

| | 安全域の中 | 安全域の外 |
| --- | --- | --- |
| 描画 | 元の Renderer を使う | 有限の描画用の Proxy に置き換える |
| `Transform` | 標準の Transform(`float`)で表せる | 正本ではない値(精度を落とした値、プレースホルダ)が入る |
| Collider | Unity の標準の経路で使える | Omni が**無効にする**(Proxy が有効な間。戻るときに元の状態へ戻す) |

- 安全域の既定値は、標準の描画の経路で `float` の 1 刻みが 1 mm を保てる上限として定められています(`PhysicalSafety.DefaultLimit` = 10,000 m)。利用者が変える設定欄はありません。
- 安全域の外にある物体の Collider は、Omni が `enabled = false` にします。その物体に対する `Physics.Raycast` などは、当たりません。
- Collider が無効になるのは、Omni が Proxy に置き換えた Renderer が持つ Logical の持ち主(`Omni.Logical.Transform`)の下にある、すべての Collider です。

### 当たり判定を、Omni の選択に使っていない

Omni 自身の Scene View の選択やホバーの判定は、GPU の画素の情報から決めます。Collider や `Physics.Raycast` は、使っていません。したがって、Scene View のクリックの結果と、`Physics.Raycast` の結果は、必ずしも一致しません。

### RadialRigidAnchor は物理とは別のものです

`RadialRigidAnchor` の「Rigid(剛体)」は、**形を保って描く**という意味です。Unity の物理の `Rigidbody` とは、関係がありません。物理の挙動を変えません。

## 確かめていないこと(未検証)

次の項目は、実装の読み取りからは確定できません。実機で確かめるまでは、どうなるかを断定しません。

| 項目 | 状態 |
| --- | --- |
| 安全域の中の通常の `Rigidbody` と `Collider` が、対数描画の有無にかかわらず、標準と同じに動くこと | 未検証。物理は Omni のコードで書き換えられていないので、標準と同じはずですが、確認していません |
| 対数描画のとき、`Physics.Raycast` の当たる位置と、画面の見た目の対応 | 未検証。写像は向きを変えないので、画面の同じ位置を通る光線は同じ向きのはずです(推測)。ただし、当たった距離は写像前の距離で、描かれた奥行き(写像後)とは違います |
| kinematic の `Rigidbody` と Logical Transform の同居 | 未検証 |
| 安全域の外の物体に、物理を使う方法 | 方法は、確認できていません。Collider は無効になります |
| Logical の位置を、`Rigidbody` へ同期する推奨の手順 | 確認できていません |
| 複数のシーンや、`Time.fixedDeltaTime` と Logical の更新の順序 | 未検証 |

## 現時点で安全な使い方

実装から言える範囲で、次の使い方なら、衝突を避けられます。

1. **物理で動かす物体には、Logical Transform を付けない。** 通常の `Transform` と `Rigidbody` のまま、安全域の中で使います。
2. **Logical Transform を付けた物体を物理で動かしたいときは、`Rigidbody` を kinematic にし、位置は Logical Transform から書く。** この組み合わせの挙動は、未検証です。
3. **巨大な距離の当たり判定は、`Physics` に頼らず、Logical の演算で行う。** 距離は `Position3.TryDifference`、`Vector3.TryLength` で求められます([Runtime API の使い方](runtime-api.md#2-つの位置の差を求める))。

```csharp
using UnityEngine;
using L = Omni.Logical;

public static class LogicalProximity
{
    // 2 つの Logical Transform が、指定の距離以内にあるか(Physics を使わない)
    public static bool IsWithin(L.Transform a, L.Transform b, string meters)
    {
        if (!L.Scalar.TryParse(meters, out L.Scalar limit) ||
            !a.TryGetWorld(out L.Position3 pa, out _, out _) ||
            !b.TryGetWorld(out L.Position3 pb, out _, out _) ||
            !L.Position3.TryDifference(pa, pb, out L.Vector3 difference) ||
            !L.Vector3.TryLength(difference, out L.Scalar distance))
        {
            return false;
        }

        return distance <= limit;
    }
}
```

## 注意

- **非 kinematic の `Rigidbody` に、Logical Transform を付けないでください。** Console にエラーが出ます。
- **安全域の外の物体の Collider は、Omni が無効にします。** 物体が戻るときに、元の状態へ戻します。自分のコードで、同じ Collider の `enabled` を切り替えると、戻す値と食い違う場合があります(確かめていません)。
- **Omni の Scene View の選択と、`Physics.Raycast` の結果は、別のものです。**

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| 書き手の衝突のエラー | `Assets/Omni/Core/Runtime/Logical/Transform.cs` | `WarnIfConflictingWriterPresent` |
| Validator の報告 | `Assets/Omni/Core/Editor/Manager/OmniValidator.cs` | 非 kinematic の `Rigidbody`、`CharacterController` の検査 |
| 安全域 | `Assets/Omni/Core/Runtime/Render/Logical/PhysicalSafety.cs` | `DefaultLimit`、`Evaluate`、`PhysicalSafetyResult.IsSafe` |
| Collider の無効化 | `Assets/Omni/Core/Runtime/Render/Logical/RenderProxyRegistry.cs` | `FindOwnedColliders`、`AcquireColliders`、`ReleaseColliders` |
| 選択が Collider を使わないこと | `DevelopmentDocs/OmniUniversalInvariants.md` | Scene View のホバーと選択の項目 |

## 関連

- [Logical Transform](../02_UserGuide/logical-transform.md)
- [Runtime API の使い方](runtime-api.md)
- [論理座標と描画座標を扱う](logical-and-render-coordinates.md)
- [RadialRigidAnchor(API リファレンス)](../APIReference/CSharp/Runtime/components/radial-rigid-anchor.md)
- [制限事項](../02_UserGuide/limitations.md)
