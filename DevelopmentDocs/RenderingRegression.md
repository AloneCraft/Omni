# Omni 描画統合回帰

## 対象と不変条件

統合回帰の入口は `Assets/Developer/Verification/Core/Hub.unity` です。D01 の scene asset を `AssetDatabase.MoveAsset` で改名したため、GUID `9c6e71f900efcce4caab014b5f5cee0a` は維持されています。

- 対象 Renderer は Forward / Forward+ です。Deferred、Deferred+、GBuffer は `Unsupported` として拒否し、Forward fallback を合格にしません。
- 基準解像度は 1280x720、固定刻みは 1/60 秒、既定 MSAA は 1、Jitter は無効です。
- Case、Preset、Mask、時計、結果状態は `Assets/Developer/Verification/Core/Runtime/RenderingRegressionContracts.cs` を正本とします。
- 結果状態は `Passed / Failed / Unsupported / NotApplicable / NotRun / ExpectedDiagnosticMismatch` を区別します。`Unsupported` と `NotRun` を成功件数へ含めません。
- Renderer A/B は Case ごとに Forward→Forward+ を隣接実行し、2枚目では時計、VFX generation、particle slotを再初期化しません。診断 A/B は同じ採点時刻で A を全機能有効、B を選択機能だけ無効にします。診断は動的 global bitmask であり、Shader variant を組合せ数だけ生成しません。
- 診断 global は controller 無効化時に元の値へ復元します。
- 動的 Mask の実効対応は現時点で Geometry、Depth write、Decal projector、Object MotionVectors、VFX MotionVectors です。定数だけ存在して HLSL 分岐が未接続の Normals、Lighting、Shadow、Decal receiver、VFX Output 個別ビットは要求値に残しても実効値から除外し、対応済みと表示しません。
- Shader生成・HLSL構造契約と実描画回帰の所有境界は [Forward Shader テスト責務](Plans/0.1.0/ForwardShaderTestOwnership.md) を正本とします。既存GPUテストは対応Caseの実合格まで削除しません。

## Scene

| Scene | 用途 |
| --- | --- |
| `Hub` | D01 の巨大三角形・交差条件、共通 Fixture、Light/Decal、実 VFX、ECS→Omni BRG を統合する Runtime 入口 |
| `Omni_EditorSceneView` | 共通 Fixture を使う Scene View、Selection、Picking、Gizmo、複数 View の入口 |
| [Omni_Performance](../Assets/Developer/Verification/Integration/Fixtures/Performance/Omni_Performance.unity) | 同じ Fixture / VFX / ECS 経路を使う開発用の負荷計測入口 |
| `Isolation/Omni_Test_VfxDecal` | VFX-012 URP Lit Decalだけを開く短時間調査Scene |
| `Isolation/Omni_Test_ScaleProjection` | SCL-001とLogical camera配置を開く短時間調査Scene |
| `Isolation/Omni_Test_RenderBuffers` | BUF-001のPass／補助buffer調査Scene |
| `Isolation/Omni_Test_EcsVfxHistory` | ECS-002の固定時計・generation・履歴調査Scene |

`Assets/Developer/Verification/Core/Generated/Prefabs/RenderingRegressionFixture.prefab` は基準球の直径および基準 Box の最大辺長を D とする共通 Fixture です。Particle System、1 bone の実 Skinned Mesh、有限な 8×2×8 の TerrainData を専用子 Fixture として分離しています。これらの存在・参照契約は自動検証しますが、変形軌道・Terrain layer・画像採点はまだ `NotRun` です。Decal Projector の子 Fixture と照明 Fixture の Projector は、URP の Decal Graph（package 内の資産を GUID で参照）へ Omni が生成した模様（中央の円だけ不透明）を割り当てた `RenderingRegression_Decal.mat` を使います。URP 既定の `Decal.mat` は投影範囲の全面を白く塗り、同じ範囲に置く VFX などの色を上書きするため使いません。DEC-001〜003 は描画の証跡を記録しますが、Decal の見た目の期待値を測らないため `NotRun` です。Decal の投影位置と OctaveStep 不変性は `Fixtures/RenderingCoverage/Decal.unity` の専用テスト（`run-decal-verification-tests`）で判定します。

