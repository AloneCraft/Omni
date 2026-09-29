# Omni Shader Variant Policy

描画機能を足すときに、Shader variant を掛け算で増やさないための原則と、その自動検査です。目的は今の数を減らすことではなく、新しい機能を **runtime parameter／compile-time variant（keyword）／別 Shader・別 Pass** のどれで作るかを決められるようにすることです。

- 根拠のうち **Fact** はコードと実測で確かめたもの、**Hypothesis** は未計測のものです。エンジン側の一般仕様（`dynamic_branch` の扱いなど）は、URP 17.6 の実ソースと筆者の知識に基づく仮説として書き、実装で使う前に Unity 6000.6 の公式文書で確かめます。
- 前提: Unity 6000.6.0f1、URP 17.6.0。対応する URP Renderer は Forward と Forward+ で、Deferred／Deferred+ は Fail Closed です（`OmniUniversalInvariants.md`）。

## 現状（Fact）

| 項目 | 内容 |
|---|---|
| Radial の切替 | keyword ではない。`_RadialGlobal_UseRadialTransform`（Material／DOTS instance の値）と `_OmniRadialCamera_State.x`（camera packet）による runtime 分岐（`Assets/Omni/Runtime/Sharders/RadialInject.hlsl`） |
| 診断表示 | `_OmniRadialDiagnosticMask`（int uniform）。keyword を使わない |
| Omni 独自の keyword | 名前に `OMNI`／`RADIAL` を含む keyword は 0（`report-shader-keywords`）。`OMNI_BRG_SIDECAR` などは生成時の `#define` で、variant を作らない |
| URP fork | 目録（`OmniShaderCatalog`）の 22組すべてで、Pass・stage ごとの keyword 集合が URP 原本と完全に同じ（`UsePass` で借りた Pass は借り先で数える）。fork は `ScenePickingPass`／`SceneSelectionPass` を足す（加算。台帳に登録） |
| fork の `#pragma target` | fork は多くの Pass で target を 2.0／3.0 から 4.5 に上げる。理由は Depth Priming の欠け（`RenderingLayers.hlsl` が fragment だけ 4.5 に上げるので、低い target が残ると Forward と DepthNormals で深度がずれる。`OmniShaderPatcher`）。Spatial Mapping Occlusion は、`SV_Depth` のために物体空間の位置を `TEXCOORD13` で渡すので 3.5（`HlslSpatialMappingFamilyRewrite`）。どちらも台帳に理由を登録。Lit の fork は target を上げても strip 後の数が原本と同じ（7,360）で、target の引き上げだけで数は増えていない |
| Terrain の variant 数 | Radial の TerrainLit の ForwardLit は、原本の 2倍（vp 768 対 384、fp 8,192 対 3,584。8,192 は既存の段ごとの上限に等しい）。原因は `shader_feature_local _TERRAIN_INSTANCED_PERPIXEL_NORMAL`：fork は、この keyword が ON の Material（`drawInstanced` の Terrain が使う、Unity 既定の Terrain Material の管理された写し `Assets/Radial/ManagedBuiltInMaterials/BuiltIn_*.mat`）と OFF の Material の両方から使われる。原本はパイプラインの既定として残るだけで、Material からは使われないので OFF だけ。この keyword を除くと、fork の生き残り 768 は原本の 384 とまったく同じ組合せ（`probe-shader-variants:terrain` で確認）。宣言の差ではなく、Material の使われ方の差 |
| 手書き Shader | Omni が自分で書いた keyword の軸（URP の keyword だけの行を除く）は、どの Shader でも最大 2（`RadialGlobalLit`、`LunarSurfaceLit`、`ProceduralSurface` など） |
| URP 17.6 の `dynamic_branch` | `Fog.hlsl`、`UberPost`、`FinalPost`、`BlitHDROverlay`、`HDRDebugView` の5ファイルだけ。Lit 系の Lighting keyword は `multi_compile` のまま |
| 品質レベル（プリセット） | Mobile Low、Mobile High、PC Low、PC High の4つ。Windows のビルドは PC Low と PC High だけ（Mobile は Standalone を除外）。WebGL／WebGPU は4つすべてが入り、URP はその和で variant を残す（EarthToMoon2 と SolarSystem のビルダーは、ビルドの間だけ Mobile High の1つに絞る）。品質レベルでない URP 資産に `Assets/Omni/Verification/Generated/Lighting/PC_High_APV.asset`（APV 有効、照明の検証 Scene 2つが参照）があり、URP が残す variant を決めるときには数えられない。この Scene を Player に入れると APV の variant が外れている可能性がある（未確認） |
| 回帰 Player のビルドの実測（2026-09-29） | 間引きなし（推定）: variant 約111,000、Shader の圧縮後 約214 MB。間引きあり: variant 52,635、Shaders 85.0 MB（約28分）。さらに Terrain の Add Pass（層が4以下）を外すと variant 39,707、Shaders 59.2 MB（Shader のローカルキャッシュが効いて約6分）。2026-09-30 に残す Shader を Radial 対象と Scene が実際に使うものに絞った後は variant 25,149（コンパイル 24,524＋ローカルキャッシュ 625。census の数と一致）、Shaders 47.1 MB（137個）。このときは Radial Terrain 系がキャッシュに当たらず、Build player 2,708 秒（資産の書き出し 2,284 秒）。Smoke 20件は直前の結果と数値まで一致。残る大半は Radial の Terrain 系（約18,000）で、Scene が実際に使う |
| 開発用ビルドの総数 | 開発用ビルドの間引き（`OmniBuildShaderScope`）を止めて回帰 Player をビルドすると、累計が既存の上限 100,000 を超えて失敗する（2026-09-29 の実測。間引きありでは 52,635） |
| 実測例 | TMP_SDF-URP Lit の ForwardLit（Windows、URP 資産 PC_Low＋PC_High）: vp 384 = 8×3×2^4、fp 3,072 = 32×3×2^5。32 は相関するライティング群（影・追加ライト・Forward+ のクラスタなど）の実在する組合せ、3 はインスタンシング（なし／`INSTANCING_ON`／`DOTS_INSTANCING_ON`） |

