# Forward Shader テスト責務

## 目的

Forward Shader 実装では、生成・再生成・HLSL/Pass/Keyword/Variant・Fail Closed のコード契約を高速な EditMode テストで守ります。実際の画面、Pass 間整合、Camera 移動、複数スケール、Execution Path 横断は `Omni_RenderingRegression` へ集約します。テスト件数は目標にせず、同じ不具合を検出する場合は最短で原因を特定できる層を一つ選びます。

統合 Scene は資産・Case・Capture まで実装されていますが、画素 evaluator が未完成なので描画 Case の自動合格は現在 `0/45` です。このため、既存の実描画回帰は代替 Case の成功証拠が揃うまで削除しません。

## 現在の Forward Shader Gate

`run-shader-pipeline-validator-tests` の直近実行は `79/79` 成功です。これは67個のテストメソッドを実行し、型・Pass・shader family の差を12個の追加 NUnit case として展開した結果です。画面・スケール・Camera の総当たりではありません。

| 対象 | NUnit case / method | 分類 | 保持理由 |
| --- | ---: | --- | --- |
| `HlslSidecarMaterializerTests` | 21 / 13 | Keep | Lit/Unlit/Particle/SpeedTree/Terrain/Spatial Mapping の依存閉包、物理 Lighting、Depth、Forward-only 契約 |
| `OmniForwardRenderingPathValidatorTests` | 5 / 3 | Keep | Forward/Forward+ 受理、Deferred/Deferred+ 拒否、Camera MotionVectors resource のコンパイル可能な接続 |
| `OmniRadialNamingContractTests` | 6 / 5 | Keep | 生成タグ、serialized type、migration の冪等性。資産の再生成互換性に必要 |
| `OmniShaderPipelineValidatorTests` | 8 / 7 | Keep | URP/BRP 分類、inline Lit の不完全変換拒否、TMP URP Graph の生成・GUID契約 |
| `OmniTerrainShaderClosureGeneratorTests` | 4 / 4 | Keep | Terrain closure と `UsePass`/参照依存の全閉包、欠落時 Fail Closed |
| `OmniVfxCopyBuilderTests`、`OmniVfxCopyLightingTests` | 28 と 3 | Keep | `RadialVfxShaderPatcherTests` を段階 6 で置き換えた。写しの中身、2 回作っても同じになること、照明の位置、扱えない出力の Fail Closed |
| `ShaderPatcherCorpusTests` | 21 / 21 | Keep | 実 corpus に対する再生成一致、golden、注入回数、schema、include、compile smoke |
| `UpstreamContractTests` | 9 / 9 | Keep | raster/physical space、view direction、現在/前frame、Particle MotionVectors の重要HLSL不変条件 |

Keep は「79件を恒久的な目標値にする」という意味ではありません。shader family が増減すれば NUnit case 数は変わってよく、同じ生成ルールで扱える入力は既存の table-driven test/corpus へ追加します。

## Keep：Forward 側に残す

- Source resolver が package/project の正しい生成元を選び、生成済みファイルを生成元として再入力しないこと。
- Patch schema、命名、manifest、GUID、Material property、RenderQueue、Keyword、Pass が再生成後も維持されること。
- Forward/Forward+ だけを受理し、Deferred/Deferred+/GBuffer と Physical Lighting Data を注入できない Lit 経路を Fail Closed にすること。
- `UniversalForward`、DepthOnly、DepthNormals、ShadowCaster、MotionVectors、Decal Projector、Scene Picking/Selection について、必要な include/entry point/fragment depth が構造上存在すること。
- raster position と physical lighting position、現在と前frame、Camera packet と Object/VFX history を混在させないHLSL契約。
- 変換の冪等性、同名VFX sourceの非上書き、失敗時の旧生成物復元、未変換依存へ戻らない閉包契約。
- 代表 corpus と生成済み資産の stale 検出、Unity Shader compiler error 0 の最低限 smoke。
- 過去に発生した variadic macro、二重注入、相対include、Particle MotionVectorsの架空Pass、Decal projector誤注入を安価に再現するテスト。

## Transfer：Rendering Regression へ移す

次の既存 `LogDepthGpuTests` 12メソッド（30 NUnit case）は実画面・GPU readback の責務なので、対応する統合Caseが同じ不具合を検出した後に移管します。移管完了までは一時 smoke/regression として保持します。

