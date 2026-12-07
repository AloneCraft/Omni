# BGO の隔離描画アダプター候補

## 背景と観測

Unity の通常バッチ起動がユーザーの前面を奪った事例がある。共有規約では C の描画と D の隔離 GUI は未受入で、現行 A/cli は前面化の可能性を持つ spec を拒否する。版表示 Run 94 と制御用プロセス Run 93 は、一時 desktop の作成、限定ハンドル継承、Job 所属と終了を狭い条件で確認したが、Unity の Editor 初期化・GPU は未実証である。

## 目的と非目的

入力を要求しない所有プロセスを非入力 desktop で起動する描画候補を、共有台帳と独立した専用環境で実装・検証する。ホストの入力注入、画面切替、他者の Editor 終了、任意 GUI の非干渉保証、非参加者の強制排他、GPU 負荷ゼロの保証は含まない。実 OS 入力を伴う D は別の問題として扱う。

## 不変条件と設計

- `BGO85/source` の `Contracts.cs`・`Program.cs`・`MemoryPressure.cs` を本体と照合し、既存の `memoryPressureCancel` と A/B の互換を維持する。共有実行バイナリや既存 broker を検証のために差し替えない。
- 描画は明示的な別の能力・方式として申告する。入力が必要な spec、GPU の排他宣言がない spec、未確認能力は拒否する。既存 A/cli を偽装しない。
- 起動前に desktop を作り、その名前を `STARTUPINFO.lpDesktop` に明示する。標準入出力のみを継承し、子は停止状態で生成・Job 割当・台帳への開始記録後に再開する。所有 Job の全子孫が終端するまで資源を解放せず、取消・期限・メモリ圧迫時は自分の Job のみ止める。
- desktop の接続と入力 desktop／前面の観測、ログ、所有 Job 終了、ハンドル解放を記録する。標本監視は短い変化を保証しない。子による desktop の切替や共有 GPU の負荷を完全に防ぐセキュリティ境界とは主張しない。
- broker プロトコル互換と旧 broker の拒否を確認する。新 broker を必要とする場合、共有状態での移行は全参加者の状態確認と別の切替手順を要する。既存ジョブを停止しない。

## 試験順と受入

1. spec の許可・拒否と資源正規化、旧 A/B の回帰を小さなコード試験で検証する。
2. 専用 state と制御用子プロセスで desktop、Job、子孫、正常終了・取消・timeout・圧迫取消・終了不能時の扱いを確認する。ユーザーの既存作業を操作しない。
3. 入力不要の最小 Unity プロジェクトで対象あり／なしの RenderTexture 差、Unity スレッドの desktop、入力 desktop・前面変化、終了と復元を確認する。実環境で確認できない条件は未受入とする。
4. 新版の独立呼出し元・共有状態での互換と切替手順を検証して初めて正式導入を検討する。Omni の fixture 53 と４条件比較はその後に別途行う。

## 合意と限界

2026-11-06 にユーザーは共有 BGO の GPU 描画・隔離 GUI アダプターの実装と検証、条件を満たした後の Omni 再開を依頼した。上記は候補設計であり、未実装・未受入。突然表示された画面の原因は現時点で未特定。配布中ファイルへの切替、独立 state 以外での broker 変更、対象外の他プロセス停止は行わない。

## 専用候補の進捗

専用候補は `TestResults/SampleProjects/20261106-bgo-isolated-render-adapter-97`。元の共有実装に BGO85 の３ファイルを重ね、元ファイルの hash を固定した。Debug build は成功。制御用子プロセスが別 desktop と所有 Job に入ること、誤った GPU 宣言や圧迫取消なしの拒否、取消・期限切れ・模擬圧迫後の後続予約、解放確認不能時の隔離、所有者消失後の子孫終了と隔離を専用 state で確認した。これは実 Unity/GPU の実行や公開導入の合格ではない。

期限切れ時に、Job の active 数が０でもルートプロセスの終了 wait が未成立の瞬間があり、broker が解放を拒否した。候補は所有ハンドルで両方を待ってから finish する。解放失敗や所有者消失は cleanup 不明として資源を隔離し、候補 broker 再起動後も保持する。

