# 土星の輪の距離別描画

## 背景

2026-10-30の依頼は、承認済みSaturnIceSharedRenderingの近距離VG、中距離2D粒、遠距離透過テクスチャを実装し、自由飛行と粒位置・明るさの連続性を検証すること。

## 現状の観察

SolarSaturnRingRendererは自由cameraの位置に応じて近景VGと2D粒を描く。遠景は固定粒の断面積と球面散乱を集約して描く。近景VGは凹凸を持つ氷岩8形状を使う。形状ごとの表面積から等方的な平均投影面積を求め、2D粒の有効半径と遠景atlasへ反映する。特定の姿勢での断面積・自己遮蔽の完全一致を意味しない。

## 過去設計から引き継ぐ仕様

SaturnIceSharedRendering、SaturnVgPrepassSelection、OmniUniversalInvariantsを維持する。Logical rawを正本とし、光・姿勢・カメラは同じ取得世代を使う。全円環の粒を列挙しない。近中遠の粒を独立乱数で作らない。

## 目的

自由飛行でも同じ固定粒フィールドを観察でき、粒の投影径と既存の近傍距離窓に応じて、VG氷岩、球面法線を持つCPU近傍2D粒、GPU中距離2D粒、透過シートの4段階へ移る。

## 非目的

既存地形VGのLOD・streaming算法、Renderer設定、暦、ユーザーの未保存変更を変更しない。実入力・Playerの未実施試験をEditor内部試験の成功へ読み替えない。

## 提案設計

位置・半径・材質・識別子をカメラ非依存のフィールドに集約する。遠景用繰返しatlasは同じフィールドの断面積と球面法線の統計を保持する。近傍の詳細化範囲を有限とし、遠景側の対応寄与を減らす。粒の投影径から連続な重みを求め、合計を1とする。共通の物理光と球面の散乱モデルを使う。近中切替では同じcoverageを相補的に分ける。

VGは土星だけの明示opt-in供給元とし、同じRenderGraphのprepassとForwardは同じ選択結果・buffer handle・凍結した配置とMPBを読む。既存indexed terrainは別経路のまま。必要Depth/Normals欠落を代替passで隠さない。GPU使用中の資源を直接Disposeしない。

自由飛行の有効条件は専用Travelでなく、そのcameraのLogical eyeと環の物理範囲。Scene ViewとGameは独立所有する。

## 影響範囲

SolarSystem環RendererとDirector接続、共有粒フィールド・照明HLSL、SolarRing、専用VG材質・page、VG opt-inのprepass共有、土星のテストと検証入口。

## 移行手順

フィールドと連続重みの失敗先行テストを作る。描画の差分を外部編集batchでまとめ、近景のVGと中遠景を接続する。対象コンパイルと短時間CPU/GPU Gateを実行し、実画素を確認する。資源を停止・退避してから解除する。既存変更はresetしない。

## テスト計画

固定IDの往復カメラ移動、tile境界・負座標、近中遠の重み保存、断面積のmip集約、球の参照画像との反射比較、自由飛行時の提出、複数cameraの分離、Depth/Normals/Forward一致、資源解放を確認する。実画像は対象画素の存在を要求する。順光・斜光・逆光、接近・離脱を比較する。結果XML・JSON・画像と現行source hashを保存する。

## リスクと対策

遠景の粒集約は近似であり参照との誤差を測定する。既存の遠景テクスチャの外観と物理粒密度の差を黙って混在させない。GPU環境・共有Editorの占有で実行できない試験はUnavailableにする。

## 検証の分離

実入力、Windows/WebGPU Player、実時間性能は別Gate。所有RTと内部camera経路の成功から推定しない。固定時間の動画撮影と実時間の性能計測も分離し、各Runのmanifestに実施状況を記録する。

## 現行実装

対象はSolarSystem。CosmicScaleの既存演出は維持し、今回の試験結果をその距離別表現へ一般化しない。

