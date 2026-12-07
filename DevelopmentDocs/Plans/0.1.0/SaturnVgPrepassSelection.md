# VG generic providerの選択共有とprepass設計案

## 背景

状態: **設計記録。土星に限定したopt-in経路を実装し、限定GPU試験で受入**。現行の範囲は[距離別描画](SaturnRingDistanceRendering.md)を参照する。RenderGraphのContextContainerが一描画の所有者となり、prepass/Forwardのhandleと凍結したdrawを共有する。本書の一般provider・全ライフサイクル・全プラットフォームへの拡張案すべてを実装済みとは扱わない。既存PC RendererのDepth Priming Forcedは維持する。

親からの受入情報: 固定氷のBuilder/codec、hierarchy=false量子化0/16はcommit 93d53bd9の2件、hierarchy=trueはcommit f8ac7bf9の1件が実Unity CPU Passed（14nodes、粗80/細1280）。この設計で再実行した結果ではない。GPU表示、RenderGraph、物理照明の受入へは使わない。

## 現状の観察

Fact: `PrepassReview-20261030/structure-result.json` は、実sourceとURP17.6 packageについて以下を記録した。

- prepassはselectionShader=null。indexed terrain専用処理の後でgeneric meshをskipする。
- page.GetBatch(camera,false)を両段が使うと同じbufferになるが、各DrawPassは別々にImportBuffer/Reset/Select/Copyを記録する。
- 実URPのImportBufferは同じGraphicsBufferでも新handleを作る。resource/barrierの同一性は呼出側で保つ必要がある。
- ResetはLOD履歴を進め、AssignSlots/SetDebugは条件次第でbufferを即時再確保する。
- Forward pass許可だけではDepth/Normalsの資格を保証しない。現FindDepthPassはNormals欠落でDepthOnlyへfallbackする。

既存公開CPU APIのprior-state依存をUnity外から確認したが、両passの実GPU競合/画像不正は未再現。prepass constructorの1行だけを変更する案は採用しない。

## 過去設計から引き継ぐ仕様

- `DevelopmentDocs/OmniUniversalInvariants.md`: Logical rawを座標正本にし、Radial/Game/Scene/Depth/Normalsで同じ空間契約を守る。物理照明にmapped position/normalを混ぜない。
- `DevelopmentDocs/Plans/0.1.0/SaturnIceSharedRendering.md`: 氷の形・質感を共有し、Solar/Cosmicの光・時間・camera adapterを明示する。近中遠は同じ粒集合を参照する。
- `DevelopmentDocs/Plans/0.1.0/VirtualGeometryGpuSlotLifetime.md`: GPU完了前のslot/view資源解放を禁止し、retireと実解放、Graph記録放棄、完了operationを区別する。indexed terrainで受入済みの機構をgeneric selectionの受入済み機能とはみなさない。
- `PrepassProvider-20261029`/`PrepassReview-20261030`: 固定catalog1件、既存page内DAG、物理binding、既存source/poolを使う。広いScene生成や独自streaming基盤を加えない。

中景は2D粒の球面法線、遠景は同じ粒集合の球面法線分布を集約した視点依存反射という追加方針を維持する。近景実mesh法線とは共通粒ID/pose/material/light epochでつなぐ。本設計は中遠景の集約式を実装・確定しない。

## 目的

同一camera描画のgeneric providerについて、選択を1回だけ記録し、Depth/Normals/Forwardが同じ選択cut・binding・RenderGraph資源を読む。必要passがない材質をそのcameraの全段から除外する。既存indexed terrainの経路と能力範囲を維持する。

## 非目的

PC Renderer設定変更、全meshのprepass対応、半透明/屈折、Shadow経路の改修、LOD/streaming算法の置換、性能改善の数値保証、Player/WebGPU受入、環全体の粒集合/光学集約、既存Editorの終了や起動をこの文書だけで承認すること。

## 提案設計

### 1. 最初の有効範囲を明示する

Decision: 初回は固定氷generic providerの**明示opt-inだけ**を対象にする。全providerへ暗黙展開しない。既存Configure呼出しの既定動作、通常VirtualGeometryRendererのForced時proxy、indexed terrainの専用経路は維持する。

実装候補はGeometryRenderer.Configureへ後方互換のopt-in引数を追加し、内部Drawableへ「paired surface対応」の能力を持たせる方法。既存interfaceへ全利用者必須の新memberを足す代わりに、内部の補助interface/descriptorで区別する。名前と公開範囲はレビューで確定する。opt-in=trueだけで受入済みとはせず、kernel/pass/material/receiptの条件を追加判定する。

