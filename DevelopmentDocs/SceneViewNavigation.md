# Scene View ナビゲーション仕様

## 適用範囲

この文書はOmniが管理するScene Viewの視点、選択、フォーカス、入力状態を定義します。Logical座標とNearの責務は [LogicalNearClip仕様.md](LogicalNearClip仕様.md)、Overlayの見た目と操作位置は [Assets/Omni/Core/Documentation/SceneViewRadialOverlay.md](../Assets/Omni/Core/Documentation/SceneViewRadialOverlay.md) を正本とします。

## 状態の所有

- Logical cameraの位置・姿勢・Scaleが空間の正本です。Unity CameraとScene Viewは有限な表示・編集Proxyです。
- 入力、pointer capture、gesture、Navigation Anchor、比較基準はScene Viewごとに所有します。
- Domain Reload、Scene Reload、Scene View破棄、明示的Camera置換では、古いViewまたはScene世代の比較状態を再利用しません。
- UI Panel、Toolbar、Overlayが入力点を覆う場合、その入力はScene操作として処理しません。
- Overlayを非表示にすると進行中のOmni操作とpointer captureを終了し、Unity標準Scene Viewとしてscreen-upをworld-up基準へ正規化します。Logical eye、視線方向、ピッチ、ヨー、zoom、RadialCamera選択、RMB回転基準は維持し、再表示時も非表示前のロールは復元しません。
- Scene Viewと有効なOverlayの復元時、RMB回転基準がワールド固定なら、Logical eye・視線方向・zoomを維持してロールだけをworld-up基準に一度正規化します。ビュー固定とロール固定の復元姿勢は変更しません。

## Scene 切替後の条件付き復帰

- Scene generation が変わって BRG／Native bounds が確定した後、現在のfrustumに新Sceneの対象が一つもなく、Pivotからboundsまでの距離が `max(4 × SceneView.size, 2 × bounds radius)` を超える場合だけ、自動的に一度フレーミングします。
- 入力ジェスチャー、Unity標準飛行、hotControl、Acceptance snapshotの明示復元中は自動復帰しません。すでに対象が見えている場合も視点を維持します。
- 復帰先は新しいActive Sceneに属する選択対象を優先し、解決できない場合だけ非表示・EditorOnlyを除くScene boundsを使います。回転、Perspective／Orthographic、2D、選択は維持し、Game CameraやScene内Transformは変更しません。
- 処理済み状態はScene ViewとScene generationの組で保持します。同じgenerationのRepaintで繰返しフレーミングせず、複数Scene Viewの状態を共有しません。

## 操作

