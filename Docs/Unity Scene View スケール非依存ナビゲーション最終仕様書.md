# Unity Scene View スケール非依存ナビゲーション最終仕様書

## 1. 概要

本機能は、UnityのScene Viewにおいて、微小スケールから惑星・恒星間スケールまで、可能な限り同じ操作感で視点移動できるナビゲーションシステムを提供する。

固定のメートル毎秒ではなく、現在見ている対象までの論理距離を `Navigation Scale` として使用し、WASD移動量を決定する。

設計上、次の3概念を完全に分離する。

| 概念 | 意味 |
|---|---|
| Selection | 左クリックで選択した編集対象 |
| Normal Navigation | 画面中央で見ているスケールを基準にした移動 |
| Surface Anchor | 明示的に指定した表面・点を基準にした一時的な移動 |

右クリックやSurface Anchor操作によって、Unityの `Selection` は変更しない。

---

## 2. 基本用語

### Current

現在のWASD移動に使用するNavigation Scale。

Overlay上で編集可能とし、Navigation Scaleの唯一の実値として扱う。

### Previous

単純な1フレーム前の値ではない。

主に次の用途で保持する。

- 表面への接近開始直前のNavigation Scale
- Currentを手入力する直前の値
- EscapeScaleの計算基準

### SmoothedScale

接近・離脱の傾向を判定するための平滑化値。

Currentは即時更新するが、SmoothedScaleはCurrentを対数空間で指数移動平均した値とする。

### EscapeScale

表面すれすれでCurrentが極端に小さくなった場合に、表面から脱出するための一時的な尺度。

```text
EscapeScale = sqrt(Current × Previous)
```

実装ではオーバーフローを避けるため、対数空間の中間値として計算する。

### Logical Object

Navigation Anchorの対象単位。

1つのLogical Objectは、複数の子GameObject、Renderer、Collider、LogicalTransformを含められる。

表面積、Bounds、コンポーネント表示、近似表面距離は、原則としてこのLogical Object単位で集計する。

---

## 3. 入力仕様

| 操作 | 動作 |
|---|---|
| `LMB` | Unity標準のSelection |
| `RMB` | Normal Fly Navigation開始 |
| `RMB + WASD` | 現在のNavigation Scaleで移動 |
| `RMB + マウス移動` | FPS型の視点回転 |
| `RMB + Ctrl` | Surface Anchorを有効化 |
| `Ctrl + RMB` | Surface Anchorを有効化 |
| `Ctrl Release` | Surface Anchor解除、Normal Flyへ復帰 |
| `RMB Release` | Fly Navigation終了 |
| `RMB + Wheel` | 速度を1段階変更する（上スクロールで加速） |
| `F` | Unity標準フォーカス＋Navigation Scale更新 |

`Ctrl → RMB` と `RMB → Ctrl` のどちらの順序も許可する。

キーの組み合わせをショートカット文字列として判定するのではなく、RMBとCtrlの押下状態および、それぞれのDownイベントを基準に状態遷移させる。

---

## 4. Normal Fly Navigation

### 4.1 開始

RMBを押すとNormal Fly Navigationを開始する。

RMBを押している間、マウスカーソルは非表示またはロックし、画面中央にクロスヘアを表示する。

視点回転はFPS型とする。

```text
カメラ位置は変えない
向きだけを変更する
```

回転感度はNavigation Scaleに依存させず、すべてのスケールで一定とする。

### 4.2 Perspective時のCurrent

Perspective Scene Viewでは、画面中央Rayが最初に認識した表面までの論理距離をCurrentとする。

```text
Scene View Camera
        ↓
画面中央Ray
        ↓
対象表面
        ↓
Current
```

対象中心ではなく、表面までの距離を使用する。

画面中央の対象が変わった場合、Currentは即座に新しい距離へ更新する。

小さい物体が一瞬中央に入った場合も、Currentの更新自体は遅延させない。

### 4.3 Rayが何にも当たらない場合

Perspective時に画面中央Rayが何にも当たらない場合、Currentは変更しない。

```text
Hitなし
→ Currentをそのまま保持
```

移動時間や移動距離による自動拡大は行わない。

Hitなしの間は、移動速度の基準にCurrentを使わない。

Currentは「見ている対象までの距離」であり、見ている対象が無いとき、その値は速度の
根拠として意味を持たない。Hitが外れた瞬間にCurrentが直前の値のまま残り、
それを速度基準に使い続けると、何もない方向を向いた途端に速度が固定されて動けなくなる。

Hitなしの間は**定数速度モード**へ切り替える（§18.2）。

```text
Hitなし
→ 速度基準 = ConstantSpeedBase × SpeedMultiplier
→ Currentは保持したまま速度には使わない
```

### 4.4 Orthographic時

Orthographic Scene ViewのNormal Flyでは、表面距離ではなく `orthographicSize` をNavigation Scaleの基本値として使用する。

```text
Normal Fly
→ Current = orthographicSize基準
```

Orthographicでは、カメラと表面の距離が変わっても画面上の見た目の大きさが変化しないためである。

---

## 5. Surface Anchor

### 5.1 対象の決定

Surface Anchor対象は、Ctrlが有効になった瞬間の画面中央クロスヘアから判定する。

RMBを押した瞬間の対象は固定しない。

