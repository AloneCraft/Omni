---
id: guide.vfx-graph
status: draft
description: "VFX Graph の出力のうち対数レンダリングで描けるもの、対数用の写し、状態の見方、原点から遠い VFX の扱いと制限。"
---
# VFX Graph

Omni は、VFX Graph の Asset の写しを作り、その写しに対数(Radial)の処理を足して、VFX を対数レンダリングで描きます。元の `.vfx` は変えません。写しを作る作業と、写しへの差し替えは自動です。

対数レンダリングと RadialCamera の自動付与が有効なら、変換済みの VFX 出力だけのシーンでも、シーンを開くとき、Play、Player ビルドで対象カメラに RadialCamera が付きます。対数に変換できる標準マテリアルがシーン内に残っている場合は、その変換を先に済ませてください。

## Lit Quad の出力を追う

生成側のフックで Clip と World を切り替えてください。前者は粒子を画面に置くために、後者は光源までの距離を求めるために使います。

<iframe class="omni-interactive" src="../../Shared/Interactive/shader-conversion/index.html?shader=VFX%20URP%20Lit%20Quad" title="Lit Quad の出力を追う" loading="lazy" height="1100"></iframe>

[図を別のタブで開く](../../Shared/Interactive/shader-conversion/index.html?shader=VFX%20URP%20Lit%20Quad)

## 目的

VFX Graph の粒子や線や帯を、対数レンダリングのカメラ(`RadialCamera`)で、標準のカメラと同じ位置・形・明るさで描くことが目的です。標準の VFX Graph 出力で物理頂点を特定できる平面粒子や Mesh は、視点中心の透視投影で画素ごとに深度を求めて遮蔽の境界を補正します。Flipbook の色やテクスチャによる個別設定は不要です。Shader Graph ベースの出力、正投影、視点が写像中心から離れた表示では、既存の深度処理が使われます。

たとえば、文字と縁を別々の Quad で重ねると、背面の色が手前に出ることがあります。同じ粒子系で不透明な Unlit 出力を重ね、アルファクリップと深度書き込みを有効にした場合、Omni は対応する透視投影の描画でテクスチャの補間を補正します。フレーム間補間を使わない Flipbook の Quad 同士では、画素ごとに奥行きも計算します。描画順を変更する必要はありません。

## 使う場面

- 星の降着円盤や煙など、VFX Graph の効果を対数レンダリングの Scene に置くとき。
- 対数レンダリングへ切り替えたあとに、VFX が描かれない、または位置がずれるとき。
- 原点から非常に遠い場所(Logical Transform が安全域の外)に VFX を置くとき。

## 操作

通常は何もしません。次の流れで準備されます。

1. VFX Graph パッケージ(`com.unity.visualeffectgraph`)を入れます。Omni 本体の依存として入ります。
2. Omni Manager で「対数レンダリング」へ切り替えます。Scene が使う VFX の写しが、`Assets/Radial` の下に作られます。
3. Omni Manager の上部に出る VFX の状態が、準備のできた数と必要な数を示します。

元の VFX の編集は、いつもどおり元の `.vfx` で行います。保存すると、写しも作り直されます。写しは直接編集しないでください。

### Scene の参照に出ない VFX

| 読み込み方 | すること |
| --- | --- |
| Resources | Player のビルドでは何もしません。ビルドの前に写しが作られ、実行中に写しへ替わります。Editor の Play で見るには、先に写しを作ります |
| Addressables、AssetBundle | 写しを作り、その写し(`Assets/Radial` の下の `.vfx`)を自分で登録します。対数で描くときは写しを読み込みます。Prefab を読み込むときは、Prefab にラベル `OmniVfxCopy` を付け、`VisualEffect` に写しを指定します |

写しは、次の手順で作ります。

1. Omni Manager の「シェーダー」タブを開きます。
2. 「対数用の写しの無い VFX: N / M」を開き、パスを確かめます。
3. 「対数用の写しを N 件作る」を押します。一覧の VFX の写しがまとめて作られます。

写しに付けた AssetBundle の割り当てとラベルは、Omni が写しを作り直しても残ります(写しを削除した場合は消えます)。

