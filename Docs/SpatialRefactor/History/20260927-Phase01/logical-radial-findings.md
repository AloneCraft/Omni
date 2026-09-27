# Logical / Radial 初回責務調査

調査日: 2026-09-27。対象: `D:\Unity\6.6\Omni`。production code/Assets/Unity Editorは変更・操作していない。現在のソースを読んだ事実と、次回移行案を区別する。以下の相対パスはすべて当該rootを起点とする。

共有規則、対象AGENTS.md、Docs/README.md、Docs/OmniUniversalInvariants.mdを実読。code-internal-reverseとunity-devの証拠収集部分を参照したが、ユーザー依頼は限定調査のため全Reverse生成、実装、設計インタビューへ拡張しない。

## 基準と検証限界

- 初期HEAD（親取得）は`e1af224c`、再確認HEADは`bdedd18d4be17193b111a5be693691a7fc2a2f30`。当チャットはcommitしていない。
- commit間ではRadialCamera、RadialGlobalRenderSystem、RadialInjectに差分がある。一方、最初に読んだworking treeに既に当該変更が存在しており、この調査で引用した`GetAuthoredCameraNearClip`等は現HEADの内容である。親の初期working snapshot再照合ではproduction実コード同一と報告されている。commit間比較とworking snapshot比較を混同しない。
- Unity EditMode、GPU、Playerは未実行。既存テストの存在は合格実績を意味しない。
- 親が現行Logical実ソースを用いた`Tools/LogicalMathCheck/Run.ps1`で2241 checks PASS/core allocation 100 loop=0を確認した。これはこの担当が実行した結果ではなく、描画/Editor/GPU受入でもない。
- 次の移行開始時はHEAD、dirty state、対象hash、使用Unity projectPath、対象Editor状態を再取得する。

## 契約表（観測事実）

