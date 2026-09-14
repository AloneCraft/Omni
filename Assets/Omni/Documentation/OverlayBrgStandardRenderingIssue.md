# Scene View のオーバーレイ切替と安全域境界で発生した描画不整合

## 問題

対数（Radial）描画中に Omni オーバーレイを非表示にして Unity 標準描画へ切り替えると、画面上のオブジェクトが移動して見えた。特に LogicalOriginalTransform シーンでは、近距離の球とキューブが右へずれ、遠距離の球との相対位置が崩れた。

要求仕様は次のとおり。
- オーバーレイ表示中は対数描画を使う。
- オーバーレイ非表示中は Unity 標準描画を使う。
- 切替時に論理カメラ座標・論理オブジェクト座標を原点へ戻さない。
- 安全域外では Unity の float 精度低下による見た目の崩れを許容する。
- 再表示時は同じ論理座標から対数描画へ復帰する。
- 非表示時はヨーを維持し、ピッチとロールを 0 に戻す。
- 安全域境界面より手前のオブジェクトは着色せず、奥のオブジェクトだけを半透明面と合成する。

## 原因

描画経路が次の状態になっていた。
1. オーバーレイ非表示で OverlayHidden が有効になり、対数カメラの共有パケットが無効になる。
2. BRG の論理インスタンス側には _RadialGlobal_UseRadialTransform = 1 が残る。
3. BRG シェーダーが論理頂点変換を継続する。
4. カメラパケットが無効なため、論理頂点変換に必要なカメラ位置の平行移動が入らない。
5. 回転と投影だけが適用され、カメラ位置分の差が画面上のずれになる。

これは論理座標の移動ではなく、BRG のインスタンス状態とカメラ状態の不一致による投影計算の不具合だった。オーバーレイ非表示は描画モードの変更であり、論理座標の変更ではない。カメラ X=2m の再現シーンでは、近距離オブジェクトほどずれが大きく、遠距離オブジェクトでは同じ 2m の影響が相対的に小さく見える。

追加調査では、次の2件も別の不整合として確認した。

### 姿勢と境界モードの不一致

オーバーレイ非表示処理は Scene View の回転を意図的に保持していたため、対数表示中のピッチとロールが Unity 標準表示へ残っていた。また境界面・境界線・グリッドと Renderer 抑制は、現在の表示状態ではなく保存値の SceneViewMode を直接参照していた。したがってオブジェクトが標準描画へ戻っても境界だけが Radial 投影と Radial 深度を使い、安全域内の球へ境界面の色が誤合成された。

### 境界面の見た目と深度の不一致

境界面の頂点は CPU で Radial 写像され、その写像済み頂点から三角形をラスタライズしていた。一方、fragment shader は未写像頂点を補間した位置へ Radial 写像をもう一度適用し、その結果から SV_Depth を生成していた。

非線形写像では `Map(Interpolate(logical))` と `Interpolate(Map(logical))` は一致しない。斜め視点では画面に描かれた境界面と深度判定が参照する面が分離し、境界面の奥にあるオブジェクトが ZTest をすり抜けて面色に染まらなかった。

## 対策

### BRG シェーダー

RadialInject.hlsl のBRG経路で、論理変換を使う条件を次の組み合わせにした。
- 論理インスタンスの変換フラグが有効である。
- BRG のカメラパケットも有効である。

カメラパケットが無効な Scene View では、インスタンス共有データを変更せず、Unity の標準 Object/View/Projection 行列へ戻る。Forward、Depth、Picking が同じカメラ単位の状態を使うため、手前に見えるオブジェクトを Picking しながら、Scene View の標準描画と Game View の対数描画を同時に維持できる。Legacy 経路も同じ実効カメラ状態へ揃える。

### Scene View の状態切替

オーバーレイを非表示にする直前に固定小数点の論理 eye を保存し、現在の前方向を XZ 平面へ射影してヨーだけの水平姿勢を作る。真上・真下を向いている場合は右方向からヨーを復元する。水平化後の回転と cameraDistance から論理 pivot を再構築するため、姿勢を変えても eye は公転しない。再表示時は水平姿勢を維持する。

安全域外でも論理座標をクランプせず、float に変換できる範囲はそのまま Unity へ渡す。Unity 標準描画での精度低下は許容するが、固定小数点の正本は変更しない。

### 境界表示の実効モード