## スケールと Case

6つの代表スケールは S0=100 nm、S1=1 m、S2=1 km、S3=地球直径、S4=1光年、S5=930億光年の直径です。値は文字列から `Omni.Logical.Scalar` へ変換し、巨大な絶対座標を先に `float` 化しません。

固定 Case ID は DEP 5件、SHD 3件、DEC 3件、BUF 2件、MOT 4件、ALP 2件、LIT 2件、SCL 3件、VFX 12件、ECS 2件、CAM 3件、ED 4件の計45件です。各 Case は固有 title、Fixture ID、固定軌道 ID、比較方式、適用 Pass、適用 Output、Smoke/Regression/Extended/Performance 所属、許容値を保持します。画像 evaluator が未実行の Capture は `NotRun` のまま保存します。未測定値はゼロではなく `NaN` と availability flag で記録します。

## Case の期待

各 Case は「何が見えれば合格か」を `expectation`（英語。`RenderingRegressionCase.expectation`）として持ち、Panel は Case 選択欄の直下に言語に合わせて表示します（日本語は `OmniVerificationUiText` の `s_CaseExpectations`。キーは英語文）。結果 JSON の各 Case にも `expectation` を載せます。英語文を変えたら日本語と下の表を揃えます（`OmniVerificationUiTextTests` が日本語の有無を検査します）。