| 操作 | 現在の契約 |
| --- | --- |
| FまたはHierarchyダブルクリック | 標準表示、設定元カメラ基準の対数表示、Scene View自己中心対数表示のすべてで、UnityのグローバルSelectionが指す対象をフレーミングします。GameObjectを持たないEntity選択は`EntitySelectionProxy`を維持したまま登録済みAdapterでLogical対象へ接続します。同じLogical所有者への繰返しは`far → near → far`を交互に適用し（Scene View自己中心対数表示では、近いフレームを遠いフレームより遠くしません。近いフレームの最小距離＝固定Near Clipの余白が遠いフレームの距離を超える小さい対象では、2回目のFも同じ距離です。標準表示と設定元カメラ基準の対数表示は実際のNear面の余白を優先し、この上限を持ちません）、入力ごとの適用回数を一度だけ確定します。サイクル状態はScene Viewごとに独立します。 |
| Wheel | 現在の投影・Near・Logicalカメラ条件を保ったまま接近または離脱します。非GameObject選択のresolverが現在の表示空間でLogical対象を解決した場合は、その中心と全直径をNavigation Anchorに使います。resolverが選択を所有しつつ`DeferToUnity`を返したStandard表示ではUnity標準ズームへ委譲し、その結果だけをLogical状態へ吸収します。ホイール1段の接近量は距離に比例します（1段 = 対象の表面までの距離 × 割合。未選択はカーソル下の面までの距離 × 割合、何も無ければPivotまでの距離 × 標準の割合）。そのため近づくほど1段の移動量が小さく、離れるほど大きくなります。ホイール直後にその式と実際の数値をScene Viewに表示し、Omni Settingsにも常時表示します。選択があるときは、対象が画面外・背後にあっても選択対象のLogical中心をアンカーにし、向きを変えずに目の位置だけが対象へ近づく・離れます（画面外のアンカーはアンカー表示の輪を出しません）。何も選択していない透視投影では、カーソル下の面（普通のRendererの表面、次に`ExternalNavigationSurfaces`で登録した外部の面。Earth2の地表など）へ、1ノッチごとにその距離の一定割合（Omni Settingsの「ホイール1ノッチの接近」）で近づきます。遠くを向けば大きく、近くでは細かく動きます。カーソル下に何も無いときだけ、Unity標準と同じくLogical Pivot（標準のsize）を基準にし、カーソルのレイ上でPivotと同じ距離の点へ近づきます（標準は`size += size × delta.y × 0.015`）。以前は常にPivot基準で、地球の規模のSceneで1段が1.5 cmのまま変えられなかったため、2026-11-23の利用者判断でカーソル下の面を優先しました。選択があるときの基準は上記のとおりです。入力前後の数値だけでなく見かけの変化を検証します。 |
| Pointer hover | Scene canvas上のポインター先端にある最前面Rendererだけを、選択を変更せずシアン2 GUIポイントで縁取ります。輪郭はGPU Pickingと同じ投影・深度で、ホバー対象だけを描いた専用IDマスクの外形から合成します（手前の物体による遮蔽は無視するため、遮蔽の境界が点描状の輪郭になりません）。UI上、背景、View外では消します。視点操作中（Orbit／Dolly／RMB回転・飛行／Wheel連続入力、およびScene Viewの補間などで視点が連続して動いている間）は判定を止めて輪郭を外し、動きが止まった後に1回だけ判定します。Panは開始時に掴んだ対象へ固定します。 |
| MMB drag | 押下画素の最前面Rendererと表面点をGPU ID Pickingとワープ後三角形交差で確定し、その表面点をカーソル総移動量へ1:1で追従させます。物体は動かさずLogical視点を開始状態から絶対計算します。客観（基準カメラRを中心に写像する外部Observerの透視。比較表示）も同じ1:1契約で、アンカー（現状は表面Pickingが使えずPivot）の表示平面上の移動量をカーソル総移動量に一致させます。物体もEyeもRを中心に写像した空間（`map(物体-R) - map(Eye-R)`）で解き、Eyeは開始値の写像へ総移動量を加えて逆写像します（可逆範囲を越える分は最後の有効位置で止める）。客観の正投影だけはUnity標準Panへ委譲します。背景Hitだけは現在のPivotで通常パンし、`Unavailable`では開始しません。 |
| Alt + LMB | 透視・正投影とも現在の注視点を中心とするOrbitです。rotation、物理Camera位置、Logical eyeを更新し、注視点と開始時距離を維持します。RMBのeye固定規則は適用しません。投影によって入力方向・感度・回転基準を切り替えません。 |
| RMB | ワールド固定（ヨー軸=ワールドY）・ビュー固定（ヨー軸=押下時のカメラ上方向）・ロール固定（押下時のロールを保ちピッチとヨーだけを変える。ピッチは±89.9°でクランプ）のうち、明示されたlook basisで回転します。基準を暗黙にWorld Yへ固定しません。透視・正投影ともRMB単独のLookはLogical eyeをraw一致で維持します。Unity標準入力へ委譲する場合も、float pivotの再構成丸めや正投影のpivot周回を並進として正本へ加算しません。Alt操作・MMB・Wheel・移動キー併用は純回転と区別します。2Dモードと回転ロックの挙動は変更しません。 |
| RMB + WASD/QE | 回転gesture中のLogical並進を、gesture開始時の回転基準へ合成します。並進済みのeyeを開始値へ書き戻しません。何も選択していないときの飛行は、Unity標準と同じ速度です（Scene Viewのカメラ設定のSpeed × 9 m/s、Shift中は速度倍率、加速が有効なら押し続けた時間に応じて加速。RMB+ホイールはそのSpeedを変更。近くの物体までの距離には依存しません）。そのため宇宙の大きさ（CosmicHierarchyで座標が10¹⁴ m、飛行速度が16 m/sなど）では、飛んでも座標が見えるほど動きません（2026-11-24の利用者の報告）。この動きは変えず、近くの物までその速度で1時間（`OmniFreeFlightDriver.SlowFlightHintSeconds`）以上かかるときだけ、OverlayのNavigator行に「一番近い物まで…ありますが、飛行速度は…しかありません。物を選ぶと、飛行速度が距離に合います」とヒントを出します（試験は`OmniSlowFlightHintTests`）。選択があるときは、選択対象の表面距離をOmni Settingsの「選択対象までの飛行時間」で割った速度に、対象の直径÷時間の1/100（対象の大きさに相対した最小速度）を足した値が基準（近づくほど遅く、離れるほど速い。最小速度にも2^段が掛かるので、ホイールで速くするほど近くでも対象に届く。ただし速度に関係なく、選択対象の見えているメッシュ面を通り抜けない。移動の向きへ選択対象の三角形にレイを当て、Near面の余白の手前で止め、残りの移動は面に沿って滑らせる。最初に当たる面が裏側なら対象の内側と判定して制限しない（外へ出られるように）。頂点数が20万を超える対象は外接球で制限する。止めた理由は速度ゲージに表示する。面の手前の余白は、このScene Viewの論理Near（Nearの設定値）に従う（論理Nearを小さくすれば、mm級の部品へも表面の直前まで近づける。自動Nearの有効・無効には依存しない）。速度の基準距離も、目から対象中心への線上で最初に当たる面までの距離を優先する）で、RMB+ホイールは1ノッチごとに2倍/半分です（表面距離が直径の1/128未満のとき＝大きな外接球に張り付いているときは、見えている物の基準距離を使います）。Overlayの速度表示も同じ値です。RMB+ホイールで速度を変えると、現在の速度とゲージをScene View下部に1.5秒表示します。Omni Settingsの「独自ナビゲーション」にも同じゲージがあり、ドラッグで直接変更できます（未選択は標準の速度設定、選択ありは速度段-10〜+10）。RMB+ホイールで速度を変えると、現在の速度とゲージをScene View下部に1.5秒表示します。Omni Settingsの「独自ナビゲーション」にも同じゲージがあり、ドラッグで直接変更できます（未選択は標準の速度設定、選択ありは速度段-10〜+10）。Overlay非表示のNative表示ではUnityが計算した速度・加速・イージングを維持し、同じLayoutの計算済み移動量をLogicalへ積算して表示用pivotを更新します。巨大float絶対座標への加算で消えた微小移動を、移動なしとは扱いません。Unity 6000.5／6000.6では、RMB解放・Scene切替・フォーカス喪失時に残る飛行キーのShortcut終了まで対象Scene View参照を一時リースします。通常解放ではShortcut状態を変更しません。入力所有Viewの破棄／Camera置換時はその飛行contextだけをUnity自身のShortcut終了処理で閉じ、旧motionを終了して別Viewへの並進漏れを防ぎます。他ツールや別の新規gestureは終了させません。Unity側のnull安全性を実入力回帰で確認した版では、この互換層を撤去します。 |
| Navigation Anchor | 選択対象、pointer hit、pivotから解決したアンカーをgestureごとに保持します。解決不能を空クリックと同一視しません。 |