| 定義/根拠 | 実利用者 | 入出力、単位、原点、基底 | 状態所有/寿命 | 無効値と境界、CPU/GPU、既存試験 |
| --- | --- | --- | --- | --- |
| `Runtime/Logical/Scalar.cs:15,32,85-162,363-365`（以下RuntimeはAssets/Omni/Runtime）; `Logical/Precision.cs:8-14` | Position3/Vector3/Matrix3x3、Logical Transform、NearClipMath、RadialSettings | 符号付き128bit raw（小数32bit、符号を含む整数部96bit）。型自体はmeter等の物理単位を強制しない。位置・距離用途と無次元scale用途がある | readonly値、永続正本はField/Transform側 | 加減乗除のoverflow等はTry false/zero。非有限float入力拒否。小数変換は最近接偶数。CPU正本。`ScalarTests.cs:148,210` float/rounding、固定精度試験あり |
| `Logical/Position3.cs:11-66` | RenderPose.Position、ViewSnapshot.WarpCenter/Frustum.Origin | Vector3を包む位置型。position+offset、position-position→Vector3。型に原点識別子はない | readonly値 | Try演算失敗を伝播。`Position3Tests.cs`。絶対位置を描画前にfloat化する必要はない |
| `Logical/Vector3.cs:11-108` | offset/local position、scale、Aabb extents、RadialSettings.TryMap | Scalar 3成分。方向・距離・scaleが同型なので単位/基底は呼出契約による | readonly値 | 成分変換失敗を伝播。`Vector3Tests.cs`。GPUへはDrawTransformで指数を分離 |
| `Logical/Transform.cs:19,393-458,483-525,643-724` | RenderPose.TryResolve、Scene View、描画cache/BRG | local raw position/rotation/scale→world position+affine basis。Unity Transformは有限proxy | Component/Sceneのraw値を所有。local/world versionと階層generation、RenderPoseChanged/RenderHierarchyChanged(`194-264`) | Syncは有限poseを得られなければreturn。安全域外とnative限界超過を分離。巨大RadialCameraではnative位置を原点へ置く(`708-716`)。`TransformOwnershipTests.cs:27,41,60,76,181`; CPU |
| `Render/Logical/RenderPose.cs:82-190,224-259` | GlobalRenderSystem、DrawTransform、BRG resident、culling | Logical world Position、object-to-logical Basis（回転/非一様scale/shear）、PrecisionGuaranteed。原点差分はLogicalで計算 | readonly解決値。Transformから毎回/既存cache経由で取得。Provider入口`IRenderPoseProvider.cs:21-30`はcamera/contextを受けTransformへ書き戻さない | logical owner+子階層合成成功でprecision=true。失敗時に通常Unity world floatからfallback(false)する枝あり(`129-162`)。全要素zeroのbasisを拒否するため、全特異行列を拒否する契約と同一視しない(`417-429`)。`RenderPoseTests.cs:15,50,79` |
| `RadialSettings.cs:18,63-135,150-172,524-560` | RadialCamera、GlobalRenderSystem、NearClipMath、CPU proxy/picking | S=描画単位/octave、R=描画距離、log2(M)=入力論理距離への倍率、FarClip=Logical距離。warp中心相対Logical Vector3→有限mapped float3。Threshold: q<=R→q、else R+S*log2(q/R)、Smooth: S*log2(1+q/S)、q=d*M | serializable mutable struct、値としてsnapshotに入る。Curve CPU正本だがCamera adapter FromDriver/ApplyToも同居(`390,421`) | ctor/getterは不正mode、非正S/R、非有限log2M等を既定へ置換。TryMap/Unmapは失敗通知。`RadialSettingsTests.cs:20,58,88,105,148,163,192,232` |
| `RadialCamera.cs:26,51-63,144-186,214-236` | source resolver、RadialSettings.FromDriver、Global | authoring component。M=Camera authored Near / Logical Near。autoRadialScaleでThresholdならS=R*ln2、それ以外はoctaveStep | scene componentの設定。兄弟Cameraを利用 | 非正logical near/farは既定。EffectiveLog2ViewScale無効で0。現コードはtemporary hardware nearを再入力しないためGlobal.GetAuthoredCameraNearClipに依存(`174`)。`RadialCameraViewScaleTests`/`RadialViewScaleFeedbackTests` |
| `RadialProjectionContract.cs:30-70` | Global.UpdateClipPlaneOverride(`6223`) | 有限描画near/far→near固定でsafe ratioまでfarを縮小。scene world boundsやLogical farそのものではない | stateless static | 非正/NaN/Inf/far<=nearはfalse、ref far不変。安全域内far不変。Globalのratio helper/constへ逆依存(`38,58`)。CPU投影安全契約。現状TryCondition直接試験の利用者は全Assets検索で見つからない |
| `Render/RadialGlobalRenderSystem.cs:36,3266-3301,4904-4964,5017-5143` | Unity camera callbacks、Legacy MPB、shared GPU packet、BRG registry、Editor overlay | source/context/cameraを解決しwarp center C、eye E、curve、view rotation、projectionを配布。rotationはinverse camera rotation+Unity Z flip。camera-relative描画で巨大絶対平行移動をGPUへ送らない | static orchestrator。camera別projection state、shared packet、renderer×camera history、renderer classification、MPB/材質/boundsの多数の所有 | 解決失敗はsnapshot IsFailOpen等へ。対応不能描画Fail Closedとculling Fail Openを分ける必要がある。`RadialGlobalRenderSystemObserverEyeTests.cs:34,59,84,125,153` |
| `Rendering/Radial/ViewSnapshot.cs:212-333` | RadialViewRegistry→BRG culling (`BatchRendering/RadialSceneBatchBackend.Culling.cs:73`) / RadialBrgGpuLayout | WarpCenter=C、Eye=Frustum.Origin=E、Logical Near/FarとRender Near/Farを別field。Settings/GpuFrame/IsRadialActive/IsEyeAtWarpCenter/IsFailOpenを凍結 | 1 camera drawのreadonly値。Camera Component EntityId/ViewId/FrameRevision/UnityFrameIndexで識別 | `IsCullingDataUsable:283-287`。Radial activeなObserverはshell/coneを許可しない(`293-302`)。`RadialViewSnapshotTests.cs:14,35,54` |
| `Rendering/Radial/ViewSnapshot.cs:29-107` GpuFrame | snapshot、BRG GPU header(`RadialBrgGpuLayout.cs:99-146`) | S/mode/R/log2M、CからEへの相対mantissa+指数、平行移動を含まないview rotation rows。CPU finite frame→GPU header | readonly値、snapshot所有 | IsFinite/IsUsable(64-69)で有限性とS/R>0を検査。無効なら精密culling不許可。modeの型はfloatでidentity sentinelもある |
| `Rendering/Radial/DrawTransform.cs:45-71,136-179,224-328,434-499` | Global(`5254,5439`)、Scene BRG.Data(`278`)、Picking/LinearReferenceMeshRenderer(`5425,5783`) | object Position-Cとobject-to-logical Basisを独立指数+mantissa化、normal inverse-transpose rows。local mesh頂点合成結果はLogicalへ再量子化せずfloat mantissa/exponent維持 | 非Component/非serialize。一時view依存relative position。BasisPacketはcamera非依存residentとして再利用 | Try falseで失敗。normal有限逆行列不能時はLogical inverseへfallback、そこも不可ならidentity normalを符号化する(`414-431`)ため、全失敗をFail Closedとは記述しない。`TransformOwnershipTests.cs:92,120` |
| `Sharders/RadialWarp.hlsl:1-7,19-58,189-220`; `RadialInject.hlsl:852-974` | generated shader/sidecar、Legacy MPB、DOTS shared packet | warp式はC相対。通常描画F(P-C)-F(E-C)→rotation-only view→projection。物理lighting方向はP-Eの指数差分を使いmapped位置を流用しない(`911-940`) | GPU draw-bound inputs。shader globalsはBRG正本ではない | exp2は有限域clamp。HLSL `S<=0.001` やR floorとCPU設定の正値受理は等価性を個別検証すべき境界。この担当はGPU実行せず、不一致の見た目を再現したとは扱わない。OctaveStep担当と範囲競合するため今回変更しない |

