# Codex汎用バックグラウンド操作・プロセス間排他制御 計画案

状態: **2026-10-26にPhase 2〜4とPhase 6の最小範囲が承認済み。共通基盤は別repositoryへ実装。** 現行設計は [共通基盤のDesign](G:/GitHub/CodexBackgroundOperations/docs/Design.md)、実装・受入範囲は [Verification](G:/GitHub/CodexBackgroundOperations/docs/Verification.md) を正とする。独立2 Codexチャットの受入とGUI隔離は未完了である。

調査日: 2026-10-26。対象はWindows 11上の複数Codexチャットと開発アプリケーション全般。Omniは既存環境の調査対象と最初のアダプター候補であり、共通基盤の所属先にはしない。

## 1. 目的と区別

- Invariant: 通常の自動処理はホストのカーソル、キーボード、フォーカス、ユーザーのブラウザータブを操作しない。
- Invariant: 別プロジェクト・別worktreeなど競合しない仕事は並列実行する。同じEditor、出力先、プロファイルなど競合する資源だけを調停する。
- Invariant: 所有していないアプリケーションを終了・再起動しない。既存の承認・sandboxを迂回しない。
- 区別: 入力非干渉、ファイル競合防止、GPU性能の非干渉、テストの意味の維持は別の受入条件である。
- Guardrail: GUIを使わない内部API試験を、実OS入力試験の代わりに合格へ数えない。非表示ウィンドウや黒い画像を描画成功の証拠にしない。

## 2. Phase 1: 現在確認できた事実

### 2.1 環境

Fact:

- 今回指定されたcheckoutは `G:/Unity/6.6/Omni`、branch `0.1.0`、HEAD `27ce45848d14d47ed933a43ff6a1b878f8263a09`。多数の既存変更があり、共有作業場所である。
- OSはbuild `26300.9711`、DisplayVersion `26H2`、EditionID `Core`。ProductNameの旧表示だけでWindowsの世代を判定しない。
- GPUはRTX 4060 Ti、VRAM 16,380 MiB、driver 610.88。照会時使用量4,580 MiBは一時点の値である。
- Codex CLI `0.164.0-alpha.11.1`、Node `24.16.0`、Python `3.14.5`、.NET SDK `10.0.401`などが利用可能。
- Codex設定のagents同時数はセッション内の設定であり、独立チャット間の資源排他にはならない。
- 読み取り専用のウィンドウ一覧でUnity 6000.6.6f1/DX12、Chromeの2ウィンドウ、Codexなどの存在を確認した。前面化・入力・タブ切替は行っていない。
- sandbox内のGet-Processだけではホストのアプリケーション全体を列挙できなかった。ウィンドウ一覧と区別して扱う。
- 作業ディレクトリからのNode/Python解決ではPlaywrightは見つからなかった。Codex同梱ブラウザー機能の不存在までは意味しない。

### 2.2 デスクトップを占有し得る操作の正体

Fact: 次の経路はホストの入力・前面ウィンドウを操作する。コード上の確認であり、調査時点にどのチャットが呼び出していたかの実行追跡ではない。

| 経路 | 確認した操作 | 分類と扱い |
|---|---|---|
| `Tools/Invoke-OmniGalaxyExternalInput.ps1` | SetForegroundWindow、BringWindowToTop、SetCursorPos、SendInput | 実OS入力試験。Dとして隔離先へ移す |
| `Tools/Invoke-OmniGalaxyPlayerInput.ps1` | 通常表示起動、前面化、カーソル移動、SendInput | 同上 |
| `Tools/Invoke-OmniGalaxyFull.ps1` | 保存したフォーカスとカーソルの復元 | 終了時でもユーザーの現在操作を奪い得る。通常モードから除外する候補 |
| `unity-headless-automation/tools/request-chapter1-full-pass.ps1` | Unityの前面化とSendKeys | スキル名だけでは非干渉と判定できない |
| Windows Computer Useの入力API | 文書上、入力メソッドが対象を自動activateする | 通常のホスト操作経路では使わない |

