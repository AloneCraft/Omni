---
id: developer.shader-graph
status: draft
description: "Shader Graph を Omni の対数描画へ変換するときの規則。Custom Function の入口、変換器が自動で差し替えるノード、差し替えられないノードと警告、深度の制限。"
---
# Shader Graph と連携する

新しい効果を作るなら、Shader Graph を第一選択にします。Omni の変換器は、Graph の構造(どのノードがどの値を使うか)に、機械的に写像を差し込むので、手書きのシェーダーより失敗が少ないためです。ただし、この勧めは文書の記述と失敗の種類からの判断で、変換の成功率を測って比べた記録はありません。

対数描画へ切り替えると、変換器が**写しの Graph**を作り、Material がそれを参照します。元の Graph は変わりません。写しは `Assets/Radial/User/`(Assets 由来)か `Assets/Radial/Packages/<パッケージ名>/`(Packages 由来)の下に作られます。

## 変換できる Graph

| Graph の種類 | 変換 | 限界 |
| --- | --- | --- |
| URP Lit、URP Unlit | できる | 頂点の位置を写像へ渡すノードが入る |
| URP Fullscreen | できる(専用の経路) | 頂点は変換しない。Scene Depth を物理の深度へ戻す |
| URP Decal | できる(専用の経路) | Projector の Pass は頂点を写像しない |
| 旧形式(Master Node)の Graph | できない | 理由と直し方を出して止まる。Shader Graph の画面で開いて保存し直してから変換する |
| Six-Way、Terrain Lit | できる | |
| Canvas・UI、2D の Sprite | できない | 理由つきで止まる |
| URP の SubTarget が無い Graph(HDRP、Built-in、VFX だけ) | できない | 理由つきで止まる |
| Sub Graph 単体 | 単体では変換しない | 親の Graph を変換するときに、親の中で使われる |

VFX Graph は、Shader Graph とは別の仕組みで扱います([VFX Graph](../02_UserGuide/vfx-graph.md))。

## Graph の書き方

- Target は **Universal** にし、Lit か Unlit で作る(画面全体は Fullscreen、投影は Decal)。
- Lit の Graph は **Emission ブロックを消さない**。消しても変換は止まりませんが、PBR 用の論理視線だけが注入されず、物理の視線のまま残ります。
- Fullscreen は **Base Color ブロックを消さない**。Depth Write を有効にしたときは、その Depth Write Mode(Eye / Linear01 / Raw)に対応する深度のブロックも消しません。消すと変換が止まります。
- Decal は、Graph Settings の Active Targets を **Universal 1 つ(Material = Decal)**にし、Affect BaseColor か Affect Emission のどちらかを有効にします。
- 頂点の変形は **Object 空間のまま**計算する。World へ出して Object へ戻す往復は、Unity の float の行列を通るので、巨大な座標で精度が壊れます。位置が要る計算は、`Position`(Object)を第一選択にします。
- Graph の精度は `Single` にする。

## 視線(View Direction)

URP が Graph へ渡す視線は、Radial では論理視線になりません(写像後のワールド位置から求めた方向になるためです)。そこで変換器は、**写しの Graph の中で**、次のように差し替えます。

| Graph の使い方 | 変換器の処置 |
| --- | --- |
| `View Direction` ノード(Object、View、World、Absolute World) | 論理視線の Custom Function に置き換える |
| 視線の入力が未接続の `Fresnel Effect`、`Reflection Probe`、`Sample Reflected Cubemap` | 論理視線をつなぐ |
| FullscreenとDecalの Graph | 差し替えも警告もしない。位置と視線は利用者が確認する |

次の使い方は**直せず、警告**になります。

- Tangent 空間の `View Direction`
- `View Vector`(長さがラスタの距離になる)
- `Parallax Mapping`、`Parallax Occlusion Mapping`
- Sub Graph の中の視線(入れ子を含む)。Sub Graph に Vector3 の入力を足し、親の `View Direction` をつなぎます。

