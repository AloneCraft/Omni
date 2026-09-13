# Omni 回帰で判明した「抜けテスト」一覧

更新日: 2026-09-02

## 目的

この文書は、実装が部分的には正しく見えたために、ユーザーが実際に行う操作の回帰を見逃した事例を記録する。
単体テスト、内部状態、論理座標、静止画のいずれか一つだけを、実操作の代替証拠として合格にしない。

## 合格判定の原則

1. ユーザーが報告した入力は、同じ入力デバイスイベント列で再現する。`Selection.activeGameObject`などによる状態の直接設定で代替しない。
2. 「内部値が変わった」と「GPU画像が変わった」と「操作対象が確定した」を別々に検証する。
3. Scene View、Game View、Player Buildは別経路として扱い、一つの成功から他を推定しない。
4. 性能改善では、機能テストに加えて対象Scene・対象設定・固定操作経路のp95とManaged GCを測る。
5. Build設定はInspector表示やEditorタイトルから推定せず、実BuildのGraphics APIとログを確認する。
6. 変更した経路と同じ入口を通らないテストは、補助テストであって実機回帰テストではない。
7. 画像差分テストは、比較前の両画像に対象オブジェクトが描画されていることを先に確認する。背景だけの同一画像を機能維持の証拠にしない。
8. 明示的なテスト名フィルターを使う回帰スイートでは、テスト追加時にフィルターも更新し、実行件数または結果XML内の完全修飾名で実行を確認する。
9. `isCompiling == false`だけをコンパイル成功の証拠にせず、変更後に発生した最新の`Tundra build success`が、最新の`error CS`より後であることを確認する。
10. 同じ不具合分類が2回発生したら、局所パッチを止めて正本・所有権・generation・無効化・再構築境界の設計レビューを行う。
11. 通常反復は対象Gateを30秒以内に保ち、全回帰・Player Build・総合runnerはマイルストーンまたは最終境界だけで実行する。
12. 進捗報告は必ず`完了タスク/全タスク`、直近の実測時間、残り予測時間、前回予測との差を含める。

## これまでに発生した抜け