Hypothesis: 上記呼出しが現在のフォーカス移動の有力な原因である。過去の全占有事象を特定の経路へ帰属するには、タスクID付き実行履歴が必要。

補足: 隠してプロセスを起動すること、許可済みアプリであること、処理終了時に元のフォーカスへ戻すことは、入力非干渉の保証にならない。

### 2.3 再利用する既存機能

- `Invoke-OmniOpenEditorCommand.ps1`と`OmniOpenEditorAutomation.cs`には、protocol-v2の要求GUID、ファイルのatomic rename、要求別応答、Editor側キューがある。今回もprotocol-v2 markerの存在を確認した。新しいUnityコマンドキューを重複実装しない。
- 旧単一request/responseファイルへのfallbackは、複数送信者がいる運用では使わない。対応可否を能力照会し、不対応を明示する。
- `Tools/RunSolarGuarded.py`にはnamed mutex、メモリ・timeout・ログ容量の制約、低優先度の所有子プロセス起動がある。共通基盤のアダプターから利用できる形を検討する。
- 既存mutex `Local\\OmniSolarImageProcessing`は対象用途・Windowsセッション内の排他であり、全資源の調停ではない。
- Unity MCP bridgeの`SemaphoreSlim writeLock`はそのプロセスの出力直列化であり、独立チャットのEditor占有権ではない。
- Codexのworktreeを作業ファイルの分離に使う。worktreeでもGit共通metadata、GUIセッション、GPU、port、外部出力先は共有し得る。

### 2.4 ルールの経路

Fact: `C:\Users\kazuh\.codex\AGENTS.md`は`G:\AI\Skills\instructions\AGENTS.md`へのシンボリックリンクである。リンクのLength=0を空ファイルと誤認しない。共通ルール入口は`G:\AI\Skills\AI_RULES.md`。今回、汎用のプロセス間資源調停規約は確認できなかった。

OpenAIのAGENTS文書では、指示はrun/session開始時に探索される。グローバル文書を書き換えても、実行中の全チャットへ即時強制適用されるとは扱わない。

調査時ハッシュ:

| ファイル | SHA-256 |
|---|---|
| `G:\AI\Skills\AI_RULES.md` | `0697a1d2abc76ae0721e1559a89bf9d7b65bd98ea267a1cbbabe20f4bf98e372` |
| `G:\AI\Skills\instructions\AGENTS.md` | `7fe26ee3ecc1d1dc97353aecea43e7b6035f5665801bcbd28bbfa8cf7454dda0` |
| Omni `AGENTS.md` | `db5973fcba4bd78807de1e163bef11a5f4d4dbcc109a9a02a8faa99b0c7b9e9e` |
| Codex `config.toml` | `fb7c4f814eed0b6b9d834ba3c0990962ccae66034d2fa8afbe680c8c5ece710b` |

## 3. Phase 2: 方式比較と採用案

| 案 | 利点 | 代償 | 判断 |
|---|---|---|---|
| A: 各ラッパーがOS mutex/file lockを個別取得 | 小さい。常駐不要 | 複数資源の同時予約、公平な待ち行列、孤児処理、履歴が分散する | 単一資源の既存機構として再利用 |
| B: 必要時起動のユーザー単位brokerと薄いCLI/APIアダプター | 複数資源のatomic予約、所有者・履歴・復旧を統一できる | IPCと状態機械の実装・試験が必要 | **採用案** |
| C: 専用VM・CI・別PCへ全処理を移す | 入力環境を分離しやすい | 準備・同期・ライセンス・GPU互換・転送コスト | GUI必須処理の後続選択肢 |

Decision: CLI/APIを実行するラッパー、ローカルのresource broker、既存アプリケーション用アダプターに分ける。brokerはキューや処理がある間だけ動き、idle時に終了する。Windowsサービスや外部Redis等は初期構成に置かない。

提案する配置（未作成）:

