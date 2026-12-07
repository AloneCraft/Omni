# Radial 比較表示

## 目的と範囲

比較表示は Scene View において Standard と Radial の見え方を比較するための表示状態である。Game View と Player の描画状態、Scene の保存データ、Selection の有無を変更しない。

操作は [SceneViewRadialOverlay](../Assets/Omni/Core/Documentation/SceneViewRadialOverlay.md)、入力と状態所有は [SceneViewNavigation](SceneViewNavigation.md) を参照する。

## 対象契約

- 比較対象集合は Legacy Renderer、BRG、Terrain を含む各対応描画経路から構成する。
- `ExternalDrawPaths` で登録する外部描画経路（Earth2 の地表など、Omni の Renderer 収集の外で描く物）は、Omni が形を知らないため、比較表示へ自分で従う。
  - 変形後: 客観で変形後が Shading 以外のカメラでは、`ExternalDrawPaths.SuppressesComparisonTargets(camera)` を見て描画を止める（Omni はこの経路の描画を止められない）。
  - 変形前: `ExternalDrawPaths.DrawsStandardComparison(camera)` が true（客観で変形前が Shading）のとき、`CreateStandardComparisonFrame` の写像しない値と、目の位置を中心にした姿勢で、同じ物をもう 1 回描く。視野は物理の視野で選べる。変形前の Wireframe は描かない。描いた部品の数を `ReportStandardComparison` で報告する（`comparison-status` の `externalStandard`）。
  - 対応点の線: `ExternalDrawPaths.RegisterComparisonPoints` で、面の上の点（経路が決めた姿勢の局所の位置）を渡す。Omni の対象と同じ変形前・変形後の packet で GPU が両端を求める。点は float なので、写像の中心の近くに基準の姿勢を置く。Earth2 は地球全体の 10 度ごとの格子と、写像の中心の真下から 10 m〜1,000 km の輪（8 方向）を渡す。
- 無効（`enabled == false`）または非アクティブ（`activeInHierarchy == false`）の Renderer／Terrain は、Unity 標準の Scene View と同じく変形前・変形後・Wireframe・対応点の線・Picking のどれにも出さない。Scene BRG は非アクティブの Renderer も resident として保持し（描画はしない）、その恒久抑止から比較対象集合へ戻るため、集合は active で絞らず、描画と Picking の入口（`LinearReferenceMeshRenderer.TryGetTarget`／`TryGetTerrainTarget`）で判定する。
- 表示、Picking、Hover、Outline、Shadow、カメラ単位の抑止は同じ対象集合と所有者情報を使う。見えている対象だけを別の規則で選択・非表示にしない。
- Standard と Radial の切替は Scene View ごとの状態であり、別の Scene View、Game View、Player へ波及しない。
- 比較中に選択対象が変わっても、比較状態は Selection に依存して再構成しない。
- 選択外の対象へ描く物があるのは Standard の Wireframe／Shading、Radial の Wireframe、対応点を結ぶ=ON だけである。それ以外（既定の Standard=None、Radial=Shading）は選択中の輪郭しか描かないため、Repaint ごとに全対象の Logical 姿勢を解決せず選択中の対象だけを走査する。この場合の候補件数は画面内の対象数ではないため、Overlay は「画面内に対象がない」と断定しない。

## 座標と投影の契約

