---
id: technical.picking
status: draft
description: "Scene View のクリックで物を選ぶ仕組み(GPU の ID Picking)が、表示と同じ投影と深度の約束を使うこと、結果を Hit・Miss・Unavailable に分けて選択へ反映すること。"
---
# Picking と選択

Omni の Scene View は、**画面に描いたのと同じ投影と深度で、物体ごとの ID を GPU で描き、クリックした画素の ID で物を選びます**。結果は `Hit`(当たった)、`Miss`(確かめた上で何も無い)、`Unavailable`(確かめられなかった)の 3 つに分け、`Unavailable` を空のクリックとして扱いません。

操作の説明は [Scene View(ユーザーガイド)](../02_UserGuide/scene-view.md) にあります。

## 空クリックと判定不能を試す

A を選択済みとして、背景、ID を読めない場合、Overlay の上を順に試してください。見た目が同じ空振りでも、元の選択を外す条件は限られます。

<iframe class="omni-interactive" src="../../Shared/Interactive/rendering-examples/index.html?case=pick" title="空クリックと判定不能を試す" loading="lazy" height="585"></iframe>

[図を別のタブで開く](../../Shared/Interactive/rendering-examples/index.html?case=pick)

## 要点

- Unity の標準の Picking は、Unity の Transform の位置で当たりを判定します。写像後の物は Transform と違う位置に見えるので、標準の判定では選べません。Omni は、表示と同じシェーダーの処理で ID を描いて判定します。
- 選択の解除を求めるのは、修飾キーの無い `Miss` だけです。`Unavailable` では選択を変えません。
- Picking は Editor の機能です。Player には入りません。

## 記号

| 記号 | 意味 |
| --- | --- |
| `Hit` | クリックした画素に、選べる物の ID があった |
| `Miss` | 候補を描いて確かめた上で、何も当たらなかった。または、利用者の設定(非表示、Picking 無効など)で候補が 0 件だった |
| `Unavailable` | 確かめられなかった。描画の準備ができていない、描画に失敗した、候補の準備に失敗した、など |

実装の中では、GPU の結果を `Hit`、`Miss`、`NotReady`、`RenderError` で持ちます。`NotReady` と `RenderError` が `Unavailable` に当たります。

## 定義

### 選ぶまでの流れ

1. **UI の上かを確かめる。** UI Toolkit の Overlay、Toolbar、ほかの Panel が入力点を覆っているときは、その UI の操作として扱い、Scene の操作にしません。
2. **候補を集める。** 次のどれかに当たる Renderer は候補から外します。コライダーは要りません。
   - Renderer が無効、GameObject が非アクティブ、Scene View で非表示、またはピッキング不可
   - カメラの Culling Mask にその Layer が無い
   - Omni の描画経路(Radial の管理下、または Scene BRG)に載っていない
   - Mesh か Material が無い
   - 論理座標での描画の姿勢を解決できない
   - Material のシェーダーに選択用の Pass(`ScenePickingPass`)が無い
3. **ID を描く。** 候補を、表示と同じ投影と深度で描きます(下の「実装の式」)。手前の物が奥の物を隠すので、最前面の物の ID が残ります。
4. **画素を読む。** クリックした位置の画素の ID を読み、物へ戻します。

候補が 0 件のとき、外した理由が利用者の設定(非表示、Picking 無効、非アクティブ、Layer、除外、対象外)だけなら `Miss` です。Mesh・Material、描画の姿勢、選択用の Pass の準備で外したものが 1 件でもあれば、`Unavailable` です。

写像しない物(Omni の管理下にない物)は、Unity の標準と同じ投影の約束で GPU の ID を描いて選びます。GPU の ID が空振りしても、写像する物を Unity の Transform の位置で選び直すことはしません。

### 選択への反映

| 結果 | 修飾キー無し | Shift | Ctrl(macOS は Command) |
| --- | --- | --- | --- |
| `Hit` | その物だけを選ぶ | 選択に足す | 選択を切り替える |
| `Miss` | 選択を外す | 選択を変えない | 選択を変えない |
| `Unavailable` | 選択を変えない | 選択を変えない | 選択を変えない |

- `Unavailable` のとき、自動で取り直したり、周期的に再描画したりしません。次の入力を待ちます。
- 選択の正本は Unity の `Selection` です。Entities Graphics の物の選択は、Unity 標準の `EntitySelectionProxy` を保ちます。

### ホバーと中ボタンのドラッグ

