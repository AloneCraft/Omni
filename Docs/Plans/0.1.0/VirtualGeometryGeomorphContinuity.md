# VG geomorph の交点と継ぎ目の連続性

上位設計: [クラスタ単位への移行](VirtualGeometryNaniteMigration.md) §2.3.4、段階2・4。[共有インデックス描画](VirtualGeometryIndexedTerrain.md) ではスカートを維持する。

## 現在の作業条件

2026-10-25に一旦停止した後、ユーザーの再開指示と既存Editorでの適用・検証許可を受けた。点のE2と固定通知は共有index対応とともにAssetsへ適用し、コンパイル・importと関連ネイティブ試験を実行した。Editorは再起動していない。3階層の角を含むcut修復は参照実験の段階で、製品へ未接続。スカートを維持する。

## 同じ点の E2 係数が親 Cell に依存する問題

**Fact（修正前コードとCPU再現）**: 修正前の `PlanetLayerSource.Morph.WriteMorph` は、隅の位置を渡していても `ScreenError(view,parentKey,...)` を使っていた。このAPIは E2 の角度に親 Cell 中心の球面法線を使う。同じ位置・同じ親LODでも、左右の親の法線が違えば誤差が異なる。

半径128 m、面4の隣接Cell（L3の(3,4)と(4,4)）、同じ交点と同じカメラの合成条件で、以下を再現した。実画像の測定値ではない。

| 計算 | 左 | 右 |
|---|---:|---:|
| 修正前の E2 誤差 | 6.964033 | 3.562911 |
| 修正前の morph 係数 | 0.2007718 | 1.0000000 |
| 地表点自身の法線を使った誤差 | 5.583265 | 5.583265 |
| 修正後の morph 係数 | 0.7469170 | 0.7469170 |

**Decision（適用済み）**: LOD選択のCell誤差は変更せず、morphの隅の誤差だけを点の球面法線で評価する。`PlanetCellSelector.PointScreenError` を追加し、`SpherePoint` が既に返している隅の方向をCPUにcacheする。Cell・デモ固有の条件分岐は追加しない。

- E1と正射影の式は維持する。
- CPUの追加cacheは4隅×Vector3＝48 B/slot。GPUの頂点・record bufferは増やさない。
- cacheの初期化は追加配列の存在も検査する。旧配列だけが残るhot reloadで初期化を省略しない。
- 追加テスト4件はEditor外で成功。N=8/64、全6面の境界の48交点対を含む。元の計算での不一致も負の対照として検査した。
- 証拠: `TestResults/Geomorph/20261025-135846/point-morph-cpu-tests.txt`、統合ステージは `indexed-point-morph-cpu-tests.txt`。

**検証の限界**: Unityでのimportと共有indexのGPU頂点写像は成功し、N=64の新旧画像・N=8の容量圧迫時の動画を取得した。角の全組合せ、動画全体の泳ぎ・ポップ、スカート無しの水密性は未受入。係数の一致や単一姿勢の画像差だけで、geomorph全体の連続性が成立したとはしない。

## 3階層が集まる角の反例

**Fact（合成cut）**: 球全体を108 Cellで隙間なく覆い、すべての辺のLOD差を1以内にしたcutでも、同じ交点にL4・L3・L2を集められる。各LODの同一点の高さを説明用に `height=level [m]` とすると、現在の1段の親だけを読む規則は次になる。

| CellのLOD | 隅の係数 | 参照後の高さ |
|---|---:|---:|
| 4 | 1 | 3 m（L3の親） |
| 3（2 Cell） | 1 | 2 m（L2の親） |
| 2 | 0 | 2 m（自分） |

同じ交点に1 mの不一致が残る。高さの数値は反例を分かりやすくするための合成値であり、MoonやCosmicScaleの実画像で1 mの割れを観測したという意味ではない。診断プログラムは不一致を検出して終了コード1を返す。通常の合格テストの件数へ含めない。

証拠: `TestResults/Geomorph/20261025-135846/morph-three-level-corner-counterexample.txt`。診断ソース: `Temp/GeomorphVerification/Indexed/PlanetMorphCornerCounterexample.cs`。

**Invariant**: 辺の2:1の均しだけを根拠に、スカート無しの水密性を宣言しない。交点の高さ、辺の全頂点、cube面の境界、接地保護を確認する。

### 解決候補（未採用）

1. **交点を共有するCell間もLOD差1以内へ均す**。粗い側の子が準備済みで予算内なら粗い側を細分化する。間に合わなければ細かい側を準備済みの親へ戻す。被覆と既存の選択数上限を保つ必要がある。
2. **細かい側が、さらに親のmorph済み面を参照する**。3段以上にも対応できるが、親のmorphレコード、依存する祖先の常駐、追加の頂点読みが要る。GPU時間とメモリを比較して決める。

接地で固定したCellを粗くすることはできない。また、粗い接地Cellを勝手にさらに細分化しても既存のbit一致の約束を変える。保護された領域・生成待ち・予算上限がある場合を含め、選択数の上限（`PlanetCellDrawBudget.MaximumSelectableCells`）を破らない参照実験を先に行う。

**Guardrail**: 未解決の交点がある状態でスカートを削除しない。新しい不変条件を満たす前に、新経路やgeomorph全体の完了としない。

## オフライン参照実験と可視化（2026-10-25）

