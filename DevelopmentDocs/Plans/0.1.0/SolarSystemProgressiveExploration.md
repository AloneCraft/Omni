# SolarSystem：接地点を確保した段階的な探索

本書の測定・画像・試験は2026-10-31の過去結果で、現在の候補の受入を示さない。実行ごとの条件・候補識別・代表画像は[保存した証跡](../../VerificationArtifacts/SolarSystem/20261031-progressive-exploration/README.md)を参照する。

## 判断

利用者が承認した粗い表示での移動を、既存の理想cut待ちと独立した検証switchで追加する。117秒基準尺、最終LOD・画質、単一poolを維持する。単なるタイムアウトによるReady化はしない。

## 安全と生成範囲

自動探索の接地点1点を最大LODのContactRegionとして登録し、既存のprefetch経路で祖先と4兄弟を確保する。既存の接地要求があれば保存して結合する。点と降り道がすべてReadyになるまで移動を許可しない。源データ不明時の接地高さは従来の安全上界を維持する。準備後は同じresidentメッシュの三角形から高さを求め、全帯域の高さとの大きい方を採用する。周辺が粗くても足元の三角形を未生成扱いで通過しない。

周囲は通常selectorと同じready-awareな親fallback cutで将来Viewを覆う。read-only probeはGPU poolを作らず、通常Cameraの履歴や選択診断を変更しない。色はupload済みの最も近い祖先を使う既存描画と同じ条件。失敗・データ不正を成功扱いにしない。

移動中は現在View・接地を最優先し、任意の近未来生成を低優先度にする。理想cut全体の予約を進行条件にしない。可視範囲から外れ、他の要求者も不要になったworkerを取消す既存規則を維持する。observe中も接地要求を保持し、探索終了・セッション変更・Play終了で元の接地要求とprefetch設定を復元する。

## 検証

最初の全8惑星runは245.4秒で完走、停止累計5.0秒だった。粗いcutで進む経路にも50msのprefix制限を使っていたため、低fpsではデータが準備済みでも基準時計を遅くしていた。自動探索の径方向区間は天体固定の接地方向が変わらず、全6面rootの高さ・upload済み色と最大LOD接地点が揃えば区間途中も覆える。この条件を確認し、準備済みの実frame dtを進める。手動と厳密経路は従来のprefix判定を維持する。現視界の未完親子が残る間は、任意の遠方予測を再計算しない。

粗い親だけで描画可能なcut、未準備root、未準備接地path、probeに生成・退避・履歴変更の副作用がないこと、upload前の色がReadyにならないことを試験する。既存の接地数値試験と組み合わせ、水星の自然dt・品質画像、全8惑星を別に計測する。

Windows Editorの初回全8完走と、Mercury / Venus / Earth / Marsの観測時のresidentメッシュからの高さ2.0000〜2.0037mを確認し、同環境のSolarSystemだけ段階的進行と局所boundsを既定化する。backendの既定はLegacyを維持し、Jobsは比較指定で使用する。Player / WebGPUへ進行規則を自動適用しない。`--motion-policy strict`と`--height-bounds global`で対照を明示できる。

### 着陸・旅行への拡張（2026-11-10）

同じ環境（`ProgressiveExplorationEnabled`）で、経路が開始時に決まっている移動（着陸、旅行＝カタログのFrame／CloseView、JumpTo、BeginApproach）にも粗い進行を使う（`SolarMotionKind.Path`）。横へ回り込む区間があるため、区間の両端と中間点の3点で、生成済みの葉または祖先が視野を覆うかと色のupload済み祖先を確かめる。着陸は到着方向を先行準備（`SetPrewarmArrival`）し、その足元を最大LODの接地点として登録し（`SetMotionContact`）、接地pathが揃うまで待つ。足元の登録と待ちは、地表から高さ10 km未満（`PathContactRequiredAltitudeMeters`）になってから行い、それより高い所では前に登録した足元も外す。遠くから待つと地表が近景になるまで足元が揃わず、移動が止まったままになった（金星へ9.9半径）。遠くから登録だけして待たないと、足元の領域を含む将来の視点のセル選び（任意の先読みの `PlanetLayerSource.Predict`）が戻らずEditorが固まった（2026-11-11）。後者の、セル選びが戻らない理由そのものは未解明。地表が失敗を返したら着陸を有限に終える（`LandingFailure`）。手動操作の扱いは次の節。

