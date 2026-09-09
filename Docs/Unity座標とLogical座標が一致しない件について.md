# Unity座標とLogical座標が一致しない件について（2026-08-22、現状記録）

## 課題

Omniオーバーレイの `Unity: (x, y, z)` と `Logical: 位置` が、基準カメラ(Observer)モードで
どれだけ移動しても一致しない。

> 基準カメラを設定して、空間をどんなにいどうしてもUnity座標とLogical座標が異なるのはおかしい
> シーンビュー標準はUnity,Logical座標は一致するはず？
> シーンビュー対数は異なるはず
> 基準カメラはUnity,Logical座標は一致するはず？

## 確定した事実

### 2行の差を決める式

```
Logical - (Unity + Origin) = LogicalPivot - sceneView.pivot - Origin
```

`cameraDistance`も回転も完全に相殺されるため、一致するかどうかは
**「物理ピボット(`sceneView.pivot`)が正本(`LogicalPivot`)の1:1の写しかどうか」**だけで決まる。

### 物理ピボットとは

Unityの Scene View は視点を `pivot`(Vector3, float32)・`rotation`・`size`(→`cameraDistance`)の
3値で保持する。カメラの実位置はこの3値からの逆算値でしかない。オービット・パン・ネイティブ飛行・
ギズモ・ピッキング・Fキーフォーカスは、すべてUnity純正のクローズドソースなコードが
`sceneView.pivot`を直接読み書きして実現している。こちらのコードが割り込める隙間はない。

一方、このプロジェクトは視点の正本を`ViewportState.Pivot`という128bit固定Q95.32で
持っている（**正本はすでにLogicalで保持されている**。floatの写しが不要になったわけではない）。
`sceneView.pivot`は、正本から毎フレーム作られる**Unity純正機能向けの写し**であり、
「物理ピボット」はこの写しを指す。

### モード別の一致条件

`d := max(|LogicalPivot - Origin|の各成分)`

| モード | `ApplyLogicalViewportPhysicalState`が呼ばれるか | 上限 | 一致するか |
|---|---|---|---|
| 標準(Unity) | 呼ばれない（`UsesVirtualViewport==false`） | 10,000m（表示のみに影響） | **常に一致**（正本がpivotの差分を鏡写しにする不変条件による） |
| 対数(Radial)自己中心 | 毎フレーム | 1,000,000m | `d≤1e6`なら一致。超えると原点ピン留めで不一致（⚠表示あり） |
| 基準カメラ(Observer) | 毎フレーム | 1,000,000m | `d≤1e6`なら一致。超えると「Rの物理位置＋対数圧縮」で不一致（**⚠表示なし**） |

ユーザーの「対数は異なるはず」という想像は逆。対数圧縮が掛かるのはオブジェクトの配置であって、
カメラ自身の座標はfloatで表現できる限り正本と1:1のまま。

### しきい値が2つあり、片方しか画面に出ていない

| 用途 | 値 | どこで見えるか |
|---|---|---|
| オブジェクトの有限プロキシ切替・境界キューブ・グリッド | `Omni.Logical.PhysicalSafety.Limit` = 10,000m | Omni Debugの「安全域 (m)」 |
| 標準モードの物理ピボット上限 | 同じく10,000m | 同上（間接的） |
| **対数/基準カメラモード**の物理ピボット上限 | `CameraPivotFloatLimit` = **1,000,000m** | **Project Settingsのみ。オーバーレイに出ない** |

`Omni.Logical.SceneViewViewportController.ResolveCameraPivotFloatLimit`がモードで切り替える。

### しきい値を変えても一致は直らない

`CameraPivotFloatLimit`(L)が効くのは「1:1で写してよい範囲」と「ズーム上限(L×0.25)」の2箇所だけ。
float32のulp（表現できる最小刻み）は値の大きさに比例して粗くなる。