Omni は既に「Radial を runtime で切り替え、構造が違う経路は別 Shader に分ける」設計です。この文書は、その暗黙の設計を明文化し、破られたら検出できるようにするものです。

## 増え方の構造

1つの Pass・stage の variant 数は、keyword 宣言の行 i の選択肢数 k_i の積です。

```
V(pass, stage) = Π k_i        Shader 全体 = Σ_pass Σ_stage V
```

- 行を足すと **掛け算**、Pass や Shader を足すと **足し算**。これが設計の基本のレバーです。
- `_vertex`／`_fragment` の接尾辞は、stage をまたぐ掛け算を切ります（TMP の実測で vp 384 対 fp 3,072）。
- `shader_feature` は Material が使う組合せだけが残ります。実行時に keyword を切り替えると、その variant が Player に無いことがあります。`multi_compile` は全組合せが候補です。
- Omni に固有の増え方は2つです。
  - Shader の本数: URP の1本につき、原本・Radial fork・BRG sidecar で最大3本。足し算なので係数3で頭打ち。
  - URP 側の軸の追加: URP の更新で Lit に keyword が増えると、fork も同じだけ増えます。Omni が制御できるのは URP 資産の設定（prefiltering）だけです。
- keyword の集合が同じでも、`#pragma target` などで数が変わる例があります（Terrain）。宣言の比較と、実測の両方を見ます。

## compile-time と runtime の判断

次の順に決めます。

1. **Shader のインターフェースが変わるか**（頂点入力、interpolator、sampler の数、MRT、`SV_Depth` の有無、Pass 構成）。変わるなら keyword か別 Shader。
2. **条件の粒度**: draw 単位で一定なら runtime で良い。画素ごとに変わり、分岐先が重いなら keyword。
3. **分岐先の重さ**: texture sample や loop を含む分岐は `UNITY_BRANCH` で実分岐にする。数命令なら `lerp`／`step` で平坦化する。
4. **切替の頻度**: Camera や View 単位で実行中に切り替わるものを keyword にすると、SRP Batcher の batch が割れ、事前の warmup も要る。
5. **誰のものか**: URP の keyword は URP に従う。

