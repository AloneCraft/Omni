---
id: guide.scene-brg
status: draft
description: "Scene BRG(一括描画)が何をまとめて描くか、載る Renderer と載らない Renderer、BRG 用 Material の準備、有効・無効の見分け方。"
---
# Scene BRG(一括描画)

Scene BRG は、読み込んだ Scene の Mesh Renderer を、Unity の BatchRendererGroup(BRG)でまとめて GPU へ渡す、Omni の描画の経路です。標準レンダリングでも対数レンダリングでも働きます。

## 物が一括描画に載っているかを調べる

一括描画タブで現在の backend を確かめてから、対象 Renderer の Material の準備状態を読みます。backend が動いていても、個々の Renderer がその経路に載るには、このページの対象条件を満たす必要があります。

![物が一括描画に載っているかを調べる](../../Shared/Images/scene-brg-tab.png)

## 目的

数の多い Mesh Renderer を、対数レンダリングの規則(写像、深度、照明)を守ったまま、速く描くことです。

## 使う場面

- 大量の物体を置いた Scene で、描画の負荷を抑えたいとき。
- 「Scene BRG の準備に失敗した」と Omni Manager に出たとき。
- Material を変えたのに見た目が変わらないとき。
- 特定の Renderer を、一括描画から外したいとき。

## 仕組みと工夫

Unity の BatchRendererGroup は、たくさんの物体を 1 つの GPU のバッファにまとめ、少ない命令で描く仕組みです。ただし、そのままでは対数レンダリングに使えません。物体の位置を `float` の行列で持つので、遠い物体の位置が粗くなるからです。また、画面の外の物を省く判定(カリング)が、圧縮した後の位置では正しく働きません。Scene BRG は、次の工夫でこれを解いています。

### 原点から遠い場所でも、近くの物体の形を保つ

カメラの約 12 m 前に家があるとします。家とカメラを一緒に原点から 1 光年先へ移しても、家は約 12 m 前にあります。両方の絶対位置を先に `float` に丸めると、引き算をしたときに 12 m の差が消えることがあります。

Scene BRG のカメラ相対描画では、CPU が Logical の 192 bit の位置どうしを引き、差を求めてから仮数と指数に分けて GPU に渡します。面との交点を求めるために、物体から見たカメラの位置も上位と下位に分けて渡します。カメラから家までの距離そのものを 1 光年に伸ばすと、相対位置も大きくなり、同じ細かさは保てません。

図の下の「原点からの距離」で、「1 光年」の印を選びます。「先に丸めてから引く」の絵では、家が 1 点につぶれて、点線だけが残ります。「先に引いてから丸める(Omni)」の絵では、家の形が保たれます。絵を左右になぞると、カメラが動きます。点線が本当の形、実線が描かれる形で、「頂点のずれ(最大)」は頂点の位置の誤差です。重なった面のどちらが手前に見えるかは、[二枚板の誤表示率と E25](../../Shared/Interactive/largeworld-plate-gap/index.html) で別に確かめられます。

<iframe class="omni-interactive" src="../../Shared/Interactive/camera-relative/index.html" title="カメラの近くの物を、原点から遠い場所で描く" loading="lazy" height="760"></iframe>

図が表示されない場合は、[操作できる図を単独で開きます](../../Shared/Interactive/camera-relative/index.html)。

### 差は、カメラごとに分けて持つ

「カメラからの差」は、カメラによって違います。Scene View と Game View では値が違います。Scene BRG は、カメラごとの差を、同じバッファの中の別の場所(最大 64 台分)に持ちます。どのカメラの値かは、Camera の GameObject ではなく、Camera の Component ごとに区別します。同じ GameObject のカメラを置き換えても、古い値が混ざりません。

カメラだけが平行移動すると、静止している Logical の物体もカメラからの差が変わります。現在の Scene BRG は、そのカメラの相対位置と視点の上位・下位を更新します。物体が静止していても、CPU の計算と GPU への転送が発生します。対象が多いときは、Unity の Job System と Burst が、この計算を複数の CPU コアに分けて行います。カメラの位置を変えずに向きだけを変えた場合、同じ物体の相対位置は使い回せます。

### データは、項目ごとに並べる

バッファの中は、物体ごとにまとめず、「行列」「Lightmap の位置」「Light Probe の係数」「カメラからの差」のように、項目ごとに並べています(SoA と呼ぶ並べ方)。先頭の 1 件は、すべて 0 の見張り役で、実際の物体は 2 件目から入ります。値が入っていない物体を誤って描いても、何も写らないようにするためです。