- 共通製品コード: 別repository `G:\GitHub\CodexBackgroundOperations`。OmniのAssetsへ共通基盤を入れない。
- 共通規約: `G:\AI\Skills\instructions`。既存AGENTSの正本に短いmanaged routing節を追加し、リンクを維持する。
- 状態とログ: ユーザーprofileから固定に求める`AppData\Local\Temp\CodexBackgroundOps`。sandboxごとに異なるTempを使わない。ユーザー限定ACLを設定し、artifact長期保存・期限削除は後続gateとする。
- project設定: 各repositoryの`.codex/background-operations.json`（提案する独自設定。Codex本体の既存設定キーとは混同しない）。

### 3.1 実行境界と認証

- 採用変更: 通常sandboxでnamed pipeの接続拒否を観測したため、既定は要求別ファイルとatomic renameによるIPCとした。named pipeは別backendとして残す。file所有者、PID・creation time・ユーザーSIDを照合する。同一ユーザー内の悪意ある偽装に対する強制境界とは扱わない。
- sandboxのclientとbrokerが安全に通信できるかを最初のPoCで確認する。同一ユーザー限定オプションだけで全sandboxアカウントの互換性が成立すると仮定しない。
- brokerは資源の予約・照会を扱う。任意shellをsandbox外で無制限に起動する代理実行サーバーにしない。
- 実処理は既存のCodex sandbox・承認範囲のラッパー内で実行する。自動昇格、approval無効化、無認証HTTP公開は行わない。
- brokerの二重起動はOSのsingleton機構で防ぐ。別Windowsセッションとの調停範囲も接続試験に含め、同一チャット内だけの状態管理で済ませない。
- 実行状態・イベントはローカルSQLite等の既存の永続化部品を利用する。破損時に実行中資源を空きとみなさず、隔離・再照合する。

### 3.2 操作分類とアダプター

操作方式はCLI、native API/SDK、MCP/IPC、アプリ内スクリプト、headless/background、隔離GUIの順で既存機能を評価する。方式名だけで安全とせず、能力を確認する。

| 分類 | 例 | 通常の実行方法 | 合格に必要な確認 |
|---|---|---|---|
| A: GUI不要 | build、CPU test、変換、静的解析 | CLI、個別出力先、適切な資源予約 | exit code、結果・ログ、入力APIを使わないこと |
| B: アプリ内部APIで完結 | Editor内テスト、IDE command、ログ照会 | 既存MCP/IPCとアプリ内API | 前面化しないこと、要求単位の完了・所有権 |
| C: GPU描画が必要、入力不要 | offscreen描画、画像比較 | アプリの描画API・専用worker | 実描画、fresh frame、occlusion/minimize/disconnect時の挙動、GPU競合 |
| D: 実マウス・キー必須 | OS入力回帰、APIのないGUI | guest内agentを持つVM・独立worker | guestの入力経路、ホスト非干渉、同じ試験意味 |

共通インターフェース案: `DescribeCapabilities / Plan / Execute / GetStatus / Cancel / CollectArtifacts`。build、test、capture等はoperationとして宣言する。未対応操作はUnsupportedとし、入力操作へ自動fallbackしない。

能力には`RequiresUserInput`、`MayActivateWindow`、`RequiresGpu`、`CanRenderOffscreen`、`OwnsProcess`、取消方法、完了判定を含める。未知の能力は通常モードで実行を許可しない。

### 3.3 資源と共有・排他

資源IDはhostと正規化した実体path/instance identityから作る。junction、symlink、表記違いによる同一資源の二重予約を防ぐ。

| 資源 | 共有S | 排他X / 制約 |
|---|---|---|
| checkoutの内容 | 安定したsourceを読むbuild/test | source書込み・import。共有Editorの自動reloadも考慮 |
| build directory | 確定成果物の読取り | build、clean、成果物更新 |
| Editor instance | 安全と確認済みのstatus/log照会 | test、scene変更、import、状態を変えるcommand |
| browser profile | 原則専用profileを割当 | profileの使用はX。同じprofileの並列起動は禁止 |
| port/server | serviceへの安全なclient read | 起動・停止・bind。OSの実際のbind結果も確認 |
| GPU | 軽量処理の容量制約付き共有 | 重い画像試験・benchmarkは初期値capacity 1 |
| GUI/session/input desktop | 明示したworkerに限定 | ホストの通常desktopへの自動入力は予約できても許可しない |
| Git共通metadata | 通常読取り | refs等を変更する処理を必要範囲だけ直列化 |

