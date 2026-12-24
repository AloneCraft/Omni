# Radial Shader Generator

## 目的

Radial Generatorは、Unity Shader、ShaderGraph、MaterialをOmni Radial描画へ接続します。変換後の見た目だけでなく、source asset、sidecar、manifest、Material参照、生成Shaderのpass契約を一貫して維持します。

## シェーダー別に変換を追う

[シェーダーの変換を試す](../Documentation/Shared/Interactive/shader-conversion/index.html)で名前と Pass を選ぶと、元の URP から写した行と Omni の生成物の抜粋を照合できます。標準 ShaderLab の対象は URP 17.6.0 の保証表にある 17 本です。Graph はブロックと追加ノード、VFX は出力系統のフックを示します。索引に載っていることと、保証表に該当することは別々に判断します。

生成する ShaderLab と HLSL では、追加した行に `// Added in Omni <version>: <reason>`、削除した元の行を無効化したコメントに `// Removed in Omni <version>: <reason>` を付けます。版は変更を導入した Omni の版です。未公開の変更は `Unreleased` と表示し、配布版が確定した時点でルール側の版を更新して再生成します。継続マクロなど行末の注釈が構文に干渉する箇所では、注釈を直前に置きます。

教材を更新するときは、解決済み URP の元ファイルと、その版で生成された `Assets/Radial` の同じ Pass を照合します。図の単純な対数化は、契約を一つ外した説明用の条件です。Lit の図では、球面のサンプルと点光源の位置を使って距離減衰を比べます。Unity 画像の点光源プリセットは `Lighting_Forward` のカメラ・球・光源の相対配置と範囲を使用します。画像は固定視点で、図は他の光源・影・鏡面反射を省いています。

撮影の根拠は `Logs/ExampleComparison` にある `Shader_03_Lit/Capture-20261118-024805`、`Lighting_Forward/Capture-20261118-063821`、`Decal_CheckerFootprint/Capture-20261118-161056` の `result.txt` と標準・対数 PNG です。撮影を入れ替えるときは同じ回の二枚を使い、両方に対象が描かれていることと、比較条件を確認します。
## 正本と生成物

- source Shader、ShaderGraph、Material、Scene参照がauthoring正本です。
- generated Shader、sidecar、generated Materialは派生物です。派生物だけを直接修正する前に、generator、manifest、変換規約を確認します。
- 対数シェーダーの不具合を再現したら、最初の修正実験では対象の生成済み Shader または生成 HLSL を一時的に直接編集します。同じ描画条件で修正前後を比較し、仮説を裏づける結果を得てから、同じ修正を変換器に反映します。正規の生成経路で実験用の編集を置き換え、同じ再現手順で症状の解消を確認します。
- 再生成後もGUID、Scene・Prefab参照、RenderQueue、Keywords、Pass、Propertiesを保持します。保持できない変換は成功扱いにしません。
- Smooth Log への移行では、旧線形半径と旧放射スケールの値を現行 Shader の材質プロパティから取り除きます。Shader Graph は注入器が追加した旧設定を差し替えます。旧形式で生成済みの資産は、同梱プロファイルを更新し、生成元から同じ GUID で再生成します。
- source解決、生成先、manifest、Material適用の責務を別々に扱い、片方の成功だけで全変換成功を主張しません。
- GUID manifestの正本は`ProjectSettings/Omni/Generated.manifest.json`です。既存の`Assets/Radial/Generated.manifest.json`は新正本が無い初回だけ読み、以後は書き込みません。補助メタデータ保存の保留と、生成トランザクションに必須の保存失敗を区別します。

### 固定機能フォントの透視補間

開発用変換器の `TranslateKnownUrpFont` は、対応する固定機能フォントの頂点で
`OmniRadialInvariantDepthPosition(positionOS).w` を使い、`(u r, v r, r)` を単一の TEXCOORD0 に渡します。
フラグメントで xy を z で割った後にアルファをサンプルします。
対象は既存の全文一致による変換に限ります。透明合成、ZWrite、クリップ座標、Picking は従来どおりです。

物理 W を p、描画用 W を m、画面の重心座標を λ とします。
`r = k m/p` のとき、`Σ(λ A r/m) / Σ(λ r/m) = Σ(λ A/p) / Σ(λ/p)` です。
頂点間で共通の正の係数 k は消えます。放射倍率を物体原点で正規化するため、
巨大な絶対位置を Unity の float へ戻さずにこの係数を表せます。
既存の深度関数が重み 1 を返す正投影、剛体アンカー、視点が原点からずれた経路などでは元の UV 補間が残ります。
対数倍率の差が既存の制限範囲を超える場合はこの等式による完全復元を保証しません。

`OmniShaderPipelineValidatorTests` でフォントの変換と透視補間を確認します。
GPU 試験は RGBA32F に物理 W、描画用 W、補正、逆比の各描画結果を順に記録し、
中心画素の値と微分を検査します。出力は `TestResults/PerspectiveWeight/*.jsonl` です。
この試験は制御した三角形の比較で、実シーンの UV や深度の直接読み出しとは区別します。
配布物への反映には版別変換器の再製造が必要です。

## 生成物の管理（2026-09-29〜）

- この開発リポジトリでは、`Assets/Radial`（生成Shader、生成・管理Material、Scene BRG sidecar、Bake、Materialの対応表）をバージョン管理しません（`.gitignore`）。フォルダごと消して再生成を確かめられるようにするためです。統合切替が必要に応じて作り直します。**GUID台帳`ProjectSettings/Omni/Generated.manifest.json`はバージョン管理します**（2026-10-18から）。台帳が生成物のパスごとにGUIDを記録し、再生成の前に`.meta`を書いてGUIDを固定するので、対数状態で保存した`.mat`／`.unity`をコミットしても、別のcloneで参照が切れません。購入者にも、生成物を参照するSceneがある場合にmanifestをバージョン管理へ含めるよう勧めています（`Assets/Omni/Core/Documentation/README.md`、`ShaderAndMaterialWorkflow.md`）。
- デモと検証のScene・Prefab・Materialの既定は、元の資産だけを参照する標準状態の保存です。対数へ切り替えて書き換わった`.mat`／`.unity`はコミットしてかまいません。追跡中の資産が生成物を参照してよいのは、その参照先のGUIDが追跡中のGUID台帳に載っているときだけで、`GeneratedShaderReferenceTests`が確かめます（`report-scene-references`（`Verification.md`）は、ロード済みSceneの生成物への参照を数えます）。
- 全体切替は設計上、追跡中の元データ（`.mat`／`.unity`）を書き換えて保存するので、適用中はgitの差分になります。保存を止める方式は採りません（Domain ReloadでMaterialがディスクから読み直されて対数が解け、台帳だけが適用済みのまま食い違うため）。代わりに、開発リポジトリ（`OMNI_DEVELOPMENT`）では切替の前に確認ダイアログを出し、適用中はManagerに警告を出し続けます（`OmniDevelopmentSwitchNotice`）。標準へ戻すときは「標準レンダリング」（台帳による厳密な復元）を使い、`git restore`だけで済ませないでください（台帳が実際のファイルと食い違います）。対数のままコミットする場合は、`.mat`／`.unity`とGUID台帳を同じコミットに含めます。Radialが要る検証は、比較スコープ（`RadialLoadedScenesScope`）で切り替えて元へ戻します。
- 切替は、書き換えられる独立Materialのその場でShaderを差し替え、元の状態を対応表へ記録します。書き換えられないMaterial（`unity_builtin_extra`、Package内、Shader Graph内の既定Material）とMaterial Variant（Shaderを親から受け継ぐ）は、管理Material（`Assets/Radial/ManagedBuiltInMaterials`の写し。Variantは親を外した独立Material）を作ってScene等の参照を差し替えます。
- 標準へ戻すときは対応表の元の状態へ戻します。URPがPropertyとShaderの種類から決めるPass（`MotionVectors`、`XRMotionVectors`）は利用者の編集とみなさず、常に元へ戻します（Radial ShaderはURPにとって未知なので、適用中の保存でURPが`MotionVectors`を有効にします）。適用中だけ増えたProperty（元に無く、元のShaderも宣言しないもの）は取り除きます。ロード済みSceneの`RadialBakeBinding`のBake参照も外し、Transformと`RadialBakeBinding`だけの空の入れ物（`RadialBaker`が作る`RadialBakeBinding`というGameObject）は取り除きます（他の部品や子を持つものは残します）。切替が足した`RadialCamera`は`HideFlags.DontSaveInEditor`で付けるのでSceneへ保存されず、標準へ戻すと自動付与と同じ経路（`OmniRenderingModeAutoApply`）が外します（元からSceneにある`RadialCamera`は、標準では無効にするだけで残します）。標準で保存した状態から対数→標準を往復して保存すると、Sceneの差分は0になります（2026-10-20、`DecalOctaveDemo`ほかで確認）。標準のSceneが元から有効な`RadialCamera`や空の`RadialBakeBinding`を持っていた場合は、最初の往復で一度だけ正規形（`RadialCamera`は無効、入れ物は無し）に変わります。往復で`.mat`に差分が残るのは、Shaderの代入や`Material.shaderKeywords`の設定のときにUnityが、Shaderが宣言していて`.mat`に無かったPropertyを既定値で補い、Shaderが宣言しないkeyword（`m_InvalidKeywords`）を落とすためです（古いURPで保存されたMaterialほど出る。読み込んで保存し直すだけでは変わらない。2026-10-09、Unity 6000.6.4f1の隔離プロジェクトで確認）。適用中に編集の無いMaterialは、適用前の保存内容（`EditorJsonUtility.ToJson`）をAPIで戻した後に`FromJsonOverwrite`で上書きして、同じMaterialオブジェクトのまま`.mat`を元へ戻します（編集があれば編集を残します。記録はそのEditorの起動の中でだけ使い、別の起動の記録はAPIで戻すだけです。`CurrentWork.md`のIMPORT-MATERIAL-001）。
- MaterialがRadial対応か（描画対象、Scene BRGのShader解決、切替の「変換済み」、Bake）は、Shaderが `_RadialGlobal_UseRadialTransform` を宣言しているかで判定します（`RadialMaterialContract`）。`Material.HasProperty` はShaderが宣言していない保存済みPropertyにもtrueを返すため使いません（過去の切替の値を残したURP MaterialがRadial対応と誤認され、切替で変換されず、Scene BRGにも取り込まれていました）。
- 対数契約を直接実装したShader（`Custom/StencilOnly`、`Omni/RadialGlobalLit`等）のMaterialは標準版を持たないため、適用済みにも標準にも数えません（`RadialSceneState.NativeRadialSlots`）。数えると、それを使うSceneは標準へ戻せなくなります。
- 切替が走査・変更するSceneは`RadialSwitchSceneScope.Limit`で一時的に限定できます（限定しない間はロード済みの全Scene）。ほかのSceneを開いたまま特定のSceneだけを切り替える検証で使います。
- `RadialOrphanGeneratedAssetSweeper` はアセットの削除・移動と管理Materialの対応表変更をまとめ、Editorがアイドルになってから回収します。描画切替は回収を待たずに完了します。自動回収は変更前のパスとGUID、対応表から候補を絞り、候補が見つかったときに保存済みアセット、ロード済みSceneの未保存状態、Prefab Stage、ProjectSettingsの参照を調べます。Playへの移行、インポート、ドメイン再読み込み、対応表やBRG manifestの未保存編集がある間は回収を保留します。所要時間と候補数は専用の `[RadialOrphanSweep]` ログに出ます。
- 回収対象は旧コピーMaterial（`Project`、`Packages`、`User`の`*_Materials`）、`User`／`Packages`の生成Shader、BRG sidecar（`<元GUID>_BRG.mat`）、BRG Shader（`<基底GUID>_BRG.shader`）、管理Materialです。元の消失を証明できない生成物や参照中の生成物は保持し、ConsoleとManagerに報告します。参照中の孤児は「Restore Orphaned Sources」で元を作り直せる場合があります。OSのごみ箱に移せた生成物に対応する記録、元Materialが消えた対応表の記録、生成物も元も消えたGUID manifestのエントリを整理します。全体の判定は読み取り専用の `report-radial-orphan-sweep` で確認できます。
- Scene BRGのsidecarは元Materialの写しなので、元がMaterial Variantだと写しもVariantになりShaderを設定できません。sidecarは親を外してからBRG Shaderを設定します（外さないと準備全体が「incomplete」で止まり、Legacy経路へ落ちていました）。

## 命名契約

現行のRadial契約は次の識別子で構成します。

- global／instanced property: `_RadialGlobal_*`
- C#、HLSL、ShaderLabの関数・型・tag: `OmniRadial*`
- preprocessor macro: `OMNI_RADIAL_*`

旧名称の互換aliasを新たに追加しません。C#の`Shader.SetGlobal`、MaterialPropertyBlock、Shader宣言、generated asset、validator、test corpusは同じ命名契約を使います。

