# Shader Graph の見本と深度の制限

Omni は Shader Graph（URP の Lit／Unlit、Fullscreen、Decal）を、利用者の環境で Radial（対数）用へ変換します。変換は Graph の構造（どのノードがどの値を使うか）から作るので、手書きの `.shader` を Radial へ合わせるより確実です。自分の効果を作るときは、Shader Graph から始めることを勧めます。

この文書の見本は、CosmicScale のデモ（別配布）の手書きのシェーダーと同じ効果を Shader Graph で作り直したものです。Graph で作るときの作り方と、Graph では表せない「深度」の制限を、実際に並べて確かめられます。

## 見本の一覧

| Scene | Graph | 内容 | 手本（デモの手書きのシェーダー） |
| --- | --- | --- | --- |
| `BlackHole.unity` | `OmniGraphBlackHole`（Unlit、透明 Premultiply、裏面） | ブラックホールの重力レンズ。光線をシュヴァルツシルト時空に沿って曲げた星空、光子リング、降着円盤とドップラーの色 | はくちょう座A（`CosmicBlackHole.shader`） |
| `Nebula.unity` | `OmniGraphNebula`（Unlit、透明 Premultiply、裏面） | 環状の惑星状星雲。殻の中を等間隔に歩いて放射を足す体積（写真を使わない手続き生成） | 環状星雲（`CosmicVolume.shader` の手続き生成の体積） |
| `Star.unity` | `OmniGraphStar`（Unlit、不透明） | 恒星の表面。粒状斑、黒点と白斑、フレアのループ、周縁減光、差動回転 | 太陽（`CosmicStarSurface.shader`） |
| `Planet.unity` | `OmniGraphPlanet`（Unlit、不透明） | 月。UV を求める Custom Function → Sample Texture 2D → 照明の Custom Function | 月（`CosmicPlanetLit.shader`） |
| `DepthMarch.unity` | `OmniGraphDepthMarch`（Fullscreen、Depth Write） | 全画面の光線追跡で描いた球と輪が、床・柱・箱のメッシュと深度で交わる | なし（全画面で深度を書く見本） |

- Scene: `Assets/Developer/Verification/Core/Fixtures/Shaders/GraphSamples/`
- Graph と Custom Function の HLSL: `Assets/Developer/Verification/Core/Shaders/GraphSamples/`
- 見本の Material: `Assets/Developer/Verification/Core/Generated/Materials/GraphSamples/`
- 手本の手書きのシェーダー（別配布のデモ。Scene には並べません）: `Assets/Omni/Demos/CosmicScale/Shaders/`

## Scene の見方

物体の見本（BlackHole・Nebula・Star・Planet）は、ほかのシェーダーの検証 Scene（`Fixtures/Shaders/StandardModules`）と同じ並びの3列です。全ての列は同じ球のメッシュ（単位直径）で、列の見出しが物体の上に出ます。

| 列 | 中身 |
| --- | --- |
| Shader Graph（URP） | 変換前の Graph。標準の URP の描画 |
| Radial 恒等 | 同じ Graph を Omni の変換器で Radial 化し、写像を恒等にして描いたもの |
| Radial 対数 | 変換した Graph を、対数の写像で描いたもの |

比べ方:

1. **Shader Graph と Radial 恒等**が同じに見えれば、変換が見た目を変えていません。
2. **Radial 恒等と Radial 対数**の違いは、対数の写像だけの影響です。写像はカメラから見た向きを変えずに距離だけを縮めるので、形と位置は同じに見え、深度と照明の計算だけが写像の影響を受けます。
3. 手本（デモの手書きのシェーダー）との違いは、Graph へ移したときの違いです。星雲の模様のノイズは、手書き版が焼いた3次元のノイズを使い、Graph 版は同じ種類のノイズを計算で求めるので、細部が一致しません。デモを取り込んでいれば、手本と並べて比べられます。
4. 列は横に並んでいるので、カメラから見る角度が列ごとに少し違います。月の欠け方が列で違うのはこのためです（光は左前から当たる）。

見本の Scene は、CosmicScale のデモと同じ設定の露出とトーンマッピング（Post Process。`Verification/Generated/GraphSamples/PostProcess.asset`）で描きます。球は組込みの球、Planet の画像は縮小した月の反射率（1024×512）です。発光の強い効果は、トーンマッピングが無いと白く飛びます。

Scene は変換前の Material だけを保存します。Radial の2列は、Editor で Scene を開いたときに、Omni の変換器が利用者の環境で生成した Radial 版（`Assets/Radial/User/` の下）へ差し替えます。保存の直前に元へ戻すので、Scene の変更にはなりません。変換できなかったときは、その列を描かず、理由を Console に出します（変換前の Graph をそのまま見せて、変換できたように見せることはしません）。

全画面の見本（DepthMarch）は、床と柱も同じく Radial 版へ差し替えます。Radial の Camera では、全画面の Graph も Radial 版で描きます。

画面のパネルで、Radial／標準の切り替え、往復の動き、Motion Vectors の表示ができます。Edit Mode では、Scene View の「Omni Verification」Overlay と、主 Camera の Inspector に同じ操作と「文書を開く」があります。

## 深度の制限

### 物体の Graph（Lit／Unlit）の深度

URP の Lit／Unlit の Shader Graph には、画素ごとの深度（`SV_Depth`）を出すブロックがありません（HDRP の Depth Offset に当たるものが URP には無い）。Omni の変換器は、変換した Graph の深度を書くパス（色、DepthOnly、DepthNormals、Scene の選択・Picking）に、Radial で写像した画素ごとの深度を足します（`RadialWarpNode.hlsl`）。手書きのシェーダーの変換と同じ契約なので、大きな面どうしの交差や Depth Priming（ZTest Equal）でも、標準の描画に近い前後関係になります。Graph のノードで深度を指定することはできません。深度は描いたメッシュの面から決まります。