## 飛行キー参照リース

飛行入力の互換ガードは、Scene GUI の KeyUp だけで終了を判定しません。フォーカス変更などで Unity の Shortcut End だけが届いた場合は、その実行中の Repaint() 用参照を保持し、次の Editor update 以降で未完了飛行クラッチなし・飛行context非active・入力軸Idleを確認してローカルキーラッチと参照を解放します。入力軸が取得不能な状態をIdleとは扱いません。

Unity更新時はバージョン番号だけでこの互換ガードを無効化しません。ReflectionProbesで対象選択、RMB＋W/A/S/D/Q/E、両解放順、Scene再読込、フォーカス変更、複数Viewをガード有効／無効で反復し、無効時にも例外0件・通常飛行維持を確認したうえで、Unity内部の SetInputVector にnull安全性があることを確認できた場合に撤去します。撤去時には専用reflectionと参照リース、その互換層専用テストを同じ変更で除去します。

## フォーカス対象とBounds

- Hierarchyの1回の物理ダブルクリックは、対象行ごとのHierarchyコールバック自体を対象判定の正本とし、Unityの`FrameSelected`コマンド経路または選択確定後の遅延フォールバックのどちらか一方で、フレーミングを正確に1回だけ適用します。遅延時に選択対象または最後に操作したScene Viewが変わった場合、Scene Viewが破棄された場合、Scene／Domain Reloadが発生した場合は、その保留操作を破棄します。
- Hierarchyのフォーカス対象は`GameObject`に限定せず、現在の`Selection.activeObject`を保持します。非GameObject選択は、実行時にも同じAdapterが対象を所有し、World／Entityを含む参照先が有効な場合だけ適用します。Scene Viewクリックで選択されたEntityは、Unity標準Hierarchyの同期を先に待ち、未同期時だけO(1)のEntity→HierarchyNode Adapterで行選択と表示位置を補います。Unity 6.6の内部Hierarchy handlerはEntity IDをWorld横断のキーに使うため、補完同期時にはそのノードのWorld番号も厳密に照合し、異なるWorldの同一IDには同期しません。ロックと検索フィルターは変更しません。
- Overlayの表示／非表示と、設定元RadialCameraが通常使用中のカメラか明示指定した別カメラかは、F／Hierarchyのフォーカスサイクルを変更しません。Overlay非表示中はUnity標準表示へ戻っても、同じScene View内の`far → near → far`状態を維持します。
- 親オブジェクトを選択した場合は、解決可能な子Rendererすべてのauthoring local BoundsをLogical空間で包み、そのBounds中心を`FocusPivot`、対角線を全直径として扱います。親Transform原点や最初の子だけを中心にしません。
- Rendererを持たない対象（頂点を実行時に生成するVGの惑星など）は、`INavigationBoundsSource`（`NavigationBounds`、VGの`PlanetLayerSource`）で宣言したローカルBoundsを、Rendererと同じ8頂点の規則でLogical空間へ包みます（自己中心RadialのF・ダブルクリックは`TryResolveEditingEnvelope`、接近は`OmniApproachDriver`）。宣言が無い対象だけが直径0の点として扱われます。実行時には何も問い合わせず、Fやダブルクリックのときだけ読みます（CosmicScaleの月がダブルクリックで中心の内側へ入った件、2026-10-18。`OmniSmallScaleNavigationTests.DeclaredBoundsObject_IsFramedByItsDeclaredSize`）。
- MeshRendererとTMPはMesh側のローカルBoundsを正本とします。MeshFilterを持たないLegacy `TextMesh`などは、`RadialRendererBoundsRegistry`が保持する適用前のsource `localBounds`を使用します。
- Cameraごとの保守的な`renderer.bounds`およびRadial描画中に適用された一時`localBounds`は、編集ナビゲーションの距離計算へ使用しません。非有限Bounds、負のextents、解決不能なRenderPoseを持つ子は除外し、残りの有効な子でenvelopeを構築します。
- 子メッシュ単体を選択した場合はその子だけをフレーミングします。いずれの経路でも選択対象とScene View回転を変更せず、余白と近距離／全体表示の切替は共通の`FrameSelection`契約へ委譲します。



