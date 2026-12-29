---
id: guide.shader-graph
status: draft
description: "Shader Graph で作った Material を対数レンダリングで使う流れ。変換できる Graph の種類、見本の Scene、深度の制限、視線の警告の意味と「確認済み」。"
---
# Shader Graph

Omni は、Shader Graph(URP の Lit、Unlit、Fullscreen、Decal)を、お使いの環境で、対数レンダリング用の写しへ変換します。自分の効果を作るときは、手書きの `.shader` より、Shader Graph から始めることを勧めます。変換が、Graph の構造(どのノードがどの値を使うか)を使って、機械的に作れるためです。

## Graph の視線を見比べる

観察する目を横にずらし、物理の視線と写像後の2点を引いた方向を比べます。視線で反射や縁の色を決める Graph を調べる入口です。

<iframe class="omni-interactive" src="../../Shared/Interactive/shader-conversion/index.html?shader=SpeedTree9_URP" title="Graph の視線を見比べる" loading="lazy" height="1100"></iframe>

[図を別のタブで開く](../../Shared/Interactive/shader-conversion/index.html?shader=SpeedTree9_URP)

## 目的

Shader Graph で作った Material を、対数レンダリングで、遠い距離でも正しく描かれるようにします。変換できる Graph の種類と、変換で足されない物(深度の指定)を、先に知っておくための説明です。

## 使う場面

- 惑星、恒星、ブラックホールのような効果を、自分で作るとき。
- URP 同梱の Shader Graph の Material を、対数で使うとき。
- 視線の警告が出たとき。

## 操作

1. **Graph を作る。** Target を `Universal` にして、Lit か Unlit で作ります。画面全体の効果は Fullscreen、投影は Decal です。
2. **Material を作る。** その Graph を使う Material を作り、物へ割り当てます。
3. **対数へ切り替える。** Omni Manager で、対数レンダリングへ切り替えます。変換が自動で走り、`Assets/Radial/User` に、写しが作られます。元の Graph は変わりません。後で元の Graph を直したときは、[Shaders タブ](omni-manager-shaders.md)の「対数版を更新」を押すか、切り替え直します(編集しただけでは作り直されません)。写しは手で編集しません。更新のときに上書きされます。
4. **確かめる。** 遠い距離の実際の画面で、見た目を確かめます。Omni Manager の「シェーダー」のタブで、視線の警告などを確かめます([Shaders タブ](omni-manager-shaders.md))。

### 変換できる Graph

| 種類 | 変換 |
| --- | --- |
| URP の Lit、Unlit | できる |
| Fullscreen | できる |
| Decal | できる |
| TextMesh Pro の Graph(TMP_SDF-URP の Lit、Unlit) | できる |
| Shader Graph 10 より前の形式(Master Node) | できない。Shader Graph の画面で開いて保存し直すと、変換できる。パッケージの中の Graph は、`Assets` へ複製してから保存し直す。Omni が一式を同梱する版の Unity では、URP 付属の `AutodeskInteractive` の 3 つは変換ずみの物を使える |
| Six-Way、Terrain Lit | できる |
| Canvas、UI、2D の Sprite、URP 以外だけの Graph | できない。理由つきで、診断表示になる |

### TextMesh Pro の文字

TextMesh Pro の 3D の文字は、上の Graph を使わなくても、対数で描けます。既定の文字の Shader(`Distance Field`、`Mobile/Distance Field` と、それぞれの SSD 版)は、対数へ切り替えるときに、Omni の対数用の文字の Shader へ自動で替わります。

- 太字、色、縁取り、影、光彩、立体の設定は、そのまま引き継ぎます。
- Omni が材質の写しを `Assets/Radial` に作り、3D の文字だけを写しへ替えます。元の材質、フォント、画面の文字(UI)は変えません。
- 文字の見た目を変えるときは、標準へ戻してから元の材質を直します。次に切り替えると、写しにも入ります。
- 標準の文字と同じく、霧はかかりません。影も落としません。
- 切り替えた後にスクリプトで作った文字は、フォントの元の材質を使います。対数で描くには、写しの材質を `fontSharedMaterial` へ割り当てます。
- Overlay、Bitmap、Surface、Sprite などの特別な Shader は替わりません。TMP_SDF-URP の Lit か Unlit の Graph を使います。

### 作るときの約束

