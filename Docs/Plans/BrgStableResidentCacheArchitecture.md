# Omni BRG Stable Residentキャッシュ監査・移行設計

## 目的

Galaxyで成立したLogical姿勢の増分更新を、通常Scene Mesh全体へ拡張する。通常のMove / Rotate / Scale / Visibility変更ではResident Handleを維持し、影響属性とGPU slotだけを更新する。全Backend RebuildはScene/Backend/GPU layoutの寿命が変わる場合に限定する。

日常検証はGate 1→2→3とし、Manager全回帰は完成候補のGate 4で1回だけ実行する。

## 現行監査（変更前）

### Residentが保持するもの

`RadialSceneBatchBackend`は、sentinelを除くRendererごとに次のSoAを常駐保持する。

- current / previousのobject-to-world、world-to-object行列
- lightmap scale/offset、SH
- Radial使用フラグ、論理相対位置、指数、basis、normal basis、rigid anchor、label visibility
- local bounds、変換後bounds、Object Entity ID、enabled状態、static分類
- BatchKey順に平坦化したBatch情報とResident ID列
- `TransformAccessArray`
- Logical resident一覧と`Omni.Logical.Transform -> List<ResidentIndex>`逆引き

### IDとgeneration

- Scene Resident IndexはBuild時の収集順で`1..N`を割り当てる。Backend置換で再採番され、Stable Handleではない。
- 公開`RadialBatchRendererRegistry`にはfree-listと世代付きHandleがあるが、これは明示登録entryのHandleであり、稼働BackendのResident Index / GPU slotとは別物である。
- `BackendGenerationForDiagnostics`はBackendのactivate / releaseで進む。Transform、Bounds、Material等の用途別versionではない。
- 全体キャッシュには領域別`OmniRenderCacheVersionVector`があるが、Resident属性dirtyやGPU upload範囲の正本にはまだ接続されていない。

### 更新経路

- `Omni.Logical.Transform.RenderPoseChanged`は登録時の逆引きから対象Residentだけをdirty化する。同一Editor update内の通知は1 commitへ集約済み。
- Logical親子関係の包括変更は全Logical residentをdirty化する。
- 通常Transformは毎Backend Tickで全`TransformAccessArray`をBurst比較する。変更ResidentのCPU行列とboundsだけは更新するが、1件でも変わると行列配列4本を全GPU uploadする。
- Logical 1件の変更でもRadial関連配列11本を全GPU uploadする。
- Visibilityは`RadialSceneBatchVisibilityRelay`からResident Indexへ直接反映し、culling用CPU状態だけを変える。
- Material / Mesh / Renderer分類変更はResident局所更新ではなくEditor側のrefresh→Backend全再構築へ進む。

### 全Rebuildの発火元

- 初期化、明示Backend切替、Scene load / unload / active scene変更、Scene Manifest登録解除
- Editor Manifest変更、Scene open / close、Play Mode境界、Undo/Redo、Project変更
- ObjectChangeEventsの構造変更、Renderer / MeshFilter / Material / Mesh / Shader / 通常GameObject property変更
- 公開RegistryのRegister / Unregister / MarkDirty（DirtyFlagsの種類にかかわらない）
- sidecar準備後のEditor refresh

`hierarchyChanged`直結は既に廃止され、ObjectChangeEventsでTransform / Omni.Logical.Transform / Camera propertyを全Rebuildから除外している。この改善は維持する。

### CPU全走査とGPU全upload

- 初期化・Rebuild時にロード済み通常Sceneを全走査する。
- active Backendは毎Tick、通常Transform全件をBurst比較する。
- Logical依存解決は逆引き済みで、無関係Logical変更では全走査しない。
- GPUは初期化時に全uploadするほか、通常Transform 1件で行列4配列全体、Logical 1件でRadial 11配列全体をuploadする。

### Material / Batch / lifecycle

- Material binding、Batch membership、Transform resident stateはBackend全体の同じ寿命に束ねられている。
- Material変更時の局所Rebindはなく、全Rendererのsidecar検証、Batch分類、Native配列、GraphicsBuffer、所有権を再生成する。
- Scene close前はBackendを同期解放し、Domain Reload前も全Native資源とRenderer所有権を解放する。この安全契約は維持する。
- 致命的BRG障害は自動Legacy fallbackせず停止する。この障害契約も維持する。

## 採用設計

### 1. Stable Resident Handle

正規データフローを次へ固定する。

```text
Renderer Entity ID
  -> Stable Resident Handle(slot, generation)
  -> CPU Resident State
  -> GPU slot
```

