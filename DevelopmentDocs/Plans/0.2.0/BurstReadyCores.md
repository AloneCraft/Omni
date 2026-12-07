# 重い計算を Burst・DOTS へ移せる形に分ける

2026-11-21 作成。地球の飛行(`Omni.Earth.Tests.EarthFlightGcMeasurement`)の重さと GC を調べた結果から、将来 DOTS・Burst へ移す時の境界と規約を決める。**いまは DOTS にしない。** 移す時に作り替えが小さく済むよう、新しく書く計算と直す計算をこの形にそろえる。

## 規約(計算の核は値だけで書く)

1. 重い計算は「値だけを受け取り、値だけを返す」静的な関数にする。Unity の物(GameObject・Component・Mesh・Material・`class` の部品)と、例外を使った分岐・文字列・`List` を新しく作る処理を、計算の核に入れない。
2. Unity の物を作る・GPU へ送る・登録するのは、核の外側(呼び出す側)に置く。
3. 入れ物は呼び出す側が渡す(使い回す)。核は中を空にしてから詰める。作業用の配列はスレッドごとに 1 組を使い回す。
4. 核は主スレッド以外から呼んでも安全にする(共有の書き換えをしない)。いまは `Task.Run` で動かし、移す時に `IJob`・`IJobParallelFor` に包む。
5. 入れ物は、移す時に `NativeList`/`NativeArray` へ置き換えやすい形(要素は struct)にする。
6. 移した後も、いまの C# 版と同じ結果になることを試験で確かめる(浮動小数の計算の順が変わるなら、許す差を試験に書く)。

## 対象と状態

