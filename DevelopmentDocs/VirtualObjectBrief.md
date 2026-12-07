# Virtual Object（VO）実装依頼書

他の AI に VO を実装・拡張してもらうための説明。参照実装は `Assets/Omni/Experimental/Core/VirtualObject/Runtime/`（名前空間 `Omni.VirtualObject`）にある。まずそれを読み、同じ契約で作ること。

## 1. VO とは

**画面に見える大きさ（画素）で、描き方を自動で切り替える対象**のこと。

たとえば惑星は、遠くでは「ただの点」、近づくと「地表のメッシュ」、降り立つと「岩や砂塵」になる。この「遠い順に並んだ描き方」を **段**（0 が最も粗い）と呼び、どの段を使うかを画素の大きさだけで決める。距離（m）では決めない。視野角や画面の解像度が変わっても矛盾しないようにするため。

## 2. 守る約束（不変条件）

1. 段の選択は **画素の大きさだけ**で決める。対象ごとに距離の閾値を持たない。
2. 段の境で行き来しない（**ヒステリシス**）。上がるには `enter × h` 以上、下がるには `enter ÷ h` 未満（既定 h = 1.25）。
3. **新しい表現を先に出し、古い表現を後で外す。** 切替の瞬間に何も見えない時間を作らない。
4. 上の段は **準備ができたときだけ**選ぶ。できていなければ今の段を描き続ける。
5. 失敗は **Fail Closed**。Show が失敗したら今の表現を描き続け、理由を `LastFailure` に残す。根拠のない絵を出さない。
6. 位置と大きさの正本は **Logical**（`Scalar`／`Position3`）。2 点の差は固定小数点で引いてから `double` にする。巨大な絶対座標を早く `float` にしない。
7. Asteria など特定の対象の型に依存しない（汎用の部品にする）。

## 3. 部品（4 つ）

### 3.1 表現 `IVirtualRepresentation`（段 1 つぶん）

| メンバー | 意味 |
|---|---|
| `bool IsReady` | 描ける状態か。false の間はこの段へ上がらない。描いている間は true のまま。 |
| `bool IsShown` | いま描かれているか。 |
| `void Prepare()` | 準備を進める。望まれているのに未準備の間、毎 Tick 呼ばれる（冪等）。1 回に作る量は表現が絞る（長い停止を作らない）。 |
| `void Show()` | 描き始める。IsReady のときだけ呼ばれる（冪等）。 |
| `void Hide()` | 描くのをやめる（冪等）。資源を解放するかは表現が決める。 |
| `int TriangleCount` | 描く三角形の数（診断用）。 |
| `long ByteCount` | 持つ資源のバイト数（診断用）。 |

`null` の段は「何も描かない・準備不要」を意味する。

### 3.2 選択器 `VirtualObjectSelector(double[] enterPixels, double hysteresis = 1.25)`

- `enterPixels` は「段 i+1 へ上がる画素の大きさ」。**正の昇順**。段の数は `長さ + 1`。違反は例外。`hysteresis` は 1 以上。
- `int Select(double pixels, int current, Func<int,bool> ready = null)`
  - `pixels` が NaN・負なら 0 扱い。
  - まず上へ: `pixels >= enter[level] × h` かつ ready の間、`level++`（一度に複数段上がれる）。
  - 次に下へ: `pixels < enter[level-1] ÷ h` の間、`level--`。
- `int Ideal(double pixels)`: ヒステリシスなしの段（状態を持たない。初回と診断用）。
- 補助の式:
  - `ProjectedPixels(radius, distance, fovRadians, screenHeight)`: 半径 radius の対象が画面で占める直径（画素）。
  - `DistanceForPixels(size, pixels, fovRadians, screenHeight)`: その逆。`angular = pixels / screenHeight × fov`、距離 = `size / 2 / sin(angular / 2)`。入力が不正なら `+∞`。

### 3.3 切替役 `VirtualObjectController(selector, levels[])`

