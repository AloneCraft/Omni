# Radial 比較表示

## 目的と範囲

比較表示は Scene View において Standard と Radial の見え方を比較するための表示状態である。Game View と Player の描画状態、Scene の保存データ、Selection の有無を変更しない。

操作は [SceneViewRadialOverlay](../Assets/Omni/Documentation/SceneViewRadialOverlay.md)、入力と状態所有は [SceneViewNavigation](SceneViewNavigation.md) を参照する。

## 対象契約

- 比較対象集合は Legacy Renderer、BRG、Terrain を含む各対応描画経路から構成する。
- 表示、Picking、Hide は同じ対象集合と所有者情報を使う。見えている対象だけを別の規則で選択・非表示にしない。
- Standard と Radial の切替は Scene View ごとの状態であり、別の Scene View、Game View、Player へ波及しない。
- 比較中に選択対象が変わっても、比較状態は Selection に依存して再構成しない。

## 確認

比較表示の変更では、Legacy／BRG／Terrain の描画対象、Picking 結果、Hide 対象、Scene View 間の隔離をそれぞれ確認する。GPU 画像だけでなく、実入力と選択結果を含めた証拠を取る。共通手順は [Verification](Verification.md) を参照する。
