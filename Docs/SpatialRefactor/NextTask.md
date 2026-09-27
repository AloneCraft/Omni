# 空間責務整理: 完了・再開条件

2026-09-27、元のPhase04と、その後に依頼されたCamera投影状態・Settings転写・Logical階層通知・proxy分類通知の所有分離を検収完了しました。現在、自動継続するproduction移動の次フェーズはありません。現行HEADまでの要件別監査は `History/20260927-FinalAudit/Completion.md` に保存しました。

- Phase02: 投影数値契約の所有移動。コミット `51a2ec1f`。
- Phase03: 照明位置契約の回帰整備。コミット `68af02e2`。
- Phase04: 現行sourceと保存証跡の最終照合。記録は `History/20260927-Phase04/Completion.md`。

- 追加単位: Camera投影の保存・適用・復元の所有分離。コミット `35f6277b`。契約は `CameraProjectionOwnership.md`、検収は `History/20260927-ProjectionOwnership/Completion.md`。前後31件＋限定GPU各1件、後Far9件が成功。
- 継続単位: SettingsのComponent転写所有分離。コミット `d5ad2e44`。契約は `SettingsAuthoringOwnership.md`、検収は `History/20260927-SettingsAuthoring/Completion.md`。Settings18、anchor関連2、投影回帰31の前後各51件が成功。GPU/Player/性能は本単位NOT RUN。
- 継続単位: Logical階層通知のcharacterization。コミット `7ede92b9`。テスト3件を追加し、通知除去で追加3件だけが失敗することを確認。production復元後はveto6、cache6、BRG resident134の146/146が成功。検収は `History/20260927-LogicalHierarchyCharacterization/Completion.md`。
- 継続単位: Logical階層通知の所有分離。コミット `c857a1b5`。Logicalの後段eventをGlobalが購読し、公開queryは収集前に購読を保証。前後154/154、LegacyでDomain Reload無効のPlay各2往復が成功。契約は `LogicalHierarchyOwnership.md`、検収は `History/20260927-LogicalHierarchyOwnership/Completion.md`。
- 継続単位: proxy分類通知の所有分離。コミット `f1a0aa4d`。分類遷移時も同じeventを使い、Logical TransformからGlobalへの最後の直接呼出しを除去。前後187/187成功。RadialCamera型依存は残る。検収は `History/20260927-ProxyClassificationOwnership/Completion.md`。

現在有効な構造・判断・保証範囲は `State.md`、共通制約は `Charter.md` と `../OmniUniversalInvariants.md` を参照してください。過去の依頼と予定はHistoryに保存しており、未実施の自動実行タスクではありません。

## 再開する条件

Logical階層・proxy分類の収集通知は分離済みです。Global未初期化時はLogical変更だけで起動せず、Globalの初期化/query側で購読・初期失効します。階層単位で未購読→公開MarkDirty→購読済みを観測しましたが、初期化前の公開query→変更→queryは実行していません。通常UTFは初期化後に動き、InitializeOnLoad内の収集には通常Sceneへの副作用と対象の利用可能性の未確認があるため、private flagリセットやdelayCallで代替しません。残るRadialCamera型による分類の分離や初期化境界の拡張には、該当経路の独立した観測を先に整備します。BRG Play再入、GPU/Player等もこの限定結果から受入済みにはしません。

次のいずれかが具体化したとき、目的と受入を限定した独立タスクとして再開します。

1. 複数の実利用者に同じ入力空間・原点/単位・演算順・null/失敗契約があり、重複または逆依存の具体的な問題と必要な回帰が示せる。
2. Point/Spot Light、Shadow、Forward+、Reflection Probe等の新要求により、既存の責務境界だけでは不足する根拠が得られる。
3. 保留中のgenerated Unlit観測、Logical128旧資産、SH方向、APV GPU/streaming等について、独立した調査・移行・実描画受入が依頼される。

似た名前のRootやTransformPoint呼出しだけを根拠に、新Core、Context、interface、asmdefを追加しません。OmniLightingSpaceへ利用者を作ること自体も目的にしません。既存Component/serialized/GUID/Scene/Bake/Shader契約を維持し、挙動変更やデータ移行は責務整理と分離します。

## 保存済み検証の扱い

Phase02の前後各58件・限定GPU各1件・Logical各2,241チェック、Phase03の134/134・skip0は、それぞれ記録された条件での成功です。Phase04では対象4,094ファイルと証跡を再照合し、変更がないため試験を再実行していません。新しい変更が入った場合は、古い成功だけで受け入れず、該当経路の最短gateから確認します。

SH方向、APV GPU/streaming、ベイク互換、Player、描画loop性能は今回NOT RUNです。これらは今回の完了によって成功へ変わりません。
