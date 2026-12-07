# VG 移行のオフライン作業の受け渡し

2026-10-25。上位仕様は `VirtualGeometryNaniteMigration.md`。移行全体は未完了。共有index・N=8/16/64対応の57ファイルに続き、GPU選択・圧縮・GPU生成の基礎87ファイルもAssetsへ適用し、既存Editorで検証した。微小角の共通helperも追加した。GPU選択のlive統合は未了だが、GPU生成と混合12 B/接地32 B poolは通常のHeightTerrainSourceから明示指定で使える。非同期完了管理10ファイルに続き、通常の地形のGPU生成6ファイル、さらに可変格子のストリーミングとGPU係数を接続する10ファイルも適用した。コミット・公開なし。

2026-10-25 20:29:55 JSTの期限で一旦停止し、その後ユーザーが目標をactiveに戻して再開した。新しい停止時刻の指定はない（`Temp/GeomorphVerification/timebox.json` に前の枠を保存）。Native検証でもEditorを終了・再起動せず、別Editorを起動していない。SolarSystemの撮影後に引き渡しを受け、検証後はPlay停止・CosmicScaleの未変更Scene・N64/共有index OFF/pool3072へ復元し、撮影担当へEditorを返した。以後のAssets適用・Editor操作は次の引き渡しを調整する。

## ステージの構成と確認結果

結果の正本フォルダ: `TestResults/Geomorph/20261025-135846/`。

今回の再コンパイル付近ではUnityの `m_DisallowAutoRefresh >= 0` assertionが6件出た。テスト失敗はないが、編集バッチとDomain Reloadの原因は未切り分け。ログ行を `gpu-lifecycle-native-evidence.json` の `environmentObservations` に残した。生成の正しさやShaderの警告とは区別する。

`migration-acceptance-checkpoint.json` に元の要求13項目と未完了・未検証の範囲を記録した。現行Assetsは既定N64・従来描画を維持し、明示的にN8/16と共有indexを選べる。予算倍率も適用済みだが既定Fixedで、実測値の自動報告は未接続。オフラインや一部Nativeの成功を、移行全体の完了とは扱わない。

| ステージ | 用意したもの | Editor外の成功 | Unity/GPU実行 |
|---|---|---|---|
| 共有index＋粒度 | Layer/RenderFeature/Importer、N=8/16/64のpool・CPU生成・morph・接地・可視index予算 | CPU85ケース、DXC7エントリー | 適用済み。専用28件すべて成功。N64画像・N8の容量圧迫時の動画あり |
| GPU選択の基礎 | 96 bit key、slot世代、子4つの準備、安定prefixによる1回の分割、アンカー位置、常駐表の差分とscatter | CPU44ケース、DXC14エントリー | 基礎15件に続き実snapshotの誤差/分割1回/子の実要求11件も成功。全階層の制御と自動描画は残る |
| GPUの誤差優先採用 | 分割/不足要求の境界誤差をhistogramで選び、同値は入力順 | CPU参照7＋既存frontier15、DXC/FXC10エントリー | 6ファイル適用済み、Unity D3D12でVG702/失敗0/計測skip1、streaming249成功。単独ハードウェアD3D12で65,537 nodeまで10ケース成功 |
| GPU描画record/count | アンカー/slot cache→64B record→GPU countのcull/indirect引数、Graph API | Logical936組、単独D3D12の公開939/拒否15/cull954、CPU ABI1 | ステージ。接地原点bit一致、N8/16/64を確認。Graph/sourceの実配線・寿命・映像は未受入 |
| 12 B頂点 | slot相対位置unorm16、八面体法線、flag、CPU/HLSL codec | CPU7ケース、DXC1エントリー | codec GPUに加え混合poolとGPU生成出力もNative確認済み。実映像/性能/WebGPUは未受入 |
| GPU高さ生成 | 中心差のbicubic、安定なノイズ差、球面頂点・法線・skirt・boundsのkernel | CPU28ケース、DXC3エントリー | 基礎GPU8件に加え共通入力とlive sourceの対象14件も成功。Streamingも可変格子と係数まで接続済み。デモの既定配線は残る |
| 非同期完了管理の接続 | lease、ClusterSource入口、Layerの世代・接地・boundsとの連携 | CPU21件成功 | 適用済み。CPU21・Component10・実dispatch/readback GPU2・更新後生成GPU4が成功（現在の全VGに含む） |

