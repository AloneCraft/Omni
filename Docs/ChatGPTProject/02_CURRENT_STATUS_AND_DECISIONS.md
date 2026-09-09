# Omni — 現在地、決定事項、リスク

更新日: 2026-08-29  
注意: 作業ツリー観測時点のスナップショットであり、リリース判定ではありません。

## 現在地

### 確認できたこと

- ブランチ名は`Galaxy最適化中`です。
- Unity 6000.5.10f1、URP 17.5.0を使用しています。
- Logical座標、Radial描画、Editor Navigation、Material変換、Bake/Culling、Batch Rendering、Galaxy/Saturnデモが実装されています。
- 直近コミットはScene Viewの描画・操作負荷、境界表示、カリング、Saturn、ローカライズを中心に更新しています。
- Build Settingsには次の5 Sceneが登録されています。
  - `Assets/Scenes/Omni.Logical.Transform/Omni.Logical.Transform.unity`
  - `Assets/Scenes/Terminal/TerminalScene.unity`
  - `Assets/Scenes/Oasis/OasisScene.unity`
  - `Assets/Scenes/Garden/GardenScene.unity`
  - `Assets/Scenes/Cockpit/CockpitScene.unity`
- GalaxyとSaturnのSceneは存在しますが、調査時点のBuild Settingsには登録されていません。

### 現在の未コミット作業

作業ツリーには既存の変更があり、本資料はそれらを変更していません。主要な作業領域は以下です。

- Radial描画とUnity描画の切替、状態キャッシュ、Manager UI
- `RadialGlobalRenderSystem`とScene View logical viewport
- Material状態管理とVFX Graph向け変換・検証・runtime registry
- OasisとSaturnのScene更新
- Editor自動化、テスト、実行ツール

未追跡のVFX関連コードやテストも存在するため、「現在の設計」はHEADだけでなくworking copyも含めて評価する必要があります。

## 直近テスト結果

`TestResults`に保存された2026-08-28の結果です。現在の未コミット変更を含む最新再実行結果とは限りません。

| Suite | 合計 | 成功 | 失敗 |
| --- | ---: | ---: | ---: |
| `Manager.EditMode.6000.5.10.xml` | 620 | 608 | 12 |
| `Galaxy.EditMode.6000.5.10.xml` | 21 | 20 | 1 |

失敗は主に以下の領域に分布します。

- Logical Near Clipの境界値
- Scene内`Omni.Logical.Transform`数を固定値で期待する回帰テスト
- Scene View入力、camera state、culling stateの復元
- Radial Bake spatial indexの可視集合
- Overlayの状態永続化と長さParserの精度差
- Sphere labelのrigid anchor packet
- Shader hookの上流契約文字列
- Galaxy静止画評価後のraw rotation復元

この一覧から、単一の根本原因とは断定できません。意図した仕様変更に追随していないテストと、実回帰を分ける必要があります。

## 既に採用されている重要な判断

### 1. Logical空間を正本にする

極端スケールの位置、回転、距離はLogical型を正本とし、Unity `Transform`や`float`は有限な表示・物理境界として扱います。安易な`Vector3`中心設計への置換はプロジェクト目的を損ないます。

### 2. Radialは描画だけでなく周辺契約まで含む

頂点ワープだけではなく、Depth、Normal、Culling、Picking、Scene View、Camera lifecycleまで同じ空間規約へ揃える方針です。

### 3. 変換は再生成・復元可能であること

既存MaterialやShaderを一括変換する一方、元へ戻せること、生成物のGUIDを安定化すること、壊れたScene参照を検出・修復できることを重視しています。

### 4. 静止画の色差だけをRadial検証に使わない

カメラを中心とした距離写像は、同じ視線上では画面色が変わらない場合があります。深度、offset center、頂点値、可視集合、GPUへ渡したpacketなどを併用します。

### 5. Galaxyを既存デモの正本としてSaturnへ拡張する

SaturnはGalaxyを破壊的に置換せず、共通化できる基盤だけを再利用し、ring生成・大量描画・章構成を追加する方針です。

## 高優先リスク

| リスク | 影響 | 次に必要な証拠 |
| --- | --- | --- |
| working copyとテスト契約の不一致 | 回帰と意図変更を区別できない | 変更単位ごとの対象Suite再実行、失敗の分類 |
| VFX Graphを含むRadial切替の途中状態 | Scene状態や生成Assetが不整合になる | Unity/Radial往復、失敗時Rollback、再起動後状態のテスト |
| Scene View lifecycleとcamera override | Editor負荷、操作不能、別Cameraへの状態漏れ | Camera A/B/A、Repaint、PlayMode遷移の回帰計測 |
| per-vertex radial warpの幾何破綻 | 巨大球や近接飛行で形状が崩れる | tessellation/mesh密度別の定量比較と採用境界 |
| Bake/Culling/BRGの複雑性 | 見える物の欠落、CPU/GPU負荷増大 | ground truth可視集合、Counter、Profiler比較 |
| 追記型の古い文書 | 解決済み課題を現在課題と誤認する | 現行symbol/test/commitとの照合 |
| Unity Sceneの大量差分 | レビュー困難、意図しない保存 | Scene変更の目的別分離、Editor検証、差分要約 |

## ChatGPT Projectで最初に決めるべき論点

1. **製品の主軸**  
   Omniを「Editorで既存プロジェクトを変換する製品」「Runtime SDK」「極端スケール映像制作基盤」のどれとして最優先にするか。

2. **安定版の定義**  
   Omni.Logical.Transform、Radial描画、Scene View、変換/復元、Galaxy/Saturnのどこまでを同一リリースゲートに含めるか。

3. **現在の失敗の扱い**  
   13件の記録済み失敗を、仕様変更による期待値更新、実回帰、flaky/環境依存へ分類し、赤いSuiteのまま機能拡張を続けるか判断する。

4. **VFX対応の完成条件**  
   Particle output、multi-pass、生成Shader、Scene切替、Build時検証のどこまでを必須にするか。

5. **性能の成功指標**  
   CPU frame、GPU frame、visible count、resident count、Scene View idle costなど、デモ映像ではなく製品判断に使う指標を固定する。

## 推奨する検討順

1. working copyの変更目的と完了条件を1ページに固定する。
2. 記録済みテスト失敗を分類し、仕様の正本を確定する。
3. Unity/Radial切替とScene View lifecycleを安定化する。
4. VFX、Batch Rendering、Saturnの拡張をそれぞれ独立した受け入れ条件で進める。
5. その後に配布形態、UX、ドキュメント、サンプル構成を決める。

