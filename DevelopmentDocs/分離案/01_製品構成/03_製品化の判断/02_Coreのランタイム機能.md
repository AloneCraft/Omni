---
spec_id: OMNI-SEP-132
parent_id: OMNI-SEP-13
content_status: 提案
implementation_status: 未着手
verification_status: 未実施
---

# BRG 以外に Core が実行中に行うこと

[Omni 分離案](../../README.md)　／　上位　[製品として必要な組み合わせと販売上の依存](概要.md)

## 調査の範囲

[現在の配布定義](../../../../Packaging/packages.json)、[配布 CLI](../../../../Developer/CompanionPackageBuild.cs)、[Editor の配布ビルダー](../../../../Assets/Developer/Editor/ShaderManufacturing/OmniDistributionPackageBuilder.cs) と Runtime の C# を照合した。左二列は現行コード上の機能と参照先。右列は分離後の推奨で、現時点の単独動作や対応保証を意味しない。Editor の変換器、変換後の Shader 資産、実行時の制御を分けている。

## P1 の描画を成立させる処理

| 役割・代表ファイル | 実行中の仕事 | 製品境界の案 |
|---|---|---|
| [RadialCamera](../../../../Assets/Omni/Core/Runtime/RadialCamera.cs)、[GlobalRenderSystem](../../../../Assets/Omni/Core/Runtime/Render/RadialGlobalRenderSystem.cs) | Camera ごとの投影、写像中心、倍率、描画前後の状態と GPU 入力を管理 | R の本体。標準経路は float、精密値の解決は NR |
| [カリング](../../../../Assets/Omni/Core/Runtime/Render/RadialCullingSystem.cs)、[距離範囲](../../../../Assets/Omni/Core/Runtime/Core/RadialDistanceBounds.cs)、[Bounds 管理](../../../../Assets/Omni/Core/Runtime/Render/RadialRendererBoundsRegistry.cs) | 画面に残す候補、距離、通常 Renderer の範囲を更新。判定できない場合に誤って消さない | 標準経路を R。Logical AABB に依存する計算を NR |
| [Material 契約](../../../../Assets/Omni/Core/Runtime/Render/RadialMaterialContract.cs)、[表示抑止](../../../../Assets/Omni/Core/Runtime/Render/RadialRendererSuppressionRegistry.cs) | 描画経路ごとの対応条件を扱い、同じ物体の欠落と重複を防ぐ | 通常 Renderer で完結。BRG があるときだけ所有権を渡す |
| [深度参照](../../../../Assets/Omni/Core/Runtime/Render/OmniCameraDepthSampling.cs)、[面と視線の交点方式](../../../../Assets/Omni/Core/Runtime/Render/OmniFacePlaneCapability.cs) | 深度を読む際の空間を合わせ、交点方式を使える環境を判定する | R の基本パスと必須 Shader を同版で供給。後処理そのものは分離可能 |
| [ライト表示](../../../../Assets/Omni/Core/Runtime/Render/RadialLightPresentation.cs)、[物理範囲](../../../../Assets/Omni/Core/Runtime/Render/RadialPhysicalBounds.cs) | ラスタ位置と照明空間を分ける。影、照明、Bounds の整合に必要 | P1 が対応を宣言する Lit と影の基本契約。物理データを提供できない経路は拒否 |
| [ExternalDrawPaths](../../../../Assets/Omni/Core/Runtime/Render/ExternalDrawPaths.Managed.cs) | 通常の Renderer 収集外の描画を登録し、DepthNormals と OpaqueColor に参加させる | R が公開する参加口。RG や外部アセット側から利用。G を必須にしない |

## 別の責務として分けられる実行機能

