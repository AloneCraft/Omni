# PcgWfc(手続き生成の基盤、実験段階)

場所を決めて物を置く仕組み(PCG)と、隣どうしの規則を守って升目を埋める仕組み(WFC)。
Omni・VO・VG・描画に依存しないので、このフォルダだけを Package にすれば、別のプロジェクトで使える。
設計: `DevelopmentDocs/refactoring-designs/20261121-1630-pcgwfc.md`

## いまあるもの(2026-11-22)
| アセンブリ | 中身 |
|---|---|
| `PcgWfc.Core` | 順番に依存しない乱数(`PcgHash`)、生成の鍵(`GenerationKey`: 版と種)、区画(`RegionId`、`GridLayout2D`、3 次元の `GridLayout3D`)、点の列(`PointSet`)、置いた記録(`PcgInstance`)、場(`IScalarField` と見本) |
| `PcgWfc.Pcg` | ブロックのチャンク(`VoxelChunk`: 32³ のビット列、`VoxelFillJob`、貪欲法のメッシュ `GreedyMeshJob`)、グラフ(`PcgGraph`)、生成器(`PcgGenerator`: 1 フレームの予算で続けられる)、一番簡単な使い方(`PcgSimple`)、部品(点を出す・場でふるう・高さに載せる・段で間引く・向きと大きさ・置く)、入れ子の分割(`SubdivideNode` と役つきの規則の表 `SubdivisionRules`)、箱の見える面(`BoxSurface`) |
| `PcgWfc.Preview` | 区画・点・置かない範囲を Scene に描く `PcgWfcPreview`(空の GameObject に付けるだけ) |
| `PcgWfc.Tests` | `Experimental/Development/Tests/PcgWfc` の開発用テスト。`Tools/Invoke-OmniOpenEditorCommand.ps1 run-pcgwfc-tests` |

WFC は、まだ無い(設計の移行手順 4 以降)。

## Omni とつなぐデモ

各シーンは [VoidMegastructure](../../Demos/VoidMegastructure/) と [VoidDebris](../../Demos/VoidDebris/) の直下に置く。VoidDebris は VoidMegastructure のコンポーネントとマテリアルを使う。
| アセンブリ | 中身 |
|---|---|
| `Omni.PcgWfc.VirtualObject` | 見本「虚空に浮かぶ入れ子の巨大構造物」(`VoidMegastructure`)。区画ごとに VO 1 つ、vo数ごとに割る回数を変える |
| `Omni.PcgWfc.VirtualObject.Editor` | 見本の Scene を作り、撮影する受け口。`Tools/Invoke-PcgWfcSample.ps1 build`、`play`、`shots` |
| `Omni.PcgWfc.Dots` | 見本「静的なブロックの塊から切り出して、DOTS で動かす」。`VoxelArena`(0.5 m のブロックのチャンク、静的な当たり判定)、`DebrisDemo`(切り出し・軌道・着地の書き戻し・負荷試験)、動くブロックの System と描画(`RenderMeshIndirect`)。Unity Physics は、静的な塊の問い合わせにだけ使う |
| `Omni.PcgWfc.Dots.Editor` | Scene `VoidDebris.unity` を作り、撮影・計測する受け口。`Tools/Invoke-PcgWfcDebris.ps1 build`、`play`、`steps:plan:12,shot:before,cut:12,wait:1,snap:flying,stress` |

設計(ブロックのチャンクと動くブロック): `DevelopmentDocs/refactoring-designs/20261122-1736-pcgwfc-voxel-chunks-dots-debris.md`

設計: `DevelopmentDocs/refactoring-designs/20261121-2035-pcgwfc-void-megastructure.md`

## 一番簡単な使い方
```csharp
var graph=new PcgGraph(
    new ScatterNode(id:1,spacing:2,minDistance:3),
    new RandomizeNode(id:2,minScale:0.8f,maxScale:1.2f),
    new SpawnNode(id:3,prototypes:new[]{0,1}));
PcgInstance[] trees=PcgSimple.Generate(graph,min:new double3(0,0,0),max:new double3(100,0,100),seed:1234);
```

## 守ること
- 部品の番号(id)は固定の番号。部品を足しても、他の部品の乱数は変わらない。重複はエラー。
- 同じ版と種なら、区画を作る順番・実行の仕方によらず同じ結果。算法を直して結果が変わるときは、使う側が版を上げる。
- 置く・置かない・選ぶ、の判断は整数で行う。場の値は整数に丸めてから比べる。
- 場が有限でない値を返したら、生成は失敗(`PcgStatus.Failed`)になる。黙って別の結果を出さない。
- 入れ子の分割の箱は、箱の役・分割数・番号と鍵だけで決まる(隣を見ない)。続いてほしい形(柱、床)は、候補を選ぶ軸(`SubdivisionKey`)で続ける。
- 型引数で場を受け取る部品を Burst で動かすには、`[assembly: RegisterGenericJobType(typeof(FieldFilterNode<自分の場>.FilterJob))]` を書く。