- **Emission ブロックを消さない(Lit)。** 消しても変換は止まりません。ただし、警告も出ずに、PBR 用の論理の視線だけが入らなくなります。
- **Fullscreen では、Base Color ブロックを消さない。** Depth Write を有効にしたときは、その Depth Write Mode に対応する深度のブロックも消さない。消すと、変換が止まります。
- **Decal は、Active Targets を Universal の 1 つにする。** 変換が止まらないためです。
- **視線は View Direction ノードで取る。** Object、View、World のどれでもよく、変換が、論理の視線へ差し替えます。視線の入力がつながっていない Fresnel Effect、Reflection Probe、Sample Reflected Cubemap にも、論理の視線がつながります。Fullscreen と Decal の Graph では、差し替えも警告もありません。
- **頂点の変形は Object 空間のまま計算する。** World へ出して Object へ戻す往復は、Unity の float の行列を通り、巨大な座標で精度が壊れます。
- **奥行きは Scene Depth ノードで読む。** H2 を使うカメラでは、Omni が画面効果用に透視深度へ換算したコピーを用意します。変換済みの Graph で **Eye** を選ぶと、物理的な奥行きをメートル単位で比較できます。
- **重い処理は、Custom Function ノード(Type = File)の HLSL に書く。** 関数名は `関数名_float` にし、Graph の精度を Single にします。位置、視線、法線、深度、時間は、入力のノードから、引数で渡します。
- **時間などのグローバルな値は、Graph のプロパティにする。** そのプロパティの Scope を Global にします。

### 見本

自分の効果を作るときの見本が、検証用の Scene にあります。

| Scene | 内容 |
| --- | --- |
| `BlackHole` | ブラックホールの重力レンズ。星空、光子リング、降着円盤 |
| `Nebula` | 環状の惑星状星雲。写真を使わない、手続き生成の体積 |
| `Star` | 恒星の表面。粒状斑、黒点、フレア、周縁減光 |
| `Planet` | 月。Custom Function、Sample Texture 2D、照明の Custom Function |
| `DepthMarch` | 全画面で、深度を書く見本。球と輪が、床・柱・箱のメッシュと深度で交わる |

ここで挙げる `Verification/Examples` は開発プロジェクト内の検証Sceneです。配布版で開ける例は、[Quick Startサンプル](../01_QuickStart/sample-scene.md)にあります。

これらは、`Assets/Developer/Verification/Core/Fixtures/Shaders/GraphSamples` にあります。`Assets/Developer/Verification/Core/Examples` の `GraphEffect_BlackHole`、`GraphEffect_Nebula`、`GraphEffect_Star`、`GraphEffect_Planet`、`GraphEffect_FullscreenDepth` は、同じ種類の効果を、標準と対数で並べて比べる Scene です(中身は上の見本とは別です)。物体の見本は、3 列(左から、変換前の Shader Graph、Radial の恒等、Radial の対数)に並びます。

- Shader Graph と Radial の恒等が同じに見えれば、変換は、見た目を変えていません。
- Radial の恒等と Radial の対数の違いは、対数の写像だけの影響です。写像は、カメラから見た向きを変えずに、距離だけを縮めます。
- 列は横に並んでいるので、見る角度が列ごとに少し違います。月の欠け方が列で違うのは、このためです。

Scene は、変換前の Material だけを保存します。Radial の 2 列は、Scene を開いたときに、お使いの環境で作った写しへ差し替えます。保存の直前に元へ戻すので、Scene の変更にはなりません。変換できなかったときは、その列を描かず、理由を Console に出します。

URP 同梱の Graph の、検証用の Scene(`ShaderGraph_AutodeskInteractive` など)もあります([シェーダーの管理](shaders.md))。

## 設定項目

Shader Graph には、Omni 専用の設定の項目はありません。Shaders タブで扱う、視線の警告の「確認済み」だけが、設定です。

| 項目 | 意味 | 既定値 | 範囲 |
| --- | --- | --- | --- |
| 確認済み | 視線の警告を、今の Graph の内容について止める。記録は、プロジェクトの Asset に保存され、バージョン管理で共有できる | 未確認 | 確認済み、未確認 |

## 設定を変えたときの結果

### 視線の警告

次の使い方は、変換が直せず、警告になります。

- Tangent 空間の View Direction
- View Vector
- Parallax Mapping、Parallax Occlusion Mapping
- Sub Graph の中の視線(入れ子を含む)

警告が出ると、Radial の写しでは、その視線が、論理の視線ではなく、ラスタの視線のままになります。変換時と、Shaders タブに、警告が出ます。

