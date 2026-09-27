# 次の1フェーズ: 照明位置変換の実利用契約を回帰で固定する

これは次回依頼用のタスクです。Phase02の投影数値契約の所有移動は完了しました。本タスクはまだ開始していません。今回の実行仕様は `History/20260927-Phase02/ExecutionTask.md`、結果は `State.md` と同Historyの `Completion.md` を参照してください。

## 依頼と目的

OmniLightProbeSpaceからBRGのProbeサンプリングへ流れる位置変換と、同じRootを参照するAPV worldOffset契約について、実利用経路の既存回帰を実行し、未検証の境界だけを固定してください。どの知識が共通で、どの制限が利用側のpolicyかを、実行結果と呼出し元に基づいて判定します。

このフェーズのproduction変更は行いません。既存テストで保証できない重要な契約がある場合だけ、既存fixtureへ外部観測テストを追加します。新しいSpatial Core、Context、interface、asmdef、汎用TransformPointラッパーは作りません。OmniLightingSpaceの変換APIは初回調査で実呼出しを発見できておらず、未使用の共通基盤へ利用者を作るための移行はしません。

## 正本、基準、必読

1. `G:\AI\Skills\AI_RULES.md`、実 `AGENTS.md` と対象ディレクトリの追加指示。
2. `Docs/README.md`、`OmniUniversalInvariants.md`、`Verification.md`、照明/LightProbe/APVの現行文書。
3. 本フォルダーの `Charter.md`、`State.md`、Phase02完了証跡。

正本は `D:\Unity\6.6\Omni`。Phase02時点はUnity6000.6.0f1、URP/Core17.6.0、Input1.20.0、TestFramework1.8.0、branch0.1.0、HEAD bdedd18d4be17193b111a5be693691a7fc2a2f30でした。未コミットの所有移動2ファイル、恒久characterizationと本Docsがあります。`.gitignore`の変更と`TestResults/testlog.txt`のstaged削除は別作業の差分です。現状態を再確認し、reset/clean/stash、一括stage、無関係な巻戻しを行いません。

共有Editor/別チャット `01a0d3bc-b185-78e3-b091-18ca91e216a7` の占有・対象編集・未保存Scene・外部編集batchを再確認します。他者ロック解除、同時Editorコマンド、無調整の再起動はしません。実行要求は応答とXML保存まで逐次完了させます。

## 読み取る実経路と分離する契約

| 対象 | 確認する契約 |
| --- | --- |
| `OmniLightProbeSpace.cs` | display world → display root inverse → baked root。null baked root、rotation/scale、非有限入力/出力。 |
| `RadialLightProbeSampling.cs` とその呼出し元 | probeAnchor優先、mappingの有無、renderer null、SH係数取得と失敗理由。位置変換とSH方向変換を同一視しない。 |
| `OmniAdaptiveProbeVolumeSpaceContract.cs` / Runtime / Authoring / BuildGuard | 同一基底、平行移動だけのworldOffset、単一mapping、共有profile保持、失敗時override解除。許容差や既存Fail Closedを維持。 |
| `OmniLightingSpace.cs` | Logical原点差分とfloat化の順序を再確認し、現在の実呼出し有無を検索。既存Probe/APVとは入力空間/精度が異なる。 |

`Assets/Omni/Runtime/Lighting` / `BatchRendering` と関連Editorが主対象です。`rg --files` で実パスを確認し、似た別クラスを代用しません。

## 作業順と試験

1. Git状態、対象コード/Scene/Bake/Package hash、Unity projectPathと状態を記録する。
2. 既存 `Omni.BatchRendering.Tests.OmniLightProbeSpaceTests`、`Omni.Editor.Manager.Tests.OmniAdaptiveProbeVolumeSpaceTests`、`Omni.Editor.Manager.Tests.OmniLightProbeSpaceValidatorTests` の全test名と所属asmdefを確認する。実名/namespaceが変わっていれば現在コードを正とする。
3. `Tools/Invoke-OmniOpenEditorCommand.ps1` とEditor実装から、対象assemblyを含む最短の既存gateを選ぶ。`run-editmode-tests:<FQN>`はManager.Tests指定なので、OmniRuntime側fixtureへそのまま使えると仮定しない。存在しないfilter/コマンドを発明しない。
4. 既存試験を実行し、要求時刻より新しいXML、全fixture名、件数・失敗・skipを確認し、Run ID別に保存する。既存失敗は基準失敗として分ける。
5. rootなし、親/子階層、rotation/scale、複数mapping、probeAnchor優先、失敗理由、状態復元の既存被覆を整理する。既に十分ならテストを追加しない。不足時は重要な外部契約のみ追加し、同じgateへ含める。
6. 追加テストが製品の曖昧な仕様や不具合を発見したら、勝手に期待値を確定/緩和しない。再現を保存し、挙動変更を次の独立タスクへ分ける。
7. 実利用者間で入力空間、原点、単位、変換順、null/failure契約が一致する共通知識が本当にあるか判断する。共通化不要という結論も許容する。APV policy、Probe coefficient取得、Editor Authoring/BuildGuardを数値変換へ混ぜない。
8. `State.md`を現在の証拠に更新し、次の1作業単位だけを `NextTask.md`へ記す。そこで終了する。

## 合格条件と範囲

- 実利用経路の基準と重要な境界が、実行したテスト結果に対応している。
- production、serialized field、GUID、Shader、Scene/Bake、Packageは不変。追加テストがある場合は最新Tundra成功と新規警告/エラーなしを確認する。
- CPUの位置契約試験を、SH方向・APV GPU・ベイク互換・性能の成功として報告しない。描画経路を移行しない本フェーズでは、それらはNOT RUNでよい。
- Phase02で観測した生成Unlit＋Depth/Normal入力の描画欠損は、原因未確定の別観測として維持する。このフェーズへShader修正を混ぜない。
- Logical128移行checkerの既存5overflow/3rounded-to-zeroも別問題として維持する。データ再保存/再ベイクを行わない。
- 根拠が足りなければ共通化案を縮小し、未使用の抽象層だけを追加して完了扱いにしない。
