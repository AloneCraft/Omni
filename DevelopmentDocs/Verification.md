# Omni 検証

距離・サイズ・長さ・描画機能を組み合わせる場合は [3カメ比較テスト](ThreeCameraAxisVerification.md) を使います。

Git から取得した環境で配布 Core を試す場合は、[クリーン取得からの Core 受入](CoreAcceptance.md)を参照してください。

## サンプルの測定条件をシーン内で確認する

同じ版のサンプルをダウンロードし、検証キットから該当サンプルの `Assets/Editor/OmniInspection` を同じ相対パスへコピーします。開発 CLI の `acceptance export-inspection <版別サンプルフォルダー> <シーン台帳.csv> <新規の配布フォルダー>` でキットを生成できます。展開済みの個別サンプルには `acceptance inject-inspection <サンプル名> <シーン台帳.csv> <展開済みプロジェクト>` でも追加できます。`acceptance prepare-inspection` は原本から作った複製に同じファイルを追加します。どの入口でもシーンの編集は不要です。

Unity の Scene ビューでは測定対象に線でつながったラベルが表示されます。`Tools > Omni > 測定カメラにSceneビューを合わせる` で撮影視点に合わせられます。表示は `Tools > Omni > 測定ガイドを表示` で切り替えられます。

LargeWorld は立方体ごとの直線距離・カメラ前方の奥行き・寸法を表示し、赤青の薄板には奥行き・設計上の板間隔・寸法を表示します。SSAO の建物と床、KageBall の球と床、水面や噴射なども対象ごとに比較項目を表示します。個別指定のないシーンは画面内の描画対象にシーンのガイドを表示します。画像採点は Scene ビューのガイドを含まず、元のサンプルフォルダーを入力にします。

Shading Rate の `LOD` では、草の LOD1 メッシュにラベルを表示します。この作例の採点は、固定の LOD1 メッシュが実際に描画されたことを表示・非表示で確認します。距離に応じた草の LOD0／LOD1 の切替は `MDI-Demo` の距離対照で確認します。

`rsuv / Agora` ではシーンを開き、描画モードを切り替える前に `Tools > Omni > Agoraの検証状態を適用` を実行します。シーン内の固定IDに対応するシードで各個体の外見を決め、経過1秒に対応するポーズを適用します。シーンの保存は不要です。

Outline の描画回帰には PerObjectOutlineRenderGraph の見本シーンを使います。物体内部へのはみ出しと外周の残存は、[配布 Core のサンプル受入](CoreAcceptance.md)の画像判定で確認します。

Radial深度統合の非入力Gateは `Tools/Invoke-OmniOpenEditorCommand.ps1 -Command run-radial-depth-unification-tests`。Core、URP/Graph生成、手書きshader、実MimasのForward/DepthOnly/DepthNormals/Equal、無効w/非有限値、Picking/MPB、デモのshader契約を検査する。`run-log-depth-tests` が含む実OS入力のScene View試験は別Gateであり、このコマンドの成功から実入力の成功を推定しない。Windows/WebGPUの最小Playerは `Development/Verification/DepthAcceptance` の所有RT fixtureを隔離projectでビルドし、`RADIAL_DEPTH_RESULT` と画像で受け入れる。

手書き inline Pass の深度書換えと未検証診断の回帰は `run-editmode-tests:Omni.Editor.Manager.Tests.RadialInlineDepthTests`（変換と診断の単体確認）と `run-editmode-tests:Omni.Editor.Manager.Tests.RadialInlineDepthGpuTests`（変換した普通の URP の形と最小の形を Radial で描き、深度バッファが一致し対象物が写ることと、書き換えない対照の深度が違うことを確かめる）。どちらも `run-radial-depth-unification-tests` に含まれます。影や Player の受入とは別です。

D24S8 のステンシルと Radial 直線深度の回帰は `run-editmode-tests:Omni.Editor.Manager.Tests.RadialD24StencilWindowTests` で実行します。`run-radial-depth-unification-tests` と `run-log-depth-tests` にも含まれます。Unity の `Omni > Verification > Capture D24S8 Stencil Window` から、同じデモを撮影できます。Windows の Direct3D 12 と URP RenderGraph を使い、左右に窓を移した2フレームの画像と JSON を `TestResults/D24StencilWindow` に保存します。RenderGraph でステンシル読み書きが同じ D24S8 アタッチメントを使うことを確認します。D32 の深度事前描画に既知の直線深度を入れ、R32 に変換された `_CameraDepthTexture` の値を画像の紫色の帯で読み戻し、投影行列から求めた透視深度と照合します。窓の周囲では、窓外への漏れ、手前の遮蔽物の欠落、前フレームの窓に残るマスクを全画素で検出します。

Grass の開始前拒否と要求状態の回帰は `run-editmode-tests:Omni.Editor.Manager.Tests.GrassSwitchPreflightTests`。実 Grass の生成・描画・復元・Player の受入は別途必要です。

### 板の間隔と均一深度を調べる

`Fixtures/Basics/B03_DepthFighting.unity` では、1 km で 20 cm、100 km で 20 m の間隔を初期値とします。Play 中に `B03_DepthFighting Root` の `Depth Fighting Demo` で Gap を変えると、手前の赤い板を固定して奥の青い板だけを動かします。距離に対する間隔比は 10⁻⁴ から 10⁻⁸ までです。Original に戻すと保存時の位置に戻ります。10⁻⁸ では両距離とも標準側の単精度座標で間隔が消えるため、格納深度の限界とは分けて記録します。

`Fixtures/Depth/D08_DepthResolution.unity` は検証用の D32 均一深度を測定します。Measurement で A（既知の整数の格納と復元）、B（描画空間の奥行きから整数への変換を含む）、両方を選び、Play で実行します。Editor では `TestResults/DepthResolution/<UTC時刻>/indices.csv` に背景（stage −1）、A（0）、B（1）を出力します。単独の試験は `run-editmode-tests:Omni.Editor.Manager.Tests.DepthResolutionTests` で、両深度回帰にも含めます。

論理距離は写像前の距離です。B の入力は写像後の描画空間での奥行きです。逆 Z の D32_SFloat に、近面 1 から遠面 2⁻¹²⁰ までの格納値を使い、背景は 0 とします。120 × 2²³ は整数の区間数で、実シーンの分離能力は交点計算を含めて別途測ります。ステンシルの機能判定は板の分離限界から独立しています。

## 起動と通常処理を先に確認する

試験が始まらない・進まない場合は、同じEditor、project、起動引数と入口で、テストを含まない一覧JSON書き出しなどの通常処理を先に行います。初期化、`Start`、`Update`、出力、終了の観測を分け、`EditorApplication.isPaused` と起動時例外も確認します。CPU使用やRuntimeInitializeの呼出しだけでフレーム進行を判断しません。

`-batchmode -executeMethod` から手動でPlayへ入る起動では、Editor起動時の遅延初期化を追い越して直ちに `EditorApplication.isPlaying = true` にしません。公開 `EditorApplication.delayCall` でPlay開始を予約し、同じ入口の通常処理が正常終了することを確認してから試験を接続します。Unity6000.6.8f1／URP17.6.0では、即時PlayによりSearch起動時例外とPause・frame1停止を観測し、遅延開始でSearch→Playの順序、例外・Pauseなし、元Grassシーンのframe3出力と正常終了を確認しました。[通常作業の実行記録](../Artifacts/SceneCatalog/startup-work-report.json)を参照してください。これは他版や描画の合格を意味しません。診断目的のPause解除は元の例外とともに記録し、常用の自動再開や合格への置換にしません。

撮影の準備では、診断のため一時的に増やしたフレーム数や待機時間を恒久条件へ残さず、実際の資源・深度テクスチャ・GPU出力・必要な更新が成立したことを観測します。既に合格した切り分けを別の境界試験へすべて持ち込まず、入力が一致する証拠を参照して未確認の工程へ絞ります。共通巨大座標の比較では、Cameraと対象の所有者の両方が同じLogical移動の対象であることと、移動後/復元後のraw値を必須とします。一部の対象だけを移動した画像は共通座標の合格証拠にしません。

比較画像には、左右で切り替えた条件と、両方で固定したカメラ・時刻などを記載する。複数行を使う場合は各行の条件と画面上の確認箇所を示し、右端に差分の閾値と画素数を置く。初回・再適用の比較、異なる時刻の比較、修正前後の比較は、行名から操作の違いが分かるようにする。

### 比較画像の目視判定

標準と対数は、カメラ・画角・解像度をそろえる。動く対象は、同じ初期状態から、乱数シード、シミュレーションの刻みとフレーム数、Animator のポーズ、シェーダー時刻をそろえる。時刻やポーズにずれがある場合は判定を保留し、同じ状態で撮影し直す。異なる時刻で見え方が明確に変わる場合は、各時刻の標準・対数を一組ずつ残す。

| 目視判定 | 判断に使う見え方 |
| --- | --- |
| 合格 | 見るべき物体やエフェクトが両方に写り、形、位置、動き、遮蔽、影、透明部分の重なりが再現されている。見た目を損なわない微小な色差や輪郭の1画素程度のずれは許容する。 |
| 不合格 | 対象の消失や欠け、明らかな形状・位置の違い、遮蔽や影の破綻、主要部分の明らかな色の違いが同じ撮影条件で見える。Collision Advanced では手の落ち影が残っていても、手そのものの消失は不合格。 |
| 再撮影・判定保留 | アニメーションの位相、カメラ、シードなどが一致しない、標準を再現できない、または対象の描画を確認できないため、差の原因を比較画像から判断できない。 |

RGB・色差の機械判定と目視判定の両方を記録する。機械判定の閾値は維持し、目視合格は確認したシーン、工程、撮影条件、元画像のハッシュに結び付ける。LargeWorld の薄板の前後順と細い輪郭、SSAO の特定の輪郭1画素、承認済みの Glitch や地平線の差は、利用者が確認した条件で扱う。閲覧用のアニメーション WebP は標準・対数・差分の順に表示する。

VFX の個別撮影は `sample_visual.py` が採点する。表示と非表示の RGB 差から描画対象のマスクを作り、両画像のマスクで1画素以内に対応する輪郭の差を確認する。対応しない欠落・拡大と、輪郭から離れた色差には既存の RGB・色差基準を使う。色差の最大値だけが上限を超える場合は、超過が共通の画素数上限以内で、超過画素が2×2の塊を作らないときだけ許容する。Animator を固定した撮影では、6フレームのアニメーション状態とボーン姿勢の記録を照合する。姿勢、カメラ、シード、固定フレーム、標準の再現性の照合結果を、画像の差分とは別に保存する。

新規撮影では VFX のシステムごとに生存粒子数も記録する。同じ時刻のはずのフレームで粒子状態がずれている組は再撮影に回し、標準で生存していたシステムが対数で消えた場合は欠落として扱う。保存済みの目視対象は `sample_visual.py <Review103-668のフォルダー> --vfx-reviewed-images --write` で一括再採点する。Run の候補と元画像の指紋を確認し、機械判定と目視反映後の判定を `vfx-mechanical-review.json` に出力する。撮影後の一括処理と同じ採点コードを使い、Unity の再起動は不要。

## 開発EditorのMCP接続先

画面付きの開発Editorは、起動直後に専有メモリが数GiB増えることがありました。原因は Unity AI Assistant 2.20.0-pre.1 の MCP ブリッジです。ブリッジは接続先を共有フォルダー `~/.unity/mcp/connections` へ登録し、開いている全チャットの `relay --mcp` が一斉に接続します。Editor は接続ごとに相手の実行ファイル全体を読んで署名を調べ、そのたびにファイルの約4.4〜5倍のメモリを使います（relay 約100MB で約0.47GiB、`claude.exe` 約338MB で約1.4GiB。4.5GiB 到達時点の領域にも実行ファイルの写しを確認）。接続が来なければ増えません。

本人確認は、relay だけでなく、relay を起動したチャットの本体（`claude.exe` 約323MB、`codex.exe` 約352MB）の署名も調べます。複数の接続を同時に調べ、その分だけ同時に増えます。増えた分は確認が終わっても、スクリプトの再読み込みの後も Editor に残ります。再読み込みのたびにブリッジが登録し直し、全チャットが再びつなぐので、起動直後に再読み込みが 2〜3 回あると 15〜25GiB まで積み上がります。

`OmniMcpDiscoveryScope`（`Assets/Developer/Editor/ProjectMaintenance`、開発プロジェクトだけ）が、画面付きの Editor で登録先を `Library/OmniMcpDiscovery/.unity/mcp/connections` へ移します。共有の登録は無くなるので、起動直後の一斉接続は来ません。画面なしの実行、インポート用の子プロセス、`UNITY_MCP_STATUS_DIR` を明示した起動は対象外で、画面なしの実行は従来どおり `UNITY_MCP_DISABLE_BATCH=1` で接続を止めます。

この Editor へ MCP でつなぐときだけ、relay を `USERPROFILE=<プロジェクト>/Library/OmniMcpDiscovery` で起動します（relay は `UNITY_MCP_STATUS_DIR` を読まず、ホーム直下の `.unity/mcp/connections` を探します）。共有の EditorPrefs、各クライアントの設定、承認の仕組みは変更しません。つないだ場合は、その接続ぶんの本人確認でメモリが増えます。

確認: `OmniMcpDiscoveryScopeTests`（登録先の決め方）。実起動の証跡は `TestResults/MenuInventory/startup-original-adopted-stock-evidence`（元プロジェクト）と `startup-copy-adopted-stock-evidence`（検証コピー）で、どちらも通常設定で読み込み完了後 120 秒、専有メモリは 30 秒以降横ばい。共有と専用の比較は `startup-mcp-timeline-comparison.json`。再現（`startup-mcp-shared-reproduce-evidence`、2026-11-11）: 共有フォルダーへ登録させて起動すると、登録直後 0.1 秒で 3 接続が来た。relay 2 件の確認で 0.3 秒に 2.88→3.89GiB、続く `claude.exe` と `codex.exe` の同時の確認（約30秒）で管理メモリが 0.9→3.4GiB、専有は 7.26GiB になった。再読み込みの後も 7.4GiB のまま減らず、登録し直した 0.5 秒で 14 接続が来て relay 14 件の確認が同時に始まり、8.7GiB の上限で止めた。署名確認の記録は `shared-reproduce-summary.json`、止める前のメモリの中身には実行ファイルの先頭の印が 451 か所ある（`regions-*.json`）。

2026-11-10 夜にメモリ監視が Editor を強制終了した 4 回（15〜25GiB、PC 全体 96〜100%、`F:\CodexTemp\MachineMemoryGuard\events.log`）のうち 3 回（PID 61672、52156、47732）は、登録先を移す前の検証コピーの Editor だった（`quickstart-overwrite-gui*-start.json`）。47732（22.5GiB）のログには署名確認が 20 件（relay×11、`codex.exe`×6、`claude.exe`×3、合計約 4.1GiB）あり、約 5 倍で数が合う。61672 と 52156 はログに確認の行が残る前に止められ、67792 は何の Editor か分からない。この 3 回は同じ仕組みと見てよいが、直接の記録は無い。

## 開発Editorが使うメモリの目安

登録先を移した後も、Editor は起動時にまとまったメモリを使います。次は不具合ではなく、同時に動かす数を決めるための目安です（Unity 6000.6.8f1、DX12、物理メモリ 63.7GiB での実測）。

| 使うもの | 量 | いつ |
| --- | --- | --- |
| Editor 本体（シーンなし、または Quick Start） | 約 4.0〜4.1GiB | 読み込み完了まで |
| SolarSystem を開いたときの追加 | 約 +2.2GiB（本体は 6.2〜6.3GiB） | 読み込み完了の直後 5〜15 秒。天体の画像（8192×4096 が約 20 枚で各 85MiB、Ceres 280MiB、Iapetus 172MiB、合計約 2.25GiB）を最初の描画で読むため |
| 素材の取り込み用の Unity（子プロセス） | 約 2.0GiB | 起動のたび |
| コンパイル用の `dotnet.exe` | 作り直しなしで約 2.3GiB、全体の作り直しで 2 つ合計 約 7.1GiB | スクリプトの作り直し中。Editor を閉じるまで 4.6GiB ほど残る |

SolarSystem を開いた Editor 1 つで約 10.6GiB（PC の約 17%）、スクリプト全体の作り直しが重なると約 15.5GiB（約 24%）です。Editor が無い状態の使用率は約 50% だったので、80% までの余裕は約 19GiB、90% までは約 25GiB でした。Editor 2 つ、または Editor 1 つと正式受入（単独で 52〜73%）を同時に動かすと 80% を超え、作り直しが重なると 90% に届きます。重い検証の前に、使っていない Editor を閉じます。

証跡: `TestResults/MenuInventory/startup-copy-solar-scene-probe-evidence`（シーンなし、作り直しあり）と `startup-copy-solar-scene-probe2-evidence`（SolarSystem、作り直しなし）。それぞれ `processes.jsonl`（プロセス別）、`inside/objects-*.tsv`（Editor 内部の内訳）、`memory.jsonl`。

## 証拠の原則

- 内部状態、GPU画像、実入力、選択結果、性能値は別の観測です。一つの成功から他を推定しません。
- Scene View、Game View、Playerは別経路です。変更した経路と同じ入口を通る検証を選びます。
- 画像差分の前に、比較対象が両画像に実際に描画されていることをID maskまたは対象画素で確認します。
- Pickingは`Hit`、`Miss`、`Unavailable`を区別します。UI Toolkit OverlayやToolbarが入力点を覆う場合、その点は空クリック検証に使いません。
- 明示的なテストフィルターを使う場合は、テスト本体とフィルターを同時に更新し、結果XMLの完全修飾名または実行件数で実行を確認します。
- コンパイル成功は`isCompiling == false`だけでは判定しません。変更後の最新`Tundra build success`が、最新の`error CS`より後にあることを確認します。
- Unity の物（Shader・Material など）が有るかを確かめるときは、NUnit の `Is.Not.Null`／`Is.Null` を使わず、`Assert.That(obj != null, Is.True)` のように Unity の null 判定を使います。Unity 6.6 の試験の仕組みは、物の番号（EntityId）の index が 0 の生きた物を null と判定します。番号は Editor のセッションごとに変わるので、たまたま 0 になった物だけが失敗します（2026-11-14、月の地面のシェーダーが `0:256` で失敗した）。
- 結果は Passed／Failed／Unavailable（終了コード 0／1／2）です。前提が崩れた観測は Unavailable で、合格の証拠にも不合格の証拠にもしません。0 件の実行と存在しないテスト名は Unavailable です（「観測の前提ゲート」）。

過去の結果XML、ログ、スクリーンショット、性能値は現在の合格証拠ではありません。現在のRun IDと結果を対応付けて評価します。

Omni Manager の初回適用で追加の C# コンパイルを測るときは、変更を確認したクリック直後の Editor ログ行を起点に、適用完了までのコンパイル開始・完了・Domain Reload を個別に数えます。選択された変換器、追加クリックの有無、適用・復元後の状態も同じ候補で記録します。同梱品だけ、独自 Shader の変換器を準備、変換器と Grass を同時に準備した場合の実測は[受入調査棚卸し](Plans/History/UnityPatchInvestigationInventory.md#描画復元実操作)にあります。

## 段階別の検証規約

共通の順序、再実行の条件、方法を更新する基準は、共有 `G:\AI\Skills\AI_RULES.md` が案内する段階別検証規約を正本とします。次の表は Omni 固有の試験対象と証拠です。UnityUpgrade では、対象 Editor と解決済みパッケージ、変換器のコンパイル境界を先に確認します。境界の確認に配布物の導入が必要なら、専用の最小プロジェクトで行います。

| 順序 | 工程 | 次へ進むための証拠 |
| --- | --- | --- |
| 1 | コード内テスト | 変更に近い単体・境界テストで症状を再現し、修正後の期待値と既存契約を確認する。 |
| 2 | シェーダーの直接変更実験 | 描画問題では、専用コピーの生成済み Shader／HLSL を一時変更し、同じシーンと撮影条件で修正前後を比較する。対象を非表示にした対照などで、対象が実際に描かれたことを確認する。 |
| 3 | 変換器テスト | 正規の変換器から再生成し、版別の代表入力で必要な Pass のコンパイル、描画、元参照への復元を確認する。Terrain、SpeedTree 7・8、BakedLit、粒子、SSAO／GTAO の共通経路を変更した場合は、影響する家系をここで確認する。 |
| 4 | 自動化本体 | 工程順、失敗時の早期停止、再開時の入力照合、`NotRun` の記録を、小規模な制御テストで確認する。 |
| 5 | 自動化周辺 | 変更した入口の外部設定、共有 BGO、MemoryGuard、ログ・画像の保存先を軽量に確認する。待機・通信断・異常終了は、台帳と実プロセスの状態を照合する。 |
| 6 | 全件投入前の代表試験 | 実際の起動コマンドと固定した入力で代表1件を通す。必要な画像と保存・再起動・復元の証拠までそろえてから関連サンプルへ広げる。 |
| 7 | 配布パッケージの全件受入 | 前段が合格した固定 SHA の候補を、指定した版別の冷間環境で全サンプルと Player まで確認する。 |

Run ID に候補 SHA、Editor 完全版、解決された URP の実体、試験フィルター、結果と所要時間を対応付けます。Unity の終了コードと、シェーダー診断・復元・対象の描画を照合します。共通原因で代表試験が失敗した候補は、後続を `NotRun` とします。

投影分離のカメラ状態は `Omni.Editor.Manager.Tests.RadialSplitProjectionTests` の5件で確認します。`run-editmode-tests:Omni.Editor.Manager.Tests.RadialSplitProjectionTests` で単独実行でき、`run-camera-combination-regression-tests` にも含まれます。自動投影の所有・復元、カメラA→B→A、独自投影・正投影・包含しない視錐台の既存経路への復帰を対象とします。実際の影・深度・画像の受入は別に確認します。

製品Coreの4条件の直近の証跡は [2026-11-05の撮影・比較](VerificationArtifacts/SceneBrgColor/20261105-product-split-01/README.md) です。標準とOmniの誤差は同じ距離の画像で測り、木の表示は全表示対影のみ、影は影のみ対木なしで確認します。対象の有無による大きな画素差を、標準とOmniの描画誤差へ読み替えません。描画PlayMode1件、同じCoreのモーション履歴PlayMode1件、5件のカメラ状態試験、Shader147コンパイル段階は、それぞれ別の観測として扱います。

### 標準描画の Scene BRG と Render Objects

生成済みの HLSL を含まない新規の隔離コピーでは、初回取り込み前に `Assets/Developer/Verification/Core/Shaders/FacePlaneNearestVertex` とその `.meta` をコピーの Assets 外に保管する。`LogDepthGpuTests.GeneratedLit_AgreesWithPicker` の両条件を実行し、`Lit.shader` が参照する通常版と FacePlane 版の HLSL 6 ファイルを確認してからフォルダーと `.meta` を元の位置に戻す。以降の検査は検証素材を含めて行う。

非同期コンパイルの検査では、原本のマスク、遮蔽、空の対照が成立した後、BRG の準備に入る前に非同期を有効にする。生成した上書き Shader の DOTS バリアントを同期で準備し、初回描画前に設定が戻ったことを確認する。`isWarmedUp` だけでは描画可能と判定せず、初回から原本と画素単位で照合する。

Editor の `OmniRenderObjectsBrgCompatibilityValidatorTests` で、生成資産の保護、描画 Pass 再作成後の再束縛、複数 Feature の途中失敗時の復元を確認する。標準描画では BRG 無効時の原本と有効時の一時 Material を区別し、初回フレームからステンシル領域と深度の対照を撮影する。再入場、BRG 解除後の復元、対数描画、Player は個別に確認する。ウォームアップ済みの再撮影だけでは初回描画を合格にしない。

## 通常のGate

変更経路に最も近い短時間Gateを先に実行します。利用可能なコマンドは `Tools/Invoke-OmniOpenEditorCommand.ps1` のValidateScriptを正本とします。代表例は次のとおりです。