## 変換経路

1. sourceをShaderLabまたはShaderGraphとして分類します。
2. 対象SubShader、Pass、vertex／fragment接続、include、Propertyを構文上の境界で検査します。
3. HLSL rewriteとRadial injectを適用し、必要なsidecarとmanifest情報を生成します。
4. validatorとcorpusで、生成物が必要なpass、property、tag、深度・照明契約を持つことを検査します。
5. Materialを適用するときは、既存参照、Preview／DontSave、Scene外asset、BRG所有状態を区別します。

ShaderGraphは専用の変換・harness経路で扱います。vertex warpへ接続できないGraph、対応外のSubTarget・pass、必要なPropertyやincludeを安全に解決できないassetは、黙って通常の成功結果へ混ぜず、理由つきで止めます（Fullscreen と Decal は専用の経路で変換します）。変換できる範囲は次の「Shader Graph の変換できる範囲」にまとめます。

- Shader Graph は出どころ（プロジェクト・URP・ほかのパッケージ）によらず、一般の注入器（`OmniShaderGraphInjector`）で利用者の環境に生成します（Assets 由来は `Assets/Radial/User/...`、Packages 由来は `Assets/Radial/Packages/<パッケージ名>/...`。追跡しない）。
  - 例: URP 同梱の AutodeskInteractive・SpeedTree8_PBRLit・SpeedTree9_URP。
  - URP 同梱の手書き `.shader`（17本。Terrain Lit の閉包4本を含む）と Decal Graph も、同じく対数への切替の準備の段で利用者の環境に生成します（同梱はしません）。元のShaderと生成物の対応は、`OmniStandardUrpSources` の一覧と出力先の規則で決まります（`OmniShaderCatalogResolver`）。生成物は、切替の準備のたびに現在の変換規則で作り直します（内容が同じなら書き込まず、判定はEditorのセッションにつき1回です）。
- 一般の注入（Vertex の Position）は、物理属性の境界を保持する URP の Lit／Unlit／Six-Way／Terrain Lit の SubTarget を扱います。それ以外は理由付きで止めます（`OmniShaderGraphInjector.TryValidateGeneralSubTargets`）。
  - 止めるもの: Canvas・UI、2D の Sprite、URP 以外の Target だけの Graph。
  - Terrain Lit: テンプレート「Terrain Standard 4 Layers」の Graph が、URP 標準の Terrain Lit と同じ絵になることを、検証 Scene `RenderingCoverage/TerrainVegetation`（`capture-terrain-coverage`）で確かめました（2026-11-13、Edit Mode、対数描画の左右比較）。光の向き・色、点光源、原点から 10²¹ m 先でも陰影・レイヤー・木・草・影が一致し、全パスのコンパイルは `GraphRadialContractTests.TerrainLitGraph_ConvertsAndEveryPassCompiles` が確かめます。Player・実入力・5 レイヤー以上の地形は未確認です。
  - Six-Way: 物理位置・法線・接線と Logical 視線の共通境界に接続し、Forward の表裏入力を元 pass へ渡します。専用の diffuseGIData 3組も物理 clip-W の重みで Pack／Unpack し、画面座標・ID・ローブの式は変更しません。2枚の RGB ローブ、異なる方向の実光源、表裏、深度の検証シーンで実描画の受入を行います。
  - 専用の経路: Fullscreen と Decal。
  - Decal: URP Decal Target が 1 つの Graph では、構成に応じて実際に生成される `Alpha`、`MAOSAlpha`、`NormalAlpha`、または `NormalTS` の出力へ、型に合う恒等 Custom Function を接続します。元の式・既定値と BaseColor／Emission／Normal／MAOS の有効設定を維持し、未接続 Normal の入力型・座標空間も保持します。色・発光を使わない構成でも既存の Projector 深度復元へ接続します。有効出力がない・参照や型が壊れている場合は書き換え前に停止します。実効果と Scene／Player の受入は RenderingCoverage の検証で確認します。
  - Fullscreen: 頂点は変換しません。Scene Depth ノード（と Custom Function の `SampleSceneDepth`）は、写像後の深度を物理の深度へ戻し、物理の基準（手前の面は論理の Near Clip、遠くの面は論理の Far Clip。`RadialScenePhysicalDepth.hlsl`）の深度として返します。`RadialWarpNode.hlsl` の後ろでは `_ZBufferParams` もこの基準に差し替わるので、URP 標準の `LinearEyeDepth(raw, _ZBufferParams)` が物理の距離を返し、何も描かれていない画素は論理の Far Clip の距離（いちばん奥）になります（Camera の描画上の far を基準にすると、far より遠い天体の深度が範囲の外になり、空のほうが手前と読まれた）。Custom Function（File）は、変換器が `RadialWarpNode.hlsl` を先に読み込む包むファイル（`Assets/Radial/Hlsl/GraphFunctions/<元の GUID>.hlsl`）へ付け替えるので、HLSL の中の `SampleSceneDepth` と `_ZBufferParams` も同じ基準になります（Shader Graph は注入した恒等のノードの HLSL を利用者の HLSL より後ろに置くため）。見本は SolarSystem のモーションブラーの Graph（`Assets/Omni/Demos/SolarSystem/Shaders/Graphs/SolarMotionBlur.shadergraph`）。Depth Write を有効にした Graph は、深度のブロック（Eye／Linear01／Raw）の手前に `RadialFullscreenDepth` を挟み、Graph が書く物理の深度を写像後の深度へ直します。写像は視線の向きを保つので、画面の位置はそのままです。「当たらない」画素の印（Eye の 1e20 m 以上、Linear01 の 1 以上、Raw の far）はそのまま書きます。見本は `Assets/Developer/Verification/Core/Fixtures/Shaders/GraphSamples/DepthMarch.unity`（`Documentation/ShaderGraphSamples.md`）。
  - Depth Write を使わない Fullscreen Graph の Scene Depth ノードが `Linear01` を選んだ場合、透視の対数描画では、元の Unity Camera の Far に対する割合をそのノードの利用先へ渡します。変換器はこの計算を単精度で行い、保存済みの Far を越える深度を1に丸めます。Depth Write、正投影、および Scene Depth の Eye・Raw の契約はそれぞれの経路で維持します。
- Shader Graph 10 より前の形式（Master Node の形式）の Graph は、製品では理由と直し方を出して止めます（`OmniShaderGraphLegacyUpgrader`。Unity に公開の変換 API が無いため）。版別の一式を作るときだけ、開発用の `OmniShaderGraphManufacturingUpgrader`（`Omni.ShaderManufacturing`）が Shader Graph の取り込みと同じ方法で今の形式へ上げます。URP 同梱の AutodeskInteractive の3本に使います。
- URP 同梱の全シェーダーが「変換の一覧（`OmniStandardUrpSources`）・一般の Graph・Fullscreen・対象外（2D）・変換しない・Runtime 未対応（Terrain の detail・草）」のどれかに分類されていることは、`UrpShaderCoverageTests` が確かめます。URP を更新してシェーダーが増えたら、ここで失敗します。

## Shader Graph の変換できる範囲

対数（Radial）へ切り替えると、Shader Graph は変換器（`OmniShaderGraphInjector`、`RadialMaterialConverter.ConvertShaderGraphToPath`）が生成物の Graph を作り、材質がそれを参照します（Assets 由来は `Assets/Radial/User/...`、Packages 由来は `Assets/Radial/Packages/<パッケージ名>/...`。追跡しない）。変換の可否は次のとおりです。範囲は自動テストで固定します（`GraphRadialContractTests`、`GraphViewDirectionTests`、`UrpShaderCoverageTests`、`ShaderGraphDedicatedHarnessTests`、CosmicScale の `CosmicGraphRenderTests`）。

| Graph の種類 | 変換 | 限界・注意 | 根拠 |
|---|---|---|---|
| URP Lit | できる（一般の注入） | 頂点の Position を Radial へ渡すノードが入る。Emission ブロックがある Graph だけ、PBR の視線が論理視線になる（Emission の入力が 2 本以上だと止まる）。View Direction ノードなどは論理視線へ差し替える（下記「視線」） | `OmniShaderGraphInjector.CreateInjectedGraphBytes` |
| URP Unlit | できる（一般の注入） | Emission ブロックが無いので、PBR 用の論理視線の注入は入らない。View Direction ノードなどの差し替えは Lit と同じ（下記「視線」） | 同、`GraphRadialContractTests`、`GraphViewDirectionTests` |
| 旧形式（Master Node）の Graph | 製品ではできない | 保存し直す案内を出して止まる。版別の一式を作るときだけ、開発用の道具が今の形式へ上げてから注入する。Shader Graph の上げ方は Object の Id と書き出し順を乱数にするので、Id を根から参照をたどる順の通し番号だけから決まる形へそろえ、同じ入力から同じバイト列を作る（生成物の指紋のため）。未解決: 根の `m_Edges` は Shader Graph が（乱数の Id の）順に並べて書くので、同じ出力から複数の入力へ向かう辺があると、並びが実行ごとに変わりうる（独立した検証で見つかった。AutodeskInteractive の3本では、保証表を作った2回の生成で出力が一致した）。並べ直すと保証表の Graph の出力の指紋が変わるので、表の作り直しと一緒に行う | `OmniShaderGraphLegacyUpgrader`、`OmniShaderGraphManufacturingUpgrader`、`UrpShaderCoverageTests.LegacyGraph_UpgradesToCurrentFormat`、`OmniShaderGraphLegacyUpgradeDeterminismTests` |
| URP Fullscreen | できる（専用の経路） | 頂点は変換しない。Scene Depth は物理の深度へ戻す。Depth Write は `RadialFullscreenDepth` でメッシュと同じ投影を使い、Eye と Linear01 は URP が同じ raw 深度へ符号化する値を返す。BaseColor の入力が 2 本以上、深度ブロックが無い、は止まる | 同 `:490-660` |
| URP Decal | できる（専用の経路） | Projector の Pass は頂点を写像しない。立方体の clip z だけを far 面へ固定する（M が大きいと、写像後のシーン深度が物理距離の立方体より奥になり、URP 固定の ZTest Greater が全面で落ちるため。体積の内外は復元位置の clip で判定される）。視点 E が写像中心 C から離れている間（客観の比較表示、E≠C の Observer）は、写像が視線方向を保たず物理の立方体が写像後の床を覆わないため、立方体を画面全体の四角形として描き、復元の目の項は camera packet から読む（Decal の Material は MPB が届かず目が既定 0 のため）。Decal の有効な SubTarget は1つ。構成ごとに生成される Alpha／MAOSAlpha／NormalAlpha／NormalTS を選び、元の式・既定値・Normal の入力型と座標空間を維持する。有効出力がない場合は書き換え前に止まる。Projector の Pass が無い Graph は止まる | 同 `:434-480`、`RadialMaterialConverter.cs:480-515` |
| TextMeshPro の URP Graph | できる | Lit は論理視線を注入し、Unlit は注入しない | `OmniShaderPipelineValidatorTests.OfficialTmpUrpShaderGraph_...` |
| Canvas・UI・2D の Sprite の SubTarget | できない | 物理照明の約束を確かめていない。`ShaderGraph uses a URP SubTarget whose Radial lighting contract is not verified (<名前>)` で止まる | 同 `:175-178,823-828`、`GraphRadialContractTests.UnverifiedUrpSubTargets_AreRejectedWithTheirName` |
| URP の SubTarget が無い Graph（HDRP・Built-in・VFX だけの Target） | できない | `ShaderGraph has no URP SubTarget that Omni can make Radial` で止まる。URP 以外の RenderPipeline タグは `OmniShaderPipelineValidator` でも止まる | 同 `:812-816`、`OmniShaderPipelineValidator.cs:49-60` |
| Sub Graph（`.shadersubgraph`）単体 | 単体では変換しない | 親の Graph を変換するときに、親の中で使われる。単体は走査の対象外 | `RadialMaterialConverter.cs:61-76` |
| VFX Graph（`.vfx`） | Shader Graph の変換とは別の仕組み | 生成した Shader を取り込みフックで直す | 「VFX Graph」の節 |