次の効果は、面の深度では足りないので、下の制限が残ります。

光線追跡で中身を描く効果（ブラックホール、体積の星雲）は、外側の殻のメッシュに描くので、次の違いが出ます。

- **ブラックホール**: 手書き版は、画素の視線の上で、中心と同じ距離にある点の深度を `SV_Depth` で出し、その深度で比べます。境界の球の中にある物体も、中心より手前か奥かで正しく前後します。Graph 版は深度を書かない透明で、殻の裏面（奥側の面）で比べます。殻の中で中心より奥にある物体は、本来は影や円盤に隠れるはずですが、Graph 版では隠れません。
- **星雲**: Graph 版は、光線が殻を通る全区間の光を足します。殻の中に物体があっても、その奥の光まで物体の上に重なります。
- **恒星・月**: 不透明の面なので、普通のメッシュと同じ深度で正しく前後します。
- 回避の方法: 効果の殻を、ほかの物体と重ならない大きさにします。どうしても重なる場合は、手書きのシェーダーか、次の全画面の Graph を使います。

### 全画面の Graph（Fullscreen）は深度を書ける

URP の Fullscreen の Shader Graph は、Graph の設定で **Depth Write** を有効にすると、出力に **Eye Depth**・**Linear01 Depth**・**Raw Depth** のどれか（Depth Write Mode で選ぶ）のブロックが現れ、画素ごとの深度を書けます。`DepthMarch.unity` はこの仕組みの見本です。

- 光線追跡で当たった画素に、カメラからの目の深度（カメラの前方向に沿った距離）を書きます。当たらない画素はアルファ 0 と「遠方」の深度にし、深度の比較（Less Equal）で既に描かれた物体を上書きしません。
- 「遠方」は、Eye Depth なら 1e30 のような非常に大きな値（見本と同じ）、Linear01 Depth なら 1、Raw Depth なら far の値（`UNITY_RAW_FAR_CLIP_VALUE`）で書きます。Camera の far と同じ Eye Depth は使いません（Radial では写像後の far と区別できず、手前の深度へ直されます）。
- 全画面の Graph は、URP の Renderer Feature（Full Screen Pass）か、Scene の部品（見本では `GraphSampleFullscreenPass`。この Scene の Camera にだけ効く）で描きます。光線追跡の中で床の深度を読むなら、Camera の深度テクスチャを有効にします。
- Radial では、深度バッファに写像後の深度が入っています。Omni の変換器は、Graph が書く物理の深度を写像後の深度へ直し、Scene Depth ノードが読む深度を物理の深度へ戻します。写像はカメラから見た向きを変えないので、画面の位置はそのまま一致します。

## 自分の Graph を作るとき

1. 重い処理（ループを持つ光線追跡など）は、Custom Function ノード（Type = File）の HLSL に書きます。Graph では、入力のノード（Position、Camera、Screen Position、Scene Depth、Time、Normal Vector）とプロパティを繋ぎます。視線は普通の View Direction ノードで構いません。Radial へ変換すると、変換器が写しの中で論理視線に差し替えます（見本: CosmicScale の地球・月・ガス惑星の Graph）。Tangent 空間の View Direction、View Vector、Parallax 系、Sub Graph の中の視線は差し替えられないので、変換時に警告が出ます（Omni Manager の Shaders タブで確認し、直したら「確認済みにする」。詳細は `ShaderApi.md`）。見本の Graph を開くと、どの値がどこから来るかが分かります。変換できる Graph の種類は「DevelopmentDocs/RadialGenerator.md」の「Shader Graph の変換できる範囲」にまとめています。
2. Custom Function の関数は `関数名_float` を定義し、Graph の精度を Single にします。
3. 物体空間での光線追跡は、Position（Object）と、Camera の Position を Transform（World → Object、Position）で物体空間へ移した値から始めます（BlackHole・Nebula の見本と同じ）。
4. 深度は Scene Depth ノードで読みます。Radial では、変換器がこのノードの値を物理の深度へ戻します。Custom Function の HLSL の中で `SampleSceneDepth` を呼ぶ場合も同じ置き換えが効きますが、Graph に Scene Depth ノードを置いて深度テクスチャを要求させる必要があります。
5. 発光とアルファを別々に出す半透明の効果は、Blending Mode を Premultiply にします（色がアルファで掛け直されない）。
6. 手書きのシェーダーにある global（CosmicScale の `_CosmicTime` など）は Graph から使わず、Material のプロパティにします。見本は CosmicScale の Material と同じ値を既定値に持ちます。

確かめていないこと: 安全域（10 km）より遠い物体で、Transform ノードの行列を使う Graph が正しく描かれるかは、この見本では確かめていません。

## 文書について

この文書の正本は Markdown（`Assets/Omni/Core/Documentation/ShaderGraphSamples.md`）です。読みやすい HTML（同じフォルダの `ShaderGraphSamples.html`）は、Omni の Editor が外部の道具を使わずに生成します。見本の Scene の「文書を開く」で、既定のブラウザに開きます（Markdown の方が新しければ、開く前に作り直します）。

## 関連

- `ShaderAndMaterialWorkflow.md`: Shader と Material の切替の運用。
- `ShaderApi.md`: 手書きの Shader を Radial へ合わせる API。