## Pickingと選択

Pickingは`Hit`、`Miss`、`Unavailable`を返します。修飾キーなしの実`Miss`だけが選択解除を要求できます。`Unavailable`、UI上の入力、修飾キー付きの`Miss`は選択解除の根拠にしません。GPU Picking、Unity Picking、候補の根解決、表示輪郭は同じ対象を指す必要があります。

UnityのグローバルSelectionを選択状態の正本とします。Entities Graphicsの選択はUnity標準の`EntitySelectionProxy`を保持し、選択用GameObject、Collider、展示物カタログのCPU hit testへ置き換えません。純粋なGameObject／Component選択ではOmniのカスタム輪郭がUnity標準輪郭を置換し、Entity Proxy、非GameObject、混合選択ではカスタム輪郭を止めてUnity標準輪郭へ戻します。標準輪郭の元のユーザー設定は選択種別の切替、Scene Reload、Domain Reloadを越えて維持します。

Entityの標準選択輪郭を表示するには、Scene View上部の`Gizmos`メニューで`Selection Outline`をオンにします。オフならEntityの輪郭は表示しません。この項目はGame Viewにはありません。

ホバー判定とMMB押下時の表面取得は、ポインター先端の画素と同じGPU候補・投影・深度契約を使います。ColliderやPhysics Raycastは必要としません。ドラッグ中は対象と表面点を開始時の値へ固定し、解放後に現在位置のホバー判定へ戻します。

