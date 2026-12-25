# クリーン取得からの Core 受入

## 受入テストを行う版

- `OmniRelease` と `UnityUpgrade` の受入テストは、Unity 6 系の最新版と 7 系の最新版の 2 つで行う。入口は 1 回に 1 つの版なので、版ごとに別の Run として実行し、記録も分ける。
- 「最新版」は、受入を始める時点で公開されている最新の完全な版を指す。6 系は `6000.x.y`、7 系は `7000.x.y`。入っている版がそれより古ければ、そのまま進めずに報告する。
- 7 系がベータ（アルファを含む）の間は練習とする。実行して結果と失敗の原因を記録するが、配布の合否と正式対応表には含めない。7 系の正式版が出たら、この扱いを見直す。
- それ以外の版の扱いは、次の「サポートする系列」に従う。

## サポートする系列

- サポートするのは「現在の LTS」と「最新の非 LTS」の 2 系列までとする。現在の LTS は `6000.7.y`（Unity 6.7）、最新の非 LTS は `7000.0.y`（Unity 7.0、ベータの間は練習）。
- 非 LTS は、`7000.x.y` の `x` が増えるたびに新しい系列へ移る。前の非 LTS はそこで終える。
- 現在の LTS は、次の LTS が出るまで維持し、不具合の修正を届け続ける。次の LTS が出たら、前の LTS のサポートを終え、新しい LTS に同じ扱いを引き継ぐ。
- この 2 系列に入らない版（`6000.6.y` など）は、新しい受入と修正の対象にしない。

## 保守系列と導入試験

新しい Unity・URP 系列の正式対応は UnityUpgrade の受入後に対応表へ載せる。新機能は最新系列を優先する。LTS へ届ける修正は、その系列のプロファイルと対象操作で再検証する。

本体単独の導入プロジェクトは Developer CLI の `release prepare-validation core` で用意する。`--urp-template` に対象 Editor 同梱の空 URP テンプレート、`--out` に新しいフォルダーを指定する。配布された Core の Quick Start を取り込み、Timeline・Cinemachine・Entities の不在、コンパイル、Missing Script、標準 Camera、対象物の描画を確認する。任意連携の追加、従来資産の更新、Player 描画は別々に記録する。

同じ Core を複数の Editor で検証する場合は、各適用先の `--unity` と `--urp` を完全な版で指定してプロジェクトを用意する。例えば `--unity 6000.7.1f1 --urp 17.7.0` は Editor 6000.7.1f1、URP と Visual Effect Graph 17.7.0 を要求する。実行時には実際に解決された版とパッケージ内容を照合する。

### 標準 Windows Player の Scene BRG 比較

隔離した標準描画のプロジェクトを条件ごとに複製し、異なる結果ディレクトリで `Execution.build_player(..., step="build-standard", standard_brg="off")` と `standard_brg="on"` を実行する。省略時はプロジェクトの設定を維持する。比較を指定した場合は `-acceptanceStandardBrg` で設定をビルド中だけ切り替え、対数準備が必要な入力は拒否する。Player には `OMNI_ACCEPT_SCENE_BRG` で期待する状態を渡す。

ビルド記録の `standardBrgRequested` と、撮影した各カメラの `scene-<index>.brg.json` を照合する。撮影の前後でフレーム、Camera Component の Entity ID、backend generation の一致を確認する。ON は所有数が正で、同じカメラのカリング連番が進み、可視数と描画命令数がともに正であることを求める。OFF は両時点とも backend が非稼働で所有と描画記録がないことを求める。撮影カメラが一つもない比較は判定不能とする。

撮影後の `scene-<index>.brg-renderers.jsonl` は、常時抑止された Renderer ごとにシーン、階層、Entity ID、登録スロットと世代、登録の有効性、`forceRenderingOff` を記録する。元の描画が抑止され、登録が現存し、個体とスロットが一意で、件数が所有数に一致することを確認する。ON では少なくとも一つの登録が描画可能であることを求める。OFF では空のファイルを要求し、ファイル欠落と区別する。個体一覧の書き出しは性能測定から除く。

所有と抑止の記録だけでは、特定の個体がカメラに映ったかは分からない。ステンシル、画質、性能は同じシーン・品質・視点の画像と個別の描画証跡を併用して判定する。先行診断は正式 Player 受入に算入しない。

## 反復の台帳と実行前の計画

新Runは `runtime/Tools/SampleProjectAcceptance` と `runtime/corpus/_maintenance` に実行コードを複製し、`runtime-manifest.json` で照合した保存版workerを起動する。再開も保存版を使う。候補tgzと外部入力は従来の指紋で照合する。Python・Unity等の実行環境は外部前提として保持する。画像判定用 Pillow は、実際に読み込んだ版とパッケージの内容ハッシュを入力指紋に記録する。隔離先へ導入した Pillow を使う場合は、正式入口のプロセスにその親ディレクトリを `PYTHONPATH` として指定する。未導入は `Unavailable` として記録し、画像判定を合格としない。依存関係が変わった場合は同じ Run を再開せず、新しい Run ID を使う。

既存記録の索引を作る場合は `python -B Tools/SampleProjectAcceptance/workflow.py --case <案件JSON> --discover <Runルート...> --output-case <新しい案件JSON> --output <新しいレポートJSON>` を使う。時刻で発見したRunは全て所属未確認として登録し、人または既存の対応記録で照合してからConfirmedへ変更する。元Runは変更しない。画像・ログの診断分類はヒントとして扱う。

受入全体の経過時間Cは案件の `acceptanceStarted` から完了判定までとする。`chatStarted` からの準備時間、正式実行A、修正完成から回帰終了までのBを別に記録する。基準は今回の11月3日21:31／11月5日08:23 JST。2倍の改善は10倍達成に数えない。

`Tools/SampleProjectAcceptance/case.example.json` を案件専用にコピーし、所属Run、対象範囲、issue、証拠、実験の仮説・入力指紋・操作・次の判断を記録する。所属が照合できたRunに `membership: Confirmed` を付ける。時刻だけで見つけたRunは `Unverified` とする。実行時間の和と重複除外時間を分け、記録外時間を調査時間と断定しない。`completedAt` は実際の受入終了後に記録する。

```powershell
# Unity、BGOを起動せず既存証拠を読む。既存出力の上書きは拒否する。
./Tools/Invoke-OmniAcceptance.ps1 -ReportOnly -CaseFile <案件JSON> -ReportOutput <新しい出力JSON> -Python C:/Python314/python.exe
# 実行予定と再利用理由を表示する。外部入力は検査するがUnityを起動しない。
./Tools/Invoke-OmniAcceptance.ps1 -Profile OmniRelease -Config <ホストJSON> -RunId <ID> -Sha256 <SHA> -Full -PlanOnly
```

`-PlanOnly` の `workPlan` は、元のシーン枠数、Editor の起動とシーン処理、Windows x64／Mono／D3D12 Player のビルド・起動・シーン処理の件数を出す。Grass・Water・urpfog の標準とOmniはそれぞれ別ビルドとして数える。29サンプルすべてでPlayer工程まで到達した場合は32ビルドとなる。既存の同一 Run で入力と合格証跡を照合できた工程には証跡の場所を付ける。同じシーンファイルが複数プロジェクトにあっても、確認済みの同等性がない段階では独立実行として計画する。計画に使う台帳は原本の静的な一覧で、実際のシーン範囲は Editor と Player の記録で照合する。

`urpfog` のPlayerでは `SampleScene` と `TransparentScene` を標準・対数とも640×360、シェーダー時刻1秒で撮る。`TransparentScene` はMain Cameraに続くOverlay Cameraの描画を記録し、同じ条件でOverlayを外した画像と戻した画像も撮る。`fog-player-pair.json` に標準・対数間の画素判定、各モードでOverlayが変えた画素数、復帰後の差分画素数を残す。ビルドのシーン一覧が一致していれば、片方のシーンで証跡が欠けても、該当シーンの判定不能理由と、撮影済みのもう片方の結果をそれぞれ台帳に残す。両シーンの証跡がそろい、基準を満たすとPlayer工程が合格する。配布可否の集計でも両Playerの実行証跡を確認し、元画像とOverlayの対照から採点結果を再計算する。カメラスタックと撮影先の復元も確認する。合意済みの地平線1行の許容は `SampleScene` に限って適用する。

中断した Run の再開を見積もる場合は、正式実行と同じユーザー環境・入力指定で `-Resume -PlanOnly` を使う。保存済みハーネスの指紋を照合し、再開時に実際に使う手順で合格証跡と残りの工程を確認する。
保存済みハーネスが工程別のシーン・起動・ビルド件数を出さない場合は、照合済みの再利用判定と保存された原本一覧から `workPlan` を作る。

新しい Run で実測に基づく順序を使う場合は `-PriorityInput <JSON>` を指定する。入力の `changes` に変更差分のファイルパス `path` と影響する経路 `features` の配列を記録し、必要に応じて変更を直接通る `samples` も記録する。`measurementRuns` には計測を読む Run フォルダーを、入力 JSON からの相対パスまたは絶対パスで指定する。`-PlanOnly` は同じ条件の見積もりを JSON に出し、`-PriorityTable <出力.md>` で順序、点数、実測の出典、再利用を表にする。再開で採用済みの表を読む場合は同じ Run ID を指定する。

候補の変更ファイルを Git から取得するには `gitDiff` に `base` と、比較先を固定する場合は `target` のコミットを指定する。`target` を省略すると Git が追跡する作業ツリーと比較する。ファイルの対応表から経路を求め、`changes` に同じパスを指定した場合はその対応を使う。計画には解決したコミット、対象パス、各項目の点数を保存する。

別の Run で新しく見つかった既知不具合は、`incidents` に工程名、サンプル名、`score`、`evidence` を記録して次の計画へ持ち込める。再試行で合格した場合も、確認済みの既知不具合の点数は維持する。

点数は変更との近さ、過去の不具合、失敗時の影響、未確認の経路の順に 5、4、3、2 倍し、合計を追加所要時間（分）に1を足した値で割る。時間は同じ条件に近い中央値を優先する。対象 Unity の計測がなければ 6.6.8 を初期値にする。見積もれない項目の所要時間と優先度は未計測となる。署名、環境、代表シェーダー、代表描画、各サンプルの順に工程を進め、各 Player は Editor の受入を通過した後で実行する。順序付けは工程内のプロジェクト単位で行い、準備・変換・復元の内部順序を保つ。Run の `priority-plan.json` とそのハッシュを保存し、同じ Run ID ではその順序で再開する。`-FirstSamples` を指定した場合は、指定の先行ゲートを優先する。

`progress.py <Runフォルダー> --work-plan <PlanOnlyのJSON> --broker-status Running` で、候補・環境・サンプル入力の一致を確認して工程別の実測と残り時間を集計できる。Editor プロセスの時間にはシーン処理も含むため、工程別の見込みには二重加算しない。Player のビルド本体、Player プロセス、シーンロード、撮影は記録がある工程ごとに表示する。BuildReport の時間は `playerBuild`、同じプロセスの Unity ログにある PlayerBuildInfo の時間は `playerBuildLog` に分けて記録する。異常終了とタイムアウトの経過時間は `nonpassingProcessMeasurements` に記録する。ビルドの Editor が失敗した項目には BuildPipeline の結果記録の有無を出し、ビルド本体まで到達した試行には BuildPipeline の結果も記録する。共有 GPU 待ちと不具合解消までの時間は実行時間に含めず、未計測の工程がある場合は、集計値を計測済み部分の小計として扱う。

