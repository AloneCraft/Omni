# Virtual Geometry のデモと確認（開発用）

VG 本体（cluster の生成・cull・描画、Cell の選択、Omni への配置）は `Assets/Omni/Experimental/Core/VirtualGeometry/`（試験段階の部品。README あり）にあります。
ここには、VG の面と「拡大しただけの面」を比べるデモ（`Demo/ScaleComparison.unity`）と、その Editor の確認、VG のテストを置いています（配布しない）。

## 何をするデモか

4 枚の平面が、角を原点で接して y=0 に並びます。すべて 1 枚の面の高さを 1 mm 単位で動かせ、半径 0.11 m のサッカーボールが面に半分埋まった様子で、面の高さの精度を見比べます。

| 面 | 作り方 | 一辺 |
|---|---|---|
| VG の面 | `PlanarTerrainSource`(Cell の四分木。選んだ Cell を共有の単位格子の instance として、メッシュ版 VG の経路で描く) | 1000 km |
| Standard10Km | 10 m の Plane を 10^3 倍に拡大した 1 枚(分割しない) | 10 km |
| Standard100Km | 同 10^4 倍 | 100 km |
| Standard1000Km | 同 10^5 倍 | 1000 km |

## 開き方

1. `Window/Omni Development/Virtual Geometry/Build Scale Comparison Scene` で、シーンと材質と URP 資産を作ります(作ってあるものは作り直しません)。
2. `Demo/ScaleComparison.unity` を開いて Play します(操作はパネルの「キー」タブ)。

**DX12 だけ**で動きます(`VirtualGeometryRenderFeature` が DX12 以外では描きません)。

## URP の資産(Omni の既定の Renderer では動かない)

ビルド済み mesh の VG の描画は、Forward / Forward+、Depth Priming 無効、MSAA なし、他の Renderer Feature なし、の Renderer でだけ動きます(地形の平面・球は、Depth Priming でも先行 depth を VG の深度の pass で描くので動きます)。Omni の既定の Renderer(PC High など)は
Depth Priming が Forced で、Decal や SSAO の Feature があるので、VG は描かずに止まります(Console には出ません。`VirtualGeometryClusterSource.UnsupportedReason` に理由が入ります)。

`Demo/Rendering/` に専用の URP 資産を作り、Omni の `OmniScenePipelineRequirements.asset`(Scene を開いている間だけ品質レベルの URP 資産を差し替える登録表)に、
`Demo/` フォルダーを登録しています。`QualitySettings` と `GraphicsSettings` は書き換えません。

## 構成

- `Demo/`（`Omni.Development.VirtualGeometry.Demo`）: デモの component、入力、ドリブル、ボールのシェーダー、URP の資産
- `Shaders/`: `RadialMoonGrid.vgshader`（VG の面）、`RadialScaledPlane.shader`（拡大しただけの面）
- `Editor/`（`Omni.Development.VirtualGeometry.Editor`）: URP 資産とシーンの生成、batchmode の確認
- `Tests/`（`Omni.Development.VirtualGeometry.Tests`）: EditMode テスト（配置、ドリブルの物理、Cell の選択・座標）

## 精度の確認シーン（月の接触・平面）

どちらも `Demo/` に生成し（URP 資産は ScaleComparison と共通）、対数（Radial）で描きます。HUD は UI Toolkit（`PrecisionHud`）。DX12 だけで動きます。

| シーン | 内容 | 生成 | 操作 |
|---|---|---|---|
| `MoonContactPrecision.unity` | 普通月（`CosmicSphere` の単一メッシュ球、半径 1737.4 km）・VG 月 A・VG 月 B（`PlanetHeightTerrainSource`、高さ一定の球）を世界の Y 軸に積み、中心間 2R（倍精度）で 1 点ずつ接する。普通月は極の頂点を接触軸（−Y）へ向け、メッシュの三角形が A に埋まるなら埋まりを解いて軸に沿って離し、その距離を HUD に出す（実測: CosmicSphere の極の頂点が接していて、離す距離は 0、メッシュの最小の隙間も 0）。サッカーボールは視点の前（`ViewpointBall`）に置く | `Window/Omni Development/Virtual Geometry/Build Moon Contact Precision Scene` | W S A D Q E で飛ぶ、右ドラッグで向き、PageUp/PageDown でボールまでの距離、1・2 または HUD のボタンで接触点へテレポート、7・8 で論理 near |
| `PlanePrecision.unity` | 左 = 単純拡大の面（10 m の Plane を 10^5 倍 = 1000 km、`RadialScaledPlane.shader`）、右 = VG の面（`PlanarTerrainSource`、1000 km）を、内側の辺を 1 m あけて並べる。三人称のサッカーボールが常に画面の中央。0.1 mm 刻みで面へ食い込ませ、HUD に指示した食い込みと、画像から測った食い込み（`PlanePixelMeter`）を並べる | `Window/Omni Development/Virtual Geometry/Build Plane Precision Scene` | W S A D で球、↑ ↓ で食い込み（0.1 mm、Shift 1 mm、Ctrl 10 mm）、右ドラッグで向き、Home/End とホイールで距離、1・2 で左・右の面、4 または HUD で測定 |

画像から測る食い込みは、ボールと面の交線（水平な円）の高さです。見下ろす角が大きいと交線がボールの裏側に隠れるので、測る瞬間だけ camera を近づけて低く構え（`PlaneMeasurementPose`）、描かれたボールのメッシュの三角形と視線の交点から高さを求めます。**食い込み 1 mm 未満は、交線の円が数画素になり測れません**（HUD に理由が出ます）。

Play の確認は開発用コマンド `precision-check:moon` / `precision-check:plane` / `precision-check:vo`（`Tools/Invoke-OmniOpenEditorCommand.ps1`）で行い、結果と画像を `TestResults/VirtualGeometry/PrecisionScenes/<名前>/` に残します。`precision-check:moon-play` / `plane-play` / `vo-play` は Play のままにし、`precision-check:state` が HUD の本文・ボタンの画面位置・視点を返します（OS 実入力の確認用）。EditMode テストは `run-virtual-object-tests`（VO 層）と `run-virtual-geometry-tests`（VG のテスト全体）。反復時は `run-virtual-geometry-tests:VirtualGeometry.World.Tests.PlanetGpuPriorityRoundTests` のようにVGのfixtureまたは完全修飾テスト名を指定できます。実行件数と結果XMLで対象が実行されたことを確認し、段階の受入では全体回帰も実行します。
| `VirtualObjectLadder.unity` | VO 層（`VirtualObjectBehaviour`）の表現と選択を通しで見る。7 つのステーション（GameObject、VFX、ProceduralMesh、Script、VgCell、Fail Closed、ヒステリシス）を 10 m 間隔で並べ、カメラは見る台の手前 D m（2.5〜150 m）から +Z へ向く。段は 4 つ（段 0 = 何も描かない、段 1 青・段 2 紫・段 3 橙）で、上がる画素は 40 / 160 / 480、ヒステリシス ×1.25（画素基準なので、画角や解像度が変わっても同じ画素で切り替わる）。HUD は台ごとに 画素・理想の段・望みの段・描く段・準備待ち・遷移回数・失敗・三角形・バイトを出す。Scene に置くのはカメラ・太陽・VG の床・材質の雛形だけで、台は Play の開始時にデモが作る（表現が関数や供給元を要るため）。VgCell の段は VG 自身が描く（`VgCellRepresentation` の Show / Hide は描画を切り替えず、Cell の準備待ちだけが段の上がりを遅らせる） | `Window/Omni Development/Virtual Geometry/Build Virtual Object Ladder Scene` | HUD のボタン: 近づく / 遠ざかる / 往復(自動) / 失敗を起こす（Fail Closed の台の段 2 の Show を失敗させる）/ 準備を遅く（GameObject の生成を 90 フレーム遅らせる）/ 画角 50°↔30° / 次の台 / 描画 対数↔標準（RadialCamera の有効・無効。VG の床の配置も切り替える） |

