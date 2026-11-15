# 空間責務整理: 現在の状態

更新日: 2026-09-27。対象: `D:\Unity\6.6\Omni`。状態: **元のPhase01〜04は完了。Camera投影状態分離は `35f6277b`、SettingsのComponent転写所有分離は `d5ad2e44`、Logical階層通知のcharacterizationは `7ede92b9`、階層通知の所有分離は `c857a1b5` にコミット済み。proxy分類通知の所有分離は `f1a0aa4d` にコミット済みです。投影数値契約は `51a2ec1f`、照明位置回帰は `68af02e2` に保存済み。新Coreと残る大規模分離候補は保留します。**

`Charter.md` が全フェーズ共通契約です。`NextTask.md` は現在、自動継続対象がないことと再開条件を記録します。現行HEADまでの要件別監査は `History/20260927-FinalAudit/Completion.md` です。本書では **Fact**（実読/実行で確認）、**Decision**（採用判断）、**Hypothesis**（原因や意図の推測）、**NOT RUN**（未実行）を区別します。コードの存在、数値試験、実描画試験の保証範囲は別です。

## 1. 採用判断と実装状態

### 追加単位：Proxy分類通知の所有分離

**Fact:** `SyncUnityTransform` の分類変化時の直接Global呼出しを、元の位置の `CollectionsChanged` 発火へ移しました。Globalの既存購読を再利用し、分類flag更新→失効→native姿勢書込みの順を維持します。Logical TransformからGlobalへの直接実行依存はなくなり、RadialCamera型による分類は残っています。契約は [LogicalHierarchyOwnership.md](LogicalHierarchyOwnership.md) です。

**Fact:** placeholder単独遷移と通知時点の2ケースを移動前に追加し、前後ともTransformSync8、cache6、veto7、BRG134、投影31、lifetime1の187/187が成功、失敗/skipは0です。Legacyで実Play各2往復の階層通知回帰も維持しました。4,098対象ファイル中4,095はhash一致、差分は製品コード1・購読コメント1・既存テスト1です。検収は `History/20260927-ProxyClassificationOwnership/Completion.md` を参照してください。

**Decision:** 新eventや枝通知を増やさず、同じ分類内の通常移動では全体収集を失効させません。未購読中の分類変化だけではGlobalを起動せず、Globalの初期化/queryが購読と初期失効を所有します。実coldのquery連鎖はNOT RUNのままです。既存不具合や性能改善の報告ではありません。GPU/Player/IL2CPP/性能、BRG Play往復は本単位NOT RUNです。

### 追加単位：Logical階層通知の所有分離

**Fact:** Logicalは既存の枝通知を終えてから `CollectionsChanged` を配送し、Globalがこれを購読して一覧・vetoを失効させます。公開 `EnsureTargetsCollected` は収集前に購読を保証します。枝通知が例外を投げた場合に後段失効へ進まない既存順序を維持しました。現在の契約は [LogicalHierarchyOwnership.md](LogicalHierarchyOwnership.md) です。

**Fact:** production変更前後でveto7、lifetime1、cache6、transform-sync6、BRG resident134の各154/154が成功し、失敗/skipは0です。Legacy backendでDomain Reload無効の実Playを各2往復し、6つの同期変更それぞれで通知1回・関連generation +1と一覧/vetoを確認しました。開始時4,096対象ファイル中4,093はhash一致、変更はproduction2と既存テスト1、新規はlifetimeテスト/metaです。復元と証跡は `History/20260927-LogicalHierarchyOwnership/Completion.md` に記録しています。

**Decision:** 未初期化GlobalはLogical階層変更だけで起動せず、自身の初期化/queryで購読・初期失効します。実初回登録は未購読→公開MarkDirty→購読済みを前後観測しました。初期化前の公開query連鎖自体はNOT RUNで、query入口はコードと独立レビューで確認しています。この単位ではproxy分類変化の直接Global通知とRadialCamera型依存を残し、後続でproxy分類通知だけを同じeventへ移しました。BRGのPlay往復、GPU/Player/IL2CPP/性能は階層単位ではNOT RUNです。

### 先行単位：Logical階層通知のcharacterization

**Fact:** 既存veto fixtureへ3件を追加し、親へのLogical追加、対象のactive往復、lifecycle終了前のGlobal失効を、刺激後の手動dirtyやEditor updateなしで確認しました。この先行単位ではproductionを変更していません。末尾のGlobal通知だけを一時除去した対照では、既存3件は成功し追加3件だけが失敗、元のbytesへ戻すと6/6成功しました。

**Fact:** 復元後はveto6、cache6、BRG resident134の計146/146成功・失敗/skipなし。4,096対象ファイルのうち4,095のhashが一致し、ソース差分はテスト1ファイルだけです。検収と負例の証拠は `History/20260927-LogicalHierarchyCharacterization/Completion.md` を参照してください。

**Decision:** このcharacterizationは `7ede92b9` にコミット済みです。cold cacheの初回収集とGlobalの実初回購読は区別します。後続の所有移動と購読寿命・例外の検証は上記の独立単位で扱っています。

### 追加単位：Settings転写の所有分離

**Fact:** `RadialSettings.ApplyTo` のComponent書込みを既存 `RadialCamera.TryApplySettings` へ移し、公開互換入口はUnity null判定と委譲を維持しました。Scene View anchorはCameraのinternal入口を使用します。設定値の計算、失敗時の全フィールド保持、最後のraw Near上書きの順序は維持しています。現在の契約は [SettingsAuthoringOwnership.md](SettingsAuthoringOwnership.md) を参照してください。

**Fact:** Settings18、anchor関連2、投影回帰31の前後各51件が成功し、失敗/skipは0です。追加5ケースはnull、Cameraなしfallback、3種類の導出失敗で6フィールド保持を確認します。対象4,096ファイル中の差分はproduction3とテスト1だけでした。検収記録は `History/20260927-SettingsAuthoring/Completion.md` です。

**Decision:** Component mutationの所有だけを移し、SettingsのFromDriver/Defaultsと公開APIは維持しました。この単位は `d5ad2e44` にコミット済みです。Logical階層通知は後続の独立単位で検証・移動しました。GPU/Player/性能はSettings単位ではNOT RUNです。

### 追加単位：Camera投影状態の所有分離

**Fact:** 読み取り再調査後の継続依頼により、Cameraごとの投影保存・適用・復元を既存Radial.Runtime内の `RadialCameraProjectionOverrides` へ移しました。`RadialCamera` は設定Nearをこの所有者から取得します。Globalは投影の数式・適用経路・通知順・他の描画状態の統括を維持します。現在の契約は [CameraProjectionOwnership.md](CameraProjectionOwnership.md) を参照してください。

**Fact:** 追加2件を含む投影回帰は前後31/31、限定GPUは前後1/1、移動後のFar回帰は9/9でした。失敗・skipはありません。GPUは実hardware Near上書きを要求し、4フレームの色/depth/IDが前後で全byte一致しました。検収と未実施範囲は `History/20260927-ProjectionOwnership/Completion.md` に分離して記録しています。

**Decision:** この単位は保存状態の所有だけを分離し、`35f6277b` にコミットしました。後続Settings転写とLogical階層通知の分離は上記の独立した単位で検収しています。照明共通化と描画調停全体の分離は保留します。

### 最終検収（Phase04）

**Fact:** Phase03の最終検証時から4,094対象ファイルに変更がなく、既存XML、GPU bin、コンパイルログ、復元snapshotを現行コードと照合しました。Phase04ではproduction/テスト/資産を変更せず、Unityコマンドと試験の再実行は行っていません。過去に実行した結果の証拠を再確認したもので、全機能を新たに再受入した意味ではありません。

投影契約の所有者は `RadialProjectionContract`、実行時利用はGlobalの投影clip条件付けです。`IsCullingPerspectiveRatioSafe` は旧入口として残り、`BuildRadialCullingMatrix` 内から同じ契約を使いますが、その行列は現在Cameraへ適用されず、診断・回帰テスト用です。過去の「実culling」という説明は強すぎたため訂正しました。実行時のclip条件付け、旧入口、数値契約の所有移動と試験結果は維持されます。