### 画面の外の判定は、圧縮の前と後で分ける

- 対数でないカメラは、Unity と同じ平面の判定で、画面の外の物を省きます。
- 対数のカメラと、影・Picking・選択の輪郭は、平面の判定をせず、すべての物を出します。圧縮した後の位置は、平面では正しく判定できないからです。誤って消すより、すべて描くほうを選んでいます。
- どちらの場合も、先に全部の物体の範囲(Bounds)が有限の数かを確かめます。壊れた値があれば、描かずに止まります。
- 見える物の判定は Burst で 1 回だけ行い、件数の集計と描画の命令の書き出しで同じ結果を使います。

### Material は、元の Material ごとの複製で描く

BRG で描くには、BRG 用の Shader の変種が要ります。Scene BRG は、元の Material の GUID ごとに BRG 用の Material を 1 つ作り、同じ Material を使うすべての Scene で共有します。元の Material の値は、複製へ写し直します。描く順番(Render Queue)も写します。Unity は、Shader を変えると Render Queue を既定へ戻すためです。

Play 中と Player では、この複製をさらにメモリの中で複製して描きます。元の Material の値が変わると、メモリの中の複製へ写します。資産の BRG 用の Material は書き換えません。

### 1 つの Renderer の問題で、全体を止めない

一括描画で表せない Renderer(外の MaterialPropertyBlock を持つ物、SpeedTree など)は、その Renderer だけを通常の描画へ残します。Scene 全体の一括描画は止めません。Play 中と Player では、BRG 用の Material が無い Material(`Renderer.material` が作る複製など)を使う Renderer も同じです。

一方で、Editor で BRG 用の Material の準備そのものが失敗したときは、成功するまで一括描画へ引き継ぎません(Fail Closed)。もっともらしいが正しくない絵を出さないためです。

## 有効か無効かの見分け方

Omni Manager の「一括描画(BRG)」タブに、いまの backend(描画の方式)が出ます。

| 表示 | 内容 |
| --- | --- |
| BatchRendererGroup(製品) | Scene BRG で描く |
| Legacy(検証用) | 元の Renderer で描く。Scene BRG を使わない |

Forward(Forward+ ではない)の Renderer で描くカメラがあるあいだは、Scene BRG を使わず、Legacy で描きます([Forward と Forward+](forward-and-forward-plus.md))。そのカメラが無くなると、Scene BRG を作り直します。

## 載る Renderer と載らない Renderer

Scene BRG は、読み込んだ通常の Scene の Mesh Renderer を自動で集めます。次の Renderer は集めず、通常の Radial の Mesh Renderer の経路に残します。外れるのはその Renderer だけで、Scene 全体の Scene BRG は止まりません。

| 条件 | 理由 |
| --- | --- |
| `RadialSceneBatchRendererExclusion` を付けた | 明示的に外す印 |
| Omni 以外が設定した MaterialPropertyBlock を持つ(Animator が `material.*` を書く Renderer など) | 一括描画で表せない |
| 永続的な資産ではない Material を使う(`Renderer.material` が作る複製など) | BRG 用の Material を作れない |
| `RadialIdentityWarp` を付けた | Instance ごとに恒等へ切り替える仕組みが無い |
| Renderer 自身または祖先の `LODGroup` の LOD 一覧に登録されている | Scene BRG の自動登録から除外し、通常の描画で Unity の LOD 選択と CrossFade を維持する |
| SpeedTree の Material(URP の SpeedTree 7、SpeedTree 7 Billboard、SpeedTree 8 とその対数版) | SRP Batcher の規則から外れ、BatchRendererGroup が描画を拒否する |
| SpeedTree 8 か 9 の風の HLSL に依存する Shader Graph の Material を使う | 風の履歴と Scene BRG の座標変換が、同じ DOTS の定数バッファーを使う |
| Mesh の Submesh より多い Material を割り当てた(静的バッチを除く) | Unity は余った Material を最後の Submesh へ重ねて描く。一括描画は、Submesh ごとに 1 つの Material だけを描く |
| 長い三角形の近くを毎回作り直す patch(`OmniNearPatch`) | 形が変わり続ける |
| 保存されない隠しの GameObject の下にある | 自動の収集の対象外 |