### 確認の結果（2026-10-18、Windows D3D12 の Editor、RTX 4060 Ti）

- EditMode: `run-virtual-object-tests` 57/57、`run-virtual-geometry-tests` 131/131（結果 XML の完全修飾名で、`RepresentationContractTests` 19、`VirtualObjectLadderTests` 16、`MoonContactLayoutTests` 12、`PlanePrecisionTests` 19 の実行を確認）。
- 月（`precision-check:moon`、合格）: 接触点へ視点を置いた 6 枚（2 組 × 0.5 / 20 / 300 m）は、HUD の隙間が 0.000000 mm、ボールが接触点（0.5 m 先）に写る。水平に見ると上の月の面が光と反対を向いて暗い（面は天井）ので、3 つの月が描かれていることは全景（`Overview.png`。普通月・VG 月 A・VG 月 B が灰・緑・青で接する）で確認した。
- 平面の左（単純拡大の面）の粗大三角形: 距離を写像した頂点だけで近平面を判定すると、視点をまたぐ面の候補を失う。`RadialScaledPlane.shader` は Core の `OmniRadialRasterClip` と `OmniRadialResolveFragmentDepth` を同じ opt-in で使い、fragment の写像・投影値から真 near/far と深度を求める。既存の保守的な表示は `_OmniRadialConservativeDepth` の既定1で保持し、Material/MPBの値を可視・Picking・Selectionで共有する。非適用モードや明示0では通常のラスタclipを使う。デバッグ色の早期returnも同じ深度判定を通す。`ZClip False` や独立した中間zの処理へ戻さない（`DevelopmentDocs/Plans/0.1.0/RadialDepthUnification.md`）。
- 平面の左右の差（`precision-check:plane-scale`。球は内側の辺から 1.37 m〜2500 万 m、指示した食い込み 10 mm、面の倍率 N = 10^5・10^6・10^7、一辺 = 10 m × N）: **右の VG の面は、どの N でも境目の高さの誤差が −0.64〜+0.25 mm 以内（ほとんどは −0.015 mm）、列間ばらつき σ 0.07〜0.40 mm（1 画素 0.19 mm の量子化と同じ）。** **左は N が大きいほど崩れる**: N = 10^5 では 0.08〜0.29 mm（σ 0.15〜0.32 mm）で右とほぼ同じ、N = 10^6（一辺 10,000 km）では列間ばらつき σ が 0.7〜27 mm で、ボールと面の境目が揃わず測定できない（面の深度が画素ごとに揺れ、ボールの下半分に面の画素がまだらに混ざる。`N1e6_Left_30_view.png`）、N = 10^7（一辺 100,000 km）では面がボールを覆って見えなくなる（面の色の画素 41〜98 %、`N1e7_Left_30000_view.png`）か、境目が 178 mm 高く測れる（細かい版 `N1e7_fine_Left_*`: 177.9〜178.2 mm）。**面を 100×100 quad に細かく分けても（三角形が 1/10）誤差は減らなかった**（N = 10^6: σ 21〜29 mm）ので、原因は三角形の補間の精度ではない。`precision-check:plane-center` で、球を左の面の**中心**（物体座標の原点）に置くと、N = 10^6 でも 10^7 でも境目の高さは −0.015 mm、σ 0.078 mm で、右の VG の面と同じになった。中心から離れると、中心からの距離に応じて誤差が増える（N = 10^7: 10 万 m で 1.2 mm、500 万 m で 80 mm、一辺の端に近い所は測れない）。したがって、誤差の大きさは「物体の中心からの距離」で決まり、画素ごとに復元する物体座標の位置（float）の精度が限界（原因の特定は、この位置依存の実測まで。shader 内のどの float かの特定は未）。HUD の「倍率 10^5 / 10^6 / 10^7」ボタンで同じ比較ができる（指示した食い込み量・測れた食い込み量・列間ばらつき・面の画素の割合を表示）。
- テレポート UI（OS 実入力。`Tools/Invoke-OmniUserQaInput.ps1` の SendInput、Game View の HUD）: 「VG月A↔VG月B」「全景」「普通月↔VG月A」「20 m」「VG月A↔VG月B」を順に押し、`precision-check:state` で視点が接触点（y = ±1737400）、全景（光の方向へ 1.4e7 m）、20 m へ動いたことを確認した。Play 直後の最初のクリックは Game View の焦点取りだけになる回があった。入力点は Overlay に覆われていないことを撮影で確認した（`TestResults/VirtualGeometry/PrecisionScenes/osinput/`）。
- 平面の HUD ボタンとキーボードの OS 実入力（同じ手順。`osinput/plane_after_keys.png`）: 「右の面へ」「倍率 10^6」「倍率 10^7」「面の中央」「左の面へ」のボタンを押して、`precision-check:state` の側・ボールの位置・HUD の本文が変わることを確認した。↑↓キーは、短押し（60 ms）で食い込みが +1 / −1 単位（0.1 mm）、Shift で 10 倍（+10）。長押し（500 ms）はリピートで 3 単位になる。ボタンは、カーソルを動かして焦点を与えてから押さないと届かない回があった（最初の 2〜3 回）。
- 確認手順の待ちの修正（2026-10-18）: `precision-check` の手順は `yield return Wait(...)` のように IEnumerator を yield していたが、実行側が入れ子を展開せず、待ちが 1 フレームで終わっていた（`Flatten` で展開するよう修正）。修正後に月と平面を再実行して合格。月の接触点の「ボールが描かれている」判定は、赤い画素の数（光と反対側を向く A↔B の組で 0 になる）をやめ、画面中央の暗くない画素の数（240×240 のうち 10,000 以上）に変えた。
- **VirtualObjectLadder**（`precision-check:vo`、合格）: 7 つの台すべてで、距離の掃引（150 m → 2.5 m → 150 m、14 点ずつ）の段が `00001111122233|33322221111000|`（上りは非減少、下りは非増加、遷移は上り 3・下り 3）。描かれる表現は全 1,268 フレームで常に 1 つ（段 ≥ 1）または 0（段 0）。画面中央の切り出しに、段の色（青・紫・橙）の画素が実際に出ている（段 0 では出ない）ことを GameObject・ProceduralMesh・Script・Fail Closed の 4 台で確認。準備待ち（GameObject の生成を 90 フレーム遅らせる）では、段 1 を 90 フレーム描き続けてから段 2 へ上がる。Fail Closed では失敗中に段 1 のまま（画像でも段 1 の色）、`LastFailure` に理由が残り、解除すると段 2 へ上がる。ヒステリシスの台は、画素を境の ±15% で揺らしても遷移 0 回（ヒステリシス無しなら理想の段が 23 回行き来する）。画角 50° と 30° で、上がる距離は 11.6 m と 19.3 m に変わるが、同じ画素で段が替わる。VgCell の台は、Cell の準備（深さ 1・3・5 の鎖）を待って段 3 まで上がり、VG の床が描かれる（描画 51 Cell）。Script の開始と終了の回数が合う（23 / 23）。実行時に作った表現は `DontSaveInEditor` の階層に置かないと、Scene BRG の Play 準備が「Scene Material is not a persistent asset」で中止する。新しく Show した Renderer は、描かれるまで 0.25 秒ほどかかる回がある（確認は最大 2 回の撮り直し）。
- **標準描画でも同じ**（`precision-check:vo` の後半。RadialCamera を無効にして同じ掃引・床の描画を繰り返す）: 7 つの台の段の列は対数描画と同じ `00001111122233|33322221111000|`、VG の床は同じ 51 Cell が描かれ、画素の数も同じ（床 432,587 画素）。標準描画では、床の配置が Unity の world 空間の既定（`StandardPlanetPlacement`）になっていることも確かめた（`PlanetLayerSource.UsesStandardPlacement`）。ただし、この Scene の大きさ（150 m 以内）では、Radial の対数写像は恒等に近く、**描画の差を見る確認にはなっていない**（標準でも動く、という確認）。標準の配置は float の精度で足りる大きさまでで、月の接触（mm の精度）のような大きさは Radial の配置が要る。
- `PlanetLayerSource` の不具合を直した: 配置を `GetComponent<IPlanetPlacement>()` で取っていて、**無効にした配置（`OmniPlanetPlacement`）も返る**ので、「無ければ、または無効なら Unity の world 空間」というクラスの説明と違い、無効にしても Omni の配置が使われていた（Radial を無効にすると、視点情報が無く描かれない経路になりうる）。無効な Behaviour は使わないようにした（既存の Scene の `OmniPlanetPlacement` はすべて有効で、影響なし。VG 131/131、VO 57/57 合格）。
- ラダーの HUD ボタンの OS 実入力（同じ手順。`osinput/vo_after_buttons.png`）: 近づく（距離 60 → 48）、遠ざかる（→ 60）、失敗を起こす、準備を遅く、画角 50°/30°（→ 30）、次の台（3 → 4）、往復（自動）が、`precision-check:state` の値に反映された。
- **Windows D3D12 の Player**（IL2CPP、145.3 MB。`Tools/Build-PrecisionPlayer.ps1 -Target windows`。隔離したクローンでビルドし、`-precision-acceptance moon|plane` で起動）: 月と平面とも、Editor と同じ値が出た。平面は Left_embed10 の境目 0.002545 mm、Right_embed10 の境目 −0.015336 mm（小数 6 桁まで同じ）、遠い位置 1 m〜10 万 m の 8 地点すべてで面が描かれる（面の色の画素 64〜68%）。月は 300 m と全景の画素数がほぼ同じ（全景は 837,702 / 23,680 / 17,730 / 41,455 で一致）。VG は Player でも描かれる（描画 Cell 68〜342）。Player で VG が動くには、ビルドの間だけ品質の URP 資産を VG 対応の資産（Forward+、Depth Priming 無効、VG の Feature）へ差し替える（`PrecisionPlayerBuilder`）。ビルド検証器は、URP 資産の Renderer が `Assets/Omni/Development`・`Experimental` にあると拒否するので、一時の場所（`Assets/PrecisionBuildTemp`）へ同じ設定の資産を作って使い、終了時に消す。
- **WebGPU**（Chrome、RTX 4060 Ti、`Tools/Build-PrecisionPlayer.ps1 -Target webgpu`、18.7 MB、`?precision-acceptance=moon|plane`）:
  - 月: 合格。6 地点と全景の画素数が Editor・Windows の Player と完全に一致（全景 837,702 / 23,680 / 17,730 / 41,455）。
  - 平面の食い込み 10〜300: 面とボールが描かれ、画素数は Windows とほぼ同じ。WebGPU には同期の `ReadPixels` が無い（"Texture Readback is not supported by WebGPU"）ので、画像から食い込みを測る数値は WebGPU では取らない（`PrecisionCapture.CaptureAsync` で撮る。Editor で同期の画像と画素ごとに一致を確認）。
  - **左の面の近平面**: プラットフォーム依存のdepth-clip制御に頼らず、Coreの候補保持とfragmentの真near/far判定を対で使う。Windows/WebGPU、通常表示/デバッグ表示、Pickingの整合を所有RTの深度受入fixtureで検証する。
  - **右の面（VG）の遠方が WebGPU で欠ける（2 つの原因。1 つ目は対策済み、2 つ目は未解決）**:
    1. **選択が固まる（対策済み）**: pool（128 MiB の binding 上限で 935 スロット）に必要な Cell の集合が収まらず、満杯のまま細分化の要求が割り当てられず、選択が階層 7 で固まった（階層は [1:2, 5:459, 6:204, 7:32]、starved は 190 万 → 260 万と増え続け、Windows は階層 2〜17）。選択は毎 frame 走り、視点も追従し、cull も有効（cone=True）だった。対策: `PlanetCellSelector.MaximumSelectedCells`（選ぶ葉の数の上限。超える細分化はせず親を描く）を pool の 20% に設定（WebGPU で 187）。結果は、階層 1〜17 まで揃い、生成待ち 0、starved は一定（6,824）、入れ替えも止まった。細かさ（targetPixels）を変えても効かなかった。
    2. **遠方で画面が黒くなる（原因特定・修正済み、2026-10-19）**: 原因は GPU cull ではなく、`RadialMoonGrid.shader` の頂点ステージが出すラスタの z が、WebGPU の rasteriser の近クリップに掛かって視点に近い大きな三角形が切り落とされたこと（左の面と同じ型）。
       - 切り分けの実験（同一ビルドの A/B、面の画素の割合 Right_1 / 30 / 1000 / 100000）: 通常 82 / 44 / 48 / 6%。`?vg-frustum=0`（Frustum cull を全部切り、全 14,848 cluster を可視にする）でも同じ 82 / 44 / 48 / 6%。HZB の棄却は 0 件（遮蔽は無効）。`GPUCULL` 行（非同期 readback: 候補 / Frustum 棄却 / HZB 棄却 / 可視 / index 数）は Right_1 と Right_30 で全項目が同一なのに画素の割合は 82% と 44%。選択された階層の内訳も 4 つの位置で同一。つまり cull・選択・描画指示ではない。頂点の z を定数にする実験（`positionCS.z = w * 0.5`）で 83 / 88 / 88 / 88% になった。
       - 修正: 頂点ステージで `w > 0` の頂点のラスタ z を `w * 0.5` にする（画素ごとの深度は `OmniRadialResolveFragmentDepth` が物体空間から SV_Depth へ書くので描画は変わらない）。結果: WebGPU は Right_1 82%・Right_30 88%・Right_1000 88%・Right_100000 88%、`precision-acceptance=plane` は `RESULT=PASSED`。Windows D3D12 は Right 64〜68%（修正前と同じ）、`RESULT=PASSED`。
       - 投影の規約の実測（WebGPU、`PROJ` 行）: `reversedZ=True`、GPU の投影行列は near で z/w=1、far でほぼ 0 の標準の reversed-Z（[0,1]）で、D3D12 と同じ規約。つまり「WebGPU だけ clip 空間の z の範囲が違う」ではない。Windows で症状が出ない理由は未解明（Windows の修正前の受入は Right 64〜68% で、修正後も同じ）。
       - 未確認: 利用者の通常 URP シェーダーから生成される VG シェーダー（`.vgshader` の変換）で同じ症状が出るか。生成されたシェーダーの頂点は `RadialInject.hlsl` の `OmniRadialCameraRelativeToHClip` で clip 座標を作り、ラスタ z に特別な処置は無い（コードを読んだ範囲。WebGPU での実測はしていない）。画素ごとの深度を SV_Depth へ書く経路でだけ、同じ処置（頂点の z の定数化）が安全に使える。
       - 診断の道具: acceptance は `?vg-frustum=0` / `?vg-occlusion=0` で VG の GPU cull を個別に切れ、右の面の位置ごとに `GPUCULL` 行を出す（`VirtualGeometryClusterSource.RequestCullReadbackForDiagnostics`）。
    受入は平面が FAILED のまま（Right_100000）。月は合格。

