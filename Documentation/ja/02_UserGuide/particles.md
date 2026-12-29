---
id: guide.particles
status: draft
description: "Particle System が使う URP のシェーダー(Particles Lit、Simple Lit、Unlit)を対数レンダリングで描く対応状況と、検証用 Scene(Shader_07〜09)、Simulation Space の扱い。"
---
# パーティクル

Unity の Particle System(`ParticleSystem`)を、対数レンダリングで描く方法を説明します。VFX Graph は別のページです([VFX Graph](vfx-graph.md))。

## Particle System の Pass を開く

Particles/Unlit を選んだ例です。頂点を Far 面の奥へ移し、次に「入力と生成結果」で粒子用の include を確認します。

<iframe class="omni-interactive" src="../../Shared/Interactive/shader-conversion/index.html?shader=ParticlesUnlit" title="Particle System の Pass を開く" loading="lazy" height="1100"></iframe>

[図を別のタブで開く](../../Shared/Interactive/shader-conversion/index.html?shader=ParticlesUnlit)

## 目的

URP の Particle 用シェーダーの Material を、対数レンダリングへ切り替えたとき、粒子の形と陰影が標準と同じに見えるようにすることです。

## 使う場面

- Particle System の煙・火花・破片などを、対数レンダリングの Scene に置くとき。
- Particle System が対数レンダリングで描かれない、または位置がずれるとき。

## 操作

1. Particle System の Renderer に、URP の Particle 用の Material を割り当てます(Particles/Lit、Particles/Simple Lit、Particles/Unlit)。
2. Omni Manager の「切り替え先」で「対数レンダリング」を選んで「適用」を押し、確認の画面から適用します。Material が対数版のシェーダーに切り替わります([Omni Manager の Material](omni-manager-materials.md))。
3. `RadialCamera` のあるカメラで Play して確かめます。

## 対応の状況

対数版を作る URP の手書きシェーダー 17 本のうち、次の 3 本が Particle 用です。

ここで挙げる `Verification/Examples` は開発プロジェクト内の検証Sceneです。配布版で開ける例は、[Quick Startサンプル](../01_QuickStart/sample-scene.md)にあります。

| シェーダー | 検証用 Scene(`Assets/Developer/Verification/Core/Examples/`) | 状態 |
| --- | --- | --- |
| Particles Lit | `Shader_07_ParticlesLit` | 変換の対象。検証 Scene あり。結果の数値は未記載 |
| Particles Simple Lit | `Shader_08_ParticlesSimpleLit` | 変換の対象。検証 Scene あり。結果の数値は未記載 |
| Particles Unlit | `Shader_09_ParticlesUnlit` | 変換の対象。検証 Scene あり。結果の数値は未記載 |

各 Scene は、球の上に Particle System を置き、標準・対数・CPU の参照を並べます。Particles Lit と Simple Lit は粒子の形と陰影を、Unlit は形と色を見比べます。

- Particle System を使う比較 Scene は、Play Mode で Particle System の動きも確かめてください。
- 検証用の Scene を開いて標準と対数を見比べるのが、いちばん確実な確かめ方です([検証 Hub](verification-hub.md))。

## Simulation Space

Omni は、Particle System の Simulation Space で扱いを分けています。

| Simulation Space | 扱い |
| --- | --- |
| Local | 通常の Mesh Renderer と同じ、共有の経路で描く。Billboard の描画モードでは、粒子の位置が二重に足されないよう、頂点の組み立てに合わせた姿勢で描く |
| Local 以外(World など) | 世界空間の座標を使うので、専用の経路で扱う。検証の対象ではないため、このページでは**未検証**として扱う |

## 設定項目

Omni 専用の設定項目は、Particle System にはありません。関係する項目は次のとおりです。

| 項目 | 意味 | 既定値 | 範囲 |
| --- | --- | --- | --- |
| Renderer の Material | 粒子の見た目を決める | プロジェクトの設定 | URP の Particles/Lit、Simple Lit、Unlit(対数版へ切り替わる) |
| Simulation Space | 粒子の座標系 | Local | Local、World、Custom(Local 以外は未検証) |

## 設定を変えたときの結果

- Material を対数版へ切り替えると、粒子は対数の写像で描かれます。標準へ戻すと、元のシェーダーへ戻ります。
- 変換できない Particle 用のシェーダー(自作など)は、黄色と黒の斜線(診断表示)で描かれます。対応のさせ方は[自作シェーダーを対数に対応させる](../04_DeveloperGuide/custom-shaders.md)を見てください。

## ほかの機能との関係

- Particle System は Mesh Renderer ではないので、一括描画(Scene BRG)には載りません。通常の描画で描かれます([Scene BRG](scene-brg.md))。
- 地面などとの交差を柔らかくする Soft Particle は、[Soft Particle](soft-particles.md) を見てください。
- Motion Vectors: URP 17.7 の標準の Particle シェーダーには MotionVectors の Pass が無いため、変換器もその Pass を足しません。

## 注意

- 一括描画の対象ではないため、粒子の数が非常に多いときの負荷は、別に確かめてください。このページには性能の数値を載せていません。
- Particle System の Mesh の描画モードや Stretched Billboard など、細かい描画モードごとの対応は、確かめていません(未検証)。
- DOTS / Entities Graphics の粒子は対象外です([制限事項](limitations.md))。

## 関連

- [VFX Graph](vfx-graph.md)
- [Soft Particle](soft-particles.md)
- [シェーダーの管理](shaders.md)
- [制限事項](limitations.md)
