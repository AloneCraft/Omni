# SampleProjects の配布パッケージ受入

元の `SampleProjects/<name>` と既存の `omni_*` を変更せず、実際のtgzを専用プロジェクトへ導入する。Unity 6000.6.8f1（`ProjectSettings/ProjectVersion.txt` が正本で、`run.py`直接実行の既定Editorもここから導く）、URP 17.6.0を使う。Shaderの機械判定と、実描画の確認は別の結果である。

これは固定環境の受入harnessである。`G:/Unity/6.3/SampleProjects` の全入力・版別リハーサルの対象範囲と実行入口は、そのフォルダーの台帳・現行設計・版別adapterに従う。このharnessの既定12件や環境の正規化を、全入力や異なるUnity/URP版の受入へ読み替えない。

## 入力の照合と検証用コピーの整備

入力は直接の`<name>`配置、または`_maintenance/samples.json`の一意な登録pathから解決する。登録pathがサンプルrootを外れる場合は拒否する。複製の整備処理へ原本そのものを渡した場合も拒否する。

既知のCockpit `Skybox3D.cs`には、RenderGraph経路が未初期化のstatic配列へ書き込む元サンプルの不具合がある。指定の元SHA-256が一致する場合だけ、検証用コピーで2配列をfield初期化へ変更する。標準の観測前に適用し、Omni導入後と標準復元後も同じ修正を使う。原本は保持し、元／修正後Hashと理由を`results/<name>/source-normalization.json`へ記録する。別内容の顧客コードを推測で書き換えない。

`convfplus`等のconversion caseは、検証する既存Pipeline Assetを`Assets/OmniAcceptance/case-configuration.json`で明示する。全QualityとGraphics既定へ同じcaseのAssetを設定し、各段階の`*-pipeline-normalization.json`へ残す。これは検証条件の決定であり、原本にその既定設定が保存されていたという意味ではない。未設定時のアルファベット順のAsset選択をForward+やSSAOの検証証拠にしない。宣言Assetが存在しなければ停止する。対応外専用caseを正常変換の成功期待対象へ自動追加しない。

## 実行

Python 3.11以降を使用する。標準との画像一致の計測（sample_visual.py）は標準ライブラリで動く。比較 GIF の書き出しと画像分類（image_report.py）には Pillow と Windows のメイリオが必要。一覧画像の作成には NumPy も必要。Unity、各サンプル、共通BackgroundOpsはこのマシンの既存インストールを使う。

`unittest discover -s Tools/SampleProjectAcceptance` では、実コーパスの変換ランナーを使う回帰も実行する。コーパスがリポジトリの隣の `SampleProjects` 以外にある環境では、受入設定の `corpus` と同じ場所を環境変数 `OMNI_ACCEPT_CORPUS` に指定する。この回帰は Unity を起動せず、実行時に凍結されるハーネスが対象外判定、シーン固有の観測、状態復元の規約を保持することを確認する。

標準と対数の画像一致（変換・再変換・対数再適用）は、`visual-policy.json` の RGB 画素数と `perceptualLimits` の両方で判定する。Unity の SDR sRGB 撮影を画素ごとに CIEDE2000 で比較し、ΔE₀₀ が 1・2・5 以上の画素割合、全画面平均、最大値をそれぞれ集計する。2026-12-08 に確認した6組の各指標の最大値が共通上限で、上限と同じ値は範囲内とする。標準の再現性と標準復元は RGB で確認する。利用者が許容した境界差は `visual-policy.json` の `perceptualMaximumAllowances` に記録し、指定のサンプル・撮影枠・解像度・座標・標準と対数の RGB 値が一致する画素に限り、ΔE₀₀ の最大値から除く。`editorEnvironment` がある記録は、その Unity と URP の版だけに使う。標準が起動ごとに揺れる画素は、同じ座標に確認した色の組を複数書ける。適用座標と補正前の最大値は `maximumAllowance` に記録する。

許容設定の `editorEnvironment` は、導入直後と比較工程の両方で Unity と URP の版が一致した場合にだけ適用する。6000.7.0f1／URP 17.7.0 の `convdecal` の Lit は確認済みの7画素に限る。6000.6.12f1／URP 17.6.0 の `Universal3Dsample` の TerminalScene は、両工程に `PC_High` と `MainCamera` の記録があるときの (271, 203) に限る。どちらも 640×360 の Editor 撮影で、座標と標準・対数の RGB の組が一致した画素だけを対象とする。RGB の集計、ΔE₀₀ の平均と割合、標準復元、Player の判定は変更しない。