| 確認 | 実行 | 見るもの |
|---|---|---|
| EditMode テスト | Test Runner の `Omni.Development.VirtualGeometry.Tests`(と `ExternalDrawPathsTests`) | 配置・ドリブルの物理・Cell の選択と座標 |
| Edit Mode の絵 | `-batchmode -force-d3d12 -executeMethod VirtualGeometry.Omni.Editor.ScaleComparisonEditModeCheck.Run` | `TestResults/VirtualGeometry/ScaleComparisonEdit/` |
| Play の操作 | 同 `...ScaleComparisonPlaySmoke.Run` | `TestResults/VirtualGeometry/ScaleComparisonPlay/`(キー、面の高さ、埋める、ニアクリップ、ドリブル、HUD) |
| Scene View の重さ | `-force-d3d12 -executeMethod ...ScaleComparisonSceneViewProbe.Run`(画面付きの Editor。終わると閉じる) | `TestResults/VirtualGeometry/SceneViewProbe/Report.txt` |

batchmode の確認は、Editor が落ち着く(20 秒、コンパイルも import も無い)まで待ってから始めます(`ScaleComparisonBatch`)。
`-executeMethod` は Editor の起動の途中で呼ばれ、そのまま Play を始めると、起動の最後のドメインの再読み込みで Play が壊れて、確認が止まったままになるためです。