`Temp/GeomorphVerification/CornerBalance/CornerCutReference` は、同じ隅で粗い側へのmorphと細かい側のための固定が競合しないcutを作る候補を比較する。辺・角のLOD差、固定Cell、生成待ち、選択数の上限を調べ、解決不能なら未解決と報告する。製品の選択器へは未接続。

| 条件 | 108 Cellの反例に対する結果 |
|---|---|
| 粗い側の子が準備済み・予算あり | 粗い側を1回細分化、111 Cell、合成交点の不一致0 |
| 選択数の上限が108 | 細かい領域を準備済みの親へ戻し105 Cell、不一致0 |
| 粗い側の子が未準備 | 4つの子を要求し、準備済みの親で105 Cellへ。不一致0 |
| 戻す親も未準備 | 子を落とさず、未解決としてスカートを維持 |
| 細かいCellを固定、予算あり | 固定Cellを変えず周囲を細分化して120 Cell、不一致0 |
| 競合する細かい側・粗い側がともに固定 | 未解決と報告し、固定と被覆を保つ |

12件のCPU参照テストが成功した。被覆は96 bitの各面座標に対応する192 bit面積で厳密に比較し、祖先・子孫の重複も検査する。幾何oracleは、閉じたcube領域を用いて共有点と辺上の点を独立に求める。LOD94でcubeの頂点の同一性と隣接点の区別も確認した。幾何oracleはO(N²)の検証専用であり、毎frameのCPU処理へ採用するものではない。

スカート無しの条件は、単に実際のCellの角のLOD差を調べるより強い。細かい子が一部だけ可視でも、親領域が細分化されている印は隣の辺の両端へ影響するため、morphに使う隣接問い合わせの競合そのものを確認する。固定Cellのmorph=0も隣へ伝える必要がある。この候補の採用、実際の地形での水密性と負荷は未検証。

結果: `TestResults/Geomorph/20261025-135846/corner-cut-reference-tests.txt`。

### 再現画像・動画

ユーザーの視覚確認用に、実際の `PlanetCellMeshBuilder` と `PlanetCellMorph` から合成地形の頂点を出力し、z-buffer付きのオフラインラスタライザで描画した。半径128 m、N=8、高さはLOD−2 m、隅の誤差入力は10に固定して係数の競合を分離した。色はLODの識別用、ピンクの面は地形の下の検査用、スカートは見やすい濃色表示である。

- `TestResults/Geomorph/20261025-135846/CornerVisuals/corner-gap-before-after.png`: 現状の係数・スカート無し / 粗い側を細分化した参照結果。
- `CornerVisuals/corner-skirt-on-off.png`: 同じcutとカメラでスカート無し / あり。
- `CornerVisuals/corner-gap-orbit.mp4`: カメラだけを往復させた6秒・30 fps・180 frameの比較。地形とLODは固定。
- `CornerVisuals/meshes.json` と `evidence.json`: 描画した頂点、再現条件、hash、検証範囲。

**これらは合成地形のオフライン再現である。Unityの現場面の撮影、実際のMoonの隙間の大きさ、GPUの描画の検証、実fpsの測定ではない。**

## 非定数の高さと辺全体のCPU検証

実際の `PlanetCellMeshBuilder` で、帯域制限した非定数の合成高さを作り、CPUのfloat morphの後の辺の頂点を隣の三角形へ照合した。共有点のidentityは、float位置を使わない112 bitのcube領域で独立に判定する。

6ケースが成功した。N=8/64、半径128 mと月と同じ半径、接地で固定する細かいCell、cube面境界/頂点での細分化、予算が満杯のときの粗い親への復帰を含む。親誤差10（自由な点はmorph=0）と6（部分morph）をそれぞれ比較した。

N=8・半径128 mでは、解決前の最大約0.059 m（固定Cellありは約0.096 m）に対し、参照cutの最大は約0.0000051 m。全ケースの最大相対差は約0.00000692 quadだった。これは選んだ合成条件でのCPU幾何の結果であり、bit一致、製品の選択器、GPU、実際のMoonの隙間や穴率を証明しない。

証拠: `TestResults/Geomorph/20261025-135846/corner-actual-geometry-tests.txt` と `corner-geometry-offline-verification.json`。再実行は `Tools/Invoke-VgCornerGeometryOffline.ps1`。参照の12ケースとこの6ケースは、統合ステージのCPU件数とは別に数える。

### morphを無効にしたCellからの固定要求

**Fact（コード）**: 現行のLayerは接地/接地経路・親未準備・実bounds未準備のCellをmorphしないが、隣接問い合わせでは通常の同階層Cellと同じに見せている。隣がそのCellの変形前の面を参照する場合、同階層の隣も共有辺を固定しないと離れる。

**Decision（ステージ）**: 選択済みのmorph不能CellをCamera snapshotの集合へ入れ、同じ階層の問い合わせにだけ「固定が必要」と伝える。粗い祖先を参照する問い合わせには本来の階層を返し、粗い隣へ寄せる規則を消さない。問い合わせを純関数へ分け、部分morphの負の対照、固定された粗い祖先、固定集合が空の互換性を検査する。3階層の競合をこれだけで解消したとはせず、スカートとcut整合の課題は維持する。

3ケースがEditor外で成功した（`PlanetMorphCoverageTests-offline.txt`）。非定数の高さの幾何6ケースも、このステージの被覆関数を使って成功した。被覆関数と固定通知はステージ版Layerへ接続済みだが、参照cut整合は製品の選択へ未接続。実際のUnity場面で継ぎ目が解消したという確認ではない。
