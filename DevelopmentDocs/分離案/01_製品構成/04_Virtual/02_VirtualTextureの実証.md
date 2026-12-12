---
spec_id: OMNI-SEP-142
parent_id: OMNI-SEP-14
content_status: 提案
implementation_status: 未着手
verification_status: 未実施
---

# VirtualTexture を新製品候補として評価する

[Omni 分離案](../../README.md)　／　上位　[Omni / Virtual の製品群とセット販売案](概要.md)

**調査範囲**　現行 Core Runtime、Experimental/Core、DevelopmentDocs で Virtual Texture の独立した実装は確認できなかった。[ImageTiles](../../../../Assets/Omni/Experimental/Core/VirtualGeometry/Streaming/Common/Formats/ImageTiles.cs) に BC1 の符号化・復号など、[CellTiles](../../../../Assets/Omni/Experimental/Core/VirtualGeometry/Streaming/CellTiles.cs) にセルとタイルを扱う既存処理がある。これを再利用候補とし、常駐と描画の仕組みは新規に検証する。

## 最小の試作案

1. Editor で検証用の大きな色画像を mip とタイルへ分ける。境界の余白、色空間、圧縮形式、画像 ID、改訂番号を記録し、必ず表示できる粗い画像を同梱する。
2. 標準 Unity Mesh と UV を入力とし、画面に必要なタイルのキーを求める。要求をまとめて読み込み、予算内の物理アトラスに配置し、書込み完了後にページ表を公開する。利用中の領域は上書きしない。
3. 欠落中は上位 mip を表示し、破損・取消し・再読込・予算超過を区別する。隣接タイル、mip 境界、移動時の鮮明化、色の差、VRAM、転送量、フレーム時間を通常 Texture と同条件で比較する。
4. 最初は独自の対応 URP Material 一つと標準 Mesh で実証する。VG を使う場合だけ GVT が UV と需要を渡す。P1 の変換器や他の Virtual 製品を必須としない。

**商品化の条件**　通常のテクスチャで扱う場合に比べ、対象の画像品質と予算で常駐量または転送量の利点を実測する。表示の安定性、ビルド、データ更新、非対応形式の扱いが確認できるまで Virtual セットの必須商品に含めない。
