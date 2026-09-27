# Logical階層通知: 所有分離の検収

2026-09-27、`D:\Unity\6.6\Omni`、branch `0.1.0`。基準コミット `7ede92b992f5b7736953332f97558a88f8847ba4`。Unity `6000.6.0f1`、URP `17.6.0`、Input System `1.20.0`。本単位は検収時点で未コミットです。

## 依頼と変更

「コミットして続けて」により、先行characterizationの5ファイルを `7ede92b9` (`Characterize logical hierarchy cache invalidation`) に保存しました。既存の `.gitignore` の変更とstaged `TestResults/testlog.txt` 削除は含めていません。

継続分では、Logicalの `NotifyCollectionsChanged` 末尾にあったGlobal直接呼出しをinternal `CollectionsChanged` eventへ置き換え、Globalの `EnsureSubscribed` から `MarkDirty` を購読しました。公開 `EnsureTargetsCollected` の先頭にも購読確認を加えています。枝の `RenderHierarchyChanged` が正常終了してから一覧失効を行い、枝通知中の例外では後段へ進まない順序を維持しました。

未初期化GlobalをLogical変更だけで起動する直接経路はなくなり、Global側の初期化/queryで購読と初期失効を行います。全callbackの起動時刻が同じという保証ではありません。proxy分類変化の直接 `MarkDirty` とRadialCamera型依存は残ります。現在の境界は [LogicalHierarchyOwnership.md](../../LogicalHierarchyOwnership.md) に記録しています。

## 先に追加した検証と前後比較

production変更前に、既存veto fixtureへ同期例外契約を1件、新規lifetime fixtureへ実Play往復を1件追加しました。前後とも同じ完全修飾テスト名を実行し、最新XMLの日時、応答、件数、失敗・skipを照合しています。candidateは一時診断コードの除去・再コンパイル後に実行しました。

| gate | 移動前 | 移動後 | 確認した範囲 |
| --- | --- | --- | --- |
| viewport-veto | 7/7 | 7/7 | cold/warm一覧、同期veto失効、例外時の後段非実行。 |
| lifetime | 1/1 | 1/1 | LegacyでDomain Reload無効の実Playを2往復。 |
| cache-coherency | 6/6 | 6/6 | 依存領域の分離、世代失効、再走査抑制。 |
| transform-sync | 6/6 | 6/6 | LogicalとUnity proxy同期の既存回帰。 |
| brg-resident | 134/134 | 134/134 | 親替え対象と無関係枝の分離を含む既存BRG/Probe/APV gate。 |
| 合計 | **154/154** | **154/154** | 両方とも失敗0・skip 0。 |

lifetimeは各往復で親にLogical追加→非active→activeの3変更を実行しました。前後とも6変更すべてで、枝通知1回、veto失効1回、RendererCompatibility/RendererState各generation +1を確認しました。各刺激から観測まで明示dirty、Editor update、yieldを挟んでいません。PlayのEnter/ExitはUTFの正規yieldで行い、Destroy完了だけは通常のフレーム境界を待ちます。

例外ケースはreflectionで通知入口を呼び、枝購読者の元の例外と、Global cacheがまだ失効していないことを確認します。Unity lifecycle全体の例外処理ではなく、低レベルの同期順序の検証です。

## 初回登録の観測と未確認の境界

一時 `InitializeOnLoad` 診断はGlobalのprivate flagを読み取るだけで、書換えません。前後の異なるassembly MVIDで、実際の `s_Subscribed=false` → 公開 `MarkDirty` → `true` を観測しました。前はUTC `07:47:26`、後は `07:54:52` のJSONです。既に購読済みなら成功としない診断でした。

この診断は対象収集を呼んでおらず、初期化前の公開query→変更→queryの実行証拠ではありません。`EnsureTargetsCollected` 先頭の購読保証、flag/eventの寿命、再入順はコードと独立レビューで確認しました。一時診断source/metaはAssetsから除去し、再現用のテキストだけをignored workへ保存しました。

## 失敗したfixture準備と切り分け

初回のlifetime試行はbackendをBRGのままにし、transient Materialを使用していました。最初のPlayで3つの同期変更は成功しましたが、通常フレーム境界のBRG Play準備が `Scene Material is not a persistent asset: Omni/RadialGlobalLit` で拒否し、往復全体は1件失敗でした。製品のAuthoring Material対応付けガードが働いたもので、階層通知のassert失敗とは区別します。

fixtureをLegacyに明示限定し、元backendをfinallyで復元するよう修正しました。製品ガードやログ期待値は緩めていません。失敗試行は `baseline/lifetime-brg-preparation-attempt` に結果XMLごと保存し、上表の成功集計から除外しています。BRGのPlay往復を受入済みにはしません。

## 差分・復元・コンパイル

開始時4,096対象ファイル中、4,093のSHA-256が一致しました。変更はproduction2ファイルと既存テスト1ファイルで、新規lifetimeテストとそのmetaを別途記録しています。Shader、生成物、Scene、Prefab、Bake、Package、既存GUIDに変更はありません。試験所有APV anchorも終了時には残っていません。

EditorSettingsは開始前と終了後でSHA-256 `14893BD53FC4F8955A8056FA9F8C1A111B53A2900D2EEB0C5B761D6C7328488D` が一致。TerminalScene単独、dirty=false、playing/compiling/updating=falseへ戻っています。acceptance-stateはScene View Entity ID (`117647744209749` → `544258255787023`) 以外が全項目一致し、Selection、姿勢、Logical raw、Radial/BRG/culling等を復元しました。既存 `.gitignore` とstaged削除も維持しました。

最終の診断除去batchはRefresh/compilationRequest/Tundra完了が各1回。最新Tundra成功は実Editorの `Logs/Editor.log` 32,653行、今回C# errorは0、warning signatureは6種類すべて開始前にも存在し、新規signatureは0でした。`isCompiling=false` だけを成功根拠にしていません。

実OS入力、GPU画像比較、BRG backendのPlay往復、Player、IL2CPP、性能測定はNOT RUNです。今回のCPU/EditorとLegacy寿命試験から一般化しません。

## 証跡

正本は `TestResults/SpatialRefactor/LogicalHierarchyOwnership-20260927/` のbaseline/candidate各5 gate、失敗試行1件、cold JSON、compile/verification summary、Editorログ差分、前後snapshotです。計11個のXMLを保存しています。開始source、外部編集batch結果、診断sourceのテキスト、gate/verification scriptは `work/SpatialRefactor/LogicalHierarchyOwnership-20260927/` に保存しました。

通常契約とState/NextTaskを現行実装へ更新し、以前の保留理由は各Historyの時点記録として維持しました。新Coreや照明変換の統合はこの単位に含めていません。