issueの証拠は `{ "path": "...", "sha256": "..." }` のリストを `evidence` に登録する。工程は `reproduction, regression, product, package, ordinary, restoration, render, player`。再現時に不合格を期待する証拠だけ `expected: Failed` を指定できる。Failed と読むのは `failed` が1以上の結果 XML と、製品の判定（`outcome`／`status`／`passed`）が不合格の JSON だけである。0件・全件 Skip／Inconclusive の XML と、製品の判定が無く終了コードが0以外またはコンパイルエラーのある `*.process.json` は Unavailable とし、再現の証拠にしない。製品・package工程には対応する `productSha256`／`packageSha256` も記録する。これらは残作業を決める索引であり、正式受入は元の全工程を必要とする。異なるscopeや未完了区間の比較では10倍達成を判定しない。

同一Runの `-Resume` は合格済みsamples/playerをサンプル単位で再利用する。`sample-progress.json`、証拠ディレクトリ、Playerへ渡すAssets/Packages/ProjectSettingsを照合する。証拠・入力変更時は停止し、失敗項目には新しいattemptを作る。旧形式Runは従来通り実行する。候補や環境、入力、ハーネスが異なる場合は新Runが必要。

初回の `import.log` を含む各 Unity 起動ログを検査する。Tundra の成功と Editor の終了コード0を確認できても、ログに `Shader error` があれば該当する工程を失敗とし、最初の Shader エラーとログの場所を残す。

画像の分類は `-ImageManifest <JSON> -ImageOutput <新しいフォルダ>` で実行する。manifestの `pairs` に一意な `id`、`reference`、`actual`、各SHA (`referenceSha256`, `actualSha256`)、`visibility` と `visibilitySha256`、専用不変条件の `invariantOutcome` を記録する。visibility JSONは同じ画像SHAと正の `referenceSubjectPixels`／`actualSubjectPixels` を持つ必要がある。初期許容差は0。変更する場合は `channelTolerance`、`allowedChangedFraction`、`toleranceReason` を明示する。対象画素・専用条件は実際のfixtureで検証した証拠から設定する。

出力は撮影不能、不一致率10%以上、1%以上、1%未満の失敗、許容内、完全一致に分かれる。各組のフォルダーに移行前、移行後、差分4段階を順に表示する比較 GIF を1枚保存し、`summary.csv` に判定結果を残す。移行の採点は従来どおりαを含む最大チャンネル差を使う。GIF の作成には Pillow と Windows のメイリオが必要。これは実画像比較であり、合成画像による制御テストの成功を製品受入へ広げない。

制御検証は `python -B Tools/SampleProjectAcceptance/test_iteration.py` と既存の `test_accept.py` を実行する。持続Editor、クリーン導入方式の変更、並列化は実Unityの失敗検出・復元・所有Job終了・時間比較を確認してから採用する。旧版の受入はその版のコードと設定を固定して再実行し、新版の実装へ自動追従させない。

Omni のチェックアウトを Unity で開かず、同梱の `Tools/Invoke-OmniAcceptance.ps1` から開始する。候補は正式エクスポーターで作った Core `.tgz` とし、エクスポート時に控えた SHA-256 を指定する。試験用のプロジェクトには版別コーパスの `Assets`、`Packages`、`ProjectSettings` をコピーする。既存の `Library`、生成済みの Omni 作業コピー、別 Run の結果は使わない。

受入終了時は、隔離ワーカーと子プロセスの終了を確認してから、その Run が所有する作業用複製を削除する。途中で止めた工程から Windows Player を再開する場合は、完了したサンプルの Player 入力を保持する。Player の合格後はその作業用入力も削除する。撮影画像・ログ・採点記録は証跡フォルダに残り、作業フォルダの削除結果は `work-cleanup.json` に記録する。