- URP Decal Projector は Renderer ではなく比較対象集合に含まれないが、Radial 側には同じ規約で描く。深度からの復元は目の項（客観では `E - C`）を camera packet から読み、立方体は `E ≠ C` の間だけ画面全体の四角形として描く（体積の内外は復元位置の clip で判定する。`RadialWarpNode.hlsl`）。検証は `DecalComparisonSceneViewTests`。Standard Shading 側の Proxy には Projector が届かないため、Scene View で Standard Proxy を表示している間だけ、Radial 版 Decal Graph の Mesh Pass（DBufferMesh）を同じ Mesh へ重ね描きする（`LinearReferenceMeshRenderer` の Decal overlay。Game/Player は対象外）。Mesh Decal では URP が `_DecalLayerMaskFromDecal` を設定せず 0 のまま `_DECAL_LAYERS` の clip で全画素が落ちるため、overlay の MPB で全 Layer を許可する（RenderDoc で確認）。 Decal overlay の対象は、Projector の Material の Shader が Radial 版 Decal Graph か（`IsGeneratedRadialDecal`）で決め、その記憶は Material ではなく Shader をキーにする（Manager の切替は同じ Material の Shader を入れ替えるため、標準状態で「対象外」と記憶した結果が切替後も残り、変形前に Decal が出なくなっていた。`DecalComparisonSceneViewTests.StandardShading_ShowsDecalAfterSwitchingARenderedStandardScene` が Decal・DecalOctaveDemo・FloorUvDemo で固定。FloorUvDemo は Projector が無効で、市松は床の材質そのもの）。
- Decal overlay を付ける受け手は、Projector の体積（物理座標）と、受け手の元 Mesh の bounds を持ち主の Transform で変換した物理の Bounds との交差で選ぶ。`Renderer.bounds` は使わない。Radial は描画するカメラごとに `Renderer.bounds` を保守 Bounds へ書き換える（`RadialRendererBoundsRegistry`）ため、直前に描いたカメラ次第で物理と食い違い、変形前の Decal が出たり出なかったりしていた（実測: 受け手は原点の 12×0×12、判定時の `Renderer.bounds` は中心 (0, 14.85, -8.44)）。`DecalComparisonSceneViewTests.StandardShading_ShowsDecalWhenRendererBoundsAreNotPhysical` が固定する。
- Decal の表示は 3 状態 × 3 ビューで保証する。状態は「変換前（Manager の標準）」「変換後・標準表示（変換済みで RadialCamera 無効）」「変換後・対数表示」、ビューは「Scene View の変形前」「変形後」「標準カメラ」。RadialCamera が無効な間は比較表示が無く、変形前・変形後とも実物の Projector で描く。状態の切替は Decal Projector の Material も含めて行い、変換前と変換後の Decal Shader を混在させない（`OmniMaterialShaderSwitchService.CollectLoadedSceneMaterials`）。検証は `DecalMatrixTests`（Decal.unity と DecalOctaveDemo、Forward と Forward+、Manager の切替と Scene だけの切替。`run-decal-display-matrix-tests`）。RadialCamera が無効な間は Scene View の設定元 Camera（`WarpCameraOverride`）が null に戻り、有効へ戻しても自動では戻らない。試験は状態ごとに設定し直す。
- Standard overlay の投影行列は URP と同じ `-Y→Z` 回転、scale mode、offset、size を使う。これを省くと床面の一方の UV 軸が潰れ、checker が縞模様になる。
- Standard は変形前の物理位置 `P` を示す。Radial は設定元Cameraの位置 `C` を中心に、`C + F(P - C)` へ対数圧縮した位置を示す。設定元Cameraのギズモ、Standard、Radialを同じScene View視点 `E` から比較し、Radial側の投影で `E` 自体を対数変換しない。
- 比較用のcamera-relative位置は、Standardが `P - E`、Radialが `F(P - C) - (E - C)` である。`F(P - C) - F(E - C)` は対象より視点距離を強く縮めて画面上の巨大化を起こすため、比較表示では使用しない。
- 結果として、Radial側の対象は設定元Cameraの近傍（`F(P - C)` が小さい範囲）へ畳まれ、視点 `E` は線形に引かれるため、`E` が `C` から離れるほどRadial側の見かけの大きさは急に小さくなる（実測、LogDepthVerification、`M`≈1、Scene View 1546x1076、彩度の高い画素数: `|E-C|`=0mで約35万、14.6mで約3.3万、50mで約4.3千、100mで約1.2千、300mで約150、1000mで14、2885mで0。探索ON＝自己中心では同じ `E` でも約3.5万で、`E` の位置に依らない）。検証では、`LookAtDirect` が論理Eyeを動かさない点に頼らず、論理Eyeを `TryMoveCamera` で明示してから比較画像を撮る。
- Shading、Wireframe、対応点の接続線は、同じ `SceneViewRenderContext`、`WarpParameters`、`DrawTransform` から作るcamera-relative packetを使う。表示形式を変えても同じ側の位置と大きさが変わってはならない。
- `Transform.localToWorldMatrix`、`Camera.transform.position`、`_ObjectToWorld`、`_WarpCamPos` などの巨大な絶対 `float` を比較表示の投影正本にしない。Logicalの差分は仮数・指数のままGPUへ渡し、有限なcamera-relative値にした後だけ投影する。
- `Camera.nearClipPlane / RadialCamera.nearClip` はRadial曲線の入力倍率 `M` へ影響する。両者を同じ値にすると `M=1` になるが、曲線自体が恒等になるわけではない。また、対象とScene View視点の両方を変換する誤った座標経路はnear値を揃えても修復できない。

