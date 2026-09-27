# Camera投影状態の所有分離：検収記録

2026-09-27。対象 D:/Unity/6.6/Omni、branch 0.1.0。開始HEAD e332e2a11d6779c63d4b6f9a99288ba8734b7d6d。ユーザーの追加候補調査後の「続けて」により、第1候補だけを実施しました。元のPhase01〜04の受入はそのまま維持します。

## 結果

Camera投影の元状態、上書き追跡、authored Near読取り、適用・復元を internal static RadialCameraProjectionOverrides へ移しました。Globalは投影の数式・経路・描画callback順・他の描画状態の統括を維持し、RadialCameraは新所有者から設定Nearを取得します。旧internal authored-Near getterの実利用はCamera1か所で、移行後の未使用委譲入口は残していません。公開APIの削除はありません。

新所有者の状態struct・判定・読取り・同期適用・復元について、移動前後の本体を比較し、アクセス修飾子・名前・説明を除いた処理が同じことを確認しました。独立した差分レビューでも意図しない意味変更は見つかりませんでした。これはバグ修正や性能改善の主張ではありません。

productionは既存2ファイル変更、新規C#1ファイルとUnity生成meta1ファイル。恒久テストは既存NearClipCameraStateTestsへの追加2件です。

## 追加した外部観測

1. RestoreAllCameraOverrides_DestroyedCameraDoesNotLeakIntoReplacement：2台を上書きし、1台のCamera componentを破棄。一括復元で生存CameraのNear/Far/投影が戻り、同じGameObjectへ追加した新Cameraの設定NearからMが計算されることを確認。
2. EndCameraRendering_ThrowingProjectionSinkStillRestoresCamera：通知先の固有InvalidOperationExceptionを期待ログとして1件確認し、描画終了後のNear/Far/投影の復元を確認。

両方とも上書きが実際に発生したことを先にassertしています。既存fixtureのcleanupを使い、productionにテスト専用hookを追加していません。挙動を変えない分離なので、新規2件は移動前後で成功するcharacterizationです。

## 検証

正本証拠ディレクトリ：TestResults/SpatialRefactor/ProjectionOwnership-20260927/。

| 検証 | 移動前 | 移動後 | 範囲 |
| --- | --- | --- | --- |
| run-logical-projection-regression-test | 31 PASS、0 FAIL、0 SKIP | 31 PASS、0 FAIL、0 SKIP | 既存29件＋追加2件。結果XMLで両追加FQNを確認。移動後は一時GPU fixture除去後の最終ソース |
| 限定GPU比較 | 1 PASS、0 FAIL、0 SKIP | 1 PASS、0 FAIL、0 SKIP | 専用Game Camera、DX12、320×180、native Renderer、generated Lit black metallic＋emission |
| RadialFarClipTests | 今回再実行なし | 9 PASS、0 FAIL、0 SKIP | Far要求・Camera別処理・sort復元等の近接回帰 |
| Unityコンパイル | テスト追加後に成功 | 本体移動後と一時fixture除去後に成功 | 最新Tundra成功はbaseline後。新規CS error 0、新規CS warning 0 |

候補側は合計41件成功（投影31、Far9、GPU1）で、失敗・skipはありません。GPU試験は一時fixtureで実行し、終了後はC#とUnity生成metaを除去しました。再現用ソースを証拠へ保存しています。

GPUの半径Rは0.05、設定Nearは1、Farは500とし、Radial実描画のhardware Nearが約0.14339453へ変わることを要求しました。描画後は設定Near/Farへ復元されます。初期のR=10ではNearが1のままだったため、その成功はidentity-control/へ保存し、実上書きを伴う条件を正式baselineにしました。製品コード・許容差は変えていません。

Standard/Radialそれぞれで赤の内部2,916画素、青の内部2,970画素が、実色・非背景depth・対象IDの全条件を満たしました。移動前後4フレームの色/depth/IDバイナリは全byte一致し、SHA-256も一致しました。これは背景だけの一致ではありません。

## 変更範囲と保護

開始時に選んだ4,094ファイルのハッシュ照合では、変更は既存production2ファイルとテスト1ファイルだけでした。新所有者のC#とmetaは別途追加として記録しています。Scene、Prefab、Shader、Material、Bake、Packages、ProjectSettingsの変更はありません。

既存の.gitignore内/TestResults追加とTestResults/testlog.txtのstaged削除は保持しました。/work/ ignoreのコミットe332e2a1は変更していません。今回の実装は検収時点で未コミットです。

別チャットのDecal/OctaveStep作業は開始時idleで、共有対象に未コミット変更がないことを確認しました。EditorはD:/Unity/6.6/Omniを開いたUnity 6000.6.0f1、URP17.6.0、Input System1.20.0です。外部編集batchを使用し、別チャットへの送信やEditor再起動は行っていません。

## 保証の限界と次の状態

実Domain/Scene Reloadの操作、可視Scene ViewのOS入力、BRG全描画経路、Player、性能計測はNOT RUNです。RestoreAllの直接試験や限定Game CameraのGPU比較から、これらを成功へ読み替えません。

Settings.ApplyToとLogical階層通知の候補は保留のままです。この追加単位は完了し、自動継続する次の実装単位はありません。現在の責務契約は [CameraProjectionOwnership.md](../../CameraProjectionOwnership.md) を参照してください。
