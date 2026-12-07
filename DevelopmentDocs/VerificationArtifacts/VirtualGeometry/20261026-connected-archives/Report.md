# 独立汎用メッシュarchive接続: CPU完了報告

2026-10-26。G:/Unity/6.6/Omni、branch 0.1.0、開始HEAD 27ce45848d14d47ed933a43ff6a1b878f8263a09。
設計正本: `DevelopmentDocs/Plans/0.1.0/VirtualGeometryArchiveConnections.md`。
判定: **共通local frame/格子と明示境界を持つ有限接続集合についてCPU実装・検証済み。GPU/Editor受入は対象外。**

## Fact: 原因の再確認

開始時の現ソースからRuntime/Editor/Testsの3 DLLをTempへ隔離再コンパイルした。既存 `Diagnostic.cs` は出力・参照DLLの行先だけを新Tempへ変更し、既存datasetを読み取り専用で使用。112 passed / 0 failed。

| 段階 | 元fixtureの独立境界差（地球半径換算） |
|---|---:|
| 元入力 / 量子化なしの純粋分割 | 0 / 0 m |
| mesh別16bit builder | 約87.38 m |
| 保存済みv6復号 | 約87.16 m |
| builder量子化OFF + archive別21bit格子 | 約3.11 m |

LODは残存位置を動かさず、別問題として最粗LODから外周標本5,722 / 9,216を除去する。既存のonlyGroupの外周解放と通常mesh削減テストに整合し、既存builder全体の回帰バグとは扱わない。
旧 `seams` も隔離baseline DLLで再実行し、従来の2条件の失敗（exit 1）を再確認した。`baseline-seams.log`。

## Decision: 採用方式と範囲

- `VirtualGeometryConnection` はframe ID、明示minimum/extent、builder bits、許容step、root三角形予算、境界IDとcanonical local座標/source頂点列を持つ。boundsを格子用に上書きしない。
- builderとv7 codecは同じ明示格子を使う。接続鎖だけを全生成group/LODで保持し、簡略化前後の有向辺の出現数と最終rootの完全性を検査する。通常meshの外周は従来どおり解放する。
- 全LODで同じ接続辺列を持つので、同LOD/異LODの完全cutを接続可能にする。CPU公開APIはleaf/rootの選択と既存DAG selectorによる中間LOD選択を提供する。DAGの出力は `SelectedClusters` が正本。隣接LOD差1の制限は不要だが、任意のnode集合を許すものではない。
- 接続集合全員のrootが揃うまで集合全体を公開しない。詳細不足はroot/準備済みの完全cutへ戻す。相手退避でrootも失われる場合は集合全体を非公開にする。page寿命とmetadata不変性はhost側の契約であり、GPU lease/fence統合は未実装。
- 永久固定は宣言した鎖に限って明示採用する。理由は、transition meshや境界LOD ladderの共有なしで独立生成・広いLOD差を成立させるため。最粗削減率を失い、rootが予算を超えるbuildは拒否する。全外周の自動固定、skirt、全mesh同時RAM常駐、I/O backend変更は採用しない。

## CPU結果

| 検証 | Passed | Failed | 証跡 |
|---|---:|---:|---|
| 5つの新規接続テスト + 既存payload/圧縮/階層回帰 | 33 | 0 | final-suite.log / suite-results.xml |
| 4曲面archiveを別processで読込、LOD・常駐 | 99 | 0 | final-read.log / read-results.xml |
| 元32patch・96分割の新v7を別processで読込 | 68 | 0 | final-sphere-read.log / sphere-read-results.xml |
| 既存controller + 固定CPU word pool | 30 | 0 | final-stream.log / stream-results.xml |
| 現Logicalソースの限定再ビルド・巨大原点 | 8 | 0 | final-logical.log / logical-results.xml |
| 通常mesh32個の保存済みv6 byte互換 | 32 | 0 | final-compatibility.log / compatibility-results.xml |

4 archive fixtureではleaf/root全16組合せの有向境界を検査。さらに9つの画面誤差条件×3つのpage可用性条件で既存CPU selectorを実行し、39種類のarchive別cutと76回の中間cut選択を観測した。すべて指定境界辺を維持した。全可能cutを列挙した証明ではない。

元32patchの位置比較は、復号したUVからsource IDを復元し、canonical入力点のbit IDでarchive同士を直接比較した。4,776比較、不一致0、最大局所差0（地球半径換算0 m）。rootの有向辺検査も合格し、9,216外周標本の欠落0、18か所の複数archive共有角を確認した。全7,097 page、payload 7,968,976 bytesのCRC/復号を1archiveずつ検査した。全meshの同時常駐を必要としていない。

要求pageだけの試験では初回root公開は4 archiveの4 rangeのみ。controller試験では各archiveの98〜104 page中50 distinct pageだけを読んだ。退避後の実ファイル再読込とcontroller再生成後のroot再読込を確認した。
controllerが実際に要求・分割コピー・公開・退避した間の1,184公開集合について接続辺を検査した。CPU cacheはarchiveごと8,192 bytes以内（peak 8,124 / 8,176 / 8,128 / 8,144）。固定CPU poolは6,936 / 7,828 / 8,240 / 7,004 bytesで明示cap以内。転送256 bytes/tick以内、3 submission遅延を模擬した退役でUnsafeSlotReuses=0。GPU性能・GPU寿命の実測ではない。

## 32 archive合計のコスト

同じ入力・cluster条件で接続指定なし/ありを比較。詳細は `sphere-costs.tsv` と `cost-summary.json`。

