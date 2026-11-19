# Decal の表示切り替えと生成物の寿命

## 背景と観察

対数への切り替えが 614.513 秒だった回には、孤立生成物の調査に 301.178 秒、Decal のベイク資産のインポートに 0.007 秒を要した。全体時間の残りの原因は未確定。当時は標準表示への復帰でシーンのベイク参照が外れると、次回の対数表示で「ベイクデータなし」として再ベイクしていた。

別の表示回帰では通常の Game View の標準列が8回とも青0画素で、別撮りは34,515画素だった。原因は未確定。[欠落と対照の記録](../VerificationArtifacts/DecalHypotheses.md)

## 引き継ぐ仕様と変更の順序

[前回の所有権の設計](20261118-near-patch-material-ownership.md)にあるカメラ別の写像、物理 Bounds、代理床の投影、URP の共有 manager 再生成時の再登録を生かす。3列の深度は D24S8。未保存シーンと手動で開いたシーンを保護する。

| 工程 | 変更 | 次へ進む条件 |
| --- | --- | --- |
| 基準固定 | 既存の失敗画像と正常画像を判定し、単独撮影と切り替え回帰の両方に反映 | 別撮りが成功しても失敗例を棄却し、正常例を通す |
| ① 整理 | アセットの削除・移動・対応表変更をまとめ、Editor が空いたときに既存 Sweeper で参照を再検査する | 切り替え内の全件探索が0回で、未保存の参照先と判定不能な候補を保持する |
| ② ベイク | 設定・物理入力の有効性を検査し、生成済みデータをシーンに再接続する | 同一入力で資産の書き込みと再インポートが0回、同じ Mesh の Bounds 変更で再ベイクする |
| ③ 表示 | 接続世代を各カメラ、描画先、パネルへ対応付ける | シーン切り替えとパネル再生成後に全列が現在の世代になる |
| ④ 欠落時の観測 | 通常表示の最初の失敗時に画面、描画先、床・投影の計測値を保存する | 再描画する前の同一フレームの証拠が残る |

各工程を独立して検証した後、シーン順、Renderer、カメラ・Shader の往復と Play 復帰を通す。表示欠落の原因調査と性能改善の合否は別々に記録する。未再現時は元の失敗を保持する。

## 合意状態

2026年11月19日に段階実装と回帰条件を合意した。

## BRG の Shader 往復と描画証跡

初期 Lit、中間 Unlit、復帰 Lit の HDR・実深度を先に保存する。独立 ID 描画で求めた床領域内で各段の赤・緑、有効深度、市松と深度の重複を評価し、床の存在を確認してから復帰差を判定する。対象カメラの描画開始時の Renderer、BRG の提出状態、保存した画像を段ごとに結び付ける。明示実行の Frame Debugger 診断では実パスとキーワード・深度状態を採取する。個別イベント選択などによる後続描画は別の証跡に保存し、通常回帰の欠落を保持する。

既存の Editor コマンド `run-verification-editmode-tests:Omni.Verification.Tests.DecalVerificationSceneTests.SurfaceChecker_BrgReturnsToSameImageAfterShaderChange` で通常回帰を実行する。実イベントが必要な場合は末尾を `SurfaceChecker_BrgRecordsShaderRoundTripDrawEvents` に替える。診断では一時コピーの Forward+ Renderer で Depth Priming の Forced と Disabled をそれぞれ取得する。再描画で取得したイベントは `selected-replay` として保存し、完全描画に戻した後に色と実深度が一致することを照合する。

元の Decal fixture と同じ URP 資産・Renderer のままで Frame Debugger を有効にする場合は、末尾に `SurfaceChecker_BrgRecordsOriginalPipelineDrawEvents` を指定する。この経路は深度設定の切り替えを行わず、診断時の資産の複製による影響を切り分けるために使う。

`TestResults/DecalBrgRebuild/<RunId>/` に各段の画像、`*-brg.json`、`floor-presence.json` を保存する。床の集計領域は目印の ID マスクを除く。診断では条件別サブフォルダーに `*-event.txt` と再描画の PNG を追加する。

## 基準固定の結果

保存済みの欠落回では撮影コマンドと外側の回帰は失敗していたが、同じ撮影の `result.txt` が別撮りの結果だけで合格になっていた。通常表示の合否と別撮りの投影の合否を個別に記録し、どちらかが失敗すれば撮影全体を失敗にする。保存画像を用いた Unity Edit Mode の2件が合格。標準列の青画素は欠落例0、対照142,817、別撮りは両方34,515。PowerShell の回帰でも各画像の結果は失敗／成功だった。[固定した画像](../VerificationArtifacts/DecalCaptureReplay/README.md)・[Unity の試験結果](../../TestResults/DecalSwitchDesign/20261119-stages/00-display-replay.xml)

## 整理の実測