```text
RMB
→ Normal Fly

視点を回転

Ctrl Down
→ その瞬間の画面中央から対象を取得
→ Surface Anchor開始
```

Ctrlを先に押している場合は、RMB Down時点の画面中央から対象を取得する。

### 5.2 対象がない場合

Ctrlが有効になった瞬間に対象が存在しなければ、Ctrl操作を無視する。

```text
Ctrl Down
→ Hitなし
→ Surface Anchorには移行しない
→ Normal Flyを継続
```

### 5.3 Anchor位置

Anchor位置の取得優先順位は次のとおり。

```text
Renderer
↓
Collider
↓
Omni.Logical.Transform.position
```

Rendererが存在する場合は、見た目の表面を優先する。

RendererがなければCollider表面を使用する。

RendererもColliderもなければ、Omni.Logical.Transform.positionを点Anchorとして使用する。

### 5.4 Anchorの固定

Surface Anchor有効化時に、次の情報を固定スナップショットとして保存する。

- 論理Anchor位置
- 表面法線
- Anchor対象名
- 反応したコンポーネント情報
- Logical Objectの論理Transform
- 近似形状情報
- 表面積情報

Anchor確定後に元オブジェクトが移動しても、Navigation基準は追従しない。

元オブジェクトが削除、非表示、無効化されても、Ctrlを離すまでAnchorは維持する。

元オブジェクトの形状を利用できなくなった場合は、固定されたAnchor Pointへフォールバックする。

### 5.5 Currentの切り替え

Surface Anchorへ入るときは、現在のCurrentからAnchor距離へ短時間で補間する。

極端なスケール差を自然に遷移させるため、補間は対数空間で行う。

```text
Current = 100 km
Anchor Distance = 2 m

100 km
→ …
→ 2 m
```

Surface Anchor中は、画面中央Rayが別の物体へ移っても無視する。

Currentの基準は、固定Anchor Pointまでの論理距離とする。

### 5.6 Ctrl Release

Ctrlを離した瞬間にSurface Anchorを解除する。

補間は行わず、Normal Flyの基準へ即時復帰する。

Perspectiveで中央RayがHitしている場合は、その表面距離をCurrentへ即時設定する。

PerspectiveでHitがない場合はCurrentを保持する。

Orthographicでは `orthographicSize` 基準へ即時復帰する。

### 5.7 RMB Release

RMBを離した瞬間に次を解除する。

- Fly Navigation
- Surface Anchor
- Anchor Point
- Anchor Mask
- Anchor Label
- クロスヘア
- 候補表示

ただし、次の値は保持する。

- Current
- Previous
- Speed倍率

---

## 6. 重なった候補の切り替え

同じ画面位置に複数のAnchor候補が重なっている場合、連続した `Ctrl + RMB` 操作で候補を順送りする。

```text
1回目 → Object A
2回目 → Object B
3回目 → Object C
4回目 → Object A
```

短押し・長押しの区別は行わない。

各クリック時に現在の候補をAnchorとして使用し、Anchor Pointと対象名を表示する。

RMBを離すとAnchor自体は解除するが、候補サイクルのインデックスだけを一時的に保持する。

サイクルを継続する条件は次の両方。

- 前回と一定ピクセル以内
- 前回から一定時間以内

いずれかを満たさなくなった場合、候補サイクルを最前面から再開する。

位置しきい値と時間しきい値はProject Settingsで調整可能にする。

---

## 7. Anchor候補判定

### 7.1 候補対象

視点移動の足掛かりとなるオブジェクトは、多いほどよいという原則を採用する。

Logical Object内に存在する次の要素は、状態にかかわらず候補へ含める。

- Renderer
- Collider
- Trigger Collider
- `Renderer.enabled == false`
- `Collider.enabled == false`
- 非表示オブジェクト
- 非アクティブGameObject
- LogicalTransformのみのオブジェクト

Navigation対象を除外する専用Layer、Tag、除外コンポーネントは設けない。

### 7.2 透明オブジェクト

透明・半透明オブジェクトの候補判定順は、Unity標準のクリック選択ルールに合わせる。

独自の透明度しきい値は設けない。

### 7.3 RMBを押していない状態

通常時は、マウスカーソル下にある候補をリアルタイムで検出する。

カーソルがオブジェクト表面をなぞるたびに候補表示を更新する。

### 7.4 RMB押下中

RMB中はマウスカーソルではなく、画面中央クロスヘア下の候補を毎フレーム更新する。

Ctrlを押すと、その時点で表示されている候補をSurface Anchor化する。

### 7.5 LogicalTransformのみの対象

RendererもColliderも持たないLogicalTransformは、位置に小さな点または十字マーカーを表示する。

```text
◇
ObjectName
[Omni.Logical.Transform]
```

Navigation Scaleは、Scene View視点からLogicalTransform.positionまでの距離とする。

---

## 8. Anchor候補の表示

### 8.1 候補輪郭

Anchor候補は、Unity標準の選択輪郭に近いシルエット抽出を使用し、独自の破線輪郭として描画する。

Boundsを箱として表示する方式にはしない。

見えている部分と隠れている部分を区別する。

- 可視部分：通常の破線
- 遮蔽部分：別パターンの薄い破線をX-ray表示

### 8.2 破線サイズ

破線の太さと間隔は、Logical Objectの論理サイズへ対数的に追従させる。