旧 broker への切替実験では、旧版が隔離タスクを `Abandoned` として解放する問題を再現した。候補は描画 grant と同一の台帳保存で既存形式の GPU hold も立て、確認済み cleanup 時のみ自動解除する。旧 broker が新規フィールドを失っても hold は残り、後続予約が待機することを専用 state で確認した。描画中の明示的なユーザー hold は正常終了後も残る。旧版へ切り替わって候補固有情報が失われた場合、hold が残って手動調査を要する可能性がある。旧版を含む任意の操作主体が明示的に `resume` する行為まで強制防止できる仕組みではない。

実 GPU、フォーカス非干渉、共有 state での安全な broker 切替、isolated GUI の実 OS 入力は未検証である。未受入の実行能力を共有環境で宣言しない。

2026-11-06 の追加確認では、候補 Debug の隔離・停止・圧迫・旧 broker 保留を含む10件（BGO task `c336d76da9544469a98aa7b8baffecc5`）と既存 CLI の関連８件（`b5027675a5474f7cae153bc5ecdcda38`）が成功した。模擬外部アプリ３件では２件成功・１件失敗（`e13df03261fe4a349df9adc57ad5f4d4`）。失敗時は不正な receipt の後、模擬アプリが有効な終了 receipt を出す前に終了し、予約は Quarantined のままだった。模擬アプリの stderr を保存する観測を追加した後、同条件の単独対照は旧版（`4abc8465511a4aebae4efad35e6ecc0a`）と候補（`f6085964e5ea4ba9b499dbe5235fec92`）の両方で成功した。初回の模擬アプリ stderr はなく、失敗原因は未確定。後続成功を理由に初回失敗を消したり、外部アプリ連携全体の受入と扱ったりしない。

追加の旧版互換試験では、旧 broker に対して登録前の能力照会がないことを確認し、候補に protocol 確認を追加した。旧版を拒否する試験と、所有者消失時の子孫停止・資源隔離は成功した（`bed48176547e4d3a88327b2a37df460e`）。前面干渉の観測結果を Debug 限定で模擬した停止・後続予約試験も成功した（`a0af38c03cea4342b51fde2132cf5da1`）。これは実際の前面干渉を観測した証拠ではない。

Release 代表８件は専用 broker の終了を含め成功した（`5fd1be0962fe43c689abd6f79b27ae7f`）。その前の試験（`5a5d0ff23eab4ca7bc10c92ac9663ffd`）ではテスト用 PID ファイルの作成途中を読み取る競合が起き、その後テスト用 broker が終了せず全体が timeout した。試験 fixture の PID 公開を atomic にし、専用 broker の終了を明示して再試験した。外部アプリ代表３件でも fixture の一時的なファイル共有拒否を観測し（`e49685d2d916440b834013b17deef5a8`）、読取りだけを既存 deadline 内で再試行した結果、３件成功した（`56a5640074c94988ae6b95c5ca1c9927`）。先の `e13df...` の終了 receipt 不足とは別の事象で、同一原因と断定できない。

同一の専用 state を共有した異常系６件では、終了確認不能を意図して残した試験の GPU hold が後続試験を待機させた（`3a1b68e7dc124c2d943d33001d8f50ff`）。試験の state を分けた６件は成功した（`8d3c887fec9448b189fa06dc97838b42`）。Release 候補 broker と既存 BGO85 実行ファイルを専用 state で混在させた場合、描画側の GPU 排他中は旧 CLI の同じ GPU 資源が待機し、独立資源は並行できた（`3d57fe6788724183bdec331a9b95a1ce`）。これは共有 state 上の移行や、非参加プロセスの GPU 排他を保証しない。

Unity 最小プローブには、receipt と broker が記録する起動実体の照合に必要な PID、開始時刻、観測スレッド ID を追加した。`IsProcessInJob` の真だけでは特定の BGO Job に所属する証拠にならないため、実行時は PID と開始時刻を台帳の child と照合し、その Job 所属と突き合わせる。子孫プロセスで実行された場合は同一性を仮定せず、別途所属を実証する。初回の独立型検査は `Debug` の名前衝突で失敗（`2519b9c1073c4663b6b9ac7bd0434628`）、名前空間を限定した後の型検査は成功（`d4e75310c8374e9096dbf61cf08a6252`）。Unity import、実 GPU、照合自体は未実行である。

