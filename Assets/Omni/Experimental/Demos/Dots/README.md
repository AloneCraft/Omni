# DOTS Radial Research Base

標準URPのMaterial Shader 17件のRadial版を、DOTSが所有する描画データから確認するDevelopmentサンプルです。サンプルは標準URPのMaterialで保存し、開発環境ではOmni Managerの「対数レンダリング」でRadial版へ切り替えます（「標準からRadialへの変換」）。製品のOmni 0.1はDOTS／Entities Graphicsの対数レンダリングを対象外とし、Omni Managerの対数切替とPlayer BuildをFail Closedにします（ver0.2で対応）。このサンプルはver0.2へ向けた研究用で、Sceneの構築時にRadialCameraを直接設定します。配布用`Assets/Omni`にはまだ入れず、`Assets/Omni/Experimental/Demos/Dots`内で実装、Scene、生成Material、テストを完結させています。

## Scene

- `DotsRadialResearchBase.unity`(このフォルダの直下)
  - 17個の3D系Material Shaderを、Play Modeで観測した互換性に基づき6個のEntities Graphics経路と11個のEntity所有明示描画adapterへ分けます。
  - RendererはForward+固定です。
  - 追加負荷は0、4,096、16,384、65,536 Entityから選べます。
  - Material種類、Entity数、毎frame更新率を別々の軸として扱います。BRGまたはEntities Graphicsの一方が常に速いとは仮定しません。

- `DotsRadialRouteComparison.unity`(このフォルダの直下)
  - DOTS版の見え方を製品の通常GameObject経路と比べる検証用Sceneです。Research Baseと同じCamera・Lightで、02〜10と13〜15の展示を、同じMaterial・Mesh・Logical姿勢のGameObject版（MeshRenderer、Scene BRG対象外）とDOTS版の両方に置きます。床と距離基準の参照物は置きません。
  - `DotsRadialRouteComparison`が経路（GameObject／DOTS）とRadialの有無を切り替えます。GameObject版はactiveのままRendererだけを切り替え、`RadialSceneBatchRendererExclusion`を有効に保って共有BRG sidecarを生成しません。
  - 生成は`build-dots-radial-comparison`、Play中の画像取得は`capture-dots-radial-comparison:gameobject|dots:radial|standard`です。

Research Baseの完成時のGameObject geometryは0です（経路比較Sceneは比較対象としてMeshRendererを持ちます）。`MeshRenderer`、`Terrain`、`ParticleSystem`、`SpriteRenderer`をSceneへ置かず、Camera、Light、UI Toolkit、DOTS bootstrapだけを保存します。Sceneを編集時に開くとEditor Worldへ3D Galleryの21 Entityを一重に構築し、Scene切替とPlay移行で解放します。編集時に4,096～65,536件の負荷Entityは自動生成しません。

## 操作

- RMB保持: 視点取得
- WASD: 前後左右
- Q / E: 下降 / 上昇
- Shift: 高速移動
- Esc: 視点解放
- 展示物へHover: 簡潔な用途と描画経路を表示
- 展示物をLMB: 説明を固定し、Shader名、形状、制約を展開
- 固定中の「次の対象」: 投影上で重なった展示物を切替
- 空き領域をLMB / Esc: 固定説明を解除
- Scene Viewで展示物をLMB: Unity標準の`EntitySelectionProxy`として実Entityを選択
- Scene ViewでEntity選択後にF、または標準Hierarchyの選択行をダブルクリック: 同じEntityへ`far → near → far`でフォーカス
- Scene ViewでEntity選択後にAlt+LMBドラッグ: EntityのLogical中心の周囲を公転。Entityの姿勢は変えません
- Radial Scene ViewでEntity選択後にホイール: そのEntityのLogical中心と外接直径を基準に接近 / 離脱
- Standard Scene ViewでEntity選択後にホイール: 有限culling proxy上のUnity標準ズームへ委譲

HUDから追加Entity数と更新率を変更できます。65,536 Entityかつ100%更新は意図的な高負荷条件です。

説明判定はCollider、Physics Raycast、GPU Picking、GPU Readbackを使いません。Logical位置を現在のRadial Camera設定で有限なパネル座標へ投影し、最大22件（Shader展示17件、距離基準4件、負荷点群1件）だけをCPUで比較します。負荷Entityは個別選択せず、点群全体を1つの対象として説明します。

