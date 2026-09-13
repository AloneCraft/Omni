# Earth to Moon — Primitive統合差分 / Quality Gate

2026-09-11。承認済み360秒計画のPrimitive実装と検証を実施。旧「月側確認まで全編を止める」順序と270秒案は廃止。ユーザーの「Game A/B承認」をGate A・Bの明示的承認として記録し、月面アンカー周辺512m四方の高品質化試作へ移行する。Gate Cは未実施・未承認。

## 上空導入・浮遊観察への変更（2026-09-11、最新）

Editor反映の再確認：Omni（PID 23436）とOmniBugHunt（PID 58988）が同名EarthToMoonを開いていた。OmniBugHuntの保存Sceneは旧LunarGate 85秒参照で、今回の導入コードがない。ユーザーがどちらのウィンドウを操作していたかは未確定。メインOmniでは0秒停止を解除し、Gameビューから直接取得した `Logs/EarthToMoon/Live/current.png` に11.1秒の地上接近を確認。状態取得で3.54秒から36.61秒へ進行し、両時点でBake拒否なし。一時停止時にHUDが「自動移動」と表示していた点を修正。「Show Game and Replay Main Journey」メニューでこのプロジェクトのGameビューを表示して本編を再開可能。今回のHUD修正はEditorコンパイル確認済み、Windows版への再ビルドは未実施。

ユーザーの「上空から地上にカメラ移動、そこから人間の一人称」「建物内から幽体離脱するように浮遊」の指示を採用。冒頭も含めてカメラの位置・姿勢を連続評価し、外観カメラへの切替や暗転を挟まない。

- 本編0秒は地球アンカー局所(850,1350,-1600)m。2秒まで全景を保持し、13秒で(6,18,-80)m、19秒で入口(6,2.2,-8)mへ降下。床高0.5mから目線1.70m。19〜25秒に8m進んで乗り込む。全編360秒を維持。
- 外観観察は「自由カメラ / 浮遊」。Timelineを止めて同じ位置・向きから操作し、WASD・Q/Eで移動、右ドラッグで視線、ホイールで速度変更。「演出へ復帰」は記録経路を逆にたどる。建物への衝突による移動制限はないが、天体内部への侵入を避ける既存処理は維持。自動で施設の周囲を巡る追加演出は今回作らず、観察は任意操作とする。
- `route`コマンドで施設・NASA試作を再生成せず、既存GUIDの経路・字幕・Bakeのみ更新。バックアップは `Logs/EarthToMoon/Backups/Route-20260911-152554-546`。LunarPoseBake、LunarGateRides、JourneyRidesは更新前後のSHA256一致。
- Editor検証は新規導入7時刻のBake、接続点前後の位置1cm・向き0.1度以内、全編10,087件の形状貫通チェック、既存の地球乗り換え視界検証がPASS。`journey-validation.txt`に記録。
- Windows IL2CPPビルド成功、総量1,568,236,229 bytes。`AerialArrivalVisible`で1920×1080の21時刻を撮影し、全景→入口→キャビンの画像を確認。`overview.jpg`は0/7/13/16/19/25秒の比較画像。
- 同走行の`probe.txt`: 全21時刻Bake=True、ポインタ操作2回成功、キーによるシークなし、WASD移動、Timelineとの排他、Space/再生ボタン、復帰誤差0m。ログ`aerial-arrival-visible-player.log`に実行例外・画面取得失敗・BRG activation blockedなし。
- 最初の非表示起動`AerialArrival`は画像取得と入力が失敗したため合格証跡から除外。表示した実行版で再検証した。
- 今回は連続動画収録と全編性能再測定を行っていない。過去の性能表を新しい導入の性能保証には使わない。施設外観はPrimitiveのまま。今回の導入は設計・実装・コンパイル・Windows画面確認済み、人間による見え方の確認は未記録。Gate Cも未承認。

## 以前のPrimitive版の判定

2026-09-11の追加指示で視点方針を更新。参考画像を意識した上空全景から地上へ連続降下し、そのまま一人称へ接続する。外観観察は室内の現在位置から自由カメラで浮遊し、記録した経路を逆行して演出へ復帰する。以下の過去の画面・性能記録は旧導入の結果であり、この変更後の結果は末尾の追記を参照する。

| 区分 | 状態 |
| --- | --- |
| 設計 | 承認済み360秒計画を採用 |
| 実装 | 共通経路、差分生成、両キャビン・輸送船、入力分離、連続復帰、時刻からの扉・音状態復元を実装 |
| コンパイル | EditorおよびWindows IL2CPPビルド成功（Unity 6000.5.10f1） |
| 自動検証 | 章境界前後・逆順シーク、Bake適用、単一書き込み、乗り物/カメラ同期、接続、10,087点の貫通検査、概念テザー収束、2回再生成がPASS |
| 画面確認 | 1920×1080のWindows/D3D12実行版で16時刻を撮影。地上開始、乗り換え、窓越しの地球/月、月面到着を確認 |
| Windows実行版 | Build/EarthToMoon/EarthToMoon.exe。実入力テストPASS。撮影なしで全編・到着後操作を測定済み。通常再生p99 6.995ms、起動時2長フレームあり |
| 人間承認 | Gate A・B承認済み（ユーザー、2026-09-11）。Gate C未実施・未承認 |

合否の正本は `Logs/EarthToMoon/journey-validation.txt`、再生成は `regeneration-validation.txt`、実画面・入力は `Logs/EarthToMoon/FinalProbe`、性能は撮影と別の走行ログ。旧85秒の検証ログを新本編の合格根拠にしない。

## 維持する世界と座標

- 同一Logical World、CelestialCatalogRuntime、Radial描画、PoseBake/Timeline、日本語HUD、旧音楽・環境音、月面生成メッシュ、MoonStation/MoonRocks/MoonElevatorの既存参照を維持。
- Earth中心(0,0,0)、Moon中心(0,0,384400000)。平均半径Earth 6371000m、Moon 1737400m。地球と月の半径・距離はカタログから取得。
- 静的基準配置で、自転・公転・秤動を再生しない。日時を再現する天体暦ではない。
- Earthの赤道0°N・78.5°Wを出発点の地理基準とする。Primitive床・基礎は平均球面上のSF施設であり、現地の標高・地質・建築適性の再現を主張しない。
- Earth局所(x,y,z)をWorld(x,-z,EarthRadius+y)へ変換。Moon直下点0°N・0°Eの局所(x,y,z)をWorld(x,z,Distance-MoonRadius-y)へ変換。
- 既存の北極メッシュを月中心回りX=-90°回転し、基地・岩も同じ局所軸へ移設。変換後の局所上方は地球方向。
- 人物・手足・歩行コントローラーは追加しない。床上1.70m、垂直FOV55°の乗客視点が自動移動し、到着後は「自由カメラ」へ引き渡す。

