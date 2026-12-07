# Asteria 夜の通りのキット（Blender）の契約

状態: 契約の案（2026-10-24 作成）。Blender 担当と Unity 担当が、この文書だけを読んで並行して作業できるように、部品・寸法・LOD・頂点・発光・動き・ファイル・受け皿・配信・検証を決める。数値の正本は次の 2 つで、食い違いは「1.3 食い違い」に表で示す。

- 目標の画の形: `Assets/Developer/Prototypes/Asteria/Blender~/street_lookdev.py`（`regular_equipment` と動くものの関数。`final5`）。
- 本番の配置: `Assets/Developer/Prototypes/Asteria/Runtime/Street/AsteriaStreetLayout.cs`（区画の始点 s = −12 m、27 区画、`WallX` = 12.5 m など。作業ツリーの版）。

関連: `DevelopmentDocs/Plans/0.1.0/AsteriaNightStreet.md`（夜の通りの計画）、`DevelopmentDocs/Plans/0.1.0/AsteriaBlenderKit.md`（都市キット）、`DevelopmentDocs/Plans/0.1.0/AsteriaContentDelivery.md`（配信）。承認済みの計画（部品はすべて Blender、C# は配置と床・発光の帯だけ、スキンメッシュを使わない、WebGPU は VO で段ごとに読む）に従う。

## 0. 位置づけ

### 事実（コードと文書で確認）
- 今の通りの設備・構造は C# の `AsteriaStreetLayout`（`StructureBay`・`PipesBay`・`MachinesBay`・`CatwalkBay`・`RailBay`・`FloorMarksBay`・`PipeBridge`）が箱と円柱から作る。頂点は `AsteriaStreetMeshBuilder` が書き、材質は `AsteriaStreetWall.mat`（`AsteriaStructure`、Kind 3・y = 6）。
- 通りの頂点の規約（`AsteriaStructurePass.hlsl` の `street` の分岐）: UV1.y（Tag）= 1 は発光（UV2.rgb = 放射輝度）、0 は面（UV2.a ≥ 1 なら UV2.rgb = 反射率・UV2.a − 1 = 粗さ、UV2.a = 0 なら材質の色）、−1 はトリムシート（UV0 がシート上、接線があれば法線マップ）、−2 は段 0 の箱（C# 専用）。床の判定は「上向き・局所 y < 0.005・|Tag| < 0.5・UV2.a < 0.5」。線光源は Tag < 0.5 の面に当たる。
- 段は積み増し（段 k = 段 0〜k の層。`AsteriaStreetLayers` が層を参照の数で登録し、支える層が無ければ登録しない）。層は 0 床・1 箱・2 線（段 0）、3 外装・4 配管・5 構造・6 橋（段 1）、7 キャットウォーク・8 機械・9 軌道・10 床の印（段 2）。段 3（目の窓・動くもの）は未実装。
- 線光源は配置の `AsteriaStreetLine` が正本で、見える帯（`EmitLine`）と光（`LightLines`）を同じ値から作る（`AsteriaStreetLayoutTests.LightLinesMatchTheVisibleBands`）。本番は 467 本、種類は `AsteriaLineLightKind`。
- 実測（`AsteriaNightStreet.md`「通りの本実装 第 1 弾」）: 段 2 の追加分は 100 m あたり 26,104 三角形（予算の提案 10,000 の 2.6 倍。うち機械 約 23,500）。チャンクの頂点の最大 7,712（上限 8,192、5,500 で切る）。
- 都市キットの流れ: `build_kit.py` → FBX（Z up を `axis_forward='-Z'`・`axis_up='Y'`・`bake_space_transform=True` で書く）・`kit.json`（SHA-256、時刻なし）→ `Invoke-BuildKit.ps1 -Verify -Reimport -Install` → `AsteriaKitImport`（`materialImportMode=None`・`useFileScale`・Mikk の接線）→ `AsteriaKitCatalogBuilder`。Blender は 5.2.2 LTS（`kit.json` の `blender`）。
- `ContentService` は `Load`・`LoadAll` だけで、読み込んだ資産の解放（参照カウント）は無い。

### 決定（この契約で決める。根拠つき）
| 項目 | 決定 | 根拠 |
|---|---|---|
| 作るもの | 設備・構造・配管・床の部材・動くもの・作業用アンドロイド・工業用の歩行機を Blender で作る。C# は配置（`AsteriaStreetLayout`）、床、建物の箱と外装（都市キットのトリムシート）、発光の帯の生成だけ | 承認済みの計画 |
| 発光の帯 | 部品に付く細長い発光（帯）はメッシュに入れず、`street_kit.json` のメタデータにする。C# が配置後に同じ値から見える帯（`EmitLine`）と線光源を作る。小さな灯（LED・輪・円盤・面）はメッシュに入れる | 「見える発光と線光源が同じ値」を構造で保つ（1 つの記録から両方を作る） |
| 段の LOD | 部品を段ごとの**積み増しの部分（piece）**に分ける（段 1 粗 → 段 2 中 → 段 3 細部）。上の段の部分は下の段の部分を置き換えない | 層の積み増しの不変条件（穴と二重描画を構造でなくす） |
| 動き | スキンを使わない。動く部分は別メッシュ、軸（ピボット）は `street_kit.json` だけが正本。動きは時刻の閉じた式（Unity） | Logical 座標 1e4 m 超でスキンが描けない。計画 |
| 材料の色 | 面の色・発光の色は頂点に焼かず、**finish（仕上げ）の番号**を UV1 に入れる。Unity が finish の表から UV1・UV2 を埋める | FBX の UV は 2 成分で、UV2 の rgba（放射輝度 > 1）を運べない |
| 東西 | 壁の部品は西の壁の向きで 1 つ作り、東の壁は Unity が鏡に写す（巻きを反転） | 目標画（`wx(s, d)`）と C# は x の鏡。回転では非対称の部品（配管の分岐ユニットの弁 ±1.5 m）の s がずれる |
| 配信 | Addressables のグループは**段ごと**（区画ごとにしない）。中身は Mesh だけ（Texture2D は通り用の帯を足したときだけ） | 部品は全区画で共有するメッシュで、区画ごとの固有のデータが無い（「8. 配信」） |
| Fab | 既定は自作。Fab 由来の形は、約款が確認できた後に限り、同じ Blender の流れ（静止姿勢・LOD・finish・この契約）を通した場合だけ使える | 承認済みの計画と `AsteriaNightStreet.md` の決定（約款が未確認のため扱わない）。ユーザーの依頼「fab で利用できそうなら使って」の条件（利用できる）は、約款の確認まで満たされない（「11. 未決定」の 1） |

### 仮説（検証で確定する）
- H1: Blender の契約座標 (x, y, z) は、上の FBX の設定で書き Unity が取り込むと、メッシュの頂点 (X, Y, Z) = (−x, z, −y) になる。Unity はこの変換を 1 か所（`AsteriaStreetKitAxes`）だけに書き、`AxisProbe`（「6.1」）の試験で確かめる。違えば Blender 側は変えず、その 1 か所だけを直す。
- H2: 段 1 の追加分は、キットに替えても 100 m あたり 30,000 以下（外装の三角形数を個別に測っていないので、合計は見積り）。

---

## 1. 部品の一覧と寸法

### 1.1 一覧

座標の枠（frame）は「3.2」。段・層は「2.1」。「区画あたり」は 24 m の区画 1 つ・両側の数。

| 名前（ファイル名） | 日本語 | 分類 | frame | 最初に入る段（層） | 区画あたり |
|---|---|---|---|---|---|
| `DuctRun` | 壁の導管 2 段とダクトの束（24 m） | 配管 | run（壁） | 1（Pipes） | 2 |
| `PipeUnit` | 配管の分岐ユニット（縦管を含む） | 配管 | wall | 1（Pipes。縦管）→ 2（Machines。継ぎ手・弁） | 6 |
| `ExpansionJoint` | 伸縮継ぎ手 | 配管 | wall | 2（Machines） | 4 |
| `StructuralColumn` | 構造柱 | 構造 | wall | 1（Structure） | 2 |
| `ArchRib` | 通りを渡るアーチ状のリブ付き梁（1 本） | 構造 | span | 1（Structure） | 1 |
| `PipeBridge` | 配管橋 | 構造 | span | 1（Bridges） | 4 / 27 |
| `PowerCabinet` | 動力の箱 | 設備 | wall | 2（Machines） | 4 |
| `VentTower` | 排熱・換気塔 | 設備 | wall | 2（Machines） | 2 |
| `CargoGate` | 貨物の積み替えゲート（床の積み替え区画の枠を含む） | 設備 | wall | 2（Machines・FloorMarks） | 2 |
| `CargoLift` | 昇降リフト | 設備 | wall | 2（Machines） | 2 |
| `ChargingDock` | 充電・待機ドック（1 基） | 設備 | wall | 2（Machines） | 8 |
| `DockBank` | ドックの列（4 基。組み立て） | 組み立て | wall | — | 2 |
| `CargoBay` | ゲート ＋ リフト（組み立て） | 組み立て | wall | — | 2 |
| `CatwalkSegment` | キャットウォークの区間（24 m） | 構造 | run（壁） | 2（Catwalk） | 2 |
| `RailBeam` | 高架の軌道の梁（24 m） | 構造 | run（span） | 2（Rail） | 1 |
| `RailBracket` | 軌道の腕木（西の壁から） | 構造 | wall | 2（Rail） | 1 |
| `WallGutter` | 壁際の縦の排水溝（24 m） | 床 | run（壁） | 2（FloorMarks） | 2 |
| `DrainTrench` | 横断排水溝 | 床 | span | 2（FloorMarks） | 1 |
| `FloorHatch` | 床の点検ハッチ | 床 | span | 2（FloorMarks） | 2 |
| `HangingArmTrack` | 吊りアームのレールと腕木（新規） | 設備 | wall | 2（Machines） | 3 / 27 |
| `DiscBot` | 円盤の清掃・点検ロボット | 動くもの | mover | 3（Movers）。ドックに止まる分は段 3 の細部 | 12 台 ＋ ドック |
| `CargoBot` | 搬送ロボット（V0〜V2 = 荷の高さ） | 動くもの | mover | 3 | 5 台 |
| `ContainerCar` | 軌道のコンテナ車（1 両） | 動くもの | mover | 3 | 1 編成 5 両 |
| `ContainerTrain` | コンテナ車の編成（組み立て） | 組み立て | mover | — | 1 |
| `Drone` | ドローン | 動くもの | mover | 3 | 6 機 |
| `HangingArm` | 吊りアーム（腕が振れる） | 動くもの | mover | 3 | 3 台 |
| `WallCrawler` | 壁を這う多脚の点検機 | 動くもの | mover（壁） | 3 | 5 台 |
| `WorkAndroid` | 作業用アンドロイド（自作。姿勢 Stand・Carry・Inspect） | アンドロイド | mover | 3 | 12 体 |
| `IndustrialWalker` | 工業用の歩行機（自作） | 歩行機 | mover | 3 | 2 体 |
| `AxisProbe` | 軸の検査用（配置しない） | 検証 | span | — | 0 |