## 両方を収める

客観では、変形後は設定元カメラ C のそばへ縮んで描かれ、変形前は本当の位置に描かれるため、Scene View の目 E が C から離れるほど変形後は急に小さくなり、手では両方を画面に入れにくい。Overlay の「両方を収める」（`OmniViewState.PendingFitBothSides`、`LinearReferenceMeshRenderer.FitBothSides`）は、向きを保ったまま、E を C の真後ろ（視線の逆向き）へ下げて、両方が画面に入る距離を式で求める。

- 目を C の後ろへ d 下げると、変形前 `P−E` と変形後 `F(P−C)−(E−C)` はどちらも C からの相対位置に同じ `d × 前方向` が足されるだけになる。カメラ座標の奥行き z に d が足されるので、`|x| ≤ (z+d)·tan`、`|y| ≤ (z+d)·tan`（画角の 80%）を満たす最小の d が、閉じた式で求まる（`NeedForSphere`。試験は `FitNeedForSphere_MatchesFrustumGeometry`）。
- 位置は Logical の差で求める。地球の表面のように原点から遠い Scene では float の安全な境界が使えないため、`Omni.Logical.RenderPose` の差を使う。
- 収める対象は、選択中の Renderer があればそれ、無ければ C に近い順に最大 8 個。変形後は全部の球を入れ、変形前は C に最も近い物の中心だけを入れる。変形前の物は C から遠くて大きく、全体を入れると変形後が点になるため。背景（近い物の大きさの中央値の 20 倍を超える物。地面や空）は対象から外す。
- 外部描画経路（Earth2 の地表など）は Renderer ではないため対象にならない。対象が無いときは `Unavailable(no-targets)` を返し、目は動かさない。
- 確かめは `comparison-set:fit=true` の次の描画の後に、`comparison-status` の `fit`（距離・対象数・背景として外した数）を読む。

## None の表示契約

- Standard=None は変形前の比較対象を描画しない。
- Radial=None は変形後の比較対象を描画しない。
- Standard=None、Radial=None、対応点を結ぶ=OFF の組み合わせでは比較対象はゼロ件である。背景、グリッド、カメラ／ライト等のギズモは残る。
- 比較対象の抑止は beginCameraRendering から endCameraRendering までの camera packet に閉じる。Renderer.enabled、GameObject の active、Hierarchy の目アイコン、BRG backend mode を表示切替のために変更しない。
- 両方 None でも比較入力ルーターは Scene View の左クリックを所有する。比較対象は選択せず、表示契約に含まれない通常対象だけを既存フォールバックで選択できる。

## 確認

比較表示の変更では、Legacy／BRG／Terrain の描画対象、Picking／Hover／Outline／Shadow、camera packet slot 単位の抑止、Scene View 間の隔離をそれぞれ確認する。通常表示、両方 None、復帰の GPU 画像で対象ピクセルが存在する、消える、再び存在することを検査し、背景だけの一致を合格証拠にしない。実入力と選択結果も含める。共通手順は [Verification](Verification.md) を参照する。

## 比較表示の負荷上限

