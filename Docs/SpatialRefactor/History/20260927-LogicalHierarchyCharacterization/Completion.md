# Logical階層通知: characterization検収

2026-09-27、`D:\Unity\6.6\Omni`、branch `0.1.0`。基準コミット `d5ad2e444ab71ab4dea6e480b5e173f064ddb5de`。Unity `6000.6.0f1`、URP `17.6.0`、Input System `1.20.0`。

## 依頼と実施範囲

「コミットして継続して」により、先行Settings転写の所有分離9ファイルを `d5ad2e44` (`Move settings mutation ownership to RadialCamera`) に保存しました。前回検収patchの逆適用checkが成功し、コードが検証後に変わっていないことを確認しています。既存 `.gitignore` の変更とstaged `TestResults/testlog.txt` 削除は含めていません。

継続分は、保留中のLogical階層通知の責務移動に先立つcharacterizationです。新規Runtime APIや通知方式の変更はありません。既存 `SceneViewViewportVetoTests` に3件を追加しました。本単位は検収時点で未コミットです。

## 追加した観測

1. `WarmVeto_AddLogicalAncestor_ReevaluatesBeforeEditorUpdate`: mixed材質のRendererを収集しvetoを確定した後、親にLogicalを追加すると直後のvetoが解除される。Renderer自体は対象一覧に残り、再読取りで収集・材質走査を繰り返さない。
2. `LogicalTarget_InactiveActiveInactive_RefreshesColdAndWarmCollections`: cold cacheを初回収集した後、Logical所有対象の非active→active→非activeが直後の一覧へ反映される。control対象の収集とvetoを維持し、各変更後の再収集は1回に集約される。
3. `HierarchyNotification_InvalidatesGlobalCacheBeforeLifecycleReturns`: Logical通知が配送され、lifecycle呼出しから戻るまでにGlobalのRendererCompatibility/RendererState依存cacheが失効する。通知途中の鮮度はログに残し、受信者の登録順を恒久的な期待値にはしない。

刺激後には `MarkDirty`、`RefreshTargets`、`ClearAll`、Editor update、yieldを入れていません。observerも記録のみで通知内にassertや再収集を行いません。cold cacheと初回購読は別であり、`ClearAll` はGlobalの購読flagを戻しません。

## 実行結果と検出力

| 段階 | 結果 | 意味 |
| --- | --- | --- |
| 追加前veto | 3/3成功 | 既存試験の基準。 |
| 追加後、production変更なし | 6/6成功 | 新規3件が現行実装で成立。 |
| 一時的にNotifyCollectionsChanged末尾のMarkDirtyだけを除去 | 既存3成功、新規3失敗 | 対象の追加収集漏れ、古いveto残存、Global世代失効漏れを検出。意図した負例。 |
| 元のproduction bytesへ復元後veto | 6/6成功 | 同じ実行名で元の成功へ戻る。 |
| 復元後cache coherency | 6/6成功 | 依存領域の分離、通常問い合わせの再走査抑制。追加前にも6/6成功。 |
| 復元後BRG resident | 134/134成功 | 親替え対象だけの更新と無関係枝の非更新を含む既存gate。 |
| 復元後合計 | **146/146成功、失敗0、skip 0** | 限定したCPU/Editor回帰。 |

通知中の観測は `globalCacheCurrentDuring=[True]`、戻り前は失効でした。負例で既存3件だけが成功したことから、追加3件は既存試験が見逃す通知漏れを検出します。これは意図的な通知除去による検出力の証拠であり、製品不具合を発見・修正したという意味ではありません。

BRGの個別メソッドを `run-editmode-tests:<FQN>` へ指定した最初の試行は実行0件でした。この入口は `Omni.Manager.Tests` 限定であり、`Omni.BatchRendering.Runtime.Tests` は対象外です。0件を合格にせず、既存 `run-brg-resident-regression-tests` へ切り替え、結果XMLで階層関連2件を含むことを確認しました。この試行の証跡も `baseline/brg-unrelated` に保持しています。

新規3件は `run-editmode-tests:Omni.Logical.SceneViewViewportVetoTests` のfixture全体指定で実行しています。既存BRG gateには含まれません。今回は自動化側の明示メソッド一覧を変更していません。

## 復元とコンパイル

productionの一時変更は元ファイルをbyte単位で復元しました。開始時4,096対象ファイルのうち4,095がSHA-256一致し、差分はテスト1ファイルだけです。Shader、生成物、Scene、Prefab、Bake、Package/設定、GUIDに変更はありません。既存 `.gitignore` のhashも一致します。

テスト追加、負例、復元はそれぞれ外部編集batchでまとめ、各Refresh/compilationRequest/Tundra完了は1回でした。最新Tundra成功は `Logs/Editor.log` 24,505行。今回のC# errorは0、unique warning 2種類は開始前にも存在し、新規warning signatureは0です。

終了時はTerminalScene単独、dirty=false、playing/compiling/updating=false。acceptance-stateを前後比較し、Scene、Selection、姿勢、Logical raw、Radial/BRG/culling等の記録値は一致しました。Domain Reloadに伴うView Entity IDだけが `56075093054239` → `117647744209749` に変化しています。

## 残る設計判断

現在の `RenderHierarchyChanged` 発火は `InvalidateHierarchyCaches` 内だけ、その呼出しは `NotifyCollectionsChanged` 内だけです。通知先を購読へ移すことによる別種類の発火増加は現行検索ではありません。しかしGlobalの `EnsureTargetsCollected` は購読を保証せず、初期化前のquery→変更→queryは、直接通知を削除するだけでは保証できません。

Globalの購読flagとLogicalのstatic eventはPlay切替で維持される構造ですが、実際の初回購読、Domain Reload無効の往復、二重購読・例外伝播まで今回の試験で証明していません。次に移動を検討するときは、この初期化境界と既存BRG受信者の順序を対象に限定した受入が必要です。productionの通知移動は保留を維持します。

実OS入力、GPU画像比較、Player、IL2CPP、性能測定はNOT RUNです。CPU/Editorの成功をそれらへ一般化しません。

正本証拠は `TestResults/SpatialRefactor/LogicalHierarchyCharacterization-20260927/` の各XML・response・summary、compile/verification summary、Editorログ差分、前後snapshotです。開始source、負例patch、batch結果、再実行用補助scriptはignored `work/SpatialRefactor/LogicalHierarchyCharacterization-20260927/` に保存しています。