範囲外（C# のまま）: 床（`FloorSection`）、建物の箱と外装（`BuildingBox`・`AsteriaKitFacade`）、屋上の赤い標識灯、床の誘導線・壁際の線・中央の破線、名所の塔・昇降台。

### 1.2 寸法（静止物）

記法: 壁の部品は「d = 壁の外装の面から通りへの距離、s = 部品の基準点からの北への距離、z = 床からの高さ」（m）。大きさは (d, s, z) の順。値は `street_lookdev.py`（目標画）。Unity の列は `AsteriaStreetLayout` の値で、同じなら「同」。区画内の基準点（基準点の s）は Unity の配置が正本。

**StructuralColumn**（基準点: 区画の始点 +0）

| 部材 | 大きさ (d, s, z) | 中心 d / z | Unity |
|---|---|---|---|
| 胴 | 1.2 × 0.9 × 24 | 0.75 / 12 | 同 |
| ベースプレート | 1.7 × 1.5 × 0.3 | 0.9 / 0.15 | 同 |
| 帯 5 本 | 1.4 × 1.1 × 0.12 | 0.78 / 3・8・13・18・22 | 同 |
| 前面のリブ 2 枚 | 0.35 × 0.08 × 22 | 1.5 / 11.5、s = ±0.34 | 同 |
| 柱頭 | 1.4 × 1.2 × 0.6 | 0.75 / 24 | 同 |
| 縦の線（帯） | 0.03 × 0.06 × 22 | 1.37 / 0.5〜22.5 | 同（半径 0.03、線光源 Structure） |

**ArchRib**（span。基準点: 区画の始点 +0、x = 0）: 柱頭の x = ±11.75（`WallX − ColumnDepth`）、高さ z(x) = 24 + 6 (1 − (x / 11.75)²)、14 区間。各区間に腹板（区間長 + 0.02 × s 0.30 × 0.50）、上下のフランジ（区間長 + 0.02 × s 1.0 × 0.08、法線の向きに ±0.29）、リブ板（0.09 × s 0.88 × 0.50）。柱頭の節 1.4 × 1.4 × 0.6（x = ±11.75、z = 24）。下面の帯（法線の逆へ 0.36、目標画 0.06 × 0.05、Unity 半径 0.03 の角柱、**発光だけ**・線光源にしない）。Unity と同じ。

**PipeBridge**（span。基準点: 橋の中心 s）: 主管 半径 0.9、z = 22、x = −15.5〜15.5（Unity。目標画 −17〜17）。副管 半径 0.5、s + 2.2、z = 22.6。光の輪 7 本 半径 0.95・幅 0.12、x = −12 + 4k（k = 0〜6）。帯: s − 0.92、z = 22、x = −15.5〜15.5、半径 0.03、線光源 Structure（Unity は法線を下向き）。

**DuctRun**（run、壁。基準点: 区画の始点、長さ 24 m を s = 0〜24 に作る）: 導管 2 本 半径 0.22、d = 0.15、z = 4.6・8.8。帯 2 本 d = 0.38、z = 4.6（青）・8.8（橙）、半径 0.025、線光源 WallPipe。ダクト 3 本 半径 0.5、d = 0.7、z = 12.5・16・19.5。

**PipeUnit**（基準点: 区画の +4・+12・+20）

| 部材 | 寸法 | 段 |
|---|---|---|
| 縦管 | 半径 0.14、d = 0.15、z = 0〜26 | 1 |
| 縦管の帯 | 0.03 × 0.03、d = 0.30、z = 0〜26（青、発光だけ） | 1 |
| T 継ぎ手 2 個 | 0.62 の立方体、d = 0.15、z = 4.6・8.8 | 2 |
| 弁の胴 2 個 | 半径 0.30・長さ 0.55（s 向き）、d = 0.15、下は s + 1.5（z 4.6）、上は s − 1.5（z 8.8） | 2 |
| フランジ 4 枚 | 半径 0.34・厚さ 0.08（s 向き）、s = ±0.42 | 3 |
| 弁の軸 2 本 | 半径 0.09、弁の z + 0.15〜+0.85 | 3 |
| ハンドル 2 枚 | 半径 0.28、厚さ 0.04、弁の z + 0.88〜+0.92 | 3 |
| 状態灯 2 個 | 0.06 の立方体、d = 0.40、弁の z + 0.45、下は橙・上は青（メッシュの灯） | 3 |

**ExpansionJoint**（基準点: 区画の +8・+16）: 蛇腹 半径 0.27・長さ 0.7（s 向き）、d = 0.15、z = 4.6・8.8（段 2）。リング 4 本 × 2 段 半径 0.31・長さ 0.05、s = −0.27 + 0.18k（段 3）。Unity と同じ。

**PowerCabinet**（基準点: 区画の +2・+22）

| 部材 | 大きさ (d, s, z) / 位置 | Unity |
|---|---|---|
| 箱 | 1.2 × 1.8 × 2.2、d = 0.6〜1.8 | 同 |
| 蓋 | 1.3 × 1.9 × 0.08、z = 2.2〜2.28 | 同 |
| 扇風口 | 半径 0.32、厚さ 0.06、前面 d = 1.8〜1.86、z = 1.32 | 同（8 角） |
| 状態灯 3 個 | 0.02 × 0.06 × 0.04、d = 1.81、z = 2.0、s = −0.7・−0.58・−0.46（青・青・橙） | 同 |
| 横の管 | 半径 0.09、z = 0〜2.2、d = 1.2、s = +1.02 | **無い** |
| 横の管の帯 | 0.02 × 0.02 × 1.98、s = +1.11（青） | **無い** |

**VentTower**（基準点: 区画の +12）: 胴 1.5 × 2.4 × 4.2（d 0〜1.5、z 26〜30.2）。中の発光の面 0.05 × 2.0 × 3.4（d = 1.52、橙 × 0.9。メッシュの灯）。ルーバー 8 枚 0.34 × 2.1 × 0.05（d = 1.66、z = 26.5 + 0.45k、通りへ 35° 傾ける）。蓋 1.7 × 2.6 × 0.2（z 30.2〜30.4）。排気筒 2 本 半径 0.38・高さ 1.8（d = 0.95、s = ±0.65、z 30.4〜32.2）。筒の縁の輪 半径 0.405・高さ 0.06（z 32.14〜32.2、橙）。Unity と同じ。

**CargoGate**（基準点: ゲートの中心。西は区画の +6.9、東は +14.9）

| 部材 | 大きさ (d, s, z) / 位置 |
|---|---|
| 奥の板 | 0.05 × 4.0 × 3.0、d = 0.03 |
| 柱 2 本 | 0.7 × 0.35 × 3.4、d = 0.35、s = ±2.175 |
| まぐさ | 0.7 × 4.7 × 0.4、z = 3.0〜3.4 |
| 巻き上げ扉の板 5 枚 | 0.08 × 3.9 × 0.17、d = 0.12、z 中心 = 2.9 − 0.2k |
| 受け台 ＋ 天板 | 2.4 × 1.8 × 0.45 ＋ 2.4 × 1.8 × 0.04、d = 2.1 |
| 貨物 | 1.2 × 1.2 × 0.8、d = 2.1、z = 0.49〜1.29 |
| 帯（すべて発光だけ） | 柱の縁 2 本（d 0.715、s ±2.0、z 0〜3、橙）、まぐさ（d 0.715、z 3.2、長さ 4.6、青）、扉の線（d 0.17、z 1.95、長さ 3.9、橙）、受け台の縁 2 本（z 0.495、s ±0.9、d 0.9〜3.3、青）、貨物の線（d 1.49、z 1.15、長さ 0.6、橙）、床の積み替え区画の枠 3 本（平ら、幅 0.1、前の線 d = 4.7・s ±2.3、横の線 s = ±2.3・d 0.9〜4.7、橙。層は FloorMarks） |

**CargoLift**（基準点: リフトの中心。ゲートの中心 + 3.7）: レール 2 本 0.24 × 0.24 × 11（d = 0.62、s = ±0.9）、ケーブル 2 本 半径 0.03（d = 1.45、s = ±0.7、z 2.5〜11）、駆動部 0.7 × 2.3 × 0.5（d = 0.6、z 11〜11.5）、台 1.5 × 2.0 × 0.14（d = 1.45、z 2.33〜2.47）、貨物 1.0 × 1.2 × 0.8（d = 1.4、z 2.47〜3.27）。帯（発光だけ）: レールの線 2 本（d 0.75、z 0〜11、青）、駆動部の線（d 0.96、z 11.25、長さ 2.1、青）、台の縁（d 2.215、z 2.4、長さ 1.9、橙）。Unity と同じ。