| 領域 | コマンド |
| --- | --- |
| EditMode全般 | `run-editmode-tests` |
| 実形状の粗大三角形と近平面のGPU回帰、元materialとMPBからPickingへのopt-in伝搬 | `run-editmode-tests:Omni.Editor.Manager.Tests.LogDepthGpuTests.RealMimasCrossing_OptInKeepsTargetAndTrueNearFarClip` と `run-editmode-tests:Omni.Editor.Manager.Tests.OmniSelfCenteredRadialGpuPickerTests.ConservativeDepthMaterialAndMpb`。前者は所有RTで両Picking shaderのID・空画素・真near/far外を比較し、実SceneView入力とは分ける |
| SolarSystemの対象確定・フォーカス・連続移動・周回・日英文言とフォント・外部pack配布除外 | `run-solarsystem-interaction-tests`（画素境界・移動時計の `SolarSurfacePredictionTests` と、停止中の入力保持・再開の `SolarSurfaceMotionIntegrationTests` を含む）。RuntimeのUIイベントと自然フレームはPlay中に `Omni.SolarSystem.Editor.SolarInteractionProbe.Start()` を呼ぶ。`TestResults/SolarInteraction/runtime-<UTC>/result.json` が正本で、実OS入力・Playerとは別のGate |
| 観測の前提ゲートの判定（偽の環境で履歴上の空振りが全て Unavailable になること、0 件・名前の不一致、マーカー行、`observation-preconditions`、入力到達ログ `pointer-log-*` の判定と購読の寿命） | `run-editmode-tests:Omni.Editor.Manager.Tests.OmniObservationPreconditionsTests`、`run-editmode-tests:Omni.Editor.Manager.Tests.OmniOpenEditorAutomationTests`、`run-editmode-tests:Omni.Editor.Manager.Tests.OmniInputDeliveryLogTests`（偽のイベントを自前の EditorWindow へ送る。有効な入力到達ログのセッションがあるときは、止めずに失敗する）。PowerShell 側の解釈と集計は Editor 不要の `powershell -NoProfile -ExecutionPolicy Bypass -File Tools/Test-OmniObservationOutcome.ps1`（終了コード 0 で合格） |
| 検証側（`OmniVerification.Tests`）の名前指定 | `run-verification-tests:<完全修飾名>`（`run-editmode-tests:` はManager側のテスト専用。Scene単位の検証はこちらで1クラスずつ実行する） |
| Radial Shader 変換・Forward制約 | `run-shader-pipeline-validator-tests` |
| 手書き Radial の面属性（Cosmic の UV・法線・格子、地形・Ball・Asteria の実描画、補正を外した対照、全 pass の通常／対応する NormalMap・Alpha variant compile と最新 BRG sidecar の全 pass・DOTS variant compile） | `run-editmode-tests:Omni.Editor.Manager.Tests.HandwrittenRadialVaryingGpuTests`。Standard と自己中心 Radial の対象面の画素数・色差を検査し、画像と測定値を `Temp/OmniHandwrittenRadialVarying` へ保存する。Graph の補間・恒等経路は `GraphRadialContractTests`、深度／Depth Priming／Player API の compile は `LogDepthGpuTests`。これらは `run-log-depth-tests` にも含める |
| Shader Graph の変換できる範囲と契約（Cosmic の Graph と深度の確認用 Graph の変換、拒否する SubTarget、標準・DOTS バリアントのコンパイル） | `run-editmode-tests:Omni.Editor.Manager.Tests.GraphRadialContractTests` |
| Shader Graph の視線（View Direction などの差し替え、直せない使い方の判定と Sub Graph、写しの線・冪等・コンパイル、確認済みの表と解除） | `run-editmode-tests:Omni.Editor.Manager.Tests.GraphViewDirectionTests` |
| Terrain Lit Graph のパッチ材質と標準への復帰 | `run-editmode-tests:Omni.Editor.Manager.Tests.RadialTerrainPatchRegistryTests`。元 Terrain のインスタンシング設定を保ち、Native Terrain のパッチ位置を参照する材質を MeshRenderer で使うときだけインスタンシングを外す。元の Terrain がピクセル法線を使い、対応する法線テクスチャを取得できた場合はパッチにも渡す。実画面は `shadergraph / TerrainURP` の固定視点で地形・表面模様と復元を比較する。 |
| 自作 Shader の機械判定と AI 変換依頼（Manager の Shaders タブ）。判定器（J1〜J6／G1〜G5）、黙って未ワープになる書き方の検出、生成物のコンパイル検査、確認済みの表、プロンプトの組み立てと正本の目印、結果 JSON の検査、状態の表、退避と戻し、コーディネータと見張り（判定器を差し替えた環境。待ち時間は実際には待たない）、欄の文言、GUI の契約（描画中に判定しない、一覧の位置が動かない） | 名前空間 `Omni.Editor.Manager.Tests` のクラスを、`run-editmode-tests:<完全修飾名>` で1つずつ実行する: `OmniCustomShaderJudgeTests`、`OmniSilentWarpScannerTests`、`OmniGeneratedShaderCompileCheckTests`、`OmniCustomShaderConversionConfirmationsTests`、`OmniAiPromptSourceTests`、`OmniAiPromptBuilderTests`、`OmniAiConversionResultTests`、`OmniAiConversionStateTests`、`OmniAiConversionStoreTests`、`OmniAiConversionCoordinatorTests`、`OmniAiConversionWatcherTests`、`OmniAiConversionPanelTests`、`OmniAiConversionGuiContractTests`。フィルターは完全一致なので、前方一致では指定できない。`OmniAiConversionGuiContractTests` の2件は実際にウィンドウを描画するので、Editor を前面にして実行する。fixture は `Assets/Developer/Tests/Fixtures/CustomShaders/`。実行件数か結果 XML の完全修飾名で、追加したテストが動いたことを確かめる |
| 標準 URP の Module Scene の撮影が、Scene BRG が引き受ける列（Lit 系、Unlit）を取りこぼさないこと（Shader の取り込み直後に撮る。更新を進めない同期版は Omni 列が 0 画素になることも確かめた） | `run-editmode-tests:Omni.Editor.Tests.OmniStandardUrpVerificationCaptureTests` |
| デモの Shader Graph が手書きシェーダーと同じ絵になること（Moon・Earth・Neptune・Jupiter・Saturn、空 Scene・時間 0・標準描画の画素比較。`Omni.CosmicScale.Tests` 全体と一緒に実行） | `Tools/Invoke-CosmicScale.ps1 test`（`CosmicScaleAutomation` の `test` リクエスト。失敗時の絵は `Temp/CosmicGraphRenderTests`） |
| Shader Graph の標準とRadialの一致（URP の Graph 5 本の Scene、近い群と遠い群の両方、Legacy の Renderer 経路。Scene BRG は除く） | `run-shader-graph-module-verification`（先に `build-shader-graph-module-verification`）、見本の撮影は `capture-shader-graph-samples` |
| 変換保証表の更新（開発専用、Unity 6000.6.8f1 だけ。読み込んだ Scene が1つで未保存の変更が無いときだけ動く。利用者と同じ門で生成し、比較 Scene（Module 17、Graph 5、VFX 16）を撮影・採点して、合格した系統の行・除外・files だけを `Assets/Omni/Core/Converter/Guarantees/OmniConversionGuarantees.json` へ書く。書く前に、元と出力の閉包にある `Packages/` のファイルが、この Unity の組み込みパッケージの原本（`Resources/PackageManager/BuiltInPackages`）と同じことを確かめ、違えば書かない（埋め込みで直した `com.unity.render-pipelines.universal-config` などで作った表は、変更していないパッケージを使う利用者の環境で一致しないため。開発プロジェクトの古いテンプレート由来の埋め込み版（光源数 32）は削除済みで、組み込み版（光源数 256）を使う）。書いた後に表を読み直して生成し直し、除外以外が全て保証済みにならなければ前の表へ戻して失敗にする。SSAO・Decal Graph・VFX の `VFXBasicCubeOutput` は除外に理由を載せる） | `update-conversion-guarantees`（既定は `urp,graph`。`:urp`・`:graph` で片方だけ）、`update-conversion-guarantees:vfx`（Module ごとに Play Mode をまたぐので別に1回）。数十分かかるので `-TimeoutSeconds` を長くする。Module Scene と Graph／VFX の Scene は作り直さないので、古ければ先に `build-standard-urp-verification`・`build-shader-graph-module-verification`・`build-vfx-module-verification` を実行する。証跡は `TestResults/ConversionGuarantee/<RunId>/result.json`（Run ID は UTC の `yyyyMMdd-HHmmss`）。判定の置き場は `report-conversion-verdicts`（生成しない）で読む |
| Earth to Moon デモのテスト（`Omni.EarthToMoon.Tests`。演出計算、島、月面、大気、Scene生成、乗り物Bakeの固定GUIDでの作り直しと保存済みBake（Rides・カメラのPoseBake）が今の生成器と一致すること、Player受入の契約） | `run-earthtomoon-tests` |
| 天体の高さの部品（VG の重ね書きの層・長い波の除去・接地・予備の供給元、`PlanetLayeredHeightProviderTests`）と常駐する粗い層（`ResidentCellHeightsTests`）。2026-11-12 に PlanetSurface を解体して `run-planet-surface-tests` は無くした | `run-virtual-geometry-tests:VirtualGeometry.Omni.Tests.PlanetLayeredHeightProviderTests` と `run-streaming-tests`。Moon と デモのテストを名前で絞るときは `run-moon-tests:<完全修飾名>`・`run-demo-tests:<完全修飾名>`（天体の共通の値は `run-demo-tests:Omni.Demos.Bodies.Tests`） |
| Earth to Moon デモの Windows Player（D3D12）の生成と受入 | `build-earthtomoon-windows[-baseline]`（`-baseline` は Forward+ 専用スコープを止める）、`node Tools/Invoke-EarthToMoonPlayer.mjs`（2026-09-30 の合格: 通し再生 p95 11.26 ms、p99 13.46 ms）。census は variant 予算（`OmniShaderBuildGuard`）を通らないので、census が通っても実ビルドの予算超過は分からない（`DevelopmentDocs/CurrentWork.md` SHADER-BUDGET-001）。census の後は `Library/PlayerDataCache` を census が消すので、そのまま実ビルドしてよい |
| 描画統合回帰の生成 | `build-rendering-regression` |
| 描画統合回帰の契約 | `run-rendering-regression-contract-tests` |
| 描画統合回帰Playerの生成（Windows D3D12。Sceneが使わないShaderのvariantはビルド中だけ外す） | `build-rendering-regression-windows`（数十分かかることがあり、呼び出し側の待ち時間を超えても Editor 内のビルドは続く。終了は `Logs/Editor.log` で判定する） |
| Shader variantの実測（生き残りキーワード。対象以外はコンパイルせず、記録後にビルドを打ち切る） | `probe-shader-variants`（TMP_SDF-URP Lit）、`probe-shader-variants:terrain`（URP Terrain/Litとそのfork）。出力は`TestResults/ShaderVariants/*.json` |
| 残すShaderの計算（回帰Player、EarthToMoon、SolarSystem。ビルドせずに理由別の内訳、旧規則との差、Sceneの理由で残るRadial以外のShaderの参照元を出す） | `report-shader-closure`（`TestResults/ShaderClosure/closure-report.txt`） |
| 開発用ビルドで実際にコンパイルへ回るShaderの数（間引きを有効にしたまま、Shader・Pass・stageごとの生き残りを数え、全部外してコンパイルさせずにビルドを最後まで進める。数分） | `probe-shader-variants:census:<対象>`。対象は `regression`、`earthtomoon`、`earthtomoon-baseline`、`solarsystem`、`solarsystem-baseline`（`-baseline`はForward+専用スコープ無効）。出力は`TestResults/ShaderCensus/<対象>/census.json`と`summary.txt`。Playerは`Temp/OmniShaderCensus/<対象>`へ出し、通常の出力を上書きしない（Shaderが無いので動かない）。ビルドの副作用（`Assets/Settings/PC/*.asset`、VFX生成物など）は通常のビルドと同じく残るので戻す。直前のPlayerビルドの工程別時間と収録したShaderの大きさは `report-last-build-steps`（`TestResults/BuildSteps/latest-build-steps.txt`） |
| Shader切替の履歴に残るMaterialのkeywordのうち、Shaderが宣言しないもの（切替中＝Radial有効で実行。`_EMISSION`のErrorログの調査に使った） | `report-material-keyword-mismatch`（`TestResults/MaterialKeywords/keyword-mismatch.txt`） |
| Shader keyword の方針の検査（`DevelopmentDocs/ShaderVariantPolicy.md`。fork と URP 原本の keyword 集合、手書き Shader の Budget） | `report-shader-keywords`（`TestResults/ShaderKeywords/keyword-report.txt`）、`run-editmode-tests:Omni.Editor.Manager.Tests.OmniShaderKeywordInventoryTests` |
| Checker Decal専用Sceneの生成（固定fixture `Decal.unity` と、開発環境の目視デモ `DecalOctaveDemo.unity` の両方） | `build-decal-verification` |
| Six-Way の2枚の RGB ローブ、表裏、赤・青・緑の実光源、手前の遮蔽物を持つ元資産シーンの生成 | `build-sixway-verification`、公開 API は `SixWayVerificationSceneBuilder.Build(outputRoot)`。`Fixtures/RenderingCoverage/SixWay.unity` を保存する。生成・コンパイル成功だけでは照明の受入とせず、光源別の有無・Standard 復元・再読込と画像を確認する。 |
| 色・発光を使わない AO／MAOS／Normal Decal の元 Graph・元 Material を参照する4シーン（`Fixtures/RenderingCoverage/DecalAO`・`DecalMAOS`・`DecalNormalBlend`・`DecalNormalReplace`）の生成 | `build-decal-fragment-coverage`。公開 API は `DecalVerificationSceneBuilder.BuildFragmentCoverage(outputRoot)`。開発配置では本体の Verification、UPM 既定では書込可能な `Assets/OmniVerification` へ生成。GUID と元の Scene 構成・Lightmap を保持する。表示の確認では Projector の有効／無効、Standard 復元・再変換・再読込、View Scale を比較する。 |
| Forward／Forward+ の照明の経路（通常の Renderer と素の BRG に、メイン・点・スポットの光と影が当たるか。標準の URP の制限の実証） | `build-forward-lighting-paths`（Scene の生成）、`capture-forward-lighting-paths`（撮影して採点。`Logs/OmniForwardLightingPaths/<RunId>/result.json`。GPU が要るので `-nographics` のバッチでは撮れない。Editor を前面にする） |
| Functions検証Sceneの共通操作と一覧 | `run-functions-verification-tests`、`build-functions-verification-list`、`install-verification-scene-controls` |
| 実旧床UV式の独立した比較デモ | `build-legacy-floor-uv-demo`（専用Shaderのみ）、`build-floor-uv-demo-scene`（永続Scene/材質/mesh）、`run-legacy-floor-uv-demo-tests` |
| DecalのView Scale不変性 | `run-decal-verification-tests` |
| BRG入力8件の実行順切分け | `run-decal-input-only-tests`（入力のみ8件）、`run-decal-surface-input-sequence`／`run-decal-checker-input-sequence`（各先行checker 8件＋入力8件）、`run-decal-preinput-without-demo`（先行20件＋入力8件）、`run-decal-preinput-with-persistent-demo`／`run-decal-preinput-with-legacy-demo`（各床デモ2件を追加して30件）、`run-decal-flooruv-input-sequence`（両床デモ4件＋入力8件）。全34件で過去に観測した履歴依存の調査用であり、個別の合格は全件の代用ではない。 |
| Terminal通常LitのUV校正 | `capture-terminal-lit-floor-calibration`（Step `0.01 → 1 → 0.1 → 0.01`、各Stepで6枚・計24枚を撮影。実材質の最終受入ではない） |
| 同一カメラ・材質・View ScaleでのBRG再構築前後の実描画 | `run-decal-brg-rebuild-test`（独立ID描画なし。`TestResults/DecalBrgRebuild`へ色・深度・カメラ別packet/culling記録） |
| Terminal実Game CameraのView Scale・Projector分離比較（RenderRequest） | `capture-terminal-decal-octave-isolation` |
| Terminalの自然Game ViewのView Scale往復撮影 | `capture-terminal-natural-gameview`（既存Game View RTを直接保存。RenderRequestなし） |
| Terminal自然Game Viewの床描画・色固定の証明 | `capture-terminal-natural-floor-proof`（同じMainCameraで `.01 / 1 / .01` の各StepをDepth観測OFF→ONの6自然フレームで撮る。ONでは同一revisionの実Camera raw depthと元床Meshの独立Picking/DepthOnlyを照合し、下41%・2px侵食・1万画素以上の固定床maskを作る。後続床mask欠落0、各OFF/ON・Step間・往復の床色差は平均RGB絶対差≤1/255かつ最大channel差≤8/255を要求。観測passの影響、Depth不一致、復元失敗は不合格。`TestResults/TerminalNaturalGameView/<RunId>/capture-report.json` と画像、深度診断を確認する） |
| Terminalの自然Game Viewでの影対照 | `capture-terminal-natural-shadow-control`（元の影／Light.shadows=None／復元の各3枚、計9枚） |
| Terminal実材質の部品別模様診断 | `capture-terminal-decal-decomposition`（床のみ → 床＋Mesh Decal Ring → 床＋寄与のあるProjector 1個） |
| 回帰用 VFX fixture 6資産の作り直し（開発環境のみ。作った `.vfx` をコミット） | `author-rendering-regression-vfx-fixtures` |
| 描画統合回帰 VFX 6資産の対数用の写し（無いものと古いものを作る） | `generate-rendering-regression-vfx`（6/6 Ready 必須） |
| 描画統合回帰 Play 状態 | `open-rendering-regression` → `enter-playmode` → `rendering-regression-state` |
| 描画統合回帰の証拠採取 | `capture-rendering-regression`（PNG/JSON。期待値未採点は `NotRun`） |
| 既存 Radial Shader の差分再生成 | `generate-stale-radial-shaders` |
| URP Lit の利用者向け生成経路の限定再生成 | `generate-radial-user-lit-sidecar`（既存GenerateでUser Litと共有HLSLを更新。製品Litの再生成とは別） |
| 生成 Shader のコンパイル診断 | `check-generated-shader-errors` |
| Logical投影・Camera別View Scale・選択ナビゲーション・Scene View境界 | `run-logical-projection-regression-test`（NearClipCameraState／RadialCameraViewScale／RadialStandardCulling／RadialViewScaleFeedback／NavigationSelectionTargetRegistry／設定元Cameraへの一回同期／Camera packet requirementsの合成とveto） |
| 段階Scene | `run-interaction-stage-tests` |
| BRG resident | `run-brg-resident-regression-tests` |
| Radial恒等（`RadialIdentityWarp`） | `run-editmode-tests:Omni.Editor.Manager.Tests.RadialIdentityWarpTests`（ワープ中のCameraで印のRenderer／Terrainだけが恒等の値・実Transform・native Boundsになり、隣の印の無い対象は対数のままであること。TerrainはpatchではなくTerrain本来の描画。Scene BRGから外れること） |
| Scene BRG sidecar準備・生成器 | `run-editmode-tests:Omni.Editor.Manager.Tests.RadialBrgSceneMaterialCollectionTests`（include先の入力struct、失敗時に先行sidecarを書き換えないこと、実SceneのGUID命名・Shader参照・Pass・Keyword・RenderQueue・Property・全PassのDOTS variant compile）、`run-editmode-tests:Omni.Editor.Manager.Tests.RadialSceneBrgPreparationStatusTests`（準備完了／準備中／失敗／Legacyで不要の分類）。`run-editmode-tests:Omni.Editor.Manager.Tests.RadialBrgTerrainInputRewriterTests`（Terrain入力変換と、Functions検証Scene 13〜16をLegacyとScene BRGで撮影し、03_Litを対照に可視形状・色・マゼンタ・BRG所有・SRP Batcher互換コードを比較。RadialCamera版は同じScene群を標準（RadialCamera無効）・Legacy対数・Scene BRG対数で撮り、BRGとLegacyの一致に加えて対数側で深度が実際に変わったことを確認する。結果は `TestResults/BrgTerrainInput/<時刻>/report.json`（RadialCamera版は `<時刻>-radial`）。検証対象Sceneが既に読み込まれていれば開かずに失敗する）。実Editorの状態は `scene-brg-preparation-status` で読み取り専用に確認し、検証Sceneは `open-scene-single:<path>`／`open-scene-additive:<path>` で開く（Singleは未保存Sceneがあれば中止）。Manager操作の受入はOS入力で行い、状態コマンドの結果と対応付ける。準備完了はBRGの描画受理を示さないため、ConsoleのBatchDrawCommand拒否とGPU画像を別に確認する。 |
| Scene BRGのObject MotionVectors | `open-scene-single:Assets/Developer/Verification/Core/Fixtures/Shaders/StandardModules/01_BakedLit.unity`、`enter-playmode`、`capture-brg-motion-vectors`、`exit-playmode`。Play中に、Scene BRGと標準URPの対照を、`RenderingRegression_ForwardRenderer` の無効化したCameraで1フレームずつ描く。物体をCameraの横方向へ動かして、URPのMotionVectorsを複製・同期で読み戻す。合格条件は、対照が期待値の±20%に入ること、BRGが所有されたうえで期待値の±20%に入ること、止まって5フレーム後のBRGが0であること。LegacyのRadialは、Play中の二次Cameraに写らないため参考値として記録する（`CurrentWork.md` の RENDER-BRG-MV-001）。検証中は対象以外のRendererを無効にし、対照と対象をLayer 29／30へ移す。Sceneは保存しない。結果は `TestResults/BrgMotionVectors/<時刻>/report.json` と速度画像。 |
| Play中の標準／対数切替（RadialCameraToggle） | `run-editmode-tests:Omni.Editor.Manager.Tests.RadialCameraToggleTests`（対象解決・enabledの書換え・通知の回数）。画面上のボタンとF8は、対数Sceneを開いて `enter-playmode`、`play-attach-radial-camera-toggle`（Play中だけ付与し、Play終了でSceneへ残らない）の後にOS入力で操作し、`radial-camera-toggle-state` で `radialEnabled`、Panelが受けたPointer操作（`pointerLog`）、ボタン中心で各Panelが拾う要素を確認する。外部入力のクリックがボタンへ届かない回があった（原因は未確定）ため、成否は `radialEnabled` だけでなく `pointerLog` の `down->omni-radial-camera-toggle click` で判定し、届かない場合はカーソルを一度別の位置へ動かしてから押し直す。入力が Game View などの EditorWindow へ届いたかは、汎用の入力到達ログ（「入力の到達ログ（pointer-log）」）でも確かめられる。描画差分はカメラに物体が写るScene（例: `DotsRadialResearchBase`）で撮影して比べる。 |
| Galaxy相互作用 | `run-galaxy-interaction-regression-tests`（Scene View の操作テスト。Galaxy 本体は2026-10-13に削除済みで、Scene は不要） |
| Logical 数学（Scalar／Position3／Vector3／Quaternion）の丸め・範囲外・変換を、BigInteger の厳密オラクルと突き合わせる（Unity Editor を使わないオフライン検証） | `powershell -NoProfile -ExecutionPolicy Bypass -File Tools/LogicalMathCheck/Run.ps1`。守備範囲、期待値の作り方、失敗検出力の実演は次の「Logical 数学の高精度オラクル」を参照する |

SolarSystem の Player は地表 `.otp` を外部配信し、Player本体へ同梱しません。共有projectの `StreamingAssets` はUnityが一括コピーするため、ビルド後に `BuildReport.packedAssets` の埋込みが無いことと全入力packのlooseコピーのhash一致を確認し、所有する出力内のコピーだけを除きます。元Assetsを移動・削除せず、除外前のパス・サイズ・SHA-256は `external-packs-excluded.csv` に永続化します。未知・不足・重複・hash不一致・再解析pathは失敗とし、出力 `.otp` ゼロのガードも維持します。Windowsの外部地表packを別途配置する際はこの配布除外の後に行います。 WebGPUビルド後はAPIの復元に加え、保存されたProjectSettingsのWebGL対象5値だけを復元します。既知の一時値と元値以外は拒否し、他の設定変更は保持します。

描画統合回帰の Case、Scene、結果状態と保証境界は [RenderingRegression.md](RenderingRegression.md) を参照します。`Unsupported` と `NotRun` は Passed に集約しません。

コマンド追加・削除時はこの表を更新する前に、実際のValidateScriptと自動化テストを照合します。

### Logical 数学の高精度オラクル