## view / eye / warp center と履歴（観測事実）

1. 通常ObserverはCとEを別々に解決する。`Global:4920-4930`と`5067-5088`。自己中心はfloat位置一致ではなくsource所有関係でE=Cと判定し、zero差分を送る(`5050-5065,5092-5098`)。
2. Scene View比較ObserverはEを物理位置のまま保つ。`EyeRelative.w=-1` marker(`5077-5087`)。自己中心Orbit表示残差は`w=+1`で写像前に引く(`5054-5062`)。shared packetではmarkerとexponentのpackingが異なるため、Vector4.wを一律に指数/状態だと解釈しない。
3. `RadialViewRegistry.cs:74-134`はCamera component EntityIdを検証、view keyごとにsnapshotをpublishして単調revisionを採番。camera weak referenceとPrune/Remove/ClearAllで寿命管理。ClearAllでもrevision単調性を保つ(`313-325`)。
4. `TryGetCurrent:233-247`はregistryが保持する最後のpublish frame indexとの一致を検査。`TryGetLatest:258-272`はframe検査なしの診断入口。この差を崩さない。
5. Global shared previous camera packetは`Dictionary<EntityId, SharedCameraPacket>`(`562-563`)、作成時同cameraの前packetを付ける(`5707-5711`)、write後に保存(`5793`)。Precise object historyは(renderer EntityId,camera EntityId)キー、`Time.frameCount`が進むとprevious=current、同frame再描画はcurrentのみ更新(`5271-5297`)。履歴更新単位は二系統で同じではない。
6. Camera projection stateはCamera別dictionary(`5865-5880`)。 authored Nearをここから読み戻すことでA/B/A描画でもcurve入力Mにtemporary hardware nearを再入力しない。いずれもコードの保護機構の存在を確認したもので、現runの複数camera/GPU合格とは区別する。

## 依存の方向と小さな候補

