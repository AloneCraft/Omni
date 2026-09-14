# Scene View Radial Overlay

## 操作

Perspective の Scene View では、Omni Overlay の次の2項目を使用する。

- `RadialCamera`: シーン内の `RadialCamera` を設定元として1台選ぶ。
- `Scene Viewで探索`: 圧縮基準を切り替える。

選択肢にはロード済みの通常シーンにある `RadialCamera` を表示する。対応する
`Camera.enabled` や GameObject の active 状態は利用条件に含めないため、Game Viewを描画しない
設定確認用カメラも選択できる。同名オブジェクトは、カメラ名の後ろに
`シーン名 › Hierarchyパス` を表示して区別する。メニューは階層サブメニューにせず、全候補を
フラットに表示する。

新しいScene Viewを開いたときは、候補を次の順で評価して最初の設定元を一度だけ選ぶ。

1. `RadialCamera.Scene View Selection Priority` が高いもの
2. 同じ優先度ならHierarchyのルートに近いもの
3. 同じ深さなら先にロードされたSceneにあるもの
4. 同じSceneならHierarchy上で上にあるもの

デバッグ用RadialCameraには、通常のゲーム用カメラより大きい優先度を設定する。この値は
初期選択だけに使い、Cameraの有効化、Game Viewの描画順、Radial設定には影響しない。一度選択した後に
優先度を変えても自動追従しない。ユーザーが別カメラまたは未選択を選んだ場合と、選択先が失効した場合も
別候補を勝手に選ばない。

圧縮方式、S、R、論理 near/far、View Scale は選択した `RadialCamera` から描画のたびに読む。
Overlay内にはこれらの編集値を複製しない。値を変更すると、そのカメラを参照する各Scene Viewの
次の描画へ反映される。

## Scene Viewで探索: ON

- 設定元: 選択した `RadialCamera`
- 圧縮基準: 操作中のScene View自身の論理位置
- 観察視点と投影: 操作中のScene View

Scene Viewごとの隠しアンカーは描画用の一時状態であり、選択した実カメラのTransform、
Logical Transform、`RadialCamera`設定を書き換えない。Scene Viewの移動・回転・フォーカス操作は
他のScene Viewへ伝播しない。

## Scene Viewで探索: OFF

- 設定元: 選択した `RadialCamera`
- 圧縮基準: 選択した実カメラ本体の論理位置
- 観察視点と投影: 操作中のScene View

圧縮を無効にせず、実カメラを中心に変形した形状を独立したScene Viewから観察する。
実カメラが移動すると圧縮中心も追従する。頂点変形後の深度は描画中Scene Viewの投影行列で
算出し、設定元カメラの投影・深度を遮蔽判定へ流用しない。

## 標準Scene Viewへの退避

次の場合、そのScene ViewだけがUnity標準描画へ戻る。

- `RadialCamera`が未選択
- 選択先が削除、アンロード、または`RadialCamera`無効化により失効
- そのScene ViewのOmni Overlayを非表示

失効時に別カメラを自動選択しない。Overlayの非表示では選択とON/OFFを保持し、再表示時に
有効なら復元する。非表示状態はOverlayの折りたたみとは区別する。論理位置をUnity座標へ
有限変換できない場合はNaNやInfinityを書き込まず、直前の有限な表示Proxyを維持する。

## 複数Scene Viewと保存範囲

選択したカメラ、ON/OFF、Overlay表示状態、探索・観察位置はScene Viewごとに分離する。
設定元とON/OFFはScene ViewのEntity IDをキーにEditor Sessionへ保存する。同じ
`RadialCamera`を複数Viewで選べるが、共有されるのはその実カメラの設定変更だけである。
Scene View同士の探索状態、最後の描画View、最後に操作したViewは圧縮基準にしない。

旧実装の選択状態は永続化されていなかったため、コード再読み込みをまたぐ移行元データは存在しない。
復元できない旧 `Scene View (Log)` 状態は未選択の標準表示となり、シーンへカメラを追加したり
実カメラ設定へ書き込んだりしない。新規状態のON/OFF既定値はONである。

## Overlayの配置

- `RMB回転基準` はスクロール領域の外に置き、Overlayの最上段に常時表示する。
- `RadialCamera` と `Scene Viewで探索` はPerspective表示の主要操作として続けて配置する。
- ON/OFF状態が判別できるよう、チェック枠を大きく明るくし、ON時は青色で表示する。
- `Omni Manager` はチェック項目だけを表示し、「閉じています」などの重複した状態文は表示しない。
- `操作・表示設定` にはナビゲーション、グリッド、視点編集を置く。Clipping Planesと
  論理Near/Farの参照表示は置かず、値は設定元RadialCameraのInspectorで確認・編集する。

## 制約

- 探索には設定元の `RadialCamera` が必要。
- 同じ `RadialCamera` を参照するViewには、そのカメラの設定変更が共有される。
- あるScene Viewの探索中心を別Scene Viewから観察する機能は持たない。
- Orthographic Scene Viewは既存の対数グリッド経路を使用する。