### Scene BRG（DOTS）での描画
- Graph は BRG 用に写しを作らず、sidecar が変換後の Graph をそのまま参照する（`RadialSceneBrgEditorIntegration.cs:2174-2177,2247-2261`）。手書きシェーダーの BRG 版は `OMNI_BRG_SIDECAR` を定義するが、Graph には付かないため、`RadialWarpNode.hlsl` が `DOTS_INSTANCING_ON` のときだけ同じ定義を足す（camera packet と object 値を DOTS の instance data から読ませる。無いと、Unity 側の位置を無効化した遠い Logical 物体が描かれない。契約テスト `ShaderGraphDedicatedHarnessTests.GraphInclude_DefinesBrgSidecarContractForDotsVariants`）。
- 拒否は `source.isSupported == false` のときだけ（`Shader Graph is not supported for BRG: <名前> (<パス>)`）。
- 自動テストが確かめるのは、契約（`OMNI_BRG_SIDECAR` の定義）と、標準・`DOTS_INSTANCING_ON` の両バリアントのコンパイルまで（`GraphRadialContractTests.ConvertedGraph_CompilesForStandardAndDotsVariants`）。Scene BRG の実際の描画は、Play の撮影（手動）で確かめた。自動の GPU テストは未整備: 既存の Scene BRG の回帰テスト（`RadialSceneBatchRendererServiceTests` など約 50 件）は、backend が作られず失敗していた（`TryInitialize` が Empty を返し、理由が空）。原因は、テストがメモリ上で作った Material を、Editor の判定（`RadialSceneBrgUnmappedMaterialRegistration`、9a63e998）が「永続資産でない」として全 Renderer を候補から外していたこと（2026-10-09、Editor.log の除外ログで確認）。Fixture がテスト中だけこの判定を外す修正を用意した（共有 Editor での実行確認待ち）。合格を確かめるまで、BRG の GPU テストは足さない。

### 深度（SV_Depth）
- 画素ごとの写像した深度を書くのは、Forward・Unlit・DepthOnly・DepthNormals・DepthNormalsOnly と、Scene の選択・Picking の Pass だけ（`RadialWarpNode.hlsl` がURPの vert/frag を包む）。ShadowCaster・Meta・MotionVectors・GBuffer・2D の Pass には入らない。

### Custom Function の深度の読み取り