| 依存 | 根拠 | 評価 |
| --- | --- | --- |
| ProjectionContract→Global numeric helper/const→ProjectionContract | `RadialProjectionContract:38,58`; `Global:5919-5934,6223` | 状態を必要としない比率判定の所有がorchestratorへ逆転。次回最小移行の最有力 |
| Logical Transform→RadialCamera/Global | `Transform:710,724,1306` | proxy分類と通知がLogical componentへ結合。既存イベントはあるが、writer/disable/階層変更の所有を調べず単純置換しない。範囲が大きいため後続 |
| Logical NearClipMath→RadialSettings | `NearClipMath:109,141-226` | 数値型の責務というよりprojection policyがLogicalフォルダに混在。名前/配置だけの大移動は行わない |
| RadialSettings→RadialCamera | `Settings:54-55,390,421` | Defaults/authoring adapterがcurve値と同居。切り分け可能だがserialized設定/Camera M変更と重なるため優先度下 |
| RadialCamera→Global projection saved state | `Camera:174`; `Global:5872-5880` | 現在別チャットのOctaveStep/Near feedback修正と直接重なる。今回変更せず責務境界として記録 |
| RenderPose名空間Logical + Unity/Diagnostics境界 | `RenderPose:3-6,109-162` | readonly pose値とUnity hierarchy resolverが同居。既存precision fallbackを変える危険があり、初回候補にはしない |

## 次回の最小移行案（未実装）

目的は数値安全契約の所有を`RadialProjectionContract`へ移すこと。比率値/挙動を変更しない。Global全体分割、Camera state抽出、Shader/HLSL、近遠planeアルゴリズム、Decal/OctaveStepは対象外。

- `MaxSafeCullingFarNearRatio = 1_048_576f (2^20)`とpredicate本体をProjectionContract側の唯一の正本にする。
- `IsWellConditioned`はGlobalを呼ばず自分のpredicateを使う。`TryCondition`も同じconstを使う。
- 既存`Global.IsCullingPerspectiveRatioSafe`はProjectionContractのpredicateへ薄く委譲し、旧internal constも必要なら新constへのaliasとして残す。新たな独立値やpolicyを二重定義しない。現在のproduction callsiteはGlobal:6073、ProjectionContract:38/58。TryCondition呼出はGlobal:6223。
- 互換窓口を残せば既存test/内部callerを一度に書換えず移行できる。なお薄いGlobal窓口経由ではGlobal型の初期化依存そのものは残る。純粋側を直接呼ぶtestには不要になる。
- Globalは多数の`Shader.PropertyToID` static field initializers(`50-127`)とcollection初期化を含む。明示static constructorは検索で見つからず、static methodを呼ぶだけで必ずイベント購読されるとは断定しない。UnityのRuntimeInit/EditorInit(`1014-1025`)がEnsureSubscribedを呼び、購読本体は`1406-1447`。純粋契約を分離してもこれらのlifecycleを動かさない。
- 変更面は原則ProjectionContract、Globalの薄い委譲、対象fixtureのみ。共有automationは編集せず、既存filtered commandをfixtureごとに順次使う。

### 数値挙動と既存試験

現predicate(`Global:5926-5934`): positive finite near/far、far>nearを要求。float `far/near`がfiniteかつ<=2^20ならtrue。ratioのfloat overflowはfalse。Thresholdちょうどはtrue、それを超えればfalse。

現TryCondition(`ProjectionContract:46-65`): 無効入力はfalse/ref far不変、安全ratioはtrue/ref far不変、超過はnear*2^20がpositive finiteかつnear超ならfarを書換えtrue。nearは値引数で維持。条件判定の順序、比較演算、float丸めを変えない。

既存`Assets/Development/Tests/EditMode/OmniManager/Logical/NearClipCullingTests.cs:298-332`は次を検証している: (1,2^20)=true、(1,2^20+1)=false、(1,2^24)=false、far<near、NaN near、+Infinity far。`346以降`にはextreme ratioのfinite culling volumeとscale sweep。`RadialFarClipTests.cs:88-108`はunsafe ratioでfinite fail-open volumeを確認する。