いずれかの色差上限を超えると、受入結果は人の確認待ちとして停止する。`visual-parity.json` の該当工程に今回値・上限・超過量を記録する。不合格の比較工程では、可逆の比較 WebP の相対パスを `comparisonImage` に記録する。書き出しに失敗した場合は `comparisonImageError` に理由を記録する。WebP は標準・比較対象・差分4段階の計6フレームを順に表示する。差分の3段階目は記録済みのRGB判定閾値を超えた画素を示し、超過0画素も同じコマに表示する。表示用の差分は未補正の画像から計算し、採点値と閾値は画像下に併記する。保存済みの撮影から不合格 WebP を出し直す場合は `sample_visual.py <サンプル結果フォルダー> --write` を実行する。合格工程も含めて出力する場合は `image_report.py --formal-visual <visual-parity.json> --policy <Runのvisual-policy.json> --all-steps --output <新規出力フォルダー>` を使う。

閲覧用ギャラリーでユーザーに判定を依頼するときは、既に公開した対象を `image_report.py --gallery-user-review <閲覧ルート> --image <WebPからの相対パス>` で指定する。拡張子の前に `-ユーザー判定待ち` が付き、閲覧台帳と公開リンクも更新される。RGB・色差の機械判定はそのまま記録する。ユーザーの判定を台帳に記録した後は、同じコマンドに `--clear-pending` を付けて待ちの表示を解除する。`--dry-run` で変更後の名前と画像の SHA-256 を照合できる。

FlipbookBlending の時刻差を調べる同期診断では、同じカメラ姿勢・シードで 60 Hz のシミュレーションを同じフレーム数まで進め、標準・対数の映像を交互に4回ずつ再生する可逆 WebP を `WebP/いくつかの手法` に出す。映像の時刻表示はシミュレーション時刻で、再生画像は5フレーム間隔の12 fps とする。`flipbook-playback.json` にフレームごとの撮影元・ハッシュ・条件と、同じ時刻および前後にずらしたときのRGB閾値超過画素数を記録する。前後の比較は全オフセットで参照フレームがそろう範囲で行う。この映像は描画差の診断用で、正式合否は既存の受入記録で確認する。

`image_report.py --deduplicate-gallery <閲覧台帳とWebPフォルダーの親> --dry-run` で、閲覧用の重複を確認する。`--dry-run` を外すと、正式受入のシーン比較では同じ撮影枠で標準・対数の両方のRGBとファイル名上の判定が一致する組を1件にまとめ、重複分の元ファイルを `履歴・診断WebP/同一画像` に保存する。記録上の時刻やカメラが異なる正式受入の組は保持し、シーンごとの判定も台帳に残す。

VFX の個別展示は、自動出力時にも同じ候補・展示・工程・シードおよび実測カメラ姿勢を照合する。旧版の標準画像と新版の標準画像、旧版の対数画像と新版の対数画像をそれぞれ比較し、両方が既存のRGB・色差基準内に収まると1組にまとめる。機械合格を優先し、機械判定が同じ場合は撮影が新しい方を表示する。時刻が異なり描画に有意な差がある条件は両方を表示する。画素数と色差を `webp-duplicate-aliases.json` に記録し、旧版の元画像と採点は履歴から確認できる。

共通stateは `D:\CodexBackgroundOps`、専用mailboxは `<Omni>/UserSettings/BgoMailboxSampleAcceptance`。mailboxが未登録の場合は、通常ユーザーの承認された実行環境でBackgroundOpsの `register-mailbox --state D:\CodexBackgroundOps --mailbox <絶対パス>` を明示実行する。別stateや未対応Editor adapterへ自動fallbackしない。

```powershell
# Core単独の正式な出力経路。一括のCore+Demos出力とは結果を分ける。
dotnet run --project Developer/Omni.Developer.Cli.csproj -- release build core --version 0.1.0 --out TestResults/SampleProjects/package/dist

# 最初はEditor内の短いGate。その後、同じソースの最終受入でPlayerを含める。
./Tools/Invoke-OmniSampleProjectAcceptance.ps1 -RunId sample-native -Samples outline `
    -PackagePath TestResults/SampleProjects/package/dist/Omni-0.1.0.tgz -StopAfter convert -Background
./Tools/Invoke-OmniSampleProjectAcceptance.ps1 -RunId sample-final -Samples outline `
    -PackagePath TestResults/SampleProjects/package/dist/Omni-0.1.0.tgz -StopAfter build -Background

dotnet run --project Developer/Omni.Developer.Cli.csproj -- acceptance summarize TestResults/SampleProjects/sample-final
```