最小プローブ用の `tests/verify_unity_probe.py` は、台帳の PID・開始時刻と receipt、GPU 排他、隔離・前面標本、描画の正負対照を照合する。正常例と ID 不一致、標本不足、ソフトウェア GPU、描画不成立などの制御５件は成功し、スレッド ID の欠落検出を追加した再試験も成功した（`a806d85c742c4c349b6eb6a39290f5eb`、`2c945242fa9748fba4375a934e1495b1`）。入力された３ファイルが同じ実行の真正な成果物であること自体は判定しないため、実行 harness は task の成果物ディレクトリと receipt の出力元を別途固定する必要がある。この制御成功は実 GPU 実行や共有経路の受入を意味しない。

古い receipt の混入を検出するため、Unity プローブは `-bgoProbeRun` に32桁の実行 ID を必須とし、判定器は receipt の ID と task の `unity-isolated-probe-<ID>` 操作名を照合する。ID 不一致を含む制御６件（`9c247255d05548a8994514f587a37ea5`）と独立型検査（`a6c0d52ace034ea1bd73163081b8b724`）は成功した。実行 ID は成果物の誤結合を検出するものであり、ファイル真正性や共有アダプター受入の証明ではない。

Unity プローブの receipt に Editor 完全版 API の戻り値を追加し、対象 `6000.6.8f1` と revision `237b6593792b` の双方が含まれない場合は判定を拒否する。revision 欠落の制御（`8d5ce7bd8f6f4bfbae77c48f864aed94`）と Unity 参照による型検査（`e4d461b51f6544a78d558b2b379409e0`）は成功した。API の実際の戻り値は未観測であり、もし revision を含まなければこの検査は失敗し、別の実体識別が必要になる。

64×64 の描画結果について、receipt の対象画素数または差分画素数が4096を超えていても従来の判定器が受け入れることを制御試験で再現した（`ed3bb106011a4c4da2580cda48e23ae9`）。各値の上限を追加し、７件の制御試験が成功した（`e06e9d57dde649c78cd4153097432159`）。これは receipt 内の不可能な値を拒否する確認であり、実画像との照合や Unity/GPU の受入ではない。

判定器はさらに正負対照の PNG を必須とし、64×64 の画像から Unity プローブと同じ RGB の閾値で画素数を再計算して receipt と照合する。Pillow の利用不可、欠落・破損・寸法違い・数値の不一致を拒否する。実装前の試験は未実装のため失敗（`8379bdd5c95542999fc31de22d95fed9`）、実装後は差し替え・欠落・破損を含む９件が成功した（`1e9078165d0741d0bca809671bfe21a0`）。この検査は画像と receipt の整合であり、画像が対象 task により作られたことや実 GPU の実行を単独で証明しない。成果物の出所を固定する harness と実 Unity 試験は未実施。

判定器に spec と台帳の operation・実行ファイルの照合、観測記録の task 成果物ディレクトリーへの限定、receipt と PNG の spec 指定 project 内 `ProbeResult` への限定を追加した。別画像と曖昧な project 引数の拒否を含む10件の制御試験が成功した（BGO task `6a0747f1da384ed4b62c0321a31affd9`）。パスの一致は成果物の真正性を保証しない。実際に投入した spec の取得・照合、および task の所有 Job と Unity の対応を harness 側で固定する必要があり、実 GPU・共有経路は未受入。

実行準備専用の `tests/prepare_unity_probe.py` は、ランダムな ID の新規ディレクトリーを作り、link・余分な最上位項目のある template を拒否し、最小 project と入力 hash、隔離描画 spec を保存する。既存ディレクトリーの再利用・上書きは拒否し、Unity は起動しない。２件の制御試験（`55d235ae54a5438a9dfa9eb82e47255d`）後、実 template の準備（`45c51179d4254ad9beb08f2c411386b7`）は成功し、`artifacts/unity-isolated-probe-31ee94af7c2d43f0b593aadeb471cd6a` に未投入の spec と project を作成した。実投入時に入力 hash と投入 spec を改めて照合し、共有状態に参加する実経路と所有 Job の確認が必要である。準備の成功は描画・非干渉・終了の合格を意味しない。

投入前に source の全ファイルと spec の記録 hash を照合し、既に出力や log がある project を拒否する検査を追加した。変更・出力済み・spec 改変を含む制御試験（`3f3f23ea1c4e44b7bfbfdc5e13e995dd`）後、新形式の未投入 project `artifacts/unity-isolated-probe-a1fac1ea7884458c92465c3bf432d024` を準備し（`3e51dba870484b4c98bec9b87fb0bff8`）、検査した（`724cd25fc18d48dc8f531536da141294`）。旧 project は spec hash の記録がなく新しい検査を通さない。記録とファイルを同時に変更できる主体への真正性保証ではない。BGO の `SpecHash` は検証・資源正規化後の JSON の hash のため、入力 JSON の hash と異なり得る。投入後は使用した broker と同一実装で再計算して台帳と照合する必要がある。