警告は、変換のたびに Console に出て、Omni Manager の Shaders タブにも出ます。直した、または結果で問題ないと確かめた Graph は、Shaders タブで行を選び「確認済みにする」を押すと、警告が止まります。これは利用者の宣言で、検証ではありません。Graph を編集すると、記録は合わなくなり、警告が戻ります。記録は `OmniRadialGraphWarningAcknowledgements` の資産(既定は `Assets/Settings/Omni/`)に残り、Git で共有できます。

論理視線は、透視投影のカメラを前提にします(正射影では向きが一定になりません)。

## ノードが受け取る距離を試す

中央の画素で、8 m 以内だけ効果を出す設定です。面を境界より奥へ動かし、「ただ縮めた場合」と「Omni」を切り替えます。距離の単位を取り違えると効果が残る理由を確認してください。Fullscreen を選ぶと画面を覆う頂点と深度を読む処理の違いを、Decal を選ぶと Projector の箱の内外判定を試せます。

<iframe class="omni-interactive" src="../../Shared/Interactive/shader-conversion/index.html?shader=SceneDepth" title="ノードが受け取る距離を試す" loading="lazy" height="830"></iframe>

[Graph の実験を単独で開く](../../Shared/Interactive/shader-conversion/index.html?shader=SceneDepth)

## Scene Depth

H2 が有効なとき、深度テスト用のアタッチメントは論理奥行きを H2 で符号化して保持します。変換済みの Graph で Scene Depth を使うと、Omni が読み取り用の透視深度から物理的な奥行きを復元します。メートル単位の比較には **Eye** を選びます。**Raw** も Graph 用に符号化した値なので、H2 の復号を重ねないでください。

- Fullscreen では、Scene Depth ノードが無くても働きます。
- Lit / Unlit では、Graph が深度テクスチャを要求するとき(Scene Depth、Scene Depth Difference、深度を使う Sub Graph があるとき)だけ働きます。
- Custom Function の中の `SampleSceneDepth` は、Scene Depth 系のノードが無い Lit / Unlit では置き換えられません。Scene Depth ノードの出力を引数として Custom Function へ渡すのが確実です。
- 深度を、自分でコピーした Texture から読むと、物理の深度へ戻せず、標準と一致しません。
- 透視投影では、何も描かれていない画素や、深度テクスチャが供給されず遠端の代替値が返る場合の Scene Depth は、RadialCamera の論理の Far Clip として扱います。Eye は物理距離、Linear01 は論理の Far Clip を基準とする割合です。霧などの遠端を標準のカメラに合わせるには、RadialCamera の Far Clip を設定します。地形との交差部分で水面をフェードさせるような効果には、URP の深度テクスチャを有効にしてください。

### 画素ごとの深度(SV_Depth)

URP の Lit / Unlit の Graph には、画素ごとの深度を出すブロックがありません。変換器が深度を書く Pass（色、DepthOnly、DepthNormals、Scene の選択・Picking）に画素ごとの深度出力を追加します。値はメッシュの面と、その Pass で使う深度の符号化方式から決まります。

光線追跡で中身を描く効果(ブラックホール、体積の星雲)は、外側の殻のメッシュに描くので、殻の中の物体との前後が合わないことがあります。殻を、ほかの物体と重ならない大きさにするか、Fullscreen の Depth Write を使います。

## Custom Function

Custom Function(Type = File)は、重い処理に使います。入口は `Assets/Omni/Core/Runtime/Sharders/RadialWarpNode.hlsl` にあり、どの関数にも `_float` 版と `_half` 版があります。

| 関数 | 入力(空間) | 出力(空間) | 誰が置くか |
| --- | --- | --- | --- |
| `RadialKeepObjectPosition` | `PositionOS`: Object 空間(写像前)。ほか 10 個は宣言を維持するための引数 | Object 空間の位置をそのまま通す。実際の写像は頂点フックが行う | 変換器(Lit / Unlit) |
| `RadialGetLogicalViewDirection` | `PositionOS`: Object 空間(写像前) | 正規化した論理視線(表面からカメラへ向く) | 変換器(Emission を持つ Lit) |
| `RadialPreserveEmission` | 論理視線と元の Emission | Emission をそのまま通す。論理視線を fragment へ保存する | 変換器(Emission を持つ Lit) |
| `RadialPreserveDecalAlpha` | 元の Alpha | そのまま通す。Projector の深度の復元を有効にする | 変換器(Decal) |
| `RadialPreserveFullscreenColor` | 元の色 | そのまま通す。Scene Depth の物理への置き換えを有効にする | 変換器(Fullscreen) |
| `RadialFullscreenDepth` | 画面位置、物理の深度、Mode(0 = Eye、1 = Linear01、2 = Raw) | 使用中の深度形式で書き込むための値（H2 有効時は物理的な奥行きを H2 で符号化） | 変換器(Depth Write を有効にした Fullscreen) |