- `SaturnRingParticleField`: 16mセルに2粒。半径0.35〜3mを帯の密度で調整する。環面での座標・半径・seedはcameraに依存しない。物理領域内の25bit/軸とslotを衝突なく粒IDへ保存する。256m周期の配置を遠景atlasと共有し、周期seedと絶対粒IDは区別する。
- 投影径0.3〜1.5pxで遠景から2D粒へ、24〜40pxで2D粒からVGへ連続に重みを移す。重みの和は1。VGと2D粒は相補的な同じBayer coverageを使う。粒seedから形状、初期姿勢、自転軸、毎秒1〜6度の角速度を決める。回転は基準時刻から求め、CPU/GPUで同じseedと式を使う。
- CPU近傍の外側もGPUの32×32セルのblockから同じ粒を生成する。物理frustumと最大投影径でblockを除外し、CPU/GPUの範囲境界は同じBayer値をCPU `[0, resolved × window]`、GPU `[resolved × window, resolved]` に相補分割する。同じ下側区間を両方が使うことによるcoverage欠落を認めない。固定512mで遠景へ強制切替しない。近景のVG予算はcameraあたり最大2,048粒で、それを超える分は同じ表面・照明の2D粒を維持する。
- 遠景は512×512 RGHalf mip。Rに粒の投影断面積、Gに断面積×半径を持ち、minificationでも保存する。C〜A環の共有された半径範囲と帯profileを使い、従来のNASA画像の不透明度を別の粒密度として混在させない。
- `OmniSaturnRingSurface` が実mesh法線と復元球面法線に共通の反射・透過を与える。遠景は同じ関数を投影円板の32点で積分する近似。個粒の完全な多重散乱・重なり・影の再現は主張しない。
- generic VGは `IVirtualGeometryPairedDrawable` の明示opt-inだけがprepassへ入る。必要3passを厳密に検証し、同じURP ContextContainer内で選択1回・同じimports・同じ凍結drawを使う。indexed terrainの選択算法は変更しない。
- GPU bufferの拡張とowner解除では旧資源を退避し、全camera提出後の所有readbackが成功してから解放する。Reload/終了では所有requestだけを待つ。失敗を解放成功にしない。

## 生成と検証入口

`Tools/Invoke-SolarSystem.ps1 -Command saturn-ring-build` は固定氷岩meshの凹凸を持つ頂点と法線を保持し、既存VG Builderでpageを生成する。中景shaderも同じコマンドが `SolarSaturnRingRock.shader` と `SaturnRingParticleFieldVertex.hlsl` から生成する。生成先のpathとmetaを維持し、SceneやRenderer設定を作り直さない。8形状の法線・階層LOD、形状別面積統計、共通岩肌normal/albedo配列を同時に再生成する。形状別の可視index上限は各15 MiB、計120 MiB。ガス雲塊に8 MiBを割り当て、VG全体で128 MiBで、近距離粒数の上限2,048は全形状を合わせた数である。

`saturn-ring-test` は固定位置・ID、4成分の重み、角速度・品質の連続性、断面積のCPU試験群。`saturn-ring-gpu-test` は輪の上下・水平・傾いた座標のCPU/GPU画像一致、CPU/GPU窓の合成coverage、遠景mip、8形状×32姿勢の順光/斜光/逆光の集約反射、自由cameraの描画・離脱を含む。実行件数は結果XMLで確認する。

`Tools/Invoke-OmniOpenEditorCommand.ps1 -Command run-virtual-geometry-tests:VirtualGeometry.Omni.Tests.SaturnPairedRenderGpuTests` は既存URPを使い、所有Preview Sceneの2cameraで、選択1回・prepass/Forward共有・氷の実画素を確認する。結果XMLと画像は `TestResults/SaturnRingDistance/` に対応付ける。通常Solar回帰フィルターにも追加テストを含める。

## 浅い視線角の遠景接続