4つを同時に組んだRuntime/Editor/TestsでCPU164件が成功し、微小角修正後にも再実行した。実GPUは共有index28件とGPU基礎24件が別々の実行で全成功。初回のGPU基礎23件は3失敗だったが、組込みtan/sinの微小角のゼロ化を実測し、共通多項式と回帰1件を加えて解消した。証拠は `indexed-native-evidence.json`、`gpu-foundations-native-evidence.json` と各XML。初回全VGは473件=467成功/5失敗/1skip、試験前提の修正後の限定28件は全成功。完了管理適用後の全VGは608件中607成功・失敗0・スキップ1（明示的に有効化する粒度計測）で完了した。更新後の要求番号のGPU書戻し4件を含め、完了管理の対象36件もすべて成功した。これらは別実行を足して件数を水増しせず、`gpu-lifecycle-full-vg.xml` の実行名で確認する。

GPU選択round基礎段階の正本は `gpu-round-full-vg.xml`（VG693成功・失敗0・計測用スキップ1）、`gpu-round-streaming.xml`（249全成功）、`gpu-round-native-evidence.json`。待機fast pathも含むNative再実行が成功した。GPUのE1/E2・可視性判定→分割1回→実Layerの子の要求を接続し、追加11件が成功。最新source/XMLは `gpu-round-handoff.zip`。前段のオフライン状態は `gpu-round-pending-handoff.zip` に固定する。前段の実slot/ready差分接続と読取り保護8件は `residency-live-native-evidence.json`、`residency-live-handoff.zip` に固定する。GPU生成出力の接続時点は `packed-gpu-native-evidence.json` に固定する。GPU生成からbatch分のscratch→圧縮pool→世代確認→readyまで接続した。noise/実データ、接地bit一致、Rebuild、不正入力、boundsを含む追加10件が成功。前段source/XMLは `packed-gpu-handoff.zip`。前段の混合pool15件と実Graph smokeは `packed-live-handoff.zip` に固定する。前段のCPU生成Sceneは未収束で、2写真は品質/性能比較に使わない。新たな同条件写真・動画・性能の受入は未了。旧XMLとhashを現在のsourceへ付け替えない。

既定N=64のpageは、Assetsの旧実装を別assemblyで直列化した380,628 Bの基準と同じSHA256だった: `0c61b6325ff95e23f88f5f0e33ee60aaf2a854b1d401776b58ba356326fd4099`。この一致だけでshaderや画像の不変を証明しない。

## レビュー用patch

`migration-offline-staged.patch`（144ファイル）は適用前の比較用であり、現在の作業ツリーへ再適用しない。Indexed57ファイルはすでに適用されているため、元のbase hashを要求する `Build-VgMigrationPatch.py` は現時点では拒否するのが正しい。基準を強制的に書き換えない。

`remaining-gpu-staged.patch`（87ファイル）も適用済みで、現在のAssetsへ再適用しない。元のpatchの後に微小角helperと追加回帰を入れた現在のhashは `gpu-foundations-native-application.json` を参照する。これはliveのGPU選択・生成の統合ではない。

既存の他セッションの差分の上へ最小変更として作っている。適用前にはbuilderを再実行し、baseが変わっていればその差を読んで統合する。コピーやrestoreで上書きしない。Moon/SolarSystem等の他所有ファイルを新たに編集しない。

