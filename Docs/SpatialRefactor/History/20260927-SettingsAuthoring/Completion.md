# Settings転写の所有分離: 検収記録

検証日: 2026-09-27。対象: `D:\Unity\6.6\Omni`、branch `0.1.0`。Unity `6000.6.0f1`、URP `17.6.0`、Input System `1.20.0`。

## 実施した範囲

ユーザーの「コミットして継続して」により、先行Camera投影状態分離の9ファイルを `35f6277b61284618d875d1da9871047ea63356b8` (`Separate camera projection override ownership`) に保存しました。既存 `.gitignore` の `/TestResults` 追加と、staged状態の `TestResults/testlog.txt` 削除は含めていません。

継続単位では、`RadialSettings.ApplyTo` のComponent書込みを既存 `RadialCamera.TryApplySettings` に移し、公開入口はUnity null判定と委譲を残しました。唯一のproduction利用者であるScene View anchorはinternal入口を直接利用します。型依存全体の解消ではなく、Component mutationの所有移動です。この追加単位は検収時点で未コミットです。

現行契約は [SettingsAuthoringOwnership.md](../../SettingsAuthoringOwnership.md) を参照してください。

## 変更前後の検証

先にcharacterizationを追加し、移動前の実装で合格した後、productionを移動して同じ完全修飾名の試験を再実行しました。既存の挙動を保持するリファクタリングであり、バグ修正の失敗→成功の証拠ではありません。

| gate | 前 | 後 | 検証範囲 |
| --- | --- | --- | --- |
| RadialSettingsTests | 18/18 | 18/18 | 既存13ケースと追加5ケース。null、Cameraなし0.3f、3種類の表現不能Nearで全6フィールド保持。Near/Farはraw完全一致。 |
| SceneViewAnchors_AreIndependentPerRenderingCamera | 1/1 | 1/1 | Camera別anchorの設定と独立性。 |
| InterleavedSceneRendering_UsesOwnNearAndPreservesGameCamera | 1/1 | 1/1 | Scene View交互描画時のraw Nearと元Game Camera Nearの維持。 |
| logical-projection | 31/31 | 31/31 | Near・投影復元、ViewScale、Standard cullingの周辺回帰。 |
| 合計 | **51/51** | **51/51** | 失敗0、skip 0。前後で実行名集合が一致。 |

追加のNear失敗入力はconstructorで補正されない有限値 `float.MaxValue`、`-128f`、`128f` です。整数指数範囲外、Logical表現範囲超過、最小量子以下によるゼロを確認しました。Cameraなしの期待Nearはdecimal文字列の0.3ではなく、floatの0.3fから変換したraw値です。

外部編集はテスト追加とproduction移動の2batchに分け、それぞれRefresh/compilationRequest/Tundra完了は1回です。最新Tundra成功は `Logs/Editor.log` の19,375行で、今回のC# errorは0。再コンパイルのunique warningは32種類、すべて開始前の同ログにも存在し、新規signatureは0でした。

開始時4,096対象ファイルのうち4,092のSHA-256が一致しました。差分はRuntime2、Editor1、テスト1のみです。Shader/生成物、Scene、Prefab、Bake、Package/設定、GUIDは変更していません。`.gitignore` のhashも開始時と一致します。終了時のEditorはTerminalScene単独・dirty=false、playing/compiling/updating=falseでした。今回開始時の詳細Editor snapshotは取得していないため、Scene View姿勢・全状態の前後一致を主張しません。

正本証拠: `TestResults/SpatialRefactor/SettingsAuthoring-20260927/` の前後XML、response、summary、`verification-summary.json`、`compile-summary.json`、`editor-log-delta.txt`、終了時Editor状態。ソース開始snapshotと比較用コピーはignored `work/SpatialRefactor/SettingsAuthoring-20260927/` です。

## 独立レビューと未実施範囲

読み取り担当が、Unity null判定、符号bitとzero判定、Camera直接取得とfallback、導出完了後の6フィールド書込み、anchorの後続raw Near上書きを独立に確認し、必須修正を発見しませんでした。

今回の試験はAPIとEditor状態による検証です。実OS入力、GPU画像比較、Player、IL2CPP、描画loop性能、全Renderer/BRG経路の再受入はNOT RUNです。先行投影分離のGPU成功をこの単位で新たに実施した結果として扱いません。

## 残る候補の判断

Logical `Transform.NotifyCollectionsChanged` 末尾のGlobal直接通知は保留を維持します。現行 `MarkDirty` は初回購読も担い、現在はイベント配送後にGlobal失効が行われます。単純な購読方式への移動では順序と初回取りこぼしの意味が変わり得ます。既存Transform/BRG回帰だけでは、Editor汎用hierarchyChangedに救済されないcold/warm target・veto失効、Domain Reload無効時の購読寿命を直接保証できません。現在の実害や測定済み性能問題も確認していません。

将来再開する場合は、この不足を限定characterizationで先に観測し、移動する価値を再判断します。raw演算、階層generation、proxy分類、BRG局所更新を同時に変更しません。本単位から次のproduction移動は開始していません。