Material が 1 つも無い Renderer と、Mesh がまだ無い Renderer も集めません。

Particle System や VFX は Mesh Renderer ではないので、載りません。Terrain の地表は専用の patch で描きます([Terrain と草木](terrain.md))。

実行時にコードで作る Mesh Renderer を一括描画へ載せる入口はありますが、正式な公開 API の範囲外です。

## 実行中に Renderer や Material を変えたとき

Play 中と Player では、Scene BRG が `LateUpdate` の最後に、載せた Renderer の設定と元の Material の値を見比べます。スクリプトとアニメーションが変えた内容は、同じフレームの描画に出ます。

| 変えたもの | 結果 |
| --- | --- |
| `Renderer.enabled`、`GameObject.SetActive` | 一括描画のまま反映する |
| 位置・向き・大きさ | 一括描画のまま反映する。変えたスクリプトの実行順によっては、1 フレーム遅れて出る |
| 元の Material(`sharedMaterial`)の色・画像などの値 | 一括描画のまま反映する |
| 影の落とし方、Layer、Mesh、Material の差し替え、MaterialPropertyBlock | その Renderer だけを通常の描画へ戻す |
| `Renderer.material` の値 | Unity が Material の複製を作るので、その Renderer だけを通常の描画へ戻す |
| 元の Material の Render Queue、Shader | その Material を使う Renderer だけを通常の描画へ戻す |
| `Renderer.forceRenderingOff` | 反映しない。Omni が、元の Renderer を隠すために使っている。物を隠すときは `Renderer.enabled` を使う |

- 通常の描画へ戻した Renderer も、対数レンダリングで正しく描きます。次に Scene BRG を作り直したとき(Scene の読み込みなど)に、条件を満たしていれば一括描画へ戻ります。Shader を替えた Material を使う Renderer は、元の Shader へ戻すまで通常の描画のままです。
- 数が多い Scene では、`Renderer.enabled` のほかの変更を数フレームに分けて調べます。反映は最大で 7 フレーム遅れます。影を受けるかどうか、Rendering Layer Mask、2 つ目以降の Material は Renderer が 256 個を超えるとき、残りの Renderer の設定は 4,096 個を超えるとき、元の Material の値は Material が 64 個を超えるときです。値が続けて変わる Material は、2 回目から毎フレーム調べます。
- 多くの Renderer の Material や Mesh を実行中に替えるときは、始めから `RadialSceneBatchRendererExclusion` を付けると、一括描画から外す処理が要りません。
- [Logical Transform](logical-transform.md) を持つ Renderer が通常の描画のとき、Omni は Material をメモリの中で複製して割り当てます。元の Material の値を変えると、変わった値だけが複製へ写ります。`Renderer.sharedMaterial` は複製を返します。複製へ直接書いた値も出ます。
- 見つけられるのは、Shader の `Properties` にある値、キーワード、Pass の有効・無効、Render Queue の変更です。`Properties` に無い値(`SetMatrix`、`SetFloatArray` など)だけを元の Material へ後から書いても、出ません。
- 一括描画の Renderer では、`Renderer.isVisible` は `false` のままで、`OnBecameVisible` は呼ばれません。

## 操作

通常は何もしません。Omni Manager を開いていなくても、Scene の開閉、資産の変更、Undo、Play の開始、標準と対数の切替の後に、読み込んだ Scene の BRG 用 Material が自動で準備されます。

手動で準備し直すときは、Omni Manager の「一括描画(BRG)」タブの「操作」を使います。どちらも、次の安全な Editor の更新で実行されます。Play 中とコンパイル中は実行できません。

| ボタン | 内容 |
| --- | --- |
| 開いているシーンを確かめ、必要なら一括描画用の Material を作り直す | 読み込んだ Scene の BRG 用 Material を確かめ、足りないものと古いものを作り直し、すべてを元の Material から写し直す。保存する前に変えた Material の値を反映したいときにも使う |
| Build SettingsのSceneを含めて全体生成… | Build Settings の有効な Scene と読み込んだ Scene の BRG 用 Material を作り、manifest をその集合で作り直す。時間がかかる |

詳しい画面は[Omni Manager の Scene BRG](omni-manager-scene-brg.md)を見てください。

## BRG 用の Material

Scene BRG は、元の Material ごとに作る BRG 用の Material で描きます。

