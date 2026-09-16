# Omni 描画統合回帰

## 対象と不変条件

統合回帰の入口は `Assets/OmniVerification/Scenes/Omni_RenderingRegression.unity` です。D01 の scene asset を `AssetDatabase.MoveAsset` で改名したため、GUID `9c6e71f900efcce4caab014b5f5cee0a` は維持されています。

- 対象 Renderer は Forward / Forward+ です。Deferred、Deferred+、GBuffer は `Unsupported` として拒否し、Forward fallback を合格にしません。
- 基準解像度は 1280x720、固定刻みは 1/60 秒、既定 MSAA は 1、Jitter は無効です。
- Case、Preset、Mask、時計、結果状態は `Assets/OmniVerification/Runtime/RenderingRegressionContracts.cs` を正本とします。
- 結果状態は `Passed / Failed / Unsupported / NotApplicable / NotRun / ExpectedDiagnosticMismatch` を区別します。`Unsupported` と `NotRun` を成功件数へ含めません。
- Renderer A/B は Case ごとに Forward→Forward+ を隣接実行し、2枚目では時計、VFX generation、particle slotを再初期化しません。診断 A/B は同じ採点時刻で A を全機能有効、B を選択機能だけ無効にします。診断は動的 global bitmask であり、Shader variant を組合せ数だけ生成しません。
- 診断 global は controller 無効化時に元の値へ復元します。
- 動的 Mask の実効対応は現時点で Geometry、Depth write、Decal projector、Object MotionVectors、VFX MotionVectors です。定数だけ存在して HLSL 分岐が未接続の Normals、Lighting、Shadow、Decal receiver、VFX Output 個別ビットは要求値に残しても実効値から除外し、対応済みと表示しません。
- Shader生成・HLSL構造契約と実描画回帰の所有境界は [Forward Shader テスト責務](Plans/ForwardShaderTestOwnership.md) を正本とします。既存GPUテストは対応Caseの実合格まで削除しません。

## Scene

| Scene | 用途 |
| --- | --- |
| `Omni_RenderingRegression` | D01 の巨大三角形・交差条件、共通 Fixture、Light/Decal、実 VFX、ECS→Omni BRG を統合する Runtime 入口 |
| `Omni_EditorSceneView` | 共通 Fixture を使う Scene View、Selection、Picking、Gizmo、複数 View の入口 |
| `Omni_Performance` | 同じ Fixture / VFX / ECS 経路を使う負荷計測入口 |
| `Isolation/Omni_Test_VfxDecal` | VFX-012 URP Lit Decalだけを開く短時間調査Scene |
| `Isolation/Omni_Test_ScaleProjection` | SCL-001とLogical camera配置を開く短時間調査Scene |
| `Isolation/Omni_Test_RenderBuffers` | BUF-001のPass／補助buffer調査Scene |
| `Isolation/Omni_Test_EcsVfxHistory` | ECS-002の固定時計・generation・履歴調査Scene |

`Assets/OmniVerification/Generated/Prefabs/RenderingRegressionFixture.prefab` は基準球の直径および基準 Box の最大辺長を D とする共通 Fixture です。Particle System、1 bone の実 Skinned Mesh、有限な 8×2×8 の TerrainData を専用子 Fixture として分離しています。これらの存在・参照契約は自動検証しますが、変形軌道・Terrain layer・画像採点はまだ `NotRun` です。

## スケールと Case

6つの代表スケールは S0=100 nm、S1=1 m、S2=1 km、S3=地球直径、S4=1光年、S5=930億光年の直径です。値は文字列から `Omni.Logical.Scalar` へ変換し、巨大な絶対座標を先に `float` 化しません。

固定 Case ID は DEP 5件、SHD 3件、DEC 3件、BUF 2件、MOT 4件、ALP 2件、LIT 2件、SCL 3件、VFX 12件、ECS 2件、CAM 3件、ED 4件の計45件です。各 Case は固有 title、Fixture ID、固定軌道 ID、比較方式、適用 Pass、適用 Output、Smoke/Regression/Extended/Performance 所属、許容値を保持します。画像 evaluator が未実行の Capture は `NotRun` のまま保存します。未測定値はゼロではなく `NaN` と availability flag で記録します。

