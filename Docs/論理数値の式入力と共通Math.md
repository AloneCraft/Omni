# 論理数値の式入力と共通 Math

## 目的

UI で入力する論理数値を、`Logical` 型の精度と単位の規約を壊さずに評価する。位置・姿勢の正本性は [OmniUniversalInvariants](OmniUniversalInvariants.md) を参照する。

## 入力契約

- `ScalarField` の Inspector 欄（`ScalarFieldDrawer`）は、定数または対応する算術式を受け取り（`ScalarExpression`）、評価結果を `Scalar` へ変換する。型、単位、精度が確定できない式は値を部分適用しない。失敗したら欄にエラーを表示し、既存の有効値を保持する。
- Logical Transform の Position／Scale 欄（`TransformEditor`）は、10 進または科学表記の数値だけを受け付ける（`Scalar.TryParse`）。式は受け付けない。解析できない入力はエラーを表示せずに無視し、既存の有効値を保持する。Rotation は Unity 標準の float の欄である。
- 解析・評価で得た有限な表示値を、元の `Scalar`、位置、回転の raw 値として保存し直さない。

## 共通 Math

- 数値計算は `Logical` の `Scalar` と座標・姿勢型を優先する。Unity の `float`／`Vector3` は表示、入力境界、GPU 境界の有限値として扱う。
- 演算の定義域、ゼロ除算、非有限値、単位をまたぐ変換は、呼出し側で暗黙に補正しない。評価器の失敗結果を明示的に扱う。
- UI 固有の表記変換と、Logical の数学演算を同じ責務に混在させない。

## 確認

構文、変換、失敗時の既存値保持、Logical 精度を対象とするテストを実行する。テスト実行と実UI確認は別の証拠であるため、UI 回帰は実入力経路で確認する。[Verification](Verification.md) を参照する。