追加の必要性: 既存境界テストをそのまま増殖させる必要はない。新しい所有者の直接テストとして既存ratio caseの期待値を再利用し、未検証の`TryCondition`観測挙動を小さなparameterized fixtureに足す価値がある。safe far不変、oversized farのみclamp、invalid時ref far不変（NaN/±Inf/0/負/同値/順序逆）、非常に小さいpositive nearでratio overflowを扱うcaseを含める。Global互換窓口と直接契約の同値は代表caseの小さい確認に限る。既存culling integrationは挙動維持確認として残す。

### 実行Gate（今回未実行）

`run-logical-projection-regression-test`の現filterは`Assets/Development/Tools/Editor/ProjectAutomation/OmniOpenEditorAutomation.cs:1281-1294`でNearClipCameraStateTests、RadialCameraViewScaleTests、RadialStandardCullingRegressionTests、RadialViewScaleFeedbackTestsのみ。上記NearClipCullingTests/RadialFarClipTestsは含まれない。

`run-editmode-tests:<FQN>`は同automation:1191-1207に存在し、単一testNameを受ける。次回共有Editorが空いた時点で、新direct contract fixture、`Omni.Logical.NearClipCullingTests`、`Omni.Editor.Manager.Tests.RadialFarClipTests`、必要なら`Omni.Editor.Manager.Tests.RadialStandardCullingRegressionTests`をfixtureごとに逐次実行する。XMLで実行件数/完全修飾test名/失敗を確認。今回このcommandは発行していない。

## 再確認SHA256

HEAD `bdedd18d4be17193b111a5be693691a7fc2a2f30`で採取。prefix=`Assets/Omni/Runtime/`。

| file | SHA256 |
| --- | --- |
| Logical/Scalar.cs | 1D6122930DFBA307013E48876E31DE898566C559593383A35323BAB6B44522A9 |
| Logical/Position3.cs | D1C68AAC2EB281B987C705E443565B07AB68635AA0179B6C4B7E99B7A9DE69D1 |
| Logical/Vector3.cs | EEDCB43C52B0935DFE5924AD48BAF77B6AFAF691A161BF295FD51B2EACFCAFEE |
| Logical/Transform.cs | FD20AB0EA05606E563DEFF611C17E488CBCA9D625835A93551D68C1FF8925EAB |
| Render/Logical/RenderPose.cs | D46C6DA3E08236635A6E6F3FF34CE40F739D82503D6F6E0CD34A792E8831258B |
| RadialSettings.cs | 8104034934382198BD62C6E039D1F6D0FC5AE40A5F4D844AFBD77C789BD3C98C |
| RadialCamera.cs | C655CA3B24685390D22EC31ECAF02B8B77F7C814670DB980042880296EDCAF32 |
| RadialProjectionContract.cs | 631EDC73238759BE1666C8F74F2B709F317A7A60BF8CFFE3A2FE79F2DA2B3F3F |
| Render/RadialGlobalRenderSystem.cs | A62C57D5E0F90853FE3ABD49A462CDD3D2B0E3851572FFEB97E43C7236EB779C |
| Rendering/Radial/ViewSnapshot.cs | 503025FD6E1B4ADC152076E18DB336A564B11CA0D4D468637688587404B51BF2 |
| Rendering/Radial/DrawTransform.cs | FDA20E1FA86B9FCAD107CFEAEF8146F461FFDA9A6E7ED958BCC167C5F18533B1 |
| Render/RadialViewRegistry.cs | 083AB047F6841FEE3529138873682742025BF00E1C0D537AFCBA453D09961364 |
| Sharders/RadialWarp.hlsl | AFC8B68923A73718BF129010334E6083594828D7695B243C04EB252E5FD9CDB2 |
| Sharders/RadialInject.hlsl | E1E0366F59741442280EB8EC4D22EA64B80CF6B70B2025077C5CCFE2D2CF3361 |

記憶参照: MEMORY.md:47のドキュメント入口を使い、現行実ファイルで再確認した。過去実行結果を現行合格として用いていない。