再検証は `Tools/Invoke-VgMigrationOffline.ps1`。単独の検証は `Invoke-VgIndexedOffline.ps1`、`Invoke-VgGpuSelectionOffline.ps1`、`Invoke-VgPackedOffline.ps1`、`Invoke-VgGpuGenerationOffline.ps1`。これらはEditorを操作しない。

適用前の `migration-offline-patch-manifest.json` は元の51ケースの記録として保持する。現在の統合コンパイルは追加回帰を含む52ケースで、各fixtureの実行結果は上記Native XMLにある。新規テストだけの成功で全体の回帰成功とは扱わない。

## Temp整理への備え

現在のGPU生成接続は `gpu-live-handoff.zip` にソース・Native XML・hash・試験のframe修正・入力準備の計測を保存した。全entryを読み戻してhash一致を検査済み。これは現在の実装の受け渡しであり、WebGPU・画像・性能の最終受入ではない。


`offline-handoff.zip` はIndexed適用前に保存した固定スナップショットで、現在の適用済み状態を表さない。ステージソース、適用用mirror、比較用baseline、Tools、当時の文書・検証結果・角の画像と動画を含む。baselineは他セッションの差分を含む比較用複製で、適用先ではない。現在のソースハッシュ・Native XML・写真・動画は `indexed-native-application.json`、`indexed-native-evidence.json` と `NativeIndexed/` を参照する。古い一括patchやarchiveで現在のAssetsを上書きしない。

完了管理の適用前のステージは `gpu-lifecycle-staged.zip` と `gpu-lifecycle-offline-verification.json` に保存した。現在は10ファイルを適用済みで、同じpatchを再適用しない。適用記録は `gpu-lifecycle-native-application.json`、結果は `gpu-lifecycle-native-evidence.json`。全entryのhashを読み戻して確認済み。`Tools/Invoke-VgGpuLifecycleOffline.ps1` で現在の基盤と組んだコンパイル・CPU21件を再実行する。10ファイルのpatchには要求番号のGPU書戻しと、そのNative4件の更新も含む。`cluster-source-base.json`、`layer-source-base.json`、`wire-base-hashes.json` と実際の5つの既存ファイルを照合し、他の差分が増えた場合は統合してから適用する。

再開時は作業ツリーを一括上書きせず、まず別の場所で差分を確認する。既存project/LibraryとUnity 6000.6.6f1の参照が必要で、単独の配布packageではない。時間枠の再承認時は `timebox.json` を更新し、期限切れガードを黙って外さない。

## 判明した制約

- 同じ交点のE2に別々の親中心法線を使う不一致は、点自身の法線を使う修正を適用した。
- 接地や親未準備でmorphしないCellの固定を、同階層の隣へ伝える修正を適用した。3階層の角の競合は別に解決する必要がある。
- 辺のLOD差1でも、3階層の角で1段の親だけを読むmorphは競合する。参照実装の12ケースと合成映像は `VirtualGeometryGeomorphContinuity.md`。製品の均しへ未接続なのでスカートは残す。
- アンカー下10段のfloat模擬は、試した子階層74までは最大0.000704 quadの誤差。階層94でLogicalの個別な子中心との差が最大1.958 quad。安定なdoubleの差の式との比較は最大0.000626 quadだった。全域での精度と接地の一致は未解決。
- 常駐表全再構築は約12 ms。千件を入れ替えてpacketを作るCPU測定は約1 ms、約103 kBのscatter転送候補となった。GPU転送、fence、実frame時間は未測定。1つのbuilderは1つのGPU表向け。現在のLayer接続ではconsumerごとにbuilder/ackを分ける。
- 12 B形式は、試算69,300 slot×117頂点で頂点97,297,200 B、bounds2,217,600 B。実場面での収容の証明ではない。別boundsで同一点を圧縮する診断で約0.00001594 mのずれが出るため、スカート無しの水密性やCPU接地のbit一致を宣言しない。
- 非nullの `CellHeights` とN≠64は、`IPlanetGridHeightSource` を持つ供給元だけを受け入れる。固定67×67の旧契約の配列長だけを変えて使わない。StreamedCellHeightSourceは実際のframeと格子数からprimary tile・halo・物理的な頂点間隔を解決する。N=8/16の契約とGPU係数は接続済みだが、Moonの材質変位・色tileとの統合と担当調整が残る。

