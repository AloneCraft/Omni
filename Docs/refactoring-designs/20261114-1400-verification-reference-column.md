# 比べる検証 Scene に「正解の見本」の列を足す（CPU が double で描く）

## 背景

- 2026-11-14、利用者から「比較シーンで最新は右側か。本当の正解の表現と分かるようにしてほしい。最新でも限界や近似があれば本物より劣化しているはず」と指摘があった。
- 正解の作り方を 3 案から選んでもらい、「CPU で正確に描く」を選んだ。あわせて「他の Scene も本物を描いてほしい。完全一致でなく、ほぼ一致でもあったほうがいい」「視点から見た正確さなので、どれも Camera が要るならそうしてほしい」と指示があった。

## 現状の観察

- 画面を分けて比べる Scene は D05（`LongTriangleDepthVerificationSceneBuilder`）、D06（`FacePlanePrecisionLimitSceneBuilder`）、基礎 B01〜B05（`BasicsComparisonSceneBuilder`）。どれも一番右が最新（今の製品）で、正解の列は無い。
- 各列は同じ配置を別の枠に置き、同じ位置・向きの Camera で映す（`OmniVerificationMirrorCamera`）。撮影は `CaptureSplitRoutine`。
- 正しさの判断は、画面の説明文（人が書いた予想）に頼っている。D06 の段 3（10¹² m の傾けた柱を 4 m で見る）のように、正しい絵が想像しにくい場面で判断できない。
- 物の位置・向き・大きさの正本は Logical（double より広い固定小数）。GPU は float なので、遠い・大きい物では、どの方式も本物から少しずれる。

## 過去設計から引き継ぐ仕様

- 検証 Scene は生成器で作り、作り直しで GUID を変えない。
- 画面の説明は日英で、編集中にも出す。
- 背景だけが一致する画像を合格の証拠にしない。
- 製品の描画コードは変えない（見本は検証の部品だけで作る）。

## 目的

1. 各比較 Scene の一番右に「正解の見本」の列を足す。最新の列のすぐ隣に置き、ずれが比べやすいようにする。
2. 見本は、最新の列と同じ Camera（位置・向き・画角・画素数）から見た絵にする。
3. 形・前後・影は正確にする。陰影（光の当たり方）は URP Lit の式に合わせた近似とし、その旨を画面に書く。
4. 撮影のとき、最新の列と見本の差を数字と差分画像で残す。

## 非目的

- 製品の描画を変えること。
- URP の全機能（反射プローブ、GI、霧、後処理）を再現すること。使っていない Scene では差は出ない。使っている場合は「見本で再現していない」と画面に出す。

## 提案設計

### 見本の描き方（`Omni.Verification.Reference`、Verification Runtime）

- 光線追跡を CPU の double で行う。画素ごとに、Camera から光線を出し、最初に当たる面を求める。
- 精度の要: 光線は物体ごとに「その物体の Mesh の座標」へ直してから交わりを求める（根から物体まで、各段の逆変換 `S⁻¹ Rᵀ (o − t)` を順に当てる）。長さ 10¹⁸ m の柱でも、Camera の近くの側面は Mesh の座標で小さな値になり、double で正確に求まる。製品の物体座標の方式と同じ考え方を double で行う。
- 位置・向き・大きさは Logical の値をそのまま double にする（`Scalar.TryToDouble`、新しく足す `RotationScalar.TryToDouble`）。Logical を持たない子は Unity の Transform の値を使う。
- 座標は、最新の列の枠（Camera の親の根）から測る。枠が原点から遠くても、枠からの差だけで計算するので桁が落ちない。
- 陰影: URP Lit と同じ式（拡散 + GGX の鏡面、`_BaseColor`・`_BaseMap`（タイル・オフセット込み）・`_Smoothness`・`_Metallic`・放射）。光は Directional・Point・Spot（URP の距離と角度の減衰、Light の Culling Mask）。環境光は `RenderSettings.ambientProbe`。影は、影を出す光と影を落とす物について、光へ向かう光線で正確に求める。Unlit の材質は色だけ。
- 速さ: Mesh ごとに BVH を作って使い回す。複数の CPU で並列に描く。編集中は、まず 4 分の 1 の画素数で出し、続けて全画素で出す。

### 見本の列（`OmniReferenceView`）

