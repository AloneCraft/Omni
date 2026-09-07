# Scene View のオーバーレイ非表示時に発生した BRG 描画ずれ

## 問題

対数（Radial）描画中に Omni オーバーレイを非表示にして Unity 標準描画へ切り替えると、画面上のオブジェクトが移動して見えた。特に LogicalOriginalTransform シーンでは、近距離の球とキューブが右へずれ、遠距離の球との相対位置が崩れた。

要求仕様は次のとおり。
- オーバーレイ表示中は対数描画を使う。
- オーバーレイ非表示中は Unity 標準描画を使う。
- 切替時に論理カメラ座標・論理オブジェクト座標を原点へ戻さない。
- 安全域外では Unity の float 精度低下による見た目の崩れを許容する。
- 再表示時は同じ論理座標から対数描画へ復帰する。

## 原因

描画経路が次の状態になっていた。
1. オーバーレイ非表示で OverlayHidden が有効になり、対数カメラの共有パケットが無効になる。
2. BRG の論理インスタンス側には _RadialGlobal_UseRadialTransform = 1 が残る。
3. BRG シェーダーが論理頂点変換を継続する。
4. カメラパケットが無効なため、論理頂点変換に必要なカメラ位置の平行移動が入らない。
5. 回転と投影だけが適用され、カメラ位置分の差が画面上のずれになる。

これは論理座標の移動ではなく、BRG のインスタンス状態とカメラ状態の不一致による投影計算の不具合だった。カメラ X=2m の再現シーンでは、近距離オブジェクトほどずれが大きく、遠距離オブジェクトでは同じ 2m の影響が相対的に小さく見える。

## 対策

### BRG シェーダー

RadialInject.hlsl のBRG経路で、論理変換を使う条件を次の組み合わせにした。
- 論理インスタンスの変換フラグが有効である。
- BRG のカメラパケットも有効である。

カメラパケットが無効な Scene View では、インスタンス共有データを変更せず、Unity の標準 Object/View/Projection 行列へ戻る。カメラ単位の状態だけで判定するため、Scene View の標準描画と Game View の対数描画を同時に維持できる。

### Scene View の状態切替

オーバーレイ切替時は、論理カメラ位置・論理ピボット・回転・ズームを変更せず、物理 Scene View だけを再構築する。安全域外でも論理座標をクランプせず、float に変換できる範囲はそのまま Unity へ渡す。

### 再発防止

実 Scene View を使う verify-overlay-brg 検証を追加した。この検証は次を自動で確認し、最後に開始時の視点・表示状態・BRG状態へ復元する。
- BRG の対数表示
- BRG の標準表示
- 通常 Renderer の標準表示
- 標準表示から対数表示へ戻した状態
- 安全域外（50,000,000 / -20,000,000 / 30,000,000）での座標保持
- Game カメラへの表示切替漏れ

## 検証結果

verify-overlay-brg の結果:
- BRG 標準表示と通常 Renderer 標準表示: 画素差分 0
- 再表示後の対数表示: 画素差分 0
- Game カメラの表示: 画素差分 0
- 近距離・安全域外とも論理カメラ座標と論理オブジェクト座標は不変
- 関連 EditMode テスト: 56 passed / 0 failed

実行コマンド:

    powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Tools\Invoke-OmniOpenEditorCommand.ps1 -Command verify-overlay-brg -TimeoutSeconds 60
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Tools\Invoke-OmniOpenEditorCommand.ps1 -Command run-overlay-brg-regression-tests -TimeoutSeconds 90