- **ホバー**: 視点・投影・Radial GPU frame・Scene（階層、Project、Undo、可視状態、描画キャッシュの所有世代、Logical値）が変わらない間は、全候補を一度だけ描いた全画面IDフレームを再利用し、ポインター位置の画素を引くだけで判定します（ポインター移動ごとにGPU描画しません）。いずれかが変わると次の判定で描き直します。ホバー輪郭は判定用フレームとは別に、対象のRendererだけを描いた専用マスクを使い、対象・視点・Sceneが変わらない間は再利用します。Play中はScriptが通知なしにTransformを動かすため、判定ごとに描き直します。Edit Modeでも、Timeline・Animationのプレビューや`ExecuteAlways`のScriptは通知なしにTransformを動かすため、再利用の前に、描いたRendererの今の姿勢（`localToWorldMatrix`）を描いたときの値と比べ、違えば描き直します（判定用フレームも輪郭用マスクも同じ。動いた物が無い間は描き直しません）。ポインター移動は1回のEditor更新へまとめます。
- **クリック選択とMMB押下**: 現在フレームを同期Pickingで再取得し、ホバー結果やIDフレームを確定の根拠にしません。`Hit`／`Miss`／`Unavailable`の契約はこちらが守ります。
- ホバー用IDフレームの描画に失敗した場合は`Unavailable`を返し、輪郭を出しません（`Miss`と同一視しません）。
- 同じ位置で深度が一致する重なり（LOD0／LOD1／LOD2など）では、ホバーとクリックが同じ兄弟Rendererを返すとは限りません。ラスタの深度同値をどちらが勝つかは投影の差に依存し、以前からの性質です。

### クリックで選択輪郭（オレンジの枠線）が出る条件

クリックしても輪郭が出ない理由は、次の2段のどちらかにあります（`OmniSelfCenteredRadialGpuPicker`と`OmniSelectionOutline`のコードから確認。2026-11-20）。

1. **クリックで何も選べない**（Pickingが`Miss`または`Unavailable`）。候補のRendererが次のどれかに当たると、候補から外れます。コライダーは要りません。
   - Rendererが無効、GameObjectが非アクティブ、Scene Viewで非表示、またはピッキング不可に設定されている。
   - カメラのCulling Maskに、そのLayerが入っていない。
   - Omniの描画経路（Radialの管理下、またはBRG所有）に載っていない（Warp除外のRenderer）。
   - メッシュ（`MeshFilter`／`SkinnedMeshRenderer`のsharedMesh）か材質が無い。
   - 論理座標での描画姿勢を解決できない（Logical Transform配下で値が不正、など）。
   - 材質のシェーダーに選択用のパス（`ScenePickingPass`）が無い。
2. **選べたのに輪郭が出ない**。輪郭は、選択したGameObjectと子の通常の`MeshFilter`のメッシュから作ります。次は輪郭を描きません。
   - `MeshFilter`が無い物（`SkinnedMeshRenderer`、Rendererだけで描く物、BRGのインスタンスだけの物）。
   - 頂点が2万を超えるメッシュ（`HighDensitySelectionOutline`が簡略メッシュで代わりに描く）。
   - 文字ラベル（`SphereLabelBillboard`）。
   - Entity Proxyなど、GameObjectではない選択（Unity標準の輪郭に任せる。Scene Viewの`Gizmos`メニューの`Selection Outline`をオンにする）。

