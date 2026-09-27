# Phase04 完了: 空間責務境界の最終検収

2026-09-27、正本 `D:\Unity\6.6\Omni`、branch `0.1.0`。Phase02コミット `51a2ec1f6ddc3117aa2cf555e2fda08debcc81bb`、Phase03コミット `68af02e21fb3abf4e727ab64a7859aafc9eab4fc` を検収しました。今回の限定的な空間責務整理は完了です。新Coreや追加の移行を必要とは判断しません。

## 達成した範囲

| 対象 | 現行の所有者・実利用 | 検収結果 |
| --- | --- | --- |
| far/near安全比率 | RadialProjectionContractが2^20と純粋判定を所有。GlobalのUpdateClipPlaneOverrideがTryConditionを実行時利用 | 管理クラスへの数値判定の逆依存を解消。float、順序、ref保持、旧定数/入口は維持 |
| 旧カリング行列 | BuildRadialCullingMatrixは診断/回帰専用で、互換predicateが同じ比率契約へ委譲 | 実行時cullingの移行とする以前の説明を訂正。旧診断の論理距離由来near/farと、写像後clip near/farは別空間 |
| BRG Light Probe位置 | RadialLightProbeSampling→ComputeResidentSHCoefficients。anchor優先、resident位置、最寄りOmniLightProbeSpace、null bakedRoot | 有限点の写像として独立維持。位置変換をSH方向の正しさへ一般化しない |
| APV | Contractが同一基底/単一mapping/有限offset、RuntimeがVolume cloneとoverride寿命、Authoringが構成/rollback、BuildGuardが個別Scene検査を所有 | 既存policyを保持。公式samplingとstreamingが同一offsetを利用する境界も確認 |
| OmniLightingSpace | Logical差分→float境界の位置API。Assets/Tools検索では位置2 APIは定義のみ | Probe/APVとは入力精度・null・failureが異なり、共通化や新利用者を作る根拠なし |
| Logical / 描画状態 / ベイク | Logical raw、RenderPose/DrawTransform、ViewSnapshot/GpuFrame、照明BakeとRadial BVHを独立維持 | 新しいContext、Singleton、interface、asmdef、汎用TransformPointは追加不要 |

最小の実移行は投影clip経路で成立しています。「実行時cullingも移行した」という誤記を理由に、利用されていない新基盤だけだったと読み替える必要はありません。

## 証跡の再照合

Phase04では試験を再実行していません。実コードの読取り、保存済みXML/JSON/bin/ログの照合、SHA-256比較を行いました。Phase03検証後から4,094対象ファイルに変更がなく、新しい実装上の懸念もないため、同じUnity試験の反復は不要と判断しています。

| 保存済み実行 | 今回照合した内容 | 保証範囲 |
| --- | --- | --- |
| Phase02 Unity | 4 fixture群×前後の計8 XML。各8+9+29+12=58件、失敗/skip0、完全修飾名・summary一致 | 近接Camera/投影回帰と純粋数値境界。実culling全体の受入ではない |
| Phase02 GPU | 成功基準の前後各1件。4bin×各1,900,808 bytes、現在のhashが前後・summaryで一致 | 320×180 DX12、所有Camera/native Renderer/generated Lit black metallic＋emission。色/実depth/IDの限定比較 |
| Phase02 Logical | 前後とも2,241 checks、core allocation/100=0の元ログを確認 | Logical演算。描画loop全体の性能ではない |
| Phase03 resident gate | 基準129件＝108PASS/21FAIL、最終134PASS/FAIL0/skip0。原XMLとHistory保存XMLのhash一致 | Probe14/APV33/Validator23/BRG周辺64。21FAILは試験Scene準備で、最終は同名21件が成功 |
| Phase03 source/compile | 最終テスト3ファイルのhashが現在も一致。保存Editor.log最新Tundra9,337行、C# error0、new warning0を再確認 | 同一コードの保存済みコンパイル証拠。現在のEditor状態を新規観測したという意味ではない |
| Phase03復元snapshot | before/afterはView Entity IDの再採番以外一致 | 当時のTerminalScene・Logical raw・姿勢・selection・設定復元。Phase04のEditor操作は0 |

`verification-summary.json` はPhase04の再照合結果、`projection-review.md` は独立したsource/Phase02証跡のレビューです。投影レビューで指摘された「実culling」の記述はStateとPhase02完了記録の訂正注記へ反映済み。照明側の独立レビューでは新しい必須修正なしです。

## 差分・互換性

- Phase03コミットはテスト3ファイルと文書/証跡の計14ファイルだけ。既存のstaged `TestResults/testlog.txt` 削除は含めていません。
- Phase02開始基準 `bdedd18d4be17193b111a5be693691a7fc2a2f30` からPhase03コミットまで、Assets/Packages/ProjectSettings/Toolsの差分はRuntime2ファイル、テスト4 C#、新規テストmeta1だけです。既存meta、Scene、Prefab、Bake、Shader、Package/ProjectSettings、既存公開/serialized契約は変更していません。
- Phase04の変更はState、NextTask、履歴の時点明示/訂正注記、最終検収記録のみ。CharterとOmniUniversalInvariantsは不変です。
- `.gitignore` の内容hashと既存staged削除を保持。work/は調査用scratchのままコミットに含めません。
- raw XMLのstack traceに元からある行末空白は原本保持のため残しました。sourceと手書き文書の空白チェックは通過しています。

## 残る事項と再開条件

| 区分 | 残る事項 | 再開条件 |
| --- | --- | --- |
| 原因未確定の別観測 | Phase02のgenerated Unlitカラー欠損 | 当該Shader経路の独立した再現・実描画証拠・原因切分けが必要な依頼 |
| 既存資産の別問題 | Logical128 checkerで5overflow/3rounded-to-zero | 実serializerと対象assetの解釈、dry-run/復元手段を備えた独立移行タスク |
| NOT RUN | SH方向、APV GPU/streaming、ベイク互換、Player、描画loop性能 | その経路を変更する具体的な機能要求と受入基準 |
| 設計上の保留 | 照明の共通化、新Core、Logical/Global/描画調停の大きな分離 | 複数の実利用者で同義契約、具体的な重複/逆依存の問題、必要な回帰が揃うこと |

Phase04の完了を全照明・全Shader・全backendの品質保証とは扱いません。今回の責務整理には自動継続する次フェーズを残さず、上記条件が具体化したときに独立した1単位として再開します。

## Change Trace Report

Inputs: ユーザーの「コミットして継続して」、承認済みPhase04依頼、現行source、Git差分、保存証跡。

| 変更 | Source phase | Impact | 対象 | 根拠/確度 |
| --- | --- | --- | --- | --- |
| Phase03のcommit状態、検収完了状態 | 記録 | local-only | State / NextTask / History | commit・hash照合、高 |
| 実cullingという説明の訂正 | 内部構造の説明 | local-only | State / Phase02 Completion注記 | 現行呼出し元・診断専用コメント、高 |
| 完了・保留・再開条件 | 計画の終了記録 | local-only | State / NextTask / Phase04 Completion | Charterに基づく限定受入、高 |

文書更新は今回の継続依頼とPhase04作業範囲に含まれます。製品の上位契約変更、未解決のtrace conflict、追加承認事項はありません。

検証OK