既存prepass ctorへselection shaderを無条件注入しない。generic opt-inがありroute別能力検証が成功した場合だけ、共通coordinatorがgeneric選択kernel集合を準備する。indexed-only cameraの初期化がgeneric用kernel欠落で失敗しない構成にする。

### 2. camera×描画sequence×page世代のcontext

新設する概念名を`PairedSelectionContext`とする（現在存在するAPIではない）。keyは次の組とし、Time.frameCount単独では共有しない。

| key成分 | 意味 |
|---|---|
| GraphRecordingToken | RenderGraphオブジェクト参照だけでなく、その記録呼出しを一意化するtoken |
| Camera Entity ID + CameraRenderSequence | 同frameの別camera、同cameraの再要求/複数renderを区別 |
| View/scene/source epoch | 同じcameraでもScene再構築、binding取得世代、source.Epochが変われば別扱い |
| Page/pool identity + generation | 古いpool/pageの遅延callbackや再構築と混同しない |

CameraRenderSequenceは既存camera packet/lifecycleの観測と結び付ける。独自のcamera packet writerを作らない。beginCameraRendering等の登録順と、URP RecordRenderGraphへtokenを渡す方法は実装時に確認し、取得不能ならpaired routeを出さない。候補はframeData内の専用ContextItemにgraphごとのcontextを保持し、record間のstatic dictionary使い回しを避ける方法。URP APIの実際のReset/完了時点を確認してから接続する。

同じkeyで異なるLogical pose/light epoch/viewport/投影/必要pass maskが来た場合は同じcontextを黙って更新せず、その描画を契約違反として止める。同frameでcameraをもう一度描く場合は新sequenceが必要。binding内の土星poseと光が同取得世代であることは、TT/frame一致だけで代替しない。

### 3. freezeと選択の記録

contextの状態を Collecting→Validated→Frozen→SelectionRecorded→DrawsRecorded とする。

1. eligibleなgeneric instanceと材質・pose・物理光・bounds・requested passを収集する。固定氷は1件。
2. 全必要passを検証し、選択対象集合を確定する。片側passだけに通るinstanceを残さない。
3. slots、capacity、visible index budget、debug設定を確定してbufferを確保する。MPBとInstanceDataをimmutable snapshotとして保持する。
4. context専用のimport表で全bufferを一度だけImportBufferする。
5. 最初の消費段がprepassならそこでReset→Select→Copyを1回記録し、Forwardは同じ結果を読む。prepass不要cameraならForwardが一度だけ記録する。

GPU履歴の進行は選択contextにつき1回。pass数によってprevious stateを進めない。Feedback/Requests/Statisticsのresetとfeedback提出もcontext単位とし、forward表示用の診断からprepass結果が消える曖昧な上書きを避ける。

初回opt-inではHZBを無効とする。Forward後のHZBでcutを変えるとprepassとの表面一致を別設計しなければならないため。既存mesh/indexed terrainのHZB経路は対象外。

### 4. RenderGraph handlesと物理bufferの所有期限

| 資源 | 所有者 | 有効期限 |
|---|---|---|
| BufferHandle/import表 | 同じGraphRecordingTokenのcontext | そのgraphの記録/実行期間だけ。次graphへ保存しない |
| frozen InstanceData/MPB/材質pass indices | context | graphが参照し終えるまで。record直後に次cameraの値で上書きしない |
| selection/index/arguments buffer set | page×cameraのbuffer generation所有者 | 実GPU完了receiptが参照workを覆うまで |
| geometry/page/pool | 既存source/pool所有者＋contextの保持token | prepass/Forwardと診断workの完了まで |
| LOD履歴 | camera/view/source/page世代に対応する選択owner | 正常なselectionのcommitまで。古い世代の完了で更新しない |

import表はGraphicsBufferの参照同一性と明示generationでkeyを作る。同じ物理bufferのprepassとForwardへ同じhandleを渡す。contextの外で同じbufferを別handleへ再importしてwriteすることを禁止する。read-only page資源も同じgraph内の共通importを優先し、別の書込経路がないことを検証する。

既存AssignSlots/SetDebugの即時Disposeを、そのままFrozen後に呼んではいけない。必要なら新buffer generationを作り、旧generationはretireして保持する。新generationへの切替は新context開始時のみ。初回実装はimport前にresizeを完了させ、record中のresize要求を無変更で拒否する方針とし、無制限な再確保を避ける。

既存generic poolのendContext receiptを使う場合も、selection buffer generationがそのworkに含まれることを明示接続する。indexed terrainで使う保持機構がgenericへ自動適用されるとは仮定しない。保持数/bytesには上限を設定し、上限到達時は新paired描画を理由付きで拒否する。上限値は既存GPU予算と受入で確定し、未計測値を製品閾値にしない。

