# Logical 座標の Timeline（自動カメラ移動の再生と、LogicalTransform のキーフレーム編集）

## 背景

- SolarSystem の自動カメラ移動（着陸・旅行・探索・名場面など）は、移動ごとに別々の式と状態で動いている。
  - 先読み用の「予測（Sample）」と実際の「配置（Place）」が二重に実装されている所がある。
  - 先読みは「すぐ先の0.05秒」しか必須扱いしていない。
- 2026-11-10 の段0・段1（計画: `C:\Users\kazuh\.claude\plans\pasted-content-id-06dc-polished-music.md`）で、月への着陸は 146.2秒→15.2秒（予定14秒）になった。
  - 原因の大半は「最終の細かさが揃うまで待つ」ゲートだった。
  - 経路が決まっている移動は「粗い段階で視野を覆えれば進む」に変えて解消した（`SolarSystemProgressiveExploration.md` の 2026-11-10 節）。
  - そのため、この設計の目的は速度ではなく次の3つである。
    - 予測と配置の一本化
    - 全部の自動移動への展開
    - 到着時の細かさ（先読み）
- ユーザーの追加要求（段6.5）: LogicalTransform（`Omni.Logical.Transform`）を、標準の Animation トラックで Transform を扱うのと「完全互換といっていいほど」の操作感で、Timeline 上で作り・編集し・再生できるようにする。

## 現状の観察（ファイル:行は調査時点）

**Logical の型**
- `Scalar` は Q95.96（192ビット、`Precision.cs:12-19`）。演算は Try 形式で、失敗を暗黙に丸めない。
  - `Scalar.cs:22-24` の「既定の F=128」は Newton 反復回数の基準の話で、精度とは別である（`:514-523`）。
  - 三角関数は無い。
- `Quaternion` は成分が `RotationScalar`（Q1.126）。
  - 演算は `TryMultiply`、`TryNormalize`、`TryNlerp`（`Quaternion.cs:220`、最短経路の符号反転あり）。
  - Slerp は無い。逆三角関数はリポジトリ全体に無い。
  - `FixedAngleTrig` は internal で、32反復の CORDIC（精度は約1e-10）。公開の窓口は `Omni.Units.Angle.TrySinCos`。

**`Omni.Logical.Transform`**（`Transform.cs`）
- `[ExecuteAlways]` の MonoBehaviour。raw の limb 配列だけをシリアライズする。
- `LocalPosition`／`LocalRotation`／`LocalScale` を持ち、`SyncUnityTransform()` が Unity Transform への唯一の書き手。
- FOV は持たない（PoseBake は Camera へ直接書いている）。
- Editor 側:
  - `TransformEditor`: `Undo.RecordObjects` で論理値と Unity Transform を同じグループに記録する。
  - Scene View のハンドル: `LinearReferenceMeshRenderer.cs:2373-2951`。
  - 式入力は `ScalarField` だけ（Transform の欄は `Scalar.TryParse`）。

**既存の Timeline 部品**（`Assets/Omni/Core/Runtime/Sequencer/Timeline/Logical/`）
- `PoseBakeTrack`（`TrackBindingType(Omni.Logical.Transform)`）、`PoseBakeClip`（`ClipCaps.None`）、`PoseBakeMixerBehaviour`。
  - 有効なクリップを1本だけ選び、位置は Scalar の lerp、回転は nlerp で求めて `LocalPosition`/`LocalRotation`→`SyncUnityTransform`。
  - クリップ間のブレンドは無い。
- `IPropertyPreview` の実装は Omni 内に無い。Edit モードでスクラブすると論理値が書き換わったまま残る（推測）。
- Timeline の Editor 拡張（TrackEditor/ClipEditor）は Omni 内に無い。

**Timeline 6.6.0 の公開 API**（`Library/PackageCache/com.unity.timeline@5aa4cbea9cc5`）
- カスタムトラックで録画ボタンとインラインカーブを出す条件: PlayableAsset が、public または `[SerializeField]` の Behaviour テンプレートを持ち、その葉が float/Vector2/3/4/Quaternion/Color/bool であること（`Editor/Utilities/AnimatedParameterUtility.cs:91-101,240-256`）。整数（ulong）はカーブにできない。
- 録画は変更値を float に評価してキーを足す（`Editor/Recording/TimelineRecording_PlayableAsset.cs:62-114`）。
- 実行時は `TimelineClip.curves` がクリップの Playable へ流し込まれる（`Runtime/TrackAsset.cs:1198`）。
- カーブの描画領域は internal で差し替えられない（`ClipCurveEditor`／`CurvesProxy`、`ClipCaps` にカーブのフラグは無い）。Animation ウィンドウの公開 API も状態プロパティだけ。
- `IPropertyPreview.GatherProperties`、`TrackEditor`、`ClipEditor`、`TimelineEditor`、`AnimationUtility.onCurveWasModified` は公開されている。

**実験（2026-11-10、Editor の Play 中、実行時 API だけ使用）**
- 実行時に作った `TimelineAsset`＋トラック＋クリップを `PlayableDirector`（`DirectorUpdateMode.Manual`）で `Evaluate()` できた（1秒で5、1.5秒で7.5）。
- 注意: 実行時の `AnimationClip.SetCurve` は Player では legacy クリップ限定。
- Player ビルドでの確認は未実施。