- Standard Shadingは対象ごとに固有のMaterialPropertyBlockを持つプロキシRendererを描くため、同時に出す数を近い順に256個までに限ります（`MaxStandardProxies`）。数千個を同時に出すとGraphics Ring Bufferを使い切り、GPUが数秒止まってD3D12デバイスが失われます（2026-10-02に実際にEditorが落ちました）。打ち切った分はOverlayに「負荷上限のため N 件を描画していません」と出し、`Hit`／`Miss`の判定には影響しません。上限を超えた対象もプロキシを作らないだけで、Wireframe と対応点の線は描きます。
- 頂点の予算（1 対象 `MaxVerticesPerObject`、1 フレーム `MaxVerticesPerFrame`）は、CPU で頂点をワープする選択中の Shading 輪郭だけに掛かります。Wireframe と対応点の線は GPU の頂点シェーダーでワープするので、頂点の多い対象（EarthToMoon の発射台の 138,508 頂点など）でも描きます。Radial Shading は実物の GPU 描画なので上限はありません。
- **対応点の線の本数は、対応が読める数に絞ります（2026-11-24、利用者の指摘「接続線の意味は対応を見つけ出すこと。線が多すぎるとわからなくなる」）**。以前は頂点 1 個につき 1 本で、CosmicScale では 1 フレームに 636 万本でした。今は、画面での外接球の半径が 48 画素増えるごとに 1 本ずつ増やし（遠い物は点のように小さく、何本引いても同じ向きに重なるので 1 本）、1 つの物で最大 12 本（選択中は 96 本）、1 フレームで 1,500 本までです（`ConnectionLinesPerObject`・`ConnectionLinesPerSelectedObject`・`ConnectionLinesPerFrame`・`ConnectionPixelsPerLine`）。線を引く頂点は、頂点数と互いに素な、頂点数の黄金比の近くの歩幅で散らして選ぶので（`ResolveConnectionSampleStride`、シェーダーの `_ConnectionSample`）、同じ頂点を二度選ばず、物の全体に散らばります。背景（目が内側にある物。銀河・宇宙全体など）には引きません。外部描画経路の点も、同じ仕組みで最大 96 本です。試験は `OmniConnectionSamplingTests`、数は `comparison-status` の `connectionVertices`（線の本数）です。
- 対応点の線の上限（`MaxLines`）は、線を描く対象の数で数えます。以前は頂点の数で数えて近い順に配っていたため、写像の中心の近く（線が点になる）の対象と頂点の多い 1 対象で上限を使い切り、線の見える遠い対象に 1 本も届きませんでした（2026-11-23）。CPU で線の長さを見積もって配る対象を絞る方法は、客観で視点が写像の中心から離れると GPU の描く位置と合わず、見えている線まで消したので使いません。
- 線が実際に配られたことは `verify-comparison-connection`（客観・対応点ありで、視点を設定元カメラに合わせたとき、横へずらしたとき、さらに左右へ 40 度ずつ向きを変えたときのどれでも、線を配った対象が 1 つ以上あること）で確かめます。外部描画経路の線がある Scene（Earth2）では、その経路が変形前を 1 区画以上描いたこと（`externalStandard`）も確かめます。既存の `capture-sceneview` は Scene View の重ね描き（比較表示・対応点の線）を写さないので、画像の差分では線の有無を判定できません。状態と数は `comparison-status`、設定は `comparison-set:`（`explore`・`standard`・`radial`・`connection`・`move`・`turn`・`align`・`fit`）で読み書きします。

## 受入の組み合わせ（`verify-comparison-matrix`）

開いている Scene で、比較表示の 11 通り（客観で変形前・変形後を Shading／Wireframe／None、対応点の有無、両方を収める、横へずらす、向きを変える、主観）を順に変え、描いた数で判定します。画像ではなく数で見るのは、`capture-sceneview` が重ね描きを写さないためです。

- 変形前を Shading にしたら、対応点を消しても変形前が描かれる（`standardProxies` または `externalStandard`）。2026-11-23「対応点を消したら何も表示されない」の回帰。
- 変形後を Shading 以外にしたら、変形後は隠れる（`suppress=True`）。主観では隠れない。
- 対応点を付けたら、視点を動かしても向きを変えても線が配られる（`connectionVertices` が 1 以上）。消したら 0（客観の段）。
- 両方を収める（`fit`）が `Fitted(...)` を返す。
- 対象が 1 つも無い Scene（VG の区画が未生成の Moon など）は、通ったことにせず `Unavailable reason=no-subjects` を返す。

実行は、対象の Scene（EarthToMoon、Earth2 など）を開き、`switch-rendering-radial` で対数描画にしてから `verify-comparison-matrix` です。終わると設定と視点を元へ戻します。**Picking（選択できるか）は実入力が要るため、この検査には含みません**。選択の確かめは、既存の `run-overlay-brg-regression-tests` と Scene View の入力の受入（`DevelopmentDocs/Verification.md` の Picking の節）で行います。

### Edit Mode の VG 地表が出ない不具合（2026-11-24）

- 症状: Moon の Scene View（Edit Mode）で、変形前も変形後も月面が出ない。
- 原因: `PlanetCellDrawSet.TryReuse` は「同じ frame・同じ視点」を `Time.frameCount` で見分けていた。Edit Mode の `Time.frameCount` は Scene View の再描画では進まず、対数描画はカメラ相対で視点も変わらないため、最初の（区画がまだ無い）結果を返し続けた。
- 直し: Edit Mode では、前回の収集から 0.05 秒を超えたら再利用しない。試験は `PlanetCellDrawSetIndexedTests.EditModeDoesNotReuseAnOldResultWhoseFrameCountNeverAdvanced`。
- 調べ方: `planet-status` が `PlanetLayerSource` の状態と最後の収集の進み具合（`LastCollectStage`）を出す。`planet-pump` は Edit Mode の Player Loop を 1 回進める。
- 注意: Editor が前面でないと Player Loop が進まず、区画の生成（GPU の読み戻し）が終わらない。区画が実際に出るかは、前面の Editor で目で確かめる。