基本のLogical Boundsは、Logical Object以下の全Rendererを統合して求める。

通常はBoundsの対角長を代表値として使用する。

極端に細長いBoundsでは、次の幾何平均を使用して過剰な太さを防ぐ。

```text
RepresentativeSize
= cbrt(sizeX × sizeY × sizeZ)
```

最終的な画面上の線幅と破線間隔は、この代表サイズを対数変換して決定する。

係数はProject Settingsで調整可能にする。

### 8.3 Selectionとの同時表示

左クリックSelection中の対象がAnchor候補になった場合、両方の表示を維持する。

```text
Unity標準Selection輪郭
+
Anchor候補の破線輪郭
```

Selectionを弱めたり隠したりしない。

---

## 9. Active Anchorの表示

### 9.1 Anchor Mask

Surface Anchor確定中は、候補用破線輪郭をActive Anchor専用表示へ切り替える。

Active Anchorは輪郭ではなく、Logical Object全体の表面に画面基準のマス目状マスクを表示する。

- 水平・垂直方向は画面基準
- 視点やオブジェクトの回転には追従しない
- 網目間隔は画面上のピクセルサイズ固定
- 極小物体でも巨大物体でも同じ密度に見える

遮蔽状態は次のように表示する。

- 可視部分：通常の網目
- 遮蔽部分：薄い網目をX-ray表示

Selection済み対象をAnchorした場合は、次を同時表示する。

```text
Unity標準Selection輪郭
+
Anchor Mask
+
Anchor Point
```

### 9.2 Anchor Point

Anchorした具体的な表面位置に `⊙` マーカーを表示する。

```text
⊙ ObjectName
  [MeshRenderer] [BoxCollider ×3] [Omni.Logical.Transform]
```

用語を次のように統一する。

| 名称 | 表現 |
|---|---|
| Anchor Mask | オブジェクト表面の網目マスク |
| Anchor Point | 表面位置の `⊙` |
| Anchor Label | オブジェクト名 |
| Component Hint | コンポーネント型表示 |

Anchor LabelはCtrlを押している間、常時表示する。

名前は省略せず全文表示する。

### 9.3 Anchor Pointが遮蔽された場合

Anchor Pointが画面内に投影できるが、物体や他のオブジェクトに隠れている場合は、点線または半透明の `⊙` と名前を前面表示する。

これにより、位置を追跡できる一方で、直接見えていないことも判別できる。

### 9.4 Anchor Pointが画面外に出た場合

画面端に方向マーカーを表示する。

```text
← ObjectName
  Nearest Surface: 12.4 km
  Surface Area: 3.20 km²
```

表示内容は次のとおり。

- Anchor方向
- 対象名
- 視点からLogical Objectの最も近い表面までの近似距離
- Logical Object全体の表面積

Anchor Pointが画面内へ戻ったら、画面端マーカーを即座に消し、通常の `⊙ + 名前` 表示へ戻す。

---

## 10. コンポーネントヒント

候補表示時とActive Anchor中の両方で、対象名の下に反応したコンポーネント型を表示する。

表示はHoverした瞬間に即時表示する。

抽象カテゴリ名ではなく、実際の型名を使用する。

```text
ObjectName
[MeshRenderer ×2]
[SkinnedMeshRenderer]
[BoxCollider ×3]
[Omni.Logical.Transform]
```

同じ型が複数存在する場合は、型名を1回だけ表示し、個数を付ける。

異なる実型は別々に表示する。

表示順は次のカテゴリ順。

```text
Renderer系
↓
Collider系
↓
Omni.Logical.Transform
```

Anchor位置決定に実際に使用したコンポーネントを強調しない。

ポップアップがScene View端からはみ出す場合は、左右・上下の表示方向を自動で反転し、画面内へ収める。

---

## 11. 表面積

画面端マーカーに表示するSurface Areaは、視点から見えている面積ではなく、Logical Object全体の実表面積とする。

Logical Object配下の全RendererとMeshを対象にする。

次のRendererも含める。

- 非表示Renderer
- `Renderer.enabled == false`
- 非アクティブGameObject配下のRenderer

LogicalTransformの論理スケールを反映する。

均一スケールが2倍なら、表面積は4倍になる。

非一様スケールでは単純な `scale²` を使わず、スケール適用後の各三角形面積として評価する。

Mesh形状の表面積はキャッシュする。

次の場合に変更を検知して再計算する。

- Procedural Mesh更新
- 頂点変更
- Skinned Mesh形状更新
- Mesh差し替え
- LogicalTransformスケール変更

毎フレーム無条件には再計算しない。

RendererまたはMeshを持たない対象では、Surface Areaを `—` と表示する。

---

## 12. 最短表面距離

画面端マーカーの距離は、Anchor Pointまでの距離ではなく、Scene View視点からAnchor対象の最も近い表面までの近似距離とする。

毎フレーム更新する。

計算対象はLogical Object全体。

優先順位は次のとおり。

```text
Collider
↓
Renderer Bounds
↓
Omni.Logical.Transform.position
```

Logical Object内に複数Colliderがある場合、全Colliderから最も近い距離を採用する。

次のColliderも計算対象に含める。

- Trigger Collider
- `Collider.enabled == false`
- 非表示オブジェクト配下
- 非アクティブGameObject配下

Colliderが1つでも存在する場合はColliderを優先する。