## 360秒脚本

| 秒 | 内容 |
| --- | --- |
| 0–25 | 0〜2秒は地上基準約1350mの全景、2〜13秒は入口前方80m・高さ18mへ接近、13〜19秒は床上1.70mへ着地、19〜25秒はキャビンへ乗り込み |
| 25–45 | 扉・ロック・建物案内部、1kmへ上昇 |
| 45–125 | 主テザーを使用し、平均半径基準の静止軌道高度へ |
| 125–155 | 接続通路を通って輸送船へ |
| 155–240 | 両テザー・カウンターウェイトを避ける連続航路で月側L1へ |
| 240–265 | 月側接続通路から降下キャビンへ |
| 265–343 | 主テザーに沿って月面アンカーへ下降 |
| 343–360 | 接続床へ降り、数m移動し、同じ姿勢から自由カメラへ |

月側確認85秒は、本編265〜360秒の時間変換。開始モードは必ず本編。昇降高度はlog(height+10)のquintic補間、輸送はquintic進行と滑らかな横方向回避。出発・停車の速度・加速度はゼロ。映像上の速度は運行設計値ではない。

EarthToMoonRideModelがカメラ・乗り物・扉・章の共通評価源。カメラのCore PoseBakeと乗り物のraw Logical Bakeを同じ30Hzで生成する。CoreのPoseBakeはCameraPose/LightRotationのみのため、乗り物はデモ専用の再生器で同期する。一般Transformチャンネルが存在すると仮定しない。正常本編でBake拒否時の代替評価をしない。

## Primitiveの外観と実寸

- 地上画像2枚を参考に、1.2kmの基礎・支持範囲、8本の支持構造、最高1kmの案内塔、入口、整備ブロック、灰白色外装・暖色誘導灯。
- 軌道画像は放射状ドック・接続通路の参考。画像内の200〜2000kmを同期型エレベーターの終点に採用しない。
- Earthキャビン内寸4×6×3m、Moon 3×4×2.7m。乗降口1.5×2.3m、接続通路幅2.2m。
- キャビン中心はリボン面から6m。対向履帯、側方ガイド、保持部、受電板を区別。リボン厚に対して把持間隔を変える。
- 既存月基地・岩・仮地形を再利用。都市、植生、群衆、詳細外装、外部高品質素材は追加しない。
- 影は従来通り無効。方向光による面の明暗を使用し、接地影・テザー影を実装済みとは扱わない。既存Radialのシェーダー処理ではShadowCaster/Metaが除外される（Docs/LogicalNearClip仕様.md）。本デモでの影の正しさは未検証であり、Core側の確認事項として残す。

## 1次元概念テザー計算

地球側はEdwardsのNIAC研究、月側はPearsonほかのNIAC研究を方式参考とする。過去研究の将来予測を現在の実用化状況として説明しない。

| 条件 | Earth | Moon |
| --- | --- | --- |
| 材料 | SF上のCNT系複合材 | T1000G相当概念材 |
| 密度 kg/m³ | 1300（仮定） | 1810 |
| 強度 / 安全率 | 100GPa / 2 | 6.4GPa / 2 |
| 許容応力 / 自重設計応力 | 50 / 40GPa | 3.2 / 2.5GPa |
| 基部合計断面 | 100mm² | 100mm² |
| リボン | 幅0.5m×2本 | 幅0.5m×2本 |
| 上部終端の表面高度 | 100000km | 120000km |
| 初期カウンター質量 | 20100t | 453000t |
| 運行荷重包絡 | 20t×2台、1m/s² | 10t×1台、0.25m/s² |

有効重力からdT/ds=ρA g_eff、A=T/σ_design。Earthは重力と自転、Moonは平均距離の円制限三体近似の月・地球重力と回転効果。地理上の静的描画と構造用回転座標系は別。G=6.67430e-11、Earth角速度7.2921159e-5、天体質量は共有カタログを使用。

実装計算結果：

| 結果 | Earth | Moon |
| --- | --- | --- |
| 釣り合い点の表面高度 | 35793.6437km | 56285.7666km |
| 合計断面（基部/高度1000km/10000km/釣り合い点/終端）mm² | 100 / 131.6 / 339.5 / 483.6 / 255.3 | 100 / 211.0 / 569.8 / 705.4 / 646.3 |
| 材料自重 | 50473.142t | 143129.349t |
| 10000→20000分割の材料量相対差 | 2.91e-9 | 6.79e-9 |
| 最小張力（選定counter、自重） | 4447261N | 271316N |
| 荷重包絡込み最大応力 | 48.7873GPa | 2.90063GPa |
| 許容値内 / 張力正 | PASS | PASS |

幅を固定して厚さだけを変える。基部は0.10mm、最大は約0.484mm/0.705mm。表示のために巨大な柱へ置き換えない。断面は区分メッシュで近似する。

一様断面は同じ材料・許容・端点条件で自重の許容応力を超えるため、有効な比較案として「材料を何％削減」と主張しない。風、振動、疲労、クリープ、損傷、熱、横荷重、コリオリ力、軌道変動、接合部、建築構造、電力設備・保護材の質量を含まない。長大材料への物性適用自体が仮定で、製作可能性・運行安全性の認証ではない。