| Case | 題名 | 期待 |
| --- | --- | --- |
| DEP-001 | 交差する面 | 交差する面の交線が、計算した位置にあり、途切れや段差が出ないはず。 |
| DEP-002 | 巨大な三角形 | 巨大な三角形が、穴や点滅なしに、正しい深度と輪郭で描かれるはず。 |
| DEP-003 | 分割数の違いの比較 | 同じ面を粗い分割と細かい分割で描いても、深度が一致するはず。 |
| DEP-004 | 細長い形状 | 細長い形状が、カメラを横へ動かしても全長にわたって正しい深度のままのはず。 |
| DEP-005 | 目・近・遠の境界 | 目・近・遠・線形/対数の境界をまたぐ面が、跳ばずに期待した画面位置に出るはず。 |
| SHD-001 | 天井と梁の影の安定 | カメラと遮蔽物が動いても、天井と梁の影がちらつきや光漏れなく安定するはず。 |
| SHD-002 | 平行光・点光源・スポットの影 | 平行光・点光源・スポットの影が、それぞれ受け面の正しい位置と形に落ちるはず。 |
| SHD-003 | カスケード境界の受け面 | 受け面がカスケード境界をまたいでも、影に継ぎ目やずれが出ないはず。 |
| DEC-001 | Decalの色 | Decalの色が、投影体積の内側の面にだけ出て、投影体積の動きに付いてくるはず。 |
| DEC-002 | Decalの法線 | Decalの法線が、投影体積の内側の面の陰影を変え、基準の法線と一致するはず。 |
| DEC-003 | Decalの材質の値 | Decalの材質に設定した値が、投影体積の内側の面に反映されるはず。 |
| BUF-001 | 深度と法線バッファの一致 | 深度と法線のバッファが、色の画像と同じ物体の位置・輪郭になるはず。 |
| BUF-002 | SSAOの深度と法線 | SSAOが、隅や接触部だけを暗くし、物体のまわりに輪が出ないはず。 |
| MOT-001 | 回転・停止・回転 | 回転中はモーションベクトルが回転を示し、停止中はゼロになるはず。 |
| MOT-002 | 移動・停止 | 移動中はモーションベクトルが移動を示し、停止中はゼロになるはず。 |
| MOT-003 | カメラと物体の動き | カメラの動きと物体の動きがそれぞれのモーションベクトルを作り、動くカメラから見た静止物にもベクトルが出るはず。 |
| MOT-004 | 実行中の設定の切替 | 実行中に圧縮のモードを切り替えても、その1コマだけの偽のモーションベクトルが出ないはず。 |
| ALP-001 | アルファクリップの一致 | アルファクリップの縁が、色・深度・法線・影・モーションのどのパスでも同じ位置になるはず。 |
| ALP-002 | 半透明の並び順 | カメラが半透明の層を通り抜けても、層がカメラからの距離順に並んだままのはず。 |
| LIT-001 | ライトの範囲と減衰 | ライトが物理的な距離で、範囲ちょうどまで届き、なめらかに消えるはず。 |
| LIT-002 | 法線・接線・不均一スケール | 回転と不均一スケールをかけた面でも、法線と接線が正しいまま照明されるはず。 |
| SCL-001 | 代表的な6つのスケール | 基準の物体が、6つのどのスケールでも同じ見た目（画面上の大きさと陰影）になるはず。 |
| SCL-002 | 論理近距離の限界 | 論理近距離より手前の物は切られ、それより奥は限界で跳ばずに同じ位置に留まるはず。 |
| SCL-003 | 階層・回転・不均一スケール | 回転と不均一スケールをかけた子が、親に対して正しい位置に留まるはず。 |
| VFX-001 | 板・ビルボード | アンカーのまわりに板の粒子の群れが、どれもカメラへ向いて描かれ、カメラを回しても形を保つはず。 |
| VFX-002 | メッシュのパーティクル | メッシュの粒子が、カメラを回しても中身の詰まった正しい陰影のメッシュとして描かれるはず。 |
| VFX-003 | パーティクルの帯 | 帯が、動く発生源に沿って途切れない1本のリボンとして描かれるはず。 |
| VFX-004 | Shader Graphの出力 | Shader Graph出力の粒子が、ピンクや描画抜けではなく、Graphの見た目で描かれるはず。 |
| VFX-005 | 照明を受けるパーティクルの影 | 照明を受けるメッシュの粒子の明るい面が、回る光源に付いて動き、受け面があれば影を落とすはず。 |
| VFX-006 | ソフトパーティクル（深度で薄める） | ソフトパーティクルが、受け面から薄める距離の半分だけ手前の所で、約半分の透明度（青の上の緑が半々）になるはず。 |
| VFX-007 | パーティクルのモーションベクトル | 動く粒子にはモーションベクトルが出て、止まると出なくなるはず。 |
| VFX-008 | 発生・消滅・枠の再利用 | 巻き戻すと同じseedから同じ粒子が再現され、再利用した枠に古い粒子が残らないはず。 |
| VFX-009 | ローカル／ワールド空間の計算 | ローカル空間の粒子は発生源と一緒に動き、ワールド空間の粒子は置き去りになり、大きさは同じになるはず。 |
| VFX-010 | 論理アンカーの変更 | 論理アンカーが飛んでも、粒子の配置が保たれ、跳びや伸びが出ないはず。 |
| VFX-011 | 画面外からの復帰・カリング・並び順 | 画面の外へ出て戻った粒子が、欠けずに正しい描画順で再び現れるはず。 |
| VFX-012 | URP Lit のDecalパーティクル | Decalの粒子が、球の表面にだけ色を載せ、投影の動きに付いてくるはず。 |
| ECS-001 | MonoBehaviourとECS→Omni BRGの比較 | ECSからOmni BRGで描いた物体が、GameObject版と同じ位置・大きさ・陰影になるはず。 |
| ECS-002 | MonoBehaviourとECS+VFXの比較 | ECSで動かしたVFXが、MonoBehaviour版と同じ粒子を同じコマで再現し、履歴は世代が変わったときだけ初期化されるはず。 |
| CAM-001 | 標準カメラとOmniカメラの共存 | 標準カメラとOmniカメラがそれぞれ自分の絵を描き、互いに状態が漏れないはず。 |
| CAM-002 | RenderTextureのカメラ | RenderTextureのカメラが、主カメラから見えるのと同じ正しい絵を撮るはず。 |
| CAM-003 | カメラの順序と状態の漏れ | カメラA、B、Aの順に描いても、Aの絵が2回とも同じになるはず。 |
| ED-001 | Scene Viewの探索の有無 | Scene Viewの探索を入り切りしても、物体が動いたり見た目が変わったりしないはず。 |
| ED-002 | 外部の観察者 | 外部の観察者が、観察者の位置から同じSceneを映すはず。 |
| ED-003 | 選択・ピッキング・ギズモ | OSの実入力で物体をクリックすると、その物体が選択され、ギズモがその上に出るはず。 |
| ED-004 | 複数のScene View | 複数のScene Viewを切り替えても、それぞれの状態が保たれるはず。 |