Scene閉鎖/owner破棄/Reloadは新contextを止め、登録解除とretireを先に行う。source.Dispose、ContextItem.Reset、期限切れだけでGPU bufferを解放しない。record後にgraphが放棄され、提出有無を判定できない場合は、既存設計と同様に後続の実fenceが旧workを覆うまで保持する。放棄通知/回収が接続できなければopt-inを有効化しない。未確認のworkをSkipして解放しない。

### 5. 必要passの厳密検証

cameraごとに`SurfacePassRequirements`を確定する（提案型）。Rendererの実Depth Priming状態、URPが要求するdepth/normals、実attachmentの有効性を取得するadapterを1箇所へまとめる。DepthNormals textureがたまたま無いことを「normal不要」と推測しない。対象URP版で要求判定が取得できない場合はpaired routeをFail Closedにする。

| camera要求 | 必須材質pass | 不足時 |
|---|---|---|
| Forwardのみ | VG Forward | 対象を全段から除外 |
| Forcedまたはdepth prepass | VG Forward + VG DepthOnly | 対象を全段から除外 |
| normals prepass | VG Forward + 正常なVG DepthNormals | DepthOnlyをnormal代替にせず全段拒否。DepthOnlyも必要かは同cameraのdepth要求maskへ従う |

eligible条件はopaque queue、対応shader、必要passのcompile/存在、同じ実mesh表面・coverage・深度式を持つこと。pass indexがあるだけで数式一致を証明できないため、最初は既知の固定氷shader/生成版の組に限定する。未知shaderへ暗黙に広げない。

材質・keyword・queue・shader generationがfreeze後に変化したら、同じcontextへ片側だけ再解決しない。記録前なら全段拒否、記録済みなら観測をFailedとして保持・後片付けを完了する。記録済みGPU drawを取消せるとは仮定しない。

失敗時に通常proxyを勝手に出さない。Logical位置が正しくないproxyは症状隠しになる。既存通常meshの既存proxy契約は変更せず、paired sourceの初回方針は「描画なし＋理由」である。

### 6. indexed terrainの維持

`IVirtualGeometryIndexedTerrain`の専用CollectIndexedTerrain、既存共有index/pool、depth/forward receiptは別routeとして残す。generic用の12buffer/selection kernel/mat資格をindexed-only providerへ追加しない。

共通化するのはroute dispatchとcamera要求の観測まで。既存indexed shaderの深度契約、GPU record、容量、公開APIは初回変更の対象外。mixed cameraでは両routeのattachment宣言と順序を確認するが、generic contextへindexed batchを無理に統合しない。

## 影響範囲

| 変更候補 | 目的 | 初回に変更しない部分 |
|---|---|---|
| VirtualGeometryRenderFeature.cs | camera要求、route gate、coordinator接続 | PC Renderer資産、Pass eventの場当たりな変更 |
| VirtualGeometryRenderFeature.Mesh.cs | 選択1回/共有handles、draw消費側化 | LOD計算/CopyIndices算法の書換え |
| 新規PairedSelectionContext相当 | freeze/import/記録/保持のowner | 実装名は未確定 |
| VirtualGeometrySelectionBatch.cs | buffer generation/resize境界/履歴一回 | 既存非opt-in呼出しの既定挙動 |
| VirtualGeometryGeometryRenderer.cs | opt-in、同一binding/材質資格、診断 | indexed terrain sourceそのもの |
| VirtualGeometryGeometryPool.cs | selection資源保持token/receipt接続 | 独自streaming再実装 |
| VirtualGeometryMaterials.cs | strictな必要pass解決を追加 | 旧FindDepthPassを全呼出しへ一括置換しない |
| 固定source/lighting bridge/mesh shader候補 | 既受入pageとLogical/物理光を接続 | 粒catalog全体、Cosmic/中遠景実装 |
| TestsとVerification文書 | CPU/構造/GPUの証拠を分離 | unrelatedな全回帰の増量 |

public Configureの互換引数追加/補助interfaceに伴うasmdef依存は実装diffで確認する。CoreからSolarへの依存は禁止。source側assemblyはVG/Logicalだけを参照し、Solar内部光bridgeは既存friendの検証用と製品境界を分ける。

## 移行手順

1. この保存設計のレビュー。現在の13構造観測/基準hashを再照合。1行候補は不採用のまま。
2. CPUで検証可能なkey、state、requirements、strict material decisionの境界を小さく実装。opt-in既定off。
3. graph coordinator/import表とbuffer generation保持を実装し、resize/abort/retireを構造テスト。indexed routeが未変更であることを差分で確認。
4. 固定氷1件のsourceだけで既存Forced設定へ接続。Shaderの必要passと物理bindingを事前検証。GPU gate未実施なら製品opt-inはoffのまま。
5. 実GPUの限定受入を通した範囲のみ有効化し、camera/Scene/Player/WebGPUへ自動拡大しない。