**ChargingDock**（基準点: ドックの中心。幅 1.5・奥行 1.15・高さ 0.9、板厚 0.07）: 奥の板 0.04 × 1.5 × 0.9、天板 1.15 × 1.5 × 0.07（z 0.865〜0.935）、側板 2 枚 1.15 × 0.07 × 0.9（s ±0.715）、床の円 半径 0.5・厚さ 0.02（d = 0.62、z 0.001〜0.021、青 × 0.55。メッシュの灯）、天井の面の光 1.0 × 1.25 × 0.02（d = 0.625、z = 0.85、青 × 0.2。メッシュの灯）、給電の管 半径 0.05（d = 0.30、z 0.97〜4.67）。帯（発光だけ）: 縁 2 本（d 1.162、s ±0.70、z 0.03〜0.87、半径 0.0175）、上の縁（z 0.84、長さ 1.4）、床の縁（z 0.008、長さ 1.4）、給電口（d 0.05、z 0.45、長さ 0.5、橙）、管の線（d 0.355、z 0.97〜4.67）。止まる円盤の置き場（anchor）: d = 0.62、z = 0.03、前を通りへ。

**DockBank**（組み立て）: `ChargingDock` を s = 0.9 + 1.8k（k = 0〜3）に 4 基。列の始点は西 区画の +12.4、東 +4.4。円盤は (k + m) mod 4 ≠ 3 のときだけ止まる（m = 区画の番号）。**CargoBay**（組み立て）: 枠の始点（西 +4.4、東 +12.4）から `CargoGate` を +2.5、`CargoLift` を +6.2。

**CatwalkSegment**（run、壁、24 m）: 床板 1.6 × 24 × 0.12（d 0.25〜1.85、z 6.34〜6.46。段 2）。縁の帯（d 1.83、z 6.38、半径 0.025、橙、線光源 CatwalkEdge。段 2）。手すり 0.04 × 24 × 0.04（d 1.83、z 7.4）と支柱 0.04 × 0.04 × 1.0（z 6.4〜7.4、**s = 1.2 + 2.4k の 10 本**）（段 3）。

**RailBeam**（run、span、24 m）: 梁 2.2 × 24 × 1.2（x 中心 −6.5、z 15.4〜16.6。Unity。目標画は x = −4.5）。帯（梁の東の面 x = −5.38、z = 15.6、法線 +x、半径 0.03、青、線光源 WallPipe）。段 3: 梁の上のレール 2 本 0.15 × 24 × 0.12（x = −7.1・−5.9、z 16.6〜16.72）。

**RailBracket**（西の壁だけ。基準点: 区画の +6）: 0.9 高 × 0.8（s）、d = 0〜4.9（x −12.5〜−7.6）、z 16.55〜17.45（Unity。目標画は x −13.0〜−4.5）。

**WallGutter**（run、壁）: 0.35 × 24 × 0.012、d = 0.35（Unity。目標画は d = 1.35）。段 3 の格子は作らない。
**DrainTrench**（span。基準点: 区画の +0）: 溝 22 × 0.5 × 0.012（段 2）。格子 27 本 0.1 × 0.46 × 0.02、x = −10.6 + 0.8k（段 3）。
**FloorHatch**（span。基準点: x = ±5.6、区画の +12）: 枠 1.5 × 1.5 × 0.014（段 3）、板 1.3 × 1.3 × 0.024（段 2）、取っ手 0.5 × 0.1 × 0.03（段 3）、状態の光 1.2 × 0.03 × 0.01（s − 0.68、青、メッシュの灯。段 3）。

**HangingArmTrack**（新規。区画 3・6・9 の +20）: レール 0.3 × 4.0 × 0.3（d = 1.5、z 13.75〜14.05）、腕木 2 本 1.5 × 0.2 × 0.3（d 0〜1.5、s = ±1.6、z 13.75〜14.05）。吊りアームのつり元（z = 13.75）。

### 1.3 食い違い（目標画と本番の配置）

| # | 項目 | 目標画（`street_lookdev.py`） | 本番（`AsteriaStreetLayout`） | この契約 |
|---|---|---|---|---|
| 1 | 区画の始点・数 | −24 m、22 区画 | −12 m、27 区画 | 本番（根拠は Layout のコメント: 昇降台の上にアーチを通さない） |
| 2 | 軌道の x | −4.5 | −6.5 | 本番（昇降台の柱と重ねない） |
| 3 | 配管橋の s・z | 60・132・228・324、z 22/20 交互 | 72・144・240・336、z 22 | 本番（区画内の位置 +12 は同じ） |
| 4 | 配管橋の長さ | 34 m（2·EDGE + 10） | 31 m（2·(WallX + 3)） | 本番 |
| 5 | 壁際の縦の排水溝 | d = 1.35（x ±11.15、壁際の線の内側） | d = 0.35（x ±12.15、線の外側） | 本番。要確認（「11」の 7） |
| 6 | キャットウォークの支柱の間隔 | 2.5 m（通り全体の通し番号） | 無し（段 3 へ回した） | 2.4 m（24 m の区間で割り切れる） |
| 7 | 円盤の形 | 胴 半径 0.45（z 0.04〜0.20）、縁の光の輪、上の暗い円 半径 0.30、センサー、ブラシ 2 個 | 12 角柱 半径 0.45（z 0.03〜0.21）と上の灯 半径 0.12 | 目標画（`DiscBot`）。止まる円盤も同じ部品 |
| 8 | 青の色 | (0.20, 0.80, 1.00) | (0.18, 0.78, 1.00) | 本番（`AsteriaStreetLayout.Cyan`） |
| 9 | 発光の強さ | 18（青・橙）、22（流れ）、40（白）、25（赤・目） | 色 × 12（`RadianceScale`） | 本番。白・目は × 12（較正は未決定） |
| 10 | 動力の箱の横の管と帯 | ある | 無い | 目標画（段 3 に入れる） |
| 11 | 動力の箱の状態灯の並び（東の壁） | 回転（s = +0.46〜+0.70） | 鏡（西と同じ s） | 鏡（東西の規則に従う） |
| 12 | 円柱の角数 | 12〜32 | 6〜12 | 段の予算から部品ごとに決める（「2.2」） |
| 13 | 貨物（crate）の反射率 | 色 (0.35, 0.22, 0.06)・金属度 0.3 | 色 × 0.7（他の塗りの式は 色 × (1 − 金属度) × 1.5 で、式なら × 1.05） | 本番の値をそのまま正本にする（目視で合わせた値） |
| 14 | 壁を這う点検機の高さ | z = 20（ダクトの束の上端 z 20 と重なる。目標画でも同じ） | 未配置 | **z = 22**（ダクトと重ねない。要確認） |
| 15 | 吊りアームのつり元 | 天井のレールの記述はあるが形が無い | 未配置 | `HangingArmTrack` を足す |
| 16 | 軌道の腕木 | x −13.0〜−4.5（壁の中へ 0.5 m） | x −12.5〜−7.6 | 本番 |
| 17 | 軌道の線の区切り | — | 床の始点 −26 m から 24 m ごと（29 本）。梁は区画の境で切る | 梁の区画に合わせる（27 本。総延長は同じ） |
| 18 | 導管の線の終わり | — | 612〜636 ＋ 636〜640 の 2 本（端の 4 m） | 端の区画を 28 m に伸ばした 1 本 |
| 19 | キャットウォークの縁の線の終わり | — | 636 m で止まる（床板は 640 m まで） | 床板と同じ 640 m まで |
| 20 | アーチの下面の帯の断面 | 0.06 × 0.05 | 半径 0.03（0.06 × 0.06） | 本番 |
| 21 | 配管橋の帯の法線 | 主管の横（s − 0.92） | 下向き | 本番 |
| 22 | 光の流れ（明暗の縞） | `e_*_flow_*`（周期 4〜14 m） | 無し（一様） | メタデータに `flow` を残すが Unity は一様（「4」） |
| 23 | 搬送ロボットの前の灯 | 2 個（0.28 m） | 未配置 | 1 本の帯（x −0.64〜0.64）にする（線光源 1 本と見える帯を同じ値にするため） |
| 24 | 歩行の障害物（動力の箱） | — | d 0〜1.8（`WalkSolids`） | 形は d 1.86（扇風口）まで。歩行の余白 0.5 m の内なので値は変えない |

### 1.4 動くもの・アンドロイド・歩行機の寸法（自作）

座標は mover の枠（「3.2」: x = 右、y = 前、z = 上、原点 = 接地の中心）。目標画の関数は前が −y なので、y の符号を反転して写す。

