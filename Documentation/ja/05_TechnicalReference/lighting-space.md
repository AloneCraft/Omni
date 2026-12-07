---
id: technical.lighting-space
status: draft
description: "ラスタライズは写像後の位置、照明は写像前(物理)の位置で行うこと、法線と視線の扱い、光源の置き方、Light Probe・APV・Lightmap の空間、物理の照明データを渡せない経路で止まること。"
---
# ライティングを評価する空間

Omni の対数描画では、画素をどこに描くか(ラスタライズ)と、その画素をどう照らすか(照明)を、別の空間で計算します。このページは、照明に渡す位置・法線・視線の定義と、ベイクした照明データの空間の対応を示します。

## 要点

- ラスタライズは写像後の位置 $\mathbf{p}'$、照明は写像前の物理の位置 $\mathbf{p}_{\text{phys}}$ で行います。法線と視線も写像前の値を使います。写像のヤコビ行列で変えた法線は、照明に使いません。
- 自己中心の Camera では、写像は視線の向きを保つので、照明の結果は標準の描画と同じになります。安全域の中では、位置・遮蔽・照明・影・Lightmap が標準と同じ画像になることを約束しています。
- 物理の照明データを正しく渡せない Lit の経路は、もっともらしい照明を作らず止まります(Fail Closed)。

## 記号

| 記号 | 意味 | 空間 |
| --- | --- | --- |
| $\mathbf{p}$ | 画素の面上の点の、目からの差 | 論理空間(写像前) |
| $\mathbf{p}'$ | $\hat{\mathbf{u}}\,F(\lVert\mathbf{p}\rVert)$。ラスタの位置 | 描画空間(写像後) |
| $\mathbf{p}_{\text{phys}}$ | $\mathbf{p} + \mathbf{c}_{\text{unity}}$。照明・影・Probe の位置 | 物理の位置(Unity のワールド座標の形) |
| $\mathbf{c}_{\text{unity}}$ | Unity の Camera の位置(`_WorldSpaceCameraPos`) | Unity のワールド座標 |
| $\mathbf{n}$ | 写像前の法線 | 論理空間 |
| $\mathbf{v}$ | 面から目への向き $-\mathbf{p}/\lVert\mathbf{p}\rVert$ | 論理空間 |
| $\mathbf{L}$ | 光源の位置 | 物理の位置 |

## 定義

### 2 つの空間

![左は描画空間(写像後)。目 E からの視線上の点 p′ に、SV_Position と SV_Depth を書く。右は論理空間(写像前)。同じ視線の上の点 p で、法線 n、光の向き l = L − p、視線 v = −(p − E) を使って照らす。](../../Shared/Diagrams/lighting-evaluation-space.svg)

| 量 | ラスタライズ(写像後) | 照明(写像前) |
| --- | --- | --- |
| 位置 | $\mathbf{p}'$(`SV_Position`、`SV_Depth`) | $\mathbf{p}_{\text{phys}}$ |
| 法線・接線 | 使わない | $\mathbf{n}$、接線(物体の基底の逆転置と基底で変換) |
| 視線 | 使わない | $\mathbf{v} = -\mathbf{p}/\lVert\mathbf{p}\rVert$ |
| 影の座標 | Screen Space Shadows では画素の位置 | $\mathbf{p}_{\text{phys}}$ から作る |

### 位置

$$
\mathbf{p}_{\text{phys}} = (\mathbf{P} - \mathbf{E}) + \mathbf{c}_{\text{unity}}
$$

$\mathbf{P} - \mathbf{E}$ は論理空間の差を `float` に戻したもの、$\mathbf{c}_{\text{unity}}$ は Unity の Camera の位置です。安全域の中では、これは `TransformObjectToWorld` と同じ点です。安全域の外では、Unity の `Transform` が写しになっていても、影を落とす側・受ける側・URP の影の行列が同じ空間にそろいます。

**画素ごとに求めます**。頂点の物理の位置を補間すると、写像後の三角形の上で補間されるので、大きな三角形では元の面上の別の点を指します。Omni は、深度と同じ方法で画素の面上の点を戻し、そこから $\mathbf{p}_{\text{phys}}$ を作ります(奥行き対数補間では `OmniRadialReconstructPhysicalWorldPosition`、交点方式では交点 $\mathbf{X}$ に $\mathbf{c}_{\text{unity}}$ を足した値)。

### 法線と視線

$$
\mathbf{n} = \operatorname{normalize}\!\left(B^{-\mathsf T}\,\mathbf{n}_{\text{OS}}\right), \qquad \mathbf{v} = -\frac{\mathbf{P} - \mathbf{E}}{\lVert\mathbf{P} - \mathbf{E}\rVert}
$$

$B$ は物体座標から論理空間への基底、$\mathbf{n}_{\text{OS}}$ は物体座標の法線です。