粒子数: VFX の Case を選ぶと、Case ごとの既定の粒子数（`defaultParticleCount`）を VFX fixture の `ParticleCount` へ書きます。Panel の「粒子数」スライダー（1〜1,024）で変えると、巻き戻して作り直します。Suite は従来どおり自分の件数（Smoke は 1）で上書きします。Editor の自動化は `Invoke-OmniOpenEditorCommand.ps1 -Command rendering-regression-case:<ID>`（Case を選ぶ）と `rendering-regression-particles:<件数>`（粒子数を変えて巻き戻す）で同じ入口を使い、どちらも選んだ後の粒子数（と Case の期待）を応答に含めます。

## VFX Graph

`Assets/Developer/Verification/Core/Generated/VFX/` の6つの `.vfx` は Omni が作った fixture です。VFX Graph package の標準の Context・Block・Operator と、URP が提供する出力だけで組み、package の Template や `Samples~` は複製しません。開発環境の `author-rendering-regression-vfx-fixtures`（`RenderingRegressionVfxFixtureAuthoring`。組み立ては製品の `VfxGraphAuthoring`／`VfxGraphBuilder`）が作り、生成物をコミットします。購入者の環境では作り直さず、`RenderingRegressionSceneBuilder` はコミット済みの fixture を読んで、公開プロパティと依存（取り込んだサンプル資産に依存しないこと）を検証するだけです。

全 fixture は、bridge が Case ごとに設定する公開プロパティ `ParticleCount`（uint、容量 100,000）、`ParticleSize`、`EmitterRange`（float）を持ちます。1回の Burst で `ParticleCount` 個を出し、半径 `EmitterRange` の球の内側に置き、大きさを `ParticleSize` にします。寿命は付けません。bridge は Effect を粒子寸法へ縮尺する（LitDecal と SoftParticle は直径 D）ので、Graph の1単位が粒子寸法になります。

| Profile | 出力 | 内容 |
| --- | --- | --- |
| VFX_Quad | Unlit Quad（`VFXPlanarPrimitiveOutput`） | 不透明、Motion Vectors、Local 空間 |
| VFX_Mesh | URP Lit Mesh ×2 | Local 空間と World 空間のシステムを1つずつ持ち、影を落とす。World 側は Effect の縮尺を大きさに掛け、Local 側と同じ大きさにする |
| VFX_Strip | Unlit Strip と URP Lit Strip | 1本の Strip（`ParticleCount`×16 個の粒子） |
| VFX_ShaderGraph | ShaderGraph 出力 | VFX Graph package 既定の `VFXDefault.shadergraph` を GUID で参照し、出力側で Surface を不透明にする |
| VFX_LitDecal | URP Decal | Graph 原点の単位球（Skinned Mesh の受け面）の周りへ投影する |
| VFX_SoftParticle | Unlit Quad ×2 | 不透明な受け面（青、一辺 4×`EmitterRange`）と、その手前 0.5 単位に soft particle の粒子（緑、Alpha、`useSoftParticle`）を固定位置に置き、どちらもカメラ面に正対させる。公開プロパティ `SoftParticleFadeDistance` を bridge が Effect の縮尺×1 単位に設定する |