これらは、**変換器が写しの Graph へ自動で足します。自分で置く必要はありません。** 値をそのまま通す関数があるのは、Graph にこの include を保たせ、include の中の置き換え(頂点フック、深度の復元)を有効にするためです。一覧は [Custom Function(API リファレンス)](../APIReference/ShaderGraph/custom-functions.md)にあります。

### 自分の Custom Function を書くとき

- 位置・視線・法線・深度・時間は、**入力ノードから引数で渡す**。
- 関数名は `関数名_float` にする。
- 時間などをグローバルで渡すときは、Graph のプロパティとして宣言し、Scope を Global にする。
- HLSL の中で `GetWorldSpaceViewDir` などを直接読まない。include が置き換えるかどうかは、include の順に依存し、置き換え後の値も論理視線とは限りません。
- Fullscreen では、変換器が Custom Function（File）の HLSL を置き換えの後で読み込みます。`SampleSceneDepth` で得た値を `LinearEyeDepth(raw, _ZBufferParams)` に渡すと、カメラ前方の物理的な奥行きを得られます。

## 検査も警告もないノード

次のノードは、**静的な検査も警告もありません**。使うなら、必ず遠距離の実画面で確かめてください: `Position`(World、Absolute World、View)、`Camera`、`Object`、`Transform`、`Screen Position`、`Scene Color`、Custom Function の中身、`Fog`。

## 見本

`Assets/Developer/Verification/Core/Fixtures/Shaders/GraphSamples/` に、5 つの見本の Scene があります。

| Scene | 内容 |
| --- | --- |
| `BlackHole.unity` | ブラックホールの重力レンズ(Unlit) |
| `Nebula.unity` | 環状星雲(Unlit。殻の中を歩く体積) |
| `Star.unity` | 恒星の表面(Unlit) |
| `Planet.unity` | 月(Unlit。Custom Function と Sample Texture 2D) |
| `DepthMarch.unity` | 全画面の光線追跡で描いた球と輪が、メッシュと深度で交わる(Fullscreen、Depth Write) |

各 Scene は、変換前の Graph、Radial の恒等(写像を掛けない)、Radial の対数の 3 列を並べます。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| Custom Function の入口、深度、視線 | `Assets/Omni/Core/Runtime/Sharders/RadialWarpNode.hlsl` | `RadialKeepObjectPosition_float`、`RadialFullscreenDepth_float`、`OmniRadialGraphPhysicalSceneDepth` |
| Graph の変換の範囲、視線の警告 | `DevelopmentDocs/RadialGenerator.md` | 「Shader Graph の変換できる範囲」 |
| 契約の一覧 | `Assets/Omni/Core/Documentation/ShaderApi.md` | 「実在includeと入口」 |
| 見本と深度の制限 | `Assets/Omni/Core/Documentation/ShaderGraphSamples.md` | 「深度の制限」 |
| Graph の書き方 | `Assets/Omni/Core/Documentation/CustomShaderGuide.md` | 「Shader Graphの書き方」 |

## 関連

- [独自のシェーダーを対応させる](custom-shaders.md)
- [HLSL の関数を使う](hlsl-functions.md)
- [シェーダーの変換・注入の仕組みを使う](shader-injection.md)
- [Shader Graph と独自のシェーダー(ユーザーガイド)](../02_UserGuide/shader-graph.md)
- [Custom Function(API リファレンス)](../APIReference/ShaderGraph/custom-functions.md)