初期実装ではcheckout書込みを粗いXとし、正しさを優先する。別worktreeを使って並列性を確保する。全PC・全作業を1個のXロックへまとめない。

必要な資源集合は一括で予約する。全取得できるまで一つも保持しない。実行中のS→X昇格や、保持したまま別資源を待つ取得は禁止する。shared readerの連続流入でwriterが永久待ちしない公平キューにする。子処理が親の資源を再要求する場合は、明示的なlease継承として扱う。

### 3.4 所有権、取消、異常終了

状態: `Submitted → Waiting → Reserved → Running → Cancelling → Terminal`。不確実な回復状態は`RecoveryUnknown/Quarantined`として別管理する。

- Task ID、agent/root task、プロセスPIDとcreation time、session、要求資源、policy version、lease generationを記録する。
- grantを永続化してから応答する。再送は同じTask IDで冪等に処理する。
- 待ち時間上限と実行時間上限を分離する。取消は待ち行列削除、所有CLIの安全終了、外部EditorへのAPI取消を分ける。
- heartbeat/TTL切れだけでは実行資源を解放しない。処理が停止した証拠が取れるまで競合処理を入れない。停止できない共有Editorは隔離状態を維持する。
- 所有CLIはWindows Job Objectで子孫を管理する。起動直後の取り逃し、既存jobとの互換、broker/client crashを試験する。所有者終了時に残る子を回収する。
- ユーザーのEditor・ブラウザーへkill-on-closeのjobを付けない。既存Editorの処理は完了・取消応答を確認するまで予約を維持する。
- fencing tokenは協調アダプターの古い要求を拒否するために使う。外部の非協調プロセスを強制停止する能力があるとは扱わない。

### 3.5 ユーザー優先と性能

- resourceの手動hold/pauseを用意する。新しい競合処理を止め、取消可能な所有処理だけを安全に止める。
- Chromeを操作しているだけでA〜Cの全処理を停止しない。キーロガー、BlockInput、ユーザー入力の横取りは使わない。
- 手動のsource編集はadvisory lockを守るとは限らない。分離worktreeを基本にし、共有checkoutでの完全保護を約束しない。
- CPU並列数、メモリ見積り、GPU容量を別々に制限し、所有プロセスの優先度を調整する。既存のOmniメモリguardを置換する必要はない。
- 同じGPU・CPU・diskを使う限り、入力が独立でもChromeの応答性能へ影響し得る。別GPU/別PCを使わない限り性能の完全分離は保証しない。
- 目標値案: 競合なしの予約P95 100ms未満、idle CPU 1%未満。これは受入目標であり、実測値ではない。working setと起動コストも計測して予算を決める。

## 4. Phase 5: GUI隔離の選択

| 方式 | 入力分離 | GPU・運用上の条件 | 今回の位置付け |
|---|---|---|---|
| 独立headless browser/context | visible UIを使わず操作可能 | default Chrome profileを使わない。WebGPU/backend/perf同等性は別検証 | 既存機能を優先する最初のbrowser候補 |
| headed browserを別profileで起動 | storageは分離 | windowの前面化は起こり得る | これだけでは非干渉扱いにしない |
| WindowsのTask View仮想desktop | 入力分離の根拠なし | 同じinteractive session。切替自体がユーザー操作へ干渉 | 解決方式にしない |
| 追加/仮想monitor、IDD | display outputを増やす | keyboard/mouse/sessionは自動分離されない | 描画面確保の補助 |
| Win32の別desktop | desktop objectは分離 | interactive window stationのinput desktopは同時に一つ | ホストSendInputの並行実行解とはしない |
| Windows Sandbox / Hyper-V | guest OSは分離 | Homeでは標準提供条件を満たさない。Sandboxは同時1 instance。vGPU/WARPを明示確認 | 現環境で即使用可能とは扱わない |
| 別VM製品 | guest内操作なら入力分離 | guest Windows/アプリライセンス、D3D12/WebGPU、driver、minimize時描画を製品別検証 | D用候補、選定は別gate |
| RDP / remote worker / 別PC | remote側で実行すれば分離可能 | 通常のclient WindowsへのRDPを、同時multi-sessionの許諾・機能と同一視しない | 既存workerがあれば優先調査 |

