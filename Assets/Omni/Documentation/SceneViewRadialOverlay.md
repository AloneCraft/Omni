# Scene View Radial Overlay

Scene View の Overlay から、その View の Standard／Radial 比較表示を切り替えられる。

- Overlay を表示している Scene View だけが切替対象になる。
- Standard を選ぶと、その Scene View は通常表示へ戻る。
- 複数の Scene View は互いの選択状態を共有しない。
- Overlay の表示状態と View 固有の状態は、対応する Editor の保存範囲で復元される。

操作中の入力、フォーカス、状態復元は [SceneViewNavigation](../../../Docs/SceneViewNavigation.md)、比較対象と Picking は [RadialComparisonDisplay](../../../Docs/RadialComparisonDisplay.md)、調査・検証は [Verification](../../../Docs/Verification.md) を参照する。
