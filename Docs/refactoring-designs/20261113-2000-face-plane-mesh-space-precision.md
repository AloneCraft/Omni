# 新方式（面と視線の交点）の精度を、Logical の倍率でとても長くした物でも保つ

## 背景

- 新方式（`20261113-1500-radial-face-plane-depth.md`、段階 2 で製品に入った）でも、D05 の 100 万 km の柱に近づくと縞になって崩れる（2026-11-13、利用者が Play 中の Game ビューで確認。3 台の Camera を同期して動かした）。遠くからは崩れない。1 万 km の柱はほぼ崩れない。
- 利用者の指示:
  - float を 2 つ使う方法（float×2）を前提に設計する。
  - 検証 Scene には、それでも破綻する大きさまで並べ、どこが限界かを見せる。

## 現状の観察

- 新方式は、画素で 3 頂点の値を読み、面の向き（物体座標の外積）と「Camera に最も近い頂点の Logical の相対位置」から、面までの距離 `d = n · r_nearest` を求める（`RadialFacePlane.hlsl` の `OmniFacePlaneIntersect`）。
- 頂点の Logical の相対位置は、x・y・z の 3 成分で 1 つの指数を共有する形（仮数 float3 + 指数）で作る（`RadialInject.hlsl` の `OmniRadialLogicalEyePosition` → `RadialAddExponentVectors`）。
- 100 万 km の柱（D05、Mesh は Unity の立方体 ±0.5、Logical の倍率で長さ 10⁹ m）では、最も近い頂点でも Camera から約 2.5×10⁸ m 離れている。
- 訂正（2026-11-13、実装後の撮影で確認）: 当初「指数を共有するので横方向も約 15 m 刻みに丸まる」と見積もったが、誤りだった。仮数の各成分はそれぞれ別の float なので、小さい成分（横方向の数 m）は丸められない。軸に沿った柱は面の向きもちょうど (1, 0, 0) になり、今の新方式でも面までの距離は正確。D05 で柱の側面から 0.5〜数 m の視点、利用者が示した視点から真後ろへ下がる視点（Edit Mode で撮影）では、物体座標の経路の有無で絵は変わらず、どちらも崩れない。
- 今の新方式で誤差が大きくなるのは、面の向き `n` が長さ方向の成分を持つ物（傾けた長い物）。向きの float の誤差（約 6×10⁻⁸）が、最も近い頂点までの距離の分だけ広がる（式による見積もり。傾けた 10⁹ m の柱で数十 m）。物体座標の経路はこれを直す。D06 の段 3 で確かめる。
- 利用者が Play 中に見た「近くで飛ぶ」崩れ（2026-11-13）は、Edit Mode の撮影ではまだ再現していない。原因は未特定。候補（仮説）: とても長い三角形の、画面の外の頂点を GPU が切り取るときの桁不足（輪郭の位置が飛ぶ）。面までの距離とは別の原因。
- Scene BRG は、Camera ごとの BatchID が参照する領域に、CPU が Logical の精度で求めた「物の位置 − 描画の中心」を書いている（`RadialInject.hlsl` の `OmniRadialCenterRelative` のコメント、`OMNI_BRG_SIDECAR`）。Camera ごと・物ごとに値を渡す仕組みは既にある。
- Mesh の頂点は float の物体座標（D05 の柱は ±0.5）。長さは Logical の倍率が持つ。物体座標で見れば、柱は小さな箱のまま。

## 過去設計から引き継ぐ仕様

- 新方式の決まり（段階 2）は変えない。
  - 新方式の SubShader を先頭に置き、3 頂点の値を読めない環境では今の方式へ戻る。
  - 表示・DepthOnly・DepthNormals・選択で、同じ奥行きを書く。
  - Logical の近接面を守る。
  - 俯瞰・正射影・剛体アンカーは今の方式のまま。
- 生成物を直接直さず、変換器の規則（`HlslRadialFacePlaneRewrite`）と共通の計算（`RadialFacePlane.hlsl`）を直して作り直す。
- 照らされる側の物理位置の作り（`OmniRadialShadowPhysicalPosition`）と、光の置き方（`20261113-1642-logical-far-lights.md`）は変えない。

## 目的

- 長さを Logical の倍率で持つ物（細長い箱・帯・ケーブルを小さな Mesh × 大きな倍率で作った物）は、長さによらず、近くから見ても崩れないようにする。
- 誤差の大きさを、Mesh のデータそのものの精度（float の物体座標の刻み）まで下げる。それより細かい精度は約束しない。
- 検証 Scene で限界を見せる。どの大きさ・どの作り方で崩れるかを並べる。

