# 照明責務の読み取り調査

対象: D:\Unity\6.6\Omni。2026-09-27。production code / Assets変更なし、Unity操作・試験実行なし。本文の行番号は調査時の実コード。HEADは並行作業で移動し得るため末尾の保存時HEADとhashを参照。ルールは共有AI_RULES、実AGENTS、Docs/README、OmniUniversalInvariantsを読んだ。限定調査でありReverse一式生成ではない。

## 確認事実

以下のパスは対象ルートからの相対パス。L=Assets/Omni/Runtime/Lighting、B=Assets/Omni/Runtime/BatchRendering、E=Assets/Omni/Editor/BatchRendering、T=Assets/Development/Tests/EditMode。

| 定義元 / 実利用者 | 入出力・単位・原点・基底 | 所有と寿命 | 無効値・失敗契約 / CPU・GPU | 既存テストと未確認 |
|---|---|---|---|---|
| L/OmniLightingSpace.cs:34-83 / Assets/Omni/Verification/Editor/LightingVerificationSceneBuilder.cs:2702-2707、Assets/Omni/Verification/Runtime/LightingVerificationController.cs:28,46,60 | Logical Position3→有限float Unity world。Logical位置からlogicalOriginのworld位置をLogicalで減算→TryToFloat3→LightingSpaceRoot.TransformPoint。逆はInverseTransformPoint→Logical Vector3→原点へ加算。Logical原点のrotation/scaleは読んで捨てる。有限RootのTRSを使う。物理メートルなどの追加換算は当該クラスにない。 | serialized logicalOrigin と lightingSpaceRoot を持つMonoBehaviour。Configureは代入のみ。null lightingSpaceRoot は自分のtransform。 | logicalOrigin null、差分/float変換失敗、最終非有限でfalse。巨大絶対値を先にfloat化しない。CPU APIでGPUの直接注入を持たない。 | Assets/Omni・Assets/Development検索では変換2メソッドの呼出しが定義以外に見つからない。fixtureがComponentを保持/Configureしている事実と、描画照明へ実使用していることは別。直接の変換試験を調査範囲内で未発見。 |
| L/OmniLightProbeSpace.cs:13-60 / B/RadialLightProbeSampling.cs:53-68、APV Runtime、Authoring/Guard | displayWorld Vector3→bakedWorld Vector3。displayRoot.InverseTransformPoint→bakedRoot.TransformPoint。null bakedRootはidentity world。position変換はrotation/scaleも含む。Logical raw入力ではない。 | serialized bakedSpaceRoot、ExecuteAlways、static LightProbeSpaceChanged。Configureで参照変更、OnEnable/Disable/Validateで通知。B/RadialSceneBatchRendererService.cs:1307-1337 がrebuildを要求。 | 入力と最終位置をfloat.IsFiniteで検査。matrix determinant/基底互換性は検査しない。CPUサンプル位置だけ。SH係数の回転やGPU法線の基底変更はこのComponentにない。 | T/OmniRuntime/BatchRendering/OmniLightProbeSpaceTests.cs:13平行移動、33異なる回転のRootへの位置変換、66 NaN、85 null requirement、103係数/通知保持、175通知、200-318サンプリング。rotation付き照明結果のGPU一致はNOT RUN/未発見。 |
| B/RadialLightProbeSampling.cs:19-68 / B/RadialSceneBatchBackend.Build.cs:814-836、E/OmniLightProbeSpaceBuildGuard.cs:125、Validator | renderer.probeAnchor.positionがあればそのworld値を直採用してmappingを迂回。なければresident objectToWorldの第4列（表示位置）→親OmniLightProbeSpace→baked位置。spaceなしはdisplay worldを直採用。 | 呼出し時のrenderer/行列。static stateless。 | renderer null、anchor非有限、display非有限、map失敗でfalse+理由。ComputeResidentSHCoefficientsは失敗をInvalidOperationExceptionへ。lightProbeUsage OffはambientProbe、その他はLightProbes.GetInterpolatedProbe(position,renderer)→SHCoefficients。CPU係数をGPU metadata unity_SHCoefficientsへ送る。 | 上記Tests:200、232、266、293、318が映射/anchor優先/world/null/非有限。巨大float位置で既に失われた精度をここでは復元できない。 |
| L/OmniAdaptiveProbeVolumeSpaceContract.cs:13-65 / Runtime:54、Authoring:65、BuildGuard:131 | display,baked Matrix4x4 + baked有無 + active count→worldOffset Vector3。null bakedはidentity。3基底列一致の時だけdisplayOrigin−bakedOriginを返す。float world単位。 | 純粋static。APV限定の基底許容誤差1e-5、det最小絶対値1e-12を所有。 | mapping count !=1、非有限/特異matrix、基底差、offset非有限はfalse+理由。CPUからURP公式worldOffsetへ。C#のoffsetの符号はPackage HLSL減算と一致。 | T/OmniManager/OmniAdaptiveProbeVolumeSpaceTests.cs:90-179にworld identity、平行移動、明示baked、回転/scale差、複数mapping、非有限。matching scaleのほぼ特異Root拒否は410。 |
| L/OmniAdaptiveProbeVolumeSpace.cs:29-167 / Authoring、Update、OnEnable/Disable | OmniLightProbeSpace.BakedSpaceRootを共有しContractで計算。active mappingはロード中の全インスタンスで単一制約。APVは平行移動だけ。 | static HashSet ActiveMappings。Component enabled期間、Updateで再適用、OnEnable/Disableで全mapping refresh。Volume.profileの実行時cloneのみ更新。CurrentWorldOffset/IsApplied/lastLoggedFailureを所有。 | 同Scene bakedRoot、専用Volume active/global/priority=float.MaxValue/weight1/blend0必須。失敗時override解除、IsApplied=false、Play時に理由重複を避けたerror。共有profileは変更しない。 | Tests:197共有profile維持、235 transform refresh、262無効基底解除、771別ロードScene競合。専用Volume範囲/複数camera/render順の実画像・性能はNOT RUN。 |
| E/OmniAdaptiveProbeVolumeSpaceAuthoring.cs:26-234、ContractState:237-428 / fixture installer | displayRootとbakedRootを保存契約へ構成。APV Contractを前検証し、LightProbe Authoringを再利用。独立したAPV数学の再実装なし。 | Editor操作単位。Undoグループ、初期状態snapshot、失敗rollback。既存VolumeはAPV requirementなしだと拒否。scene dirtyにするが自動保存しない。 | inactive/persistent/preview/foreign root、不整合基底、他active mapping等を先に拒否。追加途中失敗は既存Component/Profile/値を復元。 | Tests:314一回構成、375 rotation拒否、393 inactive、410特異、430 second mapping、454/550後期衝突rollback、608 listener例外rollback。 |
| E/OmniAdaptiveProbeVolumeSpaceBuildGuard.cs:23-159 / Unity IProcessSceneWithReport | 明示Requirementの存在、他Probe契約一致、同Scene Root、Volume条件、Contractを検査。build処理Scene内のactive countだけ検査しContractへ1を渡す。 | Scene buildコピーごと。Runtimeのglobal setを参照しない。 | report null/invalid Sceneはpass。明示Requirementなしに契約を自動追加しない。違反はBuildFailedException。 | Tests:657 requirementなし、669 report null、686 mismatch、704 foreign、725 volume、740 basis、755複数、790他loaded Sceneをgateへ混入させない。専用OmniAdaptiveProbeVolumeSpaceValidator型はAssets/Packages/PackageCacheのcs/asmdef/asmref/json検索で未発見。validation実体はContract/Runtime/Authoring/BuildGuard。 |
| E/OmniLightProbeSpaceValidator.cs:16-22,128-378 / Window、BuildGuard、Repair | NotApplicable=0,Valid=1,MissingFixable=2,MissingAmbiguous=3,ContractViolation=4。BRG sampleと焼成probe分布から候補Rootを診断。candidate変換:339 root.InverseTransformPoint(current)（null baked identityの場合）。 | Scene解析report/fingerprint。Repairは古いfingerprintで停止し、構成はAuthoringへ委譲。自動で複数Rootの意味を確定しない。 | 明示Requirement違反はエラー。推測上のMissingはBuildGuard:36-46で警告に留める。位置coverageからrotation/SHの正しさを認定しない。 | T/OmniManager/OmniLightProbeSpaceValidatorTests.cs:148-315各診断、330 undo/redo、380 stale、434/457 fingerprint、484冪等構成、589-680BuildGuard、681Terminal実Scene契約。 |
| B/RadialBrgLightmapMaterialCache.cs:67-205 / B/RadialSceneBatchBackend.Build.cs:163-175,418、Patch.cs:616、RadialSceneBatchGpuLayout.cs:299-306 | Renderer.lightmapIndexでLightmapSettings.lightmapsを選択。renderer.lightmapScaleOffset→unity_LightmapST。indexごとに1slice Texture2DArrayを作りGPU indexをslice0に固定。Lightmap UVは無次元。基底/原点変換の責務ではない。 | backendがMaterial variantとTextureSetを所有。key=(sidecar,index)、DontSave clone。PruneはMaterial、DisposeでMaterialとarrayを破棄。Scene asset自体は変更しない。 | unsupported sidecar/範囲外index/colorなし/copy例外はfalse、Buildが準備失敗扱い。LIGHTMAP_ON,DIRLIGHTMAP_COMBINED、unity_Lightmaps/Ind/ShadowMasksを設定。元Renderer/Material契約とは分けて保持。 | T/OmniRuntime/BatchRendering/RadialSceneBatchCoreTests.cs:745-793はDOTS array/keyword/cache再利用。GPU描画、再ベイク/Lightmap配列置換時の失効実測はNOT RUN。 |

