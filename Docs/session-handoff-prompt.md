# Omni Radial Generator — セッション引継ぎプロンプト

## プロジェクト概要

Unity 6.5 プロジェクト `G:\Unity\6.5\Omni`。ScaleSpace（対数ワープレンダリング）から移植された
Omni システム。既存シーンのマテリアル・シェーダーを Radial 対数ワープ対応に一括変換する
Editor ツール群を開発中。

元ネタの ScaleSpace プロジェクト: `G:\Unity\6.5\ScaleSpace`

### 主要ディレクトリ
```
Assets/Omni/
├── Runtime/Sharders/     # シェーダー（RadialGlobalLit, RadialWarp.hlsl, RadialInject.hlsl, RadialWarpNode.hlsl）
├── Runtime/Render/       # RadialGlobalRenderSystem（MaterialPropertyBlock でカメラパラメータ配布）
├── Runtime/RadialCamera.cs  # namespace ScaleSpace（ScaleSpace のコードが混在）
├── Converter/            # RadialMaterialConverter, RadialMaterialApplier
├── Editor/Manager/       # OmniManagerWindow, MaterialsTab, ShadersTab, OmniShaderGenerator, OmniShaderGraphInjector
├── Editor/Overlay/       # SceneView オーバーレイ
├── Generated/            # 生成物出力 (Project/Packages/User)
└── Docs/                 # RadialGenerator_v1.md, RadialGenerator_v2.md
```

## これまでに完了した作業

### 1. バグ修正
- **ピンクマテリアル**: `RadialInject.hlsl` の未使用変数 `_RadialGlobal_Threshold` を削除
- **シーン参照欠如**: `RadialMaterialConverter.ConvertMaterial` で再生成時に `AssetDatabase.DeleteAsset` → 上書き更新（GUID維持）に変更
- **Play モードエラー**: `MaterialsTab.DrawDisplayModeBar` に `EditorApplication.isPlaying` ガード追加
- **Object 曖昧参照**: `Object` → `UnityEngine.Object` に明示（`System.Object` との競合回避）

### 2. OmniManager UI 改善
- **MaterialsTab / ShadersTab**: 列構成を4列統一「状態 / 名前 / 相対パス / 使用数」に再編成
- **生成ボタン**: 「状態」列に統合
- **[元][先] ボタン**: 各行に追加（Project ウィンドウで Ping）
- **列幅ドラッグ**: 両タブでリサイズ可能
- **行選択即時反映**: `SetHostWindow(EditorWindow)` → `Repaint()` でラグ解消
- **シェーダーサマリー**: 総数/手書き/ShaderGraph/生成済 を表示、MaterialsTab と高さ揃え

### 3. ダブルクリック機能
- **OmniDockedInspector**: 元アセット(左) + Omniアセット(右) をフローティングで左右配置
- **MaterialsTab ダブルクリック**: 2つの Property Editor を左右に開く
- **ShadersTab ダブルクリック**: 2つの ShaderGraph Editor を左右に開く（ShaderGraph は遅延検索）
- **ウィンドウ再利用**: 前回の窓を閉じて再生成、窓が増え続けない
- **InspectorWindow 保護**: メインのドッキング Inspector は触らない

### 4. ラッパー方式への一般化（v1→v2 ブリッジ）
- **ResolveRadialShader**: URP標準シェーダーを特別扱いせず、全 `.shader` をラッパー方式に統一
  - 優先: `Omni/Radial/{name}` ラッパー
  - フォールバック: `Omni/RadialGlobalLit`
- **OmniShaderGenerator**: SubShader Tags 引き継ぎ + CustomEditor 引き継ぎ
  - `"UniversalMaterialType" = "Lit"` → URP Lit インスペクター UI
  - `CustomEditor "UnityEditor.Rendering.Universal.ShaderGUI.LitShader"` → リッチ UI

### 5. ShaderGraph 自動注入（v2 — 部分的）
- **RadialWarpNode.hlsl**: ScaleSpace 版に更新（`RadialWarpToObject_float`, ShadowCaster/Meta ガード追加）
- **OmniShaderGraphInjector.cs**: プロパティ＋ノード注入（エッジ注入は未完了）
  - 7個の `_RadialGlobal_*` プロパティを Blackboard に追加
  - PositionNode + CustomFunctionNode（RadialWarpToObject）を挿入
  - `\n\n` 区切りで MultiJson 形式に対応
  - **⚠️ エッジ配線は未実装**（root JSON 文字列操作が ShaderGraph パーサーと競合するため）