- 同じRendererのMove / Rotate / Scale / Bounds / Visibility / Material rebindではHandleを変更しない。
- slot解放時だけgenerationを進め、free-listへ戻す。
- Backend候補構築は既存Rendererのslotを再利用するtransactionとし、構築失敗時は新規slot予約をrollbackする。
- Additive Scene追加やMaterial再分類でも既存Resident slotを維持する。
- Scene完全破棄、Domain Reload、GPU layout非互換変更はHandle寿命の終端としてよい。
- GPU配列は固定容量pageを使い、未使用slotはdisabledにする。容量超過だけをGPU layout Rebuild理由とする。

### 2. Resident属性dirtyとversion

内部dirtyを少なくとも次へ分離する。

- `Transform`: native current/previous行列
- `Logical`: logical relative / exponent
- `Basis`: logical basis / normal basis
- `Bounds`: local / mapped culling bounds
- `Visibility`: enabled / active
- `Material`: sidecar / instance property
- `BatchBinding`: BatchKey所属
- `Geometry`: Mesh / SubMesh

構造・Batch layout・GPU uploadにはResident dirtyとは別の単調versionを持たせる。カウンタを増やすためではなく、無関係な寿命を連鎖させないためだけに用いる。

### 3. 逆引き

- `Renderer Entity ID -> Stable Handle`
- `Renderer / MeshFilter / Material / Mesh -> affected Handle集合`
- `Omni.Logical.Transform -> affected Handle集合`
- `GPU slot -> Renderer / current binding`

Logical通知missは診断カウンタを進める。登録、Patch、Unregister、Scene reload後に双方向対応が一致しなければ、そのcommitを拒否する。

### 4. Update / Patch / Rebind / Rebuild

| 種別 | 変更 | 処理 |
| --- | --- | --- |
| Update | Position / Rotation / Scale / Bounds / Visibility | Handle維持、属性dirty、CPU/GPU slot部分更新 |
| Patch | Renderer追加 / 削除 | free-list slot追加・解放、局所所有権変更、Batch ID列再構成 |
| Rebind | Material / Mesh / Layer / Shadow / Lightmap等 | Handle維持、対象の依存とBatch所属だけ再評価 |
| Rebuild | Backend切替、Domain/Scene全寿命、GPU layout容量・schema変更 | Backend全体を原子的に置換 |

構造イベント時のmembership確認はcold pathで許可するが、差分だけをPatchする。Transform通知を構造検出の正本にしない。

### 5. Commit Scheduler

- 通知時はResident dirtyをORし、安全なEditor update / runtime Tickを1回だけ予約する。
- 同一Residentへの複数通知は1 commitへ集約する。
- commit順は`Patch -> Rebind -> CPU属性Update -> GPU upload -> 1 Repaint`とする。
- 通常Repaint、Camera移動、Scene View描画だけではcommitも全Scene走査も発生させない。

### 6. GPU部分upload

- changed Resident IDを重複除去して昇順化する。
- 昇順化は比較delegateを生成する`List<T>.Sort()`へ依存せず、IL2CPPでも割当0のin-place heap sortを使用する。
- 連続slotをrange mergeし、属性ごとの該当SoA範囲だけRaw `GraphicsBuffer`へ送る。
- 少数変更はsparse range、一定比率以上または初期化はfull uploadとする。
- 診断はupload API呼び出し数ではなく、unique Resident数とfull upload回数を記録する。
- VisibilityだけでGPU propertyが変わらない場合はGPU upload 0とする。

### 7. Material責務分離

- Authoring Material、sidecar binding、BatchKey、Transform stateを別責務にする。
- Transform変更はMaterial dependency / sidecar / BatchKeyを触らない。
- Material変更は対象ResidentのMaterial / BatchBindingだけを再評価し、Transform HandleとTransform SoAを維持する。
- U-08の証拠はGPU Instance ID maskを使い、検証用Authoring Material差し替えは行わない。

### 8. 診断スナップショット

差分比較できる固定値スナップショットとして次を公開する。

- Rebuild / Patch / Rebind / Commit回数
- Resident add / remove回数
- dirty unique Resident数
- Transform / Bounds / Material update数
- GPU upload unique Resident数、full upload回数
- dependency lookup miss数
- Structural / Transform / Bounds / Material / BatchLayout / Visibility / GPU Upload version

診断取得は明示時だけとし、通常描画へ文字列生成やManaged allocationを追加しない。

### 9. 動的Rendererのライフサイクル契約

