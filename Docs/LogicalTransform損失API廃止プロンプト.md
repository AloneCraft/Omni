# Omni.Logical.Transform 損失API廃止 — 実装プロンプト

## 前提

このプロンプトを実行してよいのは、**`Assets/Scenes/Galaxy/` の実装が完了し、動作確認が済んだ後**だけです。
それより前に実行すると、Galaxy が依存している唯一の呼び出し元を壊します。

実行前に必ず確認してください。

```bash
git log --oneline -5 -- Assets/Scenes/Galaxy/
```

Galaxy が「作業中」ではなく「完了」であることを、直前のコミット履歴やユーザーへの確認で
判断してから着手してください。判断できない場合は実行せず、ユーザーに確認してください。

## 背景

`Assets/Omni/Runtime/Omni.Logical.Transform.cs` には、正本（固定小数点・完全精度）を
`double`/`float32` へ丸めて返す「損失API」が `[Obsolete]` 付きで残っています。
クラス冒頭の doc コメント（L24-30）に明記されている設計判断です。

> 損失APIは `[Obsolete]` を付けたうえで残していますが、これは非推奨のまま維持する
> 意図的な判断です——唯一の残存呼び出し元である `Assets/Scenes/Galaxy/`（作業中の
> 別機能）の移行が済むまでの猶予であり、新規コードはExact系だけを使ってください。

今回はその猶予が終わり、Galaxy 側を Exact 系 API へ移行したうえで、
損失API本体を `Omni.Logical.Transform.cs` から削除するタスクです。

## 対象の5メンバー（すべて `Omni.Logical.Transform.cs`）

| 損失API（削除対象） | 置き換え先（Exact系） | 精度差 |
|---|---|---|
| `double3 LogicalLocalPosition { get; set; }` | `Omni.Logical.Vector3 ExactLocalPosition { get; set; }` | double 53bit 仮数までに丸まる |
| `quaternion LogicalLocalRotation { get; set; }` | `Omni.Logical.Quaternion ExactLocalRotation { get; set; }` | float32 24bit 仮数までに丸まる（正本は約382bit） |
| `double3 LogicalLocalScale { get; set; }` | `Omni.Logical.Vector3 ExactLocalScale { get; set; }` | double 53bit 仮数までに丸まる |
| `bool TryGetWorldLogicalTrs(out double3 worldPosition, out quaternion worldRotation, out double3 worldScale)` | `bool TryGetWorldLogicalExactTrs(out Omni.Logical.Position3 worldPosition, out Omni.Logical.Quaternion worldRotation, out Omni.Logical.Vector3 worldScale)` | 同上（position/scaleはdouble、rotationはfloat32） |
| `bool SetWorldLogical(double3 worldPosition, quaternion worldRotation, double3 worldScale)` | `bool SetWorldLogicalExact(in Omni.Logical.Position3 worldPositionFixed, in Omni.Logical.Quaternion worldRotation, in Omni.Logical.Vector3 worldScaleFixed)` | 入力側の精度が上限になる |

`TryGetWorldLogicalExact`（`out Omni.Logical.Scalar worldScale` 単一値、`MaxAbsolute` で XYZ を1つに畳む）は
**1:1の置き換えではありません**。`TryGetWorldLogicalTrs` の代わりには必ず `TryGetWorldLogicalExactTrs`
（XYZ 個別の `Omni.Logical.Vector3 worldScale`）を使ってください。

## 実行前に必ず再調査すること

Galaxy の実装が変わっている可能性があるため、削除前に必ず現在の呼び出し箇所を洗い出してください。

```bash
grep -rn "\.LogicalLocalPosition\b\|\.LogicalLocalRotation\b\|\.LogicalLocalScale\b\|\.TryGetWorldLogicalTrs(\|\.SetWorldLogical(" --include=*.cs Assets/
```

このプロンプト作成時点（2026-08-26）では、`Assets/Scenes/Galaxy/` 配下の以下6ファイル・
19箇所が該当していました（削除前に必ず再確認すること。ファイル名・行番号は変わっている前提で）。

- `Assets/Scenes/Galaxy/Editor/GalaxyDiagnostics.cs`
- `Assets/Scenes/Galaxy/Editor/GalaxyScaleProbe.cs`
- `Assets/Scenes/Galaxy/Editor/GalaxySceneBuilder.cs`
- `Assets/Scenes/Galaxy/Editor/GalaxyStillCapture.cs`
- `Assets/Scenes/Galaxy/Scripts/GalaxyBodyRegistry.cs`
- `Assets/Scenes/Galaxy/Scripts/GalaxyDirector.cs`

**Galaxy 以外の場所（`Assets/Omni/` 含む）でヒットした場合は、Galaxy 側の作業ではなく
別の新規コードが損失APIへ依存し始めている可能性があります。** その場合は先に該当コードの
作者へ確認するか、同様に Exact 系へ移行してから削除を進めてください。無言で削除しないこと。

## 移行の具体的な変換パターン

### `double3`/`quaternion` の代入 → `Omni.Logical.Vector3`/`Omni.Logical.Quaternion` の代入

**Before**（例: `GalaxyDirector.cs`）:
```csharp
this.m_CameraLogicalTransform.LogicalLocalPosition = cameraPosition; // double3
this.m_CameraLogicalTransform.LogicalLocalRotation =
    quaternion.LookRotationSafe(math.normalize(forwardFloat), math.up());
```

