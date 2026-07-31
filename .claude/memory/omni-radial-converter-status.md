---
name: omni-radial-converter-status
description: ScaleSpace→Omni移植の完了済み作業と残タスクの概要（2026-07-31更新）
metadata:
  type: project
---

# Omni 移植プロジェクト状況（2026-07-31 更新）

## 完了済み

### 1. 最小分解能ドロップダウン自動選択バグ修正
- `BestLandmarkIndex()` のシグネチャ修正（`OmniProjectSettingsProvider.cs`）

### 2. コード生成の命名不一致修正
- ジェネレーター・生成ファイルの命名を `Scale*` → `Logical*` に統一
- クラス名: `LogicalPrecision`, `LogicalIntRaw`, `LogicalWideInt`, namespace: `Omni.Core`

### 3. Project Settings UI 改善
- ラベル削除・横並び・白文字 LabelField・保存ボタン左詰め・2重確認ダイアログ削除

### 4. Converter 移行ツール作成
- `Assets/Omni/Converter/` 一式

### 5. RadialInject.hlsl の include パス修正
- `Assets/ScaleSpace/Runtime/Shaders/RadialWarp.hlsl` → `Assets/Omni/Runtime/Sharders/RadialWarp.hlsl`

### 6. コードジェネレーターのコメント修正
- `LogicalPrecisionCodeGenerator.cs`: `ScaleSpace` → `Omni`, クラス参照を `Scale*` → `Logical*` に更新
- `LogicalPrecision.Generated.cs`: 同上
- `LogicalLimbs.Generated.cs`: 同上

### 7. Converter 既存ファイル上書きバグ修正
- `RadialMaterialConverter.cs`: 既存 `_Radial` 版がある場合に `AssetDatabase.DeleteAsset` してからコピーするよう修正（従来は空実装で `CopyAsset` が失敗していた）

### 8. ShaderGraph 用 RadialWarpNode.hlsl 作成
- `Assets/Omni/Runtime/Sharders/RadialWarpNode.hlsl` — ShaderGraph Custom Function Node 用ラッパー

## 残タスク（Unity 実機が必要）

1. **TerminalScene で `Tools > Omni > Converter` メニュー検証**
   - Scan → Convert All Materials → Apply → Validate の一連フロー
2. **ShaderGraph に `RadialWarp()` 頂点カスタムファンクションノード追加**（手動、v1制限）
   - `RadialWarpNode.hlsl` を使う
3. **`Project Settings > Omni` で「保存」→ 再生成テスト**
   - 生成コードのコメントが新しくなっていることを確認

## 未移行（既知）
- `RadialCamera.cs` はまだ `namespace ScaleSpace`。`RadialSettings.cs` が `using ScaleSpace;` で依存
- ShaderGraph へのノードグラフ注入は v2 課題

**Why:** 別チャットや将来のセッションで作業を継続するためのコンテキスト
**How to apply:** 新しいチャット冒頭に貼り付けて共有
