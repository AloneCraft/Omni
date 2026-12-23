# 長い三角形の視点の近くを CPU で作り直す（案 B）

## 背景

- とても長い三角形（辺が 10⁵ m を超える。例: 10⁹ m の柱、500 km のケーブル）を、視点の近く（数 m）から見ると、GPU に渡す頂点の位置が float なので、ラスタの被覆が本当の三角形から外れて欠ける（D06 の段 3）。
- 2026-11-14 に案 A（Geometry Shader で画面を覆う四角形を足し、画素の側で三角形の外を捨てる）を入れた。10⁹ m を 4 m から見た差は 15% → 9.5% になったが、次の問題が残る。
  - 4 m 先の 10¹² m の柱は、見本との差が 17.0% 残る。
  - Geometry Shader の出す clip 座標の [-1, 3] が画面に当たる理由が分からない（DX12 で実測しただけ）。Vulkan は未確認。
  - Geometry Shader の無い環境（WebGPU、Metal）では効かない。
- 利用者は「Geometry Shader の方式は後で CPU 方式にする」と決め、2026-11-14 に今から始めるよう指示した。

## 現状の観察

- 交点方式（face plane）の画素シェーダーは、3 頂点の値（物体座標の位置、Logical の相対位置）から、面と視線の交点を物体座標で正確に求める（`RadialFacePlane.hlsl` の `OmniFacePlaneIntersect`）。式と GPU が読む値は正しい（`FacePlaneIntersectEmulationTests`）。欠けの原因は被覆だけ。
- 小さな三角形なら、奥行き対数補間でも交点方式でも正しく描ける（D06 の段 1 の短い柱、D05 の分割した三角形 `tether-tess`）。
- Scene BRG は物ごとの姿勢を Logical で持つ（`RadialSceneBatchBackend` の `m_LogicalPoseByResident`）。視点の物体座標は `FacePlaneEyeObject.TryEncode` で float×2 にできる。
- Player では、Mesh の Read/Write が無いと CPU から頂点を読めない（`RadialTerrainVegetationBackend` は、Player で読めない Mesh を飛ばす）。
- 正解の見本（`OmniReferenceTracer`）は、CPU の double で同じ物を描ける。比べる基準がある。

## 過去設計から引き継ぐ仕様

- `20261114-0130-long-triangle-near-camera-coverage.md`: 案 B の骨子（長い物の視点の近くの部分だけを、小さな Mesh として毎フレーム作る）。三角形の外を捨てる画素の判定（物体座標の経路）は残す。
- `20261113-2000-face-plane-mesh-space-precision.md`: 視点の物体座標を float×2 で渡す。
- `DevelopmentDocs/OmniUniversalInvariants.md`: Logical が正本。巨大な値を早く float にしない。Game View・Scene View・Player、Renderer・BRG、Depth・Shadow・Picking は同じ空間の約束を満たす。
- 交点方式の SubShader が使えない環境では、奥行き対数補間が選ばれる（`OmniFacePlaneCapability`）。

## 目的

1. 視点の近く（既定 R = 1 km の箱の中）を通る長い三角形を、CPU が double で切り出し、視点を原点にした小さな Mesh として描く。被覆は普通のラスタで足りるので、Geometry Shader に頼らない。
2. D06 の段 3 で、10⁹〜10¹⁵ m の傾けた柱を 4 m・16 m から見て、正解の見本との差が案 A 以下になる。
3. WebGPU・Metal（Geometry Shader が無い）でも、近くの長い物が欠けない。
4. 案 A の Geometry Shader を外せるようにする（外すかどうかは結果を見て決める）。

## 非目的

- 遠くの部分の見え方を変えること（元の物がそのまま描く）。
- 曲面の再分割（形はそのまま。三角形を切るだけ）。
- Virtual Geometry（VG）の物。VG は自分で分割を持つ。

## 提案設計

### 作り

