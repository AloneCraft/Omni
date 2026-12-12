# Unity 6.6.8〜6.6.12 の受入調査棚卸し（2026-12-06）

調査の起点は `TestResults/UnityPatchAcceptance-20261204/`。表の短い証跡名はこのディレクトリからの相対名である。LargeWorld の3対照はその下の `formal-results-d48e8f02a5b4/` にある。各診断ディレクトリの主な結果は `diagnostic-result.json`。過去の Run は `TestResults/` からのパスを示す。時刻は日本時間。

## 適用環境と掲載状況

対象ブランチは [AloneCraft/Omni の 0.1.0](https://github.com/AloneCraft/Omni/tree/0.1.0)。GitHub の照合点は `aa8dbd8fe6c63e1921adb28c22ac0538fe29d330`。調査開始時のチェックアウトは `5002171e5`（36コミット先行）。調査中に正式撮影の変更 `9435db599` がローカルに加わった。以下の「掲載済」はこの GitHub コミットに**対象の記述がある**こと、「ローカル」は該当の追記・実測がそこにないことを表す。

| 用途 | Core の SHA-256 | 対象 |
| --- | --- | --- |
| 11月の周回1、署名済み | `edae39235a17dcb2a4a9b69c7330b47696ff59bd3fe0e0ab0a4b02c6a8881da8` | 6000.6.8f1・URP 17.6.0 |
| 修正前の正式候補、署名済み | `bc0fcb0ee6c4a1b3110abc19da488623d6d8f316a7fb7efe3b0c92b9a8838225` | 版別の停止理由は `formal-results-bc0fcb0ee6c4/superseded-candidate.md` |
| Base・Grass の診断候補 | `0f3a872d291057f41a831159b41ce1f00215bcb6f6946c54fb9ce005f259200d` | 6000.6.8f1（237b6593792b） |
| Manager の最終署名前診断 | `e5c30e398c47e222c016d1492854dc16cab57e411eb20cb5fa5a13a13a7f283d` | 6000.6.12f1（ab2f669eaf9f） |
| LargeWorld の再現・切替診断、署名済み | `d48e8f02a5b4f97ed85361908b56bc358e5ba43d7ba9aace17cc543b8fc6876b` | 6000.6.8f1。配布元は `5002171e5`。URP 内容 SHA-256・シーン指紋は[比較 JSON][pixels] |

## 描画・復元・実操作

画素差は特記がなければ、最大 RGB チャンネル差が16を超えた画素の割合。合格の上限は0.1%。同じ標準描画を繰り返す対照、被写体を隠す対照、標準と対数の比較は個別に読む。

Base、Grass、Manager、ストレージと版別代表診断の [結果 JSON から抜粋した計測値](../../VerificationArtifacts/UnityPatch/20261205-sample-controls.json) には、元ファイルの相対名と SHA-256 がある。元キーの `Percent` は百分率、`Fraction` や `measurements` 内の Oasis の値は 0〜1 の割合である。

| 知見 | 適用条件 | ローカルの根拠 | 既存文書のファイル名・節 | 既存文書にある内容 | 今回追加すべき内容 | 反映先・扱い | GitHub 掲載状況 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| LargeWorld の症状 | 原点移動前、conv 系 | `CoreAcceptanceCleanProof/results/release-d1-36fb34d3-signed-pipe01` の試行履歴、12月の `largeworld-c-repeat.json` | [OmniUrp668ReleaseAcceptance・周回1][lap] 表D | 標準同士でも約3.3%の赤青入替。時刻・撮影条件を疑った | 当時の観測を維持し、12月の同一 Core・異なる作業ドライブでの再現へ接続 | 周回1に追記 | 症状掲載済／追記ローカル |
| 描画順だけで7,590画素を再現 | 6.6.8 標準 URP、ワールド Transform が同じ7組 | `1206depthorder01` の PNG・ログ、`LargeWorldDepthOrderProbe.cs` | [同・表D][lap] | 入替の観察まで | Queue の片側変更、旧画像との RGB 完全一致、差分マスクの座標範囲。通常復元で順が変わる内部機構は未確定 | [代表証跡][large]に新規記録 | 実測ローカル |
| サンプルの原点移動後は10組で赤が手前 | 標準 URP、同じカメラで Verify 前・後・反復 | `1206authoredshift01` のログ・PNG、`largeworld-authored-depth-precision.json` | [CoreAcceptance・描画差分の切り分け][capture]、ローカル `9435db599` | 撮影前の移動、撮影後の座標・資産照合 | 移動前後98画素、反復 RGB 完全一致。5版の原本一致と実描画した1版の範囲 | [代表証跡][large]に新規記録 | 原点移動の手順と実測はローカル |
| 署名済み Core の変換と復元 | 6.6.8 convfplus、撮影時だけ移動 | `1206shiftlifecycle01` の凍結 Core・工程 JSON・PNG | [CoreAcceptance・工程と証跡][steps] | 既存の画素閾値、復元時の素材照合 | 変換・再変換・再適用は各65画素。復元は RGB 全画素一致。6工程で中心10組すべて赤 | [比較 JSON][pixels]に新規記録。全件・Player は追加検証待ち | 閾値掲載済／実測ローカル |
| 実際のデカール欠落 | Edit Mode の3シーン切替直後、通常 Game View と別撮り | `DecalRendererSwitch/20261118-160607-430/results.json`、保存済み回帰 PNG | [DecalHypotheses・11月18日][decal]、[DecalCaptureReplay][replay] | 通常の標準列が8回連続で青0、別撮りでは34,515画素。後日未再現。11月19日の元パイプライン調査でも欠落フレームの実イベントは未取得 | 重複。12月の再現 Run 内の Decals は両サンプルとも Passed、LargeWorld の失敗フィクスチャと区別 | 欠落本体は既存文書で確認済み。[代表証跡][large]から参照 | 欠落記録・回帰 PNG 掲載済 |
| Cockpit／Oasis の時刻 | 6.6.8、Shader 時刻を Renderer Feature で1秒・2秒に固定 | `668btime03`、`668bfeature01`、`BaseCaptureClock.cs` | [周回1・表E][lap]、[CoreAcceptance・描画差分][capture]（`0227fa7f2`） | 標準同士の差、同じ時刻を比較する手順 | 未変更 URP で自由時刻の2撮影は順に2.005%・16.057%、同時刻は両方0%、1秒対2秒は3.869%・10.559% | 本表に新規記録 | 症状掲載済／固定手順・数値ローカル |
| OasisFog の参照と残差 | 6.6.8、全画面 Graph の埋め込み Material | `668oasisfog01`、`668oasisbind01`、`668oasiscompare02`、`668bfix01/offline-visual-parity.json` | [CurrentWork・LOGSWITCH-001][fog] | 10月は Play 開始15秒の平均差で霧の参照置換を確認。遠景の平均差8.7→1.93 | 12月の隔離コピーで参照1件を直接変更すると16.3%→約0.056%。通常の管理 Material への変換・再変換・復元を通すと変換に2.166%／2.111%残った。10月とは測定量・入力が異なる | 本表に新規記録 | 10月の原因・結果掲載済／12月の対照ローカル |
| Oasis の残差と暗黙の Light Probe | 6.6.8、Mixed / Shadowmask、暗黙の BlendProbes | `668oasisdepth02`、`668oasiscasters03`、`668proberegistry01/registry-summary.json`、`668probeanchors01`、`668probefix01` | [OmniUniversalInvariants・描画と照明][lighting]、[Verification・Light Probe空間診断][probe] | 焼成空間と物理点、BRG の sample 位置を確認 | 霧を両側で切っても約2.5%。影なし0.454%／0.468%、Shadowmask channel なし0.192%／0.197%。Camera Local の暗黙対象940/940で中心が0.1 m超移動。標準中心を1,008件に明示すると0.05642%／0.05425%、解除で差が戻る。修正候補は一時 Anchor なしでも同値 | 不変条件に追記、数値は本表 | 空間契約掲載済／中心保持の条件・対照ローカル |
| ShipSetup の被写体と復元 | 5版のシーンは同一、Camera なし。6.6.8 の隔離 Editor だけ一時カメラ | `base-visual-scope-audit.json`、`668shipcam06`、`668bfix02/results/base/visual-parity.json` | [周回1・表E][lap]、[CoreAcceptance・描画差分][capture]（`59e772cfd`） | カメラ不在、Worm の表示・非表示・再表示で判定 | 診断 Core の6工程とも Worm の寄与5.2122%、再表示の差0%。Base 全5シーン・画像8組合格。署名済み旧全件 Run の Base サンプルも Passed | 本表に新規記録 | 症状掲載済／一時カメラ・数値ローカル |
| Grass 素材復元と本体・影 | 旧試験用 Core と12月の診断候補は別入力 | `AcceptanceIteration/grass-formal-queue-parity-942`、`SampleProjects/20261108-grass-saved-asset-751/restoration.json`、`668grassbounds01`、`grass-manager-final-6612/grass-manager-final-render-6612-01` | [OmniUrp668ReleaseAcceptance・現行 Core の証跡引き継ぎ][grass]、[CoreAcceptance・リリース判定][release] R8 | Run 751 の156ファイル復元。942 は素材復元済み、変換画像313画素（0.136%）。本体と影を別撮りする条件 | 6.6.8 診断は画像・境界回帰4/4合格。6.6.12 の標準／対数 D3D12 Player は両方とも本体・影・安定・状態復帰を確認。両経路間の差は表示0.05046%、影停止0.05002%、草停止0.00054%。各6 draw 準備済み、生成割当は標準0／対数256 | 旧結果は既存文書で確認済み、12月分は本表に新規記録 | 旧結果・判定条件掲載済／12月分ローカル |
| Manager の追加 C# コンパイル | 6.6.12、未設定コピーで最初の確認クリック後から計測。初回 import は区間外 | `grass-manager-final-6612/manager-compilation-matrix.json`、同階層の3組の counts・Editor.log・操作画像 | `Documentation/ja/02_UserGuide/omni-manager.md`「状況によって出るボタン」202行（ローカル `5002171e5`） | 同梱 Shader のみなら変換器不要、変換器と Grass の準備はまとめて行い再開 | 同梱品のみ／独自 Shader の変換器のみ／変換器＋Grass の順で開始・完了・Domain Reload とも **0／1／1回**。Tundra 成功も0／1／1。以前の同梱のみ1回は修正前候補の結果。最終候補のエラー0、fallback Shader 警告行2／4／8 | [Verification・証拠の原則][verify]に計測方法を追記。署名後の同3条件・他版の同計測は追加検証待ち | 利用者向け記述・実測ともローカル |

Oasis の影距離35・50・65の対照（`668oasisshadows01`）は標準・対数の両方で距離を変えた。far clip の下限に authored far を含める試行（`668oasisclip01`）でも、対応する距離・カスケード全条件の値が一致した。影距離65でも差は1.45%／1.41%あり、距離だけでは元の条件の0.1%を満たす説明にならない。

### Oasis の標準 SSR が背景をヒットと判定した事例（2026-12-08）

Unity 6000.6.8f1／URP 17.6.0、Oasis の既存カメラ、640×360、時刻 1 秒と 2 秒で確認した。標準の Water SSR は深度テクスチャのクリア値を逆投影し、カメラの Far 面の点に対して実物と同じ厚み・前後判定を行う。条件を満たすと、物体が描かれていない背景にも SSR ヒットを返す。標準・対数のヒット診断を二色で撮影し、明瞭に判別できる画素で標準だけがヒットした例が 7 画素、8 画素あった。

背景の候補を両方式から除く試作では、中央水面で標準自体が 252 画素、214 画素変化し、対数の変更前後は両フレームとも 0 画素だった。画素差は最大 RGB 差 16 超。標準と対数の差が 253→1 画素、214→0 画素に減ったのは、標準も変更した条件の結果だった。元の標準の見た目を保つ変換の評価では、背景候補を含む変更前の標準を基準にする。背景へのヒットそのものの修正は、元の Water SSR の課題として扱う。

証跡は `TestResults/SceneParity-20261208/` の `oasis-ssr-side-observations.json` と `comparisons/Oasis-ssr-hit-side-before.png`。背景除外試作の通常描画比較は同じ場所の `comparisons/OasisScene-SSR-fixed-1s.png`、`comparisons/OasisScene-SSR-fixed-2s.png`。

元の判定を維持する変換では、修正前後の標準画像が両フレームとも RGB 全画素一致した。その標準を固定した比較で、新しい対数の中央水面は 253→1 画素、214→0 画素、全画面は 1,188→475 画素、1,139→505 画素になった。ヒット有無を明瞭に判定できた画素の不一致は 7→0 画素、8→0 画素。正規の変換器が対数 Graph の深度読み取り用 HLSL を生成し、参照していることを確認した。集計は同じ証跡ディレクトリの `oasis-ssr-legacy-compat.json`。

単独検証シーンでは、通常反射・遮蔽・画面外・環境反射・復元が近距離と距離 6 倍の両方で受入条件を満たした。赤い対象を標準 Far の奥へ移し、その描画を隠す前後を比較すると、標準では全画面 0 画素差、対数では全画面 892 画素差（近距離）と 893 画素差（距離 6 倍）で、水面内はどちらも 0 画素差だった。対数の拡張範囲には対象が描かれている条件で、対象の有無が水面に影響しないことを確認した。

## 計測と正式受入ハーネス

| 知見 | 適用条件 | ローカルの根拠 | 既存文書のファイル名・節 | 既存文書にある内容 | 今回追加すべき内容 | 反映先・扱い | GitHub 掲載状況 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| HDD／SSD の代表工程 | 6.6.8、同じ入力・候補 `e1326d69…`。HDD→SSD 各1回、原本と出力は D、OS キャッシュ未制御 | `representative-hdd-ssd-timings.json` と `AcceptanceMigration-20261204/results` の2 Run | [AcceptanceIterationReduction・実装・検証状況][pilot] | 初回と Resume の計測。ディスク比較は別条件 | 環境＋Shader＋描画で463.93秒／382.99秒。投入から隔離開始まで202.00秒／0.37秒は別集計。別の未署名 profile 診断（準備済み Library、SSD→HDD→HDD→SSD）では Editor 中央値254.31秒／197.13秒。全サンプル・Player は代表計測の対象外 | 本表に新規記録 | Resume 記録掲載済／媒体比較ローカル |
| Grass の Editor／Player の所要時間 | 6.6.8、同一 Core `0f3a872d…`。HDD と SSD で作業領域と一時領域を一緒に変更 | `grass-editor-player-hdd-ssd-timings.json`、`668grassdisk01-hdd`・`668grassdisk01-ssd` の Player 判定・終了記録 | [CoreAcceptance・共有ブローカーなしの Windows 実行][direct]、[同・工程と証跡][steps] | Direct の隔離、標準・対数 Player の条件 | HDD／SSD の順に Editor 一巡548.47／306.94秒、標準ビルド413.85／341.18秒、対数ビルド843.99／1,931.74秒。SSD の対数だけ中断後の新規コピー・Direct 実行。両媒体で画像合格、Build エラー0・警告は標準9／対数34。全差を媒体効果に帰属できない | 本表に新規記録 | 手順掲載済／実測ローカル |
| 入力指紋を GPU 取得前に渡す | 6.6.8 の29サンプル、同じ D 原本を連続3回、Editor 未起動 | `tree-handoff-timing.json` と3件の `tree-identity-*.json` | [CoreAcceptance・工程と証跡][steps] | 指紋の事前計算、worker の照合、コピー後の検査 | 木の走査8.50〜12.97秒、受け取り検査0.61〜0.75ミリ秒。指紋改変・サンプル欠落をそれぞれ拒否。測定量は GPU 排他の外へ移した仕事 | 手順は既存文書で確認済み、数値は本表に新規記録 | 手順掲載済／実測ローカル |
| Resume の効果と限界 | 11月の合格済み環境工程、別の Outline 復元へのエラー注入 | `AcceptanceIteration/20261107-pilot/comparison.json`、`20261107-outline-restore-pilot/pilot-outline-restore-01/comparison.json`（同階層） | [AcceptanceIterationReduction・実装・検証状況][pilot] | 環境451.567→3.353秒、Unity 起動2→0。Outline では526.092→36.075秒、対照を再利用して修復側だけ再実行 | 重複。全件・Player の短縮率へ外挿しない | 既存文書で確認済み | 掲載済 |
| 版別ハーネスの展開失敗 | 旧署名済み `bc0fcb0e…`、6.6.8／6.6.9 の samples 開始時 | 両版の `report.json`、`formal-results-bc0fcb0ee6c4/reproduce-sample-anchor.py` と `sample-anchor-fix-validation/fixed/harness/provenance.json` | [CoreAcceptance・工程と証跡][steps]、ローカル `28f498ecc` | 各段階で変換器を照合する手順 | `Unexpected scene pipeline harness anchor` でサンプル Editor 起動前に停止。実際のコーパスの `load_harness` で再現。変更後の展開物で変換器照合が EnsurePipeline に先行し、元のシーン順・URP版の採取が残ることを確認。旧失敗を保持 | 本表に新規記録 | 版別の照合・展開対照ローカル |
| 同じ URP 版番号でも実体が異なる | 6.6.8〜6.6.12、コーパス用 Config と Editor テンプレート | `candidate-corpus-dependency-audit.json`、`profile-generation/profile-set-summary.json`・`speedtree-generated-668-vs-6611.diff`、`five-version-representative-conversion-summary.json`、`preflight-results` の5版の代表 Run | [CoreAcceptance・反復の台帳と実行前の計画][ledger]（ローカル `75b3e4196`） | 実依存4種の版・内容照合と版別変換器 ID | 未署名 D3D12 代表診断は各版148コンパイル確認、9割当を書換え、再変換・復元一致。生成 Shader 指紋は .8〜.10、.11〜.12 の2群、変換器指紋は5種。境は SpeedTree7Billboard の GBuffer の include 追加。5版とも代表3工程まで | 本表に新規記録。各版全件・Player は追加検証待ち | 版別条件・実測ローカル |
| Grass アダプターの適合と負の操作 | `bc0fcb0e…` の6.6.9〜6.6.12、各 Editor revision | `formal-results-bc0fcb0ee6c4/manager-ui/<版>/evidence.json` と `qualified-grass-adapter-data-receipt.json` | [CoreAcceptance・反復の台帳][ledger] 内「UnityUpgrade の Manager 操作証跡」（ローカル） | ゼロ件・複数・未対応で停止し、入力の不変を照合 | 旧候補の4版で各3停止条件。6.6.12 の通常 Grass は設定不足で停止。入力を補った隔離コピーで4版とも変換・復元。新署名の証跡への流用は不可 | 本表に新規記録 | 操作手順・候補別の結果ローカル |
| 隔離終了が確定しないときの再開 | 11月の Grass と12月4日の別ジョブ | `UrpPreconverted/grass-terrain-matrix-20261120/recovery-preflight-20261123.json`、`grass-baseline-recovery-20261204.md`、`gpu-recovery-release-receipt.json` | [BackgroundOpsIsolatedRenderAdapter・不変条件と設計][broker] | 所有 Job と専用 desktop の終了を照合 | 11月は OS 上の資源不在でも解放許可なし。12月の `29586615…` は初期記録で Quarantined、その後の receipt で両 owner 世代・Job・desktop を照合し Abandoned。異なるジョブの結果を混ぜない | 本表に新規記録 | 隔離契約掲載済／終端照合ローカル |
| 比較シーンからテストへ渡す品質設定 | UTF 1.8.0、Lunar の一時パイプラインを使う Editor | `DecalSwitchDesign/20261119-stages` の `quality-guard-control.md`、`06-quality-before-repair.json`、`06-quality-after-repair.json`、`06-quality-dirty-{neutral,lunar}.xml` | [DecalHypotheses・実行記録](../../VerificationArtifacts/DecalHypotheses.md#実行記録) | 診断後に QualitySettings のファイルを照合 | 修復の前後でファイル SHA は同一でも、実行中の PC High のパイプライン GUID は一時値 `f54cf9a8…` → `268f94cf…`。中立シーン／Lunar のテストは各1件合格。終了時にディスクと実行時の両方を採取する根拠。保存した native 呼出元は未確定 | 本表に新規記録 | 設定復元の記録掲載済／実行中 GUID の対照ローカル |
| 土星の輪の浅い視線角での遠景被覆 | SolarSystem Editor Play、動画の8.00／8.05／8.50秒に対応する固定姿勢、4〜12 km | `SaturnRingAcceptance/20261031-153722-grazing-material/grazing-validation.json`、前後の画像・EXR、`editmode-217.xml` | [SaturnRingDistanceRendering・浅い視線角の遠景接続][saturn] | 物理 ray と環面で遠景被覆を求め、近中景の不変を確認する方法 | 元の3姿勢は全て0%。修正後は順に92.48／88.83／93.17%、遠景を除いた近中景の画像差は0。Editor の固定姿勢に限定 | 本表に新規記録 | 方法掲載済／3姿勢の値ローカル |

## 調査範囲と残件

- 12月4〜6日の手書きメモ、結果 JSON、試行履歴、凍結した診断コード、画素、代表の Editor ログ・回帰 XML を照合した。過去の `CoreAcceptanceCleanProof`、`AcceptanceIteration`、`AcceptanceMigration-20261204`、`SampleProjects`、`DecalRendererSwitch`、`DecalBrgDraw` と上表の個別 Run までさかのぼった。旧 Run の移転前の絶対パスは Run ID とファイル名で現チェックアウトに対応付けた。
- 12月の署名済み候補の旧全件 Run では、代表3工程の後、grass・base・cinemachine・cmnosprite・cmnosprite660 が Passed、convdecal・convfplus が Failed。メモリ保護による取消で全サンプルの集約は完了せず、Player は NotRun。新しい正式 Run `20261206-668-full-d48e8f02-c` はこの棚卸しとは別に進行する。進行中の判定は Run 自身の report、試行履歴、終端記録を優先する。
- 未確認は通常復元の内部描画順、過去に床が欠落した瞬間の実イベント、署名後の5版すべてでの Manager 3経路の回数と全29サンプル・Player の最終結果。全保存ログの全行、全画像、別テーマの Saturn Gas・DirectStorage・Virtual Geometry の全履歴、試験コピーやバックアップ内の複製文書は精査対象外とした。
- 掲載差を再確認するには `git diff --name-status aa8dbd8fe 9435db599 -- Docs Documentation` でファイル差を取り、対象ファイルは `git show <commit>:<path>` で該当節を照合する。開発用 Markdown でこの区間に新規追加されたのは、`Plans/0.1.0` の PageDesignRepoPrompt、UserDocumentation、UserDocumentationFindings、VersionedUrpRebuildPrompt、`PublishedSites.md`、設計記録 20261203-0300-rendering-product-boundary と 20261204-1130-urp-patch-activation の7文書。既存文書の更新は Architecture、CoreAcceptance、GrassIndirectDrawConversion、VersionedConverterIsolation、Docs の README、設計記録 20261119-urp-supply-and-apply と 20261125-1200-experimental-package の7文書。たとえば周回1、デカール、Resume の既存記述は掲載済み。`DevelopmentDocs/CoreAcceptance.md` は掲載版にもあり、Base・LargeWorld の撮影手順がローカルで増えた。`Documentation/ja/02_UserGuide/omni-manager.md` は掲載版にファイル自体がない。

[lap]: ../0.1.0/OmniUrp668ReleaseAcceptance.md#周回1-release-d1-36fb34d3-signed-pipe012026-11-11日本時間
[grass]: ../0.1.0/OmniUrp668ReleaseAcceptance.md#現行-core-の証跡引き継ぎ
[capture]: ../../CoreAcceptance.md#描画差分の切り分け
[steps]: ../../CoreAcceptance.md#工程と証跡
[release]: ../../CoreAcceptance.md#候補の受取証とリリース判定
[ledger]: ../../CoreAcceptance.md#反復の台帳と実行前の計画
[direct]: ../../CoreAcceptance.md#共有ブローカーなしの-windows-実行
[lighting]: ../../OmniUniversalInvariants.md#描画と照明
[verify]: ../../Verification.md#証拠の原則
[probe]: ../../Verification.md#light-probe空間診断
[decal]: ../../VerificationArtifacts/DecalHypotheses.md#2026-11-18-標準列だけ床と投影が消える実験1
[replay]: ../../VerificationArtifacts/DecalCaptureReplay/README.md
[large]: ../../VerificationArtifacts/UnityPatch/20261206-LargeWorld/README.md
[pixels]: ../../VerificationArtifacts/UnityPatch/20261206-LargeWorld/comparison.json
[fog]: ../../CurrentWork.md#logswitch-001-プロジェクト全体対数の画面が標準と違うcockpitは解決残りは範囲を特定済み
[pilot]: AcceptanceIterationReduction.md#実装検証状況
[broker]: BackgroundOpsIsolatedRenderAdapter.md#不変条件と設計
[saturn]: ../0.1.0/SaturnRingDistanceRendering.md#浅い視線角の遠景接続