予算倍率の契約・応答・未検証範囲は [VirtualGeometryLodBudget.md](../0.1.0/VirtualGeometryLodBudget.md)。選択とgeomorphへ同じ有効閾値を渡し、基準値を書き換えない。既定は固定モードで、現場面への自動調整は未接続。

## 元の依頼に対して残る作業

1. 共有index用の実描画数・容量・メモリ・時間の診断を接続する。以後も他セッションのEditor利用と差分を確認する。完了管理の対象36件と全VG608件の実行は完了している。
2. 角・辺・cube面の連続性と接地保護を製品の選択へ接続する。参照oracleのO(N²)処理を毎frameへ持ち込まない。スカートを外すのは実地形での確認後。
3. GPUの誤差・相対bounds・視錐台/地平線・ヒステリシス・分割1回と実要求readbackは接続済み。全階層のcontroller、優先度整列、描画完了までのslot保護とGPU描画recordを続ける。CPUのnodeごとのLogical/Display準備と全候補readbackは検証用で、最終frame経路へ残さない。Display写像自体/HZBとWebGPUを別途確認する。
4. 明示指定のGPU高さ生成は接続済み。ストリーミングのbicubicも共通入力へ接続済み。次に材質変位と色タイルを接続する。増幅層・帯域・画素陰影の分離はCPU供給元に従い、接地移動後のCPU bit一致もNative成功。映像・性能は未測定。Moon担当と調整するまではMoonの新経路はoff。
5. 圧縮poolと頂点入力、親のmorphのdecodeを接続する。可視recordを選択分だけへ詰める転送は適用済み。WebGPUの4 ms予算に照らし、実転送・追加のslot lookup・全Camera/passを測定する。N8の複数Camera+接地は16,384 slotで容量不足だった。待機延長で合格としない。
6. 予算に応じた全体LOD倍率とヒステリシス、固定測定モードは適用済み（CPU倍率10ケース・球全体の被覆12ケース、Layer境界のNative1ケースも成功）。計測所有者の接続と環境別既定値は実測で決める。建物のbox volumeによる切り替えと出入口の先読みも、承認済みの設計範囲として残る。
7. stand8/cm5/look60/crouch15、TargetPixels4/2/1、他のVGデモ、D3D12/WebGPUを同条件で撮影・録画し、穴率・描画数・三角形/画素・待ち・メモリ・fpsを比較する。小三角形のsoftware rasterは、その後に再評価する。

## 合成の角の画像・動画

`CornerVisuals/corner-gap-before-after.png`、`corner-skirt-on-off.png`、`corner-gap-orbit.mp4`（6秒、30 fps、180 frame）。実際のCPUメッシュ生成とmorphの合成入力をオフライン描画したもの。現在のUnity場面、Moonの実際の隙間、GPU、fpsの証拠ではない。

非定数の合成高さを実builderで作る別のCPU幾何6ケースも成功した。N=8/64、固定接地、cube面境界、予算上限を含み、共有点のidentityは112 bitのcube領域で独立に判定した。参照cut整合後の最大相対差は約0.00000692 quad。参照12ケースとこの6ケースは、統合164ケースとは別の実験として数える。`corner-geometry-offline-verification.json` を参照する。

## 最新の診断接続（2026-10-26）

共有indexのForward後に同じGraphから40 Bの引数を非同期取得する。frame・選択数・格子/skirt別instance数と提出三角形数をCamera別に公開し、旧index容量の古い値を混ぜない。実GPU4件とCPU15件、実CosmicScaleのN64/4 pxの描画で確認済み。有限値判定の10件は変更前後とも失敗statusで成功しており、誤公開の再現と主張しない。指数bit判定への変更後、生成kernelの3警告は再発しなかった。