| 指標 | 接続指定なしv6 | 接続指定ありv7 | 差 |
|---|---:|---:|---:|
| root復号頂点 | 3,742 | 9,336 | +5,594 |
| root三角形 | 3,926 | 9,392 | +5,466 |
| root page | 32 | 32 | 0 |
| 全page | 7,092 | 7,097 | +5 |
| archive bytes | 9,277,200 | 9,327,092 | +49,892（約0.54%） |
| metadata bytes | 1,191,476 | 1,358,116 | +166,640（約13.99%） |
| root符号化bytes | 68,724 | 163,632 | +94,908 |
| root復号bytes（32B頂点 + 4B index） | 166,856 | 411,456 | +244,600 |
| rootを置く最低packed pool枠bytes | 76,356 | 174,612 | +98,256 |

最低pool枠はslot丸めを含むroot常駐の下限。metadata、controller管理object、refinement用追加枠は別。root頂点は復号後の頂点レコード数で、UV/法線が異なる同位置頂点を別に数える。
階層の束ね直しも変わるため、各patchの容量は単調に増えるとは限らない。4曲面fixtureの個別値は `costs.tsv`。

**精度の代償**: 球面試験の共通格子は明示した[-1.01,1.01]^3、builder16bit、許容axis step 4e-5。実stepは約3.0823e-5。元入力からの最大境界変位は2.6707670088849934e-5、地球半径換算約170.15 mだった。接続点同士の差0は元形状への変位0を意味しない。この広い格子を精密惑星の既定にはしない。複数の異なるlocal frame/格子を跨ぐ接続は今回未対応である。

## 互換性・不正入力

通常meshは引き続きv6を書き、今回の32個は旧保存archiveと全bytes一致。既存v4 reader回帰も実行し成功。既存527,612 bytesのcommon.vgも新readerで復号した。v7はv6のpayload ABIを保持し、metadata末尾の長さ付きblockにframe/格子/境界を保存する。このblockもCRCで保護する。旧readerはv7を拒否する。単一page保存は接続契約を失うため拒否する。

canonical入力不一致、入力の内部辺を接続に指定、許容step超過、root予算超過、metadata破損の拒否を試験した。実装はその他にも重複境界ID・非有限/重複標本・領域外・相手不在・格子/境界列不一致・向き不一致を拒否する。
内部更新は境界と格子を維持すれば独立build可能。境界や格子revisionを変える更新は接続集合で整合させて切り替える必要がある。

## 追加で見つかったCPU復元式の問題

共有タスクから編集中のEditor回帰1件失敗という読取情報を得た。こちらではEditorを操作していない。
固定幅CPU復号はulongからの正規化、payload復号はuintからの正規化を別の式で実装していた。隔離Mono x86で、保存済み265 root頂点の再符号化後のbit不一致265件を再現した。整数を取り出した後の式を `DequantizePosition` に集約し、同試験は.NET 10 x64 / Mono x86の両方で不一致0になった。
再現と修正後は `repack-{dotnet,mono}.log` と `repack-{dotnet,mono}-after.log`。Mono x86はx64 native簡略化DLLを使えないため、全builder suiteをMonoで通したとはしていない。途中のnative DLL読込失敗ログは最終合格へ混ぜていない。
元のEditor回帰の修正後再実行は、こちらの承認範囲では未実施。Monoの限定CPU再現修正からEditor全体の合格へ一般化しない。

## 巨大原点と未検証

現ソースのScalar/IntRaw等8ファイルをUnity起動なしで限定コンパイル。1e24の原点へ2^-10の差分をrawで加減し、float化前に差分を戻せることを確認した。4つの12分割曲面入力の全float座標を同様にLogicalへ取り込み、巨大原点を加えてからraw差分で戻した入力は、原点0の接続archiveと全bytes一致した。
これはScalarと共通local入力の限定検証。Logical Transform/Position3から実rendererへの全経路、異なるlocal原点/基底の接続、1e24の絶対float座標保存は検証していない。

Shaderは `_VGPositionMin` / `_VGPositionExtent` と21bit整数の復元式を静的照合した。CPU metadataのrange入口を統一したが、HLSL実行・FMA丸め・GPU画像・Windows/WebGPU・GPU集合公開/fence・実描画は未検証。v7と接続Pageの個別GPUロードは資源確保前に拒否する。GPU統合済みとは報告しない。
CPU suiteの既存 `Build_ContinuesLevelsUntilRootFitsOneCluster` はUnity native Mesh依存のため未実行で、33 passedへ含めていない。

## 保存保護と再実行

既存実験ソース/DLL・dataset・common asset/traceの初期hashはすべて不変。元common.vg SHA-256は68B99EF7BDEB8C643BBBBE8BFCE1FE24E88FC1400C75041EE90390CD01759E6B。
旧DirectStorage比較は再実行・改変していない。Editor起動/操作、生成asset配置、commit/push、他タスクの停止は実施していない。本体Assetsのソース編集は既存Editorの自動コンパイルを起こし得るため、連絡を受けた回帰中は区切り、解除後のCPU復元式1か所の修正を最後にC#編集を終了した。

```powershell
& Temp/ConnectedArchives-20261026/Build.ps1 bin
& Temp/ConnectedArchives-20261026/BuildLogical.ps1
& Temp/ConnectedArchives-20261026/Run.ps1 suite
& Temp/ConnectedArchives-20261026/Run.ps1 read
& Temp/ConnectedArchives-20261026/Run.ps1 sphere-read
& Temp/ConnectedArchives-20261026/Run.ps1 stream
& Temp/ConnectedArchives-20261026/Run.ps1 logical
& Temp/ConnectedArchives-20261026/Run.ps1 compatibility
```

`save` / `sphere-save` は既存専用datasetがある場合に上書きを拒否する。初期baselineの再buildも拒否する。新しい生成比較には別の専用出力先を用意する。