| 部品 | 主要寸法（契約座標） | 動く部分 |
|---|---|---|
| `DiscBot` | 胴 半径 0.45（z 0.04〜0.20）、縁の輪 半径 0.455・z 0.0775〜0.1025（青）、上の円 半径 0.30（z 0.20〜0.24、暗）、センサー 半径 0.08（y +0.15、z 0.22〜0.32、目の色）、ブラシ 2 個 半径 0.10（x ±0.30、y +0.33、z 0.03〜0.05、橙）。外形 0.91 × 0.91 × 0.32 | 本体だけ（ブラシは回さない） |
| `CargoBot` V0・V1・V2 | 台 1.5 × 2.4 × 0.32（z 0.06〜0.38）、裾 1.56 × 2.46 × 0.06（z 0.04〜0.10）、横の帯 2 本（x ±0.76、z 0.26、長さ 2.2、青、発光だけ）、前の灯の帯（y +1.22、z 0.28、x −0.64〜0.64、白、**線光源 Mover**）、下面の光 1.2 × 2.0 × 0.02（z 0.02〜0.04、青 × 0.55）、荷 1.3 × 2.1 × h（z 0.38〜0.38 + h、h = 0.9・1.15・1.4、finish は V0・V2 が crate、V1 が metal）、札の帯（x 0.66、y −0.6、z 0.38 + 0.8h、長さ 0.4、橙） | 本体だけ |
| `ContainerCar` | 原点 = 梁の上面の中心（通りの局所 z = 16.6）。台車 2 個 2.0 × 1.2 × 0.1（z 0〜0.1、y = ±3.0）、箱 2.6 × 9.0 × 2.6（z 0.1〜2.7）、横の帯 2 本（x ±1.31、z 0.3、長さ 8.6、橙。通りの側 x = +1.31 だけ線光源 Mover、反対は発光だけ） | 本体だけ。編成は 5 両・ピッチ 9.5 m（`ContainerTrain`） |
| `Drone` | 原点 = 胴の中心（飛ぶ）。胴 3 × 5 × 1、ローター 4 枚 半径 0.9・厚さ 0.12（x ±2.0、y ±2.2、z 0.3、羽根の形を持つ静止の円）、輪 半径 0.95・z 0.38（青）、標識灯 0.3 × 0.3 × 0.15（y +2.4、z 0.3、赤）、腹の光 1.6 × 3.0 × 0.03（z −0.52、白）。一様の拡大 1.0〜1.6 を許す | 本体だけ（ローターは回さない） |
| `HangingArm` | 原点 = 台車の上面の中心（つり元 z = 13.75 に付く）。台車 1.0 × 1.4 × 0.5（z −0.5〜0）。腕（`Swing`）: 旋回台 半径 0.35（z −1.0〜−0.5）、上腕 0.32 × 0.32 × 2.4（y +0.4、z −3.4〜−1.0）、肘 半径 0.24・長さ 0.45（x 向き、y +0.4、z −3.4）、前腕 0.24 × 2.16 × 0.24（y 中心 +1.48、z −3.4）、手首 半径 0.14・長さ 0.4（y +2.56、z −3.6）、火花 0.06 の立方体（y +2.56、z −3.85、白、メッシュの灯）。腕の長さ 2.4（目標画の配置値） | `Swing`: 軸 (0, 0, −0.5)、向き z、±35°・周期 7 秒 |
| `WallCrawler` | 原点 = 壁との接点の中心、z = 壁の法線（通りへ）、y = 前（壁に沿う）。胴 半径 0.55・z 0.20〜0.50、背 半径 0.35（y −0.1、z 0.46〜0.64）、目 4 個 0.05 × 0.03 × 0.04（x −0.12 + 0.08k、y +0.52、z 0.42、赤）、脚 8 本 半径 0.025・長さ 0.9（胴から半径 1.05 の足へ）、足 8 個 0.06 の立方体（半径 1.05、z 0.02〜0.08、青）。外形 半径 1.08 × z 0.64 | 本体だけ |
| `WorkAndroid` Stand・Carry・Inspect | 身長 1.87（アンテナの灯の上端）。足 0.10 × 0.22 × 0.06（x ±0.10）、すね 半径 0.05（z 0.03〜0.45）、もも 半径 0.06（z 0.45〜0.87）、腰 0.34 × 0.22 × 0.16（z 0.84〜1.00）、胴 0.42 × 0.26 × 0.46（z 0.99〜1.45）、胸板 0.30 × 0.04 × 0.18（y +0.14）、胸の核 0.10 × 0.02 × 0.04（y +0.165、z 1.30、青）、首 半径 0.05（z 1.42〜1.52）、頭 半径 0.12・高さ 0.22（z 1.47〜1.69）、目の帯 0.18 × 0.03 × 0.045（y +0.115、z 1.60、目の色）、アンテナ 半径 0.008（x 0.07、y −0.03、z 1.68〜1.86）と赤い灯 0.025、背の箱 0.30 × 0.14 × 0.34（y −0.19、z 1.09〜1.43）と縦の帯（x 0.16、長さ 0.26、青、メッシュの灯）、肩 半径 0.08（x ±0.25、z 1.42）、肩当て 0.14 × 0.24 × 0.05、腕 半径 0.045・長さ 0.52。Carry は荷 0.46 × 0.34 × 0.30（y +0.36、z 0.90〜1.20）と荷の帯（y +0.535、z 1.10、長さ 0.30、橙）で腕を前へ。Inspect は胴を前へ 25° 傾け、片腕を前へ伸ばす（外形 0.7 × 0.9 × 1.9 以内）。知能の低い作業機械として、顔・人の衣服の意匠は付けない | 本体だけ（向きの揺れ） |
| `IndustrialWalker` | 高さ 3.7、外形 2.4（x）× 2.8（y）。脚（`Legs`、静止）: 逆関節の 2 脚、股 z = 1.9・x ±0.7、足の板 0.8 × 1.1（x ±0.8）。胴（`Torso`）: 操縦室の箱 約 1.8 × 1.6 × 1.3（z 1.9〜3.2）、前の目の帯（y +0.8、z 2.8、長さ 1.4、青、メッシュの灯）、センサーの柱（z 3.7 まで）と赤い灯、左腕（挟む爪）、右腕（工具と白い先端）、背の動力の箱（橙の排熱の灯）。塗りは工業の黄（`industrial`）と暗い金属 | `Torso`: 軸 (0, 0, 1.9)、向き z、±15°・周期 14 秒 |

---

## 2. LOD と段

### 2.1 原則

- 部品は段ごとの**部分（piece）**を持つ: `T1`（段 1 で足す粗い形）・`T2`（段 2 で足す中の形）・`T3`（段 3 の目の窓で足す細部）。段 k の見た目 = T1 〜 Tk の和。上の段の部分は下の段の部分を**置き換えない**（削らない・覆わない）。
- 上の段の部分は、下の段の部分の面と**同じ平面に重ねない**（1 mm 以内の同一平面の面を作らない。z-fighting の防止）。下の段の立体に食い込むのはよい（不透明なので隠れる）。
- 部分が無い段は書き出さない（空のメッシュを作らない）。
- 動くもの（mover）は段の積み増しではなく、個体ごとの LOD: `Shape`（目の窓の中）、`Far`（窓の外の段 3）、`Glow`（段 2。発光の部分だけ。計画の「段 2 では灯りだけ、段 3 で形を出す」）。個体の LOD の切り替えは同じ変換のメッシュの差し替えなので、登録してから外す順を守る（Unity）。

部分 → 層の写像（Unity の `AsteriaStreetLayer`。**新しい層 3 つ**を足す）:

| 部分 | 層 | 支える層 |
|---|---|---|
| 段 1 の部品の T1 | `Pipes`（DuctRun・PipeUnit）、`Structure`（StructuralColumn・ArchRib）、`Bridges`（PipeBridge） | 既存のまま（Boxes） |
| 段 1 の部品の T2 | **`Fittings`（新規、段 2）** | Pipes・Structure・Bridges |
| 段 2 の部品の T2 | `Machines`・`Catwalk`・`Rail`・`FloorMarks`（「1.1」の表） | 既存のまま |
| すべての T3 | **`Detail`（新規、段 3、目の窓）** | 部品の T1 / T2 の層 |
| 動くもの | **`Movers`（新規、段 3）**。`Glow` は段 2 から（`Movers` の層を段 2 で入れるか、`MoverGlow` を分けるかは Unity 担当が決める） | Floor（壁の点検機は Facade、軌道のコンテナは Rail、吊りアームは Machines） |

帯（発光のメタデータ）は、それぞれ `tier` と `layer` を持ち、同じ層のメッシュと一緒に作る（「4」）。

目の窓: 目のいる区画 m_e と前後 2 区画の計 5 区画（120 m。目から窓の端まで 48〜72 m、平均約 60 m）。窓の中の区画の T3 と、窓の中の動くものの `Shape` だけを作る。窓を区画単位にするのは、項目（区画 × 側 × 層）単位で作り・捨てるため。

### 2.2 三角形の上限

段の予算（`AsteriaNightStreet.md` の E4 の設計の 6）: 段 1 の追加分 100 m あたり 30,000、**段 2 の追加分 100 m あたり 10,000**、段 3 の窓の手続きメッシュ 30,000、1 チャンク 8,192 頂点。100 m = 24 m の区画 4.167 個。

下の上限は部品 1 個の三角形数（`street_kit.json` の `caps` に入れ、検証で照合する）。帯の三角形は Unity の `EmitLine` の規則で数える: 角柱は (4 ⌈L / 8⌉ + 2) × 2（L ≤ 8 m で 12、24 m で 28）、平らな帯は 2 ⌈L / 8⌉。

| 部品 | T1 | T2 | T3 | 区画あたりの数 |
|---|---|---|---|---|
| DuctRun | 450 | — | 240 | 2 |
| PipeUnit | 96 | 60 | 160 | 6 |
| ExpansionJoint | — | 32 | 120 | 4 |
| StructuralColumn | 60 | 72（帯・リブ） | 150 | 2 |
| ArchRib | 560 | 140（リブ板） | 200 | 1 |
| PipeBridge | 820 | 120 | 80 | 0.148 |
| PowerCabinet | — | 40 | 120 | 4 |
| VentTower | — | 130 | 150 | 2 |
| CargoGate | — | 80 | 200 | 2 |
| CargoLift | — | 60 | 150 | 2 |
| ChargingDock | — | 36 | 40 | 8 |
| CatwalkSegment | — | 30 | 200 | 2 |
| RailBeam | — | 30 | 40 | 1 |
| RailBracket | — | 12 | 30 | 1 |
| WallGutter | — | 20 | — | 2 |
| DrainTrench | — | 12 | 80 | 1 |
| FloorHatch | — | 12 | 40 | 2 |
| HangingArmTrack | — | 24 | 40 | 0.111 |
| 止まる円盤（DiscBot の `Far`） | — | — | 80 | 6（8 基の 3/4） |

区画あたりの合計（両側）:
- **段 2 の追加分**: 部品の T2 = 1,959、段 2 の帯 = 260（ゲートの柱の縁 2・まぐさ・扉の線・リフトのレールの線 2・駆動部・台の縁 の 8 本 × 12 × 2 側 = 192、キャットウォークの縁 28 × 2 = 56、積み替え区画の枠 6 本 × 2 = 12）。計 **2,219 / 区画 = 100 m あたり 9,246（予算 10,000 の 92%）**。ドックの縁・受け台の縁・貨物の線・給電口・管の線は段 3（0.03 m 前後で、段 2 の距離 62 m 以上では 0.4 画素以下）。
- **段 1 の追加分（キットの分）**: T1 = 2,277 / 区画 = 100 m あたり 9,488、帯（導管の線・縦管の線・柱の線・アーチの 14 本・橋）約 1,700。外装（C#）と合わせて 30,000 以下の見込み（**仮説 H2**。外装だけの三角形数は測っていないので、置き換えた後に測る）。
- **段 3 の窓**: T3 ＋ 止まる円盤 ＋ 段 3 の帯（約 300）= 5,646 / 区画 × 5 区画 = **28,230（予算 30,000）**。
- 動くもの（窓の中は `Shape`、外は `Far`）: `Shape` の上限 DiscBot 600、CargoBot 1,200、ContainerCar 800、Drone 1,500、HangingArm 1,500、WallCrawler 1,200、WorkAndroid 3,000、IndustrialWalker 12,000（計画の上限: アンドロイド 8,000、メック 30,000、その他 3,000 の内）。`Far` は `Shape` の 10% 以下、`Glow` は 200 以下。
- 目の高さの合計（段 0〜2 を新しい予算で約 194,000、窓 28,210、動くものが全部 `Shape` でも 96,700）は 600,000 の内。