Colliderがなければ、Logical Object全体のRenderer Boundsを使用する。

ColliderもRendererもなければ、Omni.Logical.Transform.positionまでの距離を使用する。

厳密な全三角形最近傍検索は行わず、ColliderまたはBoundsによる軽量な近似値とする。

Anchor元オブジェクトが削除された場合は、Anchor有効化時の固定スナップショットまたはAnchor Point距離へフォールバックする。

---

## 13. Currentの手動入力

### 13.1 用途

手動入力は、主に何もない空間を移動する場合に使用する。

ManualモードやHoldモードは別途設けない。

Currentを直接編集するだけとする。

```text
Current = 1 AU
```

は `1 AU/s` を意味しない。

「現在1 AUスケールで移動する」という意味である。

### 13.2 自動値による上書き

手動値は一時値である。

PerspectiveでRMB開始時またはFly中に有効な表面を検出した場合、Currentを表面距離で即時上書きする。

```text
手入力 Current = 1 AU

RMB
→ 表面Hit 500 km
→ Current = 500 km
```

Hitがなければ手動値を維持する。

OrthographicのNormal Flyでは `orthographicSize` が優先される。

Surface Anchorを有効にした場合は、Anchor距離へ補間して上書きする。

### 13.3 手入力時の他の値

Currentを手入力した場合は次のように更新する。

```text
Previous = 入力前のCurrent
Current = 入力値
SmoothedScale = 入力値
Approaching状態 = 解除
Escape状態 = 解除
```

Surface Anchor中にCurrentを手入力した場合は、手入力を優先し、Surface Anchorを解除する。

### 13.4 入力中のキー

Current入力欄にキーボードフォーカスがある間は、UI入力を最優先する。

次のキーをNavigationへ渡さない。

- RMB
- WASD
- Z
- C
- Ctrl

### 13.5 不正値

次の入力は拒否し、直前の有効値へ戻す。

- 0
- 負数
- 解析不能な文字列

Currentには固定の最小値・最大値を設けないが、手入力値は正の値でなければならない。

---

## 14. 単位と数値表示

### 14.1 対応単位

手入力では次の単位に対応する。

```text
nm
μm
mm
cm
m
km
AU
ly
pc
```

### 14.2 単位なし入力

単位なしの数値は、直前に使用した入力単位を引き継ぐ。

直前に単位付き入力をしていない場合は、Current欄に現在表示されている単位を使用する。

```text
表示が 1.00 km
入力が 100
→ 100 km
```

### 14.3 自動単位表示

Currentが自動更新された場合は、値ごとに読みやすい単位へ自動変換する。

手入力した後は、その入力単位を維持する。

その後、自動値でCurrentが上書きされた時点で、自動単位表示へ戻る。

Previous、SmoothedScale、EscapeScaleはCurrentの単位へ揃えず、それぞれ独立して読みやすい単位を使用する。

### 14.4 有効数字

距離およびNavigation Scale系の値は、有効数字3桁を基本とする。

```text
1.23 km
12.3 m
123 m
```

### 14.5 科学表記

Overlay全体を通常表記と科学表記で切り替えられる。

科学表記時は、距離の基本単位をメートルへ統一する。

```text
1.23e9 m
```

科学表記への切り替えは、Current入力欄を含むOverlay全体へ即時反映する。

科学表記中でも `1 AU` や `10 km` の入力を受け付ける。

入力確定後はメートル基準の科学表記へ変換する。

科学表記のON/OFF状態はProject Settingsに保存する。

初期状態もProject Settingsで設定可能にする。

---

## 15. Current、Previous、Smoothed、Escape

### 15.1 Current

WASD移動に使用する生のNavigation Scale。

通常Flyでは検出値へ即時更新する。

接近判定用の平滑化とは分離する。

### 15.2 Previous

Previousはフレーム履歴ではなく、接近前または明示変更前の基準値とする。

主な更新タイミングは次のとおり。

- 初期化時：Currentと同期
- 接近開始時：接近開始直前のSmoothedScaleで固定
- 接近終了時：現在値へ再同期
- Current手入力時：入力前のCurrent
- Fフォーカス時：Currentと同期
- Scene Viewリセット時：Currentと同期

### 15.3 SmoothedScale

対数空間でEMAを計算する。

概念式は次のとおり。

```text
SmoothedLog
= Lerp(
    SmoothedLog,
    log(Current),
    alpha
  )

SmoothedScale
= exp(SmoothedLog)
```

SmoothedScaleは接近・離脱判定専用であり、通常移動速度へ直接使用しない。

### 15.4 EscapeScale

```text
EscapeScale
= exp(
    (log(Current) + log(Previous)) / 2
  )
```

CurrentとPreviousの桁数上の中間値とする。

---

## 16. 接近判定と脱出処理

### 16.1 接近開始

次の両方を満たした場合にApproaching状態へ入る。

1. SmoothedScaleが継続的に減少している
2. カメラ移動に、Hit表面法線の内向き成分がある

概念的には次の判定となる。

```text
SmoothedScale decreasing
AND
dot(moveDirection, surfaceNormal) < -threshold
```

Approaching開始時に、Previousを接近開始直前のSmoothedScaleで固定する。

Currentは平滑化せず、中央Rayの生距離へ即時更新し続ける。

### 16.2 接近状態の解除