| L | float32の刻み | 起きること |
|---|---|---|
| 1,000 | 約0.06mm | ほぼ常にピン留め/圧縮。不満が最悪化 |
| 10,000 | 約1.2mm | オブジェクト側と同精度だが範囲が狭い |
| 1,000,000（現状） | 約6cm | ギズモ・オービットが実用的に成立する限界として選択済み |
| 1,000,000,000 | 約64m | ピボットが64m刻みに量子化。`cameraDistance`が64m未満だと
`pivot+offset`がfloatで丸められカメラ位置が消える。純正機能が壊れる |

さらに、実測（`目−中心=35.02m`の逆写像、`SmoothLinearLog, S=1`）から**現在の論理位置は
約1e10〜1e11 m**と判明。Lを1e9にしても届かず、1e11まで上げると刻みが約8kmになる。
**この距離ではどんなしきい値でも2行は一致できない。**

→ 結論: 「一致させる」方向の対策は成立しない。「なぜ違うかを画面に出す」が正しい方向。

## 確定した表示側の欠陥（3件、未修正）

1. **基準カメラモードでは警告が一切出ない** —
   `IsLogicalPositionRepresentable`は`TryResolveObserverModeGizmoPivot`を先に試すが、
   これはRが有限なら実質常に成功する。一方`ApplyLogicalViewportPhysicalState`は
   素の変換を先に試す。**2つの関数で経路の優先順位が逆**なため、診断APIが実際に
   使われた経路を報告できていない。
2. **標準モードでは逆に誤警告が出る** — 標準モードの上限は10,000mなので、
   ±10,000mを超えると2行は一致しているのに「⚠ ピン留め中」と精度警告が出る（偽陽性）。
3. **「目の上書き」の⚠が基準カメラモードで誤発火する** — 基準カメラモードでは
   目≠ワープ中心が正常かつ必要な状態だが、現状は0.001mを超えると必ず⚠が出る。

## 修正済み（2026-08-22）: 圧縮空間の差分を1:1で正本へ積む単位不整合

基準カメラモードでWASD移動しても「Unity座標は変わるが見た目もLogicalも変わらない」という
形で実際に踏まれたため、当初「今回は保留」としていたこの1件を先行して修正した。

`AbsorbViewportDelta`が経路（`ViewportState.PivotWritePath`、新設）を見て、
`ObserverWarped`（対数圧縮後の物理ピボット）のときは生差分の1:1加算をスキップし、
`TryReconstructObserverModeLogicalPivot`（`RadialSettings.TryUnmap`経由の逆写像、新設）で
`currentPivot`1点から論理ピボットを丸ごと再構成する方式に変更。詳細は
`unity-scene-view-iterative-wolf`計画ファイルの該当セクション、および
`Omni.Logical.SceneViewViewportController.cs`の`TryReconstructObserverModeLogicalPivot`のdocを参照。
EditModeテスト`passed=265/failed=9`（既知の9件のみ、新規4件合格）で検証済み、実機確認待ち。

## 検討したが今回は実装しない1件（記録のみ）

- **基準カメラ/比較モードで`ClampCameraDistance`が一度も走らない** —
  `SyncClippingPlanes`が`UseGameCameraAsWarpCenter`（`ComparisonMode`と同一
  バッキングフィールド）で早期returnする。結果、`cameraDistance`が無制限に伸び、
  `TryResolveNativeGizmoPivot`の2段目が**論理位置が安全域内でも**失敗しうる
  （圧縮経路への転落条件が想定より広い）。

## 次にやるとすれば（未着手）

「どの経路でpivotを決めたか」を`ApplyLogicalViewportPhysicalState`の3分岐（素の変換／
Observer圧縮／原点ピン留め）で**決めた時点に記録**し（`Omni.Logical.OmniCullingDebug.NoteWarpMode`と
同じパターン）、Omniオーバーレイ・Omni Debugへその記録から注記・警告を組み立て直す。
推測での再計算をやめ、実際に使った経路と一致させることで、上記の欠陥1・2・3を解消する。

保留した2件（単位不整合／`ClampCameraDistance`）は、上記の診断が実機に入ってから、
実際にどちらが効いているかを見て着手判断する。