Editorログには以前からのauto-refreshカウンターassertionが残る。直近の観測は全ログ272件、初回行27582で、本変更前から存在する。生成kernelの警告と同一視せず、Editor連携基盤の未切り分け事項として残す。Editorを再起動して隠さない。最新のコンパイル成功は行84502、最後のC#エラーは古い行55139。

## 混合poolの接続（2026-10-26）

22ファイルの適用は `packed-live-native-application.json`。N8/16・共有indexの明示modeで非接地12 B、接地/CPUアンカー32 Bを保存し、親morphを共通loaderへ接続した。GPU slot表64 Bと別枠もbinding予算へ含め、旧32 B全poolを同時に常駐させない。Native追加15件が全成功。最初のComponent3件の失敗は試験が要求割当を呼ばなかったためで、TouchPinned→FlushRequests→生成へ修正した。Runtimeの制約は緩めていない。

N8/32,768 slotのGPU頂点記憶は従来122,683,392 B→混合78,774,304 B。別途、撮影時のCPU正本は11,089,728 B。69,300 slot＋接地別枠8,192の実buffer確保はword127,968,048 Bで128 MiB binding内、slot表込み132,403,248 Bだった。ただしGPU確保量と実作業集合は別で、1 pxやWebGPUの受入ではない。

実CosmicScaleのCPU生成は約188秒のsamplingでも未収束。非圧縮と圧縮のcutは異なり、三角形数/fps/画質差の改善とはしない。主cameraのほか俯瞰もCPU選択/準備が大きく超過している。GPU選択・GPU生成を接続し、同条件の収束した写真と動画を改めて測る。現在はPlay停止・Scene未変更・N64/共有index/圧縮OFFへ復元。

現在の誤差優先採用の正本は `gpu-priority-unity-evidence.json`、`gpu-priority-visible-full-vg.xml`（702成功/失敗0/計測skip1）、`gpu-priority-visible-streaming.xml`（249成功）。テストの再構築snapshotをyield前に取る修正と、VGのfixture指定コマンドを追加した。GPU描画record/Graphの9ファイルは適用し、import入力契約と試験の後始末を修正。UnityのGraph2件、全VG705成功/失敗0/計測skip1とstreaming249成功を確認した。正本は `gpu-records-unity-evidence.json`。全階層controller・既存RenderFeatureの自動接続・映像と性能の受入は未了。

## 実Layerのgeometry差分供給（2026-10-26）

`PlanetGpuGeometryJournal` と `PlanetLayerSource.GpuGeometry`、readiness/接地/解放への最小hookを6ファイルで接続。初回以外は変更slotと直接の子だけを更新し、旧ackと別consumerのackを区別する。GPU生成→CPU接地→実sourceのmetadata→GPU recordのbit一致を確認した。全VG715成功/失敗0/計測skip1、同じRuntimeのstreaming249成功。正本は `gpu-geometry-unity-evidence.json` と `gpu-geometry-full-vg.xml`。GPU patch適用・全階層controller・描画完了までのslot寿命・通常RenderFeatureの自動接続と映像/性能/WebGPUは未了。

## geometry差分のGPU適用（2026-10-26）

`PlanetGpuGeometryGraph` と4 kernelのcomputeを追加し、実sourceの試験もdelta→GPU表→recordへ変更した。CPU72 B packetを18 uintへ明示転送する。全件検査後だけgeometry/readyを更新し、失敗時は選択stateの公開を禁止する。初期化・一部・空更新と7種の拒否をUnityで確認。現在の正本は `gpu-geometry-upload-unity-evidence.json`、`gpu-geometry-upload-words-full-vg.xml`（717成功/失敗0/計測skip1）、`gpu-geometry-upload-words-streaming.xml`（249成功）。GPU資源の所有/描画後の退避、全階層controller、通常RenderFeatureへの接続と映像/性能/WebGPUは未了。
