---
id: guide.observer-camera
status: draft
description: "対数で縮んだ世界を、別のカメラから外側へ引いて見る RadialObserverRig の用途、置き方、レイアウト、設定、守ること。Cinemachine と Input System が要る。"
---
# 観察カメラ

観察カメラは、対数レンダリングで縮んだ世界を、外側から眺めるための Rig(カメラのまとまり)です。主カメラが見ている絵は変えずに、その世界が、どう縮んで置かれているかを、別のカメラで確かめられます。

## 観察する目と、写像の中心を見分ける

主観で一直線に見える物を客観側から見ます。写像の中心から見た向きが保たれていても、横から見れば物と物の間隔が詰まっていることが分かります。

<iframe class="omni-interactive" src="../../Shared/Interactive/radial-world-explorer/index.html" title="観察する目と、写像の中心を見分ける" loading="lazy" height="820"></iframe>

[図を別のタブで開く](../../Shared/Interactive/radial-world-explorer/index.html)

## 目的

対数レンダリングでは、遠くの物は、主カメラの近くへ縮められて描かれます。観察カメラは、その縮んだ世界を、主カメラの外から見ます。Scene View の「客観」の比較表示と同じ約束を、Game View や Player のカメラで使えるようにします。

## 使う場面

- 縮んだ世界の形を、人に見せたいとき(デモの俯瞰など)。
- 遠くの物が、時間とともに、おかしな動きをしていないかを探すとき。
- 角度ごとに、縮んだ世界を、静止した画像で確かめたいとき。

## 操作

### 置く

1. Omni Manager のタブの並びの右にある、「観察カメラを置く」を押します。
2. Cinemachine が入っていないプロジェクトでは、導入の確認が出ます。「導入」を押すと、Cinemachine のパッケージを入れます。スクリプトの再コンパイルの後で、もう一度「観察カメラを置く」を押します。
3. Scene に、`RadialObserverRig` の Prefab が置かれます。Hierarchy で GameObject を選んでいると、その子に置かれます。

メニューの「GameObject」からは置けません。

Rig を動かすには、次が要ります。

| 要る物 | 版 |
| --- | --- |
| Cinemachine(`com.unity.cinemachine`) | 3.0.0 以上。観察カメラを使うプロジェクトに追加します |
| Input System(`com.unity.inputsystem`) | 1.0.0 以上 |
| RadialCamera を持つ主カメラ | 観察する元(ソース)になります |

Cinemachine と Input System が無い環境では、観察カメラの Component は、コンパイルの対象になりません。

### 見る

Play すると、画面の隅に観察の枠が出ます。

- 周回の枠は、ゆっくり自動で回ります。枠の上で右ボタンをドラッグすると回せます。ホイールで距離を変えられます。最後の操作から、一定の時間が経つと、自動の周回に戻ります。
- 固定の枠は、決まった角度から見ます(Front、Right、Top、Iso)。

ソースの RadialCamera が、無効・破棄・未発見の間は、枠が消えます。画面の右下に、Radial が OFF であることが出ます。Radial を有効にすると、枠が戻ります(RadialCameraToggle の F8 など)。

### 構成

```text
RadialObserverRig       Rig 本体(登録、レイアウト、枠取り)
 ├─ Focus               すべての枠が共有する注視点
 └─ Slot_*              Orbit / Front / Right / Top / Iso の 5 つの枠
     ├─ Camera          Camera と、Cinemachine の Brain
     └─ VCam            Cinemachine の Virtual Camera と、操作の Component
```

Rig の Prefab を、手で作り直さないでください。

## 設定項目

### RadialObserverRig

| 項目 | 意味 | 既定値 | 範囲 |
| --- | --- | --- | --- |
| Source | 観察する元の RadialCamera。空なら、MainCamera の RadialCamera、無ければ Scene の中の RadialCamera を、0.5 秒に 1 回探す | 空 | RadialCamera |
| Distance In Scale | 中心から観察カメラまでの距離を、Radial の尺度 S の何倍にするか。S は現在 1 なので、描画空間での距離と同じ | 40 | 5 から 200 |
| Layout | 枠の並べ方 | OrbitWipe | OrbitWipe、FixedGrid、Combined |
| Corner | 枠を寄せる画面の隅 | BottomRight | BottomRight、BottomLeft、TopRight、TopLeft |
| Orbit Wipe Area | OrbitWipe の周回の枠の一辺。画面の幅・高さに対する比 | 0.3 | 0.05 から 1 |
| Grid Area | FixedGrid と Combined が占める範囲の一辺。画面の幅・高さに対する比 | 0.6 | 0.1 から 1。FixedGrid は 1 まで、Combined は 0.8 まで |
| Base Depth | 観察の枠の `Camera.depth` の基準。各枠は、この値に枠の番号を足す。主カメラの depth より大きくする | 10 | 数値 |
| Include Unwarped Culling Volume | 観察のカリングに、通常の視錐台も含める。Scene View の比較表示と同じ設定 | オン | オン、オフ |
| Run In Edit Mode | オンにすると、Edit Mode でも枠を登録して表示する | オフ | オン、オフ |
| Focus | すべての枠が共有する注視点。Rig の直下の子にする | Prefab で設定済み | Transform |
| Slots | 観察の枠の配列 | Prefab で設定済み(5 つ) | RadialObserverSlot の配列 |