1. 対象を決める（未決事項 1）: 長い三角形を持つ物を、CPU がどう知るか。
2. 長い三角形の一覧（物ごとに 1 回）: Mesh の三角形のうち、物体座標の辺の長さに基底の倍率を掛けた世界の長さが 10⁵ m を超えるものを、三角形の番号と 3 頂点（位置・法線・接線・UV）ごと保存する。Mesh か姿勢の倍率が変わった時だけ作り直す。
3. 毎フレーム・Camera ごと（`RadialGlobalRenderSystem` の Camera ごとの準備、カリングの前）:
   1. 視点の物体座標を double（必要なら Logical）で求める。
   2. 一覧の三角形ごとに、世界で視点を中心とした一辺 2R の箱と交わるかを、物体座標で調べる（基底の逆で箱を物体座標へ写し、三角形と平面の距離で先に絞る）。
   3. 交わる三角形を箱で切り（多角形のクリップ。double）、扇に三角形へ分ける。頂点の値は元の 3 頂点から重心座標で補間する。
   4. 頂点を「視点からの世界の相対位置」（double → float。大きさは R 以下）にして、Camera ごとの動的 Mesh に詰める。
4. 描き方（未決事項 2）: 動的 Mesh を、元の物と同じ材質で、視点に置いた行列で描く。元の物は、近くの部分も今までどおり描く（同じ面なので奥行きはほぼ同じ。面と視線の交点から奥行きを書く交点方式なら一致する）。
5. 影・Picking: 動的 Mesh は影を落とし、Picking では元の物として選ばれる（未決事項 3）。

### 精度

- 切り出しは double。視点の物体座標は、10¹⁵ m の柱で 2⁻⁵² × 10¹⁵ ≈ 0.2 m の刻みになる。10¹⁵ m を超える物は Logical の値で求める（`FacePlaneEyeObject` と同じ型）。
- 動的 Mesh の頂点は視点からの相対位置で、R = 1 km なら float の刻みは 0.06 mm。

### ほかの GPU の方式との比較（2026-11-14）

| 方式 | Unity 6.6 で使えるか | 欠けを直せるか | WebGPU・Metal |
|---|---|---|---|
| Mesh Shader | 使えない。Unity の公開ロードマップで「検討中」。ShaderLab に書き方が無い | 直せる見込み（GPU で視点の近くを切って小さな三角形を出せる） | WebGPU に Mesh Shader は無い |
| Compute Shader で切り出し、`DrawProcedural` で描く | 使える | 直せる見込み（切り出しを float×2 で行う必要がある） | Compute Shader はある（WebGPU・Metal とも） |
| CPU で切り出す（この設計） | 使える | 直せる（double で切る） | どこでも動く |

- Mesh Shader は、Unity が対応するまで使えないので採らない。
- Compute Shader 版は CPU 版と同じ作りを GPU へ移したもの。長い三角形が多い時の負荷では有利だが、切り出しを float×2 で書く手間と、結果を描く経路（材質・影・Picking）を自前で持つ手間がある。長い三角形は多くないと見込み、まず CPU 版で正しさを確かめ、負荷が問題なら Compute Shader 版へ移す。

## 影響範囲

- Runtime: 新しい部品（長い三角形の一覧、切り出し、動的 Mesh の描画）。`RadialGlobalRenderSystem` の Camera ごとの準備から呼ぶ。
- Scene BRG と Legacy の描画経路の両方（未決事項 2）。
- 案 A の Geometry Shader（`RadialFacePlane.hlsl`、変換器の `GeometryPragmas`）は、結果を見て外す。外すと変換器と全生成物の作り直しが要る。
- 検証: D06 の段 3、D05。

## 移行手順

1. 長い三角形の一覧と、箱による切り出しを、試験（CPU だけ）で作る。
2. D06 の段 3 で、案 A を残したまま動的 Mesh を足し、見本との差を測る。
3. 効果を確かめたら、Geometry Shader を外して同じ測定をする。差が増えなければ外す（変換器を直し、作り直す）。
4. WebGPU の Player（複製のプロジェクト）で、近くの長い物が欠けないことを撮る。

## テスト計画