## VFX Graph

`Assets/OmniVerification/Generated/VFX/` に、導入済み VFX Graph 17.5 package の実 `.vfx` を検証用 GUID で複製しています。

| Profile | 元 template / sample | 対象 |
| --- | --- | --- |
| VFX_Quad | `Simple_Burst.vfx` | Quad/Billboard |
| VFX_Mesh | `Simple_Burst.vfx` | 判定を混乱させない単一 Mesh Output |
| VFX_Strip | `StripProperties.vfx` | Particle Strip |
| VFX_ShaderGraph | `MultiStripSingleBurst.vfx` | 内部のRobot Pliers Mesh Shader Graph／Strip Output |
| VFX_LitDecal | `DecalParticles.vfx` | URP decal output |

外部化 backend の patch schema は 5、manifest schema は 6 です。VFX の前フレーム位置は VFX template が展開した `previousElementToVFX` と previous object matrix を使い、前 Camera の Radial curve / eye / origin / view / VP で再投影します。Renderer と Camera の組ごとに現在／前の precise Logical anchor と basis を保持し、初回または履歴無効時だけ現在値を前値として扱います。

外部化ファイル名は VFX resource の `sourceName` だけでなく shader index を含めます。Strip のように同名 source が複数返る場合も上書きせず、manifest の shader count と一対一に対応します。再生成前の旧 `.vfxshader` は失敗時に復元できる形で退避し、成功時だけ新集合へ置換します。

統合 Fixture の manifest は `Assets/OmniVerification/Generated/VFX/RadialVfxManifest.json` が所有します。製品側の `Assets/Omni/Generated/VFX/RadialVfxManifest.json` へ検証 asset path を書かず、販売用 `Assets/Omni` から `Assets/OmniVerification` への逆依存を禁止します。

## ECS → Omni BRG

`OmniVerification.Ecs` assembly は Entities の実 `Entity` と `SystemBase` を使います。通常 Geometry の GameObject / MeshRenderer は生成しません。

- Entity: 現在/前の Logical position と basis、親 Entity、stable ID、generation、Mesh/Material ID。
- System: 共通固定時計から Logical pose を更新し、親位置を Logical 演算で合成。
- Driver: Camera の `ViewSnapshot.WarpCenter` との差を `DrawTransform` で mantissa/exponent packet 化し、Camera ごとの Omni BRG RawBuffer へ渡す。
- Resident slot: stable ID を1始まり slotへ対応させ、0は BRG sentinel として予約。
- GPU record: 128 byte。現在/前の相対位置と basis を保持する。

Logical Bounds provider は Camera の Logical near/far と各 Entity の半径から visible packet を作ります。検証 Shader は Forward、DepthOnly、DepthNormals、MotionVectors を持ちます。ShadowCaster と物理 Lighting Data を供給する Lit 経路は未接続で、これらを合格扱いしません。これは Entities Graphics ではありません。Entities Graphics 対応は `RENDER-EG-001` のまま継続します。

## VFX Hybrid

`OmniVerification.Vfx` は VFX Graph 固有依存を本体・ECS BRG assembly から分離します。`RenderingRegressionEcsVfxBridge` は独自 World の実 Entity/System に現在/前 Logical anchor、固定時刻、step、seed、generation、履歴有効性を保持し、`EcsVfxHybrid` 選択時だけ VisualEffect を固定 step で手動 simulation します。`VfxMonoBehaviour` 選択時は同じ5つの VisualEffect を通常更新へ戻します。両経路は同じ Controller 時計と seed を使い、Entities Graphics とは表示・結果上も区別します。

## Package 解決の事実