`-Samples`を省略すると全12プロジェクトが対象。既定の作業用複製は `D:\CodexTemp\OmniSampleAcceptance/<RunId>/projects`、証跡と凍結したtgzは `TestResults/SampleProjects/<RunId>`。`-WorkRoot`で専用SSD領域を明示できる。既存の専用複製は閉じた状態でのみ再利用する。`-SeedProject`はAI実験用に今回の複製をさらにforkするときに使い、古いLibraryは複製しない。

manifest指定を上書きするembedded URP/Shader Graph/VFXパッケージは、今回の複製内で `AcceptanceOriginalEmbedded`へ退避する。元サンプルは保持する。依存バージョン、退避したpackage、実際のUPM解決先は証跡に残す。

## 観測と制約

TerminalScene の Editor 画像は、MainCamera のシェーダー時刻を 1 秒に揃えて撮影します。標準、対数、再変換、標準復元、対数再適用で Oasis のホログラムを同じ位相で比較し、`captureNotes` に撮影時刻を記録します。

WaterEffectBuffers はPlay ModeとWindows Playerの通常フレームをシェーダー時刻1秒で撮影します。水面と遮蔽物の有無を切り替え、対象カメラの対数状態、表示への寄与、再表示、標準との画像差を照合します。Windowsの標準版は専用コピーを標準へ戻してビルドします。標準・対数の各6条件で、撮影ファイル、カメラ、撮影条件、シェーダー時刻と影の前後の時刻設定を記録した `.clock.json` を照合してから画像を採点します。時刻の証跡が欠ける条件は判定不能とし、結果を `water-player-pair.json` に保存します。

VFX の URP 学習シーンは、Editor と同じシードでエフェクトを1秒分シミュレートし、Windows Player の通常フレームで表示・非表示・復帰を撮影します。6フレームの粒子数、TAA 履歴のリセット、カメラとシェーダー時刻を照合し、粒子を隠すと画素が変わり、再表示で元に戻ることを確認します。Windows の判定は対数版 Player 内での撮影です。標準と対数の画像比較は Editor 工程で行います。

展示を一括撮影する Editor の診断では、発生時刻の境界で標準同士の粒子数が変わる場合に `captureStandardAlternates` を指定できます。導入前は指定順の候補フレームを同じ Play Mode で撮影します。導入後は導入前の表示検査を通った条件を同じ順で撮り、標準同士の画面と粒子状態が一致する最初のフレームを対数化・再変換・復元・再適用に使います。試したフレームと採用できなかった理由は `vfx-batch-summary.json` の `standardAttempts` と各撮影の判定に残します。

保存済みの標準撮影を再利用するときは、工程ごとに展示の組み合わせと巡回順、各展示の視点・フレームなどを、保存した `*-vfx-batch.json` と照合します。展示を絞った場合や順番を変えた場合は、条件が変わった標準工程から撮り直します。再利用した工程と撮り直した理由は `vfx-batch-summary.json` の `standardReuse` で確認できます。

見え方が異なる複数のフレームをそれぞれ採点する場合は、展示の `captureEachFrame` を有効にします。`frames` に列挙した各時点を、同じ Play Mode 内の独立した撮影条件として扱います。標準側で撮影が成立した時点は、そのフレーム数で後続工程へ進みます。各時点の判定と、撮影が成立しなかった理由を `vfx-batch-summary.json` に残します。

`TexIndexAdvanced` の筆跡深度を調べる隔離撮影では、前面と背面の生成シェーダー、および対照シェーダーの SHA-256 を照合してから、対数側の両出力を一時的に差し替えます。通常、既存のラスタ深度を `SV_Depth` に書く対照、画素位置で対数深度を再計算する対照を、同じ時刻・シード・画角で撮影します。比較ごとに生成シェーダーを復元し、比較の前提と測定結果を `brush-stroke-control.json` に記録します。

`BasicTexIndex` の隔離診断では、フレーム間補間が無効な生成出力に対し、Omni の透視補間用の W 補正だけを外した対照を撮影します。標準同士の再現性と対数側の撮影条件を確認し、ユーザーが合格とした比較画像とも照合します。

Grass は標準復元側と対数再適用側を通常の Windows Player として別々にビルドします。各 Player では固定した風設定で、草の描画・カメラ深度・想定した描画モードを確認し、草と影ありの2枚、草あり・影なし、草と影なし、復帰後の画像を保存します。影は草あり同士、草本体は影なし同士で比較します。対象の寄与や安定を観測できなければ判定不能とし、状態の復元不一致は失敗とします。