- 元の Material の GUID ごとに `Assets/Radial/BRG` に作ります。同じ Material を使うすべての Scene が共有します。
- Scene BRG で描くかぎり、標準でも対数でも BRG 用の Material が要ります。Legacy では要りません。
- Terrain のシェーダー(Terrain Lit など)を Mesh Renderer に割り当てた場合も、入力を変換した BRG 用の Material で描きます。

## 準備の状態

Omni Manager の上部の「Scene BRG」の行と、「一括描画(BRG)」タブで確かめます。

| 状態 | 意味 |
| --- | --- |
| 準備完了 | 読み込んだ Scene が必要とする BRG 用の Material と manifest が揃っている |
| 準備中… | 準備を予約した、または実行している |
| 失敗(Scene BRGの更新を停止中) | 準備に失敗した。段階、元の Material、Shader、理由、影響する Renderer が出る |
| 不要(Legacy backend) | 描画に BRG 用の Material を使わない |
| 未確認 | この Editor の起動の間に、まだ確かめていない |

準備が失敗している間は、成功するまで、Scene BRG は Renderer の引き継ぎと更新を行いません(Fail Closed)。

「準備完了」は、BRG 用の Material が揃ったことを示します。GPU がすべての描画を受け入れたことまでは示しません。Unity が「not SRP Batcher compatible」などの理由で描画を拒んだときは、Console にエラーが出ます。

Play を始めるとき、同じ検証を編集中のうちに行います。通らなければ、作り直して(最大 2 回)もう一度検証します。それでも通らなければ、Play の準備を理由つきで止めます。繰り返し止まるときは、上の「開いているシーンを確かめ、必要なら一括描画用の Material を作り直す」を押してください。

## カリングと Layer

- Camera の Culling Mask は守ります。Unity は BRG の描画を Culling Mask で絞らないので、Scene BRG が Layer を照合して外します。
- 対数でないカメラの View だけが、Unity の平面でカリングします。
- 対数のカメラの View と、カメラ以外の View(影、Picking、選択の輪郭)は、平面でのカリングをせず、すべての対象を出します。圧縮した後の位置は、平面では判定できないためです。

## Reflection Probe と Light Probe

- 焼く Reflection Probe を描くときは、Reflection Probe Static の対象だけを描きます。Realtime の Probe、Dynamic Objects を含む Probe、Play 中は、すべての対象を描きます。
- Light Probe の補間には、表示の位置ではなく、焼いた空間の位置を使います。表示の Root を動かす Scene は[Light Probe・APV・Lightmap](light-probes.md)を見てください。

## 設定項目

| 項目 | 意味 | 既定値 | 範囲 |
| --- | --- | --- | --- |
| `RadialSceneBatchRendererExclusion` | Renderer を一括描画から外す印(Component) | 付けない | 付ける / 付けない |
| 「一括描画(BRG)」タブのボタン | BRG 用 Material の再生成 | 押したときだけ実行 | ボタン |

## 設定を変えたときの結果

- Edit Mode で Material の値を書き換えたのに見た目が変わらないとき、BRG 用の Material が古いままです。保存されていない変更は、複製に反映されません。「開いているシーンを確かめ、必要なら一括描画用の Material を作り直す」を押してください。Material を保存すれば、押さなくても反映されます。
- Play 中と Player で変えたときの結果は、上の「実行中に Renderer や Material を変えたとき」を見てください。
- `RadialSceneBatchRendererExclusion` を付けると、その Renderer だけが通常の描画になります。

## ほかの機能との関係

- Rendering Path は[Forward と Forward+](forward-and-forward-plus.md)、影は[シャドウ](shadows.md)です。
- ビルドの準備は[ビルド](build.md)にあります。

## 注意

- 切り替えた直後の最初の Play が「BRG sidecar is stale」または「BRG sidecar is incomplete」で止まることがあります。もう一度 Play してください。繰り返し止まるときは、Omni Manager の「一括描画(BRG)」タブで再生成します。
- SpeedTree は通常の描画になります。大量に置いたときの負荷に注意してください(測定していません)。
- Player のビルドでは、Graphics 設定の BatchRendererGroup Variants を Omni が一時的に Keep All にします([レンダリングパイプラインの設定](rendering-pipeline.md))。

## 関連

- [Omni Manager の Scene BRG](omni-manager-scene-brg.md)
- [Forward と Forward+](forward-and-forward-plus.md)
- [Terrain と草木](terrain.md)
- [ビルド](build.md)
- [制限事項](limitations.md)
