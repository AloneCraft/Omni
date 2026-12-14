# Omni 開発ドキュメント

Omni は、広い尺度の空間を Logical 座標で保持し、Unity の有限な表示・編集・GPU 境界へ安全に投影するための Unity プロジェクトです。現在の前提環境は Unity `6000.6.8f1`、URP `17.6.0`、Input System `1.20.1` です。

現行の仕様や手順は、下の表に示す正本を参照してください。手順を置き換えるときは、有効な知見を正本に引き継ぎ、参照先を差し替えて、役割を終えた文書を削除します。保存が必要な経緯は履歴として分離します。実装状況やテストの合否は、必ず現在のコード、設定、結果 XML、Run ID を確認してください。

## Scene の場所

| 用途 | 場所 |
| --- | --- |
| デモ | `Assets/Omni/Demos/EarthToMoon/EarthToMoon.unity`、`SolarSystem/SolarSystem.unity`、`CosmicScale/{CosmicScale,CosmicHierarchy,CosmicEvents}.unity` |
| 導入確認（購入者向け） | 配布した Omni 本体の Samples タブから Quick Start を取り込む。Hub は開発プロジェクトで使う |
| 開発用の確認 Scene（手で開く） | `Assets/Developer/Verification/Integration/Examples/`（3列比較）、`Assets/Developer/Verification/Integration/Fixtures/`（個別の診断・計測） |
| 自動テストの Scene | `Assets/Developer/Tests/Fixtures/`（段階 Scene S00〜S05 は `OmniInteractionStages/Scenes/`） |
| 配布の例 | `Assets/Omni/Samples/QuickStart/` |
| 取り込みテスト（URP 3D Sample） | `Assets/Scenes/{Terminal,Cockpit,Oasis,Garden}/` |
| 実験 | `Assets/Omni/Experimental/Demos/` 内の Dots、VoidDebris、VoidMegastructure の各フォルダ直下 |

フォルダ全体の構成と責務は [Architecture.md](Architecture.md) の「フォルダ構成」を参照してください。

## 用語の使い分け(移行中)

VG の移行(Cell 単位から Nanite 方式へ)の間、次の言葉を使い分けます。

- **VG**: 今の仮想ジオメトリ(Cell 単位)。
- **Nanite**: UE5 の Nanite を指すとき(比較の対象)。
- 移行の対象は「VG」、目指す方式は「Nanite」と書きます(例: 「VG を Nanite にするには Cell の単位を…」)。
- 移行が完了したら、「Nanite」という言葉は使わず、**VG** だけで呼びます(この文書の「移行中」の節は、完了時に削除または「完了」として書き換えます)。
- 「VO」を使う場合も同じルールです(「VO の O に Nanite を入れるまで」は、VO と VO Nanite を使い分け、完全に移行したら VO のみ)。

## 読む順序