## メッシュ計測台（R0、ビルド済みメッシュの VG と通常の MeshRenderer の比較）

手続きで作る高密度の変位球（`MeshBenchGeometry`。外部の資産なし、決定的）を VG の変換器で変換して描き、同じメッシュを通常の MeshRenderer で描いた基準と比べる。
`precision-check:mesh-bench-<100k|300k|1m|3m|10m>`（VG）と、末尾に `-base` を付けた基準。Editor を前面にして実行する（背面ではフレームが進まない）。
結果は `TestResults/VirtualGeometry/MeshBench/<名前>/` の `result.txt`、`result.json`、視点ごとの PNG（far、mid、near）。
視点ごとに「背景より明るい画素が一定以上ある」ことと「選ばれた cluster と描いた三角形が 0 でない」ことを検査してから、200 フレームを測る。

2026-10-19、RTX 4060 Ti、DX12、Editor の Game View（vsync を切ったが、基準は約 15 ms で張り付く）。中央値（ms）。

| 三角形 | 視点 | 基準 GPU | VG GPU | VG 選択 pass | VG のフレーム | 描いた三角形 |
|---|---|---|---|---|---|---|
| 30 万 | far | 1.6 | 2.0 | 6.4 | 16.5 | 145,142 |
| 30 万 | near | 1.3 | 2.5 | 4.5 | 15.3 | 37,320 |
| 100 万 | far | 0.7 | 3.9 | 13.1 | 14.8 | 312,548 |
| 100 万 | near | 2.5 | 3.8 | 7.2 | 17.7 | 80,896 |
| 300 万 | far | 2.8 | 6.7 | 23.1 | 24.2 | 589,614 |
| 300 万 | near | 2.8 | 6.6 | 11.9 | 27.3 | 141,754 |

- 事実（R1 の前）: VG の GPU フレーム時間は、元メッシュの三角形数に比例して増えた（2.0 → 3.9 → 6.7 ms）。描く三角形は 15 万〜59 万と少ない。
- 支配項の確定: Reset pass は 0.005〜0.03 ms、VG の C# 区間（Update、Streaming.Tick、Feedback、RecordRenderGraph）は合計 0.4 ms 未満で、選択 pass が 5〜23 ms だった。
  選択は material ごとに 1 workgroup の lane 0 が階層を直列に辿る作りで、dispatch が 1 group だけだった（GPU の大半が遊ぶ）。
- 修正（R1）: 選択を node ごとに 1 thread の並列にした（`SelectNodes`）。祖先を根まで辿って「この node まで細分化が届いているか」を判定し、cut の cluster だけ出力位置を確保する。
  可視 index のコピーは cluster ごとに 1 group の別 kernel（`CopyIndices`）。細分化の状態は 2 bit にして（前フレームと今フレーム）、thread の順序に依らず同じ cut になる。
- 結果（R1 の後、同じ計測台）: 選択 pass の中央値は、30 万 far で 6.4 → 0.08 ms、100 万 far で 13.1 → 0.16 ms、300 万 far で 23.1 → 1.2 ms。
  描いた三角形・可視 cluster の数は修正の前後で完全に一致した（例: 100 万 far は 312,548 三角形、5,043 cluster）。300 万のフレームは 24〜29 ms から vsync の約 15 ms に戻った。
- 出力する可視 index の並びは cluster 単位で不定になる（以前は DFS の順）。cut の node の page が常駐していないときは、以前は material 全体を描かなかったが、その node だけ描かない。debug 表示の値は cluster と page だけになった。
- 未確定: `FrameTimingManager` の GPU フレーム時間は、選択 pass の GPU 時間（`ProfilingSampler`）より小さい回がある（R1 の前の 6.4 対 2.0 など）。Editor の計測の限界と推定する。

### R2/R3: cluster DAG と段ごとの並列選択（2026-10-20）

- 階層を木から **cluster の DAG**（Nanite と同じ方式）へ作り替えた。group は隣り合う cluster（頂点を共有する数が多い順に 8 個まで。cluster は 128 三角形）を段ごとに束ね直すので、前の段の外周は次の段で group の内側になって簡略化できる。1 つの group の出力 cluster は、次の段の別々の group へ入る。
- GPU: `RefineGroups` が段ごと（最粗から細かい段へ）に dispatch して、各 group の「出力を使わず入力へ細分化するか」を決める（誤差が閾値を超える ∧ 入力を出力する group の page がすべて常駐 ∧ 消費者がすべて細分化済み）。`SelectClusters` は、消費者が細分化していて生産者が細分化していない cluster を描く。CPU 参照（`VirtualGeometryCpuReferenceSelector`）は同じ規則で、閉包・重なりなし・穴なしを、カメラと常駐の組み合わせごとに試験している。
- 段ごとの三角形数（300 万、滑らかな形、群 8×cluster 128）: 299万 → 150万 → 76万 → 39万 → 20万 → 11万 → 5.9万 → 3.4万 → 2万 … 23 段。群が 4×cluster 64 だと、削減が段ごとに 0.5 → 0.9 へ鈍り、56 段まで深くなった（段ごとの dispatch が選択の時間を占める）。
- 300 万（滑らか）、streaming の予算を大きくしたとき、中央値: 基準の GPU 2.3〜3.2 ms に対し、VG は far 1.3、mid 0.64、near 0.93 ms。描く三角形は far 16.4 万、mid 10.7 万、near 7.3 万。選択 pass は 0.5〜1.0 ms。
- streaming の管理（`VirtualGeometryStreamingController`）は、状態ごとの件数と作業のある page の集合を保つ形にした。以前は毎フレーム全 page を何度も走査していた（300 万・64 MiB の予算で Tick 36 ms → 4〜5 ms、予算が足りて落ち着いたあと 0.005 ms）。
- 既定の予算（GPU 64 MiB）では、大きなメッシュで常駐が入れ替わり続ける。計測台は既定で予算を 1 GiB にし、`-small` で既定の予算に戻す。