外向き入力が一瞬発生しただけでは解除しない。

SmoothedScaleがPrevious付近まで十分に回復した時点でApproaching状態を解除する。

解除しきい値はProject Settingsで調整可能にする。

解除時はPreviousを現在の安定スケールへ再同期する。

### 16.3 最小値

Current自体には最小値を設けない。

表面へ極端に近づけば、Currentは極小値まで下がることを許可する。

### 16.4 脱出方向

脱出方向は、Anchor Pointまたは現在Hitしている表面の法線を基準に判定する。

```text
dot(moveVector, surfaceNormal) > 0
→ 表面から外向き
```

Anchor Pointから離れる方向ではなく、面の法線方向を使用する。

面に沿った横移動は脱出方向と判定しない。

### 16.5 脱出速度

移動ベクトルを次の成分へ分解する。

- 表面法線の外向き成分
- それ以外の成分

外向き成分にはEscapeScaleを使用する。

面へ近づく成分および面に沿う成分にはCurrentを使用する。

```text
通常成分
→ Current基準

外向き脱出成分
→ EscapeScale基準
```

固定の `0.1 m/s` のような最低速度は使用しない。

表面法線を持たないLogicalTransform点Anchorでは、法線ベースのEscape処理を適用しない。

---

## 17. WASD移動速度

速度基準は、画面中央RayがHitしているかどうかで切り替える。

### 17.1 Hitあり

基本速度は、Navigation Scaleに比例させる。

```text
BaseMoveSpeed
= NavigationScale × NavigationSpeedRatio
```

最終速度は次のようにする。

```text
FinalMoveSpeed
= BaseMoveSpeed × SpeedMultiplier
```

Escape中はNavigationScale部分にEscapeScaleを使用し、SpeedMultiplierは最後に掛ける。

Speed倍率をCurrent、Previous、SmoothedScale、EscapeScaleへ混ぜない。

### 17.2 Hitなし（定数速度モード）

Currentを速度基準に使わない（§4.3）。目標速度は段数から直接決める。

```text
TargetSpeed
= ConstantSpeedBase × SpeedMultiplier
```

目標速度へは瞬時に切り替えず、対数補間で近づける。

```text
RampedSpeed(t + dt)
= RampedSpeed(t) × (TargetSpeed / RampedSpeed(t)) ^ (dt / ConstantSpeedRampSeconds)
```

`ConstantSpeedRampSeconds` 経過でちょうど目標速度へ到達する。加速方向・減速方向の
どちらも同じ式で扱う。

Hitあり → Hitなしへ切り替わった最初のフレームだけ、`RampedSpeed` を直前フレームの
実速度で初期化する。急停止してから加速し直す挙動を避けるためである。

---

## 18. Wheel速度倍率

RMB中のみWheelを受け付ける。

```text
RMB + Wheel上
→ 速度を1段階上げる

RMB + Wheel下
→ 速度を1段階下げる
```

段数の意味はHit状態で変わるが、**段数そのものは共有する**。

| 状態 | 段が意味するもの |
|---|---|
| Hitあり | Currentに掛ける倍率（§17.1の`SpeedMultiplier`） |
| Hitなし | `ConstantSpeedBase` に掛ける倍率（§17.2の`SpeedMultiplier`） |

Hit⇔Hitなしを跨いでも段数をリセットしない。「どれくらいの速さで飛んでいたか」の
連続性を保つためである。

1段階の倍率は `SpeedStepRatio`（Project Settings、既定4.0）とする。

例（既定値の場合）：

```text
… ×0.0625
→ ×0.25
→ ×1
→ ×4
→ ×16 …
```

Wheelの1ノッチにつき1段階だけ変更する。

`Event.delta.y` はデバイス・OSによって1ノッチあたりの値が異なり、トラックパッドは
連続値を送ってくる。`ScrollStepThreshold` を跨いだ分だけ1段ずつ進め、端数は次の
入力へ持ち越す。

速度段階には上限・下限を設けない。

LogicalScalarまたは倍率表現の可能範囲まで使用可能にする。

速度倍率はRMBを離した後も保持する。

Fフォーカスでもリセットしない。

Overlayには段階数ではなく倍率だけを表示する。

```text
Speed ×16
Speed ×0.25
```

速度変更はUndo/Redo対象にしない。

### 18.1 Z/Cを使わない理由

以前はZ/Cキーに割り当てていたが、廃止した。

Z/Cは他のショートカット（Pivot/Local切り替え等）に割り当てられている可能性があるため
`Event.Use()` で消費できず、押すたびに両方の副作用が同時に起きていた。消費すれば
既存の操作を壊し、消費しなければ衝突する、というどちらも成立しない状態だった。

Wheelは飛行中だけ消費すればよい。Unity標準のWheel処理（`SceneViewMotion.HandleScrollWheel`）は
飛行中のカメラ速度を変更するだけで、その値はNative Fly抑止が毎フレーム打ち消しているため、
横取りしても既存操作を壊さない。

### 18.2 1回のイベントで進む段数の上限

マウスホイールの高速スピンやOS側のホイール加速で、1回の`ScrollWheel`イベントの`delta.y`が
閾値の何十倍にもまとまって届くことがある。上限が無いと1フレームで段数が数十段跳ね上がり、
定数速度モード（§17.2）の目標速度が桁違いに大きくなって、1フレームの移動量だけで
安全域（§26.5）を超えてしまう（実機で確認済みの不具合）。

