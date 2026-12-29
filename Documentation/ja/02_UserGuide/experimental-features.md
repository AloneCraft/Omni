---
id: guide.experimental-features
status: draft
description: "実験的機能(VirtualGeometry、Streaming、VirtualObject、PcgWfc、ProceduralTree、Exploration など)は正式にはサポートしません。入れ方と、各機能の入口、必要なパッケージ、制限。"
---
# 実験的機能

**実験的機能は、正式にはサポートしません。** Omni 本体と一緒に配りますが、正式な製品には搭載しません。不具合の修正や、版をまたいだ互換は約束しません。API と挙動(名前空間・型名・置き場所を含む)は、変わることがあります。将来、一部を Omni 本体へ取り込むことがありますが、全部ではありません。

このページの使い方は、デモの中で何が起きているかを理解し、自分のプロジェクトで試すための手がかりです。保証する仕様ではありません。

## 目的

実験的機能は、対数レンダリングを効果的に見せるための仕組みと、それを使ったデモです。宇宙の大きさの地形を細部まで描く、虚空に果てしなく広がる構造物を見せる、目の前で数万個のブロックを動かす、といった見せ方には、Omni 本体の外の仕組みが要ります。それらをデモと一緒に配ります。

## 使う場面

- 配布しているデモ(Moon、EarthToMoon、SolarSystem、CosmicScale など)の仕組みを知りたいとき。
- 大きな地形や手続き生成を、自分のプロジェクトで試すとき。
- 製品の機能と実験的機能を、区別して扱いたいとき。

## 一覧

| 機能 | 何ができるか | 必要なパッケージ(URP、Mathematics 以外) | 使っているデモ |
| --- | --- | --- | --- |
| VirtualGeometry | 天体規模の地形と高ポリゴンのモデルを、画面に必要な細かさだけ GPU で選んで描く | Burst、Collections、VFX Graph | Moon、EarthToMoon、SolarSystem、CosmicScale、Earth |
| Streaming | 実測の標高などのデータを、必要な分だけ取り寄せる(Windows はファイル、Web は HTTP) | なし | Moon、EarthToMoon、SolarSystem |
| VirtualObject | 物体が画面で何画素に見えるかで、描き方の段(点、地表、岩など)を切り替える | VFX Graph | VoidMegastructure |
| PcgWfc | 規則から物を置く手続き生成の基盤。同じ版と種なら、いつも同じ結果になる | Burst、Collections | VoidMegastructure、VoidDebris |
| VoidMegastructure(デモ) | 10 km の遠景から 0.5 m の欠けまでつながる、虚空の巨大構造物 | Burst、Collections | デモ本体 |
| VoidDebris(デモ) | 巨大構造物の一部を切り出し、数万個のブロックを DOTS で目の前で飛ばす | Entities、Unity Physics、Burst、Input System | デモ本体 |
| ProceduralTree | 数値の資産から木と草を作り、ベイクして Prefab にする | なし | Earth |
| Exploration | 天体の検索・選択・移動の指示(SolarSystem の天体カタログの画面) | なし | SolarSystem |
| DOTS Radial(研究用のデモ) | DOTS で描いた物体を対数レンダリングで描く道筋を試す | Entities、Entities Graphics | 研究用のデモ本体 |

Streaming は VirtualGeometry の部品の一部として入ります。DOTS Radial は、Omni 0.1 が DOTS の対数レンダリングを止めることの先を探る、研究用のデモです。

## 入れ方

実験的機能は、Omni 本体(`com.alonecraft.omni`)とは別のパッケージ `com.alonecraft.omni.experimental`(表示名「Omni Experimental」)で配ります。本体と同じ版を使います。

1. 先に Omni 本体を入れます。
2. Package Manager の「Add package from tarball」で、`Omni.Experimental-<版>.tgz` を選びます。Omni 本体の版と同じものを選びます。
3. 仕組みの部品(VirtualGeometry など)は、入れた時点でコンパイルされます。
4. デモは、Package Manager で「Omni Experimental」を選び、「Samples」タブから取り込みます。取り込み先は `Assets/Samples/Omni Experimental/<版>/` です。
   - 「Void Megastructure and Debris」: VoidMegastructure と VoidDebris の Scene が入ります。
   - 「DOTS Radial Research」: DOTS の研究用のデモの Scene が入ります。

VoidDebris の数万個のブロックと、DOTS のデモには、Entities、Unity Physics、Entities Graphics が要ります。入っていないプロジェクトでは、その部分はコンパイルされません。エラーは出ず、動かないだけです。使うときは、Package Manager で次を足してください。

- `com.unity.entities`
- `com.unity.physics`(VoidDebris 用)
- `com.unity.entities.graphics`(DOTS のデモ用)

確かめた範囲は次のとおりです(Unity `6000.6.8f1`、空のプロジェクト、Editor のバッチ実行)。本体だけ、本体と Experimental、Samples を取り込んだ状態、Entities などを足した状態の、どの組み合わせでも、コンパイルのエラーと警告は出ませんでした。4 つのデモ Scene は、欠けたスクリプトなしで開きました。Play して描画することは、この確認では行っていません。この確認は、今の対応版(`6000.7.1f1`)より前の版での記録です。

実験的機能のアセンブリ(asmdef)は、自動では参照されません(`autoReferenced: false`)。自分のスクリプトから使うときは、使う側の asmdef の Assembly Definition References へ、明示的に足してください。

## 各機能の入口