| 既存GPUテスト | 移管先 |
| --- | --- |
| `GpuDepth_FrontThenHiddenLayersAreIndependentOfDrawOrder` | DEP-001、DEP-002 |
| `GpuDepth_CoarseCrossingFacesSwitchFrontAtTheirIntersection` | DEP-001 |
| `GpuDepth_StraddlingEyeWithEncodedExponentMatchesUnencodedPacket` | DEP-005 |
| `GpuDepth_StraddlingEyeAtMoonViewScaleMatchesUnencodedPacket` | DEP-005、SCL-001 |
| `VisibleLitAndPicker_AgreeAtEveryCoveredCrossingPixel` | DEP-001、ED-002/003 |
| `GeneratedLit_AgreesWithPicker` | DEP-001、ED-003 |
| `GeneratedLit_DepthPrimingEqualPreservesEveryCoveredPixel` | BUF-001 |
| `SceneCubeSnapshot_DepthPrimingEqualPreservesCoverage` | BUF-001/002 |
| `SceneCubeSnapshot_DiagnosticVariantsRecordRasterizationStage` | BUF-001、診断buffer |
| `RadialHugeFloor_DepthTortureMatrixSeparatesCoverageFromDepthPasses` | DEP-003/004 Extended |
| `RadialLargeFloor_SubdivisionPreservesCoverageAcrossDepthPasses` | DEP-003 |
| `RadialLargeFloor_RigidAnchorPreservesLowVertexCoverageAcrossDepthPasses` | DEP-004、SCL-003 |

同様に、Shadow滑り、Point/Spot range、Decalの見え方、MotionVectors画像、Alpha/Transparent sorting、Normal/Lighting、Soft Particle、VFX Bounds/Sorting、MonoBehaviour/ECS比較、Forward/Forward+の実描画は Forward Shader の新規単体テストにせず、SHD/DEC/MOT/ALP/LIT/VFX/ECS/CAM Case へ実装します。

## Merge：既存テストへ統合する

- Standard Forward 3種、Particle Forward 3種、Particle Depth 2種、SpeedTree 3種、Spatial Mapping 2種、Renderer mode 4種、TMP Graph 2種、runtime tag 2種は、すでに `[TestCase]` または corpus loop の一つのメソッドへ統合されています。
- 新しい Shader family は原則として `HlslSidecarMaterializerTests` の family table または `ShaderPatcherCorpusTests` の corpus へ加えます。Pass名ごとに同型のテストメソッドを複製しません。
- 再生成一致、診断0件、注入回数、position assertion は同じ corpus を共有します。失敗原因を分離できるため assertion/test名は分けても、入力列挙と生成処理は重複させません。
- Shader Graph は dedicated harness で分類・compile・接続だけを確認し、同じGraphをMesh/Decal/VFX/Terrain/TMPの汎用描画テストへ重複登録しません。

## Drop：新規作成しない

- 全6 scale × 全Pass × 全Effect × Forward/Forward+ × 全Execution Path の直積を Forward Shader suite に作ること。
- LinearRadius/Near/Farの値だけを変えた大量の Shader 単体テスト。
- Lit/SimpleLit/BakedLit/Unlit/Particle/SpeedTree/Terrainごとに同一画像比較を複製すること。
- DepthOnly/DepthNormals/ShadowCaster/MotionVectorsの見え方を文字列検査と個別画像テストの両方で総当たりすること。
- Camera移動、物体移動、巨大三角形、交差面、影の滑り、Decal投影、透明sortingを Forward suite に再実装すること。
- 統合SceneのCase/Preset/Profileで表現できる入力違いだけのgolden画像群。
- private helper名や一時的な生成テキスト配置など、外部契約と不変条件に関係しない実装詳細の固定。

## 移管・削除 Gate

既存GPUテストを削減できるのは、次をすべて満たした後だけです。

1. 対応する固定 Case ID、Fixture、軌道、Preset、実Passが登録されている。
2. 対象物が実際に描画された証拠と、補助buffer/期待値による合否が同じRun IDへ保存される。
3. ForwardとForward+の実Rendererモードが検証され、fallbackでない。
4. 既存テストを意図的に壊したとき、移管先Caseが失敗することを確認する。
5. Editorと必要なPlayer/APIで実行し、`NotRun`/`Unsupported`をPassedへ集約していない。
6. 既存テスト固有のPicking、Depth Priming、Reversed-Z、rigid anchor条件が別のCaseまたは独立テストに残る。

このGateを満たすまでは、Transferは「所有先の予約」であって即時削除ではありません。
