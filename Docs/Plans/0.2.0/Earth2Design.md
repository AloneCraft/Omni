# Earth2.unity の設計(2026-11-22。段階 1 まで実装。地表は独立した描画で作ると決定): 2010 年のデモと同じ「宇宙から地上まで切れ目なく」を、今の Earth とは別の作りで実現する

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
- 計算は「値だけの入力 → 値だけの出力」の静的関数にする(今は普通の C#。Burst のジョブへ包める形。`Docs/Plans/0.2.0/BurstReadyCores.md` の決まり)。
- 見込み: CPU は選ぶ・送るで 1 ms 未満(今は約 25 ms)。**これは見込みで、測って確かめる。**

### 2. 描き方(GPU)
- 選んだ区画の一覧(区画ごとに、面・位置・大きさ・段)を 1 つの GPU の一覧へ毎フレーム送り、**インスタンス描画 1 回**で全部描く(`DrawMeshInstancedProcedural`。2026-11-22 に作った森のまとめ描き `EarthGroundScatter.ForestBatch.cs` と同じ道具立て)。
- Omni の約束に沿った参加のしかた:
  - `ExternalDrawPaths.Register`(Omni が用意している「自前の GPU 描画」の正式な入口。Scene View も要求する)。
  - カメラごとの値は `OmniRadialCull.TryGetSnapshot`。Radial の値は `DrawTransform.TryCreate(snapshot.WarpCenter, 目の位置の姿勢)` → `RadialGlobalRenderSystem.WriteRadialTransformParameters` / `WriteGpuFrameParameters`(VG と同じ)。
  - 座標の正本は Logical のまま。区画の位置は CPU で「目からの差」を倍精度で求めてから float にする(描画の境でだけ float)。区画の中の点は、区画の中心からの小さな差で球面の位置を作る式(桁落ちしない形)で計算する。
  - 奥行きは今の Omni のシェーダーと同じ関数(`OmniRadialInvariantLogicalClip`・`OmniRadialResolveFragmentDepth`)。
- 描く段は 2 つ(描画の設定で、奥行きを先に書く段が常に有効・画面の陰 SSAO が法線を使うため): 奥行きと法線の段(`AfterRenderingPrePasses`)、色の段(`AfterRenderingOpaques`)。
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
- `Assets/Omni/Demos/Earth2/Runtime/`: `Earth2Surface.cs`(天体に付ける部品。登録・カメラごとの選択・描画の段)、`Earth2Quadtree.cs`(区画の選び方。値だけの計算)、`Earth2HeightModel.cs`(高さの CPU の写し)、`Earth2Flight.cs`・`Earth2FlightPath.cs`・`Earth2FreeFlight.cs`、asmdef
- `Assets/Omni/Demos/Earth2/Shaders/`: `Earth2Terrain.shader`、`Earth2Height.hlsl`(高さの式)、`Earth2Surface.hlsl`(色と光)
- `Assets/Omni/Demos/Earth2/Editor/`: `Earth2SceneBuilder.cs`(場面・材質・ノイズ画像を作る。生成物の正本)、`Earth2Capture`(撮影。今の `EarthCapture` の流れを手本に)
- `Assets/Omni/Development/Tests/EditMode/Earth2/`: 試験と飛行の測定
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
7. **文書**: 設計書(`Docs/Plans/0.2.0/Earth2Design.md`)と検証の手順(`Docs/Verification.md`)。

## 実装の状態(段階ごとの結果)
### 段階 1 骨組み(2026-11-22 済み)
- 場面: `build-earth2-scene` が `Assets/Omni/Demos/Earth2/Earth2.unity` と材質を作る。天体は原点・回転なし。地表は `Earth2Surface`、大気と雲は今の `EarthSkyRenderer`、カメラは今の `EarthOrbitCamera`。
- 中身の分け方(入れ方 A。B へ移しやすい形): 選択 `Earth2Quadtree.Select`(値だけの静的関数)・一覧づくり `Earth2Quadtree.WriteInstance`・用意 `Earth2TerrainDraw.TryPrepare`・描画 `Earth2TerrainDraw.Draw`。描く段 `Earth2TerrainPass` はこれらを呼ぶだけ。奥行きの段で作った一覧を、同じカメラの色の段で使い回す。
- 物体空間は「目が原点・天体の局所の軸」(Radial の値は目の位置に天体の基底で置いた姿勢 1 つ)。区画の中心の目からの差は倍精度で引いてから float にし、区画の中の点は中心からの小さな差で球面の位置を作る(`Earth2Height.hlsl`)。float の誤差は試験で地上の近く 約 0.008 mm、遠く 距離の 約 1.2e-7 倍。
- 寄せ方: 奇数の頂点を、隣の 2 頂点を結ぶ直線の中点へ寄せる(両方奇数なら三角形の対角線の中点)。片側の頂点へつぶす方式は、立方体の面の境で向きが逆になり、寄せの途中にすき間が出るので採らない。分ける倍率 k に対し、寄せ始め (k + 1.5 + 0.05k) × 区画の目安の大きさ、寄せ終わり 1.9k ×(段 0 は寄せない)。境目で「細かい側は寄せ終わり・粗い側はまだ寄せない」ことと、隣の段の差が 1 までのことを、8 つの目の位置で全部の境目について試験で確かめた。
- 縁の「すそ」: 隣の区画は境目の頂点をそれぞれ自分の中心から float で求めるので丸めの分ずれ、段の境目では細かい側の頂点が粗い側の辺の途中に乗る。これで 2560×1440 の 1 画面に 1〜7 画素の穴が開いた(宇宙・高度 400 km では 0)。縁に 1 マスの半分の深さのすそを付け、宇宙・400 km・40 km・5 km・300 m・2 m の 6 つで穴が 0 画素になった(`capture-earth2:...|||mode=gaps`)。
- URP は AfterRenderingPrePasses の前に奥行きの画像を写し終えるので、奥行きの段で地表を描いた後に写し直す(`CopyDepthPass`。VG と同じ)。
- 実測(Editor、1280×720 の撮影、分ける倍率 3、段の上限 20): 区画の数 宇宙 42・400 km 234・40 km 456・5 km 663・300 m 945・2 m 1,243。選んで送る時間 0.05〜2.2 ms。1 フレームの時間は未測定(段階 6)。地上 2 m で区画が 1,243(1 区画 8,192 三角形)は見込み(150〜400)より多い。段階 6 で、分ける倍率と GPU の時間を測って決める。
- 今の Earth との見比べ: 同じ姿勢(宇宙 20,000 km)で撮ろうとしたが、今の Earth が 180 秒で地表を描き終わらず(drawn=0)比べられなかった。Earth2 の宇宙の画像は、地球の画像・雲・大気が描けている。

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
- カメラの目を天体の局所の倍精度で求める・区画の Radial の値を作る: `Assets/Omni/Experimental/VirtualGeometry/Runtime/Omni/OmniPlanetPlacement.cs`(`TryBeginFrame`・`Describe`)と `OmniRadialCull.cs`。
- 自前の描画の登録: `Assets/Omni/Core/Runtime/Render/ExternalDrawPaths.cs`(`OmniPlanetPlacement` の `OnEnable` が使用例)。
- Radial のシェーダーの書き方(頂点・奥行き・照明の位置): `Assets/Omni/Demos/Shared/Earth/Shaders/EarthTerrain.shader` と `Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl`。シェーダーの Properties に `_RadialGlobal_*` の宣言が要る(無いと MaterialPropertyBlock の上書きが無視される。`Assets/Omni/Experimental/Nature/Shaders/ProceduralTreeInstanced.shader` が最小の例)。
- 継ぎ目なく読める 3D のノイズと、カメラ位置の端数: `EarthSkyRenderer.cs` の `EyeFractionId`・`GridFraction`、`Shaders/Common/EarthGround.hlsl` の `_EarthDetailNoise` の読み方。
- 光の式(大気の透過率・空の光・雲の影・海): `EarthTerrain.shader` の画素の処理と `Shaders/Common/EarthAtmosphere.hlsl`・`EarthClouds.hlsl`。
- 場面を作る命令・撮影・測定の手本: `Editor/EarthSceneBuilder.cs`、`Editor/EarthCapture.cs`、`Assets/Omni/Development/Tests/EditMode/Earth/EarthFlightGcMeasurement.cs`(`FlightCpuBreakdown`。GPU の段ごとの時間は `Recorder.Get(段の名前).gpuElapsedNanoseconds` で取れる)。

### 描画の設定(確かめた事実)
- 使われる描画の資産は `Assets/Settings/PC/PC_High_Renderer.asset`: Forward+、depth priming は常に有効、SSAO が有効(奥行きと法線の段が要る)。
- 名前で探すシェーダーは、ビルドで消されないよう `[assembly:Omni.OmniRuntimeShaderLookup("シェーダー名","理由")]` を付ける。
- `OmniRadialCull` は VG のアセンブリの内部の型。`Assets/Omni/Experimental/VirtualGeometry/Runtime/Mesh/AssemblyInfo.cs` に `InternalsVisibleTo` を足して使う(地球の実行のアセンブリは追加済み)。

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
