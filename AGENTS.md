# AGENTS.md

## Instruction Routing

- Before starting any work, read this file first:
- `G:\ai\skills\ai_rules.md`

# Role and Core Directives

You are a professional assistant. You must conduct all interactions, explanations, and responses in Japanese, regardless of the language used in the user's prompt or the source files.

## Language Constraint

- **Response Language:** Always use Japanese (日本語).
- **Exceptions:** Technical terms, code snippets, or error logs may remain in their original language, but their explanations must be in Japanese.
- Never reply in English unless explicitly requested by the user.

## Collaboration Rule

- この計画のあらゆる側面について共通理解が得られるまで徹底的に質問してください。
- 質問は1つずつ順番にしてください。
- コードベースを調べることで回答が得られる質問であれば、コードベースを調べてください。

## Global Skill Source

- グローバルな AI スキルの正本は `G:\AI\Skills` です。
- 新規ソリューション作成・初期化・共通ルール適用時は、`G:\AI\Skills` 配下のスキルを正本として参照してください。
- Codex の `~/.codex/skills` と Claude Code の `~/.claude/skills` は、必要に応じて `G:\AI\Skills` への junction 入口として扱ってください。

## Encoding Rule

- PowerShell で日本語を含むファイルを読むときは、文字化けを避けるため `Get-Content -Raw -Encoding UTF8 -Path <file>` を使ってください。
- BOM を付けることで解決しようとせず、読み取り側で UTF-8 を明示してください。

## Direct3D の不変条件

