# 開発環境でのDOTSの対数への切替（設計）

状態: 実装済み（2026-10-07）。一般のSubSceneの見え方の観測（検証の「一般のSubScene」）とPlayer Buildの実機確認は未実施。

## 目的

Omni 0.1の製品は、DOTS／Entities Graphicsの描画を対数（Radial）レンダリングの対象にしない。対数への切替とPlayer Buildを理由を示して止める（`OmniDotsRadialGuard`）。ver0.2での対応へ向けて、`Assets/Omni/Development`を持つ開発環境でだけ、DOTSのコンテンツも非DOTSと同じ操作で対数へ切り替えられるようにする。配布するパッケージの利用者の挙動は変えない。

## 事実（2026-10-07に確認）

- 切替（`RadialRenderingSwitch`）は、ロード済みSceneの範囲とプロジェクト全体の範囲の両方で、Material・Cameraへ触れる前に`OmniDotsRadialGuard.TryValidateLoadedScenesForRadial`で止める。Player Buildは`OmniDotsRadialBuildGuard`（`IPreprocessBuildWithReport`）が、RadialCameraとSubSceneを併せ持つビルド対象Sceneで止める。
- DOTSのコンテンツの検出は、Entitiesパッケージがある環境で`OmniEntitiesDotsContentDetector`が登録する（SubSceneの数、`MaterialMeshInfo`を持つEntityの数）。製品のEditor assemblyはEntitiesに依存しない。
- 製品の切替（`OmniMaterialShaderSwitchService`）はMaterialを複製しない。永続Material自身のShaderを切り替え、元のShaderを台帳に記録して戻す。対象が1件でも不正なら、書き込む前に止める。
- Managerの走査（`OmniMaterialScanner.BuildUsageMap`）が集めるのは、ロード済みSceneのRenderer、Terrain、Decal Projectorが参照するMaterialだけ。次のものは見えない。
  - 閉じたSubSceneの中身。ベイク元のSceneが読み込まれていないため。
  - 実行時にコードで作るEntityのMaterial。DOTSサンプルではカタログ資産が持つ。
- Entityが対数の位置に描かれるには、Entityごとの対数の位置情報（`_RadialGlobal_RadialTransform*`のDOTS metadata）が要る。今これを書くのはDOTSサンプル自身のシステムだけで、一般のSubSceneのEntityは持たない。
- 配布パッケージ（`OmniDistributionPackageBuilder`）は`Assets/Omni/Development/`を含めない。

## 確定した判断（ユーザー、2026-10-07）

1. **許可の判定:** `Assets/Omni/Development`のEditorコードが、起動時に「DOTSの切替を許可」を製品へ登録する。Developmentは配布しないので、利用者の環境では自動的に今の拒否のまま。設定の操作は要らない。
2. **SubScene:** SubSceneの中の内容も対象にする。対数の位置情報を持たないEntityは警告で示す。実際の見え方は実装時に観測して記録する。
3. **Player Build:** 開発環境では止めずに通す。未対応の内容は、ビルドログへ警告として出す。利用者の環境では今どおり止める。
4. **DOTSサンプル専用の「Radialに変換」:** 廃止し、Omni Managerに一本化する。Scene Viewの案内は、製品のもの（Omni Managerの場所を示す）に統一する。

## 挙動

### 開発環境（許可が登録されている）

- Omni Managerの「対数レンダリング」は、DOTSのコンテンツがあっても非DOTSと同じく切り替える。拒否の代わりに、DOTSの警告を出す（後述）。
- 「標準レンダリング」で、台帳から元のShaderへ戻す。
- 切替の対象のMaterialは、次の3つの和。どれも、その場でShaderを切り替える（複製しない）。
  1. 既存の走査（ロード済みSceneのRenderer、Terrain、Decal Projector）。編集のために開いたSubSceneの中身は、ここに含まれる。
  2. ロード済みSceneにある、閉じたSubScene。ベイク元のScene資産が依存するMaterialを集める（`AssetDatabase.GetDependencies`）。
  3. 登録された所有者。実行時にコードでEntityを作る所有者が、使うMaterialを製品へ報告する。DOTSサンプルのカタログがこれに当たる。
- 切り替えた後は、Editor WorldのEntities Graphicsの展示を作り直す。所有者には作り直しの通知を送り、SubSceneは再読み込みする。
  - サンプルでは、Shaderを差し替えただけでは新しいShaderで描かれず、作り直しが要った（`RestartLoadedOwners`）。一般のSubSceneで同じ処置が要るかは、実装時に観測する。