**Decision:** 照明位置の3契約は統合しません。Logical/表示/照明/非線形Radial/Viewの空間、Camera/frame/scene単位の状態所有を維持し、今回必要だった純粋数値契約の逆依存だけを解消しました。残る構造上の候補は自動継続する実装計画ではなく、具体的な需要と回帰証拠が得られるまで保留します。

検収記録と根拠は `History/20260927-Phase04/Completion.md`、`verification-summary.json` を参照してください。未解決事項とNOT RUNは第8節・第9節に限定して残します。Charterと製品不変条件は変更していません。

### 照明位置変換の実利用契約（Phase03）

**Fact:** `run-brg-resident-regression-tests` の既存filterはProbe、APV、Validatorのfixture全体を含みます。基準は129件中108成功・21失敗・skip 0。21失敗はすべてValidatorのassert前に、未保存Test Runner SceneへAdditive Sceneを作る試験helperで発生しました。製品の変換失敗ではありません。

Validator fixtureをEditor実行にも対応させました。単一でcleanな未保存Sceneだけを対象に、空または既定Camera/LightのRoot名・子なし・許可Componentを確認し、GUID付きの試験所有anchorを保存します。名前付きSceneを保存せず、終了時は所有anchorだけを閉じて削除します。固定パスの事前削除は除去しました。既存検証の期待値は変更していません。

- Probe: 11→14ケース。現在のRenderer Transformと異なるresident位置、最寄り親mapping、回転・非一様scaleの合成を手計算期待値で確認。既存anchor試験に非有限resident位置の条件を追加し、変換後overflowの拒否も固定しました。
- APV: 31→33ケース。有限な原点同士の差だけがoverflowする拒否、およびVolumeの成功→不正→override解除→修復・新offset再適用とshared profile不変を確認しました。
- 最終: **134/134成功、失敗0、skip 0**。Probe14、APV33、Validator23、同gateのBRG周辺64件です。基準で失敗した21件と追加ケースの完全修飾名を結果XMLで確認済みです。

**Decision:** `OmniLightProbeSpace` はfloat点のdisplay→baked写像、APVは同一基底・単一mappingに限るworldOffset、`OmniLightingSpace` はLogical差分からfloatへの精度境界です。入力・null・基底・失敗・状態寿命が異なるため共通化しません。`OmniLightingSpace` の位置変換2 APIはAssets/Toolsの現行検索でも定義以外の呼出しを発見しておらず、利用者を新設して移行する根拠はありません。共有するRoot参照を、変換契約の一致とみなしません。

**Fact:** 最新Tundra成功は保存ログ9,337行、C# error 0。今回コンパイルのunique warning 2件は既存の `OmniProductSceneLayoutTests` のobsolete警告と同一で、新規警告0です。外部編集batchはRefresh/compile各1回。4,094基準ファイルのうち4,091はhash一致し、差分は上記テスト3ファイルだけです。production、Shader、Scene/Bake、Package/設定、GUIDは変更していません。試験用Scene資産は残っていません。

TerminalScene単独・dirty=falseへ復元し、selection、SceneView姿勢/pivot/size、Logical raw、Radial/BRG/culling設定を維持しました。Domain ReloadによるView Entity ID（29686813982529→20890720960330）だけが変化し、playing/compiling/updatingはfalseです。SH方向、APV GPU/streaming、ベイク互換、Player、性能は本フェーズNOT RUNです。

実行証拠は `TestResults/SpatialRefactor/Phase03-20260927/`。保存版は `History/20260927-Phase03/Completion.md`、`verification-summary.json`、基準/最終XMLです。実行した依頼は同Historyの `ExecutionTask.md`。Phase03のテスト/文書14ファイルはコミット `68af02e21fb3abf4e727ab64a7859aafc9eab4fc` に保存済みです。

### 投影数値契約の所有移動（Phase02）

**Fact:** `RadialProjectionContract` が `MaxSafeCullingFarNearRatio = 1_048_576f`、正の有限値判定、float除算によるfar/near安全判定を所有します。`IsWellConditioned` と `TryCondition` は管理クラスを実行時に参照しません。`RadialGlobalRenderSystem` の旧定数名はconst alias、`IsCullingPerspectiveRatioSafe` は契約型への委譲として維持しました。実行時の投影clip条件付けと旧カリング行列の数値診断が同じ正本を使います。

数式、演算型、演算順序、2^20の上限、失敗時のref far保持は変更していません。新しいSpatial Core、Component、Context、interface、asmdefは追加していません。照明空間、Logical raw、serialized field/GUID、GPU layout、Shader生成、Scene/Prefab/ベイクをこの移行へ含めていません。

- 移動前後のUnity: 両方でNearClipCulling 8/8、RadialFarClip 9/9、LogicalProjection回帰29/29、追加RadialProjectionContract 12/12が成功。純粋契約は128回warmup後4,096回の計測でmanaged allocation 0 bytes。
- LogicalMathCheck: 移動前後とも2,241チェック成功、core allocation/100は0 bytes。
- 移動前後GPU: 所有Camera、固定2平面、320×180、near 1/far 500、Direct3D12でStandard/Radialを描画し、4frameの色/実depth/ID binが全byte一致。near赤2,916画素、far青2,970画素の対象ID内部について、実色と有限・非背景の実raw depthが全画素で陽性。材質は既存canonical generated Litのblack metallic（`_Metallic = 1`）と赤/青emissionで、diffuse/specularによる色混入を除いて固定しました。
- 恒久追加は `RadialProjectionContractTests.cs` の12ケースです。2^20の境界と直後のfloat、安全farのbit保持、最大有限値、subnormal near/除算overflow、非正/非有限値とNaN payload・符号付きzeroの保持、割当を扱います。GPU fixtureと.metaは検証後にAssetsから除去し、再現sourceを `History/20260927-Phase02/VerifiedGpuFixture.cs.txt` に保存しました。日付指定が必要なfixtureを通常のManager全回帰へ常設しません。

実行証拠は `TestResults/SpatialRefactor/Phase02-20260927/`。production適用時の対象hashは `candidate/applied.json`、移動前GPU成功は `baseline/projection-gpu-lit-emission/` と `baseline/gpu/report.json`、移動後は `candidate/projection-gpu/` と `candidate/gpu/report.json` を参照します。`baseline/projection-gpu/` 等の初期試行には失敗結果があるため、ディレクトリ名だけで最新成功と扱いません。Editor中断時の状態と当時の再開案は `History/20260927-Phase02/Resume.md` に履歴として保持し、現在の未着手状態を示すものとは扱いません。

**最終復元と差分（Fact）:** 一時GPU fixture除去後の最新Tundra build successは保存ログの7948行、C# errorは0。関連assemblyの再コンパイルで既存CS0618等のunique warning 32件が出ていますが、変更したRuntime2ファイルと追加characterization由来のwarningは0件です。基準1,242ファイルの内容差は予定したRuntime2ファイルのみで、他1,240ファイルは一致しました。`verification-summary.json` を総括証拠とします。

再開時 `resume/acceptance-state.json` と終了時 `candidate/acceptance-state.json` は、Domain Reloadで変わる `sceneViews[0].viewEntityId`（1099511664225→29686813982529）以外が一致しました。TerminalSceneだけがロードされdirty=false、SceneViewの姿勢/pivot/size・Logical raw・selection・Radial/BRG/culling設定を維持し、playing/compiling/updatingはfalseです。Entity IDの再採番を永続状態の破壊と扱わず、記録した表示/Logical状態と分けて確認しています。
**Decision:** 新しいSpatial Coreを先行させず、既存型の数値知識だけを適切な所有者へ移しました。view eyeとwarp centerを区別する `ViewSnapshot`、`GpuFrame`、`RenderPose`、`DrawTransform` は維持します。Lightmap、Legacy Probe、APVを単一のTransformPointへ統合する変更は行いません。