VMのconsoleをホストのComputer Useでクリックすると、再びホスト入力へ依存する。guest内のCLI/API/入力agentを使う。VM consoleの最小化、remote切断、画面lock、解像度変化で描画試験が成立するかを受入対象にする。

C/DのGPU能力は製品・driver・backend別に検証する。vGPUを使っても同一hardware上の性能競合は残る。商用利用条件、Windows guestとengine/toolのlicenseを採用前に確認する。OSの非対応を回避するRDP改変等は提案しない。

## 5. Phase 6: 共通ルールと運用

1. グローバルAGENTS正本に、CLI/API優先、ホスト入力禁止、lease必須、既存アプリの無断終了禁止、fallback禁止の短いmanaged節を追加する案を作る。
2. 詳細policyとadapter仕様は共通側へ置き、Omniのルールはproject resourceと既存commandの対応だけにする。
3. controlled adapterはTask ID、policy version、有効leaseを検査する。既存チャットは規約を読み直して登録する。未登録の参加者を安全とみなさない。
4. AGENTSによる協調はOS強制境界ではない。raw exec/Computer Useが利用可能なら迂回余地がある。利用中のCodexが対応するtool policyの範囲を別途確認し、存在しないhookやconfig keyを前提にしない。
5. task、agent、app、方式、時刻、結果、資源grant/release、取消、復旧、stdout/stderr、test result、artifact hashを記録する。Passed/Failed/Unavailableを分ける。
6. token、password、ユーザーの入力内容・Chrome URLは既定で保存しない。画像は必要な検証だけ、ログと同じ保持・アクセス制約を使う。

## 6. 実装順序、検証、工数

工数は人日相当の概算。既存環境との接続試験で変わる。AI実行時間や納期を保証する数値ではない。

| Phase | 変更と成果物 | 受入条件 | 概算 |
|---|---|---|---|
| 1 | 今回の読み取り調査 | 侵襲経路と再利用先の根拠を提示 | 今回実施 |
| 2 | schema、最小adapter、資源/取消/復旧契約 | 計画承認、sandbox IPCの成立確認 | 1日 |
| 3 | generic CLI wrapper、on-demand broker、基本S/X、履歴 | 実.NET build/testとheadless処理をChrome使用中に継続 | 2〜3日 |
| 4 | 公平queue、atomic複数資源、crash復旧、独立2チャット | 同一資源だけ待ち、独立資源は並列。異常終了時に二重実行なし | 3〜5日 |
| 5 | D/Cで必要な隔離workerの能力調査・1 app PoC | ホスト入力なし、guest入力・実描画・license条件成立 | 調査2〜5日＋環境準備。別gate |
| 6 | existing Editor adapter、共通規約、project設定、段階導入 | shared Editorのreload競合とstale leaseを抑止、未対応を明示 | 2〜4日 |

最初の効果を得る範囲はPhase 2〜3の約3〜4日、利用可能な運用基盤までPhase 2〜4/6の約8〜13日が目安。全アプリ対応はこの見積りに含めない。Phase 6の安全な一部はPhase 3と並行して導入できる。

最小変更の優先順位:

1. 通常処理の侵襲的fallbackを実行入口で拒否し、既存CLI/APIへ接続する。最初からVM全構築へ進まない。
2. 同じ出力先・profile・Editorを守る資源予約と独立worktreeを導入する。
3. CLIの実処理とChrome併用、別プロセスの排他を実測する。
4. crash復旧と共有Editorのsource-write/test競合を検証し、実際の独立2チャットで受け入れる。
5. グローバル規約を段階適用する。Dの隔離は該当appごとに別gateで追加する。

### 検証ケース

