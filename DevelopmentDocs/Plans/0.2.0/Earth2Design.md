# Earth2.unity の設計(2026-11-22。段階 1〜7 を実装。Player で 2560×1440・60 fps を確かめた。地表は独立した描画で作ると決定): 2010 年のデモと同じ「宇宙から地上まで切れ目なく」を、今の Earth とは別の作りで実現する

## Context(なぜ作るか)
- 利用者が内蔵ブラウザーで開いているのは「Infinity: The Quest of Earth - Tech Demo Video 2010」。2010 年の PC で、宇宙から惑星の地上までを切れ目なく飛んでいる。
- 今の Earth.unity は、この会話で多くを直しても 1 フレーム約 48〜61 ms(2560×1440、Editor)。原因は作りそのもの:
  - 地表(VG)が毎フレーム CPU で区画を選び直し・つなぎ直し・置き直す(約 25 ms)。
  - 区画の形を CPU で作って読み込むので、降りる速さに追いつかない(待ちが 1,000 件以上たまる)。
  - 地表の画素の計算が重い(GPU で約 13 ms)。
- 利用者の指定:
  - 今の Earth とは別物の **Earth2** として作る。大陸は実際の地球。木は不要。
  - 都市は、遠くから見て都市っぽければよい。近くは普通の自然の地形でよい。
  - 速さを最大にする作り方でよい。繰り返しは気づかない程度ならよい。
  - 画面の質は 2010 年のデモと同等以上。
  - カメラは「決まった飛行 + 自由飛行」(利用者が選んだ)。
- この設計で扱わないこと(前提): 宇宙船・輪のある惑星・小惑星など、地球以外の物。今の Earth.unity は変えない(下の「共有」の小さな変更だけ)。

## 2010 年のデモの作り方(調べた事実と、広く知られている当時の方式)
- 惑星は「立方体の 6 面を球にふくらませ、面ごとに 4 分割を繰り返す」区画。区画はどれも同じ格子(形の使い回し)。
- 毎フレームの CPU の仕事は「どの区画を描くか選ぶ」だけ。重い計算は GPU。
- 見た目の細かさは、形ではなく「法線(光の当たり方の向き)の細かい模様」で出す。形は粗くてよい。
- カメラからの相対位置で描く(巨大な座標の精度の問題を避ける)。奥行きは対数(Omni の Radial と同じ考え方)。
- 大気の散乱・雲の層・海の反射で画面の質を出す。

## Earth2 の作り方(おすすめの 1 案)
考え方: **「作って取っておく物」を無くす**。地表の高さを、常に GPU に置いてある小さな画像だけから毎フレーム計算する。読み込み待ち・置き場の入れ替え・つなぎ目の組み直しが、仕組みごと無くなる。