- CPU の試験: 切り出した多角形の面積・頂点が、double の正解と一致する（箱の中にある三角形・はみ出す三角形・箱と交わらない三角形・倍率 10⁶〜10¹⁵）。
- GPU の撮影: D06 の段 3（10⁶〜10²¹ m）を 4 m・16 m・既定の視点から。見本との差が案 A 以下。D05・D06 の段 1・段 2・基礎の Scene が変わらない。奥行きの Gate 310 件。
- 負荷: 長い物の無い Scene で、準備の時間が増えない（一覧が空なら何もしない）。

## リスクと対策

| リスク | 対策 |
|---|---|
| Player で Mesh を読めない | 一覧を Editor で作って保存する（未決事項 1）か、読めない Mesh は警告して飛ばす |
| 元の物と動的 Mesh の奥行きが重なってちらつく | 交点方式では同じ面から奥行きを書くので一致する。奥行き対数補間では、動的 Mesh を少し手前に置くか、元の物の近くの部分を捨てる判定を足す（結果を見て決める） |
| 三角形の多い長い物で CPU の負荷が大きい | 一覧は長い三角形だけ。平面の距離で先に絞る。負荷を測る |
| 影・Picking・Scene View との整合 | 未決事項 3。まず Game View の色と奥行きで確かめる |

## 未決事項

- [x] 1. 対象の決め方（2026-11-14 に決めた: 部品 `OmniNearPatch` で持ち、LogicalTransform の Inspector にチェックボックスとして見せる。大きな倍率を入れると自動で付く。実行時に大きくした物は、Editor と開発用ビルドで警告する）: (a) 長い物に付ける部品（例 `OmniNearPatch`）で指定し、一覧を Editor で作って保存する（Player で Mesh を読めなくても動く）。(b) Logical の物を自動で調べる（設定が要らないが、Player では Read/Write が要り、全部の物を調べる負荷がある）。推奨は (a)。
- [ ] 2. 描く経路: まず Scene BRG の物だけか、Legacy の Renderer も同時か。
- [ ] 3. 影と Picking を最初から合わせるか、色と奥行きを先に確かめてからにするか。
- [x] 4. 箱の大きさ R: 既定 100 km（1 km と比べ、Geometry Shader の覆いと併用では同じ、覆いなしでは 16 m 先の 10¹² m が 12.3% → 8.7%）。

## 合意状態

- 2026-11-14: 利用者が「CPU 方式を今始める」と指示。この設計書を書いた（未合意）。

## 実装と結果（2026-11-14）

