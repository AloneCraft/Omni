# 実LayerからGPU描画geometryへの差分供給

## 背景

承認済みG2と `VirtualGeometryGpuDrawRecords.md` のslot geometry64 Bを、実際のLayerの生成・接地・退避へ接続する。record writerはUnityで検証済みだが、入力を試験データから作っている。通常描画へつなぐには、生成に使ったframeとboundsを差分で供給する必要がある。

## 現状の観察

`PlanetLayerSource` はslotごとのkey、世代、生成frame、実boundsを持つ。`VirtualGeometryClusterSource.OnSlotReadinessChanged` は生成予約・完了・解放で呼ばれる。`MarkPinnedGpuResidencyDirty` は接地領域の更新前後で呼ばれる。既存の `TryEvict` は割当済みの子を持つ親を退避させないが、GPUの描画寿命をそれだけで保証はできない。

## 引き継ぐ仕様と目的

生成に使った `cellFrames` と `actualBounds` を正本とする。大きい絶対位置をfloatで引かず、親原点−子原点と接地原点−描画原点をLogicalで引いてから変換する。GPU recordと同じ64 B geometry、32 B exact originのABIを維持する。

通常frameのCPU全slot走査を追加しない。利用開始時だけ常駐slotから初期化し、以後は変更slotと、そのkeyの直接の子4つをdirtyにする。geometry journalはCPU側でconsumer別のackを管理し、古いackで新しい更新を消さない。

## 提案設計

まずCPUの正本と差分packetを実Layerへ接続する。geometryとready世代を同じ72 B packet（slot4 B、ready4 B、geometry64 B）に入れる。初回は未使用slotのゼロも含め、GPUの未初期化値を残さない。packetは厳密なslot順で一意とし、journalのidentityとpool epochを照合し、slotの更新版がpacketのrevision以下の場合だけdirtyを落とす。旧packetのackでも未変更slotは消せるが、その後に更新したslotのdirtyは保持する。

子のgeometryは、割当済みの親のslot・世代とLogical原点差を持つ。親の割当/ready/退避が変わったら、既知のkeyから直接の子を最大4回の辞書検索でdirtyにする。親が未割当なら親欄をゼロにし、非ゼロmorphをrecord writerが拒否する。未準備の親を準備済みとして供給しない。

rootと接地固定のslotはexact/fixed flagsを立てる。exact originは、callerが要求した固定slotだけを現在の描画原点に対して計算する。shaderのexact配列はpool slotで索引するため、address可能な容量と実際のexact slot数を区別する。viewとanchor revisionをstampに含める。

不正なbounds・quadArc・原点差がある場合はreadyを公開せず、理由を返す。差分を一部落として成功としない。

## 影響範囲

新しいgeometry journalとLayerのpartial、既存のreadiness hookとpool初期化/解放への最小追記、実Layerを使う試験。Moon/Solarの資産・Scene・既定modeを変更しない。既存メッシュのgroup/DAGはこの地形adapterへ変換しない。

## 移行手順と検証

1. journalの更新/ackを独立参照と比較する。初回ゼロ、差分、同時更新、古い/別journalのack、slot再利用、空差分を検査する。
2. 実Layerで生成前→完了、親の遅れ、接地昇格、再構築のepochを検査する。sourceから作ったpacketを既存record Graphへ渡してbit一致とfallbackを確認する。
3. patchのGPU適用と、全階層controllerのcut・geometry・readyを同じqueueへ接続する。
4. 描画後の退避照合と完了までのslot保護を実装してから、通常RenderFeatureへ接続する。

## リスクと未了事項

GPU差分適用は、Reset→Validate→Apply→Sealを同じCompute passへ記録する。全packetの索引順・epoch・ready世代・有限値を検査してからgeometry/readyの両方を更新する。初回は全slotを覆うpacketを必須とする。適用失敗は後続の選択stateへInvalidGeometryを立て、公開可否を0にする。既存record writerはそのstateを検査するため、古いmetadataを新しいものとして公開しない。status4 uintはflags/適用数/epoch/要求数で、ackにはその成功確認が必要である。GPU表とpacketのbufferはcallerが最終利用の完了まで保持する。この部品はslot再利用の許可を出さない。

本段階の差分取得は描画leaseではない。packetを取得しただけでslotの再利用を許可しない。既存mirrorの全pool読取り保護を毎frameの描画へ転用すると、連続するin-flight frameで退避が止まるため採用しない。最終経路ではGPU cutと親の参照、退避候補の世代照合、描画後の完了を使う必要がある。

