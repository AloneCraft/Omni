# 次の1フェーズ: 投影数値契約の依存方向を整理する

このファイルは次回依頼用の実装プロンプトです。初回調査では、ここに記したproduction変更をまだ実施していません。

## 依頼

Omniの空間責務整理の最初の実移行として、有限透視投影のfar/near比の安全判定を、既存の `RadialProjectionContract` が所有する形へ移してください。新しいSpatial Core、Component、Context、interface、asmdefは作りません。既存の実利用経路 `RadialGlobalRenderSystem` のカリング判定と投影clip条件付けを同じ純粋契約へつなぎ、挙動と互換窓口を維持してください。

この1フェーズの検証と文書更新で終了し、照明空間統合や次の移行へ自動で進まないでください。

## 必読と基準の取り直し

1. `G:\AI\Skills\AI_RULES.md`、実ファイルの `AGENTS.md` と対象ディレクトリの追加指示。
2. `Docs/README.md`、`Docs/OmniUniversalInvariants.md`、`Docs/LogicalNearClip仕様.md`、`Docs/Verification.md`。
3. `Docs/SpatialRefactor/Charter.md`、`State.md`、本ファイル。
4. 下記対象コード、呼び出し元、既存テスト、`Tools/Invoke-OmniOpenEditorCommand.ps1` とEditor側のコマンド実装。

正本は `D:\Unity\6.6\Omni` です。初回の開始HEADは `e1af224c8864428c895081724355fbb868bcee04`、調査中の再基準HEADは `bdedd18d4be17193b111a5be693691a7fc2a2f30`、branchは `0.1.0` でした。開始時は69 tracked変更・210 untrackedファイルがあり、調査中に別作業のコミットが進みました。記録した1,593ファイルの内容差は `.gitignore` のみでした。**このHEADへresetせず、現在のHEAD・差分・ファイルhashを取り直してください。** 履歴証拠は `History/20260927-Phase01/` にあります。

実環境はUnity `6000.6.0f1`、URP/Core `17.6.0`、Input System `1.20.0`、Test Framework `1.8.0`でした。実際のProjectVersion、manifest/lock、PackageCache、EditorのprojectPathを再確認し、更新しないでください。

デカール／OctaveStepの並行作業が同じcheckoutとEditorを利用しています。今回の対象には `RadialGlobalRenderSystem.cs` が含まれるため、現在のファイル変更とEditor利用の重複を確認してください。テスト実行中、未保存Scene、他者のexternal-edit-batch所有中なら、変更・Refresh・Scene変更・再起動を競合させず、読み取りとテスト設計までに縮小してください。既存ロックを解除したり、別チャットを無許可で操作したりしないでください。

## 変更価値と現在の経路

現在 `RadialProjectionContract.IsWellConditioned` は `RadialGlobalRenderSystem.IsCullingPerspectiveRatioSafe` を呼び、`TryCondition` は同管理クラスの `MaxSafeCullingFarNearRatio` を参照します。一方、描画管理クラスは `RadialProjectionContract.TryCondition` を呼びます。数値契約と描画調停の間に型レベルの双方向依存があります。これは再帰呼出しや無限ループを意味しません。

数値判定を既存の契約型へ移し、管理クラスを利用者にすることで、描画調停を使わずに投影の数値条件を検証できます。既存の照明変換は入力空間・null Root・回転/scale・失敗契約が異なるため、この段階では統合しません。

## 対象

| ファイル | 予定する変更 |
| --- | --- |
| `Assets/Omni/Runtime/RadialProjectionContract.cs` | 上限値と純粋な安全判定の所有者にする。`IsWellConditioned` から管理クラスへの呼出しを除去し、`TryCondition` はその同じ正本を使う。関連するXMLコメントも実態に合わせる。 |
| `Assets/Omni/Runtime/Render/RadialGlobalRenderSystem.cs` | 既存 `IsCullingPerspectiveRatioSafe` は契約型への薄い委譲にする。既存の定数名を必要ならconst aliasとして維持し、値の二重定義を避ける。カリング/投影の実経路を接続する。 |
| `Assets/Development/Tests/EditMode/OmniManager/Logical/NearClipCullingTests.cs` | 既存の境界・実カリング回帰を利用。既存期待値と許容差を維持する。 |
| `Assets/Development/Tests/EditMode/OmniManager/RadialFarClipTests.cs` | far/projectionの既存外部観測回帰を利用する。 |
| `Assets/Development/Tests/EditMode/OmniManager/RadialProjectionContractTests.cs` | 必要なcharacterizationを追加する場合の新規予定ファイル。初回調査時には存在しない。既存テストと重複する本数を増やさない。 |
| `Docs/SpatialRefactor/State.md` / `NextTask.md` | 実施結果と次の1フェーズへの判断を更新。Charterの制約は緩めない。 |