計画時の導入候補は Entities 1.4.8 でしたが、Unity 6000.5.10f1 の Package Manager は要求を組み込み package `com.unity.entities 6.5.0`（`unity: 6000.5`）へ解決しました。現在の `manifest.json` と lock は実際に使用される 6.5.0 へ揃えています。Unity、URP、VFX Graph の更新は行っていません。

## 実行

`build-rendering-regression` は D01〜D04 を再生成するため、対象3統合 Scene と D01〜D04 を閉じてから実行します。開いた Scene の未保存状態を暗黙に破棄しません。

```powershell
Tools/Invoke-OmniOpenEditorCommand.ps1 -Command build-rendering-regression
Tools/Invoke-OmniOpenEditorCommand.ps1 -Command run-rendering-regression-contract-tests
Tools/Invoke-OmniOpenEditorCommand.ps1 -Command run-rendering-regression-smoke
Tools/Invoke-OmniOpenEditorCommand.ps1 -Command build-rendering-regression-windows
# Active Build TargetをWebGLへ切替後:
Tools/Invoke-OmniOpenEditorCommand.ps1 -Command build-rendering-regression-webgpu
node Tools/Invoke-OmniRenderingRegressionBrowser.mjs chrome
Tools/Invoke-OmniOpenEditorCommand.ps1 -Command generate-rendering-regression-vfx
Tools/Invoke-OmniOpenEditorCommand.ps1 -Command check-generated-shader-errors
Tools/Invoke-OmniOpenEditorCommand.ps1 -Command open-rendering-regression
Tools/Invoke-OmniOpenEditorCommand.ps1 -Command open-rendering-regression-vfx-decal-test
Tools/Invoke-OmniOpenEditorCommand.ps1 -Command open-rendering-regression-scale-test
Tools/Invoke-OmniOpenEditorCommand.ps1 -Command open-rendering-regression-buffer-test
Tools/Invoke-OmniOpenEditorCommand.ps1 -Command open-rendering-regression-ecs-vfx-test
Tools/Invoke-OmniOpenEditorCommand.ps1 -Command enter-playmode
Tools/Invoke-OmniOpenEditorCommand.ps1 -Command rendering-regression-state
Tools/Invoke-OmniOpenEditorCommand.ps1 -Command rendering-regression-path-ecs
Tools/Invoke-OmniOpenEditorCommand.ps1 -Command rendering-regression-step
Tools/Invoke-OmniOpenEditorCommand.ps1 -Command rendering-regression-path-vfx-hybrid
Tools/Invoke-OmniOpenEditorCommand.ps1 -Command rendering-regression-step
Tools/Invoke-OmniOpenEditorCommand.ps1 -Command capture-rendering-regression
Tools/Invoke-OmniOpenEditorCommand.ps1 -Command exit-playmode
```

`generate-radial-vfx` は現在ロード中の Scene だけを対象とするため、対象 Scene が開かれていない場合の `ready=0/0` は統合 Fixture の生成成功を意味しません。統合回帰では上記の専用コマンドを使用し、5/5 を要求します。

Capture は同じ Run ID のディレクトリへ 1280×720 の線形色readback PNG、Forward／Forward+絶対差分PNG、描画サンプル数、JSON、JUnit互換XMLを保存します。描画サンプル数は「背景だけではない」ことの前提証拠であり、期待値との一致とは別に判定します。SCL SmokeはDで正規化したLogical配置とCamera FOVから期待画面点を独立算出し、最寄りの前景連結成分重心を1 px許容で比較します。DEP-001 SmokeはLogical ray-plane交差で前面を求め、赤／青Materialをtarget IDとして既知画面点の前後関係を判定します。

Editor の結果は `git rev-parse HEAD` と `git status --porcelain` を取得し、revision、取得可否、dirty 状態を分離します。Player で Git 情報を取得できない場合は `gitStateAvailable=false` とし、clean と誤認しません。