| 区分 | 現状 |
| --- | --- |
| 実装済み | Runtimeの投影契約/管理クラス2ファイルで所有を整理し、旧入口を維持。characterization 12ケースを追加。 |
| 確認済み | 移動前後のUnity各58件、限定GPU各1件の全対象陽性と4binのbit一致、Logical各2,241チェック。最終コンパイル/基準hash/Editor復元も確認済み。保証範囲と未実行項目は第8節。 |
| 本件外 | 照明空間統合、SH方向/法線の新契約、APV回転/scale拡張、描画調停の大きな分離。 |
| 原因未確定の観測 | 移動前のgenerated Unlit材質で入力depthが存在する領域に色欠損を観測。既存production上の別問題として第8節に証跡を記載。 |

## 2. 基準環境、既存差分、並行作業

**Fact:** 正本checkoutは `D:/Unity/6.6/Omni`、branchは `0.1.0`。Phase02開始HEADは `bdedd18d4be17193b111a5be693691a7fc2a2f30`、Phase02完了コミット兼Phase03基準HEADは `51a2ec1f6ddc3117aa2cf555e2fda08debcc81bb` です。Phase02の38ファイルだけを明示指定でコミットしました。`.gitignore`の作業差分と`TestResults/testlog.txt`のstaged削除は他作業として保存しています。共有Editorの対象projectPath・clean Scene・外部batch不在と別チャットのidleを確認し、Editor要求は応答/XML保存まで逐次実行しました。別チャットのデカール/OctaveStep変更と今回の所有移動を混同しません。

| 項目 | 実確認 |
| --- | --- |
| Unity | `ProjectSettings/ProjectVersion.txt`: 6000.6.4f1、revision 12bfff696524（2026-10-09 に 6000.6.0f1 から更新）。EditorのprojectPathはD側。 |
| URP / Core | manifest/lockと導入済みPackageCacheのpackage.json: 17.6.0。URP suffixは8457e85b8184、Coreは2d66c71e606e。 |
| Input System / Test Framework | manifestとPackageCache: 1.20.0 / 1.8.0。 |
| Burst | manifest: 2.0.0。Jobs/Collectionsを使用するBRG asmdefあり。Burst/Jobの性能は本フェーズで測定しない。 |
| オフライン試験 | .NET SDK 11.0.100-preview.5.26302.115で既存net10.0試験を実行。UnityEngine.CoreModule参照は6000.6.0f1。Unity全体コンパイルとは別。 |
| 指示 | ルートAGENTS、共有AI_RULES、Docs入口/不変条件/Verificationを実読。調査範囲で追加AGENTSとルート `.ai-rules.md` は未発見。 |

Phase01の開始HEAD、既存69 tracked/210 untracked差分、外部コミットによるHEAD移動、1,593ファイルの再ハッシュ結果は [History/20260927-Phase01](History/20260927-Phase01/) の `workspace-start.json`、`git-status-start.txt`、`existing-working.patch`、`existing-staged.patch`、`environment-and-drift.json`、`external-head-change-stat.txt` を正本とします。これらは初回調査時点の履歴であり、現在のproduction無変更やEditor未実行を意味しません。途中working treeのsnapshotは、HEADだけから同一状態を再現できる基準ではありません。

## 3. 現在の依存と責務

```mermaid
flowchart TD
    L[Logical raw / Position3 / Basis] --> P[RenderPose]
    P --> D[DrawTransform]
    S[RadialSettings] --> G[RadialGlobalRenderSystem]
    G --> V[ViewSnapshot / GpuFrame / ViewRegistry]
    V --> B[Scene BRG / culling / GPU packets]
    D --> B
    G -->|実行時clip条件付けと旧culling診断| C[RadialProjectionContract]
    C --> N[有限性 / float far-near比 / 2^20上限]
    R[Display Root] --> LP[Legacy Probe space]
    LP --> SH[BRG SH sampling]
    LP --> A[APV translation contract]
    A --> W[Volume worldOffset / official APV shader]
    P --> BK[RadialBaker / BakeData / logical BVH]
    BK --> B
    H[Generator / rewrite / manifest] --> GPU[Generated shader / sidecar]
    B --> GPU
```

これは**現在の構造**の要約です。Phase02で `RadialProjectionContract` から管理クラスへの数値判定の逆依存を除去しました。Global側の互換入口と実利用経路は残り、同じ契約型へ委譲します。照明空間とBVHは別の責務を維持します。

37個のasmdefと0個のasmrefをAssets/Packagesの範囲で確認しました。全一覧は `History/20260927-Phase01/assembly-inventory.json`。PackageCache全体のasmrefが0という意味ではありません。

| assembly | 主な対象と依存 |
| --- | --- |
| `Radial.Runtime` | Logical、照明空間、RadialSettings/Camera/ProjectionContract/Global、BakeData/索引。Burst、Mathematics、Core/URP、TMP、Profiling参照。これらが同assemblyであることと、型の責務が分離していることは別。 |
| `Omni.BatchRendering.Runtime` | `Radial.Runtime`、Collections、Burst、Jobs、Mathematics、Coreへ依存。unsafe許可。Scene BRG resident/SH/Lightmap/GPU転送を所有。 |
| `Omni.Converter` | Editor限定。Radial.Runtime、Core/URP、VFX Runtime/Editor。ShaderGraph/Material変換。 |
| `Omni.Editor` / `Omni.Manager` | Editor限定。Authoring/BuildGuard/描画管理ツールとShader製造。Runtime/BRG/Converterへの依存を持つ。 |
| `Omni.Manager.Tests` | Editor限定、UNITY_INCLUDE_TESTS、NUnit。Logical/Projection/Bake/APV等の既存fixture。 |
| `Omni.BatchRendering.Runtime.Tests` / `OmniVerification.Tests` | BRG Probe/GPULayout、および実描画fixture。Phase03では前者のProbe/BRG対象fixtureを実行。OmniVerificationとPlayMode/GPUの別fixtureは本フェーズ未実行。 |

## 4. 空間の区別と変換表の読み方

- **Logical絶対位置/差分:** Q形式のraw値。Unityのメートル相当のプロジェクト距離単位で、絶対位置をfloatへ縮小してから差を取らない。
- **Unity局所/表示空間:** 有限floatのTransform/Proxy。Logical正本とは区別する。
- **照明ベイク/サンプリング空間:** LightmapのUV/ST、Probeの焼成world、APVのbrick/streaming座標。Lightmap UV/STは無次元、Probe/APV位置は対応するUnity world単位。画面のRadial出力ではない。
- **Radial描画空間:** 観測center、曲線、Mに依存する非線形距離写像。eyeとcenterはObserverでは異なる。
- **View/Clip/Depth:** Camera基底、projection、physical/mapped clip-W、raw device depth。float near/farの有限性はLogical nearそのものと別契約。

以下のソース位置は調査時の実ファイルを示します。行番号だけでなく型・メソッド名で追い直してください。表に既存試験を挙げても、今回実行した意味ではありません。

### 4.1 Logical / Radial

