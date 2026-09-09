# Standard/Radial 比較表示 — 確定仕様と回帰防止メモ

Scene View の「Omni」オーバーレイにある `Standard` / `Radial` ドロップダウン（ワープ前後の
比較表示）の仕様書。実体は `Assets/Omni/Editor/Overlay/Omni.Logical.LinearReferenceMeshRenderer.cs`
（描画本体）と `Assets/Omni/Editor/Overlay/OmniSceneOverlay.cs`（UI）。

元ネタは `G:\Unity\6.5\ScaleSpace\Assets\ScaleSpace\Editor\Overlay\ScaleLinearReferenceMeshRenderer.cs`
（System A 部分のみ移植。System B は `ScaleCamera`/`ScaleSpaceRenderObject`/`ScaleTransform` に
依存し、これらはOmniに存在しないため移植していない）。

**この機能は1セッション中に4回、症状が変わる形で壊れた。** 表面的な修正を重ねるほど根が深く
なるタイプの不具合だったため、何が起きたかを残す。同じ勘違いを踏まないための記録。

---

## これまでに起きた回帰（時系列）

| # | 症状 | 実際の原因 | 教訓 |
|---|---|---|---|
| 1 | ドロップダウンが「選べるが反映されない」 | 描画対象が `Selection.gameObjects` になっており、未選択なら即return。元実装は**選択と無関係に全Radial対象**を描く設計だった | 部分修正の前に、まず元実装を読むべきだった。表面的な症状から逆算した推測3回はすべて外れた |
| 2 | 両方Noneに戻しても表示が残る／`Radial=Wireframe`にすると実物と線が二重に出る | `Radial=Shading`のときプロキシを作っていた（GPUが描く実物そのものがRadial表示なので、作ると同じ絵を2枚重ねる）。実物の隠蔽条件も`anyActive`ベースで、`Radial=None`＝「隠せ」という表示指定そのものになっていなかった | 「たぶんこうだろう」の実装ではなく、元実装のコメントに書かれている**意味論**（`Radial=Shading`はプロキシを作らない、等）を1行ずつ移す必要があった |
| 3 | 基準カメラボタンが有効なRadialCameraを持つカメラを「一覧外」と誤表示 | `controller.Changed`を経由しない外部状態変化（RadialCameraの有効/無効切替等）にUIが追従していなかった | Editor UIの「表示中の値」は、値の出どころがイベント購読の対象外だと簡単に古びる。ポーリングでの自己修復を入れた |
| 4 | Standard/Radialを有効にするとScene View操作中のフレームレートが極端に低下（元のScaleSpaceプロジェクトでは滑らか） | 対象数の多さそのものではなく、**GPUなら頂点シェーダーで並列に行うワープを、CPU・単一スレッド・倍精度で頂点ごとにやり直していた**こと。元実装にも同じ構造はあるが、対象数が数百件規模でしか検証されておらず、Omniの実シーン（Garden: 4007件、Oasis: 1930件）はその3〜6倍だった | 「元実装と同じ構造だから重い」で終わらせず、GPU/CPUの役割分担まで踏み込んで初めて解決した。ユーザー自身の最初の見立て（GPU/CPUの違い）が最終的に正しかった |
| 5 | `Standard=Shading`が表示はされるが**真っ黒**（`52b02f1`で発生） | 回帰4の対策として`Graphics.DrawMeshNow`+`Material.SetPass(0)`の即時描画へ寄せたが、この経路には**URPのライト定数が一切束縛されない**。`_MainLightPosition`/`_MainLightColor`は誰も設定しておらず、環境光SH（`unity_SHAr`〜）は`UnityPerDraw` CBUFFERなので`Shader.SetGlobal*`では届かず、Forward+のクラスタバッファも未バインド、ライト関連キーワードも全てOFF | 「暗い＝ライティングの問題」ではない。**シーンのライトをいくら増やしても直らない**時点で、光源側ではなく描画経路側を疑うべきだった。URPのLitパスは、URPが用意した描画コンテキストの外では原理的に成立しない |
| 6 | `Standard=None`かつ`Radial=None`で対象が消えず、実物が普通に表示される（`52b02f1`で発生） | 回帰5と同じコミットで隠蔽条件に`(standardActive || radialActive) &&`が足された。「両方Noneなら復元」は一見安全側に見えるが、`Radial=None`は**「実物を出すな」という表示指定そのもの**なので、指定を無視することになる | 同じファイルの`RemoveAllProxiesOnly`のXMLコメントが当時からこの意味論を正しく書いていた。**コードとコメントが食い違ったまま入った変更**であり、レビュー時にコメントを読んでいれば気付けた |

---

## 確定した仕様（表示モードの意味論）

各セル内の「実物」は `RadialGlobalRenderSystem.Targets`/`.TerrainTargets` に登録された実際の
GameObject（GPUが実際にワープしている本体）を指す。

