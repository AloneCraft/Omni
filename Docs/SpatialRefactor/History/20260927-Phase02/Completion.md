# Phase02 完了記録: 投影数値契約の所有移動

> Phase04検収時の訂正（2026-09-27）: 本文の「実culling」は旧 `BuildRadialCullingMatrix` の数値診断/回帰入口を指していました。この行列は現在RuntimeでCameraへ適用されません。実行時の移行先は `UpdateClipPlaneOverride` の投影clip条件付けです。所有移動と試験結果は有効です。以下はPhase02完了時の記録を保持しており、その後 `51a2ec1f` にコミット済みです。最新状態は `../../State.md` を参照してください。

2026-09-27、`D:\Unity\6.6\Omni`、branch `0.1.0`、HEAD `bdedd18d4be17193b111a5be693691a7fc2a2f30`。コミットは行っていない。

## 結果

`RadialProjectionContract` にfar/nearの上限2^20と純粋predicateを移し、`RadialGlobalRenderSystem` はconst aliasと旧APIの薄い委譲を維持した。clip条件付けと実cullingは同じ正本を使う。float演算、順序、失敗時ref保持は不変。新Core/interface/asmdef/serialized field/Shader変更はない。

production差分は2ファイル、28追加/30削除。恒久追加は `Assets/Development/Tests/EditMode/OmniManager/RadialProjectionContractTests.cs` とUnity生成meta。直接の純粋契約からGlobalへの実行依存を除去した。既存の安全上限2^20と数値退化域の混同をコメントで整理した。

## 検証

| 検査 | 移動前 | 移動後 |
| --- | --- | --- |
| NearClipCulling | 8/8 | 8/8 |
| RadialFarClip | 9/9 | 9/9 |
| LogicalProjection回帰 | 29/29 | 29/29 |
| ProjectionContract characterization | 12/12 | 12/12 |
| GPU限定fixture | 1/1 | 1/1 |
| LogicalMathCheck | 2241 checks | 2241 checks |

Unityは各59件すべて成功、失敗/skipなし。charactは128 warmup後4096反復で0 bytes、Logical coreは100回で0 bytes。透視/正投影、自己中心/Observer、2Camera交互処理、復元とfinite fail-openの既存回帰を含む。TryCondition=false後の上位Camera分岐への新規fault injectionは行っていない。

GPUは320x180/Direct3D12、near1/far500、1 Camera/2 planes、既存native Renderer・canonical generated Lit黒金属面＋赤青emission。Standard/Radial × near/farの4frameを保存。near2916画素、far2970画素の全ID内部で実色と有限非背景raw depthを確認。前後のRGBA色、depth入力、bool ID列を含む各1,900,808 bytesの4binは全byte一致、SHA256も一致した。実描画画像を目視でも確認した。

成功基準のXMLは `TestResults/SpatialRefactor/Phase02-20260927/baseline/projection-gpu-lit-emission/results.xml`、移動後は `candidate/projection-gpu/results.xml`。初期失敗試行と混同しない。実行証拠全体は同Runディレクトリ、総括は `verification-summary.json`。

## 最終確認と限界

- 一時GPU fixture/.metaをAssetsから除去し、最終sourceを `VerifiedGpuFixture.cs.txt` に保存。全Manager試験へ日付依存の試験を常設しない。再現時は空の未保存Runner scene（既定Camera/Lightは許容、既存Rendererなし）に所有対象だけを作成する。baseline/candidate stageはfixture冒頭のpathに指定する。
- 除去後の最新Tundra build successを確認。C# error 0、既存コードのobsolete等unique warning32、今回変更3コードファイル由来のwarning0。`candidate/compiler-warnings.txt`参照。
- 基準1242ファイル中、予定production2件だけ変更。残り1240はSHA256一致。tracked Scene/Prefab/Shader/Bake/Package/GUIDの変更なし。
- TerminalSceneのみロード、dirty=false、SceneView姿勢/Logical raw/pivot/size/selection/Radial/BRG/cullingを保持。Domain ReloadでSceneView Entity IDだけ再採番された。EditorはPlay/compile/update状態ではない。
- `.gitignore`のworking差分、`TestResults/testlog.txt`のstaged削除は他者変更として保持した。stage/commit/reset/clean/stashは行っていない。
- 既存Logical128移行checkerの5overflow/3rounded-to-zeroは未修正。全Shader、BRG、Player、APV/SH、性能、ベイク互換の受入は本フェーズの結果へ含めない。

## 試験準備中の観測

EditorSceneManager.NewScene(Additive)はNUnitのuntitled scene制約、SceneManager.CreateSceneはEditMode不可で失敗した。以後はRunner sceneの既存Renderer不在を確認して所有GOだけを作成・破棄する方式で成功。共有製品Sceneを保存していない。

所有移動前の生成Unlit材質ではStandard2面が描画され、Radialではnear対象内部2916中728画素だけが実色/非背景depthとも陽性だった。入力depthには面が存在し、色欠損を観測した。証跡 `baseline/gpu-unlit-attempt` を保持。DepthNormals経路差を疑うが原因未確定であり、今回Shader修正は行っていない。既存Lit black-metal/emissionによる基準が成立した同一fixtureで移動前後を比較した。

次の1フェーズは `../../NextTask.md` に記載した照明位置変換の実利用契約の回帰固定。まだ実行していない。
