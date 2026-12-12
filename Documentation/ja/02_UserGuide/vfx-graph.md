---
id: guide.vfx-graph
status: draft
description: "VFX Graph の出力のうち対数レンダリングで描けるもの、取り込みのたびに行われるパッチ、状態の見方、原点から遠い VFX の扱いと制限。"
---
# VFX Graph

Omni は、VFX Graph の表示用シェーダーに対数(Radial)の処理を足して、VFX を対数レンダリングで描きます。足す作業は VFX の取り込みのたびに自動で行われます。操作は要りません。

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
2. Omni Manager で「対数レンダリング」へ切り替えます。Scene が使う VFX のうち、パッチの無いものが自動で取り込み直されます。
3. Omni Manager の上部に出る VFX の状態が、準備のできた数と必要な数を示します。

Resources・Addressables・コードからだけ読み込む VFX は、自動では取り込み直されません。次の手順で取り込み直します。

1. Omni Manager の Shaders タブを開きます。
2. 「パッチの無い VFX: N 件(全 M 件)」の欄で、パッチの無い VFX を確かめます。
3. 表示されたパスをもとに、Project ウィンドウで対象の `.vfx` を右クリックして「Reimport」を実行します。Prefab が使う VFX は、Prefab が参照する `.vfx` を選びます。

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

標準と対数の画像が一致するかを撮影して採点する仕組みが検証 Scene にあります。このページは、その採点の結果を載せていません。確かめた結果は、使う環境で検証用 Scene を開いて見てください([検証 Hub](verification-hub.md))。

## 取り込み時に行われる処理

- 取り込みのたびに、Omni が各 VFX の表示用シェーダーへ対数のパッチを当てます(VFX の取り込みのフック)。
- パッチは、対数レンダリングのカメラで描くときだけ効きます。`RadialCamera` の無いカメラの描画は変わりません。
- Omni を入れる前から取り込まれていた VFX には、パッチがありません。使っているものは、Scene を開く・保存するなどの待機中と、対数への切替で取り込み直されます。
- Omni のシェーダーの注入が変わったときも、VFX は取り込み直されます。
- VFX Graph が持つ、Asset ではない実行時の Material は、Omni Manager の Material 一覧に入りません。VFX の状態で確かめます。
- VFX Graph 17.6 の内部の呼び出しをパッチの足がかりにしています。その呼び出しが見つからない版では、パッチを当てずに止まります(Fail Closed)。

`Output Single Mesh` で Shader Graph を使う VFX は、対象を参照するシーンを開いて Omni Manager で切り替えます。対数ではその Shader Graph の生成版を読み込み、標準に戻すと元の Shader Graph を読み込みます。`.vfx` のファイルと GUID は切り替えの前後で同じです。

## 状態の読み方

| 状態 | 意味 |
| --- | --- |
| `Ready` | 必要な VFX の描画シェーダーすべてにパッチが当たっている |
| `NeedsGeneration`、`Generating` | パッチが必要、またはパッチを当てている途中 |
| `Stale`、`Faulted` | パッチが古い、または当てられない。`RadialCamera` を含む Scene の Player のビルドは止まる |

## 空間と照明

VFX の空間の約束は、Mesh の対数の Lit と同じです。

| 処理 | 使う位置 |
| --- | --- |
| ラスタライズ(clip、view、前のフレームの clip) | 写像後の、カメラ相対の位置(描画空間) |
| 照明・影・追加のライト・APV・反射 | 写像前の物理の位置(論理空間) |
| World 空間の距離のソート | 写像後の「対象 − 視点」の距離 |
| Scene の深度を使う処理(Soft Particle、Decal の出力) | 写像後の深度を物理の距離へ戻してから比べる |

- URP Lit の出力は、物理の位置で照らします。物理の照明のデータを渡す印が無い Pass には、パッチを当てず、対応外として理由を出します。物理の照明のデータが無いまま照らすことはしません(Fail Closed)。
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
| パッチの無い VFX: N 件(全 M 件) | プロジェクトの全 VFX のうち、パッチの無いものの数 | 自動で数える | 0 以上 |

## 設定を変えたときの結果

- VFX を編集して取り込み直すたびに、パッチは自動で当て直されます。
- 取り込み直してもパッチが付かない VFX(対応していない出力を使うなど)は、同じ内容の間は待機中に再び試されません。切替と Player のビルドは止まります。理由は Console の `[Omni VFX]` に出ます。

## ほかの機能との関係

- 切替と Player のビルドの準備は [Omni Manager](omni-manager.md) と[ビルド](build.md)が扱います。
- Soft Particle や Scene の深度を読む効果は [Soft Particle](soft-particles.md) と [Depth Fade](depth-fade.md) を見てください。
- Particle System(旧来の粒子)は [パーティクル](particles.md) です。

## 注意

- Renderer の MaterialPropertyBlock は、VFX の出力のシェーダーに届きません。
- VFX の Renderer は、`Renderer.bounds` と `localBounds` の上書きを受け付けません。カリングは常に VFX 自身の Bounds で行われます。
- Resources・Addressables・コードからだけ読み込む VFX は、自動ではパッチが当たらず、写像なしで描かれます。切替も止まりません。上の手順で取り込み直してください。
- 数値(画像の一致の度合いなど)は、このページには載せていません。

## 関連

- [Omni Manager](omni-manager.md)
- [ライティング](lighting.md)
- [パーティクル](particles.md)
- [Decal](decals.md)
- [検証 Hub](verification-hub.md)
- [制限事項](limitations.md)