## 非目的

- Mesh の物体座標そのものが巨大な物（頂点が ±10⁸ m の Mesh を倍率 1 で置く物）を、Mesh の float の刻みより細かく描くこと。データにその精度が無いので、検証 Scene で限界として見せるだけにする。
- 頂点の位置・基底・面の向きをすべて float×2 にすること。データと計算が大きく増え、上の理由で目的には不要。
- 今の方式（補間）の改善。

## 提案設計

### 考え方: 物体座標で面までの距離を測る

- 面は Mesh の物体座標で作ると、頂点の値が小さいので向きも位置も正確になる（柱なら ±0.5）。
- そこへ「Camera の位置を物体座標で表した値」`e_os` を、CPU から高い精度で渡す。面までの距離を `s = n_os · (e_os − p_nearest_os)` と物体座標で測る。
  - `e_os − p_nearest_os` は、Camera が面の近くにいれば小さな値になり、正確に引ける。
  - 柱の側面（n_os = (1,0,0)）では、長さ方向（y）の大きな値が式に入らない。
- 画素の視線も物体座標へ写し（`ray_os = B⁻¹ ray`。向きだけなので float で足りる）、交点の重心座標も物体座標で求める。
  - 奥行き・照明の位置は、`x = t · ray`（Camera 相対の m）から今と同じ関数で作る。
  - `t` は物体座標でも Camera 相対でも同じ値（線形の写し）。

### float×2 を使う所（1 か所だけ）

- `e_os` を、成分ごとに float 2 つ（上位 hi と下位 lo、合わせて約 48 ビット）で渡す。
- CPU での求め方:
  1. 「物の位置 − Camera の位置」を Logical で正確に引く。
  2. 成分ごとに double へ直し、基底の逆行列を double で掛ける。
  3. hi = (float)v、lo = (float)(v − hi) に分ける。
- 画素での引き算: `(e_os_hi − p) + e_os_lo` を成分ごとに行う（Camera が頂点の近くなら、hi − p は桁落ちせずに正確に引ける）。

### 誤差の見込み（式による）

| 物の作り | 今の新方式の誤差 | 提案の誤差 |
|---|---|---|
| 小さな Mesh × 大きな倍率（D05 の柱、長さ L） | 6×10⁻⁸ × 最も近い頂点までの距離（10⁹ m の柱で約 15 m） | 6×10⁻⁸ × 面の法線方向の物体座標の大きさ × 倍率（柱の側面で 0.5 m × 6×10⁻⁸ ≈ 3×10⁻⁸ m） |
| 物体座標そのものが巨大な Mesh（頂点 ±L/2、倍率 1） | 6×10⁻⁸ × L/2 | 同じ（Mesh のデータの刻み 6×10⁻⁸ × L/2 が限界） |
| 小さな三角形の大きな Mesh（惑星の地形など） | 6×10⁻⁸ × 最も近い頂点までの距離（近くでは小さい） | `e_os` を float×2 にするので、ほぼ同じ（悪くならない） |

### 渡すデータ

- 物ごと・Camera ごとに `e_os` の hi と lo（float3 × 2）。
  - Scene BRG: Camera 別の領域に足す。
  - MaterialPropertyBlock の経路: 物ごとの値に足す。
  - DOTS: 同じ値を Camera の packet から作るか、未対応として今の新方式の計算に戻す。調べて決める。
- 頂点から画素へ: 今の `omniFacePosition`（物体座標）はそのまま使う。`omniFaceRelative`（相対位置の仮数と指数）は、物体座標の経路では使わない。

### 実装前の調査で決めたこと（2026-11-13）

- Scene BRG は、Camera の描画の中心（`SharedCameraPacket.LogicalCenter`）が変わるたびに、全 resident の「物の位置 − 中心」を Logical で引き直し、Camera 別の領域へ書く（`RadialSceneBatchBackend.Data.cs` の `TryWriteCameraRelativePosition`）。`e_os` もここで同時に作る。
  - CPU は「中心を物体座標で表した値」`c_os = B⁻¹(中心 − 物の位置)` を作る。新方式が働くのは視点が写像の中心にあるときだけなので、画素では `e_os = c_os + B⁻¹ · EyeRelative`（ほぼ 0）とする。
  - 基底 `B` は `RenderPose.Basis`（Logical の 3×3）を double にして逆に解く。
- 画素での `ray_os = B⁻¹ ray` は、行列式を直接使わない。長さ 10²⁷ m・幅 1 m の柱では、共有の指数で揃えた基底の仮数が 10⁻²⁷ 程度になり、行列式（3 つの積）が float の下限を割って 0 になるため。各列を長さで割ってから逆に解き、最後に列の長さ（指数を戻した値）で割る。
- 3 頂点のうち、物体座標で `e_os` に最も近い頂点から面までの距離を測る（Mesh の座標が大きい物でも、なるべく小さな差で測るため）。