Scene ViewのEntity選択はこの説明判定とは別です。Entities Graphics展示はUnity標準のBRG Pickingを使います。明示3DのShader展示11件とUnlit製の床1件は、Editor専用の色プレビューと選択専用BRGへ同じ実Entity ID、形状、深度を提出します。選択候補のあるサンプルScene View CameraではUnity標準Pickingを優先し、OmniのGameObject用自前Pickerがそのクリックを取得しないようにします。選択専用BRGは通常CameraやLightの色描画を増やしません。返された`EntitySelectionProxy`の1 EntityだけをO(1)で現在の表示空間へ接続し、Inspectorと標準Hierarchyへ同期します。選択輪郭はUnityの`Selection Outline`設定に従います。Hierarchyノードの照合ではEntity IDだけでなくWorldのSequenceNumberも確認し、別Worldの同じEntity IDへ誤同期しません。Hierarchyが同じEntityのProxyを作り直した場合は、操作開始時に保存したWorldとEntityを現在のProxyと照合し、別Entityや失効したEntityへのフォーカスを防ぎます。RadialとStandardの両表示でEntity componentのLogical中心と外接直径をF、Hierarchyダブルクリック、Alt+LMB公転へ渡します。Standard表示のホイールはUnity標準ズームを使い、有限culling proxyをLogical正本へ逆変換しません。負荷Entity配列や展示中心のCPU選択走査は行いません。

Entities GraphicsとEntity所有adapterが読む`_OmniRadialCamera_*`は、製品の`RadialGlobalRenderSystem`がCameraごとに発行します。明示3D adapterはnon-DOTSのprecise分岐を通り、Camera側の曲線・eye・View行もMaterial値から読むため、描画中Cameraへ公開された共有packetの中心・曲線・eye・View行を、Scene Viewプレビューと同じ`DotsRadialPacketUtility`でdrawごとのMaterialPropertyBlockへ書きます。packetが未公開のCameraでは描かず、Material既定値（世界原点・単位View行）へ縮退させません。ラスタ位置と法線はこのblockから作られますが、Light・Shadow・Probe・Fogの物理world位置はobject行列から作られるため、描画行列にはLogical姿勢の有限な物理行列を渡します。有限行列を作れない展示は物理照明を注入できないので描きません。CommandBuffer.DrawMeshにはRenderer相当の物体ごとの照明データが渡らないため、Light Probeを使わない既定Rendering LayerのMeshRendererと同じ`unity_LightData`（メインLight有効）、`unity_RenderingLayer`、環境光SHもblockへ書きます。これがないとLit系の明示展示はメインLightと環境光を失い黒くなります。Editor専用RenderGraph passは対象サンプルSceneのScene View Cameraへだけ追加され、3D明示展示には元Materialを使います。Lightの正確な検証はGame Viewを正本とします。Editor用選択BRGはPicking／Selection Outline専用です。

## 生成

開いているEditorのメニューでは次を実行します。

`Window > Omni Development > DOTS Radial > Build Sample`

生成物は`Generated/`に作られます。17個のMaterialはVerification配下のMaterialを参照せず、標準URPのShader（`Packages/com.unity.render-pipelines.universal/Shaders/`）からDevelopmentサンプル自身が生成し、標準の状態で保存します。

## 標準からRadialへの変換

開発環境（配布しない`Assets/Omni/Development`がある環境）では、DOTSのコンテンツも非DOTSと同じ操作で切り替えます。Omni Managerの「対数レンダリング」（対象範囲はロード済みScene）を押すと、製品の切替が17個のMaterialのShaderをその場でRadial版へ切り替え、「標準レンダリング」で台帳どおり標準URPへ戻します。サンプルのSceneを開くと、Scene Viewの左下の案内がOmni Managerの場所を示します（製品の案内と同じ）。設計は [DevelopmentDocs/Plans/0.2.0/DotsRadialDevelopmentSwitch.md](../../../../DevelopmentDocs/Plans/0.2.0/DotsRadialDevelopmentSwitch.md) です。

- 許可は`Assets/Omni/Development/Tools/Editor/ProjectMaintenance/OmniDevelopmentDotsAllowance.cs`が製品へ登録します。配布パッケージにはこのコードが含まれないため、利用者の環境ではOmni 0.1のとおり拒否されます（`OmniDotsRadialGuard`）。許可がある間、拒否の代わりにOmni Managerへ警告（対数の位置情報を持たないEntityの数、未対応の機能）が出て、Player Buildも警告で通ります。
- サンプルのカタログは、`DotsRadialSampleState`が所有者（`OmniDotsRadialGuard.IMaterialOwner`）として登録します。Rendererを持たない17 Materialを切替の対象に加え、切替後はEditor Worldの展示を作り直します（サンプルのSceneを読み込んでいる間だけ）。
- 保存とコミットの前に、Omni Managerの「標準レンダリング」で標準URPへ戻します。`GeneratedCatalog_ReferencesEveryShaderAndOwnsDevelopmentMaterials`は、保存された状態が標準であることを検査します。状態は`dots-radial-state`で読めます。切替は自動化の`switch-rendering-radial`／`switch-rendering-standard`（Managerと同じ処理）でも行えます。
- GPU撮影（`capture-dots-radial-sample`）と経路比較の対数の列（`capture-dots-radial-comparison:*:radial`）は、Radialへ切り替えた状態でだけ撮ります。標準のままでは理由を示して止まります。