**実行時に作る物（地球の`GroundScatter`など）**: 動的に作ること自体は問題になりません。`MeshFilter`・`MeshRenderer`・材質があり、Omniの描画経路（`RadialBatchRendererRegistry`への登録）に載っていれば、クリックの対象です。ただし、区画は`HideFlags.DontSave`で、1フレームごとに作り直されることがあり、選んだ後に区画が消えると輪郭も消えます。木は`BRG`で描くため、材質の選択用パスがBRG側の複製にあるかが関係します。

**未実装: 輪郭が出ない理由の表示。** 上の理由は、いまは診断ログ（`OmniInvariantMonitor`）に出るだけで、利用者の画面には何も出ません。クリックしても何も起きないと、利用者は原因を知る手段がありません。作るべき形: クリックが`Miss`／`Unavailable`、または輪郭が0本のとき、Scene Viewの隅に「選べません: （理由）」「輪郭を描けません: （理由）」を数秒出す。理由は、候補から外した数（`CandidateRejection`の内訳）と`PickFailureStage`を、上の一覧の言葉へ直す。実入力の回帰（`AGENTS.md`「ユーザー操作の回帰は直接API呼出しで代替しない」）で、クリックしてから理由が出ることを確かめる。まだ作っていない。

透視パンは開始時の表面前方奥行きを使うため、同じ画面移動量でも遠い対象ほどLogical視点の空間移動量が大きくなります。正投影は開始時の投影サイズに従います。GUIポイントと描画ピクセルは開始時の`pixelsPerPoint`で相互変換し、各入力後の再描画で表面点とカーソルを1描画ピクセル以内に保つことを受入条件とします。

## RadialとStandard

Radialの有効／無効、Overlay表示／非表示、Scene View／Game Viewのそれぞれで、操作対象のLogical状態と意図した投影を分離します。Standard退避中にRadial固有の状態名を表示したり、Radial経路だけの成功を操作全体の合格と扱ったりしません。

GameObjectを持たないEditor選択は登録済みresolverからScene View文脈付きで解決します。現在の表示がLogical投影と一致する場合だけLogical中心と全直径をNavigation Anchorとして使います。Standard表示で選択対象が有限presentation proxyとして描画されている場合は、その`float`座標をLogical正本に偽装せず`DeferToUnity`を返し、Unity標準の選択・ズームを維持します。resolverが選択を所有しない場合は従来のGameObject／Component解決とUnity標準処理を変更しません。

## 有限収束と監視

Scene生成、F、Camera置換の後は、有限のRepaint回数で安定を確認します。入力なしの無期限再試行や`Skip`で状態遷移の失敗を隠しません。不変条件モニタはユーザー入力、Unity所有の補間、Scene世代切替を区別して評価します。Unity軸ギズモの補間分類は [CurrentWork.md](CurrentWork.md) の判断待ち事項です。

## 検証

実入力でのF、Wheel、Hierarchyダブルクリック、MMB表面パン、RMB、RMB＋WASD、空クリック、重なり候補、Reload、複数Scene Viewを検証します。Entity選択ではScene Viewの実クリック後にProxy、Inspector、標準Hierarchy行、選択輪郭が同じEntityを指すことを確認し、ポインターを対象外へ動かしてホバー輪郭と選択輪郭を区別します。RMB＋WASDは「移動キーを先に解放」と「RMBを先に解放」の両順序、複数キー、Overlay操作中断を含めます。MMB表面パンは近・中・遠距離、水平100px、上下、斜め、往復、透視・正投影、Radial・Standard、Renderer・BRG、表示倍率を含めます。内部API呼出しや`Selection.activeGameObject`の直接設定は、実操作の代替にしません。段階Scene、外部入力、画像・対象IDの証拠は [Verification.md](Verification.md) と [Assets/Developer/Verification/Core/README.md](../Assets/Developer/Verification/Core/README.md) を参照してください。