### 2.3 頂点の上限
- 部分 1 つ（1 メッシュ）の頂点は 2,500 以下。
- Unity の項目（層 × 区画 × 側 × まとまり）の頂点の和は 2,600 以下（チャンクを 5,500 で切るので、チャンクは 8,192 を超えない）。T3 は 1 区画の片側で 2,600 を超えうるので、Unity は部品のまとまりごとに項目を分ける。

---

## 3. 頂点の規約

### 3.1 座標系と単位
- 単位はメートル。Blender のシーンの単位の倍率は 1.0。FBX の書き出しは `build_kit.py` の `export_variant` と同じ設定（`axis_forward='-Z'`、`axis_up='Y'`、`global_scale=1.0`、`apply_unit_scale=True`、`apply_scale_options='FBX_SCALE_NONE'`、`bake_space_transform=True`、`use_mesh_modifiers=False`、`add_leaf_bones=False`、`bake_anim=False`、`path_mode='STRIP'`、`embed_textures=False`）。ただし `mesh_smooth_type='OFF'`（分割の法線をそのまま書く。「3.5」）。
- **契約座標** = Blender の座標 (x, y, z)、z が上。`street_kit.json` のすべての座標（境界・帯の端点・軸・anchor・歩行の箱）は契約座標で書く。
- Unity の局所座標（通りの局所: X = 東、Y = 上、S = 北）へは (x, z, y) で写す（右手系 → 左手系の見た目を保つ写像）。
- FBX の取り込み後の頂点から契約座標へ戻す変換は、Unity の `AsteriaStreetKitAxes.ImportedToContract` の 1 か所だけ。仮説 H1 は (x, y, z) = (−X, −Z, Y)。`AxisProbe` の試験で確定する。

### 3.2 原点と枠（frame）

| frame | 原点 | x | y | z | Unity の置き方 |
|---|---|---|---|---|---|
| `wall` | 外装の面（x = ±WallX）・床・部品の基準点の s | d（壁から通りへ） | s（北） | 上 | 西: X = −WallX + x、S = s₀ + y。東: X = WallX − x（鏡。巻きを反転） |
| `run` | wall または span と同じ。区間の始点 s₀ | wall なら d、span なら X | s = 0〜24 | 上 | 上と同じ。s 方向だけ拡大 k（0.5〜2.0）を許す |
| `span` | 通りの中心 X = 0（または部品の基準の X）・床・基準点の s | X（東） | s | 上 | X = X₀ + x、S = s₀ + y（鏡なし） |
| `mover` | 接地の中心（飛ぶものは胴の中心、吊るものはつり元、壁のものは壁との接点） | 右 | 前 | 上（壁のものは壁の法線） | 個体の変換（向き ψ は +S から +X への時計回り、`Quaternion.Euler(0, ψ, 0)`） |

- 床の高さ z = 0 は床の上面（通りの局所 Y = 0）。
- すべてのメッシュのオブジェクトは単位の変換（位置 0・回転 0・拡大 1。親の空のオブジェクトも単位）。頂点は部品の原点からの座標。軸は `street_kit.json` だけが持つ（FBX のオブジェクトの位置で軸を表さない）。

### 3.3 UV と finish
- **UV0**（FBX の UV 層 `UVMap`）: すべての頂点で有限。
  - finish が `trim`: 都市キットのトリムシートの規約（`build_kit.py` の `band_v`・`SHEET_W_M` = 32・`BAND_H_M` = 4・`PAD` = 6/512）。u = 長さ m / 32（u は繰り返してよい）、v は帯の区画の中（`[band/8 + PAD/8, (band+1)/8 − PAD/8]`）。
  - finish が `paint`・`emit`: 面ごとの平面投影（面の法線に最も近い軸で投影、m / 32）。
- **UV1**（FBX の UV 層 `Finish`）: u = finish の番号（整数）、v = その finish の Tag。1 つの面の頂点はすべて同じ finish。Unity は結合のときに UV1 = (0, Tag) へ書き換える。
- **UV2**: Blender は書かない（FBX で rgba を運べない）。Unity が finish の表の `extra` を書く。
- finish の表（番号は追記だけ。並べ替え・再利用しない）:

| 番号 | 名前 | 種類 | Blender の材質（目標画） | Unity の Tag と UV2（extra） |
|---|---|---|---|---|
| 0 | `steel` | paint | 色 (0.17, 0.18, 0.20)、金属度 0.8、粗さ 0.42 | 0、(0.051, 0.054, 0.060, 1.42) |
| 1 | `metal` | paint | (0.06, 0.065, 0.075)、0.75、0.38 | 0、(0.0225, 0.024375, 0.028125, 1.38) |
| 2 | `dark` | paint | (0.015, 0.016, 0.02)、0.5、0.5 | 0、(0.01125, 0.012, 0.015, 1.5) |
| 3 | `pipe` | paint | (0.20, 0.21, 0.23)、0.9、0.28 | 0、(0.030, 0.0315, 0.0345, 1.28) |
| 4 | `grate` | paint | (0.04, 0.04, 0.045)、0.8、0.45 | 0、(0.012, 0.012, 0.0135, 1.45) |
| 5 | `crate` | paint | (0.35, 0.22, 0.06)、0.3、0.5 | 0、(0.245, 0.154, 0.042, 1.5) |
| 6 | `body` | paint | (0.55, 0.56, 0.58)、0.8、0.32 | 0、(0.165, 0.168, 0.174, 1.32)（暫定） |
| 7 | `joint` | paint | (0.05, 0.05, 0.06)、0.7、0.4 | 0、(0.0225, 0.0225, 0.027, 1.4)（暫定） |
| 8 | `vehicle` | paint | (0.12, 0.13, 0.15)、0.85、0.25 | 0、(0.027, 0.02925, 0.03375, 1.25)（暫定） |
| 9 | `industrial` | paint | (0.85, 0.52, 0.08)、0.3、0.45 | 0、(0.595, 0.364, 0.056, 1.45)（暫定。crate と同じ × 0.7） |
| 16 | `emit_cyan` | emit | 青 | 1、(2.16, 9.36, 12.0, 0) |
| 17 | `emit_cyan_055` | emit | 青 × 0.55 | 1、(1.188, 5.148, 6.6, 0) |
| 18 | `emit_cyan_02` | emit | 青 × 0.2 | 1、(0.432, 1.872, 2.4, 0) |
| 19 | `emit_orange` | emit | 橙 | 1、(12.0, 5.04, 0.96, 0) |
| 20 | `emit_orange_09` | emit | 橙 × 0.9 | 1、(10.8, 4.536, 0.864, 0) |
| 21 | `emit_red` | emit | 赤 | 1、(12.0, 0.96, 0.48, 0) |
| 22 | `emit_white` | emit | 白 (0.85, 0.92, 1.00) | 1、(10.2, 11.04, 12.0, 0)（暫定） |
| 23 | `emit_eye` | emit | 目 (0.4, 0.9, 1.0) | 1、(4.8, 10.8, 12.0, 0)（暫定） |
| 32〜39 | `trim_0`〜`trim_7` | trim | トリムシートの帯 0〜7 | −1、(0, 0, 0, 0) |

- paint の UV2 = 本番の `AsteriaStreetLayout` の塗り（`Metal`・`Dark`・`Pipe`・`Grate`・`Steel`・`Crate`）と同じ値（試験で照合）。新しい塗り（6〜9）は式「色 × (1 − 金属度) × 1.5」（`industrial` だけ crate と同じ × 0.7）で、較正は未決定。
- emit の UV2.rgb = 色 × `radianceScale`（12）× 倍率。色は本番の `Orange`・`Cyan`・`Red` と、白・目。
- trim は v1 では使わない（目標画の設備は無地の塗り）。使うときは finish の番号を変えずに面へ割り当てるだけでよい（「11」の 2）。
- 不変条件（通りの Shader の約束から）: キットの頂点は UV2 に負の値を書かない（UV2.y = −1 は名所の照らし上げの印）。Tag = 0 の頂点は UV2.a ≥ 1（床と判定されない）。Tag −2 はキットでは使わない。

### 3.4 Blender での finish の扱い
- 作るときは finish ごとに材質のスロットを使ってよい（プレビュー用）。書き出しの直前に、スロットから UV 層 `Finish` を書き、材質を `AsteriaStreetKit` の 1 つ（スロット 1）にまとめる。FBX の材質は `AsteriaStreetKit` だけ。
- プレビューの発光は、Unity の放射輝度に 1 つの定数（プレビューの露出）を掛けて表す。部品ごとに強さを変えない。

### 3.5 法線・接線
- 法線は Blender で決めて書く（`mesh_smooth_type='OFF'`。分割の法線）。円柱の側面は滑らか、30° を超える角は鋭くする（`set_sharp_from_angle(30°)` など決定的な手順）。箱は面ごとの法線。
- 法線は単位長で、面の外向き（面の法線と頂点の法線の内積 > 0）。
- 接線は Unity が取り込みで Mikk から作る（UV0 から）。Shader が接線を使うのは trim の面だけ。Unity の結合は接線を保つ（向きの回転・鏡で x と w の符号を反転）。

