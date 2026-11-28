---
id: api.csharp-runtime
status: draft
description: "実行時(Runtime)の公開の型の一覧。"
---
# C# Runtime API

ビルドした Player でも使える、実行時の公開の型です。分類ごとの一覧は、ソースコードから自動で作っています。

範囲の決め方は [API リファレンスの読み方](../../index.md) を見てください。

<!-- BEGIN GENERATED:api-index (自動生成。手で直さない) -->
### コンポーネント

| 型 | 種類 | 説明 |
| --- | --- | --- |
| [RadialCamera](./components/radial-camera.md) | クラス | Camera に付けて、Radial（対数）描画の論理 Near と論理 Far を持つ Component です。 |
| [RadialSettings](./components/radial-settings.md) | 構造体 | Radial（対数）の写像の設定と、GPU と同じ写像を CPU で計算するメソッドを持つ構造体です。 |
| [RadialCameraToggle](./components/radial-camera-toggle.md) | クラス | Play 中や Player で RadialCamera の有効と無効を切り替え、同じ視点で標準描画と対数描画を見比べる Component です。 |
| [RadialSwitchExcludedCamera](./components/radial-switch-excluded-camera.md) | クラス | 対数への切り替えの対象から、Camera を外す目印の Component です。 |
| [Logical Transform](./components/logical-transform.md) | クラス | Logical の位置・回転・符号付きの XYZ Scale を固定小数点で持つ、姿勢の正本の Component です。 |
| [TransformHierarchy](./components/transform-hierarchy.md) | クラス | Logical Transform の階層の規則を判定する静的クラスです。 |
| [DetachResult](./components/detach-result.md) | 構造体 | Logical Transform の Detach と Bake の結果を返す、変更できない値です。 |
| [DetachStatus](./components/detach-status.md) | 列挙型 | Logical Transform の Detach と Bake の結果の分類です。 |
| [NavigationBounds](./components/navigation-bounds.md) | クラス | Renderer を持たない対象に、Scene View の接近・飛行の基準になる大きさを宣言する Component です。 |
| [RadialIdentityWarp](./components/radial-identity-warp.md) | クラス | 同じ GameObject の Renderer または Terrain を、Radial の Shader のまま恒等の写像で描く Component です。 |
| [RadialRigidAnchor](./components/radial-rigid-anchor.md) | クラス | 同じ GameObject の Renderer を、中心の 1 点だけ写像し、形を保ったまま描く Component です。 |
| [RadialSceneBatchRendererExclusion](./components/radial-scene-batch-renderer-exclusion.md) | クラス | 付けた MeshRenderer を Scene BRG の自動の収集から外し、通常の Radial の MeshRenderer の経路で描く印の Component です。 |
| [OmniNearPatch](./components/omni-near-patch.md) | クラス | 長い三角形の、カメラに近い部分を切り出して細かく描く、近傍切り出しの Component です。 |

### 照明

| 型 | 種類 | 説明 |
| --- | --- | --- |
| [OmniLightProbeSpace](./lighting/omni-light-probe-space.md) | クラス | 表示のために動かした Root と、原点の近くで焼いた Light Probe の空間を対応付ける Component です。 |
| [OmniLightProbeSpaceRequirement](./lighting/omni-light-probe-space-requirement.md) | クラス | 表示 Root に Light Probe の焼いた空間との明示的な対応が必要なことを、Scene に保存する印の Component です。 |
| [OmniAdaptiveProbeVolumeSpace](./lighting/omni-adaptive-probe-volume-space.md) | クラス | 表示 Root の平行移動を、URP の APV の worldOffset に反映する Component です。 |
| [OmniAdaptiveProbeVolumeSpaceRequirement](./lighting/omni-adaptive-probe-volume-space-requirement.md) | クラス | 表示 Root に APV の焼いた空間との明示的な対応が必要なことを、Scene に保存する印の Component です。 |
| [OmniLightingSpace](./lighting/omni-lighting-space.md) | クラス | 巨大な Logical の位置と、焼いた照明のデータが使う有限な空間の位置を、スクリプトから変換する Component です。 |
| [OmniVirtualShadowDynamicCaster](./lighting/omni-virtual-shadow-dynamic-caster.md) | クラス | 動く物・形が変わる物の影を、Virtual Shadows がすぐ描き直すための目印の Component です。 |
| [OmniVirtualShadowsSceneSwitch](./lighting/omni-virtual-shadows-scene-switch.md) | クラス | この Scene では、既定が無効でも Virtual Shadows を使う、という目印の Component です。 |

### 観察カメラ