### VirtualGeometry

三角形の小さな塊(クラスタ)ごとに、画面に必要な細かさを GPU で選んで描きます。画面の誤差の既定は 2 画素です。

| 入口 | 使う部品 | 向いているもの |
| --- | --- | --- |
| 取り込み済みのモデル | `VirtualGeometryRenderer` | 数百万三角形の FBX や OBJ |
| 実行時に作る地形 | `PlanarTerrainSource`(平面)、`PlanetHeightTerrainSource`(球) | 月・惑星の地表、広い床 |
| 手続きで作る Mesh | `VirtualGeometryGeometryRenderer` | 地球の地表など、コードで形を作るもの |

1. URP の Renderer で「Add Renderer Feature」から `Virtual Geometry` を足します。Depth Copy のシェーダーには `Hidden/Universal Render Pipeline/CopyDepth` を入れます。
2. Moon のデモ(`Assets/Samples/Omni/<version>/Demos/Moon/Moon.unity`)を開き、対数レンダリングへ切り替えると、地形が描かれます。

制限の例: 互換を確かめていない Renderer Feature が 1 つあるだけで、VirtualGeometry は描きません。取り込み済みのモデルは、半透明、Skinned Mesh、Deferred に対応しません。1 フレームに描ける量(既定 16 Mi index)を超えると、何も言わずに黒い穴が開くことがあります。

### Streaming

データの取り寄せの部品です。どこから取るか、どの単位で取るか、どこに貯めるかを、スクリプトで決めます。Moon、EarthToMoon、SolarSystem のデモが、月の標高に使っています。

### VirtualObject

GameObject に `VirtualObjectBehaviour` を付け、Inspector で段の一覧を作ります。段ごとに、上がる画素の大きさと、描くもの(GameObject、VFX、スクリプト)を決めます。VoidMegastructure のデモが使っています。

### PcgWfc

空の GameObject に `PcgWfcPreview` を付けると、区画、置いた点、置かない範囲を Scene に描きます。いまあるのは、場所を決めて物を置く仕組み(PCG)です。隣どうしの規則で升目を埋める仕組み(WFC)は、まだありません。

### VoidMegastructure と VoidDebris(デモ)

- `Assets/Samples/Omni Experimental/<版>/Void Megastructure and Debris/VoidMegastructure/VoidMegastructure.unity` を開いて Play すると、原点のまわりに構造物が作られ、近づくと細かくなります。
- `Assets/Samples/Omni Experimental/<版>/Void Megastructure and Debris/VoidDebris/VoidDebris.unity` を開いて Play すると、ブロックの塊が作られます。Editor では自動では切り出しません。Player では 6 秒ごと、またはクリックで、前方を球で切り出して飛ばします。

### ProceduralTree

1. Project ウィンドウの Create > Omni Experimental > Procedural Tree Preset で、木の種類(トウヒ、カラマツ、ブナ、白樺、カエデ)を作ります。草は Procedural Plant Preset です。
2. 資産を選ぶと、Inspector に見本が出ます。種(乱数の元)を変えると形が変わります。
3. 「シーンに置く」で置き、「ベイク」で、Mesh・画像・Material・Prefab を資産の隣の `<名前>_Baked/` に書き出します。

### Exploration

天体の一覧の検索、選択、履歴(戻る・進む)、移動の指示(全体を見る・近づく・降りる)を扱う、Unity にも Scene にも依存しない C# の部品です。SolarSystem のデモの天体カタログが使っています。

### DOTS Radial(研究用のデモ)

- `Assets/Samples/Omni Experimental/<版>/DOTS Radial Research/Dots/DotsRadialResearchBase.unity` は、標準 URP の 3D シェーダー 17 種の対数版を、DOTS の描画データで並べます。
- `Assets/Samples/Omni Experimental/<版>/DOTS Radial Research/Dots/DotsRadialRouteComparison.unity` は、同じ物を GameObject で描いた場合と DOTS で描いた場合で比べます。

**Omni 0.1 は、DOTS と Entities Graphics で描く物体の対数レンダリングを止めます**(切替と Player のビルドの前に止まります)。このデモは、その先を探るためのものです。

## 設定項目

実験的機能の設定項目は、機能ごとに違い、変わることがあります。このページには載せません。主な項目は、Omni 本体に同梱の `Documentation/ExperimentalFeatures.md` にあります。

## 設定を変えたときの結果

設定ごとの結果は、保証しません。

## ほかの機能との関係

- 本体の機能([Scene BRG](scene-brg.md)、[Terrain と草木](terrain.md)など)と混ぜずに、別の機能として扱ってください。
- 対応表の「実験的」は、配るが正式にはサポートしない状態の呼び名です([対応表](../Support/Compatibility/index.md))。

## 注意

- 正式にはサポートしません。不具合の報告への対応や、互換は約束しません。
- DOTS のデモの Player と Web での動作は、確かめていません。
- 同じ対数のシェーダーの DOTS でない版を、同じ Editor の起動の間に使うと、DOTS の展示がマゼンタになります。Editor を起動し直すと戻ります。
- Web(WebGPU)の Player では、Unity の内部で、カメラの描画ごとにメモリが少しずつ増えることが確認されています(60 fps で約 0.9 MB/分。Omni の外の挙動)。

## 関連

- [制限事項](limitations.md)
- [対応表](../Support/Compatibility/index.md)
- [天体カタログ](celestial-catalog.md)
- [プラットフォームの互換性](platforms.md)