- 状態の表示（`状態: 標準 n / 対数 n / …`）は、上の3つの和で数える。ラジオボタンも、記録した値ではなく、この走査の結果を表示する。
- Scene Viewの案内（`OmniRadialSwitchGuidance`）は、DOTSのコンテンツがあっても、Omni Managerの「対数レンダリング」を示す。Rendererを持たないDOTSの所有者・SubSceneのMaterialも、標準のままなら案内の対象に数える。

### DOTSの警告

Managerの切替欄に警告のHelpBoxを出す（「現在: 対数」の表示は変えない）。内容は次のとおり。

- 開発用の切替であること。製品の0.1では未対応。
- 対数の位置情報を持たない描画Entityの数。描画Entityの総数から、登録された所有者が「位置情報を書いている」と報告した数を引く。
- 公開APIの制約で未対応の機能。非線形カリング、物体ごとのMotion Vector、巨大座標での光源カリングと影。

### Player Build

- 開発環境では、RadialCameraとSubSceneを併せ持つビルドを止めない。ビルドログに、同じ内容の警告を出す。
- 製品のデモ（EarthToMoonなど）はSubSceneを含まないので、影響を受けない。

### 利用者の環境（許可が登録されていない）

今と同じ。切替とPlayer Buildを理由を示して止める。案内もOmni Managerを示さない。

## 構成

- 製品（`Assets/Omni/Core/Editor/Build/OmniDotsRadialGuard.cs`）に、次を足した。
  - `RegisterDevelopmentAllowance()`: 解除用のハンドルを返す。`DevelopmentAllowed`で問い合わせる。許可がある間、検証は拒否の代わりに通し、`DescribeDevelopmentWarnings()`が警告を返す。`SuspendDevelopmentAllowanceForTests()`は、テストで利用者の環境（許可なし）を再現する。
  - `IMaterialOwner`と`RegisterMaterialOwner(...)`: Materialの列挙、位置情報を書くEntityの数、切替後の作り直し。Entitiesに依存しない。`NotifyMaterialsSwitched()`を、Managerの切替（`RadialRenderingSwitch.TrySwitch`、`TrySwitchProjectMaterials`）が成功した後に呼ぶ。
- Converterに、外部Material供給元の登録簿（`OmniExternalMaterialSources`）を足した。切替の収集（`OmniMaterialShaderSwitchService.CollectLoadedSceneMaterials`）とManagerの走査（`OmniMaterialScanner.BuildUsageMap`）が使う。所有者のMaterialは、許可がある間だけ供給される。
- SubSceneのMaterialの収集は、Entitiesに依存するので、`Assets/Omni/Core/Editor/Entities`の検出器（`OmniEntitiesDotsContentDetector`）が供給元として登録する（Scene資産の依存から集める。許可がある間だけ）。`Omni.Editor.Entities`のasmdefへ`Omni.Converter`の参照を足した。
- 許可の登録は、`Assets/Omni/Development/Tools/Editor/ProjectMaintenance`（`Omni.ProjectMaintenance`、配布しない）の`OmniDevelopmentDotsAllowance`に置いた。`Assets/Omni/Development/Verification`は配布するassemblyに入るので置かない。
- DOTSサンプル:
  - カタログを所有者として登録した（`DotsRadialSampleState`）。17 Materialを列挙し、位置情報を書くEntityの数（`DotsRadialUseTransform`を持つEntity）を報告する。
  - 専用の変換（`DotsRadialSampleConversion`）と、その案内とメニューを削除した。自動化は既存の`switch-rendering-radial`／`switch-rendering-standard`（Managerと同じ処理）を使う。
  - GPU撮影の前提（Radialであること）は、カタログの状態で判定する（今のまま）。
  - 保存する状態は標準のまま。テストも標準を検査する（今のまま）。

## 検証

- 利用者の環境の再現: 許可の登録を外した状態で、今のガードのテスト（`OmniDotsRadialGuardTests`）が拒否のまま通ること。
- 開発環境:
  - DOTSサンプルの2つのSceneで、Managerの「対数レンダリング」→「標準レンダリング」の往復が、実際のマウス操作で通ること。
  - 17 MaterialのShaderが台帳どおりに戻ること。
  - GPU撮影が合格すること。
- 一般のSubScene: 最小のSubScene（近くの物と、10 km先の物）で、切替後の見え方を撮影して記録する。位置情報が無い時の挙動の観測。
- Player Build: SubSceneを含むSceneのビルドが、開発環境では警告で通り、許可を外すと止まること。

## 未解決

- 一般のSubSceneのEntityに対数の位置情報を書くシステム（製品の`RadialGlobalRenderSystem`のDOTS版）は、この設計の範囲外。ver0.2の本体。
- 既知のRENDER-SRPB-001（同じRadial Shaderの非DOTS版を使うと、Entities Graphicsがマゼンタになる）は、この切替で頻度が上がる見込み。GameObject版とDOTS版が同じMaterialを使うため。
