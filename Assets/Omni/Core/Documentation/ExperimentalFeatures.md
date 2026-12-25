# 実験的機能

## 実験的機能とは

実験的機能は、対数レンダリング（Radial）を効果的に見せるための仕組みと、それを使ったデモです。宇宙の大きさの地形を細部まで描く、虚空に果てしなく広がる構造物を見せる、目の前で数万個のブロックを動かす、といった見せ方には、Omni本体の外の仕組みが要ります。それらをデモと一緒に配ります。

- **正式にはサポートしません。** 実験的機能は正式な製品には搭載しません。不具合の修正や、版をまたいだ互換は約束しません。
- **APIと挙動は変わることがあります。** 型名・名前空間・置き場所も変わることがあります。
- **一部を製品に取り込むことがあります。** 将来、一部の仕組みをOmni本体へ取り込むことがあります。そのときは`Experimental/`を外した場所へ移ります。全部を取り込むわけではありません。
- ここに書いた使い方は、デモの中で何が起きているかを理解し、自分のプロジェクトで試すための手がかりです。保証する仕様ではありません。

### 置き場所

| フォルダ | 内容 | 配布 |
| --- | --- | --- |
| `Assets/Omni/Experimental/Core` | 仕組み（VirtualGeometry、Streaming、VirtualObject、PcgWfc、ProceduralTree、Exploration） | 配ります |
| `Assets/Omni/Experimental/Demos` | 仕組みを使ったデモ（VoidMegastructure、VoidDebris、Dots）。入口のSceneは各デモのフォルダの直下にあります | 配ります |
| `Assets/Developer/Tests/Experimental` | 開発用の自動テスト | 配りません |

### 入れ方

実験的機能は、Omni本体（`com.alonecraft.omni`）とは別のパッケージ `com.alonecraft.omni.experimental`（表示名「Omni Experimental」）で配ります。本体と同じ版を使います。

1. 先にOmni本体を入れます。
2. Package Managerの「Add package from tarball」で`Omni.Experimental-<版>.tgz`を選びます。Omni本体の版と同じものを選んでください。
3. 仕組みの部品（VirtualGeometryなど）は、入れた時点でコンパイルされます。
4. デモは、Package Managerで「Omni Experimental」を選び、「Samples」タブから取り込みます。取り込み先は`Assets/Samples/Omni Experimental/<版>/`です。
   - 「Void Megastructure and Debris」: VoidMegastructureとVoidDebrisのSceneが入ります。
   - 「DOTS Radial Research」: Dotsの研究用デモのSceneが入ります。

VoidDebrisの数万個のブロックと、Dotsのデモは、Entities、Unity Physics、Entities Graphicsが必要です。入っていないプロジェクトでは、この部分はコンパイルされません。エラーは出ず、動かないだけです。使うときは、Package Managerで次の3つを足してください。

- `com.unity.entities`
- `com.unity.physics`（VoidDebris用）
- `com.unity.entities.graphics`（Dots用）

確かめた範囲（Unity 6000.6.8f1、空のプロジェクト、Editorのバッチ実行）: 本体だけ／本体とExperimental／Samplesを取り込み＋Entitiesなし／Entities・Physics・Entities Graphicsあり、のどの組み合わせでも、コンパイルのエラーと警告は出ず、4つのデモSceneが欠けたスクリプトなしで開きました。Playして描画することは、この確認では行っていません。

実験的機能のアセンブリ（asmdef）は、どれも自動では参照されません（`autoReferenced: false`）。自分のスクリプトから使うときは、使う側のasmdefの`Assembly Definition References`へ明示的に足してください。

### 一覧

