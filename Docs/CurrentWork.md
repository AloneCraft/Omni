# 現在の未解決事項

この文書には、現在の開発判断や検証に影響する未解決事項だけを置きます。

## 修正後の実UI確認待ち

### UB-023: Overlay数値入力のエラー表示

- 状態: 修正済み・実UI確認待ち。
- 影響: 論理位置または角度欄に不正な値を確定したとき、利用者がエラー内容を読める状態で保持される必要があります。
- 次の確認: 位置欄と角度欄の両方で、不正値の確定、表示、正常値への復帰を実入力で確認します。
- 関連: `Assets/Omni/Editor/Overlay/OmniSceneOverlay.cs` と同領域のOverlayテスト。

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
