# SampleProjects の配布パッケージ受入

元の `SampleProjects/<name>` と既存の `omni_*` を変更せず、実際のtgzを専用プロジェクトへ導入する。Unity 6000.6.8f1（`ProjectSettings/ProjectVersion.txt` が正本で、`run.py`直接実行の既定Editorもここから導く）、URP 17.6.0を使う。Shaderの機械判定と、実描画の確認は別の結果である。

これは固定環境の受入harnessである。`G:/Unity/6.3/SampleProjects` の全入力・版別リハーサルの対象範囲と実行入口は、そのフォルダーの台帳・現行設計・版別adapterに従う。このharnessの既定12件や環境の正規化を、全入力や異なるUnity/URP版の受入へ読み替えない。

## 入力の照合と検証用コピーの整備

入力は直接の`<name>`配置、または`_maintenance/samples.json`の一意な登録pathから解決する。登録pathがサンプルrootを外れる場合は拒否する。複製の整備処理へ原本そのものを渡した場合も拒否する。

既知のCockpit `Skybox3D.cs`には、RenderGraph経路が未初期化のstatic配列へ書き込む元サンプルの不具合がある。指定の元SHA-256が一致する場合だけ、検証用コピーで2配列をfield初期化へ変更する。標準の観測前に適用し、Omni導入後と標準復元後も同じ修正を使う。原本は保持し、元／修正後Hashと理由を`results/<name>/source-normalization.json`へ記録する。別内容の顧客コードを推測で書き換えない。

`convfplus`等のconversion caseは、検証する既存Pipeline Assetを`Assets/OmniAcceptance/case-configuration.json`で明示する。全QualityとGraphics既定へ同じcaseのAssetを設定し、各段階の`*-pipeline-normalization.json`へ残す。これは検証条件の決定であり、原本にその既定設定が保存されていたという意味ではない。未設定時のアルファベット順のAsset選択をForward+やSSAOの検証証拠にしない。宣言Assetが存在しなければ停止する。対応外専用caseを正常変換の成功期待対象へ自動追加しない。

## 実行

Python 3.11以降を使用する。標準との画像一致判定（sample_visual.py）は標準ライブラリだけで動く。画像分類（image_report.py）と一覧画像の作成にはPillowとNumPyが必要。Unity、各サンプル、共通BackgroundOpsはこのマシンの既存インストールを使う。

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

Grass は標準復元側と対数再適用側を通常の Windows Player として別々にビルドします。各 Player では固定した風設定で、草の描画・カメラ深度・想定した描画モードを確認し、草と影ありの2枚、草あり・影なし、草と影なし、復帰後の画像を保存します。影は草あり同士、草本体は影なし同士で比較します。対象の寄与や安定を観測できなければ判定不能とし、状態の復元不一致は失敗とします。

Grass のサンプル工程は、標準復元の Scene と Asset を保存し、再適用へ進む前に `Assets`、`Packages`、`ProjectSettings` を専用コピーの隣へ退避します。`player-input.json` に復元側と再適用側の SHA-256 を記録し、同じ Run の再開と Player 工程で照合します。`Library` は退避範囲外です。両 Player で同じ Scene、カメラ、霧、照明を照合したうえで、草と影あり、影なし、草なしの3組を既存の画像許容値で比較し、`grass-player-pair.json` に記録します。草なし同士の比較にも地表が含まれるため、地表自体の寄与は独立した対照で確認します。

通常の個別サンプルのエラーは記録して次へ進みます。明示した先行サンプルの判定、または MemoryGuard や実行プロセスの隔離証跡など共通の前提が成立しない場合は後続を保留します。共通前提による停止は工程結果の `infrastructureFailure` と `notRun` に記録します。ブローカーがワーカーを取り消した場合は、`broker-result.json` の終端状態と、その工程の `corpus-execution.json` に残る最後の対象・未着手一覧を照合します。この一覧は当該実行の途中記録で、対象の合格や実行中を示しません。