候補 broker DLL の `Spec.Validate` と JSON options を直接呼び出して正規化後の hash を求める `tests/SpecHash` を作成した。完了済み A/cli task `d009df4999dd448ab865bb9d1dd23df1` に対し、計算値が台帳の `SpecHash` と一致した（`b02c5f4f2eab4520b57a04e1e7af8948`）。候補 DLL SHA-256 `ABE4A5591B96F95FC94A85803AC680E6A1537EA9A91DB7E6848A098A2BF65468` で未投入描画 spec を計算すると `E2CE98F305D70802FF28160A853E80CE24EF8DBA41D2A567C73E558CE9097926` だった（`f7e7ac17074e4d09887cacda889c6e91`）。実描画 task の台帳照合は未実施であり、使用 broker の DLL と spec が同一のときだけ比較する。最初の build は registry 制限、次の試行は出力文字コード、続く試行は F の一時フォルダー権限で失敗し、共有 BGO を維持した通常ユーザー環境での build は成功した（`d009df4999dd448ab865bb9d1dd23df1`、警告０）。

候補の実装では、broker の `started` 受付時に指定された子 PID がその task 固有の名前付き Job に属し、開始時刻が一致することを確認してから台帳へ Running を記録する。判定器はこの記録と Unity receipt の PID・開始時刻を照合する際、Job 名と startedAt の欠落も拒否するようにした。11件の制御試験が成功した（`78c2e552cf52488f9f5e51bd33439bd8`）。この推論には、実際の task が当該候補 broker で処理され、記録が真正であることが必要である。Unity 実行時の照合は未実施。

能力照会と task 登録の間に broker が旧版へ切り替わる競合を、Debug 限定の待機点と専用 state で再現した。候補による能力照会後に専用 broker だけを終了し、現行 BGO85 の旧 broker を起動すると、隔離描画 spec は memory pressure cancellation の対応条件で拒否され、task は登録されなかった（`faac406d04fc4ad78d22461b5405c687`）。最初の結果確認（`dde7bd204d9246ce8064c5b7c04be8df`）は非登録を確認したが拒否理由を確認しておらず、次の試験（`6ea97109a4784b5c9b17f8911ea844d4`）は拒否理由の誤った想定で失敗した。待機点は Release に含まれない。これは対象旧 BGO85 と専用状態に限る証拠であり、任意旧版、共有 broker の無停止移行、実 Unity/GPU の非干渉を証明しない。Debug 候補は再ビルドされたため、実投入前のバイナリ・source・spec hash を再固定する。

旧 BGO85 の CLI 子プロセスが資源を占有している間、専用 state の旧 broker だけを終了し、候補 Debug broker を起動する切替試験を行った。候補は同じ task ID と child PID の稼働状態を引き継ぎ、競合する新規 CLI を待機させ、元の子が完了してから実行した（`8c07dc78b4164fbf941b163dd3ac1fc0`）。試験は専用 broker の実行ファイルと PID を照合して終了し、共有 broker は停止していない。これは A/cli 一例であり、共有環境の競合しない切替手順や外部アプリ、描画、隔離 GUI の引継ぎを証明しない。

Debug 専用待機点の追加後に Release を再ビルドし（`cf2175c480a048ef88061b16e8463ed8`）、専用 state で非入力 desktop、Job、取消、期限、保留、所有者消失の８制御を再確認した（`9596e03eebea4ce5baf8fd7b6919efc6`）。上記の稼働中旧 CLI の予約引継ぎも Release 候補で成功した（`081f969f5c1d4050a65664cc8c19ff2b`）。この時点の Release EXE の SHA-256 は `d10d45613ac28530a7ac29c42efb2d5fa14fd2df5f73d09a9a84b3120087a59d`、DLL は `7d106b16178c1fc08afb886f90ca9f01e0495e0119a864cc80dc421f66ee07de`。これらは正式導入の認定ではなく、共有 broker の切替、実 Unity/GPU と OS 入力の非干渉・終了は未受入。