固定の512×16円環は、環内の観察者の近くに頂点を持たず、Radial写像後の三角形がGPU粒との切替領域を覆わない場合がある。近傍では同じUV格子・同じ頂点数を観察者中心の対数半径配置へ連続に移し、物理XZと既存の半径帯によって同じ円環を評価する。遠方の固定円環からの再配分は最大解像距離の4倍～2倍で滑らかに行い、GPU粒が現れる前に近傍配置へ移る。CPUの粒列挙範囲や粒数を増やさない。

Forward、Picking、SceneSelectionは`SolarRingGeometry.hlsl`の同じ配置を使う。Pickingも円環の物理的な内外を除外する。Materialの`UnityPerMaterial`宣言は各passへ明示し、既存の材質供給経路と定義を合わせる。

遠景の切替重みは材質の密度とは区別する。光学的厚さから求めた列の不透明度に`1-resolved`を掛け、重みを指数関数の中へ入れて浅い角度で残留寄与を増幅させない。遠景100%の断面積・散乱統計、デバッグ色、近中景の配置とcoverageは維持する。寄与ゼロの通常画素は照明積分前に除外する。

明示要求でのみ動く`SolarSaturnGrazingProbe`は実SolarSystemの保存済み映画姿勢で通常・デバッグ・遠景なし・遠景パラメーター・格子被覆を保存する。`Tools/InspectSaturnGrazing.py <before> <after>`は固定再現姿勢の4～12km域を物理rayと環面の交点から求め、遠景の実被覆と、遠景を除いた近中景画像の不変を検査する。これはEditor内部描画の検査であり、Player、実OS入力、実時間性能の受入とは分離する。

## 30秒案内・自由飛行・モーション（経路）

案内は前半15秒の輪と後半15秒のガス内部で構成する。0〜4秒の接近、4〜7秒の降下、7〜11秒の24m高度・30m/s近景、11〜15秒の高速半周、15〜18秒の雲層進入、18〜26秒の内部落下、26〜30秒の減速を用いる。11〜12秒にまず環面から60km離れ、12〜15秒に半周しながら雲層外縁の高度80kmへ降下する。18秒に見かけの雲頂、26秒に高度−40km、30秒に−50kmへ到達する。位置・速度・加速度を境界で共有し、品質制御のMotionRateで片側の尺を延ばさない。太陽方向から120度の環を近景に選び、惑星本影を避けながら半周後の雲頂を昼側へつなぐ。ガス内部の詳細は[GasGiantInteriorRendering](GasGiantInteriorRendering.md)を参照する。自由飛行は環の安全な近景領域までの距離に応じて目標速度を「近景速度 + 0.3 × 残距離(m)」とし、対数空間で0.6秒の平滑化を行う。薄い1km判定帯を高速移動で飛び越えないよう、手前から制動する。環の座標系の運動をカメラへ移す割合も60kmからC2で徐々に増やす。環から遠い自由飛行を土星の回転へ拘束しない。保存形式は維持する。

専用Volume profileは奥行きを見るモーションブラー（`Omni.Rendering.OmniMotionBlur`、描画は `OmniMotionBlurFeature`）でMedium、強度0.35、clamp 0.012。URPのMotion Blurは手前と奥を区別せずに混ぜ、周回中に速く流れる背景がほとんど動かない天体の色を拾って縁の外へもやが出たため使わない（2026-11-11）。物体の動き（Object MotionVectors）は従来どおり書く。生成器と既存profileに同じ設定を適用する。11〜15秒の高速区間は強度0.6・clamp 0.025へ連続的に強め、雲内部では基準設定へ戻す。明示opt-inしたVG粒だけが同じRenderGraph内の凍結選択をMotionVectorsにも使用する。通常Rendererのないprocedural粒ではURP helperのRenderer依存forceNoMotion既定値を使わず、粒自身の有効履歴からUV velocityを計算する。2D粒もLogical配置と前フレームの相対変換からvelocityを計算する。新規粒、明示配置、時刻変更、Camera交換、Reloadは履歴を初期化する。HUDはUI Toolkitで描き、ポスト処理しない。