- 2 パスの遮蔽（R3、2026-10-20）: `mesh-bench-1m-smooth`（滑らかな 100 万、遮蔽ON）と `-noocc`（遮蔽OFF）の比較。描く三角形は far 8.5 万 / 9.3 万、mid 1.5 万 / 6.9 万、near 0.8 万 / 4.9 万（-8%、-79%、-84%）。画像は 3 視点とも画素が 1 つも違わない（許容 2 の差の画素 0）。2 パス目の GPU は HZB 約 0.27 ms + 判定約 0.12 ms（静止時は 2 パス目の描画はほぼ空）。`-wall` はカメラの前に不透明な壁を置き（far と mid だけ）、後ろの cluster が描かれないことを見る（far は 0 三角形、mid は 804）。
  - 以前の HZB は 2 の冪の余白を最遠で埋めていたため、画面の端にかかる cluster はいつまでも遮蔽されなかった（壁の後ろでも far で 289 / 750 cluster が残った）。余白を最も手前にして直した。
- 複数 instance のまとめ（2026-10-20）: `mesh-bench-100k-smooth-grid<N>`（同じ asset を N 個、格子に並べる。1 視点＋近接）。RenderGraph の記録（`VG.RecordRenderGraph`、中央値）は、まとめる前の 16 個 2.2 ms、64 個 5.5 ms に対し、まとめた後は 64 個 0.7 ms、256 個 2.0〜2.4 ms、1024 個 8.3 ms（1 個 0.25〜0.3 ms）。`OnCameraPreCull` は 256 個 1.2〜1.4 ms、1024 個 5.7 ms で、instance の数に比例する(1 個あたり約 5 µs。残りの部分)。GPU は選択が 1 個 0.3 ms、256 個 0.85 ms。1 視点で全 instance が視錐台に入るとは限らない（Game View の縦横比が撮影と違うと端の列が外れる。256 個で 224、1024 個で 832 が描かれた）。画像は、まとめる前と画素が 1 つも違わない（1M の far・mid・near）。
  - 診断の読み戻しで共有 Editor が落ちたことがある（1024 個で、instance ごとに可視 index の buffer 全体を読み戻した）。診断は全 slot を 1 回で読む `DiagnosticBatchTotals` を使う。
- R6（visibility buffer）・R7（ソフトウェアラスタ）の要否の測定（2026-10-20）: 300 万三角形（滑らか）で、描く三角形は far 13.8 万・mid 2.0 万・near 1.2 万。pass ごとの GPU 時間は、描画 0.1〜0.4 ms に対し、階層選択 0.6〜1.8 ms（GPU のクロック状態で全体が 3 倍ほど動くが、比は変わらない）、2 パス目の HZB+判定 0.3〜0.8 ms。計画の条件（小三角形がラスタ時間を支配する場合だけ R7 を入れる）を満たさないので、R6・R7 は入れない。支配項は階層選択なので、そちらを詰める。
- 最粗の側の段（段ごとに group が 256 以下）を 1 つの thread group で続けて処理する kernel（`RefineTopLevels`）を足した（`-notop` で従来の段ごとの dispatch に戻せる）。100 万三角形で、同じ session の交互の計測 6 組の平均で、階層選択が 0.446 → 0.365 ms（-18%）。描いた三角形・選択した cluster は同一。
- Player の受入 `mesh`（2026-10-20）: 起伏のある球（30 万三角形、OBJ を Virtual Geometry 付きで取り込む）を置いた `MeshPlayer.unity`。`precision-check:build-mesh-player` で作る（OBJ は 32 MB なので追跡せず、builder が書き出す）。Windows は `-precision-acceptance mesh`、WebGPU は `?precision-acceptance=mesh`。**Windows D3D12 と WebGPU（Chrome、RTX 4060 Ti）の Player で合格**（変換データの収録、HTTP Range での page 読み込み、階層選択、2 パス遮蔽、描画。画像は起伏のある球）。WebGPU は Unity が adapter の上限（storage buffer 16 本）を要求するので、階層選択の kernel（11 本）が動く。Range 要求は 206 で、精細化に応じて page を取る。WebGPU の注意: 撮影用の render texture を初めて使う描画は pipeline が非同期に作られて描かれないので、受入は捨て撮りを 1 枚入れる（遮蔽の不具合ではなかった。切り分けのため、遮蔽・視錐台・2 パス目の段を個別に切って撮った）。Serve-MoonWeb.py（Range 対応）で `Build/PrecisionScenes` を配る。Player のビルドは、Scene が参照する page archive だけを StreamingAssets/VirtualGeometry へ収録する（`VirtualGeometryPlayerBuild`）。WebGL は File を使えないので、HTTP の Range 要求で読む（`VirtualGeometryWebPageStore`）。ビルド済み mesh が名前で探す同梱 shader（`VirtualGeometry/Universal Render Pipeline/...`）は、開発用ビルドの shader 間引きに消されるので、`OmniRuntimeShaderLookup` で宣言している（宣言が無いと、Player では専用描画の項目が 1 つも作られず、何も描かれない）。
- 頂点の圧縮（R2、2026-10-20）: GPU の頂点 buffer を 32B から 20B（-37.5%）にした。100 万三角形の 3 視点と影の視点で、圧縮前との差は最大 1/255（2 を超える画素 0）。実行時生成 cluster（地形）は 32B のまま（`_VGVertexFormat` で切り替える）で、`precision-check:plane` も通る。
- 影（R5、2026-10-20）: 主光源の影を VG 自身の cluster で落とす。`mesh-bench-1m-smooth-shadow`（VG の影）と `-proxyshadow`（以前の Proxy の影）を比べる。影の選択は `_VGStreaming` を有効のまま要求の枠だけ 0 にする（0 にすると index に page の offset が足されず、遠い頂点を引いて何も描かれなかった）。
- 独立判定(B+H)の WebGPU 確認(2026-10-20、Chrome・RTX 4060 Ti): 独立判定が既定の build(BuilderVersion 12、streaming の `ready` あり)で `?precision-acceptance=mesh` が PASSED(常駐 102→209、要求 0 まで精細化、描画は起伏のある球)。選択の結果の chain との一致は Editor の全 1,439 フレームで確認済み。
- **cluster・group の分け方を、重心の再帰二分割に変えた(2026-10-20、`BuilderVersion` 13)**。100 万三角形の滑らかな球(`mesh-bench-1m-smooth` の `LEVEL_STAT`: 段ごとの group 数、三角形の削減率、固定した頂点=group の外周の割合)で、従来(重心の Morton 順に maxTriangles ずつ切り、共有する頂点の多い隣から順に 8 個束ねる)は、固定した頂点が 1 段目 35% → 4 段目 58% → 7 段目 68%、13 段・最粗 1,346 三角形だった。Morton の区間は境がぎざぎざで、group の外周が長いため。
  - **採用**: leaf の cluster も、簡略化した各 group の出力の cluster も、三角形の重心を最も広い軸の中央値で再帰的に二分割して作る(`BisectClusters` / `SortByBisection`。cluster の数は ceil(三角形数 / maxTriangles)で、各 cluster はほぼ同じ数。7,797 cluster・平均 127 三角形)。group の束ね方は従来のまま。結果: 固定した頂点は 1 段目 26%、4 段目 31%、7 段目 40%(従来 35 / 58 / 68%)、最粗 1,470 三角形。**同じ画面誤差の閾値で描く三角形が約半分**(far 93,124 → 44,638、mid 76,994 → 40,803、near 16,288 → 7,679)、cull 後の cluster も far 753 → 373、常駐 page の GPU 量も約 55% 減(far 10 → 4 MB、near 17 → 9 MB)、段ごとの誤差も 3〜10 倍小さい(4 段目 0.09 → 0.006)。変換は 9 秒 → 15 秒。GPU 時間は、計測中に GPU の動作周波数の状態が揃わず(reset が 0.004 と 0.012 ms の 2 状態)、新旧の比較はできていない。
  - **R6 visibility buffer の resolve の試作**(`mesh-bench-3m-swresolve`): ラスタ + resolve(material なし)はハードウェア描画の約 3 倍、resolve は +0.15〜0.3 ms。**S3 の GPU 四分木の試作**(`QuadtreeSelectPrototypeTests`): 平面の選択が倍精度の参照と完全に一致し、往復 0.2〜1.0 ms。どちらも採用しない(理由は `DevelopmentDocs/Plans/History/VirtualGeometryRemainingWork.md`)。
  - **R7 ソフトウェアラスタの試作**(`mesh-bench-3m-swraster`、2026-10-21): 小さい三角形を compute でラスタする計測専用 pass(32 bit atomic の 2 pass、material なし、既定は無効)。far 0.46 ms(ハードウェア描画 0.22 ms)、mid 0.77 ms(0.30 ms)、near 0.46 ms(0.46 ms)で、素朴な実装はハードウェアより遅いため採用しない。詳細は `DevelopmentDocs/Plans/History/VirtualGeometryRemainingWork.md`。
  - **ノイズのある 300 万三角形**(`mesh-bench-3m`、Game View): 描く三角形が far 59 万 → 17.5 万、mid 20 万 → 11.9 万、near 14 万 → 1.5 万。GPU の frame 全体は far 1.95 → 1.0 ms、mid 1.21 → 0.85 ms、near 2.09 → 0.87 ms(選択 1.22 → 0.65 ms、描画 0.81 → 0.40 ms)。常駐 page は far 17 MB。変換は 50 秒。Windows・WebGPU の Player で plane・moon・mesh の受入が合格。
  - **採用しなかった**(同じ計測): group の分け方だけを、空間の二分割(固定 46%・18 段・最粗 8,794 で悪化。cluster の形がぎざぎざなまま中心だけで分けるため)、従来の後に cluster を隣へ移して境を減らす(35% のまま。従来がこの指標の局所解)、leaf を Hilbert 順で切る(34%。1 ポイント)、leaf を三角形の隣接で幅優先・最良優先に広げる(外周は 25〜28% と短いが、取り残しの小さな cluster が 4,000 以上できて cluster が 7,797 → 12,000〜14,000 に増え、併合も効かない)。