### 3.6 形の不変条件
- 退化した三角形を作らない（面積 > 1e-8 m²）。頂点は有限。
- 辺の長さ: 6 m 以下。床の高さの部品（z の最大 < 0.05）は 2 m 以下（床の格子 2 m と Radial の弦の誤差を合わせる）。run は拡大 2.0 で 12 m になりうるので、Unity が結合で 8 m 以下へ割る（`AsteriaKitInstance.Scaled` と同じ最長辺の中点の割り方）。
- 外装の面（d = 0）より壁の中（d < 0）へ出る部分は、外装の裏で見えないので作らなくてよい（作るなら d ≥ −0.4）。
- 浮かせ: 上の段の部材は支える面と同じ平面に置かない（「2.1」）。

---

## 4. 発光の帯と線光源のメタデータ

部品に付く細長い発光は、`street_kit.json` の `bands` に書く。C# がこの 1 つの記録から、見える帯（`AsteriaStreetLayout.EmitLine`）と、`light: true` のときは線光源（`AsteriaStreetLine` → `AsteriaLineLight`）を作る。見える帯と線光源の値（端点・半径・放射輝度）は同じ（既存の試験 `LightLinesMatchTheVisibleBands` が、キットの帯にもそのまま効く）。

```json
{ "id": "line", "a": [1.37, 0.0, 0.5], "b": [1.37, 0.0, 22.5], "normal": [1, 0, 0],
  "radius": 0.03, "finish": "emit_cyan", "gain": 1.0, "kind": "Structure", "light": true, "flat": false,
  "tier": 1, "layer": "Structure", "piece": "Static", "flow": { "axis": "z", "periodMeters": 4.0 } }
```

| キー | 意味 |
|---|---|
| `id` | 部品の中で一意の名前 |
| `a`・`b` | 中心線の端点（契約座標）。角柱は中心、平らな帯は面の上（`AsteriaStreetLine` と同じ。線光源は平らな帯の面から半径だけ浮かせる） |
| `normal` | 帯の面の向き（単位。平らな帯は (0, 0, 1)） |
| `radius` | 角柱は断面 2r × 2r、平らな帯は幅 2r |
| `finish`・`gain` | 色（emit の finish）と倍率。放射輝度 = 色 × `radianceScale` × gain（`radiance` として値も書く） |
| `kind` | `AsteriaLineLightKind` の名前（FloorGuide・FloorDash・FloorEdge・WallPipe・CatwalkEdge・Mover・Structure・Unspecified）。届く距離は Unity の `AsteriaLineLightRanges.Design(kind)` |
| `light` | 線光源として渡すか（false は発光だけ） |
| `flat` | 平らな帯か |
| `tier`・`layer` | 入る段と層 |
| `piece` | 付く部分（静止物は `Static`、動くものは部分の名前。動く帯は部分の変換で動く） |
| `flow` | 目標画の光の流れ（省略可）。Unity は v1 では一様に描く（放射輝度は一様の値）。流れを Shader で出すときも、線光源の値は一様の値のまま |

- 線光源にする帯（`light: true`）: DuctRun の 2 本（WallPipe）、StructuralColumn の縦の線（Structure）、PipeBridge の線（Structure）、CatwalkSegment の縁（CatwalkEdge）、RailBeam の線（WallPipe）、CargoBot の前の灯・ContainerCar の通りの側の帯（Mover）。ほかの帯は発光だけ（アーチの下面を含む。本番と同じ）。光源を増やすと線光源の費用（目標 2.0 ms、本番は 4.7〜4.8 ms で未達）が増えるので、`light` を true にする帯を足すのは費用の測定と一緒に行う。
- 置き換えの前後の線光源: 本番 467 本 → キットの配置で 461 本（導管の端の 4 m を伸ばした区間へ含める −4、軌道の線を梁の区画で切る −2）。総延長と位置は、キャットウォークの縁の 636〜640 m（両側 4 m）が増えるほかは同じ（「1.3」の 17〜19）。
- 小さな灯（LED・輪・円盤・面の光・目の帯・火花）はメッシュの emit の面にする（線光源にしない）。

---

## 5. 動く部分の分け方と軸

- 動くものの部分（piece）: 動かない根（`Body`、または `Base`・`Legs`）と、軸のまわりに動く部分（`Swing`・`Torso`）。部分ごとに別メッシュで、どの LOD にも同じ部分の名前がある（`Glow` は発光の無い部分を省いてよい）。
- 軸は `street_kit.json` の `moving` に書く:

```json
{ "piece": "Swing", "parent": "Base", "pivot": [0.0, 0.0, -0.5], "axis": [0, 0, 1],
  "motion": { "type": "oscillateRotate", "amplitudeDegrees": 35.0, "periodSeconds": 7.0, "phase": "instance" } }
```

- Unity は部分の変換 = 個体の変換 × T(pivot) × R(axis, θ(t)) × T(−pivot) を作る。θ(t) は時刻 t（倍精度）と個体の番号だけの閉じた式。
- 動きの種類（`motion.type`）:

| 種類 | 引数 | 使う所 |
|---|---|---|
| `oscillateRotate` | 振幅（度）・周期（秒）・位相 | 吊りアームの腕（±35°・7 秒）、歩行機の胴（±15°・14 秒） |
| `yawSway`（根） | 振幅・周期 | アンドロイド 6 体（±10°・8 秒） |
| `loop`（根） | 経路・速さ | 円盤 12 台（2 列、0.5 m/s） |
| `followGuide`（根） | 速さ | 搬送ロボット 5 台（1.5 m/s） |
| `shuttle`（根） | 速さ・端の停止 | コンテナの編成（10 m/s、両端で 10 秒止まる。瞬間移動しない） |
| `ellipse`（根） | 高さ・半径・速さ | ドローン 6 機（高さ 34〜62 m、±60 m、3〜6 m/s） |
| `slideOscillate`（根） | 振幅・速さ・端の停止 | 壁の点検機 5 台（±3 m、0.15 m/s、端で 4 秒） |

- 根の動き（経路）は Unity の配置と動きの式（`AsteriaStreetMotion` 想定）が持つ。キットは既定値として計画の値を `rootMotion` に書くだけ。
- 毎フレーム変換を更新する個体は最大 44（円盤 12、搬送 5、コンテナ 5、ドローン 6、腕 3、点検機 5、歩行機の胴 2、アンドロイド 6。計画の E5 の 50 以内）。ローター・ブラシ・頭は回さない（更新の数を増やさない）。
- 静止物は動かさない。リフトの台・巻き上げ扉は別の部分にしない（将来動かすときに契約を改める）。
- 止まる円盤（ドックの中）は `DiscBot` の `Far` を、ドックの anchor に静止で置く（段 3 の細部として結合してよい）。

---

## 6. ファイルの書き出し

### 6.1 スクリプトと出力
- `Blender~/build_street_kit.py`（新規）: `build_kit.py` を import して `stable_seed`・`sha256`・`patch_fbx_time`・`reset_scene`・`write_png`・`bounds_of` の作法を使う（論理を複製しない）。`street_lookdev.py` の設備・動くものの関数と寸法をこちらへ移して正本にし、`street_lookdev.py` はキットを import して並べるだけにする。
- 出力（`<out>`）: `Models/<Part>_<Variant>.fbx`、`street_kit.json`。プレビュー画像は決定論の対象外で別のフォルダ。
- FBX は部品の変種ごとに 1 つ。中身: 根の空のオブジェクト `<Part>_<Variant>` と、その子のメッシュ `<Part>_<Variant>_<Piece>_<Lod>`。
  - 静止物: Piece = `Static`、Lod = `T1`・`T2`・`T3`（例 `PipeUnit_V0_Static_T2`）。
  - 動くもの: Piece = `Body` などの部分の名前、Lod = `Shape`・`Far`・`Glow`（例 `HangingArm_V0_Swing_Shape`）。
  - 変種の名前: 既定は `V0`。`CargoBot` は `V0`〜`V2`、`WorkAndroid` は `Stand`・`Carry`・`Inspect`。
  - ほかのオブジェクト（光源・カメラ・骨格・空の追加の子）を入れない。
- **`AxisProbe_V0.fbx`**（最初に出す）: `AxisProbe_V0_Static_T1` に、x 方向 1.0 m（finish `emit_red`）、y 方向 2.0 m（`emit_cyan`）、z 方向 3.0 m（`emit_orange`）の細い角柱（断面 0.1 m）を原点から伸ばしたもの。Unity は finish ごとの頂点の境界から H1 を確かめる。
- `Invoke-BuildKit.ps1` に `-Kit street` を足す（スクリプト `build_street_kit.py`、既定の出力 `Blender~/out/street_kit`、`-Reimport` は `verify_kit.py -- --dir <dir> --kit street`、`-Install` の先 `Assets/Developer/Prototypes/Asteria/Street/Kit/`（`Models/` と `street_kit.json`））。メモリ 80% 以上で始めない検査・CPU 半分・低優先度は既存のまま。

### 6.2 `street_kit.json` の形

JsonUtility で読めるように、辞書を使わず配列と固定のキーだけにする。キーの順は下のとおり（挿入順）、小数は座標 6 桁・放射輝度 6 桁で丸め、改行は `\n`、時刻を含めない。