- 写像のヤコビ行列 $J$ の逆転置で変えた法線([放射対数写像の定義](radial-mapping.md#局所の倍率))は、写像後の形を見せる診断の表示だけが使います。URP の法線の入口(`GetVertexNormalInputs`)は、写像前の法線を返すよう差し替えます。
- 視線は、写像後の位置から作らず、論理空間の差から作ります。写像後の位置から作ると、写像で縮んだ画面上の位置が視線に混ざります。
- Shader Graph の `View Direction` ノードは、変換のときに写像前の視線を返す Custom Function へ差し替えます。

写像は自己中心の Camera では視線の向きを保つので、$\mathbf{v}$ は標準の描画と同じ向きです。

### 光源の位置

光源も物理の位置に置きます。

- 安全域の外の点光源・スポットライトは、描画する Camera ごとに「Camera の元の位置 + 論理空間の差」へ置きます(表示のための写し)。
- URP は Far より遠い光を捨てるので、写像して描く Camera では、点光源・スポットライトの照らす範囲まで Far を広げます(Near との比の上限 $2^{22}$ まで。[View Scale と Near・Far](view-scale-and-clipping.md#論理-far))。
- Forward(Forward+ ではない)の追加ライトは物体ごとの一覧で渡るので、Unity の標準のカリングへ渡す境界に、写像前の範囲も含めます。

### ベイクした照明データの空間

ベイクした照明データは、有限の空間(ベイクした空間)の座標で引きます。表示の Root を動かした Scene では、表示の空間とベイクした空間の対応を部品で明示します。

| データ | 部品 | 対応のさせ方 |
| --- | --- | --- |
| Light Probe | [OmniLightProbeSpace](../APIReference/CSharp/Runtime/lighting/omni-light-probe-space.md)、[OmniLightProbeSpaceRequirement](../APIReference/CSharp/Runtime/lighting/omni-light-probe-space-requirement.md) | 表示の Root の局所座標を、ベイクした空間の Root の座標へ写す(`OmniLightProbeSpace.TryToBakedPosition`)。Scene BRG は、この物理の点で Light Probe を補間する |
| APV(Adaptive Probe Volume) | [OmniAdaptiveProbeVolumeSpace](../APIReference/CSharp/Runtime/lighting/omni-adaptive-probe-volume-space.md)、[OmniAdaptiveProbeVolumeSpaceRequirement](../APIReference/CSharp/Runtime/lighting/omni-adaptive-probe-volume-space-requirement.md) | URP の公式の `ProbeVolumesOptions.worldOffset` で、平行移動だけを対応させる |
| Reflection Probe、APV、Lightmap のベイクの空間 | [OmniLightingSpace](../APIReference/CSharp/Runtime/lighting/omni-lighting-space.md) | Logical の原点との差を取ってから有限の座標へ変える(`OmniLightingSpace.TryToLightingPosition`、逆は `OmniLightingSpace.TryToLogicalPosition`) |

APV の対応は、次のとき適用しません(`OmniAdaptiveProbeVolumeSpace.TryEvaluate` が理由を返し、上書きを外します)。

- 表示の Root とベイクした空間の Root の、回転か Scale が違う($10^{-5}$ より大きい差)
- 有効な APV の対応が同時に 2 つ以上ある
- 専用の Volume が、有効・Global・重み 1・ぼかし 0・予約の優先度(`OmniAdaptiveProbeVolumeSpace.DedicatedVolumePriority`)になっていない

Volume の共有の Profile の資産は書き換えず、実行時の複製だけを変えます。

Legacy の経路(Scene BRG を使わない描画)は、Unity 標準の Light Probe の補間のままで、ベイクした空間への写像をしません。

Lightmap の UV は、写像後の clip の $w$ ではなく、写像前の clip の $w$ に基づく透視補間を保ちます。View Scale を変えても、同じ面の模様が滑りません。

## Fail Closed

物理の照明データを正しく渡せない経路では、照明の結果を作らずに止まります。

- 対応する URP の Renderer は Forward と Forward+ だけです。Deferred、Deferred+、独自の Renderer は、`RadialCamera` を含む Player のビルドを止めます。
- Forward の Renderer で描く Game View・Scene View の Camera がある間は、Scene BRG を使わず Legacy で描きます(BRG の物は物体ごとの追加ライトの一覧を読めないため)。
- 表示の空間とベイクした空間が違う Root で、`OmniLightProbeSpaceRequirement` と `OmniLightProbeSpace` の対応が合わない場合、`OmniAdaptiveProbeVolumeSpaceRequirement` の対応が成り立たない場合は、Player のビルドの前に止めます。
- 写像、深度、照明データの渡し方は、品質レベルで変わりません。

## 実装の式

- 視線: $\mathbf{P} - \mathbf{E}$ を仮数と指数のまま作り、仮数を正規化して符号を反転します(`OmniRadialObjectToLogicalViewDirection`)。長さが 0 なら Camera の正面の逆向きにします。
- 物理の位置: 仮数に $2^{\operatorname{clamp}(e, -80, 80)}$ を掛けて `float` に戻し、`_WorldSpaceCameraPos` を足します(`OmniRadialShadowPhysicalPosition`)。
- 法線: `TransformObjectToWorldNormal`、`TransformObjectToWorldDir`、`GetWorldSpaceNormalizeViewDir` をマクロで差し替え、写像前の基底と視線を返します。

## 限界

- 光源を置き直せるのは、Logical の祖先を持つ光源です。Logical の祖先を持たない安全域の外の光源は置き直せないので、検証の道具(`OmniValidator`)が知らせます。
- Far と Near の比の上限($2^{22}$)より遠くだけを照らす点光源は照らしません。
- APV は平行移動だけを対応できます。
- Legacy の経路は、Light Probe のベイクした空間への写像をしません。表示の Root を動かした Scene で Light Probe の照明を正しくするには、Scene BRG の経路を使います。

## 数値の例

床の上の点の真上、高さ $h_L$ に点光源がある場合の、光源までの距離です。正しい計算は $\mathbf{p}_{\text{phys}}$ から、誤った計算は写像後の位置 $\mathbf{p}'$ から測りました。目の高さ 1.6 m、$M = 1$。写像の式を倍精度で計算しました。

| 床の点までの水平の距離 | $h_L$ | 正しい距離 | 写像後の位置から測った距離 |
| --- | --- | --- | --- |
| 10 m | 2 m | 2 m | 6.64 m |
| 100 m | 5 m | 5 m | 93.41 m |
| 1000 m | 20 m | 20 m | 990.2 m |

光の届く範囲を $3h_L$ とすると、写像後の位置から測った距離はどの行も範囲の外になり、URP の距離の減衰 $\tfrac{1}{d^2}\bigl(1 - (d^2/r^2)^2\bigr)^2$ は 0 になります。正しい計算では照らされる点が、真っ暗になります。

## 操作して確かめる

光源の位置と View Scale を動かして、写像前の位置で照らした絵と、写像後の値で照らした誤りの絵を比べられます。2 つの絵の輪郭は同じで、明るさだけが違います。

<iframe class="omni-interactive" src="../../Shared/Interactive/lighting-space/index.html" title="照明は写像前の位置で計算する" loading="lazy" height="980"></iframe>

図が表示されない場合は、[操作できる図を単独で開きます](../../Shared/Interactive/lighting-space/index.html)。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| 物理の位置、視線、画素ごとの位置の復元 | `Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl` | `OmniRadialShadowPhysicalPosition`、`OmniRadialObjectToLogicalViewDirection`、`OmniRadialObjectToLogicalNormal`、`OmniRadialReconstructPhysicalWorldPosition`、`OmniRadialReconstructLogicalViewDirection` |
| URP の入口の差し替え(法線・視線) | `Assets/Omni/Core/Runtime/Sharders/RadialVertexHooks.hlsl` | `OmniGetVertexNormalInputs`、`OmniGetLogicalVertexNormalInputs`、`OmniGetMappedVertexNormalInputs`、`OmniGetRadialAwareNormalizeViewDir` |
| 交点方式の照明の位置 | `Assets/Omni/Core/Runtime/Sharders/RadialFacePlane.hlsl` | `OmniFacePlanePhysicalPosition`、`OmniFacePlaneViewDirection` |
| Light Probe の空間 | `Assets/Omni/Core/Runtime/Lighting/OmniLightProbeSpace.cs`、`OmniLightProbeSpaceRequirement.cs` | `TryToBakedPosition`、`BakedSpaceRoot` |
| APV の空間 | `Assets/Omni/Core/Runtime/Lighting/OmniAdaptiveProbeVolumeSpace.cs`、`OmniAdaptiveProbeVolumeSpaceContract.cs` | `TryEvaluate`、`TryRefreshNow`、`DedicatedVolumePriority`、`BasisTolerance` |
| ベイクの空間と Logical の対応 | `Assets/Omni/Core/Runtime/Lighting/OmniLightingSpace.cs` | `TryToLightingPosition`、`TryToLogicalPosition` |
| 光源の置き直し、Far の広げ方 | `Assets/Omni/Core/Runtime/Render/RadialGlobalRenderSystem.cs` | `ResolveProjectionFarRequirement`、`TryGetPositionalLightFarRequirement`、`ResolveIncludeUnwarpedCullingVolume` |
| 照明の約束、Fail Closed、Forward の扱い | `DevelopmentDocs/OmniUniversalInvariants.md` | 「描画と照明」 |
| 点光源の距離の減衰(URP) | URP の `ShaderLibrary/RealtimeLights.hlsl` | `DistanceAttenuation` |

## 関連

- [照明](../02_UserGuide/lighting.md): 利用者向けの説明
- [Light Probe](../02_UserGuide/light-probes.md): ベイクした空間の設定
- [Forward と Forward+](../02_UserGuide/forward-and-forward-plus.md): Renderer の選び方
- [シャドウの処理](shadows.md): 影の空間
- [座標空間](coordinate-spaces.md): 物理の位置の作り方
- [Fail Closed の方針](fail-closed.md): 止まる条件の一覧
