# 命名規則 (Naming Conventions)

## 基本ルール

### 1. "Scale" → "Logical"
- Unity で多用される "Scale" という単語は曖昧さを避けるため使用しない。
- 高精度固定小数点の概念は **"Logical"** と呼称する。
- 例: `ScalePosition` → `LogicalPosition`, `ScaleRotation` → `LogicalRotation`

### 2. "ScaleSpace" → "Omni"
- 旧プロジェクト名 "ScaleSpace" は、本プロジェクトでは **"Omni"** に統一する。
- 名前空間、アセンブリ名、ファイル名、クラス名等すべてにおいて置き換える。