元アセットの削除を通知した実 Editor では、対応する一時生成物を1件検出し、保存先と未保存の参照を再検査してごみ箱へ移した。候補1件の参照検査に全体のパス列挙を1回使い、保守処理に18.722秒かかった。起動中の Editor で後から実行する保守処理にも、この検査の負荷は残る。未保存シーンや Prefab Stage が候補を参照する場合、判定できない場合、確認後に同じパスの資産が置換・変更された場合を含む15件が合格した。[実 Editor の計測](../../TestResults/DecalSwitchDesign/20261119-stages/01-live-idle.json)・[参照保護の試験](../../TestResults/DecalSwitchDesign/20261119-stages/01-orphan-sweeper-final.xml)

ロード済みシーンと Project の2範囲、自動付与モードの初期状態2種類を組み合わせ、各条件で標準と対数を2往復した。4条件すべてで往復中の孤立生成物の全件探索が0回だった。一時カメラの撤回、既存カメラの無効化、材質の復元も確認した。試験が使う Renderer Feature は材質収集の入力で指定し、プロジェクトの QualitySettings を保持する。[切り替え試験](../../TestResults/DecalSwitchDesign/20261119-stages/01-switch-matrix-verified.xml)・[区間計測](../../TestResults/DecalSwitchDesign/20261119-stages/01-summary.json)

## ベイクの再接続

標準表示への復帰時にシーンのベイク参照を外す。対数表示へ戻すときは Scene GUID で登録済みのベイクを引き、現行スキーマと BVH、RadialCamera の設定、Renderer の永続 ID と Entry 順、Logical 姿勢、物理 Bounds、Mesh、静的フラグ、カメラ可動領域を照合する。一致したときはシーン内の対応表を再接続する。旧ハッシュや不一致、照合できない入力がある登録候補は再ベイクする。Manager の Loaded Scenes では未登録シーンの初回ベイクを手動で行う。

実 Decal では、同じ Receiver のオブジェクト ID と対数 Shader を確認した。初回は5体が対象だった。復帰後は BRG が Receiver を恒久抑止し、Legacy warp の対象が4体になった。ベイク収集に BRG 所有下の元 MeshRenderer を含めたことで、描画の所有権が移る前後で物理入力の5体が一致した。明示的に warp 除外された対照 Renderer の除外も、独立した試験で確認した。[Receiver の所有権の観測](../../TestResults/DecalSwitchDesign/20261119-stages/02-receiver-ownership.json)・[物理入力の試験](../../TestResults/DecalSwitchDesign/20261119-stages/02-physical-input.xml)

修正前は同じ Mesh の物理 Bounds を変更してもハッシュが一致した。修正後は表示用 Bounds の上書きでハッシュが安定し、物理 Bounds の変更を検出した。独立試験では同じ Mesh の物理 Bounds の変更で再ベイクした。無変更の復帰では同じベイク資産と Renderer 順を再接続し、ベイク資産と Registry のバイト列・更新時刻が一致した。実 Decal の往復でも再接続を確認した。ベイク資産と Registry の再インポートは0回、投影は標準列・対数列とも89,548画素で、各表示の往復後の画素分類差は0だった。床のみの対照は228,916画素で投影0画素だった。[修正前の失敗](../../TestResults/DecalSwitchDesign/20261119-stages/02-same-mesh-red.xml)・[Logical ベイクの回帰10件](../../TestResults/DecalSwitchDesign/20261119-stages/02-migration.xml)・[実 Decal の往復](../../TestResults/DecalSwitchDesign/20261119-stages/02-decal-verified.xml)・[Garden の回帰9件](../../TestResults/DecalSwitchDesign/20261119-stages/02-garden.xml)

## 表示の接続世代

`3Cameras` の接続でシーンマスク、Projector 登録、カメラ選択、不要になった共通シーンの解放、BRG の保留変更を反映する。Edit Mode では標準・対数・CPU の描画を行ってから対象、3つのカメラ、RenderTexture と出力パネルを同一世代として公開する。パネルだけを再生成したときは同じ世代の描画先を新しい Image に接続する。取り外し済みの UI ツリーへの書き込みは UI Toolkit の例外を起こしたため、接続中の要素だけを解除し、古い管理参照を手放す。