**SolarSystem の自動移動**（計画の調査表）
- 先読みへ時刻関数を渡しているもの: 着陸、探索の降下・離脱、手動、旅行。
- 毎フレーム直接書いているもの: 乗り換えの弧、PullBack、名場面、小天体移動。
- 二重実装: 着陸（`SampleLanding`/`PlaceLanding`）、探索（`SampleExplorationRadial`/`UpdateExploration`）。
- カメラの書き手は `SolarSystemCameraController` の状態（モード、追従オフセット、天体固定）→`SolarSystemDirector.WriteCamera`。

## 過去設計から引き継ぐ仕様

`DevelopmentDocs/refactoring-designs` に関連する過去設計は無い（gas fractal の1件のみ）。次の現行決定を引き継ぐ。

- `SolarSurfacePredictiveStreaming.md`: 任意先読みは VG pool の10%、色 cache の10%まで。遠方の達成率を速度に混ぜない。
- `SolarSystemVisibleHeightBounds.md:61-67`: 必須区間が未完成の間は、任意先読みの重い選択を休止する。
- `SolarSystemProgressiveExploration.md`: 粗い進行は Windows Editor の既定。Player／WebGPU へ自動適用しない。
- `SolarSystemSelectionPrewarm.md`: 天体の先行準備は1天体、予算付き、世代で取り消す。
- `StreamingRuntime.md`: 優先度と先読みは、関心を出す利用者の責務。
- PoseBake の不変条件: Unity Transform を直接書かない（書き手は LogicalTransform だけ）。値は raw のまま保存する。

## 目的

1. SolarSystem の全部の自動移動を、Logical 座標の Timeline として再生する。予測と配置を同じ「意図」と同じ「解決」から出す。
2. 経路の先を、生成の遅れに合わせて自動で先読みする（先行カーソル）。到着時の細かさを上げ、減速をさらに減らす。
3. LogicalTransform のキーフレームを、標準の Animation トラックと同等の操作で作成・編集・再生できるようにする（段6.5）。

## 非目的

- 手動操作をタイムラインに載せること（手動は近さと視線方向の先読み＋粗い進行で受ける）。
- カメラ制御の内部（Unity の Quaternion）を Logical 型へ全面的に書き換えること。
- Player／WebGPU へ粗い進行を自動適用すること（既存の決定を維持）。
- Timeline の描画領域・Animation ウィンドウの内部（internal）を改造すること。
- 高精度の slerp・逆三角関数を新しく作ること（理由は提案設計の B-3）。

## 提案設計

### A. 経路を再生する部品（Core・`Omni.Sequencer.Runtime`）

**A-1 契約**
- `ILogicalPath`: 時刻（double 秒）→ 意図（`LogicalPathIntent`）。開始時に確定し、途中で変えない。
  - 意図の中身:
    - 錨（天体固定／天体相対／絶対）
    - 錨に対する位置（方向と地面からの高度、または相対オフセット）
    - 錨に対する向き
    - 画角
- `ILogicalPathResolver`: 意図 → Logical の位置（`Position3`）・回転（Logical `Quaternion`）。Sample と Place で共用する。
  - 地面の高さと、それをなめらかに追う状態は、解決側が1つだけ持つ。
  - SolarSystem 側で実装する（Core は天体を知らない）。
- `ILogicalPathGate`: 要求秒数 → 許可秒数と失敗理由。SolarSystem では、地表の `AdvanceMotion(..., SolarMotionKind.Path)` が実装する。
- `ILogicalPathLookahead`: 要点の列を受け取り、予算内で処理して、処理しきれなかった数を返す。
  - 要点の中身: 時刻、意図、期限までの余裕、画面への寄与。

**A-2 再生器 `LogicalPathPlayer`**（Unity に依存しない純 C#）
- 時計は、ゲートが許可した秒数だけ進む。止まっている間も、先行カーソルは進む。
- 失敗は有限に終える（理由を返す）。
- EditMode で単体テストする。

**A-3 Timeline の殻**
- `LogicalPathTrack`（`TrackBindingType(Omni.Logical.Transform)`）と `LogicalPathClip` を置く。
- `PlayableDirector` を手動更新にし、毎フレーム「許可秒数だけ時刻を進めて `Evaluate()`」する。
- ミキサーは Transform へ直接書かない。書き手はアプリ側（SolarSystem はカメラ制御→`WriteCamera`）に委ねる（`ILogicalPathSink`）。
- 単発の移動は、実行時に1クリップの Timeline を組む。全8惑星ツアーは、乗り換え→降下→観察→離脱を並べる。
- Player で実行時に組めない場合は、あらかじめ作った Timeline アセットに1クリップの枠を置き、経路の作り手だけを差し替える（段3で確かめる）。

**A-4 先行カーソル**
- 再生開始時に経路を解析して「要点」を作る。区切りは次のとき。
  - 高度が半分になるごと
  - 視線が画角の1/4回るごと
  - 錨が変わるごと
- 再生位置の先を走り、期限の近い順・画面への寄与の大きい順に差し出す。
- どこまで先を見るかは、実測の生成遅延（`SolarPredictionHorizon`）で伸び縮みする。
- 到着地点の足元は、開始直後に最優先で予約する（段1の `SetMotionContact` を使う）。
- 1フレームに評価する要点は1点まで。結果のセル一覧を覚え、以後は有無の確認と要求の出し直しだけにする。
  - 休止規則の対象は重い選択だけにする。
  - 進行の許可は、必ず実際の視点で判定する。