| 機能 | 方式 | 理由 |
|---|---|---|
| Radial の有無、曲線・中心・尺度・ViewRow | runtime | Camera・object ごとに変わる。draw 内では一定（現行） |
| Logical／通常の object、Rigid Anchor、ラベルの表示 | runtime | instance data（現行） |
| 診断表示 | runtime | int uniform（現行） |
| BRG（DOTS instancing） | 別 Shader | cbuffer の配置と instance の取り方が構造的に違う。`DOTS_INSTANCING_ON` は Unity の必須 keyword |
| Forward／Forward+ | URP の keyword | `_CLUSTER_LIGHT_LOOP`。Omni は足さない。両方に対応する（2026-09-29 の判断） |
| Deferred | 対象外 | Fail Closed |
| Main Light の影、Lightmap | URP の keyword | sampler や interpolator の構成が変わる |
| Normal Map、Emission など | `shader_feature_local` | sampler と interpolator が増える。Material で決まる |
| `SV_Depth` の出力 | 別 Shader（fork） | early-Z を失う。通常の Shader に混ぜない |
| 品質（sample 数など） | 原則 runtime | loop の上限を uniform で。上限が大きく変わるときだけ enum |
| 色・係数・閾値 | property | 常に property |

**runtime 分岐のコスト（Hypothesis、未計測）**: draw 内で一定の条件は、desktop GPU では warp 内の全画素が同じ側を通るので divergence は起きない。残るのは Shader のサイズと、両側の一時変数による register の圧迫。mobile や WebGPU では両側を実行する平坦化になることがあるので、縮退先（EarthToMoon2 の WebGPU）で測ってから決める。

## Radial の描画

現行の「fork（構造の差）＋ fork 内の runtime 分岐（有無）」を維持します。

- **vertex stage**: 写像はここで完結させる。頂点数は画素数より少なく、条件は draw 内で一定。
- **fragment stage**: `SV_Depth` の解決と物理位置の復元だけ。Lighting 本体に Radial の分岐を持ち込まない（Physical Lighting Data を入力として渡す現行の契約）。
- **ShadowCaster／Meta**: Radial 投影を行わない（現行）。分岐も置かない。
- keyword（`multi_compile _ OMNI_RADIAL` のような）にしない理由: Camera 単位で切り替わるので global keyword になり、Scene View と Game View が同じ frame で別の状態を要求する。batch も割れる。

## Shader Graph

| 手段 | 増え方 | 使い方 |
|---|---|---|
| Boolean Keyword（multi_compile） | ×2 | 原則使わない |
| Boolean Keyword（shader_feature） | 使う分だけ | sampler や interpolator が増える機能だけ |
| Enum Keyword | ×k | 排他的な状態。Boolean を束ねるより常に優先 |
| Material property＋Branch node | ×1 | 既定。Branch は両側を評価する点に注意 |
| Custom Function | ×1 | Radial 処理の注入点。中で `#pragma` を書かない |
| Sub Graph | 中の keyword が親に伝わる | Sub Graph に keyword を置かない |

Graph 1本あたり、Omni 由来の keyword は 0、作者由来は初期値で 2行まで。scope は必ず Local。Radial 対応は Graph に node を足さず、変換器の注入で行う（現行）。

## URP との境界

- fork は原本の keyword 宣言を1行も変えません。fork 後の keyword 集合は原本と同じで、Omni の寄与は Shader と Pass の本数（足し算）だけです。
- Omni が制御できるのは、URP 資産の prefiltering、Strip の設定（`OmniShaderBuildPolicy` が Strip Unused Variants を必須にしている）、ビルドに入る Renderer の種類（`OmniForwardRenderingPathValidator`）の3つだけです。
- URP の原本の Shader は書き換えません。利用者のプロジェクトでは利用者の設定が優先します。

## Strip の位置づけ