正式な Editor と Player の採点では、各画像のカメラ・シェーダー時刻1秒と、撮影フレームで草が影を落とす設定を照合します。主光源の影が有効で、草が影を落とすのは通常・同条件の再撮影・復帰の3条件です。影なし・草なしでは草の影が無効である必要があります。描画時に記録したカメラのアスペクト比が、各対照および標準・対数の間で一致することも確認します。証跡が不足した条件や画角が一致しない組は判定不能にします。

Grass のサンプル工程は、標準復元の Scene と Asset を保存し、再適用へ進む前に `Assets`、`Packages`、`ProjectSettings` を専用コピーの隣へ退避します。`player-input.json` に復元側と再適用側の SHA-256 を記録し、同じ Run の再開と Player 工程で照合します。`Library` は退避範囲外です。両 Player で同じ Scene、カメラ、霧、照明を照合したうえで、草と影あり、影なし、草なしの3組を既存の画像許容値で比較し、`grass-player-pair.json` に記録します。草なし同士の比較にも地表が含まれるため、地表自体の寄与は独立した対照で確認します。

`--full` の Grass Player は、同じ判定を近接視点でも実行し、`grass-near-player-pair.json` に記録します。両視点で草と影が写り、復帰でき、画像比較が合格することが必要です。対象を絞った Run で近接視点も検証するときは、起動環境で `OMNI_ACCEPT_GRASS_NEAR_VIEW=1` を指定します。

通常の個別サンプルのエラーは記録して次へ進みます。明示した先行サンプルの判定、または MemoryGuard や実行プロセスの隔離証跡など共通の前提が成立しない場合は後続を保留します。共通前提による停止は工程結果の `infrastructureFailure` と `notRun` に記録します。ブローカーがワーカーを取り消した場合は、`broker-result.json` の終端状態と、その工程の `corpus-execution.json` に残る最後の対象・未着手一覧を照合します。この一覧は当該実行の途中記録で、対象の合格や実行中を示しません。