```json
{
  "kitVersion": 1,
  "kind": "street",
  "seed": 20261024,
  "blender": "5.2.2 LTS",
  "units": "m",
  "axes": { "contract": "blender z-up (x, y, z)", "unityLocal": "(x, z, y)", "importedToContractHypothesis": "(-X, -Z, Y)" },
  "radianceScale": 12.0,
  "colors": [ { "name": "cyan", "rgb": [0.18, 0.78, 1.0] }, { "name": "orange", "rgb": [1.0, 0.42, 0.08] } ],
  "finishes": [
    { "index": 0, "name": "steel", "type": "paint", "band": -1, "tag": 0.0, "extra": [0.051, 0.054, 0.06, 1.42],
      "blender": { "baseColor": [0.17, 0.18, 0.2], "metallic": 0.8, "roughness": 0.42 } },
    { "index": 16, "name": "emit_cyan", "type": "emit", "band": -1, "tag": 1.0, "extra": [2.16, 9.36, 12.0, 0.0],
      "blender": { "baseColor": [0.18, 0.78, 1.0], "metallic": 0.0, "roughness": 0.5 } }
  ],
  "budget": {
    "bayLengthMeters": 24.0,
    "tiers": [ { "tier": 1, "trianglesPer100m": 30000 }, { "tier": 2, "trianglesPer100m": 10000 } ],
    "windowBays": 5, "windowTriangles": 30000, "pieceVertexLimit": 2500,
    "perBay": [ { "part": "PowerCabinet", "count": 4.0 }, { "part": "PipeBridge", "count": 0.148148 } ]
  },
  "parts": [
    {
      "part": "PowerCabinet", "category": "equipment", "frame": "wall", "description": "動力の箱",
      "stretch": { "min": 1.0, "max": 1.0 },
      "caps": [ { "lod": "T2", "triangles": 40 }, { "lod": "T3", "triangles": 120 } ],
      "walkBoxes": [ { "min": [0.0, -0.95, 0.0], "max": [1.8, 0.95, 2.3] } ],
      "anchors": [],
      "variants": [
        {
          "variant": "V0", "file": "Models/PowerCabinet_V0.fbx", "sha256": "…",
          "meshes": [
            { "name": "PowerCabinet_V0_Static_T2", "piece": "Static", "lod": "T2", "tier": 2, "layer": "Machines",
              "triangles": 38, "vertices": 76, "bounds": [0.6, -0.95, 0.0, 1.86, 0.95, 2.28], "maxEdge": 2.2,
              "finishes": [0, 2] }
          ],
          "bands": [],
          "moving": [],
          "rootMotion": null
        }
      ]
    }
  ],
  "assemblies": [
    { "name": "DockBank", "children": [ { "part": "ChargingDock", "variant": "V0", "offset": [0.0, 0.9, 0.0] } ] }
  ]
}
```

- `bounds` は [x最小, y最小, z最小, x最大, y最大, z最大]（契約座標、mm に丸める）。`maxEdge` はメッシュの最長辺。`finishes` は使った finish の番号（昇順）。
- `walkBoxes` は頭の高さ（2.3 m）より下まで届く静止物の外接箱（歩行の障害物。`AsteriaStreetLayout.WalkSolids` の正本になる）。
- `anchors` は他の部品を置く位置（例: ドックの `dockedDisc`）。
- `perBay` は区画あたりの置く数（両側）。予算の検査に使う（数は Unity の配置と試験で照合）。
- `sha256` は FBX のバイト列の SHA-256（小文字の 16 進）。`street_kit.json` 自身の SHA-256 は Unity のカタログが記録する。

### 6.3 決定論
- 乱数は `stable_seed('street', …)` の `random.Random` だけ（荷の高さの変種などは固定の値でよい）。時刻・ハッシュの順・辞書の順に依らない。
- `patch_fbx_time()` で FBX の時刻と UUID を固定する。
- 同じ Blender（5.2.2 LTS）で 2 回作ると、全ファイル（FBX・`street_kit.json`）がバイト一致する（`Invoke-BuildKit.ps1 -Kit street -Verify`）。

---

## 7. Unity の受け皿

### 7.1 取り込み
- `AsteriaStreetKitImport`（`AssetPostprocessor`、`Assets/Developer/Prototypes/Asteria/Street/Kit/` 以下だけ）: `AsteriaKitImport` と同じ設定（材質を持ち込まない・アニメーション・カメラ・光源・ブレンドシェイプなし・`meshCompression=Off`・`importNormals=Import`・`importTangents=CalculateMikk`・`useFileScale=true`）。`isReadable=true`（結合で頂点を読む）。
- `AsteriaStreetKitManifest`（Editor。`street_kit.json` を JsonUtility で読む）。読めない・SHA-256 が合わない・finish の番号が表に無いときは例外（黙って既定に落とさない）。

### 7.2 カタログ
- `AsteriaStreetKitCatalogBuilder`（Editor、メニュー `Omni/Asteria/Street Kit/Rebuild Catalog`）が、取り込んだ FBX のメッシュから **Mesh の資産**（`Street/Kit/Meshes/<メッシュ名>.asset`）を作る。そのとき 1 回だけ: 契約座標 → Unity の局所 (x, z, y) への変換（`AsteriaStreetKitAxes`）、UV1 = (0, Tag)、UV2 = finish の `extra`、接線の変換を焼く。動くもののメッシュは非読み取りでよい、静止物は読み取り可。
- `AsteriaStreetKitCatalog`（ScriptableObject、Runtime）の形（案）:

```csharp
public sealed class AsteriaStreetKitCatalog:ScriptableObject{
    public int KitVersion; public string ManifestSha256; public float RadianceScale;
    public List<Finish> Finishes;            // index・name・Tag・Extra（Vector4）
    public List<Part> Parts;
    [Serializable] public sealed class Part{
        public string Name,Category,Frame;     // frame: wall・run・span・mover
        public float StretchMin,StretchMax;
        public List<Bounds> WalkBoxes;         // Unity の局所（部品の原点から）
        public List<Anchor> Anchors;
        public List<Variant> Variants;
    }
    [Serializable] public sealed class Variant{
        public string Name;
        public List<Piece> Pieces;             // 静止物は T1〜T3、動くものは部分 × LOD
        public List<Band> Bands;               // Unity の局所。AsteriaStreetLine へ写せる値
        public List<Moving> Moving;            // 部分・親・軸の位置と向き・動きの種類と引数
    }
    [Serializable] public sealed class Piece{
        public string MeshName,PieceName,Lod,Layer; public int Tier,Triangles,Vertices;
        public string Address;                 // Addressables のアドレス（配信あり）
        public Mesh Mesh;                      // 埋め込み（Editor の Play・配信なし）。配信ありのビルドでは外す
    }
}
```

### 7.3 区画のチャンクへの結合（静止物）
- `AsteriaStreetLayout` は設備の箱・円柱の生成をやめ、**置き場所**（部品・変種・frame・側・基準点 s・拡大 k）の一覧を出す。項目は「層 × 区画 × 側 × まとまり」で、頂点の和が 2,600 以下になるように分ける（「2.3」）。
- 結合（`AsteriaStreetMeshBuilder` に部品を足す関数を加える）は、カタログの Mesh の頂点・法線・UV0〜2・接線・三角形を写す:
  1. run は S 方向に k 倍（法線は逆の倍率で直して正規化、接線は同じ倍率で直す）。
  2. 置き方（「3.2」）。東の壁は X を反転し、法線と接線の x を反転、接線の w を反転、三角形の巻きを逆にする。
  3. 辺が 8 m（`AsteriaStreetLayout.BoxEdge`）を超える三角形は、最長辺の中点で割る（`AsteriaKitInstance.Scaled` と同じ）。
  4. UV1・UV2 はカタログの値のまま（焼いてある）。
- 既存の制約を保つ: チャンクの頂点 8,192 以下（5,500 で切る）、`DontSave`、Prepare の予算 3 ms（`AsteriaStreetBudget`。項目 1 つの時間の見積り）、法線の外向き、長い辺の分割。
- 帯: 置き場所の変換で `Band` を通りの局所の `AsteriaStreetLine` へ写し、`EmitLine` と線光源の一覧（`LightLines`）に入れる（今の手書きの `PlaceLines` の部品の分を置き換える。床の誘導線・壁際の線・破線は C# のまま）。
- 歩行の障害物: `WalkSolids` は部品の `walkBoxes` を置き場所で写して作る。

### 7.4 動くもの
- 結合しない。部分ごとに BRG のインスタンスとして登録し（共有メッシュ）、毎フレーム変換だけを更新する。位置は通りの原点（Logical の倍精度）からの局所の値で作る。
- 窓の中は `Shape`、窓の外の段 3 は `Far`、段 2 は `Glow`。差し替えは新を登録してから旧を外す。
- 動く帯（`light: true` の Mover）は、部分の変換で毎フレーム線光源の端点を作り直す（今の線光源は `Show` で 1 回渡すだけなので、動く光源の経路は Unity 担当が足す）。

---

## 8. Addressables（後の段。WebGPU で見えている範囲を読む）

- グループは段ごと。中身は `Street/Kit/Meshes/` の **Mesh の資産だけ**（材質・シェーダーは Player に置く。別コピーのシェーダーの混入を避ける）。Texture2D は通り用の帯を足したときだけ別のグループにする（v1 は都市キットのトリムシートを Player 側で共有する）。

| グループ | ラベル | 中身 | 読む時 |
|---|---|---|---|
| `Asteria.Street.T1` | `asteria-street-t1` | すべての T1 | 段 1 の先読み（画素が入口の 0.5 倍以上） |
| `Asteria.Street.T2` | `asteria-street-t2` | すべての T2 と動くものの `Glow` | 段 2 の先読み |
| `Asteria.Street.T3` | `asteria-street-t3` | すべての T3 | 段 3 の先読み |
| `Asteria.Street.Movers` | `asteria-street-movers` | 動くものの `Shape`・`Far` | 段 3 の先読み |

- アドレスは `street/<メッシュ名>`（例 `street/PipeUnit_V0_Static_T2`）。
- **区画ごとに分けない理由**: キットの部品は全区画で同じメッシュを共有し、区画ごとに違うのは置き場所（C# が計算する）だけなので、区画ごとのバンドルにすると同じメッシュが重複するか、依存のバンドルが 1 つにまとまるだけになる。窓（区画）が決めるのは「どの置き場所を結合・登録するか」で、読み込む資産ではない。区画ごとの固有のデータ（例: 名所の小物）を足すときは `Asteria.Street.Zone<n>`（n = 区画のまとまり）を足す。
- 読み込みの約束（Unity）: 段 k の層は、段 k のグループが読めて結合が終わるまで準備できていない（`IsLayerReady` = false → 下の段のまま描く。Fail Closed）。失敗は状態に理由（例 `StreetKit=Failed(T2: …)`）を残し、黙って空にしない。段が下がって入口 × 0.35 を下回ったら解放する（参照カウント）。`ContentService` に解放（ハンドルの保持と `Addressables.Release`）を足すのは Unity 担当。
- 埋め込み（Editor の Play、`-asteriaContent` なし）はカタログの `Mesh` を直接使う。配信ありのビルドでは、ビルド中の複製から直接の参照を外す（声の `AsteriaContentSceneProcessor` と同じ考え方）。
- 容量: キットのメッシュは合計で数 MB の見込み（三角形の上限から。実測はバンドルを作ってから `build-report.json` で取る）。

