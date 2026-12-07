# Omni Entities Graphics 後続統合

## 位置づけ

`RENDER-EG-001` は Unity 標準 Entities Graphics を Omni の Logical/Radial 描画へ接続する後続作業です。現在採用する `Entity/System -> Omni BRG` は実 ECS 経路ですが、Entities Graphics の描画経路ではありません。

## 必要な接続

- Entity の Logical `Position3`、`Quaternion`、scale を正本にし、巨大な絶対値を `LocalToWorld` の float へ早期変換しません。
- Entities Graphics が使用する有限 Transform と、Shader が使用する camera-relative Logical/Radial data を分離します。
- RenderBounds、chunk/world bounds、CPU/GPU culling が Radial の可視範囲と一致する接続点を特定します。
- Material property と Camera ごとの Radial packet を同じ frame/version で供給します。
- object/camera の現在と前フレームの Logical 状態を MotionVectors へ渡します。

## 再利用する検証資産

Rendering Regression の同一 Case ID、Geometry/VFX Profile、6段階 scale、固定 clock/seed、独立幾何期待値、buffer capture、結果 JSON を再利用します。比較表示では `Execution Path=ECS/DOTS`、`Rendering Path=Entities Graphics` と明記します。

## 受入条件

- Forward と Forward+ の両方で、GameObject/Omni BRG と同じ対応可能 Case を実行します。
- 通常 Camera、複数 Omni Camera、Camera 順序入替えで状態が漏れません。
- Depth、DepthNormals、Shadow、MotionVectors の実在 Pass を検証します。
- Editor Play Mode と Windows Standalone/Direct3D12 で実行し、未対応 Platform は `Not Run` または `Unsupported` として保存します。
- VFX の `ECS -> VisualEffect Bridge` は Hybrid と表示し、Entities Graphics ネイティブ描画へ集約しません。