| 対象 | 核 | 状態(2026-11-21) | 移す時の作業 |
| --- | --- | --- | --- |
| 岩の区画の形 | `EarthGroundScatterModel.BuildRockMesh(Frame, List<Rock>, MeshData)` | 値だけの静的関数。別スレッドで動く。入れ物と作業用の配列は使い回し(`EarthRockMeshReuseTests`)。 | 出力を `NativeList<float3>` などへ、球の表を `NativeArray` へ。`Mathf`→`math`。 |
| 遠くの木・近くの木の区画の形 | `BuildImpostorTile`、`Trees(key, List<Rock>)` | 入れ物は使い回し。置き場所を決める所(地面の高さ・水の量)は主スレッド。 | 高さの読み出し(`IThreadSafePlanetHeightProvider`)を別スレッドで読めるので、置き場所も核へ移せる。 |
| BRG のカメラ相対の送り直し | `RadialSceneBatchBackend.TryWriteCameraRelativePosition` | 基底の逆行列は使い回し(`FacePlaneEyeObject.PreparedBasis`)。Logical の引き算と符号化は、常駐物が 256 個以上なら `Parallel.For` で並行(C# のまま)。 | 常駐物の姿勢(`RenderPose`)と準備を配列に並べ、物ごとの計算を `IJobParallelFor` へ。Logical の型(`Scalar`・`IntRaw`)が Burst で使えるか先に確かめる。 |
| VG の選択と配置 | `VirtualGeometryGeometryCut.Select`、`CollectConnected` の配置 | インターフェイス越しの呼び出しが多い。 | 入力(区画の木・常駐の答え・見え方)と出力(選んだ区画の番号)を配列にする境界を先に決める。 |
| VG のつなぎ目の公開 | `VirtualGeometryConnectedPool`、`PlanetMeshConnections.TryRegion` | 公開ごとの辞書・登録の配列・共有の座標の置き場は使い回し。頂点は共有の入れ物で 1 回だけ持つ。region は区画ごとに作り、手放す時期は GC に任せている(弱い参照)。 | 頂点の入れ物(class)を、source の頂点の表(struct の配列)の番号へ置き換え、region を常駐の枠(slot)ごとの配列の置き場にする。 |

## VG のつなぎ目の確保の内訳(2026-11-22 測定)

地球の飛行全体で、つなぎ目の region を初めて作ったのが 12,321 個、GC に回収された後で同じ組(group と境界の形)を作り直したのが 1,382 個(約 1 割)、作った物を使い回したのが約 109 万回(`PlanetMeshGeometrySource.CreatedConnectionRegions`・`RecreatedConnectionRegions`・`ReusedConnectionRegions`、`FlightCpuBreakdown` の報告の「画面と VG」の行)。作り直しの大半は新しい組なので、作った物を手元に残す(強い参照の保持)では 1 割までしか減らない。

1 つの region のつなぎ目は 256〜512 点で、1 点(`VirtualGeometryVertexConnection`)は約 130 バイト(頂点の番号 24、版 8、Logical の位置 72、法線・UV 20)。同じ頂点を、隣の region と Cell の境目の頂点(`PlanetBoundaryVertices`)が別々に写している。**直した(2026-11-22)**: 頂点を 1 回だけ共有の入れ物(`VirtualGeometrySharedVertexReference`)に持ち、接続(`VirtualGeometryVertexConnection`)・Cell の境目の頂点(`PlanetBoundaryVertices`)・頂点の控え(`PlanetMeshGeometrySource.canonicalMemo`)・つなぎ目の公開の頂点(`VirtualGeometryConnectedPool.Entry`)は、その入れ物を指す。`connection.Vertex` は入れ物の中身を参照で返すので、読む側の書き方は変わらない(頂点を渡す今までの作り方も残し、その時は入れ物を 1 つ作る)。同じ条件の飛行で 1 フレームの確保が 降りる区間 1,040→605 KB、上空 2,157→1,666 KB、止まった地上 1,293→792 KB。粗い側と細かい側の接続が同じ入れ物を指すことを `PreparedBoundaryPublicationTests` で確かめる。残りは、新しい頂点ごとの入れ物(`TryCanonicalShared`、1 頂点 1 回)と、新しい region ごとの接続の配列(1 点 約 40 バイト)。

## 移す順(効果と作業の大きさから)

1. VG のつなぎ目の公開(GC の残りの大半、主スレッドの時間も大きい)。
2. BRG のカメラ相対の送り直し(物の数に比例。並行にした後は降りる区間で 1 フレーム約 1 ms)。
3. 岩・木の区画の形(すでに別スレッド。主スレッドの時間は小さい)。

## 確かめ方

- `run-earth-tests:Omni.Earth.Tests.EarthFlightGcMeasurement.FlightCpuBreakdown`(時間)と `...FlightAllocationSources`(確保の出どころ)を、同じゲーム画面の大きさで前後に比べる。
- 移した核ごとに、C# 版と同じ結果になる試験。

## 主スレッドの並行化と公開の順序(2026-11-22)
同じ飛行(2560×1440)を `FlightCpuBreakdown` で測り、次を直した。値は 1 つずつ計算したときと同じになる(最小・最大・書き込み先が別の計算だけを並行にした)。
- 境目の頂点の準備(`PlanetMeshGeometrySource.PrepareBoundaryParallel`): 外周の点ごとの鍵づくり・控えの検索(並行の間は控えへ書かないので読むだけ)・控えに無い点の地形の高さを `Parallel.For` で行い、控えと境界への登録は主スレッドで元の順に行う。高さが `IThreadSafePlanetHeightProvider` で、`EnsureCanonicalHeight` が無いときだけ。
- 選択(`VirtualGeometryGeometryCut`): 見え方の誤差と見えるかを `VirtualGeometryGeometryView.Measure` で 1 回に求め、出力の段で使い回す。
- 公開(`VirtualGeometryGeometryRenderer.CollectConnected`): 待っている公開を置き換えるときは、新しい公開を先に登録してから古い方を手放す。先に手放すと共通の region が毎回登録し直しになっていた(1 回 190→約 14 region、`Acquire` 11.3→1.3 ms)。原点が同じなら待っていた `Frame` を使い回す。
- 釣り合わせ(`TryPrepareCut`): active の祖先の集合で、隣が細かいことを 1 回の検索で判定する。
- GPU へ送る前の詰め直しと境界球(`VirtualGeometryConnectedPool.Upload`、`VirtualGeometryGeometryPool.UploadVertices`)、BRG のカメラ相対の位置(`RadialSceneBatchBackend.TryUploadCameraRelativeTransforms`、256 個以上)を並行にした。
- BRG で常駐物を外すとき: 一覧の位置(`m_ResidentListIndex`)と、依存の表へ登録した鍵(`m_DependencyKeysByResident`)を常駐物ごとに覚え、一覧全体・表全体をなめない(木がまとめて消えると本数の 2 乗になっていた)。
- BRG に木を足すとき: 足す分の登録(`BuildRecords`)の前に、必要な容量の下限(`RadialSceneResidentStateIndex.MinimumGpuCapacityAfterAdding`)で容量超えを見つけ、全体の作り直しへ切り替える(登録してから取り消していた。登録の後の確認も残す)。容量超えの作り直し(`PatchEscalation`)は森の近くで 1 回 約 120 ms。容量は超えるたびに 2 倍になる。
- 地上の散らばり(`EarthGroundScatter`): 区画を壊すとき(BRG から外して 30 フレーム後)、森でない区画の置き物(GameObject・Logical の Transform・MeshFilter・MeshRenderer)と森の木の置き物を取っておき、次の区画で使い回す(`TilesReused`・`TreesReused`)。遠くの木の区画は上空 20 秒で 3,000 個以上作られていた。同じ Renderer を同じ反映の中で外して足すと BRG が全部を作り直すので、取っておくのは 30 フレーム後。
- BRG の記録づくり(`TryBuildRecords`): 実行時に作った材質(森の木の材質)を BRG 用に変換する結果を、構築 1 回の中では元の材質ごとに使い回す(`m_BuildRuntimeMaterials`)。木を 1 本足すたびに、材質の一覧の走査・値の写し・キーワードとパスの設定をやり直していた(森の近くで 1 フレーム約 6.2→0.5 ms、差分の反映の全体 12→7 ms)。次の構築へは持ち越さない(毎回、元の材質の今の値を写す)。
- Logical の Transform の有効化(`Omni.Logical.Transform.OnEnable`): Cinemachine の部品が同居していないかを `GetComponent(string)` で探していたのを、名前から型を 1 回だけ探して控え、型で探す形にした(Cinemachine のアセンブリだけを調べる)。木を作るフレームで有効化が 1 本約 0.1 ms かかり、森の近くで木の作成が 12→7 ms。警告が出ることは `OmniValidatorTests.LogicalTransformReportsCinemachineWriter` で確かめる。
- BRG で常駐物を外すとき、見え方の中継の部品の一覧(`m_VisibilityRelays`)も位置の控え(`m_VisibilityRelayIndex`)で入れ替えて消す(全体を Unity の null 判定をしながら探していた。反映 2.9→2.3 ms)。所有の一覧の探しは整数の比較だけで軽いので、そのまま。
- 読み込みの要求(`VirtualGeometryStreamingController.Request`): 待ちの列が満杯のとき、要求のたびに列の 1,024 件を全部見て一番優先度の低い待ちを探していたのを、同じ frame の中では控えて使い回す(控えた page が待ちのままで優先度も変わらず、列に新しく入った page も無いときだけ。同じ frame の中では待ちの優先度は上がるだけなので、答えは同じ)。`VG.Request.Controller` 約 2→0.2 ms。
- つなぎ目の公開の反映(`VirtualGeometryConnectedPool.Apply`): 変わった区画ごとの 4,225 頂点の法線・UV の詰め直しを、送る前の詰め直しと同じく並行にした(上空で 5.1→2.5 ms)。
- 森の近くの木のまとめ描き(`EarthGroundScatter.ForestBatch.cs`、設計は `DevelopmentDocs/refactoring-designs/20261122-0230-earth-ground-fixed-tiles.md` の B 案): 木ごとの GameObject と BRG の登録をやめ、区画ごとの木の一覧を GPU に置いてインスタンス描画する。森の近く 66→61 ms、止まった地上 52→48 ms(近くの木の GPU 約 12→3.5 ms)。見た目は 1 本ずつの描き方と同じ(風の時刻をそろえて最大 1/255)。下草づくりは候補ごとの判定を並行にした(3.4→1.9 ms)。
- 差分の反映の内訳の印: `Omni.BRG.Patch.*`(Retain・References・Batches・Apply・Commit・Upload・Refresh・Prune)と `Omni.BRG.Build.*`(Direct・Materials・Pose)。全体の確かめ直し(Retain)と一覧の写し(References)は 0.2 ms 以下で、重くなかった。
- 止まった地上で VG が選び直す理由(2026-11-22 に診断の数を足して確かめた): 降りる間は区画を作る速さが追いつかず(待ちの列が上限 1,024 で満杯、あふれた要求は累計 27 万回)、止まった時点で 2,000 区画以上の仕事が残る。止まった後はそれを片付ける間ずっと選択をやり直し、仕上がりに 20 秒近くかかっていた。速さを決めていたのは 2 か所: (1) 作る同時の数 6(1 フレームに 6 区画。作るのは 1 フレームで終わる)、(2) 置き場を空ける数(退避中を 1 フレームに置ける数〈約 21〉までにしていて、GPU が使い終わるまで約 3 フレームかかるので 1 フレーム約 7 区画)。直し: 退避中を「置ける数 × 4 フレーム」まで先に進める(`VirtualGeometryStreamingController.EvictionPipelineFrames`)。Game のカメラが止まっている間(前のフレームと同じ見え方)だけ、作る同時の数を 2 倍(CPU のスレッド数 − 4 まで)にする(`VirtualGeometryGeometryPool.SetStillCamera`)。動いている間も増やすと、1 フレームに仕上がる区画が増えて主スレッドの後始末(送る・公開・選択)が重くなった(降りる区間 55→73 ms、森の近く 70→93 ms)ので、止まっている間だけにした。結果: 止まって 100 フレームで仕上がり、その後は約 62 ms(前は 300 フレームたっても 70 ms 台)。仕上がった後も 4 割ほどのフレームで選び直すのは、止まった視点で要る区画が置き場(3,072 区画、420 MB)に収まらず、入れ替えが続くため(4,096 区画にすると退避 0・使い回し 100% になった。GPU のメモリが 140 MB 増えるので、変えていない)。仕上がって全部を使い回しても 1 フレーム約 59 ms で、主スレッドの計算は約 5.5 ms、GPU を待つ時間が約 38 ms。止まった地上は GPU が律速(2560×1440 で GPU が 1 フレーム約 55 ms)。理由の細目は `VirtualGeometryGeometryRenderer.ReuseBlockers`(`NotStable/SameView/...` など)、`NotStableRefinedAdded/Removed`、読み込みの各段の数(`VirtualGeometryStreamingStatistics.Cached`・`Retiring` など)、`FlightCpuBreakdown` の止まった地上の 100 フレームごとの様子で見る。`FlightCpuBreakdown` の C は、止まって 300 フレーム待った後の 300 フレーム(仕上がった後)を記録する(2026-11-22 から。前は止まってすぐの 300 フレーム)。
- 止まった地上の GPU(2026-11-22、2560×1440、仕上がった後): 主スレッドは約 5.5 ms で、GPU を待つ時間が約 38 ms。`FlightCpuBreakdown` の C の後で、描画の部品を順に止めて 1 フレームの減り方を見る(遠くの木 → 近くの木 → 岩 → 雲 → 空 → 地表)と、遠くの木 約 8 ms、近くの木 約 12 ms、岩 約 3 ms、雲 約 1〜3 ms、空 約 16 ms、地表 約 19 ms。空を止めると地表・木のシェーダーも大気の値が無いので黒を返して早く終わる(根拠の無い照明を出さない約束)ため、空の 16 ms の大半は地表・木の照明の計算。段ごとの GPU の時間(`Recorder`)は、空の合成 3.5 ms、雲 1 ms、地表の描画(`VG Draw`)16 ms。山の影(`EarthRegionSunShadow`、画素ごとに太陽へ 28 歩たどって標高を読む)を一時的に止めると 1 フレーム約 10 ms 減った(地表 約 3.6 ms、遠くの木の絵 約 4.6 ms)。
  - 遠くの木の絵(`EarthTreeImpostorPass.hlsl`): 山の影を木 1 本ごとに頂点関数で木の中心で 1 回だけ求める(画素ごとにしていた。木の絵は 20 m 以下で、山の影の最初の 1 歩 60 m・ぼかし 15 m より小さい)。flight:60 の画像は直す前と最大 3/255 の差(遠くの木が写っていることを確かめた)。止まった地上 59.5→55.5 ms、遠くの木 約 7.7→2.9 ms。
  - 試してやめたこと: 地表で nl = 0 の面だけ山の影を省く(結果は同じ)と、分かれ道が増えて地表の描画が 16→19.5 ms に重くなった。
  - 試してやめたこと: 山の影と霞の 1 歩ごとの「地域の範囲の中か」を、重み(cos・smoothstep)ではなく 4 つの端との比較にする(結果は同じ)。測るたびの揺れ(約 ±2 ms)を超える効果が無かった。1 歩の重さは緯度経度の計算(asin・atan2)と標高の読み取りが中心。
  - 試してやめたこと: 地表の置き場を 3,072→4,096 区画(`EarthDefinition.PoolCapacity`、GPU のメモリ 420→560 MB)。止まった後は 200 フレームで入れ替え 0・使い回し 100% になったが、GPU が律速なので止まった地上の 1 フレームは 55.5→55.4 ms で変わらず、動いている区間は少し重く出た(上空 +3 ms、森の近く +5 ms。揺れの範囲かもしれない)ので 3,072 に戻した。GPU の重さが減った後なら効く見込みがある。
  - 地表・岩の山の影を、前もって地図にした(`EarthRegionSunShadowFast`、`EarthSkyRenderer.UpdateRegionShadow`、LUT の Pass 4)。Game のカメラの地面の真下を中心に約 60 km 四方を 1024×1024 点(R16G16、4 MB)で持ち、点ごとに格子の地面の高さと 100 m 上での山の影を、画素ごとの計算と同じ関数で求める。画素では、格子の地面からの高さで 2 つの値を補間して 1 回読む。太陽の向きが 0.02 度より変わったとき・カメラが地図の幅の 1/8 より動いたとき・地域の標高が替わったときだけ作り直し、目の高さ 30 km より上では作り直さない。地図の範囲の外・太陽の向きが違うときは、今までどおりたどる。地域全体(7,201×3,601 点)の地図は 50〜100 MB になるので、カメラの周りだけにした。flight:45・flight:60 の画像は、地図なしと比べて差が 8/255 を超える画素が 0.04%・0.14%(最大 47。日の当たった岩の斜面の細かい点で、影の境目のずれは見えない)。止まった地上 55.5→52.4 ms(地表の描画 16.3→13.4 ms)、森の近く 71→66 ms。木の影(EarthTreeShadow)は、生成された BRG 版が中身を写していて作り直しが要るので、まだ今までの計算。
  - 残り(作り替えか判断が要る): 地表の山の影を前もって緯度経度の画像に計算して 1 回読むだけにする(影の境目が格子の細かさに寄る)。近くの木は葉の板の重なりと、画素ごとの奥行きの書き換え(Radial の約束)で early-Z が効かないのが重さの中心。
- 試してやめたこと: 釣り合わせた cut を、入力(選ばれた group の並び・常駐の版)が同じフレームで使い回す。常駐の版が毎フレームのように変わり、使い回せたのは上空で 3 割、降りる区間はほぼ 0 で、時間が減らなかった。
- 測る側の直し: `FlightCpuBreakdown` の一時 Scene のカメラの `AudioListener` も止める(聞き手が 2 つになり、毎フレームの警告の書き出しが 1 フレーム約 8 ms を足していた。利用者の Play には無い)。同じ Editor で別の試験が流れると測定が壊れるので、測定の間は他の作業が Editor を使わないようにする。
結果(同じ飛行、2560×1440、Editor): 1 フレーム 降りる区間 85→約 54 ms、森の近く 約 115→約 61 ms、上空 約 75→約 59 ms、止まった地上 約 86→約 48 ms(仕上がった後。森の近くの木のまとめ描きを含む。止まってすぐの 100 フレームは追いつく間で約 90 ms)。止まった地上の残りは GPU が律速。残りは配置・選択・公開・GPU への送り・木の作成に 4 ms 以下ずつ散らばり、止まっている地面と木をカメラが動くたびに計算し直す作りそのものが原因。60 fps には、近くの地面を固定の区画にすることと、木を一覧でまとめて描くことが要る(案は `DevelopmentDocs/refactoring-designs/20261122-0230-earth-ground-fixed-tiles.md`、利用者の承認待ち)。
