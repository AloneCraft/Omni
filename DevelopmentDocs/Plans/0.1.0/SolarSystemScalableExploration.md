# SolarSystemの共通UI・全カタログ探索・分割配信

## 背景

2026-10-26の利用者指示。太陽系を先に完成させる。実行時だけのUIを編集時・Scene Viewでも表示し、選択・接近・周回を操作できるようにする。全固体天体へ実測優先の地表を用意し、画像の陰影を除去して不足するバンプを推定する。最初にフルセットのWebGPUストリーミングを受入し、その後に軽量版を派生する。

## 現状の観察

- 詳細32天体とSMB1小天体表47,353行。Pluto/Charon/Ceresの重複は既存描画で抑制している。全件検査で同じ親/名称のPuckが395/405行にあることも確認した。探索catalogueでは元行をaliasとして保持し、計47,381対象へ統合する。同名の衛星/小惑星は区分と親で別IDにする。
- 地表定義は既存5体、画像推定14体、手続き推定5体の計24体。実形状3体は同一三角形を使う別の接地経路へ接続済み。由来・未校正・未知の範囲は `SolarSystemSurfaceCoverage.md` に記載する。
- EarthToMoon/SolarSystemはConstantPixelSize、Moon/CosmicScale/HierarchyはScaleWithScreenSize。ExecuteAlwaysによるGame View表示とScene View Overlayは別機能。
- 旧Range経路は200応答でpack全体を再取得する制約がある。追加したcontent manifest経路は固定hash付きの最大4MiB chunkをHTTP200全体として取得し、packを論理的に再構成する。既存Moon/Mercury/Mars pack合計977,596,911bytesと、配信chunk・cache・GPU常駐容量を分ける。

## 現在の実装境界

共通catalog UIは代表10／詳細32／全47,381件を表示profileとして扱い、検索・ID選択はprofileで制限しない。プログラムによるSelectと履歴操作は視点を変えない。天体ボタンのクリックまたはSpaceによる確定は、対象の初回に全体表示、同じ対象への再確定で地表（未対応なら安全な近景）と全体表示を交互に開始する。Frame／Approach／Land／Cancelは内部の操作契約として維持し、独立した移動・取消ボタンは置かない。minorのFrameは2.5秒、Approachは8秒、CancelはLogical raw camera poseを維持する。minorの精密位置は正本の親Logical座標へ相対Kepler位置を加える。描画用tableの対象・祖先の軌道と基準面を照合し、異なるtableを追従しない。

高離心率のCPU Kepler solverは単調bracketを保ち、Newtonが中央区間を外れた場合に二分する。GPUの既存float solver、選択minorの精密proxy／地表providerは別経路であり、CPU合格で描画位置一致を受け入れない。minor Landはprovider未接続のため無効のまま。

Scene Viewの既存 `Solar System` OverlayはViewごとのセッションと移動器を持つ。詳細天体のFrame／ApproachはScene内のLogical poseを読む。小天体はSceneに保存されたSMB1表、編集時の固定暦、親のLogical poseを照合し、実行時と同じ位置解決・移動状態型でFrame／Approachする。SceneやMain Cameraへ書かずに対象Viewだけを動かす。プログラムの選択同期は移動を開始せず、ボタン確定は共通の全体表示・安全な近景切替を使う。Cancel・パネル終了・移動器の破棄は現在の視点を保持する。Scene／Cameraの交換、Play移行、外部からの視点変更が入れば移動を止める。小天体の着陸、Overlayの実入力、可視描画の受入はそれぞれ別工程である。

編集時は、対数表示を準備してから Scene View の案内で「天体カタログを開く」を押す。Unity の Scene View Overlays メニューで `Solar System` を表示することもできる。カタログの表示に使うのは既存の Scene View で、視点が動くのは天体を確定したとき。自動検証は `Tools/Invoke-SolarSystem.ps1` の `sceneview-catalog-show`／`sceneview-catalog-status` から表示・attach・セッション・現在のprofileに対する件数とcommand可否を読み取る。UIの接続確認をOS入力の確認と区別する。

公開の `OmniSceneViewPose` はLogical eyeと有限の回転を扱い、View／CameraのEntity IDとScene世代が一致する場合だけ書き込む。2 View分離と実SolarSystem Sceneの隠しViewからのFrame／Cancelは検証済みだが、これをOS入力やGPU画像の合格に拡張しない。