| Standard | Radial | 実物 | Standard側の表示 | Radial側の表示 |
|---|---|---|---|---|
| None | None | **隠す** | なし | なし（対象が1つも映らない） |
| Wireframe | None | **隠す** | ワープ前の輪郭（水色）をGPU即時描画 | なし |
| None | Wireframe | **隠す** | なし | ワープ後の輪郭（オレンジ）をGPU即時描画 |
| Shading | None | **隠す** | ワープ前の位置に元マテリアルのプロキシ（URP通常描画） | なし |
| None | Shading | 表示 | なし | 実物のURP通常描画がそのままRadialの絵 |
| Wireframe | Shading | 表示 | 輪郭をGPU即時描画 | 実物のURP通常描画 |
| Shading | Shading | 表示 | ワープ前の位置にプロキシ | 実物のURP通常描画 |

**実物を隠す条件は `RadialDisplayMode != Shading` である。** 判断材料はRadial側の表示モード
だけで、Standard側は関係しない。

- `Radial = Shading` は「実物のURP描画そのものをRadial側の絵として使う」という指定なので隠さない。
  ここでプロキシを作ると同じ絵を2枚重ねる（回帰2）。
- `Radial = None` / `Radial = Wireframe` はどちらも「実物を出すな」という表示指定なので隠す。
- したがって**両方 `None` は「対象が1つも映らない」が正しい状態**（背景・グリッド・ギズモは残る）。
  ここに `StandardDisplayMode != None ||` を足すと回帰6が再発する。
- 接続線だけを有効にした場合も同じ条件に従う（`Radial = None` なら実物は隠れたまま、
  黒い背景に接続線だけが出る）。

Game Viewの通常Rendererには影響しない。

---

## 壊してはいけない不変条件

1. **Shading本体は絶対に即時描画しない。両側ともURPの通常描画に載せる。**
   `Material.SetPass(0)`+`Graphics.DrawMeshNow`でLitパスを走らせると、URPのライト定数が
   1つも束縛されていないので**必ず真っ黒になる**（回帰5）。Radial側は実物のURP描画そのもの、
   Standard側は`EnsureStandardProxy`が置くプロキシGameObjectが担当する。

   Standardプロキシは**元マテリアルをそのまま**使い、`MaterialPropertyBlock`へ
   `RadialGlobalRenderSystem.WriteIdentityWarpParameters`で恒等ワープ（`Mode = -1`）を書いて
   ワープを止める。`_RadialGlobal_*`は`RadialInject.hlsl`の専用CBUFFER（`UnityPerMaterial`では
   ない）にあるのでMPBのper-instance上書きが効く。URP/Litへ色とテクスチャだけ移し替えた
   代替材は使わない——ShaderGraphや手書きシェーダーの見た目が再現できないため。

   恒等MPBと`RadialGlobalRenderSystem.SetWarpExcluded`は**必ず対で**使う。`RefreshTargets`は
   シーン中の全Rendererをマテリアルだけで判定するので、除外しないとプロキシが対象に入り、
   `beginCameraRendering`がワープ値を上書きしてプロキシが実物へ重なる。

   なおプロキシの増減は`duringSceneGui`（＝そのフレームのカメラ描画が終わった後）で起きるため、
   増減したフレームは`sceneView.Repaint()`をもう1回要求する。これが無いと、標準をShadingに
   した直後に「マウスを動かすまで何も出ない」状態になる。

2. **実物の隠蔽は`Radial != Shading`のときだけ行う。Standard側は判断材料にしない。**
   Game Viewには漏れない。早期returnでも `SyncSceneViewHiding` を先に通し、プロキシだけを
   破棄する（`RemoveAllProxiesOnly`。隠蔽まで戻すと`Radial = None`の指定を無視することになる）。

3. **隠蔽は`SceneVisibilityManager`を使い、`Renderer.forceRenderingOff`は使わない。**
   後者はカメラごとにスコープされない共有フラグで、Scene View用の隠蔽がGame Viewの影の
   計算等を通じて漏れる（元実装が実際に踏んだバグ）。プロキシ側（Game Viewから隠す用途）は
   逆に`forceRenderingOff`を使っている——これは常時Scene View以外のカメラでだけ`true`にし
   `endCameraRendering`で確実に戻しているので問題にならない。混同しないこと。

4. **描画対象は`Selection.gameObjects`ではなく`RadialGlobalRenderSystem.Targets`/
   `.TerrainTargets`である。** 選択は「選択中の輪郭を光らせる」「Connection Wireを選択中だけに
   絞る」「Standard/Radialが両方Noneのとき接続線だけ描くかどうかの判定」の3箇所にしか使わない。

5. **WireframeとShading本体はCPU側で頂点ワープ・頂点コピーを行わない。**
   元のMesh・元のTransformをそのまま渡す。Wireframeは専用シェーダーで`Graphics.DrawMeshNow`、
   Shadingはプロキシの`MeshFilter.sharedMesh`へ元Meshを差すだけ。CPU側の頂点ワープ
   （`FillVertexPairs`、倍精度の`curve.TryMap`）が必要なのは、**選択中オブジェクトの補助輪郭表示と
   Connection Wireだけ**（`TryDrawTarget`の`needsVertexData`）。ここを全対象へ拡張すると
   回帰4と同じフレームレート低下が再発する。

   `MaxVerticesPerObject`/`MaxVerticesPerFrame`はこのCPU頂点処理の予算なので、
   CPU頂点処理を伴わない`EnsureStandardProxy`は予算判定より**前**に通す。予算で切ると、
   視点を動かすたびに切り口がずれてプロキシのGameObjectが毎フレーム破棄・再生成される。

