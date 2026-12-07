---
id: guide.shadows
status: draft
description: "リアルタイムの影がどの距離まで出るか、遠くの影を細かく保つ Virtual Shadows の使い方と部品(Scene Switch、Dynamic Caster)、制限。"
---
# シャドウ

対数描画(Radial)でも、影は URP の影の設定で出ます。遠くの影まで細かく出したいときは、Omni の Virtual Shadows(仮想シャドウマップ)を足せます。このページでは、影がどの空間で決まるか、Virtual Shadows の使い方と制限を説明します。

## 光源から影の落ちる位置をたどる

カメラを後退させ、床の同じ場所に影が残るか見てください。ShadowCaster と受け側が同じ物理空間を使う理由が分かります。

<iframe class="omni-interactive" src="../../Shared/Interactive/shader-conversion/index.html?shader=Lit&amp;topic=shadow" title="光源から影の落ちる位置をたどる" loading="lazy" height="1100"></iframe>

[図を別のタブで開く](../../Shared/Interactive/shader-conversion/index.html?shader=Lit&topic=shadow)

## 目的

- 影を、標準の URP と同じ設定(影の距離、Cascade など)で出す。
- 手前から遠くまで、影の縁を細かく保つ。標準の Cascade 影は、範囲の外では影が出ず、範囲の中でも縁が階段状に見えることがあります。Virtual Shadows は、画面の 1 画素に対して影の画像の 1 画素が足りるように、必要なところだけ細かい影の画像を作ります。

## 使う場面

- 原点から遠い場所や、遠くまで広がる景色で、太陽の影を出したいとき。
- 太陽の影の縁が、近くで階段状に見えるとき。
- 動く物の影を、遠くまで正しく出したいとき(Dynamic Caster)。

## 影はどの空間で決まるか

Omni は、物体の**位置を写像する**(論理の距離を描画の距離へ縮める)一方、影は**写像しません**。

- 影を落とす側(ShadowCaster の Pass)は、写像せず、物理(写像前、論理空間)の位置で影の画像を作ります。
- 影を受ける側は、画素の位置を物理の位置へ戻してから、影の画像を引きます。写像後の位置のまま引くと、カメラが動くたびに影がずれて見えます。
- 影の距離などの値は、URP の設定をそのまま使います。影を落とす側が写像しないので、影の距離は物理の距離で効くと読み取れます(画面での確認は未検証)。

実装は `RadialShadowSpace.hlsl`、`RadialShadowCasterPass.hlsl` にあります。影の距離が画面でどう現れるかは、検証用 Scene `Lighting_RealTimeShadow`(柱の奥の床と壁に落ちる影)と `Lighting_VirtualShadowDistance`(Cascade 影の限界)で、標準と対数を並べて見られます。画面での一致の度合いを、このページでは数値で保証していません(未検証)。

## 操作

### 標準の影を使う

1. URP の Renderer と、使う Light の Shadow Type(Hard Shadows または Soft Shadows)を、標準の URP と同じように設定します。
2. Forward+ の Renderer を使います。Forward の Renderer では、点光源とスポットライトの影が、Scene BRG の物体に当たりません([Forward と Forward+](forward-and-forward-plus.md))。

### Virtual Shadows を使う

1. URP の Renderer 資産を選び、Add Renderer Feature で `OmniVirtualShadowsFeature` を足します。1 つの Renderer に 1 つだけ足せます。
2. 使う範囲を決めます。次のどちらかです。
   - Feature の **Enabled By Default** をオンにする(すべての Scene で使う)。
   - 使いたい Scene の GameObject に、Add Component の **Omni/Rendering/Virtual Shadows Scene Switch** を付ける(その Scene だけで使う)。
3. 主光源(Directional Light)の Shadow Type を、Hard Shadows または Soft Shadows にします。
4. 動く物や形が変わる物には、**Omni/Rendering/Virtual Shadows Dynamic Caster** を付けます。付けると、その物の範囲に重なる影の画像だけが、すぐに描き直されます。位置は同じで形が変わるとき(メッシュを作り直したときなど)は、スクリプトから `MarkChanged` を呼びます。

```csharp
using UnityEngine;

public class RebuildShadowExample : MonoBehaviour
{
    [SerializeField] private Omni.OmniVirtualShadowDynamicCaster caster;

    // メッシュを作り直した後に呼ぶ。
    public void OnMeshRebuilt()
    {
        caster.MarkChanged();
    }
}
```

Add Renderer Feature の一覧での表示名は、画面で確かめていません(未検証)。型名 `OmniVirtualShadowsFeature` で探してください。

## 設定項目

`OmniVirtualShadowsFeature` の項目です。名前は Inspector の表示(コード上の名前を Unity が整えたもの)です。

| 項目 | 意味 | 既定値 | 範囲 |
| --- | --- | --- | --- |
| Enabled By Default | オンなら、すべての Scene で使う。オフなら、Virtual Shadows Scene Switch がある Scene だけで使う | オフ | オン・オフ |
| Pages Per Frame | 1 フレームに描く影のページ(128×128 画素の区画)の上限。足りないページと古いページの合計 | 64 | 1 以上 |
| Burst When Mostly Missing | 要るページの半分以上がまだ無いとき(起動直後、カメラが飛んだ直後)は、上限を外して 1 フレームで描き切る | オン | オン・オフ |
| Physical Pages Per Axis | 描いたページを置く場所の 1 辺のページ数。64 で、深度 32 bit の 8192×8192 画素(256 MB) | 64 | 8 から 64(範囲の外は丸める) |
| Texels Per Pixel | 画面の 1 画素あたりの、影の画像の画素数。大きいほど細かい。段は 2 倍刻みなので、実際はこの値から 2 倍の間 | 1.33 | 0.25 から 4(範囲の外は丸める) |
| Maximum Anisotropy | 浅い角度で見た地面で、画素の細長さを何倍まで細かい方に合わせるか | 4 | 1 から 16(範囲の外は丸める) |
| Minimum Depth Bias Meters | 影を落とす物を、光から遠ざける量の下限(m)。受け手とほぼ同じ高さの面が、まだらな影を落とすのを防ぐ | 0.02 | 制限なし |
| Refresh Pages Per Frame | 1 フレームに描き直す、描画済みのページの数(古いものから)。Dynamic Caster を付けていない動く物の影を、遅れて追いつかせる | 8 | 0 以上(0 で描き直さない) |
| Light Change Degrees | 光の向きがこの角度(度)より変わったら、描いたページをすべて描き直す | 0.01 | 制限なし |

