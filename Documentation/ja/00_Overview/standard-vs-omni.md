---
id: overview.standard-vs-omni
status: draft
description: "Unity 標準の描画(URP)と Omni の対数レンダリングで、変わるものと変わらないものを表で比べます。同じ Scene を並べて見る手順も案内します。"
---
# Unity 標準の描画との違い

Omni の対数レンダリングを使っても、**近くの見え方は変わりません**。変わるのは、遠くの物の描き方と、扱える距離の幅です。Material と Light は、これまでと同じ Unity の資産を使います。

![Unity と Omni の違いを左右に並べた図。左の Unity は、位置の目盛りが原点から離れるほど粗くなり、距離は Near から Far までの 1 本の範囲に収める。右の Omni は、位置の目盛りがどこでも同じで、距離を対数で縮めて 1 台のカメラで描く。](../../Shared/Diagrams/standard-vs-omni.svg)

## 変わらないもの

| 項目 | 内容 |
| --- | --- |
| 近くの見え方 | 目からの向きを変えないので、輪郭、物の重なり、画面の中の位置は、標準の描画と同じです |
| Material と Shader | 標準の URP の Material、Shader Graph、VFX Graph、Terrain などを、対数版へ変換して使います。対数版は Omni が自動で作り、元の資産は残ります。変換できる範囲は [対応表](../Support/Compatibility/index.md) を見てください |
| Light | Unity の Light を使います。照明は、写像する前の物理的な位置で計算します |
| 元に戻す | Omni Manager で「標準レンダリング」を選ぶと、標準の描画へ戻せます |

## 変わるもの

| 項目 | Unity 標準 | Omni(対数レンダリング) |
| --- | --- | --- |
| 位置の持ち方 | Transform の `float` | Logical 座標(192 bit の固定小数点)が正本。Transform は表示用の写し |
| 扱える範囲 | 原点から数十 km ほどまでが目安 | 約 ±3.96×10²⁸ m |
| 遠くの見え方 | 距離に比例して小さくなる(遠いほど、奥行きの区別が粗くなる) | 距離を対数で縮めて描く。陽子から銀河までを 1 台のカメラで描ける |
| 描画の準備 | 不要 | 対数版の Shader と Material を作る切り替えが要る(Omni Manager で行う) |
| 作られるファイル | なし | `Assets/Radial` と `ProjectSettings/Omni`([プロジェクトに作られるファイル](../APIReference/Configuration/project-files.md)) |
| 使える Renderer | Forward、Forward+、Deferred など | Forward と Forward+ だけ。Deferred は未対応 |
| 描ける環境 | URP が対応する環境 | Shader Model 4.5 が要る。Windows(Direct3D 12)と Web(WebGPU)で確かめた。モバイルは未対応 |

「数十 km ほど」は、一般的な目安です。実際の限界は、作品に求める位置の細かさで変わります。

## 描画の重さは

対数レンダリングは、物を縮める計算を、頂点と画素の処理に足します。標準の描画と比べた実測値は、重ね描きの条件だけを[性能の特性とベンチマーク](../05_TechnicalReference/performance.md)に載せています。普通の Scene での値はありません。条件(機種、Scene、解像度)が作品ごとに違うためです。自分の作品で、標準と対数を切り替えて確かめてください。

## 自分の目で比べる

Quick Start の Scene を使うと、同じ Scene を標準と対数で見比べられます。

1. Package Manager で、`In Project > Omni > Samples` から Quick Start を取り込み、`QuickStart.unity` を開きます。
2. Scene View の案内にある「Omni Overlay の場所を示す」を押し、枠で示された Omni Manager を開きます。
3. 上部の「切り替え先」で「対数レンダリング」を選んで「適用」を押し、確認の画面から適用します。
4. 近くの物体と、遠くの天体を見比べます。比べ終えたら「標準レンダリング」を選び、同じ手順で戻します。

くわしい操作は [クイックスタート](../01_QuickStart/index.md) にあります。

## 関連

- [解決する問題](problems.md)
- [放射対数レンダリングを直感で理解する](radial-log-rendering.md)
- [できないこと](limitations.md)
- [技術仕様: Unity 標準の描画との技術的な違い](../05_TechnicalReference/differences-from-urp.md)
