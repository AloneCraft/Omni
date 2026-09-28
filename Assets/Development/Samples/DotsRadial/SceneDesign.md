# Scene Design: DOTS Radial Research Base

## 目的

1つの見栄えだけで「DOTS対応」と判定せず、22 Shaderの資産網羅、描画backend、Entity数、更新率、Radial座標契約を独立して観測できる研究展示にします。

## 3D Research Base

Camera前方を研究基地の展示デッキとして使い、17個の3D系Shader Entityを5列で配置します。Play ModeのUnity診断でBRG拒否を出さなかった6件はEntities Graphics、拒否された11件はEntity所有の明示3D adapterへ送ります。低い列はSurface、中央はVegetationとParticle、奥はSpatial MappingとTerrainです。床、近傍惑星、遠方衛星も互換ShaderのEntityとして生成し、Radialの近距離線形域と遠距離圧縮を同じ画面で観測します。

Scene hierarchyは次に固定します。

```text
DOTS Radial Research Base (Omni.Logical.Transform)
├── Runtime
│   └── DotsRadialBootstrap
├── Research Camera
│   ├── Camera
│   ├── RadialCamera
│   ├── Omni.Logical.Transform
│   └── DotsRadialFlyCamera
├── Research Sun
├── Cyan Research Beacon
└── DOTS Radial HUD
    ├── UIDocument
    ├── DotsRadialHudController
    └── DotsRadialExplanationController
```

保存SceneにはGeometry GameObjectを置きません。編集時はEditor WorldへGalleryの21 Entityだけを構築し、Play開始時はWorldへprototypeと明示描画recordを作り直します。6 Shaderと負荷Entityを`RenderMeshArray`へ、BRG不適合11 ShaderをForward+のDevelopment専用featureへ提出します。明示3DのEditorプレビューは元MaterialをScene Viewへ描き、Game用featureの出力先は変えません。

## 2D Laboratory

Renderer2D専用5 ShaderはForward+限定のEntities Graphicsへ混ぜず、別Sceneに分離します。EntityがLogical poseとcatalog indexを持ち、Development専用Renderer Featureが同じposeからRadial object packetを作って描画します。
Renderer2D本体が通常のrenderer list後に解除するblend-style 0 keywordと、`SpriteRenderer`が通常供給するneutral sprite per-draw値をadapter内だけで復元します。色を出す4 Shaderはカード表示し、`Sprite-Mask`は`ColorMask 0`のため4番目の空き枠として観測します。

```text
DOTS Radial 2D Laboratory (Omni.Logical.Transform)
├── Runtime
│   └── DotsRadial2DBootstrap
├── 2D Laboratory Camera
│   ├── Camera
│   ├── RadialCamera
│   ├── Omni.Logical.Transform
│   └── DotsRadialFlyCamera
├── Global 2D Laboratory Light
├── Radial 2D Probe Light
└── DOTS Radial HUD
```

このSceneはRenderer2D内部resourceを観測する入口ですが、既存のPlayer Fail Closed条件を解除しません。編集時は5 EntityをEditor Worldへ作り、Scene Viewには中立色のRadial Unlitプレビューを描きます。Renderer2D ShaderとLightの色結果はGame Viewで判定します。`Sprite-Mask`の`ColorMask 0`はGame Viewで維持し、Scene Viewの`?`マーカーは選択入口だけです。

## 展示物の説明操作

3D/2Dとも、展示物のLogical中心と範囲をRadial Cameraと同じ設定で画面へ投影します。Hoverでは名称、用途、描画経路だけを出し、LMB固定時にShader名、ファミリー、proxy形状、未検証条件を展開します。重なり候補は固定吹き出し内で順に切り替えます。

Physics Collider、GPU Picking、GPU Readbackは使いません。17 Shader、4距離基準、負荷点群1件、または2D Shader 5件だけを比較するため、負荷プリセットのEntity数はHover判定コストへ影響しません。不可視の`Sprite-Mask`だけは`ColorMask 0`の空き位置へ薄い`?`マーカーを常時表示します。

このCPU判定は説明UIだけに使います。Scene Viewの選択はUnity標準BRG Pickingの表示面と実Entity IDを正本とします。選択専用BRGは単独Sceneで3D明示展示11件と床1件の計12件、または2Dの5件を扱い、Picking／Selection Outlineにだけ形状と深度を提出し、通常CameraやLightには描きません。候補があるScene View CameraではUnity標準Pickingを優先し、OmniのGameObject用自前Pickerによるクリック取得を止めます。RadialとStandardの両表示で、選択後の`EntitySelectionProxy`から`DotsRadialLogicalPose`と外接直径をO(1)で解決し、F、Hierarchy行ダブルクリック、Alt+LMB公転のLogical基準にします。Hierarchyが同じEntityのProxyを再生成しても、開始時のWorldとEntityを現在選択中の生存Proxyと照合してから一度だけフォーカスします。Radialホイールは選択EntityのLogical基準を使い、StandardホイールはUnity標準ズームを使います。有限culling proxyをLogical正本へ逆変換せず、展示中心だけから代理選択しません。

Camera packetはDevelopment専用Featureで再生成せず、`RadialGlobalRenderSystem`のCamera別packetを正本とします。3D Entities Graphicsは`GlobalShaderPacket | SceneViewViewportContent`を要求します。2DはScene Viewに実描画があるときだけ`SceneViewViewportContent`を追加します。Camera別GPU領域を持つScene BRG専用の`CameraRelativeInstanceData`は要求しません。Scene Viewの表示とUnity標準Pickingは同じCamera packet、形状、深度を使い、Logical Navigation Anchorは選択Entityのraw componentから解決します。

## 負荷軸

| Preset | 追加Entity | 用途 |
|---|---:|---|
| Gallery | 0 | ShaderとScene構成の目視 |
| Research Wing | 4,096 | Entities Graphics互換6 Shaderの通常反復 |
| Orbital Field | 16,384 | Entities Graphics CPU upload/culling傾向 |
| Survey Stress | 65,536 | Entities Graphicsの明示的stress |

更新率は0%、1%、10%、100%です。静的Entity数とLogical packet更新コストを混同しないため、HUDへ同時表示します。

## 合格境界

- カタログは22件で、Shader名と実Material参照が一致する。
- 3D SceneはForward+ Rendererを選び、実測互換6件をEntities Graphics、拒否11件をEntity所有の明示adapterへ登録する。
- 2D Sceneは5件をEntity所有adapterへ登録する。
- 編集時のScene Viewでも3D Gallery 21件と2D 5件を実Entityとして生成・描画し、負荷Entityは自動生成しない。Scene切替、Play移行、World再生成時の所有を一重に保つ。
- 明示3D 12件（Shader展示11件と床1件）とRenderer2D 5件の選択は実Entity IDを持つPicking／Selection Outline専用BRGで行う。通常CameraとLightへの追加色drawは0件とする。
- Scene内に`MeshRenderer`、`Terrain`、`ParticleSystem`、`SpriteRenderer`がない。
- Logical poseが正本で、Unity `LocalToWorld`は有限culling proxyに限定される。
- 静的なEntities Graphics展示9件のproxy boundsは、超遠距離確認物をScene Viewの`F`でフレームした視点からもUnity標準Pickingの細いfrustumへ提出できる有限範囲を持つ。編集時はEntity構築直後にproxyを初期化し、Cameraが動いた場合だけ更新する。負荷Entityのboundsは広げない。
- 2D、Terrain closure、SpeedTree wind/LOD、Particle semantics、巨大座標Shadow、object motionを未検証のまま合格表記しない。