- Sub Graph の場合は、Sub Graph に Vector3 の入力を足し、親の Graph の View Direction をつないでください。
- 直したら、「確認済みにする」を押します。これは、あなたの宣言です。Omni が検証したという意味ではありません。Sub Graph を直しても、確認済みは自動では外れません。
- Graph を編集すると、確認済みは外れ、警告が戻ります。
- 警告は、見た目についての警告で、変換の保証(保証済み、検査のみ合格)とは別です。保証済みの Graph にも出ます。
- Sub Graph の警告は、`Assets` の下と、プロジェクトの `Packages` 直下の埋め込み Package の中の Sub Graph が対象です。Registry 由来の Package(URP 同梱の Graph など)の中の Sub Graph は読めず、警告は出ません。

### 深度の制限

**Lit と Unlit の Graph。** URP の Lit と Unlit には、画素ごとの深度（`SV_Depth`）を出すブロックがありません。Omni がメッシュの面から深度を求め、その Pass の形式で書き込みます。ノードで深度を指定することはできません。

光線追跡で中身を描く効果(ブラックホール、体積の星雲)は、外側の殻のメッシュに描くので、次の違いが出ます。

| 効果 | 手書きの Shader | Shader Graph |
| --- | --- | --- |
| ブラックホール | 画素の視線の上で、中心と同じ距離の点の深度を書き、その深度で比べる。殻の中の物も、中心より手前か奥かで、正しく前後する | 深度を書かない透明で、殻の裏面で比べる。殻の中で、中心より奥にある物は、本来は隠れるはずだが、隠れない |
| 星雲 | — | 光線が殻を通るすべての区間の光を足す。殻の中に物があっても、その奥の光が、物の上に重なる |
| 恒星、月 | — | 不透明の面なので、普通のメッシュと同じ深度で、正しく前後する |

回避の方法は、効果の殻を、ほかの物と重ならない大きさにすることです。どうしても重なるときは、手書きの Shader か、Fullscreen の Graph を使います。

**Fullscreen の Graph。** Graph の設定で **Depth Write** を有効にすると、Eye Depth、Linear01 Depth、Raw Depth のどれか(Depth Write Mode で選ぶ)のブロックが現れ、画素ごとの深度を書けます。見本は `DepthMarch` です。

- 当たらない画素は、アルファ 0 と「遠方」の深度にします。深度の比較(Less Equal)で、すでに描かれた物を上書きしません。
- 「遠方」は、Eye Depth なら 1e30 のような大きな値、Linear01 Depth なら 1、Raw Depth なら far の値(`UNITY_RAW_FAR_CLIP_VALUE`)にします。Camera の far と同じ Eye Depth は、使いません。
- 光線追跡の中で、床の深度を読むなら、Camera の深度テクスチャを有効にします。
- Depth Write が有効なとき、Omni は Graph が指定する奥行きをシーンの深度形式に合わせて書き込みます。H2 が有効なら物理的な奥行きを H2 で符号化します。Scene Depth で距離を読み戻すには [Depth Fade](depth-fade.md) を参照してください。

## ほかの機能との関係

- 変換の仕組みは、[シェーダーの変換](shader-conversion.md)にあります。
- 視線の警告と「確認済み」は、[Shaders タブ](omni-manager-shaders.md)で扱います。
- Shader Graph を書くときの、規則の細部は、開発者ガイドにあります: [Shader Graph(開発者ガイド)](../04_DeveloperGuide/shader-graph.md)。
- VFX Graph は、[VFX Graph](vfx-graph.md)にあります。

## 注意

- 次のノードには、静的な検査も警告もありません。使うときは、遠い距離の実際の画面で確かめてください: `Position`(World、Absolute World、View)、`Camera`、`Object`、`Transform`、`Screen Position`、`Scene Color`、Custom Function の中身、`Fog`。
- 安全域(10 km)より遠い物体で、Transform ノードの行列を使う Graph が、正しく描かれるかは、見本では確かめていません。
- Canvas、UI、2D の Sprite 用の Graph と、URP 以外だけの Graph は、変換されず、診断表示になります。対数を使うビルドは、診断が残っていると止まります。
- Shader Graph の画面の名前や操作は、Unity の版によって変わります。Unity で確かめてください。

## 関連

- [シェーダーの変換](shader-conversion.md)
- [シェーダーの管理](shaders.md)
- [Shaders タブ](omni-manager-shaders.md)
- [Shader Graph(開発者ガイド)](../04_DeveloperGuide/shader-graph.md)
- [VFX Graph](vfx-graph.md)