| ID | ユーザーが遭遇した回帰 | 抜けていたテスト | 合格と誤認し得た代替確認 | 今後必須の回帰テスト・証拠 |
|---|---|---|---|---|
| G-01 | Omni Managerで「対数レンダリング」をクリックしても選択できない | 実際のラジオクリックから状態確定まで | `RadialRenderingSwitch.Scan()`結果、変換Material数、直接API呼び出し | 実クリック後のラジオ選択、表示モード、再走査回数、クリック中の`Unreliable`非上書きを同時確認 |
| G-02 | `Repaint()`頻発でOmni Managerが操作不能になる | 連続Repaint中の走査回数とRepaint要求回数 | 1回のScan結果が正しいこと | 無効化なし100 Repaintで走査1回、同一Editor updateの通知集約、状態不変時Repaint 0回 |
| G-03 | GardenでカリングON時にScene View／Playが極端に重い | 実Scene、カリングON、継続移動中のフレーム時間 | 可視判定の単体テスト、カリングOFF時の軽さ、静止フレーム | Garden固定飛行経路でwarm-up 300＋計測1,000フレーム、総frame p95、Managed GC、対象Profiler markerを保存 |
| G-04 | BRG高速化後、GalaxyのScene Viewでオブジェクトが表示されない | BRG所有後の実GPU画像 | BackendがActive、resident数、visible ID／draw command数が正 | 元Renderer抑止とBRG packetを確認したうえで、Scene View GPU capture内に対象が存在すること |
| G-05 | XYZギズモが縦長に変形する | ギズモの画面形状と縦横比 | カメラ姿勢、論理Quaternion、ハンドル座標だけ | Scene View画像からX/Y/Z軸の画面長・縦横比を測り、移動・回転・選択後も上限内であること |
| G-06 | Moon選択後のホイールで論理座標は変わるが見た目が変わらない | 入力前後の実GPU画像と見かけサイズ | OverlayのLogical座標が変化、カメラ状態が変化 | `GalaxyWheelGpu`: 入力前後画像差、Moon見かけサイズ増加、逆入力で復元、BRG packet有効を一続きで確認 |
| G-07 | 見えているMoonをクリックしてもHierarchyで選択できない | Scene View上の実左クリック | `Selection.activeGameObject = moon`で先に選択してからホイール検証 | 選択解除→Moon投影位置へ`MouseDown`/`MouseUp`→前面に描画されたMoon階層が選択されること。重なった背面Moonとの参照一致は要求せず、BRG所有・WarpExcluded状態のまま成功させる |
| G-08 | Scene ViewではカリングOFFで軽いが、Play中は依然重い | PlayerのカリングON/OFF双方の同一経路計測 | Scene Viewだけの体感、Editor profilerだけ | Development Playerで同じ飛行経路を計測し、ONを性能保証、OFFを診断値として別記録する |
| G-09 | Garden BuildがShader variant compileを約4時間継続 | Shader処理開始前のStrip設定とvariant上限 | Build開始成功、URP設定assetの見た目 | Strip無効はBuild前失敗、8,193/累計100,001で早期失敗、実BuildログでTarget/Shader/Pass/Stage/件数を確認 |
| G-10 | DX12前提の検証が別Graphics APIで走る疑い | Build対象Playerの実Graphics API | Unity Editorタイトルの`<DX12>`、PlayerSettingsの一時値 | BuildログにD3D12のみ、D3D11 shader compileなし、成功・例外の両方で元設定復元を確認 |
| G-11 | Preview／一時Materialを通常Scene Materialと誤認してラジオ状態が解除される | Preview、DontSave、一時非asset Materialが混在するEditor lifecycle | 安定した1フレームのMaterial一覧 | Preview／DontSaveを除外、通常Sceneの非assetだけ警告、`Unreliable`が直前の信頼状態を上書きせず再試行2回で停止 |
| G-12 | GPU画像テストが星空だけを2枚取得し、BRG対象を撮れていないのに操作結果を評価する | 比較画像内に対象Rendererが実在すること | BRGのresident／visible／draw command数、背景画像どうしの差分 | 対象専用ID／マスクまたは既知の画面領域で対象画素を検出してから画像差分を行う。対象0画素なら比較前に失敗させる |
| G-13 | Moonが選択済みでもScene Viewに選択輪郭が出ない | 選択後の次Repaintでの実輪郭画素 | `Selection.activeGameObject`、投影線分の内部計算、高密度簡略Mesh生成 | BRG所有・`forceRenderingOff`のMoonを実クリックし、境界グリッド後の同一描画入口から不透明輪郭線が画面内へ出ること |
| G-14 | 何もない場所をクリックしてもMoonの選択が解除されない | GPU PickerとUnity Picking双方が空の実MouseDown/MouseUp | nullを直接適用する単体テスト、Picker一時失敗を空振り扱い | `Hit / Miss / Unavailable`を区別し、修飾キーなし実`Miss`だけがSelectionを空にし、`Unavailable`と修飾キー付き`Miss`は維持すること |
| G-15 | 安全域面より奥の対象へ半透明色が合成されない、またはカメラ内外で結果が逆転する | Radial深度を共有した境界面と対象の実GPU画素 | Shader文字列、境界面の存在、単独Alpha式 | カメラ内／対象外、カメラ外／対象内、対象が面より手前の3配置をUnity／Legacy／BRGで撮り、対象存在確認後に期待Alpha色と比較する |
| G-16 | 選択後Fを押しても対象へ近づかない、Overlay非表示時に動かない、2回目Fが別距離にならない、または1回のFが複数入口で二重適用される | Scene Viewへ届く実`KeyDown(F)`からGPU表示まで | Focus API直接呼び出し、Logical Pivotだけの変化、Overlay表示時だけの確認 | Overlay表示／非表示でMoonへ実F入力し、1回目は全体包含、2回目は近距離・見かけ径増加、3回目は遠距離へ復帰させる。各入力で`FocusFrameApplied`が1だけ進み、中心誤差4px、表面距離、選択・回転維持、入力なし10 Repaintで距離不変を確認する |
| G-17 | 安全域面の縁と安全域線が、特に境界近傍で分離する | 同じ実GPU画像上の面色境界と線中心の最大画面距離 | 面数、線数、別々の投影単体テスト | 面・線が同じ8隅とRadial写像を共有することを固定し、内側／外側／境界近傍で最大誤差1px以下を測る |
| G-18 | Galaxyだけで検証して失敗原因がLogical、Radial、GPU Picking、キャッシュ、BRGのどこか特定できない | S00からS05へ同じ操作契約を順に通した最初の失敗段階 | Galaxy単独の成否、内部APIだけの単体テスト | `OmniInteractionTestScenes.md`の6 Sceneを順に実行し、各段階でHit/Miss、輪郭、F、安全圏合成を同じ証拠形式で確認してから実Galaxyへ進む |
| G-19 | `GalaxyWheelGpu`が合格していたのに、利用者の実クリック・ホイールでは選択も接近もできない | 検証自身が`SceneView.SendEvent`と`OmniApproachDriver.ApplyApproachStep`を直接呼び、Windows入力経路を通っていなかった | 内部Eventの配送成功、論理座標と画像差分 | Unity外プロセスの`SendInput`をJSON nonceで同期し、前面Window・Scene View物理矩形・対象投影位置・受信イベント・次Repaint・対象ID画素まで同じ操作で確認する |
| G-20 | 外部入力応答後に検証が無期限で停止し、原因が残らない | JSON読込と完了callbackを同じ`catch`で囲み、callback例外を「書き込み途中」と誤認して握り潰した | response JSONの存在、外部`SendInput`成功 | JSON parseの例外範囲とcallback実行を分離し、callback前にpendingを解放する。所有state machineに独立watchdogを設け、callback例外の伝播・pending解除を単体テストする |
| G-21 | BRGの可視packetは出ているのに、対象Scene Viewのpacket更新を検証できず表示停止と誤診する | BRGの`viewID`をCamera ComponentのEntity IDではなくCamera GameObject IDと比較した | 最後に処理された別Cameraのpacket、総cull回数 | `RadialBatchViewKey`、publish、registry、診断照合の正本をCamera Component Entity IDへ統一し、複数Cameraのper-view ringで対象Viewのsequenceを確認する |
| G-22 | Moonが大きく表示された正常状態を「対象画素なし」と誤判定する | 中心円と周囲annulusの色差を対象存在の代用にし、annulusまでMoonで覆われる配置を想定していなかった | 小さなMoonでだけ成立する円形ROI heuristic | GPU Pickerの対象Instance IDマスクと同一フレームのカラー画像を画素単位で相関させる。大きな対象がannulusを覆う失敗例を固定テストにする |
| G-23 | BRG再構築後、culling sequenceが小さく戻り「更新されていない」と誤判定する | sequenceをbackend世代と組にせず単調増加と仮定した | 再構築前後のsequenceだけの大小比較 | backendの有効化・置換・解放ごとに世代番号を進め、同世代はsequence増加、別世代は新世代かつsequence正値として判定する |
| G-24 | 回帰テストを追加したのに通常のGalaxy回帰コマンドでは実行されない | `run-galaxy-interaction-regression-tests`が完全修飾名の固定配列で、新テスト名を追加していなかった | テストソースの存在、別スイートの合格件数 | テスト本体と明示フィルターを同じ変更で更新し、件数増加と結果XML内の完全修飾名を確認する |
| G-25 | 修正後のUnityが古いAssemblyを使ったまま、動作確認だけが進む | コンパイル失敗後でも`isCompiling`はfalseへ戻るため、完了状態と成功状態を混同した | `AssetDatabase.Refresh completed`、`isCompiling=False` | Editor.logで変更後の最新`Tundra build success`が最新`error CS`より後にあることを必須ゲートにする |
| G-26 | 空の画面位置をクリックしたのに選択が解除されず、Miss契約が失敗したように見える | GPU PickerとUnity Pickingだけで空を判定し、その物理座標を覆うUI Toolkit Overlayを確認していなかった | GPU/Unity双方の`Miss`、外部`SendInput`成功 | `cameraRect.LocalToWorld`後の`panel.Pick`で最前面要素がScene canvas配下であることを入力前に確認する。Overlay・Toolbar上の点は製品`Miss`ではなく検証基盤不適格として別候補を選ぶ |
| G-27 | View基準でTop／Bottom／任意rollのRMBを横へ動かすと、画面相対の横旋回ではなくpitch方向へ回転する | world-Yを暗黙のyaw軸としたUnity標準経路しか確認せず、camera-local軸と実RMBドラッグを姿勢別に検証していなかった | OverlayのWorld Euler値、単一姿勢のQuaternion、内部driver直接呼び出し | U-08の既存シナリオはView基準を明示し、直立／Top／Bottom／任意rollへ外部`SendInput`のRMB横・縦・斜めdragを送る。World基準は意図的にworld Yを使う別モードとして数値検証し、両方で論理eye/pivot、イベント分割不変性、終了後10 Repaintの無driftを確認する |
| G-28 | 水平RMBの外部実入力なのに、最初のdragだけY deltaが混ざる、またはcursorが始点へ留まらず製品回帰と誤診する | Unity子Windowをfocusする前のcursorを始点にしたうえ、前回中断やAssembly reloadで残ったRMBクラッチ／mouse-jumpingを測定gestureへ持ち込んだ | `SendInput`が水平moveだけを送った事実、最終cursor座標 | focus後に未対応RMB Upで残留クラッチを解放し、物理始点を再設定してhover moveをdrainしてから測定RMB Downする。製品driverの累積deltaと要求軸を同一証拠へ保存する |
| G-29 | RMBで論理eyeが動いたと誤判定する | Fフォーカス直後、cameraDistance／Logical Pivotが安定する前のeyeを基準にし、実RMB開始時のeyeと比較していなかった | setup直後のeye、終了後のeye | 製品driverがMouseDownで固定した`StartEye`を診断へ保存し、終了後はその値と厳密比較する。入力前GPU capture時にもsettled eyeを再取得する |
| G-30 | GPU captureが完了しても検証が`WaitBeforeCapture`でtimeoutし、原因が残らない | Captureの`Tick`内で利用者callbackを呼び、callback例外をCapture自身の例外として再捕捉したため、解放済みcallbackへ失敗通知できなかった | PNG生成、Capture内部state、呼出側watchdog | Capture所有権をcallback前に解放し、利用者callbackはCaptureのcatchを抜けた`finally`で一度だけ実行する。呼出側callback例外は即時の検証基盤失敗にし、timeout時はCapture stateを出力する |
| G-31 | Galaxy静止画検証後にLogicalTransformのraw回転最下位bitが失われる | raw姿勢を復元した後で`SetActive(true)`し、`OnEnable`が有限なUnity Transformからfloat精度で再初期化する順序を検証していなかった | 見た目のQuaternion一致、float変換後の回転一致 | Active状態を先に復元して全`OnEnable`を完了させ、その後に親から順にraw姿勢を復元する。最下位bitを意図的に変えたraw配列、位置、回転、Scale、有効状態の完全一致をEditModeで確認する |
| G-32 | 縦長Game View／PlayerでLineup Shotの対象が画面外へ切れ、横長の合格画像から回帰を見逃す | 実Cameraのpixel aspectとoff-center Lineupを使った全Show／Shot画像 | 16:9固定の距離計算、横長Scene View、対象中心だけの存在確認 | `GalaxyShot.TryFitTargetDistanceForAspect`へ実Camera aspectと各対象の画面内余白を渡し、縦長・横長双方で全対象Boundsが収まることを実GPU画像で確認する |
| G-33 | Development IL2CPP PlayerでBRG Resident更新が毎フレーム1回、128BのManaged GCを発生させる | Playerのallocation callstackと300 warm-up後1,000フレーム | Editor/Monoの単体テスト、総割当byteだけ、平均フレーム時間だけ | `DrainDirty -> List<int>.Sort -> ArraySortHelper -> GC.Alloc`をcallstackで固定し、比較delegateを使わないin-place sortへ置換する。EditModeで1,000回の割当0B、DX12 Playerで1,000/1,000フレームGC event 0を確認する |
| G-34 | Player性能計測がFrameTiming欠落で失敗し、製品性能回帰と誤診する | 非表示PlayerではUnityのFrameTimingが取得不能になる環境差を分離していなかった | Process生存、ログ出力、Editor側の性能値 | 性能Playerを可視Windowで実行し、Direct3D12／PC High／BRG／Omni culling／Residentと有効な1,000 sampleを確認する。FrameTiming欠落は検証基盤失敗として停止する |
| G-35 | Domain Reload／F／複数Scene View後に、正当なカメラ移動を`Stable without input`または`Move within bound`違反と誤警告する | 前フレーム、入力、F免除を全Scene Viewで共有し、Unityの遅延`cameraDistance`反映と明示的fixture再基準化を同じLifecycle待機へ混在させた | 実操作自体のGPU合格、固定2 Repaint免除、Event.currentだけの入力推測 | View Entity ID＋Scene世代ごとに比較状態を所有し、入力revisionを正本にする。Scene生成/Fは連続2安定・最大10 Repaintの有限収束、明示的カメラ置換は比較基準だけを破棄する。上限超過はSkipせず失敗させる |
| G-36 | RMB+Wで進んだ後に、RMBを保持したままマウスを左右へ動かすと、前進・横移動した分がRMB開始位置へ戻る | `OmniFreeFlightDriver`は論理正本を並進したが、`OmniSpaceLookDriver`の遅延回転はMouseDown時の`StartEye`を毎回書き戻していた | RMB回転単独のEye不変、WASD並進単独の正確性、操作終了後の静止 | 確定したLogical translationを同じRMB gestureの回転基準Eye／Focusへ合成する。MouseDown時StartEyeは診断証拠として不変に保つ。S00、CameraCombinationVerification、GalaxyでRMB保持中のW前進→W解放→水平dragを実OS入力し、最終Eyeと回転基準Eyeの完全一致、対象GPU画素、終了後の無driftを確認する |
| G-37 | Scene View飛行中にRMBをA/Wより先に離すと`SceneViewMotion.SetInputVector`で`NullReferenceException`になる | A/WとRMBの解放順を独立Gateで検証せず、PickingやBRGを含む総合Scene Viewテストの後半に埋め込んでいた | キーを先に離す通常操作、入力ベクトル単体、総合テスト前段の成功 | Unity 6000.5の飛行コンテキスト参照を最後のW/A/S/D/Q/E解放まで維持し、自分が保持した参照だけを解放する。A/W×キー先行・RMB先行の4ケースを外部Windows `SendInput`で実行し、例外0件、入力残留なし、`hotControl == 0`を確認する |
| G-38 | EarthToMoonの約60秒で移動物が前後へ跳ね、約286秒では一時停止中に見える枠が再生すると消える | Timeline/LateUpdateがLogical姿勢を更新する前のresident dataをBRGが確定し、描画直前のCamera packetと前フレームの物体姿勢を組み合わせていた | 同じ時刻の現在Cameraと現在Logical resident、BRG generation、visible packet | `beginCameraRendering`直前にpendingなLogical residentだけをflushし、Native Transform全走査は通常Tickへ残す。59.5〜62.7秒と286〜289.2秒の連続実描画で跳ね・消失がなく、resident handleを再構築せず現在姿勢へ追従すること |
| G-39 | Game Viewの幅・高さを縮めると下部ボタンが縮小または画面外へ出て操作できない | 1920×1080固定Game Viewを縮小表示し、footerとボタンがflex縮小されていた | 実Game Viewの表示寸法、footerの下端、各ボタンの実寸、seek barの左右端 | Game ViewをFree Aspect・1xで実寸追従させ、footerを左右下端へanchorして高さ不足時は上へ伸ばす。全ボタンを156×34・`flexShrink=0`で折返し、seek barは利用可能幅100%にする。狭幅・低高さと通常幅の双方で全操作を表示する |