- `broker.json`はプロセス調停の結果、`execution.json`は要求した段階の実行結果、Scene別JSONは観測事実。未実行、0件、撮影失敗を合格に数えない。
- `run.py`の終了コードは、Failedが1、Unavailableが2、Passedが0。`store-tests`と`vfx-tests`は`-testResults`のXMLも読む。Unityが0で終わっても、XMLが無い、または実行した試験が0件ならUnavailableとし、結果を`execution.json`の`tests`に残す。
- `-OnlyStep`の受領書（`<step>.process.json`）には、Unityへ渡した引数と入力（複製へ写したハーネスと試験のファイル）の指紋を`request`として残す。同じRunで同じ段をもう一度呼ぶと、指紋が同じときだけ受領書を再利用する。指紋が違う、または指紋の無い受領書があるときは、Unityを起動せず、前の証跡も上書きせずにUnavailable（終了コード2）で終わるので、新しいRun IDで実行する。通しの段（baseline〜reenter）の再開は従来どおり、受領書があればその段を飛ばす。
- Standardへの切替と、パッケージの削除やプロジェクトのリセットを同じ操作と見なさない。ここでは製品の公開切替APIを使う。
- Editor画像と背景実行のWindows Player画像は、URPの`RenderPipeline.SubmitRenderRequest`（`StandardRequest`、描画先はRenderTexture）で撮る。Camera.Renderの直接呼出しは使わない（2026-11-02）。Playerは実行中のCameraへ4秒間frameごとに描画要求を出してから撮る。描画要求に対応しないCameraはUnavailableとして記録する。空の画像は受入不能と記録する。実OS入力や可視ウィンドウの操作試験の代用とはしない。Editor batchmodeのVFX画像だけでVFXを受け入れない。
- 画像比較の数値は差を探すための観測で、意図した物体が描画された証明ではない。対象画素と同じ条件の参照画像を確認する。
- BuildPipelineの直接呼出しでは、対象SceneをBuild Settingsと揃え、製品の公開 `OmniRadialBuildPreparation.Prepare()` を先に呼ぶ。ビルド失敗Sceneを黙って対象から外さない。
- UnityのJobSystem workerは4、Beeは `BEE_BUILD_THREADS=2` とし、brokerのプロセス数上限を維持する。このBee設定は[Unity公式リリースノート](https://unity.com/ru/releases/editor/beta/6000.1.0b8)に記載されている。
- `store-tests`と`ai-prepare`は描画・全Shaderコンパイルを行わない軽量Gate。`-nographics`で実行する。変換、AIの完全再判定、画像、Player BuildではCPU/GPUを排他調停する。

AI実験は `ai-prepare`、許可された範囲の修正と `result.json`、`ai-ingest`、適用と描画確認を別の段階で記録する。この実験の決まった3箇所のシェーダー修正は `dotnet run --project Developer/Omni.Developer.Cli.csproj -- acceptance apply-outline-sample-fix <隔離したサンプルプロジェクト>` で実行する。依頼で指定されたアウトライン用シェーダーと `result.json` を保存し、確認は後続の `ai-ingest` から行う。

Sceneは、検証用・生成済み資産の `Assets/OmniAcceptance/`、`Assets/BuildTools/`、`Assets/Radial/` を除き、名前やディレクトリー名だけでHDRP/BiRP専用と断定して除外しない。Shader名やTagから対象外候補を `outOfScopeConversionErrors` に記録しても、適用外の合意を意味しない。`CompletedWithConversionErrors` の変換エラーは成功として数えず、原因と対象範囲を確認する。既存の対応範囲を狭める必要がある場合は、理由と影響を示してリリース判定前に合意を得る。Project Material適用ではスキャン結果のIsExcludedを守る。Standard復元では既存の診断置換も戻せるよう復元元を含める。

比較数値は、両方の画像で対象が描画されていることを確認してから計算する。必要なら各結果フォルダのvisibility.jsonへSceneパス#CameraIndexをキーにsubjectsVisible=true、baselineSha256、restoreSha256を記録する。SHAが一致する確認済み画像だけを比較する。未確認、空背景、撮影不能はUnavailableとし、Rendererの件数だけを描画証明にしない。

対数を使うPlayer Buildでは、公開RequiresRadial判定がtrueのときだけManagerのScene BRG全体生成（GenerateSidecars）も実行する。既存Manifestが部分的だと不足はBuild中に厳格検出されるため、batchmodeの遅延準備に依存しない。失敗は握り潰さない。
vfx-testsはGPUを使う隔離EditMode Gate。実際のVFX注入関数をShaderとしてコンパイルし、通常・Depth・MotionとShadow/Meta、Camera無効の画素を確認する。既存の物理Lighting契約4件とPass8ケースが対象。

CLIの既定の調停接続は同一stateの名前付きパイプ（-Transport pipe）。ファイルIPCの切断を再現したため選択した。-Transport fileは明示的な比較用で、自動fallbackしない。共通state、排他規則、timeout、Job Object所有権は同じ。

Graphicsの既定が未設定で選択中Qualityに既存URP Assetがある場合は、複製のGraphics既定にも同じAssetを設定する。nullの他QualityがBuilt-inへ落ちてWindows Buildでpipeline混在になることを防ぎ、明示済みのQuality別Assetは保持する。変更は各段階の*-pipeline-normalization.jsonへ記録する。元設定での混在Build失敗は対照の証跡として残す。

PlayerのCamera選択は、アクティブなGame用Base CameraのうちtargetTextureが未設定の画面用Cameraに限定する。画面用MainCameraを優先し、それ以外は最初の画面用Baseを使い、選択名・Base件数・画面用Base件数をscene-<index>.camera.jsonに残す。画面用Baseが無ければUnavailable相当の失敗とし、補助RenderTextureの画像でPlayer出力を認定しない。撮影後は元のtargetTextureへ戻す。OverlayはBaseのcamera stackを通じて描画する。複数Baseの画面全体合成やScreen Space UIはこの単一Camera撮影だけでは受入しない。

mailboxはEditor終了時に消えるTempへ置かない。中断したrunはAbandoned/Unavailableの証跡として保持し、共有brokerが所有プロセス停止を確認した後、同じstateと別RunIdで残りを再開する。Libraryの残存cacheを利用しても、成功したBuildやPlayer receiptの無い実行を合格に数えない。