- **ホバー**: ポインターの先端の画素と同じ ID・投影・深度で、最前面の物を決め、輪郭を描きます。周りの画素へ吸い寄せません。視点・投影・Scene が変わらない間は、全候補を描いた ID の画像を使い回します。描画に失敗したら `Unavailable` として輪郭を出しません。
- **クリック**: ホバーの結果を使わず、そのフレームで ID を描き直して判定します。
- **中ボタンのドラッグ(パン)**: 押した画素の物と表面の点を同じ方法で決め、その点をカーソルに合わせて動かします。`Unavailable` では始めません。背景に当たったときは、今の注視点で普通にパンします。

### 選択の輪郭が出る条件

選べても、次の物には Omni の輪郭を描きません。

- `MeshFilter` が無い物(`SkinnedMeshRenderer`、Scene BRG のインスタンスだけの物など)
- 頂点が 20,000 を超える Mesh(簡略した Mesh で代わりに描く)
- Entity など、GameObject ではない選択(Unity 標準の輪郭に任せる。Scene View の `Gizmos` メニューの `Selection Outline` をオンにする)

## 実装の式

選択用の Pass は、表示の Pass と同じ関数で位置と深度を作ります。

| 量 | 表示の Pass | 選択用の Pass |
| --- | --- | --- |
| ラスタの位置 | 写像後のクリップ位置 | 同じ関数(`OmniRadialInvariantLogicalClip`、Logical Transform を持たない物は `OmniRadialInvariantObjectClip`) |
| 深度 | `OmniRadialResolveFragmentDepth` で画素ごとに写像した深度 | 同じ関数 |
| 交点方式の SubShader を持つ Material | 面と視線の交点から奥行きを作る | 同じ交点から奥行きを作る(交点を作れない画素は描かない) |
| 色 | 照明の結果 | 物の ID(`unity_SelectionID`) |

深度の式は [深度バッファと深度の精度](depth.md)、交点方式は [頂点変換と大きな三角形](vertex-transform.md) を読んでください。Scene BRG の物は、Entity の ID とサブメッシュの番号から同じ形式の ID を作ります。

表示と選択が同じ式を使うので、写像後の画面で見えている物が、そのまま選ばれます。

## 限界

- LOD0 と LOD1 のように同じ位置で深度が同じ物が重なるとき、ホバーとクリックが同じ物を返すとは限りません。
- 外部描画経路([外部描画経路](../04_DeveloperGuide/external-draw-paths.md))で描いた物は Picking の対象にならず、`Unavailable` です。
- 選べない理由と輪郭を描けない理由は、今は診断のログに出るだけで、Scene View には表示しません。
- Player には Picking の機能がありません。実行中のゲームで物を選ぶ処理は、利用者が作ります。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| 選択用の Pass の位置・深度・色 | `Assets/Omni/Core/Runtime/Sharders/RadialPickingPass.hlsl` | `OmniPickingVert`、`OmniPickingPickFrag`、`OmniPickingSelectionFrag`、`OmniPickingFacePlaneDepth` |
| GPU の結果の種類、候補から外す理由、候補 0 件の扱い | `Assets/Omni/Core/Editor/Overlay/OmniSelfCenteredRadialGpuPicker.cs` | `PickStatus`、`CandidateRejection`、`ResolveNoCandidateResult` |
| `Hit`・`Miss`・`Unavailable` の決め方と選択への反映 | `Assets/Omni/Core/Editor/Overlay/Logical/LinearReferenceMeshRenderer.cs` | `ResolveSelfCenteredRadialClick`、`ApplySelfCenteredClickResolution` |
| 輪郭の頂点の上限 | `Assets/Omni/Core/Editor/Viewport/OmniSelectionOutline.cs` | `HighDensityVertexLimit`(20000) |
| ホバー、中ボタンのドラッグ、輪郭の条件 | `DevelopmentDocs/SceneViewNavigation.md` | 「Pickingと選択」「操作」 |
| 選択の解除と UI の覆いの規則 | `DevelopmentDocs/OmniUniversalInvariants.md` | 「Picking と入力」 |

## 関連

- [Scene View(ユーザーガイド)](../02_UserGuide/scene-view.md): 操作の一覧
- [深度バッファと深度の精度](depth.md): 選択と表示が共有する深度
- [Fail Closed の方針](fail-closed.md): 確かめられない結果を成功にしない考え方
- [Unity 標準の描画との技術的な違い](differences-from-urp.md): 標準の Picking との違い