この手順は配布候補を受け入れる入口です。日常の修正では [段階別の検証規約](Verification.md#段階別の検証規約)に従い、コード、生成済みシェーダー、変換器のうち変更に近い狭い工程から確認します。

| 依頼 | プロファイル | 開始点 |
|---|---|---|
| Omni の新しいバージョンを受入 | `OmniRelease` | 前回合格した環境の組を確認し、変更箇所に近い少数のサンプルから実行 |
| 未検証の Unity／URP の組への対応を受入（以前に飛ばした版を含む） | `UnityUpgrade` | Editor 完全版・revision・解決された URP の内容、変換器のコンパイル境界を先に確認 |

[版別定義](../Tools/SampleProjectAcceptance/profiles.json)の値は、現在準備済みのコーパスを指す。サポート表や正式合格記録としては扱わない。`OmniRelease` の実行前に、前回の合格証跡と同じ Editor・revision・URP を選ぶ。異なる場合は、版別コーパスと定義を合わせてから実行する。

`UnityUpgrade -Environment <環境ID>` で、版別定義の `UnityUpgradeEnvironments` に登録した対象を指定できる。省略時は従来の `UnityUpgrade` の既定値を使う。指定環境の完全版、revision、URP、コーパスを事前確認し、worker と再開でも同じ環境を使う。

URP の内容を固定した版別定義の代表工程（環境、シェーダー、描画）は、URP 本体に加えて Core RP、URP Config、Shader Graph のバージョンと内容 SHA-256 を版別定義と照合する。Unity が登録した実際のパッケージのパスを使用し、合致した記録は各工程の `render-dependency-identity.json` に残す。欠落、重複、バージョン差、内容差があればその工程を不合格とする。Grass を含む29サンプルには可視ライト上限を変更した URP Config が同梱されているため、代表工程の照合にはこのコーパスに固定した内容を使う。Editor 同梱の URP テンプレートで得た標準 URP Config の証跡は、そのテンプレートの環境にひも付ける。

Editor 完全版と URP 本体のバージョンが同じ環境を一つの候補に収録する場合、URP Config の異なる追加プロファイルには `<Unity完全版>-URP<URP版>@<URP Configの内容SHA-256>` の ID を使える。追加プロファイルごとに依存実体と描画証跡を照合する。生成差分がゼロで、変換器とシェーダーの両方の解決済み SHA-256 が一致した場合は、同じ生成ファイルを参照できる。

Omni Developer の記録ボタンには URP Config の版と構成を表示する。Unity 6000.6.8f1 の基本構成は Editor 同梱の URP Config 17.6.0 で、デスクトップ描画で扱う可視ライトの上限は 256。サンプル用はサンプル集に含まれる URP Config 17.0.1 で、同じ上限は 32。ボタンを押すと該当する互換性 JSON が開く。

版別定義に `converterProfile` がある場合、`-Full` の事前確認で、固定した署名済み Core にその ID と Editor revision の描画検証記録が収録されていることを確認する。環境、代表シェーダー、代表描画は別々の Editor で実行し、各工程の開始時に、その ID の変換器がコンパイル境界を満たし、確定済みであり、記録済みの MVID がロード中のアセンブリと一致することを確認する。6.6.8 の `OmniRelease` では従来の URP ルールも照合する。リリース判定は各工程に保存した変換器の証拠を再確認する。

ハーネスが隔離プロジェクトを準備する際は、Manager と同じ適合判定で候補が一意に決まり、その ID が版別定義と一致した場合に限り、その変換器を展開する。各代表工程の開始前と、全サンプル工程では各サンプルの導入直後の観測を済ませてから変換前に準備する。準備の結果は `prepare-converter.json` に残す。全サンプルの変換・再変換・復元・再適用は、その工程を実行する Editor で変換器 ID と MVID を再確認し、工程別の JSON に記録する。Grass は同一 Editor の各工程でも、ドメイン再読み込み後を含め、この確認を行う。リリース判定は準備時と各工程の記録を区別し、変換・再変換・復元・再適用の各記録を照合する。Manager 上の初回確認、候補がゼロまたは複数の場合の停止、未対応環境の案内は、別途実機で操作して証拠を残す。

### 6.6.12f1 で製造した Core の適用先

6.6.12f1 と 6.7.1f1 の受入には同じアーカイブと SHA-256 を指定し、結果は版別フォルダーに分ける。旧32灯構成を含む 6.6.12f1 の試験用コピーでは `-Environment 6.6.12 -StandardUrpConfig` を使う。6.7.1f1 は最初から標準の URP Config を使う入力を用意し、`-Environment 6.7.1` を指定する。6.7.0f1 と 6.7.1f1 は URP の版番号がともに 17.7.0 でも URP 本体、Core、Shader Graph の内容が異なるため、各 Editor の実体を照合する。

### 256灯の基本構成への移行

Omni Developer の「256灯の基本構成で検証する」、または `-StandardUrpConfig` で、登録済みの試験用コピーを Editor 標準の URP Config に切り替える。標準の内容 SHA-256 は URP 系列ごとに版別定義と照合する。コピーを確定した後に、既知の32灯構成と一致する埋め込みパッケージを Unity の解決対象から外し、基本構成のプロファイルを照合する。サンプル原本と旧構成の描画記録は引き続き参照できる。基本構成で正式受入に合格した版から、配布側の旧定義を除く。Developer 側の記録は `Assets/Developer/Verification/UrpProfiles/Compatibility~` に保管する。

### UnityUpgrade の Manager 操作証跡

`UnityUpgrade` の実行では、ホスト設定の `compatibilityUiEvidence` に Manager 操作を観測した JSON の絶対パスを指定する。対象を絞った先行受入でも必要になる。実行入口は Editor 起動前にこの証跡を検証する。`-PlanOnly` は不足を `managerCompatibility` に記録する。`-QualifyConverter` は署名前の描画確認なので、この証跡の確認は署名後の受入で行う。

**Omni Developer → 配布前のテスト → Manager の操作確認記録を取得する** で、3ケースそれぞれの隔離プロジェクトを選び、操作前後の資産を記録する。Manager の操作は各プロジェクトの Unity ウィンドウで行う。採取した OS 入力、画面、Editor ログと、表示された理由を Developer ウィンドウに指定し、「3ケースを照合して操作確認記録を保存する」を押す。照合を通った記録は `TestResults/OmniDeveloper/ManagerEvidence/` に保存され、同じ Unity・配布ファイル・サンプル集の正式テストに自動で渡される。

候補がゼロ、複数、または未対応の各隔離プロジェクトを、対象と同じ Editor revision で開き、OS 入力から対数レンダリングへの切り替えを試みる。未対応のケースでは、対象 Editor で適合外の依存パッケージ構成を解決した検証用コピーを使う。実際の画面に表示された理由を記録し、入力記録、画面、Editor ログを保存する。各操作の直前と直後に次のコマンドで別々のファイルへスナップショットを採取する。

```powershell
dotnet run --project Developer/Omni.Developer.Cli.csproj --no-launch-profile -- manager-evidence snapshot <隔離プロジェクト> <プロジェクト外のスナップショット.json>
```

Windows では、対象シーンと Omni Manager を開いた隔離 Editor に対し、開発 CLI から選択操作を送れます。検証用の `fixtures.json` に Editor の実行ファイル、候補アーカイブと SHA-256、ケース別の隔離プロジェクトパスを記録し、起動済み Editor の PID を指定します。コマンドは対象を照合してから前面に出し、Manager の切り替え先と、一時メニューの下段に OS のクリックを送ります。Manager またはメニューを確認できない位置へのクリックは中止します。

```powershell
dotnet run --project Developer/Omni.Developer.Cli.csproj --no-launch-profile -- manager-evidence select-logarithmic <fixtures.json> <zero|multiple|unsupported> <EditorのPID> <native-input.json>
```

`SelectionSent` は入力送信の記録です。画面を採取し、切り替え先に対数レンダリングが表示され、「適用」が無効で、停止理由が読めることを確認します。画面採取には `Tools/Capture-OmniEditorWindow.ps1 -ProcessId <EditorのPID> -Title 'Omni Manager' -OutPath <screen.png>` を使えます。その後、資産のスナップショットと Editor ログを採取します。

JSON の最上位には `schemaVersion: 2`、同じ署名済み Core の `packageSha256`、対象版の `editor`（`version` と `revision`）、`inputRoute: "OS"`、代表サンプル原本の `representativeSourceSha256` と `cases` を記録する。バージョン2の代表原本の指紋は、相対パスの区切りを `/` に統一し、大文字と小文字を区別して UTF-16 コード単位順に並べたファイルから計算する。既存のバージョン1は、従来の受入ハーネスの原本指紋と照合する。

`cases` のキーは `zero`、`multiple`、`unsupported` とし、それぞれ `matchCount` は `0`、`2`（2件以上）、`0`、`reason` は `no-match`、`multiple-matches`、`unsupported-environment` とする。各ケースには `action: "switch-to-logarithmic"`、実際に停止したときの `outcome: "BlockedBeforeAssetWrite"`、画面に表示された `displayedReason`、`artifacts` を記録する。`artifacts` の `nativeInput`、`screen`、`editorLog`、`assetSnapshotBefore`、`assetSnapshotAfter` はそれぞれ、この JSON と同じフォルダー内の相対 `path` と `sha256` で指定する。別々に採取した前後のスナップショットが一致することを確認する。

ハーネスは候補・Editor・入力の指紋を照合し、環境工程へ証拠ファイルを保存する。入力記録と画面の内容は実機試験の担当者が照合する。証拠の欠落、指紋の変更、資産の差があれば、環境工程の合格として扱わない。

### 署名前の変換器の描画確認

6000.6.12f1 と 6000.7.1f1 を対象とする候補は、6000.6.12f1 の Editor で生成・書き出しを行う。`urp generate --unity 6000.7.1f1` は 6000.7.1f1 に同梱された URP 17.7.0 のシェーダーソースを入力とする。[版別格納と適用先](Plans/0.2.0/UrpDistributionFolderUpdates.md)を参照。同じ Core アーカイブの SHA-256 を両方の適用試験に指定する。

隔離した製造用プロジェクトから署名前の Core だけを書き出す場合は、Editor の `-batchmode -executeMethod Omni.Editor.Manager.OmniDistributionPackageBuilder.ExportCoreCandidateBatch -omniCoreCandidateOutput <未作成の絶対パス>` を使う。配布検査を通過したアーカイブと、その SHA-256 および書き出し元 Editor を記録した manifest を保存する。

Unity 6.7 系の候補変換器は、適用先と同じ版の Editor で生成する。開発元が Addressables 2.11.2 を指定していれば、生成用の隔離コピーで Unity 6.7 向けの Addressables 4.2.0 を解決する。6.6.12f1 の製造元のマニフェストと、正式受入に使うサンプルの依存は維持する。

初回取り込み時のメモリ使用量が大きい場合は、`urp generate --unity <版> --low-memory` で Unity のジョブとスクリプトコンパイルの並列数を各1にできる。生成対象、隔離、メモリ保護の設定は通常の生成と同じ。

同じ Unity 版の版別生成が依存構成の途中で止まった場合は、終了コードと隔離証跡がそろった構成の出力を保全する。`urp generate --unity <版> --reuse-variant <出力フォルダー> --reuse-sha256 <ツリーのSHA-256>` はその出力を固定して残りの構成を生成する。ツリーの指紋は `PackageContentDigest` の規約に従う。再利用する構成の依存情報を生成要求と照合し、新しく生成した構成の変換器・シェーダー・実行時契約が一致した場合に限り、全構成の候補を確定する。`--plan-only` で再利用の選択を確認できる。

#### 開発プロジェクトで確認する

対象の Unity Editor で開発プロジェクトを開き、**Window → Omni Developer → 同梱用シェーダー → このプロジェクトで代表シェーダーの描画を確認する** を選ぶ。開いている Editor の完全版・リビジョンと解決済み URP を使う。適合する描画確認記録が既にあればその場で通知して終了する。未確認なら既存の適合候補を使い、候補がなければ隔離コピー内で生成する。

メニューは Python をバックグラウンドで起動する。共有 BackgroundOps の隔離デスクトップで変換器をコンパイルした後、環境、代表シェーダーのコンパイルと材質の切り替え・復元、近距離と 100 m の画像比較、巨大座標での描画を確認する。代表描画の対数側は、Omni Manager の切り替えと同じ準備処理で SSAO などの Renderer 資源を接続してから撮影する。すべて通った場合に限り、元のプロジェクトの `ProjectSettings/Omni/UrpProfileCandidates~` に記録を保存する。完了後、Omni Manager の **もう一度調べる** を押すと、切り替え前の確認に進める。

実行中に同じメニューを選ぶと保存先が開く。結果は `TestResults/LocalUrpQualification/<Run ID>/` にあり、最終状態は `result.json`、工程ごとのログと画像は `results/local/` にある。この記録の範囲は開発プロジェクトの代表描画まで。配布 Core の描画確認と正式受入は以下の手順で行う。

Windows ホストでは Python、MemoryGuard、隔離描画対応の BackgroundOps が必要です。受入用に登録済みのメールボックスの絶対パスを、プロジェクトの `UserSettings/OmniUrpQualification.json` の `mailbox` に設定します。`OMNI_URP_BGO_MAILBOX` が設定されている場合はそちらを使います。既定と置き場所が異なる場合は、Unity 起動前に `OMNI_URP_PYTHON`、`OMNI_URP_MEMORY_GUARD`、`OMNI_URP_BGO`、`BGO_STATE`、`OMNI_URP_TEMP` を必要に応じて設定します。コピーの既定先は `D:\CodexTemp\omni-accept-<Run ID>\project` です。共有ブローカーが利用できないときは実行結果に `Unavailable` が出ます。

#### 検証用 Core で確認する

まだ描画確認記録がない候補は、`-QualifyConverter` を付けて専用の Run ID で環境、代表シェーダー、代表描画を実行する。`-Full`、`-Samples`、`-WithPlayer` はこの実行方式と併用できない。Unity を起動する前に、候補プロファイルとアーカイブ内の共通シェーダーのハッシュを照合する。隔離コピーの準備時に、解決済み依存のバージョンと内容が完全に一致する候補が一つだけあり、その ID が版別定義と一致した場合に展開する。正式受入と同じ GPU 隔離と代表画像判定を使う。

```powershell
./Tools/Invoke-OmniAcceptance.ps1 -Profile UnityUpgrade -Environment 6.6.12 -QualifyConverter -Config <ホストJSON> -RunId <ID> -Sha256 <診断候補のSHA-256>
C:/Python314/python.exe -B Tools/SampleProjectAcceptance/qualify_record.py <Runフォルダー> <描画確認記録の出力先.json>
```

3工程の証跡がそろったら、記録案に記載された Editor revision、依存の指紋、変換器・シェーダー・実行時注入のハッシュを確認する。同梱する組の Run で同じ候補と一致した記録は、次のコマンドで署名前の新しい `VersionedUrp~` フォルダーへまとめられる。入力の `VersionedUrp~` は、描画確認に使った Core に入っている版別ペイロードのままとする。

```powershell
C:/Python314/python.exe -B Tools/SampleProjectAcceptance/stage_qualified_profiles.py <描画確認に使ったCore.tgz> <元のVersionedUrp~フォルダー> <署名前の新しいフォルダー> <同梱する組ごとのRun...>
```

この処理は各 Run の証跡を読み直し、一つでも別候補や未完了の Run があれば新しいフォルダーを確定しない。元のペイロードは保全し、対象の互換プロファイルに描画記録だけを追加する。描画確認後に署名した Core の SHA-256 を固定し、新しい Run ID で `-Full` を実行する。Manager の OS 入力証跡、全サンプル、Player の合格はこの代表確認とは別に記録する。

### 未検証の Unity／URP の受入と対応表

Core の [Unity 公式の対応系列](../Assets/Omni/Core/Documentation/UrpCompatibility.json)を対象環境の選定に使う。Omni が同梱する対数シェーダーと変換器は `VersionedUrp~/Compatibility` の JSON で確認する。認定状況の根拠は対象の配布候補を使った Run の `report.json` と環境工程の証跡とし、公開時にリリースノートへ反映する。

検証する順番は任意とし、既に対応している Unity より古い版も後から追加できる。追加対象の Editor で専用の検証プロジェクトを用意し、その組の変換器と変換済み URP シェーダーを同梱した配布候補で正式受入を行う。合格した組は、受入に使った配布候補を公開する際に保証表へ追加する。

1. 対応を表明する Unity Editor の完全版と revision、解決済み URP の版と内容 fingerprint、変換器 ID、受入対象の Player を決める。パッチ更新も対象に含める。複数のパッチで同じ変換器を使う場合も、Editor と URP の組み合わせごとに受入対象を記録する。
2. 同じ配布候補の SHA-256 を固定し、各環境に専用のクリーンプロジェクトと Run ID を用意する。`UnityUpgrade` の Preflight 後に実行し、版別アセンブリのコンパイル境界、実際に選択された変換器と依存の実体を確認してから、下記の工程を順に進める。正式受入は `-Full` で実行し、先行確認や `-StopAfter` で止めた結果は実行した工程の証跡として使う。
3. 各 Run の `report.json` をもとに、公開前にリリースノートの対応表を更新する。行は Editor 完全版と URP 版の組み合わせごととし、変換器 ID、確認日、Run ID と候補 SHA-256、試験範囲、判定（受入合格・一部検証・失敗・未試験）を記載する。Editor と各 Player 対象の実施状況を分け、未実行・判定不能・対象外は理由とともに示す。同じ Unity 系列、URP の表示版、変換器フォルダー名から別パッチの合格を推定しない。対応表にない環境は認定対象外と案内する。

現在の最古対応版より古い Unity を追加するときは、追加する組と、保証を継続する既存のすべての Unity／URP の組を対象とする。対応を含む署名済み Core の SHA-256 を固定し、追加する組は `UnityUpgrade`、既存の各組は `OmniRelease` で、それぞれの環境設定と Run ID を使って正式受入（`-Full`）をやり直す。候補の SHA-256 が変わった場合は全対象を新しい候補で再実行する。すべての対象が合格したら、同じ候補の受入記録でリリースノートの対応表を更新する。

古い組を変換器・シェーダーの差分の起点にする場合は、従来の最古の組とそれを継承するすべての組について、展開されるファイル（`.meta` を含む）と完成版ハッシュが組み替え前と一致することを確認する。この照合と全対応環境での正式受入を両方行う。

同じ Unity 系列・同じ URP 版の中で、`Converter/<版ID>/` と `Shaders/URP/<版ID>/` がそろった最古の Unity を完全版とし、後続版は直接継承する。親と同じファイルは子に置かない。子で削除する場合は対象と同じ階層に空の `OldPass.hlsl.delete` または `OldFolder.delete` を置く。対応する `.meta` と、フォルダー内の全ファイルも削除対象になる。

保存先では、`Packages/com.unity.render-pipelines.universal/` を `Urp/` と短く書く。Asset Store のパス長の上限(150 文字未満)に収めるため。`manifest.json` の中の名前とハッシュは、元の長い名前のまま。

**Omni Developer → 同梱用シェーダー** で対象 Unity を選び、「選んだ Unity 用のシェーダーを作る」を実行する。実行結果は `TestResults/UrpDistribution/` に残る。生成したフォルダーは自動で引き継がれる。「配布するファイルの変更を確認する」で追加・変更・削除されるファイルを確認する。「この変更を Omni の配布物に反映する」は、差分確認時と候補・現在の同梱内容が一致する場合に更新する。控えは更新時の実行フォルダーに残る。同梱済みプロファイルの更新では、同じプロファイルの既存の環境 ID を全て含む候補を使う。

端末から同じ処理を実行する入口は `dotnet run --project Developer/Omni.Developer.Cli.csproj -- urp` の各サブコマンド。たとえば `generate --unity 6000.6.8f1` で指定版、`generate` でインストール済みの全版の完全版候補を作る。追加の依存パッケージの場所は `--package-root` で指定する。候補を `plan --candidate <フォルダー>` で確認し、同じ候補を `apply --candidate <フォルダー> --require-plan <planToken>` で反映する。既存プロファイルの更新は両方に `--replace` を付ける。描画確認は同梱対象を確定してから行い、完成版ハッシュが変わった組では検証記録を取り直す。

既存プロファイルの再生成には、互換性台帳にあるバージョンと SHA-256 の両方が一致する依存パッケージを使う。同じバージョンの別の内容を取り込まないよう、現在のチェックアウトの `Packages`・`Library/PackageCache` に該当するものがなければ、保全したパッケージの親フォルダーまたはパッケージ自体のフォルダーを `--package-root` で指定する。複数の場所を使う場合はオプションを繰り返す。生成 Run の `request.json` で、対象構成に必要な指紋と実際の検索先を確認できる。

同じ指紋の解決済みパッケージが `Library/PackageCache` にある場合は、元のキャッシュ名を保持したパスを指定できる。製造ツールが `_fingerprint` とキャッシュ名の対応を照合し、隔離コピーの `Library/PackageCache` へ配置する。埋め込みコピーでは Unity のインポーターが `.meta` を更新することがある。生成後に依存指紋で停止した場合は、`generation.json` の期待値と実際のパッケージ実体を照合する。6.6.12f1 の Core RP 17.6.0 では、`Runtime/Debugging/White1px.png.meta` の更新による不一致を、同じ内容の解決済みキャッシュを指定して解消した。

Unity Editor または URP の更新時は、パッチ更新も含め、比較シーンのデカール登録に関する公式修正情報を確認する。同じ不具合の修正が公表されたときも、[デカール登録の回避策を外す条件](CurrentWork.md#デカール登録の回避策を外す条件)に従って見直す。

公開項目と認定条件は [版別変換器の設計](Plans/0.2.0/VersionedConverterIsolation.md#リリース時の検証状況の公開)を参照する。

## 外部入力と起動

正式受入と手動確認の共通原本は `D:\Unity\Omni検証\Omni受け入れテスト\1,読み込みプロジェクト`。正式受入の `-Full` はその直下の Unity プロジェクトを列挙し、実行・工程ごとに専用コピーを作る。原本より古い Editor との組み合わせは `NotApplicable` として記録する。代表工程には `Universal3Dsample` を使う。別のマシンでは `projectInputs` に原本フォルダーの絶対パスを指定する。既存ランナーの依存スクリプトは `corpus/_maintenance` から取得する。従来の個別 fixture を試すときは `projectInputs` を省いた設定で `-Samples` を使う。Grass・Terrain・SpeedTree の配布判定には R7 の個別証跡を使う。

正式受入は、登録した Unity／URP の組み合わせごとに、対象 Editor と URP を指定した設定および固有の Run ID で実行する。基準環境は `-Profile OmniRelease`、他の登録環境は `-Profile UnityUpgrade -Environment <登録名>` を使う。配布候補の SHA-256 は全環境で揃える。各コピーで対象プロファイルの URP を指定し、解決した実体を照合する。UnityUpgrade の Manager 操作記録は対象 Editor・候補・原本の組み合わせで取得する。

### 手動確認

```bat
Tools\Run-OmniManualAcceptance.bat manual-001 --plan-only
Tools\Run-OmniManualAcceptance.bat manual-001
```

Unity Hub の標準インストール先にある Editor と原本の組み合わせを列挙する。実行すると Enter ごとに作業コピーを用意して対象 Editor を一つ開き、閉じた後に合否とメモを記録する。各版で同じ候補を使い、標準状態、Omni 導入後、対数変換後の Play・描画・操作と Console を確認する。確認したシーンと工程、候補の SHA-256 は結果のメモに記録する。中断後は同じ Run ID で再開できる。対象一覧が変わった場合は新しい Run ID を使う。

手動結果は `TestResults/ManualAcceptance/<Run ID>/index.html` に表示する。画面を PNG または JPEG で各組の `captures` に保存すると、判定入力後に `Failed__<Unity版>__<プロジェクト>__<画像名>.webp` などを生成する。画像が無いケースも、判定・理由・Editor ログを一覧で確認できる。正式受入は `<results>/<Run ID>/index.html` に工程別の判定と証跡を表示する。画像比較の不合格はファイル名が `-不合格.webp` で終わる。正式判定と試行履歴の正本は同じフォルダーの `report.json` と `sample-attempts.json`。

`-Full` の受入では開始時に候補、原本プロジェクト、対象シーンと対象外の理由を `scene-inventory.json` に固定する。`index.html` から開ける `scene-ledger.csv` に、対象外と未実行を含む全シーンの Editor・Windows Player 判定、理由、証跡を記録する。Editor の画素数は各比較工程で記録された視点の最大値で、画素数を確定できない場合は空欄になる。Player が読み込むシーンはビルド報告に従い、ビルドに含まれないシーンも理由を記録する。Player がシーン単位のエラーを検出し終了した場合、実行環境とシーン件数を確認できれば、個々の読込・撮影結果を `player-check.json` から台帳に記録する。草・水面・霧では対象シーンの比較試験も用い、草の近接比較を予定した実行ではその結果も必要になる。Player 全体の判定はシーン単位の結果と併記し、シーンの証跡が不足している行は不足の理由とともに判定不能として記録する。

前回と今回の正式Runは `python -B Tools/SampleProjectAcceptance/image_report.py --compare-runs <前回Run> <今回Run> --output <新規フォルダー>` で照合できる。同じUnity・URPと対象プロジェクト集合を使い、両方のCoreのハッシュを照合する。`sample-comparison.csv` に各RunのEditorとPlayerの最新の試行、未実行理由、原本プロジェクトの指紋が同じかを記録する。`comparison.json` には判定ごとの集計と入力の指紋を残す。

### 正式受入の設定

全件実行前に実プロジェクトを先に検証する場合は `-Full -FirstSamples Universal3Dsample` のように指定する。対象集合は維持し、その先行集合が不合格または判定不能なら残りを `notRun` として保留する。Resumeでは合格済みサンプルを照合して再利用し、失敗した先行集合を再確認する。順序と先行集合も入力指紋に含める。

全件受入の Editor 工程を分割するときは `-Full -StopAfter samples -FirstSamples grass,fantasy -SampleBatch grass,fantasy` のように指定する。コーパスには `-CorpusProjects` を併用する。先行集合をすべて含む重複のない名前を指定し、優先度入力とは併用しない。`-PlanOnly` で各対象の Execute、Reuse、NotRun を確認する。対象全体と入力指紋は維持し、今回の起動だけを制限する。実行中の不合格・判定不能・前提不足で後続を止める。指定外の未実行分が残れば工程は Unavailable（終了コード2）となり、Player は起動しない。保留理由は `report.json` の `notRunReasons` に残る。同じ Run ID、同じ先行集合で `-Resume` を付け、次の範囲を指定する。全件を再開するときは `-SampleBatch` と `-StopAfter` を外す。保存済みの不合格も照合されるため、分割で不合格を取り消すことはできない。

**Omni Developer → 配布前のテスト** では、最初に更新した Omni を試すか新しい Unity 対応を試すかを選ぶ。「起動する Unity Editor」「テストする Omni 本体」「読み込みプロジェクトのフォルダー」を画面で選ぶと、検証用の JSON を `UserSettings/OmniDeveloperAcceptance.json` に自動で保存する。不足している項目は「検証に使う補助ファイルと保存先」から指定する。既存の JSON も同じ欄から取り込める。SHA-256 と実行の記録名は自動で表示する。準備確認の結果はログから、正式実行の結果は「今回の結果を開く」で一覧から確認する。

「配布前のテストをすべて実行する」は、環境から全サンプル・Player までを含む正式受入を開始する。事前確認で署名済みパッケージ、対象 Unity の描画検証記録、サンプルを照合する。描画検証記録は Editor のリビジョン、版別の変換器とシェーダー、実行時の共通シェーダー、実行時契約、依存パッケージが候補の定義と一致する場合に使う。アーカイブ内の共通シェーダーも読み、内容が記録と異なる場合は Unity の起動前に止める。「描画を検証済みの Unity・URP」から、組み合わせごとの記録ファイルを直接開ける。

ライセンスの確認記録と隔離実行サービスの場所は、既存のホスト設定から補完する。既定の参照先は `F:\OmniAcceptanceHost`。別の場所を使うPCでは `OMNI_ACCEPTANCE_HOST` で指定できる。登録済みの受付フォルダーはローカル描画確認の設定からも取得する。照合用 URP はサンプル集の対象 Unity の `base/Library/PackageCache` を優先する。新しい Unity への正式な対応確認に使う Manager の操作結果は、対象の Unity と Omni 配布パッケージで取得した記録を使う。

端末から設定を作る場合は、[設定例](../Tools/SampleProjectAcceptance/config.example.json)を作業用にコピーし、絶対パスを設定する。Unity のライセンスは事前に対象ホストで有効化し、`licenseEvidence` に準備済みであることを示すローカルファイルを指定する。ライセンス自体や認証情報は保存しない。最初の Unity 起動結果で利用できることを確かめる。`urpContents` は対象プロファイルの照合用 URP パッケージ原本とし、表示版が同じ場合も解決先の内容全体を照合する。埋め込み・ローカル版を使う場合も意図した原本を別に指定する。

`corpus` は既存の `G:\Unity\6.3\SampleProjects` のように、`source/<版>/<サンプル>`、`_maintenance/profiles.json`、`samples.json`、既存ランナーと依存スクリプトがある場所を指定する。配布できない素材の取得とコーパスの準備は外部入力とする。`bgo` には受入済み隔離描画 protocol を認識する CLI を指定し、単一の共有 state、登録済み mailbox、MemoryGuard を使う。旧 BGO85 CLI は protocol 応答を保持できないため、この受入入口には使えない。F 移行済みの環境では F の共有 state と作業領域を使う。`results` と `temp` は作成済みの専用出力ルートとする。

```powershell
$sha = (Get-FileHash -Algorithm SHA256 F:\OmniDistribution\Omni-0.1.0.tgz).Hash
.\Tools\Invoke-OmniAcceptance.ps1 -Profile OmniRelease -Config F:\OmniAcceptanceHost\release.json -RunId release-668-001 -Sha256 $sha -Full -Preflight
.\Tools\Invoke-OmniAcceptance.ps1 -Profile OmniRelease -Config F:\OmniAcceptanceHost\release.json -RunId release-668-001 -Sha256 $sha -Full
.\Tools\Invoke-OmniAcceptance.ps1 -Profile UnityUpgrade -Environment 6.6.9 -Config F:\OmniAcceptanceHost\upgrade-669.json -RunId release-669-001 -Sha256 $sha -Full -Preflight
.\Tools\Invoke-OmniAcceptance.ps1 -Profile UnityUpgrade -Environment 6.6.9 -Config F:\OmniAcceptanceHost\upgrade-669.json -RunId release-669-001 -Sha256 $sha -Full
```

`-Preflight` は入力、候補 SHA、共有 BGO の隔離描画 protocol、MemoryGuard の確認までで、Unity は起動しない。通常実行は隔離 desktop の `C/isolated-desktop` と GPU 排他を要求し、worker も自身の Running 状態と隔離・GPU の保留を照合する。protocol が未対応なら Unity 起動前に停止し、A/cli への fallback はしない。protocol の応答は実 Unity／GPU の非干渉・終了保証の受入証跡ではないので、実行経路が受入済みであることを別途確認する。Python が PATH にない場合は `-Python` で実行ファイルを指定する。実行中の他のジョブは操作しない。通信は `transport` で指定する。登録済み mailbox を使う `file` と、同じ共有 state への名前付きパイプを使う `pipe` を選べる。通信断時は台帳で元ジョブの終端を確認してから新しい Run ID を使う。

共有 CPU 配分が有効なブローカーでは、登録済み mailbox と `transport: "file"` が必要になる。`pipe` の設定は事前確認の時点で停止する。

### サンプルの依存アセットを事前確認する

サンプル工程を含む新規実行では、`Decals.unity` と `SSAO.unity` から参照される既知の URP サンプル資産を、Unity の起動前に照合する。対象と GUID は [依存アセット台帳](../Tools/SampleProjectAcceptance/sample_dependency_policy.json) にある。Scene が直接参照するマテリアルと Animator Controller、そこから参照する Shader Graph と Animation Clip について、指定のパスに実ファイルと `.meta` があり、GUID が一致することを確かめる。全アセットや任意のパッケージを網羅する検査ではない。

- 正式実行と同じ設定・対象・候補 SHA-256 で `-PlanOnly` を付けると、Unity を起動せずに先に確認できる。計画の終了コード 0 は一覧を出力できたことを示す。実行可否は `sampleDependencies.status` と `failedReferences` で確認する。`Unavailable` なら `scenes[].checks[]` の `referencedBy`、`guid`、`asset`、`missingFiles`、`observedGuid` を調べる。
- 通常起動で依存が不足した場合は、GPU の取得や Unity の起動より先に、Run の `sample-dependencies.json` に理由を保存して `Unavailable`（終了コード2）で止まる。コピー全体の入力ハッシュを照合し、試験用コピーも Editor 起動前に依存を照合する。
- 復旧する場合は、同じ URP の正規サンプル、または由来を確認できる同環境の正本を使う。参照元が期待する GUID とファイル・`.meta` の SHA-256 を確認し、元の相対パスへ組で戻す。一次参照と関連ファイルを揃えてから新しい Run ID で計画を作り直し、標準描画で対象が見えることと変換・再変換・復元・再適用を確認する。自動で別サンプルから補充せず、既存の資産や `.meta` の上書きが必要な場合は先に差分を確認する。
- 今回の復旧例は、`Decals.unity` の `Floor.mat`、`Blue.mat`、Blob Shadow のマテリアル・Shader Graph・Animator Controller・Animation Clip と、`SSAO.unity` の `Floor.mat`・`LightGray.mat`。共有する床を1件と数えて計7資産と対応する7点の `.meta` を確認した。

```powershell
# $config と $sha は正式実行用のホスト設定と署名済み Core の SHA-256
$plan = .\Tools\Invoke-OmniAcceptance.ps1 -Profile OmniRelease -Environment 6.6.8 `
  -Config $config -RunId release-next-668 -Sha256 $sha -Full -PlanOnly | ConvertFrom-Json
$plan.sampleDependencies | Select-Object status, failedReferences
```

## 工程と証跡

代表シェーダー工程の結果には、標準・変換・再変換・復元の各時点で、Terrain の `materialTemplate` と Renderer の素材スロットが参照する Material と Shader を記録する。GUID とローカル ID、Render Queue、キーワードを照合し、再変換では適用後の状態、復元では元の状態との一致を要求する。比較の起点には Unity が最初の保存で確定した Queue とキーワードを使う。描画を伴わない素材の診断結果は `material-lifecycle-diagnostic.json` に記録し、代表シェーダー工程の合格にはシェーダーの描画コンパイルも必要とする。

描画検証記録に配布プロファイルの依存に加えて試験用パッケージを記録した場合、その Editor 版で解決された追加パッケージも適合判定の対象になる。記録にある版と実体ハッシュを照合する。

`-Full` では共有ブローカーと `-Direct` の両方で、候補の SHA-256 とアーカイブの署名ファイルを、ジョブの登録前と worker の事前確認で検査する。配布元のコミットと書き出し証跡は、後述の受取証で照合する。

版別コーパス全体の正式受入には `-Full -CorpusProjects` を指定する。Unity 6.6.8の従来の29サンプル・251シーン枠は、ホスト設定の `corpus` にある `convert` プロジェクトから選ぶ。署名、描画検証記録、環境、代表シェーダー、代表描画、サンプル、Windows Playerのゲートは全件実行の手順に従う。事前に同じ引数で `-PlanOnly` を使い、コーパスのシーン数と対象外を確かめる。

Fantasy Kingdom の Loader が使う `HeightFog` と `CubeMapFog` は、配布サンプルに含まれる品質別のレンダラーにある。コーパス版では、初回の標準撮影より前に隔離コピーの各品質設定を対応するパイプラインに接続し、パイプラインのパスを `prepare-loader-pipeline.json` に記録する。このコピーを変換と Windows Player の入力に使用する。原本プロジェクトでは、原本の品質設定とパイプラインの対応を使う。

Fantasy Kingdom の `VFXTestScene` は、Windows Player が実際に撮影したカメラの `RadialCamera` の有効状態を、ビルド時の描画モードと照合する。床は、マテリアルとシェーダーが有効で、1秒固定の表示・非表示・再表示で床の画素への寄与と復帰を確認できた場合に合格する。原本シーンの指紋が一致し、GUID `17b0187c8b12d474fb6aeb1aa150a790`、File ID `239378781582670930` の床材が欠落する既知のケースでは、床を `Unavailable` と台帳に残し、撮影時のカメラを個別に判定する。床の証跡が欠けた試行や、ほかの素材欠落には従来の判定を適用する。画像の採点基準は共通の基準を用いる。Loader のロード結果と各シーンの判定を記録する。

URP の KeepFrame と TrailEffect は、各 Editor 工程で通常の Play Mode の連続フレームを撮る。KeepFrame は固定シードの粒子を先に描き、粒子を隠した最終フレームの履歴を比較する。TrailEffect は元の Sphere のアニメーションを固定時刻で進め、Main Camera と TrailCam の履歴マップを保存する。両方で同じ最終フレームの履歴あり、履歴なし、履歴再作成を照合し、履歴が表示されていること、同じ履歴を再現できること、標準と各工程が共通の画素差基準を満たすことを求める。標準へ復元した画像は、基準を超えた画素が0であることを確認する。正式判定は保存済み画像から履歴の寄与と画素差を再計算する。

### 描画差分の切り分け

原因が分からない描画差は、元の画角で再現させてから、差が出る要素や描画パスを一つずつ切り分ける。

1. **比較できることを確かめる。** 標準と対数のカメラ姿勢・投影・解像度・照明をそろえる。動く対象は時刻、乱数シード、シミュレーションの開始状態と進めたフレーム数もそろえ、標準を繰り返し撮って再現性を確認する。元の標準・対数・誤差と撮影条件を保存する。
2. **対象の寄与を確かめる。** 差が集中する領域を絞り、標準・対数それぞれで対象を表示・非表示・再表示する。表示を変えたときの画素差と再表示後の復帰を調べる。標準に写る対象が対数で欠ける場合は、全画面の色差と別に描画欠落として記録する。
3. **要素やパスの入出力を比べる。** 差の位置に応じて、材質のレイヤー、輪郭、深度・遮蔽、法線、影、霧、反射などから対象を一つ選び、両モードで同じ要素だけを無効にするか、パスの出力を個別に取得する。色は RGB と色差、深度は共通の物理距離と遮蔽、影は形・濃さ・落ちる位置など、出力に合う指標を使う。差が減った対照はその要素の関与を示す。原因の特定には、最初に差が発生した箇所と最終画像への影響を照合する。
4. **通常の条件に戻して再検証する。** 一時設定を復元し、元の症状を同じ条件と基準で修正前後比較する。閲覧用は標準 → 対数 → 誤差の可逆WebPとし、切り替えた要素、見る箇所、再現した差、確認できた範囲を添える。要素ごとの診断結果と、通常の合成画面の判定を記録する。

正式受入の Grass Player は、元の視点と近接視点を両方検証する。サンプルを絞った実行でも、起動環境で `OMNI_ACCEPT_GRASS_NEAR_VIEW=1` を指定すれば近接視点を追加できる。Player は元の視点での撮影後、地面から約0.8 mの位置へ移動し、手前3 mの地表に向けて、草と影あり・影なし・草なし・復帰を撮る。標準と Omni のカメラ条件を照合し、近接結果を `grass-near-player-pair.json`、画像を `scene-*.grass-near-*.png` に記録する。両視点を同じ許容値で採点し、差が範囲外か撮影証拠がそろわなければ Player 検証は不合格または判定不能になる。

同じ条件では Editor の Play Mode でも両視点を撮る。導入済み標準と対数再適用後それぞれのプロジェクトから起動し、Player と同じ撮影コードで草本体と影の寄与、撮影の安定、設定の復帰を確認する。標準と Omni のカメラ・描画条件を照合した採点は `grass-editor-pair.json` に保存し、サンプルの Editor 判定に含める。
正式判定（R6）では両 Editor の終了記録を確認し、採点を保存画像と撮影条件から計算し直す。

正式受入の保存済み画像から、`image_report.py --formal-visual <visual-parity.json> --policy <Run に固定した visual-policy.json> --all-steps --output <新規出力フォルダー>/WebP` で可逆の比較 WebP を1組につき1ファイル作成する。Pillow と Windows のメイリオが必要。元画像は記録済みの SHA-256 と照合し、各工程の記録済み判定を使う。標準・指定工程に続き、全差分・中間差・判定閾値の超過・最大差の4コマを表示する。RGB最大差16超が判定条件の場合、差分の3コマ目は17以上を示し、該当がなければ0画素と表示する。差分は RGB 各値を半分にした標準画像に、最小差を青 (127,127,255)、画像内最大差を赤 (255,127,127) とする共通の色尺度で重ねる。強調が1〜8画素のコマでは黄色い輪で位置を示す。画像下にしきい値、画素数・割合、差の指標を記録する。ファイル名にはシーン、記録済みの視点や時刻、工程を入れ、不合格は `-不合格.webp`、判定不能は `-判定不能.webp` で終える。元画像や照合情報が不足している工程には理由を記録する。

Toon の KageBall は、元の `Main Camera` の 640×360 撮影がそろったとき、球の下端と床の影を同じ範囲で切り出した標準・対数・差分の WebP を `詳細/` に追加する。`report.json` に領域ごとの超過画素数と RGB 最大差を残し、全画面は Run に記録した基準で判定する。

`review.md` には各画像の比較工程、記録から確認できる共通のカメラと時刻、見る箇所、差分画素数を添える。近距離の対照がある場合は撮影位置も記載する。機械処理では `report.json` の `comparisonContext` から両画像の撮影条件を参照できる。

修正前後を示す場合は、同じシーン・カメラ・時刻・解像度の標準画像を両方の参考にする。`Tools/SampleProjectAcceptance/image_report.py --compare-revisions <標準.png> <旧対数.png> <新対数.png> --output <出力.webp> --scene <シーン名> --threshold <RunのRGB閾値>` で、標準、旧対数とその差分4段階、新対数とその差分4段階を1ファイルに保存する。

Base の Cockpit と Oasis は時刻で描画が変わるため、各工程で 1 秒と 2 秒の画像を撮り、同じ時刻同士を既存の画素閾値で比較する。入力プロジェクトが解決した URP と各シーンのカメラで撮り、シェーダー時刻は撮影中にだけ Renderer Feature から設定する。画像が両方そろわない工程は失敗とする。

Base の ShipSetup はカメラを持たないモデル設定用シーンなので、全工程で試験専用の一時カメラを使う。Worm の表示・非表示・再表示を撮り、被写体が実際に映っていることと標準および各工程の画像が一致することを既存の閾値で確認する。Player のシーン読み込みでは元のカメラ構成を使う。

`water / WaterEffectBuffers` の水面判定は、表示・非表示・再表示の画素比較に加え、撮影の工程記録にある有効な対数カメラ数を照合する。変換・再変換・再適用は1台、標準・導入後・標準復元は0台を要求する。台数が異なる工程は不合格、記録がない工程は判定不能とする。

水面はシェーダー時刻を1秒に固定し、Play ModeとWindows Playerの通常フレームを640×360で撮影する。各工程で水面のみ、非表示、再表示、遮蔽物と水面、遮蔽物のみ、両方を復帰した画像を保存する。水面と遮蔽物それぞれの寄与、表示復帰、標準と対数の全6条件を共通閾値で採点する。Windowsの再集計には両方のビルドの撮影画像、対象カメラの記録、`water-player-pair.json`を使う。

LargeWorld の Editor 撮影では、サンプルの初回 `LateUpdate` が行う `FloatingOriginShift.ShiftIfNeeded()` を描画要求の前に呼ぶ。標準、変換、復元の各工程で同じカメラを使い、キャプチャの後はルート座標を戻し、シーン資産の内容が一致することを確認する。元シーンの SHA-256 が判定ポリシーと一致する場合、間隔5 cm以下と確認済みの五組について、赤のみ・青のみ・両方非表示の撮影で重なりを確かめる。両方の薄板の対照が背景と互いに区別でき、標準と変換後の色がそれぞれ異なる片方の対照だけに閾値内で一致する画素を、RGB 差分画素数と ΔE00 の採点から除外する。同じ判定を変換・再変換・再適用に使う。全画面の色調補正がある場合も、その描画条件で撮った対照画像の色を使う。各工程で生の差分・除外・判定対象に残った画素数を記録し、使用した対照画像の SHA-256 を残す。対照を使えない場合、標準どうしの比較、標準復元の比較には従来の閾値を全画素に適用する。Player はサンプルの通常のライフサイクルで原点を移動する。

- **条件をそろえ、差を分類する。** 標準と対数でカメラ・時刻・照明をそろえ、差分画素数と、差が属するオブジェクト・メッシュ・マテリアルを記録する。意図した仕様差を除き、同条件で LOD の選択・切替、影の表示範囲、対象の表示／非表示が異なる場合は、少数画素でも不具合とする。輪郭、深度・遮蔽・前後関係、透過・切り抜き、面内の色・霧・反射・SSAO、テクスチャ mip、影の形・濃さ、移動時の点滅や飛びも確認する。対象や材質に再現する系統差は画素数にかかわらず調査する。
- **元の距離と近接の両方で確認する。** 差が出た遠景の距離・視点と原画像を保存し、その前後の微小移動も両経路で同じ条件にして比較する。次に対象へ近づいて差の箇所と原因を切り分ける。必要に応じて対象だけを隠した対照や影だけを無効にした対照を撮る。LOD が疑わしいときは、遠景で差が出た LOD を近接でも強制し、距離だけを変えた比較と、同じ距離で LOD だけを変えた比較を分ける。自然な LOD の選択は強制を解除して確認する。ランダムに発生するパーティクルは、標準・対数でシード、再生開始点、撮影時刻をそろえる。別の対象を切り分ける場合は、両経路でパーティクルだけを一時非表示にした対照も撮り、撮影後に表示・再生・シード設定を戻す。パーティクル自体は、シードを固定して表示した画像で判定する。近づくと LOD、影距離、mip が変わるため、近接で差が消えた場合も、遠景は元の距離とその前後の証跡で判定する。
- **許容差の条件を確かめる。** 同じ LOD・メッシュ・マテリアルで、差が薄い輪郭帯に収まり、近接しても目立って広がらず、面内・前後関係・透過・影に系統差がなく、微小移動でも異常な点滅や飛びがない場合は、ラスタライズ由来の許容差に分類できる。調査が長引く案件はこの切り分けを優先する。判断がつかない場合は対象名、遠景と近接の原画像・差分、必要に応じて動きの証跡を示し、ユーザー判断に回す。
- **数値判定と現象分類を併記する。** 数値による合否と、現象の分類およびその根拠を同じ結果に記録する。現象分類を正式な合格条件に反映する場合は変更点を明示し、判定規則と実装をそろえる。

1. **環境**。Unity の起動ログから完全版と revision、Editor から解決済み URP の版・パス・由来を記録する。OmniRelease では、選択された URP ルールがプロファイルの指定と一致し、判定が `InRange` の場合だけ後続へ進む。UnityUpgrade では展開先の `Omni.ActiveShaderConverter.asmdef` にある Unity・URP の完全一致制約を、Editor コンパイル時の定義と実際のロード結果に照合する。対象版のプロファイルが有効で、展開が確定済みであり、記録済みの MVID とロードされたアセンブリの MVID が一致することも確認する。候補がゼロ・複数の場合の停止と未対応環境の案内にも実機の証拠が必要で、判定不能のまま後続を許可しない。
2. **代表シェーダーと復元**。Terrain Lit、SpeedTree 7 のメッシュ・ビルボード、SpeedTree 8、BakedLit、粒子3種、SSAO／GTAO を候補 Core で生成する。URP 用 SubShader を明示して全 Pass の頂点・フラグメントをコンパイルし、SSAO と GTAO はキーワードを分けて確認する。Face Plane は D3D12 で対象 SubShader が実際に選ばれたこととパスの順序を照合し、その全 Pass を Unity の通常描画経路で同期コンパイルする。パス名・段階・キーワード・診断を残し、元 Material と Shader の参照が復元されることを調べる。
3. **小規模描画**。URP Lit の専用シーンで霧と太陽影を有効にし、標準近距離・Omni 近距離・100m・共通論理座標 `1e21` を撮影する。標準100mも比較用に撮影する。対象あり・非表示の対照画像で RGB の最大チャンネル差が16を超える画素を数え、対象が描かれたことを先に確かめる。標準と Omni のそれぞれで、近距離では太陽影を切った画像、100mでは霧を切った画像を撮り、各対照で同じ指標の画素が16を超えて変わることを確かめる。標準と Omni の対応比較および Omni 近距離と巨大座標では、同じ指標の画素が0を合格条件とする。この専用試験は実サンプルの Terrain、LOD、ビルボード描画を代替しない。
4. **サンプル**。明示 `-Samples` はその集合のみを確認する。`-Full` を付けた新しい Run ID で全変換対象を走らせる。標準・導入後・変換・再変換・標準復元・再適用を確認し、既存の版別ランナーの工程を使う。Grass の変換以降は一つの Editor セッションで Manager と共通の切り替え処理を呼び、Grass 生成後の再コンパイルをまたいで４工程を確認する。ほかのサンプルは各工程を別々の Editor 起動で確認する。画像は全サンプルで標準との一致を判定する（`sample_visual.py`、閾値は `visual-policy.json`）。導入後（標準）の画像を基準に、変換・再変換・対数再適用は RGB の共通画素数と CIEDE2000 の共通上限を両方満たした場合に合格とする。標準復元と標準どうしの再現性は RGB で判定する。比較工程が不合格の場合は比較 WebP を自動保存し、結果の `comparisonImage` から確認できる。標準の2回の起動（標準・導入後）で画像が食い違う場面、背景だけの場面、撮影できるCameraが無い場面は判定不能とし、合格に数えない。判定不能は `visual-policy.json` の `agreements` に理由・合意者・日付を記録した場合だけ許す。色差の個別許容は採点時に指定の撮影範囲と画素を照合する。Cinemachine、SSAO、LargeWorld、MixedFOV、PaintSplat、Agora の確認済み境界差はサンプル、シーン、撮影枠、解像度、座標、標準と対数の RGB 値がすべて一致した画素を ΔE00 最大値の集計から外す。RGB の全画面判定と ΔE00 の平均・画素割合には元の値を使用する。結果の `maximumAllowance` に適用座標と補正前の最大値を記録する。fixture専用の判定（outlineの水色画素）がある場合は両方の合格を要する。各サンプルの結果は `visual-parity.json`、サンプルごとの試行の履歴は Run 直下の `sample-attempts.json` に追記する。代表の工程（環境・代表シェーダー・小規模描画）の試行も、代表サンプルの名前で同じファイルに追記する。`report.json` の工程は再開で上書きされるが、この履歴は消えない。WebPの書き出しにはPillowが必要。復元後はシーン別の Material・Shader・Queue・keyword の観測を導入直後と比較し、差があれば停止する。永続 ID を持つ Renderer の素材スロットと Terrain の materialTemplate も、導入直後と復元後で照合する。永続 ID を取得できない参照は件数を記録する。Omni が Terrain の植生を一部だけ準備した警告（`[Omni] Terrain vegetation was partially prepared`）はエラーとして扱う。Grass は各工程の設定・Material・Shader の GUID を記録し、復元と再適用まで揃わなければ合格にしない。この記録は Grass の実描画や Player 動作の証明には代用しない。
5. **Player**。`-Full` の全サンプル工程に合格してから、保存済みの変換状態とハッシュが一致する専用コピーで Player をビルドして起動する。既存の Player ハーネスの完了結果、カメラ、画像、エラーを確認する。サンプル工程の開始時に退避した元の `EditorBuildSettings.asset`（SHA-256 付き）を専用コピーへ戻し、有効かつ受入対象の Scene を元の起動順で先に並べる。続けて元の Build Settings にない受入対象の Scene も `Assets/` から追加する。正式判定では Build の Scene 一覧と Player がロードした各 Scene を、固定した対象表および実行結果と照合する。Editor の標準撮影で Game Camera が無かった Scene は、通常は Player で読込とエラー0を確認する。Fantasy Kingdom の Loader は起動後に追加ロードされた Demo のカメラで撮影する。Omni の Build 準備 API が見つからない場合はビルドせずに失敗とする。

Editor と Player の画像撮影では、画面出力用の有効なオーバーレイ Camera にも、ベース Camera と同じ撮影先の RenderTexture を描画中だけ設定する。画面表示と同様に、両 Camera が同じ出力寸法と深度バッファを使う状態で評価する。各描画の後に元の撮影先へ戻す。

標準との画像比較では、対数カメラの追加時に Unity Camera に設定された Near を論理 Near の初期値に使う。撮影は通常の切り替えで設定された論理 Near を使う。Grass の Player 比較では、標準の Near と対数の論理 Near を記録し、撮影条件が一致することを確認する。

`urpfog` の `Assets/URPFog/Scenes/SampleScene.unity` は、640×360 の対数への変換・再変換・再適用で、画面上端から数えた26行目に限り、RGB の最大差が23以下かつ差16超の画素が538以下の場合、その行の画素を合否の集計から除く。標準と同じ遠端を使うと差が0画素になることを確認し、既定の対数遠端との差を利用者が許容した。画像と結果 JSON に元の差を残し、行の外側と標準への復元には共通基準を適用する。

`-Samples` と `-Full` を省くと工程3まで実行する。`-StopAfter shaders` のように指定するとその工程までで止まり、残りは `NotRun` とする。再開時は同じ候補と対象範囲で `-Resume` を指定し、`-StopAfter` を後の工程に変更または省略できる。指定工程が選択範囲外の場合は拒否する。`player` まで実行するには `-Full` が必要である。ただし `-Samples base,grass,outline -WithPlayer` のように指定すると、その集合だけで Player まで進む先行確認になる。これはリリースの証拠にはならない（正式な Player 受入は `-Full`）。`-StopAfter` は工程の選択であり、Unity の非干渉や GPU を使用しないことの保証ではない。現行の代表 Shader 工程も Direct3D を使うため、共有 BGO の描画経路が未受入の環境では実行しない。

`outline` は PerObjectOutlineRenderGraph の `SampleScene.unity` を通常のサンプル工程で撮影する。640 × 360 の標準画像で球と立方体の内部、外周、背景、遮蔽位置の確認点が所定の色を示すことを確認し、変換・再変換・再適用では、全画面基準と各確認点の標準画像との一致を求める。標準復元は全画素の RGB 一致と共通のマテリアル参照の復元を求める。深度・ステンシルの直接観測は、修正の因果関係を確認する診断で採取する。

`toon` の `MirrorTest.unity` は、主カメラを撮影解像度で一度描画してから鏡を更新し、全景を撮影する。同じカメラで反射テクスチャを黒に差し替えた対照と、元の反射を戻した画像を撮り、各 Editor 工程で反射が実際に画面に寄与し、戻した画像が再現することを確認する。標準・対数・標準への復元は全景に共通の画素差基準を適用する。

`rsuv` の Editor 撮影は、頂点アニメーションを経過1秒に対応するフレームに合わせる。Agora では、シーン内の固定IDから個体ごとのシードを決め、描画モード切替前にサンプル本来の初期化で外見・スケール・再生オフセットを決定する。LookDev はシーン読み込み時の共通シードを使う。各段階で個体ID・外見・スケール・再生オフセット・描画フレームを記録する。記録の欠落や不一致がある組は判定不能とし、同じ入力がそろった標準の独立起動と対数・標準への復元に共通の画素差基準を適用する。

Fantasy Kingdom の `Loader.unity` は、Player まで実行する受入で、全 Editor 工程に起動画面の Canvas と想定どおりの切替結果が残った場合に限り、撮影判定を Player 工程に引き継ぐ。この判定はコーパスと原本の両方に適用し、それぞれのシーンの配置を使う。対数への切替では、共有 URP Renderer Feature だけに属する材質に手を加える前に、切替対象なしとして `PreValidation` で停止することを確認する。Windows の試験ビルドでは Loader を先頭に置き、残りのシーンの相対順序を保つ。Player は Loader 本来の追加ロードで各シーンが一度ずつ読み込まれ、パネルのフェードが進んだことを確認し、ロードされた Demo のカメラで撮影する。ロードの証跡は `scene-0.loader.json` に記録する。

`fantasy` の `Demo.unity` は、同じカメラでシェーダー時刻1秒と2秒を撮影する。各時刻で標準・対数・標準への復元を比較する。滝や植物の差が時刻によって移動するかは、同じ描画モードの1秒と2秒でも確認できる。

`volumetric` の透視・正投影シーンでは、各 Editor 工程で同じカメラ・時刻を使い、霧あり、体積霧の描画機能だけ無効、描画機能を復帰した画像を撮る。通常画像と無効時の差で霧の寄与を確かめ、復帰画像と標準・対数の通常画像を共通の画素差基準で判定する。

URP 17.6.0 と 17.7.0 の `GlitchEffect.unity` は同じカメラで 0.13 秒と 0.41 秒を撮影する。各時刻・工程で通常撮影後に `Render Glitch Objects` だけを無効にした対照を撮り、有効状態に戻す。標準2起動の効果の寄与が画素差の基準を超え、相互に再現することを確認する。変換・再変換・復元・再適用では、全画面画像の一致に加え、効果の寄与率が標準の寄与率から許容差内に収まることを求める。単色と深度比較の対照は、描画欠落の原因を調べる診断で使う。

同じ公式サンプルの `DistortTunnel.unity` は、固定シードで粒子を時刻0からシミュレートし、サンプル既定の視点と `ThrusterTrail_B` までの距離を4分の1にした視点から、それぞれ1秒・2秒を撮影する。両視点で `ThrusterTrail_A` と `ThrusterTrail_B` の Renderer だけを非表示にした対照も撮る。標準の近距離画像が既定の視点と区別でき、標準・対数の各視点で Trail が描画されることを、画像と寄与率で確認する。標準復元の全画面は、最大 RGB チャンネル差が16を超える画素を0とする。

正式判定（R6）は、GlitchEffect と DistortTunnel の全画面の一致と効果の寄与を、各工程の通常画像と効果を外した対照画像から再計算する。GlitchEffect で合意済みの差は、`visual-policy.json` に登録した撮影枠、座標、標準と対数の RGB がすべて一致した画素に適用する。

全サンプルの Editor 比較と Windows Player の撮影では、シェーダー時刻を既定の1秒に固定し、前フレーム時刻を1/60秒前に設定する。変化を検証するシーンは各試験の時刻と手順を使う。Editor の `fixedTimeCaptures` と Player の `scene-*.clock.json` に、カメラ、時刻、時刻設定パスの実行回数を記録する。画像の記録が欠ける場合、またはカメラや時刻が所定の条件に合わない場合は判定不能とする。Player のロード待機と、スクリプト・物理・履歴が進む条件は、各試験の実行時の扱いに従う。

対象固有の失敗・判定不能は対象別に記録し、同じ工程内の独立した後続対象を続行する。共通の隔離・メモリ監視などの障害で後続の結果を信頼できない場合や、明示した先行 Gate が通らない場合は、理由と未実行対象を記録する。失敗した工程に依存する後続工程は `NotRun` として残る。worker は最初に合格しなかった工程で止まり、その工程が Unavailable なら終了コード2、Failed なら1、選んだ工程が全て Passed なら0で終わる。Player 工程で受領記録や撮影が無い対象も、理由を残して Unavailable とする（メモリ監視が外れた工程は Failed）。BGO は worker の0以外の終了コードを全て Failed（1）にまとめるが、返事の `task.exitCode` に worker の終了コードを残す。入口はこれを `<results>/<RunId>/broker-result.json` の `workerExitCode` に写し、BGO が Failed で worker が2なら2を返す。そのため入口 `Invoke-OmniAcceptance.ps1` の終了コードでも1と2を区別できる。BGO 自身の取消・判定不能（メモリ圧迫による取消など）は BGO の終了コード2をそのまま返す。工程ごとの判定は `report.json` の工程の `status` で確かめる。結果の正本は `<results>/<RunId>/report.json` で、`sample-attempts.json` と工程別の `corpus-execution.json` を合わせて対象別の試行と中断範囲を照合する。`-Resume` は候補・Editor・URP 原本・コーパス入力・ランナー・ハーネス・選択サンプルの指紋と、合格済み工程の証跡ハッシュを照合する。失敗工程の再実行は新しい専用コピーを使う。入力を更新した場合は新しい Run ID を使う。

同一条件の `-Resume` では、採点を完了したサンプルの画像と判定のハッシュを確認し、合格・不合格ともに引き継ぐ。不合格は再開後も不合格として集計し、Player の入力一覧に含めない。撮影中の停止、共有環境の障害、判定不能のサンプルは、再開時に専用コピーで実行する。候補や採点条件を変更した場合は新しい Run ID での検証が必要になる。

候補に対象環境の認定 Grass プロファイルが0件の場合、Grass は Editor 起動前に `NotRun` とし、`report.json` の `notRunReasons` と試行履歴に理由を記録する。独立した後続対象は続行するが、Grass を `-FirstSamples` に指定した場合は後続対象を保留する。Grass が未実行のサンプル工程は合格にならない。

元サンプルと URP 原本の指紋は、投入側が GPU 排他の取得前に計算し、Run 直下の `tree-identity-*.json` とその SHA-256 を worker へ渡す。worker は渡されたファイルの SHA-256、対象名、パスを照合し、候補・Editor・ハーネスなど残りの指紋を自分で計算する。元データの内容は従来どおり、専用コピーの作成直後と、Unity が解決した URP の確認時に同じ指紋と照合する。`-Resume` で指紋が `report.json` と異なる場合は、GPU を取得せずに停止する。再開 worker は排他取得後にも元入力の指紋を計算し、待機中に内容が変わった場合は合格済み工程の証跡を引き継がずに停止する。この引数を持たない保存版ハーネスの Run は、worker 内で全指紋を計算する。指紋計算、専用コピー、画像判定、チェックポイント保存の所要時間は Run 直下の `phase-timings.json` に追記する。このファイルは工程の証跡ハッシュに含めず、合否にも使わない。

全件テストは固定した対象と候補で実行を開始した Run を1周とする。完走は指定した全対象・工程に到達したことを示し、合否は別に記録する。個別・部分試験、同じ Run の続行、Unity の起動回数は周回数から除く。周回、対象の内訳、原因単位の不具合、中断理由と次の修正群は[受入計画の実行履歴](Plans/0.1.0/OmniUrp668ReleaseAcceptance.md#29対象の実行履歴)に記録する。

Grass は、固定した Core の同梱台帳について、全行の必須項目・ID の一意性・SHA-256 の形式・認定行の Editor revision を検査する。そのうえで Editor の完全版と解決済み URP の版・内容 SHA-256 が一致する認定項目が１件あることを、Grass 用 Unity の起動前に確認する。台帳の不備、該当０件・複数件は Grass の失敗として記録する。認定項目がある場合も、通常 Manager が実行時の環境を照合し、生成・描画・復元を受入工程で確認する。

制御部分は Unity を起動せずに `python -B Tools/SampleProjectAcceptance/test_accept.py` と `test_visual.py` で確認できる。実行ログがない組合せや Pass は未検証として記録する。

開始前に、この Windows ユーザーの Omni の EditorPrefs を確認する。Unity が保存する Omni Manager、Menu Inventory、Light Probe Space Validation のウィンドウ配置の各5項目（`x`、`y`、`w`、`h`、`z`）と、ローカル描画報告の再開に使う照合キーは、判定と入力指紋から除外する。正式 Run は切替 API を直接呼ぶため、Manager だけが読むプロジェクト別の変換器承認も除外する。Manager の実操作は採取した画面・入力・資産の証跡で別途照合する。BRG シェーダーのストリッピング設定の復旧記録は、絶対パスで示された元プロジェクトのボリュームにアクセスでき、プロジェクトが存在しないことを確認できた場合に限り除外する。それ以外の Omni の設定は、既定値との一致を確認し、入力指紋に Python のバージョンと共に含める。

実行中に MemoryGuard の状態記録が一時的に途絶えた場合、アクティビティ登録を維持できる間は、次の Editor／Player を起動する前に最大480回、1秒間隔で復帰を確認する。メモリ使用率が起動上限に達した場合、状態記録を読めない場合、アクティビティ登録が失効した場合は、その時点で起動を中止する。

## 共有ブローカーなしの Windows 実行

VFX Learning Templates の個別比較は正式受入とは別の描画診断です。`TestResults/Review103-668/continue-direct.ps1 -VfxBatch -CheckOnly` で展示台帳、原本、Unity／URP、固定候補を読み取り照合し、実行時は `-CheckOnly` を外します。別の試行には `-VfxBatchRunId s668-vfx-b2` のように新しいIDを指定します。各工程のEditorで展示を巡回し、対象の `ViewPoint` と60 Hzの固定フレームで表示・非表示・復帰を撮影します。最初の標準で成立したフレーム数を後続工程に引き継ぎます。展示の撮影だけが時間切れになった場合は、カメラの撮影設定を戻し、取得済みフレーム数と理由を記録して巡回を続けます。工程別の画像、表示確認と機械判定、未計測理由は Run の `results/vfx/vfx-batch-summary.json` と `results/vfx/vx/` に保存します。閲覧用WebPは比較が成立した時点で公開し、差し替え前の画像はRunに保持します。

個別比較の機械採点は、固定フレーム、シード、カメラ、シェーダー時刻、Animator の姿勢と粒子系ごとの描画状態を照合します。固定したシーン時刻や Animator の条件を照合できない撮影は判定不能です。表示・非表示・復帰で対象の描画を確認したうえで、1画素の境界帯を計測し、帯の外側の形状と色を採点します。Collision Advanced の作者視点・1秒・640×360では、手が粒子と独立して写っていることを各工程と再表示で計測します。標準で手が確認できた範囲のうち、対数側の輪郭から1画素を超えて欠ける部分があれば不合格です。機械結果と、元画像のハッシュにひも付く目視判断はそれぞれ記録します。

一部の展示を再撮影するときは、新しい Run ID と `-VfxBatchConditions` に `Review103-668` 内の設定JSONを指定します。展示のグラフ名ごとに候補フレーム数 `frames`、必要に応じて画角 `fieldOfView` とシーン時刻の固定 `freezeScene` を設定します。視点は展示の `ViewPoint` を引き続き使い、撮影条件を Run の入力記録に保存します。`-VfxBatchRunId s668-duotone-vfx-b1` は Duotone の同じカメラで `Balls` と `Ribbons` を巡回します。`Balls` の GameObject と Renderer は撮影中だけ有効にし、画角とカメラの動きを固定します。原本シーンは保存し直さず、グラフの有効化は撮影記録に残します。

Shader Graph の `URP_Particles_Shaders` は同じ実行入口の `-ParticleShowcases` で撮影します。6展示の各1秒・2秒で粒子を表示・非表示・復帰させ、粒子の描画が画像に寄与したかを `showcase-particle-visibility.json` に、標準と対数の比較結果を `showcase-parity.json` に記録します。

共有ブローカーを使わずに実行するときは正式コマンドに `-Direct` を付けます。これにより、同じ凍結済みハーネスの worker を、この実行が所有する Windows Job と入力に使われない専用デスクトップで起動します。Editor／Player の PID、起動時刻、Job、実行デスクトップの照合と、全件の判定条件は共通です。署名済み Core の SHA-256 を固定し、`-Full` を指定してください。

```powershell
./Tools/Invoke-OmniAcceptance.ps1 -Profile OmniRelease -Direct -Full -Config <ホストJSON> -RunId <ID> -Sha256 <SHA>
```

Direct 設定で `bgo`、`bgoState`、`mailbox` は省略できます。実行結果は Run 内の `direct-*/` にある子プロセスのログと `result.json` に記録します。Direct 同士は同じ Windows セッション内で排他し、別の Unity Editor が検出された場合は開始を拒否します。ほかの起動経路を使う GPU 作業とは、開始前に作業時間を調整してください。

## 候補の受取証とリリース判定

書き出した署名済み tgz と `Omni-<ver>.package-manifest.json` を `Distribution/<ver>/` へ写し（このフォルダーは README 以外 git に入れない）、同じ checkout で `dotnet run --project Developer/Omni.Developer.Cli.csproj -- release receipt make Distribution/<ver>/com.alonecraft.omni-<ver>.tgz --manifest Distribution/<ver>/Omni-<ver>.package-manifest.json --output Distribution/<ver>/receipt.json` を実行する。正式 Run の `-Config` の `package` にもこの tgz を指定し、受入品と配布品を同じファイルにする。受取証には tgz の SHA-256、署名の有無、package.json に Unity が書いた git の revision、HEAD、Core の元ファイル（`Assets/Omni/Core` と `Packaging/packages.json`）に未コミットの変更が無いかを残す。

リリースの可否は `python -B Tools/SampleProjectAcceptance/verdict.py --scope <scope.json> --results <results> --catalog <コーパスの samples.json>` で出す（見本は `release-scope.example.json`）。R1〜R12 の12項目がすべて Passed のときだけ `releasable` になる。次の場合は不可とする。

- 受取証が署名済みを示さない、tgz のパッケージ直下に空でない通常ファイルの `.attestation.p7m` が一つだけ存在することを確認できない、元ファイルに未コミットの変更があった、tgz 内の `package.json` の revision・受取証の revision・記録時の HEAD が一致しない、正式 Run の候補が違う（R1）。署名ファイルの検査はアーカイブの構造を確認する。
- スコープの `exportManifest` が参照する書き出しマニフェストがない、受取証に記録した SHA-256 と違う、または署名済み Core のハッシュ・サイズ・製品版・書き出し Editor 版が一致しない（R1）。書き出し Editor 版と受入を実行した Editor 版は個別に記録する。
- 正式 Run が Full でない、対象がカタログより少ない、工程の証拠が合格後に変わった、判定したハーネスがコミット済みの版と違う（R2〜R5）
- `OmniRelease` の Editor 起動ログに指定リビジョンがない、解決済み URP の内容がプロファイルで固定した SHA-256 と異なる、変換器の選択結果が一致しない、またはこれらの証跡がない（R2）
- 代表描画の原画像５枚、各画像の対象非表示対照、近距離の影と100mの霧の対照が欠けている、または保存画像の再比較が既定の条件を満たさない（R4）
- Editor の導入前・導入直後・変換・再変換・復元・再適用の各工程、または Player のビルド対象が、固定した Scene 台帳と一致しない（R5、R8）
- Player のビルド・起動・完了記録や、ビルド順に対応する各 Scene の読込、エラーログ、撮影記録が不足している。ビルド対象を Windows x64、バックエンドを Mono、描画 API を D3D12 に固定し、起動した Player の `completed.json` で環境とビルド時の Unity 版を照合する。撮影対象外とするカメラなし Scene は標準 Editor の観測と照合する（R8）
- Grass Player の標準・Omni 双方で、元の視点と近接視点の草本体と影の寄与、撮影の安定、状態の復帰、同一カメラ条件の画像比較を保存された対照画像と実行記録から再確認できない（R8）
- 同じ候補 SHA の Run を範囲表に列挙していない、または失敗した試行を environment／harness として理由付きで分類していない。代表の工程が一度失敗し、同じ Run の再開で合格した場合も、その失敗の分類が要る（`stage` は `environment`・`shaders`・`render`、`sample` は代表サンプル）。製品の失敗は分類で消せない（R5）
- 標準との画像一致または Player の判定が Passed でないサンプルがある（R6、R8）
- Water の Editor 画像に、各工程の Ocean 表示・非表示・再表示の対照がなく、水面の寄与と復元後の画像一致を保存画像から再計算できない（R6）
- Per Object Outline の Editor 画像に、各工程の輪郭機能の表示・非表示・再表示の対照がなく、輪郭の寄与と復元後の画像一致を保存画像から再計算できない（R6）。外周・内部・遮蔽の確認点も引き続き検査する。
- ShadingRateDemo の LOD シーンで、各工程の草メッシュの表示・非表示・再表示の対照がなく、草の寄与と復元後の画像一致を保存画像から再計算できない（R6）
- ShadingRateDemo の `MDI-Demo` で、各工程の間接描画の草とトラクターを個別に表示・非表示・再表示した対照がなく、それぞれの描画への寄与と復元後の画像一致を保存画像から再計算できない（R6）
- Visual Effect Graph の URP テンプレートで、各 Editor 工程の Play Mode における固定1秒の粒子シミュレーションと、カメラの標準・対数状態を確認できない。または、通常のカメラ描画で TAA 履歴とジッター位相をそろえた表示2枚、非表示2枚、再表示直後と次の各1枚を記録できず、保存画像から撮影の再現性・粒子の寄与・再表示後の一致を確かめられない（R6）
- 機能 fixture、範囲の合意、clean import、UI の1回確認、文書の確認に、証拠ファイルと SHA-256 が無い（R7、R9〜R12）。R7 の証拠は候補 SHA-256 を示す `candidateSha256` と、`features` 内の `Terrain`、`SpeedTree`、`Grass` ごとの `status` を持つ JSON とする。各項目の `Passed` は同じ候補の実測記録を確認して付け、`artifacts` に実測ファイルの `path` と `sha256` を1件以上記録する。相対パスは R7 の JSON を基準とし、絶対パスも指定できる。判定時にファイルの存在、非空、SHA-256 の一致を確認する。合意済みの制限を示す `AgreedLimitation` は理由 `reason` と R9 の証拠の SHA-256 `scopeAgreementSha256` を記録する。

Shader Graph 17.6.0 の HDRP 4シーンと Built-in 1シーン、Visual Effect Graph 17.6.0 の HDRP テンプレート1シーンは、元のシーン一覧に残し、工程記録にパイプライン対象外の理由を付ける。受入ランナーはこれらのシーンを開かず、Player ビルドには URP 対象のシーンを含める。除外は `SampleAcceptance.cs` の完全なパスに限り、似たファイル名やフォルダー名をまとめて除外しない。URP 対象シーンの欠落スクリプトや描画の失敗は通常の判定に従う。

ShadingRateDemo の `LOD.unity` で、固定の `GrassLOD1` に元の間接描画用 `ParticleMat` が付いている場合、標準工程は受入用コピーのその参照を両面の URP Unlit に置き換える。テクスチャと α 閾値は `MDI-Demo` の草の遠景形状に合わせる。変更は `baseline.json` の `sourceAdjustment` に記録する。同じコピーで変換と復元を行い、Player は検証済みの変換後のコピーから作る。`MDI-Demo` の間接描画用マテリアルや元のコーパスには触れない。

R7 の記入例では、実測を確認した項目だけに `Passed` を設定する。次の例は Terrain のみ確認済みで、R7 全体は保留となる。

```json
{
  "candidateSha256": "<受入候補のSHA-256>",
  "features": {
    "Terrain": {
      "status": "Passed",
      "artifacts": [{"path": "terrain/report.json", "sha256": "<実測ファイルのSHA-256>"}]
    },
    "SpeedTree": {"status": "NotRun"},
    "Grass": {"status": "NotRun"}
  }
}
```

制御試験は `test_verdict.py`。CI（`.github/workflows/release.yml`）は Core を作らず、タグなどの検査だけを行う。Release は、判定が releasable になった後に手元で `Packaging/publish_accepted_release.py` が作る（手順は `Packaging/README.md` の「リリースの手順」）。

実行中の Run の進み具合は `python -B Tools/SampleProjectAcceptance/progress.py <results>/<RunId>` で出す（BGO の照会はしない）。合格・失敗・判定不能・実行中・未実行の件数と画像判定の内訳を表示する。概算の残り時間には、この Run のサンプルごとに計測された Editor プロセス時間の中央値を使う。変換器の準備を含め、複数工程が共有するプロセスは1回だけ数える。共有 GPU の待ち時間や Player の所要時間は、この概算に含めない。Player は、その Run で1件終わるまで未計測と表示する。

環境照合・代表シェーダー・小規模描画が中断した場合、最後の BGO 試行の実行時刻と Editor の起動記録を照合し、該当工程を進捗上の `Interrupted` として表示する。`stageInterruption` に対象サンプル、ジョブ ID、終了理由、起動記録への参照を出す。正式判定は保存済みの `report.json` で確認する。
## 受理した描画報告の回帰登録

開発者が内容と再配布の可否を確認した後、独立再現済みの報告を次のコマンドで登録できます。同じ ID の上書きはエラーになります。

```powershell
dotnet run --project Developer/Omni.Developer.Cli.csproj -- acceptance register-issue $report --issue OMNI-123 --fixed-converter $converterBuild --fixed-rule $rule
```

登録先は `Tools/SampleProjectAcceptance/IssueCases/<ID>/` です。再現シーンと meta、発生時の版、修正した変換器・規約、確認済みの ROI と閾値を保存します。OmniRelease と UnityUpgrade の render 工程は、代表描画の合格後に登録ケースを隔離コピー内で再実行します。実行時のケースをハーネスとともに固定し、修正後の反復値・対照・判定を Run の `issue-<ID>.json` に残します。[利用者側での再現検証](../Assets/Omni/Core/Documentation/IssueReporting.md)