| 型 | 種類 | 説明 |
| --- | --- | --- |
| [RadialObserverRig](./observer/radial-observer-rig.md) | クラス | RadialCamera が見ている変形後の世界を、別のカメラ（観察の枠）から外側へ引いて見るための Rig です。 |
| [RadialObserverSlot](./observer/radial-observer-slot.md) | クラス | 観察の枠 1 つの設定です。Camera と、レイアウトの上の枠の番号、種類、角度、画角を持ちます。 |
| [RadialObserverOrbit](./observer/radial-observer-orbit.md) | クラス | 観察の枠 1 つの Cinemachine の Virtual Camera を、距離、角度、クリップの範囲について毎フレーム動かします。 |
| [RadialObserverChannelGuard](./observer/radial-observer-channel-guard.md) | クラス | 観察の枠の Virtual Camera を、その枠の Brain だけが拾うように、Cinemachine の Channel を分けます。 |
| [ObserverSlotKind](./observer/observer-slot-kind.md) | 列挙型 | 観察の枠が、周回する枠か、角度を固定した枠かを表します。 |
| [ObserverLayoutPreset](./observer/observer-layout-preset.md) | 列挙型 | 観察の枠の並べ方です。 |
| [ObserverCorner](./observer/observer-corner.md) | 列挙型 | 観察の枠を寄せる画面の隅です。 |

### Logical の型

| 型 | 種類 | 説明 |
| --- | --- | --- |
| [Scalar](./logical/scalar.md) | 構造体 | 位置・距離・Scale に使う Q95.96（192 bit）の固定小数点数です。 |
| [ScalarField](./logical/scalar-field.md) | 構造体 | Scalar を Unity のシリアライズで保存するためのラッパーです。 |
| [RotationScalar](./logical/rotation-scalar.md) | 構造体 | Quaternion の各成分に使う Q1.126（128 bit）の固定小数点数です。 |
| [Vector3](./logical/vector3.md) | 構造体 | Scalar を 3 つ持つベクトルです。差分・方向・Scale に使います。 |
| [Position3](./logical/position3.md) | 構造体 | Logical 座標の位置を表す型です。差分のベクトル（Vector3）と区別します。 |
| [Quaternion](./logical/quaternion.md) | 構造体 | RotationScalar を 4 つ持つ高精度の Quaternion です。Logical 座標の回転に使います。 |
| [Matrix3x3](./logical/matrix3x3.md) | 構造体 | Scalar を 9 つ持つ 3×3 行列です。回転・Scale・Shear を合成した基底に使います。 |
| [Math](./logical/math.md) | クラス | Scalar の定数と、絶対値・整数への丸め・平方根・累乗などの関数です。 |
| [Precision](./logical/precision.md) | クラス | Logical 座標の固定小数点の形式（Q95.96 と Q1.126）を表す定数です。 |

### 単位の型

| 型 | 種類 | 説明 |
| --- | --- | --- |
| [Angle](./units/angle.md) | 構造体 | 1 回転を 2⁶⁴ に分けた循環する角度（Q0.64 の turn）です。 |
| [AngularVelocity](./units/angular-velocity.md) | 構造体 | 角速度を固定小数点で持つ型です。入出力は rad/s、中身は turn/s です。 |
| [Duration](./units/duration.md) | 構造体 | 秒を小数部 64 bit の固定小数点で持つ時間の型です。 |
| [TimeScale](./units/time-scale.md) | 構造体 | 時間の倍率を小数部 96 bit の固定小数点で持つ型です。 |
| [UnitInterval](./units/unit-interval.md) | 構造体 | 0 以上 1 以下の比率を小数部 126 bit の固定小数点で持つ型です。 |
| [Mass](./units/mass.md) | 構造体 | 質量を kg で持つ型です。10 進の係数（最大 38 桁）と 10 進の指数で持ちます。 |
| [Energy](./units/energy.md) | 構造体 | エネルギーを J で持つ型です。10 進の係数（最大 38 桁）と 10 進の指数で持ちます。 |
| [GravitationalParameter](./units/gravitational-parameter.md) | 構造体 | 重力パラメータ μ（m³/s²）を持つ型です。10 進の係数（最大 38 桁）と 10 進の指数で持ちます。 |

### 描画の接続

