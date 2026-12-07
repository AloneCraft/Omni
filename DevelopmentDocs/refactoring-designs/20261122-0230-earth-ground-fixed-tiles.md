# 地上を 60 fps にする作り替え(案、未承認)

状態: 2「木と岩を一覧でまとめて描く」は、近くの手続きの木について B 案(地球の側で描く)を採用した(2026-11-22、利用者が「案 1 で仕上げる」と決めた)。岩・遠くの木の絵・下草は今のまま。1「近くの地面を固定の区画にする」は未承認。

## 困りごと
地球の飛行で、地上の近くは 1 フレーム 70〜110 ms(2560×1440、Editor、2026-11-22 の `FlightCpuBreakdown`)。重いのは GPU ではなく主スレッドの計算(Scripts)。
細かく削る直しは済ませた(`DevelopmentDocs/Plans/0.2.0/BurstReadyCores.md` の 2026-11-22 の節)。残りは次のように散らばっていて、1 つずつ削っても合計で数 ms から十数 ms しか減らない。

| 処理 | 降りる区間(ms) |
|---|---|
| VG の公開(つなぎ目の釣り合わせ・region・反映) | 約 12 |
| VG の選択 | 約 10 |
| VG の配置 | 約 7 |
| 木の作成(`Earth.Scatter.*`、GameObject) | 約 10 |
| `Transform.OnEnable`・BRG の登録の差分 | 約 5 |
| GPU への送り | 約 4 |

## 原因
止まっている地面と木を、カメラが動くたびに CPU で作り直している。
- VG は毎フレーム、区画を選び直し、つなぎ目を組み直し、全区画を置き直す。
- 木は 1 本ずつ GameObject を作り、BRG へ登録する。

## 直し方(2 つ)
### 1. 近くの地面を固定の区画にする
- カメラの周り(例: 半径 500 m〜数 km、霧と地平で見える距離から決める)を、決まった大きさの区画の格子にする。
- 区画は一度作ったら、カメラがその区画の境をまたぐまで変えない。またいだときは、端の 1 列を足し引きするだけ。
- 区画の細かさは、カメラからの距離の帯で決める(帯の境だけ、つなぎ目を作る)。毎フレームの選び直しをしない。
- 遠くは今の VG のまま(上空・遠景は今の方式が向いている)。地上の近くだけ固定の区画に替える。
- 区画の原点は Logical のまま持ち、描画の境で相対の float にする(座標の約束は変えない)。

### 2. 木と岩を一覧でまとめて描く
- 区画ごとに、木の位置・向き・大きさの一覧を作る(別スレッド、Burst のジョブ)。
- 描画は GPU のまとめ描き(BRG の 1 つの batch、またはインスタンス描画)。GameObject を作らない。
- 遠くの木は板(インポスター)にする。
- 当たり判定などで個別の物が要る所だけ、近くの数本を GameObject にする。

## 守ること
- Radial の有効/無効、Game View/Scene View/Player で同じ空間の約束を満たす。
- 照明は Physical Lighting Data の約束どおり(根拠の無い照明を出さない)。
- 見た目が今と変わらないこと(同じ場所の画像で比べる)。

## 確かめ方
- `FlightCpuBreakdown` で、降りる区間・森の近く・止まった地上の 1 フレームを前後で比べる。
- 60 fps の合否は Player のビルドで測る(Editor は Profiler などで重く出る)。
- 地上の画像を、今の版と並べて比べる(背景だけ一致する画像を合格にしない)。

## 決めてもらうこと
- 固定の区画にする範囲(半径)。
- 木の描き方(BRG の batch に入れるか、別のインスタンス描画か)。
- 作業の順(1 と 2 のどちらから始めるか)。見込みは 2 の方が効果が早く出る。

## 木のまとめ描きの具体案(2026-11-22 の調べ。コードはまだ変えていない)
調べて分かったこと:
- 今の Core の BRG(`RadialBatchRendererRegistry.Register`)は MeshRenderer を 1 つずつ登録する入口しか無い。GameObject を作らずに物を足す入口は無い。
- リポジトリの中に、インスタンス描画(`Graphics.RenderMeshInstanced` など)を使っている所は無い。
- VG の地形は、区画の原点を Logical のまま持ち、区画の中は小さい float で表し、区画ごとに `DrawTransform` を作って描いている(`OmniPlanetPlacement.Describe`)。

