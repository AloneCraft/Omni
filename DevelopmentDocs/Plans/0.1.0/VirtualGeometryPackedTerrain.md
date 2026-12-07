# VG 地形頂点の12 B形式（段階3/6）

上位仕様は `VirtualGeometryNaniteMigration.md` §3.6（D6）。N=8のpoolでも、32 B頂点のままでは1 pxの作業集合がWebGPUの128 MiB bindingへ入らない場合がある。codecに続き、混合pool・CPU生成のupload・共有indexの復号・親morph・接地昇格をAssetsへ接続した。GPU生成から圧縮poolへの出力も接続した。動画による誤差/性能、WebGPUの実行は未了である。

## データ契約

- 頂点は3つのscalar uint、12 B。word0は位置X/Yのunorm16、word1は位置Z/八面体法線X、word2は八面体法線Y/補助flag16 bit。`uint3` のメンバーのalignmentへ依存せず、scalarを3つ並べる。
- 位置はslotの相対boundsのmin/extentで復元する。boundsは2つのfloat4、32 B/slot。絶対惑星座標を量子化しない。extent=0の軸はminへ固定する。
- UVは共有格子のindexとkeyから復元する前提で、12 Bへ含めない。Cell固有の色タイル・追加材質値は別の契約である。
- 有限でない入力、ゼロ法線、負のextent、表現範囲外の位置は明示的に拒否する。clampだけで不正な地形を作らない。生成失敗ならready世代を更新しない。
- 正常な位置の量子化は最近傍（`floor(x+0.5)`）。位置の量子化だけの誤差の上界は `length(extent)/(2*65535)`。floatでの復元の丸めも測定値に含める。法線の目標は角度差0.1°未満。

## 継ぎ目・接地

隣のslotと別々のboundsで量子化すると、共有頂点のbit一致は保証されない。圧縮だけでスカート無しの水密性や接地のbit一致を宣言しない。交点と辺の共有位置の符号化を検査するまではスカートを残す。接地で保護する領域は、承認済み方針に従いCPU生成の配列を保持し、圧縮による誤差を無断で許容差へ置き換えない。

## live poolへの接続

**Decision**: N=8/16の明示指定の共有index経路から接続する。1本のuint word bufferに、全logical slotの12 B領域と、保護する接地/CPUアンカー用の32 B領域を置く。64 B/slotの別レコードに、量子化min/extent、UV範囲、物理word位置、形式を保存する。32 B領域は元の位置・法線・UVをbitのまま保持する。Shaderの自身/親/skirt上端の参照は同じloaderを通し、接地だけ量子化で緩めない。

32 B領域の上限を別に指定し、割当中の接地以外へ無制限に残さない。枠が埋まったら、保護から外れた32 B slotを保持したCPU正本から12 Bへ戻す。同期GPU readbackを通常frameへ入れない。全枠が保護中なら生成を未readyのまま残し、親を維持して容量不足を明示する。枠数とCPU正本の保持量も実メモリへ数える。

量子化とfloat復元の誤差分をCell/clusterのcull boundsへ加える。後で32 Bから12 Bへ移るslotも、最初から同じ余裕を持たせる。旧32 B poolは圧縮モード中に全数確保せず、既存bind用の1頂点だけにする。word bufferは接地の別枠を含めて128 MiBへ収める。Shader bindingは旧頂点・word・storage record・選択slot・描画record・可視一覧の6本に、材質の追加bufferを足して検査する。

CPU生成のupload・復号・接地昇格に続き、GPU生成の出力もbounded scratchから同じword poolへ符号化する経路を接続した。対応したGPU入力をCPUへ戻す旧暫定制約は解除した。接地/CPUアンカーと未対応入力のCPU生成は維持する。デモ既定とMoonは受入・担当調整まで変更しない。

### 現在のAPIと確認範囲

