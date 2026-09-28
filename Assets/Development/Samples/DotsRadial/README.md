# DOTS Radial Research Base

URP向けに製造したOmni Radial Material Shader 22件を、DOTSが所有する描画データから確認するDevelopmentサンプルです。配布用`Assets/Omni`にはまだ入れず、`Assets/Development/Samples/DotsRadial`内で実装、Scene、生成Material、テストを完結させています。

## Scene

- `Scenes/DotsRadialResearchBase.unity`
  - 17個の3D系Material Shaderを、Play Modeで観測した互換性に基づき6個のEntities Graphics経路と11個のEntity所有明示描画adapterへ分けます。
  - RendererはForward+固定です。
  - 追加負荷は0、4,096、16,384、65,536 Entityから選べます。
  - Material種類、Entity数、毎frame更新率を別々の軸として扱います。BRGまたはEntities Graphicsの一方が常に速いとは仮定しません。
- `Scenes/DotsRadial2DLab.unity`
  - 5個のRenderer2D Material ShaderをEntity所有のLogical poseから専用`ScriptableRendererFeature`へ提出します。
  - `SpriteRenderer`、`SpriteMask`、Companion Componentは使いません。
  - 色を出す4 Shaderは個別のカードとして表示します。4番目の`Sprite-Mask`はShader自身が`ColorMask 0`なので、空き枠として見えるのが正常です。
  - 現在のOmni Renderer2D Player受入はFail Closedのため、このSceneもEditor観測用です。

両Sceneとも完成時のGameObject geometryは0です。`MeshRenderer`、`Terrain`、`ParticleSystem`、`SpriteRenderer`をSceneへ置かず、Camera、Light、UI Toolkit、DOTS bootstrapだけを保存します。Sceneを編集時に開くとEditor Worldへ3D Galleryの21 Entityまたは2Dの5 Entityを一重に構築し、Scene切替とPlay移行で解放します。編集時に4,096～65,536件の負荷Entityは自動生成しません。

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
- Scene Viewで展示物をLMB: Unity標準の`EntitySelectionProxy`として実Entityを選択。2Dの不可視`Sprite-Mask`は編集用`?`マーカーから選択
- Scene ViewでEntity選択後にF、または標準Hierarchyの選択行をダブルクリック: 同じEntityへ`far → near → far`でフォーカス
- Scene ViewでEntity選択後にAlt+LMBドラッグ: EntityのLogical中心の周囲を公転。Entityの姿勢は変えません
- Radial Scene ViewでEntity選択後にホイール: そのEntityのLogical中心と外接直径を基準に接近 / 離脱
- Standard Scene ViewでEntity選択後にホイール: 有限culling proxy上のUnity標準ズームへ委譲

HUDから追加Entity数と更新率を変更できます。65,536 Entityかつ100%更新は意図的な高負荷条件です。

説明判定はCollider、Physics Raycast、GPU Picking、GPU Readbackを使いません。Logical位置を現在のRadial Camera設定で有限なパネル座標へ投影し、3Dは最大22件、2Dは5件だけをCPUで比較します。負荷Entityは個別選択せず、点群全体を1つの対象として説明します。`Sprite-Mask`は色を書かないため、2D Sceneでは薄い`?`マーカーを選択入口として表示します。

Scene ViewのEntity選択はこの説明判定とは別です。Entities Graphics展示はUnity標準のBRG Pickingを使います。明示3DのShader展示11件とUnlit製の床1件、Renderer2Dの5件は、Editor専用の色プレビューと選択専用BRGへ同じ実Entity ID、形状、深度を提出します。選択候補のあるサンプルScene View CameraではUnity標準Pickingを優先し、OmniのGameObject用自前Pickerがそのクリックを取得しないようにします。選択専用BRGは通常CameraやLightの色描画を増やしません。返された`EntitySelectionProxy`の1 EntityだけをO(1)で現在の表示空間へ接続し、Inspectorと標準Hierarchyへ同期します。選択輪郭はUnityの`Selection Outline`設定に従います。Hierarchyノードの照合ではEntity IDだけでなくWorldのSequenceNumberも確認し、別Worldの同じEntity IDへ誤同期しません。Hierarchyが同じEntityのProxyを作り直した場合は、操作開始時に保存したWorldとEntityを現在のProxyと照合し、別Entityや失効したEntityへのフォーカスを防ぎます。RadialとStandardの両表示でEntity componentのLogical中心と外接直径をF、Hierarchyダブルクリック、Alt+LMB公転へ渡します。Standard表示のホイールはUnity標準ズームを使い、有限culling proxyをLogical正本へ逆変換しません。負荷Entity配列や展示中心のCPU選択走査は行いません。

Entities GraphicsとEntity所有adapterが読む`_OmniRadialCamera_*`は、製品の`RadialGlobalRenderSystem`がCameraごとに発行します。Editor専用RenderGraph passは対象サンプルSceneのScene View Cameraへだけ追加され、3D明示展示には元Material、2Dには中立色のRadial Unlitプレビューを使います。2D ShaderとLightの正確な検証はGame Viewを正本とします。Editor用選択BRGはPicking／Selection Outline専用です。

## 生成

開いているEditorのメニューでは次を実行します。

`Tools > Omni Development > DOTS Radial > Build Sample`

生成物は`Generated/`に作られます。22個のMaterialはVerification配下のMaterialを参照せず、製造済みShaderからDevelopmentサンプル自身が生成します。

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
| Renderer2D 5種 | Entity-owned Renderer2D feature | Renderer2D blend-style 0とSprite per-draw値を復元し、色出力4種をGPU画像で観測。`ColorMask 0`のSprite-MaskとPlayerは色出力の合格対象外 |

内部Renderer Shaderについては、製造済みRenderer2D resource、SSAO、Camera MotionVectorsの既存製品契約をこのサンプルから緩和しません。対応機能を実際に動かしたGPU画像とPlayer gateが揃うまでは合格扱いにしません。

## 現在の制約

- Entities Graphics 6.6の公開APIでは、非線形Radialカリングcallbackを差し替えられません。`LocalToWorld`はLogical raw値の正本ではなく、Camera近傍の有限culling proxyです。
- 静的GalleryのEntities GraphicsはScene Viewからも候補に残る有限な観察用Boundsを持ちます。4,096〜65,536件の負荷Entityへ巨大Boundsを適用するとculling性能の意味が変わるため、負荷点群はGame Camera基準の有限proxyを維持します。
- BRG経路は一律採用しません。現行Play ModeでBRG拒否を出さなかった6 ShaderだけをEntities Graphicsへ渡し、拒否された11 ShaderはEntity所有recordをRenderGraph featureからqueue順に明示描画します。
- precise Logical Entityのprevious object packetはDOTS metadataに未実装です。Object Motion Vectorの合格を主張せず、`MotionVectorGenerationMode.Camera`を使います。
- 巨大Logical座標のLight cullingと物理ShadowはEntities Graphics公開APIだけでは既存Omni BRG相当になりません。研究基地近傍の有限展示だけを対象にします。
- 2D Player経路は既存のFail Closedを維持します。