## 導入済みPackageによるAPV/SH/Lightmap根拠

- Core実体: Library/PackageCache/com.unity.render-pipelines.core@2d66c71e606e。
- URP実体: Library/PackageCache/com.unity.render-pipelines.universal@8457e85b8184。
- Core Runtime/Lighting/ProbeVolume/ProbeVolumesOptions.cs:91-95: worldOffsetはruntime world位置offset、baking時考慮外。
- Core Runtime/Lighting/ProbeVolume/ProbeReferenceVolume.Binding.cs:142: Volume optionをparametersへ。
- Core Runtime/Lighting/ProbeVolume/ProbeReferenceVolume.cs:2194-2197: ProbeOffset()+parameters.worldOffsetを_Offset_LayerCountへ。
- Core Runtime/Lighting/ProbeVolume/ProbeVolume.hlsl:13,648-657: _APVWorldOffsetのxyzをサンプルposWSから減算。その後biasNormalWS/viewDirを渡す。750-775ではnormalWSを使ってL1/L2を評価し、無効brickはambientへfallback。位置mappingのみで方向が回転するとは言えない。
- Core Runtime/Lighting/ProbeVolume/ProbeReferenceVolume.Streaming.cs:642-651: cameraPositionから同offsetを引いてcell空間へ。Omniがサンプリングだけに独自位置写像を追加すると公式streamingと不整合になるため、汎用position adapterだけでAPV全対応と呼ばない。
- URP ShaderLibrary/UniversalDOTSInstancing.hlsl:15-20,27-46: unity_LightmapST/Index/SHCoefficients metadataをロード。
- URP ShaderLibrary/GlobalIllumination.hlsl:46-72 SH normalWS評価、89/115 APV absolutePositionWS+normalWS+viewDir、153-169 DOTS arrayと通常textureの選択、173-199 Lightmap UVとdirectional normalWS、217以降GI分岐。
- Lightmap UVのRadial透視補正はAssets/Omni/Editor/Manager/Hlsl/HlslRadialDepthRewrite.cs:109-115,146-156で生成。T/OmniManager/HlslSidecarMaterializerTests.cs:172-176,206に対応検査。並行OctaveStep作業の所有範囲なので本調査では変更しない。

