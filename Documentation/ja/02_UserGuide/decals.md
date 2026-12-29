---
id: guide.decals
status: draft
description: "URP の Decal Projector を対数レンダリングで使う方法、対応している使い方(検証用 Scene Decal_*)、独自の Decal Shader Graph の条件、描画されないときの確かめ方。"
---
# Decal

URP の Decal Projector を、対数レンダリングで使う方法を説明します。Decal は、立方体の範囲へ模様を投影して、受ける面に貼る機能です。

## 受け面は Projector の箱の中にあるか

床の点を 5〜9 m の箱に出し入れします。模様が出る境界と、深度から復元した位置を照合できます。「Unity で撮った画面」には実際の市松模様があります。

<iframe class="omni-interactive" src="../../Shared/Interactive/shader-conversion/index.html?shader=Decal" title="受け面は Projector の箱の中にあるか" loading="lazy" height="1100"></iframe>

[図を別のタブで開く](../../Shared/Interactive/shader-conversion/index.html?shader=Decal)

## 目的

投影する範囲と模様の位置を、標準の URP と同じにして、対数レンダリングでも床や壁へ模様が貼れるようにすることです。

## 使う場面

- 床や壁に、汚れ・標識・焦げ跡などを投影するとき。
- 遠い場所(原点から離れた場所)の面へ Decal を貼るとき。
- 自作の Decal 用の Shader Graph を、対数レンダリングで使うとき。

## 操作

1. URP の Renderer に Decal の Renderer Feature を足します。標準の URP と同じ前提です。
2. Decal Projector を置き、URP の Decal 用の Material(既定では `Decal.mat`)を割り当てます。
3. Omni Manager で「対数レンダリング」を選び、適用します。URP 既定の Decal Graph(`Decal.shadergraph`)の対数版が `Assets/Radial` に作られ、Material が切り替わります。
4. `RadialCamera` のあるカメラで確かめます。

## 対応している使い方

ここで挙げる `Verification/Examples` は開発プロジェクト内の検証Sceneです。配布版で開ける例は、[Quick Startサンプル](../01_QuickStart/sample-scene.md)にあります。

次の使い方を、検証用 Scene(`Assets/Developer/Verification/Core/Examples/`)で 1 つずつ並べて比べる作りにしています。

| Scene | 見るもの |
| --- | --- |
| `Decal_ProjectedChecker` | 投影した市松模様と、その端の位置 |
| `Decal_CheckerFootprint` | 黄の目印に対する、橙と青の投影範囲 |
| `Decal_AmbientOcclusion` | 投影した範囲の、暗くなる部分(Ambient Occlusion) |
| `Decal_MetallicAndSmoothness` | 投影範囲の内側と外側の、ハイライトの違い |
| `Decal_NormalBlend` | 面の法線と Decal の法線を混ぜた陰影 |
| `Decal_NormalReplace` | 面の法線を Decal の法線に置き換えた陰影 |
| `Vfx_17_URPDecal` | VFX Graph の Decal 出力([VFX Graph](vfx-graph.md)) |

- 各 Scene で、標準と対数の列を見比べます。結果の数値は、このページに載せていません。
- Decal の Renderer Feature の Technique(DBuffer と Screen Space)ごとの対応は、確かめていません(未検証)。

## 対数レンダリングでの仕組み

- Decal Projector 用の Pass では、頂点を写像しません。立方体のクリップ位置の深度を far 面に固定し、受ける面の位置を、Scene の深度から復元して逆の写像で物理の位置へ戻します。視点が写像の中心から離れているとき(Scene View の客観など)は、立方体を画面全体の四角形として描きます。
- Mesh に貼る Decal の Pass(DBuffer の Mesh など)は、ほかのシェーダーと同じく頂点を写像します。
- 写像の考え方は[放射対数写像の定義](../05_TechnicalReference/radial-mapping.md)を見てください。

## 設定項目

Decal の設定項目は URP のものがそのまま使えます。Omni 専用の設定項目はありません。

| 項目 | 意味 | 既定値 | 範囲 |
| --- | --- | --- | --- |
| Decal の Material(Shader) | 投影する模様と性質 | URP の `Decal.mat` | URP 既定の Decal Graph、または条件を満たす自作の Decal Graph |
| 自作 Graph の Active Targets | Graph が対象にするパイプライン | Universal 1 つ(Material = Decal) | これ以外では変換が止まる |
| 自作 Graph の Affect Base Color / Affect Emission | 模様が変えるもの | Graph の設定 | どちらか一方は有効にする |

自作の Decal Graph は、次の条件を満たさないと変換が止まります。

- Graph Settings の Active Targets が Universal 1 つで、Material が Decal。
- Affect Base Color か Affect Emission のどちらかが有効。
- Alpha のブロックが 1 つだけ。

詳しくは[自作シェーダーを対数に対応させる](../04_DeveloperGuide/custom-shaders.md)と[Shader Graph](shader-graph.md)を見てください。

## 設定を変えたときの結果

- 自作の Decal Graph は、編集しただけでは作り直されません。作り直すには、`Assets/Radial/User/` の下の同じ相対パスのファイルを消してから、切替をやり直します。
- Decal Projector の位置や大きさを変えると、投影範囲は標準と同じ規則で動きます。View Scale を変えても、模様の位置は変わらないことを、検証 Scene の 1 つで確かめる作りにしています。

## ほかの機能との関係

- 変換の保証の段階では、URP 既定の Decal Graph は「検査のみ合格」の段階です([シェーダー変換](shader-conversion.md))。
- Decal は Scene の深度を読むので、深度に関わる効果と一緒に使うときは [Depth Fade](depth-fade.md) も見てください。
- 検証用 Scene の比べ方は [検証 Hub](verification-hub.md) にあります。

## 描画されないときの確かめ方

次の順に確かめます。

1. 対数への切り替えが止まっていないか確かめます。変換できない Decal があると、Omni は何も変えずに切り替えを止め、Omni Manager の通知と Console に理由を出します。
2. URP の Renderer に、Decal の Renderer Feature が入っているか確かめます(標準の URP の前提です)。
3. Rendering Path が Forward か Forward+ か確かめます。Deferred / Deferred+ は未対応です([Forward と Forward+](forward-and-forward-plus.md))。
4. 検証用 Scene(`Decal_ProjectedChecker` など)を開き、標準と対数の列で投影が出るか見ます。そこでも出ないなら、環境の問題の可能性があります。
5. Console のエラーと警告を読みます。

過去の検証では、Scene を続けて開いたり、Renderer を切り替えたりした直後に、床や Decal が一時的に描かれない事象が記録されています。同じ手順では再現せず、原因は確定していません。起きたときは、Scene の名前、Renderer、手順を添えて報告してください([不具合を報告する](../Support/Troubleshooting/report-an-issue.md))。

## 注意

- Decal は、Scene の深度から位置を復元します。深度を書かない(半透明など)面には貼れないことがあります。標準の URP と同じ性質です。
- 2D(Sprite など)の描画への Decal は対象外です。
- 再生中に、遠い場所へ Decal Projector を新しく置くと、映るまで最大 0.25 秒ほど遅れることがあります。

## 関連

- [VFX Graph](vfx-graph.md)
- [Shader Graph](shader-graph.md)
- [シェーダー変換](shader-conversion.md)
- [不具合を報告する](../Support/Troubleshooting/report-an-issue.md)
- [制限事項](limitations.md)