### B. LogicalTransform のキーフレーム（段6.5、`Omni.Sequencer.Runtime`＋新しい Editor アセンブリ）

**B-1 構成**
- `LogicalAnimationTrack`（`TrackBindingType(Omni.Logical.Transform)`）、`LogicalAnimationClip`、`LogicalAnimationMixer` を置く。
- PoseBake（焼き込み）、LogicalPath（実行時の経路）と並ぶ3つ目の種類にする。
- 時間管理、クリップ配置、重なり、Ease、Extrapolation、Clip In、速度、スクラブ、Undo は、Unity Timeline の標準をそのまま使う。
  - `ClipCaps` は Blending／Extrapolation／ClipIn／SpeedMultiplier／Looping。

**B-2 キーの正本と表示用カーブ（橋渡し方式）**
- 正本は、クリップに保存する Logical のキー列。
  - 位置・拡縮: `Scalar` の raw。回転: Logical `Quaternion` の raw。
  - 時刻は double。補間の種類と接線もキーごとに持つ。
- クリップごとに Logical の基準点（anchor）を持つ。
  - 表示・編集用に、Behaviour テンプレートの float/Quaternion フィールド（相対量）を置く。
  - これで Unity 標準の録画ボタン、インラインカーブ、Animation ウィンドウ（Dopesheet／Curves）がそのまま動く（`AnimatedParameterUtility` の条件を満たす）。
- 書き戻し:
  - Editor のフックで「表示用 float カーブ」の変更を検知する（`TimelineClip.curves` の変更／`AnimationUtility.onCurveWasModified`／Undo のコールバック）。
  - 変わったキーだけを「anchor＋相対量」として Logical のキーへ戻す。変わっていないキーの raw はそのまま残す。
  - 表示用カーブは常に Logical のキーから作り直す（正本は1つ）。
  - 数値入力（Inspector）は Logical のキーへ直接書く（`Scalar.TryParse`／式入力）。表示用カーブはそこから再生成する。
- 実行時の計算・ブレンド・適用はすべて Logical 型で行う。float の表示用カーブは実行時に使わない。
- 精度の限界（明示する）: カーブ画面でのドラッグは float の相対量の精度になる。anchor から1,000km離れると、約0.06mの刻みになる。
  - 正確な値は数値入力で入れる。
  - クリップが長距離にわたる場合は、anchor を分割する（区間ごとの anchor）か、移動用の経路クリップ（A）を使う。

**B-3 補間器**
- 補間器をジェネリック化する（`ILogicalInterpolator<T>`）。数値型とは独立に選べる。
- 提供するもの:
  - Constant
  - Linear
  - Hermite（Unity の Free／Auto／Clamped Auto／Linear／Constant／Broken 接線）
- Hermite は Scalar の乗算・加算で計算する（三角関数は不要）。
- 回転は、Unity の Animation トラックと同じく成分ごとに補間してから正規化する。2キー間の Linear は既存の `Quaternion.TryNlerp`。
  - slerp は使わない。Unity 標準と同じ挙動になり、逆三角関数が無い現状でも Q1.126 の精度を落とさない。

**B-4 ブレンドと適用**
- 重なったクリップは、独自の Mixer で Logical 型のまま重み付きで合成する。
  - 位置: Scalar の加重和。回転: 加重 nlerp。
- トラックオフセット（Apply Scene Offsets 相当）も Logical 型で合成する。
- 適用は `LocalPosition`／`LocalRotation`／`LocalScale` →`SyncUnityTransform()`。Unity Transform を直接書かない。

**B-5 Edit モードのプレビューと復帰**
- `IPropertyPreview.GatherProperties` を実装し、プレビュー開始時に `Transform.CaptureRawLocalPose` で raw を退避する。終了時に `RestoreRawLocalPose` で戻す。
  - この2つは internal なので、Editor アセンブリへ InternalsVisibleTo を追加する。
  - 既存の PoseBakeTrack にも同じ復帰を入れる（スクラブで値が残る問題）。

**B-6 録画**
- Scene View のハンドル（`LinearReferenceMeshRenderer`）と `TransformEditor` の変更は、Undo 経由で表示用の相対量に現れる。Timeline 標準の録画がそれをキーにし、B-2 の書き戻しで Logical のキーになる。
- ただし標準の録画は float に評価するので、録画中の値も相対量の精度になる。録画直後に、Logical Transform の raw から正確な値を取り直してキーを上書きする。

## 影響範囲

**新しく作るもの**
- `Assets/Omni/Core/Runtime/Sequencer/Timeline/Logical/` に `LogicalPath*` と `LogicalAnimation*`。
- 新しい `Omni.Sequencer.Editor`（asmdef）。
- テスト: `Assets/Omni/Development/Tests/EditMode/` 配下の Sequencer 用。

**変えるもの**
- `Omni.Logical.Transform` の InternalsVisibleTo（Editor 用）。
- `PoseBakeTrack` に `GatherProperties` を追加する。

**SolarSystem 側**
- `SolarSystemDirector`（着陸・探索・名場面・PullBack・カタログ）、`SolarSystemCameraController`（旅行・環ツアー）。
- `SolarSurfaceController`（ゲートと先読みの受け口）。
- 計測は `SolarLandingProfiler`。

**変えないもの**
- Picking、接地（`TryGroundRadius`）、BRG、Scene View の経路。これらは触らず、回帰で確かめる。