```
① 設計（軸を作らない）       … 唯一、列挙のコストも消える
② URP の設定・prefiltering   … 軸を固定する
③ shader_feature              … Material が使わない組合せを除く
④ URP の stripper             … 設定から到達しない組合せを除く
⑤ Omni の IPreprocessShaders  … 製品ビルドでは数えるだけ。削るのは開発用ビルド（OmniBuildShaderScope）だけ
```

「Strip で消せるから作ってよい」にはしません。列挙は Strip の前に行われる、Editor の Play と Scene View は Strip を通らない、Strip の漏れは実行時のマゼンタか別 variant への fallback になる（根拠のない結果を出さない契約に反する）、Strip の規則は Unity の更新で黙って古くなる、の4つが理由です。

## 規則

- **R01** Omni 由来の keyword は既定で禁止。足すときは台帳に登録し、レビューを受ける。
- **R02** Camera・View・object 単位で変わる状態は uniform／instance data で渡す。global keyword にしない。
- **R03** 数値・色・閾値・mask は property にする。
- **R04** keyword にしてよいのは、Shader のインターフェース（入力、interpolator、sampler、出力、Pass）が変わるときだけ。
- **R05** 排他的な状態は1行の enum にする。n 本の Boolean（2^n）ではなく、実在する組合せ m 通りの enum。
- **R06** 片方の stage でしか使わない keyword には `_vertex`／`_fragment` を付ける。
- **R07** Material で決まるものは `shader_feature_local`。実行時に切り替えるなら、理由を台帳に書く。
- **R08** 構造が違う経路は別 Shader・別 Pass にする（足し算）。
- **R09** URP fork の keyword 集合は、Pass・stage ごとに原本と一致させる。比べるのは本文の行ではなく、コンパイラが見た集合（`ShaderUtil.GetPassKeywords`）。原本に無い Pass（`ScenePickingPass` など）と、置き換えた Pass は台帳に登録する。
- **R10** fragment の runtime 分岐は、条件が draw 内で一定で、分岐先に sample か loop があるときに `UNITY_BRANCH`。それ以外は平坦化する。
- **R11** 自前の include に `#pragma multi_compile` を置かない。例外は、URP の `#include_with_pragmas` の include を同じ宣言で置き換えるとき（`RadialObjectMotionVectors.hlsl` が URP の `ObjectMotionVectors.hlsl` と同じ `multi_compile_instancing` を持つ）。
- **R12** keyword を足す変更には、前後の variant 数の実測を添える。
- **R13** 製品のビルドでは、Omni が URP や利用者の Shader を削らない。
- **R14** 診断・検証用の切替は uniform で行う（`_OmniRadialDiagnosticMask` の方式）。
- **R15** fork が原本より `#pragma target` を上げるときは、台帳に理由を書き、前後の Full variant space を添える（target で数が変わりうる。Terrain の例）。

## Budget（初期値、2026-09-29）

ビルドを止める上限は、既存の段ごと 8,192・累計 100,000（`OmniShaderBuildGuard`）のままです。次の値は、報告と見直しのための目安です。運用しながら見直します。

| 指標 | Green | Review | Fail |
|---|---|---|---|
| Omni 由来の keyword 行（Shader ごと） | 0 | 1〜2 | 3以上 |
| fork の keyword 集合（Pass・stage ごと） | 原本と一致 | — | 台帳にない差 |
| 手書き Shader の、Omni が書いた軸だけの宣言上の積（プログラムごと） | 256 未満 | 256〜4,096 | 4,096 超 |
| strip 後の実数（stage ごと） | 1,024 未満 | 1,024〜8,192 | 8,192 超（既存） |
| 基準値からの増加（同じビルド構成） | +10% 以内 | +10〜50% | +50% 超 |

- 貼られた案にあった「fork／原本の strip 後の比 1.0」は採りません。URP の原本は Scene の Material から使われず、パイプラインの既定として残ることがあり、`shader_feature` の畳まれ方が違うので、宣言が同じでも比が 1.0 になりません。代わりに keyword 集合の一致（R09）を見ます。
- runtime 分岐のコストは数ではなく GPU 時間で測るので、Budget ではなく性能回帰で扱います。

## 自動検査

