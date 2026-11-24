# Core とデモの資産配置

診断用シェーダーは `Core/RadialDiagnostics` にまとめる。Scene View のグリッド用シェーダーは利用元と同じ `Core/Editor/Viewport` に置く。シェーダー名と GUID は維持し、Core の配布検査と変換対象外判定を新しいパスに合わせる。

天体カタログを `Demos/Shared/CelestialCatalog.asset` に置き、SolarSystem と EarthToMoon のシーンで同じ資産を参照する。シーン生成と Editor の単体テストは既定の共有資産を GUID で解決する。Core は天体カタログ型と検証済み Snapshot の取得処理を提供する。旧 Resources 読み込み API は、利用者が対応する資産を持つプロジェクト向けに残す。

デモを一つ外すときは、そのデモ固有のフォルダを削除し、残るデモが参照する Shared 資産を保つ。両デモを含む既存プロジェクトを更新する場合は、Core と同じ版のデモを取り込む。