VFX-006（Soft particle/depth fade）は `VFX_SoftParticle` を撮り、色の比較で採点します。深度差は薄める距離のちょうど半分なので、VFX Graph の `VFXGetSoftParticleFade`（深度差÷薄める距離を saturate して smoothstep）により粒子の不透明度は 0.5 になります。Controller は撮影の緑の割合 g/(g+b) の最大値（粒子の中心）を測り、期待値（カメラの向きと Effect の向きから求めた深度差で計算）との差を許容差 0.05 で判定します（`RenderingRegressionSoftParticleFixture`）。赤を含む画素は別の fixture（Hub では受け面に投影される Decal の模様）なので読みません。受け面が無いか soft particle が効かなければ不透明度は 1 になり、粒子が描かれなければ 0 になるので、どちらも不合格です。Radial では粒子と受け面の深度がどちらも写像後の空間にあります。写像が Smooth Log（S = 1）だけになり線形の範囲が無くなったので、写像後の深度差が物理の深度差と一致するとは限りません（以前の「P-STD の縮尺は線形の範囲なので一致する」は ThresholdLinearLog の前提で、Smooth Log での再確認は未実施）。薄める距離が物理と写像後のどちらの単位になるべきかは、まだ決めていません。Shader の動的診断マスク（`_OmniRadialDiagnosticMask`、`RenderingRegressionSupportPolicy.DynamicDiagnosticFeatures`）には `VfxSoftParticle` が入っていないので、soft particle を切り替えた A/B 比較はしていません。

Case の件数が 1 のときは、大きさ 0.05D の粒子が1個だけ写ります（撮影では数画素）。VFX の Case は「前景 1 画素以上」で判定しているので、見た目の妥当性はまだ採点していません。（原因の切り分け、2026-10-18: 粒子が写らなかったのではなく、Effect の縮尺 0.05D の粒子 1 個を、カメラが 16D 離れて撮るため、約 1 画素の点になっていた。Radial 版の VFX は描かれており、粒子の暫定停止（`cbc3192c`）は無関係。2 個以上のときは粒子の大きさ 0.4D・発生範囲は個数の立方根に比例（`RenderingRegressionEcsVfxBridge.CalculateReadableParticleLayout`）で写す。Suite の 1 個は従来どおり。）

VFX の Case の Renderer A/B（Forward ↔ Forward+）は、両方が同じ誤った位置で照明しても一致します。照明が物理位置で計算されているか（Lit の出力）は、出力ごとの Module Scene（`Fixtures/Vfx/Modules`、`VfxModuleVerification`）で確かめます。
- 近い群: 標準と Radial の画像を比べる（写像は視線の向きを保つので、照明が物理位置で計算されていれば、違うのは深度だけ）。
- 遠い群: 同じ場所に置いた URP Lit／Unlit の参照メッシュと、形と明るさを比べる。

VFX の Radial のパッチ（patch schema 7）は、取り込みのたびに `RadialVfxImportHook` が当てます（`RadialGenerator.md` の VFX Graph の節）。生成物のファイルと manifest はありません。VFX の前フレーム位置は VFX template が展開した `previousElementToVFX` と previous object matrix を使い、前 Camera の Radial curve / eye / origin / view / VP で再投影します。Renderer と Camera の組ごとに現在／前の precise Logical anchor と basis を保持し、初回または履歴無効時だけ現在値を前値として扱います。

統合 Fixture の VFX 6資産は、描画に使われる全てのシェーダーがパッチ済みであることを `VfxFixtures_RenderWithRadialPatchedShaders` で確かめます（パッチの無い VFX のシェーダーは Properties を公開しないので、目印 `_OmniRadialVfxPatched` の有無で判別できる）。

## ECS → Omni BRG

`OmniVerification.Ecs` assembly は Entities の実 `Entity` と `SystemBase` を使います。通常 Geometry の GameObject / MeshRenderer は生成しません。

- Entity: 現在/前の Logical position と basis、親 Entity、stable ID、generation、Mesh/Material ID。
- System: 共通固定時計から Logical pose を更新し、親位置を Logical 演算で合成。
- Driver: Camera の `ViewSnapshot.WarpCenter` との差を `DrawTransform` で mantissa/exponent packet 化し、Camera ごとの Omni BRG RawBuffer へ渡す。
- Resident slot: stable ID を1始まり slotへ対応させ、0は BRG sentinel として予約。
- GPU record: 128 byte。現在/前の相対位置と basis を保持する。