Europaは画像由来の推定高さ `ImageEstimated` を使い、供給元の通常公開検証後は `Ready=true`。Readyは定義の利用可を表し、実測の精度・観測域・その場の配信成功を保証しない。固体27体のEditor D3D12描画・2m着陸は受入済み。Player／WebGPU、Scene View Overlay、OS入力の受入範囲は分け、最新のプラットフォーム別証跡を作業台帳から確認する。

## 過去設計から引き継ぐ仕様

Logical rawを位置の正本とし、巨大絶対座標を先にfloatへ変換しない。NavigationReadyとSettledを分離する。実測DEMと描画・接地の供給元を一致させる。共有VGの別作業を勝手に適用・変更しない。既存未コミット差分、GUID、Scene参照を保護する。実OS入力をAPI試験で代用しない。

## 目的

同一Sceneで代表10天体、詳細32天体、全天体の初期表示を切り替え、全プロファイルから検索で全件へ移動できるようにする。選択した対象だけ詳細化し、初回に全高精細データを読み込まない。

## 非目的

今回のデータ集合は既存の太陽系カタログ。NASAの全観測対象の取得、重力・衝突ゲーム、共通VG移行、無許可の公開・pushは含まない。将来の恒星・銀河・星雲は探索契約の拡張で扱える構成にする。

## 提案設計

3Scene複製、単一Scene一括ロード、単一Scene＋データプロファイル＋ストリーミングの3案から最後を採用する。

### UIと操作

共通View/状態型/Command/ThemeとRuntime UIDocument・Editor Scene View hostを分離する。要素はhostごとに生成する。文字20/補助18/見出し28、ボタン高44、UI倍率100/125/150%。ウィンドウに合わせて文字を縮小しない。変化するのはゲージ・一覧の表示範囲・折りたたみ。暗色と青緑のテーマを既定とする。

探索一覧は銀河系中心のブラックホールを最上位の表示見出しとし、その下に太陽、太陽の下に水星・金星・地球などを並べ、月は地球、他の衛星も既知の親天体の下へ配置する。既存カタログの親IDを使い、親の欠落・循環は表示上だけ既知の太陽へ接続する。ブラックホールの見出しは開閉専用であり、新たな物理座標や探索対象を作らない。一致する全対象と必要な祖先を連続スクロールで表示し、画面付近の行だけを生成・再利用する。一致件数には文脈として追加した祖先を数えない。枝を折り畳めるが、検索中は一致項目と祖先を一時展開し、検索解除で元の開閉状態に戻す。TreeView標準の展開ボタンを使用する。上下キーは表示順のフォーカス移動、左キーは枝を閉じるか親へ、右キーは枝を開くか最初の子へ移動し、天体の確定やカメラ移動は行わない。

天体ボタンのクリックまたはSpaceで確定する。別対象の最初は全体表示、同じ対象は地表（未対応なら安全な近景）と全体表示を交互に切り替える。矢印はフォーカス移動と階層開閉を行う。プログラムのSelectは選択同期であり移動や確定段階を進めない。全体表示2.5秒、接近8秒、降下14秒が基準。開始時・途中の対象変更時に現在のLogical位置・姿勢・FOVを保持する。着陸目標は地面から2m、未準備時は安全側を維持する。太陽は2R、巨大惑星は雲頂の外、小天体は推定形状の上界1.08Rより外のR+max(20m,0.1R)で止め、着陸と区別する。

全体表示・近づく・地表へ・戻る・進む・中断の独立ボタンは置かない。一覧はページ送りを使わず連続スクロールする。ラベル・軌道線・音楽はチェック欄、言語と画像品質はプルダウン。8惑星ツアーはボタンで開始し、録画用にUIを一時非表示にする。キーまたはクリックで表示を戻してもツアーは続き、表示後の停止ボタンで中止できる。完了・失敗時も表示を戻す。Game/Playerの非UI領域の左ドラッグは選択中の天体中心で周回し、開始時に視点を変えず自動移動から引き継ぐ。Scene ViewはUnity標準マウス操作を維持する。日本語は同梱Noto Sans CJK JP Regular原本と動的SDFを使い、Editor/Windows/WebGPUで共通対応する。

Scene ViewはView専用セッションで、選択・接近・周回・情報を提供する。時計再生/実行時演出は開始しない。元SceneとMain Cameraへ書き込まず、一時描画資源をViewごとに所有・復元する。既存UIがあるOmni所有Sceneを棚卸しし、RuntimeのみのUIも対象とする。UIのないfixtureへUIを追加しない。

### カタログと地表