手書きの Custom Function が `SampleSceneDepth` の値をそのまま `UNITY_MATRIX_I_P` で逆投影することを変換器が確認できる場合、生成した Graph のその include に限り、現在の投影と組になるデバイス深度を渡す。標準のカメラ範囲内では実際の面を物理空間に復元する。背景と標準の投影範囲外のサンプルには、保存済みの標準 Far を使う。Oasis の Water SSR はこれで、元のレイマーチの厚み・前後判定と背景候補を維持する。[標準 SSR の背景ヒットの調査記録](Plans/History/UnityPatchInvestigationInventory.md#oasis-の標準-ssr-が背景をヒットと判定した事例2026-12-08)

### 面の属性の補間

自己中心の透視 Radial では、深度 wrapper を持つ mesh pass の `PackVaryings`／`UnpackVaryings` 境界で物理 surface 属性を深度と同じ同次重みで運びます（`RadialWarpNode.hlsl`）。Position から生成する模様も、元の面の位置を参照します。Screen Position・instance/stereo ID・任意の Custom Interpolator はこの補正に混ぜません。正投影・客観表示・剛体アンカー等で深度の重みが 1 の経路は恒等です。Shadow／Meta／Fullscreen／Decal は専用の投影契約を維持します。GPU の補間の確認は `GraphRadialContractTests`、実際の変換済み Graph の pass と API ごとのコンパイルは `LogDepthGpuTests` で行います。

### 視線（View Direction）: 写しの中で自動で差し替え、直せない使い方は警告
- URP が Graph へ渡す視線（`IN.*ViewDirection`）は、Radial では論理視線にならない（写像後の world 位置から求めた方向になり、球の法線との内積 `mu` がほぼ 0）。URP の `BuildSurfaceDescriptionInputs` が Radial のマクロ置換より前に展開されるため、`RadialWarpNode.hlsl` のフックでは直せない（2026-10-07、実装して確認）。そのまま使うと、球の縁の減光・大気の縁など `mu` に依存する式がずれる（地球で全体が青く明るくなり、ガス惑星でコントラストが約 0.65 倍になった）。
- そこで変換器は、**生成する写しの Graph の中で**視線を作るノードを差し替える（元の Graph は変えない。`OmniShaderGraphViewDirection.cs`）:
  - Lit の PBR は、自己中心の透視投影で深度用の同次物体座標から画素ごとに視線を再計算する。大きな三角形でも頂点の正規化済み視線を補間する誤差が出ず、メッシュの分割は不要。剛体アンカーや観察カメラでは既存の視線経路を使う。
  - `View Direction`（Object・View・World・Absolute World）: 同じノード ID と出力 slot のまま、論理視線の Custom Function（`RadialWarpNode.hlsl` の `RadialLogicalViewDirectionWS/OS/VS_float`、正規化済み）に置き換え、Position（Object）をつなぐ。ノードにつながる線はそのまま有効。
  - `Fresnel Effect`（World）・`Reflection Probe`・`Sample Reflected Cubemap`（Object）で、視線の入力が未接続のもの: 論理視線をつなぐ（接続済みなら、つながる先の View Direction が差し替わる）。
  - Radial を使わない描画（標準・フック無効の Pass）では、これらの関数は URP 標準の視線と同じ値を返す。
  - 差し替えたノードは所有の印（古い注入を外す対象）に入れない。外すとノードにつながる線が切れるため。ID は生成先パスから決まり、再変換しても同じ写しになる。
- 直せない使い方は、変換のたびに Console に警告し、Omni Manager の Shaders タブにも出す（行の警告の印、選んだ行の詳細、要約の件数。`OmniGraphViewWarnings`）:
  - `View Direction`（Tangent）: 接空間の基底が要るため差し替えない。World にするか、World の View Direction から接空間の視線を作る。
  - `View Vector`: 長さがラスタの距離になる（論理の距離は巨大座標で溢れる）。向きだけなら View Direction を使う。
  - `Parallax Mapping`・`Parallax Occlusion Mapping`: ノードの中のコードが視線を読み、つなぐ口がない。
  - Sub Graph の中の視線（入れ子を含む）: 変換器は Sub Graph を写さない。Sub Graph に Vector3 の入力を足し、親の Graph の View Direction をつなぐ。
  - 例（2026-10-07）: Cockpit の `SpaceFog`・`ToonLighting`、Terminal の `ScreenLighting`・`WorldSpaceGridNoise` の Sub Graph を使う Graph、Garden の `Gravels_ShaderGraph`（Parallax Occlusion）、Cockpit の `ExplosionParticle_Graph`（View Vector）。
- この警告は見た目についてのもので、変換保証の判定（下の「変換保証」）とは別の軸。保証済みの Graph（URP 同梱の SpeedTree の Graph など）にも出る。警告の文面にもそう書く（`OmniGraphViewWarnings.GuaranteeNote`）。
- 直した・この結果で問題ないと確かめた Graph は、Shaders タブで行を選んで「確認済みにする」を押すと警告が止まる。記録はプロジェクトのアセット `OmniRadialGraphWarningAcknowledgements`（既定は `Assets/Settings/Omni/`、Git で共有。Create > Omni > Radial Graph Warning Acknowledgements でも作れる）に、元の Graph と内容の指紋（改行を LF にそろえた SHA-256）で残る。Graph を編集すると指紋が合わなくなり、警告が「確認済みの後で変わった」として戻る。
- 解除: Shaders タブで確認済みの行を選んで「確認済みを解除」（1 件）、要約の「確認済みをすべて解除」（確認つき）、または表のアセットの Inspector で項目を消すか「確認済みをすべて解除」。どれも Undo できる。
- 限界: 論理視線は透視カメラを前提にする（正射影では向きが一定にならない）。

### 確認した見本（CosmicScale のデモ）
- 地球（ノードで組んだ Graph）、ガス惑星（Custom Function で手続き計算の HLSL を呼ぶ Graph）、月は、変換して手書きシェーダーと比べて同じ絵になることを確認した。視線はどれも普通の View Direction ノード（World）で、変換器の差し替えの見本を兼ねる。Edit Mode の標準描画は `CosmicGraphRenderTests` が自動で確かめる。Radial（Play・Scene BRG）の撮影では、地球は回転と雲を止めて手書き版との画素差が 0.1〜0.2/255、海王星は平均差 0.01、月は 0.05〜0.09 だった（いずれも論理視線を Custom Function で求めていたとき）。View Direction ノードの差し替えに替えた後の海王星（Play、段 12）は、円盤の中心からの距離ごとの平均の明るさが手書き版と 0.002 以内で一致した（帯の流れは撮影時刻の差で動く。2026-10-07）。
- 範囲外: 恒星・ブラックホール・体積などの手続き計算（数百行）やレイマーチは Graph にしていない。移すなら Custom Function で HLSL を包む。

プログラム（HLSLPROGRAM／CGPROGRAM／HLSLINCLUDE／CGINCLUDE）の無いPassだけのShaderは「固定機能」と分類します（`OmniShaderPipelineValidator.IsFixedFunctionOnly`。UsePassを含むものは除く）。固定機能のPassは頂点をUnity自身が変換するので、変換器が各Passの末尾にプログラムを足して変換します（2026-10-09のユーザー判断。変換器と規則を同梱し、変換済みのShaderは同梱しない。`OmniFixedFunctionShaderConversion`、パッチャのR9）。
- 変換できる範囲: 全てのSubShaderのRenderPipelineタグが無いかURPで、全てのPassが色を書かず（そのPass、無ければSubShaderの`ColorMask`が全て定数の`0`）、PassとSubShaderの命令が描画の状態（Cull、ZWrite、ZTest、ZClip、Offset、Blend、BlendOp、ColorMask、AlphaToMask、Conservative、Stencil）とName・Tags・LODだけで、`Offset`は`0, 0`、`AlphaToMask`は`Off`、LightModeは無いか`SRPDefaultUnlit`／`UniversalForward`／`UniversalForwardOnly`のShader（URP 3D Sampleの`Custom/StencilOnly`など）。それ以外（`SetTexture`の合成、`Lighting`、`Color`、`Material`、`Fog`など固定機能の色の計算、知らない命令、Category、GrabPass）は、RenderPipelineタグの有無によらず生成の前に理由つきで拒否します（Fail Closed）。拒否の理由は、生成器から切替のMaterialの理由へも渡します（`RadialMaterialPreparationService.RecordShaderGenerationFailure`。生成器の戻り値はパスだけのため）。
- 足すプログラム: 頂点は他の変換済みのPass・Scene Viewの選択と同じ写像（`OmniRadialUsesLogicalTransform`なら`OmniRadialCameraRelativeToHClip(OmniRadialObjectToCameraRelative(…))`、無ければ`TransformObjectToHClip`）、深度は画素ごとのRadialの深度（`OmniRadialResolveFragmentDepth`、SV_Depth）。色は出しません。Stencilの書き込みは深度の判定にも通った画素にだけ効くので、ステンシルが書かれる形と位置を保つには、同じ物体を描く他のRadialのPassと同じ深度にする必要があります（URPのSpatialMappingOcclusionの変換と同じ扱い）。そのため、SV_Depthで書いた深度にはGPUが適用しない0以外の`Offset`と、出力のアルファで書く標本が変わる`AlphaToMask On`は変換しません。
- DOTS instancing: `#pragma multi_compile _ DOTS_INSTANCING_ON`とそのvariantでの`OMNI_BRG_SIDECAR`を持ち、Render Objectsの上書き（`OmniRenderObjectsBrgCompatibilityValidator`）とScene BRGのsidecarの両方の契約を満たします。MaterialのRadialの値は、Shader Graphの経路と同じく`UnityPerMaterial`に宣言します（`OMNI_RADIAL_SHADERGRAPH_PROPERTIES`。宣言はパッチャがPropertiesに足す20個と同じ一覧から作る）。
- 描画の状態、Pass（番号と名前）、元のProperties、SubShaderの元のタグは変えません（足すのは、全ての変換と同じ`OmniRadial`タグとRadialの契約のPropertiesだけ。Render Objectsの上書きはPassの番号で選ぶ）。Scene Viewの選択・Pickingのパスは他のShaderと同じく後ろに足し、SubShaderから受け継ぐ`ColorMask`・`Blend`・`Stencil`だけを既定へ戻します（受け継ぐと、選択のIDの色を書けない）。
- 確認: `OmniShaderPipelineValidatorTests`（変換の結果、描画の状態の保持、拒否の理由、生成物とScene BRGのsidecarの書き換えを通した本文の標準・DOTSのvariantのD3Dのコンパイル）。実際の描画（ステンシルの位置）は未確認です。
- 同梱の`Assets/Omni/Core/Runtime/Sharders/RadialStencilOnly.shader`を代わりに使う経路は持ちません（以前の`RadialMaterialConverter.ResolveRadialShader`の、ファイル名がStencilOnlyなら同梱品へ差し替える特例は外した）。

変換できないShader（固定機能の色の計算を使うもの、Built-in専用など）は、利用者が登録表 `OmniRadialShaderSubstitutes`（Create > Omni > Radial Shader Substitutes）で代わりのURP Shaderを指定できます。Materialを切り替えるときだけ代わりのShaderからRadial版を生成し、元のShaderとそのファイルは変えません（標準へ戻すと元のShaderへ戻る）。代わりのShaderは元の全Propertyを同じ名前・同じ型で宣言し、`Hidden/` 以外の名前で、通常の検証を通らなければなりません。表どうしが食い違う、Propertyが足りないなどの場合は理由を出して変換しません（`OmniRadialShaderSubstitutes.TryGetSubstitute`、`RadialMaterialPreparationService`）。

1つの三角形が、写像が大きく曲がる範囲（論理距離で約 1/M より先）までまたがる面（例: Unity標準のPlaneを50倍した床、三角形1つが約50 m）は、頂点ごとの写像では被覆と深度が崩れ、近くの物体を覆うことがあります。こうした面は分割して作ります（`LogDepthGpuTests` の巨大床の診断、DEP-003/004）。

### 手書き inline Pass の深度

通常の URP 手書き Pass に頂点フックが入り、頂点入力・出力、clip 位置への代入、fragment の形が一意に解析できる場合、生成器は空き `TEXCOORD` を使って object 位置を運び、fragment で共通の `OmniRadialResolveFragmentDepth` を使います。既存の深度出力、マクロや条件分岐などで安全に判断できない inline Pass は書き換えず、`UnsupportedInlineDepthUnverified` の診断を出します。この診断はその Pass の描画が正しいことを示しません。include 内にある関数や対象外 Pass はこの inline 判定だけでは評価しないため、別の変換・描画証拠が必要です。

書き換える形（`HlslInlineDepthRewrite.Apply`）は、普通の URP の手書き Pass（`CustomShaderAiPrompt.md` の書き方）です。どの条件も「object 位置が clip を作った後まで書き換えられていない」と字句だけで言える範囲に限ります。

- 構造体: 位置は `float4 ... : POSITION`、clip は `float4 ... : SV_POSITION` が1つずつ。マクロのメンバーは裸の `UNITY_VERTEX_INPUT_INSTANCE_ID` と `UNITY_VERTEX_OUTPUT_STEREO` だけ（展開先は `SV_InstanceID`／`SV_RenderTargetArrayIndex`／`BLENDINDICES0` で、運搬に使う `TEXCOORD0`〜`7` の空きと衝突しない）。
- 頂点: clip への代入は1回だけで、`TransformObjectToHClip(input.P.xyz)`、`GetVertexPositionInputs(input.P.xyz).positionCS`、または1回だけ宣言した `VertexPositionInputs v = GetVertexPositionInputs(input.P.xyz);` の `v.positionCS`。どれも `RadialVertexHooks.hlsl` が同じ object 位置の Radial clip へ置き換える。位置 `input.P` を読めるのはこの1か所と `TransformObjectToWorld(input.P.xyz)` だけ。入力・出力・`v` は「`.メンバー`」と既知のマクロ（`UNITY_SETUP_INSTANCE_ID(input)`、`UNITY_TRANSFER_INSTANCE_ID(input, output)`、`UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output)`）でだけ使い、clip は代入の後で触らない。最後は `return output;`。
- fragment: 引数なし（`Varyings omniDepthInput` を足す）か、頂点の出力型の引数1つ（`in`／`out`／`inout` とセマンティック無し。その引数をそのまま使う）。どちらも `out float omniDepthOutput : SV_Depth` を足し、深度は fragment の先頭（利用者の処理より前）で求める。戻り値は `SV_Target`。
- Pass: `#if` 系の分岐、既存の `SV_Depth`、geometry／hull／domain、上の名前（既知のマクロや関数、頂点で使う名前）の `#define`／`#undef` が無い。

対象外の形（頂点で位置をずらしてから clip にする、clip をワールド位置から作る、入力や出力を丸ごと未知の関数やマクロへ渡す、上の2つ以外のマクロのメンバーなど）は fail closed で診断になり、自作 Shader の機械判定（下の J2）で止まります（Fixture 表 `CustomShaderFixtureManifest` の `C_WorldToHClipOnly`、`G_GerstnerWavePositionWS`、`O_Tessellation`、`P_GeometryShader`）。普通の URP の形の見本は `A_CleanUnlit`、引数なしの fragment の見本は `W_InlineDepthMinimalUnlit` です。

## 変換保証

URP の標準 Shader（手書き17本、SSAO、Decal Graph）、URP 同梱の Graph、TMP の原本の Graph、VFX の出力は、生成のたびに判定が付きます。判定は生成器を包む門（`OmniShaderGenerator.Generate`／`GenerateSsao`）の中でだけ作り、利用者と同じ変換器で生成した物だけが対象です。自作の Shader と Graph には、この判定がありません（表示もしません）。自作には別の機械判定があり、Shaders タブの状態アイコンで示します（下の「自作 Shader の機械判定と AI 変換依頼」）。

- 保証の意味（2026-10-09 のユーザー判断）: 保証は**変換が再現すること**、つまり変換の入力（元とその include の閉包、規約、Omni の約束の版）が検証済みのものと同じなら、検証済みと同じ出力になることです。**見た目の正しさの保証ではありません。** 見た目は、表を作るときの比較 Scene の採点で確かめた範囲の事実で、判定には入りません。「検査のみ合格」は、この再現を確かめられないという意味で、見た目の誤りが見つかったという意味ではありません。
- 視線の警告（上の「視線（View Direction）」）は見た目についての別の軸で、判定と独立です。保証済みの Graph にも出ます。例: URP 同梱の SpeedTree の Graph 2本（`SpeedTree8_PBRLit`、`SpeedTree9_URP`）は「保証済み」ですが、Sub Graph の中の視線を変換器が直せないので、視線の警告が出ます。保証が言うのは、その写し（ラスタの視線のまま残る使い方を含む）が検証済みと同じに作られることで、その視線が論理視線になることではありません。結果を確かめたら、Shaders タブの「確認済みにする」で警告を止めます。
- この意味は、「検査のみ合格」の通知の本文と tooltip、Console の詳細（`OmniConversionReport.GuaranteeMeaningText`）、視線の警告（`OmniGraphViewWarnings.GuaranteeNote`）に出します。
- 保証表の対象（2026-11-14 時点）: Unity 6000.6.8f1 と、組み込み版の `com.unity.render-pipelines.universal-config`（Unity 6.6 の URP テンプレートの既定。`MAX_VISIBLE_LIGHT_COUNT_DESKTOP` 256）の1環境だけです。
  - 6000.6.8f1 以外の版では、どれかの行が合わず、「検査のみ合格」の警告が出ます（描画も Build も止まらない。下の「版の運用」の照合）。
  - 古いテンプレート由来の埋め込みの `universal-config`（32）を持つプロジェクトは、6.6.4 でも ShaderLab の項目が「検査のみ合格」（違うファイル: `ShaderConfig.cs.hlsl`）になります。
  - 複数のパッチ版の行を持つことは将来の対応です（更新器が系統ごとに丸ごと置き換えるため。下の「版の運用」）。
  - 表の更新（`update-conversion-guarantees`）は、組み込みの `universal-config` の状態で行います（開発プロジェクトの埋め込み版は 2026-10-09 に削除済み。更新器は、閉包の `Packages/` のファイルが組み込みの原本と違うと、書かずに止まります）。
  - 表を入れた配布物の確認は、Terminal だけでなく VFX と Graph の Scene の切替と、新しい Library でも行います（P3B-1 では、VFX の Scene の切替の途中のドメインの読み直しで本体の根が開発の配置に固定され、表を読めなくなった。`CurrentWork.md` の SHADER-CONVERT-001）。

| 判定 | 意味 | 表示 | 何をすればよいか |
|---|---|---|---|
| 保証済み | 元と出力の指紋、約束の版が変換保証表の行と一致する（変換が再現する。見た目の正しさの保証ではない） | なし | なし |
| 検査のみ合格 | アンカーと契約検査は全部通ったが、指紋が表と違う（Unity やパッケージの版が違う、ファイルが違う、規約の範囲より新しい版、表を読めない、未検証の項目） | Manager 上部の警告、Console の `[OmniConversion]`、ビルドログ | 描画を目で確かめる。「違うファイル」に自分で書き換えたパッケージのファイル（プロジェクトに埋め込んだ `universal-config` など）が無いか確かめる。描画もビルドも止まらない |
| 変換不能 | アンカーが合わない、契約検査に落ちた、引退した規約しか合わない | Manager 上部のエラー、Console のエラー、ビルドの中止 | Console の `[OmniShaderGen]` で外れたアンカーを見る。パッケージを規約の範囲の版にする。引退した TMP は TMP Essential Resources を取り込み直す |

- 表の除外（採点器が無い SSAO と Decal Graph、Unity 側の既知の問題の VFX 出力）は、理由が除外だけのときは「検査のみ合格」でも、Manager の警告と Console の警告には数えません（利用者が直せないため）。ビルドログの行に「自動の検証の対象外: N」と別に出すだけです（Manager の詳細と tooltip には出さない。`report-conversion-verdicts` では見える）。
- 変換不能の元には、古い生成物も使いません（部分変換をしない）。Player Build の前の準備（`OmniRadialBuildPreparation.Prepare`）は、標準の17本と Decal Graph、ビルドする Scene が生成物を参照する URP 同梱の Graph と TMP の原本、共有 resource へ接続済みの SSAO を、生成物が揃っていても作り直しを頼み（ドメインに1回）、系統ごとの判定を `[Omni][Build Preparation]` に1行ずつ出します。変換不能ならビルドを止めます。準備を通らずに判定が無いビルドは、警告だけ出して続けます。対数を使わないビルド（ビルドする Scene のどれにも有効な RadialCamera が無い。判定は `OmniBuildRadialScope`、下の「Player Build の関与範囲」）では、準備も判定も行いません。
- 接続済みの SSAO も、切替と準備でドメインに1回作り直します。作り直しに失敗したら、前の生成物を外して URP 原本の SSAO へ戻します（他の所有者が設定した値は変えません）。
- 変換保証表（`Assets/Omni/Core/Converter/Guarantees/OmniConversionGuarantees.json`）が壊れているときは、表の全体を使わず、保証済みを1つも出しません（Fail Closed）。Omni を入れ直します。
- TMP の ShaderLab Shader（`TextMeshPro/` の Shader）は変換しません。拒否の文に、TMP_SDF-URP Lit／Unlit の Shader Graph を使うか、`OmniRadialShaderSubstitutes` に代わりの Shader を登録する案内を出します。
- 文面は `OmniConversionReport`、Manager の通知は `OmniConversionGuaranteeNotices` が作ります。通知は判定の写しを読むだけで、指紋を計算しません。

### 版の運用（Unity の版が増えたとき）

- 対応する Unity は、現在の LTS と最新の非 LTS の2系列までです。切り替えの条件は [サポートする系列](CoreAcceptance.md#サポートする系列) を正本とします。Unity 公式のサポート期間とは一致しません（次の LTS が出たら、公式の期間が残っていても前の LTS を終えます）。配布物の最低版は `Packaging/packages.json` の `minimumUnity`（6000.6.0f1）。
- 判定は Unity の版の文字列では決まりません。規約（`OmniConversionRuleRegistry`）は URP・Shader Graph・VFX Graph・ugui の**パッケージの版の範囲**（`Urp.17_6` は URP 17.6.0 以上 17.7.0 未満）で選び、保証表の行は、元と出力と約束の**ファイルの中身の指紋**で照合します。行の `unity` は、検証した版の記録です。同じ中身なら別のパッチ版でも「保証済み」になり、1ファイルでも違えば、その行は「検査のみ合格」（違うファイルを表示）になります。
- 表の入力の指紋（6000.6.4f1 で作った 644 件）を、インストール済みの各 Editor の組み込みパッケージと照合した結果（2026-10-09、Editor の `Data/Resources/PackageManager/BuiltInPackages`。改行と BOM を正規化した SHA-256）:
  - 6000.6.4f1: 全て一致（Graph 190、ShaderLab 167、VFX 287）。
  - 6000.6.3f1: Graph の 1 件だけが違う（`com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/Varyings.hlsl`）。ShaderLab と VFX は全て一致。
  - 6000.6.2f1 と 6000.6.0f1（6000.6.1 は Editor が無く未確認）: `com.unity.render-pipelines.universal/ShaderLibrary/UnityInput.hlsl` が違い（推測: URP の共通の include から取り込まれるので、ShaderLab・Graph・VFX の多くの行の閉包に入る。行ごとの影響は未確認）、Graph はさらに `com.unity.shadergraph/ShaderGraphLibrary/ShaderVariables.hlsl` と上の `Varyings.hlsl` が違う。
  - つまり、6.6.0〜6.6.2 の利用者には、保証表の行が合わず「検査のみ合格」の警告が出る（描画も Build も止まらない）。6.6.3 は Graph の5本だけ。
  - （ここまでは 6000.6.4f1 の表についての記録。）6000.6.8f1 で作り直した表（644 件）の照合（2026-11-14、同じ正規化）: 6000.6.8f1 は全て一致。6000.6.6f1 は 7 件が違う（`com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl` と `com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl` は3系統すべての閉包に入る。ほかに Graph の `CanvasPass.hlsl`・`ShaderPassDecal.hlsl`、VFX の `GenSdfRayMap.compute`・`RayMapVoxelize.shader`・`Sort.compute`）。6000.6.7f1 は `Lighting.hlsl` と VFX の `Sort.compute` の 2 件、6000.6.9f1 は `Clustering.hlsl`（3系統）と `ProbeVolume.hlsl`（ShaderLab）の 2 件が違う。つまり、表の行がそのまま合うのは 6000.6.8f1 だけ。
  - 6000.6.3f1 の取り込み試験（隔離した複製、表入りの配布物 55101607、2026-10-09）で、上の予測どおりになることを確かめた。組み込みの `universal-config`（256）の腕: ShaderLab 17 本は「保証済み」、Graph 5 本は「検査のみ合格」（違うファイルは `changed:…/Editor/ShaderGraph/Includes/Varyings.hlsl` の1本だけ）、VFX の 58 資産は「保証済み」（製品の入口を直接呼んだ結果で、VFX の Scene の切替を経由してはいない）、変換不能は 0。埋め込みの `universal-config`（32）の腕: ShaderLab 17 本が `ShaderConfig.cs.hlsl` の差で「検査のみ合格」。つまり 6.6.3 で ShaderLab の保証を決めるのは、Unity の版より、埋め込みの `universal-config` の有無です（6.6.4 でも同じ）。
- 現在の表は 6000.6.8f1 の1環境分です（2026-11-14 に作り直した。Run `20261114-133209`（URP・Graph）と `20261114-134024`（VFX）、Gate 通過。URP ShaderLab 17 行・Shader Graph 5 行・VFX 1 行、入力の指紋 644 件）。更新器（`OmniConversionGuaranteeUpdater`）は `TargetUnityVersion` で指定した Editor 版の開発 Project で動き、`Merge` は採点した系統の行・除外・`files` を丸ごと置き換えます。複数の版を併記するには、更新器を同じ版の行だけ置き換える形に対応させ、対象の Editor 版ごとに隔離した開発 Project で検証する必要があります。
- 新しい版（パッチ版・Update release）が出たときの手順:
  1. 隔離した Project に配布物を取り込み、対数へ切り替えて、Manager の通知か `[OmniConversion]` の行を見る。「保証済み」なら何もしない。
  2. 「検査のみ合格」なら、違うファイルを見る（`changed:` が違う中身、`new:` が表に無い鍵）。変換に関わらない Editor 側のファイルだけなら、描画を確かめて表を足す。
  3. 変換不能（アンカーが合わない）なら、新しい規約（例: `Urp.17_7`）を足し、古い規約は凍結して残す。版で有無が変わる internal API（VFX、Shader Graph）は、asmdef の Version Defines か反射の境界に閉じ込め、サポート中の全ての Editor でコンパイルの Gate を通す。
  4. 比較 Scene を最新にして（`build-standard-urp-verification`、`build-shader-graph-module-verification`、VFX の Module）、`update-conversion-guarantees`（`urp,graph`）と `update-conversion-guarantees:vfx` を、組み込み版の `universal-config`（開発 Project の埋め込み版は削除済み）で流し、Gate を通す。Editor は同時に1つなので、版ごとに直列で行う。
- 引退: [サポートする系列](CoreAcceptance.md#サポートする系列) から外れた版の URP と VFX の規約は `retired` にし、引退した規約しか合わない元は変換不能になります。サポート中のどのエディタにも入っていない ugui の TMP の規約も引退させます。
- Omni の約束（`Assets/Omni/Core/Runtime/Sharders`）を変えたとき: 保証表の全ての行が「検査のみ合格」に下がるので、サポート中の全ての版で表を作り直します。

## 自作 Shader の機械判定と AI 変換依頼

利用者が編集できる自作の Shader と Graph（`Assets/` の下と、埋め込み／ローカル package の `.shader`／`.shadergraph`。`OmniCustomShaderJudge.IsUserOwnedCustom`）は、変換保証の対象外です。代わりに、Omni Manager の Shaders タブが機械判定を出し、失敗した自作 Shader の AI への変換依頼を支えます。プロンプトの正本は `Assets/Omni/Core/Documentation/CustomShaderAiPrompt.md`、利用者向けの手順は `CustomShaderGuide.md` の「ManagerからAIに変換を依頼する」です。

- 判定（`OmniCustomShaderJudge`）: ShaderLab は J1（`OmniShaderPipelineValidator.TryValidateText`）、J2（`OmniShaderGenerator.PatchForGeneration` の Pass ごとの診断。ShadowCaster／Meta 以外は `Injected` か `SkippedAlreadyInjected` のみで、同じ Pass に `UnsupportedInlineDepthUnverified` が付けば失敗。URP が使わない予備の SubShader は外す）、J3（`OmniSilentWarpScanner`。`mul(UNITY_MATRIX_VP|MVP,`、`UnityObjectToClipPos`、`GetParticleVertexPositionInputs`、`TransformWorldToHClip` を Pass 本体、`HLSLINCLUDE`、届く自作 include から検出し、承認した検出は除く）、J4（`OmniShaderGenerator.Generate`）、J5（生成物が `PatchText` の出力と一致）、J6（`OmniGeneratedShaderCompileCheck`。全 Pass の頂点と fragment を既定の keyword でコンパイル）。Shader Graph は G1（`TryValidatePath`）、G2（注入。失敗の理由は `RadialMaterialPreparationService` が覚える）、G3（`OmniGraphViewWarnings`）、G4（コンパイル）と、警告だけの G5（Custom Function の自作 HLSL がカメラ位置を直接読む）です。
- 事前判定（`PreJudge`）は副作用が無く軽い（生成もコンパイルもしない）ので、Shaders タブの更新で使います。合格しても「変換済み」にしません。完全な判定（`Judge`）の合格だけが「変換済み」で、コンパイルを飛ばした合格（`SkipCompile`）や、中断された判定（`Cancelled`、合否不明）は「変換済み」にも失敗にもしません。結果は `OmniJudgeReport`（`judge.json`）で、元の指紋と出力の指紋を持ちます。
- 状態（`OmniAiConversionState.Evaluate`、純粋関数）: 変換不能、AI依頼中、AI判定: 対応不可、AI修正後も変換不能（n回目）、変換済み・未確認、確認済み。機械判定が最終です。確認済みは、プロジェクトのアセット `OmniCustomShaderConversionConfirmations`（Git で共有、Undo 可）が持つ（元の指紋、出力の指紋、判定の版）と一致するときです。元か出力か判定の版が変わると青へ戻ります。判定の版（`CurrentJudgeSchema`）は、J／G の規則を変えて過去の合格を信用できなくなったときに上げます。
- 窓口（`OmniAiConversionCoordinator`）: Shaders タブが覚える状態（`OmniAiShaderView`）の更新、事前判定の順番待ち（Editor の更新で少しずつ消化）、依頼（`PrepareRequest`／`CommitRequest`）、結果の取り込み（`IngestResult`）、確認、検出の承認、退避から戻す。GUI の描画中は覚えた結果を読むだけで、判定も走査もしません（`OmniAiConversionGuiContractTests`）。Unity への口は `IOmniAiConversionEnvironment` で、テストは判定器を差し替えます。
- 見張り（`OmniAiWatcherCore`、取り付けは `OmniAiConversionWatcher`）: `AssetPostprocessor` で依頼の見張る対象の変更を積み、依頼中だけ約1秒ごとに `result.json` と更新時刻を見ます。最後の変更から3秒（`OmniAiWatcherRules.QuietSeconds`）静かになったら完全な判定を順番待ちへ積みます（`OmniManagerSceneRefreshState` が更新回数で数えるのに対し、秒で数える `OmniAiDebounce`）。`Assets/Radial` は無視します。コンパイル中、更新中、Play 中は待機を保ち、Unity が背面のときは更新時刻が変わった見張る対象を `ImportAsset` で1つずつ取り込みます。
- 保存: 個人の作業記録は Git の外の `UserSettings/Omni/AiConversion/<元の Shader の GUID>/`（`request.json`、`judge.json`、`result.json`、`snapshots/<試行回数>/`）。確認済みと承認した検出は、上のアセット（Git で共有）。
- 実験的機能: Deferred 専用の URP 自作 Shader に UniversalForward の Pass を足す振り分け I は、`OmniManagerUserSettings.ExperimentalDeferredConversion`（EditorPrefs、既定は無効）が有効な依頼にだけ、プロンプトと結果 JSON の検査に現れます。アイコンに「β」が付きます。
- 自作 Shader の検証用の fixture は `Assets/Developer/Tests/Fixtures/CustomShaders/`（配布物に含めない）。

## 描画・深度・照明

Color、Depth、Picking、境界の投影は同じ空間契約を満たします。`HlslRadialDepthRewrite`と`RadialInject.hlsl`の出力は、対応するForward passで整合していなければなりません。Physical Lighting Dataを注入できないLit経路はFail Closedです。

既定のRenderer（Forward+、Depth Priming Forced）は、深度をDepthOnlyまたはDepthNormalsのprepassで先に書き、色PassをZTest Equalで描きます。色PassがRadialのSV_Depth（`OmniRadialResolveFragmentDepth`）を書くShaderでは、深度を書く全Pass（DepthOnly、DepthNormals、DepthNormalsOnly）が同じラスタ位置と同じ深度を書かなければ色が落ちます。そのため次を守ります。

- DepthNormals系の元HLSL（Lit、BakedLit、SimpleLit、Unlit、共通`DepthNormalsPass.hlsl`、`Terrain/TerrainLitDepthNormalsPass.hlsl`）もfork対象にし、Forwardと同じ深度へ写します。
- URP 17.6のParticle Passが使う`GetParticleVertexPositionInputs`は、Radialの頂点フックより前に定義されるため変換されません。Forwardと同じく、深度・選択のPassでもフック済みの`GetVertexPositionInputs`へ置き換えます。
- Shader Graphの物体用Pass（ForwardLit、Unlit、DepthOnly、DepthNormals、DepthNormalsOnly）は、`RadialWarpNode.hlsl`がURPのvert/fragを包んで深度を書きます。方向の正規化は`normalize`型で書きます。`v / length(v)`はGPUの最適化でPassごとに別の命令列になり、深度が数ulpずれてDepth Primingで画素が欠けました（`LogDepthGpuTests.GeneratedGraph_*`、`run-shader-graph-module-verification`で検査）。
- Scene Color を読む不透明な Unlit の色パスでは、同じ面を Lit の後に再描画したときの欠落を防ぐため、頂点変形後の三角形と視線の交点から深度を求めます。`RadialGlobalRenderSystem` がカメラごとに `OMNI_GRAPH_FACE_PLANE` を設定し、交点方式が無効なときは補間した位置から深度を求めます。対象条件は `REQUIRE_OPAQUE_TEXTURE`、`SHADERPASS_UNLIT`、不透明の組み合わせです。通常のマテリアルでもこの条件に該当します。回帰確認では GlitchEffect の効果あり・なしを同じ時刻に撮り、前景の不透明物による遮蔽も検査します。
- Radialを使わないCamera（RadialCameraが無い、または無効）で描くときも同じです。色Passの`GetVertexPositionInputs`は、深度のPassの`TransformObjectToHClip`と同じ`OmniRadialInvariantObjectClip`（precise）でclip位置を求めます（`RadialVertexHooks.hlsl`）。URP標準の関数（preciseなし）のままだと、同じ式でも命令列が変わってclip zが数ulpずれ、回転や拡大のかかった物体の色が三角形のかけら状に落ちました（材質だけ対数へ切り替わり、SceneのCameraにRadialCameraが無いOasisの岩と敷物。`LogDepthGpuTests.GeneratedLit_DepthPrimingEqualPreservesEveryCoveredPixelWithoutRadial`で検査）。
- 生成した対数のURP Shaderでこの契約が成り立つことは `LogDepthRegressionTests.ProductShaders_DepthPrepassesWriteFragmentDepthWhenForwardDoes` が検査します。Depth Primingを無効にしたときだけ正しく見えることを、対応済みの根拠にしません。
- 長い三角形の奥行き（新方式、面と視線の交点）: Lit・SimpleLit・BakedLit・Unlitの色・DepthOnly・DepthNormalsの10個の元HLSLは、`HlslRadialFacePlaneRewrite`が今の写しから新方式の写し（`Assets/Radial/Hlsl/FacePlane/`）も作ります。生成Shaderは、新方式のSubShader（先頭、タグ`"OmniRadialDepth" = "FacePlane"`、`#pragma use_dxc`と`#pragma require barycentrics`）と今の方式のSubShaderを持ちます。3頂点の値を読めない環境（WebGPU、古いGPU）では先頭が使えないので、Unityが今の方式を選びます。選択のPassも同じSubShaderの中で交点から奥行きを作り、OmniのGPUピッカーは目印のタグがある材質にだけ新方式のピッカー（`Hidden/OmniRadialGpuPickerFacePlane`）を使います。設計と確認結果は`DevelopmentDocs/refactoring-designs/20261113-1500-radial-face-plane-depth.md`。

現行の製品不変条件はURP Forward／Forward+です。Deferred／Deferred+は生成したGBuffer passの`LightMode`を非対応tagへ変更し、RadialCameraを含むSceneのPlayer buildではvalidatorが拒否します。標準meshのLit／ComplexLit／SimpleLit／BakedLit／Unlit、URP Particle、SpeedTree 7／7 Billboard／8、Terrain表面を専用sidecarで扱います。Spatial Mapping Occlusion／Wireframeはinline pass専用rewriteでRadial fragment depthを出力します。Terrainの地表パッチは、アルファなしのディフューズテクスチャでDiffuse Alphaを選んだレイヤーに、レイヤーのスムースネスを使います。Terrainのtree/detail foliageは地表と別の描画経路です。対応する素材をBindingで解決し、木のMesh／Billboard LODとdetailをTerrainDataから非保存の描画物として準備します。生成できない素材は対象のprototypeを除外して診断し、Shader変換だけで実描画やPlayerの受入済みとは判定しません。Shader Graph、VFX Graph、Decalは既存の専用変換経路を使用します（VFX Graph は下の節）。URP の 2D のシェーダー（Sprite・Mesh2D・Sprite Mask、VFX の Sprite 用の Graph）は Radial へ変換しません（2026-09-30 のユーザー判断 RENDER-2D-001、`OmniRadialExemptShaders`）。

ShadowCasterとMetaは描画カメラ基準のRadial投影を行わず、physical空間を維持します。ここでのphysical空間は、URPのshadow行列と`_WorldSpaceCameraPos`が前提とするnative Camera基準の線形空間です。caster・影受け・PBRの物理world位置は`OmniRadialShadowPhysicalPosition`（Logicalのobject-eye差分+native Camera位置）を正本とし、安全域内では`TransformObjectToWorld`と同じ点、Logical Cameraが安全域外でUnity Transformがproxyになった場合はcamera-relative位置になります。注入済みShaderのShadowCaster passは`RadialShadowCasterPass.hlsl`、TerrainLitは`HlslTerrainFamilyRewrite`の`ShadowPassVertex`、Shader Graphは`RadialWarpNode.hlsl`の`SHADERPASS_SHADOWCASTER`分岐で同じ関数を使います。URP標準ShadowCasterのままのcaster（未変換の独自Shader、SpeedTree等）は安全域外で影受けと別空間になり、影が消えるか別位置へ落ちます。標準meshのMotionVectorsは現在／前フレームのcamera packetとUnityの前フレームobject matrixから別々にRadial位置を復元します。画面全体のCamera MotionVectorsは、公開`UniversalRendererResources.cameraMotionVector`を通常Camera互換のOmni-aware Shaderへ差し替え、Radial depthを現在の論理相対位置へ逆写像してから前フレームのcurve／eye／centerで再投影します。初回または履歴欠落時はゼロ速度へfail closedします。URP 17.5標準Particle ShaderにはMotionVectors passが存在しないため、変換器が架空のpassを追加しません。VFX Graph／Shader Graphのmotion経路は各専用変換契約で扱います。XR Camera MotionVectorsは別resource経路のため、現時点の対応範囲に含めません。

Camera MotionVectorsの差し替え（SSAOのShaderも同様）は、対数への切替が完了したときに `RadialRenderingSwitch.EnsureRadialRendererResources` が保存し、Player buildへ含まれます。Shader内でcamera packetの有無を分岐するため、通常CameraとOmni Cameraが同じ共有resourceを使用できます。URP標準参照へ戻す処理は `OmniUniversalRendererResourceInstaller.RestoreDefault` で、Omni ManagerのShadersタブ「Camera MotionVectors / SSAO」欄のボタンと、開発用の `Menu Inventory` の「Omni 導入前の状態を再現する」 が呼びます。

URP更新時はアンカー不一致を部分変換せず失敗させます。Unity／URPを更新した後はsidecar再生成、validator、golden、生成Shaderコンパイルを必ず実行し、新版のpass構成を確認してから対応済みとします。

## 間接描画で生成する草の投影

`culledPositionsBuffer` から位置を構成する草は、インスタンスごとの位置、風、変形を適用した後の `worldPos` を使います。元ソース全文が登録済みの 2 版（Core.hlsl の明示的な include の有無）と一致した場合だけ専用の変換を適用します。バッファ名だけが同じ派生シェーダーには適用しません。

- 透視投影の接線方向の倍率を q = F(r) / r とします。対数投影後の同次座標 (X,Y,Z,W) の全成分を同じ正の q で割ると NDC を維持しつつ、目の位置と写像の中心が一致するときに補間の W が物理空間の値に戻ります。逆数の極端な増幅を防ぐため log₂ q は −60 から 60 までに制限します。正射影と写像が無効な場合は 1 です。
- 透視投影で双方が有限かつ W が正の場合、補正後の X、Y、W と物理クリップの各成分差がすべて 32 × 2⁻²³ × |W| 以内なら、物理クリップの X、Y、W をそのまま使います。Z は新旧 W の比で調整し、対数深度を維持します。これは通常の浮動小数点演算で生じる丸め差を抑えるための条件です。両投影がこれより離れる場合は写像後の座標を維持します。
- 霧は物理位置に対する通常のクリップ Z から計算します。テクスチャの被覆と LOD の判定を通過した後に、補間された `i.worldPos` を再投影して `SV_Depth` を出力します。写像を使わないとき、または有限かつ正の W を持つ有効なクリップ座標を得られないときはラスタ深度を使用します。
- 新しいキーワード、Pass、補間スロット、定数バッファは追加しません。ピクセルごとの再投影に演算が必要で、明示的な深度出力により早期深度テストが制限される場合があります。確認時には草と手前の物体との交差、アルファ境界、復元と再適用を含めます。

## Scene BRG sidecar

`RadialSceneBrgEditorIntegration` がScene BRG用のsidecarを管理します。

- 単位: sidecar Materialは元Material（Authoring Material）のGUIDごとに `Assets/Radial/BRG/Materials/<元GUID>_BRG.mat`、BRG Shaderは変換元Radial ShaderのGUIDごとに `Assets/Radial/BRG/Shaders/<Radial Shader GUID>_BRG.shader` です。同じMaterialを使う全Sceneで共有します。Shader Graphは元GraphがDOTS variantを持つため、sidecarは元Graphを直接参照します。その元GraphにはBRG Shaderが付ける`OMNI_BRG_SIDECAR`が無いため、`RadialWarpNode.hlsl`がDOTS variant（`DOTS_INSTANCING_ON`）でだけ同じ定義を足し、camera packetとobject値をDOTS instance dataから読ませます（足さないと、Unity側のposeを無効化した遠いLogical物体が描かれません。2026-10-07にCosmicScaleの地球で確認）。対応表はEditor用manifest `Assets/Radial/BRG/Editor/RadialBrgMaterialManifest.asset` です。
- 必要条件: backendがBRGなら、標準／対数のどちらでもsidecarが必要です（標準のSceneでもScene BRGが物体を描く。2026-10-01のユーザー判断、`CurrentWork.md` の SAMPLES-BRG-001）。標準Materialは対応する生成Radial ShaderからBRG Shaderを作ります。要るのはRadial Shaderだけで、Radial Materialの写し（`Assets/Radial/Project` など）は作りません（sidecarは元Materialの値を写し、ShaderだけをBRG版にするため。以前は写しを作ってそのShaderを読んでおり、対数への切替が元MaterialのShaderを直接差し替えるようになった後は、標準へ戻した直後の自動準備だけが全Materialの写しを1件ずつ作って取り込んでいました。URP 3DサンプルのTerminalでRefresh 71回、34.6秒）。Legacy backendでは描画に使いませんが、backend切替に備えて準備は続けます。準備失敗のConsole出力はBRGではError、LegacyではWarningです。これはEditorの話です。Player Buildでsidecarを用意しSceneへmanifestを埋め込むのは、対数を使うビルドだけです（下の「Player Build の関与範囲」）。
- 契機: InitializeOnLoad後、Scene開閉、`projectChanged`、Undo／Redo、構造・Renderer・Material・Shaderの変更通知、Play切替を `EditorApplication.update` の同じ更新境界へ集約し、ロード済みSceneのMaterialを収集します。Omni Managerの表示や標準／対数のラジオには依存しません。自分が発行した `SaveAssets`／`Refresh` による `projectChanged` は件数分だけ無視し、自己誘発の再準備を防ぎます。
- 3段階の準備: (1) 書込み前に、全MaterialのAuthoring正規化、Radial基礎Shader（無ければ生成）、BRG変換元Shaderの解決、BRG Shader本文の変換を検証します。(2) BRG Shaderを書き込み、全件のImport成功を確認します。(3) その後にだけsidecar MaterialとManifestを更新します。後続Materialの失敗で、Manifestに載らない書換え済みsidecarを残しません。
- 頂点・フラグメント入力struct: program本文に無ければ、HLSLINCLUDEとinclude先（Assets/、Packages/、相対path）を辿って宣言を探します。include先の宣言は他Shaderと共有されるため書き換えず、`UNITY_VERTEX_INPUT_INSTANCE_ID` を持つ場合だけ `UNITY_SETUP_INSTANCE_ID` を補います。持たない、または見つからない場合は変換を失敗させます。
- Fail Closed: 準備に失敗すると、Serviceは準備保留となり、成功するまで再構築・Rendererの引き継ぎ・常駐データ更新を行いません。失敗した集合を突合済みとして扱わず、次のmembership通知でも再検証します。
- 生成に失敗した元Shader: 生成器を呼んでもRadial Shaderを作れなかった元Shader（`SetTexture`を使う固定機能のShaderなど）は、そのEditorのドメインの間、自動準備では生成を繰り返さず、記録した同じ理由で失敗します（生成器は失敗のたびにConsoleへエラーを出し、自動準備はScene開閉や `projectChanged` のたびに走るため）。元Shaderの内容・取り込み設定、登録した代わりのShader（`OmniRadialShaderSubstitutes`）が変わったとき、Omni ManagerのScene BRGタブの再確認、Build Settingsを含む全体生成、ドメインの読み直しの後は、生成を試み直します。Scene BRGのConsole出力は直前と同じ失敗なら繰り返しません。失敗は準備結果（Managerの表示）に残り、Scene BRGは準備保留のままです。
- 状態: 段階、元Material、元Shader、BRG変換元Shader、理由、影響するロード済みRendererを `RadialSceneBrgPreparationReport` として保持し、Omni Managerの「Scene BRG」タブが表示します。Managerからの再確認・再生成は要求だけを出し、次の更新境界で実行します。
- 全体生成: `GenerateSidecars`（Managerの全体生成、自動化の `generate-scene-brg-sidecars`）はBuild Settingsの有効Sceneとロード済みSceneのsidecarを全件生成し、Manifestをその集合で置き換え、対象外になった生成BRG Shaderを削除します。
- Terrain系: URPの `TerrainLitInput.hlsl` は `_Splat0_ST` や `_Metallic0` などのMaterial propertyを`_Terrain` cbufferへ置くため、そのままではBRGがSRP Batcher非互換として描画を拒否します。BRG Shader生成時に、対象ShaderのPropertiesに宣言された `_Terrain` の変数だけを `UnityPerMaterial` へ移した複製を`Assets/Radial/BRG/Hlsl/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitInput_<Radial Shader GUID>.hlsl` に作り、includeを差し替えます。Terrain componentが供給する宣言外の変数（`_SmoothnessSource0` など）と `#ifdef` 内の変数は `_Terrain` に残します（`UnityPerMaterial` は全変数がPropertiesに宣言され、全Passで同じ形である必要があるため）。移す変数が無いShader（TerrainLitBase）は元のincludeのままです。構造が想定と違う、条件付きのMaterial propertyがある、解析できない宣言にMaterial propertyが含まれる場合は部分変換せず失敗します。
- MotionVectors: `RadialObjectMotionVectors.hlsl` の `#include_with_pragmas` は、DOTS必須pragmaと重複する `multi_compile_instancing` を避けるため `#include` にします。その際に失うpragma（vertex／fragment、FoveatedRenderingKeywords）はPassへ明示し、`target`、`multi_compile_instancing`、optional DOTS pragma、DOTS.hlslだけを除きます。Unityはentry pragmaの無いPassを黙って捨てるため、includeが読めない場合やentry pragmaが揃わない場合は変換を失敗させます。
- UsePass: `UsePass "Shader/Pass"` の参照先がOmni RadialのShaderLabなら、参照先のBRG Shaderを先に生成して `Omni/Generated/BRG/<GUID>/Pass` へ差し替えます。参照先を変換できない場合は、非DOTSのPassをBRGへ混ぜずに失敗します。
- 依存Hash: Hashには生成器の版（`SidecarGeneratorSchema`）を含めます。生成規則を変えたら版を変え、既存sidecarを1度ずつ再生成させます。Hashの確定は今回作り直したentryだけに行い、他Sceneのentryは変更しません（作り直していない古いsidecarへ最新Hashを付けて陳腐化を隠さないため）。
- 準備完了はsidecarとManifestの整合を示すだけで、BRGの描画受理やGPU画像の正しさを示しません（Object MotionVectorsの未検証部分は `CurrentWork.md` の RENDER-BRG-MV-001）。描画受理は、BatchDrawCommand拒否のConsoleエラー、マゼンタ、Legacyとの画像比較で確認します。
- SRP Batcher非対応のShader: URPのSpeedTree（7、7 Billboard、8）はMaterial propertyを`UnityPerMaterial`の外に置く（`_WindQuality`、`_Cutoff`、`_Color`）ため、BRGがDraw Commandを拒否して何も描きません。これらとRadial版を使うRendererは`RadialSceneBatchRendererExclusion`がShader名の完全一致でScene BRGから外し、通常のRadial MeshRenderer経路に残します（2026-10-07）。準備時にSRP Batcher互換を判定する方法は無く（`ShaderUtil.GetSRPBatcherCompatibilityCode`のReflection呼び出しはEditorを落とす）、一覧に無いShaderは描画時の拒否エラーで見つけます。
- Materialの差し替え: Scene BRGは、引き受けたRendererの`sharedMaterial(s)`の差し替えを検知しません。差し替えた側が`RadialSceneBatchRendererService.RequestRebuild()`を呼び、自動化ではsidecarの準備の後に`ProcessPendingChanges()`で消化します。作り直した直後は常駐データが揃っていないことがあり、Moduleの撮影では、撮影の前にSceneの有効なCameraで2回描きます（2026-10-07にModuleの撮影で観測）。

### Player Build の関与範囲

- 決定（2026-10-09 のユーザー判断、`CurrentWork.md` の IMPORT-BUILD-001）: 対数を使わない Player Build には Omni は関与しません。Scene BRG の準備、Render Objects の上書き Pass の検査、BRG sidecar の生成、Scene ごとの BRG manifest の埋め込み、対数版の Shader の準備（`OmniRadialBuildPreparation`）、variant の予算（`OmniShaderBuildGuard`）、描画経路・Light Probe／APV 空間・DOTS・VFX・比較 Scene の検査を、どれも行いません。そのビルドの Player は Scene BRG を使わず（manifest が無い）、Unity の MeshRenderer で描きます。
- 対数 Player Build では、ビルド対象の Scene が参照し、変換台帳とBRG manifestの両方に登録された `Assets/` の単独の Material について、Unity が取り込んだ未保存の状態を個別に保存します。同期取り込みで依存ハッシュが確定した後、その Material の sidecar を更新します。ビルドする各 Scene の検査では、従来の依存ハッシュと sidecar の検査を行います。これにより、Player Build 中の保存で元 Material のハッシュが変わり、同じ設定の sidecar が古いと判定される経路を防ぎます。
- 判定（`OmniBuildRadialScope`、`Assets/Omni/Core/Converter`）: ビルドする Scene のどれかが、Manager が対数を記録している（ビルドの Scene の写しへ RadialCamera を付ける）／有効な RadialCamera（Component の有効だけを見る。GameObject の有効は実行中に変わり得るので見ない）／RadialCameraToggle（実行中に RadialCamera を有効にする）／RadialCamera を含む Prefab などの資産の参照／`Assets/Radial` の生成物の参照、のどれかに当たれば対数を使うビルドです。標準へ戻す切替は RadialCamera を消さずに無効にするので、無効な RadialCamera だけの Scene は対数を使いません。
- Scene は開きません。`AssetDatabase.GetDependencies`（取り込み済みの依存の記録。Prefab の入れ子とバイナリの Scene も含む）で script と生成物の参照を調べ、RadialCamera が Scene ファイル自身にあるときだけ、保存された YAML からその Component の `m_Enabled` を読みます。Preview／Additive で開くと、全資産の読み込みと [ExecuteAlways] の OnEnable（RadialCamera の有効化の通知から Scene BRG の検査し直し）が走り、Additive では利用者の Scene の構成も変わるためです。
- Fail Closed: Scene が見つからない、テキストで保存されていない、RadialCamera の script が見つからない、`m_Enabled` を読めない、判定する Scene が無い、のどれかなら対数を使うものとみなし、従来どおり準備と検査をします（ビルドログに Warning を 1 行）。
- ビルドの Scene: `BuildPlayerProcessor.PrepareForBuild` が受ける `BuildPlayerOptions.scenes` で判定します（Build Settings からのビルドも `BuildPipeline.BuildPlayer` も、native のビルドが `BuildPipeline.PreparePlayerBuild` から呼ぶ。2026-10-09 に UnityEditor.CoreModule の IL で確認、実ビルドでの確認は未）。受けられなかったビルドは、Build Settings の有効な Scene と `OmniRadialBuildPreparation.Prepare` が受けた Scene の和で判定します。どちらでも、対数を使わないと判定したビルドで、実際に処理された Scene が有効な RadialCamera を持つ（判定に入っていない Scene は改めて判定する）と分かったら、ビルドを止めます（`OmniBuildRadialSceneBackstop`、Scene の処理の最後）。
- 標準の Player（対数を使わないビルド）は manifest を持たないので、Scene BRG のサービスは起動時に manifest が無いことを静かに受け入れ、Legacy（Unity の MeshRenderer）で描きます。Error にするのは、この実行で RadialCamera が有効になった後、manifest の entry が無効または衝突しているとき、Editor のとき、です（`RadialSceneBatchRendererService.ShouldReportMissingManifest`）。
- 実行時に作られる Material: `new Material(sharedMaterial)` で作った Material や、どのビルドの Scene も参照しない Prefab の Material には、BRG 用 Material（sidecar）が無く、Scene BRG の有効化を止めます（`BRG sidecar is missing ...`）。Editor は、永続資産へ戻せない Material を使う Renderer だけを自動所有から外して通常経路へ残します（`RadialSceneBrgUnmappedMaterialRegistration`）。Omni の実行時クローン（`X (Omni Runtime)`）は、元の Material が分かれば対応済みとみなします（元が実行時に作られた複製でも。これを除外する変更は、実行時クローンを使う既存の描画テスト `NearClipRenderTests` を壊したので取り下げました）。Player にはこの判定が無いので、その Renderer に `RadialSceneBatchRendererExclusion` コンポーネントを付けて通常経路へ残すか、ビルドの Scene が参照する Material 資産を割り当てます（失敗文の末尾に案内を出します）。Prefab から実行時に生成する Material を自動で扱うかは未決です。
- ビルドログ: 判定はビルドの最初に 1 行出します（`[Omni][Build]`。対数を使わないビルドは Log、判定できないビルドは Warning）。入口は `OmniBuildRadialScope.IsStandardPlayerBuild(report)` が true なら何もせずに戻ります（`report` が null の Play の開始・テストからの直接の呼び出しと、AssetBundle のビルドは従来どおり）。
- テスト: `OmniBuildRadialScopeTests`（`run-shader-pipeline-validator-tests`）。

## 比較Scene

URPとRadialを並べて見比べる検証Sceneは、全ての列で元のMaterialを保存し、Radialの列は比較スコープだけが差し替えます（追跡する資産はRadialの生成物もカタログのforkも参照しない）。

- 列の印: `RadialComparisonColumn`（`Assets/Developer/Verification/Core/Runtime`、`Urp`／`RadialIdentity`／`RadialLog`／`RadialLogBrg`）。印の無いRadialの列は、`RadialComparisonAssets`（`Assets/Developer/Verification/Core/Editor`）に登録したRadial版の候補のMaterial（Lightingの検証の`Omni*.mat`、保存はURP Lit）で示します。
- 比較スコープ: `RadialComparisonScope.Apply(scene)`が、印の下のRenderer、Terrainの`materialTemplate`、`StandardUrpShaderExplicitPassFixture`のRadialの列、候補のMaterialの枠、`LightingVerificationController`の対数側の見本を、`RadialMaterialPreparationService.TryEnsure`の生成物へ差し替え、Disposeで戻します。開始時に未保存の変更が無かったSceneは、戻した後も未保存の変更なしに戻します。Lightingの撮影は`Apply`だけを使います。BRGの準備と消化（`PrepareLoadedSceneSidecarsForAutomation`と`ProcessPendingChanges`）を挟むとScene BRGが有効になり、標準側のCameraにも部屋が写らなくなって、APVと反射の撮影が壊れました（2026-10-07、別セッションが隔離環境で二分探索して確定）。Scene BRGの列を撮るModuleのビルダーとTerminalの影の分離は、それぞれ自分で準備を呼びます。
- Play／Player Build: `RadialComparisonPlayAndBuild`が、Playの開始時とPlay中に読み込まれた比較Scene、Build用の比較Sceneの写しへスコープを当てます（戻しません）。Buildの前に候補のRadial版を作り、用意できなければBuildを止めます。
- 全体切替との関係: `OmniComparisonAssets`（Converter）に検証側が判定を登録し、ロード済みScene範囲の対数切替は比較Sceneがあれば止め、Project範囲では比較用のMaterialを対象外にします。テストが比較Sceneを全体切替の題材にするときは`OmniComparisonAssets.SuspendForTests()`の間だけ保護を止めます。
- Edit Mode: `RadialComparisonPlayAndBuild`が、比較Sceneを開いた次の`EditorApplication.delayCall`で差し替え、`sceneSaving`・`sceneClosing`・`beforeAssemblyReload`・`ExitingEditMode`で戻し、`sceneSaved`・`EnteredEditMode`・Domain Reloadの後に差し替え直します（2026-10-07、ユーザー判断）。開いた直後に同じ処理の中でSceneを調べる自動化とテスト（Moduleのビルダーの現行判定など）は、差し替える前の状態を見ます。差し替え中にRadialの列のRendererのMaterialを手で替えても、戻す時に保存していたMaterialへ戻ります。
- 比較の列を持たない検証Scene（Vfx/Modules、Shaders/Graphs、Isolation など。`OmniVerificationSceneControls`を持ち、`RadialComparisonAssets.IsComparisonScene`が偽）: 保存するSceneはURPのMaterialのままで、URPのMaterialは対数描画では描かれない（Fail Closed）。Playで対数描画（Radial）が有効な間だけ、`RadialVerificationPlaySwap`が`RadialComparisonScope.ApplyAll`でVFX以外の全RendererとTerrainをRadial版へ差し替え、標準描画へ切り替える（`OmniVerificationSceneControls.RadialEnabledChanged`）と元へ戻す。Radial版を用意できないMaterialはURPのまま残して警告する。Edit Modeでは差し替えない（Moduleの撮影は自分で差し替える）。比較の列を持つSceneでは、URPの列は対数描画のON中、Radialの列は標準描画のOFF中は描かれない（それぞれの契約を満たす経路だけが映る。仕様）。
- 現時点の制限: `Fixtures/Shaders/Graphs`、`Vfx/Modules`、`GraphSamples`は、それぞれの差し替え（`ShaderGraphModuleVerification`、`VfxModuleVerification.MaterialSwap`、`GraphSampleRadialMaterials`）のままで、比較スコープへまとめていません。

## VFX Graph

- VFX の表示用シェーダーへの Radial のパッチ（`RadialVfxShaderPatcher`、schema 11）は、取り込みのたびに `RadialVfxImportHook` が当てます。フックが入った後に取り込まれる VFX は全てが対象です（フックより前に取り込まれた VFX の扱いは下の「依存」）。注入のコードは Radial カメラのとき（`_OmniRadialCamera_State.x`）だけ効き、標準のカメラの描画は変わりません。
- VFX Graph 17.6 は、ネイティブの取り込みから `VisualEffectResource.onCompileResource`（グラフを編集中は `onEarlyGetAuthoringCompileData`）を呼び、パッケージがグラフから生成したソースで、desc を返す前にシェーダーのオブジェクトを作ります。フックは、この2つの internal なコールバックを包みます。返った desc の各タスクの材質のシェーダーを、パッチ済みのソースで `ShaderUtil.UpdateShaderAsset` により作り直します（同じオブジェクトが取り込みの結果に入る）。ソースの文字列だけを書き換えても描画には反映されません。
- 以前の「外部化した `.vfxshader` と manifest」の方式は、17.6 ではパッチ済みのシェーダーが使われず、manifest だけで Ready と報告していました（2026-10-04 に確認し、削除）。
- 表示用の compute（並べ替えなど）は、公開の作り直しの API が無いので対象外です。位置の写像は描画シェーダー側にあります。
- 空間の約束（メッシュの Radial Lit と同じ。`RadialVfxInject.hlsl`）:
  - ラスタ（clip・view・前フレームの clip）は、写像後のカメラ相対の位置で描きます。
  - `RadialVfxImportHook` は同一粒子系のタスクで異なるシェーダーを数えます。深度を書き込む不透明なアルファクリップ出力が同種で複数ある場合に、次の処理を適用します。非 Radial、正投影、精密な Logical 変換、アンカー付きの出力では従来の投影とラスタ深度を使います。影の投影は変更しません。
    - 単一コマの Flipbook の Unlit Quad は、頂点ごとに圧縮した深度を補間すると面の前後関係が逆転することがあります。`DepthOnly`、`DepthNormalsOnly`、`UniversalForwardOnly` は、UV と物理位置を物理投影の W で透視補間し、面上の位置を画素ごとに写像して同じカメラ深度を出力します。
    - UV0 を使う Unlit Shader Graph は、カメラ用の Unlit、DepthOnly、DepthNormalsOnly、GBuffer で clip の全成分に同じ倍率を掛け、写像後のラスタ位置と深度を保って物理投影の W に戻します。テクスチャのサンプリングとアルファクリップは Graph の式を使います。
  - `TransformPositionVFXToWorld` は、照明用の物理 world 位置（URP が期待する絶対 world）を返します。VFX はこの値を `VFX_VARYING_POSWS` に入れ、URP の `VFXLit.hlsl` が照明・影座標・追加ライト・APV・反射に使います。視線は URP の本来の計算です。
    - 原点から遠い VFX は、表から求めた物理の「対象 − 視点」に native カメラの位置を足します。
    - 以前（schema 6 まで）は、写像後のカメラ相対の位置を返していました。Lit の出力（URP Lit Quad・Mesh・Quad Strip）が、写像のずれと `_WorldSpaceCameraPos` 分の原点のずれを含む位置で照明されていました（2026-10-04 に修正）。
  - world 位置を受け取る `VFXTransformPositionWorldToClip` / `VFXTransformPositionWorldToCameraRelative` は、物理 world 位置を写像してラスタへ移します。
    - 対象: 立方体の出力の clip、球の深度、出力更新の compute。
    - 以前は、写像後の位置へもう一度写像がかかっていました。
  - World 空間の距離ソートは、写像後の「対象 − 視点」の距離で並べます（`OmniVfxSortPositionRWS`）。
  - シーン深度から作る処理は、写像後の深度を物理の距離へ戻してから、物理の距離（薄める距離、`worldToDecal`）と比べます（2026-10-05）。
    - 写像は視線の向きを保つので、同じ画素の「シーン」と「この粒子」は同じ視線の上にあり、視線方向の距離だけを逆写像すれば足ります（`RadialUnmapDistance`）。
    - 標準の VFX Graph 出力で平面プリミティブまたは Mesh の物理頂点を特定できる描画パスは、視点中心の透視写像で画素深度を再計算します。頂点から渡す同次座標にラスタの W と物理投影の W の比を掛けることで、UV の補間を保ったまま画素の物理位置を求めます。Logical Transform と VFX Anchor のカメラ相対位置は、同じ描画で共有する指数と補間する仮数に分けて渡します。Forward と、同じ面を描く DepthOnly／DepthNormals は共通の深度符号化を使います。既存の深度出力や補間セマンティックと衝突する場合は、パス名を診断に出して変換を停止します。
    - 視点が写像の中心から離れた表示、正投影、および剛体アンカーの Logical 投影では既存のラスタ深度を使います。この注入は Shader Graph の出力、Shadow、Decal、Motion Vectors には適用しません。`SV_Depth` を出力する描画では、GPU が早期深度判定を制限する場合があります。
    - Soft Particle: `VFXSampleDepth` を「この粒子の深度 + 物理の距離での差」に当たる深度へ置き換えます（`OmniVfxSampleDepthForSoftParticle`）。
    - Shader Graph の VFX 出力は URP の `Varyings.hlsl` で粒子を投影します。この投影だけを VFX の Radial 経路へつなぎます。Graph の `Scene Depth (Eye)` はシーンの深度を物理メートルへ戻し、Graph の物理 `Screen Position.w` と比較できます。Oasis 砂塵のように Graph の式で透明度を計算する出力で使います。
    - Decal の出力: 体積の頂点を写像し、受け面の位置の復元（`ComputeWorldSpacePosition`）を逆写像で物理の world へ戻します（`OmniVfxDecalComputeWorldSpacePosition`。メッシュの Decal と同じ約束）。体積の背面は `ZTest Greater` で描きます。頂点から補間した深度は H2 の受け面の深度と比べられないので、頂点の投影の入口（VFX の空間と world の 2 つ）はどちらも far 面へ固定します（`OmniVfxDecalVolumeToFarPlane`）。
    - 目が写像の中心にない描画（観察者・比較の目・Scene View の表示残差）は、Soft Particle では元の値を使います。
    - 頂点だけを写像する出力は、四角形の内側の深度が写像後の曲面に厳密には沿わないので、Soft Particle の縁（受け面との交線）で色が少しずれます（採点の許容は Module ごとに `NearErrorP95`、10_SoftParticle は 0.10）。
  - Fail Closed: URP の VFX Lit を使うパスに注入（目印 `OMNI_RADIAL_VFX_PHYSICAL_LIGHTING`）が無ければ、パッチを当てずに対応外として理由を出します。状態は Stale／Faulted になり、Player build の validator が止めます。
  - 確認の Scene: `Assets/Developer/Verification/Core/Fixtures/Vfx/Modules/`（出力ごとに1つ）。採点は `VfxModuleVerification` です。
    - 近い群で、標準と Radial の画像が一致すること（写像は視線の向きを保つので、照明が物理位置で計算されていれば、違うのは深度だけ）。
    - 遠い群で、同じ場所の参照メッシュと形・明るさが一致すること。
- 注入は、VFX パッケージの `VFXCommon.hlsl` の後ろにだけ入れます。URP の `VFXCommon.hlsl` はそれより先に include されるので、その後ろに入れると、まだ定義されていない `TransformPositionVFXToWorld` を参照してコンパイルできません。
- 依存: フックが取り込んだ VFX は custom dependency `Omni/RadialVfxPatch` に依存します。hash は patcher の版と、`Assets/Omni/Core/Runtime/Sharders` の HLSL の内容から作ります。注入シェーダーを変えると、`RadialVfxAssetPostprocessor` が hash を更新して取り込み直させます。
- フックより前に取り込まれた VFX（Omni を入れる前からあった VFX など）は、custom dependency を持たず、パッチの無いままです。自動で取り込み直すのは「使う VFX」だけです（2026-10-09 のユーザー判断、IMPORT-SPEED-001 の案C。以前は待機中にプロジェクトの全 VFX を取り込み直し、URP 3D Sample で 62 件・82 秒かかっていた）:
  - 使う VFX（`RadialVfxUsage`）: 読み込み済みの Scene の VisualEffect の `visualEffectAsset`（未保存の変更と Prefab のインスタンスを含む）と Scene のファイルの依存（Prefab 経由の参照を含む）の `.vfx`、および Build Settings で有効な Scene のうち RadialCamera を使う Scene の依存の `.vfx`（Player Build の検査 `RadialVfxBuildValidator` と同じ判定）。
  - 時機: ドメインの読み込み、Scene を開く・保存する、Build Settings の Scene の一覧が変わる、のたびに、待機中の delayCall で、使う VFX のうちパッチの無いものを1回の Refresh で取り込み直します。Build Settings の Scene の依存を辿るのは、依存の hash か有効な Scene の一覧が前回の確認（`Library/OmniRadialVfxPatch.hash`）から変わったときだけです。取り込み直してもパッチが付かない VFX は、同じ hash の間は待機中には再び試しません（Console に1回出す。切替と Player Build は Fail Closed で止める）。
  - Resources・Addressables・コードからだけ読み込む VFX は Scene の依存に現れないため、未処理の `.vfx` を Project ウィンドウで Reimport する。Shaders タブは `RadialVfxPatchCensus` で未適用の件数とパスを表示する。資産ごとの結果は SessionState に残し、取り込み・削除・移動のあった `.vfx` だけを数え直す。Scene 参照からの自動取り込みは `RadialVfxBackend.ForceReimport` でまとめて処理する。
  - 使う VFX の集合と数え方の純関数のテストは `RadialVfxUsageTests`。
- 状態（`RadialVfxBackend`）: フックが入っていること、および各 VFX 資産の描画シェーダーが目印 `_OmniRadialVfxPatched` を公開していることで判定します。パッチの無い VFX のシェーダーは Properties を公開しないので、判別できます。internal のコールバックが見つからない版では、Faulted（Fail Closed）です。
- 制約: Renderer の MaterialPropertyBlock は、VFX の出力シェーダーに届きません（instancing の有無によらず、2026-10-04 に確認）。
- 制約: VFXRenderer は `Renderer.bounds` / `localBounds` の上書きを受け付けません（書いても読み戻すと VFX 自身の Bounds のまま、2026-10-04 に確認）。カリングは常に VFX 自身の Bounds（Graph の Bounds を Unity Transform で写したもの）です。共有の経路がカメラごとに書く VFX の一時 Bounds（`RadialVfxRendererRegistry`）も効いていません。
- 原点から遠い VFX（`RadialVfxAnchorTable`）: VFX と同じ GameObject の Logical Transform が安全域外のとき、表の番号（最大 32）を割り当て、代理の Unity Transform の world 位置を番号の印（原点から 0.5 m 以内、x = (番号 + 1)/64 m、y = −3/256 m、z = 7/1024 m）にします（回転は論理姿勢のまま、world 倍率 1）。カメラの描画の直前に、共有のカメラの情報と同じ順序付きのコマンドで global の配列 `_OmniVfxAnchors` を配ります（番号ごとに、(対象 − 写像の中心) の仮数と指数、基底、法線、前フレームの値、VFX の局所空間でのカメラの位置）。出力シェーダー（`RadialVfxInject.hlsl`）は、VFX の object-to-world 行列の平行移動から番号を読み、表の値と camera packet（曲線・眼）で、メッシュの精密な経路と同じ写像をします。カメラ正対の向き（`GetViewVFXPosition`）も表の値を使います。表が無効なカメラ（Radial でない、影、Decal の出力）では描きません（Fail Closed）。
  - 印を動かすのは、カリングが VFX 自身の Bounds を使うためです。描画中に有限の物理原点へ移る Radial カメラでは、印もカメラの視錐台内へ移し、`_OmniVfxAnchorTagFrame` の原点と倍率で復号します。描画後は通常の印へ戻し、次のカメラで再評価します。物理原点の代理を使わない Radial カメラでは通常の印を使うため、原点付近が錐台の外にあるとカリングされる場合があります。
  - 対応しないもの: VFX の GameObject 自身に Logical Transform が無い場合（親だけにある場合を含む）、33 個目以降、World 空間のシステムの重力など Unity の座標を使う計算、カメラの位置を向く向き（VFXCommon の中の関数が使うもの）。代理の Unity Transform を使うほかの部品（音源など）も位置が合いません。
  - Radial でないカメラでは、表の値を配らないので描かれません（Fail Closed）。
  - 確認の Scene: `Assets/Developer/Verification/Core/Fixtures/Vfx/FarLogicalAccretionDisk.unity`（原点から 1e20 m の Logical 位置のブラックホールの子の粒子の円盤と影の球）。
- コードからの組み立て（Editor）: `VfxGraphAuthoring.Author(path, build)` が空のグラフから `.vfx` を作り直し（既存の GUID は保つ）、`VfxGraphBuilder` で Context・Block・Custom HLSL・公開パラメーターを組みます。VFX Graph の編集 API は internal なので反射で使い、必要な型が無い版では `CheckEnvironment` が理由を返して組み立てを始めません。取り込みのたびに上のパッチが当たります。公開プロパティの型の確認（`RequireExposedProperties`）は互換な型を一致とみなします（VFX Graph はテクスチャを基底の `Texture` で報告します）。

## 検証

Generator変更時は、対応するcorpus、sidecar materializer、ShaderGraph harness、Terrain shader closure、命名契約、Material収集テストを選びます。自作Shaderの機械判定とAI変換依頼を変えたときは、`Omni.Editor.Manager.Tests` の `OmniCustomShaderJudgeTests`、`OmniSilentWarpScannerTests`、`OmniGeneratedShaderCompileCheckTests`、`OmniCustomShaderConversionConfirmationsTests`、`OmniAiConversion*Tests`、`OmniAiPrompt*Tests` を選びます（一覧と実行方法は [Verification.md](Verification.md)）。実行入口と結果の扱いは [Verification.md](Verification.md) を参照してください。生成物が存在すること、文字列置換が成功すること、画像が背景だけで一致することは、変換契約の十分な証拠ではありません。
