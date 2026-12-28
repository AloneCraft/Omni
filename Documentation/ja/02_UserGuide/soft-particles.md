---
id: guide.soft-particles
status: draft
description: "Soft Particle(後ろの面との交線で粒子の縁を薄める表現)が、対数描画で物理の距離を使って働く条件と制限。VFX Graph で確かめた範囲と、未検証の範囲を分けて説明する。"
---
# Soft Particle

Soft Particle は、粒子と、その後ろにある面とが交わる所で、粒子の縁を薄める表現です。煙や霧が、床や壁と交わる所で、硬い線にならないようにします。対数描画(Radial)では、この表現が読む深度を、**物理(写像前)の距離**へ戻してから使います。

## 煙と床の間隔だけでフェードするか試す

間隔を 0.30 m にしてカメラだけを後退させます。検証 Scene の 0.50 m のフェード幅なら、物理距離から得る不透明度は 60% のままです。

<iframe class="omni-interactive" src="../../Shared/Interactive/rendering-examples/index.html?case=fade" title="煙と床の間隔だけでフェードするか試す" loading="lazy" height="585"></iframe>

[図を別のタブで開く](../../Shared/Interactive/rendering-examples/index.html?case=fade)

## 目的

- 粒子と後ろの面の交線を、標準の URP と同じ「薄める距離(メートル)」で薄める。

## 使う場面

- VFX Graph で作った煙、炎、霧の粒子が、床や壁と交わるとき。

## 仕組み

標準の Soft Particle は、後ろの面の深度と、粒子自身の深度との**差**を、「薄める距離(メートル)」で割って、粒子の見える度合いを決めます(0 から 1 に収める。0 で見えず、1 で完全に見える)。

H2 が有効なときは、カメラ前方の物理的な奥行きを H2 で符号化して深度テストに使います。対応する経路では、Omni が画面効果用に写像後の透視深度へ換算した値を用意します。Soft Particle はこの読み取り用の値を使い、次の手順で物理的な奥行きの差を求めます。

1. 同じ画素を通る視線に沿って、背後の面と粒子までの写像後の距離を求めます。
2. 両方の距離を逆写像し、その差をカメラの前方に沿った奥行きの差に換算します。
3. その差を粒子の奥行きに足し、背後の面の奥行きとして標準のフェード式に渡します。

この結果、薄める距離は、標準と同じ物理のメートルで効きます。実装は `RadialVfxInject.hlsl` の `OmniVfxSampleDepthForSoftParticle` です。

## 操作

1. VFX Graph の Output Particle で、Soft Particle を有効にし、薄める距離を設定します。Output の種類で、設定の名前は違うことがあります(Soft Particle の項目の名前は、Unity の VFX Graph の画面で確かめてください)。
2. 深度を読むので、使う Camera の Depth Texture をオンにします(URP の設定で、すべてのカメラで有効にしてもかまいません)。
3. 対数レンダリングへ切り替えます([対数レンダリングへ切り替える](../01_QuickStart/switch-to-radial.md))。Omni が、VFX のシェーダーを対数用に作り直します。
4. Omni Manager のシェーダータブで、対数用の写しが無い VFX の件数を確かめます。写しの無い VFX は、位置と奥行きが正しく描かれません。

検証用 Scene `Vfx_10_SoftParticle` で、標準と対数を並べて見られます。この Scene の薄める距離は 0.5 m で、後ろの面は粒子の 0.3 m 後ろです。

## 設定項目

Soft Particle の設定は、標準の VFX Graph の設定です。Omni が足す設定はありません。

| 項目 | 意味 | 既定値 | 範囲 |
| --- | --- | --- | --- |
| Soft Particle(VFX Graph の Output) | 粒子の縁を薄めるかどうか | VFX Graph の設定のとおり | オン・オフ |
| 薄める距離(VFX Graph の Output) | 後ろの面との距離がこの値(m、物理)になったところで、粒子が完全に見える | VFX Graph の設定のとおり | VFX Graph の設定のとおり |
| Camera の Depth Texture | 深度を読むために要る | Camera の設定のとおり | オン・オフ |

## 設定を変えたときの結果

- **薄める距離を長くする**: 交線のまわりが、より広く薄くなります。距離は物理のメートルで効きます。
- **Camera の Depth Texture をオフにする**: 深度を読めず、Soft Particle は働きません(標準の URP と同じです)。

## ほかの機能との関係

- **Depth Fade**: Shader Graph の Scene Depth ノードで同じことをする場合は、[Depth Fade](depth-fade.md) を読んでください。
- **Decal(VFX)**: VFX の Decal も、Scene の深度から受け面の位置を作ります。同じ考え方で、物理の位置へ戻します([Decal](decals.md))。
- **パーティクル**: Particle System は、このページの確認の対象外です(次の「注意」)。

## 注意

- **確かめた範囲**: VFX Graph の Output(`VFXPlanarPrimitiveOutput`)で、標準と対数の画像を比べました。この検証は、色の誤差(95 パーセンタイル)が 0.10 以内なら合格とします(ほかの Output は 0.05 以内)。広い基準にしている理由は、粒子の頂点だけを写像する作りで、四角形の内側の深度が写像後の曲面に厳密には沿わず、交線の縁で色が少しずれるためです。
- **Particle System の Soft Particles は、未検証**です。URP の Particles Lit・Simple Lit・Unlit の Shader には、Soft Particles があります。変換規則に、Soft Particle を物理の距離へ直す専用の処理は見つかりません。検証用 Scene(`Shader_07` から `Shader_09`)で、Soft Particles を有効にして確かめたかは、確認していません。Particle System で使うときは、標準と対数の見え方を比べてください。
- **目が写像の中心にない描画**（観察カメラ、比較の目、Scene View の比較表示）では、この補正を行わず、読み取った深度をそのまま使います。標準と見え方が変わることがあります。
- **Shader Graph の VFX 出力**は、Scene Depth(Eye)が、シーンの深度を物理のメートルへ戻します。Graph の式で透明度を計算する出力で使えます。
- **VFXBasicCubeOutput**(立方体の出力)は、検証用の Module Scene で、Unity 6.6 と 6.7 で描画を確認できていません(原因は未確定)。別の検証 Scene(`Vfx_05_UnlitCube`)では、標準と対数の両方で描画を確認しました([既知の問題](../Support/KnownIssues/index.md))。

## 関連

- [Depth Fade(Scene Depth を使う表現)](depth-fade.md)
- [Fog](fog.md)
- [パーティクル](particles.md)
- [VFX Graph](vfx-graph.md)
- [Decal](decals.md)
- [深度バッファと深度の精度](../05_TechnicalReference/depth.md)
- [放射対数写像の定義](../05_TechnicalReference/radial-mapping.md)(逆写像)
