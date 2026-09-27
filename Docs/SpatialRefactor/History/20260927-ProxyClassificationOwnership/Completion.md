# Proxy分類通知: 所有分離の検収

2026-09-27、`D:\Unity\6.6\Omni`、branch `0.1.0`。基準コミット `c857a1b521ec3a7635b76f950fd5f6696f0bd633`。Unity `6000.6.0f1`、URP `17.6.0`、Input System `1.20.0`。本単位は検収時点で未コミットです。

## 依頼と実施した変更

「コピーしていいよ コミットと継続して」により、前単位の完了報告・契約・patch・証跡ZIPを指定outputsへコピーしてSHA-256一致を確認し、10ファイルを `c857a1b5` (`Move logical hierarchy collection invalidation to its owner`) にコミットしました。既存 `.gitignore` の変更とstaged `TestResults/testlog.txt` 削除は対象外です。

今回の継続分は、Logicalの `SyncUnityTransform` に残っていたGlobalへの直接 `MarkDirty` を、同じ位置の `CollectionsChanged?.Invoke()` へ置き換える所有分離です。Globalの既存購読を使い、新しい型・event・subscriberを追加していません。製品実行コードの変更はこの1文で、ほかは既存コメントの整合です。Logical TransformからGlobalへの直接実行依存はなくなり、RadialCamera型による分類は残ります。

proxyが必要か、native placeholderが必要かを計算してflagへ保存した後、分類に変化がある場合だけ通知します。その後のwatchdogとnative Transform書込み、raw値、数式、閾値を維持しました。`NotifyCollectionsChanged()` や `RenderPoseChanged` を経由させず、階層世代・BRG枝通知や同分類内の全体失効を増やしません。

イベント説明を階層・proxy分類の二経路に更新しました。また、OnDisableの「無効ならGlobalが代替起点を探す」という説明は、現行のcomponent存在によるowner解決では裏づけられないため、実際に行う階層cache/収集結果の再評価要求へ訂正しました。OnDisableの実行コードは変更していません。

これは構造改善です。既存の直接呼出しによる製品不具合や測定済み性能問題は確認しておらず、不具合修正・性能改善とは報告しません。現行契約は [LogicalHierarchyOwnership.md](../../LogicalHierarchyOwnership.md) に記録しています。

## 先に追加した2ケース

追加前の `TransformSyncTests` は6/6成功。製品コードを移す前に、同fixtureへ次を追加しました。

1. `PlaceholderClassification_TransitionsInvalidateOnce_StableClassificationDoesNot`: proxy=trueのままplaceholderがfalse→true→falseと変わる場合、RendererCompatibility/RendererStateが各+1。placeholder内の通常移動では両依存領域を失効させない。
2. `ProxyClassificationInvalidation_SeesNewFlagsBeforeNativePoseWrite`: raw姿勢通知→Global失効の順で、失効時には新flagと書込み前のnative姿勢を観測し、枝通知は0回。同期完了後はnative原点proxyとraw値保持を確認。

callbackは観測だけで、assert・query・dirtyを呼びません。購読はfinallyで解除します。刺激と観測の間にEditor updateやyieldを挟まず、private flagの書換えもしていません。既存fixture全体指定により追加FQNを前後XMLで確認しました。

## 前後の結果

| gate | 移動前 | 移動後 | 保証範囲 |
| --- | --- | --- | --- |
| transform-sync | 8/8 | 8/8 | 追加2件と既存proxy/native同期。 |
| cache-coherency | 6/6 | 6/6 | 依存領域、世代、通常queryの再走査抑制。 |
| viewport-veto | 7/7 | 7/7 | 階層変更の同期一覧/veto失効、例外順序。 |
| brg-resident | 134/134 | 134/134 | BRG枝更新、Probe/APVを含む既存回帰。 |
| logical-projection | 31/31 | 31/31 | Camera別状態、Near、投影復元、view scale。 |
| lifetime | 1/1 | 1/1 | 共有eventの階層通知をLegacy backendで実Play各2往復。 |
| 合計 | **187/187** | **187/187** | 前後同一FQN、失敗0、skip 0。 |

lifetimeの各往復では、Logical追加・非active・activeの3刺激について通知1回、両renderer generation +1を確認しました。これは階層経路の購読寿命回帰であり、proxy分類遷移そのものをPlay中に繰り返す試験ではありません。

## 初期化の限界

未購読中のproxy分類変更は、旧直接呼出しと違ってGlobalを起動しません。Globalは通常の初期化callbackまたは公開queryで購読・初期失効を行います。前単位の階層通知と同じ所有方針であり、全callbackの起動時刻が不変とは主張しません。

実coldでの公開query→分類変更→再queryはNOT RUNです。通常UTF試験はGlobalのEditorInit後に動き、ClearAllは購読状態を初期化しません。一時InitializeOnLoad内の収集は全Renderer検索・bounds復元・motion vector設定などを伴うため、通常Sceneへ安全に適用できる実証がないまま実行しませんでした。前単位の「実未購読→公開MarkDirty→購読済み」の観測をqueryの検証へ読み替えません。

## 復元と証拠

開始時4,098対象ファイル中4,095のSHA-256が一致しました。差分はTransform実装、Globalの購読コメント、既存TransformSyncテストの3ファイルだけで、新規source/metaはありません。Shader、生成物、Scene、Prefab、Bake、Package/設定、既存GUIDに変更はありません。

TerminalScene単独・dirty=false、playing/compiling/updating=falseへ復元。acceptance-stateはView Entity ID (`544258255787023` → `267181325588417`) 以外が全項目一致し、Selection、姿勢、Logical raw、Radial/BRG/culling等を保持しました。EditorSettingsも開始時ハッシュと一致し、既存 `.gitignore` とstaged削除を維持しています。

テスト追加とproduction移動は各1つの外部編集batchで実行し、各Refresh/compilationRequest/Tundra完了は1回。最新Tundra成功は `Logs/Editor.log` 39,738行、今回C# errorは0、2種類のwarning signatureは開始前から存在し、新規signatureは0です。

GPU画像比較、実OS入力、BRG backendのPlay往復、Player、IL2CPP、性能はNOT RUN。RadialCamera型依存のさらなる除去もこの単位には含めません。

証拠は `TestResults/SpatialRefactor/ProxyClassificationOwnership-20260927/`。追加前1 gateと前後各6 gate、計13個のXML、応答、summary、前後snapshot、compile/verification summary、Editorログ差分を保存しました。開始source、外部編集batch結果、補助script、影響整理は `work/SpatialRefactor/ProxyClassificationOwnership-20260927/` に保存しています。通常契約とState/NextTaskは現行状態へ更新し、旧時点のHistoryは変更していません。