| 型 | 種類 | 説明 |
| --- | --- | --- |
| [ExternalDrawPaths](./rendering/external-draw-paths.md) | クラス | Omni が集める Renderer・Terrain・BRG の外で描く経路(GPU 駆動の独自の描画など)を、Omni のカメラの準備へつなぐ公開の入口です。 |
| [ExternalDrawRequirements](./rendering/external-draw-requirements.md) | 列挙型 | 外部の描画経路が、Omni のカメラの準備に求めることを表すフラグです。 |
| [RadialViewRegistry](./rendering/radial-view-registry.md) | クラス | カメラの描画ごとに作られる Radial のビューの状態(ViewSnapshot)を公開する入口です。 |
| [ViewSnapshot](./rendering/view-snapshot.md) | 構造体 | 1 回のカメラ描画に対応する、Radial のビューの状態(写像の中心、目の位置、錐台、Near・Far、GPU 用の値)を持つ読み取り専用の値です。 |
| [GpuFrame](./rendering/gpu-frame.md) | 構造体 | シェーダーが写像と目の位置を解くための、カメラ相対の GPU 用の値です。 |
| [DrawTransform](./rendering/draw-transform.md) | 構造体 | 1 台の Radial カメラから見た、1 つの物体の一時的な表示の変換です。 |
| [RenderPose](./rendering/render-pose.md) | 構造体 | Logical 座標で持つ、物体の描画用のワールド姿勢(位置と基底)です。 |
| [RadialGlobalRenderSystem](./rendering/radial-global-render-system.md) | クラス | Radial の描画に必要な値を、物体ごとの MaterialPropertyBlock へ書く公開の入口です。 |
| [OmniMotionBlur](./rendering/omni-motion-blur.md) | クラス | 手前と奥を区別して動きのぼかしをかける、Volume の設定です。 |
| [OmniMotionBlurFeature](./rendering/omni-motion-blur-feature.md) | クラス | 奥行きを見る動きのぼかし(OmniMotionBlur)を、ポストエフェクトの前に 1 回の全画面処理で描く Renderer Feature です。 |

### Sequencer

| 型 | 種類 | 説明 |
| --- | --- | --- |
| [PoseBake](./sequencer/pose-bake.md) | クラス | 固定の演出の姿勢を、等間隔の時刻のサンプル列として Logical のまま焼いたアセットです。 |
| [PoseBakeChannel](./sequencer/pose-bake-channel.md) | クラス | 1 つの対象（カメラ、主光源など）の、時刻のサンプル列です。 |
| [PoseBakeChannelKind](./sequencer/pose-bake-channel-kind.md) | 列挙型 | 1 本のベイクのチャンネルが何を動かすかを表します。 |
| [PoseBakeSampler](./sequencer/pose-bake-sampler.md) | クラス | 焼いたサンプル列から、任意の時刻の値を Logical のまま求める関数です。 |
| [PoseBakeRejection](./sequencer/pose-bake-rejection.md) | 列挙型 | 焼いたサンプルを使えないと判断した理由です。 |
| [BakePlaybackController](./sequencer/bake-playback-controller.md) | クラス | 焼いたデータを使えたかを、シーケンス全体で 1 か所に集める Component です。 |
| [PoseBakeTrack](./sequencer/pose-bake-track.md) | クラス | 焼いた Logical の姿勢で Omni.Logical.Transform を動かす Timeline の Track です。 |
| [PoseBakeClip](./sequencer/pose-bake-clip.md) | クラス | シーケンスの時刻の 1 区間を、どの PoseBake のどのチャンネルで動かすかを持つ Timeline の Clip です。 |
| [LightBakeTrack](./sequencer/light-bake-track.md) | クラス | 焼いた回転、光の強さ、色で Light を動かす Timeline の Track です。 |

### 天体カタログ

| 型 | 種類 | 説明 |
| --- | --- | --- |
| [CelestialCatalogAsset](./celestial/celestial-catalog-asset.md) | クラス | 天体の物理定数（直径、質量、自転軸の傾き、軌道要素）を持つ、唯一の元データのアセットです。 |
| [CelestialBodyAuthoring](./celestial/celestial-body-authoring.md) | クラス | CelestialCatalogAsset に保存する、天体 1 つ分の元の値です。数値は 10 進の文字列で持ちます。 |
| [CelestialCatalogRuntime](./celestial/celestial-catalog-runtime.md) | クラス | Resources に置いた共有の CelestialCatalogAsset を、検証済みの Snapshot として渡します。 |
| [CelestialCatalogSnapshot](./celestial/celestial-catalog-snapshot.md) | クラス | CelestialCatalogAsset から作る、検証済みで読み取り専用の天体のカタログです。 |
| [CelestialBodySnapshot](./celestial/celestial-body-snapshot.md) | 構造体 | 天体 1 つ分の、検証済みで変わらないカタログの値です。 |
<!-- END GENERATED:api-index -->