## 移行手順

1. **段3**: Core の契約と `LogicalPathPlayer`（純ロジック）、Timeline の殻を作る。EditMode テストを書く。Player で実行時に Timeline を組めるかを、既存の Player ビルドで確かめる。
2. **段4**: 着陸を `LogicalPathClip` に載せる。
   - `SampleLanding`／`PlaceLanding` を、1つの意図＋共通の解決に置き換える。
   - 先行カーソルを地表の先読みへ接続する。
   - `landing-profile:Moon` で再計測する。
3. **段5**: 旅行 → 探索（降下・離脱・乗り換え）→ 環ツアー → PullBack → 名場面 → 小天体 の順に移す。1つずつテストと実機で確かめる。
4. **段6**: 手動操作。近さ＋視線方向の先読みを整える。粗い進行を手動へ広げる場合は、足元の接地点をカメラに合わせて動かす。
5. **段6.5**:
   - `LogicalAnimationTrack`／`Clip`／`Mixer` と補間器を作る。
   - Editor の橋渡し、プレビューの復帰、録画の補正を作る。
   - 標準 Transform との比較テストを書く。
   - 段3の後なら、段4〜6とファイルが重ならない範囲で並行してよい。
6. **段7**: 文書を更新する（計画書の新設、古い記述の置換）。

## テスト計画

**EditMode（純ロジック）**
- 再生器: 許可秒数だけ進む、時計が止まっている間もカーソルが進む、失敗で有限に終わる、要点の順序。
- 予測と配置が、同じ時刻・同じ地面の高さで、Logical の raw まで一致する。
- 補間器: Constant／Linear／Hermite の各接線モードが Unity の `AnimationCurve.Evaluate` と原点付近で一致する（許容誤差を明記）。巨大座標（1 AU 先）でも、raw で期待値どおりになる。
- ブレンド、Ease、Extrapolation、Clip In、速度、トラックオフセット: 標準の Animation トラック（Transform）と LogicalAnimationTrack（LogicalTransform）に同じ Timeline 操作をして、原点付近で同じ結果になる。
- 書き戻し: 表示用カーブで1キーだけ動かすと、そのキーだけが変わり、他のキーの raw は不変。
- プレビューの復帰: スクラブ後に元の raw へ戻る。PoseBake も同様。

**Editor の手動確認（実入力）**
- 録画ボタン、Dopesheet／Curves の編集、コピー＆ペースト、Undo／Redo、保存して開き直しを、標準の Transform と見比べる。

**SolarSystem**
- `run-solarsystem-interaction-tests`、`run-solar-prewarm-tests`、`run-streaming-tests`。
- `landing-profile:Moon`（基準15.2秒）。全移動の実機確認、着陸中の画面撮影。

## リスクと対策

- **Player で実行時に Timeline を組めない**: 段3の最初に確かめる。だめなら、事前に作ったアセットに枠を置く方式にする（A-3）。
- **表示用 float カーブと Logical キーの二重管理によるずれ**: 正本は Logical のキーだけにし、表示用は常に再生成する。書き戻しは変更キーだけ。テストで一方向性を固定する。
- **Timeline の internal な挙動（録画・カーブ編集）が版で変わる**: 公開 API と Undo のコールバックだけで橋渡しする。Timeline の版を上げたときの回帰テストに入れる。
- **「完全互換」を満たせない操作**: 段6.5の実装中に、Unity の制約で同等にできない操作が分かったら、一覧と代替案をユーザーへ報告して判断を仰ぐ。現時点で分かっている制約は次の2つ。
  - カーブ画面のドラッグと録画は、float の相対量の精度になる（B-2、B-6）。
  - 回転の補間は成分補間＋正規化（Unity 標準と同じ）で、slerp ではない。
- **メインスレッドの負荷（先読みの要点評価）**: 1フレーム1点と結果の記憶で抑える。Motion.Sample の時間を前後で計測する。

## 未決事項

- [ ] 段6.5の Editor 橋渡しで、表示用カーブを「Timeline のクリップのカーブ（`TimelineClip.curves`）」に置くか、「Animation ウィンドウ用の代理 AnimationClip」に置くか。前者を推奨（標準の録画とインラインカーブがそのまま使える）。実装の最初に小さく試す。
- [x] 画角（FOV）: LogicalAnimationTrack のチャネルとして FOV・near・far も持ち、紐づいた Camera へ書く（2026-11-10 ユーザー決定）。float のチャネルなので、表示用カーブと正本が同じ精度になる。
- [ ] 長距離のキーフレーム移動での、anchor の分割規則（B-2）。

## 全デモへの拡張（2026-11-11 追記、合意待ち）

ユーザーが対象を「現在のデモシーンの全て」へ広げた。SolarSystem 用の A（経路）はそのまま使い、経路で表せないデモのために「評価」と「再生位置の操作」を足す。

### 各デモの今の進め方（コードで確認）