- 決めたこと（利用者）: CPU で作る。Mesh Shader は Unity が対応した時に提案する。対象は「勧めの形」= LogicalTransform の Inspector のチェックボックス（中身は別の部品 `OmniNearPatch`）。大きな倍率を入れると自動で付き、実行時に大きくした物は警告する。チェックボックスを LogicalTransform 自身に持たせない理由: 三角形の写しを全部の Logical の物が持つことになる、位置の正本に描画の都合が混ざる、ECS へ移す時に部品 1 つ → データ 1 つで素直に移せる。毎フレームの負荷はどちらでも同じ。
- 作り:
  - `OmniNearPatch`（Runtime、`[ExecuteAlways]`）: 三角形（位置・法線・接線・UV・番号・SubMesh）を Editor で写して保存する（Player で Mesh の Read/Write が無くても動く）。`Reach`（既定 100 km）、`LongEdge`（既定 10⁵ m）。
  - `OmniNearPatchSystem`: `RadialGlobalRenderSystem` の Camera ごとの準備（光の置き直しの後、culling の前）で、物ごとに長い三角形を視点の箱で切り出し、隠れた物（`HideAndDontSave`、ルートの Logical Transform を視点に置く）の Mesh に詰める。材質は元の URP の材質を写して、変換済みの対数描画用のシェーダー（`Omni/Radial/.../Lit` など）へ差し替える（Scene BRG の写しは BRG 専用なので使えない）。Patch は Scene BRG に載せない（`RadialSceneBatchRendererExclusion.IsExcluded` が `OmniNearPatch.IsPatchRenderer` を見る）。隠れた物は `FindObjectsByType` で集まらないことがあるので、描く物を集める所へ足す（`AppendNearPatchRenderers`）。元の `MeshRenderer` が無効な物は、Patch の Renderer も無効にする（視点を求められない Camera の準備でも隠す。元を隠したのに切り出した部分だけが残らない）。
  - `NearPatchClipper`: 頂点を「Mesh の座標 − 視点の物体座標（`FacePlaneEyeObject` の Logical の精度）」で持って double で切る。丸めは長さの方向にだけ入り、面の上を滑るだけ。世界の座標のまま切った最初の形では、10¹⁵ m で横へ約 0.1 m ずれて覆えなかった。double の丸め（列の長さ × 2⁻⁵²）が 1 m を超える物（約 4.5×10¹⁵ m 超）は作らない。
  - Inspector（`TransformEditor.DrawNearPatch`）: 「カメラの近くの長い三角形を作り直す」。倍率を変えた時、この物と子で長い三角形を持つ物に自動で付けて Console に知らせる。判定は `OmniNearPatchSystem.NeedsPatch`（Mesh の境界 × 基底の列の長さ。頂点は読まない）。
  - 警告: Editor と開発用ビルドで、部品の無い長い物を探し、起動してから 1 回だけまとめて警告する。1 回の描画準備で調べるのは約 0.5 ms 分だけで、一巡したら 2 秒空ける（2026-12-22。以前は 2 秒ごとに全部を 1 フレームで調べ、10 万個で 400 ms 以上止まった）。
- 結果（D06、正解の見本との差。覆いだけ → 覆い + Patch）: 4 m 先の 10⁹ m 9.5% → 8.8%、4 m 先の 10¹² m 17.0% → 9.2%、16 m 先 10¹² m 6.5% → 6.5%、16 m 先 10⁹ m 10.2% → 10.3%、既定の視点 6.3% → 6.3%。D05 5.04%・B02 0.02%・L03 8.3%・L01 14.8% は変わらない。試験 `NearPatchClipperTests` 5 件・`OmniNearPatchDetectionTests` 2 件・`OmniL10nTests` 12 件・face plane の試験・奥行きの Gate 310 件が合格。
- Geometry Shader の覆い（その時点）: 覆いを止めて Patch だけにすると、近くの視点は同じか良いが、既定の視点が 6.3% → 12.1% に悪化した。悪化は 10¹⁸ m 以上の柱で、double では切れない長さだった。
- 未確認・残り（その時点）: Scene View の Camera では Patch を作らない、選択は未対応、WebGPU は未確認。→ Scene View と選択は下の「Scene View と選択」で対応した。

## double-double にして Geometry Shader を外した（2026-11-14）

- 切り出しを double 2 つ（double-double、約 106 ビット）にした。視点の物体座標も Logical から double-double で求める（`FacePlaneEyeObject.TryEncodeDouble`。float 2 つでは 10¹⁸ m を超える物で視点の位置が長さの方向へ箱より大きくずれ、視点の近くではない所を切り出した）。箱に届かない三角形を先に落とす判定も、物体座標の法線と R で求める形にした（世界の座標と法線の丸めの積では、10¹⁸ m で面までの距離が数十 m ずれ、届く面まで落とした）。積の誤差は Dekker の分割で求める（Unity の .NET には `Math.FusedMultiplyAdd` が無い）。
- 結果: `NearPatchClipperTests` で 10⁹〜10²⁷ m の柱の視点の正面を覆う（8 件合格）。D06（覆いなし、Patch だけ）: 4 m 先 10⁹ m 8.8%、4 m 先 10¹² m 9.2%、16 m 先 10⁹ m 10.3%、16 m 先 10¹² m 6.4%、既定の視点 6.1%。すべて「覆い + Patch」と同じか良い。
- そこで Geometry Shader の覆いを外した: `RadialFacePlane.hlsl` の `OmniFacePlaneNeedsCover`・`OMNI_FACE_PLANE_COVER_GEOMETRY`、変換器の `GeometryPragmas`・`GeometryInstance` を消し、19 個を作り直した。`OmniFacePlaneCapability` は barycentrics（Direct3D 12・Vulkan）だけを見る（`IsSupported`・`Reason` の引数 `geometryShaders` は互換のために残し、見ない）。
- 確認: face plane・Patch・使える環境の試験、奥行きの Gate 310 件が合格。シェーダーのエラーなし。D05 5.04%・B02 0.02%・L03 8.3%・L01 14.8% は変わらない。
- 注意: 長い物に `OmniNearPatch` が無いと、視点の近くで被覆が欠けることがある（以前は覆いが自動で補っていた）。Inspector で大きな倍率を入れると自動で付き、付いていない物は Editor と開発用ビルドで警告する。