## 残課題

### 優先度 高
1. **ShaderGraph エッジ注入の完成**: `OmniShaderGraphInjector` にエッジ配線を追加する
   - PositionNode → CFN worldPos, CFN out → VertexDescription.Position
   - PropertyNode → CFN 各パラメータ入力
   - 課題: 文字列操作で root JSON の `m_Edges` 配列を編集すると `MultiJsonInternal.Parse` が失敗する
   - 対策候補: JSON オブジェクトとして正しくパースして操作する、または Unity の `ShaderGraph` API を直接使う

2. **ShaderGraph ダブルクリックでドッキング解除**: 
   - 現在 `OmniDockedInspector` は ShaderGraph エディタを遅延検索して `position` 設定
   - `position` 設定でドッキング解除されるはずだが、要確認

### 優先度 中
3. **ScaleSpace 名前空間の分離**: `RadialCamera.cs` などが `namespace ScaleSpace` のまま `Omni.Runtime` に入っている
   - 本来は `Assets/ScaleSpace/` として独立パッケージにすべき
4. **Float Origin 移植**: ScaleSpace の `ScaleFloatOrigin`, `ScaleCamera`, `ScaleTransform` が未移植
5. **Terrain ストラテジパターン化** (v2): `RadialGlobalRenderSystem.RefreshTargets()` のハードコード収集を改善

### 優先度 低
6. **コリジョンワープ追従** (v2)
7. **Undo 完全対応** (v2)

## 主要ファイルと役割

| ファイル | 役割 |
|---|---|
| `Converter/RadialMaterialConverter.cs` | マテリアル複製＋シェーダー解決（`ResolveRadialShader`） |
| `Converter/RadialMaterialApplier.cs` | シーン Renderer/Terrain のマテリアル差し替え |
| `Editor/Manager/OmniManagerWindow.cs` | 統合管理ウィンドウ（`Window/Omni/Omni Manager`） |
| `Editor/Manager/MaterialsTab.cs` | マテリアルタブ（スキャン/生成/適用/復元） |
| `Editor/Manager/ShadersTab.cs` | シェーダータブ（スキャン/ラッパー生成） |
| `Editor/Manager/OmniShaderGenerator.cs` | 手書き `.shader` → ラッパー生成（HLSL抽出＋注入） |
| `Editor/Manager/OmniShaderGraphInjector.cs` | `.shadergraph` → ワープノード注入（v2、エッジ未完了） |
| `Editor/Manager/OmniDockedInspector.cs` | ダブルクリック時の左右フローティング表示 |
| `Editor/Manager/OmniMaterialScanner.cs` | マテリアルスキャン＋状態判定 |
| `Editor/Manager/OmniShaderScanner.cs` | シェーダースキャン（ShaderEntry, ShaderKind） |
| `Runtime/Sharders/RadialWarp.hlsl` | 対数ワープ純粋数学（HLSL） |
| `Runtime/Sharders/RadialWarpNode.hlsl` | ShaderGraph CFN 用ラッパー |
| `Runtime/Sharders/RadialInject.hlsl` | 手書きシェーダー用注入マクロ |
| `Runtime/Sharders/RadialGlobalLit.shader` | URP Lit フォーク（フォールバック用） |

## 注意点

- **`Object` 型**: `System.Object` と `UnityEngine.Object` が曖昧になるので必ず `UnityEngine.Object` と書く
- **`Editor` 型**: `namespace Omni.Editor.Manager` 内では `UnityEditor.Editor` と完全修飾が必要
- **ShaderGraph JSON**: オブジェクト間は `\n\n`（2改行）区切り。`MultiJsonInternal.Parse` が要求
- **カルチャ**: float → 文字列は `CultureInfo.InvariantCulture` 必須（日本語ロケールで `0,01` になる）
- **`InspectorWindow`**: メインのドッキング Inspector は絶対に触らない（`FindNewWindow` で除外済）
- **シェーダー生成の順序**: 先にシェーダータブでラッパー生成 → 次にマテリアルタブでマテリアル生成