## CosmicScale の確認で分かったこと(2026-11-24)

- **選択の輪郭が出ない**: DOTS が原因ではない。選択は Omni の自前の輪郭の経路(`outline=OmniCustom`)で描かれている。頂点数が上限 20,000 を超える物(Alcyoneus は 131,841)は、毎フレーム CPU で変形すると Editor が固まるので、輪郭だけを省く(画面の下に警告が出る)。ワイヤーフレームと対応点の線は GPU で描く。
- **「両方を収める」が選んだ物を無視した**: 球の半径と距離を、2 乗して足す長さ(`math.length`)で求めていた。10²³ m の銀河では float の上限を超えて無限大になり、選んだ物が対象から外れ、近くの小さな物だけで合わせていた。桁あふれしない長さ(`LinearReferenceMeshRenderer.SafeLength`。一番大きい成分で割ってから求める)に替えた。見かけの大きさの並べ替えも同じ形に直した。試験は `FitSafeLength_DoesNotOverflowAtCosmicScale`。`comparison-status` の `fit` に、選択の物が対象にいくつあったか(`selected=`)と、外れた理由(`selectedFailure=`)を出す。
- **変形前が遠いと写らなかった(直した)**: 変形前は縮めずに描いていた(目を中心にした恒等の変形)。Scene View のカメラの描画の間の遠い側は、float の投影行列が壊れないよう「遠い側 ÷ 近い側 ≤ 2²⁰」に抑えられる(`RadialProjectionContract.MaxSafeCullingFarNearRatio`。実測で近い側 0.37 m、遠い側 3.8×10⁵ m)。そのため、それより遠い変形前が切り取られ、CosmicScale では変形前がほぼ写らなかった。変形前を「目を中心にした対数の縮め方」で描くように替えた(`TryCreateStandardProxyPacketFrame` の `identity: false`)。目から出る向きは変えないので、画面上の形・大きさ・位置は縮めない場合と同じで、奥行きだけが縮む。代わりに、遠い変形前と変形後の前後は、正確な距離ではなく縮めた奥行きで決まる。試験用の Scene(`build-comparison-scale-scene`、半径 1 m〜10²¹ m の球)と CosmicScale(天の川・Alcyoneus)で、変形前が写ることを窓の撮影で確かめた。`comparison-status` の `sceneViewRenderClip` が描画の間の近い側/遠い側。

- **「両方を収める」で「Move within bound」の警告が出た(直した)**: 目を一度に遠くへ動かすので、不変条件の監視が「入力なしの移動」と数えていた(銀河の大きさでは 1 フレームで 10²¹ m)。目を動かした直後に `OmniInvariantMonitor.NotifyCameraDiscontinuity` で意図した移動を伝えるようにした(Overlay の他のボタンと同じ)。

- **変形前のワイヤーフレームで全体が青くなった（直した）**: CosmicHierarchy では、目が原点の近くにあり、銀河・超銀河団・宇宙全体などの巨大な球（頂点 13 万個ずつ）の内側にいます。Shading は内側からは裏向きで見えませんが、ワイヤーフレームは裏向きでも描くので、巨大な球の辺が画面の全体に何重にも重なり、位置関係が読めませんでした（`comparison-status` の `wireEnclosing=26`）。目が物の内側にある背景（箱に内接する楕円体の内側。`IsEyeInsideEnclosingShape`）は、変形前のワイヤーフレームを描かないようにしました（Shading と同じ見え方になります）。外接球で判定すると、目が球の中にあっても物の外にある、大きく平たい床や地形まで外れるので、内接する楕円体で見ます（平たい物は内側を持たないので背景ではありません）。変形後は距離を対数で縮めるので、この問題は起きません。小さくて頂点の多い物は、画面で青い円盤になりますが、位置は読めます。