Rollback: 新規opt-in登録を解除し、source/rendererを無効化して新提出を止める。in-flight資源のreceiptを待って解放し、既存非opt-in経路へ戻す。作業branchでは影響commit単位で戻すが、共有checkoutの未保存変更をresetしない。Scene/material/PC Rendererの変更を前提にしないため、それらの復元migrationは不要。古い/新しい資源世代を混ぜず、未完了のままreloadや強制終了で回収しない。

## テスト計画

CPU/構造Gate（新設境界の外部振舞いを検証）:

- 同camera同sequenceの重複要求は選択1回、別camera/同frame再描画/scene/source/page世代は分離。
- prepass/Forwardは同じimport handles、frozen InstanceDataとbindingを消費。graph終了後のhandle再使用を拒否。
- import前のresize成功、Frozen後のresize無変更拒否、retire中generationが完了まで保持される。
- Normal要求＋DepthOnly材質は全段拒否、Depth欠落/Forward欠落も全段拒否。normal不要条件と既存旧callの互換を分ける。
- capability不足はgenericだけ拒否しindexed-onlyを維持。record失敗/重複callback/古いreceiptで二重解放しない。

既存fixtureのBuilder/codec 3件を無駄に複製せず、必要な入力Gateとして結果を参照する。CPU公開APIのhysteresis probeだけで新coordinatorを合格にしない。既存filtered VG Gateへ新設testの完全名を指定し、実行件数をXMLで確認する。

GPU Gate（必須）:

- 固定氷14node、Forced、Normalsあり/なしで対象pixelとDepth/Normal/Forwardの同一cut・同一表面を確認。通常proxyは別対照。
- coordinatorのreset/select/copy回数1、同じbuffer世代/args/work IDを各passへ対応付け、RenderGraphのdependency/barrierを確認。
- 2camera、同frame再render、group増減/resize、mixed indexed/generic、missing shader/pass、budget不足、binding欠測、partial failureを確認。
- source無効化、Scene/Reload、graph放棄、取消、遅延callbackでrelease順/資源数と実GPU完了を確認。

性能は別Gate。dispatch削減が意図でも、frame時間・RAM/VRAM改善を未測定で主張しない。

GPU試験Unavailable時: 単独Editor/メモリ80%/未保存状態/BGO/能力不足などの実証された前提理由を保存し、未実行をPassedへ変えない。CPU Gate成功・Roslyn成功だけでfeatureを製品有効化しない。完成/受入済みとは表示せず、offの候補として保持する。GPU環境での実失敗は、推測でUnavailableへ付替えない。cleanup自体の失敗はFailed。現在のGPU/BGO制約を回避する別Editor起動やclassification付替えはしない。

## リスクと対策

- context共有が別camera/描画へ漏れる: token/epochを必須化し、同frame再描画を試験。
- RG aliasだけ直して二重履歴更新が残る: handles共有と選択1回を同じ受入単位にする。
- generic opt-inがindexed capabilityを狭める: route別gateとmixed回帰。
- resize/Reloadが古いbufferを解放: generation保持とreceipt/graph放棄回収を先に実装。
- pass存在だけの見かけの安全性: 最初は固定shader組へ限定し、実pixel/depth/normalで受入。
- 調査文書を仕様へ誤昇格: Fact、Decision（本案）、未実装、受入結果を別欄で記録し、この文書の合意状態を更新する。

## 未決事項

- CameraRenderSequence/GraphRecordingTokenを実URP lifecycleへ結び付ける具体API。取得できるとの仮定で先に配線しない。
- URP17.6でrequired pass maskと実Depth Priming状態を取得するadapterの実装位置。未知状態をfallbackで正常扱いしない。
- generic selection buffer世代の保持を既存pool receiptへ接続するAPIと、上限の実測値。
- opt-inをConfigure互換引数/補助descriptorのどちらで表すか。現利用者への影響をdiffで確認する。
- Graph実行放棄を検出できない場合の回収通知。GPU受入前の必須残件。

これらは技術調査で決める事項であり、製品意図の不必要な質問へ置換しない。解決時にこの文書を更新する。

## 合意状態

ユーザーは近景のVG氷と、近・中・遠距離での粒位置の一致を希望し、2026-10-30に選択1回・共有handles・strict pass検証の具体案を承認した。新経路は段階実装し、実GPUで確認できるまで製品では無効とする。現在は土星専用の明示opt-in、必要3passの検証、Graph内の選択1回と共有handles、退避資源の完了確認を実装した。固定氷・2cameraの所有RT試験で実画素とprepass/Forward共有を確認した。実入力・Playerおよび本書の一般化案の受入とは区別する。
