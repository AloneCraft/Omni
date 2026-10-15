# 相対論的移民船 — ゲームエンジン用アセット

`export_game_assets.py`（Blender 5.1）で生成。Unity 6.6（6000.6.0f1）/ URP 17.6 で読み込み・描画・アニメーションを検証済み。

## 中身

| ファイル | 用途 |
|---|---|
| `RelativisticColonyShip_URP.unitypackage` | Unity（URP）用一式。インポートするだけでプレハブ・マテリアル・デモシーンが入る |
| `RelativisticColonyShip.fbx` | LOD0〜2・リグ・反転アニメーション入り（Unity / Unreal など） |
| `RelativisticColonyShip.glb` | LOD0＋テクスチャ埋め込み＋アニメーション 1 本（glTF ビューア、Godot、Unity glTFast など） |
| `Textures/` | PBR テクスチャ（2048 px タイル、色見本アトラス、噴射グラデーション、環境パノラマ） |
| `Unity/Assets/RelativisticColonyShip/` | パッケージを使わず手で入れる場合の元フォルダ（ビルダー付き） |
| `Unity_Verification/` | Unity 6.6 での検証スクリーンショットと `report.txt` |
| `RelativisticColonyShip_game.blend` | 書き出し直前のシーン（確認用） |
| `export_report.json` | 三角形数、マテリアル、クリップ範囲、設計チェック結果 |

## 基本仕様

- 単位: 1 = 1 m。全長 約197 m（噴射炎・レーザーを除く）。
- 向き（Unity、既定のインポート設定）: 機首 +Z、上 +Y、プレハブのルートは無回転。モデルの Import Settings で **Bake Axis Conversion はオフのまま**にする（オンにすると機首が −Z になる）。
- 向き（glTF）: 機首 +Z（glTF の正面）、上 +Y。
- 三角形数:

| | 三角形 |
|---|---|
| LOD0 船体 | 236,804 |
| 居住区内部（LOD0 のみ） | 47,352 |
| 噴射炎・レーザー（全 LOD 共通） | 3,712 |
| LOD1 船体 | 90,248 |
| LOD2 船体 | 32,760 |

- マテリアル 7 種:
  - `M_HullPanels` / `M_HullDark` / `M_ShieldGrid` / `M_ShieldIce` … 8 m 周期でタイリングする PBR（UV は 1 = 8 m）
  - `M_Palette` … 小物・灯火・窓・内装・人物・樹木を 1 枚の色見本アトラスにまとめた不透明マテリアル（発光込み）
  - `M_Plasma` … プラズマシールドの半透明ガラス
  - `M_Exhaust` … 噴射炎・前方レーザーの加算合成

## Unity（URP）

1. `RelativisticColonyShip_URP.unitypackage` をインポートする。必要なパッケージ: URP、Input System（デモスクリプトが使用）。
2. `Assets/RelativisticColonyShip/Scenes/RCS_Demo.unity` を開いて再生すると、加速 → 反転 → 減速をループする（Space で最初から）。
3. 自分のシーンでは `Prefabs/RelativisticColonyShip.prefab` を置く。LODGroup 付き（画面高 30% / 8% / 1.2% で切替）。

FBX やテクスチャを差し替えたときは、メニュー `Tools/Relativistic Colony Ship/Build Prefab` でインポート設定・マテリアル・LOD・クリップ・デモシーンを作り直せる。

### アニメーション（Legacy の Animation コンポーネント）

| クリップ | フレーム（24 fps） | 内容 |
|---|---|---|
| `Accelerate` | 1–48（ループ） | 加速。ポッドは後方へ噴射 |
| `Turnaround` | 48–264 | 推進停止 → ドッキングスリーブ退避 → 居住区ヨー 180°・各ポッド 180°（外向き 3.5° の傾き付き）→ 再結合 → 再点火 |
| `Decelerate` | 264–312（ループ） | 減速。ポッドは前方・外向き 3.5° へ噴射 |

スクリプトからは `GetComponent<Animation>().Play("Turnaround")`。居住区を手動で回す場合、ヨー軸は `Habitat_YawPivot` のローカル +Z（＝船の上方向）。

### マテリアルとテクスチャ（URP Lit）

- タイリング 4 種: BaseMap = `T_*_BaseColor`、Normal = `T_*_Normal`（OpenGL / +Y）、Metallic と Occlusion = `T_*_MaskURP`（R = 金属度、G = AO、A = 滑らかさ。HDRP のマスクマップと同じ並び）。
- パレット: 16×16 の色見本（ポイントサンプリング、ミップなし）。発光は `T_Palette_Emission` × Emission 色（HDR 強度 6）。
- 環境: 金属は映り込む環境が無いと黒く見える。デモシーンは `T_Env_Reflection`（明るいグラデーション）を反射用キューブマップ、`T_Space_Stars` をスカイボックスに使う（Blender の Cycles 版と同じ考え方）。自分のシーンでもリフレクションプローブか環境キューブマップを用意すること。
- ポストプロセス（デモ）: Tonemapping ACES ＋ Bloom。

## Unreal Engine（未検証）

- `RelativisticColonyShip.fbx` を取り込む。LOD は `_LOD0/1/2` の名前で並んでいる。
- 法線マップは OpenGL 形式なので、テクスチャ設定で **Flip Green Channel** をオンにする。
- `T_*_ORM`（R = AO、G = Roughness、B = Metallic）が Unreal 標準の ORM 並び。
- Unreal の前方は +X。向きはインポート時の回転オプションで合わせる。

## glTF / Godot など（未検証）

- `.glb` は LOD0 のみ。アニメーションは 1 本（`Scene`、1–312 フレーム、15 チャンネル）。
- glTF には加算合成が無いので、噴射炎はアルファブレンドで近似している。

## 作り直し

```bash
blender -b --factory-startup --python export_game_assets.py -- --out game_export --tex 2048
```

`--tex 1024` でテクスチャを軽くできる。設計チェック（`export_report.json` の `invariants`）が 1 つでも FAIL なら書き出しを中止する。

## 既知の制約

- 居住区内部（`Habitat_Interior` / `Habitat_Props`、47,352 三角形）は閉じたドラムの内側にあり、通常は見えない。断面演出に使わないなら削除してよい。
- 噴射炎・レーザーは単純なメッシュ。本番ではエンジンの VFX（VFX Graph、Niagara など）に置き換えるのが望ましい。
- 当たり判定用メッシュは含まない（必要なら LOD2 を MeshCollider に使う）。
