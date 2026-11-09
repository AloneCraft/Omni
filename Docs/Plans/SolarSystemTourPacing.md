# SolarSystemツアーの停滞解消とテンポ改善

本書の基本計画と観測は2026-10-31時点の記録であり、測定値を現在の候補の受入へ流用しない。後続の段階的探索と採用判断は[段階的探索の設計](SolarSystemProgressiveExploration.md)および[ローカルI/Oの判断](../VerificationArtifacts/SolarSystem/20261101-streaming-decision/README.md)を参照する。

## 背景
8惑星ツアーが全般的に遅く、特に最初の惑星から先へ進むまで長く待つ。2026-10-31に計測と改善案を提示し、全体約2分・待機解消とテンポ改善を利用者が選択、実装を指示した。

## 現状の観察
事前の読み取り観測ではMercuryのDescendが4.8337秒で停止、Rate=0、stream.capacityだった。現在cutはNavigationReady/Settledともtrue、Pending/Unavailable/Droppedは0。予測所有枠307/307に対してpool空き2155/3072、最後の予測Viewは1227セルだった。別frameのスナップショットであり、直近Viewの必要量や全8惑星の実所要時間の証拠とはしない。

## 過去設計から引き継ぐ仕様
SolarSystemContinuousExploration、SolarSurfacePredictiveStreamingとOmniUniversalInvariantsを維持する。Logical座標、現在描画と接地の保護、色upload完了、Camera/地表session世代、未知高さの安全上界を守る。通常VG描画・任意予測の既定契約を維持する。

## 目的
画像保存なしの自然dtで全8惑星の段階別実時間を測定し、容量不可能と一時的な生成待ちを分離する。直近の安全な移動を遠い任意先読みによって停止させない。現在の基準尺117秒を維持する。

## 非目的
画質・色解像度・最大LOD・接地精度の引下げ、共通VGの描画方式変更、既存の他作業差分整理、Editorユーザー入力やforeground操作、無関係なビルド設定変更。

## 提案設計
- profile modeは自然dt・対象Cameraのrender完了で数値だけ記録する。画像/RT差替/captureFramerate変更をせず、段階実秒・frame中央値/p95・停止理由・各予測Viewの必要量を保存する。
- 必須の移動区間をgeometryと色の予約集合として保持する。現在cut/接地/使用中GPUを保護した残容量へadmitし、任意先読みは既存10%枠。必要な祖先/4兄弟を一括予約し、未準備でも予約を維持する。
- 予定区間が容量に入らない場合、最大12回の二分探索でprefixを縮小。近未来の完了を速度許可に使い、遠方prefetch達成率を速度率にしない。収容不能は有限診断とする。
- 選択上限による通常予算内cutと、資源予約の不足を別に返す。旧Predictの既定挙動は維持する。
- Observeでは降下予測を取消し、現在の描画/接地が成立している時間を累積する。診断用Settledの意味は変えない。
- 時間変更はTransfer=4/Descend=7/Observe=1/Depart=3秒。太陽開始の8巡は117秒。位置/姿勢の経路とC2補間を維持する。

## 影響範囲
SolarSystem Camera/Surface/Presentation/Editor計測とテスト、共通VG予測と色タイルの明示利用API、関連仕様とローカルTools。

## 移行手順
現行sourceのsnapshotとhashを保存→数値計測だけ追加したbaseline→待機制御と回帰→同時間設定で比較→時間短縮→全8惑星の再計測と別実行の映像検査。共有Editorが閉じている場合は所有batchで実行し、既存Editorを停止・再起動しない。

## テスト計画
予測10%上限に対してpoolに空きがあるケース、遠方未準備・近未来準備済み、4兄弟の原子性、色upload待ち、保護と取消/旧世代、容量不可能、観察の不要pending、30/60/120fps、経路端点、全8惑星。明示filterとテスト名を照合する。固定録画fpsと自然実行性能を分ける。

## リスクと対策
予約資源を増やすため通常描画/接地/GPU使用中の枠を厳密に保護する。公開APIは追加方式とし旧利用者へ適用しない。baselineは再現途中でも診断結果と未到達を記録し、完走と誤認しない。新しい事実に応じて本書を更新する。

## 未決事項
実測による待機時間内訳と改善率は検証結果で確定する。PlayerはEditorとは別経路として記録する。

## 追加改善の計画
選択・移動先確定時点から先行準備を始める妥協案は [SolarSystemSelectionPrewarm.md](SolarSystemSelectionPrewarm.md) にまとめる。親fallbackで進行を許可する移動判定の変更はこの案の実装範囲に含めない。

高さ配列から頂点・法線を生成するJob System＋Burst化は [SolarSystemTerrainJobsBurst.md](SolarSystemTerrainJobsBurst.md) に実装・採否結果を保存した。基底入力準備・noise・頂点組立・回収を分離し、2026-10-31 の全8惑星の同条件比較ではLegacy 126.407秒 / CPU243.344秒、Job＋Burst 124.139秒 / CPU147.141秒で完走した。BurstなしのJobは不採用。Job＋Burstは必須準備待ちとCPUに効果があるが、水星近接frameの回帰が残るため既定はLegacyを維持する。局所bounds・可視優先・段階的進行はbackendと独立して使用する。

地形の可視生成優先モードでは、現在の要求を優先順位とスロットの最終利用フレームで並べる。描画の細分化が残る間は低優先度の遠方生成を後回しにし、世代やスロット版が変わった作業、または需要から外れた作業を取り消す。入力ワーカーの同時実行数と Native 側の投入数は別々に制限する。

Native の生成経路では、入力ワーカーが基底の高さとノイズの入力を準備し、対応する増幅ノイズと頂点組立を Native 側へ渡す。結果の回収時は、要求の世代とスロット版が現在も一致するものだけを採用する。

可視生成を優先する自動探索では、停止中は同じ世代の必須予約をポーリングし、準備が整うと最新姿勢から予定区間のサンプルを再評価する。必須区間が未準備の間、または可視生成が残る間は、任意の地形・色タイル先読みを取り消す。手動操作はその都度、入力方向から経路を評価する。

後続の近接フレーム比較と未検証範囲は [SolarSystemStreamingFrameStalls.md](SolarSystemStreamingFrameStalls.md) を参照する。局所標高範囲の設計は [SolarSystemVisibleHeightBounds.md](SolarSystemVisibleHeightBounds.md) に記録する。