**After**:
```csharp
if (Omni.Logical.Vector3.TryFromDouble3(cameraPosition, out Omni.Logical.Vector3 exactPosition))
{
    this.m_CameraLogicalTransform.ExactLocalPosition = exactPosition;
}

quaternion lookRotation = quaternion.LookRotationSafe(math.normalize(forwardFloat), math.up());
if (Omni.Logical.Quaternion.TryFromQuaternion(lookRotation, out Omni.Logical.Quaternion exactRotation))
{
    this.m_CameraLogicalTransform.ExactLocalRotation = exactRotation;
}
```

`Omni.Logical.Vector3.TryFromDouble3` / `Omni.Logical.Quaternion` の変換ヘルパーの正確なメソッド名は、
実行時点の `Assets/Omni/Runtime/Core/Omni.Logical.Vector3.cs` / `Omni.Logical.Quaternion.cs` を必ず確認してください
（このプロンプト作成後に追加・改名されている可能性があります）。損失APIのセッター内部実装
（`Omni.Logical.Transform.cs` の `LogicalLocalPosition`/`LogicalLocalRotation` の `set` ブロック）が
これまで内部で使っていた変換ロジックそのものが、正しい変換方法の参照実装です
（削除前に読んで、同じ変換をGalaxy側のコードに移してください）。

### `TryGetWorldLogicalTrs` → `TryGetWorldLogicalExactTrs`

**Before**（`GalaxyBodyRegistry.cs`）:
```csharp
if (!body.TryGetWorldLogicalTrs(out worldPosition, out quaternion _, out double3 _))
{
    ...
}
```

**After**:
```csharp
if (!body.TryGetWorldLogicalExactTrs(
        out Omni.Logical.Position3 worldPositionExact, out Omni.Logical.Quaternion _, out Omni.Logical.Vector3 _))
{
    ...
}

double3 worldPosition = new double3(
    worldPositionExact.Value.X.ToDouble(),
    worldPositionExact.Value.Y.ToDouble(),
    worldPositionExact.Value.Z.ToDouble());
```

呼び出し元が最終的に `double3`/`float` 精度で構わない場合（描画・表示用途など）は、
上記のように `TryGetWorldLogicalExactTrs` を呼んでから必要な箇所だけ `.ToDouble()`/`(float)` で
落とせば十分です。**「固定小数点のまま計算できる箇所まで正本の精度を保ち、Unity API境界の
直前でだけ丸める」のが本プロジェクト全体の方針**です（`Omni.Logical.NearClipMath.cs` や
`Omni.Logical.RenderPose.TryGetRelative` など、直近の実装と同じ考え方）。呼び出し元がカメラ相対の
微小差分を扱う場合（Galaxyのカメラ追従等）は、丸めるタイミングを安易に早めないこと。

## 手順

1. `git log --oneline -5 -- Assets/Scenes/Galaxy/` で Galaxy が完了状態であることを確認する。
   未完了なら実行しない。
2. 上記の grep を実行し、現時点の呼び出し箇所を全て洗い出す（このプロンプトのリストを鵜呑みにしない）。
3. 各呼び出し箇所を Exact 系 API へ書き換える。変換ロジックは損失APIのセッター/ゲッター内部実装を
   参照する。
4. `Omni.Logical.Transform.cs` から5メンバー本体（プロパティ・メソッド定義そのもの、`[Obsolete]` 属性ごと）を削除する。
   クラス冒頭 doc コメント（L24-30 付近）の「損失APIは〜猶予」という記述も、実態に合わせて更新するか削除する。
5. `grep -rn "\[Obsolete" --include=*.cs Assets/Omni/Runtime/Omni.Logical.Transform.cs` で
   該当5件が消えたことを確認する。
6. プロジェクト全体をビルド／コンパイルし、エラーが出ないことを確認する
   （Galaxy 側以外に見落としがあれば、ここでコンパイルエラーとして検出される）。
7. 既存の EditMode テストを実行し、回帰がないことを確認する
   （`Tools\Invoke-OmniOpenEditorCommand.ps1 -Command run-editmode-tests`、または
   `-batchmode -runTests -testPlatform editmode -testFilter Omni.Editor.Manager.Tests`）。
8. Galaxy シーンを実際に開く／実行し、カメラ追従・天体配置など、書き換えた箇所の見た目が
   変わっていないことを確認する（可能であれば `GalaxyStillCapture` 等の既存検証ハーネスを使う）。
9. 変更をコミットする。コミットメッセージは「Galaxy を Exact 系 API へ移行し、
   Omni.Logical.Transform の損失API（Obsolete 5件）を削除する」のように、削除理由と対象を明記する。

## 完了条件

- `LogicalLocalPosition` / `LogicalLocalRotation` / `LogicalLocalScale` / `TryGetWorldLogicalTrs` /
  `SetWorldLogical` が `Omni.Logical.Transform.cs` に存在しない。
- リポジトリ全体で `[Obsolete]` な `Omni.Logical.Transform` メンバーへの参照がゼロ
  （コンパイルが通ることで機械的に保証される）。
- 既存の EditMode テストに回帰がない。
- Galaxy シーンの実際の見た目・挙動が移行前と変わっていない。
