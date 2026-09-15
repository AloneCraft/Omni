# 現在の未解決事項

この文書には、現在の開発判断や検証に影響する未解決事項だけを置きます。

## 後続レンダリング対応

### RENDER-REG-001: 描画統合の期待値評価と自動実行

- 状態: Logical ray-plane/ray-triangle/ray-AABB期待値、Smoke/Regression/Extended/Performance 実行行列、Camera実使用Rendererと要求Forward/Forward+の照合は実装済みです。画素・buffer evaluator と行列実行 orchestrator は未実装で、Capture は誤って Passed にせず `NotRun` を保存します。
- 残作業: 位置復元、法線、MotionVectors、線形色、A/B差分の evaluator を capture buffer へ接続し、実行行列を Editor/Player runner で消化します。
- 受入: Forward/Forward+ を実 Renderer 設定で切替え、Editor/Windows Standalone/WebGPU の Case×Preset×Path 結果を Run ID 単位で保存します。
- Guardrail: 描画サンプルが存在すること、Forward fallback、未実行環境を合格へ読み替えません。

### RENDER-ECS-001: ECS Omni BRG の Logical Bounds と全 Pass

- 状態: 実 Entity/System と128-byte現在/前 pose record の BRG 描画は動作済みです。現在の provider は conservative all-visible、検証 shader は基礎 Forward/Depth のみです。
- 残作業: camera-relative Logical Bounds/Culling、Lit、ShadowCaster、DepthNormals、MotionVectors を同じ resident generation と Camera packet へ接続します。
- 受入: ECS-001 と関連 DEP/SHD/MOT/CAM Case を GameObject 経路と同じ期待値で合格させます。
- Guardrail: 巨大 Bounds や all-visible を正常 Culling 対応の代用にしません。

### RENDER-VFX-001: precise Logical Anchor の前フレーム packet

- 状態: 未実装。通常の World/Local VFX は previous element/object と previous Camera Radial packet へ接続済みです。
- 影響: precise Logical anchor を使う VFX の anchor 移動時は、誤った巨大 MotionVector を出さずゼロへ Fail Closed します。
- 完了条件: 現在/前 anchor の Logical pose、世代、原点変更を同じ規約で material/output update へ供給し、VFX-007〜010 を複数 Camera と Standalone で合格させます。
- Guardrail: 現在 anchor を前フレームとして再利用して見かけ上のゼロ motion に固定しません。

### RENDER-EG-001: Entities Graphics ネイティブ描画対応

- 状態: 後続実装待ち。現在の `Entity/System -> Omni BRG` 対応とは別の受入項目です。
- 目的: Unity 標準 Entities Graphics を利用するプロジェクトで、Logical/Radial 描画を成立させます。
- 必要な接続: 高精度 Logical データ、有限の表示用 Transform、Bounds/Culling、Material property、Camera 別描画状態、現在/前フレーム履歴です。
- 再利用対象: Rendering Regression の Case ID、Fixture、独立期待値、画像比較、結果形式です。
- 完了条件: 同じ Case ID を Entities Graphics 経路で実行し、Forward/Forward+、複数 Camera、MotionVectors、Windows Standalone を確認します。
- Guardrail: DOTS 駆動 VFX Hybrid または Omni BRG の成功を、Entities Graphics ネイティブ描画の成功として扱いません。
- 詳細: [OmniEntitiesGraphicsIntegration](Plans/OmniEntitiesGraphicsIntegration.md)。

## 製品判断待ち

### UB-009: 既にRadial対応済みの独自Materialの表示

- 状態: 仕様決定待ち。
- 影響: Scene外の独自Materialが既にRadial Shaderを参照するとき、Omni Managerで生成済み・未生成・切替可能のどれとして扱うかが未定義です。
- 次の判断: Managerが表示する状態と、Standard/Radial切替を提供する対象範囲を決めます。
- 関連: [RadialGenerator.md](RadialGenerator.md)、`Assets/Omni/Editor/Manager/`。

### UB-010: Unity軸ギズモの補間アニメーション

- 状態: 仕様決定待ち。
- 影響: 軸ギズモによるUnity標準の補間を、不変条件モニタが入力なしの姿勢変更として報告します。
- 次の判断: 補間を入力に由来する遷移として扱うか、監視対象外のUnity所有遷移として扱うかを決めます。
- 関連: [SceneViewNavigation.md](SceneViewNavigation.md)、`Assets/Omni/Editor/Diagnostics/OmniInvariantMonitor.cs`。

### UB-012: Saturnクレジットの欠落グリフ

- 状態: フォントとライセンスの選択待ち。
- 影響: 日本語を含むクレジットが欠落グリフで表示されます。
- 次の判断: 使用可能なフォント、ライセンス表記、Saturn asset manifestへの登録方法を決めます。
- 関連: [Plans/SaturnDemoDesign.md](Plans/SaturnDemoDesign.md)、`Assets/Scenes/Saturn/Configuration/`。

## 未再現の観測

### UB-007: 選択輪郭の誤警告

- 状態: 一度観測されたが、現在は再現手順を確立できていません。
- 影響: 輪郭が描画済みでも監視が違反を報告する可能性があります。
- 次の確認: 実入力と対象画素を同じScene Viewで対応付け、再現できた場合だけ修正対象として再分類します。

### UB-008: 再コンパイル直後の初回フレーミング

- 状態: 一度観測されたが、現在は再現手順を確立できていません。
- 影響: 最初のHierarchy操作がviewport rebuild制限で拒否される可能性があります。
- 次の確認: Domain Reload直後の実入力経路で再現を先に確立し、通常のF／ダブルクリックと区別します。