`Build Sample`は有効なURP資産（既定では`Assets/Settings/PC/PC_High.asset`）のRenderer一覧へ、開発用の`DotsRadialForwardPlusRenderer`を足します。製品のURP資産に開発用Rendererを残さないため、生成後は`git checkout -- Assets/Settings/PC/PC_High.asset`で戻してからコミットしてください。RadialCameraを含むPlayer Buildは、ビルド対象のURP資産に`Assets/Omni/Development`のRendererがあると、理由を示して停止します（`OmniForwardRenderingPathValidator`）。


## Coverageの読み方

| 区分 | サンプル経路 | 現時点で主張する範囲 |
|---|---|---|
| BakedLit / ComplexLit / SimpleLit | Entities Graphics / Forward+ | BRG拒否なしを観測したfinite gallery meshへのmaterial適用 |
| Unlit | Entity-owned explicit 3D feature | `_RadialGlobal_RadialScale`のcbuffer配置がSRP Batcher契約を満たさずBRGが拒否するため明示描画。平坦化した床にも同じ経路を使う |
| Lit | Entity-owned explicit 3D feature | SRP Batcher cbuffer不一致でBRG拒否を観測したため明示描画 |
| SpeedTree 7 / Billboard / 8 | Entity-owned explicit 3D feature | BRG拒否を観測したshader card。wind、LOD、専用頂点属性は未受入 |
| Particle 3種 | Entities Graphics quad Entity | shader card。ParticleSystem semanticsではない |
| Spatial Mapping 2種 | Entity-owned explicit 3D feature | DOTS variant不在によるBRG拒否を観測。実AR spatial meshではない |
| Terrain 4種 | Entity-owned explicit 3D feature | DOTS variant不在によるBRG拒否を観測。Terrain layer closure全体の受入ではない |

内部Renderer Shaderについては、SSAO、Camera MotionVectorsの既存製品契約をこのサンプルから緩和しません。対応機能を実際に動かしたGPU画像とPlayer gateが揃うまでは合格扱いにしません。

## 現在の制約

- Entities Graphics 6.6の公開APIでは、非線形Radialカリングcallbackを差し替えられません。`LocalToWorld`はLogical raw値の正本ではなく、Camera近傍の有限culling proxyです。
- 静的GalleryのEntities GraphicsはScene Viewからも候補に残る有限な観察用Boundsを持ちます。4,096〜65,536件の負荷Entityへ巨大Boundsを適用するとculling性能の意味が変わるため、負荷点群はGame Camera基準の有限proxyを維持します。
- BRG経路は一律採用しません。現行Play ModeでBRG拒否を出さなかった6 ShaderだけをEntities Graphicsへ渡し、拒否された11 ShaderはEntity所有recordをRenderGraph featureからqueue順に明示描画します。
- precise Logical Entityのprevious object packetはDOTS metadataに未実装です。Object Motion Vectorの合格を主張せず、`MotionVectorGenerationMode.Camera`を使います。
- 巨大Logical座標のLight cullingと物理ShadowはEntities Graphics公開APIだけでは既存Omni BRG相当になりません。研究基地近傍の有限展示だけを対象にします。
- URPの2D Shader（Sprite／Mesh2D／Sprite Mask）は、製品でRadial変換の対象外です。以前ここにあった2D Laboratoryは削除しました（履歴に残っています）。
- 同じRadial Shaderの非DOTS版をEditorセッション内で使うと（経路比較SceneのGameObject版、同じShaderを使う検証Sceneなど）、以後Entities Graphics展示がSRP Batcher非互換として拒否されマゼンタになります。原因は製品Shaderの`_RadialGlobal_*`のcbuffer配置で、ver0.2で生成器を修正します（`DevelopmentDocs/CurrentWork.md`のRENDER-SRPB-001）。現行版ではEditorを再起動すると解消します。経路比較SceneのEG展示の比較もこの修正後に行います。