`ScrollStepMaxPerEvent`（Project Settings、既定3）で、1回のイベントにつき進める段数を
打ち切る。上限に達した分の端数（蓄積値）は次のイベントへ持ち越さず捨てる。持ち越すと
「速く回した分だけ後から遅れて反映される」という別の混乱を生むためである。

これは**段数そのものへの上限ではない**。§18が明記するとおり段数に上限・下限は無く、
ホイールを繰り返し回せばどこまでも進められる。制約されるのは1回の入力イベントで
一気に進める量だけである。

---

## 19. Fフォーカス

FでSelection対象へフォーカスした後、フォーカス後の視点から対象表面までの論理距離をCurrentへ設定する。

RendererまたはColliderを持たないLogicalTransformでは、視点からLogicalTransform.positionまでの距離をCurrentへ設定する。

Fは明示的なスケールジャンプとして扱う。

```text
Current = フォーカス後の距離
Previous = Current
SmoothedScale = Current
Approaching = false
Escape = false
```

Speed倍率は維持する。

---

## 20. Overlay

### 20.1 目的

Overlayは設定パネルだけではなく、操作ヒント兼Navigation状態表示として使用する。

特に、ユーザーがRMBを押した後にCtrl操作を発見できる構成にする。

### 20.2 通常表示

```text
Navigation

Current    12.4 km
Previous   100 km
Speed      ×4

RMB        Fly
Ctrl       Anchor
Wheel      Speed
```

### 20.3 RMB押下中

```text
Fly Navigation

WASD       Move
Ctrl       Surface Anchor
Wheel      Speed
RMB Release Exit
```

### 20.4 Surface Anchor中

```text
Surface Anchor

WASD         Move
Wheel        Speed
Ctrl Release Normal Fly
RMB Release  Exit
```

### 20.5 詳細展開

通常表示ではCurrent、Previous、Speedと操作ヒントを表示する。

詳細展開時は次を追加表示する。

```text
State
SmoothedScale
EscapeScale
Approaching判定
```

Overlayは次の3段階表示を持てる。

1. 詳細表示
2. Compact表示
3. Unity標準Collapsed表示

### 20.6 Current編集とコピー

Currentの値をクリックすると編集モードへ入る。

Currentの横には専用コピーアイコンを置く。

Previous、SmoothedScale、EscapeScaleは値クリックでコピーする。

コピー文字列には単位を含める。

```text
12.3 km
1.23e9 m
```

コピー成功時は、値の近くに `Copied` を一時表示する。

OverlayにはNavigation状態のリセットボタンを置かない。

---

## 21. 入力競合

### 21.1 Overlayと独自UI

Overlayまたは独自UI上でRMBした場合、UIを優先する。

Navigationを開始しない。

テキスト入力中もUIを優先する。

### 21.2 Transform Gizmo

Transform Gizmo上のRMBはNavigation開始を許可する。

通常のTransform操作はLMB主体のため、RMB Navigationを優先する。

### 21.3 Scene Gizmo

Scene View右上のScene Gizmo上では、Unity標準操作を優先する。

独自Navigationを開始しない。

### 21.4 Wheel

RMB押下中のWheelは速度段階の変更に使用し、`Event.Use()` で消費する（§18）。

RMBを押していない間のWheelはUnity標準のズームへそのまま委譲する。

---

## 22. Scene Viewごとの状態

各Scene Viewは、Navigation状態を独立して持つ。

```text
Scene View A
Current = 10 km
Speed = ×4

Scene View B
Current = 2 mm
Speed = ×0.25
```

片方の操作が他方へ影響してはならない。

保持する主な状態は次のとおり。

- Current
- Previous
- SmoothedScale
- EscapeScale
- Approaching状態
- Speed倍率
- Surface Anchor
- 候補サイクル状態

---

## 23. 初期値とリセット

初期Navigation Scaleのデフォルトは `1 m`。

```text
Current   1 m
Previous  1 m
Speed     ×1
```

初期値はProject Settingsで変更可能にする。

次の場合、Scene View固有のNavigation状態をリセットする。

- Scene Viewを閉じた
- Sceneを切り替えた
- Prefab Stageを切り替えた
- Domain Reload
- スクリプト再コンパイル

リセット対象は次のとおり。

- Current
- Previous
- SmoothedScale
- EscapeScale
- Approaching状態
- Speed倍率
- Surface Anchor
- 候補サイクル

RMBを離しただけではCurrentとSpeedをリセットしない。

---

## 24. Play ModeとPrefab Mode

### Play Mode

Play Mode中も独自Navigationを使用可能にする。

変更するのはScene View自身の論理視点のみ。

次のゲーム状態へ影響させない。

- Game Camera
- 実行中のLogicalTransform
- Logical Origin
- ゲーム側Transform
- 物理状態

### Prefab Mode

Prefab ModeおよびPrefab Stageでも通常Scene Viewと同じ機能を使用可能にする。

- RMB Fly
- Ctrl Surface Anchor
- Wheel速度調整
- Anchor候補表示
- Overlay表示

---

## 25. Undo / Redo

次のNavigation状態はUndo/Redo対象にしない。

