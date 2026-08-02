# Standard/Radial 比較表示 — 確定仕様と回帰防止メモ

Scene View の「Omni」オーバーレイにある `Standard` / `Radial` ドロップダウン（ワープ前後の
比較表示）の仕様書。実体は `Assets/Omni/Editor/Overlay/LogicalLinearReferenceMeshRenderer.cs`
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

---

## 確定した仕様（表示モードの意味論）

各セル内の「実物」は `RadialGlobalRenderSystem.Targets`/`.TerrainTargets` に登録された実際の
GameObject（GPUが実際にワープしている本体）を指す。

| Standard | Radial | 実物 | Standard側の表示 | Radial側の表示 |
|---|---|---|---|---|
| None | None | 表示 | なし | なし |
| Wireframe | None | **隠す** | ワープ前の輪郭（水色）をGPU直描き | なし |
| None | Wireframe | **隠す** | なし | ワープ後の輪郭（オレンジ）をGPU直描き |
| Shading | None | **隠す** | ワープ前のプロキシ（元Meshそのまま参照） | なし |
| None | Shading | **表示のまま**（プロキシは作らない） | なし | 実物＝Radial表示そのもの |
| Wireframe | Shading | **表示のまま** | 輪郭のみ | 実物＝Radial表示 |

**実物を隠すかどうかを決める唯一の条件は `RadialDisplayMode != Shading` である。**
Standard側の設定値は隠蔽判定に一切関与しない（`SyncSceneViewHiding`が見るのは
`state.RadialDisplayMode`だけ）。

---

## 壊してはいけない不変条件

1. **`Radial = Shading` はプロキシを作らない。**
   GPUが描く実物そのものがRadial表示なので、プロキシを足すと同じ絵を2枚重ねることになる。
   `DrawSide`の`case Shading`で`side != MeshSide.Radial`のときだけ`UpdateProxy`を呼んでいる箇所。

2. **実物の隠蔽は`RadialDisplayMode != Shading`で決まり、描画を打ち切る早期returnの経路でも
   維持され続ける。**
   `Radial = None`は「実物を隠せ」という表示指定そのものなので、「描くものが無いから」といって
   隠蔽まで戻すと指定を無視して実物が出てくる。このため後始末が2系統ある:
   - `RemoveAllProxiesOnly()` — プロキシだけ破棄、**隠蔽は維持**（「描くものが無い」経路用）
   - `RemoveAllProxiesAndRestoreRenderers()` — 隠蔽も戻す（モードから完全に抜けるとき専用）
   新しい早期returnを追加するときは、必ずどちらかを通すこと。

3. **隠蔽は`SceneVisibilityManager`を使い、`Renderer.forceRenderingOff`は使わない。**
   後者はカメラごとにスコープされない共有フラグで、Scene View用の隠蔽がGame Viewの影の
   計算等を通じて漏れる（元実装が実際に踏んだバグ）。プロキシ側（Game Viewから隠す用途）は
   逆に`forceRenderingOff`を使っている——これは常時Scene View以外のカメラでだけ`true`にし
   `endCameraRendering`で確実に戻しているので問題にならない。混同しないこと。

4. **描画対象は`Selection.gameObjects`ではなく`RadialGlobalRenderSystem.Targets`/
   `.TerrainTargets`である。** 選択は「選択中の輪郭を光らせる」「Connection Wireを選択中だけに
   絞る」「Standard/Radialが両方Noneのとき接続線だけ描くかどうかの判定」の3箇所にしか使わない。

5. **Wireframe表示とStandard=ShadingはCPU側で頂点ワープ・頂点コピーを行わない。**
   元のMesh・元のTransformをそのまま`Graphics.DrawMeshNow`／`MeshFilter.sharedMesh`へ渡す。
   Radial側のWireframeは`Hidden/Omni/RadialWireDebug`シェーダー（`RadialWarp.hlsl`をGPU頂点
   シェーダーで直接呼ぶ）でワープする。CPU側の頂点ワープ（`FillVertexPairs`、倍精度の
   `curve.TryMap`）が必要なのは、**選択中オブジェクトのShading輪郭表示とConnection Wireだけ**
   （`TryDrawTarget`の`needsVertexData`）。ここを条件外で毎フレーム全対象に対して行うと、
   回帰4と同じ症状（操作中のフレームレート低下）が再発する。

6. **`SkinnedMeshRenderer`など`MeshFilter`/`sharedMesh`を持たない対象は、
   描画側（`TryGetTarget`）と隠蔽側（`SyncSceneViewHiding`）で**同じ条件**で除外すること。**
   片方だけ除外すると「実物が消えたまま何も代わりに描かれない」バグになる。

7. **視錐台判定はワープ前・ワープ後の両方の境界で行う（`IsVisibleEitherWay`）。**
   片側だけで判定すると、強い圧縮がかかっているシーンで対象が丸ごと消える
   （元実装が実際に踏んだバグ）。

---

## アーキテクチャ概要（詳細はコード内コメント参照）

- 毎フレームの入口は`OnSceneGui`。早期returnの順序と、どの後始末を通すかは
  `LogicalLinearReferenceMeshRenderer.cs`冒頭のクラスdocと各メソッドのXMLコメントに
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
いない。変更後は必ず以下を手動確認する。

前提: 「基準カメラ」に有効な`RadialCamera`を持つカメラを選択。Radialマテリアル適用済みの
シーン（Oasis/Garden等）を開く。

1. 何も選択していない状態でStandard=Wireframe → **選択と無関係に**全Radial対象が描かれる。
2. Standard=Wireframe, Radial=None → 実物のシェーディングが消え、ワイヤーフレームだけ残る。
3. Standard=None, Radial=Shading → 実物がそのまま見える（プロキシなし、二重描画なし）。
4. 両方Noneに戻す → 画面から対象が消える（`Radial=None`は隠す指定なので実物は隠れたまま）。
   基準カメラを「シーンビュー(放射)」に戻すと隠蔽が解除される。
5. Game Viewを確認 → 比較表示のON/OFFで見た目（特に影）が変化しない。
6. 対象数の多いシーンでScene Viewをオービットしながら操作 → フレームレートが大きく落ちない。
7. スクリプト編集でドメインリロードを発生させる → Scene Viewからオブジェクトが消えたままに
   ならない。`Omni Linear Reference * Proxy`がHierarchyに溜まらない。
8. Terrainのあるシーンで保存 → `Terrain.drawHeightmap`が`true`に戻っている
   （シリアライズされる値のため、戻し忘れると「地形が消えたシーン」を保存してしまう）。
9. Connection Wireを有効化 → 選択中オブジェクトについてのみ、Standard-Radial間の対応頂点が
   線で結ばれる。