| 定義/根拠 | 実利用者 | 入出力、単位、原点、基底 | 状態所有/寿命 | 無効値と境界、CPU/GPU、既存試験 |
| --- | --- | --- | --- | --- |
| `Runtime/Logical/Scalar.cs:15,32,85-162,363-365`（以下RuntimeはAssets/Omni/Core/Runtime）; `Logical/Precision.cs:8-14` | Position3/Vector3/Matrix3x3、Logical Transform、NearClipMath、RadialSettings | 符号付き128bit raw（小数32bit、符号を含む整数部96bit）。型自体はmeter等の物理単位を強制しない。位置・距離用途と無次元scale用途がある | readonly値、永続正本はField/Transform側 | 加減乗除のoverflow等はTry false/zero。非有限float入力拒否。小数変換は最近接偶数。CPU正本。`ScalarTests.cs:148,210` float/rounding、固定精度試験あり |
| `Logical/Position3.cs:11-66` | RenderPose.Position、ViewSnapshot.WarpCenter/Frustum.Origin | Vector3を包む位置型。position+offset、position-position→Vector3。型に原点識別子はない | readonly値 | Try演算失敗を伝播。`Position3Tests.cs`。絶対位置を描画前にfloat化する必要はない |
| `Logical/Vector3.cs:11-108` | offset/local position、scale、Aabb extents、RadialSettings.TryMap | Scalar 3成分。方向・距離・scaleが同型なので単位/基底は呼出契約による | readonly値 | 成分変換失敗を伝播。`Vector3Tests.cs`。GPUへはDrawTransformで指数を分離 |
| `Logical/Transform.cs:19,393-458,483-525,643-724` | RenderPose.TryResolve、Scene View、描画cache/BRG | local raw position/rotation/scale→world position+affine basis。Unity Transformは有限proxy | Component/Sceneのraw値を所有。local/world versionと階層generation。枝通知RenderPoseChanged/RenderHierarchyChangedの後にCollectionsChangedを配送し、Globalが収集cacheを失効。proxy分類遷移でも同eventを使う | Syncは有限poseを得られなければreturn。安全域外とnative限界超過を分離。巨大RadialCameraではnative位置を原点へ置く(`708-716`)。`TransformOwnershipTests.cs:27,41,60,76,181`; CPU |
| `Render/Logical/RenderPose.cs:82-190,224-259` | GlobalRenderSystem、DrawTransform、BRG resident、culling | Logical world Position、object-to-logical Basis（回転/非一様scale/shear）、PrecisionGuaranteed。原点差分はLogicalで計算 | readonly解決値。Transformから毎回/既存cache経由で取得。Provider入口`IRenderPoseProvider.cs:21-30`はcamera/contextを受けTransformへ書き戻さない | logical owner+子階層合成成功でprecision=true。失敗時に通常Unity world floatからfallback(false)する枝あり(`129-162`)。全要素zeroのbasisを拒否するため、全特異行列を拒否する契約と同一視しない(`417-429`)。`RenderPoseTests.cs:15,50,79` |
| `RadialSettings.cs` のconstructor/getter、TryMap/TryUnmap、FromDriver/ApplyTo | RadialCamera、GlobalRenderSystem、NearClipMath、CPU proxy/picking | S=描画単位/octave、R=描画距離、log2(M)=入力論理距離への倍率、FarClip=Logical距離。warp中心相対Logical Vector3→有限mapped float3。Threshold: q<=R→q、else R+S*log2(q/R)、Smooth: S*log2(1+q/S)、q=d*M | serializable mutable struct、値としてsnapshotに入る。Curve CPU正本。FromDriverと公開ApplyToは残り、Component書込みはCamera.TryApplySettingsが所有 | ctor/getterは不正mode、非正S/R、非有限log2M等を既定へ置換。TryMap/Unmapは失敗通知。`RadialSettingsTests`が数値/転写契約を確認 |
| `RadialCamera.cs`（EffectiveLog2ViewScale） | source resolver、RadialSettings.FromDriver、Global | authoring component。M=Camera authored Near / Logical Near。写像はSmooth Log・S=1の固定（曲線・S・線形半径の設定なし） | scene componentの設定。兄弟Cameraを利用 | 非正logical near/farは既定。EffectiveLog2ViewScale無効で0。設定Nearは `RadialCameraProjectionOverrides.GetAuthoredNearClip` から取得し、temporary hardware nearを再入力しない。ViewScale/Feedback回帰 |
| `RadialProjectionContract.cs:30-85` | UpdateClipPlaneOverride→TryCondition(`6210`)が実行時利用。Global.IsCullingPerspectiveRatioSafe(`5924`)→旧BuildRadialCullingMatrix内(`6060`)は診断/回帰用 | TryConditionは写像後の投影clip near/farを受け、near固定でfarを縮小。旧診断入口は論理距離由来のfinite near/farで同じ無次元比を検査。両入力空間の距離そのものは混ぜない | stateless static。2^20定数と純粋判定の正本。Globalはconst aliasと互換入口のみ | 非正/NaN/Inf/far<=nearはfalse、ref far不変。安全域内farのbit値不変。float除算のoverflowを拒否し、条件付けは既存のnear×上限を使用。`RadialProjectionContractTests` 12ケースを追加し移動前後とも成功。管理クラスへの実行依存なし |
| `Render/RadialGlobalRenderSystem.cs`（ApplyForCamera / OnEndCameraRendering） | Unity camera callbacks、Legacy MPB、shared GPU packet、BRG registry、Editor overlay | source/context/cameraを解決しwarp center C、eye E、curve、view rotation、projectionを配布。rotationはinverse camera rotation+Unity Z flip | static orchestrator。shared packet、renderer×camera history、renderer classification、MPB/材質/boundsを統括。投影の保存・適用・復元は別所有者へ委譲 | 解決失敗はsnapshot IsFailOpen等へ。対応不能描画Fail Closedとculling Fail Openを区別。描画後は適用済み投影通知→投影復元→culling復元 |
| `Rendering/Radial/ViewSnapshot.cs:212-333` | RadialViewRegistry→BRG culling (`BatchRendering/RadialSceneBatchBackend.Culling.cs:73`) / RadialBrgGpuLayout | WarpCenter=C、Eye=Frustum.Origin=E、Logical Near/FarとRender Near/Farを別field。Settings/GpuFrame/IsRadialActive/IsEyeAtWarpCenter/IsFailOpenを凍結 | 1 camera drawのreadonly値。Camera Component EntityId/ViewId/FrameRevision/UnityFrameIndexで識別 | `IsCullingDataUsable:283-287`。Radial activeなObserverはshell/coneを許可しない(`293-302`)。`RadialViewSnapshotTests.cs:14,35,54` |
| `Render/RadialCameraProjectionOverrides.cs` | RadialCamera、Global | authored Near読取り、Camera別投影の保存・同期/行列のみ適用・復元 | Camera keyのHashSet/Dictionary。独自callbackなし | null読取り0、未追跡復元no-op、破棄entry回収、自動/custom投影と操作順を保持。NearClipCameraStateTests追加2件と既存回帰 |
| `Rendering/Radial/ViewSnapshot.cs:29-107` GpuFrame | snapshot、BRG GPU header(`RadialBrgGpuLayout.cs:99-146`) | S/mode/R/log2M、CからEへの相対mantissa+指数、平行移動を含まないview rotation rows。CPU finite frame→GPU header | readonly値、snapshot所有 | IsFinite/IsUsable(64-69)で有限性とS/R>0を検査。無効なら精密culling不許可。modeの型はfloatでidentity sentinelもある |
| `Rendering/Radial/DrawTransform.cs:45-71,136-179,224-328,434-499` | Global(`5254,5439`)、Scene BRG.Data(`278`)、Picking/LinearReferenceMeshRenderer(`5425,5783`) | object Position-Cとobject-to-logical Basisを独立指数+mantissa化、normal inverse-transpose rows。local mesh頂点合成結果はLogicalへ再量子化せずfloat mantissa/exponent維持 | 非Component/非serialize。一時view依存relative position。BasisPacketはcamera非依存residentとして再利用 | Try falseで失敗。normal有限逆行列不能時はLogical inverseへfallback、そこも不可ならidentity normalを符号化する(`414-431`)ため、全失敗をFail Closedとは記述しない。`TransformOwnershipTests.cs:92,120` |
| `Sharders/RadialWarp.hlsl:1-7,19-58,189-220`; `RadialInject.hlsl:852-974` | generated shader/sidecar、Legacy MPB、DOTS shared packet | warp式はC相対。通常描画F(P-C)-F(E-C)→rotation-only view→projection。物理lighting方向はP-Eの指数差分を使いmapped位置を流用しない(`911-940`) | GPU draw-bound inputs。shader globalsはBRG正本ではない | exp2は有限域clamp。HLSL `S<=0.001` やR floorとCPU設定の正値受理は等価性を個別検証すべき境界。Phase02の限定GPU比較はこの境界全体のCPU/GPU一致を証明しない。OctaveStepの曲線契約は本移行で変更しない |

### view / eye / warp center と履歴（Fact）