Scene を AssetBundle にするときは、Scene ごとに調べます。対数を使う Scene は、使える写しの無い VFX があるとビルドを止めます。先に `OmniRadialBuildPreparation.Prepare(new[] { scenePath })` を呼んでください。対数を使わない Scene は、写しのある VFX だけを写しへ替えます。写しの無い VFX を理由に止めることはありません。

### Prefab に写しを自分で指定する

Prefab に対数用の写しを自分で指定するときは、先に Prefab へラベル `OmniVfxCopy` を付けてください。付けないと、保存の時に元の VFX へ戻ります。

### 実行中に Prefab から作る VFX

ビルドする Scene の部品が参照する Prefab と、Resources の Prefab から作った VFX は、作ったフレームの最後に対数用の写しへ替わります。Addressables・AssetBundle から読み込む Prefab の VFX は替わりません。上の「Prefab に写しを自分で指定する」の手順で、写しを指定してください。

替わる前に作った `VFXEventAttribute` は使えなくなり、送ると例外が出ます。属性を作る前、または作ったフレームでイベントを送る前に、`OmniVfxCopyTable.UseCopy(effect)` を呼んでください。

```csharp
VisualEffect effect = Instantiate(prefab).GetComponent<VisualEffect>();
Omni.OmniVfxCopyTable.UseCopy(effect);
VFXEventAttribute attribute = effect.CreateVFXEventAttribute();
effect.SendEvent("Hit", attribute);
```

使える写しが無いときは、`UseCopy` は何もせず `false` を返します。

## 対応している出力

ここで挙げる `Verification/Examples` は開発プロジェクト内の検証Sceneです。配布版で開ける例は、[Quick Startサンプル](../01_QuickStart/sample-scene.md)にあります。

次の出力を、検証用 Scene(`Assets/Developer/Verification/Core/Examples/Vfx_01` 〜 `Vfx_17`)で 1 つずつ確かめる作りにしています。各 Scene は、近い群と遠い群の粒子を、標準・対数・参照の見本と並べて比べます。

| 種類 | 出力(検証用 Scene) |
| --- | --- |
| Unlit | Quad(`Vfx_01`)、Triangle(`Vfx_02`)、Octagon(`Vfx_03`)、Mesh(`Vfx_04`)、Cube(`Vfx_05`)、Quad Strip(`Vfx_06`)、Line(`Vfx_07`)、Line Strip(`Vfx_08`)、Point(`Vfx_09`)、Soft Particle(`Vfx_10`) |
| Shader Graph | Quad(`Vfx_11`)、Strip(`Vfx_12`) |
| Static Mesh | Static Mesh(`Vfx_13`) |
| URP Lit | Quad(`Vfx_14`)、Mesh(`Vfx_15`)、Quad Strip(`Vfx_16`) |
| URP Decal | Decal(`Vfx_17`) |

- Line、Line Strip、Point は 1 画素の幅です。既定の視点では小さく見えます。
- 検証の記録には、Unity 6.6 の元の Module Scene では Cube(`Vfx_05`)の粒子が標準・対数とも確認できなかったとあります。標準と対数を並べた `Vfx_05_UnlitCube` では両方を確認した記録です。この記録は、このページを書いたときには再確認していません。
- Six-way と Sphere の出力は、VFX Graph 17.6 / URP 17.6 に出力の Context の型が無いため、検証の対象がありません。
- URP の 2D 用の VFX(Sprite 用の Graph)は対数へ変換しません。
- 古い形式の Decal の出力(`VFXDecalOutput`)と、Shader Graph の Scene Depth Difference ノードを使う出力には対応していません。写しを作らず、理由を Console に出します。
- HDRP 用の出力は、写しから外します。URP では描かれない出力です。

標準と対数の画像が一致するかを撮影して採点する仕組みが検証 Scene にあります。このページは、その採点の結果を載せていません。確かめた結果は、使う環境で検証用 Scene を開いて見てください([検証 Hub](verification-hub.md))。

## 写しの仕組み