ExplorationTargetId、IExplorationCatalog、IExplorationSession、ISurfaceProviderを設ける。固定SolarBodyは互換adapterにする。IDは配列添字・表示名と分離し、カタログ版と対応を保持する。詳細天体の物理値は既存Celestial/IAUを参照し複製を正本にしない。

選択小天体だけProxyへ昇格し、地表・照明packetを渡す。地表は実測DEM/実形状、画像由来の推定高さ、決定的な手続き形状・細部の順に採用する。画像なしは既存半径・反射率とID由来seedを用いる。実形状を球へ置換しない。実測/推定/手続き、推定半径、未観測域を表示する。描画と接地は同じ供給元を使いHit/Miss/Unavailableを区別する。

### 画像処理

原本から反射率と推定陰影を分離し、実測バンプがない場合は除いた陰影から推定高さ・法線を生成する。実測DEMを上書きしない。実測反射率しかない所の演出細部を実測地形と呼ばない。夜景・雲・巨大惑星の帯・太陽発光を地表の影として除去しない。入力hash/生成器版/設定/信頼度を記録し、二重処理を拒否する。

### 配信

小天体メッシュはseedから生成し、全件のmeshを保存しない。アプリ・カタログ・高精細アセットを分ける。独立した最大4MiBチャンクに論理pack範囲を対応付け、200応答でもチャンクを一度取得して再利用する。manifestにhash/bytes/出典/配置を持つ。取得は4並列、CPUキャッシュ64MiB、永続キャッシュ256MiB、選択地形・画像GPU予算256MiBを初期値にする。

利用者の予算はUnity Play向け200,000,000bytes以下、GitHub Pagesの1配信サイト/asset repositoryは1,000,000,000bytes未満。分割器は900,000,000bytesを目標にする。圧縮配布量、初回取得量、展開後CPU/GPUメモリを別々に記録する。各版の初期表示は異なっても、追加取得後の同一IDの地形は一致させる。

## 影響範囲

SolarSystemの探索・Surface・HUD・撮影/ビルド入口、共通UIとScene View host、追加カタログ/チャンクadapter、既存の陰影除去生成器、対象SceneのUI。現在別担当が変更中のVG Runtime/Shaderは変更しない。

## 移行手順

1. Editorを使わず、全カタログのID/親/地表定義、分割配信器、HTTP/キャッシュ、純計算をテストする。C#候補と検証入力は再起動で消去されないTestResults配下へステージして外部コンパイルする。
2. 空きを相談し、共有Editorの引き渡し後に1編集batchで最小単位を適用する。フルセットのUnity/WebGPU描画・取得を検証する。
3. 共通UIをSolarSystemへ接続し、受入後に他Sceneへ段階移行する。
4. 全固体天体の地表、画像推定、100対象連続探索を受入し、代表/中規模版を派生する。
5. 公開前の配布物・配置計画を完成させる。所有差分のcommitは承認済みで段階ごとに行う。リモート作成、push、公開は別工程。

## テスト計画

- カタログ全件: ID一意、重複alias、親解決/循環拒否、有限値、地表半径、seed決定性、並び替え/プロファイル間のID維持。
- 配信: 全packを分割しhash/サイズ/900MB割当を照合。チャンク境界をまたぐread、同時read共有、cancel、LRU、破損/短い応答/404、低速、再訪、別originのブラウザ取得を確認。
- 描画: 詳細27固体全件の軌道/低空/地上、各小天体種別と半径の極端な対象、実形状、巨大惑星/太陽の安全距離。推定画像は異なる光向きで確認。
- UI: Runtime/編集Game/Scene View、1280×720/1920×1080と狭幅、DPIと表示倍率、複数View、入力吸収、Reload/再Play/資源復元。実入力は非干渉手段が無ければUnavailableと記録する。
- 100対象の取得/破棄/再訪と既存8惑星ツアー、火星VFX、比較・計測を回帰する。CPU外部テストだけでUnity/WebGPU合格としない。

## リスクと対策

高精細全体と常駐量を混同しない。単一画像の高さは近似であり科学的DEMと呼ばない。GLB/不規則形状の地表を球の高さだけへ潰さない。範囲外や未準備のデータを表示成功にしない。共有Editor/Assetsは相談して占有する。BackgroundOpsの有効なCLI leaseと手動Editor調整を混同しない。

## 現在の実装境界

