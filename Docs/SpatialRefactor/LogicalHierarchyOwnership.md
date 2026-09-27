# Logical階層変更と描画一覧の通知契約

`Omni.Logical.Transform` は階層変更を通知し、`RadialGlobalRenderSystem` が自身の収集一覧・viewport vetoの失効を所有します。階層変更の入口からGlobalを直接呼ばず、既存assembly内のinternal eventを使用します。

## 通知の順序と例外

`NotifyCollectionsChanged` は最初に `InvalidateHierarchyCaches` を実行します。ここで階層generationを更新し、既存の `RenderHierarchyChanged` を配送します。その処理が正常に完了した後にだけ、引数なしの `CollectionsChanged` を配送します。Globalは後者へ `MarkDirty` を登録します。

枝を受け取るBRGなどの既存購読と、一覧全体を失効させるGlobalの処理は別の通知です。枝通知の途中で例外が発生した場合、後段の一覧通知を実行せず、その例外を伝播します。`finally` での強制失効や例外の握り潰しは行いません。通知の入口、Logical raw、階層generationの意味は維持します。

## 初期化と購読寿命

Globalの既存 `EnsureSubscribed` が登録を所有します。購読flagをtrueにしてから初期 `MarkDirty` を呼ぶため、再入はflagで止まります。公開の `EnsureTargetsCollected` も最初に `EnsureSubscribed` を呼び、最初の収集結果を保持する前に変更通知を購読します。通常の初期化callbackと公開 `MarkDirty` の入口も維持します。

Globalが未初期化の段階では、Logicalの階層変更だけを理由にGlobalを起動しません。Globalは自身の初期化またはquery時に購読・初期失効を行います。これは初期化の所有とタイミングの変更であり、旧実装の全callback時系列との一致を主張しません。

Domain ReloadなしのPlay切替では、Logicalのstatic eventとGlobalの購読flagをともに保持します。通常のDomain Reloadでは両方が再生成されます。`ClearAll` は収集・描画状態を清掃する入口であり、購読flagとeventを片側だけ初期化する入口ではありません。

## 境界と検証入口

`Transform.SyncUnityTransform` のRadialCamera分類と、proxy分類の変化に伴うGlobalへの直接 `MarkDirty` は引き続き存在します。この分離は階層の収集通知に限定し、LogicalからRadialへの型依存全体を除去したものではありません。

- `run-editmode-tests:Omni.Logical.SceneViewViewportVetoTests`: 同期のtarget/veto失効と、枝購読者が例外を投げた場合の後段非実行。
- `run-editmode-tests:Omni.Logical.LogicalHierarchyLifetimeTests`: Legacy backendでDomain Reloadを無効にした実Playの2往復。各往復で親へのLogical追加とactive往復を行い、同期通知件数・世代更新・一覧・vetoを確認。Editor設定、開始Scene指定、backendは元値へ戻します。
- `run-editmode-tests:Omni.Editor.Manager.Tests.OmniRenderCacheCoherencyTests`
- `run-editmode-tests:Omni.Logical.TransformSyncTests`
- `run-brg-resident-regression-tests`

上記fixture全体指定で追加ケースを実行します。汎用 `run-editmode-tests` は `Omni.Manager.Tests` 限定であり、BRG試験は専用gateで実行します。fixtureの例外試験はreflectionを使う低レベルの同期契約検査です。Unity lifecycle全体の例外処理やOS入力の試験とは区別します。

実際の未購読状態からの登録は、一時診断の公開 `MarkDirty` 呼出しで観測しました。初期化前の最初の公開query→変更→queryは実行しておらず、query入口の保証はコードと独立レビューによる確認です。Play往復の保証はLegacyに限定し、BRGのPlay再入、GPU、Player、IL2CPP、性能へ拡張しません。実行結果と証拠は `History/20260927-LogicalHierarchyOwnership/Completion.md` に保存します。
