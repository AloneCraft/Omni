# Logicalの階層・proxy分類と収集結果の通知契約

`Omni.Logical.Transform` は階層やproxy分類の変更を通知し、`RadialGlobalRenderSystem` が自身の収集結果・viewport vetoの失効を所有します。LogicalからGlobalを直接呼ばず、既存assembly内のinternal `CollectionsChanged` eventを使用します。分類は一覧のmembershipだけでなく、収集するbounds等にも影響します。

## 階層通知の順序と例外

`NotifyCollectionsChanged` は最初に `InvalidateHierarchyCaches` を実行します。ここで階層generationを更新し、既存の `RenderHierarchyChanged` を配送します。その処理が正常に完了した後にだけ、引数なしの `CollectionsChanged` を配送します。Globalは後者へ `MarkDirty` を登録します。

枝を受け取るBRGなどの既存購読と、一覧全体を失効させるGlobalの処理は別の通知です。枝通知の途中で例外が発生した場合、後段の一覧通知を実行せず、その例外を伝播します。`finally` での強制失効や例外の握り潰しは行いません。通知の入口、Logical raw、階層generationの意味は維持します。

## Proxy分類の通知

rawの位置・回転・scaleが変わると、既存のsetterが `RenderPoseChanged` を通知します。その後の `SyncUnityTransform` は、有限proxyが必要か、native placeholderが必要かを計算し、両flagを更新します。いずれかの分類が変わった場合だけ `CollectionsChanged` を配送し、その後に既存の単一書き手検査とnative姿勢の書込みを行います。

同じproxy/placeholder分類内の通常移動では、収集全体を失効させません。placeholderだけが切り替わる場合は失効対象です。proxy分類から `NotifyCollectionsChanged` を呼ばないため、階層generationやBRGの枝通知は増えません。Globalを `RenderPoseChanged` に購読させることもしません。購読者の例外をcatchしない順序も維持します。

物理安全域、native限界、raw値、Radial Cameraのnative原点proxy、Transformへの書込み計算は、この通知所有の分離では変更しません。

## 初期化と購読寿命

Globalの既存 `EnsureSubscribed` が登録を所有します。購読flagをtrueにしてから初期 `MarkDirty` を呼ぶため、再入はflagで止まります。公開の `EnsureTargetsCollected` も最初に `EnsureSubscribed` を呼び、最初の収集結果を保持する前に変更通知を購読します。通常の初期化callbackと公開 `MarkDirty` の入口も維持します。

Globalが未初期化の段階では、Logicalの階層変更やproxy分類変更だけを理由にGlobalを起動しません。Globalは自身の初期化またはquery時に購読・初期失効を行います。これは直接呼出し時からの初期化の所有とタイミングの変更であり、旧実装の全callback時系列との一致を主張しません。

Domain ReloadなしのPlay切替では、Logicalのstatic eventとGlobalの購読flagをともに保持します。通常のDomain Reloadでは両方が再生成されます。`ClearAll` は収集・描画状態を清掃する入口であり、購読flagとeventを片側だけ初期化する入口ではありません。

## 境界と検証入口

`Transform.SyncUnityTransform` のRadialCamera分類は引き続き存在します。階層とproxy分類の両経路からGlobalへの直接呼出しを除去しましたが、LogicalからRadialへの型依存全体を除去したものではありません。

- `run-editmode-tests:Omni.Logical.SceneViewViewportVetoTests`: 同期のtarget/veto失効と、枝購読者が例外を投げた場合の後段非実行。
- `run-editmode-tests:Omni.Logical.LogicalHierarchyLifetimeTests`: Legacy backendでDomain Reloadを無効にした実Playの2往復。各往復で親へのLogical追加とactive往復を行い、同期通知件数・世代更新・一覧・vetoを確認。Editor設定、開始Scene指定、backendは元値へ戻します。
- `run-editmode-tests:Omni.Editor.Manager.Tests.OmniRenderCacheCoherencyTests`
- `run-editmode-tests:Omni.Logical.TransformSyncTests`: proxy/placeholderの遷移と安定時、通知中の新flag・旧native姿勢、余分な階層通知なし。
- `run-brg-resident-regression-tests`
- `run-logical-projection-regression-test`

上記fixture全体指定で追加ケースを実行します。汎用 `run-editmode-tests` は `Omni.Manager.Tests` 限定であり、BRG試験は専用gateで実行します。fixtureの例外試験はreflectionを使う低レベルの同期契約検査です。Unity lifecycle全体の例外処理やOS入力の試験とは区別します。

実際の未購読状態からの登録は、階層通知の所有分離時に一時診断の公開 `MarkDirty` 呼出しで観測しました。初期化前の最初の公開query→変更→queryは実行しておらず、query入口の保証はコードと独立レビューによる確認です。Play往復の保証はLegacyに限定し、BRGのPlay再入、GPU、Player、IL2CPP、性能へ拡張しません。

階層通知の実行結果と証拠は `History/20260927-LogicalHierarchyOwnership/Completion.md`、後続のproxy分類通知は `History/20260927-ProxyClassificationOwnership/Completion.md` に保存します。