1. 通常ObserverはCとEを別々に解決する。`Global:4920-4930`と`5067-5088`。自己中心はfloat位置一致ではなくsource所有関係でE=Cと判定し、zero差分を送る(`5050-5065,5092-5098`)。
2. Scene View比較ObserverはEを物理位置のまま保つ。`EyeRelative.w=-1` marker(`5077-5087`)。自己中心Orbit表示残差は`w=+1`で写像前に引く(`5054-5062`)。shared packetではmarkerとexponentのpackingが異なるため、Vector4.wを一律に指数/状態だと解釈しない。
3. `RadialViewRegistry.cs:74-134`はCamera component EntityIdを検証、view keyごとにsnapshotをpublishして単調revisionを採番。camera weak referenceとPrune/Remove/ClearAllで寿命管理。ClearAllでもrevision単調性を保つ(`313-325`)。
4. `TryGetCurrent:233-247`はregistryが保持する最後のpublish frame indexとの一致を検査。`TryGetLatest:258-272`はframe検査なしの診断入口。この差を崩さない。
5. Global shared previous camera packetは`Dictionary<EntityId, SharedCameraPacket>`(`562-563`)、作成時同cameraの前packetを付ける(`5707-5711`)、write後に保存(`5793`)。Precise object historyは(renderer EntityId,camera EntityId)キー、`Time.frameCount`が進むとprevious=current、同frame再描画はcurrentのみ更新(`5271-5297`)。履歴更新単位は二系統で同じではない。
6. Camera projection stateは `RadialCameraProjectionOverrides` のCamera別dictionaryが所有し、`GetAuthoredNearClip` から設定Nearを返す。A/B/A描画でもcurve入力Mにtemporary hardware nearを再入力しない。所有移動と複数Cameraの投影復元/View Scaleは第1節の追加単位で確認したが、全履歴経路のGPU一致とは区別する。

### 依存の方向と保留した候補

| 依存 | 根拠 | 評価 |
| --- | --- | --- |
| Globalの実行時clip条件付け/旧culling診断→ProjectionContract | `RadialProjectionContract:36-69`; `Global:5918-5926,6022-6060,6210` | Phase02で逆依存を解消済み。純粋な比率判定/定数は契約型が所有し、管理クラスは委譲する。 |
| Logical Transform→RadialCamera（分類）、Global→Logicalの収集変更event | `Transform.SyncUnityTransform/CollectionsChanged`、`Global.EnsureSubscribed` | 階層・proxy分類のGlobal直接通知は既存eventへ移動済み。Globalは自分の収集結果を失効させ、Logicalは分類とnative姿勢の書込みを保持する。RadialCamera型の分類依存は残す |
| Logical NearClipMath→RadialSettings | `NearClipMath:109,141-226` | 数値型の責務というよりprojection policyがLogicalフォルダに混在。名前/配置だけの大移動は行わない |
| RadialSettings→RadialCamera | `Settings.DefaultFarClip/ApplyTo/FromDriver`、`Camera.TryApplySettings` | Component mutationはCameraへ移動済み。Defaults/FromDriver/公開互換入口による型依存は残す。serialized設定やM計算は変更しない |
| RadialCamera→RadialCameraProjectionOverrides | `Camera.EffectiveLog2ViewScale`、`RadialCameraProjectionOverrides.GetAuthoredNearClip` | 投影保存・適用・復元の所有を分離済み。Cameraは設定Nearを所有者から読み、Globalは投影判断と他の描画状態の調停を保持する |
| RenderPose名空間Logical + Unity/Diagnostics境界 | `RenderPose:3-6,109-162` | readonly pose値とUnity hierarchy resolverが同居。既存precision fallbackを変える危険があり、同義契約の需要が得られるまで保留 |

### 4.2 Lighting / Probe / APV / Lightmap

以下のパスは対象ルートからの相対パス。L=Assets/Omni/Core/Runtime/Lighting、B=Assets/Omni/Core/Runtime/BatchRendering、E=Assets/Omni/Core/Editor/BatchRendering、T=Assets/Omni/Development/Tests/EditMode。表中の既存test行番号はPhase01調査時点の位置で、Phase03追加後は移動しています。現行の実行被覆は第1節とPhase03結果XMLの完全修飾名を正本にします。