### 1. 区画の選び方(CPU、毎フレーム・カメラごと)
- 立方体 6 面の 4 分木。区画は全部同じ格子(64×64 マス = 65×65 頂点)を 1 つだけ GPU に置く。
- 分けるかどうかは「カメラからの距離 ÷ 区画の大きさ」だけで決める。段は 0〜約 19(地上で頂点の間隔が約 0.3 m)。選ばれる区画は 1 フレーム約 150〜400 個の見込み。
- 省くもの: 視野の外(Omni の錐台 `OmniRadialCull.BuildPlanes`)と、地平線の向こう(球の式で判定)。
- つなぎ目: 細かさが変わる境目で、頂点を粗い側の位置へなめらかに寄せる(CDLOD 方式。頂点シェーダーで距離から計算)。隣との段の差は 1 までになるので、すき間が出ず、切り替わりも見えない。つなぎ目のための CPU の計算は無い。
- 計算は「値だけの入力 → 値だけの出力」の静的関数にする(今は普通の C#。Burst のジョブへ包める形。`DevelopmentDocs/Plans/0.2.0/BurstReadyCores.md` の決まり)。
- 見込み: CPU は選ぶ・送るで 1 ms 未満(今は約 25 ms)。**これは見込みで、測って確かめる。**

### 2. 描き方(GPU)
- 選んだ区画の一覧(区画ごとに、面・位置・大きさ・段)を 1 つの GPU の一覧へ毎フレーム送り、**インスタンス描画 1 回**で全部描く(`DrawMeshInstancedProcedural`。2026-11-22 に作った森のまとめ描き `EarthGroundScatter.ForestBatch.cs` と同じ道具立て)。
- Omni の約束に沿った参加のしかた:
  - `ExternalDrawPaths.Register`(Omni が用意している「自前の GPU 描画」の正式な入口。Scene View も要求する)。
  - カメラごとの値は `OmniRadialCull.TryGetSnapshot`。Radial の値は `DrawTransform.TryCreate(snapshot.WarpCenter, 目の位置の姿勢)` → `RadialGlobalRenderSystem.WriteRadialTransformParameters` / `WriteGpuFrameParameters`(VG と同じ)。
  - 座標の正本は Logical のまま。区画の位置は CPU で「目からの差」を倍精度で求めてから float にする(描画の境でだけ float)。区画の中の点は、区画の中心からの小さな差で球面の位置を作る式(桁落ちしない形)で計算する。
  - 奥行きは今の Omni のシェーダーと同じ関数(`OmniRadialInvariantLogicalClip`・`OmniRadialResolveFragmentDepth`)。
- 描く段: 既定は色の段(`AfterRenderingOpaques`)だけで、その後に奥行きの画像を写す(2026-11-22 の測定で、奥行きと法線の段でも描くと頂点の計算が 2 回になり、地上の 1 フレームが 約 13 ms 遅かった)。`Earth2Surface.DepthPrepass` を有効にすると、奥行きと法線の段(`AfterRenderingPrePasses`)でも描き、画面の陰(SSAO)が地表に掛かる。
- Picking(クリックでの選択)は対象外(`Unavailable` として扱う)。影は落とさない(今の Earth と同じ)。

### 3. 高さ(形)の決め方
高さ = **実際の地球の標高(GEBCO)** + **生成した細部**。
- 実際の標高: 既にある `earth-gebco08-2880x1440-meters.bytes`(約 14 km 間隔)を GPU の画像にして、なめらかに補間して読む。大陸・山脈・海の形はこれで決まる。
- 細部: どの向きにも継ぎ目なく繰り返せる 3D のノイズ画像(128³。値と傾きを入れる)を、波長を変えて 12〜14 回重ねる(約 30 km 〜 約 1 m)。山の所は大きく、平野は小さく(GEBCO の起伏の大きさで強さを決める)。尾根らしい形にする重ね方(傾きが大きい所は細かい波を弱める)。
  - 精度: 今の Earth のシェーダーが使っている方法(`_EarthDetailNoise` を「カメラ位置の端数 + カメラからの差」で読む)をそのまま使う。波長ごとのカメラ位置の端数は CPU が倍精度で求めて渡す。
  - 繰り返し: 波長ごとに向きを回して重ねるので、同じ模様の並びには見えない。
- 頂点: その区画の頂点の間隔より粗い波だけを使って高さを決める。
- 画素: 残りの細かい波の「傾き」から法線を作る(2010 年のデモの「粗い形 + 細かい法線」と同じ見せ方。ただし区画ごとの画像を作って取っておく必要が無い)。
- CPU 側にも同じ式の写し(`Earth2HeightModel`)を持つ。カメラが地面にもぐらないための高さの問い合わせに使う。GPU と CPU の答えが合うことを試験で確かめる。

### 4. 色と光
- 遠く: 既にある地球の画像(`EarthDay8k`・夜は `EarthNight8k` の街の光・`EarthLandMask8k`)。都市は、この画像の灰色と夜の光で「遠くから見て都市」に見える。
- 近く(約 20 km より近く): 傾き・高さ・緯度・地球の画像の色合いから、岩・草・砂・雪を決めて、細かい模様(同じ 3D のノイズ)で質感を足す。地球の画像の色は色合いとして残すので、遠くと近くがつながる。都市の所も近くは自然の地面。
- 海: 高さが海面より下の所は海面にそろえ、水として描く(空の映り込み・太陽の照り返し・波の法線の模様・深さの色)。
- 光: 今の Earth と同じ物理の値(大気の透過率・空の光の表、雲の影)。山の影をたどる重い計算(今の Earth で約 10 ms)は使わない。
- 大気・雲・空気遠近: 既にある `EarthSkyRenderer` を Earth2 の天体に付けて使い回す(地域の標高が無いので、霞の重い積分は自動で止まる)。

### 5. カメラ
- 決まった飛行: `Earth2FlightPath`(宇宙 → 上空 → 山 → 地上。Earth2 の地形に合わせた道筋)と `Earth2Flight`(再生)。姿勢の付け方は今の `EarthOrbitCamera` を使い回す。
- 自由飛行: `Earth2FreeFlight`(キーとマウス。速さは地面からの高さに比例。地面より下へ行かない)。入力は Input System。
- 共有のための小さな変更: `EarthOrbitCamera` は今 `EarthSurfaceSetup` を名指しで探して地面の高さを聞いている。高さを答える小さな約束(interface `IEarthGroundSource`)を足し、`EarthSurfaceSetup` と Earth2 の両方が答える形にする(今の Earth の動きは変えない)。

### 6. 置き場所(新しく作る物)
- `Assets/Omni/Demos/Earth2/Earth2.unity`(場面)
- `Assets/Omni/Demos/Earth2/Runtime/`: `Earth2Surface.cs`(天体に付ける部品。登録と段の受け渡し・標高のデータ)、`Earth2TerrainFrame.cs`(選択・一覧づくり・描画の中身 `Earth2TerrainDraw`)、`Earth2TerrainPass.cs`(薄い描く段)、`Earth2Quadtree.cs`(区画の選び方。値だけの計算)、`Earth2HeightModel.cs`(高さの CPU の写し)、`Earth2Flight.cs`・`Earth2FlightPath.cs`・`Earth2FreeFlight.cs`、asmdef
- `Assets/Omni/Demos/Earth2/Shaders/`: `Earth2Terrain.shader`、`Earth2Height.hlsl`(高さの式)、`Earth2Surface.hlsl`(色と光)
- `Assets/Omni/Demos/Earth2/Editor/`: `Earth2SceneBuilder.cs`(場面・材質・ノイズ画像を作る。生成物の正本)、`Earth2Capture`(撮影。今の `EarthCapture` の流れを手本に)
- `Assets/Omni/Development/Tests/EditMode/Earth2/`: 試験(`Earth2QuadtreeTests`・`Earth2HeightTests` と GPU の高さを計算する `Earth2HeightProbe.compute`)と飛行の測定(`Earth2FlightMeasurement`)
- 自動化の命令(`OmniOpenEditorAutomation.cs`): `build-earth2-scene`、`run-earth2-tests`、`capture-earth2:<出力>|<姿勢>|<太陽>|<mode=normal|tiles|gaps;size=WxH>`
- 使い回す既存の物: `EarthSkyRenderer`・`EarthAtmosphere.hlsl`・`EarthClouds.hlsl`・地球の画像と GEBCO(`Assets/Omni/Demos/Shared/Earth`)、`RadialInject.hlsl`、`OmniRadialCull`(VG のアセンブリに `InternalsVisibleTo` を 1 行足す)、`RadialCamera`、`EarthOrbitCamera`

### 7. VG の枠組みとの関係(速さへの影響。2026-11-22 にコードと実測から整理)
入れ方で変わる。GPU の仕事(頂点・画素の計算)はどの入れ方でも同じ。違いは CPU の「描く命令を出す」部分だけ。
- **入れ方 A: 独立した描画(この計画の基本の形)**。地球の側の描画の段 2 つから、インスタンス描画を 1 回ずつ。VG には触らない。
- **入れ方 B: VG の描画の機能(`VirtualGeometryRenderFeature`)に「1 回で描く面」の入口を足す**。VG の段(奥行きを先に書く段・色の段・影の段)から、Earth2 の描画を段ごとに 1 回呼ぶ。区画ごとの処理は通らないので、速さは A と同じ(差は呼び出し 1 回分)。良い所: 段の順番・奥行きの写し・Scene View などの決まりごとを VG と共有でき、VG の物(建物など)を地表で隠す判定にもつなげやすい。気になる所: VG の描画の機能に手を入れるので、VG の試験(約 1,000 件)で確かめる範囲が増える。
- **入れ方 C: 区画 1 つを VG の「描く物」(`IVirtualGeometryDrawable`)1 つとして入れる**。これは遅くなる。VG の描画は「描く物」ごとに、置き方の計算・値の書き込み・GPU での選別・描く命令を出す。実測で、止まって全部を使い回しているときでも、この部分に約 5 ms かかっている(約 1,240 個。1 個あたり約 4 µs)。Earth2 の区画は 150〜400 個なので、CPU が約 1〜2 ms 増える見込み(見込みで、測っていない)。そのうえ、VG の「ページとまとまり」の形に合わせる必要があり、作りが不自然になる。**C は採らない。**
- おすすめ: まず A で作って速さと見た目を確かめ、VG の物と同じ場面で使う段になったら B へ移す(描画の中身は同じなので、移すのは入口の付け替えだけ)。利用者が最初から B を選ぶなら、作る順の 1 に「VG の描画の機能に入口を足す」を入れる。
- **決定(2026-11-22、利用者): まず A(独立した描画)で作る。VG の枠組み(B)へ入れるかは、A で速さと見た目を確かめた後に考える。** A は B へ移しやすい形にしておく(区画の選択・一覧づくり・描画の中身を、描く段から呼ぶだけの関数に分け、描く段の部品は薄くする)。

#### B(VG の枠組みに入れる)の良い所と気になる所(コードを読んで確かめた事実)
前例: VG の描画の機能には、もう「惑星の地形をまとめて 1 つの物として描く」専用の入口がある(`IVirtualGeometryIndexedTerrain`、`VirtualGeometryRenderFeature.Terrain.cs`、使っているのは `PlanetLayerSource.Indexed.cs`)。B はこれと同じ作法で、Earth2 用の入口をもう 1 つ足す形になる。
- 良い所
  1. 描く段の順番と奥行きの受け渡しが解決済み。奥行きを先に書く段(法線の有無で描き方を選ぶ)・色の段・**VG の後で奥行きの画像を写し直す段**(`CopyDepthPass`)がある。後の処理(画面の陰・空の合成など)が地表の奥行きを正しく読める。A では、これを Earth2 の側で確かめて用意する(今日の森のまとめ描きでは、画像の一致は確かめたが、奥行きの画像の写しの順番までは確かめていない)。
  2. VG の物(建物・岩など)を「地表の陰なら描かない」判定と、同じ奥行きを共有できる。
  3. カメラごとに描けるかの判断(描けない理由の記録)、影の段、動きの段、診断と測定の道具(`VirtualGeometryMeasurement`・`VirtualGeometryDiagnostics`)の枠がある。
  4. 将来、Earth2 の上に VG の物を置くとき、描く順番と奥行きが最初からそろう。
- 気になる所
  1. VG の描画の機能(`DrawPass`。複数のファイルに分かれた大きな部品)に手を入れる。VG を使う全部の場面(月・太陽系・今の Earth など)に影響しうるので、VG の試験 約 1,000 件と各場面で確かめる範囲が広がる。
  2. VG の「描く物」の約束(`IVirtualGeometryDrawable`。ページ・置き方・材質の解決)に形を合わせる必要がある。Earth2 はページを持たないので、既存の地形の入口はそのままは使えず、専用の入口の設計が要る。
  3. VG の内部の型に頼るので、結びつきが強くなる。VG を変えると Earth2 が壊れやすくなる(逆も)。VG は試験段階(Experimental)で、他のチャットも変更している。
  4. 最初に結果が見えるまでが遅くなる(入口の設計と VG 側の確認が先に要る)。
- 速さは A と同じ(B は段ごとに 1 回呼ぶだけ。GPU の仕事は同じ)。

## 作る順(段階ごとに確かめてから次へ)
1. **骨組み**: 場面(天体・太陽・カメラ・空)を作る命令。高さ 0 の球を、区画の選択 + インスタンス描画 + Radial で描く。宇宙からの画像を今の Earth と見比べる。区画の境にすき間が無いことを確かめる。
2. **精度**: 地上の高さ 2 m で頂点が震えない・ずれないこと(倍精度の答えとの差の試験)。Game View と Scene View の両方。
3. **高さ**: GEBCO + 細部。CPU の写しと GPU の答えが合う試験。カメラが地面に沿うこと。
4. **色と光・海**: 遠くの地球の画像 → 近くの岩・草・雪へのつながり、海、夜の街の光。動画の同じくらいの高さの画面と見比べる。
5. **カメラ**: 決まった飛行と自由飛行。
6. **測定と調整**: 飛行の測定で 1 フレームの内訳を見て、細かさ(段の数・重ねる波の数)を目標に合わせる。Player のビルドでも測る。
7. **文書**: 設計書(`DevelopmentDocs/Plans/0.2.0/Earth2Design.md`)と検証の手順(`DevelopmentDocs/Verification.md`)。

## 実装の状態(段階ごとの結果)
### 段階ごとの合格の記録(2026-11-22 最終確認)
設計書の「作る順」と「検証」の条件ごとの証拠(`TestResults/` は Git に入れない作業の結果)。

| 段階 | 条件 | 結果 | 証拠 |
| --- | --- | --- | --- |
| 1 骨組み | 場面を作る命令、高さ 0 の球を区画の選択 + インスタンス描画 + Radial で描く、すき間が無い、宇宙の画像を今の Earth と見比べる | 合格 | `build-earth2-scene`。`Earth2QuadtreeTests`(覆う・段の差 1 まで・境目の寄せ方、倍率 2 と 3)。すき間 0 画素(`TestResults/Earth2/s6-gaps/report.txt`、6 つの高さ)。見比べ `TestResults/Earth2/s1-earth-compare-play/space.png` と `s1-earth2-compare/space.png` |
| 2 精度 | 地上 2 m で震えない・ずれない(倍精度との差の試験)、Game View と Scene View | 合格 | `Earth2QuadtreeTests.FloatVertexPositionsMatchDoublePrecision`(近く 約 0.008 mm)。6 つの高さの Game View と Scene View `TestResults/Earth2/final-views/`(全部 `sceneview=saved`、失敗なし) |
| 3 高さ | GEBCO + 細部、CPU の写しと GPU の答えが合う、カメラが地面に沿う | 合格 | `Earth2HeightTests`(GPU と CPU の差 0.5 m 以内、区画の高さの範囲、実在の地形)。撮影の `groundM` と基準の高さが一致(`final-views/report.txt`) |
| 4 色と光・海 | 遠くの画像から近くの岩・草・雪へ、海、夜の街の光 | 合格(見た目の調整は続く) | `Earth2TerrainShaderTests`(シェーダーがエラー無しでコンパイルでき、3 つの段がある・材質が地球の画像を持つ)。`final-views/` の 6 枚(宇宙〜地上)。海と夜の光は `TestResults/Earth2/s1-normal/orbit.png` |
| 5 カメラ | 決まった飛行と自由飛行 | 合格 | `Earth2Flight`・`Earth2FlightPath`・`Earth2FreeFlight`。飛行の測定で道筋を最後まで飛んだ(`Earth2FlightMeasurement`、Player の `Earth2FlightRecorder`) |
| 6 測定と調整 | 区間ごとの 1 フレーム、2560×1440 で宇宙から地上まで 60 fps、Editor と Player | 合格 | Player `TestResults/Earth2Flight/player-20261122-150502.txt`(全区間で平均・95% の値とも 16.6 ms 以下)。Editor `TestResults/Earth2Flight/20261122-*.txt` |
| 7 文書 | 設計書と検証の手順 | 合格 | この節と `DevelopmentDocs/Verification.md` の「Earth2 の検証」 |
| 検証 | `run-earth2-tests`、`run-earth-tests`、ログのエラーと警告 | 合格 | `run-earth2-tests` 21 件合格・1 件飛ばし(飛行の測定。印のファイルがある時だけ。`TestResults/Earth2/final-earth2-tests.xml`)。`run-earth-tests` 88 件全部合格(`TestResults/Earth2/final-earth-tests.xml`。今の Earth を壊していない)。ログに Earth2 によるエラー・警告なし |

### 段階 1 骨組み(2026-11-22 済み)
- 場面: `build-earth2-scene` が `Assets/Omni/Demos/Earth2/Earth2.unity` と材質を作る。天体は原点・回転なし。地表は `Earth2Surface`、大気と雲は今の `EarthSkyRenderer`、カメラは今の `EarthOrbitCamera`。
- 中身の分け方(入れ方 A。B へ移しやすい形): 選択 `Earth2Quadtree.Select`(値だけの静的関数)・一覧づくり `Earth2Quadtree.WriteInstance`・用意 `Earth2TerrainDraw.TryPrepare`・描画 `Earth2TerrainDraw.Draw`。描く段 `Earth2TerrainPass` はこれらを呼ぶだけ。奥行きの段で作った一覧を、同じカメラの色の段で使い回す。
- 物体空間は「目が原点・天体の局所の軸」(Radial の値は目の位置に天体の基底で置いた姿勢 1 つ)。区画の中心の目からの差は倍精度で引いてから float にし、区画の中の点は中心からの小さな差で球面の位置を作る(`Earth2Height.hlsl`)。float の誤差は試験で地上の近く 約 0.008 mm、遠く 距離の 約 1.2e-7 倍。
- 寄せ方: 奇数の頂点を、隣の 2 頂点を結ぶ直線の中点へ寄せる(両方奇数なら三角形の対角線の中点)。片側の頂点へつぶす方式は、立方体の面の境で向きが逆になり、寄せの途中にすき間が出るので採らない。分ける倍率 k に対し、寄せ始め (k + 1.5 + 0.05k) × 区画の目安の大きさ、寄せ終わり 1.9k ×(段 0 は寄せない)。境目で「細かい側は寄せ終わり・粗い側はまだ寄せない」ことと、隣の段の差が 1 までのことを、8 つの目の位置で全部の境目について試験で確かめた。
- 縁の「すそ」: 隣の区画は境目の頂点をそれぞれ自分の中心から float で求めるので丸めの分ずれ、段の境目では細かい側の頂点が粗い側の辺の途中に乗る。これで 2560×1440 の 1 画面に 1〜7 画素の穴が開いた(宇宙・高度 400 km では 0)。縁に 1 マスの半分の深さのすそを付け、宇宙・400 km・40 km・5 km・300 m・2 m の 6 つで穴が 0 画素になった(`capture-earth2:...|||mode=gaps`)。
- URP は AfterRenderingPrePasses の前に奥行きの画像を写し終えるので、奥行きの段で地表を描いた後に写し直す(`CopyDepthPass`。VG と同じ)。
- 実測(Editor、1280×720 の撮影、分ける倍率 3、段の上限 20): 区画の数 宇宙 42・400 km 234・40 km 456・5 km 663・300 m 945・2 m 1,243。選んで送る時間 0.05〜2.2 ms。地上 2 m で区画が 1,243(1 区画 8,192 三角形)は見込み(150〜400)より多く、段階 6 で分ける倍率を 2 にした(地上 約 840)。1 フレームの時間は段階 6。
- 今の Earth との見比べ(宇宙 20,000 km、緯度 20・経度 0、真下): 今の Earth は Play で撮る(編集中の画面ではプレイヤーループが回らず、VG の地表が描き始まらなかった。Earth のセッションが確かめた)。`TestResults/Earth2/s1-earth-compare-play/space.png` と `s1-earth2-compare/space.png` で、大陸・雲・大気の縁・明るさがほぼ同じに見えることを確かめた。

### 段階 2 精度(2026-11-22 済み)
- float で作る頂点の位置の誤差(シェーダーと同じ式を C# の float で計算して倍精度と比べる。`Earth2QuadtreeTests.FloatVertexPositionsMatchDoublePrecision`): 地上 2 m の目の近く 約 0.008 mm、遠く 距離の 約 1.2e-7 倍。ノイズの座標は目の位置の端数(倍精度で CPU が求める)+ 目からの差なので、地上でも桁落ちしない。
- Scene View: `capture-earth2` で名前が `scene-` で始まる姿勢は、Scene View を RadialCamera に合わせて撮る(`OmniSceneViewVerification`)。宇宙 20,000 km・400 km・40 km・5 km・300 m・2 m の 6 つの高さで、Game View と Scene View の両方で地表が穴なく描けることを確かめた(最終確認 `TestResults/Earth2/final-views/`、全部 `sceneview=saved`・失敗なし)(Scene View の画は向きが少し傾く。合わせる道具の向きの合わせ方による)。
- 地上 2 m の画面で、細かい凹凸がくずれずに出ることを目で確かめた(止めた画面。動かしたときの震えは数の試験だけ)。

### 段階 3 高さ(2026-11-22 済み)
- 式: 高さ = GEBCO(4 点を自分で読んでつなぐ)+ 勾配ノイズ 15 回(波長 20 km〜約 1.2 m、波ごとに回転、山の強さで振れ幅、山では尾根の形「0.6 − 1.2|n|」を混ぜる、傾きが大きい所で細かい波を弱める)。CPU の写し `Earth2HeightModel` とシェーダー `Earth2Height.hlsl` は同じ式。ノイズは画像を使わず整数の hash から作る。
- 事実: 使っている標高のデータ(`earth-gebco08-2880x1440-meters.bytes`)は海の深さを持たず、海は 0 m(最小 0、最大 約 6,238 m)。標高 30 m 未満は細部を足さないので、高さ 0.5 m 以下を海とみなす。
- 事実: GPU の `atan2`・`asin` は近似(誤差 約 1e-4 ラジアン)で、標高の格子が 0.05 画素ずれ、急な所で CPU と 約 20 m 違った。精度の高い自前の `Earth2Atan2`(範囲を狭めて級数。誤差 約 1e-7)にして 0.22 m。残りは float の限界(経度の列の番号の刻み)。GPU と CPU の差は 0.5 m 以内(`Earth2HeightTests.GpuHeightMatchesCpu`。カメラは地面から 1.7 m 以上なので、もぐらない)。
- 区画の選び方: 分けるか・寄せ方は「基準の球」(海面 + 目の真下の地面の高さ)で決め、視野と地平線で省く判定だけ区画の高さの範囲(中心の高さ ± 振れ幅の上限)を含める。境目の決まり(段階 1)はそのまま成り立つ。高さの範囲は区画の番号ごとに覚える(地面は動かないので。上限 65,536 個)。覚える前は地上で選ぶ時間 7.1 ms、覚えた後 1.7 ms。
- 寄せ方と高さ: 寄せるほど細かい波を省き(頂点の間隔 × (1 + 寄せた割合))、寄せ終わると粗い段の高さになる。奇数の頂点の行き先は、隣の 2 頂点を粗い段の高さにした点の中点。高さのある地形でも 6 つの高さですき間 0 画素。
- カメラの地面: `EarthOrbitCamera` は、今の Earth の地表(`EarthSurfaceSetup`)が見つかっていないときだけ `EarthGroundSources.Active`(Earth2 の地表が有効な間だけ自分を置く)に聞く。今の Earth の場面では空なので動きは変わらない。

### 段階 4 色と光・海(2026-11-22 済み。見た目の調整は続く)
- 画素の向き: 標高の傾き(画像の 1/4 画素の差)+ 細部のノイズの傾き(1 画素より細かい波は省く)。形は粗く、細かさは向きで出す。
- 近く(8〜20 km より近く)の材質: 岩(傾き)・雪(雪線。赤道〜緯度 30 度で 6,000 m、緯度 70 度で 500 m)・砂(海岸)。草地は地球の画像の色のまま。地球の画像の色合いを岩と砂に少し残す。都市は遠くの画像と夜の光だけで、近くは自然の地面(夜の光は近くで弱める)。
- 海: 遠くは陸と海の画像、近くは高さで決める。波は 2 つの大きさのノイズを時刻で流す。光は今の Earth と同じ物理の値(透過率・空の光・雲の影・GGX の照り返し)。

### 段階 5 カメラ(2026-11-22 済み)
- 決まった飛行 `Earth2FlightPath`・`Earth2Flight`(約 60 秒): 宇宙(インドの上)→ 400 km → チベット高原の西 → カイラス山の近くの地上(目の高さ)。雲の画像で雲の薄い所(低い区間で 6〜17%)を通る(エベレストの南は 50〜70% で、5 km の画面が雲の中で灰色一色になった)。
- 自由飛行 `Earth2FreeFlight`: W/S/A/D・E/Space(上)・Q/Ctrl(下)・Shift(5 倍)。向きは `EarthOrbitCamera` の右ドラッグ。速さは地面からの高さに比例。手で動かすと決まった飛行が止まり、F で飛び直す。

### 段階 6 測定と調整(2026-11-22 済み。Player で全区間の平均と 95% の値が目標以下)
2560×1440、Editor、決まった飛行(`Earth2FlightMeasurement`)。1 フレームの平均(95% の値):

| 区間 | 最初 | 頂点の 2 つの手 | 奥行きの段なし・倍率 2 | 画素は細かい波だけ・頂点の細かさ 8(今) |
| --- | --- | --- | --- | --- |
| 宇宙(100 km より上) | 8.9 | 10.2 | 8.8 | 8.3(17.1) |
| 上空(10〜100 km) | 15.2 | 13.0 | 9.0 | 8.2(13.6) |
| 中空(1〜10 km) | 22.8 | 18.3 | 11.1 | 9.8(16.5) |
| 低空(50 m〜1 km) | 36.8 | 28.9 | 15.1 | 12.5(26.2) |
| 地上(50 m 未満) | 54.8 | 40.1 | 20.4 | 16.3(28.5) |

- 切り分け(事実): 画素の計算をほぼ無くした描き方(`debug=tiles`)と比べ、最初は地上の地表の GPU 50 ms のうち頂点 約 40 ms・画素 約 10 ms。区画の数を減らす(倍率 2)と比例して速くなった。
- 直したこと(どれも測って効果を確かめた):
  1. 寄せていない頂点では、行き先の計算(隣の 2 点の高さ)をしない(答えは同じ)。頂点で使う波を「頂点の間隔 × 4(のち 8)× 4」以上にする。地上の地表の GPU 50.1→35.7 ms。
  2. 奥行きを先に書く段で地表を描かない(既定。`Earth2Surface.DepthPrepass = false`。色の段の後で奥行きの画像を写す)。頂点の計算が 1 回になる。引き換えに、画面の陰(SSAO)は地表に掛からない。地上の 1 フレーム 40.1→26.8 ms。
  3. 分ける倍率を 3→2(1 マスが画面の 約 6〜12 画素)。地上 26.8→20.4 ms。
  4. 画素は、頂点が省いた細かい波だけを計算し、頂点で使った波の傾きはなめらかにつないで使う(`Earth2FineSlope`)。地上 20.2→16.9 ms。頂点の細かさ 4→8 で 16.3 ms(揺れの内)。
  - 効果が揺れ(約 ±2 ms)の内だったもの: 海の画素だけで波を計算・色むらの使い回し・標高の傾きを 4 点のつなぎ方から直接求める(20.4→20.2 ms)。見た目を変えないので残した。
- Editor の重いフレーム: 95% の値は 13.6〜28.5 ms だった。目標を超えたフレームでも地表の GPU の時間と選んで送る時間は普段と同じで、GC の確保が普段の 約 3.3 倍(1 フレーム 53 KB・744 回。普段 16 KB・333 回)、約 100 フレームごとに 2 つ続けて来た。Player では出ない(下)ので、Editor の定期の処理によるもの。
- **Player(2560×1440、窓、GeForce RTX 4060 Ti、D3D12、スクリプトは Mono)**: `build-earth2-windows` で作り、`-earth2Measure` で決まった飛行を測った(`Earth2FlightRecorder`)。1 フレームの平均(95% の値): 宇宙 5.2(10.5)・上空 6.5(8.1)・中空 7.7(9.0)・低空 10.4(12.9)・地上 14.1(14.9)ms。区画の数 111・271・387・599・840。**全区間で平均も 95% の値も 16.6 ms 以下(60 fps)。** CPU の時間はどの区間も GPU の時間とほぼ同じで、GPU が律速。
  - この Editor には IL2CPP が入っていないので、ビルドの間だけ Mono にする(`Earth2PlayerBuilder`)。Player 向けのコンパイルを止めていた前からの誤り(`OmniReferenceScene.cs` が Editor 専用の `Light.lightmapBakeType` を使っていた。2026-11-19 から)は、利用者の承認で Editor のときだけ読む形に直した。
- 区画を選んで送る CPU の時間は 0.2〜1.4 ms(区画の高さの範囲は区画ごとに覚える)。
- 地表以外(空・雲・URP の決まった分)は地上で 約 4〜5 ms(1 フレーム − 地表の描く段の GPU)。

### 段階 7 文書(2026-11-22 済み)
- この設計書の「実装の状態」と、`DevelopmentDocs/Verification.md` の「Earth2 の検証」(命令・合格の決め方・飛行の測定の頼み方)。

### 仕上げ: 地形の種類・天候・GC(2026-11-22)
- **色を連続させる**(利用者の指摘): 遠くから近づくと途中で色が変わって見えた。近くの材質(砂・草・岩・雪)へ「置き換える」作りをやめ、**地球の画像の色を基準にして、明るさと彩度の倍率だけを掛ける**作りにした(`Earth2NearAlbedo`)。倍率の強さは距離で連続的に 0 から 1 へ増える。水と陸の判定も、遠くも近くも同じ陸地マスクの画像にした(近くで地面の高さに切り替えると、標高のデータが持たない湖が陸に変わって色が変わった)。同じ場所を 200 km〜30 m の 8 つの高さで撮り(雲を止めて)、色が段差なく変わることを確かめた(`TestResults/Earth2/nature-color6/`)。
- **地形の種類**: 地球の画像から緑の濃さ・乾き・水気を読み取り、傾き・高さ・緯度・細部の斑と合わせて、草原・森・低木の荒れ地・砂漠・湿地・岩・雪・ツンドラの倍率を決める。8 か所(サハラ・モンゴル・シベリア・アマゾン・アルプス・アラスカ・チベット・ノルウェー)で見た目が違うことを確かめた(`TestResults/Earth2/nature-biomes2/sheet.png`)。
- **天候**: `Earth2Weather`(晴れ・薄曇り・曇り・霧・夕焼け・朝霧・雲なし)。雲の濃さ・雲の量の加算(`_EarthCloudParams.w`。0 なら今までと同じ)・霧(`_Earth2Fog`。地表の画素が距離に応じて空の色へ混ぜる。今の Earth の霧は地域の標高がある所だけで効くため)・太陽の高度角を切り替える。共有の `EarthSkyRenderer` に公開の入口を足した(`CloudDensity`・`GroundHazePerKm`・`ValleyHazePerKm`・`CloudCoverageBoost`。既定のままなら動きは変わらない)。6 つの天候それぞれ違う見た目になる(`TestResults/Earth2/weather4-sheet.png`)。
  - **夕焼け・朝霧が効かなかった原因**(2026-11-22): 太陽の高度角の鉛直を、カメラの Unity の位置から作っていたが、Earth2 のカメラは Radial の Logical の位置が正本で、Unity の位置は表示用の小さな値だった。カメラの緯度・経度から作る形に直した。高度角は撮影の報告に出る(`sunElevation=`。夕焼け 6 度・朝霧 10 度を確かめた)。
  - **曇りが一面の雲にならなかった原因**: 立体の雲(`EarthCloudVolumeDensity`)は、雲の量の加算も濃さの倍率(40 倍でも)も見た目に効かなかった(届いた値は撮影の報告 `cloudParams=` で確かめた)。殻の雲は効く。曇りは殻の雲に固定する(`Earth2Weather` の `ShellClouds`。他の天候は場面の描き方 Auto へ戻す)。殻は高さ 3 km の球面なので、3 km より上を飛ぶと通り抜ける(今の Earth の殻と同じ)。立体の雲が加算を受け付けない理由は調べていない。
- **GC のスパイク**: Editor の Play で、1 フレームの時間が普段の 4 倍になるフレームが出ていた(Player ではほぼ出ない)。確保の出どころを、プロファイラのコールスタック付きで測った(`Earth2FlightAllocationAttribution`、2,000 フレーム)。**Earth2 自身の確保は 2,000 フレームで 9 回(区画の高さの範囲の覚えの初回だけ)でほぼ無い**。最大の出どころは、今の Earth の大気 `EarthAtmosphereModel.Transmittance` が、積分の 1 歩ごとに配列を作っていたこと(1 フレーム 40 回)。配列を作らない形に直した(結果は同じ。大気の試験 6 件合格)。上位 40 件の確保の合計は 1 フレーム 約 80 回 → 約 30 回。残りは VG の `PreCull`(6 回)・文字列の生成・Editor の部品で、Earth2 の範囲の外。
- 速さ(2560×1440): Player の地上は平均 14.4 ms、重い 5% で 15.4 ms(材質を増やす前は 14.1/14.9 ms)。全区間で 16.6 ms 以下。試験は Earth2 21 件・今の Earth 88 件が合格。

## 目標と、見込み(見込みは測って確かめる)
- 目標: 2560×1440 で、宇宙から地上まで 60 fps(1 フレーム 16.6 ms 以下)。読み込み待ちが無いので、どれだけ速く降りても地形が遅れて出てこない。
- 見込みの内訳: 区画を選ぶ・送る 1 ms 未満、地表の GPU 2〜4 ms、空と雲 約 4.5 ms(今の実測)、URP の決まった分 約 3 ms(今の実測。全部の部品を止めて約 2.5〜3 ms)。
- 空と雲が目標の妨げになると測って分かったら、空の軽量化を別の段として提案する。

## 分かっている危ない所と、確かめ方
- 立方体の面の境・区画の境のすき間 → 背景色の画素を数える試験と、区画の色分けの表示で確かめる。
- 画素ごとに奥行きを書く決まり(Radial の約束)のため、重なった画素も計算される → 画素の計算を軽く保ち、測って確かめる。
- GPU と CPU の高さの食い違い(カメラがもぐる) → 同じ点での答えを比べる試験。
- 繰り返しが見える → 上空・中空・地上の画像で確かめ、波長ごとの回し方を調整する。
- 今の Earth への影響 → `EarthOrbitCamera` の小さな変更だけ。地球の試験(86 件)で確かめる。

## 検証(終わりの条件)
- 試験: `run-earth2-tests`(区画の選び方、すき間、精度、高さの CPU/GPU の一致)、`run-earth-tests`(今の Earth を壊していないこと)。
- 画像: 宇宙・高度 400 km・40 km・5 km・300 m・2 m を撮り、動画の同じ場面と見比べる(木を除く)。Game View と Scene View。
- 速さ: 決まった飛行の測定(区間ごとの 1 フレーム、CPU の印、GPU の段ごとの時間)。Editor と Player。
- 毎回、Editor のログ(`Logs/Earth/flicker-editor6.log`)のエラーと警告を確かめる。メモリ 80% 以上では重い処理を始めない。
- コミットは利用者の指示を待つ。

## 実装するチャットへの引き継ぎ(この計画は別のチャットが実装する)
この節だけ読めば始められるように、手本・道具・落とし穴をまとめる。作業場所は `G:\Unity\6.6\Omni`(ブランチ 0.1.0)。先に `AGENTS.md` と `G:\AI\Skills\AI_RULES.md` を読む。

### 手本になる既存のコード(まず読む)
- 自前の描画の段 + インスタンス描画 + Radial の値の渡し方: `Assets/Omni/Demos/Shared/Earth/Runtime/Ground/EarthGroundScatter.ForestBatch.cs`(2026-11-22 に作り、1 本ずつの描き方と画像が一致することを確かめた。`ForestBatchPass` の `RecordRenderGraph`・`Collect`・`Execute` がそのまま手本)。
- カメラの目を天体の局所の倍精度で求める・区画の Radial の値を作る: `Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/Omni/OmniPlanetPlacement.cs`(`TryBeginFrame`・`Describe`)と `OmniRadialCull.cs`。
- 自前の描画の登録: `Assets/Omni/Core/Runtime/Render/ExternalDrawPaths.cs`(`OmniPlanetPlacement` の `OnEnable` が使用例)。
- Radial のシェーダーの書き方(頂点・奥行き・照明の位置): `Assets/Omni/Demos/Shared/Earth/Shaders/EarthTerrain.shader` と `Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl`。シェーダーの Properties に `_RadialGlobal_*` の宣言が要る(無いと MaterialPropertyBlock の上書きが無視される。`Assets/Omni/Experimental/Core/Nature/Shaders/ProceduralTreeInstanced.shader` が最小の例)。
- 継ぎ目なく読める 3D のノイズと、カメラ位置の端数: `EarthSkyRenderer.cs` の `EyeFractionId`・`GridFraction`、`Shaders/Common/EarthGround.hlsl` の `_EarthDetailNoise` の読み方。
- 光の式(大気の透過率・空の光・雲の影・海): `EarthTerrain.shader` の画素の処理と `Shaders/Common/EarthAtmosphere.hlsl`・`EarthClouds.hlsl`。
- 場面を作る命令・撮影・測定の手本: `Editor/EarthSceneBuilder.cs`、`Editor/EarthCapture.cs`、`Assets/Omni/Development/Tests/EditMode/Earth/EarthFlightGcMeasurement.cs`(`FlightCpuBreakdown`。GPU の段ごとの時間は `Recorder.Get(段の名前).gpuElapsedNanoseconds` で取れる)。

### 描画の設定(確かめた事実)
- 使われる描画の資産は `Assets/Settings/PC/PC_High_Renderer.asset`: Forward+、depth priming は常に有効、SSAO が有効(奥行きと法線の段が要る)。
- 名前で探すシェーダーは、ビルドで消されないよう `[assembly:Omni.OmniRuntimeShaderLookup("シェーダー名","理由")]` を付ける。
- `OmniRadialCull` は VG のアセンブリの内部の型。`Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/Mesh/AssemblyInfo.cs` に `InternalsVisibleTo` を足して使う(地球の実行のアセンブリは追加済み)。

### 道具の使い方
- Editor は利用者が開いている 1 つを共有する(ログは `Logs/Earth/flicker-editor6.log`。`Logs/Editor.log` は古い)。Play 中は待つ。他の作業と測定を重ねない。
- コンパイル・試験・命令は `Tools/Invoke-OmniOpenEditorCommand.ps1`(例: `refresh`、`run-earth-tests`、`capture-earth:<出力>|<姿勢>|||1`)。コンパイルの成功は、最新の `Tundra build success` が最新の `error CS` より後にあることで判断する。
- 撮影の姿勢は `名前=緯度,経度,高度km,向き,俯角`、または `flight:秒`。
- 画像の比べ方: 風など時刻で動く物は時刻を固定してから比べる(固定しないと揺れの差が出る)。

### 今日分かった落とし穴
- PowerShell の `Set-Content -Encoding utf8` は BOM を付ける(付けない決まり)。ファイルの書き換えは編集の道具か Python で行う。
- `Shader.SetGlobal*` で置いた値は、コードを消しても Editor に残る。試した値は必ず元の値を置き直す。
- 画素ごとの分かれ道を足すと、かえって遅くなることがある(地表の山の影で 16 → 19.5 ms)。直しは 1 つずつ測る。
- 測るたびの揺れは約 ±2 ms。それより小さい差は効果と見なさない。
- Scene View を撮るとき、Scene View のカメラの Unity の位置をゲームのカメラに合わせても、Omni の精密な位置(Logical)は同じにならない(別の場所が写った)。Scene View の確かめ方は別に用意する。
- メモリ 80% 以上では重い処理を始めない。Editor が約 9 GB まで増えたら、利用者に断ってから再起動する。
