# Scene View Radial Overlay

Scene View の Overlay から、その View のStandard／Radial表示とLogical視点を操作できる。

- 最上段の回転基準で、RMB lookのWorld／View基準を選ぶ。
- `RadialCamera`で`標準カメラ`を選ぶと、そのScene Viewは通常表示になる。RadialCameraを選ぶと、その設定を使ったRadial表示になる。
- RadialCamera欄の下には状態コメントを表示しない。現在の選択はボタン表示と各操作の有効／無効で確認する。
- RadialCameraを選んでいる間だけ、RadialCamera欄の下に次の項目を折り畳まずに表示する。`標準カメラ`のときはまとめて非表示にする。
  - `視点`ドロップダウン
    - `客観視点`：RadialCameraに指定したカメラの位置を圧縮基準にして、その圧縮空間をScene Viewの視点から確認する（比較表示。[RadialComparisonDisplay](../../../Docs/RadialComparisonDisplay.md)）。
    - `主観視点`：RadialCameraに指定したカメラの設定をScene Viewへ適用し、Scene View自身を基準に論理空間を見る。
  - `設定元のInspectorを開く`、`設定元カメラへ視点を合わせる`
  - `変形前`・`変形後`の表示方式と`対応点を結ぶ`。これらは比較表示の設定なので、`客観視点`のときだけ表示する。
- 座標欄には正本であるLogical位置と角度を表示する。有限な表示ProxyであるUnity Transform座標は表示しない。
- Overlayを非表示にするとStandard表示へ戻り、進行中の操作を終了する。このときLogical eye・視線方向・ピッチ・ヨー・zoomは保ち、画面のロールだけをUnity標準のworld-up基準へ正規化する。再表示すると正規化後の姿勢で、Logical位置、RadialCamera選択、RMB回転基準を保ったまま操作を再開する。
- Omni ManagerチェックボックスはOverlay内に残り、Managerウィンドウの表示状態と同期する。
- 複数のScene Viewは互いの選択状態を共有しない。
- Overlayの表示状態とView固有の状態は、対応するEditorの保存範囲で復元される。Unityがレイアウト復元中だけ強制非表示にした状態は、ユーザーがOverlayを閉じた状態として保存しない。

操作中の入力、フォーカス、状態復元は [SceneViewNavigation](../../../Docs/SceneViewNavigation.md)、比較対象と Picking は [RadialComparisonDisplay](../../../Docs/RadialComparisonDisplay.md)、調査・検証は [Verification](../../../Docs/Verification.md) を参照する。