- Play中に生成した`MeshRenderer`は`RadialBatchRendererRegistry.Register`で登録する。登録通知は同一Tickへ集約し、空きslotがある限り既存Backendと既存Handleを維持してPatchする。
- `Unregister`は生存中Rendererを自動Scene収集からも除外する。元Rendererの抑止を解除し、再度`Register`されるまでBRGへ勝手に戻さない。
- 登録Objectの破棄は更新ループを持たないLifecycle Relayから通知する。Registry entry、明示解除表、resident slotを世代照合して解放し、重複通知は1 Patchへ集約する。
- `GameObject.activeInHierarchy`は`ExecuteAlways`のVisibility Relayで追跡し、非アクティブ中もresident slotを保持する。
- `Renderer.enabled`を変更したランタイム生成物は、登録Handleに`MarkDirty(..., Visibility)`を通知する。可視IDだけを変更し、Transform/Material/GPU instance propertyを再送しない。
- EditorのGameObject生成・破棄・Component構造変更は`ObjectChangeEvents`からmembership Patchへ送る。Play中は公開Registryを正本とし、Editor通知による二重Rebuildを行わない。
- 固定GPU pageを越える追加だけは、新容量Backendを旧Backendの描画中に構築し、完全成功後に原子的に所有権を切り替える。既存Stable Handleは維持する。

### 10. Debug A/B比較

- `Omni > Debug > Stable Resident Cache (Incremental)`をチェック付きメニューとして提供する。
- 未設定時の既定値はONとし、Editor再起動後も`EditorPrefs`で選択を保持する。
- ONでは構造通知をPatch、Visibility通知をresident更新へ送る。
- OFFでは同じ通知を従来のBackend全Rebuildへ昇格する。Legacy Rendererへ自動Fallbackする設定ではなく、同じBRG描画条件でキャッシュ有無だけを比較する。
- 切替時は安全境界で一度だけRebuildし、Scene Viewを一度だけRepaintする。

## 実装状況（2026-09-02）

| 項目 | 状態 |
| --- | --- |
| Stable Handle / generation / free-list /固定page | 実装済み |
| Transform・Logicalのresident別dirtyとGPU部分upload | 実装済み |
| 動的Register・Unregister・破棄・非アクティブ・Renderer非表示 | 実装済み |
| 同一page内membership Patch | 実装済み |
| page上限時の原子的容量拡張Rebuild | 実装済み |
| `Omni > Debug`のキャッシュON/OFF（既定ON） | 実装済み |
| Material / Mesh / Layer等のresident局所Rebind | 未実装。現時点では厳格な全Rebuild |
| GalaxyのScene View／Edit／Play全Show・Shot受入 | 同一run 49/49で完了 |
| Galaxy DX12 Playerの300/1,000性能Gate | BRG／Omni culling／Resident、GC 0、CPU p95 4.946700ms、GPU p95 1.723392msで完了 |
| 実Playerへの外部OS入力 | 実Windowへclick／wheel／Fを送信し、Player受信と異なるGPU画像Hash 4件を同一runで確認済み |
| 修正前同一環境baseline比較 | 比較可能な受入済みbaselineが存在しないため未判定。絶対性能Gateは合格 |

### 短時間反復ゲートの実測

- Stable Resident cache専用Gate: 24/24、2.471秒。
- Galaxy入力回帰Gate: 118/118、2.140秒。
- 直近のManager全EditMode: 1036/1036、210.964秒。
- cache専用GateはManager全件比で件数97.68%削減、実行時間約85.38倍高速。Manager全件は完成候補の最終境界だけで再実行する。
- DX12 Development IL2CPP Playerでは、修正前に`DrainDirty -> List<int>.Sort()`が毎フレーム128Bを割り当てていた。非alloc sort後は同一runの300フレームwarm-up＋1,000フレームすべてでGC event 0になった。

## 検証ゲート

1. Gate 1: S00のOrthographic + Roll + RMB Horizontal。単一対象、実Windows入力、GPU Instance ID mask。失敗中は他Gateを実行しない。
2. Gate 2: 現在のU-08全行列。実測Unity deltaも証拠へ残す。許容値は緩和しない。
3. Gate 3: Galaxyの選択、Miss、F cycle、Wheel、全Gizmo、全軸、GPU/Color/Logical/Handle/局所upload/Rebuild 0。
4. Gate 4: 1〜3合格後だけManager EditMode全回帰を1回実行する。

全回帰で新分類の失敗が出た場合、その最小テストを短時間回帰へ追加してから再修正する。

## 変更禁止境界

- Galaxy、Mesh、Material、Camera、元Shaderを正本のまま維持する。
- 通常RepaintごとのScene全走査、Transformごとの全Rebuild、検証用Material差し替えを追加しない。
- 実入力失敗を内部APIで代替して合格にしない。
- 検証基盤失敗を製品失敗として修正しない。失敗分類を証拠へ必ず残す。