`Tools/LogicalMathCheck/Run.ps1` は、`Assets/Omni/Core/Runtime/Logical/` の実ソース16本を Unity の設定に触れずに別プロジェクト（`Library/FixedMathCheck`）へまとめてコンパイルし、`System.Numerics.BigInteger` の厳密な整数・有理数と突き合わせる。Unity Editor は使わない（Unity 同梱の `UnityEngine.CoreModule`／`MathematicsModule` と `dotnet` だけ）。`Tools/` は追跡しないローカル専用の導線である。ビルド込みで約10秒、固定シード `0x4f4d4e49` で再現できる。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File Tools/LogicalMathCheck/Run.ps1 [-Suite All|Oracle] [-Seed <整数>] [-SourceRoot <Logicalソースの複製>] [-WorkDir <出力先>]
```

- `All`（既定）は従来の Scalar 検査（定数、除算、平方根、補間、10進文字列、core演算のallocation=0）の後に、続けてオラクルを実行する。片方が失敗しても両方の結果を出す。`Oracle` はオラクルだけ。
- 失敗時は入力・期待・実際を表示し、終了コードが 0 でなくなる。成功経路で実際に比較した件数が少なすぎる演算（空振り）も失敗にする。
- 結果の読み方: `PASS`／`FAIL` の最終行、suite 別の `cases`／`failures`、誤差上限に対する実測の最大比（`observed max ...`）、許容された既知の限界の件数（下記）。

**守備範囲**

| 領域 | 対象（公開されていて実在する演算だけ） | 期待値 |
| --- | --- | --- |
| Scalar | 加減、符号反転、乗算、除算、逆数、平方根、2冪倍、線形補間、逆平方根 | 加減と符号反転は丸めなし。乗除・平方根は厳密値の最近接偶数。範囲外は飽和も回り込みもせず失敗 |
| 変換 | `Scalar` と `RotationScalar` の float／double との相互変換、`Position3`／`Quaternion` の float3／float4 境界、float・double 往復 | 厳密な有理値の最近接偶数。有限範囲外と非有限値は失敗 |
| Position3／Vector3 | `Position3` の加算・差・float3 往復、`Vector3` の加減、符号反転、スカラー倍、補間、内積、外積、長さの2乗、長さ、正規化、巨大座標の差の距離 | 内積・外積・長さの2乗は厳密和を一度だけ丸める。長さ・正規化は厳密値との差が導出した上限以内 |
| Quaternion | Hamilton 積、共役、正規化、ベクトル回転、nlerp、float4 往復 | 積は4項の厳密和を一度だけ丸める。正規化は二乗和の丸めと成分の丸めを段階ごとに厳密に、かつ厳密な単位化との差が上限以内。回転は厳密な回転との差が上限以内。nlerp は `t` が 0・1 なら非単位でも端点をそのまま返し、それ以外は成分ごとの補間（`from + RNE((to-from)*t)`）の後に正規化。内積の範囲外、`MinValue` 成分の符号反転、差の範囲外は失敗する（XML の失敗条件）。非単位の極端な入力も含める |
| 係数先行丸め・往復 | 整数比（5/6 など）の積商と係数先行の差（UB-032 型。9量子×5/6 は積商で8、係数先行で7）、サイズ往復 `d*k/k`（UB-033 型。誤差は `0.5/k+0.5` ulp 以内、`k` が1以上の2冪なら無損失）、float 経由の往復が24桁へ丸まること | 厳密な整数演算 |
| 境界 | 0、±1量子、±1、±1/2、最大・最小とその隣、`MinValue + MaxValue` のような端点の和・差（UB-031 型）、`int.MinValue` などの指数、2冪倍の正の端（指数 189〜191 と ±1・±2量子。`-2量子 * 2^190` はちょうど `MinValue` で成功しなければならない） | 上記の規則 |

誤差上限は検査コードに導出式を書いてある。単位の ulp は Scalar の1量子（2^-96 m）。

- 長さ: 縮小成分・二乗和・平方根・再乗算の丸めから `1.75*s+0.5` ulp。ここで `s` は最大絶対成分の値（メートル。raw の整数値ではない）で、検査は余裕を持たせて `2*s+0.75` を許す。
- 正規化（`Vector3`／`Position3`）: 単位ベクトルの各成分で4 ulp。
- 回転: `Quaternion.TryRotate` の XML の契約どおり、各成分で `1+0.5*(|w|+|qa|+|qb|)` ulp。丸めは t、q.w*t、cross(q.xyz, t) の3か所（0.5 ulp ずつ）で、t の丸めが後の2つへ伝わる。余裕は足さない（q の double 変換の相対 1e-9 だけ）。単位 Quaternion では最大でも約1.87 ulp、成分が ±2 に近い非単位 Quaternion では 4 ulp に近づく。実装が範囲外で失敗してよい（厳密値が端の近くにある）幅も、同じ導出を入力の大きさから計算する（t は 0.5、w*t は `0.5*|w|+0.5`、cross は `0.5*(|qa|+|qb|)+0.5`、部分和は w*t と同じ、結果は上の上限。一律の 2 ulp ではない）。成分が ±2 に近い非単位の入力で結果が端から 2 ulp より内側にあるのに失敗する入力を、厳密な整数演算で作って含める。
- 逆平方根: `4*max(1, 1/sqrt(S)) + 0.5*sqrt(S)` ulp（S が小さいほど前者、大きいほど後者が効く）。S は 2 量子から最大値までを測る。
- Quaternion 正規化: 二乗和を一度だけ丸め（段階1）、二乗和の丸めの伝播、逆平方根の誤差上限、成分の丸めから導く（段階2、二乗和 `S` が 0.25〜4 の範囲）。成分 `q_i` の誤差は `|q_i|*(0.25*S^-1.5 + 4*max(1, 1/sqrt(S)) + 0.5*sqrt(S))` ulp に成分の丸め 0.5 回転 ulp（2^-127）を足した値以内（`Quaternion.TryNormalize` の XML と同じ式。検査は最終丸めに 1 回転 ulp を許す）。単位 Quaternion と、単位 Quaternion 同士の nlerp が正規化する値（二乗和 0.5〜1）では約 4.75 ulp。nlerp は補間した値に同じ上限を当てはめる。

実測の最大値は実行ごとに表示される。

**許容される既知の限界**: 厳密値が表現できるのに実装が失敗する条件は、オラクルが理由つきで許容し、件数と1例を毎回表示する（隠さない）。形は「失敗してよい。成功するなら厳密に正しい」で、条件を満たす入力で製品が将来成功するようになっても FAIL にならない（成功した結果は厳密性で判定する）。理由の文字列は `OracleSuites.cs` に固定されており、新しい種類の失敗は許容されず FAIL になる。現在の理由は次のとおりで、いずれも各 API の XML コメントに失敗条件として書いてある。

- `Scalar.TryLerp`／`Vector3.TryLerp`: `t` が0でも1でもなく端点が異なり、（成分の）`to-from` が範囲を超える場合。補間結果は端点の間にあり表現できるが、先に差を取る順序のため失敗する。
- `Scalar.TryScaleByPowerOfTwo`: `int.MinValue` 指数（呼び出し元が渡さない契約。成功するなら 0）と、`-1量子 * 2^191`（結果がちょうど `MinValue`）。
- `Scalar.TryReciprocalSqrt`: S がちょうど1量子の場合（初期値の二乗が範囲を超える）。
- `Vector3.TryNormalize`: 成分が `MinValue` の場合（絶対値が表現できない。成功するなら 4 ulp 以内）。
- `Quaternion.TryMultiply`: 成分が ±2 に近い極端な非単位入力で、256ビット累算器の途中和が 2^255（8.0）に達する場合。
- `Quaternion.TryNormalize`: 二乗和が 8.0 以上、二乗和が 2^-97 以下（半量子以下で 0 に丸まる）、二乗和が丸めてちょうど1量子の場合。成功するなら、成分が厳密な `q/|q|` から 2^-94 以内。
- `Quaternion.TryRotate`: 中間値（`t = 2*cross(q.xyz, v)`、`q.w*t`、`cross(q.xyz, t)`、部分和 `v + q.w*t`）または結果のどれかが Scalar の範囲の外にある、または端から上記の導出した幅以内にある場合（丸めの差が範囲を越えさせる）。どの中間値かを特定でき、理由が中間値ごとに分かれる。結果そのものが端の近くにある失敗は、理由を分けず正当な失敗として扱う。特定できない失敗は FAIL。
- `Quaternion.TryNlerp`: 失敗してよいのは XML に書いた条件だけで、`t` が範囲外、内積の4項の和が -2 以上 2 未満を超える、内積が負で `to` の成分が `MinValue`、符号反転後の `to` と `from` の成分の差が範囲外、補間した値が `Quaternion.TryNormalize` の失敗条件に当たる場合。単位 Quaternion 同士の補間は正規化を含めて失敗しない。条件を満たさない失敗は FAIL、条件を満たすのに成功すれば FAIL（モデルと一致させる）。

**契約の検査（`LogicalAssert`）**: 呼び出し元が守る契約（例: `TryScaleByPowerOfTwo` に `int.MinValue` を渡さない）は、`Omni.Logical.LogicalAssert.IsTrue`（`[Conditional("UNITY_ASSERTIONS")]`）で検査する。`UNITY_ASSERTIONS` が定義された構成（Editor と Development Build）では、違反を `UnityEngine.Debug.LogAssertion` のアサーションログ（`LogType.Assert`）で知らせるだけで、例外は投げず、戻り値と制御フローは検査の無い構成と同じに保つ。リリースでは C# の `ConditionalAttribute` の規則によりコンパイラが呼び出し式ごと（引数の評価を含めて）除去するので、実行時の費用がない。`UnityEngine.Debug` を呼ぶのは `UNITY_5_3_OR_NEWER` の分岐だけで、Unity の外でコンパイルしたときは `System.Diagnostics.Trace` へ書く分岐になる（どちらも例外を投げない）。ただし `Trace.WriteLine` は `Conditional("TRACE")` なので、Unity の外で `UNITY_ASSERTIONS` を定義しても `TRACE` が未定義なら何も出力されない（`Run.ps1` は `DefineConstants` を `TRACE` に固定している）。オラクルは意図的にシンボル（`UNITY_ASSERTIONS`、`UNITY_5_3_OR_NEWER`）を定義せずにコンパイルする（`Run.ps1` が `DefineConstants` を固定する）ので、リリースと同じ戻り値を検査する。この前提（呼び出しが除去されていること）は、オラクルの `LogicalAssert` suite が、コンパイル済みの全メソッド本体の IL に `LogicalAssert.IsTrue` への `call`／`callvirt` が無いことを毎回測って確かめる（走査が呼び出しを見つけられることは、実際に呼ばれている `Scalar.TryMultiply` で確かめる。`Conditional` を外す変異で FAIL になる）。Editor でのログと戻り値は `Omni.Logical.ScalarTests.TryScaleByPowerOfTwo_IntMinValueExponentKeepsTheResultAndAssertsOnlyWhereAssertionsAreEnabled`（EditMode）が確かめる。

**既知の挙動（病的な入力でだけ assert ログが出る）**: `RadialSettings.TryCreatePositiveFromLog2` と `LinearReferenceMeshRenderer.TryCreatePositiveFromLog2` は、floor した指数が `int.MinValue` まで通る範囲検査のあとで `TryScaleByPowerOfTwo` を呼ぶため、log2 値がちょうど -2^31 のときだけ Editor／Development Build で契約違反のアサーションログが出うる。戻り値は検査の有無で変わらず（仮数が 0 でないので false）、この呼び出し元の挙動は変えていない。

**対象外**: `Transform`、`TransformHierarchy`、`AffineMath`、`Matrix3x3`、`NearClipMath`、`ScaleSweep`、`Decimal`／`ScalarExpression` の網羅（従来の代表値のみ）、slerp とオイラー角、GPU・Radial・描画・Picking・入力経路、性能。オフラインの算術だけの証拠であり、Unity のコンパイルや描画の代用にはならない。

**失敗検出力の実演**: `Tools/LogicalMathCheck/Run-Mutations.ps1 -MutationRoot <作業フォルダ>` は、Logical の実ソースを複製し、複製の1箇所だけを壊す（192 ビット累算器の最近接偶数の同点規則、256 ビット累算器の切り捨て、加算の飽和、float／double 変換の同点規則、積の範囲外の黙殺、回転式の係数、2冪の正の端、`LogicalAssert` の `Conditional` の除去の8種）。未変更の複製が PASS で、壊した8種がすべて FAIL になることを確かめる。製品のソースは書き換えず、前後の SHA256 で確認する。`-SourceRoot` で別の複製を検査することもできる。所要は約1分。

### Functions検証Sceneの共通操作と一覧

`Assets/Developer/Verification/Core/Fixtures/` の検証 Scene は単独で開けます。入口は `Fixtures/FunctionsVerification.unity` です。一覧はFixtures を走査して作り（`build-functions-verification-list`）、Scene ViewのOverlayとInspectorからは各Sceneを開き、PlayではSceneをSingleで読み込みます。Sceneを追加・削除したら一覧を作り直します。一覧とフォルダの一致は `FunctionsVerificationLauncherBuilderTests` が検査します。

各Sceneの主Camera（自由飛行つきのCamera）には `OmniVerificationSceneControls` がちょうど1つあります。

- **Radial／標準の切替**: Edit ModeではScene Viewの「Omni Verification」OverlayとInspectorのボタン、Play中は画面左上のパネルから行います。RadialCameraの`enabled`だけを切り替えます（Edit ModeではUndo可能で、Sceneはdirtyになります）。有効にしたとき、Scene Viewが基準のRadialCameraを持っていなければそのCameraを選びます。RadialCameraの無いScene（`EarthToMoonStandardComparison`）は標準描画だけです。
- **Motion**: `OmniVerificationMotion` の対象をPlay中だけ左右へ往復させます。既定は停止で、停止すると開始位置へ戻します。Edit ModeではSceneを動かしません。対象を持つのはShader Module（元Shader／Omniの組）だけで、ほかのSceneは「none」です。
- **Motion Vectors**: URPのRendering Debuggerの `DebugFullScreenMode.MotionVector` を画面全体に出します。URPはこの表示だけではMotionVectorsを作らないため、表示中はそのCameraにMotion入力を要求する空のPassを積みます。Rendering DebuggerはEditorと開発ビルドにだけあります。
- **一覧へ戻る**: 一覧から開いたときだけ表示します。

Scene固有の操作（Bake／Captureなど）は、メニューではなく対象SceneのOverlayとInspectorに出します。Editorのstaticメソッドに `OmniVerificationSceneAction(scenePath, label)` を付けると登録され、`/` で終わるpathはそのフォルダ直下の全Sceneが対象です。`Tools/Omni/` 配下のメニューは検証・開発用途を含めて登録しません（`OmniEditorPolicyTests`）。全Lighting Sceneの一括Bakeなど開発操作は `Window > Omni Development > Menu Inventory` から選びます。Core・デモ（`Assets/Omni`）にある `Window/Omni Development/` の項目は、`#if OMNI_DEVELOPMENT` の中で登録します（2026-10-09 ユーザー判断: メニュー項目だけを開発プロジェクト限定にし、コードと生成器・自動化コマンドは配布に残す）。`OMNI_DEVELOPMENT` は開発プロジェクトの ProjectSettings（Scripting Define Symbols の `Standalone` と `WebGL`）だけが定義し、配布のパッケージ・デモのプロジェクトは定義しないので、利用者のメニューには出ません。Editor のコードは有効なビルドターゲットの定義でコンパイルされるため、ビルドする全プラットフォームに定義が要ります（無いターゲットへ切り替えるとメニューが消えます）。`[MenuItem(path, true)]` の有効判定が false を返すと項目は灰色になるだけで隠せないので、`#if` で属性ごと外します（アセンブリの versionDefines はパッケージ名とUnityの版しか見られず、ファイルの有無では定義できません）。メニューの関数が呼ぶ生成器と、`OmniOpenEditorAutomation` のコマンドはメニューを経由しないので、配布でも開発構成でも変わりません。囲み方は、`Packaging/validate_packages.py`（配布物の C#）、`Packaging/tests`（`Assets/Omni` の元ソース）、`Packaging/unity-validation`（導入したプロジェクトに `Window/Omni Development/` が登録されていないこと）、開発プロジェクトでは `OmniDevelopmentMenuTests`（定義の有無とメニューの登録）が検査します。

共通操作の配線は、各生成器（Decal、Depth、Lighting、Rendering Regression、Standard URP Module）が主Cameraを作るときに行います。既存Sceneへは `install-verification-scene-controls`（メニュー 開発プロジェクトの `Menu Inventory` では「検証シーンに操作用カメラを設定」。コマンドはメニューに依存しません）が明示カタログの主Cameraへ冪等に追加します。回帰は `run-functions-verification-tests` で確認します。

### 床UVの実旧式との比較

`Decal Octave Demo` ウィンドウ下段の「床 UV デモを開く」は、投影比較とは別の `Assets/Developer/Verification/Integration/Fixtures/RenderingCoverage/FloorUvDemo.unity`（開発環境だけ）を開きます。「現在の床 UV 補正」と「実旧式の床 UV 補間」を選び、`0.01 → 1 → 0.01` を比較します。投影ProjectorはOFF、対数形状・深度はONのままです。同じ橙／青16×16 checkerと粗い2三角形の平面で、実旧式のUV補間誤差を見やすくします。Terminal元meshや旧Projector復元の完全再現ではありません。

配布用の `Examples/Texture_FloorUvAtHighViewScale.unity` は同じ2三角形と市松模様を使い、対数の View Scale M=100 で現行の床 UV を標準・CPU と比べます。旧式との倍率往復は開発用シーンで確認します。

床だけを既存のBRG除外指定でNative/Legacyへ固定し、全体backendは変更しません。現在式／旧式の材質とquadは永続assetなので、式とStepの変更はUndoでき、そのままScene保存・再読込みできます。窓を閉じても設定は戻りません。Play中、Projector有効、未知の材質/Shader/meshなど前提外の状態では切替を拒否します。

初回生成・再生成は、別Sceneを開いた状態で下段の明示生成ボタン、または `build-floor-uv-demo-scene` を使います。開いているFloorUvDemo、未命名Scene、未保存の元DecalOctaveDemo・生成assetがあれば停止します。元Sceneをリロードせず、active Scene・dirty・Lightmap配列とmodeを保持します。再生成は専用出力を更新しGUIDを維持します。途中失敗時は既存の専用Scene本文を復旧しますが、全生成assetをまとめたトランザクションではありません。

検証専用Shaderは現在の共通Litを複製し、UV/Lightmap UVの頂点側乗算とfragment側除算だけを逆適用します。元Shaderと製品HLSLは変更せず、指定アンカーの欠損・重複は失敗とします。出力のsource SHA/GUIDと旧版根拠は専用 `provenance.json` に記録します。`run-legacy-floor-uv-demo-tests` は生成契約、保存コピーの再読込み、一時診断床と永続デモそれぞれの新旧6撮影を検査します。初回の実床色と深度から固定した領域を維持し、深度欠落0・同Stepの新旧深度一致・両式の往復復帰を要求します。結果は `TestResults/DecalLegacyFloorUv/<RunId>/historical-uv.json` です。

### Decal 系3シーンの対応

名前が似ているので取り違えないでください。3つとも同じ生成器（`DecalVerificationSceneBuilder`）が作り、Camera・Receiver・Projector の名前は共通ですが、Hierarchy のルート名が違います。

| Scene | 場所 | ルート名 | 目的 | 配布 |
|---|---|---|---|---|
| `Decal.unity` | `Assets/Developer/Verification/Core/Fixtures/RenderingCoverage/` | `Decal Fixture` | 自動検証の固定fixture。cyan／magenta 64×64 の投影checker（`run-decal-*` が使う） | 配布する |
| `DecalOctaveDemo.unity` | `Assets/Developer/Verification/Integration/Fixtures/RenderingCoverage/` | `Decal Octave Demo` | 目視デモ。Terminal と同じ Decal Graph の橙／青 16×16。`Decal Octave Demo` ウィンドウが操作する | 開発環境だけ |
| `FloorUvDemo.unity` | `Assets/Developer/Verification/Integration/Fixtures/RenderingCoverage/` | `Floor UV Demo` | 床UV補間の新旧比較。`DecalOctaveDemo` の複製で、床と材質だけが違う（Projector は OFF） | 開発環境だけ |

`Decal.unity` と `DecalOctaveDemo.unity` は、1つに統合しません。テストが別アセット・別GUIDを要求し（固定fixtureへ目視デモの材質を入れない）、Terminal の Decal Graph は配布物に入れられないためです。

配布用の `Examples/Decal_CheckerFootprint.unity` は、URP 標準 Decal Graph で床に橙／青の市松模様を投影します。CPU 列も床との交点を投影体のローカル座標に変換し、投影範囲と市松模様を描きます。CPU が比較するのはこのサンプルのベースカラー投影です。比較シーンの追加ロード時と解除時は、シーンのカリングマスクを変更した後で登録済みの投影体キャッシュを更新します。URP 17.6 では Renderer を切り替えた後の比較描画前に登録先を照合し、登録が失われた比較対象の投影体を登録し直します。Terminal 固有 Graph と View Scale の往復は開発用の `DecalOctaveDemo.unity` と既存の回帰テストで確認します。

