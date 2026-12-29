---
id: overview.demos
status: draft
description: "Omni に同梱するデモ(EarthToMoon、SolarSystem、CosmicScale、CosmicHierarchy、CosmicEvents)と、実験的なデモを紹介します。何が見られるか、どの配布物に入っているか、動かす入口を説明します。"
---
# デモの紹介

Omni には、購入の前に試せる**デモ**が付いています。公開しているデモの Scene は 5 つです。陽子から宇宙まで、太陽系、地球から月へ、を自分の目で確かめられます。

## 入れ方と、最初にすること

既存の Unity プロジェクトで見る場合は、[大型デモの導入手順](../01_QuickStart/install.md)で必要なパッケージをそろえ、`Omni-Demos-<version>.unitypackage` を取り込みます。完成したプロジェクトを開く場合は `Omni.Demo-<version>.zip` を展開し、[対応する Unity](requirements.md) で開いてください。Scene の入口は `Assets/Samples/Omni/<version>/Demos` です。

デモは、**標準レンダリングの状態**で配ります。標準から対数へ切り替える手順を、デモで試せるようにするためです。Scene を開くと、Scene View に案内が出ます。

1. Scene View の Omni の Overlay から、Omni Manager を開きます。
2. 上部の「切り替え先」で「対数レンダリング」を選び、「適用」を押します。
3. 対象を確かめて「対数レンダリングを適用」を押します。
4. 元に戻すときは「標準レンダリング」を選び、同じ手順で適用します。

切り替える前に Scene を開くと、何も映らないことがあります。不具合ではありません。標準の Material のままだと、Omni は物体を隠すためです([よくある症状](../Support/Troubleshooting/not-visible.md))。

Play してから操作してください。Play しないと、キー入力がデモに届きません。

## 公開しているデモ

### EarthToMoon

![静止軌道へ向かう途中の場面。黒い宇宙に青い地球が球として見え、右上に施設の壁、地球へ向かって延びる細い線が写っている。](../../Shared/Images/demo-earth-to-moon.png)

巨大な座標、天体の間の移動、月面の細部を、まとめて確かめられるデモです。

- 場所: `Assets/Samples/Omni/<version>/Demos/EarthToMoon/EarthToMoon.unity`。

### SolarSystem

![太陽が画面いっぱいに映っている。左に天体の一覧、下に時刻と再生の操作、右上に表示や操作のボタンがある。](../../Shared/Images/demo-solar-system.png)

太陽、8 つの惑星、月と 19 の衛星、ケレス、冥王星、カロンの、計 32 の天体を、実際の大きさ、距離、時刻(1900〜2050 年)で見て回れます。

- クリックで天体を選び、ドラッグで周回し、ホイールで拡大します。
- 日食、月食、土星の環の影を含む照明があります。情報パネルがあり、日本語と英語で表示できます。
- Scene View の案内から「天体カタログを開く」を押すと、土星などを検索して移動できます。
- 地球などの画像は、デモ共通の `Demos/Shared` から読みます。別のプロジェクトへ写すときは、`Shared` も一緒に写してください。

### CosmicScale

![鉄原子を見ている場面。上に陽子から宇宙までの目盛り、下にカメラから見た空間を上から描いた図がある。](../../Shared/Images/demo-cosmic-scale.png)

陽子から観測できる宇宙まで、カメラがほぼ真後ろへ下がり続けて、天体の大きさの違いを見せるデモです。Omni が何を可能にするかを、一目で示します。

- 陽子、原子、細胞、身近な球、中性子星、月、地球、太陽、巨星、ブラックホール、銀河、観測可能な宇宙まで、実際の大きさで並べています。
- 自動で再生され、最後まで行くと最初に戻ります。Space で一時停止、←→で前後の天体へ、Home で最初から。
- 木星から先の天体は、画像を使わず、シェーダーで描いています。

### CosmicHierarchy

![地球と月の軌道が見えている場面。左に入れ子の階層の一覧、下に説明の文と、時間の目盛りがある。](../../Shared/Images/demo-cosmic-hierarchy.png)

CosmicScale の 2 つ目の Scene です。月は地球を、地球は太陽を、太陽は銀河の中心を回り、銀河は銀河群に、銀河群は超銀河団に、というように、入れ子になった宇宙の階層を、実際の配置の 3D 空間で見せます。位置と座標系は、公表された値を使い、分からない部分は推定で補って画面に示します。

### CosmicEvents

![パルサーの場面。白い星から紫色のビームが左右へ伸び、星のまわりを磁力線が囲んでいる。](../../Shared/Images/demo-cosmic-events.png)

CosmicScale の 3 つ目の Scene です。宇宙で起きる突発的な現象を、時間の短いもの(ミリ秒のパルサー)から長いもの(億年の銀河衝突)へ、続けて再生します。画面下のシークバーで、好きな場面へ移れます。

## 実験的なデモ

実験的なデモは、対数レンダリングを効果的に見せる仕組みの例です。**正式にはサポートしません。** 挙動や仕組みは、予告なく変わることがあります。

| デモ | 見られるもの | 入っている配布物 |
| --- | --- | --- |
| VoidMegastructure | 10 km の遠景から 0.5 m の欠けまでつながる、虚空の巨大構造物 | Omni Experimental |
| VoidDebris | 巨大構造物の一部を切り出し、数万個のブロックを目の前で飛ばす | Omni Experimental |
| DOTS Radial(研究用) | DOTS で描いた物体を対数レンダリングで描く道筋を試す | Omni Experimental |

VoidDebris と DOTS のデモは、Entities などの Unity パッケージが要ります。入っていない場合は、この部分はコンパイルされず、動かないだけです。入れ方は [実験的機能](../02_UserGuide/experimental-features.md) にあります。

## どの配布物に入っているか

| デモ | 配布物 |
| --- | --- |
| EarthToMoon、SolarSystem、CosmicScale、CosmicHierarchy、CosmicEvents | Omni-Demos (.unitypackage) / Omni.Demo (.zip) |
| VoidMegastructure、VoidDebris、DOTS Radial | Omni Experimental(Package Manager の Samples タブ) |
| Quick Start(小さな見本) | Core Samples / Omni Samples |

デモのプロジェクトには、Moon の Scene も入っています。[軌道から地表まで連続して降りる](../03_AdvancedGuide/orbit-to-surface.md)ページの教材で、公開しているデモには数えていません。

配布物の詳しい構成は [配布物の構成](packages.md) にあります。デモは、非商用のライセンスで配ります。ライセンスの全文は、デモに同梱の文書を読んでください。

## 関連

- [配布物の構成](packages.md)
- [対応環境](requirements.md)
- [使いみち](use-cases.md)
- [クイックスタート](../01_QuickStart/index.md)