- Current
- Previous
- SmoothedScale
- EscapeScale
- Speed倍率
- Scene View論理視点
- Surface Anchor
- 候補サイクル

Project Settingsの変更はUndo/Redo対象にする。

Undo/Redo後の設定値は、開いているScene Viewの次回更新またはRepaint時に反映する。

---

## 26. Project Settings

次の項目をProject Settingsへ公開する。

- Default Navigation Scale
- NavigationSpeedRatio
- SmoothedScaleの対数EMA係数
- 接近開始判定しきい値
- 接近解除しきい値
- Surface Anchor切り替え補間時間
- 候補破線の対数サイズ係数
- 候補破線の太さ
- 候補破線の間隔
- Anchor Maskの網目ピクセル間隔
- 重なり候補サイクルの時間しきい値
- 重なり候補サイクルのピクセルしきい値
- Wheelの1段階倍率（SpeedStepRatio）
- 定数速度モードの基準速度（ConstantSpeedBase）
- 定数速度モードの到達秒数（ConstantSpeedRampSeconds）
- Wheelの1ノッチ判定しきい値（ScrollStepThreshold）
- Wheelの1イベントで進む段数の上限（ScrollStepMaxPerEvent）
- Scene Viewカメラの物理ピボットが表現できるとみなす座標の限界
  （CameraPivotFloatLimit。安全域境界キューブ・グリッド用の限界とは別の値）
- 科学表記のON/OFF
- 科学表記の初期状態

初期値系設定は、既に開いているScene ViewのCurrentやSpeedを即時変更しない。

次回のScene View作成またはリセット時から適用する。

動作・表示パラメータは、開いているScene Viewの次回更新時に反映する。

Project Settingsには `Reset to Defaults` を用意する。

Reset to Defaultsを実行しても、現在開いているScene ViewのNavigation状態は即時リセットしない。

設定値だけを初期化し、次回のScene Viewリセットまたは新規作成時から初期値を使用する。

---

## 26.5 安全域と高精度ビューポート

Navigation Scaleは光年規模まで扱えるが、Unity標準のScene Viewカメラは
`sceneView.pivot`（`Vector3` = float32）でしか位置を表現できない。この節は
「論理的にはそこへ行けるが、物理表現がそれに追いつかない」領域の扱いを定める。

### 26.5.1 位置の正本

Scene Viewの位置の正本は、Scene Viewごとに持つ固定小数点の論理ピボットである。
`sceneView.pivot` はその**表示用の再構成結果**であって、正本ではない。

論理ピボットが限界（`CameraPivotFloatLimit`、既定1,000,000m）の外にあるとき、
物理ピボットはその位置を表現できないため原点へ固定する。

**この限界はオブジェクトの安全域（`Omni.Logical.PhysicalSafety.Limit`、既定10000m。
finite proxy切替・境界キューブ・グリッド用）とは別の値**である。両者は互いに独立した
判定であり、共有していたのは同じ既定値だっただけである。メインのジオメトリ描画は
固定小数点の正本から再構成されるためカメラの物理ピボットとは無関係（§26.5.2）だが、
剛体アンカー対象とグローバルシェーダー材質は物理ピボットから導出したカメラ位置を
直接読むため（§26.5.6）、こちらはより広い範囲まで物理表現を保つ意味がある。

### 26.5.2 高精度（仮想）ビューポート

対数(Radial)および比較モードのScene Viewでは、世界を論理ピボット基準で描く
高精度ビューポートを使う。このとき物理ピボットが原点に固定されていても、
描画は論理ピボットを基準に行われるため**正しく見える**。

高精度ビューポートは、収集対象のうち**実際に描かれる**Rendererが全て高精度
オブジェクト相対座標に対応している場合にのみ有効になる。

**この経路で必ず隠されるRendererは、有効性を判断する対象に含めない。**

対数Scene Viewでは、LogicalTransform配下で未対応マテリアルのRendererを
`forceRenderingOff` で必ず隠す。隠される以上、仮想原点へ移っても誤配置しようがない。
LogicalTransform配下**でない**未対応Rendererは素のfloat座標でそのまま描かれるため、
こちらは高精度ビューポートを無効化する。

> **この規則が無いと何が起きるか（実際に踏んだ）**
> 未対応マテリアルの`Cube`が1個あるだけで高精度ビューポート全体が無効化され、
> Scene Viewは安全域の外を表現する手段を失った。その結果、論理ピボットが安全域外へ
> 出た瞬間に物理ピボットが原点へ固定され、飛行するとワールド原点が画面中央へ
> 吸い寄せられ、どれだけ速度を上げても1歩も進まなくなった。しかもその`Cube`は
> 対数Scene Viewでは**一度も描かれない**。

### 26.5.3 高精度ビューポートが使えない場合

安全域の外へ出ること自体は禁止しない。ただし正しく描けないことを明示する。

- 位置はクランプしない。物理ピボットが権威となり、Unityのfloatが許す限り進める
- Overlayに理由付きの警告を表示する
  - 高精度ビューポートが無効なとき: **どのRendererが原因かを名指しする**
  - 論理位置がfloatで表現できないとき: 対数Scene Viewでのみ正しく表示される旨

原因の特定にログの実測が必要な状態にしてはならない。UIが直接名前を出す。

### 26.5.4 正本と物理ピボットの所有権

同じフレームで両方を書いてはならない。所有者は次の1つに定める。