## 同じ意味の重複 / 異なる意味の類似

1. **同じ意味の小さな候補**: LightProbeSpace.TryToBakedPositionとLightProbeSpaceAuthoring.CanMapFiniteRoot(:116-124)はdisplay→bakedのpoint変換を重複。Validator:339もnull baked Rootに限る同変換。将来抽出するならLightProbe固有の既存窓口を維持し、Transform演算順と各境界の有限チェック差をcharacterizationしてから1利用経路だけ移す。Authoringはlocalとmapped両方を有限検査、Runtimeはinputとmappedを検査し、完全同一の失敗契約とは未確定。
2. **既に共有されている知識**: APV ContractはRuntime/Authoring/BuildGuardが実際に再利用している。APV全体を1Componentへ集約する必要はない。WorldOffsetVolumePriorityのEditor定数もRuntimeのDedicatedVolumePriorityへの参照である。
3. **統合すべきでない類似**: OmniLightingSpaceのLogical原点相対化とLightProbeSpaceのfloat display→bakeは異なる。Root nullは前者self、後者identity。さらに前者はLogical originの姿勢を適用せず有限RootのTRSを掛ける。名前やTransformPoint使用だけで統合できない。
4. **統合すべきでない類似**: APVは基底一致+translation限定、LightProbe position APIはrotation含むTRS、LightmapはUV/index/ST/texture binding。物理照明とRadial写像/clip補正も別責務。
5. **境界未確定**: LightProbeの回転位置テストはSH方向の回転対応を保証しない。Build.cs:834-836は補間係数をそのままSHCoefficients化。基底不一致の照明が正しいかはGPUまたは方向を持つSHのcharacterizationが必要。現時点では既存バグと確定せず、共通化で対応範囲を拡張しない。
6. **寿命未確定**: LightProbeSpaceのイベントはRoot参照/Component lifecycleを対象としRoot Transformの連続変化を直接監視しない。BRG側の別の更新/再構築契機を含む動的移動後のSH更新は今回未検証。APVはUpdateで毎回評価するため同じ寿命と見なせない。
7. **別件仮説のみ**: BRG初期BuildのSH代入に対しPatch.AddResidentのSH代入は調査箇所内で未発見。未再現でありデカール原因とは認定せず、本リファクタ候補へ混ぜない。