公開名、namespace、assembly、Component、serialized field、enum、GUIDの変更はありません。既存管理クラスの他の責務やprivateヘルパーをまとめて移動しないでください。`IsPositiveFinite` の利用が今回の判定だけか全partial/関連ファイルを確認してから、不要になったものだけ整理します。

## 保存する数値契約

- `MaxSafeCullingFarNearRatio = 1_048_576f`（2^20）を維持する。
- near/farとも正かつ有限、`far > near`、**float除算** `far / near` が正かつ有限で上限以下のときだけ安全とする。double化、積比較への置換、epsilonの導入、閾値変更はしない。
- 境界 `near=1, far=1_048_576` はtrue、`far=1_048_577` はfalse。far=near、far<near、0、負数、NaN、±Infinityを拒否する。
- `TryCondition` はnearを変更しない。妥当な入力が既に安全ならfarのビット値を維持する。不安全なら現行どおり `near * 1_048_576f` を候補とする。不正入力や不正候補ではfalseとし、入力farを変更しない。
- float除算overflow、極小正数、最大有限値付近について、現在の戻り値とref値を移動前に記録する。現行ロジックに丸め上の疑問を発見しても、数値アルゴリズムの修正は混ぜない。
- Logical Near、authored Unity near、temporary hardware near、View Scaleの導出、非線形Radial写像、GPU packet、HLSL、影、Lightmap UV補間は変更しない。
- static mutable状態、current camera、cache、allocation、reflection、boxingを追加しない。型初期化の副作用が変わる場合は実測で区別する。

## 作業順

1. 現在のGit状態と対象hash、Unity状態、対象コマンドの有効性を記録する。既存差分を保護する。
2. 基準として下記の既存Unity fixtureとLogicalオフライン試験を実行し、現在の結果を保存する。初回調査のUnity試験はNOT RUNなので、既存の失敗を移動による回帰と誤認しない。
3. 不足する `IsWellConditioned` / `TryCondition` のcharacterizationを追加し、移動前の実装で実行する。入力・戻り値・ref farの保持/変更と実Camera投影を検証し、実装本文の文字列や呼出し回数の写しを期待値にしない。
4. 外部編集を1つの論理バッチへまとめ、純粋な判定と定数の所有だけを既存契約型へ移す。旧窓口は委譲し、既存カリングとclip条件付けの実経路を使用する。
5. 同じ対象試験を実行し、修正前後の結果を比較する。最新Tundra完了が最新C#エラーより後にあることを確認する。
6. 実Camera/描画の限定比較と割当確認を行う。結果不足なら未完了として残し、テスト成功を全Shader/全GPU受入へ一般化しない。
7. 対象全利用者とコメントを再検索し、管理クラスへの数値契約の逆依存が消えていること、定数値の重複がないことを確認する。git diffと資産hashを確認する。
8. `State.md` に実装済み構造、変更ファイル、試験結果/Run ID、未確認事項、既存失敗と新規回帰を区別して記録する。得られた証拠に基づき `NextTask.md` を次の1単位へ更新し、そこで終了する。

## 具体的な試験

共有Editorをこの作業で使えると確認できた後、プロジェクト直下から**逐次**実行してください。filterは単一の完全修飾名だけを受け付けます。後の実行が同じfiltered結果XMLを更新するため、各コマンドの応答・XMLを直ちにこのフェーズ固有Run IDへコピーし、要求より新しい日時・完全修飾名・実行件数・合否を確認します。