| 作業 | 正本 |
| --- | --- |
| 全体構造と責務 | [Architecture.md](Architecture.md) |
| Omni 0.1.0 の現在仕様 | [Plans/0.1.0/README.md](Plans/0.1.0/README.md) |
| Omni 0.2.0 の計画と対象 | [Plans/0.2.0/README.md](Plans/0.2.0/README.md) |
| 仕様の履歴・試行・失敗記録 | [Plans/History/README.md](Plans/History/README.md) |
| 全機能に共通する制約 | [OmniUniversalInvariants.md](OmniUniversalInvariants.md) |
| テスト、受入、証拠の扱い | [Verification.md](Verification.md) |
| 検証済み公式・外部サンプルの再インポート手順・保証範囲・限界（29 コーパス） | [SampleProjects/README.md](SampleProjects/README.md) |
| 手続き生成の基盤 PcgWfc(PCG と WFC。実験段階) | [Assets/Omni/Experimental/Core/PcgWfc/README.md](../Assets/Omni/Experimental/Core/PcgWfc/README.md)、設計は [refactoring-designs/20261121-1630-pcgwfc.md](refactoring-designs/20261121-1630-pcgwfc.md) |
| 描画統合回帰のScene・Case・ECS/VFX境界 | [RenderingRegression.md](RenderingRegression.md) |
| Forward Shaderテストと統合描画テストの責務 | [Plans/0.1.0/ForwardShaderTestOwnership.md](Plans/0.1.0/ForwardShaderTestOwnership.md) |
| Shader の変換保証と保証表の更新 | [RadialGenerator.md の変換保証](RadialGenerator.md#変換保証)、[Verification.md の通常の Gate](Verification.md#通常のgate) |
| 開発環境での DOTS の対数への切替（設計・未実装） | [Plans/0.2.0/DotsRadialDevelopmentSwitch.md](Plans/0.2.0/DotsRadialDevelopmentSwitch.md) |
| VG の地形をクラスタ単位へ移行する設計（承認済み。E2 実装、geomorph 検証中） | [Plans/0.1.0/VirtualGeometryNaniteMigration.md](Plans/0.1.0/VirtualGeometryNaniteMigration.md) |
| 現在の未解決事項 | [CurrentWork.md](CurrentWork.md) |
| 利用者向けドキュメント(製品紹介から技術仕様、API リファレンスまで)の書き方と道具 | [Documentation/README.md](../Documentation/README.md) |
| どの内容を、どこへ、どう公開しているか(`alonecraft.com`、GitHub Pages、Cloudflare) | [PublishedSites.md](PublishedSites.md) |
| 利用者向けドキュメントの設計、作成の計画、検証の記録 | [Plans/0.1.0/UserDocumentation.md](Plans/0.1.0/UserDocumentation.md) |
| 文書を書いていて見つけた製品の問題と修正案 | [Plans/0.1.0/UserDocumentationFindings.md](Plans/0.1.0/UserDocumentationFindings.md) |
| Git の作業とコミットの判断（副作用と意図した変更の切り分け） | [GitWorkflow.md](GitWorkflow.md) |
| Logical Near と精度 | [LogicalNearClip仕様.md](LogicalNearClip仕様.md) |
| Scene View の操作 | [SceneViewNavigation.md](SceneViewNavigation.md) |
| Radial Shader 生成 | [RadialGenerator.md](RadialGenerator.md) |
| Shader variant の設計原則と検査 | [ShaderVariantPolicy.md](ShaderVariantPolicy.md) |
| Standard/Radial 比較表示 | [RadialComparisonDisplay.md](RadialComparisonDisplay.md) |
| Radial 観察カメラ（Game/Player で変形後の世界を俯瞰） | [RadialObserverCamera.md](RadialObserverCamera.md) |
| 描画キャッシュと BRG の所有権 | [Plans/0.1.0/OmniRenderCacheCoherencyArchitecture.md](Plans/0.1.0/OmniRenderCacheCoherencyArchitecture.md) |
| Earth to Moon デモの仕様と検証 | [Plans/0.1.0/EarthToMoonQualityGate.md](Plans/0.1.0/EarthToMoonQualityGate.md) |
| Earth to Moon デモの設計 | [Plans/0.1.0/EarthToMoonDesign.md](Plans/0.1.0/EarthToMoonDesign.md) |
| Solar System デモ | [Plans/0.1.0/SolarSystemDesign.md](Plans/0.1.0/SolarSystemDesign.md) |
| 土星の輪のVG・2D粒・透過テクスチャと連続反射 | [Plans/0.1.0/SaturnRingDistanceRendering.md](Plans/0.1.0/SaturnRingDistanceRendering.md) |
| 火星の砂塵VFX・Logical巨大化比較 | [SolarMarsDust.md](SolarMarsDust.md) |
| Cosmic Scale デモ（陽子から観測可能な宇宙まで） | [Plans/0.1.0/CosmicScaleDesign.md](Plans/0.1.0/CosmicScaleDesign.md) |
| Cosmic Hierarchy（同じデモの2つ目の Scene、入れ子の階層） | [Plans/0.1.0/CosmicHierarchyDesign.md](Plans/0.1.0/CosmicHierarchyDesign.md) |
| Asteria デモ（人工惑星、移民船の到着から地上まで。M0 の段階） | [Plans/0.1.0/AsteriaDesign.md](Plans/0.1.0/AsteriaDesign.md) |
| 描画旧資産の移行・削除Gate | [Plans/0.1.0/RenderingRegressionMigration.md](Plans/0.1.0/RenderingRegressionMigration.md) |
| 論理数値の式入力 | [論理数値の式入力と共通Math.md](%E8%AB%96%E7%90%86%E6%95%B0%E5%80%A4%E3%81%AE%E5%BC%8F%E5%85%A5%E5%8A%9B%E3%81%A8%E5%85%B1%E9%80%9AMath.md) |
| 月の基礎データ（LOLA・LROC・SLDEM の出典と配置） | [ExternalData/Moon/base-data.manifest.json](../ExternalData/Moon/base-data.manifest.json) |

Scene View の利用者向け Overlay 操作は [Assets/Omni/Core/Documentation/SceneViewRadialOverlay.md](../Assets/Omni/Core/Documentation/SceneViewRadialOverlay.md)、深度・巨大三角形・段階 Scene の fixture は [Assets/Developer/Verification/Core/README.md](../Assets/Developer/Verification/Core/README.md) を参照してください。

配布 Core の受入入口と必要なハーネスは Git で管理します。新しいチェックアウトでの開始方法は [CoreAcceptance.md](CoreAcceptance.md) を参照してください。それ以外の `Tools/` はローカル専用です。

## 情報の優先順位

要求、不変条件、現在のコードと設定、現在のテスト実行結果の順に照合します。古い文書、コミット、コメント、ログは現在の仕様や検証結果の根拠にしません。仕様が不明なときは推測で補わず、影響する契約と確認先を `CurrentWork.md` に限定して記録します。