| 定義元 / 実利用者 | 入出力・単位・原点・基底 | 所有と寿命 | 無効値・失敗契約 / CPU・GPU | 既存テストと未確認 |
|---|---|---|---|---|
| L/OmniLightingSpace.cs:34-83 / Assets/Omni/Core/Verification/Editor/LightingVerificationSceneBuilder.cs:2702-2707、Assets/Omni/Core/Verification/Runtime/LightingVerificationController.cs:28,46,60 | Logical Position3→有限float Unity world。Logical位置からlogicalOriginのworld位置をLogicalで減算→TryToFloat3→LightingSpaceRoot.TransformPoint。逆はInverseTransformPoint→Logical Vector3→原点へ加算。Logical原点のrotation/scaleは読んで捨てる。有限RootのTRSを使う。物理メートルなどの追加換算は当該クラスにない。 | serialized logicalOrigin と lightingSpaceRoot を持つMonoBehaviour。Configureは代入のみ。null lightingSpaceRoot は自分のtransform。 | logicalOrigin null、差分/float変換失敗、最終非有限でfalse。巨大絶対値を先にfloat化しない。CPU APIでGPUの直接注入を持たない。 | Assets/Omni・Assets/Omni/Development検索では変換2メソッドの呼出しが定義以外に見つからない。fixtureがComponentを保持/Configureしている事実と、描画照明へ実使用していることは別。直接の変換試験を調査範囲内で未発見。 |
| L/OmniLightProbeSpace.cs:13-60 / B/RadialLightProbeSampling.cs:53-68、APV Runtime、Authoring/Guard | displayWorld Vector3→bakedWorld Vector3。displayRoot.InverseTransformPoint→bakedRoot.TransformPoint。null bakedRootはidentity world。position変換はrotation/scaleも含む。Logical raw入力ではない。 | serialized bakedSpaceRoot、ExecuteAlways、static LightProbeSpaceChanged。Configureで参照変更、OnEnable/Disable/Validateで通知。B/RadialSceneBatchRendererService.cs:1307-1337 がrebuildを要求。 | 入力と最終位置をfloat.IsFiniteで検査。matrix determinant/基底互換性は検査しない。CPUサンプル位置だけ。SH係数の回転やGPU法線の基底変更はこのComponentにない。 | T/OmniRuntime/BatchRendering/OmniLightProbeSpaceTests.cs:13平行移動、33異なる回転のRootへの位置変換、66 NaN、85 null requirement、103係数/通知保持、175通知、200-318サンプリング。rotation付き照明結果のGPU一致はNOT RUN/未発見。 |
| B/RadialLightProbeSampling.cs:19-68 / B/RadialSceneBatchBackend.Build.cs:814-836、E/OmniLightProbeSpaceBuildGuard.cs:125、Validator | renderer.probeAnchor.positionがあればそのworld値を直採用してmappingを迂回。なければresident objectToWorldの第4列（表示位置）→親OmniLightProbeSpace→baked位置。spaceなしはdisplay worldを直採用。 | 呼出し時のrenderer/行列。static stateless。 | renderer null、anchor非有限、display非有限、map失敗でfalse+理由。規則はTryComputeResidentSHCoefficientsに1つ。全体の作り直し（ComputeResidentSHCoefficients）は失敗をInvalidOperationExceptionへ、差分更新（TryPatchMembership/TryPatchKnownMembership）は追加分全件をslot変更前に計算し、1件でも失敗すればrollbackしてFailed（旧backend維持）。lightProbeUsage OffはambientProbe、その他はLightProbes.GetInterpolatedProbe(position,renderer)→SHCoefficients。CPU係数をGPU metadata unity_SHCoefficientsへ送る。 | 上記Tests:200、232、266、293、318が映射/anchor優先/world/null/非有限。巨大float位置で既に失われた精度をここでは復元できない。 |
| L/OmniAdaptiveProbeVolumeSpaceContract.cs:13-65 / Runtime:54、Authoring:65、BuildGuard:131 | display,baked Matrix4x4 + baked有無 + active count→worldOffset Vector3。null bakedはidentity。3基底列一致の時だけdisplayOrigin−bakedOriginを返す。float world単位。 | 純粋static。APV限定の基底許容誤差1e-5、det最小絶対値1e-12を所有。 | mapping count !=1、非有限/特異matrix、基底差、offset非有限はfalse+理由。CPUからURP公式worldOffsetへ。C#のoffsetの符号はPackage HLSL減算と一致。 | T/OmniManager/OmniAdaptiveProbeVolumeSpaceTests.cs:90-179にworld identity、平行移動、明示baked、回転/scale差、複数mapping、非有限。matching scaleのほぼ特異Root拒否は410。 |
| L/OmniAdaptiveProbeVolumeSpace.cs:29-167 / Authoring、Update、OnEnable/Disable | OmniLightProbeSpace.BakedSpaceRootを共有しContractで計算。active mappingはロード中の全インスタンスで単一制約。APVは平行移動だけ。 | static HashSet ActiveMappings。Component enabled期間、Updateで再適用、OnEnable/Disableで全mapping refresh。Volume.profileの実行時cloneのみ更新。CurrentWorldOffset/IsApplied/lastLoggedFailureを所有。 | 同Scene bakedRoot、専用Volume active/global/priority=float.MaxValue/weight1/blend0必須。失敗時override解除、IsApplied=false、Play時に理由重複を避けたerror。共有profileは変更しない。 | Tests:197共有profile維持、235 transform refresh、262無効基底解除、771別ロードScene競合。専用Volume範囲/複数camera/render順の実画像・性能はNOT RUN。 |
| E/OmniAdaptiveProbeVolumeSpaceAuthoring.cs:26-234、ContractState:237-428 / fixture installer | displayRootとbakedRootを保存契約へ構成。APV Contractを前検証し、LightProbe Authoringを再利用。独立したAPV数学の再実装なし。 | Editor操作単位。Undoグループ、初期状態snapshot、失敗rollback。既存VolumeはAPV requirementなしだと拒否。scene dirtyにするが自動保存しない。 | inactive/persistent/preview/foreign root、不整合基底、他active mapping等を先に拒否。追加途中失敗は既存Component/Profile/値を復元。 | Tests:314一回構成、375 rotation拒否、393 inactive、410特異、430 second mapping、454/550後期衝突rollback、608 listener例外rollback。 |
| E/OmniAdaptiveProbeVolumeSpaceBuildGuard.cs:23-159 / Unity IProcessSceneWithReport | 明示Requirementの存在、他Probe契約一致、同Scene Root、Volume条件、Contractを検査。build処理Scene内のactive countだけ検査しContractへ1を渡す。 | Scene buildコピーごと。Runtimeのglobal setを参照しない。 | report null/invalid Sceneはpass。明示Requirementなしに契約を自動追加しない。違反はBuildFailedException。 | Tests:657 requirementなし、669 report null、686 mismatch、704 foreign、725 volume、740 basis、755複数、790他loaded Sceneをgateへ混入させない。専用OmniAdaptiveProbeVolumeSpaceValidator型はAssets/Packages/PackageCacheのcs/asmdef/asmref/json検索で未発見。validation実体はContract/Runtime/Authoring/BuildGuard。 |
| E/OmniLightProbeSpaceValidator.cs:16-22,128-378 / Window、BuildGuard、Repair | NotApplicable=0,Valid=1,MissingFixable=2,MissingAmbiguous=3,ContractViolation=4。BRG sampleと焼成probe分布から候補Rootを診断。candidate変換:339 root.InverseTransformPoint(current)（null baked identityの場合）。 | Scene解析report/fingerprint。Repairは古いfingerprintで停止し、構成はAuthoringへ委譲。自動で複数Rootの意味を確定しない。 | 明示Requirement違反はエラー。推測上のMissingはBuildGuard:36-46で警告に留める。位置coverageからrotation/SHの正しさを認定しない。 | T/OmniManager/OmniLightProbeSpaceValidatorTests.cs:148-315各診断、330 undo/redo、380 stale、434/457 fingerprint、484冪等構成、589-680BuildGuard、681Terminal実Scene契約。 |
| B/RadialBrgLightmapMaterialCache.cs:67-205 / B/RadialSceneBatchBackend.Build.cs:163-175,418、Patch.cs:616、RadialSceneBatchGpuLayout.cs:299-306 | Renderer.lightmapIndexでLightmapSettings.lightmapsを選択。renderer.lightmapScaleOffset→unity_LightmapST。indexごとに1slice Texture2DArrayを作りGPU indexをslice0に固定。Lightmap UVは無次元。基底/原点変換の責務ではない。 | backendがMaterial variantとTextureSetを所有。key=(sidecar,index)、DontSave clone。PruneはMaterial、DisposeでMaterialとarrayを破棄。Scene asset自体は変更しない。 | unsupported sidecar/範囲外index/colorなし/copy例外はfalse、Buildが準備失敗扱い。LIGHTMAP_ON,DIRLIGHTMAP_COMBINED、unity_Lightmaps/Ind/ShadowMasksを設定。元Renderer/Material契約とは分けて保持。 | T/OmniRuntime/BatchRendering/RadialSceneBatchCoreTests.cs:745-793はDOTS array/keyword/cache再利用。GPU描画、再ベイク/Lightmap配列置換時の失効実測はNOT RUN。 |

### 導入済みPackageによるAPV/SH/Lightmap根拠

- Core実体: Library/PackageCache/com.unity.render-pipelines.core@2d66c71e606e。
- URP実体: Library/PackageCache/com.unity.render-pipelines.universal@8457e85b8184。
- Core Runtime/Lighting/ProbeVolume/ProbeVolumesOptions.cs:91-95: worldOffsetはruntime world位置offset、baking時考慮外。
- Core Runtime/Lighting/ProbeVolume/ProbeReferenceVolume.Binding.cs:142: Volume optionをparametersへ。
- Core Runtime/Lighting/ProbeVolume/ProbeReferenceVolume.cs:2194-2197: ProbeOffset()+parameters.worldOffsetを_Offset_LayerCountへ。
- Core Runtime/Lighting/ProbeVolume/ProbeVolume.hlsl:13,648-657: _APVWorldOffsetのxyzをサンプルposWSから減算。その後biasNormalWS/viewDirを渡す。750-775ではnormalWSを使ってL1/L2を評価し、無効brickはambientへfallback。位置mappingのみで方向が回転するとは言えない。
- Core Runtime/Lighting/ProbeVolume/ProbeReferenceVolume.Streaming.cs:642-651: cameraPositionから同offsetを引いてcell空間へ。Omniがサンプリングだけに独自位置写像を追加すると公式streamingと不整合になるため、汎用position adapterだけでAPV全対応と呼ばない。
- URP ShaderLibrary/UniversalDOTSInstancing.hlsl:15-20,27-46: unity_LightmapST/Index/SHCoefficients metadataをロード。
- URP ShaderLibrary/GlobalIllumination.hlsl:46-72 SH normalWS評価、89/115 APV absolutePositionWS+normalWS+viewDir、153-169 DOTS arrayと通常textureの選択、173-199 Lightmap UVとdirectional normalWS、217以降GI分岐。
- Lightmap UVのRadial透視補正はAssets/Omni/Core/Editor/Manager/Hlsl/HlslRadialDepthRewrite.cs:109-115,146-156で生成。T/OmniManager/HlslSidecarMaterializerTests.cs:172-176,206に対応検査。並行OctaveStep作業の所有範囲なので本調査では変更しない。

### 照明資産の互換性