境界面、境界線、グリッド、far clip 要求、Renderer 抑制、ギズモロックは、保存値の SceneViewMode ではなく共通の実効モードを参照する。Radial が実効になるのは、Radial 設定であり、比較表示ではなく、オーバーレイが表示中で、対象カメラの有効な対数描画コンテキストを解決できる場合だけである。

オーバーレイ非表示中は境界表示自体を残したまま、オブジェクトと同じ Unity 標準座標・投影・深度へ戻す。これにより、安全域内のオブジェクトへ奥側の境界面が誤合成されない。

### 境界面の深度

RadialBoundaryFace.shader は、CPU写像済みの頂点でラスタ位置を作り、未写像のraw位置を透視補正付きでfragmentへ復元する。fragmentでは `RadialMapRelativeExponent` を画素ごとに再評価する。シーン描画で実際に使われた投影はCamera復元前に同じScene ViewのRepaintへ渡し、境界固有の観察Viewと組み合わせた単一の `_BoundaryVP` をvertexとfragmentの両方で使用する。

`SV_Depth` はシーン深度と同じGPU規約の比較値を出力する。`ZWrite Off` のため境界面自身は深度バッファを更新しない。

これにより見た目と深度が同じ近似三角形を参照し、境界面より手前のピクセルは元色、奥のピクセルは SrcAlpha / OneMinusSrcAlpha の半透明合成になる。境界面と交差するオブジェクトもピクセルごとの深度で部分的に合成される。

### 再発防止

実 Scene View を使う verify-overlay-brg 検証を追加した。この検証は次を自動で確認し、最後に開始時の視点・表示状態・BRG状態へ復元する。
- BRG の対数表示
- BRG の標準表示
- 通常 Renderer の標準表示
- 標準表示から対数表示へ戻した状態
- 安全域外（50,000,000 / -20,000,000 / 30,000,000）での座標保持
- Game カメラへの表示切替漏れ
- 傾いたRadial表示から標準表示へ切り替えたときの水平化
- 再表示後も水平姿勢を維持すること
- Legacy / BRG の斜め視点で、境界面の奥だけが着色され手前は着色されないこと

## 検証結果

verify-overlay-brg の結果:
- BRG 標準表示と通常 Renderer 標準表示: 画素差分 0
- Game カメラの表示: 画素差分 0
- 近距離: `(pitch, yaw, roll) = (18, 267, 11)` から非表示時 `(0, 267, 0)` へ水平化し、再表示後も `(0, 267, 0)` を維持
- 安全域外: 同じ姿勢遷移を行い、論理 eye `(50000000, -20000000, 30000000)` を維持
- 近距離・安全域外とも論理カメラ座標と論理オブジェクト座標は不変
- 関連 EditMode テスト: 155 passed / 0 failed / 0 skipped

斜め視点の境界面 GPU 1 件フィルタ結果:
- `Brg.InsideBehindOblique`: 奥を合成、最大誤差 1/255
- `Brg.InsideFrontOblique`: 手前を非合成、最大誤差 0/255
- `Legacy.InsideBehindOblique`: 奥を合成、最大誤差 0/255
- `Legacy.InsideFrontOblique`: 手前を非合成、最大誤差 0/255

画像証跡は `Temp/OverlayFix` と `Temp/InteractionStages/BoundaryGpuScenarioFilter` に出力する。境界シナリオは S03 を加算ロードし、検証後に S03 だけを閉じるため、作業中のシーンを保存・クローズしない。

実行コマンド:

    powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Tools\Invoke-OmniOpenEditorCommand.ps1 -Command verify-overlay-brg -TimeoutSeconds 180
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Tools\Invoke-OmniOpenEditorCommand.ps1 -Command run-overlay-brg-regression-tests -TimeoutSeconds 240
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Tools\Invoke-OmniGalaxyExternalInput.ps1 -Command verify-sceneview:InteractionStageBoundaryGpu.Scenario.Brg.InsideBehindOblique -TimeoutSeconds 240
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Tools\Invoke-OmniGalaxyExternalInput.ps1 -Command verify-sceneview:InteractionStageBoundaryGpu.Scenario.Brg.InsideFrontOblique -TimeoutSeconds 240
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Tools\Invoke-OmniGalaxyExternalInput.ps1 -Command verify-sceneview:InteractionStageBoundaryGpu.Scenario.Legacy.InsideBehindOblique -TimeoutSeconds 240
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Tools\Invoke-OmniGalaxyExternalInput.ps1 -Command verify-sceneview:InteractionStageBoundaryGpu.Scenario.Legacy.InsideFrontOblique -TimeoutSeconds 240