### レイアウト

| 名前 | 内容 | 向いている用途 |
| --- | --- | --- |
| OrbitWipe | 周回の枠 1 つを、画面の隅に小さく置く | 時間で変わる異常を探す |
| FixedGrid | 固定の 4 枠を、2×2 で大きく置く | 角度ごとの静止した確認、画像の比較 |
| Combined | 周回の枠を大きく置き、固定の 4 枠を、その横に縦に並べる | 全体を見ながら、角度ごとに確かめる |

枠は、画面の中に収まり、互いに重なりません。

### 枠(RadialObserverSlot)

枠は、Prefab の 5 つです。

| 番号 | 枠 | 種類 | Yaw | Pitch |
| --- | --- | --- | ---: | ---: |
| 0 | Orbit | 周回 | 0 | 25 |
| 1 | Front | 固定 | 0 | 0 |
| 2 | Right | 固定 | 90 | 0 |
| 3 | Top | 固定 | 0 | 89 |
| 4 | Iso | 固定 | 45 | 35.264 |

枠の Camera の画角(Field Of View)は、Prefab では、周回の枠が 50 度、固定の 4 つの枠が 35 度です(5 から 120)。

### 周回の枠の操作(RadialObserverOrbit)

| 項目 | 意味 | 既定値 |
| --- | --- | ---: |
| Spin Degrees Per Second | 自動の周回の速さ(度/秒)。`Time.timeScale` の影響を受けない | 12 |
| Resume Delay Seconds | 最後の操作から、自動の周回に戻るまでの時間(秒) | 3 |
| Drag Degrees Per Pixel | 右ボタンのドラッグ 1 ピクセルあたりの回転(度)。枠の内側にマウスがあるときだけ効く | 0.2 |
| Zoom Per Scroll Unit | ホイールの 1 目盛りあたりのズーム | 0.0015 |

## 設定を変えたときの結果

- **Distance In Scale を大きくする。** 観察カメラが、縮んだ世界から遠ざかり、世界が小さく見えます。
- **Layout を変える。** 枠の数と大きさが変わります。
- **Run In Edit Mode をオンにする。** Edit Mode でも、枠を表示します。Edit Mode では、Editor の player loop が回るときだけ更新されます。毎フレーム動かすには、`EditorApplication.QueuePlayerLoopUpdate` を呼びます。
- **カメラまでの距離。** 対象の位置や大きさでは決まりません。縮んだ世界は有限の大きさなので、固定の距離で見ます。

## ほかの機能との関係

- 縮んだ世界の形は、[放射対数写像の定義](../05_TechnicalReference/radial-mapping.md)にあります。「3D で確かめる」の図で、主観と客観を並べて見られます。
- Scene View の「客観」は、Rig を使わずに、同じ見え方を Editor で出します([Scene View の操作](scene-view.md))。
- 切り替えは、観察カメラの枠の Camera へ、RadialCamera を足しません([カメラの管理](camera.md))。

## 注意

- 観察のカメラに、RadialCamera を付けないでください。付けると、そのカメラ自身が中心になり、主カメラの縮んだ世界を見られません。付いていると、Console に警告が出て、枠は登録されません。
- Rig の下に、`Omni.Logical.Transform` を置かないでください。Rig の下は、中心を原点にした、有限の描画空間で、Logical 座標は持ちません。
- 平行投影の Camera は使えません。写像が常に恒等になり、縮んだ世界を見られません。固定の枠も、透視投影で作ります。
- Rig は、Play Mode だけで動きます。Edit Mode で動かすには、Run In Edit Mode をオンにします。
- 観察カメラの GPU の描画(対象の画素が実際に描かれるか、Scene View の客観との一致、Play 中の Legacy の Radial の Renderer が写る問題)は、確かめていません。描画の結果は、この文書では保証しません。
- Cinemachine の Virtual Camera は、枠ごとの専用の出力チャンネル(Channel01 から Channel05)に置きます。有効にした時点で存在する他の Brain からは、そのチャンネルを外します。有効にした後で作られた Brain は、対象外です。

## 関連

- [RadialObserverRig の API](../APIReference/CSharp/Runtime/observer/radial-observer-rig.md)
- [RadialObserverSlot の API](../APIReference/CSharp/Runtime/observer/radial-observer-slot.md)
- [RadialObserverOrbit の API](../APIReference/CSharp/Runtime/observer/radial-observer-orbit.md)
- [Omni Manager の全体](omni-manager.md)
- [Scene View の操作](scene-view.md)