| デモ | 再生位置の進め方 | 出力 | 手動操作 |
|---|---|---|---|
| CosmicScale | `CosmicScaleDirector.Advance`: u を1段7秒で進め、段の境で止まる。ドラッグ中は指の位置、離すと勢いで進んで段へ寄せる（`m_Drag.Coasting`）。キーで目標の段へ移る（`m_Target`、近いほど遅く） | `CosmicShot.Evaluate(layout,u,state)` → カメラ、球2つ、月の地形、shader の global | 再生・停止、段送り、ドラッグで u を動かす |
| CosmicEvents | `StepPlayback`: 全体の秒を進め、始めと終わりで止まり、最後から最初へ戻る | `CosmicEventsScript` → 場面の根の有効化、`CosmicEventStage`、カメラ、global、暗転 | 再生・停止、場面送り、Home、ドラッグで視点（`m_DragYaw`／`m_DragPitch`） |
| CosmicHierarchy | u を進める（目標への移動は速さを時定数で寄せる `m_Pace`）。時刻 T は場面の倍率で進み、光速に近い旅ではカメラの移動量からも進む | `CosmicHierarchyShot.Evaluate(model,u,T,dragYaw,dragPitch,state)` → カメラ、ノード、軌道線、global、露出 | 再生・停止、段送り、ドラッグで視点、Plunge、光速の旅の切替 |
| EarthToMoon | 既に Timeline（`Journey.playable`／`LunarGate.playable`）＋ PoseBake | カメラ、乗り物、扉 | 一時停止、Seek、自由カメラ、演出へ復帰 |
| Moon／Moon2 | `MoonOrbitTour`: 経由点の秒を進め、地面の高さが取れるまで待つ。地面近くで速さを落とす（`RefinementPace`） | カメラ | 一時停止、Seek、手動姿勢（`ManualPose`）、ループ |
| SolarSystem | A の経路（本書の前半） | カメラ制御 → `WriteCamera` | 手動移動、自由入力 |

### C-1 評価（経路で表せないデモ）

- `ILogicalTimelineEvaluator`（仮称）: 再生位置（double 秒）→ その時刻の出力一式。
- 出力はデモの型のまま返す（Core は中身を知らない）。Core が決めるのは「どの時刻を評価するか」だけ。
  - 理由: Cosmic 系の出力は shader の global、場面の有効化、露出など種類が多い。共通のチャネル型を作ると、各デモの出力を詰め替える処理が増え、見た目を変えないことの確認が難しくなる。
- 書き手は今の各監督クラスの `Apply` のまま。監督クラスから外すのは「再生位置を進める部分」だけ。
- 各デモの式（`CosmicShot.Evaluate` など）は包むだけで書き換えない。

### C-2 再生位置の操作（手動操作の3分類）

| 分類 | 扱い | 該当 |
|---|---|---|
| 時刻の操作 | 再生器の再生位置・速度を動かす。動かし方（勢い、目標へ寄せる速さ）は今の式をそのまま「再生位置の操作器」へ移す | CosmicScale のドラッグ・勢い・目標の段、CosmicHierarchy の目標への移動、全デモの一時停止・段送り・Home・Seek |
| 重ねる操作 | 評価の出力に後から足す。再生位置は動かさない | CosmicEvents・CosmicHierarchy のドラッグで視点 |
| 乗っ取る操作 | 再生器の書き込みを止め、手動の書き手へ渡す。戻るときは戻り道を実行時の経路クリップにする | EarthToMoon の自由カメラと復帰、Moon の `ManualPose`、SolarSystem の手動移動 |

- 再生位置は「Timeline の時刻」と1対1にする。CosmicScale の u は、時刻 → u の対応（1段7秒、段の境の静止）を評価の中に持つ。
- 段の境の静止・最後から最初へ戻る、は Timeline のクリップ配置（静止のクリップ、Loop）で表す。

### D 時刻の純関数でない状態

- 不変条件: 自動再生で同じ時刻へ「通しで再生して着いた」ときと「Seek で飛んだ」ときで、評価の出力が一致する。EditMode テストで示す。
- CosmicHierarchy の時刻 T:
  - 自動再生の分は、再生開始時に固定の刻みで先頭から積み上げた表 `T_table(t)` から求める（式は今のまま）。
  - 手動の時刻の操作（ドラッグ・目標への移動）で進んだ分は、今と同じく実際の移動量から積み上げ、差分 `offset` として持つ。表示する T は `T_table(t)+offset`。
  - Home・場面の Seek では `offset` を0に戻す。
  - 推奨理由: 自動再生は Seek しても同じ絵になり、手動で動かしたときの「外の時間が進む」演出も保てる。
- CosmicHierarchy の見た目の β の平滑化: 時定数の平滑化は表示だけの補正として、Seek 時に初期化する。
- SolarSystem・Moon の地面の高さの追従: 外部の生成状況で変わるため、本書 A-1 の解決側の補正として Seek 時に初期化する。

### E 先読み（地形のあるデモ）

- Moon: `PrepareViewContacts`（固定の0.25／0.5／1／2秒先）を、A-4 の先行カーソルの受け手へ置き換える。
  - 接地の規則（地面の高さが取れるまで進まない）は安全のため残す。
  - `RefinementPace` は「粗い段階で視野を覆えれば進む」に置き換える。
- EarthToMoon: 月面の先読みを受け手として付ける。再生前の待ち（上限30秒）は許可側へ移す。
- SolarSystem と共有する受け手の実装場所（VG 側の共通部品にするか）は、Moon を移すときに決める。

### 移行の順序（全デモ）

