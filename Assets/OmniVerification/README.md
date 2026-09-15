# Omni Verification Fixtures

このディレクトリは、描画・深度・境界条件を分離して確認するための Scene fixture を置く。証拠の種類、実行コマンド、結果の正本は [Docs/Verification.md](../../Docs/Verification.md) を参照する。

## Interaction Stages

`Assets/_Project/Scenes/OmniInteractionStages/` の S00〜S05 は、複合 Galaxy Scene へ進む前に最初に破綻した層を特定する。

| Stage | 分離する層 |
| --- | --- |
| S00 | Standard Primitive の基礎描画。|
| S01 | Logical Near と近傍投影。|
| S02 | 遠距離 Logical／Radial 表示。|
| S03 | 境界合成。|
| S04 | Cached Population。|
| S05 | Galaxy 代表 BRG。|

S06〜S10 は Galaxy の中間段階 Scene であり、システムを積み上げた状態から問題を絞り込む。S08 の診断 subdivision は、必要な層だけを切り出して使用する。

## 描画統合回帰の入口

- `Omni_RenderingRegression.unity`: 旧D01のGUIDを維持したRuntime統合入口。共通Fixture、VFX Graph、ECS→Omni BRGを含む。
- `Omni_EditorSceneView.unity`: Editor Scene View、Selection、Picking、Gizmo用。
- `Omni_Performance.unity`: 同じデータ契約を使う性能計測用。

Case/Preset/Mask/結果形式と現在の保証境界は [Docs/RenderingRegression.md](../../Docs/RenderingRegression.md)、旧資産の保持・削除判断は [RenderingRegressionMigration.md](../../Docs/Plans/RenderingRegressionMigration.md) を参照する。

## Geometry と深度

- D01 は `Omni_RenderingRegression` へGUID維持で移行し、巨大三角形・交差の境界を確認する。
- D02 は視線方向と eye sign を確認する。
- D03 は深度の契約を確認する。
- D04 は床・mesh subdivision を含む地表形状の境界を確認する。

fixture の画像が背景だけになっていないことを先に確認し、内部値、GPU 画像、Picking、実入力を代替証拠として混同しない。