### 選び方

- 物体座標の経路は、`e_os` が渡されている物にだけ使う（目印の値で判断する）。
- `e_os` が無い経路は、今の新方式（最も近い頂点の相対位置）のまま。後方互換のため。

## 影響範囲

- `Assets/Omni/Core/Runtime/Sharders/RadialFacePlane.hlsl`（物体座標での交点）、`RadialInject.hlsl`（`e_os` の読み出し）。
- `Assets/Omni/Core/Editor/Manager/Hlsl/HlslRadialFacePlaneRewrite.cs`（書き換え規則。必要なら）。
- 全生成物と BRG の写しの作り直し。
- Scene BRG の Camera 別の領域（`Assets/Omni/Core/Runtime/BatchRendering/`）。
- `RadialGlobalRenderSystem` の物ごとの packet（MaterialPropertyBlock の経路）。
- 選択（Picking）のピッカー `Hidden/Omni/RadialGpuPickerFacePlane` と `RadialPickingPass.hlsl`。
- 試験と検証 Scene。

## 移行手順

1. 段階 A（データ）: `e_os` を CPU で求めて渡す。シェーダーはまだ読まない。試験で値の精度を確かめる。
2. 段階 B（計算）: `RadialFacePlane.hlsl` に物体座標の経路を足す。先に生成済みの HLSL を一時的に直接書き換えて D05 で効果を確かめ（AGENTS の手順）、確かめた変更を共通の計算と変換器へ反映して作り直す。
3. 段階 C（検証 Scene）: 限界を見せる Scene を足す（下）。
4. 段階 D（文書）: D05 の説明の誤り（「長さに依らず正しい」）を直す。新方式の設計書・`KnownBehaviours.md` に限界を書く。

## テスト計画

- CPU: `e_os` の hi + lo が、Logical で求めた値と一致する（柱 10³〜10²⁷ m、Camera が側面の 1〜16 m、傾き 0°・30°。`FacePlaneEyeObjectTests`）。
  - 軸に沿った柱は 10⁻¹² 以内。
  - 傾けた柱は、Logical の逆行列の刻み（2⁻⁹⁶）× 長さの数倍以内（10¹⁸ m で約 10⁻¹¹、10²⁷ m で約 10⁻² の物体座標）。これが傾けた極端に長い柱の限界で、D06 の段 3 で見せる。
- GPU（`RadialFacePlaneDepthTests` に追加）: 小さな Mesh × 倍率 10⁹〜10²⁷ m の柱を、側面から 1 m で描き、手前の板との前後が正しい。
- 修正前に失敗すること: 10⁹ m の柱を側面 2 m で描くと、今の新方式では崩れる。
- 既存: 深度の関門（`run-radial-depth-unification-tests`）、EarthToMoon の 250〜257 秒、`RadialFacePlaneRewriteTests`、ピッカーの試験。

### 検証 Scene（利用者の指示: 破綻する大きさまで並べる）

- D05 の 3 列（歴史）は今の 4 本のまま、説明の誤りだけ直す。
- 新しい `Depth/D06_FacePlanePrecisionLimit` を足す。
  - 画面を 2 つに分ける。左は今の新方式（最も近い頂点）、右は提案（物体座標 + float×2）。Camera は同期して動く（D05 と同じ部品）。
  - 段 1「小さな Mesh × 倍率」: 柱の長さ 10⁶・10⁹・10¹²・10¹⁵・10¹⁸・10²¹・10²⁴・10²⁷ m。Logical の上限（約 4×10²⁸ m）の手前まで並べる。右がどこまで崩れないか、左はどこから崩れるかを見せる。
  - 段 2「物体座標そのものが巨大な Mesh」: 頂点 ±L/2 の Mesh を倍率 1 で置く（10⁴・10⁶・10⁸・10¹⁰ m）。左右とも、Mesh の float の刻みが見ている距離を超えるところで崩れる。ここが限界であることを見せる。
  - 段 3「傾けた柱」: 段 1 の柱を 30° 傾けたもの。物体座標の経路では崩れないことを見せる。
  - 柱ごとに、日本語と英語で見え方と理由を書く（D05 と同じ）。限界の段は、崩れる理由（Mesh の float の刻み、Logical の上限）を書く。

## リスクと対策

