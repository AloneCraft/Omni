# 外部検証プロジェクトの導入契約

外部テンプレートおよびサンプルは、提供元が定める既定のインポート先を維持する。
Omni独自の `ReferenceScenes` や `Acceptance` フォルダーへ移動しない。生成したShader、Material、診断結果は
`Assets/OmniUserData` に分離し、外部資産の元ファイルとGUIDを変更しない。

現在導入済みのURPテンプレートSceneは `Assets/Scenes/Cockpit`、`Garden`、`Oasis`、`Terminal` にある。
付随する `Assets/SharedAssets`、`Assets/Settings`、`Assets/Tree_Textures`、`Assets/Tutorials`、
`Assets/Tree.prefab` もテンプレート既定位置を維持する。これらは開発時の互換性確認だけに使用し、
Omniの配布パッケージへ含めない。
Package Managerから導入したURP Samplesは、Unityの既定位置
`Assets/Samples/Universal Render Pipeline/<version>/` に置き、同じく配布対象外とする。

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
`Assets/OmniUserData` に限定されることを確認する。標準URP Shaderは同梱カタログで解決し、不足を
開発用生成器の自動実行で補わない。検証終了後も外部資産をOmni配布一覧へ追加しない。