## 現在の自動検証への対応

| 抜けID | 自動検証 |
|---|---|
| G-01/G-02/G-11 | `RadialSwitchStateCacheTests`、`OmniManagerHotPathTests`、`RadialSceneMaterialEligibilityTests` |
| G-03/G-08 | Garden performance capture／benchmark JSON。Scene ViewとPlayerを別結果として保存する |
| G-04/G-06/G-12/G-19/G-22 | `verify-sceneview:GalaxyWheelGpu`。外部Windows `SendInput`で実クリック・実ホイールを送り、GPU PickerのMoon Instance IDマスクと同一フレームのカラー画像を相関させてから見かけサイズ・画像変化・逆操作復元を評価する |
| G-05 | Scene Viewギズモ画像計測シナリオ。数値状態テストだけでは代替不可 |
| G-07 | `OmniSelfCenteredRadialGpuPickerTests`のBRG所有候補テスト、および`GalaxyWheelGpu`冒頭の実クリック選択 |
| G-13/G-14 | `Omni.Logical.LinearReferenceMeshRendererSelfCenteredPickingTests`、`OmniSelectionOutlineTests`。Galaxy実クリック画像シナリオを最終証拠とする |
| G-15 | `OmniEditorSpatialBoundaryTests`のBlend／Shader contract。内外3配置×Unity／Legacy／BRGのGPU画像は最終証拠として別途保存する |
| G-16 | `OmniApproachDriverTests`の入力所有権・論理Bounds・遠/近状態遷移・同一KeyDown集約テスト、および`InteractionStageFocusGpu`の外部Fごとの実size/GPU検証。Overlay表示／非表示のGalaxy実Fシナリオを最終証拠とする |
| G-17 | `OmniEditorSpatialBoundaryTests.BoundaryFaceVertices_AreExactlyTheSameEightCornersAsBoundaryEdges`と`BoundaryFaceEdgeAligned`実行時監視。GPU画像の1px計測を最終証拠とする |
| G-18 | `build-interaction-test-scenes`でS00〜S05を生成し、`run-interaction-stage-tests`で構成契約8件を1秒前後で検証する。操作契約は各Sceneの実OS入力を最終証拠とする |
| G-09 | `OmniShaderBuildPolicyBehaviorTests` とDevelopment Buildログ |
| G-10 | `OmniPerformancePlayerGraphicsApiTests` と実Buildログ |
| G-20 | `OmniExternalInputBridgeTests.CompletionCallbackThrows_ReleasesPendingAndPropagates`、各実入力検証の独立watchdogとassembly reload／Editor終了時cleanup |
| G-21/G-23 | `RadialBatchViewKeyTests`、`RadialViewRegistryTests`、`RadialSceneBatchRendererServiceTests.BackendGeneration_AdvancesForActivationReplacementAndRelease`、実Galaxyのper-view BRG診断 |
| G-24 | `OmniOpenEditorAutomation`の明示フィルターと、回帰コマンド出力のpassed件数／XML test-case名 |
| G-25 | `refresh`後の`editor-state`に加え、`Logs/Editor.log`の最新`Tundra build success`／`error CS`順序確認 |
| G-26 | `OmniExternalInputBridgeTests.SceneCanvasHit_RejectsOverlayAndAcceptsCameraRectDescendant`と`InteractionStageFocusGpu`のScene canvas候補フィルター。失敗時はUI最前面要素・GPU probe・Unity Pickingを分離して記録する |
| G-27 | PerspectiveのS00で直立／Top／Bottom／90度roll × 横／縦／斜めの12/12実OS入力を確認済み。Orthographicのroll × 3方向も期待Quaternion誤差0度で合格し、2D／Rotation Lockは各3方向が回転変化0度のnative panとして合格した。全セルで論理eye/pivot、GPU像、終了後10 Repaintを確認した。S02 Legacy／S05 BRG／Galaxyはroll水平の代表セルを再確認済み。残るのは非代表段階セルと単一親run-id集約 |
| G-28/G-29 | `InteractionStageSpaceLookGpu`がfocus後cursor安定化、driver累積delta、MouseDown時`StartEye`、settled eye、終了eyeを同一結果へ記録する |
| G-30 | `OmniSceneViewCaptureTests`のcallback所有権、delayCall非使用、同期URP request完了契約と、各GPU検証のCapture state付きwatchdog |
| G-31 | `GalaxyMathTests.GalaxyStillCapture_RestoresRawRotationAfterCaptureEvaluation`。修正前20/21の赤、修正後21/21の緑を同じUnity Editorで確認 |
| G-32 | `GalaxyShot.TryFitTargetDistanceForAspect`とGalaxy 40件回帰。実Cameraのportrait aspectを使ったStandard／Long LineupのPlay captureで全対象を確認 |
| G-33 | `RadialSceneResidentStateIndexTests.DirtyFlags_RepeatedDrainIsSortedAndAllocatesNoManagedMemory`と、`PlayerGcDiagnostic`のallocation callstack。修正後`PlayerBenchmarkAfterGcFix`は300 warm-up＋1,000 frame、GC event 0、CPU p95 4.749ms、GPU p95 1.597ms |
| G-34 | `Invoke-OmniGalaxyPerformance.ps1`の可視Player契約。同一run性能はCPU p95 4.946700ms、GPU p95 1.723392ms、GC 0、1,000/1,000 sample |
| G-35 | `OmniInvariantMonitorTests`のView分離、入力revision、有限収束、所有権、明示再基準化テスト。`20260902-monitor-lifecycle-05`は25/25かつ新規不変条件警告0件 |
| G-37 | `OmniFreeFlightDriverTests.CameraFlyContextGuard_KeepsWindowOnlyBetweenRmbUpAndFinalFlyKeyUp`でUnity内部契約と保持区間を検証し、`LogDepthSceneViewTests.FlyModeReleaseOrders_DoNotLoseSceneViewContext`を`Invoke-OmniGalaxyExternalInput.ps1`経由で実行してA/Wの全4解放順を実OS入力で確認する |
| G-38 | `RadialSceneBatchRendererServiceTests.DynamicPatch_ConcurrentLogicalChange_IsCommittedWithoutRebuild`を含むBRG resident回帰56件と、EarthToMoonの59.5〜62.7秒／286〜289.2秒のGame View連続画像。描画直前flush後もNative Transform全走査を増やさず、現在Cameraと現在Logical姿勢が一致することを確認する |
| G-39 | `EarthToMoonHudLayoutTests`で固定ボタン寸法、折返し、下端anchor、seek bar伸長、Free Aspect・1xを検証し、1141×707の実Game Viewで6ボタンが同寸のまま全表示されることを確認する |

## 変更完了時の記録テンプレート

```text
対象回帰ID:
ユーザー操作列:
自動テスト名:
実行コマンド:
結果XML／ログ:
GPU画像／性能JSON:
代替確認ではなく同一入口を通った根拠:
未検証項目:
```

このテンプレートの「未検証項目」が空でない場合、その項目を推定で合格にしてはならない。


## ライティング空間不変条件（球シーン正本）

- **L-01** Radial変換は投影とラスタ深度だけを変更し、Unity Litの光源・法線・反射評価空間を変更しない。
- **L-02** ラスタ位置、物理ライティング位置、Shadow位置を暗黙に兼用しない。各経路は明示的なデータ契約を参照する。
- **L-03** Forward+ と ForwardOnly は同一のPhysical Lighting Data（物理位置、Logical法線/TBN、Logical視線）を使用する。
- **L-04** Physical Lighting Dataを注入できないLit経路はMapped空間とUnity Lightを混在させず、変換時にFail Closedする。