- L/OmniLightingSpace.cs:12-13 logicalOrigin/lightingSpaceRoot、L/OmniLightProbeSpace.cs:13 bakedSpaceRoot、両RequirementのexpectedBakedSpaceRoot(:13 / :11)がserialized field。
- Assets/Scenes/Terminal/TerminalScene.unity:25938,25951はbakedSpaceRoot/expectedBakedSpaceRootにfileID0を保存。nullは有効な既存契約であり未設定エラーへ変更しない。
- Assets/Omni/Core/Verification/Functions/Lighting/Lightmaps.unity:884-886にはRadial.Runtime::Omni.Lighting.OmniLightingSpaceおよびlogicalOrigin/lightingSpaceRoot参照が保存済み。他Lighting fixtureにも同Componentあり。
- 現行Lighting csでFormerlySerializedAs/MovedFromを未発見。型renameやassembly移動はfield rename対策だけで安全ではない。Component/.meta GUID/Scene参照/Assembly名を維持する。
- LightingはAssets/Omni/Core/Runtime/Radial.Runtime.asmdef（URP/Core参照）所属。BatchRenderingは独立Omni.BatchRendering.RuntimeがRadial.Runtimeを参照、Editorは両方参照。新asmdefを導入する必然性は本調査から得られない。
- shared VolumeProfile、LightmapSettings、既存bakeデータ、生成Shader property/keyword/metadataを「共通空間計算」と一緒に移さない。

## 5. Radialベイク、空間索引、生成物

| 定義元 / 実利用者 | 入力 → 出力、原点/基底 | 状態所有と寿命 | 無効値/失敗契約、CPU/GPU | 既存テスト |
| --- | --- | --- | --- | --- |
| `Runtime/Bake/RadialBakeBinding.cs:16,42` / RadialBaker、IndexedRendererCulling、FarFieldCache、CullingSystem | Scene Renderer配列 ↔ `BakeData.Entries`の同一index。位置変換ではない。 | Sceneローカル参照とBakeData参照。`RuntimeRevision`でSetData/Enable/Disable/Validateを識別。 | null配列は空配列、範囲外GetRendererはnull。SetDataはIndexedCulling通知とGlobal.MarkDirty。Scene/asset/GUIDとの対応を維持。GPU直接公開なし。 | RadialBakeSpatialIndexTests、RadialBakeMigrationTests。 |
| `Runtime/Rendering/Radial/BakeData.cs:15,18,77,138` / RadialBaker、SpatialQuery、stale検査 | Logical AABB、CameraRegionからの距離範囲、static/dynamic分類 → serialized rawラッパー/BVH。ワープ後の点を保存しない。 | ScriptableObject。schema=2、SceneGuid、settings、content hash、fingerprint、entry/group/node配列。 | 旧schema・fingerprint欠損はindex取得失敗。Bounds/Position/VectorのHasValueを検査。`MovedFrom(Omni.Bake.RadialBakeData)`があり、serialized field移行と型移行は別。 | BitStableIndex、SetData_WithSpatialIndex、旧schema FailOpen、LogicalRaw丸めを検査するmigration fixture。 |
| `Runtime/Bake/RadialBakeSpatialIndex.cs:177,650,659,684,726` / `Render/RadialIndexedRendererCulling.cs:167,310` | Logical world AABB群 →決定的BVH →候補entry ID。放射距離、view warp結果、Light rangeを同一視しない。 | asset配列はBakeData。validated contextはrefresh境界で生成。hot queryはbinding revisionと参照/個数を照合し既存bufferを再利用。 | Outsideだけ除外。Indeterminate・不明Boundsは可視候補。古いschema、不正fingerprint/構造/対応は**FailOpen**。非対応照明のFailClosedとは目的が違う。CPU索引でありGPU光源カリングそのものではない。 | 13個のTest methodを確認。安定tie-break、葉<=32、保守Bounds、旧schema/fingerprint/世代不一致、warmup後割当0の既存試験。今回NOT RUN。 |
| `Editor/Manager/RadialBaker.cs:484,538,544,690,1029,1134` / Editor明示ベイク、validator | `RenderPose`とmesh等 → Logical bounds、距離band、BVH、Scene内binding。 | Editor処理単位。既存assetを更新しScene/manifestへ接続する経路を持つ。 | raw位置/基底をhashしfloat Proxy未満の差を識別。全ベイクは資産/Scene変更を伴うため今回実行していない。Lightmappingを実装するクラスではない。 | ContentHash_DistinguishesDeltaBeyondFloatProxyPrecision、StaleCheck_DetectsDeltaBeyondFloatProxyPrecision等。 |
| `Runtime/Bake/RadialBakeLookup.cs:17` / FarFieldCache:342、CullingSystem:134 | loaded Scene → binding参照。数学変換ではない。 | 呼出しごとのScene root検索。 | Scene未load、binding/Dataなしはfalse。探索は配列取得を伴う。現行再利用先があり、汎用Spatial Coreへ移す理由にはしない。 | migration/culling周辺fixture。 |

上表の相対ソースは `Assets/Omni/` 配下です。法線・Plane・Ray・Boundsの非線形汎用変換は追加していません。既存Logical AABB処理とRadial射影下の保守cullingを、単純なアフィンBounds変換として統合しません。

**生成物のFact:** `Editor/Manager/OmniShaderGenerator.cs`、`HlslSidecarMaterializer`、`HlslRadialDepthRewrite`、`Converter/OmniShaderGraphInjector.cs` / MaterialConverterと、生成済み `Assets/Omni/Core/Radial/Universal Render Pipeline/` および `Assets/Radial/User/` は役割が異なります。GUID manifestの正本は `ProjectSettings/Omni/Generated.manifest.json`。BRG材質/Shaderはsidecar/manifest/元material参照から追跡します。

`HlslRadialDepthRewrite.cs:109-156` にはstatic/dynamic Lightmap UVのphysical clip-Wに基づく補間補正が存在します。現在のOctaveStep作業と直接重なるため、位置変換抽出の一部として変更しません。ShadowCaster/Metaは描画Camera基準のRadial warpを一律に入れる対象ではなく、physical空間の別pass契約です。MotionVectorsはcurrent/previous packetの履歴契約を持ちます。生成済みShaderだけの手修正、全Shader再生成は今回行っていません。

## 6. 同義の重複と意味が違う類似処理

| 分類 | 実例 | 判断 |
| --- | --- | --- |
| 同じ数値知識・依存所有の問題 | Phase01ではGlobalの単一判定/定数をProjectionContractが逆参照していた。Phase02で正本をProjectionContractへ移し、Globalの互換入口と実経路を委譲した。 | 数式の重複除去ではなく所有/依存方向の整理。値・float演算・失敗時のfar保持は維持する。 |
| CPU/GPUの対応実装 | RadialSettingsとRadialWarpNode/RadialInject。言語が違う同じ曲線・mode・順序の表現。 | 1クラス化ではなく式/単位/param/順序の契約とCPU/GPU一致試験を維持。 |
| 異義類似 | LightingSpaceのLogical差分→有限照明world、LightProbeSpaceのdisplay→bake、APV worldOffset。 | null Root、rotation/scale、入力精度、失敗契約が異なる。TransformPointの名前だけでは統合しない。 |
| 異義類似 | RenderPoseとDrawTransform、ViewSnapshotとGpuFrame。 | 物体のLogical姿勢、view状態、転送用有限packetという責務/寿命を維持する。 |
| 異義類似 | Lightmap/Probe/APVベイクとRadialBakeData/BVH。 | 前者は照明サンプリング、後者はLogical静的配置/描画候補索引。共有のBake serviceは作らない。 |
| 共通化しないpolicy | APV単一mapping、BRG Probe補間、Lightmap index/ST、GPU buffer、Editor生成/BuildGuard。 | 機能Adapter/Policyと状態所有を維持。数学だけの抽出には需要と契約一致の証拠が必要。 |

## 7. 3案の比較と採用を変える条件