描き方の選択肢:
| 案 | 中身 | 良い所 | 気になる所 |
|---|---|---|---|
| A. Core の BRG に「一覧の登録」の入口を足す | 区画ごとに、木の局所の位置・向き・大きさの配列を BRG へ渡す | 影・Picking・照明など BRG の約束をそのまま使える | Core の約束(常駐物 = Renderer)を変える。影響が広い |
| B. VG と同じ形で、区画ごとにまとめ描き(おすすめ) | 森の区画の原点は Logical、中の木は区画の局所の float。区画ごとに `DrawTransform` を 1 つ作り、(形, 材質) ごとに 1 回のインスタンス描画 | 座標の約束を守ったまま、Core を変えずに地球の側だけで作れる。VG の描画の流れを手本にできる | 影・Picking・照明の経路を、木の分だけ用意する必要がある(Lit は Physical Lighting Data を注入できないなら Fail Closed) |

おすすめは B。最初の範囲:
1. 遠くの木の絵(`TreesFar`)と森の木(`Trees`)を、区画ごとの一覧にする(一覧づくりは別スレッド。今の `EarthGroundScatterModel` の出力をそのまま使う)。
2. 近くの数本だけは、当たり判定など個別の物が要るなら今の GameObject のまま残す。
3. 見た目は、同じ場所の画像を今の版と並べて比べる(背景だけ一致する画像を合格にしない)。

### B 案で要る作業(2026-11-22 の調べ)
- 木のシェーダー(`Assets/Omni/Experimental/Core/Nature/Shaders/ProceduralTree.shader`)はインスタンス描画に対応していない(`multi_compile_instancing` が無い)。今は描くたびに Radial の値を MaterialPropertyBlock で渡し、BRG では変換したシェーダー(`Omni/Generated/BRG/...`)で描いている。
- B 案では、`ProceduralTreePass.hlsl` に「区画の Radial の値 1 つ + 木ごとの区画内の位置・向き・大きさの一覧(StructuredBuffer、`SV_InstanceID` で引く)」から位置を作る描き方を足す。変換器が作る BRG 版との整合(生成器・manifest)も確かめる。
- 木は影を落とさない設定(`ShadowCastingMode.Off`)なので、影の道は要らない。照明は今と同じ URP の照明と `RadialInject.hlsl` を使う。
- 確かめ方: 同じ場所の画像を今の版と並べて比べる(木が実際に描かれていることを先に確かめる)。`FlightCpuBreakdown` の森の近くで、木の作成(`Earth.Scatter.Create.Trees`)と BRG の差分の反映(`Omni.BRG.MembershipPatch`)が消えることを見る。

### B 案の作り方の下調べ(2026-11-22。コードはまだ変えていない)
- Radial のシェーダーは、物ごとに「中心の位置(指数つきの精密な形)+ 向きと大きさ(3×3)」を受け取り、`OmniRadialObjectToLogicalCameraRelativeExponent` で目からの相対を作る。区画ごとに 1 組の値を渡し、木ごとの区画の中の位置・向き・大きさはシェーダーの中で「区画の物体空間の位置」へ直してから Radial の関数へ渡せばよい(VG の地表と同じ考え方)。
- 区画の値はカメラごとに作る: `OmniRadialCull.TryGetSnapshot(camera)` → `LogicalRenderPose.TryCreate` → `DrawTransform.TryCreate(snapshot.WarpCenter, pose)` → `RadialGlobalRenderSystem.WriteRadialTransformParameters` と `WriteGpuFrameParameters` で MaterialPropertyBlock へ(`OmniPlanetPlacement.Describe` と同じ)。
- 描く段: VG は奥行きを先に書く段(`AfterRenderingPrePasses`)と色の段(`AfterRenderingOpaques`)で描く。木も同じ 2 か所で描けば、奥行きを読む後の処理(空の合成 `Earth Sky` は `BeforeRenderingTransparents`)と順番が合う。
- 木のシェーダー(`ProceduralTreePass.hlsl`)で直す所: 頂点で木ごとの値(StructuredBuffer、`SV_InstanceID` で引く)から区画の物体空間の位置・法線・接線・揺れの支点を作る。消す距離(`ProceduralTreeVisible` は物体の原点の距離)と揺れの位相(物体の行列の原点)は、木の位置で求め直す。画素の側の樹皮の色・小枝の色・樹冠の陰は「木の物体空間の位置」を使うので、それを別の値で渡す(区画の位置を渡すと模様が変わる)。
- 木は細部の段(LOD)ごとに形が違い、材質は種類ごとに 2 つ(樹皮・小枝)。区画ごとに (形, 材質) の組でまとめて描く。
- Picking の対象からは外れる(今も選ぶ物ではない)。

