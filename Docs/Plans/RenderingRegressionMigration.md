# 描画統合回帰 移行表

この表は削除判断の正本です。代替 Case の実行成功、参照更新、GUID確認、Player/Editor の受入が揃うまで旧資産を削除しません。

| 旧資産 | 目的 | 代替先 | 現在の判断 |
| --- | --- | --- | --- |
| D01 | 巨大三角形、交差、重なり | DEP-001/002、`Omni_RenderingRegression` | GUID維持で移行済み。旧パスは改名により消滅 |
| D02 | Eye plane、前後符号 | DEP-005 | Scene保持。6.6移植後の実描画受入とEye plane固有条件は未実行 |
| D03 | Depth Priming、Pass整合 | BUF-001、DEP-003 | Scene保持。Depth Priming実行前のため未削除 |
| D04 | 巨大床、分割、R/S分離 | DEP-003/004、SCL-001〜003、P-R* | Scene保持。6.6移植後のS0/S5・Forward/Forward+と分割別輪郭／内部深度は未受入 |
| LogDepthVerification | 交差、境界、回転、重なり選択 | Runtime DEP、Editor ED | Scene保持。Selection/Pickingの実入力代替未完了 |
| Scale | 倍々配置、Detach | SCL、独立 Transform test | Scene保持。Detach固有条件の移行未完了 |
| RadialTransformVerification | Bake/Transform、描画比較 | SCL/ECS、既存 Logical test | Scene保持。Bake固有条件は独立目的 |
| CameraCombinationVerification | 複数Camera/Scene View | CAM/ED | Scene保持。A→B→Aと実入力の受入を継続 |
| S00〜S10 | 層別障害切り分け | 統合回帰とは別 | 保持。複合問題の最初の破綻層を特定する独立目的 |
| Galaxy/Saturn/Earth to Moon/Oasis/Samples | デモ/総合/共有資産 | なし | 保持 |

## 削除 Gate

1. 代替 Case が対象 Scene 固有条件を明記している。
2. Editor と必要な Player/API で代替 Case が実行済みである。
3. 結果 JSON/XML/画像が同じ Run ID に対応する。
4. GUID、文字列、Build Profile、runner、docs 参照を検索し、参照切れがない。
5. Physics、Transform API、Culling、性能、Editor実入力など独立目的が別 Gate に残る。

現時点で削除条件を満たした旧専用 Scene はありません。D01 は削除ではなく GUID を維持した改名です。

## 直近の代替証跡

- Unity `6000.6.0f1` 統合契約: 71 passed / 0 failed
- VFX Graph `17.6.0` 生成: 5/5 Ready
- Generated shader compile error: 0
- Editor D3D12 Smoke: `NotRun`（6.6移植後）
- Windows Standalone D3D12 Smoke: `NotRun`（6.6移植後）
- Chrome WebGPU Smoke／対象VFX Motion: `NotRun`（6.6移植後）
- 実描画受入が揃っていないため、旧Scene削除Gateは開けません。