同じ Release 候補で既存 CLI の代表８件（`d75133a5b72042c0a1227605fa83b896`）と、模擬外部アプリの完了・取消・終了確認に関する３件（`84fc8f1476a2401395f22d341cb685b6`）が成功した。CLI 側は試験本体の終了後、専用 broker の idle 終了まで待って task 全体が完了した。実アプリと共有 state は試しておらず、過去の模擬アプリの終了 receipt 不足の原因も未確定のまま扱う。

判定器は候補 broker と同じ実装で計算された正規化後 spec hash と task の `SpecHash` の一致も必須にした。欠落・形式不正・不一致を含む12件の制御試験が成功（`56c77c9fc32d4827bf841fd10d60f5e9`）。計算値を渡す側が候補 DLL と spec を固定する必要があり、引数だけでは真正性を保証しない。2026-11-06 の共有台帳の一時点では未終了 task・hold は０、稼働 broker の `isolatedRenderProtocol` は `0` だった。この観測は以降の無競合を保証せず、無停止で既存 broker を移行する手順も未確立のため切替・Unity 描画は行っていない。

その後、旧 broker の自然なアイドル終了を確認し、上記 Release 候補を同じ共有 state で起動した。能力応答は `isolatedRenderProtocol: 1` で、既存 broker の強制停止は行っていない。Unity 6000.6.8f1 の最小描画プローブ task `19b60960c2f341e4bf5d951389c7ebf7` は初期コンパイル中に `Win32Exception: データがさらにあります。` で `Cancelled / Unavailable` となり、描画結果を得ていない。観測ファイルには入力 desktop の変更なし・所有 foreground の観測なしと165標本が記録されたが、標本間の非干渉や描画中の挙動を保証する証拠ではない。対象 Unity PID 41288 は終了し、台帳は終了を記録した。これにより正常完了時の終了保証も実証されていない。