品質制御は120フレームの準備後、33.3ms超が2秒継続した場合に一段下げ、20ms未満が5秒継続した場合に戻す。段階はブラーLow、VG LOD/normal細部の削減、自転の滑らかな停止、カメラ速度0.5倍。30秒の輪／ガス案内は最後の段階でも尺を延ばさず、前半15秒／後半15秒を維持する。瞬間的な粒の消去・姿勢の置換は行わない。これは連続遅延に基づく制御であり、P95の自動制御ではない。

## 4段階デバッグと再現撮影

通常表示が既定。F4または`-saturn-debug=1`で赤橙VG、黄CPU近傍2D、水色GPU中距離2D、青紫遠景シートを表示する。色は実際のsurface寄与へ与え、配置やLOD条件を変えない。HUDは重み、直径、自転速度、カメラ速度、フレーム時間、品質を表示する。

Windows Playerに`-saturn-movie=pair -saturn-output=<絶対Runパス>`を渡すと実SolarSystem Sceneを使う。2026-10-30 23:43:35 UTCで暦を固定し、太陽側の環に置いた開始カメラ状態を一度Saveし、同じ状態をRestoreして30秒・1,800枚ずつ通常／デバッグを記録する。照明や粒配置を明るさのために差し替えない。描画用RTは1920×1080・sRGBのSDR出力。撮影は固定時間、性能は各120フレーム準備後1,000フレームの独立した実時間パス。自動描画がない環境では明示camera.Renderを使用し、fallback回数を記録する。Playerの自由飛行は内部入力を30/60/120 FPSの固定刻みで通し、位置・速度・加速度・提出数を`free-flight.csv`へ保存する。MotionVectorsは同じRenderGraph内で所有する永続RTへ複製してから読み戻し、解放後のglobal textureを証拠にしない。これはOS入力試験ではない。

`python Tools/ExportSaturnRingMovies.py <Run>`は全連番を確認し、FFmpegで`saturn-normal.mp4`と`saturn-debug.mp4`を作る。デバッグ動画の凡例は実測CSVから後段で重ねる。画像上の寄与色はPlayer自身の描画。ffprobeの解像度・60 FPS・1,800フレームと全デコードを検査する。固定時間動画の滑らかさを実時間60 FPSの達成証拠へ読み替えない。性能JSON/CSV、MotionVectors画像、source hash、XMLと撮影条件を同じRunに残す。GPU timerなど取得できない値は未取得と明示する。全GPU時間とVG markerの部分GPU時間は区別する。

`python Tools/InspectSaturnRingMovies.py <Run>`は全編の連続重複画像、実寄与色、環内速度と意図しない停止を検査し、一覧と代表フレームを保存する。全編の機械検査と、抽出一覧・代表フレームの目視、連続再生の全編目視は別々に記録する。

WebGPUの診断用source・起動条件は各Runの`webgpu/harness`へ保存する。`python Tools/InspectSaturnWebGpu.py <probe出力の親> <結果先>`は通常／デバッグ各4固定高度について、実WebGPU・必要buffer数・有限な実画素・実寄与4色・内部移動と、1,000フレームに対する1,000回描画を要求する。Gameカメラを有効のまま自動描画を観測し、不足時だけ明示描画する。二重描画した測定は製品の性能値へ採用しない。この固定高度診断だけでWebGPUの全経路の粒ID・輝度・MotionVectorsの連続性が合格したとは扱わない。

## 合意状態

2026-10-30のユーザーの実装依頼に基づく。上記のSolarSystem実装と限定CPU/GPUの受入を行う。検証結果の正本は同revisionのXML・画像・source hashであり、文書の記載だけを合格証拠にしない。