| 機能 | 実際に行うこと | 製品としての位置付け案 |
|---|---|---|
| [Scene BRG](../../../../Assets/Omni/Core/Runtime/BatchRendering/RadialSceneBatchRendererService.cs)、[Batch Renderer](../../../../Assets/Omni/Core/Runtime/BatchRendering/RadialBatchRendererAdapter.cs) | 常駐データ、可視判定、GPU への一括提出と Renderer の所有権を管理 | 初回の P2 に同梱する性能拡張。通常 Renderer を残し、Forward 制限を維持 |
| [Observer](../../../../Assets/Omni/Core/Runtime/Observer/RadialObserverRig.cs)、[Orbit](../../../../Assets/Omni/Core/Runtime/Observer/Cinemachine/RadialObserverOrbit.cs) | 元カメラの写像を別の観察カメラから眺める。Cinemachine による操作は別の連携 | 基本 Observer と切替は P2 に同梱。Cinemachine 連携は Radial の任意拡張。現行の SceneViewRenderContext 参照を調べて分離 |
| [実行時の切替](../../../../Assets/Omni/Core/Runtime/CameraToggle/RadialCameraToggle.cs)、[除外指定](../../../../Assets/Omni/Core/Runtime/RadialSwitchExcludedCamera.cs)、[恒等表示](../../../../Assets/Omni/Core/Runtime/Render/RadialIdentityWarp.cs) | 同じ視点で標準と対数を比較し、特定対象だけ写像しない設定も扱う | 比較・導入支援。Player の切替では Editor の変換・復元を行わない |
| [BakeBinding](../../../../Assets/Omni/Core/Runtime/Bake/RadialBakeBinding.cs)、[空間索引](../../../../Assets/Omni/Core/Runtime/Bake/RadialBakeSpatialIndex.cs)、[遠景キャッシュ](../../../../Assets/Omni/Core/Runtime/Render/RadialFarFieldCache.cs) | 事前計算済みのデータと Renderer を対応付け、遠景のパラメーター更新を節約 | P1／P2 の最適化候補。Bake がなくても基本描画を成立させる |
| [剛体表示](../../../../Assets/Omni/Core/Runtime/Render/Logical/RadialRigidAnchor.cs)、[近傍の切り出し](../../../../Assets/Omni/Core/Runtime/Render/OmniNearPatch.cs) | 中心を写像して局所形状を保つ。長い三角形は視点近くの部分だけ CPU で切り出す | 形状補正の任意機能。現行の近傍切り出しには内部で double を使う部分がある |
| [Terrain パッチ](../../../../Assets/Omni/Core/Runtime/Render/RadialTerrainPatchRegistry.cs)、[植生](../../../../Assets/Omni/Core/Runtime/Render/RadialTerrainVegetationBackend.cs) | TerrainData を基に地表のパッチ、木、Mesh Detail の描画を準備 | Unity Terrain 連携。VG の独自のクラスタ・セル選択と区別 |
| [VFX 登録](../../../../Assets/Omni/Core/Runtime/Render/RadialVfxRendererRegistry.cs)、[遠距離アンカー](../../../../Assets/Omni/Core/Runtime/Render/RadialVfxAnchorTable.cs) | VFX の描画対象とカメラごとの精密なアンカーを管理 | VFX Graph 拡張と NR／LR 側に分ける。VO の VFX 表現とは別の責務 |
| [描画代理](../../../../Assets/Omni/Core/Runtime/Render/Logical/RenderProxyRegistry.cs)、[骨格](../../../../Assets/Omni/Core/Runtime/Render/Logical/FiniteSkinnedPresentation.cs)、[LODGroup](../../../../Assets/Omni/Core/Runtime/Render/RadialLodGroupPresentation.cs) | 高精度データを保ちながら Renderer、対象の骨格、Unity の LOD 評価へ有限な位置や大きさを渡す | Logical の階層を扱う部分は P2。通常の SkinnedMeshRenderer 全般への保証とは分ける |
| [遠いライトの代理](../../../../Assets/Omni/Core/Runtime/Render/RadialLightProxy.cs)、[Light Probe](../../../../Assets/Omni/Core/Runtime/Lighting/OmniLightProbeSpace.cs)、[APV](../../../../Assets/Omni/Core/Runtime/Lighting/OmniAdaptiveProbeVolumeSpace.cs) | 遠距離ライトの相対配置、焼成空間と現在の空間の対応を扱う | 対応する照明経路に必要。精密な差の計算と P1 の通常照明を分ける |
| [仮想シャドウ](../../../../Assets/Omni/Core/Runtime/Render/VirtualShadows/OmniVirtualShadowsFeature.cs) | 主光源の影をページ単位で管理し、画面空間の影へ出力する | 初回は Experimental。[VirtualShadows を通常 URP 向けに独立させる](../04_Virtual/01_VirtualShadowsの独立.md) の独立化へ向けて RenderPose と Radial 深度復元の直接 include を分離 |
| [モーションブラー](../../../../Assets/Omni/Core/Runtime/Render/OmniMotionBlurFeature.cs) | Volume が有効なカメラで奥行きを使って全画面処理を行う | 後処理候補。通常深度と Radial 用の深度供給・変換を別々に試す |
| [水面](../../../../Assets/Omni/Core/Runtime/RadialWaterSurfaceBinding.cs)、[体積霧のリソース](../../../../Assets/Omni/Core/Runtime/Render/OmniVolumetricFogResources.cs) | 外部の水面・霧が使う Material や Shader の接続・復元を行う | 外部アセット向け連携。水や霧のシミュレーション自体を提供するという意味ではない |
| [外部の面へのナビゲーション](../../../../Assets/Omni/Core/Runtime/Render/ExternalNavigationSurfaces.cs) | 外部で描いた面の距離を Scene View の操作に渡す | Runtime にある公開入口。利用場面は主に Editor 操作で、Player の新機能として数えない |

## 分ける前に守ること

P1 の最小試験では BRG、Observer、追加の Renderer Feature、N、L とデモを外す。Camera への登録、描画、解除、復元の一連が通るまで、補助機能が不要だとは判定しない。性能拡張は同じ見た目を保った上で処理時間・GC・GPU 使用量を比較する。機能が無効なときの強制登録や常駐コストも調べる。