`PlanetHeightTerrainSource.PackedTerrain` は既定false。GridQuadsを8/16、IndexedTerrainをtrueにしてから有効にする。`ExactTerrainSlots`（既定1024、最低6）はCPUアンカー6個を含む32 B別枠で、変更するとpoolを作り直す。先にPackedTerrainをfalseへ戻してからN=64や従来描画へ切り替える。材質・property供給元は共有indexの契約を満たす必要がある。対応しないbatchを32 Bのdummyへ誤って描かず、DrawErrorへ理由を出す。

`TerrainVertexStorageBytes` はword buffer・slot表・bind用dummyのGPU確保量、`TerrainExactCpuBytes` は32 B正本を保持するCPU配列の確保量である。cluster bounds、選択/描画資源、CPUのkey/frame/cacheは含まない。全メモリと取り違えない。別枠不足は `PackedStorageReason` に出し、接地を未readyのまま待たせる。

**Fact（D3D12）**: Runtime/Editor/Testsのコンパイル、CPU4件、ShaderのDXCが成功。実GPUのpool4件、mixed頂点/親/skirt復号4件、通常のsourceの接地昇格/容量不足3件も成功した。現行の全VGは694件中693成功・失敗0・計測用スキップ1、ストリーミング249全成功。圧縮GPU出力の追加10件を含む。

N=8で実際にGPU bufferを確保した結果は次のとおり。生成や描画を行わない容量probeであり、1 pxの実作業集合が足りたという受入ではない。

| logical slot / 32 B別枠 | word buffer | slot表込みGPU量 | 従来の32 B頂点だけ |
|---|---:|---:|---:|
| 56,100 / 1,024 | 82,598,256 B | 86,188,656 B | 210,038,400 B |
| 69,300 / 8,192 | 127,968,048 B | 132,403,248 B | 259,459,200 B |

### 実シーンの未達事項

CosmicScaleのu=7.55、E2/4 px、N=8、pool32,768、接地別枠8,192で、実RenderGraphの描画も確認した。圧縮modeのGPU頂点記憶は78,774,304 B（dummyを含む）、同数の32 B頂点は122,683,392 B。撮影時のCPU正本は11,089,728 B、別枠の使用は2,962 slotだった。描画設定エラー・slot受付失敗は観測時0で、ContactRegionsReadyはtrueだった。

ただしCPU生成の従来形式は36回・5秒間隔（最初と最後のsample間は約188秒）の観測で収束せず、撮影時にも11,746件の生成待ちがあった。圧縮形式の撮影時も約9,700件の待ちがあり、cutが異なる。両画像は生成中の診断用で、画質差・三角形削減・fpsを比較して合格とは扱わない。古いN64起動時のLandingReportも再計算しておらず、新N8の三角形数には使わない。画像の下半分は主cameraのviewport外のclear。GPU選択とGPU生成を接続する必要があり、待ち時間の増加や俯瞰/接地の除外で受入を代替しない。

現在のコード/Native試験の正本は `gpu-round-native-evidence.json` と同名prefixのXML。待機fast pathを含む全回帰も確認済み。常駐表の接続時点は `residency-live-native-evidence.json` に固定する。圧縮GPU出力の接続時点は `packed-gpu-native-evidence.json`、`packed-gpu-full-vg.xml`、`packed-gpu-streaming.xml` に固定する。前段の容量/Scene probeは `packed-live-gpu-memory-probe.json`、`packed-live-scene-probe.json` に固定する。写真は `packed-live-n8-unpacked-generating.png` と `packed-live-n8-packed-generating.png`。動画と同じcutでの比較は未了。検証後はPlay停止・Scene未変更・N64・共有index/圧縮OFFへ戻し、Moon/SolarSystemの資産とデモ既定は変更しない。

### GPU生成出力の接続