---

## 9. 検証

### 9.1 Blender 側（`verify_kit.py -- --dir <dir> --kit street`。`-Reimport` が呼ぶ。1 つでも違えば終了コード 1）
1. `street_kit.json` のすべての `file` があり、SHA-256 が一致する。
2. 各 FBX に根 `<Part>_<Variant>` と、`meshes` に書いた子のメッシュだけがある（光源・カメラ・骨格なし）。根と子の変換は単位。
3. メッシュごとに三角形数が一致、頂点数が一致、境界が 1 mm 以内で一致、最長辺が `maxEdge` と一致し 6 m 以下（床の高さの部品は 2 m 以下）。頂点 2,500 以下。
4. UV 層は `UVMap` と `Finish` の 2 つ。`Finish` の u は整数（誤差 1e-4）で finish の表にあり、v はその Tag。1 つの面の頂点は同じ finish。`finishes` の一覧と一致。
5. UV0 は有限。trim の面は v が帯の区画の中。
6. 材質は `AsteriaStreetKit` の 1 つだけ。
7. 退化した三角形なし、法線は単位長で外向き（面の法線との内積 > 0）。
8. 三角形数が `caps` 以下。`perBay` × `caps`（＋ 帯の三角形の規則）の区画あたりの和が、段 2 の 100 m あたり 10,000 以下、窓の 30,000 以下。
9. 帯: finish が emit、radius > 0、端点の距離 > 0.01 m、`radiance` = 色 × `radianceScale` × gain（相対 1e-5）、帯が部品の境界（半径 ＋ 0.05 m 広げた）の中、`light: true` なら kind が Unspecified でない、平らな帯の法線は (0, 0, 1)、`id` が一意。
10. 動く部分: 軸の位置が変種の境界（0.5 m 広げた）の中、向きが単位、動きの引数が範囲内、どの LOD にも同じ部分の名前がある（`Glow` は省いてよい）。
11. 組み立ての子が実在する部品・変種を指す。`walkBoxes` が境界の中。
12. `AxisProbe` の 3 本の角柱の境界が期待どおり。
13. 決定論: `-Verify` の 2 回のビルドがバイト一致。

### 9.2 Unity の EditMode（`Omni.Asteria.Tests`。追加した試験は結果 XML の完全修飾名で実行を確認する）
- `AsteriaStreetKitAxesTests.AxisProbeLandsWhereTheContractSays`: 取り込んだ `AxisProbe` の finish ごとの境界が、契約座標の (1, 2, 3) m の向きに写る（H1 の確定）。
- `AsteriaStreetKitCatalogTests.ManifestMatchesInstalledFiles`（SHA-256）・`EveryPieceHasTheManifestTrianglesAndBounds`（三角形は一致、頂点は取り込みの最適化で減ってよい、境界は 1 mm）・`FinishAttributesFollowThePalette`（UV1 = (0, Tag)、UV2 = extra、UV2 に負なし、Tag 0 は UV2.a ≥ 1、Tag −2 なし）・`PaletteMatchesTheStreetSurfaces`（paint の値 = `AsteriaStreetLayout` の塗り、`radianceScale` = `RadianceScale`）。
- `AsteriaStreetKitCombineTests.ChunksStayWithinVertexAndEdgeLimits`（頂点 8,192、辺 8 m、拡大 2.0 の run を含む）・`EastSideIsAMirrorWithOutwardWinding`（三角形の法線と頂点の法線の内積 > 0、東西の頂点が x の鏡）・`StretchedRunsKeepTangents`。
- `AsteriaStreetKitLayoutTests.KitLinesReproduceTheCurrentLightSet`: 置き換えの前の 467 本（試験の中の固定の表として残す）と、キットの配置の線光源の、種類ごとの線分の和集合が 1 mm 以内で一致（差は「4」の 3 項目だけ）。既存の `LightLinesMatchTheVisibleBands` も通る。
- `AsteriaStreetKitBudgetTests.TierTrianglesPer100mStayWithinBudget`: 実際に結合したメッシュで段 1 ≤ 30,000、段 2 ≤ 10,000（100 m あたり）、窓 ≤ 30,000。
- `AsteriaStreetKitWalkTests.WalkSolidsComeFromTheKit`: `walkBoxes` から作った障害物が今の `WalkSolids` を含む（`AsteriaWalkTests` も通る）。
- `AsteriaStreetTierTests` に追加: 新しい層（Fittings・Detail・Movers）の支えが宣言どおりで、支えの無い登録は例外。
- `AsteriaStreetMotionTests.MotionIsAClosedFormOfTime`（同じ t で同じ変換、t の順に依らない）・`PreciseAtPlanetScale`（6.5e6 m の座標で mm の精度）・`PivotRotationKeepsThePivotFixed`。

### 9.3 実機（Unity 担当。Editor の Play・メモリの規則を守る）
- 目標画（`final5`）と同じ視点の比較、段の切り替えの穴 0 画素（高さ 900・400・80・1.7 m）、段 2 の三角形の実測、線光源の追加分（2.0 ms の目標と、キット化の前後で増えていないこと）、`streetprobe` の精度、E5（動くもの）の CPU + GPU の追加分 1.0 ms 以下・GC 0 B/フレーム。コンパイルは最新の `Tundra build success` が最新の `error CS` より後にあること。

---

## 10. 担当別の作業の順（並行）

Blender 担当（Blender だけを操作。Unity は触らない）:
1. `build_street_kit.py` の骨組みと `AxisProbe`、finish の表、`street_kit.json` の書き出し、`Invoke-BuildKit.ps1 -Kit street`（`-Verify`・`-Reimport`）。ここで Unity 担当へ渡す。
2. 縦の切れ端 1 本: `PowerCabinet`（T2・T3）と `DuctRun`（T1・T3、run）と `StructuralColumn`（T1・T2・T3、帯 1 本）。
3. 残りの静止物（「1.1」の順）と組み立て。`caps` と区画あたりの予算の検査を通す。
4. 動くもの（DiscBot → CargoBot → ContainerCar → Drone → HangingArm → WallCrawler）、`WorkAndroid` 3 姿勢、`IndustrialWalker`。
5. `street_lookdev.py` をキットの import に切り替え、目標画を同じ視点で作り直して見比べる（決定論の対象外）。

Unity 担当（Editor は 1 人ずつ。Blender は触らない）:
1. `AsteriaStreetKitImport`・`AsteriaStreetKitManifest`・`AsteriaStreetKitAxes` と `AxisProbe` の試験（H1 の確定）。
2. `AsteriaStreetKitCatalog` と `AsteriaStreetKitCatalogBuilder`（Mesh の資産の焼き込み）、カタログの試験。
3. 結合（置き方・鏡・拡大・辺の分割）と結合の試験。Blender の縦の切れ端で通りに 1 区画を出す。
4. `AsteriaStreetLayout` の置き換え（置き場所の一覧、帯 → 線、`WalkSolids`）、新しい層、線光源の一致の試験、予算の試験。
5. 動くもの（E5）: BRG のインスタンス、動きの式、動く線光源。
6. 配信（「8」）は WebGPU の段で。

並行の約束: 契約（この文書と `street_kit.json` の形）を変えるときは、先にこの文書を直してから両者が追う。finish の番号は追記だけ。Unity 担当は Blender の出力を待たずに、`AxisProbe` と縦の切れ端の `street_kit.json` を手で書いた試験用の写しで受け皿を作ってよい（試験の写しは製品のフォルダに置かない）。

---

## 11. 未決定（要確認）

1. **Fab の扱い**: ユーザーの依頼は「fab で利用できそうなら使って」、承認済みの計画と `AsteriaNightStreet.md` は「約款が未確認のため使わない」。この契約は自作を既定にし、Fab 由来の形は約款の確認後に同じ流れ（静止姿勢・LOD・finish・`FabLocal` を git の対象外）で使える口だけを残した。アンドロイド・歩行機を自作で進めてよいか、約款を確認して Fab に替えるかの判断が要る。
2. トリムシート（trim）を設備に使うか（警告の縞・パネルの帯など）。目標画の設備は無地の塗りなので、v1 は使わない。
3. 新しい層の名前（`Fittings`・`Detail`・`Movers`）を、第 3 段 ② が分離した「細部の層」と合わせる（② の結果はこの文書の作成時点の作業ツリーに見当たらない）。
4. 目の窓の定義（目の区画 ± 2 区画 = 120 m）が計画の「約 60 m」の意図に合うか。
5. 新しい finish（body・joint・vehicle・industrial・white・eye）の値の較正（暫定の値を目視で確かめる）。
6. 青の色を本番の (0.18, 0.78, 1.00) に統一し、目標画のスクリプトも合わせるか。
7. 壁際の縦の排水溝の位置（d = 0.35 か目標画の 1.35 か）。
8. 壁を這う点検機の高さ（z = 20 はダクトの束と重なる。案 z = 22）。
9. 軌道の線を梁の区画で切る変更（467 → 461 本、総延長は同じ）を受け入れるか。
10. 光の流れ（明暗の縞）を Unity で出すか（出しても線光源は一様の値のまま）。
11. 段 1 の予算: 外装の三角形数を測っていないので、キット化の後の段 1 の合計が 30,000 以下か（H2）。
12. 搬送ロボットの前の灯を 1 本の帯にする設計の変更（線光源 1 本と見える帯を同じにするため）。
13. 配信を段ごとのグループにし区画ごとに分けない判断（「8」）。
14. 歩行機・アンドロイドの Inspect 姿勢の見た目（Blender の画で確認する）。