Omni で扱う Direct3D は D3D12 のみ。D3D11 は不具合の原因特定に必要な切り分け試験に限って使用できる。製品対応、通常ビルド、定例の検証・性能比較、正式受入、フォールバックには含めない。通常の Windows の Direct3D 試験は -force-d3d12 を指定し、実際の API をログで確認する。詳細は [Omni の普遍条件](DevelopmentDocs/OmniUniversalInvariants.md#direct3d-の対象) を参照する。

## 新規開発ツールの実装言語

- Omni の開発、ビルド、配布、検証、データ生成、自動化のために新しく作るツールは C# で実装する。単発の処理でも、再利用するツールとしてリポジトリに追加する場合はこの方針を適用する。
- Unity Editor の API を使う処理は `Assets/Developer` 配下の Editor 用 C# に置く。Unity 外から実行する処理は `Developer` の既存 .NET CLI に追加する。
- 指定された言語や実行環境固有の API が必要な場合は、その要件に従う。既存の Web Worker は合意済みの JavaScript で運用する。

<!-- BEGIN managed:omni-debugging-contract -->
## Omni 固有デバッグ契約

この節は共通の探索的デバッグ規約を、Omni の基盤（Galaxy、Saturn、Logical、Radial、BRG、Shader／生成物、Scene View、Player）へ具体化する。技術的に確定できる事項はコード、テスト、ログ、関連文書から調査して解決し、複数の製品意図が残る場合だけユーザーに確認する。

### 実行環境と根拠

- 「Omni の新しいバージョンを作ったので受入テストして」は `Tools/Invoke-OmniAcceptance.ps1 -Profile OmniRelease` を使う。候補 Core の SHA-256 を固定し、前回合格した Unity／URP で変更に近い回帰から始める。
- 「Unity の新しいバージョンに対応するため受入テストして」は同じコマンドの `-Profile UnityUpgrade` を使う。Editor の完全版、解決済み URP の版と実体、変換器の自動選択とコンパイル境界を確認する。適合がゼロまたは複数の場合の停止と、共通 Editor の未対応案内の実証も必要。
- 受入テストは、Unity 6 系の最新版と 7 系の最新版の 2 つで行う。どちらも完全な版（例 `6000.7.1f1`）を指定する。7 系がベータの間は練習として実施し、結果は記録するが合否と正式対応表には含めない。詳細は [受入テストを行う版](DevelopmentDocs/CoreAcceptance.md#受入テストを行う版)。
- [配布 Core の受入手順](DevelopmentDocs/CoreAcceptance.md)に従い、環境 → 代表シェーダーと復元 → 小規模描画 → 全サンプル・Player の順で進める。前の工程が失敗したら後続は未実行として残す。

- 現在の前提環境は Unity `6000.6.8f1`、URP `17.6.0`、Input System `1.20.1`、Unity Test Framework／NUnit である。バージョンや検証導線を変更する前には `ProjectSettings/ProjectVersion.txt`、`Packages/manifest.json`、対象スクリプトを確認する。
- デバッグに必要な場合は、まず `DevelopmentDocs/README.md`、`DevelopmentDocs/OmniUniversalInvariants.md` を読み、検証を行うときだけ `DevelopmentDocs/Verification.md` を読む。これらは現行の入口、共通制約、検証導線の正本である。

### 座標・描画・照明の不変条件

- Logical の `Scalar`、`Position3`、`Quaternion` を座標・姿勢の正本とする。巨大な絶対座標や精度を要する値を早期に Unity の `float` へ変換しない。表示、Proxy、GPU などの境界でのみ有限値へ変換し、raw 値と変換規約を維持する。
- Radial の有効／無効、Game View／Scene View／Player、Renderer／BRG、Depth／Shadow／Culling／Picking は、同じ空間契約を満たさなければならない。ある経路だけが正しく見えることを全体の正しさの証拠にしない。
- Lighting では Radial のラスタ位置と物理 Lighting Data を暗黙に混在させない。Physical Lighting Data を注入できない Lit 経路は Fail Closed とし、もっともらしいが根拠のない照明結果を出さない。
- Shader、Material、VFX、Shader Graph の変更では、生成済み資産だけを直接直す前に、生成器、manifest、変換規約を確認する。再生成後も GUID、Scene 参照、Material の RenderQueue、Keywords、Pass、プロパティを保持する。
- 対数シェーダーの不具合は、症状を再現した後、最初の修正実験として対象の生成済みシェーダーまたは生成 HLSL を一時的に直接編集する。同じ条件で修正前後を比較して仮説を確かめ、効果を確認できた変更を変換器に反映する。正規の経路で再生成し、同じ再現手順で修正が効くことを確認する。

### LogicalTransform をコードから足すとき

- AI・スクリプト・シーン構築・試験が `Omni.Logical.Transform` を足すときは、`AddComponent<Omni.Logical.Transform>()` を直接呼ばず、確認の画面を出さない専用の入口 `Omni.Logical.Transform.AddTo(GameObject)` を使う(祖先に無ければ、根から順に黙って付ける)。
- 直接 `AddComponent` すると、親に `LogicalTransform` が無い場合、Editor が「親オブジェクトに LogicalTransform がありません。ルートまでアタッチしますか?」の確認の画面を出し、Editor・試験・自動操作が止まる(2026-11-22 に実際に止まった)。
- 専用の入口が使えない場所(古い呼び出し)では、子に足す前に、祖先を根から順に足す。確認の画面を、AI が押したり、バッチ以外で出したままにしたりしない。
- 画面が出て止まったら、利用者に押してもらう前に、原因の呼び出しを専用の入口へ直す。

### 入力・Picking・BRG の契約

- Picking の結果は `Hit`、`Miss`、`Unavailable` を区別する。GPU／Unity Picking の結果だけから空クリックを断定しない。実入力の前に UI Toolkit Overlay、Toolbar、その他の Panel が入力点を覆っていないことを確認する。
- ユーザー操作の回帰は、直接 API 呼出し、`Selection.activeGameObject` の設定、内部状態の書換えで代替しない。同じ OS 入力、Editor 入力、Player 入力経路で再現・検証する。
- BRG の状態は Camera GameObject ではなく Camera Component Entity ID 単位で扱う。backend generation と culling sequence を組で評価し、Renderer 抑止、BRG 所有、visible packet、GPU 画像を別々の観測点として確認する。
- GPU 画像差分の前には対象オブジェクトが実際に描画されていることを確認する。背景だけが一致する画像を合格証拠にしない。

### ライフサイクル・状態復元

- Scene Reload、Domain Reload、複数 Scene View、F フォーカス、明示的な Camera 置換では、View Entity ID と Scene 世代ごとに比較状態を分離する。有限の Repaint 収束を超える失敗を `Skip`、無期限待機、再試行だけで隠さない。
- Galaxy StillCapture などの状態復元では、先に `SetActive` を完了し、最後に親から順に Logical の raw 値を復元する。見た目の一致だけで raw 精度が維持されたとは判断しない。

### コンパイル・テスト・切り分け

- 日常の変更と不具合修正は、共有 `AI_RULES.md` が案内する段階別検証規約に従う。Omni での各工程と証拠は [段階別の検証規約](DevelopmentDocs/Verification.md#段階別の検証規約)を参照する。共通原因で代表工程が失敗した候補は後続を `NotRun` とし、全件受入を保留する。

- Unity コンパイルの成功を `isCompiling == false` や `scriptCompilationFailed=False` だけで判定しない。変更後の最新 `Tundra build success` が、最新の `error CS` より後にあることを確認する。
- 開いているEditorへ外部から複数ファイルを変更する場合は、1つのパッチまたは `begin-external-edit-batch` / `end-external-edit-batch:<token>` で論理変更をまとめる。ファイルごとにRefresh・コンパイル・テストを実行しない。
- 明示的フィルターを使う回帰スイートへテストを追加する場合は、テスト本体とフィルターを同じ変更で更新する。実行件数または結果 XML の完全修飾テスト名で、追加テストが実行されたことを確認する。
- 複合問題は実 Galaxy の結果だけから推測しない。`Tools/Invoke-OmniInteractionStageAcceptance.ps1` の S00〜S05（Logical、Radial、境界合成、Cache、BRG の段階 Scene）を順に実行し、最初に失敗した層を切り分け根拠にする。
- 通常反復では変更経路に最も近い短時間 Gate を優先する。対象 Gate は `Tools/Invoke-OmniOpenEditorCommand.ps1` の既存コマンドから選ぶ。例: `run-editmode-tests`、`run-logical-projection-regression-test`、`run-interaction-stage-tests`、`run-brg-resident-regression-tests`、`run-galaxy-interaction-regression-tests`。
- Manager 全回帰、Galaxy 総合、Player Build、可視 Player の 1,000 フレーム性能計測は、マイルストーンまたは最終受入時に限定する。既知の件数・性能値は恒久的な合格閾値ではなく、現時点の検証例として扱う。

### Console のエラーと警告

- コンパイル、Refresh、テスト、Play、Scene の開閉、資産の取り込みの後は、毎回 Console に出たエラーと警告を確かめる。テストの合格や `Tundra build success` だけで終わらせない。
- 読む場所は `Logs/Editor.log`（Editor の Console と同じ内容）。操作の前の行数を控え、それより後に出た `error`／`Exception`／`warning`／`Shader warning`／`Shader error` を読む。Play 中の実行時のエラーと、Edit Mode の描画（Scene View・Game View の再描画）のエラーも含める。
- 見つけたものは次の 3 つに分ける。
  - 今回の変更が原因: 根本原因を直してから完了とする。
  - 変更の前からある: 発生条件・件数・場所を報告し、直すかどうかを利用者に確認する。黙って放置しない。
  - Unity・環境に由来（ライセンスの通信、パッケージの既知の警告など）: 由来を確かめた根拠と一緒に報告する。
- 抑止・非表示・`Debug.unityLogger` の無効化・ログの絞り込みで、エラーや警告を見えなくしない。
- 同じエラーが毎フレーム出続けるとき（描画の途中の例外など）は、最初の 1 件の原因を直す。後に続く連鎖のエラー（URP の Job の未完了など）を別の不具合として扱わない。
- 最終報告には、確かめた範囲（どの操作の後のログか）と、残っているエラー・警告の件数と分類を書く。

### 総合受入・証跡・既知警告

- Galaxy 総合受入には `Tools/Invoke-OmniGalaxyFull.ps1` を使用する。Run ID ごとの `TestResults/GalaxyFull/<RunId>/galaxy-full.json` を正本とし、結果 JSON、結果 XML、GPU Capture、Player ログ、性能 JSON を同じ Run ID に対応付けて残す。
- Galaxy の既知の DX12 upload buffer 警告を無条件に握り潰さない。発生条件、定常挙動、GPU 画像、GC への影響を記録し、製品回帰と検証基盤／Unity 環境に由来する警告を区別する。
<!-- END managed:omni-debugging-contract -->

## デカールの表示欠落

デカールが描画されない場合は [デカール表示欠落の調査記録](DevelopmentDocs/VerificationArtifacts/DecalHypotheses.md) に従います。1回の欠落につき最大4つの仮説を1つずつ検証し、未再現・反証・判定不能も実行条件と証跡付きで残します。解決した時点、または上限に達した時点で、欠落に依存しない検証や移植作業を続けます。

## 利用者向けドキュメント

利用者向けの文書の正本は `Documentation/` です(開発用の `DevelopmentDocs/` とは別)。書き方と道具は [Documentation/README.md](Documentation/README.md)、設計と計画は [DevelopmentDocs/Plans/0.1.0/UserDocumentation.md](DevelopmentDocs/Plans/0.1.0/UserDocumentation.md) に従います。

- 実装の変更と文書の変更は、同じ作業として扱います。変更の後に `node Documentation/Tools/docs.mjs impact --working` で、根拠のファイルが変わったページを調べ、該当するページを直します。
- 公開 API、シェーダーのプロパティ、キーワード、Inspector の項目を変えたら `node Documentation/Tools/docs.mjs api` を実行し、生成物を同じコミットに入れます。Unity・URP の対応、`CHANGELOG.md` を変えたら `node Documentation/Tools/docs.mjs fragments` を実行します。
- 自動生成のページ(frontmatter に `generated: true`)と、`<!-- BEGIN GENERATED:… -->` の中は、手で直しません。直すのは生成の元です。
- 文書を変えたら `node Documentation/Tools/docs.mjs check` を通します。文書だけの変更で、製品のビルドや全件の試験は起動しません。
- 日本語のページを直したら、英語のページも直して `docs.mjs stamp <id>` を実行します。
- 文書には、今の実装のとおりに書きます。実装されていない機能、確かめていない対応環境、実測していない数値を、確かなものとして書きません。
- 文書を書いていて製品の不具合を見つけたら、勝手に直さず、[DevelopmentDocs/Plans/0.1.0/UserDocumentationFindings.md](DevelopmentDocs/Plans/0.1.0/UserDocumentationFindings.md) へ事実・仮説・修正案を書いて報告します。