参考：[Edwards NIAC](https://www.niac.usra.edu/files/studies/final_report/521Edwards.pdf)、[Pearsonほか NIAC](https://www.niac.usra.edu/files/studies/final_report/1032Pearson.pdf)。

## 操作と復元

- 再生/一時停止：画面ボタン、Space。最初から：Rまたはボタン。
- シーク：バーの左クリック・ドラッグのみ。キー・ナビゲーションイベントはバー内で伝播を止め、表示更新は通知なし。
- 自由カメラ：Fまたはボタン。WASD移動、Q/E上下、右ドラッグ視線、ホイール速度、Shift加速。
- 右ドラッグはUI外から開始。シーク中はポインタを捕捉して視線・速度操作を抑止。
- 演出へ復帰：ボタンまたはH。自由移動記録を逆順に戻り、保存した乗客姿勢から再開。明示的なシーク・最初から再生は位置指定操作。
- 扉と接続状態は現在時刻から復元。効果音は通常再生の境界通過のみ。シーク時は鳴らさず、停止中の環境音・音楽を同期する。

## 差分生成と保護

生成入口はTools/Omni/Earth to Moon/Build Primitive Journey。Scene全置換は廃止。既存のLogical Root、Scene・Prefab・Timeline GUIDを維持し、生成部品はEarthToMoonGeneratedRoleで識別。旧5km装飾ケーブル・固定キャビン等は対象となる既存外観だけ退役し、子オブジェクトや参照は削除しない。

生成前にLogs/EarthToMoon/BackupsへSceneと更新対象のTimeline/Configurationをコピー。未保存Sceneは拒否し、強制破棄しない。既存Core/VFX/他デモの作業は対象外。標準描画比較Sceneは診断用として維持する。

## 人間の承認欄

| Gate | 内容 | 状態 / 承認者・日付 |
| --- | --- | --- |
| A | 地上開始、1.7m目線、把持機構、両昇降、乗り換え、月面到着、字幕・音 | 承認済み / ユーザー / 2026-09-11 |
| B | クリック・ドラッグ後のキー競合、自由移動、連続復帰、経路外の見え方 | 承認済み / ユーザー / 2026-09-11 |
| C | 承認後の高品質小領域、模様固定、実寸、継ぎ目、負荷 | NASA＋Proceduralの512m試作はWindows確認済み。人間承認待ち。NAC正射画像・Quixel未導入 |

承認根拠: 本スレッドのユーザー発言「Game A/B承認」。直前に提示したGate A・Bへの回答として受領。Primitive版を承認基準とし、既知の起動時長フレーム・影OFF・GC割当量の取得限界は引き続き記録する。承認によってこれらの技術的な未解決事項が解消したとは扱わない。

## フェーズB（Gate A・B承認済み、512m試作）

月面アンカーの緯度経度を固定し、まず512m四方。周辺20km四方を調査しGate C承認後に必要範囲へ広げる。
全球は測光補正LROC WAC/LOLA、地域はSLDEM2015 512ppd（赤道約60m/画素）、局所は被覆を確認したNAC画像・存在すればステレオDTM。微細成分は固定月面座標上の決定的合成で観測形状と区別。QuixelはUnity・実行版配布・編集可能素材の同梱条件を確認した範囲のみ。

Proceduralは距離2km〜200m、Quixelは30m〜5mの初期ブレンド。色・大地形を共通にし、細部だけを増やす。全量常駐せず切り出し・タイル・Mip。取得前に容量、製品ID、URL、日付、解像度、単位、加工、保存先、権利、使用箇所を記録。データ不足で着地点を移さない。編集素材の同梱不可なら配布用代替マテリアルを維持。

参考：[NASA PGDA / SLDEM2015](https://pgda.gsfc.nasa.gov/products/54)、[NASA CGI Moon Kit](https://svs.gsfc.nasa.gov/4720/)。CG向け補正、欠損補完、標高の符号・単位を確認する。NAC製品ID・被覆は未確定。

### フェーズB着手時の一次資料確認（2026-09-11）

- [NASA CGI Moon Kit](https://svs.gsfc.nasa.gov/4720/)は2026-01-09更新。2025年版カラーの配布容量は4K TIFF 59.0MB、8K TIFF 232.0MB、16K TIFF 909.4MB、フル解像度EXR 942.8MB（配布ページ表記）。詳細の不足を全球画像の単純な拡大で補わない。露出・ホワイトバランス調整、欠損補完、極域の別アルベド補完があるCG表示用データとして記録する。この計画記載後に16K TIFFを取得し、末尾のTexture2DArray方式へ適用した。
- [NASA PGDA / SLDEM2015](https://pgda.gsfc.nasa.gov/products/54)で512ppdと地域タイル配布を確認。0°N・0°Eを中心に512m四方の試作領域と20km四方の調査領域を維持する。赤道付近の約60mサンプル間隔は512m内に約9サンプルに相当し、足元の岩・微細形状の実測根拠にはしない。
- [LROC NAC Processing Guide](https://www.lroc.asu.edu/data/support/downloads/LROC_NAC_Processing_Guide.pdf)を被覆検索・処理の入口とする。NAC画像とステレオDTMの採用地点での製品ID・被覆・容量は未確定。画像があることからDTMもあるとは推定しない。
- 取得対象全体の容量、タイル、利用条件、標高基準から既存アンカー接続床への影響を確定して取得前に提示する。Gate C前の広域展開は行わない。

## 最終検証記録（2026-09-11）

- Editor検証: `Logs/EarthToMoon/journey-validation.txt`。本編/確認モードの章境界±0.01秒と逆順評価で、PoseBake適用・カメラ書き込みの排他を確認。カメラと3乗り物の120Hz Bake姿勢、時刻から復元する9扉を照合。
- ドック移行点の前後の位置差1cm以下・角度差0.1°以下。キャビン・床・ドック・基地の近傍ソリッドに対するカメラ貫通は10,087点のサンプルでなし。キャビン本体とリボンの余裕は3.05m以上。駆動・接触部品は本体包絡から除外している。連続衝突検出や構造安全認証ではない。
- 柱・ガラス・扉の内面が指定内寸へ入り込まないよう外側へ配置。接続床の高さは共通の0.5m基準。月面降車はキャビン後方の扉と到着通路を経て、1m目盛りと岩を観察する位置へ移動。
- `regeneration-validation.txt`: 2回ともオブジェクト数2475（検証用の未所有子1個を含む）、トラック6、クリップ14。Scene GUID `53b72b706792e5141ab6597e7a115d7b`、カメラ参照、未所有子の位置・名前を保持。検証用子の除去後は2474個。
- `FinalProbe/probe.txt`: 実行版のInput Systemへ入力し、バーのクリック/ドラッグ後2回ともWASD・矢印・Space・Shiftがシーク要求を発行しないこと、WASD移動、自由操作中のTimeline評価がカメラを上書きしないことを確認。Spaceで一時停止、画面ボタンで再開、連続復帰の終点誤差0m。
- `FinalProbe/journey-*.png`: 0、20、40、70、100、110、125、140、180、225、250、280、310、335、350、359秒の16枚。1920×1080、表示状態のWindows/D3D12で撮影。音の聴感や演出の良否はGate Aの人間確認に残す。
- バックアップは `Logs/EarthToMoon/Backups/20260911-083854` と生成ごとの `Journey-*`。既存Prefabの元からある未コミット差分と、他タスクのCore/VFX変更を戻していない。

## 描画・ビルド上の確認事項

1. Windowsビルド直前に対象Sceneを開き、既存Coreの公開API `PrepareLoadedSceneSidecarsForAutomation` でBRG生成物を同期準備する。ObservationGlassの古い生成物をビルド検査が拒否した問題をこれで解消した。Coreの検査を無効化せず、Coreコードも変更していない。
2. 非表示ウィンドウではキャプチャ失敗/黒画像が出たため、その画像を画面検証に採用していない。表示したD3D12実行版で撮影できた。これだけを根拠にCore描画の不具合とは判定しない。
3. 接地影・長距離テザーの影は未検証。確認対象は地上0〜45秒、接続125〜155秒、月面335〜360秒。期待結果は同一Logical位置に整合する影であり、単なる暗色Meshで代用しない。現段階は影OFF。
4. 下記Primitive性能測定時点では、天体・月面・地上はPrimitive表現で、観測画像・実測地形は未導入だった。その後、末尾に記録したNASAカラーと512m相対標高試作を追加した。Primitiveでの画面の読みやすさ、窓越しの把持機構、遠景の見え方はGate A/B承認済み。高品質化後はGate Cで確認する。

## 実行と再検証

- 通常起動: `Build/EarthToMoon/EarthToMoon.exe`（必ず地球地上から開始）。
- Editor生成: `Tools > Omni > Earth to Moon > Build Primitive Journey`。
- 自動検証: `Tools/Invoke-EarthToMoon.ps1 -Command validate`。
- 再生成保持検証: 同スクリプトの `-Command regenerate`。
- Windows生成: 同スクリプトの `-Command player`。
- 画面・入力: 実行版の `-earthToMoonProbe -earthToMoonOutput <保存先>`。
- 性能: 実行版の `-earthToMoonBenchmark -earthToMoonOutput <保存先>`。1920×1080で表示し、`-earthToMoonScreenshots` は付けない。本編と到着後操作を走らせ自動終了する。

## Windows性能測定結果

2026-09-11、`Logs/EarthToMoon/FinalBenchmark`。Windows 11 Home 10.0.26200、Intel Core i7-14700F、RTX 4060 Ti 16GB、RAM 65246MB。Unity 6000.5.10f1 / IL2CPP / Direct3D12、PC High、1920×1080、VSync 0、TargetFrameRate -1、Recorder OFF、ScreenCaptures OFF。既存Unity Editorが3プロセス開いた状態。測定中に追加ビルドは行っていない。

| 指標 | 実測 |
| --- | ---: |
| 測定フレーム数 | 108413 |
| フレーム時間の合計 | 388.097秒 |
| 平均FPS / 平均フレーム時間 | 279.35 FPS / 3.580 ms |
| p50 / p95 / p99 | 3.092 / 6.382 / 6.995 ms |
| 最大 | 2919.975 ms |
| 50ms超 / 100ms超 | 2 / 2 |
| 起動時の先頭2フレームを除く最大 | 23.230 ms |
| 同じく平均FPS | 281.62 FPS |
| GC回収 Gen0 / Gen1 / Gen2 | 26 / 26 / 26 |
| GC割当バイト数 | 取得値の有効性未確認、判定には使用しない |
| 実行エラー | 0 |
| 最終Timeline時刻 | 359.983秒（到着で自由カメラへ移行） |
| 到着後W+D移動 / 演出復帰 | 実行、移動を確認 |

長いフレームはCSVのframe 0（2919.975ms）とframe 1（215.88ms）に集中。それ以降は50ms超なし。通常再生のp99は60fpsの16.67ms予算内だが、全フレームで60fps以上を保証する結果ではない。起動時停止を含めた無条件の性能合格にはしない。起動を含む測定値を削除せず、補足分析を `analysis.txt` に保存した。

ProfilerRecorderが有効でないためmain threadのGC.GetAllocatedBytesForCurrentThreadへ切り替わったが、全フレーム0を返した一方で回収回数は進んだ。IL2CPPでの割当量の取得値は未検証。生CSVは保持し「ゼロ割当」とは説明しない。GC回収回数も世代ごとの独立した78回として加算しない。

本編360秒と到着後約25秒の自由操作・復帰を走行。画像取得は別プロセスのFinalProbeで実施。性能はこのPC・設定・背景負荷での1走行の値であり、別PCの結果を保証しない。

## ワンカット修正と高品質化への移行（2026-09-11）

ユーザーから「それ以外はOK、直したら進んで」と条件付き継続の指示を受領。対象は地球エレベーターの宇宙到着・扉開放・輸送船への移動で、星空と地球を連続して見せること。

- 115〜125秒で地球を見下ろす角度へ滑らかに向け、125〜155秒は同じ視線を保ったまま移動。船の出発時も同じ画面上方向からつなぐ。
- 地球側通路と乗降口の床を透過材に変更。放射状アームは8本を維持し、配置角と幅を調整して地球の遮蔽を減らした。
- `ContinuityFinal/result.txt`: Windows実行版、110〜180秒、最初の1回だけシークして2101フレームを30Hzで連続取得。地球の画角外0、Bake拒否0、乗客と乗り物の相対姿勢位置誤差最大0m。
- 数値検証: 8401姿勢サンプルで地球球面と画角の余裕最小4.273885532度。125〜155秒の901フレームで地球円盤9方向中最低6方向が非遮蔽。
- `Logs/EarthToMoon/ContinuityFinal/EarthTransfer-OneCut.mp4`: 70.03秒、960×540、30fps。連続性確認用で音声なし。D3D12のRT読み戻し画像の上下反転を動画化時に補正した。
- 修正後のPrimitive再生成は2477個（検証用子1個を含む）、トラック6、クリップ14で保持。元の性能表は修正前Primitive測定であり、今回の再測定値に読み替えない。

## NASA取得と512m試作の記録（2026-09-11）

取得前にカラー約232MB、全球標高約63MB、地域部分約63MB、合計約360MB（配布ページ表記）と予告。実取得は **373,093,278 bytes**。原本を `ExternalData/EarthToMoon/NASA/Originals`、加工データを `Prepared`、製品URL・SHA256・取得UTC・部分取得バイト範囲を `manifest.json` に保存した。

| データ | 実取得 | 加工・今回の利用 |
| --- | ---: | --- |
| NASA CGI Moon Kit 2025 LROC 8K sRGB 16bit TIFF | 243,289,792 bytes | 16bit原本保持。Pillowで8bit RGBへ変換、実行時全球4096×2048。露出・色調調整、極域補完済みCG用合成画像 |
| LOLA `ldem_16.tif` | 66,378,634 bytes | 5760×2880 float。kmをmへ変換して保存。全球変位は今回未適用 |
| SLDEM2015 512ppd、0度経線・赤道をまたぐ4タイル | 63,406,080 bytes + ラベル18,772 bytes | 各タイルの赤道側172行のみHTTP206で取得。344×344、約20.37km四方へ切り出し、kmをmへ変換 |

0N・0Eの4画素双線形補間標高は **−718.48744m**（平均半径1,737,400m基準）。原データの標高をそのまま配置すると、現行アンカー・到着床・接続点は局所上方向へ約−718.49m移動する。採用地点は変えない。絶対標高の本編反映と接続経路再BakeはGate Cで扱う。

現在の試作は **相対標高表示**。中心標高を引いたSLDEM形状を512m内へ使い、外周64mは既存Primitive地形へ接続する。施設周辺は既存の到着床を保つため既存造成面を保持し、その周囲20mでなじませる。これらの原点補正・境界処理・造成は観測データではない。SLDEMの約59.23mサンプルと数mの標高精度から、足元の観測形状を主張しない。

- 全球と足元は同じ4Kカラーからサンプルし、0度経線に固定。全球経度境界では三角形のUVを補正する。
- 合成法線は4096×4096、512m四方（12.5cm/texel）、seed 20260911固定。複数スケールの合成で、NAC観測の代替とは説明しない。外周32mで平坦法線へ戻す。
- Logical表面距離2km〜200mで法線強度を滑らかに追加。Mip・圧縮・Trilinearを使用し、元TIFFと全球標高全量は実行版へ入れない。
- 初回Windows試作で、未登録の実行時Material複製によるBRG activation blockedを検出。複製を廃止し、Scene登録済みSourceを保持。現在のCoreはScene単位Manifestのため、旧Resources Manifest検索も廃止した。Editor公開のsidecar準備APIと生成Manifestの解決結果から、月面用sidecarだけをSceneへ明示配線する。Coreコード・拒否検査は変更していない。失敗時の画像は合格証跡に使わない。
- 法線強度をSourceと生成sidecarの両方へ渡す。実行開始時の値を終了時に復元し、未開始のEditor/Build Sceneコピー破棄時には書き戻さない。
- 月面接近時の主光は、着地点0N/0Eの接平面を基準に高度12度・方位35度へ置き、地表距離2km〜200mで滑らかに補間する。接近時はHard Shadow、強度1.6、低biasを適用し、終了時に元の回転・色・強度・全Shadow設定を復元する。これにより真上に近い照明によるクレーター・起伏の平坦化を避ける。地球側乗り換え110〜180秒は元の照明を保つ。特定日時の太陽位置・Apollo写真の測光条件を再現する変更ではない。天体の静的配置・実寸は維持。
- `asset-pipeline`の標準URP/Litを直接割り当てず、既存のRadial対応Litを複製して使う。理由は同一Logical Worldと既存Omni描画を維持する承認仕様による。
- 58個の既存月MeshとScene GUIDを維持。Scene・変更前Meshを `Logs/EarthToMoon/Backups/Surface-*` へコピー。2回目の生成でMesh SHA256差分0。地形外周高さ誤差0m。既存の経路・ドック・所有権・ワンカット検証は適用後もPASS。
- 生成: `Tools/PrepareEarthToMoonData.py` → `Tools/PrepareEarthToMoonSurface.py` → `Tools/Invoke-EarthToMoon.ps1 -Command surface-trial`。

NAC検索は公式APIの交差条件 `loc=f` へ修正して再実施した（初回の `loc=o` は領域が画像を包含する条件であり、交差検索として不適切だった）。512m領域を経度0度で東西に分け、両方とも2候補が返った。候補 `M1129482421LE` は2013-07-26、指数表の平均解像度1.059m、入射角43.99度、放射角18.28度。候補 `M1145977275RE` は2014-02-02、解像度19.305m、入射角149.97度で、夜側のため通常の地表カラー用途に採用しない。前者は地理補正前EDRで、指数表の概略フットプリントと実画素の正確な被覆は異なるため、較正・正射投影・測光条件確認を経てから採否を決める。画像本体は未取得・未適用。応答は `ExternalData/EarthToMoon/NASA/nac-*-coverage.json` に保存した。

同じ交差条件で周辺20kmのSDNDTM・ASPDTMは0件（`dtm-*-coverage.json`）。この照会結果から公開外・未登録のDTMまで不存在とは言わない。QuixelはUnity・配布条件を確認できた素材をまだ採用していない。今回の試作はNASA＋Proceduralまでであり、Gate Cの全項目完了や高品質化完了ではない。検索仕様は [ODE REST API manual](https://oderest.rsl.wustl.edu/ODE_REST_V2.1.6.pdf) のlocation queryを使用した。

出典・権利: [NASA CGI Moon Kit](https://svs.gsfc.nasa.gov/4720/)、[NASA SVS利用条件](https://svs.gsfc.nasa.gov/help/)、[SLDEM2015 / NASA PGDA](https://pgda.gsfc.nasa.gov/products/54)。NASA SVSは個別の記載がないコンテンツをpublic domainとしている。NASA Scientific Visualization Studio / LROC / LOLA、Barker et al. (2016), Icarus 273, 346–355を記録する。画像のCG用加工と合成法線の出所を混同しない。

### 512m試作のWindows検証結果（2026-09-11）

最終Windowsビルドは `Build/EarthToMoon/EarthToMoon.exe`、BuildReport総量1,568,222,611 bytes。通常起動は地球地上、既存の「本編 / 月側確認」で85秒の確認モードを選べる。HUDには「月面512m試作 / NASA + PROCEDURAL / GATE C」と表示する。

- `Logs/EarthToMoon/SurfaceTrialLit`: 全16時刻の画像で月の模様・月面・到着床を確認。全時刻でPoseBake適用。ポインタシーク後2回ともキーによるシークなし、WASD移動、Timelineとの排他、Space/再生ボタン、連続復帰誤差0mを確認。
- `SurfaceDetailLit`: 同じ月面位置x=80m、z=0m、地面+1.7m、同じ視線で法線0/1を撮影。UI外の比較領域でチャンネル平均差2.458/255、最大差13/255、3/255超の差がある画素は29.83%。画像確認でも法線の反映を確認した。これは合成凹凸の描画検証であり、微粒子の実測再現ではない。
- `surface-trial-lit-player.log` と `surface-detail-lit-player.log`: 最終走行にBRG activation blocked・実行例外なし。初期失敗の `SurfaceTrialProbe` / `SurfaceDetailFinal` は診断用として保持し、最終の画面証跡に使わない。
- `SurfaceTrialBenchmark`: スクリーンショットなしで本編360秒と到着後の自由操作・復帰を走行。W+DでLogicalカメラ移動を確認。下記はRTX 4060 Ti / i7-14700F / RAM65246MB、Windows、D3D12、1920×1080、PC High、VSync0、TargetFrameRate-1、Recorder OFFの1走行。

| 指標 | 今回のNASA＋Procedural試作 |
| --- | ---: |
| フレーム数 | 105240 |
| 平均FPS / 平均フレーム時間 | 271.10 / 3.689ms |
| p50 / p95 / p99 | 3.295 / 6.646 / 6.998ms |
| 最大 | 3052.947ms |
| 50ms超 / 100ms超 | 2 / 2 |
| 起動時2フレームを除いた最大 | 13.3232ms |
| 同じく平均FPS | 273.37 |
| GC回収 Gen0 / Gen1 / Gen2 | 25 / 25 / 25 |
| 実行エラー | 0 |
| 最終Timeline時刻 | 359.983秒、自由カメラ |

50ms超はframe0=3052.947ms、frame1=188.171msのみ。起動時停止を含む生CSVは保持した。通常走行のフレーム時間はこの測定で60fps予算内だったが、起動を含む無条件の60fps保証とはしない。GC割当量は既知のIL2CPP取得限界により全件0で、ゼロ割当とは判定しない。BRG転送カウンタは103402 uploads / 4,864,030,080 bytes（累積診断値）。集計は `SurfaceTrialBenchmark/analysis.json`。

今回のNASA＋Procedural試作について、設計済み・実装済み・コンパイル済み・Windows画面確認済み・Windows全編測定済み。人間のGate Cは未承認。NACの正射投影、Quixelの取得元・権利確認、絶対標高を反映した接続更新、512mを超える高精細展開は未実施。原本と再生成可能な加工キャッシュはローカルに保持し、Gitでは除外する。小さな来歴JSONと取得・生成スクリプトで再現方法を残す。

## 50秒付近の移動安定化とFPS表示（2026-09-11）

50秒付近の見かけ上のガタつきと60fps未達の報告を受け、空間精度、時間サンプリング、フレーム同期、Console出力を分離して確認した。

### 原因と修正

- 50秒のEarthCabin床・屋根・窓・扉はScene BRGのカメラ相対描画が有効で、CPU/GPUへ渡すカメラ相対姿勢も一致していた。カメラもLogical姿勢からRadial proxyへ同期されている。この再現条件では、地球半径付近のfloat絶対座標量子化を主因とは判定しない。
- カメラとEarthCabin・TransferShip・MoonCabinの経路Bakeは30Hzだった。表示フレームが60Hz以上でも30Hz区間の線形位置補間・回転補間を繰り返すため、加速区間の速度変化が時間方向の段差として見え得る。共通定数を120Hzへ変更し、本編43,201 sample、月側確認10,201 sample、sample interval 1/120秒で再生成した。旧asset読込時だけ1/30秒へフォールバックする。
- HUD右上へ0.5秒の指数移動平均によるFPSとフレーム時間を追加し、0.25秒ごとに更新する。60fps未満は赤、55〜59.5fpsは黄、59.5fps以上は青緑で表示する。Editorはソフト制限による約55fpsへの下振れを避けて無制限とし、`EDITOR / UNLIMITED / 120 Hz BAKE`を表示する。
- 120Hzモニターを`vSyncCount=2`で60Hzへ分周した最初の表示走行では、45〜155秒は60fpsを維持したが、265〜343秒で33〜50msへの段落ちが発生した。同区間のVSyncなし描画はp99 6.992ms、最大10.153ms、16.667ms超0回であり、描画能力不足ではない。8.333msを超えたフレームが分周同期の次回提示を逃す挙動に合わせ、Windowsは`vSyncCount=1`へ変更した。60Hz画面では60fps、120Hz画面では120fpsへ同期し、60fps以上を優先する。
- Earth to MoonとOmni Runtimeのログ呼び出しを監査した。通常走行中の毎フレーム`Debug.Log`はなく、生成・検証完了の一回ログと異常時のError/Warningだけだった。最終Windows走行でも`player.log`は起動初期化後に増えず、`errors.txt`は空。異常検知を失うためログ削除は行わない。Editorで大量に見えたShader warningはImport/IL2CPPビルド時であり、走行中の発生ではない。

### 自動検証

`Logs/EarthToMoon/journey-validation.txt`は120Hz再生成後に全項目PASS。章境界前後、逆順シーク、単一カメラ書き込み、ドック1cm/0.1度、連続地球視認、10,087点のクリアランスを再確認した。Bakeと解析経路の確認最大誤差は約2.03e-7m。`EarthToMoonContinuousProbe`の期待補間も120Hz共通定数へ合わせた。

現行Windowsビルドは`Build/EarthToMoon/EarthToMoon.exe`、BuildReport総量1,599,081,235 bytes。Unity 6000.5.10f1 / IL2CPP / Direct3D12、RTX 4060 Ti、i7-14700F、RAM 65246MB、PC High、1920x1080、Recorder OFF、ScreenCaptures OFFで表示状態の本編360秒と到着後操作を測定した。正本は`Logs/EarthToMoon/FramePacingVSync1Visible-20260911-194010`。

| 指標 | VSync=1表示走行 |
| --- | ---: |
| 全フレーム数 | 46,110 |
| 起動2フレーム除外の平均FPS | 119.770 |
| 起動2フレーム除外 p50 / p95 / p99 | 8.334 / 8.342 / 8.342ms |
| 起動2フレーム除外 最大 | 99.996ms |
| 起動2フレーム除外 16.667ms超 / 50ms超 | 28 / 3 |
| 45〜65秒 平均 / p99 / 最大 | 120.003fps / 8.342ms / 8.342ms |
| 45〜65秒 16.667ms超 | 0 |
| 45〜155秒 平均 / p99 / 最大 | 119.976fps / 8.342ms / 16.674ms |
| 45〜155秒 25ms超 | 0 |
| 265〜343秒 平均 / p99 / 最大 | 119.913fps / 8.342ms / 16.675ms |
| 265〜343秒 25ms超 | 0 |
| 実行エラー | 0 |
| BRGカメラ相対転送 | 70,162 uploads / 3,300,420,480 bytes |
| Timeline終端 | 359.991秒 |

起動2フレームと区間外にはOS/ウィンドウスケジューリングを含む単発停止が残るため、「全フレームが8.333ms以内」とはしない。報告対象の45〜65秒は全フレームが60fpsの16.667ms予算内で、月側降下もVSync分周時の33〜50ms段落ちを解消した。

性能ベンチマーク内の合成W+DはFalseだったため、入力合格には使用しない。別走行`Logs/EarthToMoon/FramePacingInputProbe-20260911-194754`で、21時刻のPoseBake、ポインタシーク2回、キーによるシークなし、WASD移動、自由操作中のTimeline排他、Space停止、ボタン再開、演出復帰誤差0mを確認した。

非フォーカスのEditor自動確認は55.8fps/17.9msだった。EditorはSceneビュー、Inspector、UI Toolkit、AssetDatabase、Console、コンパイル監視をGameループと共有し、非フォーカス時の更新抑制も受けるため、Windows実行版Gate値には使わない。Editorでの目視はGameビューを前面にし、Import・コンパイル完了後に行う。

## 惑星共通Cube-sphere LODと16Kカラータイル（2026-09-11）

Unity Terrainへ依存しない球面描画へ更新した。PlanetSurfaceDefinition、IPlanetSurfaceHeightSource、PlanetSurfaceLodをEarth to Moon固有コードから分離し、天体ID・平均半径・画面上セル寸法・最大階層・skirtを定義データとして持つ。6面Cube-sphereを四分木で分割し、視点方向の枝だけを1フレーム1段ずつ更新する。各パッチ中心をLogical座標で保持し、Mesh内の頂点だけをローカルfloatへ変換する。カメラと月中心の差はLogical固定小数点で引いてからdoubleへ変換するため、巨大な絶対座標をfloatで減算しない。

- 1パッチ16×16 quad、最大LOD 17。旧32×32／LOD 16とほぼ同じ最終セル寸法を保ち、1回のMesh生成頂点数を約4分の1にした。異なるLOD境界はedge skirtで覆う。
- Mesh形状は平均半径＋標高。全球はLOLA ldem_16、0N/0E周辺はSLDEM2015 512ppd、施設直下は実測アンカー標高を基準に造成し20mで観測形状へ戻す。
- 既存の月面RendererはPlay時だけ退役し、LOD終了時に復元する。Scene、Mesh、Prefab、既存参照は削除しない。
- 動的RendererはRadialBatchRendererRegistryへ明示登録し、可視性変更だけをdirty通知する。文字列変換や毎フレームログを使わない。
- HUDの計測値パネルへ、現在LOD、要求LOD、葉パッチ数、生成Renderer数を追加した。
- 月0N/0Eの到着方向はロードフレームでLOD 17の周囲3×3タイルまで事前構築する。赤道と0度経線がCube面UVの境界であるため、中心1本だけでは数m移動で隣接分岐を再生成することを実測で確認し、四象限を覆う方式へ修正した。Earth to Moonは経路と基地周辺の観察域が既知なので、生成済み分岐を本編中に固定し、Mesh／GameObject／Renderer生成とBRG登録をロード後に発生させない。惑星共通クラスでは固定を初期化オプションとし、無効にすれば視点追従の動的分割へ戻る。後の惑星では着陸・観測地点を事前指定するデモと、広域探索する動的モードを選べる。

NASA CGI Moon Kit 2025の16Kカラー（953,573,340 bytes）とldem_64_uint（530,934,146 bytes）を取得し、URL、取得UTC、SHA-256、標高エンコードをExternalData/EarthToMoon/NASA/manifest.jsonへ記録した。16Kカラーは1枚の巨大TextureとしてAssetsへ複製せず、汎用CLI Tools/PreparePlanetSurfaceTiles.pyで16列×8行へ分割した。

| 項目 | 実装値 |
| --- | ---: |
| 入力 | 16384×8192、NASA 16bit sRGB TIFF |
| ランタイム有効解像度 | 16320×8160、8bit sRGB |
| タイル | 1024×1024、16×8＝128 slice |
| gutter | 各辺2px、内部1020px |
| 中間PNG総量 | 159,363,939 bytes |
| Unity Texture2DArray asset | 178,961,246 bytes、Mip付き |
| Material | 全LODパッチで1個を共有 |

シェーダーは全球UVから列・行・sliceを算出し、gutter内側へ再マップしてTexture2DArrayを読む。タイルごとのMaterial複製と128 draw batch化を避ける。経度はwrap、緯度は極でclampし、タイルy=0を南側とする。元16K TIFFと中間PNGは再生成用データで、実行版はTexture2DArray assetを参照する。

ldem_64_uintは取得済みだが、23040×11520の全球R16を単一CPU配列として常駐させると展開後だけで約506MiBとなり、既存の低FPS・メモリ課題に反する。今回のランタイム全球形状はldem_16、着地点はより高解像度のSLDEM2015を使用する。ldem_64_uintを利用する次の差分は、カラーと同様の標高タイル供給とLRUキャッシュを実装してから行う。未使用の高解像度原本を「適用済み」とは扱わない。

EditModeテストは経度wrap、着地点の造成標高、四分木キーを3件実行し全件PASS。360秒／85秒の章境界、逆順シーク、120Hz Bake、単一書き込み、1cm／0.1度ドック、テザー収束、地球視認、10,087点のクリアランスも再実行し全項目PASS。

Editor Playの初回インポート直後はHUDが約11FPSを示した。128タイルImport、Texture2DArray生成、BRG sidecar生成、スクリーンショットが同時に発生した時点であり、安定後は約55FPSへ戻った。1300フレームのCPU ProfilerではEditor全体が平均18.521ms、p95 20.754ms、p99 23.945ms、ゲーム本体のPlayerLoopだけは平均2.347ms、p95 2.802ms、p99 4.769ms。Runtime描画2.14ms、BRG culling 0.413msで、継続的なLOD再生成や毎フレームConsole出力は検出されなかった。Editor値をWindows実行版Gate値には使わない。

月側の56,285.7666kmは月だけの二体同期軌道高度ではなく、平均月半径面からEarth–Moon L1までを円制限三体近似で解いた距離である。二体問題で月の自転周期だけを使う同期高度約86,715kmとは前提が異なる。コード上もMoonL1Altitudeへ改名した。地球側35,793.6437kmと一般的な35,786.04kmの差は、今回が平均半径6,371km、一般値が赤道半径約6,378.137kmを使うためである。着地点0N/0Eは平均半径面より−718.48744mなので、着地点の造成面からL1ドックまでの経路長は約56,286.4851kmとなる。

### Cube-sphere LOD追加後のWindows性能

Windows Standalone、1920×1080、PC High、D3D12、Recorder／画面取得OFFで360秒本編と到着後のW+D・復帰を測定した。CPUはi7-14700F、GPUはRTX 4060 Ti。非表示ウィンドウでCamera-relative uploadが0だった走行は描画性能の証跡から除外した。最終採用走行は通常枠で表示した`Logs/EarthToMoon/PlanetLodLockedBenchmark`である。

| 範囲 | 平均ms | p95ms | p99ms | 最大ms | 16.667ms超 | 50ms超 | 100ms超 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 全体（起動含む） | 8.4838 | 8.3415 | 8.3419 | 3069.7870 | 162 | 6 | 6 |
| 45–65秒 | 8.3366 | 8.3415 | 8.3417 | 16.6659 | 0 | 0 | 0 |
| 110–180秒 | 8.3570 | 8.3415 | 8.3418 | 125.0025 | 5 | 1 | 1 |
| 月降下265–343秒 | 8.5543 | 8.3416 | 16.6741 | 175.0167 | 121 | 1 | 1 |
| 343秒以降・自由操作と復帰を含む | 8.4557 | 8.3415 | 8.3418 | 666.6514 | 1 | 1 | 1 |

全体は平均117.87FPS、GC.GetAllocatedBytesForCurrentThread基準の計測中GC割当0、Errors 0、W+D移動True。以前の`TextAsset.bytes`による約66MiB一時配列を`TextAsset.GetData<float>()`へ変更し、45–65秒の旧408.323ms停止は最大16.666msまで改善した。1パッチ32×32／LOD 16を16×16／LOD 17へ変えただけでは月接近時の固定費は消えず、最大69.126ms、25ms超17回だった。

0N/0EがCube面UV境界であることを踏まえて3×3を事前構築し、Earth to MoonではLOD状態を固定した。通常枠の21時刻プローブでは280／310／335／350／359秒が117.4／119.1／119.4／119.8／119.9FPSとなり、変更前の同じプローブで見えた42.7／30.8／28.1／25.8FPSへの連続低下は解消した。Bake 21/21、ポインタ2回、キーによるシークなし、WASD、Timeline排他、Space、ボタン再開、復帰誤差0mもPASS。

最終連続走行には125ms、月降下中175ms、本編後666msの単発停止が残り、月降下区間p99も16.667msを0.007ms上回った。LODの段階生成、毎フレームConsole出力、managed GC割当は原因から除外したが、通常枠が前面以外になった際のPresent、camera-relative upload／BRG、OS負荷のどれかは未確定である。短いプローブでは再現しないため恒常的負荷超過とは判断しない一方、全フレーム60FPSの無条件合格にもせず、再現区間とCSVをCore確認事項として残す。Gate Cは引き続き人間確認待ち。

## 現行の低周波実測＋制約付き生成基盤（2026-09-13）

上記16Kカラータイル／到着地点固定LODは開発履歴であり、現行EarthToMoonの通常依存ではない。現行方式は4K反射色と5760×2880の全球標高を低周波の正本とし、元標高サンプル位置で追加変位がゼロになる制約付き生成を適用する。Cube-sphere LODは視点へ追従し、メッシュ、GPU法線・粗さ、固定seed岩へ周波数帯を分離する。天体ID、半径、seed、生成版、基礎データを`PlanetSurfaceDefinition`へ集約し、WindowsとWebGPUで同じ特徴位置を共有する。

- Moon基礎データはmanifest込み78,280,566 bytesで、Moon上限100,000,000 bytesおよび全天体上限1,000,000,000 bytes以内。Git LFSはpointerでなく実体容量を検査する。
- `Omni.PlanetSurface.Tests`は143件成功、失敗・skip・inconclusive 0。Interaction Stage 44件、Galaxy interaction 128件も成功。
- Windows専用検証PlayerはDirect3D12、1920×1080、1000 frames、平均59.401fps、最大地形更新1.4394ms、2ms超過0。CPU/GPUとも予算内。
- WebGPU専用検証PlayerはChrome／Edgeとも1920×1080、1000 frames、平均30.00fps、最大地形更新1.825ms／1.540ms、2ms超過0。CPU/GPUとも128MiB予算内。
- EarthToMoon Windows本編は現行HEADから`Build/EarthToMoon/EarthToMoon.exe`を再ビルドし、BuildReport総量1,583,249,884 bytes。`Logs/EarthToMoon/SurfaceProbe-current-head`で地表clearance 1.69981m、LOD 20/20の遷移完了状態を一度以上観測し、336 leaves、446 renderers、741 rocks、35 detail patches、メモリ予算内、1920×1080画像取得、終了コード0、実行例外0を確認した。接平面高度12度の斜光により、前景クレーター内壁・縁、遠景起伏、岩の陰影が読めることを確認した。
- EarthToMoon WebGPU本編は現行HEADから再ビルドし294,291,581 bytes。Chrome `Logs/EarthToMoon/WebGpu/chrome-2026-09-13T13-39-30-268Z`、Edge `Logs/EarthToMoon/WebGpu/edge-2026-09-13T13-40-05-458Z`でWebGPU、1920×1080、4種類の相異なる実描画画像、時刻付き初期化ログ、エラー0を確認した。
- Timeline/LateUpdate後のLogical姿勢を描画直前にBRG residentへ反映し、59.5〜62.7秒の往復状の跳ねと286〜289.2秒の一時消失を解消した。Game View下部UIは固定156×34ボタン、折返し、下端anchor、全幅seek barとし、1141×707でも全操作を維持する。

自動受入と斜光画像の目視確認は現行実装の技術Gateを満たす。Apollo写真との厳密な測光一致や科学的な微地形再現は本基盤の要件外であり、最終的な芸術面の好みは任意の人間レビュー対象とする。
