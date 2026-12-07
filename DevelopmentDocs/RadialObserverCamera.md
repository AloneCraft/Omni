# Radial 観察カメラ

`RadialCamera` が見ている「変形後の世界」を、別のカメラから外側へ引いて見るための Rig です。Editor の Scene View「客観」比較表示（[RadialComparisonDisplay.md](RadialComparisonDisplay.md)）と同じ契約を、Game／Player のカメラで使えるようにします。

## 構成

`Assets/Omni/Core/Runtime/Observer/Prefabs/RadialObserverRig.prefab`（生成器 `RadialObserverRigBuilder` が正本。手編集しない）。シーンには Omni Manager のタブの並びの右の「観察カメラを置く」で置く（選択中の GameObject があればその子。`GameObject > Omni` のメニューは 2026-11-17 に廃止）。

```text
RadialObserverRig       RadialObserverRig（登録・仮想論理視点・枠取り・レイアウト）
 ├─ Focus               全枠が共有する注視点（Rig 原点＝ワープ中心 C に対する変形後の位置）
 └─ Slot_*              Orbit / Front / Right / Top / Iso の5枠
     ├─ Camera          Camera + UniversalAdditionalCameraData + CinemachineBrain
     └─ VCam            CinemachineCamera + OrbitalFollow(Sphere) + RotationComposer + RadialObserverOrbit + RadialObserverChannelGuard
```

| asmdef | 内容 | Cinemachine |
| --- | --- | --- |
| `Omni.RadialObserver` | Rig・Slot・枠取り・レイアウト | 不要 |
| `Omni.RadialObserver.Cinemachine` | Orbit・ChannelGuard | 必要（`com.unity.cinemachine` と Input System が無い環境ではコンパイル対象外） |
| `Omni.RadialObserver.Editor` | Prefab 生成器 | 必要（同上） |

## 契約

- 観察 Camera に `RadialCamera` を付けない。付けると描画 Camera 自身が中心（Owner）になり、メインカメラの変形後の姿を見られない。ワープ元は `RadialGlobalWarpSourceRegistry.Register` で結び付ける。
- Omni Manager の対数切替は、観察 Rig の枠 Camera へ `RadialCamera` を追加・有効化しない（`OmniCameraScanner.IsRadialSwitchTarget`）。`TerminalScene` のように `SceneMetaData` が Root 以外のシーン直下を非アクティブにするシーンでは、Rig は `SceneMetaData.Root` の子に置く。
- Rig 配下に `Omni.Logical.Transform` を置かない（Rig 配下は C を原点とする有限の描画空間で、論理座標を持たない）。`OmniValidator` が検出するのは、同じ GameObject に Logical Transform と Cinemachine の Brain／vcam が同居する場合だけ（Critical）で、Rig 配下のほかの位置は検出しない。観察 Camera の論理 Eye は、登録時に渡す `SceneViewRenderContext`（Pivot＝ソースの論理位置 C、PhysicalPivot＝Rig 原点、`isComparisonMode:true`）から `C + (camera.position − rig.position)` として得る。Rig 自体は動かさない。
- 平行投影の Camera は使わない。Radial は平行投影では常に恒等になり、変形後の世界を見られない。固定角度の枠（Front／Right／Top／Iso）も透視で作る。
- 観察枠の Virtual Camera は枠ごとの専用 `OutputChannel`（Channel01〜05）に置き、枠の Brain をそのチャンネルだけにする。有効化時点で存在する他の Brain からは、そのチャンネルを外す（無効化で戻す）。有効化より後に作られた Brain は対象外。
- ソースの `RadialCamera` が無効・破棄・未発見の間は、Registry の登録を外し、全枠の Camera を無効にする（枠が消える）。
- Rig は既定で Play モードだけで動作する。`RunInEditMode`（既定オフ）をオンにした Rig だけ、Edit モードでも登録と枠の表示を行う（`ExecuteAlways`。オフの Rig は Edit モードで登録せず、枠の Camera も変えない。Edit モードでオフへ戻すと登録を外して枠を消す）。Edit モードの更新は Editor の player loop が回るときだけなので、毎フレーム動かすには利用側で `EditorApplication.QueuePlayerLoopUpdate` を呼ぶ（CosmicScale のデモ）。

## 枠取り（遠距離・巨大スケール）

変形後の世界は有限（`F(M·d)` は距離の対数に比例）なので、枠は固定の距離で取る。`RadialObserverFraming.CreateFixedDistanceFrame` は、注視点を C（Rig 原点）に固定し、カメラ距離を `DistanceInScale × S`（`RadialObserverRig` の設定。既定 40、範囲 5〜200。S = `RadialSettings.RadialScale` = 1）とする。対象の位置や大きさは枠取りに使わない。境界球の半径は距離の 0.4 倍で、近遠クリップを決めるためだけに使う。距離の変化は `RadialObserverOrbit` が log 空間で平滑化する。FOV は Slot の値を使い、aspect は距離に影響しない。

## レイアウト

| プリセット | 内容 |
| --- | --- |
| `OrbitWipe` | 周回枠1つを画面の隅へ小さく。時間変化する異常を探す |
| `FixedGrid` | 固定4枠を2×2で大きく。角度ごとの静止確認・画像回帰 |
| `Combined` | 周回枠を大きく、固定4枠をその横に縦に並べる |

枠は画面内に収まり、重ならない（`RadialObserverTests`）。

## 検証状況

- 検証済み: 枠取り数学、レイアウト、Registry、Prefab の構成（`run-editmode-tests:Omni.Editor.Manager.Tests.RadialObserverTests`）。
- 未検証: 観察 Camera の GPU 描画（対象画素の実在、Scene View 客観との一致、Play 中の二次 Camera で Legacy の Radial Renderer が写らない問題 [CurrentWork.md の RENDER-BRG-MV-001 (1)]、Observer カリングとの整合）。描画の合否はこの文書に書かない。`CurrentWork.md` の OBSERVER-001 を参照。