- 10M は、計測時にメモリが約 98% で変換に約 8 GB が要るため実行していない。
- 基準（`-base`）のフレーム時間は vsync で張り付くので、比較には GPU の列を使う。

## Scene View の重さ(元の問題)

元のデモ(手動分割 10,000 枚あり)は、Play 中に Scene View を回すと 1 フレーム 約 105 ms(止めると約 10〜29 ms)でした。
手動分割をやめた Omni 側では、Scene View 静止 約 23 ms、回転 約 39 ms(Game View も同時に表示、RTX 4060 Ti、DX12、2026-10-14 の 1 回の測定)。
回転で増える約 15 ms は、Omni Core の Scene View の格子(`Omni.SceneView.Grid.Build`)が主で、この移植の範囲の外です。

## 外したもの(VG の元のリポジトリ `VirtualGeometry` にある)

- **1 メッシュの LOD**(ビルド済みの階層・page・streaming・`VirtualGeometryRenderer`・`VirtualGeometryRenderFeature` の選択パス)。
  仮想オブジェクト(`com.virtualgeometry.object`)が核となる概念で、1 メッシュの LOD は最終的にその 1 機能にする方針なので、今回は持ち込まず、後で入れ直す。
- **手動分割**(10 m の Plane を 100×100 枚並べた面)。Renderer が 10,000 個になり、Omni の BRG が camera の位置が変わるたびに全 Renderer の位置を作り直すため、
  Scene View が重かった(動かすと 1 フレーム 約 105 ms → 破棄で 39 ms。残りは Omni の Scene View の格子の作り直し)。
- 惑星(球)の地形・海・実データの月・ボールの積み上げ・M0〜M5 の検証・仮想オブジェクト。

球の Cell(cube-sphere)の選択は VG 本体の `Runtime/World/` にあります(`PlanetCellSelector`)。このデモが使うのは平面だけです。

### Nanite（UE 5.8）との比較（2026-10-20）

同じ式の変位球（滑らか、100 万三角形、`MeshBenchGeometry`）を UE 5.8 に取り込み、Nanite で描いて、`ProfileGPU` の内訳と Unity の VG の計測台を並べた。RTX 4060 Ti、DX12（UE は SM6）。UE のプロジェクトとスクリプトは `G:\UE\NaniteBench`（リポジトリの外）。視点は計測台と同じ（球の中心から 3.2 / 1.6 / 1.25 m）、FOV は横 79.7°（縦 50° 相当）。

| GPU 時間（ms、中央値） | far | mid | near |
|---|---|---|---|
| Nanite: `Nanite::VisBuffer`（cull と raster、メインと後半の 2 パス） | 0.154 | 0.168 | 0.170 |
| Nanite: うち `NodeAndClusterCull`（階層の走査と cluster の cull、1 パスぶん） | 0.043 | 0.046 | 0.045 |
| Nanite: `Nanite::DrawGeometry`（VisBuffer + HZB など） | 0.330 | 0.338 | 0.331 |
| VG: 階層選択（1 パス目） | 0.96 | 0.76 | 0.79 |
| VG: 描画（1 パス目） | 0.30 | 0.20 | 0.19 |
| VG: HZB + 2 パス目の選択 | 0.55 | 0.49 | 0.52 |
| VG: 選択 + 描画 + HZB の合計（Nanite の `DrawGeometry` に相当） | 約 1.8 | 約 1.5 | 約 1.5 |

