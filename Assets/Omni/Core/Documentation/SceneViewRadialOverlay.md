# Scene View Radial Overlay

Scene View の Overlay から、その View のStandard／Radial表示とLogical視点を操作できる。

- 最上段の回転基準で、RMB lookのWorld／View基準を選ぶ。
- `RadialCamera`で`標準カメラ`を選ぶと、そのScene Viewは通常表示になる。RadialCameraを選ぶと、その設定を使ったRadial表示になる。
- RadialCameraの候補は、読み込み済みSceneのCameraのうち`RadialCamera`が有効なものである。Omni Managerの「RadialCameraを自動で付ける」が付けた`RadialCamera`は`DontSaveInEditor`を持ち`FindObjectsByType<RadialCamera>`に出ないため、候補の列挙は`RadialCamera.FindAll`（Cameraを経由する）で行う。
- RadialCamera欄の下には状態コメントを表示しない。現在の選択はボタン表示と各操作の有効／無効で確認する。
- RadialCameraを選んでいる間だけ、RadialCamera欄の下に次の項目を折り畳まずに表示する。`標準カメラ`のときはまとめて非表示にする。
  - `視点`ドロップダウン
    - `客観`：RadialCameraに指定したカメラの位置を圧縮基準にして、その圧縮空間をScene Viewの視点から確認する（比較表示。[RadialComparisonDisplay](../../../Docs/RadialComparisonDisplay.md)）。
    - `主観`：RadialCameraに指定したカメラの設定をScene Viewへ適用し、Scene View自身を基準に論理空間を見る。
  - `設定元のInspectorを開く`
  - `カメラと同期`ドロップダウン（`なし` / `相対位置を同期` / `絶対位置と角度を同期`）
    - `なし`：Scene Viewを設定元カメラに連動させない。
    - `相対位置を同期`：選んだ時点のScene Viewの位置を保ち、設定元カメラが動いた分だけScene Viewも同じ量だけ動く（Play中も追従する。カメラを外から客観的に見られる）。向きは変えないので、XYZ視点ギズモで向きを変えて変形を確認できる。
    - `絶対位置と角度を同期`：毎フレーム、Scene Viewの位置・向き・縦画角を設定元カメラへ合わせる。この間のScene Viewは設定元カメラに固定され、視点操作（MMBパン・Alt+LMBオービット・RMB見回し／飛行・ホイール・F・視点編集の補助ボタン）は受け付けない。操作しようとすると、動かせない理由と解除方法（`カメラと同期`を`なし`か`相対位置を同期`にする）をScene Viewの通知とOverlayの案内で示す。手動で視点を動かしたいときは`相対位置を同期`を使う。
  - 標準マテリアルが残っているときの警告と、`Omni Managerで切り替える`・`対象を選択`ボタン。
  - `変形前`・`変形後`の表示方式と`対応点を結ぶ`。これらは比較表示の設定なので、`客観`のときだけ表示する。
- 座標欄には正本であるLogical位置と角度を表示する。有限な表示ProxyであるUnity Transform座標は表示しない。
- Overlayを非表示にするとStandard表示へ戻り、進行中の操作を終了する。このときLogical eye・視線方向・ピッチ・ヨー・zoomは保ち、画面のロールだけをUnity標準のworld-up基準へ正規化する。再表示すると正規化後の姿勢で、Logical位置、RadialCamera選択、RMB回転基準を保ったまま操作を再開する。
- Omni ManagerチェックボックスはOverlay内に残り、Managerウィンドウの表示状態と同期する。
- 複数のScene Viewは互いの選択状態を共有しない。
- Overlayの表示状態とView固有の状態は、対応するEditorの保存範囲で復元される。Unityがレイアウト復元中だけ強制非表示にした状態は、ユーザーがOverlayを閉じた状態として保存しない。

操作中の入力、フォーカス、状態復元は [SceneViewNavigation](../../../Docs/SceneViewNavigation.md)、比較対象と Picking は [RadialComparisonDisplay](../../../Docs/RadialComparisonDisplay.md)、調査・検証は [Verification](../../../Docs/Verification.md) を参照する。