- 標準の Unity の Camera（`RadialSwitchExcludedCamera` を付け、Logical を持たない）と、その前に置いた 1 枚の板。板に見本の絵を貼る。Layer 29 だけを映し、ほかの Camera は Layer 29 を映さない。
- 最新の列の Camera（`Source`）と枠（`SceneRoot`）を指す。Camera の位置・向き・画角・画素数が変わったら描き直す。
- 列の見出しに「正解の見本（CPU が double で描いた絵。形・前後・影は正確、陰影は URP Lit の近似）」を日英で出す。ほかの列の見出しには「最新」「古い方式」を付ける。

### 撮影

- `CaptureSplitRoutine` は、見本の列があれば、撮る画素数で見本を描き終えてから撮る。最新の列と見本の列の差（色の差が 0.1 を超える画素の割合と平均の差）を結果に出し、`<名前>-diff.png` を保存する。

## 影響範囲

- 新規: `Assets/Omni/Core/Verification/Runtime/Reference/`（追跡、見本の部品）、`Assets/Omni/Core/Verification/Editor/OmniReferenceColumn.cs`（列を足す組み立て）、試験。
- 変更: `RotationScalar`（公開の `TryToDouble` を足す。既存の動作は変えない）、D05・D06・基礎の組み立て（列を 1 つ足す）、`CaptureSplitRoutine`、README、Verification 文書。
- 製品の描画、Shader、変換器は変えない。

## 移行手順

1. `RotationScalar.TryToDouble` と試験。
2. 追跡の部品と試験（平らな面までの距離、長い傾けた柱の近くの側面が短い柱と同じ絵になること）。
3. 見本の列の部品と組み立て。D06 → D05 → 基礎の順に足し、撮影で確かめる。
4. 文書。

## テスト計画

- 追跡の試験（EditMode、GPU 不要）:
  - 板までの距離が式どおり。
  - 長さ 10¹⁸ m・30° 傾けた柱を 4 m の近さで見た絵が、長さ 1,000 m の同じ柱と同じ（近くに見える部分は同じ形のため）。
  - 枠を原点から 3.2×10⁸ m 離しても、原点の近くと同じ絵。
- 撮影: D06・D05・基礎の既定の視点で、見本の列に物が描かれ（背景だけでない）、最新の列との差が出る。

## リスクと対策

| リスク | 対策 |
|---|---|
| 陰影の近似の差が、精度の崩れと見分けにくい | 差分の判定は色の差のしきい値を大きめにし、形のずれ（物の有無）を主に見る。画面に「陰影は近似」と書く |
| 大きな Mesh（球など）で遅い | Mesh ごとの BVH、並列、編集中は粗い絵から |
| 読めない Mesh・Texture | Mesh は Editor では読める。Texture は RenderTexture を通して読む |

## 実装と結果（2026-11-14）

- 部品: `Runtime/Reference/OmniReferenceMath.cs`（double のベクトル・回転・1 段の変換）、`OmniReferenceScene.cs`（写し取り、Mesh の BVH、Texture の mip）、`OmniReferenceTracer.cs`（光線追跡と陰影）、`OmniReferenceView.cs`（列の表示）。Editor: `OmniReferenceColumn.cs`（列を足す、撮影の比較）。Core: `RotationScalar.TryToDouble`。
- 見本の板は MaterialPropertyBlock で絵を貼るので、`RadialSceneBatchRendererExclusion` を付けて Scene BRG に引き取らせない（付けないと板が白いままだった）。
- 試験 `OmniReferenceTracerTests`（4 件合格）: 傾けた板までの距離が式どおり（10⁻¹² m 以内）、10¹⁸ m の傾けた柱を 4 m で見た絵が 10⁴ m の柱と同じ、3.2×10⁸ m の枠と原点の枠で同じ絵、Logical の回転を double へ正確に出せる。
- 撮影（最新の列と見本の差。色の差 0.1 超の画素の割合）:
  - 基礎 B01〜B05: 0〜0.5%（ほぼ一致）。
  - D05 既定の視点: 5%。
  - D06 既定の視点: 17%。見本では奥の段の傾けた柱が 8 本とも見えるが、最新の列では 10⁶・10⁹ m の 2 本だけ。10⁹ m に 4 m まで近づくと 38%（柱が細く、地平線より下が欠ける）。見本があって初めて分かった劣化（`20261114-0130-long-triangle-near-camera-coverage.md` に記録）。
- 気づいた点（未調査）: B01 で、GPU の 2 列（標準・Omni）の上の枠に細かいノイズが出るが、見本には出ない。

## 未決事項

- [ ] 1. 反射プローブ・霧・後処理を使う比較 Scene を足すときの扱い（今は使っていない）。

## 合意状態

- 2026-11-14: 利用者が「CPU で正確に描く」を選び、他の Scene にも本物を、視点は Camera ごとに、と指示した。この設計で実装する。
