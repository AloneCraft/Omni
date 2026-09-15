# Planet Surface 実装資料

## 正本と配置

Planet Surface の地形・画像の入力データ、変換設定、品質 Profile、実行導線はこのディレクトリと対応する Runtime／Editor 実装を正本とする。Earth to Moon では、この資料の設定を使って地表を表示する。[Earth to Moon デモ](../../Docs/Plans/EarthToMoonQualityGate.md) を参照する。

## 描画と LOD

- 表面パッチはカメラ条件、品質 Profile、利用可能な地形・画像データから選択する。
- LOD の切替は描画負荷を抑えるための派生状態であり、天体の Logical 座標や基礎データを変更しない。
- パッチが有効になるまでの fallback と、解放後に Native 表示へ戻す条件は、patch registry の所有権に従う。

## 基礎データと品質

- 地形、画像、メタデータは各データセットの出典・ライセンス・取得条件を保持したまま参照する。出典資料を実装仕様へ複製しない。
- 品質 Profile は、必要な LOD、テクスチャ、メッシュ品質を明示する。Profile 外の品質を暗黙に要求しない。

## 実行と確認

データの生成・検証はこのディレクトリの既存スクリプトと、対応する Editor／Runtime テストを使う。実行前に必要な入力データと出力先を確認し、生成物だけを直接編集しない。共通の証拠規則は [Docs/Verification.md](../../Docs/Verification.md) を参照する。

## 接写境界

接写時の精度、深度、material、LOD の保証は、それぞれの描画経路と品質 Profile の対応範囲に限る。未対応の経路を補間的な見た目だけで対応済みとみなさない。