## 互換性

- L/OmniLightingSpace.cs:12-13 logicalOrigin/lightingSpaceRoot、L/OmniLightProbeSpace.cs:13 bakedSpaceRoot、両RequirementのexpectedBakedSpaceRoot(:13 / :11)がserialized field。
- Assets/Scenes/Terminal/TerminalScene.unity:25938,25951はbakedSpaceRoot/expectedBakedSpaceRootにfileID0を保存。nullは有効な既存契約であり未設定エラーへ変更しない。
- Assets/Omni/Verification/Functions/Lighting/Lightmaps.unity:884-886にはRadial.Runtime::Omni.Lighting.OmniLightingSpaceおよびlogicalOrigin/lightingSpaceRoot参照が保存済み。他Lighting fixtureにも同Componentあり。
- 現行Lighting csでFormerlySerializedAs/MovedFromを未発見。型renameやassembly移動はfield rename対策だけで安全ではない。Component/.meta GUID/Scene参照/Assembly名を維持する。
- LightingはAssets/Omni/Runtime/Radial.Runtime.asmdef（URP/Core参照）所属。BatchRenderingは独立Omni.BatchRendering.RuntimeがRadial.Runtimeを参照、Editorは両方参照。新asmdefを導入する必然性は本調査から得られない。
- shared VolumeProfile、LightmapSettings、既存bakeデータ、生成Shader property/keyword/metadataを「共通空間計算」と一緒に移さない。

## 基準と次候補に対する判断

- 確認済みは現在ソース・Package・テスト定義の読み取り。Editor/GPU/性能試験はすべてNOT RUN。並行チャットが同Editorでデカール/OctaveStep診断中のため実行しない。
- 照明側の最小候補は上記LightProbe point変換の限定共有。ただし各有限値チェックの違いとrotation/scale/特異値の未測定が残るため、親調査のRadialProjectionContract→Global純粋far/near規約の逆依存除去候補を妨げない。新Spatial CoreやOmniLightingSpaceへの全照明集約は推奨しない。
- 次の照明変更が承認された場合の必要試験: 現行LightProbe/Validator/APV/Core Lightmapの限定スイート、null/明示Root、回転差・matching回転、uniform/nonuniform/negative/zero scale、NaN/Infinity、遠大float原点の既存誤差、probeAnchor優先、Undo/rollback、shared Profile hash/Scene serialization維持。GPU検証は実メッシュ描画を確認したLegacy/BRG Standard/Radial画像で別受入とする。
- この調査だけを根拠に新しい姿勢変換、SH回転、APV多領域対応、Logical→bake汎用Adapterを実装しない。

## 保存時証拠

HEAD: bdedd18d4be17193b111a5be693691a7fc2a2f30
- Assets/Omni/Runtime/Lighting/OmniLightingSpace.cs: 46F7981C2624A845F3B93619D0982F452F14EE0AFF6B0AB81ED6A3256F061C7A
- Assets/Omni/Runtime/Lighting/OmniLightProbeSpace.cs: 38C2B4D8759263D39FA42F6BD291AA0511965E6B5F24722EE691281769150846
- Assets/Omni/Runtime/Lighting/OmniAdaptiveProbeVolumeSpace.cs: ED1688737D763F5C403CE9D66EFBA7C7498FC9E76454ACE959B2938CE7A79EF3
- Assets/Omni/Runtime/Lighting/OmniAdaptiveProbeVolumeSpaceContract.cs: 873DEB992376F62AB6E4B786DDAC6C29E516070F88C304ED2532D9C8C786C748
- Assets/Omni/Editor/BatchRendering/OmniAdaptiveProbeVolumeSpaceAuthoring.cs: ECE9D1842B3150AD6A3A1AF8363A913053EAB759FAD15A03E5CA8A1A7C612701
- Assets/Omni/Editor/BatchRendering/OmniAdaptiveProbeVolumeSpaceBuildGuard.cs: 4A23499827028EAD6DFCD41AA79E9C6B08600CB5405AE588584AF30AB7A6D775
- Assets/Omni/Runtime/BatchRendering/RadialLightProbeSampling.cs: 7C33959647A4F047012693CFC002F2F39F353689F72AFFC61ACB2C9129D65673
- Assets/Omni/Runtime/BatchRendering/RadialBrgLightmapMaterialCache.cs: 7DD6899C5BA7FDC76770BA0238774965787A717D446DAA13781FD6B9B5F3DC6C