1. 段3: A-3 の Timeline の殻と、C-1 の評価、C-2 の再生位置の操作器を作る。純ロジックを EditMode でテストする。
2. 段4: CosmicScale（地形も待ちも無いので、部品そのものを確かめられる）。
3. 段5: CosmicEvents → CosmicHierarchy（D の表）。
4. 段6: SolarSystem（本書の段4・段5）→ Moon → EarthToMoon。
5. 1つのデモを移し終えて確かめてから次へ進む。

### 追加のテスト計画

- 各デモ: 移す前の出力（Logical の raw と global）を時刻ごとに記録し、移した後に同じ時刻で一致すること。代表時刻の画像も撮り比べる。
- Seek と通し再生の一致（D）。
- Cosmic 系の Edit Mode（スライダーの位置を写す、Scene を変更扱いにし続けない、保存の前に開始位置へ戻す）と録画（`captureDeltaTime`）が変わらないこと。
- 実入力で、各デモの手動操作（C-2 の表）が今と同じに動くこと。
- 既存: `run-editmode-tests`（Cosmic 系）、`Tools/Invoke-CosmicScale.ps1 test`、`run-moon-tests`、`run-earthtomoon-tests`。

### 未決事項（全デモ）

- [x] CosmicHierarchy の時刻 T（2026-11-11 ユーザー決定）: 今の積み上げのまま、Seek の一致の例外にする。理由は、受入の撮影（`CosmicHierarchyAutomation` の6か所）が「T を固定の日時にしてから Seek する」手順で、Seek で T が変わらない前提のため。表にすると前もってカメラ位置の計算が最大2万回ほど要ることも分かった。u と突入の τ は表から求める（D の不変条件を満たす）。

### 進捗（2026-11-11）

- 段3: Core の時計 `LogicalTimelineClock`、Timeline の殻 `LogicalTimelineTrack`／`Clip`／`Driver`／`SinkRelay`。A-3 の `LogicalPathTrack` は分けず、経路も評価も同じトラック（クリップの識別子を受け手が解釈する）にした。テストは `run-logical-timeline-tests`。
- 段4: CosmicScale（`CosmicScaleTimeline`）。段5: CosmicEvents（`CosmicEventsTimeline`）、CosmicHierarchy（`CosmicHierarchyTimeline`）。各デモの式と書き手は変えず、Play で進行・Seek・一時停止・ループを確かめた。
- 実入力（OS のマウス）でのドラッグ操作は、Editor が前面に無い環境のため未確認。
- 段6（着陸）: `SolarLandingPath`（天体固定座標の意図。向きも天体固定で持ち、開始時の向きからの寄せも天体固定で行う）と `SolarSurfacePathPlayback`（`LogicalPathPlayer`＋地表の移動許可＋先行カーソル＋Timeline）。予測と配置はカメラ制御の `TryResolveSurface` だけを通る。以前は配置だけがメッシュの天体でメッシュの地面を使い、予測は使っていなかった（ずれていた）。先行カーソルの要点は1回に1つ、地表の任意先読み（`ISolarSurfaceLookahead.Prefetch` → `Predict`）へ渡し、必須区間が未完成の間・予算で収まらない間は受けずに次のフレームへ回す（休止規則を維持）。
  - 計測（`landing-profile:Moon`、2026-11-11、同じ共有 Editor・非前面）: 15.3 秒（基準 15.22 秒）、最長停止 0.51 秒（同じ）、待ち 15/342 フレーム（基準 12/297）、フレーム中央値 46.0 ms・p95 64.4 ms（基準 49.8・84.1 ms）、作った地形 4551（基準 4026、先読みの要求が増えた分）。所要時間は変わらず、悪化なし。
  - テスト: `SolarSurfacePathTests` 5件（予測と配置の Logical の raw 一致、以前の式との一致、失敗で有限に終わる、先読みの順序と休止、地面の高さを意図に含めない）。`run-solarsystem-interaction-tests` 270件、`run-solar-prewarm-tests` 10件、`run-streaming-tests` 287件が合格。
- 段6（探索の降下・離脱）: `SolarExplorationRadialPath`（天体固定の一定の方向・滑らかな対数の高度・天体固定の向き）を `SolarSurfacePathPlayback` で再生し、以前の `SampleExplorationRadial` と `UpdateExploration` の二重実装をやめた。置き方は着陸（天体固定に固める）と違い、天体を追従する `SolarPathPlacement.Relative` のまま。
  - 地面の高さの追従（未着の上界から実測へ下がったとき、時定数 0.5 秒で寄せる）は、以前は探索だけが持っていた。これを解決側（`SolarSurfacePathPlayback`）の唯一の状態にし、着陸にも効く。予測は「その時刻までに減った残り」を当てる。Seek・作り直しで 0 から（D の実行時の補正）。
  - 地面の半径はカメラ制御の `TrySurfaceGround` に1つにした。地表の定義が無い天体（ガス惑星）は `TryGroundRadius` が 0 を返すため、天体の半径を使う（以前の共通の解決のままだと中心に置かれていた。探索は別の関数で半径を使っていたので表に出ていなかった）。
  - 計測（`exploration-profile`、自然な時間、2026-11-11）: 水星 13.08 秒（乗り換え 3.93・降下 8.06（止まり 0.36）・観察 1.06）、観察時の地面からの高さ 2.0047 m。木星 11.99 秒（止まり 0）、観察の高度 142,984 m（半径 × 0.002 と一致）。どちらも完走し、Scene は元に戻った。
  - テスト: `SolarSurfacePathTests` に探索の降下・離脱の式の一致（2件）と地面の追従を追加（合わせて 8 件）。`run-solarsystem-interaction-tests` 273 件が合格。