### B 案の具体的な作り方(2026-11-22、作り始め)
- 対象: 近くの手続きの木(`EarthScatterKind.Trees` の森の形)。遠くの木の絵・下草・岩は今のまま。
- 今の描き方は残し、`EarthGroundScatter` の切り替え(まとめ描き / 1 本ずつ)で比べられるようにする。画像で見た目が同じことを確かめてから、まとめ描きを既定にする。
- シェーダー: 新しいシェーダー `Omni/ProceduralTree/TreeInstanced`(ProceduralTreePass.hlsl を `PROCEDURAL_TREE_INSTANCED` で読む)。今のシェーダーと BRG の生成物は変えない。
  - 木ごとの値(区画の局所の位置・大きさ・向き・揺れの位相)は StructuredBuffer。`SV_InstanceID` + 区画の中の開始位置で引く。
  - 頂点: 揺れは木の物体空間で計算し(風の向きは区画の局所で渡し、木の向きで戻す)、そのあと区画の物体空間へ移してから Radial の関数へ渡す。消す距離は木の原点の距離。
  - 画素: 樹皮・小枝の色のむら・樹冠の陰は、木の物体空間の位置を別の値で受け取って使う(模様を今と同じにするため)。
  - 段: ForwardLit、DepthOnly、DepthNormals(画面の陰 SSAO が法線を使う)。
- 描く段(地球の側の ScriptableRenderPass、カメラ描画の開始で Game と Scene View のカメラへ足す): 奥行きを先に書く段(`AfterRenderingPrePasses`、depth priming が常に有効なので必要。法線の画像があれば DepthNormals、無ければ DepthOnly)と、色の段(`AfterRenderingOpaques`)。
  - 区画ごとに、カメラの `OmniRadialCull.TryGetSnapshot` から区画の Radial の値を MaterialPropertyBlock に書き(`OmniPlanetPlacement.Describe` と同じ道具)、(形, submesh, 材質)ごとに `DrawMeshInstancedProcedural` を 1 回。
  - 区画の置き物(GameObject と Logical の Transform)は区画ごとに 1 つ残す(区画の Logical の位置の正本)。木ごとの GameObject・BRG の登録は作らない。
- 細部の段(LOD): 木ごとの段を今と同じ式(ForestDetail、ずれとヒステリシス)で毎フレーム選び、段が変わった区画だけ GPU の一覧を作り直す。
- 守ること: Radial の空間の約束(Game View・Scene View で同じ)、照明は今と同じ値(太陽・空の光の global)、奥行きの書き込み(OmniRadialResolveFragmentDepth)。Picking の対象からは外れる。
- 確かめ方: 同じ姿勢の画像を 1 本ずつの版と比べる(木が描かれていることを先に確かめる)。`FlightCpuBreakdown` で `Earth.Scatter.Create.Trees` と `Omni.BRG.MembershipPatch` が減ることを見る。

### B 案の結果(2026-11-22。採用)
- 実装: `EarthGroundScatter.ForestBatch.cs`(区画ごとの木の一覧、GPU の一覧の作り直し、描く段 2 つ)、`ProceduralTreeInstanced.shader`、`ProceduralTreePass.hlsl` の `PROCEDURAL_TREE_INSTANCED` の部分。`EarthGroundScatter.forestBatching`(既定 true)で 1 本ずつの描き方へ戻せる。VG のアセンブリに `InternalsVisibleTo("Omni.Earth.Runtime")` を足した(`OmniRadialCull` を使うため)。
- 見た目: 森の中の地上(46.488,9.905、高さ 2 m)で、風の時刻を固定して 1 本ずつの描き方と比べ、最大 1/255 の差(同じ画像)。風の時刻を固定しないと、葉と下草の揺れの差が出る(下草はまとめ描きの対象外なので、描き方の違いではない)。
- 速さ(2560×1440、Editor): 森の近く 66→61 ms(木の作成 7.2→3.9 ms、BRG の差分の反映 6.4→1.9 ms)、止まった地上 52→48 ms(近くの木の GPU の重さ 約 12→3.5 ms)。上空・降りる区間は変わらず。
- 下草づくり(`EarthForestUndergrowth.Build`)は、候補ごとの判定を並行にした(形は元の順に足すので答えは同じ)。下草 約 3.4→1.9 ms、森の近くの木の作成の全体 3.9→2.2 ms。
- まだ確かめていないこと: Scene View での見え方(描く段は Scene View のカメラにも足していて、VG と同じ方法でカメラの Radial の値を取る)と、Player のビルド(シェーダーは `OmniRuntimeShaderLookup` で間引きから残す)。