Logical Bounds provider は Camera の Logical near/far と各 Entity の半径から visible packet を作ります。検証 Shader は Forward、DepthOnly、DepthNormals、MotionVectors を持ちます。ShadowCaster と物理 Lighting Data を供給する Lit 経路は未接続で、これらを合格扱いしません。これは Entities Graphics ではありません。Entities Graphics 対応は `RENDER-EG-001` のまま継続します。

## VFX Hybrid

`OmniVerification.Vfx` は VFX Graph 固有依存を本体・ECS BRG assembly から分離します。`RenderingRegressionEcsVfxBridge` は独自 World の実 Entity/System に現在/前 Logical anchor、固定時刻、step、seed、generation、履歴有効性を保持し、`EcsVfxHybrid` 選択時だけ VisualEffect を固定 step で手動 simulation します。`VfxMonoBehaviour` 選択時は同じ6つの VisualEffect を通常更新へ戻します。両経路は同じ Controller 時計と seed を使い、Entities Graphics とは表示・結果上も区別します。

## Package 解決の事実

計画時の導入候補は Entities 1.4.8 でしたが、現在のUnity 6000.6.x（6000.6.0f1〜6000.6.4f1で確認）ではPackage Managerが組み込みpackage `com.unity.entities 6.6.0`へ解決します。`manifest.json`とlockは実際に使用される6.6.0へ揃え、URPとVFX Graphは17.6.0を使用しています。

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

`generate-radial-vfx` は現在ロード中の Scene が参照する VFX のうち、パッチの無い資産を取り込み直します。対象 Scene が開かれていない場合の `ready=0/0` は統合 Fixture のパッチ済みを意味しません。統合回帰では上記の専用コマンド（`generate-rendering-regression-vfx`）を使い、6/6 を要求します。

Capture は同じ Run ID のディレクトリへ 1280×720 の線形色、実URP Depth、DepthNormals、MotionVectorsのAsyncGPUReadback PNG、Forward／Forward+絶対差分PNG、各bufferの取得可否・対象sample数、JSON、JUnit互換XMLを保存します。描画サンプル数は「背景だけではない」ことの前提証拠であり、期待値との一致とは別に判定します。BUFとALP-001は線形色またはDepthの対象領域を基準に、内部のPass不整合と固定1 px境界帯の差を別々に採点します。SCL SmokeはDで正規化したLogical配置とCamera FOVから期待画面点を独立算出し、最寄りの前景連結成分重心を1 px許容で比較します。DEP-001 SmokeはLogical ray-plane交差で前面を求め、赤／青Materialをtarget IDとして既知画面点の前後関係を判定します。未測定値は標準JSONの`null`と各availability flagで表し、ゼロ誤差へ変換しません。

Editor の結果は `git rev-parse HEAD` と `git status --porcelain` を取得し、revision、取得可否、dirty 状態を分離します。Player で Git 情報を取得できない場合は `gitStateAvailable=false` とし、clean と誤認しません。

UI Toolkit panel で Case / Preset を選択し、Play、Pause、Rewind、Step、A、B、Capture を操作します。Capture のJSON/XMLは Editor では `Logs/OmniRenderingRegression/<RunId>/`、Player では `Application.persistentDataPath/OmniRenderingRegression/<RunId>/` に保存します。Windows PlayerはRun終了時に未完了または失敗があれば終了コード1、全項目が合格なら0を返します。