例外を発生させた API と Win32 数値は元の成果物に記録されていない。Job のプロセス一覧バッファ不足は候補の一つだが、同 Job には同時実行64プロセスの上限も設定されており、原因とは断定できない。[Microsoft の `JOBOBJECT_BASIC_PROCESS_ID_LIST` 仕様](https://learn.microsoft.com/en-us/windows/win32/api/winnt/ns-winnt-jobobject_basic_process_id_list)では、返却件数が必要件数より小さい場合にバッファ拡張が必要である。診断候補 `20261106-bgo-isolated-render-adapter-98` は元の Release を変更せず、観測に使う Win32 呼出しの識別名と数値エラーを追加した。Release ビルドは警告・エラーなし（`f5bce68cfbb44ade802455efcfc39d0b`）、別 state の隔離・取消・期限・保留・所有者消失などの８制御は成功した（`20a01a6d395e426dbe046871ca30f781`）。実 Unity での原因判別は未実施であり、診断候補を製品描画受入には使用しない。

その後、入力を検証した新規隔離プロジェクトで診断候補を実行した task `16aa078216c645a4ae3e9071ba876c7b` は、`QueryInformationJobObject: process ID list` が Win32 234 を返して `Cancelled / Unavailable` になった。Unity PID 40384 の停止を確認した。API は特定できたが、要求件数と64件の上限との関係は記録されていない。修正候補 `20261106-bgo-isolated-render-adapter-99` は不足時にバッファを段階的に拡張し、返却件数が要求件数に足りない場合も完全な一覧と見なさない。上限8192に達した場合やその他のエラーは停止する。Release ビルドは成功（`ef5bdec4ebfc424a9a6c3bf5e0262e14`）、専用 state の隔離・取消など８制御は成功（`dfd9016245d348938e4b75574df611b5`）。この制御群はバッファ拡張分岐の実証ではなく、修正後の Unity 再診断と実描画受入は未実施。

修正候補による新規 Unity 診断 task `9b27db1c56da416bbd4c33cc1e4e5c44` は、一覧取得の Win32 234 では中断しなかったが、初期コンパイル時に Bee が子プロセスを起動できず Win32 1816 を記録し、Unity exit 1 / task `Failed` で終了した。Unity PID 46968 の停止を確認した。入力 desktop は37標本で変更なく、所有 foreground も観測されなかった。Job の同時実行上限64との関係は有力な候補だが、Job accounting の上限違反記録がないため断定しない。上限値を広げる前に、active/total/limit violation の観測点を追加して小さい制御実験で切り分ける。プローブは描画に到達しておらず、バッファ拡張分岐自体も記録されていないため、その分岐および実 GPU の非干渉は未受入のままである。

候補 `20261106-bgo-isolated-render-adapter-100` はこの切り分けのため、最大 active 数・総プロセス数・制限違反で終了した数を隔離観測へ追加した。Release ビルド（`39bc5a3f9a254b639313398867720ef7`）と既存８制御（`42bae599ffd146629aeb8afc3ff273ac`）は成功し、制御の一例で最大 active 2、総数2、制限終了0が保存された。これは新しい観測項目が出力されることの確認であり、上限到達や Unity における1816の原因を証明していない。

同候補の新規 Unity 診断 `8932f71b65e94027a76fea037564999e` は再び初期コンパイルで quota エラーとなり exit 1、所有 Unity PID 57500 の停止を確認した。Job 観測は最大 active 68、累計282、制限による終了0、入力 desktop 変更および所有 foreground の観測なし52標本だった。別の小さな Job に active 上限4を設定し、親を含め4に達した後の子起動を試した制御 `19a17b38a23c42709be4bd10442ff923` では、`CreateProcessW` が Win32 1816 を返す一方で制限終了数は0だった。これは Unity の失敗が64の上限と整合する強い証拠だが、他の quota 原因を単独で排除するものではない。実描画は未実施である。

比較候補 `20261106-bgo-isolated-render-adapter-101` は隔離描画 Job の上限だけを実験的に256へ変更し、通常 CLI は64を維持する。Release ビルド（`b5040dc109ce4fbfaab18c81d9dd479f`）と既存の隔離・取消８制御（`62b632ff7a934bed8cb86f3a3be590a3`）は成功した。256は原因を切り分けるための暫定値で、一般的な適正上限や共有 GPU 経路の受入を意味しない。修正後の Unity 比較、旧 CLI の上限維持の直接確認、実描画とその非干渉・終了保証は未実施。

共有 broker の実体を候補101と照合し、子プロセス自身による実 Job の読取りで通常 CLI の上限64（`4f47505801ae4da197746de2342bebe5`）と隔離描画の上限256（`d60cb0e4922a4affbbe6595d7adf5747`）を確認した。続く新規 Unity 最小プローブ `473031913ab34b8c8dd6097772fce09f` は exit 0、最大 active 71、累計363で終了し、前の1816による停止を越えた。133標本で入力 desktop は Default のまま、所有 foreground は観測されなかった。receipt は Unity `6000.6.8f1 (237b6593792b)`、RTX 4060 Ti / Direct3D12、対象1352画素、正負画像の差1352画素、非入力 desktop と同一 Job 内を記録した。台帳・正規化 spec hash（独立計算 `fb2ca7b4d44940b78a98d41ddffb5e02`）・画像・receipt の照合は Passed。これは最小プローブの正常終了の証拠で、Unity ログには終了時の Mono/debugger メッセージもある。実 GPU 実行中の取消・異常終了、標本間の前面・入力、全対象や製品受入を証明しない。

継続して GPU 描画を送る90秒上限の別プローブ `c4d79bd8c03047338b0e2596a9fb1d32` で、正負画像差1352画素と画像・receipt の照合、描画開始 marker の PID 39868 と台帳の child PID 一致を確認後、その task のみ BGO cancel を送った。台帳は Cancelling から Cancelled、Job handle は0となり、Unity PID の停止を確認した。202標本で入力 desktop 変更・所有 foreground は観測されず、最大 active 72だった。これは実 GPU に描画を送った Unity の取消の一例であり、標本間の非干渉、未観測の子孫全ての OS 個別 PID 照合、owner 消失・異常終了時の実 Unity での停止を証明しない。

異常終了の別プローブ `d32cf7f3de724b9589a3291c3611761d` は、GPU に3回描画を送った後に試験 Unity 自身を終了する。描画の正負画像差1352画素・画像と receipt の照合、marker と台帳 child の PID 55824 一致を確認し、台帳は exit -1 / Failed、最終 Job handle 0、同 PID は存在しなかった。46標本で入力 desktop 変更と所有 foreground は観測されなかった。実 Unity root の予期しない終了に対する一例であり、owner 自体の消失は異なる経路で、desktop の cleanup 未確認時は Quarantined で保持される。共有 GPU を隔離状態に残さず owner 消失を試すには、共有資源の予約と専用 state の組合せおよび回復手順を別に検証する。標本間の非干渉や製品受入は未証明。

共有 GPU を外側の候補101 task が排他予約し、その所有 Job 内の専用 broker で owner 消失を再現する制御 `df55b772b637479f9ea1c500896d21d9` が成功した。続く実 Unity 試験 `1d10db46a55e42c7beef339b232e4a12` では、内側の Unity PID 34924 が GPU 対象を描画（正負画像差1352画素）し、内側 runner PID 57352 を試験側が終了すると、あらかじめ保持した Unity プロセスハンドルが停止を示した。内側 task `f1b746548e844dc8b0490a998ab3c337` は `IsolationCleanupUnknown` で Quarantined になり、同 GPU の後続 task が待機することを確認した。専用 broker だけを実体照合して終了後、外側 task は Succeeded、共有台帳の Job handle は0、待機・実行・隔離保持はなかった。外側観測70標本では入力 desktop 変更・所有 foreground を観測しなかった。これは内側 owner 消失時の停止と隔離保持の一例であり、外側 owner 消失時の desktop 復旧、標本間の非干渉、実 GPU のメモリ圧迫取消、製品受入は別途必要。

外側の Release broker が共有 GPU を予約し、内側専用 state だけで Debug の試験入力を使った実 Unity の模擬圧迫試験 `15ab135aa07547eb8779d55e177eddaf` は、対象描画と画像差1352画素の確認後、検出値を20から90へ切替えた。内側 task `e103f27cc6194d4cae9c3a3bdbe7151a` は `Memory pressure cancellation` で Cancelled、Unity PID 52188 の保持ハンドルは停止を示し、外側 task は Succeeded。外側69標本で入力 desktop 変更・所有 foreground は観測されなかった。実 PC のメモリを圧迫しておらず、Debug 専用フックによる取消経路の確認である。Release の実 `GlobalMemoryStatusEx` しきい値動作と実メモリ逼迫時の挙動を実証したものではない。


## 2026-11-07 予約修正候補と実 Unity 確認

専用台帳で登録処理に12秒の遅延を与えると、旧候補は予約直後に heartbeat 期限切れで隔離され、修正候補は正常終了した。所有者消失時の子停止と、heartbeat 停止時の隔離・競合待機を確認した。別の専用台帳では、Job 未接続・子未起動で所有者が消えた場合、残存する自動 GPU 保持を解除し、明示された保持は維持することを確認した。証拠は `TestResults/Infrastructure/bgo-reservation-delay-182/comparison.json`、`owner-loss-result.json`、`stall-result.json`、`TestResults/Infrastructure/bgo-orphan-guard-188/result.json`。

両対策を含む Release 候補 `TestResults/Infrastructure/bgo-reservation-fix-189` の DLL SHA-256 は `4ae41ae9ceab8ca47ecd21a10105220b706edfe3745dc342d6e7ff41a69c7e5f`。Unity 6000.6.8f1 / revision 237b6593792b / Direct3D 12 の最小描画について、正常終了 `bdb9f52900954f838952df5d380b2039` は画像差1352画素、入力 desktop・前面の観測1021標本で変化なし。実描画後の取消 `2728ca5622fb4c6db4d44c8ca0d18a4f` は Cancelled・Job handle 0、428標本で変化なし。意図的な Unity root 異常終了 `e6b2199144cf48d2a02e876713c479b3` は exit 123 / Failed、保持したプロセスハンドルの停止を確認し、452標本で変化なし。画像・spec・候補のハッシュを各独立判定器で照合した。取消試験では Unity プロセスハンドルを事前に保持しておらず、台帳と PID 不在による確認である。

共有 GPU を確保した外側 Job 内の専用台帳 `51a9b3fb7aaf4de889e444f8a149b547` では、実描画後に内側ランナーを終了し、保持ハンドルによる Unity 停止、後続 GPU 予約の待機、内側台帳の隔離保持を確認した。外側129標本で入力 desktop 変更・所有前面化を観測しなかった。これらは条件と標本に限る確認で、標本間の非干渉、Player、外側ランナー消失時の desktop 復旧、実メモリ圧迫、共有配布への切替を証明しない。Unity の実サンプルで Burst / ILPP 接続に失敗した件は未解決である。

候補189の既存 CLI 回帰は専用台帳と制御プロセスで25件実行し、失敗・エラー・スキップなし（BGO task `5fd509b5e04949bcb60b12bac50d8bc9`、`TestResults/Infrastructure/bgo-candidate-cli-196/suite.json`）。この範囲は GUI／GPU、Player、共有配布の切替を含まない。
