# Shader／HLSL API契約

公開includeは`Assets/Omni/Core/Runtime/Sharders`配下にあります。Logicalの位置・姿勢は高精度型を正本とし、Shaderへ渡す段階でのみ有限の表示座標へ変換します。

| 契約 | 空間・単位 | 実行段階 | 制約 |
| --- | --- | --- | --- |
| Radial頂点変換 | ObjectからRadial clip空間 | 対応する描画Passのvertex段階 | Forward、Depth、DepthNormals、Picking、MotionVectorsで同じ空間契約を使う |
| Object MotionVectors | 現在／前フレームのRadial clip位置 | MotionVectors／XRMotionVectors | `RadialObjectMotionVectors.hlsl`を使用し、履歴が無い場合は偽の速度を生成しない |
| Camera MotionVectors | Camera packetの現在／前状態 | URP Camera MotionVectors | 対数への切替が完了したときに自動で導入する（ManagerのShadersタブで手動の導入・復元も可） |
| Lighting data | Radial raster位置と物理Lighting data | Lit Forward／Forward+ | 物理Lighting dataを注入できない経路はFail Closed |
| Fragment深度 | 物理点を写像した深度（`SV_Depth`） | Forward、DepthOnly、DepthNormals、Picking | 深度を解くためfragmentでも同じ写像を画素ごとに評価する。深度を書く全Passが同じ深度を書く |

変換したShaderの深度Passと色PassはShader Model 4.5（OpenGL ES 3.1相当）を必要とします。WebGL 2とOpenGL ES 3.0では動かないため、RadialCameraを含むPlayer buildはビルド時に止まります。写像・深度・Lighting dataの契約は品質レベルによって変わりません。

## 外部描画経路

Omniが収集するRenderer・Terrain・BRGの外で描く経路（GPU駆動の独自drawなど）は、次の公開APIだけで接続する。独自のcamera packet writerは作らない。

- `Omni.ExternalDrawPaths.Register(Func<ExternalDrawRequirements>)`: Camera準備へ要件を登録する。`CameraPacket`はCamera別packetを有効にし、`SceneViewContent`はScene Viewへ実ジオメトリを提出することを宣言する（Camera別packetも有効にする）。BRG用のcamera-relative instance dataは要求できない。providerはCameraごとにメインスレッドで呼ばれ、例外を出すと自己解除される。
- `Omni.RadialViewRegistry.TryGetCurrent(EntityId, out ViewSnapshot)`: 描画中Cameraの`WarpCenter`（Logical）、`GpuFrame`、Logical錐台、near／farを読む。
- `Omni.Rendering.Radial.DrawTransform.TryCreate(in Position3, in RenderPose, out DrawTransform)`: `WarpCenter`と物体のLogical姿勢から、物体ごとの変換（mantissa／exponent）を作る。`RenderPose.TryCreate`でLogical値から姿勢を作れる。
- `RadialGlobalRenderSystem.WriteRadialTransformParameters`と`WriteGpuFrameParameters`: 上の値をdrawごとのMaterialPropertyBlockへ書く。precise物体のShader（`RadialInject.hlsl`の非DOTS経路）は、この物体ごとの値だけで写像・深度・物理Lighting dataを解く。
- `Omni.ExternalDrawPaths.SuppressesComparisonTargets(Camera)`: そのCamera（Scene View）で、比較表示が実物を隠す指示を出しているか（客観で、変形後がShading以外のとき true）。Omniは外部経路の描画を止められないため、外部経路は描画の登録（`beginCameraRendering`でpassを積むなど）の前にこれを読み、trueなら描かない。シェーダーが対数かどうかによらず、Renderer収集外で描く経路はすべて従う。

外部経路が持たないもの（現時点）: 比較表示の変形前の表示・Wireframe・対応点の線、Picking（`Unavailable`）、Omniが管理する影。これらを外部経路でも扱う共通の入口は未整備である。

## 実在includeと入口