| 段 | 内容 | 入口 |
|---|---|---|
| 報告 | 目録の各組の keyword 集合の差、fork だけの Pass、手書き Shader の Budget、`OMNI`／`RADIAL` を含む keyword | `report-shader-keywords`（`TestResults/ShaderKeywords/keyword-report.txt`）。実装は `Assets/Development/Tools/Editor/ShaderManufacturing/OmniShaderKeywordInventory.cs` |
| 台帳 | 許す差と理由（足した Pass、置き換えた Pass、上げた target、Omni 由来の keyword）。台帳の項目を1つ消すとテストが失敗し、戻すと通ることを確認済み | `ProjectSettings/Omni/ShaderKeywordLedger.json` |
| テスト | R09（keyword 集合の一致と Pass の差）、R15（target の引き上げ）、R01（Omni 由来の keyword）。台帳にない差で失敗する | `OmniShaderKeywordInventoryTests`（`run-editmode-tests`） |
| 実測 | ビルドで生き残った keyword の組合せ。対象を記録したらビルドを打ち切る | `probe-shader-variants`、`probe-shader-variants:terrain`（`TestResults/ShaderVariants/*.json`） |
| 実測（census） | 開発用ビルドで実際にコンパイルへ回る Shader・Pass・stage ごとの数と、残した理由。間引きを有効にしたまま数え、全部外してコンパイルさせずにビルドを最後まで進める（数分）。ビルドの工程別時間も記録する | `probe-shader-variants:census:<regression｜earthtomoon2[-baseline]｜solarsystem[-baseline]>`（`TestResults/ShaderCensus/<対象>/`）、直前のビルドの工程別時間は `report-last-build-steps` |
| ビルド時 | 段ごと・累計の上限 | `OmniShaderBuildGuard` |

## 削減の候補（製品の判断が要るもの）

strip 後に実際に残っている軸だけを挙げます（`TestResults/ShaderVariants/*.json` の実測）。どれも見た目か検証の範囲が変わるので、変える前に相談します。

| 軸 | 増え方 | 何のためか | 外すと失うもの |
|---|---|---|---|
| `_DBUFFER_MRT3` | ForwardLit の fp ×2 | DBuffer 方式の Decal（Forward／Forward+ でも使う）。PC_High の Renderer が DBuffer、PC_High_ScreenRenderer が Automatic（デスクトップでは DBuffer）。MRT1／MRT2 は surfaceData が Albedo・Normal・MAOS なので設定の段で外れている | Decal を照明の前に混ぜる表現と、Omni の DBuffer Decal の経路・検証（`run-decal-verification-tests`、`DBufferProjector` Pass）。Screen Space 方式にすると不要 |
| `LIGHTMAP_ON`＋`DIRLIGHTMAP_COMBINED` | ×2（常に一緒に ON） | ベイクした lightmap。Graphics Settings の Lightmap Stripping（Custom）の Keep | ベイク照明（照明の検証が使う） |
| `SHADOWS_SHADOWMASK`、`LIGHTMAP_SHADOW_MIXING` | 各 ×2 | Mixed Lighting の Shadowmask | Shadowmask の混合照明 |

既にコストが 0 のもの（消す作業は不要。fork の宣言は原本のまま R09 を守る）:

- `META_QUEST_*`: URP の宣言が `#if defined(UNITY_PLATFORM_META_QUEST)` の中にあり、Quest 向けのビルドでしか存在しない。
- `USE_LEGACY_LIGHTMAPS`、`DYNAMICLIGHTMAP_ON`: 生き残りに 0件。`DYNAMICLIGHTMAP_ON` は Realtime GI（Enlighten）の動的 lightmap 用で、Lightmap Stripping の Keep に Dynamic が無いので外れる。
- `PROBE_VOLUMES_L1`／`L2`（APV）と `_SCREEN_SPACE_IRRADIANCE`（Surface Cache GI）: PC の URP 資産が APV でなく（`m_LightProbeSystem: 0`）、Surface Cache も無効なので出てこない。**有効にすると、APV は 3択、Surface Cache は 2択の軸が Lit 系すべてに入る**。設定を変える前に `probe-shader-variants` で前後の数を測る。

## 開発用ビルドの間引きの実測（census、2026-09-30）