| 状態 | 権威 | 動作 |
|---|---|---|
| 高精度ビューポート有効 | 論理ピボット（正本） | 正本から物理ピボットを再構成する |
| 高精度ビューポート無効 | 物理ピボット | 並進を物理ピボットへ適用し、正本をそこから再導出する |

飛行経路とパン・オービット経路で所有者が食い違うと、正本と物理ピボットが際限なく
乖離する（実機では正本2.3e29mに対し物理ピボット(1067, 334, -586)という状態に陥った）。

### 26.5.5 Overlayの位置表示

Overlayの `Logical:` 表示と位置入力欄は、**必ず正本から求める**。

物理カメラのTransformから逆算してはならない。安全域の外では物理ピボットが原点へ
固定されるため、正本が遥か彼方にあっても「もっともらしい小さな値」が表示され、
利用者は迷子になったことに気付けない。

位置入力欄は正本を直接書き換えるため、安全域の外へ出てしまった場合の復帰手段として
機能しなければならない。

### 26.5.6 物理ピボットを直接読む経路（既知の限界）

高精度ビューポートが有効な間、メインのジオメトリ描画（LogicalTransform配下のRenderer・
Terrain）は固定小数点の正本から再構成されるため、物理ピボットが原点へ固定されていても
正しく描ける（§26.5.2）。

**ただし次の2経路だけは、物理ピボットから導出したカメラ位置を直接読んでおり、
物理ピボットが原点へ固定されると誤った位置で描かれる。**

- グローバルシェーダープロパティ（カメラ単位のMaterial Property Blockを持たない
  ShaderGraph・フルスクリーンマテリアル）
- 剛体アンカー対象（カメラに追従する非ワープ対象）

これらは正本から独立した経路へまだ接続されていない既知の限界であり、`CameraPivotFloatLimit`
を大きく取ることで実務上遭遇しにくくしているが、限界そのものを無くすものではない。

---

## 27. 状態遷移概要

```text
Idle
 │
 │ RMB Down
 ▼
Normal Fly
 │
 ├─ 中央Hitあり
 │    → Currentを即時更新
 │    → 速度基準 = Current
 │
 ├─ 中央Hitなし
 │    → Current維持（速度には使わない）
 │    → 速度基準 = ConstantSpeedBase × Speed（対数補間で到達）
 │
 ├─ Wheel上
 │    → Speed 1段階上げる
 │
 ├─ Wheel下
 │    → Speed 1段階下げる
 │
 ├─ Ctrl Down + 候補あり
 │    → Surface Anchor
 │
 ├─ Ctrl Down + 候補なし
 │    → Normal Fly継続
 │
 └─ RMB Release
      → Idle
      → Current / Speed保持


Surface Anchor
 │
 ├─ 中央Ray変化
 │    → 無視
 │
 ├─ C / Z
 │    → Speed変更
 │
 ├─ Current手入力
 │    → Anchor解除
 │    → 手入力値採用
 │
 ├─ Ctrl Release
 │    → Normal Flyへ即時復帰
 │
 └─ RMB Release
      → Idle
      → Anchor完全解除
```

---

## 28. 実装上の中核原則

1. Currentは即応値とする  
2. SmoothedScaleは判定専用とする  
3. SelectionとNavigation Anchorを混ぜない  
4. Surface Anchorは固定論理位置として扱う  
5. 表示上のスケールではなく、論理スケールを基準にする  
6. 移動速度へ固定メートル値を導入しない  
7. 速度倍率はNavigation Scaleから独立させる  
8. 非表示・無効・非アクティブ要素も足掛かりとして活用する  
9. 候補、確定Anchor、Selectionを異なる視覚表現で示す  
10. すべてのScene View状態をScene Viewインスタンス単位で保持する  

---

## 29. 完了条件

本仕様の実装は、少なくとも次を満たしたとき完了とする。

- Perspectiveで表面距離に応じてWASD速度が変化する
- 空間ではCurrentが勝手に変化しない
- OrthographicではorthographicSize基準で操作できる
- RMB中にCtrl操作のヒントが読める
- CtrlをRMBの前後どちらで押してもAnchorできる
- Ctrl時点の画面中央対象をAnchorできる
- Ctrl ReleaseでNormal Flyへ即時復帰する
- RMB ReleaseでAnchorが完全解除される
- Selectionが変更されない
- 候補は破線輪郭、Active Anchorは網目マスクで区別される
- 遮蔽部分がX-ray表示される
- Anchor Point、対象名、コンポーネント型が表示される
- 画面外Anchorに方向、名前、距離、表面積が表示される
- 重なった候補を連続Ctrl+RMBで切り替えられる
- Currentを手入力して空間移動できる
- 自動Hit時に手動Currentが上書きされる
- 接近時にPreviousが固定される
- 法線外向き移動でEscapeScaleが使用される
- Wheelで速度を無制限に段階変更できる
- 中央Hitが無いとき、定数速度モードで対数補間しながら飛べる
- 安全域の外でも、警告付きで移動でき、位置表示が正本と一致する
- CurrentとSpeed倍率が混ざらない
- 複数Scene Viewが独立して動作する
- Play ModeとPrefab Modeで使用できる
- Domain Reload、Scene切替、Stage切替で安全にリセットされる
- Project Settingsから調整と初期化ができる