- `Assets/Omni/Core/Runtime/Sharders/RadialWarpNode.hlsl`: Shader GraphのCustom Function入口。`RadialKeepObjectPosition_float`、`RadialGetLogicalViewDirection_float`、`RadialPreserveEmission_float`、`RadialPreserveDecalAlpha_float`、`RadialPreserveFullscreenColor_float`、`RadialFullscreenDepth_float`を公開する。`half`版も同名で用意されている。`RadialPreserveFullscreenColor`は色を変えない恒等ノードで、Fullscreen GraphのScene Depthを物理の値へ戻す置換を有効にする。`RadialFullscreenDepth`はFullscreen GraphのDepth Writeが書く物理の深度を写像後の深度へ直す（Mode 0=Eye、1=Linear01、2=Raw）。この2つは変換器がGraphへ自動で挿入する。
- `Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl`: ShaderLab／HLSL変換が使うRadial packet、座標変換、深度復元の共通実装。
- `Assets/Omni/Core/Runtime/Sharders/RadialVertexHooks.hlsl`: `RadialInject.hlsl`の後で読み、URPの頂点入口をObject空間からcamera-relative mapped clip空間へ接続する。単独includeしない。
- `Assets/Omni/Core/Runtime/Sharders/RadialObjectMotionVectors.hlsl`: 現在／前フレームのObject位置からMotionVectorsを作る専用入口。通常Forward Passへ流用しない。

`RadialKeepObjectPosition_float`の`PositionOS`はObject空間で、出力もObject空間である。実際のRadial投影はvertex hookが行う。`RadialGetLogicalViewDirection_float`もObject空間位置を入力し、fragment lightingへ渡す正規化前の論理視線方向を出力する。Shader Graph includeは全Passへ展開されるため、ShadowCasterとMetaではhookが自動的に無効化される。

URPがGraphへ渡す視線（`IN.*ViewDirection`）は、Radialでは論理視線にならない（写像後のworld位置から求めた別の方向になり、球の法線との内積が0になる）。URPの`BuildSurfaceDescriptionInputs`がRadialのマクロ置換より前に展開されるため、フックでは直せない。そこで変換器は、生成する写しのGraphの中で、`View Direction`ノード（Object・View・World）を`RadialLogicalViewDirectionWS_float`／`OS_float`／`VS_float`（入力はObject空間位置、出力は正規化した論理視線。Radialを使わない描画ではURP標準の視線と同じ）のCustom Functionへ差し替え、視線の入力が未接続の`Fresnel Effect`・`Reflection Probe`・`Sample Reflected Cubemap`へ論理視線をつなぐ。利用者はGraphで普通の`View Direction`ノードを使えばよい。Tangent空間の`View Direction`、`View Vector`、Parallax系、Sub Graphの中の視線は差し替えられないため、変換時とOmni ManagerのShadersタブで警告し、利用者が「確認済み」にできる（詳細・解除方法は`DevelopmentDocs/RadialGenerator.md`の「視線（View Direction）」）。Emissionブロックを持つLit GraphのPBRライティングの視線は、これとは別に、変換器が論理視線を頂点で求めてEmission恒等ノード経由で渡す。

Shader Graphの頂点ステージでは、URPが`VertexDescriptionFunction`（頂点側のCustom Interpolatorなど）を`GetVertexPositionInputs`より先に評価する。このとき`View Direction`ノードの値は、まだ論理視線を保存していないため、URP標準と同じ物理視線（カメラ位置 − 頂点のworld位置）で求める。保存済みの論理視線を使うのは、`GetVertexPositionInputs`の後に呼ばれる頂点SH・tangentの計算だけである。以前は未設定の0ベクトルが返り、View Directionを使うSubGraphのFog（空間の霧など）が標準と食い違った。なお`Fog`ノードはURP標準の`shadergraph_LWFog`が物理のworld位置とView行列から距離を求めるので、この経路の影響を受けない。

相対includeは元Shaderの論理位置を基準に解析し、同梱sidecarへ決定的に写します。UsePass、Fallback、Dependency、CustomEditorは解析対象です。公式パッケージの未変換Passへ描画が逃げる参照は製造検証の失敗として扱います。