UI Toolkit panel で Case / Preset を選択し、Play、Pause、Rewind、Step、A、B、Capture を操作します。Capture のJSON/XMLは Editor では `Logs/OmniRenderingRegression/<RunId>/`、Player では `Application.persistentDataPath/OmniRenderingRegression/<RunId>/` に保存します。Windows PlayerはRun終了時に未完了または失敗があれば終了コード1、全項目が合格なら0を返します。

## 現在の保証境界

契約テストは Case/scale/mask/status、Deferred/GBuffer拒否、Camera実使用Rendererの照合、実 Entity/System 更新、BRG record stride、Scene/Prefab/VFX参照、D01 GUID、検証用manifest所有境界、4つのIsolation Scene、A/B隣接順を検証します。2026-09-16の直近実行では統合契約 `58/58`、generated shader error `0` です。

Editor/D3D12 の Smoke Run ID `20260916-072805-543Z` では20要求すべてが `Passed` です。実Forward／Forward+、S0=100 nm、S5=930億光年、VFX Quad／Mesh／Strip／Shader Graph／URP Lit Decal、ECS Omni BRG、ECS VFX Hybridを含みます。Forward／Forward+の同一状態比較は対象領域の線形RGB絶対誤差`0`、SCL画面位置誤差は`0.060～0.116 px`、DEP target ID誤差は`0`でした。各結果は背景以外の描画サンプルも別に保持します。

Windows Standalone/D3D12 の Smoke Run ID `20260916-081956-756Z` は、Unity `6000.5.10f1`、Windows Player、Direct3D 12 level 12.2、NVIDIA GeForce RTX 4060 Ti、driver `32.0.16.1074` で実行しました。旧 D01 の Editor 専用 Fixture を staged Player Scene から除外したことで、初回成果物で発生した `level0` 読込クラッシュは解消し、JSON/XML/PNGを最後まで保存できました。結果は10 `Passed` / 10 `Failed` です。DEP-001、SCL-001、VFX-012 Lit Decal、ECS-001 Omni BRG は Forward／Forward+とも合格しました。VFX-001 Quad、VFX-002 Mesh、VFX-003 Strip、VFX-004 Shader Graph、ECS-002 Hybrid は VisualEffect がactiveで固定stepまで進んだ一方、描画サンプルが0のため失敗しました。Windows Playerの終了コード1はこの失敗集計を反映したものです。

Suite 所属と決定的な Smoke/Regression/Extended/Performance 実行要求行列、および行列を順次消化する Editor/Player 共通 Runner は実装済みです。Smoke は Forward/Forward+、nano/max、必須VFX、ECSを含み、Performance は1/100/1,000/10,000/100,000を保持します。性能測定は120 frameをウォームアップし、続く1,000 frameから中央値とp95を保存します。取得できない指標は availability flag で区別します。Camera が実際に使用する Renderer instance と公開 `rendererDataList` を対応付け、要求 Forward/Forward+ と設定・実モードを照合します。

独立期待値は Logical ray-plane/ray-triangle/ray-AABB を実装し、`10^20 m` 級の絶対平行移動でも float 化せず交差距離・位置を維持することを検証済みです。SmokeではLogical画面位置、前後target ID、線形色A/B差分まで接続済みです。位置復元buffer、実深度値、法線、MotionVectorsのReadbackと採点は未実装です。ECS BRG の Logical Bounds、DepthNormals、MotionVectors の Shader 経路は追加済みですが、Lit/Shadowと各補助bufferの実画素受入は未完了です。Windows D3D12単一APIビルド、WebGPU専用ビルド、ブラウザCDP証跡回収器は実装済みです。Windows実機Runは最後まで実行できましたが、必須VFX 4種とECS VFX Hybridが描画サンプル0で失敗しており保証対象にできません。Shadow/Cookie、SSAO、VFX Bounds/Culling/Sorting、WebGPU、実負荷性能もまだ保証しません。未実行は `NotRun`、API/Output が利用不能なら `Unsupported` です。このため全計画はまだ完了扱いにしません。