| 案 | 実例と価値 | 変更範囲/リスク | 今回の判断 |
| --- | --- | --- | --- |
| A: 新Coreなし、既存API再利用と局所依存修正 | `RadialProjectionContract`へ純粋比率契約を置く。既存RenderPose/ViewSnapshot/DrawTransformを維持。 | 主にRuntime2ファイルと近接テスト。serialized/GPU layout/生成物変更不要。shared Globalファイルの並行編集だけ要注意。 | **採用し所有移動を適用済み。** |
| B: 既存型を基礎に共通空間計算を段階抽出 | Logical差分→finite境界、baked/display対応などを意味が一致する利用者にだけ抽出。 | null Root、基底、scale、SH方向、failureが一致する実利用者の証明が必要。LightingSpaceの未使用APIを先に新基盤化する危険。 | 保留。2つ以上の実利用者で同契約と不足テストを確認できれば再検討。APV制約を緩めない。 |
| C: 描画調停を先に分離し、その後共通化 | Globalのper-camera publication、Near同期、復元、履歴などを段階分離。 | 複数Camera/SceneView、BRG、reload、Shader globals、履歴への影響が広く、現在のOctaveStep/GPU診断と競合。partial分割だけでは成果にならない。 | 大きな分離は保留。Aの数値契約移動に加え、追加単位でCamera投影の保存・適用・復元だけを分離した。publication/culling/historyは維持。 |

再検討の条件: 複数の実利用者に同一の数値契約があり、その重複や逆依存による具体的な問題と必要な回帰証拠が示せることです。挙動変更やデータ移行が必要なら責務整理と分離します。将来のライト機能はその機能の要求と受入を先に定め、照明の異なる契約を無理に同型化しません。今回の計画には未実施の自動継続単位を残しません。

## 8. 実行した試験と保証範囲

Phase02の実行証拠は `TestResults/SpatialRefactor/Phase02-20260927/` 配下です。個別Unity試験は応答、results.xml、summary.jsonの日時・完全修飾名・件数で識別します。集計した58件とGPU 1件は別です。

| 実行 | 条件/証跡 | 結果と保証範囲 |
| --- | --- | --- |
| 移動前後PASS | `baseline/` と `candidate/` それぞれの `near-clip-culling/` 8件、`radial-far-clip/` 9件、`logical-projection/` 29件、`projection-contract/` 12件。 | 各58件、両方とも失敗/skipなし。既存の透視/正投影、自己中心/Observer、複数Camera、projection復元、View Scale feedbackと純粋数値境界を検証。追加契約のwarmup128回、計測4,096回でallocation 0 bytes。 |
| 移動前後GPU PASS | 前: `baseline/projection-gpu-lit-emission/` と `baseline/gpu/`。後: `candidate/projection-gpu/` と `candidate/gpu/`。各report.json、色/入力depth/入力normal/ID画像とbin。 | 320×180、DX12、所有Game Camera、native Renderer、generated Lit black metallic＋emission、near 1/far 500。Standard/Radialのnear赤2,916画素・far青2,970画素すべてでID/色/有限非背景raw depthの陽性を確認。同一mode反復のdepth一致、Standard/RadialのID coverage一致と既存色許容差を確認。移動前後4frameは色/depth/IDの全byte一致を要求して成功し、保存binのSHA-256も4組すべて一致。対象全体のShader/BRG/Player受入ではない。 |
| 移動前後PASS | `& ./Tools/LogicalMathCheck/Run.ps1`。`baseline/logical-math.log` / `candidate/logical-math.log`。 | 両方 `bits=128 fractional=32 checks=2241`、対象core演算100回のmanaged allocation=0 bytes。算術・丸め・parse/roundtripのオフライン確認であり描画性能ではない。 |
| 既存FAIL・変更対象外 | Phase01の `& ./Tools/Test-Logical128Migration.ps1`。`History/20260927-Phase01/logical128-migration-exit-verified.log` / `logical128-result.json`。 | `Checked=83307, Overflow=5, RoundedToZero=3`、終了code 1。責務移動前の資産で発生した表現可能性検査の失敗。保存/再ベイクは行わない。 |
| Phase03 PASS | `Phase03-20260927/candidate/brg-resident/`。Probe14、APV33、Validator23、BRG周辺64。 | 134/134、失敗/skipなし。CPU位置契約、Authoring/BuildGuard、状態解除/復帰、既存BRG管理回帰。基準129件中21失敗は試験Scene準備であり、helper修正後は全件assertまで実行成功。 |
| NOT RUN | SH方向、APV GPU/streaming、BVHの追加fixture、BRG backendの実Play往復、可視SceneView/Player、全Renderer/BRG経路、bake。 | Legacy backendの実Playは第1節の後続単位で前後各2往復成功。CPU契約・限定Camera・Legacy寿命試験から横断成功を主張しない。必要になった機能の独立した受入で扱う。 |
| NOT RUN | Editor/GameのCPU/GPU frame time、BRG/Burst/Jobs、SRP Batcher性能。 | 0-byte純粋処理の結果を描画loop全体のGC/性能へ一般化しない。 |

**原因未確定・本件外のUnlit観測:** production所有移動前の一時fixtureで、generated UnlitはStandardの赤/青平面を描画しましたが、Radialではnear赤の一部カラー欠損とfar青の不描画を観測しました。入力depthには面があり、near対象ID内部2,916画素のうち実色/非背景depthの同時陽性は728画素でした。証跡は `baseline/gpu-unlit-attempt/`。生成UnlitのDepthNormalsがPackage原本を使う事実からpass間depth不整合を疑っていますが、原因確定や本件の回帰とは扱いません。Shader修正、許容差緩和、他チャットのデカール原因認定は行っていません。

比較fixtureを既存generated Lit black metallic＋emissionへ変更したところ、移動前の全陽性条件が成立しました。この材質差はUnlit経路への依存を切り分ける観測であり、既存Shaderの原因確定や製品修正の完了を意味しません。失敗試行を成功基準の上書きで消さず、限定GPU比較は成立した同一fixture同士を使います。

**既存データ移行FAILの範囲:** `Assets/Radial/Bake/` 内5資産の旧 `m_BakedSettings.m_FarClip.m_Limbs` がchecker上で約1e30となり、現行128bit・小数32bitに収まりません。3件のrounded-to-zeroは位置未確定です。資産名とhashは `History/20260927-Phase01/legacy-bake-observations.json` に保存済みです。現行 `ScalarField.OnAfterDeserialize` / `IntRaw.FromLimbArray` の入力解釈と、checkerの表現可能性判定、実Unityでの再保存結果を混同しません。本移行はこれらの資産を再保存・再ベイクしません。

## 9. Phase01〜04の最終結果と保留事項

- Fact: 投影数値契約の正本を既存 `RadialProjectionContract` へ移し、管理クラスへの逆依存を解消しました。旧窓口・実利用者・数値挙動を維持するcharacterizationと実Camera回帰、限定GPUの移動前後一致を確認しました。
- Fact: Logical/Radial、照明/Probe/APV、Lightmap、BakeData/BVH、生成経路の役割は引き続き分離しています。`OmniAdaptiveProbeVolumeSpaceValidator` という独立型は未発見で、APV検証はContract、Authoring、BuildGuard等が分担します。存在しない型を補う変更は行っていません。
- Invariant/Guardrail: Logical raw、空間/単位/順序、失敗契約、serialized/GUID、Shader生成元、Camera/frame別所有を維持します。Charterの制約は緩めません。
- 未確認: 旧資産の実serializer挙動、回転するLegacy ProbeのSH方向の期待仕様、APV/Lightmapの横断受入、描画loop性能、Unlit観測の原因。これらを本件の受入から推定しません。
- 受入完了: Phase02の投影数値契約所有移動とPhase03の照明位置契約回帰をそれぞれコミットしました。Phase04で現行sourceと保存証跡を再照合し、診断用cullingと実行時投影経路を文書上も区別しました。4,094対象ファイルに追加変更はなく、試験再実行は不要と判断しました。
- 保留: 新Core、照明変換の共通化、Logical/Globalや描画調停の大きな分離は、具体的な需要と独立した回帰基準が得られるまで行いません。SH方向・APV GPU等の未実行項目は、今回の限定受入で成功へ読み替えません。

当初Phase01〜04の「調査 → 最小の実移行 → 必要性の確認 → 最終検収」は完了しました。後続のCamera投影状態、Settings転写、Logical階層通知、proxy分類通知の所有分離も、第1節の追加単位として完了しています。`NextTask.md` には残る候補の保留理由と再開条件を記録します。照明機能全体や将来ライト機能が完成したとの意味ではありません。
