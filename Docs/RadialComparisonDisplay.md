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
- 対応点の線の上限（`MaxLines`）は、線を描く対象の数で数えます。以前は頂点の数で数えて近い順に配っていたため、写像の中心の近く（線が点になる）の対象と頂点の多い 1 対象で上限を使い切り、線の見える遠い対象に 1 本も届きませんでした（2026-11-23）。CPU で線の長さを見積もって配る対象を絞る方法は、客観で視点が写像の中心から離れると GPU の描く位置と合わず、見えている線まで消したので使いません。
- 線が実際に配られたことは `verify-comparison-connection`（客観・対応点ありで、視点を設定元カメラに合わせたとき、横へずらしたとき、さらに左右へ 40 度ずつ向きを変えたときのどれでも、線を配った対象が 1 つ以上あること）で確かめます。外部描画経路の線がある Scene（Earth2）では、その経路が変形前を 1 区画以上描いたこと（`externalStandard`）も確かめます。既存の `capture-sceneview` は Scene View の重ね描き（比較表示・対応点の線）を写さないので、画像の差分では線の有無を判定できません。状態と数は `comparison-status`、設定は `comparison-set:`（`explore`・`standard`・`radial`・`connection`・`move`・`turn`・`align`）で読み書きします。
