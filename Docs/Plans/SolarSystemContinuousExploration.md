# SolarSystemの連続探索

## 背景
利用者は既存SolarSystemを8惑星を手動探索できるシステムへ発展させ、接近時のガタつきを解消したワンカット動画を求めている。元動画はAloneCraftの9sigHUauo5k。
## 現状の観察
8惑星の探索・連続ツアー・HUD操作を実装している。降下と着陸は現在の位置・姿勢から始め、開始高度を4Rへ切り詰めない。進行速度の瞬時切替は指数応答で平滑化する。現在の描画cutと将来のLOD生成仕事は、下記のとおり区別する。
## 過去設計から引き継ぐ仕様
SolarSystemDesign、SolarSystemSurfaceData、SolarSystemLiveVerificationとOmniUniversalInvariantsを維持する。位置はLogical、近傍は天体中心+相対位置。共通VG移行ステージは適用しない。元SceneのGUIDと参照を保持し、終了時は元Sceneへ戻す。
## 目的
速度・姿勢・高度・準備状態を分離計測し、滑らかに減速できる近接探索と8惑星連続ツアーを提供する。
## 非目的
衝突・重力ゲーム全般、共通VGの移行、新規公開アップロード、push。利用者が承認した所有差分のcommitは行う。
## 提案設計
現在位置・姿勢を始点として、離脱3秒、惑星間移動4秒、接近7秒、観察1秒（太陽付近から全8惑星は基準117秒、準備待ちは別）の状態機械で接続する。位置は両端へ時間を配る重みとC2補間、姿勢は区間開始時に終点を確定したQuaternion補間を使う。暦のepochを固定し、終了時に元の停止状態へ戻す。時間を圧縮した案内経路であり、物理船の速度・加速度ではない。手動操作で中断できる。

`NavigationReady`は、直近の実Game Cameraの検証済み描画cut（root準備、描画数>0、未準備Cell・配置失敗・欠けたclusterが0）。Camera置換・地表セッション変更・描画停止後の古い値は使わない。`Settled`はそれに加えて生成キューも空の状態。着陸と探索の進行時計は、新しい`MotionObservationReady`の観測を前提に、ISolarSurfaceMotionが予定経路の必要Cell・色の準備済み区間から許可した量だけ進める。`MotionObservationReady`は描画数が0でも将来経路を評価できる。観察へ入ると降下の予測予約を解除し、現在の`NavigationReady`が成立している時間を観察時計へ加える。離脱に不要な予測仕事を含むSettledの完了は要求しない。キュー総件数だけでは加減速させない。先読みと画素基準の詳細は [SolarSurfacePredictiveStreaming](SolarSurfacePredictiveStreaming.md) を参照する。地面の高さが未知の場合の上界と地中へ入らない契約は維持する。

HUDは固定ピクセル方式で、通常文字18px以上・ボタン高38pxを保つ。左下に時間操作、右下に探索操作を配置し、幅不足時は各列を横スクロールする。右上の「表示」「操作」「about」は個別のドロップダウンとする。カタログの一覧は左パネル下端まで縦スクロールし、選択天体の詳細は右隣のパネルで確認する。共通カタログは文字20/補助18px、操作高さ44px、倍率100%固定を使う。EditorのGame Viewが描画画像自体を拡縮表示する倍率は、PlayerのUI寸法と分けて検証する。

岩石惑星は地表近くへ接近する。Earth/Venusは既存データの利用可能性を照合し、実測地形のない細部を手続き生成と表示する。巨大ガス/氷惑星は雲頂/大気近傍で停止し、固体地表や接地を表示しない。データ不足を隠して着陸可能と偽らない。

計測はcapture frameと同じ行にカメラLogical raw、相対変位、姿勢差、高度、進行速度、地形準備、LOD待ち、実時間を記録する。固定30fps撮影と実行性能を区別する。自然dtの画像なし計測はRunSolarExploration.py --profileで行い、profile.csv/profile-samples.csv/profile-summary.jsonへ保存する。待機とテンポ改善は[SolarSystemTourPacing](SolarSystemTourPacing.md)を参照する。
## 影響範囲
SolarSystem Runtime/Presentation、Camera、Surface、HUD、Editor撮影器、関連テスト、Toolsとこの設計書。共通VGの描画契約とMoonデモは維持する。SolarSystemが明示的に利用する必須区間予約を共通VG/色タイルへ追加する。
## 移行手順
既存変更をbaseline保存しSHAを記録→オフライン再現/コンパイル→診断の先行導入と既存着陸計測→最小修正比較→連続探索統合→回帰/描画→動画。
## テスト計画
進行速度の応答、30/60/120fps分割独立性、有限・単調進行、端点連続性、全8惑星到達、実入力、GPU画像、接地とLODの観測を実施する。新テストは既存Omni.SolarSystemフィルターへ含め、XML名/件数を照合する。
## リスクと対策
既存Editorを停止/再起動せず、受付のbusy/未保存Scene検査を使う。変更前SHAが変化すれば適用中止。Assets外で準備して一括反映する。撮影負荷と地形生成負荷は分けて測る。テレメトリの速度不連続解消だけでLOD亀裂解消を宣言しない。
## 未決事項
Earthは既存GEBCO08 2880x1440の陸標高（海面0）と全球色、Venusは説明付き手続き地形と既存全球反射率を使う。地球近景の暗さ・細部不足、巨大惑星の体積雲/大気内部の省略と輪郭の分割感を映像QAで明示する。金星の等速比較、複数解像度UI、最新回帰と全8惑星の動画QAを通るまで完成版としない。品質未受入の録画はEncodeSolarExploration.py --diagnosticで明示する。
## 合意状態
利用者は8惑星探索、ワンカット動画、競合しないEditor/関連Assets利用を指示済み。親から調査に留めず実装・検証・撮影まで継続する指示を受領。上記の段階実装はその範囲で進める。