表示が欠けるときは、[デカールの表示不具合の履歴](CurrentWork.md#デカールの表示不具合の履歴) にある条件別の確認順を参照してください。

### DecalのView Scale比較

デカールが表示されないときは、[デカール表示欠落の調査記録](VerificationArtifacts/DecalHypotheses.md)を確認します。欠落1回につき、判定できる仮説を最大4つまで1つずつ試します。毎回の結果を記録し、解決できた時点か上限に達した時点で、欠落に依存しない作業へ進みます。

描画順で見え方が変わる場合は、同じ最終条件に戻して画像を比較します。Decal の床・投影の分離、近傍パッチの材質、BRG の再バインド、CPU のプローブ補間点の試験と測定値は[描画状態の所有者と順序回帰](refactoring-designs/20261118-near-patch-material-ownership.md)にあります。

目視確認は `Window > Omni Development > Menu Inventory` の「デカールの距離差デモを開く」 を開きます。「目視デモを開く（DecalOctaveDemo、Terminal 橙／青）」で `Assets/Developer/Verification/Integration/Fixtures/RenderingCoverage/DecalOctaveDemo.unity`（開発環境だけ）を開き、Terminal本体と同じ元Decal Graphを通常変換した橙／青16×16 checkerを表示します。床は赤／緑で、投影範囲には位置比較用の固定枠があります。View Scale M `1 / 10 / 100`（旧 S = 1 / 0.1 / 0.01 と同じ曲がり始め）と投影材質を切り替えます。対数対応OFFは未変換の元Graphによる負例で、旧不具合の完全再現とは異なり、投影領域の変化や消失も起こり得ます。Scene参照だけをUndo付きで変更し、材質assetは変更しません。ウィンドウを閉じてもDemo Sceneの設定は自動復元しません。目視デモを保存しても、自動受入用の `Fixtures/RenderingCoverage/Decal.unity` の固定64×64 fixtureは変わりません。

`build-decal-verification` は配布する `Assets/Developer/Verification/Core/Fixtures/RenderingCoverage/Decal.unity` の固定fixtureと、開発環境の `DecalOctaveDemo.unity`（ルート名 `Decal Octave Demo`）の目視デモを生成します。不透明なcyan／magentaの64×64投影checker、赤／緑の64×64床checker、Terminal Graph用の橙／青16×16 checkerは別資産です。デモが未生成の場合はウィンドウの初回Openでもこの生成を行います。通常のUI切替と異なり、生成操作は両検証Scene・生成材質を更新します。元Sceneを加算生成後に復元し、LightmapSettingsの配列・modeと既存GUIDを保持します。生成対象Sceneが既に開いている場合は保存済みEdit Modeを要求し、他の未保存Sceneはリロードしません。URP Litの床へURP DecalProjectorを投影するfixtureで、VFX Decalとは別の検証です。

`run-decal-verification-tests` は設定済みのDBuffer経路をForward／Forward+、Legacy／BRG、原点／Terminalと同じroot平行移動 `(74, 364, -2419)` で描画します。床checkerと投影checkerを別々に測り、RadialのView Scale M `1 / 10 / 100` の色分類と位置を比較します。M が大きい領域は `Checker_RemainsDrawnWhenViewScaleIsLarge`（M = 2^10 / 2^30 / 2^60 / 2^70、Forward+、原点／Terminal、Legacy／BRG）が、投影checkerが M=1 と同じ位置に描かれ続けることを、床だけの対照（Projector無効）つきで測ります（輝度は床の変化と比べます。床だけでも M が大きいほど輝度が下がるため）。Scene View の客観（視点 E が写像中心 C から離れた比較表示）は、Omni.Manager.Tests の `DecalComparisonSceneViewTests.ObserverEye_KeepsDecalOnItsFootprint`（`run-editmode-tests:<完全修飾名>`）が、E を C から 0 / 1 / 3 / 8 m ずらし（M = 2^7、M = 1）、足跡の境界を C# 側の写像で画素へ写した予測多角形の内側を投影checkerが埋め、外へはみ出さないことを測ります（E = C は予測自体の自己検証）。Legacyの投影checkerにはStandard比較も含みます。GPU ID maskに加えて両色が十分に描かれたことを確認し、結果を `TestResults/DecalSurfaceOctave/<RunId>/` と `TestResults/DecalOctave/<RunId>/` に保存します。

`run-decal-demo-tests` はデモ生成時のLightmap/未保存Scene/GUID保持、Terminal checker資産、Terminal位置・Forward+・BRGの7フレーム比較を絞って実行します。設定変更後にEditor更新を1回跨ぎ、変換済み `.01→1→.01`、未変換の同往復、変換済みへ復帰を撮影し、独立ID描画は全本描画の保存後に行います。自然Game ViewのRT読取りとは異なり、各フレームのSingleCameraRequestです。未変換側が消える場合は、床の実深度・下地checkerの存在・対応版へ戻した一致を確認した上で「投影欠落」と記録します。「旧バグの滑り再現」や「背景画像の一致」と同一視しません。結果は `TestResults/DecalTerminalGraphChecker/<RunId>/result.json` です。

一部だけ見える未変換の投影が尺度変更で消える場合は、同じ尺度で Projector を無効にした対照を追加撮影します。床の実深度、床チェッカーの一致、元の尺度に戻したときの投影位置と色の一致が揃えば、可逆な投影欠落として記録します。

加算生成を行う前に、開いている未命名Sceneは一度保存してください。未命名Sceneがある場合は生成資産を更新する前に理由付きで停止します。既存の保存先がある別Sceneの未保存変更は、生成時に保存・破棄しません。投影欠落の色評価では最初の画像からcheckerの評価領域を固定し、固定枠は色の分母に含めません。実深度の存在確認は独立IDの内部全体で維持します。

Terminal本体は専用Sceneの合格だけで受け入れません。保存済み `TerminalScene.unity` を同一Game Camera／BRGで開き、`capture-terminal-decal-octave-isolation` で `0.01 → 1 → 0.01` を撮影します。Projectorを全て一時的に無効化して床との差を分離し、Projector有効時の下半画面への寄与が不足するとコマンドは失敗します。出力は `TestResults/TerminalDecalOctave/<RunId>/` です。Scene View、Player、Screen Space Decal、VFX Decalの受入へは一般化しません。

`capture-terminal-decal-decomposition` は最初にopaque床候補を列挙し、各候補単体と全sceneの実カメラ深度が下41%で一致する面積から前景床を選びます。一致面積10000画素以上かつ一意な最大候補を要求し、32候補を超える場合や曖昧な場合は未検証として停止します。元の材質・ライト・後処理と実MainCameraを保ち、カメラのレイヤーフィルターとProjectorの一時的な有効状態で床のみ、床＋Mesh Decal Ring、床＋床への寄与が確認できたProjector 1個を分離します。Renderer.enabledとBRGの登録数を維持し、対象外RendererのGameObjectを一時的な未使用レイヤーへ移します。非表示物体の影は残り得るため、物体自体を無効化した照明条件と同一とは扱いません。各段階で `0.01 → 1 → 0.01` を撮影し、床だけの実カメラ深度から固定した画素範囲、描画存在、Camera別のカリング状態、BRG世代を確認します。結果は `TestResults/TerminalForegroundDecomposition/<RunId>/decomposition.json` と各PNG／EXRです。RGB差は模様の変化を調べる入口であり、UV滑りや最終受入の証明ではありません。切替後は元のレイヤー／camera mask／Projector／Stepへ戻します。

`capture-terminal-natural-gameview` は既存のGame Viewをそのまま使い、実MainCameraの新しいRadial packet（Camera Component Entity ID、frame revision、Step）と描画context完了を照合した後、通常描画のRTを保存します。カメラ姿勢、Logical位置、画角、BRG世代、材質を変えず `.01 → 1 → .01` を撮影し、元Stepとdirty状態を復元確認します。結果は `TestResults/TerminalNaturalGameView/<RunId>/capture-report.json` とPNGです。RTが一意でない場合や30秒以内に対応フレームを得られない場合は失敗とし、撮影成立を画像の模様不変性の合格とは扱いません。

部品別診断の追加対照では、既存3段階の後に全Projectorを無効にし、同じBRG世代のまま `Light.shadows = None` と元の影設定でそれぞれ `.01 → 1 → .01` を比較します。変更する照明入力はリアルタイム影設定だけで、baked shadowは除去しません。影設定とLightのdirty状態を例外時も復元・照合します。影を無効にして差が消えても製品の修正完了とは扱わず、UVと影の原因を分ける対照に限定します。

`capture-terminal-natural-shadow-control` は同じ影の対照を、元のTerminal全体を表示した自然Game Viewで行います。元設定・影なし・元設定へ復元の順にそれぞれ `.01 → 1 → .01` を撮影します。Light.shadows以外のLight設定は変更せず、各フレームのLight状態と同じBRG世代を検査し、例外時も元値・serialized設定・dirtyを照合します。通常撮影同様に `TestResults/TerminalNaturalGameView` へ記録し、実際に床が描かれたかは画像を独立に確認します。即時RenderRequestの成功や背景一致をこの自然描画の合格根拠にしません。

`Tools/Invoke-OmniDecalGate.ps1 -Command <command>` は対象Gateの応答、実装のSHA-256、今回の結果XMLを `TestResults/DecalAcceptance/<RunId>/` に保存します。テストGateは現在の要求より古いXMLを拒否し、追加されたDecalテストの完全修飾名と成功件数も確認します。captureコマンドの終了成功は撮影完了を意味し、模様の不変性が合格したことを意味しません。

床入力の回帰にはNormal、Alpha、static Lightmapも含めます。対象床以外を無効化した入力fixtureでは、実カメラの不透明床Depthから固定maskを作り、最初の赤／緑checkerが実描画されていることも必須とします。AlphaはForward・DepthNormals・DepthOnlyの穴の一致を、LightmapはUV0と異なるUV1／STのcheckerを測ります。BRGのdynamic Lightmap供給とは別の検証です。反復する床入力8件だけは容量節約のためHDR・Depth・Normalsをメモリ上で測定し、PNG・JSON・数値結果を保存してEXRを省略します。各Runの`evidence-policy.txt`に明記し、他の詳細撮影は従来どおりEXRを保存します。Shader診断の`IsPassCompiled`は撮影外のkeyword状態に対する問い合わせであり、URPがPass内で使用した全variantの準備完了を直接証明しません。

通常Lit校正は各Stepでblack／white／gray／UV ramp／U shift／V shiftを撮影し、最後に保存済みCamera snapshotによる独立ID・深度の床maskを作ります。最低gain、全強信号領域のgray応答、既知UV shiftが成立しない場合は`diagnostic-not-passed`を維持します。Step間比較には共通maskと最初のStepで固定した有効maskの両方を使います。結果は`TestResults/TerminalLitFloorCalibration/<RunId>/calibration.json`。材質・Projector・Renderer・後処理・Step等は復元します。この校正だけから、Mesh Decal、Projector、実材質の最終合格を宣言してはいけません。

Editorを使えない間は、次のオフライン検証を利用できます。どちらもAssetsを変更せず、Unityへコマンドを送信しません。

- `Tools/Invoke-OmniDecalInjectorOfflineTests.ps1`: 実InjectorをUnityログだけのstubとともにコンパイルし、Graphのコピーに対してAlpha値・接続の保持、再注入の冪等性、未対応構造の拒否を確認します。結果は `TestResults/DecalInjectorOffline/<RunId>/result.json`。Shader import、AssetDatabaseの復旧、GUID参照、GPU描画はこの結果では保証しません。
- `python -B Tools/Measure-OmniDecalCaptures.py <保存済みTerminalDecalOctaveディレクトリ> --output <結果JSON>`: EXR/PNGの上下方向を確認し、法線で抽出した水平面の内部についてProjector有効／無効の差と往復差を集計します。入力画像のSHA-256も保存します。対応する入力は既存isolationコマンドの非圧縮float RGBA EXRとReinhardプレビューPNGです。物体IDによる床の確定やUV出力の検証を代替しません。

BRG所有Rendererを独立のID／DepthOnly passで測る場合、元RendererのMPBが本描画と同じとは限りません。撮影時のRadial frameとLogical poseから描画条件を再構成し、カメラ行列と深度規約も照合する必要があります。色の`half`出力とfloatのCamera Depthを比較する場合は、実際の量子化誤差を記録してから許容差を判断します。空maskや精度不一致を、単に閾値を緩めて合格にしません。

### VG・VirtualObjectのゲート

`run-virtual-object-tests`（`Omni.VirtualObject.Tests`。VO層の表現の契約）と `run-streaming-tests`（ストリーミングのランタイム `Omni.Streaming.Tests`、VG との接続 `Omni.Development.VirtualGeometry.Streaming.Tests`、Moon デモ `Omni.Moon.Tests`。仕様は `DevelopmentDocs/Plans/0.1.0/StreamingRuntime.md`。純 C# の中核と `.otp` 形式は、Unity 無しの `dotnet test` でも同じソースで通せる）、`run-virtual-geometry-tests`（`Omni.Development.VirtualGeometry.Tests` 全体。VO層、Cellの選択・座標、月の接触・平面の精度シーンの配置と画像測定）。ストリーミングの試験台は、シーンの作成が `-executeMethod Omni.StreamingInspector.Editor.StreamingInspectorSceneBuilder.BuildCommandLine`、台本の通し確認が `-executeMethod Omni.StreamingInspector.Editor.StreamingInspectorPlayCheck.RunCommandLine`(結果は `TestResults/Streaming/inspector/`。仕様は `DevelopmentDocs/Plans/0.1.0/StreamingRuntime.md` の「試験台」)。WebGPU 版は `Tools/Build-StreamingInspectorPlayer.ps1`(複製プロジェクトでビルドし pack を出力の隣へ置く)→ `Tools/Serve-MoonWeb.py Build/StreamingInspector <port>` → `Tools/Invoke-StreamingInspectorBrowser.mjs`(台本・自動巡回・再読み込み・背面タブ)/ `Tools/Invoke-StreamingInspectorUi.mjs`(実マウス入力の UI)。結果は `Logs/StreamingInspector/Web/`。精度シーンのPlay確認は `precision-check:moon` / `precision-check:plane` / `precision-check:vo`（VirtualObjectLadder。7つのステーションの距離掃引・準備待ち・Fail Closed・ヒステリシス・画角・VG床・Scriptの開始終了を判定）（結果は `TestResults/VirtualGeometry/PrecisionScenes/<名前>/result.txt` と撮影PNG。Play開始でドメインを再読み込みしない設定でも、再読み込みする設定でも動く）。`precision-check:moon-play` / `plane-play` / `vo-play` はPlayのまま残し、`precision-check:state` がHUDのボタンの画面位置を返すので、OS実入力の確認に使う。手順と結果は `Assets/Developer/Prototypes/VirtualGeometry/README.md`。

### 視差（POM相当）の測定

`Assets/Developer/Prototypes/ParallaxMeasure/`。地面すれすれ（目の高さ0.1〜2 m）で、視差オフセットを入れたときの地面の見え方の変化を、同じ視点・同じ地面で Off / Single / Pom を切り替えて測る。EarthToMoon の月面シェーダーには、この視差はない（2026-10-18に試作して外した。測定の対象は専用の地面で、月面そのものではない）。
`run-parallax-measure-tests`（`Omni.Development.ParallaxMeasure.Tests`。式のCPU検算、集計、GPUでの実描画、Sceneの構成）、`parallax-measure:sweep` / `parallax-measure:quick`（Edit Modeで同期実行。結果は `TestResults/ParallaxMeasure/<実行ID>/` の `report.txt`・`result.json`・画像）、`build-parallax-measure-scene`（Sceneの生成。開いているSceneは閉じない）。数値は「描かれていること（camera の絵の地面の色の画素）」を確かめてから出し、確かめられなければ比較は無効と表示する。手順と結果は `Assets/Developer/Prototypes/ParallaxMeasure/README.md`。

### 骨格付きの機械・アンドロイドのLogical座標での描画（Fab資産、ローカルのみ）

`LogicalSkinnedAnimationRenderTests`（`Omni.Manager.Tests`）。Sci-fi Mech（骨92本）とRobot 3（骨88本、Mannyのアニメを骨の名前で当てる）を、親は `Logical.Transform` だけ・FBXは素の子・Animatorは骨の親、という構成で Logical 座標 0・1e3・1e12・1e20 m に置き直し、実描画（Radial切替後のカメラ描画）で次を数えます。Fabの元データ（標準ライセンス）はgitに入れないので、`G:\Fab` から `Assets/Developer/LocalAssets/Fab/`（`.gitignore` 済み）へコピーしてください。資産が無ければ `Ignore` で、合格にはなりません。

- 安全域内（1e4 m 以内。実測は0と1e3）: 対象が描かれる（対象を消した絵との差）、歩きの姿勢で絵が変わる、Logicalを+1 m動かすと画面で動く、原点の絵との差が対象の画素数の2%以内。
- 安全域外（1e4 m超）: スキンメッシュは有限Proxyに未対応で、`RenderProxyRegistry` が「未対応」として隔離して描かない（`Unsupported=true`）のが現在の仕様です。壊れた絵を出さずに隔離されていることを確かめます。描かれるようになったら、このテストが失敗するので期待を更新します。対照のふつうのMeshRendererは、どの座標でも描かれて、原点の絵と一致します。
- 4つのメソッド（`Mech_Legacy`／`Mech_Brg`／`Android_Legacy`／`Android_Brg`）。`run-editmode-tests` のフィルターは引数付きの名前を受け付けないので、組み合わせごとにメソッドを分けています: `run-editmode-tests:Omni.Editor.Manager.Tests.LogicalSkinnedAnimationRenderTests.Mech_Brg`。1メソッドの実行は数分、Editorが重いと30分近くかかります。結果の画像と数値は `TestResults/LogicalSkinnedAnimation/<時刻>-<リグ>-<経路>/`。
- 見せる物の切替はカメラの Culling Mask（レイヤー）で行います。`forceRenderingOff` や `SetActive` の切替は Radial の登録（`RenderProxyRegistry`・BRG）と干渉して、対象が出なくなります。

### 外部編集とStandard URP Module

複数のC#、テスト、asmdefを外部から変更する場合は、`begin-external-edit-batch`が返したtokenを保持し、編集完了時に`end-external-edit-batch:<token>`を1回だけ実行します。通常の`refresh`はAssetDatabaseによる変更検出へ委譲し、強制コンパイルは`diagnostic-force-script-compilation`だけで明示します。応答の`assetRefreshes`、`compilationRequests`、`tundraCompletions`が1編集バッチにつき各1回を超えた場合は合格にしません。

開いている `.unity` を更新するときは Editor 内で変更・保存します。ディスク上のシーンを外部から更新する必要があるときは、先にロード状況と未保存の変更を確認し、対象を閉じてから編集します。編集バッチの終了時に開いたままのシーンが外部で変わっていると、Unity は再読み込みの確認を表示します。

Standard URP ShaderのModule Scene（`Fixtures/Shaders/StandardModules` の手書き Shader 17組と、`Fixtures/Shaders/Modules/90_UnsupportedShaderConversion.unity` の変換拒否1例）は `build-standard-urp-verification` で作り直し、各Sceneの主Cameraで撮影します。各Sceneは左からURP本来のShader、Radial恒等、Radial対数の3列で、3列は同じ色の材質を使います（見比べのため。明るさの差は描画の差として読みます）。Radial恒等は対数と同じOmni Materialに `RadialIdentityWarp` を付けた物（TerrainはTerrainに、Explicit PassのModuleは恒等の値のMaterialPropertyBlockで描く）です。URPの列はScene BRGから外し（`RadialSceneBatchRendererExclusion`。Scene BRGはMaterialのRadial版で描くため）、URPのRendererのまま描きます。ライト、影を受ける床、主Camera（RadialCamera、自由飛行、共通操作）と往復対象を持ちます。Sceneの説明と3列の見出し（URP／Radial identity／Radial log）は主Cameraの共通操作（`OmniVerificationSceneControls`）が持ち、Play中は画面上に、Edit ModeではGame ViewとScene Viewに出します（3D文字の資産は使いません）。撮影では床を隠し、Shaderを同期コンパイルにして（通常のRendererにしか効かない）、撮影の前にEditorを2回以上更新し、保留中のShaderコンパイルが無くなるまで待ちます（Scene BRGのdraw commandは、Shaderが使えるようになった直後はEditorが更新するまで描かれず、同じ更新の中で何度描いても変わらない。待たないと、BRGが引き受けるModule（Baked／Complex／Simple Lit、Lit、Unlit）のOmni列が0画素になる。待つのは `build-standard-urp-verification`（`OmniStandardUrpShaderVerificationBuilder.BuildRoutine`）、`CaptureModuleSceneRoutine`、変換保証表の更新器が使う採点（`ScoreModulesForGuaranteeRoutine`）。上限180秒を越えたら止める。更新を進めない同期の `Build()`、Overlayの `Capture Module`、`ScoreModulesForGuarantee`（呼び出し元の無い同期版）は待たないので、Domain Reloadやshaderの取り込みの直後は列が欠けることがある。`CurrentWork.md` SHADER-VERIFY-BRG-001）。Radial有効と標準の両方で3列の画素数と平均輝度を `TestResults/ShaderVerification/Modules.json` に記録します（列の境界は、3列の固定位置を撮影画像の縦横比（640x360）で投影した中点。撮影の前のCameraの縦横比はGame Viewの大きさで変わるので使わない）。背景は撮影中だけ中間の灰色にし、黒く描かれた物体と描かれていない物体を区別します。同じフレームで、Radial恒等に比べてRadial対数が欠ける／暗くなるModuleは `radialOmniMissing`／`radialOmniDark`（対数写像だけの影響）、URPに比べてRadial恒等が欠ける／暗くなるModuleは `radialIdentityMissing`／`radialIdentityDark`（生成Shaderの忠実度）としてコマンド結果に出します（合否判定は変えていません）。Builderは開始時のScene setupを成功・失敗の両方で復元し、開始前にdirty Sceneがある場合は実行しません。Build Settingsは書き換えません（正本は先頭の製品デモと、Terminalが実行時に読み込むTerminal・Cockpit・Oasis・Gardenの4 Scene）。先頭が有効な製品デモでなければ生成を始めずに止まります。Module Sceneは生成スタンプ（`ModuleGenerationStamp`）が現行なら作り直しません。材質や配置の生成規則を変えたらスタンプを上げます。

開いているModule Sceneの切り分けには次の開発用コマンドを使います（結果は文字列で返り、Sceneは保存しません）。`diagnose-module:<variant>` は名札と床を隠して3列の画素数と輝度を測ります（`baseline`／`albedo`／`no-shadow`／`standard`／`source-shader`／`four-layers`）。`floor`系は床を残し、Terrainを無効にした撮影との差で各列の「Terrain面の画素数」（床より明るくなった画素）を数え、描画直前（beginCameraRendering）のTerrainごとのShaderとMPBの値も出します（`floor`／`floor-no-priming`／`floor-game-size`／`floor-hdr`／`floor-size:<幅>x<高さ>`／`floor-offset:<dy>`／`floor-diag:<診断Mask>`／`floor-swap`。画像は `TestResults/ModuleDiagnostics/`）。実画面のGame Viewを撮る前には `repaint-all-views` で描き直しを要求します。`diagnose-shadow:<radial|standard>[-swap]` は床の影と物体の重心を3列で比べ、`-swap` で両端（URPとRadial対数）の材質を入れ替えて差が材質と位置のどちらに付くかを区別します（Scene BRGは材質の写しで描くので、入れ替えは `scene-brg-legacy` にしてから行います）。`diagnose-assertions:<none|radial-off|名前の一部>` はPlay中に指定物を無効にして、`Logs/Editor.log` に出る `IsFinite(distance` のアサーションを120フレーム数えます（Unityのネイティブアサーションは `Application.logMessageReceived` に届きません）。

### Radialの生成物と保存状態の確認

保存するSceneは元の資産だけを参照します（`RadialGenerator.md`）。次の開発用コマンドで確かめます（Sceneは保存しません）。

- `report-scene-references`: ロード済みSceneの切れた参照（Missing）、生成物（`Assets/Radial`）への参照、Omni Shaderの材質参照を数えます。Scene名の後ろの `*` は未保存、`{…}` は少数のRootの名前です。
- `report-rendering-switch-state`: 統合切替の判定に使う状態（有効なRadialCamera、適用済み・未ワープ・診断・Radialネイティブ等のスロット数、解決できない元Material）を返します。事後検証で失敗した理由の切り分けに使います。
- `discard-active-scene-changes`: アクティブSceneの未保存の変更を捨てて開き直します。Radialへの切替を保存せずに確かめた後に使います。
- `open-empty-scene`／`discard-scenes-open-empty`: 空の新規Sceneだけを開きます。後者は未保存の変更を捨てます。既存Sceneの状態に依存するテストを、何も開いていない状態から実行するときに使います。
- `remove-active-scene-roots:<名前>[|children]`: アクティブSceneから名前が一致するRootを消します（既定では子を持つRootを残す）。保存済みSceneに残ったテストの残骸の掃除用です。
- `resave-asset:<path>`: Assetを変更せずに保存し直します。Unity／URPの保存時の自動更新だけで出る差分を、Omniの処理による差分と区別します。

Radial状態を前提にするテストは、Sceneを開いた直後に `RadialLoadedScenesScope.Enter(scene)` で切り替え、finallyで `Dispose` して標準へ戻します（共有のテスト補助asmdef `Omni.TestSupport`（`Assets/Developer/Tests/EditMode/TestSupport/`）にあり、`Omni.Manager.Tests`と`OmniVerification.Tests`が参照します。同じ置き場に `SceneViewTestSupport.CaptureSceneView`／`Find<T>` もあります）。切替はMaterialのShaderをその場で差し替えるため、戻さないと追跡中のMaterialがRadialのまま残ります。対象Sceneを渡し、テストランナーの既定Scene（Main CameraとDirectional Light）にRadialCameraを足してdirtyにしないようにします。

## 配布物の書き出しと受入

GitHub Releases への配布は、`Packaging/`（Python のスクリプト。`Packaging/README.md`）と `.github/workflows/release.yml` が行う。タグ `vX.Y.Z` の push で、Core（`Omni-<ver>.tgz`）、Samples（`Omni.Samples-<ver>.tgz`、`com.alonecraft.omni.samples`）、デモのプロジェクト（`Omni.Demo-<ver>.zip`）を作り、構造の検査と Unity での検査（Package Manager での導入、コンパイル、Samples の取り込み、デモのプロジェクトを開く）が全部通ったときだけ Release を作る。以下の Unity エディター内の書き出しは、同じ収録範囲を AssetDatabase の依存の閉包つきで確かめるための手動の道で、`Packaging/packages.json` と収録範囲を揃えてある（2026-10-08、ファイル一覧と本文は同一で、`package.json` だけが `repository` などで異なる）。

配布物は2つで、メニュー `Window/Omni Development/Export Omni Package (UPM + Demos)`（自動化コマンド `export-omni-package` は同じ書き出しを**署名なし**で行う）が `TestResults/Distribution/` に書く（2026-10-08 ユーザー判断で、1つの `.unitypackage` から分けた）。

メニューからの署名が完了したら、完了ダイアログの「出力先を開く」でエクスプローラーを開き、Core の `.tgz` を選択できる。

- `com.alonecraft.omni-0.1.0.tgz`: UPM のパッケージ（表示名 Omni、パッケージ名 `com.alonecraft.omni`、個人名は入れない）。`Assets/Omni/Core` の `Converter`・`Documentation`・`Editor`・`RadialDiagnostics`・`Localization`・`Runtime`・`Verification` と、`Samples~/QuickStart`（Samples タブの使い方の例）を含む。依存は `package.json` に書く（URP、Input System、Timeline、VFX Graph、Cinemachine、uGUI。Entities／Entities Graphics は任意）。
- `Omni-Demos-0.1.0.unitypackage`: デモと共有データは `Assets/Samples/Omni/0.1.0/Demos`、実験機能は同じ版の `Experimental/Core` に取り込む。SolarSystem の開発専用プローブは配布対象から外す。UPM の上限（550 MB）を超えるため別にする。

メニューは、書き出しのあと本体の `.tgz` に Unity の署名（`Client.Pack`）を付ける（Package Manager の「Signature Missing」を消す）。組織IDは `Packaging/packages.json` の `signingOrganizationId`、前提は Unity Hub から起動した Editor にその組織のメンバーとしてサインインしていること。署名できなければ、tgz・デモ・マニフェストを全て消して失敗にする。署名後は、全ファイルの内容が署名前と一致し、署名のファイルがちょうど1つ増えただけかを検証する。詳細は `Packaging/README.md` の「署名」。

書き出しの前後に `OmniDistributionPackageBuilder` が検査する。違反があれば `Omni-0.1.0.dependency-violations.txt` に一覧を書き、出力した2つのファイルを消して止まる（検査に通らなかった配布物を残さない）。

- 依存の閉包: 本体は本体と package と組込み資源だけに依存する（デモへの依存は違反）。サンプルは本体＋サンプル、デモは本体＋デモに閉じる。asmdef の参照も同じ。
- 取り込み資産: 導入済み package の `Samples~` や TMP Essentials と同じ GUID の資産が無いこと。
- 標準状態: 配布する YAML 資産が `Assets/Radial` の生成物を参照せず、解決できない GUID も持たないこと。
- 個人名・利用者のフォルダ（`kazuh`、`C:\Users\`、`D:\Unity` など）が、書き出す本文に無いこと。
- 大きさ: `.tgz` が 550 MB 以下であること。

置き場所に依存しない書き方（本体の `Assets/Omni/Core` の直書きを持たない）:

- C# は `OmniProductPaths`（`Runtime/Core/OmniProductPaths.cs`）で本体の根を1か所で解決する。開発プロジェクトでは `Assets/Omni/Core`、package では `Packages/com.alonecraft.omni`。デモの根は `OmniProductPaths.DemoRoot`（開発では `Assets/Omni/Demos`、利用者では取り込み先）。属性の引数は定数なので、本体の置き場所に依存する値は「本体の根からの相対パス」で渡す（`OmniVerificationSceneAction`）。
- 本体のシェーダーの include は、含むファイルからの相対パス。生成するシェーダーの include は `OmniProductPaths.Combine` で書く。
- 書き出しの本文の読み替え: デモの全ての本文（C#、HLSL、Shader、Scene など）と本体の文書・保存された資産パスの `Assets/Omni/Demos` を取り込み先へ、それ以外の `Assets/Omni/Core` を `Packages/com.alonecraft.omni` へ変える。本体の C#・シェーダー・翻訳カタログは触らない。

デモの資産に依存する検証 Scene は、本体だけで動く小さな代わりに置き換えてある。

- GraphSamples（BlackHole／Nebula／Star／Planet）: 手書き列（デモのシェーダー）と `CosmicGraphSampleGlobals` を外した3列。球は組込み、体積プロファイルと月の画像（1024×512）は `Verification/Generated/GraphSamples` の複製。生成器 `GraphSampleSceneBuilder`（`build-shader-graph-sample-scenes`）。
- EarthToMoonStandardComparison: スカイボックスの参照を外した。

受入の手順:

1. 書き出し（署名を付けて配布するときはメニュー、署名なしの確認なら `export-omni-package`）を実行し、違反が 0 で2つのファイルができることを確かめる。`Tools/Test-OmniUnityPackage.ps1` が、tgz とデモの中身をマニフェストと突き合わせる（署名つきなら署名のファイルと、署名前の複製も確かめる）。
2. マイルストーンでは `Tools/Invoke-OmniCleanImportAcceptance.ps1` を実行する。Unity 同梱の URP テンプレート（`com.unity.template.urp-blank`）から、Unity Hub と同じ `-createProject ... -cloneFromTemplate` で新規プロジェクトを作り、`.tgz` を `file:` 依存で入れ、続けてデモの `.unitypackage` を取り込む（`-SkipDemos` で本体だけを試せる）。コンパイル、missing の検査、Hub の Smoke、SolarSystem デモの Smoke を行う。
   - 構成: 必須（URP、Input System、Timeline、VFX Graph、Cinemachine）は `.tgz` の依存で入る。`-WithEntities` で Entities／Entities Graphics を足す。`-WithPlayer` で Hub を含む Windows Player を作って Smoke を自動実行する。
   - 合格の条件: コンパイルエラーが 0。`Packages/com.alonecraft.omni` と `Assets/Samples/Omni/0.1.0/Demos` の Scene・Prefab・asset・Material に missing script／reference が 0。Shader エラーが 0。Hub の Smoke に Failed が無い（Entities が無い環境の経路は理由付きの Unsupported）。
   - 結果は `TestResults/CleanImport/<RunId>-<構成>/` の `clean-import.json`、各段のログ、`scan.txt`、`smoke.json`。
   - 検査コード（`Tools/CleanImportCheck`）は試験用プロジェクトにだけ置き、Omni の型へは反射で触れる（Omni の assembly がコンパイルに失敗しても検査コードは動く）。Smoke は購入者と同じく Hub を開いて Play へ入る。Smoke だけはウィンドウのある Editor で実行する（batchmode では VFX Graph の粒子がシミュレーションされても描かれず、VFX 系と ECS-002 の描画サンプルが 0 になる）。
   - 自分が動かす Unity を増やす前に、メモリ使用率を確かめる（80% 未満で起動可、90% 超で止めて解放）。

## Omni導入前の状態へ戻す（デバッグ用）

`Window > Omni Development > Menu Inventory` の「Omni 導入前の状態を再現する」は、購入者が初めて導入する状態を再現するための開発用メニューです（`Assets/Developer/Editor/ProjectMaintenance`、製品には含めない）。

- 「確認」で、戻すMaterialの数（`OmniMaterialShaderSwitchService.RevertAll` のdry run）、URPのCamera MotionVectors resourceの接続状態、削除するパスとサイズ、`Assets/Radial` のGUIDを参照している資産（削除後に参照が切れる）を表示します。確認するまで実行できません。
- 実行すると、Editor内ではOmniが書き換えた既存資産だけを戻します。MaterialのShaderを `RevertAll` で、URPのresourceを `OmniUniversalRendererResourceInstaller.RestoreDefault` で戻します。どちらかが失敗したら何も消しません。
- ファイルの削除は、Editorの終了後に外部のPowerShellで行います。Editor内で `Assets/Radial` を消すと、Scene BRGの自動準備などが生成物をすぐ作り直すためです。スクリプトは、Unity本体と同じプロジェクトのAssetImportWorkerの終了を最大300秒待ってから消します。記録は `%TEMP%\OmniProjectClean-<時刻>.log` に残ります。
- 削除対象は、プロジェクトのルート直下の許可リストだけです。
  - 既定: `Assets/Radial`（と `.meta`）、`ProjectSettings/Omni`、`Library`、`Temp`、`obj`、ルート直下の `*.csproj`／`*.sln`／`*.slnx`
  - 任意: `Logs`、`TestResults`
  - `Assets/Omni`（同梱の正本）、`UserSettings`、ルートの外、リンクとジャンクションは拒否します（`OmniProjectCleanerTests`）。
- GUIDの対応表（`Generated.manifest.json`）も消えるため、作り直したMaterialとベイクの記録のGUIDは変わります（変換したShaderのGUIDは、元のGUIDから計算するので変わりません）。実行前に現状をコミットしてください。戻すときは `git restore` と `git clean` を使います。`Assets/Radial` と `Generated.manifest.json` は追跡しない生成物なので（`RadialGenerator.md`）、Gitからは戻らず、統合切替で作り直されます。
- 共有Editorを終了させるため、自動化コマンドは用意していません。実行は利用者の明示操作だけで行います。Windows Editorのみ対応です。

## 観測の前提ゲート

撮影・テスト・計測の結果は次の 3 値です。`Tools/Invoke-OmniUserQaInput.ps1` と同じ規約で、自動再試行はしません（やり直すかどうかは人が判断します）。

| 終了コード | 結果 | 意味 |
| --- | --- | --- |
| 0 | Passed | 観測が有効で、検査が合格した |
| 1 | Failed | 観測が有効で、検査が不合格だった。要求の拒否・例外・受理後のタイムアウトもここ |
| 2 | Unavailable | 観測そのものが無効だった（前提が崩れていた、観測できた量が 0、対照が期待どおりでない） |

- 応答の形式: 観測を返すコマンドは、応答本文の 1 行目に `omni-observation-outcome=<Passed|Failed|Unavailable>; reasons=<理由[,理由...]|none>` を置きます。状態行は Passed のときだけ `OK`、Failed と Unavailable は `ERROR` です。マーカーが常に付くのは、テスト実行（`run-editmode-tests[:…]`、`run-verification-tests:…`、`run-log-depth-tests` など、テストを開始する全コマンド。開始の前提が崩れていれば Unavailable で、コンパイル失敗は `ScriptCompilationFailed`）、`observation-preconditions`、`pointer-log-start`、`pointer-log-read`、`verify-sceneview:InteractionStageFocusGpu`（と `InteractionStageFocusGpuLegacy`）、`verify-sceneview:InteractionStageBoundaryGpu`（と `.Scenario.<名前>`、`.GalaxyAlignment`）、`verify-sceneview:<idle|all|…>` などの見出しで区切ったシナリオ（区間ごとの合否を `Aggregate` で合成）、`verify-sceneview:SceneViewInputLifecycleProbe.<variant>`、mask 付きの `compare-sceneview` です。`verify-sceneview:ProductSceneLookProbe`（と `.Sequence`）、`verify-sceneview:ProductSceneRepaintProbe`、`verify-overlay-brg` とその比較表示の検証は、開始の前提が崩れたとき（対象外の Scene、未保存の変更、Scene View が無い、既に実行中）だけ Unavailable のマーカーを付け、それ以外は従来どおりマーカー無しの `OK`／`ERROR` です。`editor-state`、`acceptance-state`、`loaded-scenes` などの状態照会と、購読を外すだけの `pointer-log-stop` には付けません。
- `Tools/Invoke-OmniOpenEditorCommand.ps1` と `Tools/Invoke-OmniGalaxyExternalInput.ps1` は、共通の `Tools/OmniObservationOutcome.ps1` で応答を読み、終了コード 0／1／2 で終わります。`-PassThru` の戻り値には従来の `RequestId`、`Succeeded`、`Body` に加えて `Outcome`、`ExitCode`、`Reasons` が入ります。マーカーと状態行が食い違う応答は Failed（`observation-protocol-error=`）です。マーカーの無い応答は従来どおり `OK`＝Passed、`ERROR`＝Failed です。
- `Tools/Invoke-OmniOpenEditorCommand.ps1` のタイムアウト: このプロジェクトを開いている Editor が無い（`Library/EditorInstance.json` の process が生きていない、かつ `-projectPath` がこのプロジェクトの `Unity.exe` が無い）場合は、要求を書かずにすぐ Unavailable（`EditorNotRunning`）で終わります。要求の置き場所は、Editor が `Temp/OmniOpenEditorAutomation/protocol-v2.txt` を書いていれば要求ごとの `requests/<要求 ID>.txt`、無ければ `request.txt` です。待っている間に Editor が終了し、要求がまだ受理されていなければ、その要求のファイルを取り下げて同じく `EditorNotRunning` です。Editor が要求を一度も受理していない（コンパイル中・更新中・Editor が回っていない）ままタイムアウトした場合は、その要求のファイルを取り下げて Unavailable（`RequestNotAccepted`）で終わります。取り下げは、要求ごとのファイル（または `request.txt` がこの要求の ID を持つ場合）が残っているときだけ行うので、Editor が後からその要求を読むことは通常ありません。ただし、Editor が要求のファイルを読んでから消すまでの間に取り下げが重なった場合は、Editor がその要求を実行することがあり、その応答は誰も読みません。受理した後に応答が無い場合（Editor が受理後に終了した場合を含む）は、製品のハングやクラッシュと区別できないので従来どおり例外（1）です。Ctrl+C で止めた場合も未受理の自分の要求は取り下げますが、プロセスを強制終了した場合は取り下げられません。
- `observation-preconditions[:<Scene path>|...|require-foreground]`（読み取り専用。Scene・Play・Scene View・選択を変えません）は、現在の Editor が観測の前提を満たすかを返します。本文の 2 行目以降は報告の JSON（`environment` に読み込み Scene、dirty Scene、前面、Overlay、浮いたウィンドウなど）です。コンパイル中・更新中・refresh の待ち中も答えます（その場合は Unavailable）。Scene path を渡すと、読み込まれている Scene の集合がそれと一致することを要求します。前面は、外部の端末から呼ぶ時点では端末が前面なのが普通なので、`require-foreground` を付けたときだけ要求します。
- テスト実行の判定: 0 件（`ZeroTests`）、全件 Skip／Inconclusive（`NoTestExecuted`）、要求した名前に完全一致する節点（名前空間・fixture・パラメーター化メソッド・test case）の配下で実行されたテストが無い（`UnmatchedTestFilter`。前方一致は使いません）は Unavailable です。実行されたテストに不合格があれば、これらの理由があっても Failed です。開始の時点で、別のテスト実行中（`TestRunActive`）、Play 中、コンパイル失敗（古い assembly のまま）、未保存の Scene がある場合は開始せず Unavailable です。テスト名は要求 ID と組で保存し、Editor の再起動後に XML から回収するときも同じ要求の名前だけを照合します（読めない場合は本文に `filters-unknown` と書き、名前を照合しないまま `TestFilterStateUnknown` の Unavailable にします。全件の実行の記録は名前が空の一覧として残るため、読めないのは記録が壊れたときだけです）。
- `Tools/run_tests.ps1` は各行の先頭に `OUTCOME=<結果>` を付け、最後に `run_tests: outcome=… passed=… failed=… unavailable=…` を出して、集計の終了コードで終わります。結果 XML が更新されなければ `NoNewResult`（Editor が開始を拒否した、または応答だけで XML が無い場合は Unavailable、要求の拒否・例外・受理後のタイムアウトは Failed）、XML の `total=0` は `ZeroTests`、全件 Skip は `NoTestExecuted`、要求した完全修飾名の節点が無ければ `UnmatchedTestFilter` です。

### テストブリッジの実行再利用と一時応答の回収

`run_tests.ps1` の `-ExecutionMode Auto` は、同じ PowerShell・Unity・ブリッジの組で有効な計測結果があれば PowerShell のプロセスを再利用します。 `-ExecutionMode Legacy` で従来の子プロセス方式、`-ExecutionMode InProcess` で再利用方式を明示できます。Unity の既存 Editor と順次実行、検証ごとの XML 保存は共通です。

- `Tools/Invoke-OmniVerificationToolMaintenance.ps1 -Action Status` で選択経路と利用履歴を確認します。従来方式で合格した実行の履歴が20要求に達した場合、`Auto` は結果を出した後に一度だけ読み取り専用の比較を行います。`-Action Calibrate` で手動計測もできます。コードや依存のハッシュが変わった場合は、再計測までは従来方式になります。
- 再利用したテストが一式合格した場合は、その要求に固有の一時応答を `TestResults/VerificationTooling/Quarantine` に移し、受け取った内容の SHA-256 を記録します。7日間は `-Action Restore -Name <隔離ファイル名>` で戻せます。`-Action Sweep` はドライランで、`-Apply` を指定すると、隔離から7日が過ぎて受領時の SHA-256 が一致する応答を回収します。記録のない旧応答や隔離後に変わった内容も手動で復元できます。通常実行後の確認は最大1日1回です。結果 XML、ログ、手書きツール、他の実行が作った未分類ファイルは保持します。
- `TestResults/VerificationTooling/runs.jsonl` に起動数と経過時間、経路選択、回収数・容量を保存します。計測中の `EditorRoundTripMilliseconds` は要求送信と Editor 処理と応答待ちの合計です。

既存の補助ツールは `dotnet run --project Developer/Omni.Developer.Cli.csproj -- tools inventory --scope Tools --scope TestResults/<調査先>` で棚卸しできます。対象を追加するには `--scope` を繰り返します。出力は `TestResults/VerificationTooling/Inventory` に保存され、Git の登録状態、同一内容、パス参照、ファイル名だけの参照、読めなかった箇所を確認できます。同じ対象で再実行すると、変更のないハッシュと参照結果を再利用します。Windows の実行中プロセスも調べる場合は `--observe-processes` を追加します。記録する項目は PID、対象ファイル、一致の種類です。外部利用の判断やファイルの移動・削除は別途行います。

[検証ツールの設計](refactoring-designs/20261118-verification-tool-lifecycle.md)

砂塵の比較用 VFX Graph を調べるときは、Open Editor ブリッジの `vfx-shader-state:terrain-sand-sources` を使います。インポート済みの初期化・更新・出力ソースを `TestResults/TerrainSandCpuAttribution` に書き出します。グラフの再インポートは不要です。
- 段階受入 `Tools/Invoke-OmniInteractionStageAcceptance.ps1` は、段の観測が Unavailable なら自動で再試行せずに中断し、manifest（`schemaVersion` 2）の `outcome` と各 step の `outcome`／`reasons` に記録して、終了コード 2 で終わります（`-PassThru` では `Outcome='Unavailable'` の結果を返します）。開始の復元に失敗した場合は Failed です。
- 段の前提: S00〜S05 の F フォーカス（`InteractionStageFocusGpu`）と S03 の境界合成（`InteractionStageBoundaryGpu`）は、段の Scene だけが読み込まれていること（`ExtraSceneLoaded`／`ExpectedSceneMissing`）、Play・コンパイル・更新・コンパイル失敗が無いことを開始の前提にします（F フォーカスは Backend の照合より先に確かめます）。非対応 Scene（`UnsupportedScene`）、Backend の不一致（`BackendMismatch`）、Scene View か その camera が無い（`SceneViewUnavailable`）、既に実行中（`ObservationAlreadyRunning`）も例外ではなく Unavailable です。F フォーカスで段の Scene に有効な Moon が無い、Moon の論理 bounds を F の対象として解決できない、Scene View の状態を作れない場合は、製品か fixture の失敗なので Failed です。外部入力・外部撮影を最初に Unity が前面で成功させた時点から終了までに Editor が前面を失った場合（要求単位の喪失を含む）は `ForegroundLostDuringObservation` です。外部ランナーが Unity を前面にできずに要求が失敗し、完了の時点でも Unity がアクティブでない場合（一度も前面にならなかった実行を含む）は `EditorNotForeground` です。前面が Unity 自身の別のウィンドウだった失敗は、製品の失敗の可能性があるので Failed のままです。S03 は、外部撮影が 1 枚でも成功した観測だけ、終了時（Overlay の折りたたみを戻す前）に Omni Overlay が展開されていないこと（`OccludedByOverlay`）を確かめます（撮影の無い終了、たとえば Overlay を折りたたむ前の setup の例外は Failed のままです）。浮いた EditorWindow は、各撮影の直後に撮影矩形と重なるものを記録し、解析で測定に使った画素の領域（境界の面の差分の最大連結成分の外接矩形に 2 画素を足したもの、合成では読む 5x5）と重なった場合だけ `OccludedByFloatingWindow` です（Scene View に重なるだけのウィンドウは理由にしません）。この遮蔽は測定（alignment の面 1 つ、合成の scenario 1 つ）ごとに扱い、その測定で不合格になった観測と、全ての測定が合格で終わる観測だけを Unavailable にします（不合格の測定の後に解析が続くことは作りの誤りとして Failed です）。先に合格した別の測定の遮蔽を、遮られていない測定の不合格の理由にしません（測定の順番で結果が変わりません）。S03 の alignment の撮影が撮り直し（2 回）を尽くしても baseline と大きく違う（変化した画素の割合が 0.20 を超える）終了は、変化の割合だけでは画像の遮蔽と製品の描画（面が画面を覆う、視点が跳ぶなど）を区別できないので、変化した画素がウィンドウ（この撮影だけに写ったもの、または baseline と両方に写るもの）の矩形の中にあり、かつ全ウィンドウの矩形の外だけで数えた変化の割合（外の画素数に対する割合）が 0.20 以下の場合（`OccludedByFloatingWindow`）か、前面の喪失・拒否がある場合だけ Unavailable で、それ以外は Failed です。この撮影だけに現れたウィンドウがあっても、矩形の外に 0.20 を超える変化が広がっていれば理由にしません。撮影の前提として、S03 は各撮影の設定を終えてから撮影を要求するまでに Scene View の描画が 1 回以上始まったこと（`FramesDidNotAdvance`）を確かめます。落ち着きの更新（6 回）を終えても描画が始まっていなければ、更新の回数ではなく描画の開始を最大 5 秒待ち（Editor の更新と Scene View の描画は同じ頻度とは限らないため）、それでも描画が無ければ撮らずに Unavailable で終えます。BRG の経路では Scene View の BRG の culling が進んだことも確かめ、描画が進んだのに culling が進まなかった場合は、BRG が描画された Scene View を cull しなかった製品の失敗なので Failed（理由 `BrgSequenceDidNotAdvance` を併記）です（描画も進まなかった場合は `FramesDidNotAdvance` と併記して Unavailable。BRG が有効にならないこと自体は従来どおり Failed）。F フォーカスは、外部 F（1 回目・2 回目・3 回目）の完了から検証までに Scene View の描画が 1 回以上始まったこと、期待 Backend が BRG で BRG が有効なら BRG の culling も進んだことを、S03 と同じ規則で確かめます（落ち着きの更新（10 回）を終えても描画が始まっていなければ、同じく描画の開始を最大 5 秒待ちます）。描画の回数は観測の間だけ購読する計数器（`OmniObservationRenderCounter`）で数えます。F フォーカスと S03 は終了時にも Play・コンパイル・更新・コンパイル失敗を読み直し、実行の途中で他の主体が始めた場合は Unavailable です。実行の途中で assembly の再読み込みが始まって打ち切った終了は `AssemblyReloadInterrupted` です。終了時の Scene View・選択・Overlay の復元に失敗した終了と、終了時の前提を評価できなかった終了は、前提が崩れていても Failed です（段階受入の方針と同じ）。前提の評価が例外になっても、復元と完了の呼び出しは必ず行います。S03 は撮影の完了の処理（ブリッジの完了から呼ばれる解析を含む）が例外になった場合も、その場で Failed として観測を閉じます。観測を閉じた後の例外（完了の呼び出しの例外など）は、S03・F フォーカス・入力ライフサイクル Probe とも握りつぶさずに呼び出し元へ伝えます。S03 は終了の診断を Console に 1 行出し、Failed はエラー、Unavailable は警告です（Unavailable は製品の不合格の証拠ではないので、新しいエラーの確認に数えません）。`verify-sceneview:InteractionStageBoundaryGpu` は S03 を加算ロードしません。S03 を単独で開いてから実行し、S03 以外では Scene を開閉せずに Unavailable で終わります。
- Unavailable になったら、理由に応じて前提を直してから人が判断してやり直します。例: `ExtraSceneLoaded` は `loaded-scenes` で確認して段の Scene を単独で開く。`EditorNotForeground`／`ForegroundLostDuringObservation` は Editor を前面にし、前面を奪う他のアプリ（他の Editor や Player）を止める。`TestRunActive`・`PlayModeActive` は他のセッションの実行が終わるのを待つ（共有 Editor の Play は他セッションのテストのことがある）。`ScriptCompilationFailed` はコンパイルエラーを直す。`OccludedByFloatingWindow` は報告の rect のウィンドウをどける。`AssemblyReloadInterrupted` は他のセッションのコンパイルや refresh が終わるのを待つ。`FramesDidNotAdvance`（`BrgSequenceDidNotAdvance` を併記した Unavailable を含む）は Editor を前面にして Scene View が描画される状態で実行する。`BackgroundOnly`／`ForegroundPixelsZero` は mask と撮影を確かめる。`EditorNotRunning` はこのプロジェクトの Editor を開く。`InputNotDelivered` は、実入力の前後で Unity が受けた期待どおりの入力イベントが 0 件だった（入力が Unity に届いていない）ので、`-Preflight` の JSON（前景・入力点）、`pointer-log-read` の `subscribedWindows` と `events`、他のアプリによる前景の奪取を確かめる（製品の不具合の証拠ではない）。`ConcurrentAutomationRequest` は、観測の間に別の自動化の要求やテスト実行が受理された（`TestRunActive` を併記することがある）ので、他のセッションが終わってから 1 回やり直す。
- `compare-sceneview:<expected.png>|<actual.png>|<mask.png>` は比較型の観測です。mask は同じ大きさの PNG で、RGB の最大が 128 以上の画素（白）を比較の対象とし、差分率は mask の中の画素だけで数えます（mask の中の画素数に対する、RGBA のいずれかの channel で 2/255 を超えて違う画素の割合が 0.01% 以下なら Passed、超えれば Failed）。前提は比較の参照の expected だけで判定し、mask が空（`ForegroundPixelsZero`）か、expected の mask の中がすべて背景色（`BackgroundOnly`。背景色は expected の mask の外で最も多い色）なら、差分の合否によらず Unavailable です。actual の mask の中だけが背景になった（対象が描画されない）比較は、差分のとおり Failed です（本文の `actualNonBackgroundInMask` に actual の背景以外の画素数を載せます）。mask 無しの 2 引数は従来どおり差分の診断だけを `OK` で返し、観測の合否にはなりません。
- 入力・撮影の証跡 `TestResults/RmbLifecycle/<Run>/result.json`（`SceneViewInputLifecycleProbe`）の `acceptance` には、`outcome`（Passed／Failed／Unavailable）と `reasons` を記録します。外部入力の前面の喪失・拒否と assembly の再読み込みは Unavailable、後始末の失敗と、終了時の前提を評価できなかった終了は Failed です。終了の処理（前提の評価や証跡の保存）が例外になっても、完了の応答は必ず返します。開始の前提が崩れた実行は何も作らず、証跡も残しません。
- まだ Unavailable を返さず Failed に落ちる範囲: mask の無い比較（`compare-sceneview` の 2 引数、`verify-overlay-brg` の画像比較、`GalaxyWheelGpu`・`InteractionStageGizmoGpu`・`InteractionStageSpaceLookGpu` の撮影）、F フォーカスと S03 以外の Probe の描画と BRG の culling の前進、既存の対照（APV 比較など。対照の判定 `EvaluateControl` は経路マトリクス（M2）で使います）。F フォーカスと S03 で対象が写らない撮影は、見えること自体を検査する観測なので Failed です。
- 既知の限界: 浮いたウィンドウの判定は Unity の EditorWindow だけを見ます。他のアプリのウィンドウは前面の喪失・拒否でだけ捕まえるので、前面を奪わずに上に重なるウィンドウ（常に手前のウィンドウや通知）が撮影を遮った場合は Failed になります（遮蔽の証拠が無い失敗を Unavailable にしないため）。浮いたコンテナにタブとしてドッキングされたウィンドウを `docked` として見逃す可能性、表示されていない EditorWindow を拾う可能性、通常の S03 の実行で何も拾わないことは未実測です。測定領域は撮影が写した画素から求めるので、面が全く写らない撮影は画像全体を領域にします。Overlay の判定は終了時の 1 時点だけです。Omni 以外の Overlay／Toolbar は見ません。`TestRunActive` はこの自動化が開始したテストしか知りません（Test Runner ウィンドウや他の経路の実行は検出できません）。`OmniOpenEditorAutomationTests` の ps1 の文字列検査は git 追跡外の `Tools/` を読むので、clone や worktree では失敗します。

## 段階Sceneと総合受入

`Tools/Invoke-OmniInteractionStageAcceptance.ps1` はS00〜S05を順に実行し、Logical、Radial、境界合成、Cache、BRGの最初の失敗層を切り分けます。S06以降のGalaxy累積fixtureは2026-10-13のGalaxy削除で無くなりました。深度fixtureの役割は [Assets/Developer/Verification/Core/README.md](../Assets/Developer/Verification/Core/README.md) を参照してください。

Galaxy本体と総合受入の対象Sceneは2026-10-13に削除されました。`Tools/Invoke-OmniGalaxyFull.ps1`（追跡外のローカル専用）は現在の受入手順ではありません。総合受入の証拠の考え方（1回の実行は1つのRun IDに対応し、結果XML、GPU Capture、Playerログ、性能JSONを同じRun IDへ対応付ける。失敗を同じRun ID内で自動再試行して成功扱いにしない）は、新しい総合受入を作るときにも守ります。

## 実OS入力の到達確認

`Tools/Invoke-OmniUserQaInput.ps1 -UnityPid <pid> -Action <shot|click|dclick|rclick|mclick|drag|wheel|key|move|focus|fly|rect>` は実OS入力（SendInput）と撮影の入口です。座標はUnityメインウィンドウ左上からの相対値です。入力を送る前に必ず次の到達検査（preflight）を行い、通らなければ入力を一切送りません。入力が Unity に届いたかを後から確かめるには `-VerifyDelivery` を付けます（「入力の到達ログ（pointer-log）」）。

- 対象プロセス: `-UnityPid` が `Unity.exe` で、コマンドラインの `-projectpath` が既定でこのリポジトリのルートと一致すること（`-ProjectPath` で変更可）。別プロジェクトのUnityやAssetImportWorker（メインウィンドウ無し）は拒否し、一致する別PIDがあれば `projectUnityPids` に出します。
- ウィンドウ状態: メインウィンドウが非表示でなく、最小化されていないこと。最小化は、`rect` 以外の実行（`shot` を含む）と `-Preflight -Activate` が前面化の一部として復元（`SW_RESTORE`）してから判定します（復元自体は入力ではありません）。`rect` と、`-Activate` の無い `-Preflight` は復元せず `unity_window_minimized` にします。
- 前景: 前景ウィンドウが **Unityメインウィンドウそのもの**であること。同じプロセスの別ウィンドウ（浮いたGame View、Omni Manager等）が前景のままなら `foreground_not_main_window` で拒否します（プロセス所有では通しません）。入力の途中（click／drag／key／flyの押下前、dragの各ステップ、keyとflyの保持中）にも前景を確かめ、外れたら `foreground_lost`（終了コード1）で止めます。
- 入力点: 入力座標ごと（drag／flyは終点も、座標の無い `key`／`focus` はウィンドウ中央）に `WindowFromPoint` の最上位ウィンドウが、Unityメインウィンドウの配下であること。`shot` は撮影範囲（`-X -Y -X2 -Y2`、無ければウィンドウ全体）の**中心1点だけ**を調べます。範囲の隅や周辺を別ウィンドウが覆っていても検出しないので、撮影後に画像で確かめてください。他アプリのウィンドウだけでなく、Unityの浮いたウィンドウも遮蔽として拒否します。同じウィンドウ内に描かれるUI ToolkitのOverlayやToolbarはHWNDでは見分けられないので、この検査では検出できません（Overlayの遮蔽は別途確認してください）。
- `rect`: 対象プロセスとウィンドウ状態（上の2項目）だけを調べ、前景と入力点は見ません。出力は `rect=(L,T,R,B)` の1行で、ロックも取りません。

検査だけを行うには `-Preflight` を付けます（入力もカーソル移動もしません）。`-Preflight` は現状をそのまま判定するため、Unityが前面に無ければ `foreground_not_main_window` になります。実行時の流れ（Unityを前面に出してから判定）を試すには `-Preflight -Activate` を使います（前面化だけを行い、入力は送りません。利用者のデスクトップを動かすので多用しません）。`-Action` を省略した `-Preflight` は `focus` 相当の既定点（ウィンドウ中央）を調べます。

終了コード（自動再試行はしません）:

| 終了コード | 意味 | 出力 |
| --- | --- | --- |
| 0 | 成功。検査が通り、入力を送り終えた（`-Preflight` では到達可能。`-VerifyDelivery` では期待した入力が Unity に届いた） | 従来の1行出力。`-Preflight` と `-VerifyDelivery` はJSON 1行 |
| 1 | 検査を通ったあとに操作を始めて失敗した（`SendInput` の失敗、操作中の前景喪失、撮影の失敗）。ただしPowerShell自身の引数束縛エラー（`-Action` が候補外など）も1で、その場合はstderrの文面だけでJSONは無く、入力は送っていない | JSON 1行（`status=Failed`） |
| 2 | Unavailable。検査に失敗した、他の実行がロック中、またはロックを取れない（`lock_unavailable`）。`-VerifyDelivery` が無い実行では入力は送っていない。`-VerifyDelivery` の実行では、入力を送った後にも 2 になる（`input_not_delivered` など）ので、送ったかどうかはJSONの `inputSent` を見る | JSON 1行（`status=Unavailable`） |
| 3 | Error。このスクリプトが検出した不正な引数（`invalid_argument`：`-Action` の省略、不明なキー名、`-Key` の欠落、`-Steps` が1未満、`-VerifyDelivery` の不正な組み合わせ）、または検査を終える前の例外（`precondition_error`）。入力は送っていない | JSON 1行（`status=Error`） |

JSONは `succeeded`、`status`、`failure`（理由コード）、`detail`、`foregroundOwnedByUnity`、`foregroundIsMainWindow`、`pointOwnedByUnity`、`windowAtPointHandle`、`pointChecks` 等を含み、`Tools/Invoke-OmniGalaxyExternalInput.ps1` の応答と同じ名前を使います。主な理由コードは `unity_process_not_found`、`not_unity_process`、`unity_wrong_project`、`unity_window_not_found`、`unity_window_minimized`、`foreground_not_main_window`、`point_outside_unity_window`、`point_covered_by_other_app`、`point_covered_by_unity_floating_window`、`another_run_in_progress`、`lock_unavailable`、`foreground_lost`、`input_failed`、`invalid_argument`、`precondition_error` です。

排他: 入力を送る実行（`rect` と `-Preflight` を除く）は、一時フォルダの `OmniUserQaInput.lock.json`（`-LockPath` で変更可）を排他的に開いたまま実行します。ロックはOSのファイルハンドルなので、確認と取得は分かれず、所有プロセスが動いている間は時間が経っても奪えません（`another_run_in_progress`、終了コード2、`lockOwnerPid` と `lockOwnerAlive` を出す）。所有プロセスが終了または異常終了すればOSが解放するので、期限切れの判定はありません。ロックファイルを開けない・書けない場合（アクセス拒否など）も `lock_unavailable`（終了コード2）です。正常終了・失敗・例外のいずれでも終了時に解放します。

入力の後始末: ボタンとキー（修飾キーを含む）は押したものを実行内で記録し、操作の途中で例外になったときだけ、**その実行が押して離していないもの**を離します（結果JSONの `releasedHeldInputs`、離せなければ `releaseFailedInputs`）。押していないものを離す予防的なUpは送りません。連続実行で予防的なRMB UpがContextClickに変換され操作不能に見えた既知事例があるためです。実入力は1回ずつ実行してください。

`Tools/Invoke-SolarSystemEditorInput.ps1` は唯一の呼び出し元で、すべての呼び出しで終了コードとJSONを確認します。このスクリプト自身の生SendInput（キー、右ドラッグ）の直前にも、Game Viewの入力点に対する `-Preflight -Action move`（検査だけ）を実行し、前景がUnityメインウィンドウでないか入力点が覆われていれば止めます。`-Preflight` なのでUnityを前面化せず、カーソルも動かさず、直前に合わせたGame View子ウィンドウのキーボード焦点を変えません（`-Preflight` の無い実行は判定の前に前面化するため、前景を失った状態でも通ってしまい、この用途に使えません）。0以外なら理由を表示し、`result.json` に `outcome`（`Unavailable`／`Failed`）、`qaExitCode`、`reason` と、それまでの手順を書いて止まります（終了コードは Unavailable なら2、それ以外は1）。

### 入力の到達ログ（pointer-log）

実OS入力が Unity に届いたかを、入力の前後で読み取り専用に観測します。購読は開始から停止までだけで、非アクティブな間にコストはありません（毎フレームの処理も購読もありません）。

コマンドは `Tools/Invoke-OmniOpenEditorCommand.ps1` から送ります。許可リストの文法は Editor 側と同じで、16 進は小文字だけです。

- `pointer-log-start[:<filter>]`: 記録を始め、32 桁の小文字 16 進のセッション ID を返します。filter は 1〜64 文字で、`|` と制御文字を含められません。EditorWindow の型名との完全一致、または題に含まれる文字列（大文字小文字を区別しない）で、省略すると全ウィンドウです（Editor が日本語表示だと Scene View の題は「シーン」になるため、`SceneView`、`GameView` のように型名で指定できます）。本文は 1 行目がマーカー、2 行目以降が JSON（`session`、`filter`、`subscribedWindows`、`subscribedRects`（購読したウィンドウの画面矩形、物理ピクセル）、`mainWindowRect`、`pixelsPerPoint`、`observation`）です。有効なセッションが既にあれば `ObservationAlreadyRunning`（Unavailable）で、他人のセッションを奪いません。購読できたパネルが 0 なら理由なしの Failed です。コンパイル中・更新中・refresh の待ち中は受理しません。
- `pointer-log-read[:<session>[|<開始のUTC ticks>[|<期待>]]]`: 現在の記録を同期で読みます（記録は消しません）。期待は `Kind:arg` のカンマ区切り（最大 8 件）で、Kind は `Down`、`Up`、`Drag`、`Click`、`Wheel`、`KeyDown`、`KeyUp`、arg はボタン番号（0 左、1 右、2 中）、KeyCode の名前、`-`（任意）です。期待が無ければ種類を問いません。判定に使う `matchingSince` は、開始 ticks 以降で、filter に一致し、期待に一致するイベントの数です。本文は 1 行目がマーカー、2 行目以降が JSON（`state`、`eventsSince`、`matchingSince`、`dropped`、`testRunDuringSession`、`otherAutomationRequestsDuringSession`、`focusedWindow`、`subscribedWindows`、`downElements`、`sceneViewImguiEvents`、`events`、`observation`）です。コンパイル中・更新中・refresh の待ち中も、editor-state の文字列ではなく、このマーカー付きの応答で答えます（マーカーの無い OK は Passed と読まれるため）。
- `pointer-log-stop:<session>`: 購読を外します。何度でも呼べます。有効なセッションがあるのに ID が空または別のセッションを指すときは、止めずにエラーを返します（引数なしの `pointer-log-stop` は許可リストが拒否します）。応答にマーカーは付きません。

判定（`OmniObservationPreconditions.EvaluateInputDelivery`。純粋関数）は次の順です。assembly の再読み込みで終わったセッションは `AssemblyReloadInterrupted`（Unavailable）。セッションが他の理由（停止済み、別のセッション、寿命切れ、Editor の再起動）で失われていれば、無効化の証拠が無いので理由なしの Failed。有効なセッションでは、テスト実行の進行（`TestRunActive`）、状態の照会とログ以外の他の自動化の要求の受理（`ConcurrentAutomationRequest`）、期待した入力の 0 件（`InputNotDelivered`）のどれかがあれば Unavailable（該当する理由を全て併記）。どれも無ければ Passed です。テストや `verify-sceneview` などは Scene View へ合成イベントを送るため、その間の記録は届いた入力の証拠にしません。

記録するのは、UI Toolkit（開いている EditorWindow のパネルの visualTree に TrickleDown で購読）と Scene View の IMGUI（`SceneView.beforeSceneGui` の生イベント。種類は `Event.rawType` で決める。Unity 6000.6.4f1 の `Event.Use()` は rawType も `Used` に変えるので、先に Use されたものはこの経路では記録されない）の down、up、drag、click、wheel、keyDown、keyUp です。Scene View の down、keyDown、wheel は UI Toolkit の TrickleDown が IMGUI の処理より先に記録します（`EditorWindow.SendEvent` での観測。Omni の `beforeSceneGui` が先に Use する中ボタンの up は、どちらにも記録されませんでした）。ボタンを押していないホバー移動は記録しません。イベントを消費も変更もしません（Use、StopPropagation、フォーカスや hotControl の変更をしません）。Scene View の 1 回のクリックは、UI Toolkit と IMGUI の両方で記録され得ます（`source`）。容量は 512 件のリングバッファで、溢れたら古い記録から捨てて `dropped` を数えます。寿命は開始から 300 秒で、過ぎると自動で止まります（`Expired`）。Domain Reload では購読が失われ、`SessionState` に残した印から `AssemblyReloadInterrupted` と判定します。

`Tools/Invoke-OmniUserQaInput.ps1 -VerifyDelivery`（`click`、`dclick`、`rclick`、`mclick`、`drag`、`wheel`、`key`、`fly` だけ。`-Preflight` とは併用できません）の流れ:

1. ロックの後、前景化の前に `pointer-log-start`（`-DeliveryWindow` を渡すと filter にします）。失敗は入力を送らずに終わります（`delivery_log_busy`・`delivery_log_unavailable` は 2、`delivery_log_start_failed` は 3）。
2. 前景化と到達検査の後、最初の入力の前に、メインウィンドウの矩形が start の `mainWindowRect` から 4 px 以内であること（外れれば `delivery_layout_changed`、2）、全ての入力点（座標の無い `key` は対象外）が購読したウィンドウの矩形の内側（許容 2 px）にあること（外れれば `delivery_target_not_observed`、3）を確かめます。どちらも入力を送りません。
3. 入力の直前の時刻（50 ms 引く）を取り、操作を行い、`pointer-log-read:<session>|<時刻>|<期待>` を送ります。期待は操作の主体だけです（click／dclick／drag はそのボタンの `Down`、wheel は `Wheel`、key はそのキーの `KeyDown`、fly は右ボタンの `Down` とキーの `KeyDown`）。`-Mods` の修飾キーは入れません（修飾キーだけが届いた場合を、クリックが届いたと数えないためです）。
4. 終了時に `pointer-log-stop`。stop の失敗は結果を変えず、JSON の `deliveryLogStopped` に残します。
5. 応答は、1 行目のマーカーが報告された結果と一致し、JSON の `observation.outcome` とも一致するときだけ判定に使います。マーカーの無い応答、食い違う応答、読めない JSON は Failed（1、`delivery_log_read_failed`）です。

理由コード: `input_not_delivered`（2。期待した入力が 0 件）、`delivery_log_interrupted`（2。再読み込み）、`delivery_concurrent_request`（2。他の自動化の要求）、`delivery_test_run_active`（2。テスト実行）、`delivery_log_unavailable`（2。Editor が受理しない・未起動）、`delivery_log_busy`、`delivery_layout_changed`、`delivery_target_not_observed`、`delivery_log_start_failed`、`delivery_log_read_failed`。結果の JSON には必ず `inputSent` を入れ、`deliveredEvents`、`deliveryEventsSince`、`deliveryDropped`、`deliveryEventKinds`、`deliverySubscribedWindows`、`deliveryDownElements`、`deliverySceneViewImguiEvents`、`deliveryLogStopped` を出します（記録の全件は 1 行の JSON に入れません）。`-VerifyDelivery` は 150 秒を超える操作を拒否します（セッションの寿命 300 秒の半分。読み取りの前に寿命が尽きた `Expired` は手順の誤りを表す Failed です）。

既知の限界:

- 観測するのは EditorWindow のパネルと Scene View の IMGUI だけです。メインツールバー、ステータスバー、filter の外のウィンドウ、ドッキングの非表示タブへの入力は記録されません。`-VerifyDelivery` はそのような入力点を拒否します。
- 記録は「Unity のどこかへ届いた」ことを示すだけで、目的の要素へ届いたこと、Overlay や Toolbar が入力点を覆っていないことは示しません（Overlay に吸われたクリックも Scene View のパネルで記録されます）。Overlay の確認は別の前提です。`downElements` と `sceneViewImguiEvents` は診断のために出します。
- 開始の時刻より後に利用者自身が Unity を操作した入力や、QA のロックを使わない他の実入力スクリプト（`Invoke-SolarSystemEditorInput.ps1`、`Invoke-OmniGalaxyExternalInput.ps1`、`OmniExternalInputBridge` 経由）の入力も数えます。filter（`-DeliveryWindow`）で狭めると軽くなります。
- 容量を超えて捨てた記録に期待した入力が含まれると、実際には届いていても `InputNotDelivered` になります（安全側。`dropped` で見分けます）。
- 実行が強制終了されると、セッションは最大 300 秒残ります。その間は `-VerifyDelivery` が `delivery_log_busy` になり、`OmniInputDeliveryLogTests` は SetUp で失敗します。stop の自動再試行はしません。
- 画面矩形は `EditorWindow.position` と `pixelsPerPoint` から求めた物理ピクセルです。混在 DPI の複数モニター、実際の SendInput が購読したパネルへ届くこと、PowerShell が入力を送った直後の read までに Unity がその入力を処理し終えていること、2 つの時計（`UtcNow`）の差が 50 ms 以内であることは、実入力での実測が必要です。外れた場合は届いた入力を 0 件と見なす（Unavailable）側に倒れ、偽の合格にはなりません。

## GC 割り当ての測定

毎フレーム・Cell ごとの処理で管理ヒープを確保しないことを確かめる。Unity の Mono では `GC.GetAllocatedBytesForCurrentThread()` が確保しても常に 0 を返す（2026-11-20 に 256 KB を確保しても 0 を確認）ので、「0 だった」という結果は何の証拠にもならない。

- 単体の確認: `Assets/Developer/Prototypes/VirtualGeometry/Tests/World/AllocationProbe.cs` を使う。Unity 自身の `GC.Alloc` 計測器で、数える前に実際の確保を 1 回検出できることを確かめてから回数を読む。使い方は `GeometryCutAllocationTests`（cut の選択）、`PlanetSharedVertexTests`（境界キー・ID）、`ConnectedPlanetMeshTests.RepeatedUnchangedCutIsPreparedWithoutManagedAllocation`（cut の準備）にある。計測の前に、使い回しの入れ物が育つ回数だけ空打ちする。
- 実際の飛行: `Omni.Earth.Tests.EarthFlightGcMeasurement`（`[Explicit]`。メソッドの完全な名前で動かす）。`run-earth-tests:Omni.Earth.Tests.EarthFlightGcMeasurement.FlightAllocationPerFrame` が、Earth.unity の決まった飛行（約 80 秒）の 1 フレームごとの確保の回数とバイト数と GC の回数を `TestResults/EarthGc/` に書く（プロセス全体。Worker スレッドを含む）。`...FlightAllocationAttribution` は、飛行の 15〜35 秒をプロファイラで記録し、`GC.Alloc` を「どの処理の下の、どの関数か」で集計する（主スレッドだけ。Worker は全体との差で分かる）。Play の前に、共有 Editor で Play 中でないことを確かめる。
- CPU の時間の内訳: `...FlightCpuBreakdown` が、飛行の 4 区間(A 上空 20〜40 秒、B 降りる 50〜62 秒、D 森の近く 62 秒〜飛行の終わり、C 止まった地上 300 フレーム)を記録し、主スレッドの自分の時間を「プロファイラーの分類ごと」と「関数ごと(上位 30)」に、C だけ確保の出どころも `TestResults/EarthGc/flight-cpu-breakdown.txt` に書く(約 3 分)。グラフの色が似た分類(Scripts と Animation、Others と GarbageCollector)の取り違えを、数で確かめるのに使う。C は確保のコールスタックを取るので、その費用(`Profiler.Callstack` など、試験自身の名前の自分の時間)が上乗せされる。2026-11-21 の記録: Animation は全区間 0 ms、GC は 0〜0.65 ms/フレーム。重いのは Scripts(A 33 ms、B 83 ms、C 60 ms)で、VG の `Placement`・`Publication`・`CutSelect` が止まっていても約 26 ms/フレーム。
  - VG の止まったカメラの使い回し(2026-11-21、`VirtualGeometryGeometryRenderer`): 見え方(`IVirtualGeometryStableView.SameView`。惑星は目の位置・行列・倍率の完全一致)と読み込み状態の版(`VirtualGeometryGeometryPool.ResidencyVersion`、常駐の出入りで増える)が前に全部をやり直したときと同じで、前の選択で細かくした group の履歴が変わらず(`VirtualGeometryGeometryCut.Stable`)、途中の公開も無いなら、選択・公開・配置をやり直さず、前の結果を出して常駐の印(Request・Touch)だけ出し直す(`Cut.Replay`)。選択の結果は見え方・常駐の答え・履歴だけで決まるので、この 3 つが同じなら選び直しても同じになる。条件を「待ちが無い」(`Settled`)にしないのは、GPU の枠が満杯(常駐 3071/3072)で細かい group(階層 22〜23 の約 260 個)が載らずに待ち続け、止まっていても使い回せなかったため。1 フレームの平均は、修正前 A 42.9/B 97.3/C 82.5 ms → 26.2/77.3/27.8 ms。報告に、使い回した回数、Camera の種類ごとの使い回し/やり直し、使い回せなかった理由(`ReuseBlockers`)を出す。
  - 測定の注意: 試験の一時 Scene に残るカメラ(`Main Camera`)も VG を集めるので、`FlightCpuBreakdown` は Earth.unity 以外のカメラを止めて、その名前を報告に書く。また、Connected の公開の途中で Camera の状態の投影・位置を cull 空間の値で上書きしていたため、同じフレームの 2 回目の呼び出しが「見え方が違う」と判定されていた(上書きを消した)。
  - 止まった後の常駐の出入り(2026-11-21): 枠が満杯のとき、streaming controller は 1 group 分だけ追い出し、GPU がその場所を使い終わるのを待ってから置いていた。止まった後に待つ約 260 個を 2 フレームに 1 個ずつ置き(300 フレームで置く 150・追い出す 150、追い出した group を置き直したのは 0 回で、取り合いではない)、その間は読み込み状態の版が変わるので Game のカメラの使い回しは 123/300 回だった。いまは、待つ 1 slot の page が複数あれば、1 フレームの転送の上限で置ける数まで、最近 8 フレーム使われていない page をまとめて追い出す(`BeginBatchEviction`。使用中の page をまとめて追い出さない。試験 `StreamingBatchEvictionTests`)。止まった直後の約 35 フレームで置き終わり、使い回しは 254/300 回、C の Scripts は 13.8→9.9 ms。測ったときは Unity が 3 つ動いていて `EditorLoop` が約 12 ms あり、1 フレームの時間(34 ms)はその分だけ前より長かった。
  - 報告の読み方: 区間ごとに、`EditorLoop` を除いた時間、VG・木・BRG の印の子を含む時間、BRG・木の印の呼び出し元ごとの回数と 1 回の最大、BRG の全部の作り直しの理由ごとの回数(`RadialSceneBatchRendererService.RebuildAttemptCount` と `LastRebuildReasons`)、区間の終わりのカメラの画素数と VG の描いた区画の数を書く。**VG は画面の画素数で細かさを決めるので、ゲーム画面の大きさが違う測定どうしは比べない**(Editor を起動し直して 2560×1440 になったとき、上空の VG が約 3 倍、止まった時点の読み込みのやり残しが約 1,600 区画になった)。
  - 森の近くが遅かった原因と直し方(2026-11-21。森の近くの 1 フレームは 301 ms → 140 ms 前後):
    - BRG の全部の作り直し(83 フレームで 46 回、1 回最大 211 ms): 木の細かさの段を替えるとき、登録を外してすぐ付け直していた。BRG は、外す処理が反映される前の再登録を「登録の約束の変化」とみなし、Scene の全部を作り直す。形だけを差し替える入口(`RadialBatchRendererRegistry.MarkDirty(handle, RadialBatchDirtyFlags.MeshBinding)`)を使う(材質と submesh の並びは段で変わらない)。`FlightCpuBreakdown` が、この理由の作り直しが無いことを確かめる。
    - 木を 1 本作るのに 0.72 ms: Logical Transform の親子が変わるたびに、BRG が全部の常駐物(約 2,000)を `IsChildOf` で調べていた。BRG に Renderer → 常駐の番号の逆引きを持たせ、変わった枝の下の Renderer だけを調べる(`RadialSceneBatchBackend.OnHierarchyChanged`。試験 `HierarchyChange_ReparentAncestor_RefreshesDescendantResidentOnly`)。1 本 0.18 ms。
    - カメラ相対の送り直し(1 フレーム約 32 ms): カメラが動くたびに、常駐物ごとに基底の逆行列を固定小数点で解き直していた(送り直しの 89%)。基底と照合して逆行列を使い回す(`FacePlaneEyeObject.PreparedBasis`。結果はビット単位で同じ。試験 `FacePlaneEyeObjectTests`)。約 9 ms。
    - 岩の区画(1 区画平均 11 ms、最大 90 ms): 形づくりを別のスレッドで行い、主スレッドは置き場所と Mesh への移し替えだけにした(`EarthGroundScatter.StartRockBuild`/`FinishRockBuilds`、`EarthGroundScatterModel.BuildRockMesh`)。作っている最中の区画も `PendingCount` に数えるので、撮影と飛行の待ちは出来上がりを待つ。
  - 利用者が保存した Profiler の記録を数にする: `...SavedCaptureBreakdown` が `ProfilerCaptures` の一番新しい `.data` を読み、前半・後半の分類と関数の内訳、GC が長かったフレームと、その前 30 フレームで多く確保した処理を `TestResults/EarthGc/capture-breakdown.txt` に書く。グラフの色(Animation と Scripts は似ている)で判断しない(2026-11-21 の記録では Animation は前半・後半とも 0.00 ms、青は Scripts)。
  - 確保の出どころを全区間で: `...FlightAllocationSources` が `FlightCpuBreakdown` と同じ飛行で、全区間の `GC.Alloc` を呼び出しの道筋ごとに `flight-allocation-sources.txt` に書く(道筋を集める分だけ時間が増えるので、時間の比較には使わない)。**飛行はマウスのボタン・ホイールで止まる**(`EarthFlight.ManualInput`)ので、測る間は Editor の上でマウスを操作しない。
  - GC の削減(2026-11-21、同じ条件で 1 フレームの確保 降りる区間 1,569→1,040 KB、森の近く 2,995→1,483 KB、森の近くの GC の回数 6→2): 遠くの木・岩の区画の形の入れ物(`EarthGroundScatterModel.MeshData.Clear` で使い回す)と木・岩の一覧、岩の形づくりの作業用の配列(スレッドごと)、VG のつなぎ目の公開の辞書・登録の配列(`ArrayPool`)・共有の座標の置き場(`VirtualGeometryConnectedPool.Frame` の配列と一覧)を使い回す。続けて(2026-11-22)、つなぎ目の頂点を共有の入れ物で 1 回だけ持つようにした(降りる区間 1,040→605 KB/フレーム。[Burst 移行の準備](Plans/0.2.0/BurstReadyCores.md))。region の作り直しの内訳は報告の「画面と VG」の行(`regions created/recreated/reused`)で見る。
    - 2026-11-22 の続き(主スレッドの並行化、公開の順序、BRG の削除と容量の見積もり、地上の置き物の使い回し、測る側の `AudioListener` の直し)と、残りと次の作り替えの案は `DevelopmentDocs/Plans/0.2.0/BurstReadyCores.md` の「主スレッドの並行化と公開の順序」の節にまとめた。降りる区間の 1 フレームは約 57〜60 ms。
- 削減前後は、この同じ飛行で比べる。2026-11-20 の記録（1 フレームあたりの平均、プロセス全体）: 境界キーの固定長化の直後 16,075 回・11.4 MB・フルの GC 89 回 → cut 選択・つなぎ目の登録の後 9,728 回・7.5 MB・68 回 → 境界頂点・合成登録の後 8,320 回・6.9 MB・61 回。残りの大半は Cell 生成の Worker（頂点配列・高さの複製）と、Editor の Scene View グリッド表示（`Omni.SceneView.Grid.Build`）。
- 共有 Editor での注意: 飛行の測定は約 2〜3 分かかり、Play に入る。他のチャットが同じ測定を動かしていると、結果のファイル(`TestResults/EarthGc/`)を上書きし合い、自動化の要求は `TestRunActive`／`PlayModeActive` で断られる。自動化が「timed out」を返しても、Editor の中ではテストが続いて終わっていることが多い(全体テストが 3〜4 分かかる)。`Temp/OmniOpenEditorAutomation/active-test-request.txt` が消えるのを待ち、`responses/` の最新のファイルで結果を読む。自分の数値は、実行した直後にその場で控える。
- 頂点配列(Cell ごとに約 143 KB)の使い回し: 持ち主(streaming controller の控えと GPU pool の CPU 側の控え)を数え、全員が手放したら再利用する(`IVirtualGeometryVertexRecycler`、`PlanetMeshGeometrySource.Retain`/`Release`)。数え間違いで早く返すと別の Cell の値が壊れるので、`Omni.Earth.Tests.EarthFlightGcMeasurement.FlightWithPoisonedRecycledVerticesHasNoErrors` が、手放した配列を NaN で潰した状態で飛行を通し、エラーが 0 件であることを確かめる(頂点配列を扱う変更の後は、これも通す)。この飛行では Cell がほとんど手放されず、再利用は新規の約 2 割(1,059 回/5,058 回)で、節約は全体の数 % だった。頂点配列の新規の確保は、全体のバイト数の約 1 割(約 570 MB/5.6 GB)で、残りの大半は別の場所。
- 描画の選択を読むテスト: `PlanetLayerSource` の `LastDrawnCells`・`DeepestSelectedLevel`・`LastSelected` は、source 全体で 1 つの「最後に収集した Camera」の値で、別の Camera が描画すると、その Camera の値に変わる(Editor の Scene ビューも描画するので、`yield return null` で待つテストは、利用者の Scene ビューのカメラ位置で成否が変わる)。テスト自身の Camera の選択は `SelectedForCamera(camera)` で、Game Camera の描画数・未完了数・最深階層は `TryGetGameCameraStats` で読む(診断 `PlanetTerrainDiagnostics.Read` / `AsteriaTerrainDiagnostics.Read` の「落ち着いたか」は、これを優先して読む)。`PlanetGpuRenderConnectionTests` は、これで朝の失敗が出たり消えたりしていた(Scene ビューが遠くにあると、根の Cell だけになり最深階層が 0)。同じ状況を毎回作る「遠くの観測カメラ」を、テストの待ちの間に描画させている。
- Scene ビューを調査で動かす時: Omni の Scene ビューは、`pivot` を Logical な正本から毎フレーム作り直す。`LookAt` や `pivot` の直接設定では元に戻らず(数秒後に引き戻される)、正本を直接動かす `SceneViewViewportController.TryMoveCamera`(internal、リフレクションで呼ぶ)で戻す。動かす前に、`pivot`・`rotation`・`size` を正確な値(`"R"` 形式)で控える。
- 避ける書き方: `List<int>.Sort()` は並び順に関係なく呼び出しごとに 1 回確保する（実測）ので、毎フレームの経路では `VirtualGeometryIntSort.SortAscending` を使う。`IReadOnlyList` を `foreach` で回すと列挙子が毎回確保される。番号で回す。辞書は拡張の途中の配列を捨てるので、件数が決まっているなら固定配列にする。

## 表示・ライフサイクルの確認

- Standard/Radial、Legacy/BRG、Depth/Shadow/Culling/Pickingを、対象の仕様に必要な組合せで確認します。
- 複数Camera、A→B→A、Scene Reload、Domain Reload、Scene View複数化、明示的Camera置換では、View Entity IDとScene世代ごとに状態を分離して確認します。
- Still Capture等の状態復元は、先に`SetActive`を終え、最後に親から順にLogical raw値を復元します。見た目だけでは精度保持を証明できません。
- Acceptance stateは全Scene ViewのView Entity ID、Logical pivot、rotation、size、投影、Radial状態とScene setupを同じsnapshotへ保存します。Scene setup、描画backend、各ViewのLogical raw値、Selectionの順で復元し、dirty Sceneを含む開始状態は変更を失わないよう専有セッション要求として拒否します。
- URP Render Objectsが（有効で、Layer MaskがNothingでない）Override Material／Shaderを適用する場合、その上書きpassはScene BRGが描く物体も描き直すので、DOTS variantとinstance ID初期化を満たす必要があり、Radial投影を使うときはOmni Radial BRG投影契約も満たす必要があります。Editor有効化・Player Build・製品RendererData監査は同じvalidator（`OmniRenderObjectsBrgCompatibilityValidator`）でFail Closedします。
  - Shader Graphの上書きは、BRG sidecarと同じ基準で判定します（Radial契約の宣言、`isSupported`、上書きpassのvertexに`DOTS_INSTANCING_ON`。`ShaderUtil.GetPassKeywords`で確認）。Radial化していないGraphは非互換として理由を出します。統合切替は、有効なURP資産のRender Objectsの上書きMaterialもSceneのMaterialと一緒にRadialへ切り替え、標準で戻します。
  - Editorの自動準備だけは、読み込み済みSceneに有効なRadialCameraが無いとき、Radial投影契約を要求せずDOTS variantとinstance IDだけを要求します（標準ではRadial投影を使わないため）。その状態でRadialCameraが有効になったら、描画前にRadial投影まで要求して検査し直し、通らなければScene BRGを止めます（Play中は`RadialCamera.Enabled`、Edit ModeはInspector等のプロパティ変更）。
  - 対数を使うPlayer Build（ビルドするSceneのどれかに有効なRadialCameraがある等。判定は`OmniBuildRadialScope`、`RadialGenerator.md`の「Player Build の関与範囲」）の`RadialSceneBrgBuildValidator`と、製品RendererData監査は、常にRadial投影まで要求します（そのPlayerのScene BRGはBuild SceneのMeshRendererを描きます）。対数を使わないPlayer BuildにはOmniは関与せず（Render Objectsの検査、sidecarとmanifestの準備、Sceneへのmanifestの埋め込みをしない。2026-10-09のユーザー判断）、そのPlayerはScene BRGを使わずUnityのMeshRendererで描きます。Player Buildは、Editorで今選んでいる品質レベルの資産だけでなく、ビルドに入るURP資産（対象プラットフォームの品質レベルが参照する資産と既定の資産）の全Rendererを検査し、拒否文に非互換の全件（Renderer・Feature・Material・Shaderのパス、Layer）と直し方（上書きpassを契約に合わせる／featureを無効にするかLayer MaskをNothingにする）を並べます。UnityはIPreprocessBuildWithReportの1つが失敗しても残りを呼ぶため、Render Objectsの検査とsidecar manifestの準備は同じ型の中で順に行い、Render Objectsで止めたビルドではmanifestの準備（全sidecarの生成）をしません。
- 既知のDX12 upload buffer警告は、発生条件、GPU画像、GCへの影響を記録して製品回帰と検証基盤・Unity環境の問題を分離します。
- Scene View の比較表示（客観、変形前・変形後、対応点を結ぶ）は、`capture-sceneview` の画像には写りません（カメラだけを描き直すため）。見た目は `capture-sceneview-window:<png>`／`capture-gameview-window:<png>`（利用者が見ているとおりの窓の絵。部品は `Omni.Development.WindowCapture.OmniWindowCapture`）で確かめます。比較表示の組み合わせ全体（変形前・変形後の Shading／Wireframe、対応点の有無、視点、主観）は `verify-comparison-matrix` で確かめます（[受入の組み合わせ](RadialComparisonDisplay.md#受入の組み合わせverify-comparison-matrix)）。対応点の線は、受入の対象 Scene（EarthToMoon など、頂点の多い物と遠い物を含む Scene）を開いて `verify-comparison-connection` を実行し、線を配った対象の数と画面上の長さで確かめます（[比較表示の負荷上限](RadialComparisonDisplay.md#比較表示の負荷上限)）。
- カメラが中身の詰まった物の内側にあると、面がすべて裏向きになり、Game View にも Scene View にも何も写りません（2026-11-24、Moon の保存されたカメラが月の中心にあった）。Edit Mode では Scene View の左上に知らせが出ます（`OmniCameraInsideGuidance`。判定は `OmniCameraInsideDetector`、惑星の地表など Renderer の無い物は `Omni.Logical.ISolidVolumeSource` で確実に内側の球を宣言します）。デモの回帰は、マイルストーンや Scene を作り直した後に `verify-demo-cameras-outside` で確かめます（全デモの保存済みの Scene を 1 つずつ開き、有効なカメラが物の内側にないかを見ます。Scene を全部開くので重く、メモリが 80% 未満のときに流します）。

## Light Probe空間診断

Light Probe空間診断は、表示Rootに付けた `Omni Light Probe Space` のInspectorの「Validate」から実行します。Validateは読むだけでSceneを変更しません。Componentがまだ無いSceneでは、問題を検出したときに開く自動通知のウィンドウが入口になります。どちらも同じ表示部品（`OmniLightProbeSpaceReportView`）を使います。以前の `Tools/Omni/Lighting/Validate Light Probe Space…` メニューは廃止しました。診断は、Radial Scene BRGが実際に補間へ渡すsample位置をProbe範囲と比較します。通常world空間で整合するSceneにはComponentを要求せず、単一の移動済み表示Rootを原点焼成空間へ戻すことで全sampleが整合すると証明できた場合だけ、対象Root、Renderer数、修復前後のsample範囲を表示します。追加は確認後のUndo可能な1操作で行い、Sceneをdirtyにしますが自動保存しません。

自動通知のキャンセルは永続的な無視指定ではありません。同じfingerprintの連続表示だけをEditorセッション内で抑止し、InspectorのValidateは常に現在状態を再解析します。推定不一致はEditor／Build警告に留め、`OmniLightProbeSpaceRequirement` が保存されたRootについてだけ、Space欠落、baked root不一致、別Scene参照、非有限変換をPlayer Build時にFail Closedとします。

## 3列比較の動き

`Assets/Developer/Verification/Core/Examples/Axes_Motion.unity` は0秒の静止状態で開く。Game View の「時刻（秒）」を動かすと、0.5秒で横移動の終点、1秒で始点を表示する。Edit Mode と Play Mode で同じ時刻を使い、標準と対数の姿勢を設定した後に CPU の見本を更新する。

`run-comparison-axis-motion` は同じ `OmniComparisonMotion` の時刻定義で、距離3条件を各11フレーム撮る。姿勢の投影位置、同時刻での安定性、初期フレームへの復帰を検査する。`MotionScrubberUpdatesTheThreeDisplayedImagesAndReturnsToRest` は時刻の値を変更し、3列が更新されることと、1秒で初期画像に戻ることを実際の表示先から検査する。

`MotionScrubberInPlayModeStartsStillAndRestoresAllThreeImages` はテストランナーの一時シーンから Play Mode に入り、入力前に静止状態が続くことと、同じ時刻スライダーに値を設定したときの3列の実画像を検査する。終了時には Play Mode を抜け、テストが開いたシーンを閉じる。

`run-comparison-axis-apv-motion` は同じ「横に往復」に APV を組み合わせる。移動の始点と終点は APV ケースの既存の暖色球と寒色球の位置から決める。0、0.25、0.5、1秒に1つの球を3列で撮影し、輪郭、球内部の色、両 GPU 列の Baking Set と worldOffset、暖色から寒色への変化と暖色への復帰を検査する。

`run-comparison-axis-decal-motion` は受け面を固定し、既存の「横に往復」を Projector に適用する。3列の市松模様の画素マスクを各時刻で照合し、CPU の中心が予想した距離だけ動いたこと、同時刻と初期姿勢への復帰で画像が安定していることを検査する。

`CameraRoundTripRestoresThreeImages` は比較対象を静止させ、Logical カメラを横へ15 cm 動かしてから元へ戻す。標準カメラの同期、3列それぞれに写った対象、中間姿勢での画素差、復帰時の全画素一致を確認する。証跡は `TestResults/ComparisonCameraRoundTrip/<RunId>/` に保存する。

`run-comparison-axis-shadow-motion` は受け面と比較カメラを固定し、遮蔽物に同じ「横に往復」を適用する。カスケードと VSM のそれぞれで、影を有効・無効にした画像から影のマスクを求める。CPU は遮蔽物の投影位置を照合し、影の移動量は標準・対数の両 GPU 列で測る。VSM では両カメラのページが更新されたことも確認する。

動的な遮蔽物の前回範囲は、各 VSM カメラのページキャッシュが保持する。遮蔽物が動いた場合と、対象から外れた場合に、そのカメラで以前の影があった範囲を更新する。比較中の姿勢変更は、標準側の Unity Transform と対数側の Logical Transform を設定してから BRG へ反映する。[11フレームの影とページ更新の測定](../TestResults/ComparisonAxes/20261118-151218-86b54f1b/results.json)

## APVとLight Probeの共通最小Scene

`AdaptiveProbeVolumes.unity` は同じ球と表示RootにAPVのProbe Volume、LegacyのLight Probe Group、および両空間契約を配置します。URP assetのLight Probe System設定により描画時はどちらか一方を選びます。移動済みRootのLegacy補間はScene BRG経路で検証し、通常MeshRendererだけの比較で保証しません。

`AdaptiveProbeVolumes.unity` をアクティブにしている間は、既定 Renderer の SSAO Feature と Pass に標準・対数両対応の Omni 版を使います。シーンを切り替えると、APV 検証が差し替えた Shader を元に戻します。共有 URP 設定への保存やライトマップの再ベイクは不要です。隔離 GPU Editor で `AdaptiveProbeVolumes_CompareStandardAndRadialSsao` を名前指定して実行すると、床・奥壁の描画と SSAO の寄与を比較できます。

`AdaptiveProbeVolumes.unity` を開き、Scene Viewの「Omni Verification」Overlay（または主CameraのInspector）の `Bake Legacy Light Probes` と `Bake Adaptive Probe Volumes` で各データを保存した後、`Capture Shared APV and Light Probe Comparison` を実行します。LegacyベイクはGPUがあるEditorで行い、`-nographics`を使いません。このコマンドは同じ球をLegacy A0、APV B、Legacy A1の順でStandard／Radial CameraからHDR・Depth・Normal・GPU ID maskへ撮影し、APV時のみ表示Rootの平行移動を加えて公式worldOffsetの追従を確認します。RenderTexture要求ではURPが通常CameraのVolume更新を省くため、検証コードが要求中だけCamera固有stackを構成・復元し、実描画時のBaking SetとworldOffsetも確認します。結果は `TestResults/AdaptiveProbeComparison/<RunId>/summary.txt` と同じRun IDの画像・指標ファイルへ保存します。Light ProbeとAPVの色差、および既存のStandard/Radial色差は情報として記録し、同値の合格条件にはしません。

暖色・寒色のGI Source(点光源2灯)は `LightmapBakeType.Baked` で、APVとLegacy Light Probeへ位置で変わる色付きの間接光を焼きます。Realtimeのままだと両方に一様な環境光しか入らず、Legacy/APV比較とworldOffset追従は中身のない一致になります(2026-09-25まで、ビルダーがベイク結果の `Light.bakingOutput` だけを書いていたため保存済みSceneはRealtimeでした)。`install-moving-apv-witness`(`Menu Inventory` の「APV とライトプローブの比較条件を設定」)が保存済みSceneを冪等に移行し、変更したときは `rebakeRequired=True` を返すので、Legacy Light ProbeとAPVをベイクし直します。比較撮影はGI SourceがBakedでなければ失敗します。

同じ球の `LightingVerificationApvWitnessMotion` は、Play中に暖色側・寒色側へ動かし、Standard/Radial Cameraを切り替えるUIです。`capture-moving-apv-comparison` はAPV段で球を暖色側・寒色側へ置いて撮り、GPU ID mask内の平均色の暖色から寒色への変化(R−Bの差)がStandardとRadialの両方で0.01を超えることを要求します(`apvMotion.indirectLightVariation=PASS`)。GI SourceはBakedなので、動的な球はAPVだけで照らされ、この変化はAPVの間接光です。

物理表面の比較(`ComparePhysicalSurface`/`ComparePhysicalInputs`)は、標本点を撮影時に記録したView/Projection行列で投影します。撮影後のCameraは描画先を元へ戻すため、`Camera.WorldToViewportPoint` はGame Viewのaspectで投影し、画面中央から外れた球の標本が0件になりました。

既知の問題: 同じビルダーの誤りで、保存済み `Lightmaps.unity` の平行光源は意図(Mixed)と異なりRealtimeのままです。ビルダーは修正済みなので、Sceneを作り直してベイクし直すまで、Lightmap検証の結果は平行光源の焼き込みを含みません。

配布するLightmapとReflection ProbeのSceneは、開発用のURP資産（`Assets/Settings/PC/PC_High.asset`）を参照せず、有効なURP資産で描きます（`requiredPipelineAsset`は空）。`capture-lighting-lightmap`／`capture-lighting-reflection`は有効なURP資産を切り替えず、`LightingVerificationController.TryValidateActivePipeline`で必要な設定（LightmapはLight Probe GroupsとMixed Lighting、Reflection ProbeはBlendingとBox Projection）を確かめ、足りなければ撮影を止めます。開発環境では品質レベル「PC High」（PC_High）が有効な状態で撮ります。`Lightmaps.unity`の`feature`は2026-09-30まで2（TerminalLighting）で保存されていて、Lightmapの撮影は「Controllerが見つからない」で止まっていました（`CurrentWork.md`のLIGHT-CAPTURE-001）。

## 実行記録

### Scene View RMB描画エラー

`verify-sceneview:SceneCameraCullingProbe` はpreview Cameraの原点/巨大位置と自動/明示投影を比較する診断であり、製品受入ではない。`verify-sceneview:ProductSceneInteractionSmoke.HugeNative` はStandard・巨大Logical eye・報告時姿勢・cameraDistance約100で実Windows RMBを検証し、元の設定と視点へ復元する。経路名Nativeは修正前fixtureの名称であり、合格条件をその書込み方式に限定しない。

`ProductSceneInteractionSmoke.StaticOrigin`／`.StaticHuge` は静止比較。`.Variant.Origin`、`.Variant.HugeRadial`、`.Variant.HugeOrthographic`、`.Variant.HugeHiddenOverlay`、`.Variant.FlightMouseFirst`、`.Variant.FlightKeyFirst`、`.Variant.MultipleViews` は対応する実入力回帰で、HugeRadialは既存の設定元選択を必要とする。入力runは `Tools/Invoke-OmniGalaxyExternalInput.ps1 -Command verify-sceneview:<scenario>` から実行する。

各runの `TestResults/SceneSweep/Interactions/<Scene>/<RunId>/result.json` が正本。`progress.json` は途中経過であり合格証拠ではない。HEAD、対象ソースの開始・終了ハッシュ、View／Camera ID、Layoutごとのeye・pivot・offset・入力状態、入力要求／応答、ログ範囲を同じRun IDへ保存する。Consoleは消去しない。

`nativeMotion` はUnity標準飛行が計算した速度・使用済み時間と、同じLayout前後のpivotを記録する。`SceneNavigationInput.deltaTime` のgetterは時計を進めるため、計測にも使用しない。Unityの内部メンバーを解決できなければ`nativeMotionCapability=Unavailable`として記録し、例外や再解決を毎Repaintで繰り返さない。Overlay非表示のNative表示では、確認済みのnative並進をLogicalへ一度だけ積算してから表示用pivotへ書く。Camera置換、別所有者によるpivot／姿勢変更、非有限値は採用せず、Camera設定の速度・加速・イージングは変更しない。

3種類の描画エラーに加え、破棄済みCameraのMissingReference、`SceneViewMotion.SetInputVector` のNRE、その他のError／Assert／Exceptionをworker threadも含めて捕捉する。合否は入力完了・画像取得・状態復元後に確定する。Omni入力には適用済みDragと完了診断、Unity標準入力にはbridge成功・MouseDown・3回以上のDrag・MouseUpを要求し、途中で入力所有者が変われば失敗とする。Overlayの公開表示値だけから入力所有者を推定しない。RMB単独は取得済みLogical eyeのraw一致、RMB+Wは姿勢不変のLayout間での前進、両者ともclutch解放とScene cleanを要求する。並進はLogical差分吸収後に観測し、回転丸めだけによる最終eyeの変化を移動成功とみなさない。前提不足・入力証拠不足・製品不変条件・復元失敗は`acceptance`内で分離する。

通常RMBスモークはcanvas内の120物理pixel経路を探索し、Windowsの絶対座標SendInputで3段階に分けて送信する。各段階の実カーソル位置が要求点から1pixelを超えて逸脱した試行は失敗とする。相対mouse countを物理pixelと同一視せず、OSのマウス加速設定は変更しない。境界外へ出て戻る専用Alt+RMB試験の相対入力とは区別する。`.Variant.FlightKeyFirst.AtOrigin.HiddenOverlay`／`.Variant.FlightMouseFirst.AtOrigin.HiddenOverlay` で、Unity標準飛行を原点付近と巨大座標で比較できる。

表示した検証用Viewは作成側がEntity IDと所有マーカーを持ち、Cameraだけを破棄せず`Close()`で閉じる。表示済みEditorWindowに`DestroyImmediate()`だけを使うと、破棄されたScene View／CameraへのIMGUI呼出しがhost側へ残り得るため、EditMode fixtureのTearDownにも同じ規則を適用する。復元が例外になっても他の後始末を継続する。閉鎖後は最大30 Editor updateで所有View消滅、既存Camera生存、3回連続Repaintで新規エラーなし、元のeye・姿勢・投影・Overlay選択・Selectionの復元を確認する。Reload／終了で収束確認を完了できない試行は不合格として保存する。非表示のテスト用ScriptableObjectをOS入力先には選ばない。

`.Variant.Origin.HiddenOverlay`、`.Variant.MultipleViews.HiddenOverlay`、`.Variant.FlightMouseFirst.HiddenOverlay`、`.Variant.FlightKeyFirst.HiddenOverlay` は各操作をUnity標準入力経路で行う。`verify-sceneview:ProductSceneInteractionSmoke.LifecycleState` は全Viewの読み取り専用インベントリを返す。Radial選択や正投影のfixtureが成立しない場合は未実施とし、別条件の成功で置き換えない。Camera帰属のないログは特定Cameraへ断定せず、timelineと照合する。背景だけのPNGを製品Renderer／BRG／Pickingの合格証拠にはしない。

`.Variant.HugeOrthographic` と `.Variant.HugeOrthographic.HiddenOverlay` は正投影RMBの同じeye固定契約を、それぞれOmni／Unity標準入力で検証する。`SceneViewRotationContractTests` は透視／正投影、原点／巨大位置のEditorイベント配送とOrbitコア境界を確認し、`run-camera-combination-regression-tests` に含める。このEditMode試験はAlt＋LMBの実OS入力を代替しない。

`verify-sceneview:SceneViewInputLifecycleProbe.CloseKeyFirst`／`.CloseMouseFirst`／`.CameraRecreateKeyFirst`／`.CameraRecreateMouseFirst` は、所有する検証用Viewへ実Windows RMB＋Dと3回のDragを送り、押下中のGUI終了境界で通常の`Close()`またはScene Viewの`OnDisable`／`OnEnable`を実行する。OSの閉じるボタン操作やDomain Reload試験とは区別する。`TestResults/RmbLifecycle/<RunId>/result.json` に所有View／Cameraの変化、既存Viewへの移動漏れ、入力解放、3回のRepaint、6種類のエラーと復元状態を保存する。浮動ウィンドウは同一Unityプロセス所有のrootと開始時foregroundを確認し、閉鎖後に消滅したHWNDを再照合して偽失敗にしない。

記録には、実行対象、入力条件、現在のrevision、テスト名またはRun ID、結果、未検証項目を残します。固定の過去件数や性能値を閾値にせず、必要な性能目標は対象デモの受入仕様で定めます。

## Terminal SSAO切り分け

`capture-terminal-ssao-comparison` は、ロード済みTerminalSceneのMainCamera設定と現在の描画backendを使い、専用CameraからRenderTextureへOn→Off→Onを取得します。非同期実行の状態は `TestResults/TerminalSsao/latest-isolation.txt`、各Runの条件・指標は `summary.txt` に保存します。コマンドの受付成功や `CAPTURED` は見た目の合格を意味しません。

元のSSAOと同じshaderを保持した複製Featureを、専用Cameraの同期Render中だけ実行時RendererのSSAO枠へ接続します。共有Renderer asset、Pipeline、BRG backendを切り替えません。元Featureとの対照、On復帰、旧URP shaderによる異常再現、Off同士の対照を記録します。検証用slotはURP 17.6のfield契約が一致しない場合に停止します。

出力は1440×520の固定画角で、球・ロゴ、地面の影、左右の奥壁、影外の床を固定ROIとして記録します。球のBall群、台座のStand群、接地床Rendererは、本描画と同じCaptureのCamera行列とRadial情報で個別のGPU ID mask PNGへ描き、各ROI内の物理mesh交点と本描画raw Depthが同じ画素で一致した場合だけ描画証拠にします。接地影ROI内には床の一致画素も要求します。Depth/NormalまたはCamera行列が変わる比較は失敗し、背景だけの一致を合格にしません。EXRはHDR RenderTextureの値を保持し、PNGはCameraのPostProcess済み値をsRGB化します。

比較サンプルは専用CameraのTAA履歴を公開APIでリセットし、jitter位相と履歴条件を揃えます。したがって、この比較はTAAの定常収束やReload直後の全フレームを検証するものではありません。Scene View、Player、他スケール・他backendの成功へ一般化しません。

個別回帰はコマンド末尾の `-standard`、`-radial-one`、`-legacy` で実行します。Standardは専用CameraにRadialCameraを付けず、radial-oneは専用CameraのView Scale（M）だけを1に固定します（写像の S は常に 1）。legacyはこの回帰Runの間だけbackendをLegacyへ変更し、終了・例外・Reloadの後始末で元に戻します。主たるSSAO単独比較とbackend回帰を同一Runの結果として混ぜません。

`capture-terminal-ssao-comparison-ball-reduction` は、ロード済みTerminalの球から前面、ロゴ、真鍮球の元meshとmaterialを、一時的な所有Additive Sceneへ複製して順に描画します。表示Proxyの`Renderer.bounds`を物理位置とみなさず、mesh境界と`RenderPose`から相対配置を求めます。未使用layerで元Sceneの描画を除外し、Cameraの`scene`は通常製品経路と同じdefaultにします。一時Scene、専用Camera、複製materialは結果保存後に破棄し、元Sceneのdirty状態とbackendを復元します。

この分離比較は、固定SH・単一ライトでNative URP Lit、Omni Standard、Radial octave 1／0.01のSSAO On/Offを実描画ロゴの深度差マスクで測り、床と遮蔽物の陽性対照も要求します。反射On/Offは別の一軸比較です。元Sceneの焼成Cubemapを一時Custom Reflection Probeへ参照複製し、物理相対位置とbox設定を保つ診断も行います。ただし元SceneのProbeが選択へ混入した場合は`reflectionProbeVerdict=FAIL_CLOSED_SOURCE_SCENE_PROBE_MIXTURE`と記録し、その反射条件を合格扱いにしません。固定SH・単一ライトは元Sceneのベイク照明を再現せず、分離SceneはLegacy Renderer経路なので、ロゴ輝度をTerminal本体のBRG反射受入値とはみなしません。`Camera.scene`にAdditive Sceneを直接指定したRadial陽性対照はSSAOが作用しない診断条件であり、通常Camera条件の合格へ混ぜません。

`run-lighting-verification-tests` には、所有する非表示Scene Viewの`SingleCameraRequest`で球・台座・床のGPU ID、物理mesh交点と本描画Depth、SSAO On→Off→Onの色・Depth・Normalを照合するGateも含みます。非表示Viewでは通常RepaintによるCamera姿勢同期が起きないため、このテストが所有するCameraだけにScene Viewの論理姿勢を反映します。可視Scene ViewのOS入力、Game View、Playerの受入へ一般化しません。

SSAO導入・Reloadの確認では共有resource参照だけでなく、実行中Featureが保持するshaderとAAO PassのMaterialも検査します。URPの`Create()`は非nullのshader cacheを再取得しないため、Rendererの再生成だけを再接続の証拠にしません。`SingleCameraRequest`の専用Volume stackは要求終了時に元へ戻し、初回の共有stackがnullならURP既定stackへ復帰させます。次の通常Cameraがpost-process depth判定で失敗しないことを限定回帰で確認します。

初回フレームの診断は、隔離Editorの `LightingVerificationSceneBuilder.CaptureTerminalSsaoTemporalBatch` に `-omniTerminalSsaoTemporalIsolated` と `-omniTerminalSsaoTemporalCase=current|standard|radial-one|current-no-taa` を指定して実行します。`-quit` は指定せず、診断側が終了します。`TestResults/TerminalSsao/latest-temporal.txt` とRun別の `summary.txt`、frame 0/1/2/4/8/16のHDR画像、SSAO On–Off差分を確認します。専用Cameraを2台使い、元Scene・Camera・Featureは保存せず復元します。`current-no-taa` は専用CameraだけでTAAを無効にする原因切り分け用対照であり、製品設定を変更しません。起動時のコンパイルを越える復帰は回数と時間を制限し、撮影中のReloadは失敗として止めます。この出力はReload後の実Scene ViewやPlayerの見た目を受け入れた証拠ではありません。

## Terminal性能計測

`Tools/Invoke-OmniTerminalPerformance.ps1` は `Assets/Scenes/Terminal/TerminalScene.unity` のScene View性能を固定条件で採取します。開始前に未保存Scene、compile失敗、相対出力パスを拒否し、`TestResults/TerminalPerformance/<RunId>/` へmanifest、環境、workspace fingerprint、Profiler `.data`、summary、frames、markers、allocations、条件スクリーンショットを保存します。計測前に、Scene canvas上のRenderer画素と空背景画素のOSスクリーン座標を確認し、`RendererScreenX/Y` と `BackgroundScreenX/Y` へ渡します。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File Tools/Invoke-OmniTerminalPerformance.ps1 `
  -RendererScreenX 1200 -RendererScreenY 600 `
  -BackgroundScreenX 1700 -BackgroundScreenY 800
```

正式条件は120 warmup＋600 sampleを3回、正順・逆順・正順で実行します。`SV-04`だけはOverlayを表示したまま計測セッション限定hover停止を使用し、終了、例外、Play Mode遷移、Domain Reloadで通常値へ復元します。`SV-07`は3軸Grid平面だけを停止します。開始・終了のworkspace fingerprintが異なるrunは無効です。

Scene View hover原因を`CONFIRMED`とするには、`SV-03`が`SV-01`より3回ともP50またはP95で1 ms以上かつ15%以上悪化し、`SV-04`で差の80%以上が回復し、専用marker合計がMain Thread差の70%以上を説明する必要があります。修正後は`SV-03`と`SV-01`のP50/P95差を1 ms未満または10%未満とし、修正後P95へ15%または1 msの大きい方を回帰guard bandとして設定します。Standaloneは同じrevisionの`build-performance:Terminal`で生成したWindows 64-bit Development IL2CPP Playerだけを比較対象にします。

Scene View hoverの現行構造では、`Omni.SceneView.Hover.Refresh`は静止中のポインター移動1回あたりごく小さく、視点・Sceneが変わった後の最初の1回だけ全画面IDフレームの描画を含みます。輪郭用の対象単体マスクの描画も同じ`Omni.SceneView.HoverMask.Render`で計測されます。`Omni.SceneView.Pick.Readback`はポインター判定が画素を要求したときだけ現れ、輪郭だけのフレーム更新には現れません。視点操作中（Orbit／Dolly／RMB回転・飛行／Wheel連続入力）は`Hover.Refresh`と`HoverMask.Render`が止まり、Panだけが対象固定の輪郭のため、視点が変わるたびに対象1個分の`HoverMask.Render`を発生させます（全画面IDフレームは描き直しません）。GardenSceneのようにRendererが数千ある場面で、操作中のフレーム時間に`Hover.Refresh`が現れていないこと、静止後の`Hover.Refresh`が1回であることを、Overlay表示のProfiler記録で確認します。診断値は`OmniSceneHover.RefreshCount`（判定回数）と`OmniSelfCenteredRadialGpuPicker.HoverFrameBuildCount`（IDフレームの描き直し回数）と`OutlineMaskBuildCount`（輪郭用マスクの描き直し回数）です。

## 開発用Playerビルドのshader間引き

回帰Player、EarthToMoon、SolarSystemの3つのビルダーだけが、ビルドの間だけ共通の仕組み（`OmniBuildShaderScope`、`Assets/Omni/Core/Editor/Build/`）でShader variantを外します。製品のPlayer Buildには適用しません（利用者のコードが実行時に探すShaderを落とす危険があるため）。各ビルダーは、対象Sceneと、理由つきで追加で残すShaderだけを渡します。

- 残すShaderは`OmniBuildShaderClosure`が資産のパスと理由で求めます（名前は表示用）。理由は次のとおりです。
  - `scene`: Sceneをプレビューで開き、部品が実際に持つ資産への参照（prefabの上書きを反映した値）と、Sceneの直接の依存（skybox、Lighting DataなどScene自体の設定。置いたprefabの資産は除く）を起点に、`AssetDatabase.GetDependencies`で辿ったShader。Sceneファイルから全部辿ると、Scene側で上書きして使っていないprefabの元の値（例: Radialへ切り替えた回帰のTerrainの、元のURP `TerrainLit.mat`）まで数えてしまうため。prefabとの接続（`m_CorrespondingSourceObject`など）は辿らない。Sceneを開けないときはSceneファイルから全部辿る（fail-closed）。
  - `pipeline`: 対象ビルドの品質レベルが参照するURP資産とRenderer Data（2D Rendererは除く。Sceneが参照していれば`scene`）が直接持つShaderと、そのMaterial以外の資源（RendererのPostProcessDataなど）が直接持つShader（Materialは辿らない。既定Material経由でLitなどが戻るため）。URPグローバル設定は、Playerに入る設定（`IRenderPipelineGraphicsSettings.isAvailableInPlayerBuild`）だけを読む。設定stripper（`IRenderPipelineGraphicsSettingsStripper<T>`）を持つ型は、UnityがビルドのデータでPlayerに入れるかを決めるので再現せず残す。Editor専用の設定（`UniversalRenderPipelineEditorShaders`のSpeedTree・Autodesk Interactive、`PostProcessData.ShaderResources`の既定値の写しなど）はRuntimeアセンブリの型でも読まない。さらに、Playerに入っても使わない設定を読まない: 2D Rendererの資源（対象ビルドのURP資産に2D Rendererが無いとき）と、Terrain細部・草のShader（`SkipTerrainDetailShadersWhenNoDetails`で、どのTerrainにも細部が無いとき）。
  - `project-settings`: `ProjectSettings/GraphicsSettings.asset`と`VFXManager.asset`が直接持つShader。
  - `brg-sidecar`: SceneのMaterialに対応するBRG sidecar MaterialのShader。
  - `dependency` / `usepass` / `fallback`: 残すShaderのShaderLab本文の宣言を辿ったもの。`Dependency`は名前だけを読み、`Shader.GetDependency`で解決します（例: URP Terrainの`AddPassShader`／`BaseMapShader`／`BaseMapGenShader`）。Shader Graphの生成Shaderは本文が読めないので、Fallbackは固定の内部Shaderを残します。
  - `runtime-lookup`: 実行時に`Shader.Find`で探すShader。探すコードを持つアセンブリ自身が`[assembly: OmniRuntimeShaderLookup("名前", "理由")]`で宣言し、`OmniRuntimeShaderLookups`が読み込み済みのアセンブリから集めます（製品が検証などの他アセンブリのShader名を持たないため）。コード中の`Shader.Find("...")`の文字列が、そのファイルのアセンブリの宣言に含まれることは、テスト（`OmniRuntimeShaderLookupsTests`）が検査します。
  - `extra`: ビルダーが理由つきで足したShader。
- 回帰Playerだけ、ビルドするSceneの全Terrainの`TerrainLayer`が4以下のとき、Terrain Shaderの`AddPassShader`（層が5以上のときだけ使う追加Pass用Shader。URP原本とRadial forkの両方）を残しません（`OmniBuildShaderRequest.SkipTerrainAddPassWhenLayersUpToFour`。Sceneを開いて層の数を読み、Terrainが無い、または5層以上が1つでもあれば残す）。層を実行時に足すSceneでは使えません。回帰の固定物は層が0です（`report-shader-closure`で、Add Passが2個外れることを確認済み）。
- 3つのビルダーは、どのTerrainにも細部（detail prototype）が無いとき、Terrain細部・草のShader（URPグローバル設定の`UniversalRenderPipelineRuntimeTerrainShaders`）を残しません（`OmniBuildShaderRequest.SkipTerrainDetailShadersWhenNoDetails`。Terrainが無いときも残さない）。Terrainや細部を実行時に足すSceneでは使えません。
- 目録（元 ↔ Radialの対応）の対応先は残しません（2026-09-29の判断。以前の`catalog-pair`を廃止）。目録で元とRadialを切り替えるのはEditor専用の`Omni.Converter`だけで、Playerには切り替えが無いためです。URP原本のShaderも、Sceneが実際に使えば`scene`で残るので、URP標準のTerrainを使うSceneは壊れません。なお目録（`Assets/Omni/Core/Radial/Resources/OmniShaderCatalog.asset`）はResourcesにあり、目録の全Shaderを収録の正本としてPlayerへ入れます。開発用ビルドでは、残す集合に無いものはvariantを空にするのでコンパイルされません。
- 版が合わないとき: 目録の`UnityVersion`／`UrpVersion`が今のUnity／URPと一致しない、または目録が無いときは、**何も外さずに**警告を出します（除外は最適化であり、正しさの条件ではないためビルドは止めません）。目録はこの判定にだけ使います。
- `Hidden/`の扱い: どの理由にも当たらない`Hidden/`のShaderは、`StripUnclassifiedHidden`がfalse（`OmniBuildShaderRequest`の既定）のとき外さずにログへ出します。3つのビルダーはすべてtrueです。回帰Playerは、前回のビルドでコンパイルされた`Hidden/`の109個のうち107個が理由を持ち、残る2個（`Hidden/Omni/EditorGridDepth`、`Hidden/VoxelizeShader`）がEditor専用であることを`report-shader-closure`で確認しました。デモ（2026-09-30）は、censusで理由なしに残っていた9個が、Terrainの無いSceneでのURP原本のTerrainと細部・草、Editor専用の2個、Shader GraphのFallbackだけであることを確認しました。同じ判断で、デモが手書きで残していたURP Lit/Unlit、Radial Unlit、`Custom/StencilOnly`もやめました（Playerに変換が無く、実行時に既定の材質を使うコードも無い。使うならSceneか`runtime-lookup`の理由で残る）。
- デモ（EarthToMoon、SolarSystem）は、ビルドの間だけ URP 資産の Forward の Renderer を Forward+ にします（`OmniForwardPlusOnlyBuildScope`。カメラが Forward の Renderer を使う Scene では止まり、終わったら元の設定へ戻して保存します。戻すときは Renderer を資産パスから読み直し、戻せない Renderer があれば、戻せた分を戻してから LogError と例外でビルドを失敗させます。CosmicScale の preloadedAssets の戻しも同じ作り）。回帰 Player は Forward と Forward+ の両方を検証するので使いません。
- 外した数と、残した理由別の数は、ビルドの最後にログへ出ます。長いビルドは呼び出し側の待ち時間（1,800秒）を超えても、Editor内では続きます。完了は`Logs/Editor.log`の`Build Finished`で判定します。

## Earth2 の検証

設計と実装の状態は `DevelopmentDocs/Plans/0.2.0/Earth2Design.md`。命令は `Tools/Invoke-OmniOpenEditorCommand.ps1` で、共有 Editor で Play 中でないことを確かめてから流す。

- 場面: `build-earth2-scene`(`Assets/Omni/Demos/Earth2/Earth2.unity` と材質を作り直す。保存していない Scene があれば始めない)。
- 試験: `run-earth2-tests`(区画の選び方・境目の決まり・float の精度・高さの式・GPU と CPU の高さの一致。約 10 秒)。名前で絞るときは `run-earth2-tests:Omni.Earth2.Tests.<クラスかメソッド>`。
- 撮影: `capture-earth2:<出力フォルダー>|<姿勢>|<太陽>|<選択>`。姿勢は `名前=緯度,経度,高度km,向き,俯角;...`(省くと飛行の道筋の 6 つ)。選択は `mode=normal|tiles|gaps;size=2560x1440`。終わりは `report.txt` の `exit=` の行。
  - `mode=gaps`: 地表を真っ白・背景を黒にし、空・後処理・画面のぼかしを止めて、球に当たるはずの画素のうち黒い画素(区画の境のすき間)を数える。合格は全部の姿勢で `gaps=0`(`exit=0`)。
  - `mode=tiles`: 区画の色分け(段で色相、区画ごとに明るさ)。
- 飛行の測定: `Temp/Earth2FlightMeasurement.request` を置いてから `run-earth2-tests:Omni.Earth2.Tests.Earth2FlightMeasurement.FlightFrameTimes`。Play で決まった飛行(約 60 秒)を通し、区間(高さ)ごとの 1 フレームの時間・GPU の時間・地表の描く段の GPU の時間・区画の数を `TestResults/Earth2Flight/` に書く。画面の大きさは Game View の今の大きさ(結果に書く。目標の確認は 2560×1440)。
  - 印の中身で比べる設定を変えられる(行ごとに `split=2`、`debug=tiles`)。測ると印は消える。
  - 印が要る理由: `[Explicit]` だけでは、まとめて流す試験の実行(`run-earth2-tests`)に混ざって Play が動いた(2026-11-22。今の Earth の `EarthFlightGcMeasurement` も `run-earth-tests` に混ざって動く)。
- Player の測定: `build-earth2-windows`(Earth2.unity だけの Windows の Player を `Build/Earth2/Windows/Earth2.exe` へ。約 3 分。D3D12 だけ・品質 PC High・スクリプトは Mono。設定はビルドの後に戻す)。測るときは `Earth2.exe -screen-width 2560 -screen-height 1440 -screen-fullscreen 0 -earth2Measure <出力の名前>` で起動すると、決まった飛行を記録して `<出力の名前>.txt`・`.csv` を書いて終わる(画面付きの起動は前面を取るので、利用者に確かめてから)。目標の確認(60 fps)は Player の値で行う(Editor では定期の処理で重いフレームが混ざる)。
- 毎回、`Logs/Earth/flicker-editor6.log` のエラーと警告を確かめる(Unity のライセンスの通信・Account API の警告は環境に由来)。