```powershell
& ./Tools/LogicalMathCheck/Run.ps1
& ./Tools/Invoke-OmniOpenEditorCommand.ps1 -Command 'run-editmode-tests:Omni.Logical.NearClipCullingTests' -TimeoutSeconds 300
& ./Tools/Invoke-OmniOpenEditorCommand.ps1 -Command 'run-editmode-tests:Omni.Editor.Manager.Tests.RadialFarClipTests' -TimeoutSeconds 300
& ./Tools/Invoke-OmniOpenEditorCommand.ps1 -Command 'run-logical-projection-regression-test' -TimeoutSeconds 300
# 新しいfixtureを追加した場合だけ、そのクラスを明示実行する。
& ./Tools/Invoke-OmniOpenEditorCommand.ps1 -Command 'run-editmode-tests:Omni.Editor.Manager.Tests.RadialProjectionContractTests' -TimeoutSeconds 300
```

`run-logical-projection-regression-test` だけでは `NearClipCullingTests` / `RadialFarClipTests` を実行しません。初回調査で確認したそのfilterはNearClipCameraState、RadialCameraViewScale、RadialStandardCullingRegression、RadialViewScaleFeedbackの4fixtureです。既存自動化ファイルの編集を避けるため、上記の個別filterをこのタスクの必須試験として使います。常設gateへ新テストを追加すると決めた場合は、filterとテストを同じ変更で更新してください。

本フェーズの完了には、数値試験と実Camera fixtureに加え、少なくとも1つの所有する一時fixtureでStandard/Radialを比較する移動前後のGPU確認を必須とします。共有Editorを安全に使用できずこの比較がNOT RUNなら、実装済みでもフェーズの受入は未完了です。全機能・全描画backendの受入まで広げる意味ではありません。

追加確認は次に限定します。

- 同じ描画条件でStandard/Radial、透視/正投影、自己中心/Observer、2台Cameraを交互に処理し、既存の失敗時投影保持とculling fail-openを守る。既存fixtureでカバーできた条件を記録し、不足条件だけ補う。
- 必須のGPU比較は所有する一時fixtureで、固定mesh/材質、同じ視点・near/far・解像度・描画経路に揃え、near側・far側対象の実Depth/IDと色を移動前後で比較する。対象画素が存在する陽性対照と、既存比較規約による一致を要求し、許容差を緩めない。共有Sceneを保存しない。Editorを隔離できなければNOT RUNとして停止条件に従う。
- 純粋判定をwarmup後に繰り返して新規managed allocationがないことを確認する。Editor全体のGCやFrame Timeと混同しない。renderer数・Camera数・warmup/sample条件を保存する。
- `Tools/Test-Logical128Migration.ps1` の初回既存失敗（5overflow/3rounded-to-zero）はこの作業で修正しない。Scene/ベイク資産のhash不変を確認する。データ再保存が必要になる場合は本フェーズを停止する。

## 合格条件

1. 純粋契約から `RadialGlobalRenderSystem` への実行依存を除去し、既存のカリング・clip条件付けが同じ唯一の数式/定数を利用する。未使用基盤だけを追加して終わらない。
2. 移動前に成功した対象試験が同条件で成功する。characterizationの期待値、閾値、許容差を移動後に緩めない。
3. 現行コードに対するUnityコンパイル、必須fixture、実Camera経路の必要な回帰、上記の限定GPU比較が成立する。GPU比較がNOT RUNなら「GPU一致検証済み」と記さず、本フェーズの受入は未完了とする。
4. 新しいWarning/Error、allocation、serialized/Scene/Prefab/Shader/ベイク差分がない。既存警告や他作業による変化を別記する。
5. 旧API名の利用者とコメントが現在の構造に整合する。数値判定以外の描画調停や照明機能を混ぜない。

## 停止・縮小条件と戻し方

- 対象コードの並行編集やEditor占有を解決できない場合は、読み取りと基準設計だけへ縮小する。無期限待機、他者lock解除、Unity強制終了はしない。
- 既存fixtureが失敗して移動前基準を作れない場合は、今回差分がなくても再現する事実を残し、無関係なデカール修正へ広げない。
- 意図しない投影値・閾値・丸め・near/far・serializedデータの変更が必要になれば、純粋な責務移動から外れるため停止し、別の挙動変更/移行として提案する。
- 戻すときは今回作成したパッチのhunkと所有する新規テスト/文書だけを、現時点のdiffと照合して手作業で戻す。共有ファイル全体のcheckout/restore、reset/clean/stashは禁止。戻した後も対象試験を実行して開始時の結果へ復帰したことを記録する。
- 既存Component、GUID、Scene、ベイク資産を変更しない計画なので、データ移行/全ベイク/全Shader再生成を復元手段にしない。
