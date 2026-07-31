# Radial Generator v2 — 将来改善案

## 1. Terrain 収集のストラテジパターン化

### 問題
`RadialGlobalRenderSystem.RefreshTargets()` は `Terrain` を `Renderer` と別にハードコードで収集している。URP が新しい描画対象型（例: `ProceduralRenderer`）を追加した場合、Omni 側のコード改修が必須になる。

### 改善案

```csharp
// 収集ストラテジのインターフェース
public interface IRadialTargetCollector
{
    // このコレクターが収集可能な型かどうか
    bool CanCollect(System.Type type);
    // Renderer として扱える対象をリストへ追加
    void CollectRenderers(List<Renderer> renderers);
    // MaterialPropertyBlock API 経由で設定を配布
    void ApplyWarpParameters(IReadOnlyList<object> targets, MaterialPropertyBlock block,
        in WarpParameters parameters);
}

// 登録 API
RadialGlobalRenderSystem.RegisterCollector(new TerrainRadialCollector());
// 将来の拡張
RadialGlobalRenderSystem.RegisterCollector(new ProceduralRadialCollector());
```

### 期待効果
- Unity のアップデートで新描画対象が追加された場合、Omni の `Editor/` や `Runtime/` コアを改修せずに収集プラグインを追加できる
- `Terrain.SetSplatMaterialPropertyBlock()` のような型固有の MPB API もストラテジ内にカプセル化される

## 2. ShaderGraph ノードグラフへの自動注入

### 問題 (v1)
ShaderGraph の `.shadergraph` ファイルに `_RadialGlobal_*` プロパティを注入することは JSON 操作で可能だが、頂点シェーダーへの `RadialWarp()` カスタムファンクションノードの挿入は ShaderGraph 内部のノードグラフ構造に依存し、Unity バージョン間で破壊的変更のリスクがある。

### 改善案
- ShaderGraph の内部 API (`UnityEditor.ShaderGraph` 名前空間) を利用し、Custom Function Node をプログラムで挿入
- `VertexDescription` ブロックに `RadialWarp` ノードを追加し、Position 出力を接続
- Unity バージョンごとの互換性を検出するアダプタ層を用意

### 期待効果
- 全 ShaderGraph の完全自動 Radial 化
- ユーザーの手動作業ゼロ

## 3. URP 標準シェーダーへの追従機構

### 問題
URP が `_RadialGlobal_*` プロパティを標準サポートすることは考えにくいが、URP のアップデートでシェーダー構造が変わった場合、手書きフォーク (`RadialGlobalLit.shader`) のメンテナンスが必要になる。

### 改善案
- URP の `Lit.shader` のバージョン番号またはハッシュを記録し、更新を検知
- 自動マージスクリプト: 本家の更新をフォークへ適用する diff ベースのマージツール
- または `RadialInject.hlsl` の `#include` のみを注入する最小限のパッチ方式を継続し、本家シェーダーの変更に強い構造を維持

### 期待効果
- URP アップデート時の移行コスト低減
- 製品としての継続的な互換性維持

## 4. コリジョンのワープ追従 (v1 では対象外)

### 背景
`RadialTransformSyncSystem` 相当の仕組みで、対数ワープによる座標変形に合わせてコリジョン形状も変形させる処理。v1 では移植対象外。

### 改善案
- `MeshCollider` の `sharedMesh` を CPU 側でワープ変形
- `BoxCollider` / `SphereCollider` 等の primitive はスケール調整のみ
- パフォーマンスを考慮し、linearRadius 内（1:1 域）では変形をスキップ

## 5. マテリアル変換の Undo 対応

### 改善案
- `Undo.RecordObject()` を用いてシーンのマテリアル差し替え操作を Undo 可能に
- 生成アセットのロールバックも AssetDatabase のバージョン管理と連携