- **最適化後の再計測(2026-10-21、`-burn` で動作周波数を固定)**: 上の VG の値(合計 1.5〜1.8 ms)は、独立判定(B+H)・cluster の二分割より前のもので、しかも計測台は frame が約 18 ms でほぼ遊んでいるため、GPU が低い動作周波数へ落ちて pass の時間が 2〜9 倍揺れていた(reset pass が 0.005 / 0.012 ms の 2 状態、HZB は 0.09〜0.92 ms)。計測台に `-burn`(毎フレーム GPU に一定の負荷を掛ける `GpuBurn.compute`)を足すと、3 回の計測が ±3% に収まった。同じ `mesh-bench-1m-smooth`、640×360、`-burn`、中央値(ms):

  | | 選択(1 パス目) | 描画 | HZB(2 パス目) | 選択(2 パス目) | 合計 |
  |---|---|---|---|---|---|
  | far | 0.044 | 0.058 | 0.077 | 0.028 | 約 0.21 |
  | mid | 0.045 | 0.140 | 0.095 | 0.031 | 約 0.31 |
  | near | 0.044 | 0.101 | 0.099 | 0.030 | 約 0.27 |

  Nanite の `DrawGeometry` 0.33 ms、`NodeAndClusterCull` 約 0.045 ms/パスと並べると、**選択は Nanite の 1 パス分の cull(0.043)と同程度、合計は同程度かやや小さい**。UE も、GPU の動作周波数を保つ負荷(`G:\UE\NaniteBench\Scripts\gpu_burn.html`)をかけて取り直した(2026-10-21。計測中の中央値 1785 MHz): `Nanite::DrawGeometry` は far 0.257〜0.282 / mid 0.339〜0.354 / near 0.346〜0.359 ms(最小〜中央値)で、2026-10-20 の 0.33 ms と同じ範囲だった。**VG の合計(far 約 0.11 / mid 約 0.17 / near 約 0.14 ms)は Nanite の約半分**。内部解像度は Nanite 914×459、VG 1920×1080(VG に不利)、Nanite は `Nanite::Streaming` 約 0.08 ms を含む(VG に有利)。**「4〜5 倍遅い」は撤回する**。詳細は `DevelopmentDocs/Plans/0.1.0/VirtualGeometryNaniteTechniques.md` の第 5 節。300 万三角形のノイズ球(`mesh-bench-3m-burn`)は、選択 0.10、描画 0.11〜0.17、HZB 0.08〜0.10、2 パス目の選択 0.06 で、合計 0.35〜0.43 ms。
- **UE の再計測(2026-10-21、別プロセスの GPU 負荷つき)**: UE の動作周波数が待機(210 MHz)に落ちる問題を、別プロセスの GPU 負荷(ffmpeg の OpenCL `nlmeans_opencl`、1080p、`G:\UE\NaniteBench\Scripts\run_profile_burn.ps1`)で避けた。周波数は 2745〜2775 MHz に保たれたが、負荷の GPU 使用率は 98% なので、UE の pass は負荷と時間を分け合い**上振れする(上限として読む)**。`Nanite::DrawGeometry`(中央値、ms): far 0.815 / mid 0.855 / near 0.841(以前の 0.33 は周波数が不明)。`Nanite::VisBuffer`: 0.125 / 0.420 / 0.154、`NodeAndClusterCull` 0.055 / 0.042 / 0.056。**ログの frame ごとの値を見ると二峰性**で、負荷と時間を分け合わなかった frame は `DrawGeometry` が far 0.237 / 0.292、near 0.282〜0.299 ms、分け合った frame は 0.81〜0.90 ms(`NodeAndClusterCull` の中に約 0.57 ms の待ちが入る)。**競合なしの値は約 0.24〜0.30 ms**(mid は競合なしの frame が無く、待ち約 0.57 ms を引いた約 0.28 ms は推定)。VG の Lit 合計 0.21〜0.31 ms(Unlit 0.14〜0.19)とは**同程度で、優劣は言えない**。比較の限界は上の通り(解像度 UE 914×459 対 VG 1920×1080、UE は streaming の確認を含む、VG の `-burn` は同じ queue の負荷)。UE 内の `t.MaxFPS 0`(フレーム上限なし)では、GPU 使用率が 11% 前後のまま周波数が 210 MHz に落ち、負荷の代わりにならなかった。
- **Nanite の技法を取り入れた試行(2026-10-21、UE 5.8 のシェーダーを読み、考え方だけ取り入れた。コードは写していない)**:
  - **HZB の構築を複数段まとめにした**(`VirtualGeometryHzb.compute` の `BuildMips`。UE の `HZB.usf` と同じ技法: 1 group が 16x16 を受け持ち、2x2 の読みで最初の段を書き、残りの段は groupshared で縮める)。1 dispatch で 3〜4 段を作るので、dispatch と段ごとの同期が 11 回から 4 回に減る。`-burn`、1m-smooth、2 パス目の HZB: **far 0.072 → 0.042 ms、mid 0.100 → 0.055、near 0.103 → 0.058(約 4 割減)**。遮蔽の統計(`CULL` 行)と描いた三角形は従来方式(`-hzblegacy`)と完全に一致。書き込み先の storage texture は 4 つまで(WebGPU の既定の上限)。
  - **Nanite の技法の一覧と、試した結果は `DevelopmentDocs/Plans/0.1.0/VirtualGeometryNaniteTechniques.md`**。Nanite 方式のソフトウェアラスタ(cluster 単位の group + 64 bit atomic。`-swcluster`)は、LOD 誤差 0.5 px で far のハードウェア描画 0.098 ms に対し 0.082 ms、2 px では 0.062 に対し 0.071 ms で、損益の分かれ目は 1 px 前後。Omni の既定(2 px)では採用しない。
  - **HZB の mip 0 を画面の半分の解像度にした**(Nanite/UE と同じ。1 texel が深度 2x2 画素の最遠。1920×1080 で 2048² → 1024²)。遮蔽の統計は完全に同じ(`CULL` 行)で、2 パス目の HZB は far 0.039 / mid 0.047 / near 0.046 ms(上の 4 割減から、さらに 1〜2 割減)。
  - **可視 cluster の一覧 + indirect dispatch で index をコピーする**(`CopyIndicesList`。Nanite の visible cluster list と同じ技法: 出力位置を確保した cluster を atomic の連番で一覧へ積み、コピーはその件数だけ indirect dispatch する)。従来は全 cluster ぶんの group を起動し、大半がすぐ戻っていた(300 万三角形で 4.8 万 group)。`-burn -unlit`、300 万三角形のノイズ球、選択(1 パス目 / 2 パス目)、ms: **far 0.097 → 0.062 / 0.056 → 0.013、mid 0.103 → 0.065 / 0.066 → 0.016、near 0.100 → 0.056 / 0.065 → 0.015**。100 万三角形の滑らかな球でも far 0.042 → 0.030 / 0.027 → 0.012。遮蔽の統計と描いた三角形は従来方式(`-copyall`)と完全に一致。
  - **選択の残りの内訳**(`-rep<k>`: 冪等な kernel を 10 回続けて dispatch し、増えた時間から求めた。300 万三角形): RefineGroups 約 0.014 ms、CopyIndicesList 0.003〜0.007 ms、ScanRows 0.002〜0.004 ms。選択の 1 パス目 0.056〜0.065 ms のうち、これらは約 0.022 ms で、残りは SelectClusters・AssignOutputs(全 cluster ぶんの thread)と、約 7 回の dispatch の起動と同期(1 回 3〜5 µs)。dispatch の数と全 cluster の走査が下限になっている。
  - **描画の時間の内訳**(`-unlit` で画素 shader を軽くする): Lit の描画は far 0.053 / mid 0.142 / near 0.113 ms、Unlit は 0.031 / 0.070 / 0.043 ms。**描画の時間の過半(最大 6 割)は材質の画素 shader**で、Nanite の `VisBuffer`(材質を評価しない)と比べるときは Unlit の値が対応する。Unlit で、選択 + 描画 + HZB(2 パス目)の合計は far 約 0.14 / mid 約 0.19 / near 約 0.18 ms(`-burn`)。Nanite の `DrawGeometry` は 0.33 ms(周波数の条件・解像度・streaming の有無が違い、対等ではない)。
