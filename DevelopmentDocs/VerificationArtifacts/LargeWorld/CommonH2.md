# D24・D32 共通 H2 の検証

過去の Editor 終了時に出た未解放診断について、[確保時のスタックを取得した調査と修正後の結果](H2CoordinateChanges.md#editor-終了時の未解放)を参照。

対応カメラの既定は H2。以下の比較表で「現行」は切り替え前の方式を指す。測定は Unity 6000.6.12f1、URP 17.6.0、RTX 4060 Ti、D3D12、Reversed-Z。検証番号 0 / 16 / 1 / 10 はそれぞれ現行 D24 / H2 D24 / 現行 D32 / H2 D32。17 は単精度 log2 を使う D24 対照。

## 符号と単位

正の視線方向距離 d を N〜L にクリップする。T=ln(L/N)、i=round(K ln(d/N)/T)。深度0は背景。D24 は K=16777214、保存整数 16777215−i。D32 は K=1056964608、保存値 asfloat(0x3f800000−i)。両端を含む有効符号数は K+1。隣接距離比の積が L/N なので最悪比の下限 exp(T/K) は等比で達成できる。復元値は N exp(iT/K)。理論1刻みは d expm1(T/K)。Near=0.3 m、Far=2^95 m の場合は17.93277 bit と23.91005 bit。距離を変えても差は5.97728 bit。端点の予約と指数関数のため倍率は厳密な整数ではない。

カメラからの視線を view Z=-1 に正規化して長さを r とすれば、既存の対数描画での eye depth は log2(1+Mrd)/r。D09 の中心線は r=1。View Scale M は写像と逆写像に必要だが、固定の論理 N,L の H2 配分には入らない。深度比較には復元後の float を使わない。GPU の全符号を識別できることは証明していない。

## 既定切替後の再測定（2026-12-21 JST）

D32Lab 内の defaultH2c.xml（引数なし）と newLegacy.xml（-omniLegacyDepth）は各65件、newGpu.xml は72件。全件成功、スキップなし。計測と合わせて成功した10回の専用ログはいずれも Tundra build success。C# エラー、Shader error、Shader warning、例外は0。初回の2試行は Bee の子プロセス起動が Windows 1816 で失敗し、BEE_BUILD_THREADS=3 で解消。開発ビルド判定の非推奨警告も修正済み。

ライセンス照会関連のエラー表示は10回合計112件。既存の C# 非推奨警告は初回の10箇所（Earth2RainPlayCapture、Earth2Cinematic、EarthFlight、OmniDecalEntityGuard）。ValidatedOnly の版差警告は3回。D09 以外の9回で終了時の Persistent 2割当の報告が各1件、D3D12 未解放リソースは全面負荷で6件、他の8回で各2件。以前の h2coverage.log と h2distanceOff.log でも同件数を確認した。原因は未特定。newGpu.log の終了処理で abort_threads が4件あり、h2tableGpu.log でも4件。

正式受入は対象外。以下は開発プロジェクトの測定。パスは TestResults 以下。試験用シェーダーで切り替える方式と製品カメラの選択を区別する。

- D08 は DepthResolution/20261220-235658-116/indices.csv。クリア、直接保存、分割入力を各3602件。D08 固有の符号範囲の対照試験。
- D09 は D32Lab/20261220-235831-077。後述の -commonH2 で、粗い走査の外側でも2倍または半分へ拡張し、上下限の幾何平均で絞る。保存深度の同値と逆転を失敗として集計し、両描画順の色で照合。gpu.csv の rate は失敗率、separatedRate は識別率。97距離×3位相×5方式の1455条件のうち1454件は50±0.1ポイント、1件は上下限比1.0001以内。前回 20261220-181317-903 と scan.csv の SHA-256 が一致。延べ逆転数は保存深度で 0 / 0 / 934 / 0、保存前の z で 264 / 264 / 934 / 546。H2 の最大符号誤差は両形式とも1。理論値と実測は D32Lab/defaultStudy/four.html、four.csv に出力。
- D10 は LargeWorldPlates/20261220-235758-970。後述の -commonH2 に -autoP50 を追加し、depth-plates <結果ディレクトリ> で p50-samples.csv の符号と p50.csv の各試行を照合して boundary.csv を生成。二枚板の中心付近の同一画素で32カメラ位置を標本とした。単独描画で手前の符号が奥より大きいときだけ成功。50%未満と50%以上を挟むまで間隔を2倍または半分にし、区間幅が上限の1/256以下になるまで二分。下記は標本上の区間で、母集団の信頼区間ではない。両経路の結果は一致し、逆転0。1位相欠落の検査用入力は CLI が終了コード2で拒否した。

|方式|D10 50% 境界 mm|D09 50 km 位相0の最近接 mm|
|---|---:|---:|
|従来 D24|148.376〜148.773|133.417|
|H2 D24|105.133〜105.530|100.130|
|従来 D32|15.820〜15.869|26.858|
|H2 D32|1.599〜1.606|1.573|

D10 は抽出した箱の面、D09 は中心視線上の1024画素の分布であり、標本が異なる。50%境界は安定識別の保証ではない。

- LargeWorldPlates/20261220-235914-318（正面）と 20261221-000053-751（20度）で各2016行。50.78125 mm 差の手前先描きで、正面の誤表示率は84.20 / 86.99 / 14.28 / 0 %、傾斜は86.96 / 83.01 / 20.73 / 0 %。正の間隔で奥先描きの誤表示は0。
- 128地点は 20261221-000226-463 と 20261221-000314-797。D32Lab/defaultStudy/wide に集計。前回と同じ誤表示率・色切替率を再現。D24 の1刻み未満の結果は軌道に依存する。
- 20261221-000401-589 は全面負荷。8層で両経路を合わせたGPU時間中央値は0.714752 / 0.713728 / 0.637952 / 0.599040 ms（各480標本）。この GPU 時間は、後で測り方の誤りが見つかったため、比較の根拠に使わない（[GPU 時間の測り方の誤りと、測り直し](H2RemainingResults.md#gpu-時間の測り方の誤りと測り直し項目10272829d16-12enc-7enc-11)）。正面と全面負荷の計測区間で静止板の行再転送と計測スレッドの割当はいずれも0。探索で板を置き直す処理は性能計測に含めない。検証用 BRG の数値を製品 BRG の値として扱わない。

## 再現手順

- Developer CLI の `depth-h2 <dir> <D09 dir>` で four.csv、four.svg、four.html を生成。N=0.0005,0.3,1,100 m と L=1e5,1e12,2^95 m の直積。現行は中心視線、M=0.1/N、余裕5%。現行D24は局所微分、現行D32は隣接floatの逆変換。各区間4097点に代表距離と指数境界を追加した標本。Near 0.5 mm の現行D32優位の標本は 0.500〜0.537 mm と 1.021〜1.081 mm 付近で、最初の点で H2 は約8.63%刻みが広い。区間端の厳密な交点ではない。
- D09 は `Omni.Verification.DepthDistributionProbe.Run -commonH2 -quit`。TestResults/D32Lab/20261220-180316-224。1方式あたり97距離×3位相×1024画素、描画順を往復。0.3 m 未満は Near 0.5 mm。50%付近の板間隔は1刻みと別。D32現行の逆転934は複数間隔を含む延べ画素数。H2は両形式で0。D24の最大符号差は17が3、16が1。D32の10は1。
- D10 は `Omni.Verification.Editor.LargeWorldPlateStudy.Run -commonH2`。Editor の更新を待つため -quit は付けない。TestResults/LargeWorldPlates/20261220-180421-992、追加の -d32Tilt は 20261220-180608-380。CLI の `depth-plates <dir>` で集計。50 km、重なり領域、手前を先に描いた場合の誤表示。両経路同じ値。逆順では正の間隔で誤表示0。傾斜は20度。

| 条件 | D24 | H2 D24 | D32 | H2 D32 |
|---|---:|---:|---:|---:|
| 50.78125 mm / 57624画素 |48518|50127|8230|0|
| 20度 / 64665画素 |56233|53677|13405|0|
| 192 mm / 28812画素 |11213|0|0|0|
| Renderer 平行移動 CPU ms |0.53885|0.54865|0.52855|0.52975|
| Renderer 平行移動 GPU ms |0.229376|0.212992|0.211968|0.211968|
| BRG 平行移動 CPU ms |0.55080|0.54015|0.56015|0.53755|
| BRG 平行移動 GPU ms |0.214016|0.218112|0.207872|0.206848|

960×540、各条件3回×80フレーム中央値。平行移動の計測区間のスレッド割当中央値0、静止板の深度行再転送0バイト。全条件のうち通常 Renderer の現行D24回転7件と H2 D24静止1件のGPU時刻は欠測として除外。検証用の平面方程式と常駐行を使い、通常の MeshRenderer と PlainBrgLightingFixture で比較した。製品の任意三角形、RadialSceneBatchBackend、URP用深度コピーやPlayerの費用を含めた値ではない。

## 互換性の確認範囲

実測した Graphics API は D3D12 のみ。[Unity の形式照会](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/SystemInfo.IsFormatSupported.html)と実アタッチメントの形式を区別する。[WebGPU](https://www.w3.org/TR/webgpu/#depth-formats) の depth24plus は内部32 floatもあり得る。[Vulkan](https://docs.vulkan.org/guide/latest/depth.html) もD24S8とD32S8の両方を必須としない。[Metal](https://developer.apple.com/documentation/Metal/MTLDevice/isDepth24Stencil8PixelFormatSupported) でD24S8を仮定できない。[HLSL](https://learn.microsoft.com/en-us/windows/win32/direct3dhlsl/dx-graphics-hlsl-semantics) の SV_DepthGreaterEqual はラスタ深度との大小条件が前提。対数写像の投影とH2の符号の間に全三角形で同じ大小関係があるという証拠はなく、Early-Z の維持は未確認。

## 製品統合に残る境界

RadialFacePlane の ray はビュー Z=-1 を逆回転したもので、交点パラメータ t が視線方向深度。hit.relative を単精度にした後で低位を復元できない。D10のX平面専用の式をここへ流用しない。RadialInject の通常頂点、VFX、水面、Graph の出力についても同じカメラ規約が必要。OmniCameraDepthSampling の従来の D24 変換は線形深度が前提で、D32 は変換対象外。H2 では画素ごとの視線長とクリアを考慮する。形式不一致時は既存の全体フォールバックを使用する。

## 追加の実測と製品候補

- Core の共通 HLSL で再測定した D09 は 20261220-181317-903。読み戻した符号を復元し、中央の写像後の深度差が 0.00004 以内か検査。scan.csv と gpu.csv は初回と同一。これは後の製品パス全体での検査とは別。
- 128地点の試験は D10 に -commonH2 -widePhase -halfPhase を追加。BRG 側にはさらに -secondPhase を付ける。最初の一括実行2件は取消のため除外し、別プロセスの 20261220-181714-027 と 20261220-181822-112 を `depth-wide <dir> <Renderer dir> <BRG dir>` で合算。2.688971 m移動、回転なし。手前先描きの誤表示率は両経路で 84.28 / 74.06 / 14.52 / 0 %、連続標本の共通画素の色切替率は 13.14 / 21.42 / 22.32 / 0 %。1刻み未満の場合、H2で誤表示が減っても色切替が増え得る。現行でも切替があるため、このトレードオフを許容して両形式のH2を優先する。
- 全面負荷は D10 -commonH2 -d32Coverage、20261220-184447-640。8重のGPU中央値は通常・検証用BRGとも 0.715776 / 0.714752 / 0.637952 / 0.599040 ms。8重は全件取得。1重と4重では計105件のGPU時刻が欠測。欠測をゼロ時間に含めていない。
- D3D12 の条件を満たす単独自己中心 Game カメラでは両形式とも既定で H2 を使用する。Editor と Development Build で従来方式を比較する場合は `-omniLegacyDepth` を指定する。以下の `-omniH2` と引数なしの比較記録は切り替え前のもの。現段階では L が N の2倍以上で有限のものに限定。Range.z の -1 はD24、-2 はD32。カメラの正規化係数と 512 要素の float4 表（8192バイト）を利用。Near / Far / 形式の組をキーに、直近4組の表を GPU 定数バッファに保持する。初回と追い出し後は1組8192バイトを送信する。ヒット時には表を再送せずバッファを指定する。View Scale の変更は復元係数だけに影響する。毎物体の再計算や再送は加えていない。これはコマンドのデータ量でありGPUバスの実測値ではない。
- 交点方式では t と除算の残差を使用。法線と相対頂点、内積の丸めは残る。通常の補間経路では元の論理座標の仮数指数を使い、対数写像と透視投影のやり直しを省いた。変換器は交点を初期化し、交点と補間の片方だけを実行する。未初期化時に変換済み Lit の色が NaN になり、手前の赤い板の深度が合っていても黒くなる状況を再現した。色・法線・視線の一時出力は撤去し正規に再生成済み。

## 受入状況

D3D12 EditMode の結果は TestResults/D32Lab 下の XML と同名のログで確認できる。h2product9 は -omniH2 で46/46、h2baseline は引数なしで46/46。後者のステンシル窓は従来の D24 のみ。h2gpu は関連回帰72/72で、一部は手動の描画コマンドを使うため H2 の通過を保証しない。ステンシル窓の連続実行中に元のパイプライン参照が消失する問題は、試験用アセットを保持し元の資産パスから復元できるようにして解消。終了後の QualitySettings.asset に差分なし。

H2 で左右の窓を切り替えた結果は TestResults/D24StencilWindow/20261220-185558-904 と TestResults/D32StencilWindow/20261220-185559-137。透視深度の期待値 0.3634903133 に対して D24S8 は 0.3634903431、D32S8 は 0.3634902835。いずれも別の D32 深度プリパスから R32 にコピーした結果。この2点だけで全距離の復元精度は判定できない。

## 深度プリパスの形式制約

URP 17.6 の UniversalRendererRenderGraph は、プリパスに描く場合に cameraDepthTextureFormat を使い、コピーだけの場合に R32_SFloat を使う。D32・H2 の最遠符号は 0x00800000（2^-126）。D24_UNorm の半刻み 0.5 / 16777215 を下回るため、D24 に書くと背景の 0 になる。D24・H2 の最遠符号も D16 では同様に失われる。

カメラの準備時に Renderer の depthAttachmentFormat と depthTextureFormat の Default を CoreUtils.GetDefaultDepthStencilFormat() で解決する。D32・H2 には D32 のプリパス設定、D24・H2 には D24 または D32 の設定が必要。条件に合わないときはカメラ全体で従来方式を選び、Renderer 資産の形式は変更しない。プリパスの実行が決まる前に符号を統一するため、実際には R32 コピーだけで済むフレームでもこの制限がかかる。

判定追加後は RadialDepthTargetTests と RadialD24StencilWindowTests を実行。h2formatShortOn と h2formatOffClean で各23/23合格。うち各8件は形式の適合判定であり、すべての組み合わせを GPU 描画した試験ではない。最初の広い試験 h2formatOn は中断、通常スレッドの h2formatShortOff は XML の23件合格後に中断したため、後者は D3D12 の -force-gfx-direct でも再確認した。中断分は正常終了した試験として数えない。終了時の D3D12 未解放バッファ Buffer-16-48 と Buffer-16-4（各128 B）は変更前の h2product9 と h2baseline にも記録されている。

両46件のログでコンパイル成功、Shader error と実行時例外は0。各回でライセンス照会404が11件、トークン取得不可1件、変換器の ValidatedOnly が1件。H2 側で既存 Water.shadergraph の Reflection Probe 廃止予定1件、従来側で Unity AI MCP のプロセス情報収集5件と署名収集9件。h2gpu では同じライセンス12件と変換器1件に加え、テスト生成物の警告1件。

対応カメラの既定を切り替えた。正式受入は今回の対象外。実 LargeWorld 全体、製品 BRG の常駐更新と画素結果の同時計測、異なるカメラの交互描画、Scene View、SSAO、Decal、独自の手書き深度、各 API、Player 1000フレームでの比較が残る。今回の候補は下記を参照。Galaxy 本体は削除済み。S00〜S05 の Scene は存在するが、S05 の保存時の RadialCamera は無効で、ベンチマークの起動だけでは H2 を検証できない。Editor の小規模試験結果を配布 Core の受入や Player 実測には使わない。

## 製品候補の追加検証

- Grass の6種類の変換元で、現行の写像と逆写像が使う mode と log2ViewScale に引数を合わせた。物理ラスタとアンカーの双方で写像前の視線方向距離を使う。h2grassBefore では旧6引数呼び出しでコンパイル失敗。h2grassProbe は 6000.6.12f1 用テンプレートを D3D12 で描画し、両経路・両形式の4件が合格。Near 1、Far 256、距離16、横方向3の条件で期待符号との差は1以内。Grass の間接描画シーンや Compute 全体を実行した結果ではない。
- h2table1 は43/43。H2AlternatingCameraSettingsReuseResidentTables は4組を投入してから View Scale の変更、5組目の投入、追い出された設定の再使用、解放後の再投入を検査。表のデータ量は SetBufferData の呼び出しに基づき集計する。最大で GPU 32 KiB と作業用 CPU 8 KiB を確保する。プロセス終了・Editor 終了・アセンブリ再ロードの前に解放する。
- h2distanceOn は63/63。H2ConvertedLitResolvesDistantPlates は受入用コピー convlarge の Red_5e4_1e-6 と Blue_5e4_1e-6 を参考に、一辺5240.778 m の正対する平面を視線中央に置く。元の箱の厚みと絶対位置は再現していない。50 km、Near 0.3 m、Far 2^95 m で、D32 の 0.05 m 指定（float 差 0.05078125 m）、D24 の 1 m 指定を比較。生成 Lit と手動の描画コマンドで奥単独、手前先、奥先を描き、中央の色とアタッチメント深度を検査した。D24 の 5 cm 安定識別や製品 BRG の描画を示す試験ではない。
- h2distanceOff も同名の63/63。起動引数で選択するカメラ経路はこの場合は従来方式。H2の単体検査は引数に関係なく明示的にH2を指定するので、旧方式の精度比較として数えない。h2tableGpu は LogDepthGpuTests 71件と RadialBrgLightingContractTests 1件が合格。各試験は D3D12 の -force-gfx-direct で行った。通常スレッド設定の Player 性能を推定できない。
- 最終3回のログは各回、ライセンス照会404が11件、トークン取得不可1件、ValidatedOnly 1件、終了時に既知の128 Bのバッファ未解放2件。Editor ログのシェーダーエラー・警告は0。h2table1 の全体再取り込み時に既存 C# 警告11箇所と Evict-before-extend 10件。別の ShaderCompiler ログには RadialDepthEncoding.hlsl の OmniRadialResolveMappedViewFromAttachment に対する未初期化の可能性の指摘もあった。運動ベクトルと物理深度コピーの各分岐を引き続き検査する。

## 受入を再開する条件

作業用の TestResults/D32Lab/h2accept/ に環境設定と実行記録を保存。candidate1/Omni-0.1.0.tgz（SHA-256 b1833496d5feba810123513de8022955d5b476c13f323c07055ced8654e08422）は未署名の調査用。ビルド本体の終了コードは0だが MSBuild の終了待ちで管理ジョブを取消。contents.json で対象8ファイルの格納内容を照合。製品配布には使用しない。

- UnityUpgrade 6.6.12 の PlanOnly は対象 Editor と URP 本体を照合した。環境試験の実行記録はない。正式 Preflight は変換器の該当ゼロ、複数、未対応の Manager 操作記録が不足して停止。aih の環境工程も NOT_RUN。
- 署名前の QualifyConverter 事前検査では 6000.6.12f1-URP17.6.0 プロファイルとランタイムのシェーダー群のハッシュが不一致。共有ブローカーは status に isolatedRenderProtocol=1 を返しておらず、UrpManufactureHost.BrokerStatus の要件を満たさない。
- [配布 Core の受入手順](../../CoreAcceptance.md) に従い、受入済みの隔離描画環境で版別変換器を再生成し、専用の製造用コピーから候補を出力する。署名前の代表描画、署名、同一候補の Manager UI 3ケース、正式受入の順に進める。過去の描画済み記録を流用しない。


## 実シーンと製品 BRG の事前計測

[LargeWorld の H2 計測](H2ProductStudy.md) に実シーンの E25（両描画順の平均誤表示率25%）、製品 BRG の転送量、描画時間、他 API で確認した範囲を記載。固定位置と128地点の統計は分けて読む。正式受入とは別に実施した。