| リスク | 対策 |
|---|---|
| Camera ごと・物ごとのデータが増え、Scene BRG の領域と転送が大きくなる | 増えるのは物 1 個あたり 6 float。BRG の転送量を測る（`run-brg-resident-regression-tests` と性能の撮影） |
| 基底の逆行列が作れない物（倍率 0、退化） | 物体座標の経路を使わず、今の新方式へ戻す |
| 表示・深度のパス・選択で計算がずれると、Depth Priming で画素が欠ける | 同じ共通関数を全パスで使う（今の決まり）。深度の関門で確かめる |
| 物体座標の Mesh が巨大な物では効かない | 非目的として明記し、検証 Scene の段 2 で限界を見せる |

## 実装と結果（2026-11-13）

- 段階 A: `FacePlaneEyeObject`（CPU）と Scene BRG の Camera 別の領域 `_RadialGlobal_FacePlaneEyeObjectHigh/Low`（`70b6a68a4`）。
- 段階 B: `RadialFacePlane.hlsl` の `OmniFacePlaneIntersect` で、`e_os` が渡された物だけ物体座標で交点を求める。
  - 生成物・変換器は変えていない（頂点から渡す値は今のままで足りるため）。
  - 失敗した書き方: 物体座標の経路を別の関数（`inout` の構造体を受け取り、途中で `return` する）にすると、エラーは出ないのに、DX12 の BRG で全パスが黒くなった（その経路を通らなくても）。3 頂点と視線を「物体座標」か「Logical のカメラ相対」かで選び、同じ式で解く形にすると正しく描けた。原因は DXC の出力と推測（未確認）。
- 段階 C: `Depth/D06_FacePlanePrecisionLimit`（`FacePlanePrecisionLimitSceneBuilder`）。左は検証用の `Hidden/OmniVerification/FacePlaneNearestVertexLit`（製品の Lit の写しに `OMNI_FACE_PLANE_NEAREST_VERTEX` を定義し、物体座標の経路を止める。`Tools/Make-FacePlaneNearestVertexShader.py`）。
- 観測（Edit Mode、`Logs/OmniFacePlanePrecisionLimit`）:

| 段 | 段階 B の前（最も近い頂点） | 今の製品（物体座標） |
|---|---|---|
| 1. 軸に沿った柱 | 10⁶〜10¹⁸ m は正しい。10²¹ m は黒く崩れる | 10²¹ m まで正しい |
| 1. 同 10²⁴・10²⁷ m | 細い線・描かれない | 同じ |
| 2. 頂点を 10⁴・10⁶ m ずらした Mesh | 正しい | 正しい |
| 2. 同 10⁸・10¹⁰ m | 描かれない（float の刻み 8 m・1 km で太さ 0.8 m が潰れる） | 同じ |
| 3. 30° 傾けた柱 10⁶ m | 正しい | 正しい |
| 3. 同 10⁹ m 以上 | 16 m 離れると見え、4 m まで近づくと消える | 同じ |

- 奥行きの関門（`run-radial-depth-unification-tests`、2026-11-13）: 307 件合格、3 件失敗、1 件 Skip。失敗はすべて `GraphRadialContractTests`（Shader Graph の変換の約束）で、変換器 `OmniShaderGraphInjector.cs` が TerrainLit を扱うようになった変更（`991edc00b`、11-12）に試験が追いついていないもの。この設計の変更（`RadialFacePlane.hlsl`、`RadialInject.hlsl`、BRG）とは関係しない。
- 当初の目的（傾けた長い物を近くから正しく描く）は、面までの距離より前の段階（頂点の段階と推測）で崩れるため、達成していない。物体座標の経路の効果が確認できたのは、段 1 の 10²¹ m だけ。
- 段 1 の 10²⁴ m 以上と段 3 の原因は未特定。候補（推測）: 頂点で `基底 × 頂点` を float で計算すると、長さ方向の大きな値に太さが埋もれる。または、とても長い三角形を GPU が切り取るときの桁不足。

## 未決事項

- [ ] 1. DOTS（Entities Graphics）の経路の `e_os` の渡し方。
- [ ] 2. MaterialPropertyBlock の経路の Camera ごとの値の更新の仕組み（今の物ごとの packet の更新と同じ時点でよいか）。
- [ ] 3. D06 の段 2 の Mesh の作り方（生成した Mesh アセットか、実行時の Mesh か）。

## 合意状態

- 2026-11-13: 利用者が「設計を書いて」と指示。float×2 を前提にすること、検証 Scene に破綻する大きさまで並べて限界を見せることを指示。2026-11-13: 利用者がこの設計書に合意（「設計に合意する」）。未決事項 1〜3 は実装中に調べて決め、ここへ書き足す。