- 写しは、元の `.vfx` の描画の出力ごとに、公開の機能である Custom HLSL ブロックを 1 つ足したものです。VFX Graph の非公開の機能は使いません。
- 足した処理は、対数レンダリングのカメラで描くときだけ効きます。`RadialCamera` の無いカメラでは、写しも元と同じ絵になります。
- Scene のファイルには、元の VFX への参照だけが保存されます。写しへの差し替えは、対数で編集している間の表示、Play、Player のビルドの中だけで行われます。
- 画面の奥行きを読む Shader Graph、中に入れた別の VFX(Subgraph)も、必要なら写しを作ります。
- 元の `.vfx`、使っている Shader Graph、Unity やパッケージの版が変わると、写しを作り直します。
- 写しを取り込んだ後に、シェーダーの誤り、描画のパスの数と名前、対数の処理の有無を検査します。
- VFX Graph が持つ、Asset ではない実行時の Material は、Omni Manager の Material 一覧に入りません。VFX の状態で確かめます。
- 知らない形の出力やノードがあるとき、または検査に落ちたときは、写しを使わずに止まり、理由を出します(Fail Closed)。Unity の更新で VFX Graph のひな型が変わったときも、ここで止まることがあります。

`Output Single Mesh` で Shader Graph を使う VFX は、写しの中のシェーダーの参照だけを、その Shader Graph の生成版へ向けます。`.shader` を使う場合も同じで、対数版がまだ無ければ、写しを作るときに一緒に作ります。作れないときは理由を出します。元の `.vfx`、Shader Graph、`.shader` は変わりません。

## 状態の読み方

| 状態 | 意味 |
| --- | --- |
| `Ready` | 必要な VFX の写しがすべてそろい、検査に通っている |
| `NeedsGeneration`、`Generating` | 写しが必要、または写しを作っている途中 |
| `Stale`、`Faulted` | 写しが古い、または作れない。対数のビルドに入る VFX(ビルドする全部の Scene と Resources が使うもの)なら、Player のビルドは止まる |

## 空間と照明

VFX の空間の約束は、Mesh の対数の Lit と同じです。

| 処理 | 使う位置 |
| --- | --- |
| ラスタライズ(clip、view、前のフレームの clip) | 写像後の、カメラ相対の位置(描画空間) |
| 照明・影・追加のライト・APV・反射 | 写像前の物理の位置(論理空間) |
| World 空間の距離のソート | 写像後の「対象 − 視点」の距離 |
| Scene の深度を使う処理(Soft Particle、Decal の出力) | 写像後の深度を物理の距離へ戻してから比べる |

- URP Lit の出力は、物理の位置で照らします。対数の処理が入っていない描画のパスが見つかったときは、その写しを使わず、理由を出します(Fail Closed)。
- Decal の出力は、体積の頂点を写像し、受ける面の位置の復元を逆の写像で物理の位置へ戻します。
- 頂点だけを写像する出力は、四角形の内側の深度が写像後の曲面に厳密には沿いません。そのため、Soft Particle の縁(受ける面との交線)で色が少しずれます。

照明の考え方は[ライティング](lighting.md)を見てください。

## 原点から遠い VFX

VFX と同じ GameObject の Logical Transform が安全域の外にあるとき、Omni はその VFX を、Mesh の精密な経路と同じ写像で描きます。

- VFX ごとに表の番号を割り当てます。最大は 32 個です。33 個目以降は、位置がずれて見えることがあるという警告が Console に出ます。
- Unity の Transform には、番号を表す印として、原点から 0.5 m 以内の点が入ります。回転は論理の姿勢のままです。
- 対象外になるもの: 対数でないカメラ・影・Decal の出力(描きません)、VFX の GameObject 自身に Logical Transform が無い場合(親だけにある場合を含む)、World 空間の重力など Unity の座標を使う計算、カメラの位置を向く向き。
- 代わりの Transform を読む、ほかの部品(音源など)は、位置が合いません。
- 印を原点の近くに置くので、安全域の中にいて原点から離れたカメラからは、原点が視野に入らないと描かれないことがあります。