月への着陸（地球から月へ移動→着陸、`landing-profile:Moon`）は、予定14秒に対し146.2秒→15.2秒（待ち12／297フレーム、最長停止0.51秒、着陸中の生成4,026枚）。最終の細かさで揃えるまで待つ従来方式では、15,085枚・全worker 6本で最短18.7秒かかり、先読みだけでは14秒に届かなかった。同じ計測で、準備済み区間の残り（数ms）だけを次フレームの許可にしていた持ち越しも、残りを捨てて現在位置から予約し直すよう変更した（`SolarRequiredWindow`）。

### 手動操作への拡張（2026-11-11）

同じ環境で、手動操作（`SolarMotionKind.Manual`）にも粗い進行を使う（`AdvanceManualMotion`）。経路と同じく区間の両端と中間点で、生成済みの葉または祖先が視野を覆うかと色を確かめる。行き先が決まっていないので到着地点の足元は登録できない。代わりに、区間の始点と終点で、カメラの真下を覆う描画中のセル（`ProbeDrawableCut` の選択、粗い祖先を含む）の三角形の高さ（`TrySampleMeshHeight`）より、カメラが 0.25 m 以上高いことを確かめ、粗いメッシュの内側へ入らないようにする。粗いメッシュがカメラより高い間だけ待ち、細かいセルが届いて下がれば進む。上へ離れる操作は従来どおり常に許可する。Player／WebGPU へ自動適用しない既存の方針は維持する。生成遅延の実測（先読みの長さ）は、どの進め方でも更新するようにした。

月面で着陸の後に前進の入力を30秒与えた計測（`manual-profile:Moon`、入力は監督クラスへの差し込み、共有 Editor・非前面、2026-11-11）: 粗い進行は要求した移動量の 84.4%（6.1／7.2 m）、待ち 89／807 フレーム、最長停止 0.14 秒、フレーム中央値 36.0 ms・p95 46.9 ms。比較の従来の厳しい判定（`manual-profile:Moon:strict`、計測の間だけ切り替え）は 8.3%（0.6／7.2 m）、待ち 116／194 フレーム、最長停止 1.87 秒、フレーム中央値 218.6 ms・p95 261.8 ms。実 OS 入力での確認と、足元が粗いメッシュに入らないことの画像での確認は未実施。

2026-10-31に実frame dtを進めた経路は、1920×1080・画像なし自然dtの全8惑星でLegacy 126.407秒、Job＋Burst 124.139秒で完走した。固体4惑星の観測時のresidentメッシュからの高さは約2.002〜2.0065m。3backendすべて終了時のNative / worker要求は0、シーン復元成功。短い地形回帰135件も成功した。証跡と候補条件は[保存した記録](../../VerificationArtifacts/SolarSystem/20261031-progressive-exploration/README.md)を参照する。

品質は別の固定15fps・1920×1080実行で水星の接近・地上画像を確認した（`quality-mercury-legacy` / `quality-mercury-jobs`）。対象近接frameのnotReady / droppedClusters / describeFailedは両方0、地上高度約2.001m、明らかな空画像・診断色・穴は見つからなかった。到着時の描画セル数はLegacy289 / Job＋Burst479で、非同期な細分化の進み方は同一ではない。pending生成が残ることを失敗と扱わず、全理想cutが到着時点で完成したとは主張しない。

## I/O 改善前の後続比較（2026-11-01）

同日の退避改善後は、全８惑星の自然 dt で Legacy 126.293 秒、Jobs＋Burst 131.688 秒。CPU は削減したが、水星近接 frame の悪化条件と実時間の増加が残った。[性能・別実行の品質画像・地形 Gate](../../VerificationArtifacts/SolarSystem/20261101-burst-comparison/README.md)は過去の候補条件に限定し、現在の候補の合格には使わない。

## 後続のローカル I/O と backend 判断（2026-11-01）

後続の Windows Editor 向け記録は、有界ローカル I/O を採用し、既定 backend を Legacy、Jobs＋Burst を明示指定とした。機能回帰211件と地形回帰145件は別実行で成功したが、性能受入は `Unavailable`。候補の識別範囲と未検証条件は[判断と試験の証跡](../../VerificationArtifacts/SolarSystem/20261101-streaming-decision/README.md)を参照する。