Panel の表示（2026-10-08）: 検証の対象を隠さないよう、UI は普段は画面左上の小さなタブ（「≡ 操作」）に畳み、マウスを乗せると左から幅 440（基準 1280×720）のパネルが滑り出て、離れて 0.6 秒で畳みます（「固定」で開いたまま、ドロップダウンの一覧が開いている間は畳まない）。描画回帰の操作は、同じ Scene の共通操作パネル（`OmniVerificationSceneControls`）へ欄として入ります（`AddSection`）。共通操作パネルが無い Scene だけ、回帰パネルが自前で左端に出ます。照明の Hub と APV の IMGUI の補助パネルは右上です（`OmniVerificationUiVisibility.BeginRightImguiArea`）。各操作の説明はマウスを乗せたときに出し、ドロップダウンは開くと一覧が幅 600 まで広がります。H キーで全ての検証 UI を隠す／出す。自由飛行（右ドラッグ）で付いた回転は Play 中に残るので、Home キーか「視点を戻す」で Play 開始時の姿勢へ戻します。描画回帰では Case を切り替えたときにもカメラの回転を無回転へ戻します（撮影と期待位置の前提）。パネルの上で右ボタンを押し始めた場合は視点を動かしません。文言は実行環境の言語が日本語なら日本語、それ以外は英語です（Editor では Omni の表示言語に従う。Scene View のオーバーレイも同じ）。撮影は画面のカメラの targetTexture を差し替えて描くので、画面の UI は写りません。

## 現在の保証境界

契約テストは Case/scale/mask/status、Deferred/GBuffer拒否、Camera実使用Rendererの照合、実 Entity/System 更新、BRG record stride、Scene/Prefab/VFX参照、D01 GUID、検証用manifest所有境界、4つのIsolation Scene、A/B隣接順、Windows command lineとWebGPU URLによるSuite／Case選択、標準JSONの未測定値表現、VFX MotionVectors生成、Depth／Normals coverage採点を検証します。2026-09-17にUnity `6000.6.0f1`で統合契約`71/71`、VFX生成`5/5 Ready`、generated shader error `0`を確認しました。

Windows Standalone D3D12 の Smoke は 2026-10-09 に Unity `6000.6.4f1` で実行し、20 件中 18 件合格でした（Run `20261008-211353-387Z`。不合格は VFX-012 の Forward／Forward+ で、色の誤差 0.0239 が許容 0.01 を超える既知の影の残差。`CurrentWork.md` の RENDER-FWD-LIGHT-001）。6.6へ移植後のEditor D3D12 Smoke、Chrome WebGPUの実描画受入は`NotRun`です。6.5で取得したRun IDは6.6の合格証拠へ流用しません。6.6のRuntime結果JSON/XML/PNGが同じRun IDで揃うまで、必須環境は合格扱いにしません。

Suite 所属と決定的な Smoke/Regression/Extended/Performance 実行要求行列、および行列を順次消化する Editor/Player 共通 Runner は実装済みです。Smoke は Forward/Forward+、nano/max、必須VFX、ECSを含み、Performance は1/100/1,000/10,000/100,000を保持します。性能測定は120 frameをウォームアップし、続く1,000 frameから中央値とp95を保存します。取得できない指標は availability flag で区別します。Camera が実際に使用する Renderer instance と公開 `rendererDataList` を対応付け、要求 Forward/Forward+ と設定・実モードを照合します。Windowsはcommand line、WebGPUはURL queryでSuiteとCaseを限定できます。

独立期待値は Logical ray-plane/ray-triangle/ray-AABB を実装し、`10^20 m` 級の絶対平行移動でも float 化せず交差距離・位置を維持します。線形色、実Depth、DepthNormals、MotionVectorsの専用RenderTargetとAsyncGPUReadback、buffer画像・取得可否・sample数の保存、BUF／ALPの内部領域と1 px境界帯のcoverage採点は実装済みです。`Omni/RadialGlobalLit`と必須VFX出力はMotionVectors経路へ接続されています。位置復元buffer、専用対象ID buffer、MotionVectorsの独立期待画面変位、法線角度、SHD／DEC／LITの同一Logical表面点採点、Lit／Shadow付きECS BRGは未完了です。WebGPUの6.6実機再受入、全Regression／Extended、Shadow/Cookie、SSAO、VFX Bounds/Culling/Sorting、実負荷性能も未実行です。未実行は`NotRun`、API／Outputが利用不能なら`Unsupported`として保持するため、全計画はまだ完了扱いにしません。
