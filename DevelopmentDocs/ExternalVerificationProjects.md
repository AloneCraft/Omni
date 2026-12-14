# 外部検証プロジェクトの導入契約

外部テンプレートおよびサンプルは、提供元が定める既定のインポート先を維持する。
Omni独自の `ReferenceScenes` や `Acceptance` フォルダーへ移動しない。生成したShader、Material、診断結果は
`Assets/Radial` に分離し、外部資産の元ファイルとGUIDを変更しない。

現在導入済みのURPテンプレートSceneは `Assets/Scenes/Cockpit`、`Garden`、`Oasis`、`Terminal` にある。
付随する `Assets/SharedAssets`、`Assets/Settings`、`Assets/Tree_Textures`、`Assets/Tutorials`、
`Assets/Tree.prefab` もテンプレート既定位置を維持する。これらは開発時の互換性確認だけに使用し、
Omniの配布パッケージへ含めない。
Template の `Assets/SharedAssets/Scripts/Runtime/QualityInitialization.cs` は OpenGL のとき品質レベル "PC Low" へ切り替えるが、
"PC Low" は 2026-10-01 に削除したので見つからない（Omni は OpenGL を検証しておらず、外部の元ファイルなので変えない）。
Package Managerから導入したURP Samplesは、Unityの既定位置
`Assets/Samples/Universal Render Pipeline/<version>/` に置き、同じく配布対象外とする。

## Scene が前提にする URP 資産

外部のデモには、プロジェクトの品質レベル（Omni の Scene は `PC_High`）とは別の URP 資産を前提にするものがある。
URP Package Samples の Camera は `PackageSamplesURPAsset` の Renderer 一覧（16本）を番号で選び、付属の
`CheckAssignedRenderPipelineAsset` は品質レベルの URP 資産がその資産でないと全 Camera を止める。
品質レベル、`PC_High`、外部の元ファイルは変えず、開発環境だけの切替で対応する。

- 登録表: `Assets/Developer/Editor/ProjectMaintenance/OmniScenePipelineRequirements.asset`。
  「Scene のフォルダー → 前提の URP 資産」の組を持つ。前提の資産は名前や Component から推測せず、この表だけを正本にする。
- 切替（`OmniScenePipelineSwitcher`）: 登録したフォルダーの Scene を読み込んでいる間だけ、今の品質レベルの
  URP 資産を差し替え、読み込まれなくなったら元へ戻す。Scene の `Awake` より前に切り替えるため、Scene を開く直前
  （`sceneOpening`）、Editor 起動時の Scene 復元の前（Unity が残す `Library/LastSceneManagerSetup.txt` から）、
  テスト実行の後に元の Scene を戻す前（テストランナーの `RunFinished`）に判定する。
- 前提が別々の Scene が同時に読み込まれたときは切り替えず、Error を出す。他の処理（Hub の Play 中の
  `OmniVerificationPipelineScope` など）が差し替えている間は触らない。
- 差し替えは保存とビルドに持ち込まない: 差し替え中は `ProjectSettings/QualitySettings.asset` を保存の対象から外し、
  Player ビルドの最初と Editor の終了時に元へ戻す。URP はパイプラインを作るたびに資産の MSAA を品質設定の
  `antiAliasing` へ書き写すので（Samples は 2x）、戻すときは `antiAliasing` も切替前の値へ戻す。
- 新しい外部デモを取り込んだら、そのフォルダーと前提の URP 資産を登録表へ1件足す（コードの変更は要らない）。
  登録していない Scene の Camera が今の URP 資産に無い Renderer 番号を使っていると、警告で知らせる。
- Forward の Renderer: Samples の Renderer はすべて URP Forward で、Forward では Scene BRG が使えず Legacy で描かれ、
  Legacy の Radial は物体ごとの Reflection Probe を選び違える（`OmniUniversalInvariants.md` の BRG の項）。登録の
  `forwardPlusWhileLoaded` を有効にした資産は、Scene を読み込んでいる間だけ Forward の Renderer をメモリ上で Forward+ にし、
  資産のファイルは変えない（保存の対象からも外し、元へ戻すときに Forward へ戻す）。Samples はこれを有効にしている。
- Scene BRG: Samples は標準・対数のどちらでも Scene BRG で描かれる（`CurrentWork.md` の SAMPLES-BRG-001、`Verification.md` の Render Objects の検査）。
  ただし KeepFrame（Particle だけ）と LensFlareShowroom（変換する材質が無い）には BRG で描く物体が無い。
- 変換できない Shader: Samples の `3DText.shader`（固定機能）は、開発環境だけの登録表
  `Assets/Developer/Verification/UrpPackageSamples/OmniRadialShaderSubstitutes.asset` で代わりの URP Shader を指定して
  対数へ切り替える（`RadialGenerator.md` の変換経路）。サンプルの元ファイルは変えない。

## 将来導入する候補

次の候補はこの変更ではインポートしていない。導入時に対応Unity／URP版、依存Package、ライセンス、
再配布可否をその時点の一次資料で確認し、各提供物の既定パスへそのまま導入する。

| プロジェクト | 主な内容 | Omniでの検証対象 | 入手元と確認事項 |
|---|---|---|---|
| Fantasy Kingdom | ファンタジーの街・自然環境。APV、VFX Graph、SpeedTree、GPU Resident Drawer | 植生、間接照明、VFX、カリングを組み合わせた総合描画 | Asset Store。教育・非商用条件を含む最新ライセンスを導入前に確認する |
| Unity URP Terrain | Unity公式のTerrain環境サンプル | 大規模Terrain、近景・遠景、Terrain依存Shader | Asset Store。旧名 `Unity Terrain – URP Demo Scene` との版対応を確認する |
| Boat Attack | 島のボートレース、水面、平面反射、WaterFX、集光模様、独自Render Pass、Shader Graph | 水、反射、追加Camera、独自描画Pass | Unity公式GitHub。使用Unity版に対応するbranchを固定する |
| Factory Training | 工場内の産業デモ、GPU Instancing、Mixed Lighting、独自Shader | 屋内、反復配置、Instancing、Mixed Lighting | Asset Store。Unity 6.3／URP対応版と利用条件を確認する |
| Megacity Metro | URP、DOTS、Netcode for Entitiesを使う都市型対戦サンプル | 都市規模、Entities描画、大量Object | Unity公式GitHub。Entities系Packageの版を現在のOmni環境と照合する |
| Boss Room | Netcode for GameObjectsを使う協力型RPG | Character、戦闘、動的生成を含む実ゲーム描画 | Unity公式GitHub。導入branchのUnity／URP版を固定する |
| Tanks! | Unity 6向けURP戦車ゲーム | 移動、砲撃、Effectを伴う比較 | Asset Store／Unity Learn。旧Built-in版を導入しない |
| Karting Microgame | URP対応のカートレーシングMicrogame | 移動車両、追従Camera、Effect | Asset Store／Unity Learn。導入版のUnity／URP対応を確認する |

## 導入後の検証

導入ごとに、元資産が既定パスにあること、GUID差分が意図したImportだけであること、Omniの生成物が
`Assets/Radial` に限定されることを確認する。標準URP Shaderの対数版は、対数への切替の準備の段が利用者の環境で生成する
（検証の途中で、開発用の一括生成を自動実行して補わない）。検証終了後も外部資産をOmni配布一覧へ追加しない。

これまでにインポート・検証した公式および外部サンプル（全 29 コーパス・251 シーン枠）ごとの再インポート手順、原本修正点、保証範囲、既知の不具合・限界は [SampleProjects/README.md](SampleProjects/README.md) 配下の各プロジェクト文書を参照する。