| 機能 | 対数レンダリングで見せるもの | 必要なパッケージ（URP、Mathematics以外） | 使っているデモ |
| --- | --- | --- | --- |
| [VirtualGeometry](#virtualgeometry) | 天体規模の地形と高ポリゴンのモデルを、画面に必要な細かさだけ描く | Burst、Collections、VFX Graph | Moon、EarthToMoon、SolarSystem、CosmicScale、Earth |
| [Streaming](#streaming) | 実測の標高などを、必要な分だけ取り寄せる | なし | Moon、EarthToMoon、SolarSystem |
| [VirtualObject](#virtualobject) | 遠くでは点、近づくと地表、降りると岩、と画面の大きさで描き方を替える | VFX Graph | VoidMegastructure |
| [PcgWfc](#pcgwfc) | 規則から、同じ結果を何度でも作る手続き生成 | Burst、Collections | VoidMegastructure、VoidDebris |
| [VoidMegastructure](#voidmegastructure-デモ) | 10 kmの遠景から0.5 mの欠けまでつながる、虚空の巨大構造物 | Burst、Collections | （デモ本体） |
| [VoidDebris](#voiddebris-デモ) | 巨大構造物の一部を切り出し、数万個のブロックを目の前で飛ばす | Entities、Unity Physics、Burst、Input System | （デモ本体） |
| [ProceduralTree](#proceduraltree) | 数値から作る木と草。森の近景 | なし | Earth |
| [Exploration](#exploration) | 天体の検索・選択・移動の指示 | なし | SolarSystem |
| [DOTS Radial](#dots-radial-研究デモ) | DOTSで描いた物体を対数レンダリングで描く道筋 | Entities、Entities Graphics | （研究用のデモ） |

---

## VirtualGeometry

> 正式サポート外です。APIと挙動は変わることがあります。

### 概要

VirtualGeometry（VG）は、三角形の小さな塊（クラスタ）ごとに、画面に必要な細かさをGPUで選んで描きます。対数レンダリングと組み合わせると、月や惑星の大きさの地形を、宇宙から見た全体の形から足元の起伏まで、画面の誤差（既定2画素）の範囲で描けます。座標の正本はLogical座標なので、とても広い平面（2の25乗 m）でも精度が落ちません。

入口は3つあります。

| 入口 | 使う部品 | 向いているもの |
| --- | --- | --- |
| 取り込み済みのモデル | `VirtualGeometryRenderer` | 数百万三角形のFBXやOBJ |
| 実行時に作る地形 | `PlanarTerrainSource`（平面）、`PlanetHeightTerrainSource`（球） | 月・惑星の地表、広い床 |
| 手続きで作るメッシュ | `VirtualGeometryGeometryRenderer` | 地球の地表など、コードで形を作るもの |

### 動かし方

1. URPのRendererで「Add Renderer Feature」から`Virtual Geometry`を足します。Depth Copyのshaderには`Hidden/Universal Render Pipeline/CopyDepth`を入れます。
2. Moonデモ（`Assets/Omni/Demos/Moon/Moon.unity`）を開いて対数レンダリングへ切り替えると、VGの地形が描かれます。

**取り込み済みのモデルを描く**

1. FBXなどを、Unityの標準の取り込みで読み込みます（glTFのような独自の取り込みには対応していません）。
2. モデルのInspectorの最上部で「Virtual Geometry」にチェックを入れ、Applyを押します。取り込むたびに変換され、Inspectorに段の数と三角形の数が出ます。
3. モデルをSceneへドラッグします。代わりに表示するMesh（離れたときや読み込み中に出す粗いMesh）と、Inspectorに出ない`VirtualGeometryRenderer`が付きます。
4. Player Buildでは、Sceneが参照するデータだけが`StreamingAssets/VirtualGeometry`へ入ります。

**地形の材質を作る**

shaderを選び、メニュー`Assets/Virtual Geometry Shaderを作成`を選ぶと`.vgshader`ができます。元のPassに、VG用のPassを足したshaderです。URPのLit、Simple Lit、Complex Lit、Unlitの変換済みは同梱しています。

### 設定

モデルのInspectorの「詳細」:

| 項目 | 既定 | 範囲 |
| --- | --- | --- |
| クラスタの三角形数 | 128 | 1〜128 |
| 親が束ねる数 | 8 | 2〜8 |
| 1段ごとの三角形の割合 | 0.5 | 0.1〜0.9 |
| 位置の精度（bit） | 16 | 0は丸めない。それ以外は8〜24 |

`PlanarTerrainSource`と`PlanetHeightTerrainSource`の主な項目:

| 項目 | 既定 | 意味 |
| --- | --- | --- |
| `targetPixels` | 2 | 許す画面の誤差（画素）。大きくすると粗く、軽くなります |
| `maximumLevel` | 16 | 割る回数の上限 |
| `poolCapacity` | 1024 | 作っておける地形の区画（Cell）の数 |
| `horizonCulling` | true | 地平線の向こうを描かない |
| `radius`（球） | 1737400 | 半径（m）。既定は月 |
| `gridQuads`（球） | 64 | 1 Cellの格子の細かさ（8、16、64） |
| `buildMillisecondsPerFrame`（球） | 4 | 1フレームに頂点を作る時間の上限（ms） |

### 中の仕組み

- 地形は、球（または平面）を区画（Cell）に分け、画面の誤差が大きいCellから順に細かくします。上限に達したら残りは粗いまま描きます。
- `OmniPlanetPlacement`が地形をLogical座標に置き、Radialの写像で描きます。対数レンダリングでは深度が対数の写像になるので、隠れた物の除外（HZB）は使わず、視野の外だけを除きます。
- 高さは`IPlanetHeightProvider`から受け取ります。値を返せないCellは作らず、親のCellを描き続けます。もっともらしい偽の高さでは埋めません。

### 自分で試すとき

同じGameObjectに`Omni.Logical.Transform`、`PlanarTerrainSource`、`OmniPlanetPlacement`を付けると、広い床になります。`VirtualGeometry.Omni`という名前空間があるので、Omniの型は`global::Omni`から書きます。

```csharp
var floor = new GameObject("VG の床");
floor.SetActive(false);
floor.AddComponent<global::Omni.Logical.Transform>();
var source = floor.AddComponent<VirtualGeometry.World.PlanarTerrainSource>();
floor.AddComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>();
source.Configure(extent: 1_000_000f, maximumLevel: 8, targetPixels: 16f);
source.Material = vgMaterial; // .vgshader の Material
floor.SetActive(true);
```

球の地形は`PlanetHeightTerrainSource.Configure(heights, radius, maximumLevel, targetPixels)`で作ります。`heights`に`IPlanetHeightProvider`を渡します（nullなら高さ0の球）。同じ引数には常に同じ値を返してください。

```csharp
public interface IPlanetHeightProvider{
    double MaximumAbsoluteHeightMeters{get;}
    double SampleHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters);
}
```

取り込み済みのモデルは、`VirtualGeometryRenderer`の`SetLodSettings(errorThresholdPixels, hysteresis)`、`SetCullingSettings(frustum, occlusion)`、`SetStreamingConfiguration(mode, settings)`、`SetDebugView(view)`で調整します。

**描けないときは、自分で理由を読みます。** 理由はConsoleには出ません。

- 地形: `UnsupportedReason(camera)`、`OmniPlanetPlacement.LastFailure`
- モデル: `DiagnosticReason`、`IsFallbackVisible`（代わりのMeshを表示中か）

### 対数レンダリング・Player・Web

| 対象 | 状況 |
| --- | --- |
| Windows（Direct3D 12） | 取り込み済みのモデルはPlayerで確認済み |
| Web（WebGPU） | 取り込み済みのモデルと月の地表を確認済み（Chrome） |
| そのほかの描画API | 対象外 |

- URPはForwardとForward+だけです。MSAA、XR、Camera StackのBase以外のカメラ、Game View／Scene View以外のカメラは対象外です。
- WebGPUでは、作っておける区画と描画の枠を128 MiBに収める必要があります（区画はおよそ900まで）。GPUの資源の上限が足りない環境では描かず、理由を残します。
- 取り込み済みのモデルを、Radialで使うLogicalの配置に乗せる部品は、まだありません。

### 制限と注意

- **容量を超えると、何も言わずに穴が開きます。** 1フレームに描ける量（既定16 Mi index）を超えた分は捨てられ、画面に黒い穴が開きます。地形は選ぶ量を自動で下げて防ぎます。溢れを数える診断はEditorでだけ動き、Playerでは動きません。
- **区画が足りないと粗いまま残ります。** `poolCapacity`が足りないと細かいCellが作られません（`StarvedRequests`が増えます）。カメラが複数ある、地表が複数ある場合は、区画の数とGPUの予算を見直してください。
- **互換を確かめていないRenderer Featureが1つあるだけで、VGは描きません。** 一緒に使えるのはSSAO、Decal、Render Objects、Full Screen Pass、OmniMotionBlur、OmniVirtualShadowsです。
- 取り込み済みのモデルは、半透明、Skinned Mesh、Deferredに対応しません。主光源以外の影は、代わりのMeshの粗い影になります。Depth Priming／Depth Prepassがあるときは、代わりのMeshで描きます。
- ほかのツールがモデルの`userData`を使っていると、VGを有効にできません。
- compute shaderとHLSLのincludeは、`Assets/Omni/Experimental/Core/VirtualGeometry/`の場所に決め打ちです。フォルダを動かさないでください。
- WebGPUのPlayerでは、Unityの内部でカメラの描画ごとにメモリが少しずつ増えます（60 fpsで約0.9 MB/分）。Omniの外の挙動で、回避策はまだありません。

---

## Streaming

> 正式サポート外です。APIと挙動は変わることがあります。

### 概要

Streamingは、データを必要な分だけ取り寄せる部品です。どこから取るか（ファイル、HTTPの範囲指定、メモリ）、どの単位で取るか、どこに貯めるかを、スクリプトで決めます。月や惑星の実測の標高を、Windowsではファイルから、WebではHTTPで少しずつ読みます。届くのが遅くても、得られる中身は同じです。

### 動かし方

Moon、EarthToMoon、SolarSystemのデモが、月の標高をStreamingで読んでいます。`StreamingBehaviour`が毎フレーム取り寄せを進め、`StreamedTerrainConnector`がVGの地形へ高さを渡します。

### 中の仕組み

- 使う側は、毎フレーム「欲しいキーと優先度」を宣言します。
- 取り寄せは1フレームの時間の予算の中で進みます。届いた中身は貸し出し（lease）の形で読み、使い終わったら返します。
- 中身の種類ごとの展開は、`IPayloadDecoder`で足します。

### 自分で試すとき

```csharp
var config = new StreamingHostConfig {
    Catalog = catalog,                  // ICatalog: キー → 内容・場所・種別
    Source  = source,                   // IByteSource: 範囲を取る（Http / File / Memory / 独自）
    Options = StreamingDefaults.Options(),
};
config.Decoders.Add(myDecoder);         // IPayloadDecoder: 種別ごとの展開
var host = new StreamingHost(config);

IInterestWriter interest = host.CreateInterest();
interest.Begin(); interest.Want(key, priority); interest.End();

host.Tick(new FrameBudget(3.0));        // StreamingBehaviour が Update で呼ぶ
if (host.TryAcquire(key, out PayloadLease lease)) using (lease) { var payload = lease.Payload; }
```

VGの球の地形へつなぐときは、`StreamedTerrainConnector`を付け、`Connect(terrain, host, layer, maximumLevel)`を呼びます。

### 対数レンダリング・Player・Web

Streamingは描画に関わりません。既定値はWebとデスクトップで変わります。

| 項目 | Web | デスクトップ |
| --- | --- | --- |
| 同時に出す要求の数 | 4 | 12 |
| 展開に使うメモリ | 32〜192 MiB | 64 MiB〜1 GiB |
| 1フレームの展開時間 | 1.5 ms | 3 ms |

---

## VirtualObject

> 正式サポート外です。APIと挙動は変わることがあります。

### 概要

VirtualObject（VO）は、物体が画面の上で何画素に見えるかで、描き方の段を切り替えます。遠くでは点、近づくと地表、降りると岩、のような切り替えです。距離ではなく画素で決めるので、対数レンダリングで見た目の大きさが変わっても、同じ段の並びのまま使えます。次の段の準備ができるまで前の段を描き続けるので、切り替えの瞬間に何も見えなくなることはありません。

### 動かし方

GameObjectに`VirtualObjectBehaviour`を付け、Inspectorで段の一覧を作ります。VoidMegastructureデモは、区画ごとにVOを1つ使っています。

### 設定

段（`Stage`）ごと:

| 項目 | 意味 |
| --- | --- |
| `enterPixels` | この段へ上がる画素の大きさ。段0では使いません。段ごとに大きくしていきます |
| `kind` | None、GameObject、Vfx、Script |
| `prefab`／`vfx`／`script` | 段で表示するもの |
| `destroyOnHide` | 描かなくなったときに破棄するか（falseなら非アクティブにして持つ） |

全体:

| 項目 | 既定 | 意味 |
| --- | --- | --- |
| `hysteresis` | 1.25 | 段の切り替えの揺れ止め |
| `radiusMeters` | 1 | 画素の大きさを求める物体の半径（m） |
| `viewCamera` | （空） | 空なら`Camera.main` |
| `subject` | （空） | 位置を読むLogical Transform |

段の設定が正しくないときは、何もせず`Failure`に理由を残します。

### 自分で試すとき

コードで段を組むときは、`VirtualObjectSelector`（画素から段を選ぶ）と`VirtualObjectController`（段を準備・表示・非表示にする）を使います。表示するものは`IVirtualRepresentation`で、`GameObjectRepresentation`、`VfxRepresentation`、`ScriptRepresentation`、`ProceduralMeshRepresentation`を用意しています。

```csharp
var selector = new VirtualObjectSelector(new double[]{0, 40, 400}, hysteresis: 1.25);
double pixels = VirtualObjectSelector.ProjectedPixels(radius, distance, fovRadians, screenHeight);
behaviour.SetLevels(selector, representations);
```

**VirtualObjectBridge**の`VgCellRepresentation`は、VGの地形をVOの1つの段として包みます。「地形の必要なCellがそろったらこの段へ上がる」を、VOの仕組みのまま書けます。

---

## PcgWfc

> 正式サポート外です。APIと挙動は変わることがあります。

### 概要

PcgWfcは、規則から物を置く手続き生成の基盤です。今あるのは、場所を決めて物を置く仕組み（PCG）です。隣どうしの規則で升目を埋める仕組み（WFC）は、まだありません。

- **同じ鍵なら同じ結果になります。** 版（version）と種（seed）が同じなら、作る順番やスレッドの数によらず同じ結果になります。何度来ても同じ世界が現れることは、対数レンダリングで果てしない世界を見せるときの土台です。
- **少しずつ進められます。** 1フレームの時間の予算の中で進めるので、スレッドを使えないWebでも動きます。
- **Omniに依存しません。** 基盤（`PcgWfc.Core`、`PcgWfc.Pcg`）はOmni、Entities、描画を参照しません。

### 動かし方

空のGameObjectに`PcgWfcPreview`を付けると、区画、置いた点、置かない範囲をSceneに描きます。

### 自分で試すとき

いちばん短い使い方です。

```csharp
using PcgWfc.Pcg;
using Unity.Mathematics;

var graph = new PcgGraph(
    new ScatterNode(id: 1, spacing: 2, minDistance: 3),
    new RandomizeNode(id: 2, minScale: 0.8f, maxScale: 1.2f),
    new SpawnNode(id: 3, prototypes: new[]{0, 1}));
PcgInstance[] items = PcgSimple.Generate(graph, new double3(0,0,0), new double3(100,0,100), seed: 1234);
```

予算の中で少しずつ進めるときは、`PcgGenerator`を使います。

```csharp
using var generator = new PcgGenerator(graph, PcgExecutionMode.Inline); // Worker なら Job で進める
generator.Begin(new GenerationKey(version: 1, seed: 1234), region, bounds);
// 毎フレーム
if (generator.Step(budgetMilliseconds: 2) == PcgStatus.Ready) { var instances = generator.Instances; }
```

主な部品:

| 部品 | 役割 |
| --- | --- |
| `GridLayout3D(cellSize)` | 空間を入れ子の区画に分ける。`Region`、`RegionAt`、`Bounds`、`Parent`、`Child` |
| `ScatterNode`、`RandomizeNode`、`SpawnNode` | 点をまく、大きさと向きを揺らす、置く物を選ぶ |
| `FieldFilterNode<T>`、`ProjectHeightNode<T>` | 場（`IScalarField`）で点を選ぶ、高さに載せる |
| `SubdivideNode`、`SubdivisionRules` | 箱を規則で入れ子に割る（巨大構造物の形） |
| `VoxelChunk`、`VoxelWorld` | 0.5 mのブロックの塊。Jobや Systemから直接使える |
| `GreedyMeshJob`、`MinimalMeshJob` | ブロックの塊から見える面のMeshを作る |

### 守る規則

- 部品の番号（id）は変えないでください。結果の鍵になります。
- 判断は整数で行います。場が有限でない値を返すと`PcgStatus.Failed`になります。
- 算法を変えて結果が変わるときは、使う側が版を上げてください。
- 自分で作った場をBurstで動かすには、`[assembly: RegisterGenericJobType(typeof(FieldFilterNode<自分の場>.FilterJob))]`が要ります。

---

## VoidMegastructure デモ

> 正式サポート外のデモです。

### 概要

虚空に浮かぶ入れ子の巨大構造物です。一辺4096 mの箱を規則で最大13回割り、10 kmの遠景から0.5 mの欠けまでを、ひとつの規則でつなげて見せます。区画ごとにVirtualObjectを1つ使い、画面の上の大きさで細かさを切り替えます。

### 動かし方

1. `Assets/Omni/Experimental/Demos/VoidMegastructure/VoidMegastructure.unity`を開きます。
2. Playに入ると、原点のまわりの区画のうち、箱がある所にだけ構造物が作られます。
3. 近づくと近い所だけが細かくなり、次の層の小さな区画に分かれます。

Sceneは、メニュー`Omni/PcgWfc/見本: 虚空の巨大構造物の Scene を作る`で作り直せます。

### 設定（`VoidMegastructure`）

| 項目 | 既定 | 意味 |
| --- | --- | --- |
| `version`／`seed` | 1／20261122 | 世界の鍵 |
| `cellSize` | 4096 | 分割数0の箱の辺（m） |
| `maxDivision` | 13 | 割る回数の上限 |
| `tiers` | 2層 | 区画の層と、vo数ごとの細かさと、段を上げる画素の大きさ |
| `hysteresis` | 1.25 | 段の切り替えの揺れ止め |
| `viewExtent` | 4096 | 区画を作る範囲（半幅、m） |
| `maxBoxesPerRegion`／`maxTrianglesPerRegion` | 150,000／1,500,000 | 1区画の上限 |
| `material` | （必須） | 無いと作れません |

### 中の仕組みと制限

- 原点の近くの10 kmに収まるので、構造物そのものはRadialの写像を使いません。影は`OmniVirtualShadowsSceneSwitch`で仮想シャドウマップを使います。
- 上限を超える区画は、理由を警告に出して作らず、ひとつ粗い段のまま表示します。途中で切った形にはしません。

---

## VoidDebris デモ

> 正式サポート外のデモです。

### 概要

巨大構造物の一部を、0.5 mのブロックの塊として持ちます。球の形に切り出したブロックをDOTS（Entities と Unity Physics）で飛ばし、着地したら塊へ書き戻します。対数レンダリングの中で、数万個のブロックが目の前で崩れて飛ぶ様子を見せます。遠い塊は大きなブロックにまとめて、頂点を減らします。

VoidDebrisはVoidMegastructureの部品とMaterialを使います。両方のフォルダを一緒に入れてください。

### 動かし方

1. `Assets/Omni/Experimental/Demos/VoidDebris/VoidDebris.unity`を開きます。
2. Playに入ると、ブロックの塊が作られ、重なる巨大構造物の区画は消えます。
3. **Editorでは、自動では切り出しません**（自動操作や試験と干渉させないためです）。
4. **Playerでは**、視点を塊の中心の柱の上に置き、ゆっくり回ります。6秒ごと、またはクリック（タップ）で、前方16 mの所を半径14 mの球で切り出します。

### 設定（`DebrisDemo`）

| 項目 | 既定 | 意味 |
| --- | --- | --- |
| `launchSpeed` | 18 | 打ち出す速さ（m/秒） |
| `gravity` | (0, -9.8, 0) | 重力 |
| `maxFlightSeconds` | 14 | 飛ぶ時間の上限 |
| `radialPass` | true | Radialのカメラで、Omniの外で描く経路を使う |
| `maxLandingsPerFrame` | 40000 | 1フレームに書き戻す着地の上限 |
| `playerAutoLaunchSeconds` | 6 | Playerで自動に切り出す間隔（0で止める） |
| `playerClickLaunch` | true | Playerでクリックとタップで切り出す |
| `playerLaunchRadius` | 14 | Playerで切り出す半径（m） |
| `playerMaxBlocks` | 56000 | 1回に動かすブロックの上限 |
| `playerLaunchDistance` | 16 | 視点から切り出す中心までの距離（m） |
| `playerYawDegreesPerSecond` | 8 | 視点の回る速さ（度/秒） |

`VoxelArena`では、`chunkCounts`（塊の数）、`lodEnabled`（遠い塊を大きなブロックにする）、`lodBaseDistance`（48 mより近いと細かいまま）、`maxLodLevel`（5）を変えられます。`version`、`seed`、`cellSize`はVoidMegastructureと同じ値にしてください。

### 中の仕組み

- 塊の原点はLogical座標で持ち、塊の中はそこからの近い距離の座標で計算します。
- 動くブロックは、Radialのカメラでは`ExternalDrawPaths`（Omniの外で描く経路）から描き、それ以外のカメラでは通常の描き方をします。カメラのRadialの値が取れないときは描きません。根拠のない位置に描かないためです。
- Entities Graphicsは使いません。Omni 0.1はDOTSで描く物体の対数レンダリングを止めるためです。

### 性能の目安

この開発環境（Windows）で測った値で、合格の線ではありません。

| 項目 | 値 |
| --- | --- |
| 60 fpsで動かせたブロック | 約56,000個 |
| 30 fpsで動かせたブロック | 約77,000個 |
| 動かす計算 | 約31万個で0.7 ms（重いのは描画） |

### Webで動かす

Web（WebGPU）のPlayerは、`Omni.PcgWfc.Dots.Editor.PcgWfcPlayerBuilder.BuildWebGpu()`で作れます。ビルド対象がWebGLのEditorから呼びます。描画APIをWebGPUだけにし、圧縮と品質を設定してビルドし、終わったら元の設定に戻します。出力は`Build/PcgWfc/WebGPU`です。ブラウザーで動いて描かれることは確かめましたが、ブロックの動きと性能は未確認です。

### 制限と注意

- Radialの描画では、動くブロックは影を落とさず、受けもしません。
- Scene View、Picking、Motion Vectorsでの見え方は未確認です。
- 空きが無い所には書き戻せません（半径22 mで約6%）。
- 隣り合う面の境目に、1画素の隙間が出ることがあります。

---

## ProceduralTree

> 正式サポート外です。APIと挙動は変わることがあります。

### 概要

数値だけの資産から、幹・枝・葉・模様・揺れを、決まった乱数で作ります。針葉樹2種、広葉樹3種、草3種の既定の値があります。対数レンダリング用のshader（`Omni/ProceduralTree/Tree`）が付いていて、地球の森の近景に使っています。

### 動かし方

1. Projectウィンドウで`Create/Omni Experimental/Procedural Tree Preset/`から、トウヒ・カラマツ・ブナ・白樺・カエデのどれかを作ります（草は`Procedural Plant Preset/`）。
2. 資産を選ぶと、Inspectorに回して見られる見本が出ます。種（乱数の元）を変えると形が変わります。
3. 「シーンに置く」で置き、「ベイク」で、ボーン付きのMesh・画像・Material・Prefabを資産の隣の`<名前>_Baked/`に書き出します。もう一度ベイクすると、GUIDを保ったまま上書きします。

### 設定（`ProceduralTreeSpecies`）

| 項目 | 既定（トウヒ） | 意味 |
| --- | --- | --- |
| `form` | Conifer | 針葉樹か広葉樹か |
| `height` | 24 | 高さ（m） |
| `trunkBaseRadius` | 0.32 | 根元の幹の半径（m） |
| `branchesPerWhorl` | 5 | 1段の枝の数 |
| `shader` | — | Playerでも作れるよう、参照で持ちます |

### 自分で試すとき

```csharp
using Omni.ProceduralTree;

var species = ScriptableObject.CreateInstance<ProceduralTreeSpecies>();
species.shader = Shader.Find(ProceduralTreeModel.ShaderName);
ProceduralTreePresets.Apply(species, ProceduralTreePreset.Beech);
using var model = ProceduralTreeModel.Create(species, seed: 3);
```

GameObjectに`ProceduralTree`（`species`、`seed`）を付けると、編集中も含めて開くたびに作り直します。生成物はSceneに保存しません。

### 制限と注意

- shaderはOmni本体の`RadialInject.hlsl`を読みます。Omni本体が無いとコンパイルできません。
- 近くで見ると小枝の板が平たく見えます。1本で約4.5万頂点です。
- 草を並べる部品はありません。
- Web（WebGL、WebGPU）での動作は未確認です。

---

## Exploration

> 正式サポート外です。APIと挙動は変わることがあります。

### 概要

天体の一覧の検索、ページ分け、選択、履歴（戻る・進む）、移動の指示（全体を見る・近づく・降りる）を扱います。UnityにもSceneにも依存しない、ただのC#です（`noEngineReferences: true`）。SolarSystemデモの天体カタログが使っています。画像や実測の形が無い小天体には、決まった乱数で地表を作る`ProceduralRadialSurface`もあります。

### 自分で試すとき

カタログ（`IExplorationCatalog`）と、カメラを動かす役（`IExplorationNavigator`）を自分で用意して渡します。

```csharp
using Omni.Exploration;

var session = new ExplorationSession(myCatalog, myNavigator);
session.SetQuery("Ceres");
var first = session.Page.Items[0];
session.ActivateTarget(first.Id); // 全体を見る。同じ対象をもう一度押すと、降りる（または近づく）
```

選んだだけではカメラは動きません。`IExplorationNavigator`が無いときは、`NavigationNotice`に理由が入ります。

---

## DOTS Radial 研究デモ

> 正式サポート外の研究用のデモです。

### 概要

DOTS（Entities）で描いた物体を、対数レンダリングで描けるかを試す研究用のデモです。標準URPの3D shader 17種の対数版を、DOTSの描画データで並べて見せます。**Omni 0.1は、DOTSとEntities Graphicsで描く物体の対数レンダリングを止めます**（切り替えやPlayer Buildの前に止まります）。このデモは、その先の対応を探るためのものです。

### 動かし方

- `Assets/Omni/Experimental/Demos/Dots/DotsRadialResearchBase.unity`: 17種を並べ、追加するEntityの数（0、4,096、16,384、65,536）と、毎フレーム動かす割合（0、1、10、100%）を画面のボタンで替えます。
- `Assets/Omni/Experimental/Demos/Dots/DotsRadialRouteComparison.unity`: 同じ物を、GameObjectで描いた場合とDOTSで描いた場合で比べます。

Game Viewの操作:

| 操作 | 動き |
| --- | --- |
| 右ボタンを押し続ける | 視点を回す |
| W／A／S／D、Q／E | 前後左右、下降／上昇 |
| Shift | 速く動く |
| 展示物を左クリック | 説明を固定する |

### 制限と注意

- Sceneを作り直すメニューは開発者用で、配布物では出ません。
- 製品のPlayer Buildの検査は、対数レンダリングを使うCameraとSubSceneが同じビルドにあると止めます。
- 同じ対数shaderのDOTSでない版を同じEditorのセッションで使うと、DOTSの展示がマゼンタになります。Editorを起動し直すと戻ります。
- Player、Webでの動作は未確認です。