生成task（96 B）/result（48 B）のidentityとleaseを保ち、生成先だけをbatch内のscratch slotへ写す。logical slotのidentityは変えない。生成後のPack kernelがword poolとslot表へ書き、量子化余裕をCell/cluster boundsへ足す。scratchは最大256要求分で、N=8は958,464 B、N=16は2,924,544 B。32 B全poolを常駐させない。`TerrainVertexStorageBytes` はこの一時bufferを含まず、dispatchの `ScratchVertexBytes` で別計測する。

pack完了はresult48 B＋storage record64 Bの112 B/要求で小さくreadbackする。元のslot世代・pool epoch・要求番号・statusとmetadataのaddress/formatを検査してからreadyへ公開する。接地移動・slot再利用・Rebuildでは元のpool所有者の完了を待ち、現在のpoolへ古い結果を混ぜない。CPU recordも `GenerationVersion` を使い、baseの割当番号とLayerのslot世代を混同しない。疎なslotへの生成、失敗した入力だけを未公開にすること、poolのRebuild、noise/実データのCPUとの一致と接地昇格をD3D12で確認した。

GPUの量子化extentは、正の軸を必ず次のfloat値まで外へ広げる。`min+extent<max` の条件だけに頼った範囲では、実GPUの一部の面で元の最大頂点が領域外と判定された。1 ULPの外向き丸めでN=8/16の6面が成功した。範囲外をclampで通す変更はしない。`packed-gpu-bounds-rejection.json` と `packed-gpu-bounds-outward.json` に同じ入力の前後を固定した。

生成kernelの共有メモリは15,992 B、Packは40 B。Packのstorage bindingは7本。GPU結果の値でグループ同期前に早期returnしない。無効な要求も全laneが同期点を通り、書込みだけを抑止する。DXC cs6とFXC cs5、およびUnity DX12で検証する。WebGPUの変換と実行の確認は別に残る。

## 検証と接続の順

CPUで全八面体の向き、端点、ゼロextent、大小の局所bounds、範囲外の拒否、ABIの固定ベクトル、量子化誤差を確認する。HLSLに同じ形式を実装してDXCで検査し、実GPUのencode/decodeのテストをコンパイルする。実行はEditor操作の再開後とする。

その後、poolの12 B化、boundsの常駐表、頂点入力のdecode、morphによる親のdecode、CPU接地の別経路、GPU生成のreadyを一括で接続して比較する。codecのテスト成功やメモリ試算だけを、実際の描画・性能の改善として報告しない。

## オフライン結果（2026-10-25）

CPUの7ケースとDXCの1カーネルが成功した。codec単体の実GPU1件も、その後のD3D12の基礎試験で成功した。ランダムな位置・法線3万点と八面体の端・全方向5444点で、法線の角度差は最大0.003715°だった。位置は、量子化上界にfloatの復元誤差の余裕を足した範囲に収まった。写真の差分や実際の画素誤差は未測定。

N=8・スカートあり117頂点/slotで、上位設計のresident数の試算を当てはめると以下になる。頂点bufferだけのbinding判定であり、総メモリや現場面の収容を保証しない。

| resident slot | 32 B頂点 | 12 B頂点 | 別のbounds表 | 12 B頂点の128 MiB binding |
|---:|---:|---:|---:|---|
| 56,100 | 210,038,400 B | 78,764,400 B | 1,795,200 B | 収まる（試算） |
| 69,300 | 259,459,200 B | 97,297,200 B | 2,217,600 B | 収まる（試算） |

同じ位置を別の2つのboundsで符号化する合成診断では、復元位置に0.00001594 mの差が出た。これは実際のMoonの隙間の測定ではなく、独立した量子化ではbit一致しないことの具体例である。スカートとCPU接地の制約は解除しない。

証拠: `TestResults/Geomorph/20261025-135846/packed-terrain-cpu-tests.txt`、`packed-shared-edge-diagnostic.txt`、`packed-terrain-offline-verification.json`、`gpu-foundations-native-after-small-angle.xml`。Editor外の再実行は `Tools/Invoke-VgPackedOffline.ps1`。
