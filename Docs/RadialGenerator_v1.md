# Radial Generator v1 — 仕様

## 概要

`Assets/Omni/Converter/` に配置された Editor ツール群により、既存シーンのマテリアルとシェーダーを Radial（対数ワープ）対応に一括変換する。

## ディレクトリ構成

```
Assets/Omni/
├── Converter/                              # 変換ツール (Editor 専用)
│   ├── Omni.Converter.asmdef               # Radial.Runtime 参照
│   ├── RadialMaterialConverter.cs          # 調査・複製・シェーダー生成
│   └── RadialMaterialApplier.cs            # シーン全 Renderer/Terrain のマテリアル差し替え
├── Generated/                              # 生成アセット出力
│   └── {SceneName}/                        # シーン名サブフォルダ
│       ├── *_Radial.mat                    # 複製マテリアル（サフィックス _Radial）
│       └── *_Radial.shadergraph            # 複製 ShaderGraph（サフィックス _Radial）
├── User/                                   # 手動編集用アセット
├── Runtime/Sharders/
│   └── RadialGlobalLit.shader              # URP Lit フォーク Radial シェーダー
```

## 命名規則

- **サフィックス `_Radial`**: 元アセット名の末尾に付与。例: `Hologram.mat` → `Hologram_Radial.mat`
- 理由: マテリアル選択ドロップダウンで元アセットと隣接し、ユーザーが発見しやすい。

## 機能一覧

### 1. RadialMaterialConverter — 調査・複製・シェーダー生成

| 機能 | 自動化 | 説明 |
|------|--------|------|
| マテリアル列挙 | ✅ 完全自動 | `AssetDatabase.FindAssets("t:Material")` で指定フォルダ配下を列挙 |
| シェーダー情報収集 | ✅ 完全自動 | `Material.shader` からシェーダー名・プロパティ一覧を取得 |
| マテリアル複製 | ✅ 完全自動 | `AssetDatabase.CopyAsset()` で複製、`_Radial` サフィックス付与 |
| ShaderGraph 複製 | ✅ 完全自動 | `.shadergraph` を複製、`_Radial` サフィックス付与 |
| `_RadialGlobal_*` プロパティ注入 (ShaderGraph) | ✅ 完全自動 | JSON 操作でプロパティブロックに追加。ワープ呼出（RadialWarpノード）は未注入（v2 で対応） |
| 手書きシェーダー（.shader）複製 | ✅ 完全自動 | テキスト操作で `#include "RadialInject.hlsl"` 追加 |
| マテリアルのシェーダー差し替え | ✅ 完全自動（手書きフォーク使用時） | 複製先マテリアルのシェーダーを Radial フォーク版に設定 |

### 2. RadialMaterialApplier — シーン適用

| 機能 | 自動化 | 説明 |
|------|--------|------|
| Renderer 走査 | ✅ 完全自動 | `FindObjectsByType<Renderer>()` |
| Terrain 走査 | ✅ 完全自動 | `FindObjectsByType<Terrain>()` |
| マテリアル差し替え | ✅ 完全自動 | `Renderer.sharedMaterials` / `Terrain.materialTemplate` を `_Radial` 版に置換 |
| 対象外マテリアル警告 | ✅ 完全自動 | `_Radial` 版が存在しないマテリアルはログ出力 |

### 3. システムアセット (Packages/) の扱い

- `AssetDatabase.IsOpenForEdit()` で書き込み可否を判定
- 書き込めない場合は `Assets/Omni/Generated/{SceneName}/` にフォールバック出力
- 警告ログでユーザーに通知

### 4. RadialGlobalLit.shader

- URP Lit の手書きフォーク
- `#include "RadialInject.hlsl"` 注入済み
- SubShader タグ `"ScaleSpaceRadial"="True"` 付与
- `_RadialGlobal_*` プロパティ公開済み
- 全パス（Forward/DepthOnly/DepthNormals/ShadowCaster/MotionVectors）対応

## 制限事項 (v1)

- **ShaderGraph の頂点ワープ未注入**: `_RadialGlobal_*` プロパティの注入のみ行う。`RadialWarp()` 呼出のカスタムファンクションノード追加は手動で行う必要がある。
- **URP 標準シーダー使用マテリアルは手書きフォーク（RadialGlobalLit.shader）へ差し替え**。ShaderGraph と手書きの両方が混在する場合、シェーダーの一致判定が必要。
- **Terrain 収集はハードコード**: `RadialGlobalRenderSystem.RefreshTargets()` 内で `Terrain[]` を別途列挙。新たな描画対象型への追従は v2 で対応。