探索対象ID・選択履歴・決定的な手続き地表の純C#型は `Assets/Omni/Experimental/Core/Exploration/Core/` の `Omni.Exploration.Core` に置く。このassemblyはUnity EngineとSolarSystemへ依存せず、SolarSystem Runtimeから明示参照する。既存の32天体とSMB1を統合する `SolarExplorationCatalog` はSolarSystem Runtimeの `Exploration` に置き、既存enum・binary・物理カタログを正本として維持する。

`ChunkedByteSource` は既存の `Omni.Streaming.Core` に置く。論理packの範囲取得を最大4MiBの独立チャンクへ変換し、同時取得を共有し、SHA256照合後だけ公開するpoll式の本体である。`SolarContentSource` がmanifestと物理URLを登録し、`SolarSurfaceStreaming.Create(definition, location)` が `solar-content=` 指定時だけchunk経路を接続する。従来のlocal/`solar-surfaces=`は維持する。独立chunk用のHTTP取得はRange無し完全GETで、HTTP200かつ復号後body長がmanifestのbytesと一致した場合だけchunk hash照合へ渡す。従来Range取得の200警告と範囲切出しは変更しない。Hostを先に破棄してからcontent sourceを解放する。2026-10-26の実Unity+HTTP200でMarsのheight/albedo計12 rootをcold memory-only hostとfactoryの両方で取得・decodeし、hash/破損拒否/通信中取消/Dispose寿命を確認した。factoryは既存diskcacheが参加し得るため、cold hostのtransferと別に記録する。Runtime/Scene ViewのUI、カタログ描画、全LODの地表、Player/WebGPU配信、接地・降下は別々に受け入れる。現在の実行結果は最新の作業台帳と検証記録で確認し、保存済みのCPU/HTTP結果を描画・地表配信の成功へ拡張しない。証跡は `TestResults/ChatConsolidation/20261026-163640/Execution02/SolarHttpProbe/http-mars-whole-02/combined-result.json`。

## 配布先の未決事項

採用する外部asset repositoryの名前・公開先URLは配布物を作ってから決める。公開権限は取得していない。カタログの実描画と高精細地表の配信・降下を分離して検証する。

## 合意状態

上記の対象・UI操作・全固体への推定地形・3profile・容量・フルセット先行は対話で選択済み。2026-10-26に利用者がEditorを相談して使うことと、Editor不要の手法を優先することを指示し、実装を再開した。既存の4分4.2秒動画/175件回帰は旧段階の成果で、新計画の合格証拠ではない。

unity-devのUniTask既定はこの段階で追加しない。理由: 既存StreamingHost/IByteRequestはpoll式のengine非依存契約で、同じ本体を.NET/Unity/WebGPUで検証するため。この契約を維持し、UI Toolkitと新Input Systemは継承する。

## 選択小天体の近景描画境界

Runtimeで選択したProcedural小天体は、既存のID seedと推定地表から固定予算の閉じたメッシュを1件だけ作る。単位直径の頂点とLogicalの2R基底を使い、中心の巨大絶対座標をfloatへ変換しない。カメラ別の現フレームsnapshot、DrawTransform、GpuFrameを既存Core境界から受け取る。表示用の手続き姿勢はworld alignedで、実測の回転・形状・画像ではない。

太陽方向と放射照度、太陽円板の角半径、主要32天体から選ぶ最大4遮蔽球を同じ暦・Logical差分から求め、専用のper-draw入力へ渡す。既存32天体の照明slotを小天体へ流用しない。SMB1のアルベドを無彩色Lambert表示の代理反射率として使い、実測色や厳密な測光モデルとは扱わない。既存の太陽円板・球遮蔽近似の範囲で、手続き形状の自己遮蔽や他の小天体による掩蔽は未受入である。

同じカメラで入力・shader/passを検査してメッシュの提出が成立した場合だけ、その選択行の点表示を抑止する。SubmittedはAPI提出の結果であり、対象のGPU描画・深度・画像の合格を意味しない。入力を解決できない場合は理由を保持し、点の置換を行わない。新規メッシュ・材質・camera packet登録は所有者のDisposeで解放する。

RuntimeとScene Viewの選択対象へ同じ描画本体を接続する。Scene Viewは現在のScene詳細32天体のLogical値と照明設定を読み取り専用frameへ複製し、所有ViewのCameraだけへ描画する。編集した位置を別のcached simulationで代用しない。Detach・Scene変更・Play移行で一時描画資源を解放し、現在の視点を保持する。GPU・複数View・地表の接地と着陸・Windows Player／WebGPU・実入力の受入は別工程で、ReadyとLandは変更しない。