- 10〜15分の実利用試験: ユーザーがChromeで入力・scrollしている間に実際のbuild/testを行う。自動処理由来の前面化、cursor移動、key injection、clipboard変更がないことを確認する。ユーザーの入力文字列は収集しない。
- 異なるOSプロセスでS+S並行、S/X・X/X待機、独立resource並行、writer starvation、複数resourceの順序違いを検証する。競合100要求で重複保持0を一つの受入条件にする。
- 待機取消、実行取消、timeout、wrapper/broker crash、子だけ生存、suspended client、PID再利用、state破損、symlink/caseのalias、user holdを検証する。
- 既存Editorの要求受理から実完了までleaseを維持し、同じcheckoutのsource更新を待たせる。cancelできない処理を止まったと誤認しない。
- synthetic process試験の後、実際の独立した2つのCodexチャットで検証する。subagentだけの試験を独立chat受入とはしない。
- GUI workerはhost非干渉と描画の新鮮さを別判定する。API経由の入力試験を実OS入力試験の合格へ混ぜない。
- idle/予約遅延、CPU/RAM、実build時間、Chromeの応答、GPU使用量を条件付きで比較する。性能値を未計測のまま改善済みとしない。

## 7. 今回の到達点と承認境界

Fact: 共通broker、共有/排他、待ち行列、取消・timeout、SQLite保存、owned CLIと子孫の終了確認を実装した。別sandbox間で共有資源の重複0と独立資源の並行を確認した。通常sandbox内の実.NET buildは警告0・エラー0。Chrome手動併用ではユーザーから「気付く干渉はなかった」と報告を得た。

Decision: Bを採用し、`G:\GitHub\CodexBackgroundOperations`へ分離した。グローバルAGENTS正本には共通policyへの短いmanaged参照だけを追加し、既存symlinkとproject規約を維持した。brokerだけを承認済み通常ユーザーコンテキストで必要時起動し、実タスクは元のsandbox内で動かす。

未完了: 独立した2 Codexチャットの実受入、BのEditor adapter、CのGPU描画、DのGUI隔離、非参加者への強制制御。独立Codexを自動承認付きで起動する具体策はauto-reviewが拒否し、未実行である。別プロセス/sandboxの合格をこのgateへ混ぜない。

承認で確定したい範囲は、上記の方式・配置案・最初の実装範囲。Windows edition変更、VM/有料製品導入、ホストでの実入力、既存Editorの停止、全project一括ルール変更は、この計画承認だけで実行可能とは扱わない。

## 8. 一次資料

- OpenAI: [AGENTS.mdの探索](https://learn.chatgpt.com/docs/agent-configuration/agents-md)、[Git worktree](https://learn.chatgpt.com/docs/environments/git-worktrees)、[承認とセキュリティ](https://learn.chatgpt.com/docs/agent-approvals-security)
- Microsoft: [Desktops](https://learn.microsoft.com/en-us/windows/win32/winstation/desktops)、[SendInput](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendinput)、[Job Objects](https://learn.microsoft.com/en-us/windows/win32/procthread/job-objects)、[Named pipe security](https://learn.microsoft.com/en-us/windows/win32/ipc/named-pipe-security-and-access-rights)
- Microsoft: [Windows Sandbox](https://learn.microsoft.com/en-us/windows/security/application-security/application-isolation/windows-sandbox/)、[Sandbox設定/vGPU](https://learn.microsoft.com/en-us/windows/security/application-security/application-isolation/windows-sandbox/windows-sandbox-configure-using-wsb-file)、[Hyper-V](https://learn.microsoft.com/en-us/windows-server/virtualization/hyper-v/overview?pivots=windows)、[Remote Desktop](https://support.microsoft.com/en-us/windows/experience/connectivity-networking/how-to-use-remote-desktop)、[Windows multi-session](https://learn.microsoft.com/en-us/azure/virtual-desktop/windows-multisession-faq)、[IDD](https://learn.microsoft.com/en-us/windows-hardware/drivers/display/indirect-display-driver-model-overview)
- Browser: [Playwright context](https://playwright.dev/docs/browser-contexts)、[persistent context](https://playwright.dev/docs/api/class-browsertype)、[Chrome remote debuggingのprofile制約](https://developer.chrome.com/blog/remote-debugging-port)、[Chrome Headless](https://developer.chrome.com/docs/automation-and-testing/headless)