- 段6（SolarSystem の残りの自動移動、2026-11-11 ユーザー判断で範囲を決定）:
  - Timeline に載せた: 探索の乗り換えの弧、PullBack、小天体への移動。宇宙での移動なので地表の準備は待たず、`SolarSpacePathPlayback`（終わりで止まる時計＋1クリップの Timeline）で進め、置き方は今までの式のまま監督クラスが受け手として行う。PullBack は以前は壁時計の経過で進んでいた（録画で早送りになる）が、監督クラスの dt（録画の固定刻みを含む）で進むようになった。小天体への移動は、移動中だけ Timeline の時刻で進め、着いた後の周回・ズームは今までどおり手動。
  - 載せない: 旅行（JumpTo・カタログの Frame／CloseView・接近 BeginApproach）と土星の環ツアー。既にカメラ制御の中で予測と配置が同じ関数（`UpdateTravel`／`UpdateRingTravel`、予測は同じ制御の複製で同じ関数を回す）を通り、地表の移動許可（`SolarMotionKind.Path`）も受けているため。名場面（PlaceShot）は移動ではなく1回で置くだけなので対象外。
  - 確認: `run-solarsystem-interaction-tests` 273 件、`run-logical-timeline-tests` 44 件が合格。水星の探索（乗り換えを含む）13.32 秒で完走、観察時の地面からの高さ 2.0045 m。PullBack を Play で再生し、カメラが経路を進み、新しい例外が無いことを確認（終わりまでの再生は未確認）。小天体への移動の Play での確認は未実施（既存の `SolarMinorNavigationTests` などは合格）。
  - その後（2026-11-12）: 名場面と PullBack はユーザー判断で機能ごと取り除いた。Timeline に載る宇宙での移動は、探索の乗り換えの弧・土星の区間と最後の演出・小天体への移動になった。
- 段6.4（手動操作、2026-11-11）: 手動にも粗い進行を使い、足元は「カメラが描画中のメッシュの内側へ入らない」ことで守る（詳細と計測は `DevelopmentDocs/Plans/0.1.0/SolarSystemProgressiveExploration.md` の「手動操作への拡張」）。月面の前進 30 秒で、進めた割合は従来の 8.3% から 84.4%、最長停止は 1.87 秒から 0.14 秒。計測入口 `manual-profile:<天体>[:strict]` を追加。近さと視線方向の先読みの優先度は、既存の手動の予測（今の入力が続く仮定で将来の視点を作る）のままで、新しい調整はしていない。
  - 共有 Editor の注意: Edit Mode でコンパイルを繰り返した後、SolarSystem の Scene を開いたまま Play すると、監督クラスの開始済みの印だけが残って初期化されず例外になる。Play の前に Scene を開き直す（別の Scene を開いてから戻す）。

## Timeline のアセットを正本にする（2026-11-15）

ユーザーの指示: Timeline のアセットそのものを正本にし、スクラブの後に元の値へ戻す。Timeline を使っている Scene と、使うべき Scene も対応する。
判断の基準は「標準の Unity で、小さな物を小さな座標で表すときはどうするか」。標準では、動きは Timeline のクリップ（Animation のキー、Activation・Control・Audio）で作り、時刻と値の両方がアセットにある。クリップを動かせば再生が変わり、プレビューを終えれば値は元へ戻る。

### 実施済み

- 段 1（Core）: `LogicalKeyframeClip`／`LogicalKeyframeTrack`（double のキー）、`LogicalKeyframeSequence.TryRead`、`LogicalTimelineDriver.TryReadClips`（アセットの並びの読み出し。不正なら理由を返す）。`ILogicalTimelinePreview`（`GatherPreviewProperties` で書き換える部品を登録、`EndPreview` で Scene に無い状態を戻す。Edit Mode でグラフが壊されたときにミキサーが呼ぶ）。
- 段 2（Moon／Moon2）: 経由点 15 個を `Timeline/MoonOrbitTour.playable` のキーフレームのクリップ 1 本のキーにした（`DevelopmentDocs/Plans/0.1.0/MoonDesign.md`）。
- 段 3（CosmicScale・CosmicEvents・CosmicHierarchy）: 3 つとも `Timeline/<名前>Autoplay.playable` をクリップの並びの正本にし、Scene の PlayableDirector と監督クラスの `m_AutoplayTimeline` へ結ぶ。時刻 ↔ 再生位置（u・場面の位置・τ）の対応は、各台本（`CosmicScaleTimeline` など）の `TryUse` がアセットの並びから求める。アセットが無い・不正なら自動再生は進まない（エラーを 1 回。コードの並びへ戻らない）。コードの並び（`Clips()`）は、アセットを最初に作るとき（`CosmicScaleTimelineAuthoring`、`build-autoplay-timeline`。読めるアセットには触らない）だけ使う。
  - クリップの長さの意味: CosmicScale の段は長さに対する割合（以前と同じ）。CosmicEvents の場面と CosmicHierarchy の旅・突入は実時間のまま進み、伸ばすと最後の値で止まり、縮めるとそこで切れる（標準の Animation クリップと同じ）。
  - Edit Mode のスクラブ: 主カメラ・Radial・球（CosmicScale）、場面の根の有効化と場面の中の Logical Transform（CosmicEvents）、ノード・本体・軌道線（CosmicHierarchy）を登録する。再生位置はプレビューの前の値へ戻す（`EndPreview`）。CosmicHierarchy の突入は Play 中だけなので、スクラブでは最後の場面で見せる。