## Scene View と選択（2026-11-14）

- Scene View: Patch の視点を `RadialGlobalRenderSystem.TryResolveNearPatchEye` で求める。Logical の姿勢を持つ Camera はその位置、持たない Scene View・観察カメラは、描く時と同じ Logical の視点（`RadialGlobalWarpSourceRegistry` か `SceneViewContextProvider` の文脈の `TryGetCameraPosition`）。試験 `OmniNearPatchDetectionTests.SceneViewのカメラはSceneViewの論理の視点を使う`。
- 選択: GPU ピッカー（`OmniSelfCenteredRadialGpuPicker`）の候補に隠れた Patch を足し、Patch に当たった時は元の物（`OmniNearPatch` の付いた物）を選ぶ（`OmniNearPatch.TryGetPatchOwner`）。試験 `Patchは選択で元の物として扱われる`、既存の `OmniSelfCenteredRadialGpuPickerTests` 21 件が合格。
- `LogDepthSceneViewTests`（12 件）は 8 件が失敗したが、外部の実入力の応答待ちの時間切れ（実入力は利用者の許可が要るので送っていない）と、設定元の RadialCamera を持つ Scene が要る前提によるもので、この変更とは別。実入力での選択の確認は未実施。
- 残り: WebGPU の Player（barycentrics が無いので交点方式は使わない。Patch は CPU なので動く見込みだが未確認）。

## 実入力と WebGPU の確認（2026-11-14、利用者の許可を得て実施）

- 実入力での選択: D06 を開いて主 Camera を 10⁹ m の柱の 4 m 手前に置き、Scene View を合わせようとしたが、D06 の Scene View では柱が描かれない（「Logical Transform の下の Renderer 21 個が標準の材質のままなので、対数描画の画面では表示しない」）。D06 の柱は URP の材質のまま Scene BRG で描いており、Scene View の対数描画は変換済みの材質を要るため。確かめるには、Omni Manager で D06 の材質を変換する（検証の資産を変える）か、変換済みの材質で長い物を置いた別の Scene が要る。未確認。
- WebGPU: 複製のプロジェクトで D06 を WebGPU 向けにビルドし（Asteria のビルドの Scene だけを差し替え、カメラを柱の 4 m 手前に置く確かめの部品を足した。本体は変えていない）、ブラウザで開いた。Patch は作られた（部品 16、Patch 16、頂点 512、シェーダー `Omni/Radial/.../Lit` は `isSupported=True`）。交点方式は使わず奥行き対数補間が選ばれた（barycentrics が無い、想定どおり）。ただし D06 の Scene 自体が WebGPU 版で真っ黒（柱・地面とも描かれない）で、Patch の見た目は確かめられなかった。D06 は WebGPU 向けに作った Scene ではない（材質・BRG の写しが Player に入らない等と推測。未調査）。
- 気づいた点: Logical の視点を持たない Camera（見本の列など）の準備で、全部の Patch を隠す（`HideAll`）。同じフレームで後に描く Camera から見ると Patch は消えたまま。視点を持つ Camera の準備で毎回作り直すので、その Camera の絵には影響しない。

## D07 での実入力と WebGPU（2026-11-14、利用者の許可を得て実施）

