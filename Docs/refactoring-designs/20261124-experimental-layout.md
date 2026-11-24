# Experimental の配置と製品化先

## 背景と現状

Omni のデモは VirtualGeometry などの実験機能を使う。実験機能を公開し、デモを通じて Radial の利用例を提供する。

## 合意した配置

`Experimental/Core` に Exploration、Nature、PcgWfc の生成基盤、VirtualGeometry、VirtualObject を置く。`Experimental/Demos` には `Dots`、`VoidMegastructure`、`VoidDebris` を置き、各入口シーンをデモ直下に置く。VoidDebris は VoidMegastructure のコンポーネントとマテリアルを利用する。両デモの導入時にこの依存を解決する。PcgWfc と Dots の開発用テストは `Experimental/Development/Tests` に置き、配布物から除外する。製品化時は `Experimental/` を除いた相対パスへ統合する。統合先に同名の資産がある場合は、内容と GUID を確認してから統合する。

Core は全体を Package Manager から配布する。デモは UPM パッケージまたは Package Manager の Samples として提供する。Development は開発者専用とする。公開するデモには、導入時に解決できる形で実験機能の依存を用意する。実験機能は製品化まで API や挙動が変わる場合がある。

## 移行と検証

資産と `.meta` を同時に移し、固定パス、相対 include、現行の案内を更新する。PcgWfc の生成基盤は Omni の描画に依存せず取り出せる構成を維持する。移動前後の GUID、Unity のコンパイル、関連するテストと生成経路を確認する。

今回の変更は配置と参照パスを対象とする。UPM と Samples の配布経路への移行は、デモごとの収録範囲、依存パッケージ、利用者の新規プロジェクトでの導入を確認する配布作業で扱う。

現行の書き出し元は Core と Demos。新設した `Experimental/Development/Tests` は両方の収録範囲の外にある。Experimental の配布を追加する際は `Experimental/Core` と対象の `Experimental/Demos` を収録元とする。

## Assets/Omni の棚卸し

| 領域 | 配置の基準と結果 |
| --- | --- |
| Core | ランタイム、変換器、Editor 機能、Resources、文書、Unity／URP 対応資産を収める。Verification の Hub と機能確認シーンも製品を導入した利用者向けのため Core に置く。 |
| Demos | CosmicScale、Earth2、EarthToMoon、Moon、SolarSystem の入口シーン 7 件は各デモ直下。Shared は複数デモが使う機能と資産を収める。Materials/Black.mat は GUID とファイル名の参照を確認できなかったため現位置で保全する。 |
| Development | 実装・配布用のツール、テスト、開発用検証シーン、試作、計測、デモ制作用素材を収める。Distribution は書き出し用の入力を保持する。 |
| Experimental/Core | 探索、手続き生成、描画・ストリーミングの再利用可能な実装を収める。樹木の編集とベイクに使う Editor ツールは機能と同居する。 |
| Experimental/Demos | シーンと実行用資産はデモ単位に整理する。Dots の生成済みカタログ、UI、メッシュ、マテリアル、Renderer Asset も対応するデモに置く。 |
| Experimental/Development | PcgWfc と Dots の自動テストを移す。PcgWfc.Tests は VoidDebris のアセンブリも参照する。 |