`levels.Length` は `selector.LevelCount` と同じ（違えば例外）。公開する状態: `Level`、`DesiredLevel`、`Transitions`、`LastFailure`、`ShownTriangleCount`、`ResidentBytes`。

`Tick(double pixels)`（毎フレーム 1 回）の動き:

1. 初回は `Ideal(pixels)`、2 回目以降は `Select(pixels, Level)` で望む段 `desired` を決める。
2. **上がるとき**（初回を含む）: 今の段より上〜`desired` の未準備の表現に `Prepare()` を呼び、**準備できた中でいちばん高い段**へ上がる。
3. **下がるとき**: `desired` の表現に `Prepare()` を呼び、`desired` 以上〜今の段の手前で準備できた最も低い段へ下がる。なければ今の段のまま。
4. 切替（`Switch`）は、新しい表現を `Show()` → 成功したら古い表現を `Hide()`。`Show()` が例外なら `LastFailure` に残し、古い表現はそのまま。
5. 段が替わった回数 `Transitions` は、最初に描き始めた Tick を数えない。
6. `ReleaseAll()` は描いている表現を全部 `Hide()` して初期状態へ戻す。

### 3.4 Scene 用の部品 `VirtualObjectBehaviour`（MonoBehaviour）

- Inspector の「段のリスト」（`enterPixels`、種類 `None/GameObject/Vfx/Script`、Prefab・VFX 資産・Behaviour）から組む。コードからは `SetLevels(selector, representations)`。
- 毎フレーム: カメラと対象の Logical 位置の差から距離を求め、大きさは対象の外接球（なければ `radiusMeters`）から `ProjectedPixels` で画素にし、`controller.Tick(pixels)` を呼ぶ。測れないときは `Failure` に理由を残して何もしない。
- 無効化・破棄で `ReleaseAll()` と資源の解放を行う。

## 4. 汎用の表現（参照実装あり）

| 型 | 内容 |
|---|---|
| `GameObjectRepresentation` | Prefab を非同期に生成して `SetActive`。隠すときは破棄か非アクティブ。 |
| `VfxRepresentation` | VisualEffect の再生・停止。 |
| `ProceduralMeshRepresentation` | 関数が少しずつメッシュを作る。1 回の三角形の予算と全体の上限つき。 |
| `ScriptRepresentation` | 既存 Behaviour の有効化。 |
| `VgCellRepresentation` | VG の地形を `IPlanetCellResidency` で包む。`IsReady` は必要な Cell が常駐していること。描くのは VG 自身。 |

## 5. 完成の目安（受入基準）

- 画素を増やしたとき段の列が**非減少**、減らしたとき**非増加**。
- 境の付近で小さく揺らしても段が行き来しない。
- 上の段が未準備の間は今の段を描き続け、準備できたら上がる。
- 遠くから急に近づいても、準備できた最も高い段へ一気に上がれる。
- `Show()` が例外でも、今の表現が消えない。`LastFailure` に残る。
- 不正な入力（昇順でない閾値、段数の不一致）は例外で拒否する。
- 参照テスト: `Assets/Developer/Prototypes/VirtualGeometry/Tests/VirtualObject/`（`VirtualObjectSelectorTests`、`VirtualObjectControllerTests`、`RepresentationContractTests` ほか）。見本 Scene: `Assets/Developer/Prototypes/VirtualGeometry/Demo/VirtualObjectLadder.unity`。

## 6. 未了・やらないこと

- VG の `PlanetCellSelector` との統合（同じ画面誤差の式にそろえる）は未。
- 資産の保存は設計値と小さな表だけにする。形や模様は seed と Logical の位置から決まる手続き生成で作る。
- 描画の経路（Radial の有効／無効、Game／Scene View、Player）で挙動を変えない。

## 7. 関連文書

- 設計の背景: `DevelopmentDocs/Plans/0.1.0/AsteriaVirtualObject.md`
- 使い方: `DevelopmentDocs/VirtualGeometryUsage.md`
- 共通の制約: `DevelopmentDocs/OmniUniversalInvariants.md`