- VG は 3 回の計測の中央値（`mesh-bench-1m-smooth`）。VG の選択 pass は、同じ設定でも回ごとに最大 2 倍動く（far の選択 0.45 / 0.96 / 1.01 ms）。差は GPU の動作状態と推定する。
- 描いた三角形は VG が far 8.5 万、mid 1.5 万、near 7.9 千。Nanite 側の三角形数は取っていない。
- **VG は Nanite の約 4〜5 倍の GPU 時間**（選択と cull だけなら約 8〜20 倍）。cull の時間は解像度にほぼ依らないので、この比較は信頼できる。
- 比較の限界: Nanite の内部解像度は 914×459、VG の計測台は **1920×1080**(時間を測る frame は Editor の Game View。2026-10-21 に `RESOLUTION` 行で確認。640×360 は撮影した画像の大きさで、時間の計測とは別。以前の「640×360」の記述は誤り)で、VG の方が画素は約 5 倍。Nanite の影（約 0.65 ms）は含めていない。Nanite は毎フレームのストリーミングの確認（`Nanite::Streaming`、約 0.085 ms）も含む。
- Nanite のシェーダーを読んで分かったこと（コードは写さない）: LOD は cluster ごとに独立に判定する。木は DAG とは別の BVH（子 4〜8）で、各ノードは「子の cluster の親の誤差の最大値」を持ち、降りる前に LOD・視錐台・HZB を判定して部分木を捨てる。直列の長さは BVH の深さ（約 6〜8 段）で、段ごとの dispatch の約 23 回より短い。Nanite 自身も、木の高さぶんの依存が小さい〜中規模のシーンで支配的になると書いている。
- **独立な細分化の判定（案 B+H、既定、2026-10-20）**: 細分化の可否を、最粗の段から順に求める（約 18〜23 段の dispatch が直列）のをやめ、全 group を 1 回の dispatch で、group ごとに独立に判定する（`VirtualGeometrySelect.compute` の `_VGIndependentCut`。方式の設定は `VirtualGeometryRenderFeature.RefineMode`）。Nanite の cluster ごとの独立な判定に当たる。
  - **整合の条件 1（変換器）**: 親の group の誤差を子の 1.25 倍以上にする（`VirtualGeometryBuilder.MinimumErrorGrowth`、`BuilderVersion` 12 以上、`VirtualGeometryMeshAsset.IndependentCutBuilderVersion`）。ヒステリシス h=0.1 で独立に判定しても、「子は細分化、親は細分化しない」の矛盾が起きない条件は、親の誤差 ≥ 子の誤差 × (1+h)/(1−h)（1.223）。ヒステリシスの状態は group 自身の前フレームの状態だけ。
  - **整合の条件 2（常駐）**: `ready(g) = (g の入力を出力する group の page がすべて常駐) ∧ (g の出力を入力に取る group がすべて ready)`。常駐が変わったときだけ、CPU が段の降順に 1 回で求め直し（`VirtualGeometryGpuPage.RefreshGroupReady`）、常駐 buffer の後半（`PageCount` 個の後ろ）に載せる（buffer の束縛は増えない）。GPU は `wants(g) ∧ ready(g)` を判定する。変換器の版が古い asset だけ、従来の段ごとの判定に戻る。
  - **確認**: 従来の方式（`-chain`）と既定で、フレームごとの選択 cluster・可視 cluster・描いた三角形が、1,439 フレーム全部で完全に一致（streaming で page が一部しか載っていない状態）。ヒステリシスなしの B（`-indep`）は、距離を揺らす区間で cut の入れ替わりが A の約 4.3 倍（359 フレーム中 299 フレームで変わる。A は 24）だが、画は A とほぼ同一（PSNR 68〜80 dB）。選択 pass の中央値（300 万三角形、交互に 3 回ずつ、GPU が同じ状態どうし）は、速い状態 0.79 → 0.31 ms（−61%）、遅い状態 0.93 → 0.41 ms（−56%）。Windows D3D12 の Player の受入は、平面（25 項目）とメッシュとも合格。EditMode 187 件合格。
  - **未確認**: WebGPU の Player。常駐が変わるたびに全 group（約 2.9 万）を再計算する CPU の費用（大きなメッシュで入れ替えが激しいときは、増分の更新にできる）。
  - 計測台のオプション: `-chain`（従来）、`-indep`（B）、`-indeph`（B+H、既定と同じ）、`-fan<N>`（group の大きさ）、`-alllevels`（段を打ち切らない）、`-video`（決まったカメラの経路を録画。`-lodlog` は録画せず、フレームごとの選択 cluster 数を `Recordings/` へ書く）。
- 示唆: VG の選択 pass（0.5〜1.5 ms）が支配的で、判定の量ではなく dispatch の直列の長さが原因（視錐台の外の group を細分化しない試験でも、時間に差が出なかった）。cluster 全体に誤差の範囲を持たせた BVH を足し、直列を 23 から 7 前後に減らす案が有力。未実施。
- **段の打ち切り（案 A の前半、2026-10-20）**: 段の削減が小さい（出力が入力の 92% を超える）段で積むのをやめ、残りを 1 つの root の group にする（`VirtualGeometryBuilder.MinimumLevelReductionPercent`、`BuilderVersion` 11）。300 万三角形（滑らか）の段数が 23 から 18 に減った（段 14 以降は 3562 → 2976 まで 9 段かけて 16% しか減らず、最後の数段は三角形数も誤差も同一だった）。描いた三角形（far 138,086、mid 20,124、near 12,064）と選択 cluster は完全に一致した。`-alllevels`（打ち切らない従来の変換）と交互に 3 回ずつ測り、GPU が同じ状態（`reset` pass が 0.04 ms 台の遅い状態、各 8 点）で比べると、階層選択の中央値は **1.45 → 1.21 ms（約 17% 減）**。mid は 1.40 / 1.36 / 1.44 → 1.28 / 1.19 / 1.22、near は 1.50 / 1.32 / 1.47 → 1.16 / 1.17 / 1.19 ms。段数の減り（約 22%）とほぼ比例する。速い状態（`reset` が 0.02 ms 未満）は各 1 点しか取れず（0.94 → 0.73 ms）、傾向だけ。

## 既知の限界

- Omni の URP 資産の差し替えは Scene を開いたときに働く。Play 中に別の Scene を開く場合は未確認。
- VG は Unity 6000.6.0f1 で検証したコードで、Omni は 6000.6.4f1。差は Play で確認する。
