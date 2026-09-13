# Omni Interaction Stage Scenes

Galaxyの実データだけで選択・Fフォーカス・安全圏表示を調査すると、Logical座標、Radial投影、GPU Picking、キャッシュ、BRGのどこで壊れたかを切り分けられない。単純Sceneから実Galaxyへ同じ実入力・GPU証拠を保ったまま条件を増やし、最初に失敗する段階を原因境界とする。

## 基礎段階 S00〜S05

| Stage | Scene | 追加される要素 | 必須確認 |
| --- | --- | --- | --- |
| S00 | `S00_StandardPrimitive` | 通常Transform・通常Rendererのみ | MoonのHit/Miss、輪郭、F |
| S01 | `S01_LogicalNear` | Omni.Logical.Transform（近距離） | S00と同じ結果 |
| S02 | `S02_LogicalFarRadial` | 遠距離Logical・RadialCamera | 遠距離Hit、輪郭、Fで中央化、2回目Fで近距離化 |
| S03 | `S03_BoundaryComposition` | 安全圏内外のCameraと対象 | 面/線1px以内、深度順Alpha Blend |
| S04 | `S04_CachedPopulation` | 65対象・イベント駆動キャッシュ | 100 Repaint再走査0、操作結果不変 |
| S05 | `S05_GalaxyRepresentativeBrg` | Galaxy代表階層・34 BRG候補 | BRG選択、輪郭、F遠/近切替、空クリック解除 |

## Galaxyへの累積段階 S06〜S10

各Sceneは直前段階へ条件を追加する。`Invoke-OmniGalaxyBisection.ps1`はS05と実Galaxyを端点にし、単調な失敗を半分ずつ（二分探索）調べる。「2分」は時間ではなく、探索区間を半分へ分け続ける意味である。

| Stage | 主Scene | 追加される条件 |
| --- | --- | --- |
| S06 | `S06_ActualGalaxyAssets` | 合成Primitiveを実GalaxyのMesh／Materialへ置換 |
| S07 | `S07_DuplicateNameIslands` | 同名Moonと複数Logical island |
| S08A〜S08 | `S08A_TransparentRingsOnly`、`S08B_AmbientFlatBaseline`、`S08Y_GalaxyKeyLightFlat`、`S08Z_GalaxyKeyLightSkyboxFlat`、`S08_TransparentRingAndSkybox` | 透明Ring、Flat Ambient、Key Light、Galaxy Skybox、Galaxy ambient色を一条件ずつ累積 |
| S09A〜S09 | `S09A_GalaxyLineupOnly`、`S09B_GalaxyAllIslands`、`S09C_GalaxyCameraVolume`、`S09D_GalaxyCaptionCanvas`、`S09_GalaxyHierarchyDirectorDisabled` | 実Universe、全island、Camera／Volume、Caption、Audio、無効Director rootを順に追加 |
| S10 | `S10_GalaxyCloneDirectorEnabled` | Galaxy Directorを有効化した完全clone |
| Final | `Assets/Scenes/Galaxy/Galaxy.unity` | 元Scene path、Scene単位BRG manifest、実Editor lifecycle |

## S08の局所二分

累積探索でS08周辺に境界が出た場合は、Galaxy全体へ戻らず次の直交差分で原因条件を分解する。

| Scene群 | 分離する条件 |
| --- | --- |
| `S08D`〜`S08J` | Exact Lineup／Universe／Moonと合成階層の差 |
| `S08K`／`S08L` | Moon周辺Lineupを内側／外側の半集合へ分割 |
| `S08M`〜`S08P` | Mercury、Mars、Venus、Earthを半分ずつ組合せ、最小の相互作用対象を確定 |
| `S08Q`〜`S08X1` | Mercuryの空間情報、描画情報、Collider、Position、Rotation、Scaleを直交分割 |
| `S08Y1`／`S08Z1` | Logical値とnative Transform値を相互交換し、どちらの表現が原因か確定 |

## 実行と合格条件

基礎Scene生成は`build-interaction-test-scenes`、中間Scene生成は`build-galaxy-bisection-scenes`、構成契約は`run-interaction-stage-tests`と`run-galaxy-intermediate-scene-tests`を使う。累積実入力探索は`Tools/Invoke-OmniGalaxyBisection.ps1`を使い、結果を`TestResults/GalaxyFull/<run-id>/bisection-results.json`へ保存する。

Scene/Material生成中のdomain reloadで途中中断しないよう、Radial sidecar生成はSceneビルダーへ混在させない。S02以降をRadial表示するときは、通常Sceneと同じくOmni Managerの「不足を生成」を先に実行する。検証Sceneは加算ロードし、利用者が開いているdirty Sceneを保存・破棄・閉鎖しない。

キャッシュなしはS00〜S03の診断条件に限定し、製品の既定経路へ戻さない。どの段階も`SceneView.SendEvent`やSelection直接設定だけでは合格にしない。最終合格は実Galaxyを外部Windows入力で操作し、`SelectionClickApplied`、`SelectionOutlinePresented`、`FocusFrameApplied`、対象Instance IDマスク、カラーGPU画素が同じrun-idで揃った場合だけとする。

## U-08 RMB視点操作の段階検証

RMB視点操作は、Scene内容を増やす二分探索とは独立に、座標・入力・描画の層を
S00→S02→S05→実Galaxyの順に積み上げる。前段が失敗したまま後段の結果で代替しない。

| Stage | 追加される検証条件 |
| --- | --- |
| S00 | 通常Transformで直立／Top／Bottom／任意rollからRMB横・縦・斜めdrag。View基準の既存行列とroll姿勢のWorld基準、累積delta、イベント分割不変性を確認 |
| S02 | Logical eye/pivotとRadial表示を加え、Quaternion、論理camera、対象ID画素が同じ向きへ更新されることを確認 |
| S05 | BRG所有対象、GPU Picking、選択輪郭、安全域描画を加えても入力軸と対象画素が変わらないことを確認 |
| Galaxy | 実階層、実Material、Scene単位BRG manifest、Editor lifecycle上で外部Windows RMB入力を確認 |

2026-08-31時点で、PerspectiveのS00は4姿勢×3入力の12/12セル、S02／S05／Galaxyは
90度roll＋水平入力の代表セルが実Windows入力とGPU画像で合格した。各セルは操作後10 Repaintを待ち、
期待Quaternion誤差0度、姿勢drift 0度、論理eye不変を確認している。Orthographic／2D／Rotation Lockと、
全結果を束ねる単一親run-idは未完了であり、このPerspective結果から合格を推定しない。

外部入力protocolは左クリック専用実装を流用せず、右ボタンのdown／move／upを明示的に記録する。
各姿勢で開始・終了のforward/up/right、World Euler表示、論理eye/pivot、入力受信数、対象IDマスク、
カラーGPU画像を同一run-idへ保存する。OverlayのX/Y/Zは`World Euler`であり、U-08の操作軸の
Source of Truthとして使用しない。