- **客観の矩形範囲選択が、写っている物を選ばなかった（直した）**: CosmicHierarchy の客観で、変形後が集まる点を囲んでも、何も選ばれませんでした（2026-11-24）。`marquee-diagnose`（選択を変えずに経路ごとの当たりを見る診断）で、変形後の GPU の ID 描画が、**画面全体を囲んでも 0 件**（主観では当たる）、変形前の物理の箱が 89 個中 55 個で取れない（宇宙の大きさで float に収まらない）ことを確かめました。客観の GPU の ID 描画が当たらない原因は、まだ特定していません。そこで、両側とも「両方を収める」と同じ Logical の相対位置から画面の円を求め、矩形と重なる物を選ぶ判定を足しました（変形前は `P−E`、変形後は `F(P−C) − (E−C)`。`AddLogicalMarqueeHits`・`TryProjectSphereToGui`。表示していない側は使わず、背後の物は変形前の側では選びません）。既存の経路（GPU・物理の箱・Unity 標準）は残し、当たりを合わせます。試験は `OmniLogicalMarqueeTests`。変形後の物は中心の 1 点に集まっているので、その点を囲むと、重なって見える物が選ばれます（背景を除いて、CosmicHierarchy で 74 個ほど）。**背景（目が内側にある物。CosmicHierarchy では `ObservableUniverse Body`・`MilkyWay Body`・各種の `...Boundary` など 13 個）は、矩形選択の結果から、どの経路の当たりでも除きます**（2026-11-24、利用者の判断）。変形後は距離を圧縮して全部の物を 1 点へ集めるので、変形前の側だけで外すと、その点を囲むたびに背景が選ばれていました。ヒエラルキーでの選択やクリックには影響しません。試験は `OmniMarqueeBackgroundTests`。`marquee-diagnose` の `circles` には、背景の物に ` bg` の印が付きます。`picking-diagnostic` は、実際の矩形選択の経路ごとの当たりの数と、適用した直後の選択の数（`lastMarquee`）を返します。

- **色の意味（2026-11-24、利用者の指摘）**: 変形前は**青**、変形後は**橙**（ワイヤーフレームも、Shading の選択中の輪郭も）、対応点の線は白〜黄です。以前は、選択中のワイヤーフレームだけが、変形前は水色、変形後は薄い黄色へ別の色に変わり、青と水色のどちらが変形前か分かりませんでした。今は、選択中でも色の系統を変えず、同じ色の明るさだけを点滅させます（`ResolveSelectedWireColor`。暗くなる底は元の 0.5 倍）。試験は `OmniWireColorTests`。

- **選択中の物に、輪郭の円と名前を出す**: 頂点が 2 万個を超える物(宇宙の球は約 13 万個)は、CPU で毎フレーム変形する選択の輪郭を省くため、何を選んでいるか分かりませんでした(2026-11-24)。選択中の物の外接球を、矩形選択と同じ Logical の相対位置から画面の円へ写し、変形前は青、変形後は橙で描きます(`DrawSelectionRings`。明るさだけ点滅)。円の右上に「名前(変形前/変形後)」を添えます。上限は円 60、名前 12。目が内側にある背景、背後、画面外の物は描きません。円の半径は 8〜20000 点に収めます(`ClampSelectionRingRadius`)。試験は `OmniSelectionRingTests`。

## AI が見た目を確かめる撮影

- `capture-sceneview-window:<.png の絶対パス>`(`Tools/Invoke-OmniOpenEditorCommand.ps1`): Scene View の窓の絵を、利用者が見ているとおりに撮る。比較表示の変形前・変形後・輪郭・対応点の線・Overlay まで写る。Unity 内部の窓の描画の読み出し(`GUIView.GrabPixels`)を使うので、窓が隠れていても、Editor が前面でなくても撮れる。
- `capture-gameview-window:<.png の絶対パス>`: 同じ仕組みで、Game View の窓を利用者が見ているとおりに撮る。
- 撮影の部品は `Omni.Development.WindowCapture.OmniWindowCapture`(`Assets/Omni/Development/Tools/Editor/WindowCapture/`、組み立て単位 `Omni.Development.WindowCapture`)。試験からは `Capture(EditorWindow)` で絵(`Texture2D`)のまま画素を調べられる。写るのは窓が最後に描いた絵なので、設定を変えた直後は描き直しを待ってから撮る。Unity の版が変わって内部の関数が無くなると `IsAvailable` が false になり、`OmniWindowCaptureTests` が失敗して知らせる。
- `capture-sceneview:` は Scene View のカメラだけを描き直すので、重ね描きは写らない。見た目の確認には窓の撮影を使う。
- 切り分けの実験では、`comparison-set:select=<名前>` で物を名前で選べる。利用者の操作の確認の代わりにはしない。