GPU適用APIの実装後も、bufferの寿命、全階層refine/coarsen、GPU morph/角、実画面とWebGPUの受入は別に残る。CPU差分の成功を、4 msや通常描画の完成として扱わない。

## 合意状態

承認済みG2・CPU接地の維持・差分供給の具体化。ユーザーの「完了させて」に従い、上記の範囲を実装・検証する。汎用メッシュとの全面統合案は別文書の設計案を維持する。


## 現在の実装と検証範囲

6ファイルをAssetsへ適用した。`PlanetGpuGeometryJournal` と `PlanetLayerSource.GpuGeometry` が正本と差分を作り、既存readiness/接地/解放hookには最小限を追記した。取得されないLayerではjournalの配列を作らない。変更のないframeでは空packetを再利用する。

CPU journalの6件と、実Layerの4件が成功した。初回ゼロ、pending/ready、親原点差、後から来る親、複数consumer、pool再構築、接地の外周先読みを含む。GPU生成したCellをCPU接地へ昇格した実データから、Unity RenderGraphがbit一致のrecordを作ることも確認した。接地へ変更直後の圧縮頂点は、CPUの正確な頂点が揃うまでready=0になる。

実source→recordの試験は、packetをGPUでgeometry/ready表へ適用してからwriterへ渡す経路へ更新した。GPU適用APIの成功と、通常frameのbuffer管理・controller・描画寿命の完成は区別する。次に全階層controllerと退避照合をつなぐ。

CPU-only Monoのjournal単独測定では、7万slotの初回packetは5,040,000 B、作成7.2064 ms（journal構築時間は含まない）。千slotの更新・packet作成・ackは、初回warmupを除く7回の中央値0.2187 ms、差分72,000 B。変更なし10万回は追加確保0 Bだった。実LayerのLogical差・GPU upload・Unity frame・WebGPUの時間ではなく、4 msの受入には使わない。

結果は `TestResults/Geomorph/20261025-135846/gpu-geometry-*`。対象Gateは `run-virtual-geometry-tests:VirtualGeometry.World.Tests.PlanetGpuGeometrySourceTests` と `...PlanetGpuGeometryJournalTests`。段階の受入では全VG/streamingも確認する。

CPU producer適用段階の正本は `gpu-geometry-unity-evidence.json`。全VG715成功・失敗0・計測用スキップ1、同じRuntimeのstreaming249成功を確認した。全VGの結果XMLでjournal6件・実Layer4件の実行を照合済み。接地の試験は外周の先読みも含む既存契約を検査し、新たに生成した固定slotも差分へ含まれることを確認する。


## GPU差分適用の接続

`PlanetGpuGeometryGraph.Record` はReset/Validate/Apply/Sealの4 dispatchを同じCompute passへ記録する。GPU側は18 uint/entryとしてCPU packetのoffsetを明示して読み、geometry64 B/slotとready4 B/slotを更新する。72 Bの混在structをGPU bufferのarray layoutには使わない。初回は全slotを覆うpacketが必要で、以後は変更分だけを転送する。空packetも処理できる。packet自体にも128 MiBのbinding上限を検査する。

geometryとreadyの一方だけを適用せず、全packetが正常な場合だけ両方を適用する。失敗時は選択stateのInvalidGeometry（32）を立て、公開可否とdispatch数を0にする。既存record writerがその失敗を検出する。statusの成功（flags=0、適用数=要求数、epoch一致）を確認したpacketだけをCPU journalへackする。

Unityの対象試験では、65 slotでworkgroup境界を跨ぐ初期化・一部更新・空更新と、不正epoch/重複slot/非有限bounds/自己親/異なるselection epoch/ready世代不一致/範囲外slotの7条件を確認した。失敗時に先頭の正常entryも変更されず、ready末尾のcanaryも維持した。実sourceのGPU生成→CPU接地→delta適用→recordのbit一致も同じGraphで成功した。DXC cs_6_0とFXC cs_5_0の各4 entryはwarning-as-errorでコンパイルした。Native用HLSLはUnity専用のkernel pragmaだけを除いて生成する。

bufferの保持とGPU完了後のackはcallerの責務であり、このAPIは描画中のslot再利用を許可しない。全cameraの描画後の退避照合、全階層controllerと通常RenderFeatureへの配線、実場面の映像・性能・WebGPUの受入は残る。

GPU差分適用の現在の正本は `gpu-geometry-upload-unity-evidence.json`。uint転送形式で全VG717成功・失敗0・計測用スキップ1、streaming249成功を確認した。source hash、4 kernelsのDXC/FXC出力、対象のXMLを対応付けた。全体移行は未完了である。