### 段 4: EarthToMoon（2026-11-15 実施）

調査（コードで確認）:
- Timeline（`Timeline/Journey.playable`・`LunarGate.playable`）は普通の PlayableDirector で再生している。カメラは `PoseBakeTrack` のクリップ 1 本（120 Hz の Logical の raw のサンプル）、乗り物は `JourneyRides.asset`、字幕の章は `EarthToMoonPresentationTrack` のクリップ 11 本、音は Audio トラック。
- 字幕のクリップは飾りで（ミキサーは空）、HUD は章の定義 `EarthToMoonDefinition.IndexAt`（コードの章の時刻 `EarthToMoonRideModel.ChapterTimes`）から字幕を引く。クリップを動かしても字幕は変わらない。
- カメラの動きは、通過点の補間ではなく、`EarthToMoonRideModel.Evaluate` の式（動く船から地球・月を向く、水平線の見下ろし角、扉の開閉と同期）。標準の Unity なら、制約や Cinemachine で組んだリグの動きを Animation クリップへ焼き込んだもの（Recorder の録画）に当たる。焼き込み（PoseBake）は既に時刻と値の両方がアセットにある。
- ずれている所: 焼き込みが使えない間の代わり（`ApplyTimelineFallbackWhenBakeUnavailable`）、自由視点からの戻り、地形の先読みが、焼き込みではなくコードの式（`EarthToMoonDefinition.Sample`）を読む。

提案（基準から）:
1. 字幕の章: 章のクリップに章番号を持たせ、HUD はその時刻の有効な章のクリップから字幕を引く（クリップを動かすと字幕の時刻が変わる）。`EarthToMoonDefinition` の章の時刻（`m_Shots`）は使わない。
2. カメラと乗り物: 焼き込みのアセットを正本にする（標準の録画したクリップと同じ）。代わり・戻り・先読みも焼き込みを読み、コードの式を直接読まない。式（`EarthToMoonRideModel`）は焼き込みを作る道具（リグ）のまま。焼き込みが古い（式と食い違う）ことは今の検証値（hash）で知らせる。
3. カメラを通過点のキーにはしない（計画の当初の案から変更）。式が動く船や扉と連動しているため、通過点の補間に置き換えると見た目が変わる。
4. スクラブ: カメラは `PoseBakeTrack` が登録済み。字幕は HUD が時刻から引くだけで Scene の値を書かないので、戻す物は無い。

実施（提案 1〜3）: 字幕のクリップに章番号を持たせ（既存の 2 つのアセットへ開始の順に書き入れた）、HUD・先読み・代わりの姿勢はアセットから読む。Core の `PoseBakeTrack` は、焼き込みをクリップの中の時刻で読む形に変えた（標準のクリップと同じ。以前はクリップを動かしても絶対時刻で読んでいた。使うのは EarthToMoon だけ）。`PoseBakeTrack.TrySamplePose` で任意の時刻の姿勢をアセットから読める。build はクリップの置き方を変えない。テストは `EarthToMoonTimelineAssetTests`。乗り物・照明・音はまだ Timeline のトラックではない（残り）。

### 段 5: Asteria（2026-11-15 実施）

調査: 物語は `AsteriaStoryTimeline`（639 秒、ショット 30 本余り）のコードの表で、Timeline のアセットは無い。時計は語り（声の音）の時計。ショットは、開始と終了、カメラと注視点の始点と終点（惑星の緯度経度・船の局所・月の局所などの種類つき）、視野角とズーム、主星の時刻、向き直り、動く区間、着陸艇の扱いを持つ。

提案（基準から）: 標準の Cinemachine のショットのクリップと同じく、ショット 1 本を Timeline のクリップ 1 本（`AsteriaShotClip`。上の値をクリップのアセットに持ち、Inspector で直せる）にする。クリップの開始と長さがショットの開始と終了。声と BGM は Audio トラックへ移す（時計は Timeline の時刻）。点を世界の座標へ解く式と着陸艇の動きは今のまま監督クラス（リグ）が持つ。既定の表はアセットを最初に作るときだけ使う。

実施: ショットのクリップ（`AsteriaStoryShotClip`、`AsteriaStoryShotTrack`）と `Timeline/AsteriaStory.playable`（18 本、639 秒）。監督クラスはアセットのショットを使い、BGM と Web の準備も同じ並びを読む。Clip In と速さはショットでは使わない（`ClipCaps.None`）。テストは `AsteriaStoryTimelineAssetTests`。残り: 声と BGM を Audio トラックへ移し、時計を Timeline の時刻にすること（今は語りの時計）。Timeline ウィンドウのスクラブでカメラを動かすこと（Edit Mode で惑星などの状態が要るため未対応。スクラブしても何も書かないので、値は残らない）。

## 合意状態

- 2026-11-10: 設計書を作成。画角は同じトラックで扱う（ユーザー決定）。ユーザーが合意し、段3へ進む。
- 2026-11-11: 「全デモへの拡張」を追記。合意待ち。
- 2026-11-15: 「Timeline のアセットを正本にする」を追記。段 1〜5 を実施（段 4・段 5 は提案の形で実施。ユーザーの確認待ち）。
