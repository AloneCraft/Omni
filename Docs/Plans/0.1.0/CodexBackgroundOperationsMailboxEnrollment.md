# 独立チャット用mailbox登録 追加設計・承認案

状態: **2026-10-26に追加設計の実装とCPU検証を明示承認済み。実装・受入中。** 対象は既存の共通基盤repositoryのみ。GUI隔離、有料製品、既存Editorの操作は含めない。

## 観測事実

2026-10-26の固定probeでは、独立したprojectlessチャットA/Bの両方が、共有Temp配下への書込みをPermissionErrorで拒否された。ディレクトリを親側で事前作成しても、readyファイルの書込みは拒否された。各チャットが自分の作業場所に作成したディレクトリの所有者は同じWindowsユーザーだった。

したがって、単一実行環境内の別プロセス/sandboxで通った検証を、独立チャットの合格とは扱えない。既存のDebug/Release 15件ずつの合格は維持するが、Phase 4の独立チャットgateはUnavailableである。

## 原因仮説

共有Tempへの書込みは、個別チャットの許可された書込範囲に含まれていない可能性が高い。DACLだけの原因と断定せず、登録済みの各チャット内mailboxを使うCPU試験で判別する。

## 追加する具体的な変更

1. clientが`--mailbox`/`BGO_MAILBOX`で自分の既存作業場所内の専用mailboxを選べるようにする。共有stateへ要求・成果物を書かず、調停状態は一つのbrokerへ集約する。
2. 通常ユーザーコンテキストの明示的な`register-mailbox`/`unregister-mailbox`で登録する。sandbox側から任意pathを登録させない。brokerに任意のfile IOやshell実行APIを追加しない。
3. 登録情報は既存Low stateのSQLiteへ混ぜず、新しいユーザー専用・Medium integrityの登録領域に保存する。sandbox側が登録先を直接書換えられない構造にする。
4. 各チャット内に新しく作る専用mailboxには、作成時からユーザー限定DACLとLow labelを設定する。既存ディレクトリ・Windows・Codexの権限設定は変更せず、全AppContainer/Everyoneへの権限付与もしない。
5. brokerは登録された要求/応答subdirectoryだけを扱う。実体pathの変化、未登録path、別ユーザー、壊れた登録情報を拒否する。消失したmailboxによって独立した他mailboxを停止しない。
6. 成果物はrunnerが自分のmailbox/作業場所へ保存する。brokerは任意の成果物pathへ代理書込みしない。
7. 固定probeの同期はbrokerで保持するgate資源と親の状態照会で行い、チャット同士が共有Tempへ直接readyを書かない方式にする。

## 影響・代償

- 共通基盤のEndpoint/Spec、file IPC、brokerのmailbox列挙、登録管理、固定probe、受入テストを変更する。OmniのAssetsや既存Editor adapterは変更しない。
- 新しい登録用directoryと登録JSONが増える。ユーザー専用ACL/integrity labelを持つ新規領域の作成が必要である。
- 登録・解除の明示操作と、登録済みmailboxの監視コストが増える。初期上限32、各tickの処理件数を制限する。
- これは協調的な排他であり、raw execや非参加者への強制制御にはならない。既存のsandboxを無効化・拡大する解決にはしない。

## 検証・完了条件

- 既存のDebug/Release受入を両方実行する。
- 同じbrokerに対し別mailboxからS/X、公平性、取消、所有者終了、broker再起動を検証する。
- 未登録mailbox、登録情報改変、path差替え、mailbox消失が他処理へ安全側に作用することを検証する。
- 許可済みの専用A/Bチャットから、固定probeだけを再実行する。共有X資源の実行区間は非重複、独立資源は重複することをtask記録で照合する。
- 新しい書込範囲の変更、権限昇格、既存Editor操作なしで成立した範囲だけを合格にする。

## 戻し方

登録解除で該当mailboxを新規受付から外す。処理中の資源は停止確認まで保持する。旧default mailboxの実行入口は維持し、登録解除でsourceや検証データを削除しない。新しい登録領域の削除は、全処理の停止を確認して別途実施する。

## 承認が必要な理由

自動承認レビューが、この変更を「通信境界・ACL・integrity label・永続的な登録台帳・複数directoryのpolling・成果物配置に関する追加のセキュリティ境界変更」と判断して拒否した。固定probe実行の許可だけでは、この具体的な実装と新規ACL領域の作成までの明示承認に足りないとされたためである。

拒否時点ではコードを適用せず、その後ユーザーから本設計の実装とCPU検証の明示承認を得た。共通基盤に限定して実装・CPU検証を進め、既存の権限・sandbox設定は変更しない。