検証用の Scene として `Assets/Developer/Verification/Core/Fixtures/Vfx/FarLogicalAccretionDisk.unity` があります(原点から 1e20 m の粒子の円盤。対数を切ると描かれません)。

## 設定項目

VFX Graph 側に Omni 専用の設定項目はありません。Omni Manager の操作は次のとおりです。

| 項目 | 意味 | 既定値 | 範囲 |
| --- | --- | --- | --- |
| 対数用の写しの無い VFX: N / M | プロジェクトの全 VFX(M)のうち、対数用の写しが無いもの(N)の数。使っていない VFX の分は、そのままで問題ありません | 自動で数える | 0 以上 |
| 対数用の写しを N 件作る | 一覧の VFX の写しをまとめて作る。Play 中は押せません | — | — |
| これらの写しをごみ箱へ移す… | 元の VFX が無くなった写しを、確認の後でごみ箱へ移す。そのような写しがあるときだけ出ます | — | — |

## 設定を変えたときの結果

- 元の VFX か、使っている Shader Graph か `.shader` を保存すると、写しが自動で作り直されます。
- 写しを直接書き換えると、Omni は上書きせずに止まり、元の VFX を直すよう知らせます。写しを削除すると、次に必要になったときに作り直されます。
- Addressables・AssetBundle・ラベル `OmniVfxCopy` の付いた Prefab だけで使う写しは、削除すると自動では作り直されません。Omni Manager の「対数用の写しを N 件作る」で作り直してください。写しに付けた AssetBundle の割り当てとラベルは消えるので、付け直します。
- 使う VFX の写しを作れないと、対数への切替と Player のビルドは、VFX の名前と理由を出して止まります。ビルドで調べるのは、`RadialCamera` の無い Scene も含む、ビルドする全部の Scene と Resources の VFX です。
- Editor の Play は、使える写しが無くても止まりません。その VFX の位置と奥行きは正しく描かれず、Console に警告が出ます。
- 元の VFX が無くなっても、写しは自動では消えません。元の VFX が戻ったとき、写しを参照している Scene と Prefab が直るようにするためです。要らないときは、Omni Manager のボタンでごみ箱へ移します。直接書き換えた写しと、開いている Scene が使う写しは対象外です。

## ほかの機能との関係

- 切替と Player のビルドの準備は [Omni Manager](omni-manager.md) と[ビルド](build.md)が扱います。
- Soft Particle や Scene の深度を読む効果は [Soft Particle](soft-particles.md) と [Depth Fade](depth-fade.md) を見てください。
- Particle System(旧来の粒子)は [パーティクル](particles.md) です。

## 注意

- Renderer の MaterialPropertyBlock は、VFX の出力のシェーダーに届きません。
- VFX の Renderer は、`Renderer.bounds` と `localBounds` の上書きを受け付けません。カリングは常に VFX 自身の Bounds で行われます。
- 対数で使う VFX は、元と写しの 2 回取り込まれます。最初の切替は長くなります。
- 対数で編集している間に Scene を保存すると、VFX の粒子が最初からやり直しになります。
- VFX Graph を編集している間、対数の表示は変わりません。保存すると写しに反映されます。
- 対数で描いているとき、コードで `VisualEffect.visualEffectAsset` を読むと、元ではなく写しが返ります。元の Asset と比べるコードは直してください。
- 対数で表示しているときに `VisualEffect` の「Edit」を押すと、元ではなく写しが開きます。編集するときは、Inspector の上に出る「元の VFX を開く」を押してください。Project ウィンドウで写しをダブルクリックしたときは、元の VFX が開きます。
- Prefab を文字の形式(Asset Serialization の Force Text)で保存していないと、保存した Prefab に混ざった写しを元の VFX へ戻す処理は働きません。
- Addressables と AssetBundle での動作は、未確認です。
- 数値(画像の一致の度合いなど)は、このページには載せていません。

## 関連

- [Omni Manager](omni-manager.md)
- [ライティング](lighting.md)
- [パーティクル](particles.md)
- [Decal](decals.md)
- [検証 Hub](verification-hub.md)
- [制限事項](limitations.md)
