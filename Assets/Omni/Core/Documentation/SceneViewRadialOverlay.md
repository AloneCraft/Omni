# Scene View Radial Overlay

Scene View の Overlay から、その View のStandard／Radial表示とLogical視点を操作できる。

- 最上段の回転基準で、RMB lookのWorld／View基準を選ぶ。
- `RadialCamera`で`標準カメラ`を選ぶと、そのScene Viewは通常表示になる。RadialCameraを選ぶと、その設定を使ったRadial表示になる。
- Scene Viewを開いたときの`RadialCamera`の既定は、候補のうち優先順位の最も高いものである。実際に描画されるCameraを先にし、その中でGame Viewと同じく`depth`の大きいものを選ぶ（同じ`depth`ではHierarchyの浅い順、先に読み込んだScene、Hierarchyの上の順）。同時に視点は`主観`にする。選んでいたCameraが破棄された（Sceneを開き直した等）ときは、次の候補から同じ規則で選び直す。無効化されただけのCameraや、利用者が明示した`標準カメラ`は、勝手に選び直さない。
- RadialCameraが読み込み済みSceneに1台も無いときは、そのSceneは対数では描けず標準描画で表示する。このときOverlayの`RadialCamera`欄の下に理由と`プロジェクト全体を対数レンダリングへ（Omni Manager）`ボタンを出す。ボタンはOmni Managerを開き、対象範囲を`プロジェクト全体`にして、`プロジェクト全体`と`対数レンダリング`のラジオを枠で示す。切替そのものは利用者がManagerで選ぶまで実行しない。
- RadialCameraの候補は、読み込み済みSceneのCameraのうち`RadialCamera`が有効なものである。Omni Managerの「RadialCameraを自動で付ける」が付けた`RadialCamera`は`DontSaveInEditor`を持ち`FindObjectsByType<RadialCamera>`に出ないため、候補の列挙は`RadialCamera.FindAll`（Cameraを経由する）で行う。
- RadialCamera欄の下には状態コメントを表示しない。現在の選択はボタン表示と各操作の有効／無効で確認する。
- RadialCameraを選んでいる間だけ、RadialCamera欄の下に次の項目を折り畳まずに表示する。`標準カメラ`のときはまとめて非表示にする。
  - `視点`ドロップダウン
    - `客観`：RadialCameraに指定したカメラの位置を圧縮基準にして、その圧縮空間をScene Viewの視点から確認する（比較表示。[RadialComparisonDisplay](../../../DevelopmentDocs/RadialComparisonDisplay.md)）。
    - `主観`：RadialCameraに指定したカメラの設定をScene Viewへ適用し、Scene View自身を基準に論理空間を見る。
  - `設定元Inspector` は、指定している RadialCamera の独立 Inspector を開閉する。ウィンドウの × で閉じてもチェックが外れる。
  - `位置を同期` は、Scene View の目の位置を毎フレーム設定元カメラへ合わせる。Play 中も追従し、見回しや XYZ 視点ギズモで向きを変えられる。設定は Scene View ごとに Editor セッション内で復元する。
    - 3列比較の対数カメラを設定元に選んでいる場合は、位置同期のON／OFFで論理 Near、対数写像の倍率、透視投影の Near／Far が切り替わらない。主観の写像中心は Scene View の目に追従する。
  - `向きを合わせる` は、その時点の設定元カメラの向きと縦画角へ一度だけ合わせる。設定元が Orthographic の場合は向きだけ合わせる。
  - 標準マテリアルが残っているときの警告と、`プロジェクト全体を対数レンダリングへ（Omni Manager）`・`対象を選択`ボタン。
  - `変形前`・`変形後`の表示方式と`対応点を結ぶ`。これらは比較表示の設定なので、`客観`のときだけ表示する。
- 座標欄には正本であるLogical位置と角度を表示する。有限な表示ProxyであるUnity Transform座標は表示しない。
- Overlayを非表示にするとStandard表示へ戻り、進行中の操作を終了する。このときLogical eye・視線方向・ピッチ・ヨー・zoomは保ち、画面のロールだけをUnity標準のworld-up基準へ正規化する。再表示すると正規化後の姿勢で、Logical位置、RadialCamera選択、RMB回転基準を保ったまま操作を再開する。
- Omni ManagerチェックボックスはOverlay内に残り、Managerウィンドウの表示状態と同期する。
- 複数のScene Viewは互いの選択状態を共有しない。
- Overlayの表示状態とView固有の状態は、対応するEditorの保存範囲で復元される。Unityがレイアウト復元中だけ強制非表示にした状態は、ユーザーがOverlayを閉じた状態として保存しない。

操作中の入力、フォーカス、状態復元は [SceneViewNavigation](../../../DevelopmentDocs/SceneViewNavigation.md)、比較対象と Picking は [RadialComparisonDisplay](../../../DevelopmentDocs/RadialComparisonDisplay.md)、調査・検証は [Verification](../../../DevelopmentDocs/Verification.md) を参照する。