Unity の Decal → SixWay → Decal で、実際のカメラと Image の描画先、各列の前景、旧世代の解放を確認した。世代は 2 → 3 → 4、同じカメラ構成でのパネルの版は 1 → 2 → 3。別の試験では欠落した共通シーンの名前を1回報告し、未保存シーンを保持した。初回に標準 RT が単色になる事例は[別記録](../VerificationArtifacts/DecalHypotheses.md#2026-11-19-最初の比較世代で標準の描画先が単色になる)に残した。[パネル再生成の回帰](../../TestResults/DecalSwitchDesign/20261119-stages/03-release-panel.xml)・[共通シーンの所有権](../../TestResults/DecalSwitchDesign/20261119-stages/03-scene-ownership.xml)

## 最初の欠落フレームの保存

通常の Decal 比較では、表示可能になった世代で最初に読めた Game View を採点する。各列で緑の床と青い投影を別々に計数し、どちらかが欠けるか、表示 Image とカメラの描画先が一致しなければ失敗とする。観測できない値には理由を付ける。失敗時は同じ呼び出し内で画面、3台のカメラの描画先、実際の Image の参照先を保存する。それぞれの ID、接続世代、パネル版、Editor 時刻と画素数は `game-view-decal-first-failure.json` に記録する。後続の別撮りは独立した合否を持ち、最初の不合格を保持する。CPU はこのサンプルで床・投影の配置と色を比較するために使う。

実 Editor の対照では標準の Image だけを黒いテクスチャに交換した。標準列の Game View は緑0・青0。同じ時点の標準カメラの描画先は緑26,326・青34,515で、Image はカメラと別のテクスチャを参照していた。参照を戻した直後は2つの ID と画素が一致したが、最終画面はまだ緑0・青0だった。シーンを開き直した新世代では緑108,678・青142,817となり、最初に保存した JSON のバイト列は同じだった。この人為的な故障は切り分けの実証に使った。11月18日の自然欠落の標準列は暗色、注入した標準列は黒で、原典の内部状態は記録されていない。[実機試験5件](../../TestResults/DecalSwitchDesign/20261119-stages/04-verified.xml)・[注入中の参照と画素](../../TestResults/DecalGameViewEvidence/20261118-183504-635-d79e708769d74b26bc9136f1d3de6fbc/injected/game-view-decal-first-failure.json)・[参照を戻した直後](../../TestResults/DecalGameViewEvidence/20261118-183504-635-d79e708769d74b26bc9136f1d3de6fbc/immediate/game-view-decal-first-failure.json)・[新世代の画面](../../TestResults/DecalGameViewEvidence/20261118-183504-635-d79e708769d74b26bc9136f1d3de6fbc/restored/game-view.png)

## シーン切り替えと処理時間

元の3シーン順、サンプル再生成、再生成後の往復、別 Renderer からの復帰、Play、Edit 復帰を開いている Editor で順に実行した。最初に表示された Game View の6枚を全 RGBA で比較し、差は0画素だった。カメラ A → B → A の別試験では3列とも途中の B で1,536画素が変わり、A に戻したときの差は各0画素。カメラの実深度を使う往復も合格した。6段階中の Unity Console に警告・エラー・例外は0件。ライセンスサービスの HTTP 404 が1件あった。[6段階の結果](../../TestResults/DecalSwitchDesign/20261119-stages/05-live-integration.json)・[全画素比較](../../TestResults/DecalSwitchDesign/20261119-stages/05-image-comparison.json)・[カメラの画素差](../../TestResults/ComparisonCameraRoundTrip/20261118-183707-792/pixels.txt)・[実深度](../../TestResults/DecalSwitchDesign/20261119-stages/05-camera-depth.xml)・[Console](../../TestResults/DecalSwitchDesign/20261119-stages/05-live-console.json)

同じ入力を再接続した Decal の切り替えは9.766秒で、そのうちベイク区間は0.001秒だった。別の Forward+／BRG の回では、全件整理が動かなくても全体614.320秒、シーン材質準備581.462秒、ベイク24.527秒、Renderer 資源準備5.224秒を記録した。後続の同じ試験の切り替えは7.990秒だった。材質準備内のどのアクセスが差を生んだかは未確定。[切り替え全体と区間別の実測](../../TestResults/DecalSwitchDesign/20261119-stages/05-performance.json)

試験の初期版は既存材質の Shader に影響した。SolarMotionBlur 材質を試験前の SHA-256 と一致する状態に戻し、回帰から実プロジェクトの資産を分離した。初期版が触れた未追跡の Untitled.RadialBake.asset は元の内容を特定できず保持した。[初期試験の影響と復元記録](../../TestResults/DecalSwitchDesign/20261119-stages/01-matrix-side-effects.json)

## 材質準備に含まれていた参照元探索

材質準備の成功時にも、エラーの説明で参照元を示すためにプロジェクトの全 Scene と Prefab に対し再帰的な依存検索を行っていた。適用計画、材質の切り替え、Decal の変換可否はこの一覧を使用しない。通常の切り替えとその確認画面はロード済みの対象で計画を作る。準備が停止した場合と公開 API で詳細を要求した場合は、保存済み Prefab を含む参照元を従来どおり返す。診断時の全体探索は既存タイマーの `projectMaterialUsages` に記録する。[実装](../../Assets/Omni/Core/Converter/OmniMaterialShaderSwitchService.cs)・[同じ保存済み Prefab による3経路の回帰](../../TestResults/DecalSwitchDesign/20261119-stages/06-material-usage.xml)

実 Decal の無変更の切り替えで、材質準備は8.613秒から0.055秒、全体は9.766秒から1.505秒になった。ベイクはいずれも0.001秒で再インポート0回。実 Forward+／BRG の Shader 往復でも、同じ元 URP 資産で材質準備6.250秒から0.121秒、全体7.310秒から1.938秒。これらは同じ Editor の後続実行で、先に記録した614.320秒のときとディスク状態は揃えていない。元の低速回すべてをこの探索に割り当てることはできない。[区間別の比較](../../TestResults/DecalSwitchDesign/20261119-stages/06-material-timings.json)・[床・Decal の画素とインポート数](../../TestResults/DecalMatrix/20261118-191714-638-order/counts.txt)・[4条件の往復](../../TestResults/DecalSwitchDesign/20261119-stages/06-switch-matrix.xml)

## Forward+／BRG と利用者の品質設定

同じ Material の Lit → Unlit → Lit を、Decal fixture が指定する Forward+ Renderer で描画した。各段で実際に提出された BRG コマンドの材質 ID を照合する。最初の実行では初期 Lit が床の深度だけを出し、復帰後は床の深度も欠けた。後続の元資産での実行は画像・実深度とも復帰差0。APV L1 の有無と一時 URP 資産の有無について個別に対照を取り、欠落を十分に説明できなかった。BRG の失敗回と再試験の両方を残す。[仮説と測定](../VerificationArtifacts/DecalHypotheses.md#2026-11-19-forwardbrg-の床の色と-shader-往復後の深度)・[最終の GPU Shader 往復](../../TestResults/DecalSwitchDesign/20261119-stages/06-brg-real-shader.xml)

試験中に QualitySettings の現用品質レベルだけがユーザーの PC_High_APV から Lunar 比較用 URP に書き替わった。ディスク上の元ファイルを復元した状態で、比較シーンを離れ、一時パイプラインの所有者が0でも、メモリには比較用の GUID が残っていた。同じテストを実行すると、このメモリの値を再び保存した。元ファイルの SHA-256、品質レベル、双方の GUID を照合してメモリの値も元に戻すと、中立シーンと Lunar から開始したライトマップ試験、未保存の変更を含むシーン切り替え試験を通じて元ファイルの全バイトが一致した。最初にメモリの正本を失った契機は未確定。[修復前](../../TestResults/DecalSwitchDesign/20261119-stages/06-quality-before-repair.json)・[修復直後](../../TestResults/DecalSwitchDesign/20261119-stages/06-quality-repair.json)・[実行ごとの照合](../../TestResults/DecalSwitchDesign/20261119-stages/06-quality-native-states.json)

## 生成検証の出力先と最終確認

ライトマップを保持する生成試験の成功側が、利用中の Decal fixture と Octave Demo 全体を再生成していた。現在は試験が所有する一時フォルダに2本の Scene を生成する。通常のビルダーと同じ加算・保存・GUID 保持・ライトマップ復元を通し、材質は既存の入力を読み取る。元の両 Scene と関連するテクスチャ・材質の GUID とバイト列、一時出力の GUID、一時 Scene 内の未保存編集とライトマップを試験の終了時に照合する。[隔離後の試験](../../TestResults/DecalSwitchDesign/20261119-stages/07-preserve-recovered-fixtures.xml)

初期試験で再生成した2本は、同じ時点の Git チェックポイント2個から元のバイト列を回収した。固定 fixture は作業前の SHA-256 と一致し、両方の meta も元と一致した。回収した原本のままで上の隔離試験とベイク再接続を確認した。Untitled.RadialBake.asset の現行データは11月4日に保存されていた同一 GUID のバックアップと SHA-256 が一致する。こちらは今回の最初の試験直前のハッシュを持っていない。[2本の復元証明](../../TestResults/DecalSwitchDesign/20261119-stages/07-fixtures-restored.json)・[復元した原本でのベイク試験](../../TestResults/DecalSwitchDesign/20261119-stages/07-recovered-real-bake.xml)

最終のシーン切り替え6段階もすべて合格した。回帰スクリプトは実行前に Scene 構成、選択、Scene View を保存し、終了時に比較で扱った状態を復元する。新しい手動シーンや未保存編集が見つかった場合は現状を保持する。元の条件に到達する順序で BRG の別試験が失敗した事例は、再試験の合格と合わせて[仮説3](../VerificationArtifacts/DecalHypotheses.md#2026-11-19-forwardbrg-の床の色と-shader-往復後の深度)に残した。[最終の6段階](../../TestResults/DecalSwitchDesign/20261119-stages/07-live-integration.json)・[最終状態](../../TestResults/DecalSwitchDesign/20261119-stages/07-final-state-verification.json)