- `broker.json`はプロセス調停の結果、`execution.json`は要求した段階の実行結果、Scene別JSONは観測事実。未実行、0件、撮影失敗を合格に数えない。
- `run.py`の終了コードは、Failedが1、Unavailableが2、Passedが0。`store-tests`と`vfx-tests`は`-testResults`のXMLも読む。Unityが0で終わっても、XMLが無い、または実行した試験が0件ならUnavailableとし、結果を`execution.json`の`tests`に残す。
- `-OnlyStep`の受領書（`<step>.process.json`）には、Unityへ渡した引数と入力（複製へ写したハーネスと試験のファイル）の指紋を`request`として残す。同じRunで同じ段をもう一度呼ぶと、指紋が同じときだけ受領書を再利用する。指紋が違う、または指紋の無い受領書があるときは、Unityを起動せず、前の証跡も上書きせずにUnavailable（終了コード2）で終わるので、新しいRun IDで実行する。通しの段（baseline〜reenter）の再開は従来どおり、受領書があればその段を飛ばす。
- Standardへの切替と、パッケージの削除やプロジェクトのリセットを同じ操作と見なさない。ここでは製品の公開切替APIを使う。
- Editor画像と背景実行のWindows Player画像は、URPの`RenderPipeline.SubmitRenderRequest`（`StandardRequest`、描画先はRenderTexture）で撮る。Camera.Renderの直接呼出しは使わない（2026-11-02）。Playerは実行中のCameraへ4秒間frameごとに描画要求を出してから撮る。描画要求に対応しないCameraはUnavailableとして記録する。空の画像は受入不能と記録する。実OS入力や可視ウィンドウの操作試験の代用とはしない。Editor batchmodeのVFX画像だけでVFXを受け入れない。
- 画像比較の数値は差を探すための観測で、意図した物体が描画された証明ではない。対象画素と同じ条件の参照画像を確認する。
- BuildPipelineの直接呼出しでは、対象SceneをBuild Settingsと揃え、製品の公開 `OmniRadialBuildPreparation.Prepare()` を先に呼ぶ。ビルド失敗Sceneを黙って対象から外さない。
- UnityのJobSystem workerは4、Beeは `BEE_BUILD_THREADS=2` とし、brokerのプロセス数上限を維持する。このBee設定は[Unity公式リリースノート](https://unity.com/ru/releases/editor/beta/6000.1.0b8)に記載されている。
- メモリ圧迫で起動済みの試験が取り消された場合、ホスト設定の `unityWorkerCount` に1〜4の整数を指定して並列数を下げられる。バックグラウンド実行とBeeは指定数と2の小さい方を使う。設定はRunの入力識別子に記録され、変更時は新しいRun IDで実行する。メモリガードと描画の判定条件は通常どおり適用する。
- `store-tests`と`ai-prepare`は描画・全Shaderコンパイルを行わない軽量Gate。`-nographics`で実行する。変換、AIの完全再判定、画像、Player BuildではCPU/GPUを排他調停する。

AI実験は `ai-prepare`、許可された範囲の修正と `result.json`、`ai-ingest`、適用と描画確認を別の段階で記録する。この実験の決まった3箇所のシェーダー修正は `dotnet run --project Developer/Omni.Developer.Cli.csproj -- acceptance apply-outline-sample-fix <隔離したサンプルプロジェクト>` で実行する。依頼で指定されたアウトライン用シェーダーと `result.json` を保存し、確認は後続の `ai-ingest` から行う。

Sceneは、検証用・生成済み資産の `Assets/OmniAcceptance/`、`Assets/BuildTools/`、`Assets/Radial/` を除き、名前やディレクトリー名だけでHDRP/BiRP専用と断定して除外しない。Shader名やTagから対象外候補を `outOfScopeConversionErrors` に記録しても、適用外の合意を意味しない。`CompletedWithConversionErrors` の変換エラーは成功として数えず、原因と対象範囲を確認する。既存の対応範囲を狭める必要がある場合は、理由と影響を示してリリース判定前に合意を得る。Project Material適用ではスキャン結果のIsExcludedを守る。Standard復元では既存の診断置換も戻せるよう復元元を含める。

比較数値は、両方の画像で対象が描画されていることを確認してから計算する。必要なら各結果フォルダのvisibility.jsonへSceneパス#CameraIndexをキーにsubjectsVisible=true、baselineSha256、restoreSha256を記録する。SHAが一致する確認済み画像だけを比較する。未確認、空背景、撮影不能はUnavailableとし、Rendererの件数だけを描画証明にしない。

対数を使うPlayer Buildでは、公開RequiresRadial判定がtrueのときだけManagerのScene BRG全体生成（GenerateSidecars）も実行する。既存Manifestが部分的だと不足はBuild中に厳格検出されるため、batchmodeの遅延準備に依存しない。失敗は握り潰さない。
vfx-testsはGPUを使う隔離EditMode Gate。実際のVFX注入関数をShaderとしてコンパイルし、通常・Depth・MotionとShadow/Meta、Camera無効の画素を確認する。既存の物理Lighting契約4件とPass8ケースが対象。

CLIの既定の調停接続は同一stateの名前付きパイプ（-Transport pipe）。ファイルIPCの切断を再現したため選択した。-Transport fileは明示的な比較用で、自動fallbackしない。共通state、排他規則、timeout、Job Object所有権は同じ。

Graphicsの既定が未設定で選択中Qualityに既存URP Assetがある場合は、複製のGraphics既定にも同じAssetを設定する。nullの他QualityがBuilt-inへ落ちてWindows Buildでpipeline混在になることを防ぎ、明示済みのQuality別Assetは保持する。変更は各段階の*-pipeline-normalization.jsonへ記録する。元設定での混在Build失敗は対照の証跡として残す。

PlayerのCamera選択は、アクティブなGame用Base CameraのうちtargetTextureが未設定の画面用Cameraに限定する。画面用MainCameraを優先し、それ以外は最初の画面用Baseを使い、選択名・Base件数・画面用Base件数をscene-<index>.camera.jsonに残す。画面用Baseが無ければUnavailable相当の失敗とし、補助RenderTextureの画像でPlayer出力を認定しない。撮影後は元のtargetTextureへ戻す。OverlayはBaseのcamera stackを通じて描画する。複数Baseの画面全体合成やScreen Space UIはこの単一Camera撮影だけでは受入しない。

Fantasy の `VFXTestScene` では、撮影に使ったカメラの描画処理中に `RadialCamera` が有効かを記録する。標準・対数のビルド設定と実測が違う場合は不合格、実測が欠ける場合は判定不能とする。既知の素材欠落を原本の指紋で照合できた場合は、`player-check.json` のシーン結果内に床の `Unavailable` と原本の指紋を記録する。そのシーンのカメラ判定と画像の採点基準を維持する。

mailboxはEditor終了時に消えるTempへ置かない。中断したrunはAbandoned/Unavailableの証跡として保持し、共有brokerが所有プロセス停止を確認した後、同じstateと別RunIdで残りを再開する。Libraryの残存cacheを利用しても、成功したBuildやPlayer receiptの無い実行を合格に数えない。
