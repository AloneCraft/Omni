# 次の1フェーズ: 責務境界の最終検収

Phase03の照明位置契約回帰は完了しました。実行した依頼は `History/20260927-Phase03/ExecutionTask.md`、結果は `State.md` と同Historyの `Completion.md` が正本です。このPhase04はまだ開始していません。

## 目的と範囲

Phase02の投影数値契約の所有移動と、Phase03の照明位置契約の回帰について、所有者・実利用者・証拠・保留事項を最終対応付けし、今回の空間責務整理を一区切りにしてください。新たな共通化を必須成果にしません。

production、テスト、Shader、Scene、ベイク、serialized field、GUID、Packageを変更しません。新Core/Context/interface/asmdef、未使用APIへの利用者新設、全Scene再保存、全ベイク、全Shader再生成は行いません。確認の結果、実装の修正が必要なら証拠と独立した最小タスクを残し、この検収へ混ぜません。

## 必読と現状確認

1. `G:\AI\Skills\AI_RULES.md`、実AGENTS、Docs/README、OmniUniversalInvariants、および本フォルダーのCharter/State。
2. Phase02/03のCompletion、verification-summaryと必要な元証跡。試験の再実行が必要になった場合だけDocs/Verificationを確認。
3. 正本は `D:\Unity\6.6\Omni`、branch `0.1.0`。Phase02完了コミットは `51a2ec1f6ddc3117aa2cf555e2fda08debcc81bb`。Phase03のテスト3ファイルと文書は未コミット。`.gitignore`変更と`TestResults/testlog.txt`のstaged削除、work/のscratchは別扱い。開始時のHEAD/diffを実確認し、一括stage、reset/clean/stash、無関係な巻戻しはしない。
4. 別チャット `01a0d3bc-b185-78e3-b091-18ca91e216a7` のデカール/OctaveStep作業と区別する。この検収は原則読み取りで、Editorの実行・再起動・他者lock解除・別チャットへのメッセージは不要。

## 作業順

1. 現行差分を確認し、Phase02/03の証跡採取時から対象実装・テスト・設定に追加変更がないか照合する。
2. `RadialProjectionContract` の定数/安全比率判定、Global互換入口、実culling/TryCondition呼出しを読み、数値知識の正本が1か所であり、管理クラスへの逆依存が戻っていないことを確認する。演算順序・float・ref far保持の保証はPhase02試験に対応付ける。
3. Probe→RadialLightProbeSampling→BRG、APV Contract/Runtime/Authoring/BuildGuard、OmniLightingSpaceを読み、入力空間・null Root・基底・失敗・状態寿命の差をStateの表へ照合する。共有Root参照や似たTransformPoint呼出しだけで同義契約とみなさない。
4. Phase02のUnity各58件/限定GPU各1件/Logical各2,241チェック、Phase03の134/134・skip0、基準hash、最新Tundra、Editor復元を、その保証範囲と対応付ける。日付の古さだけを理由に同じ試験を繰り返さず、追加差分・新しい懸念がある場合だけ該当する最短gateを選ぶ。
5. 公開API、serialized/GUID、Scene/Bake、Shader生成物、Packagesが今回の責務変更で維持されていることを再確認する。Phase03のhelper修正はテスト実行基盤の修正として、製品不具合修正と区別する。
6. Stateを最終結果へ整理する。達成した境界、保留する共通化、その再検討条件、独立した未解決事項を明記する。履歴の調査候補を現行未実装計画と混同しない。Charterの制約は変更しない。
7. 新たな必須修正がなければ、追加共通化を保留して今回の整理を終了する。NextTaskには自動継続対象がないことと再開条件だけを記し、実装フェーズを無理に新設しない。

## 判断基準

- Phase03の結論は「Probe/APV/LightingSpaceを共通化しない」。異なる入力精度・基底・null・失敗policyを保つ方が現行実利用契約に合う。
- 将来の抽出再検討には、少なくとも複数の実利用者で同じ数値契約が存在し、重複または逆依存による具体的な問題と必要な回帰が示せることが必要。
- Phase02のgenerated Unlitカラー欠損は原因未確定の別観測。Phase01のLogical128 checker失敗（5overflow/3rounded-to-zero）は旧資産の別問題。どちらもこの検収で修正・再保存しない。
- SH方向、APV GPU/streaming、ベイク互換、Player、描画loop性能はNOT RUNを維持する。CPU位置契約と限定GPUを全照明/全backend成功へ一般化しない。
- 完了物は現在有効なStateと最終検収記録。必要な試験の不足が見つかった場合は、保証を拡大せず不足と次の最小単位だけを提示する。
