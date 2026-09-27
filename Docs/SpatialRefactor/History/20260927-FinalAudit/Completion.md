# 空間責務整理: 現行HEADまでの最終監査

2026-09-27、正本 `D:\Unity\6.6\Omni`、branch `0.1.0`。監査基準HEADは `f1a0aa4dbb63ce7755c3b8fa260f5256bdfdbc42` です。元依頼 `Omni_Refactor_01_Start.txt` は初回を調査・契約整理・基準測定・次の実装タスク作成に限定していました。その後のユーザーの継続・コミット指示に従い、Phase02以降を独立した検証単位で実施しました。本記録は各単位の限定された受入結果を統合して照合するもので、全描画経路の新規総合試験ではありません。

## 元依頼との対応

| 要件 | 現行の証拠と判定 |
| --- | --- |
| 作業規約、環境、Git、既存変更の保護 | Phase01の `validation.json`、`assembly-inventory.json`、`workspace-start.json`、既存working/staged差分。Unity 6000.6.0f1、URP 17.6.0、branch 0.1.0を確認。未所有の `.gitignore` 作業差分とstaged `TestResults/testlog.txt` 削除は各コミットから除外。 |
| A: 定義、実利用者、試験、生成元 | `State.md` 第3〜5節でLogical/Radial、照明・Probe・APV、Lightmap、BakeData/BVH、Shader生成器とmanifestを追跡。独立したAPV Validator型は調査範囲で未発見と記録。 |
| B: 空間と変換契約、同義/異義 | `State.md` 第4〜6節で入力/出力、単位、原点/基底、状態寿命、失敗、CPU/GPU、既存試験を分類。null Root、回転/scale、巨大原点、eye/warp centerを区別。照明位置、Probe、APV、Lightmap、BVHを名前だけで統合していない。 |
| C: 3案の比較 | `State.md` 第7節で既存APIの局所修正を採用し、段階抽出と調停先行の範囲・リスク・再検討条件を記録。新Spatial Coreは作成していない。 |
| D: 変更前基準 | Phase01の `test-summary.json` と `logical128-result.json`。Logical 2,241チェック成功、旧資産checkerの5 overflow/3 rounded-to-zeroは既存失敗、初回Unity/GPUはNOT RUNと分離。Phase02以降は各変更前後の同一fixtureと結果XMLを保存。 |
| E: 次の最小実装単位 | Phase02 `ExecutionTask.md` に変更先、非対象、合格/停止/戻し条件を具体化。実行時 `UpdateClipPlaneOverride` → `RadialProjectionContract.TryCondition` を使う経路で数値契約の逆依存を解消し、`51a2ec1f` にコミット。旧culling行列は診断用であるとPhase04で訂正。 |
| 成果物3点 | `Charter.md` は目的・12規約・互換性・非目標を維持。`State.md` は現行実装・事実・未確認・基準を記録。`NextTask.md` にあった初回の具体的実装指示はPhase02 `ExecutionTask.md` へ履歴保存し、現行 `NextTask.md` は完了・再開条件へ更新。 |

## 実施済みの所有分離

| 単位 | コミット | 保存された受入 |
| --- | --- | --- |
| 投影数値契約 | `51a2ec1f` | 前後各58件、限定GPU各1件、Logical各2,241チェック。 |
| 照明位置契約の境界確認 | `68af02e2` | 最終134/134。Probe/APV/Validatorは別契約として維持。 |
| Phase04の当時の最終照合 | `e4b6d98c` | Phase03時点の4,094対象ファイルと保存証跡を照合。後続単位の受入証拠とは扱わない。 |
| Camera別投影状態 | `35f6277b` | 投影回帰は前後31/31、限定GPUは前後1/1、移動後Far9/9。 |
| SettingsのComponent転写 | `d5ad2e44` | Settings18・anchor2・投影31を前後各51/51。 |
| Logical階層通知のcharacterization | `7ede92b9` | 通知除去の負例を確認し、復元後146/146。 |
| Logical階層通知の所有分離 | `c857a1b5` | 前後154/154、LegacyでDomain Reload無効のPlay各2往復。 |
| proxy分類通知の所有分離 | `f1a0aa4d` | 前後187/187、失敗/skip 0、同じ完全修飾テスト名。最新の`TransformSyncTests.cs`、`Logical/Transform.cs`、`RadialGlobalRenderSystem.cs`のSHA-256は `History/20260927-ProxyClassificationOwnership/verification-summary.json` と一致。 |

各行の件数はその単位で実行したgateの範囲です。件数を合算して製品全体の合格率とはしません。proxy単位のコンパイル証跡では最新Tundra成功が最新C# errorより後で、新規C# errorとwarning signatureは0でした。最終監査ではproductionとテストを変更していないためUnity試験を再実行していません。

## 現行の判断と残る範囲

現在の`OmniLightingSpace`の位置変換2 APIには、調査範囲のAssetsで定義以外の実利用者が見つかりません。Light Probeのdisplay→baked写像、APVの同一基底・単一mappingのoffset、Lightmapのindex/UV/ST、Radial BVHのLogical AABBは入出力と所有寿命が異なります。LogicalからRadialCamera型への分類依存、NearClipMath→RadialSettings、RenderPose内の値とresolverの同居は残りますが、今回さらに移すべき同義計算の重複、再現された不具合、独立した受入需要は確認できません。追加の抽出は`NextTask.md`の再開条件が成立したときに検討します。

初期化前の公開query→変更→query、proxy分類のBRG Play往復、GPU画像、Player/IL2CPP、描画性能は最新通知単位ではNOT RUNです。SH方向、APV GPU/streaming、旧Bake資産の実serializer挙動、generated Unlitの原因も別途未確認です。Phase02の限定GPU成功をこれらへ一般化しません。将来のPoint/Spot Light、Shadow、Forward+、Reflection Probeの実装は元依頼の非目標です。

監査時に確認した`git status`の所有外差分は`.gitignore`作業変更とstaged `TestResults/testlog.txt`削除でした。本監査のState/NextTask/History文書更新だけを別コミットに含めます。Scene、Prefab、Bake、Shader、生成物、Package/ProjectSettings、既存GUIDは本監査で変更していません。