6. **`SkinnedMeshRenderer`など`MeshFilter`/`sharedMesh`を持たない対象は、
   描画側（`TryGetTarget`）と隠蔽側（`SyncSceneViewHiding`）で**同じ条件**で除外すること。**
   片方だけ除外すると「実物が消えたまま何も代わりに描かれない」バグになる。

7. **視錐台判定はワープ前・ワープ後の両方の境界で行う（`IsVisibleEitherWay`）。**
   片側だけで判定すると、強い圧縮がかかっているシーンで対象が丸ごと消える
   （元実装が実際に踏んだバグ）。

---

## アーキテクチャ概要（詳細はコード内コメント参照）

- 毎フレームの入口は`OnSceneGui`。早期returnの順序と、どの後始末を通すかは
  `Omni.Logical.LinearReferenceMeshRenderer.cs`冒頭のクラスdocと各メソッドのXMLコメントに
  理由つきで書いてある。
- `Event.current.type == EventType.Repaint`のときだけ実際の走査・描画を行う
  （`duringSceneGui`は1フレームにLayout/Repaint/MouseMove等で何度も呼ばれるため）。
- 候補収集（`DrawComparisons`）はオブジェクト単位（頂点単位ではない）なので、通常のGPUワープ
  描画と同オーダーのコストに収まる。対象数がさらに増えた場合はここが次のボトルネックになりうる
  （`TryGetWarpedBounds`の結果を基準カメラ・カーブが変わらない限りキャッシュする、等の余地が
  残っている。未着手）。
- 新規シェーダー`RadialWireDebug.shader`は`"RenderPipeline"="UniversalPipeline"`タグを
  意図的に付けていない。`Graphics.DrawMeshNow`+`material.SetPass(0)`というimmediate-mode
  描画は、このプロジェクトでもUnity本体のコアRPパッケージでもレガシー形式のシェーダーでしか
  使われた前例が無いため。

---

## 検証手順（自動テスト無し。手動で以下を確認する）

このEditor機能はScene View・SceneVisibilityManager・GameObjectのライフサイクルに深く依存して
おり、`Omni.Manager.Tests`（`Omni.Editor`アセンブリを参照していない）の枠組みでは自動化できて
いない。上の不変条件のうち「どの経路を使うか」だけは
`UpstreamContractTests.SceneViewComparison_UsesGpuForWireframeAndShading`がソースを**文字列として**
読んで固定しているが、これは経路の入れ替わりを検出するだけで見た目は保証しない。
変更後は必ず以下を手動確認する。

前提: 「基準カメラ」に有効な`RadialCamera`を持つカメラを選択。Radialマテリアル適用済みの
シーン（Oasis/Garden等）を開く。

1. 何も選択していない状態でStandard=Wireframe → **選択と無関係に**全Radial対象が描かれる。
2. Standard=Wireframe, Radial=None → 実物のシェーディングが消え、GPUワイヤーフレームだけ残る。
3. Standard=None, Radial=Shading → 実物のURP描画がそのまま表示される（二重描画なし）。
4. **両方Noneに戻す → 対象が1つも映らなくなる**（背景・グリッドだけが残る）。接続線だけを
   有効にした場合も実物は隠れたままで、黒い背景に接続線だけが出る。
5. **Standard=Shading, Radial=None → ワープ前の位置に、実物と同じマテリアルで色が付いて表示される。**
   `Directional Light`を回すと陰影が追従する。真っ黒なら即時描画へ戻っている（回帰5）。
6. Standard=Shading, Radial=Shading → ワープ前・ワープ後が両方見え、どちらも正しく陰影が付く。
7. Game Viewを確認 → 比較表示のON/OFFで見た目（特に影）が変化しない。
   `Omni Standard Reference Proxy *`がHierarchyに現れない。
8. 対象数の多いシーンでScene Viewをオービットしながら操作 → フレームレートが大きく落ちない。
9. スクリプト編集でドメインリロードを発生させる → Scene Viewからオブジェクトが消えたままに
   ならない。プロキシがHierarchyに溜まらない。
10. Terrainのあるシーンで保存 → `Terrain.drawHeightmap`が`true`に戻っている
    （シリアライズされる値のため、戻し忘れると「地形が消えたシーン」を保存してしまう）。
11. Connection Wireを有効化 → 選択中オブジェクトについてのみ、Standard-Radial間の対応頂点が
    線で結ばれる。
12. **基準カメラモード＋比較表示中にOmniオーバーレイを非表示にする → 実物の隠蔽・プロキシ・
    輪郭・接続線が全て消え、通常のUnity描画に戻る**（2026-09、`OmniViewState.OverlayHidden`
    追加時に対応）。再表示すると直前の比較表示設定へ復帰する。`RemoveAllProxiesAndRestoreRenderers`
    経由で戻すため、`Omni Standard Reference Proxy *`がHierarchyに残らないことも確認する。