開発用ビルドの間引き（`OmniBuildShaderScope`）で残す Shader を「Radial 対象と、Scene が実際に使うもの」に絞った（規則は `Docs/Verification.md` の「開発用Playerビルドのshader間引き」）。コンパイルへ回る variant の数（Windows、`probe-shader-variants:census`）:

| ビルド | 変更前（Radial／非Radial） | 変更後（Radial／非Radial） | 減った主なもの |
|---|---|---|---|
| 回帰 Player | 39,707（23,743／15,964） | 25,149（22,525／2,624） | Scene 側で Radial に上書き済みの prefab の元の URP Terrain（7,982）、Terrain 細部・草（4,218）、Editor 専用設定の SpeedTree7（1,140）、目録の対応で残した Radial の SpeedTree7／Unlit（1,218） |
| EarthToMoon2 | 48,156（30,684／17,472） | 30,632（29,674／958） | 手書きで残していた URP Lit（5,440）、理由の無い `Hidden/`（Terrain の無い Scene の URP Terrain と細部・草など 10,138）、SpeedTree7（1,864） |
| SolarSystem | 46,266（28,806／17,460） | 28,742（27,796／946） | EarthToMoon2 と同じ |

- Scene とパイプラインが使う Shader（Radial の Lit・Terrain・生成 BRG、ポストプロセスなど）の数は、3つとも1件も変わっていない。Radial で減ったのは、Scene が使わない SpeedTree7／Unlit だけ。
- closure の「残す理由」の数と、実際にコンパイルされる数は一致しない。Unity がコンパイルへ回すのは Player に入る資産から辿れる Shader だけで、closure の Keep は追加しない。ただし目録（`Assets/Omni/Radial/Resources/OmniShaderCatalog.asset`）が Resources にあるので、目録の Shader は closure が残せば必ずコンパイルされる。

## 未解決・次の段階

- **Terrain の 2倍**: 原因は確定（上の表。`_TERRAIN_INSTANCED_PERPIXEL_NORMAL` の Material の使われ方）。宣言の差ではないので R09 には反しない。減らすなら、ビルドに入る Terrain の Material の keyword をそろえることになる（Unity が `drawInstanced` に合わせて付ける keyword なので、見た目と性能の確認が要る）。直すかどうかは次に決める（2026-09-29 の判断: 今回は検査と文書だけ）。
- デモ（EarthToMoon2、SolarSystem）の Player ビルドは、ビルドの間だけ URP 資産の Forward の Renderer を Forward+ にする（2026-09-29 の判断。`OmniForwardPlusOnlyBuildScope`）。デモのカメラは Forward+ の Renderer（番号 0）しか使わないが、同じ URP 資産に Cockpit と回帰用の Forward の Renderer が並ぶので、URP は Lit 系の Forward 用の組合せを残していた（TMP の実測では fp 3,072 のうち Forward+ 用は 768）。ビルドする Scene のカメラが Forward の Renderer を使うときは、見た目が変わるので切り替えずに止める。製品と回帰 Player は Forward と Forward+ の両方を対象にするので使わない。census の実測（2026-09-30）では、EarthToMoon2 でコンパイルへ回る数はスコープの有無で同じで、strip 前の組合せの用意（Shader の処理時間 156 秒→133 秒）だけが減る（`Docs/CurrentWork.md` の SHADER-DEMO-001）。
- **一度もコンパイルされない Shader の用意**: 目録（Resources）と TextMeshPro の Resources から Player に入る Shader は、開発用ビルドの間引きで最後に全部外しても、strip 前の組合せの用意とstripに時間がかかる（回帰 Player で Shader の処理時間 179 秒のうち 142 秒。`Docs/CurrentWork.md` の SHADER-PREP-001）。strip では縮まない。
- 次の段階: Probe の対象の一般化と基準 JSON の保存、`OmniShaderBuildGuard` への基準比の追加、手書き Shader（`RadialGlobalLit`、`EarthSurfaceLit`、`LunarSurfaceLit`、`ProceduralSurface`）の点検、uniform 分岐の GPU 時間（D3D12 と WebGPU）の計測。
