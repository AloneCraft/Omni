# Phase02 中断時の再開情報

状態: productionの所有移動は未着手。恒久characterization追加と移動前基準取得まで。ユーザーの「続けて」によりNextTaskの1フェーズを開始したが、共有Editor終了によりGPU基準未成立。

## 成功した移動前基準

| fixture / tool | 結果 |
| --- | --- |
| Omni.Logical.NearClipCullingTests | 8/8 |
| Omni.Editor.Manager.Tests.RadialFarClipTests | 9/9 |
| run-logical-projection-regression-test | 29/29 |
| Omni.Editor.Manager.Tests.RadialProjectionContractTests | 12/12。128 warmup、4096反復、0 bytes |
| Tools/LogicalMathCheck/Run.ps1 | 2241 checks、core allocation /100 = 0 bytes |

証拠の正本: `TestResults/SpatialRefactor/Phase02-20260927/baseline/` の各応答・XML・summary、logical-math.log、workspace.json（1242 hashes）、acceptance-state.json。開始HEAD bdedd18d4be17193b111a5be693691a7fc2a2f30、branch 0.1.0。終了時の1242 hashesは全て一致。

## GPU試験の未完了事項

初回導入はTundra compile成功。GPU初回実行はEditorSceneManager.NewScene(Additive)がNUnitのuntitled sceneを理由に例外を投げ、capture 0件で終了した。production不具合の証拠ではない。

再開用 `RadialProjectionGpuTests.cs.txt` はSceneManager.CreateSceneへ変更済みで、対象ID・色・既存規約による有限非背景raw depth（DepthPixels.g）の陽性対照とbaseline/candidate全bit一致を検証する。CPU物理点mapからの追加depth期待は所有移動のscopeを超えるため採用しない。320x180、near1/far500、Standard/Radial各near赤/far青の4capture。既存CaptureHdrを使用し、共有Warp/BRGは切り替えず所有rendererの既存BRG除外markerを使う。

この修正版はまだコンパイルも実行も確認していない。JSON completedはcapture完了だけを示すため、最終合否は復元assertを含むNUnit XMLで確認する。必要なら命名をcapturesCompletedに直す。

refresh要求の応答完了前に次のGPU要求を発行してしまったため、再開時は各Editorコマンドの完了を必ず逐次確認する。Editorはその時点ですでに正常終了しており、両要求はtimeout。最後の未処理GPU要求ID 7b0e826e7b6446239203d857f879ff20は所有確認後に除去した。Editor強制終了・再起動は行っていない。

日付stage依存のGPU試験を通常suiteへ残さないため、今回所有のfixtureとmetaをこのHistoryへ移動した。再開時は環境/他チャット/未保存scene/外部編集lockを確認し、所有batch内で元のAssets/Development/Tests/EditMode/OmniManagerへ導入する。gpu-stage.txtをbaselineとして原productionで成功後に初めて所有移動を実施する。candidate比較後は一時fixtureをAssetsから外し再現sourceを保存する。

production変更方法、必須回帰、受入条件はNextTask.mdのまま。Globalの現行改行はCRLFとLF混在であり、範囲外の改行を書き換えない。Global private IsPositiveFiniteは対象predicate専用。旧Global API/constは薄い委譲/const aliasにする。投影契約コメントの安全上限2^20と数値退化域2^24の混同を整理するが、数式/閾値は変えない。
