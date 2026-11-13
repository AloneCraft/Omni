# 長い三角形の視点の近くを CPU で作り直す（案 B）

## 背景

- とても長い三角形（辺が 10⁵ m を超える。例: 10⁹ m の柱、500 km のケーブル）を、視点の近く（数 m）から見ると、GPU に渡す頂点の位置が float なので、ラスタの被覆が本当の三角形から外れて欠ける（D06 の段 3）。
- 2026-11-14 に案 A（Geometry Shader で画面を覆う四角形を足し、画素の側で三角形の外を捨てる）を入れた。10⁹ m を 4 m から見た差は 15% → 9.5% になったが、次の問題が残る。
  - 4 m 先の 10¹² m の柱は、見本との差が 17.0% 残る。
  - Geometry Shader の出す clip 座標の [-1, 3] が画面に当たる理由が分からない（DX12 で実測しただけ）。Vulkan は未確認。
  - Geometry Shader の無い環境（WebGPU、Metal）では効かない。
- 利用者は「Geometry Shader の方式は後で CPU 方式にする」と決め、2026-11-14 に今から始めるよう指示した。

## 現状の観察

- 新方式（face plane）の画素シェーダーは、3 頂点の値（物体座標の位置、Logical の相対位置）から、面と視線の交点を物体座標で正確に求める（`RadialFacePlane.hlsl` の `OmniFacePlaneIntersect`）。式と GPU が読む値は正しい（`FacePlaneIntersectEmulationTests`）。欠けの原因は被覆だけ。
- 小さな三角形なら、今の方式でも新方式でも正しく描ける（D06 の段 1 の短い柱、D05 の分割した三角形 `tether-tess`）。
- Scene BRG は物ごとの姿勢を Logical で持つ（`RadialSceneBatchBackend` の `m_LogicalPoseByResident`）。視点の物体座標は `FacePlaneEyeObject.TryEncode` で float×2 にできる。
- Player では、Mesh の Read/Write が無いと CPU から頂点を読めない（`RadialTerrainVegetationBackend` は、Player で読めない Mesh を飛ばす）。
- 正解の見本（`OmniReferenceTracer`）は、CPU の double で同じ物を描ける。比べる基準がある。

## 過去設計から引き継ぐ仕様

- `20261114-0130-long-triangle-near-camera-coverage.md`: 案 B の骨子（長い物の視点の近くの部分だけを、小さな Mesh として毎フレーム作る）。三角形の外を捨てる画素の判定（物体座標の経路）は残す。
- `20261113-2000-face-plane-mesh-space-precision.md`: 視点の物体座標を float×2 で渡す。
- `Docs/OmniUniversalInvariants.md`: Logical が正本。巨大な値を早く float にしない。Game View・Scene View・Player、Renderer・BRG、Depth・Shadow・Picking は同じ空間の約束を満たす。
- 新方式の SubShader が使えない環境では、今の方式が選ばれる（`OmniFacePlaneCapability`）。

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
4. 描き方（未決事項 2）: 動的 Mesh を、元の物と同じ材質で、視点に置いた行列で描く。元の物は、近くの部分も今までどおり描く（同じ面なので奥行きはほぼ同じ。面と視線の交点から奥行きを書く新方式なら一致する）。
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
| 元の物と動的 Mesh の奥行きが重なってちらつく | 新方式では同じ面から奥行きを書くので一致する。今の方式では、動的 Mesh を少し手前に置くか、元の物の近くの部分を捨てる判定を足す（結果を見て決める） |
| 三角形の多い長い物で CPU の負荷が大きい | 一覧は長い三角形だけ。平面の距離で先に絞る。負荷を測る |
| 影・Picking・Scene View との整合 | 未決事項 3。まず Game View の色と奥行きで確かめる |

## 未決事項

- [ ] 1. 対象の決め方: (a) 長い物に付ける部品（例 `OmniNearPatch`）で指定し、一覧を Editor で作って保存する（Player で Mesh を読めなくても動く）。(b) Logical の物を自動で調べる（設定が要らないが、Player では Read/Write が要り、全部の物を調べる負荷がある）。推奨は (a)。
- [ ] 2. 描く経路: まず Scene BRG の物だけか、Legacy の Renderer も同時か。
- [ ] 3. 影と Picking を最初から合わせるか、色と奥行きを先に確かめてからにするか。
- [ ] 4. 箱の大きさ R（既定 1 km）。

## 合意状態

- 2026-11-14: 利用者が「CPU 方式を今始める」と指示。この設計書を書いた（未合意）。