次の値は、設定ではなく固定です(コードの定数)。

- 段の数は 16 です。いちばん細かい段は、光の座標で、カメラを中心に半幅 4 m を覆い、1 段ごとに 2 倍になります。いちばん粗い段の半幅は 4 × 2¹⁵ m(約 131 km)です。
- 1 段は 128×128 ページ、1 ページは 128×128 画素です。

## 設定を変えたときの結果

- **Texels Per Pixel を上げる**: 影の縁が細かくなります。必要なページ数は、おおよそ 2 乗で増えます。置き場(Physical Pages Per Axis)が足りなくなると、全体を最大 2 段粗くして収めます。それでも入らないときは、影が欠けることを Console に 1 回だけ警告します。
- **Physical Pages Per Axis を上げる**: 置き場が増え、欠けにくくなります。メモリも増えます(64 で 256 MB)。
- **Pages Per Frame を下げる**: 1 フレームの負荷が下がりますが、カメラが動いたときに、細かい影が出そろうまで遅れます。
- **Refresh Pages Per Frame を 0 にする**: Dynamic Caster のない動く物の影は、古い位置のまま残ります。
- **Light Change Degrees を大きくする**: 光がゆっくり動くとき、描き直しの頻度が下がります。そのかわり、動いた角度がこの値の範囲に収まる間は、影が古い向きのままです。

## ほかの機能との関係

- **Scene BRG**: Scene BRG(一括描画)の物体が、Virtual Shadows のページへ欠けなく描かれるかは、細かくは確かめていません(未検証)。影は出ることを確かめています。
- **Forward と Forward+**: 点光源とスポットライトの影の制限は、Forward で一括描画を使うときの制限です。主光源の Virtual Shadows とは別の話です。
- **画面空間の影**: Virtual Shadows は、結果を URP の画面空間の影へ書きます。URP の Lit、Omni が生成した Shader、画面空間の影を受け取る Shader は、そのまま受け取れます。自分で書いた Shader は、画面空間の影を、ラスタの画素の位置で引く必要があります(物理の座標をカメラの行列で投影すると、写像後の画素とずれます)。
- **Virtual Geometry(実験的機能)**: Virtual Shadows は、Virtual Geometry と一緒に使えると確かめた Renderer Feature の 1 つです。ただし、Virtual Geometry が描くメッシュの影がページに入るかは、確かめていません(未検証。[実験的機能](experimental-features.md))。

## 注意

- **対象は、Game の主カメラ(`Camera.main`)だけ**です。Scene View と、ほかのカメラは、URP の Cascade 影のままです。
- **使えないとき**は、Virtual Shadows は何もせず、URP の Cascade 影のままになります。理由は Console に 1 回だけ出ます。理由は、ランダム書き込み(UAV)が使えない、WebGPU(未対応)、主光源が無い・影が無い、カメラが原点から遠すぎる(2⁴⁰ m を超える)、などです。もっともらしい影は作りません(Fail Closed)。
- **対象の光は主光源(Directional)だけ**です。追加ライトの影には働きません。
- **影の境目のぼかし(柔らかい影)は、ありません。**
- **起動の直後、1〜3 フレームは Cascade 影**です。細かい影のページが、GPU からの読み戻しを待つためです。
- **Dynamic Caster を付けていない動く物**の影は、Refresh Pages Per Frame の順番の描き直しで、全ページが一巡するまで古い位置に残ります。
- **Logical の世界の中で動く枠(公転する天体など)の上の物**は、止まって見えても影のページに対しては動くので、ページが毎フレーム古くなります。枠に合わせてページを固定する仕組みは、ありません。
- **Windows Player での受入は、未実施**です。負荷(ページを描く時間)も測っていません。数値の目安は載せません。
- **Light Probe と Lightmap の影**: ベイクした影は、このページの対象ではありません([Light Probe・APV・Lightmap](light-probes.md))。
- **未変換の独自 Shader と SpeedTree** は、影を落とす Pass が対数に対応していないため、原点から遠い場所(安全域の外)では、影を受ける側と別の空間になります。

## 関連

- [Forward と Forward+](forward-and-forward-plus.md): 点光源とスポットライトの影
- [ライティング](lighting.md): ライティングを評価する空間
- [Light Probe・APV・Lightmap](light-probes.md)
- [実験的機能](experimental-features.md)
- [写像とシャドウ(技術仕様)](../05_TechnicalReference/shadows.md)
- [OmniVirtualShadowsSceneSwitch](../APIReference/CSharp/Runtime/lighting/omni-virtual-shadows-scene-switch.md)
- [OmniVirtualShadowDynamicCaster](../APIReference/CSharp/Runtime/lighting/omni-virtual-shadow-dynamic-caster.md)
- [トラブルシューティング: 描画と照明の症状](../Support/Troubleshooting/rendering-and-lighting.md)