呼び方（2026-11-14 に利用者が決めた。「新方式」「今の方式」「旧方式」のような相対的な呼び方は使わない）: **交点方式**（face plane。画素で面と視線の交点から奥行きを作る。Direct3D 12・Vulkan）、**奥行き対数補間**（頂点の位置を三角形の中で補間し、画素で対数の奥行きを計算して書く。2026-09-07 の 53d04f8d8 から。WebGPU・Metal など）、**奥行き線形補間**（写像後の頂点の Z を GPU が三角形の中で直線的に補間したまま使う、最初の方式。製品では使わず、検証 Scene D05 に比較用として残す）、**近傍切り出し**（`OmniNearPatch`。カメラの近くの長い三角形を CPU で切り出して小さな Mesh にする。どの環境でも働く）。

- 検証 Scene D07（`NearPatchSelectionSceneBuilder`、`Depth/D07_NearPatchSelection`）を作った。変換済みの Radial Lit の材質を直接使うので、Scene View の対数描画と WebGPU の Player でも描かれる。原点から 3.2×10⁸ m の枠に 30° 傾けた 10⁹ m の柱（近傍切り出し付き）を置き、Camera を柱の 4 m 手前に置く。
- 実入力での選択（Scene View、実際のクリック）: 最初は柱の右下（近傍切り出しの Mesh だけが覆う所）で地面が選ばれた。原因は、Logical の視点を持たない Camera（選択用の描画など）の準備で近傍切り出しの Mesh を全部隠していたこと（ピッカーは無効な Renderer を候補から外す）。隠さずに残す形に直し、柱の右下・右下の端・上は柱、柱の右の地面は地面、空いた所は選択なし、になった。
- WebGPU（複製のプロジェクトで D07 をビルド。本体は変えていない）: 最初は画面が真っ黒だった。WebGPU で交点方式の SubShader が選ばれていた。`require barycentrics`・`require geometry`・`only_renderers d3d11 vulkan`・`exclude_renderers webgpu` のどれを付けても選ばれ、`exclude_renderers` では SubShader が残ったまま中身が無くなるので何も描かれない。交点方式の SubShader の variant がすべて無いビルドでは奥行き対数補間が選ばれる（D06 の WebGPU 版で、ビルドの取り除きで消えていた時）ので、ビルドの時に Direct3D・Vulkan 以外向けの交点方式の SubShader を取り除く `OmniFacePlaneShaderStripper`（`IPreprocessShaders`）を入れた。これで WebGPU は奥行き対数補間を選び、地面と柱が描かれた。近傍切り出しの Mesh は作られて描かれる（Console の確かめ: 部品 1、Mesh 1、頂点 32）。
- 訂正: 577755d66 で「WebGPU の Player で、奥行き対数補間の SubShader が自動で選ばれることを直接確かめた」と書いたのは誤り。その Asteria の WebGPU 版では交点方式の variant がビルドの取り除きで消えていて、奥行き対数補間しか無かった。
- 残る限界（WebGPU・Metal、奥行き対数補間）: 元の長い三角形を奥行き対数補間で描くと、float の頂点のラスタの崩れで、地平線より上の画面全体が柱の色で塗られる（D06 の段 3 の 4 m の症状と同じ）。近傍切り出しはカメラの近くを正しく描き足すが、元の三角形が描く崩れた面は消さない（交点方式は画素で三角形の外を捨てるので消える）。直すには、奥行き対数補間でも元の長い三角形の崩れた画素を捨てる仕組みが要る（未設計）。
- D06 の数字の変化（既定の視点 6.06% → 4.28%）の理由は分かっていない。近傍切り出しを隠さなくした変更・`only_renderers` の指定を、それぞれ戻して撮っても値は変わらなかった。左の列（交点方式を使わない比較）と右の列（CPU の見本）まで変わり、地面の市松模様の見え方が 3 列とも違うので、撮影の条件（画像の縮小版の選ばれ方など）が変わったと推測している。この値は近傍切り出しの改善の証拠として使わない。
