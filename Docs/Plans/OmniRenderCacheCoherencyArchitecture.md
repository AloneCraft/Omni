# Omni描画キャッシュ整合性アーキテクチャ

## 目的

Galaxyで繰り返した「表示されない」「選択できない」「F/ホイールで座標だけ変わる」回帰を、個別の再スキャンやFallbackではなく、正本・所有権・派生キャッシュの寿命を分離して防止する。通常RepaintとCamera移動ではRenderer全走査、Material読み直し、Managed allocationを発生させない。

## Current State（移行前）

- `RadialGlobalRenderSystem`、`OmniSceneRendererRegistry`、`RadialSceneBatchRendererService`、`RadialViewRegistry`が、それぞれ独立した`dirty`、revision、generationを持つ。
- 無効化理由が型として残らず、Scene変更、Material変更、Backend切替、Camera移動が同じ`MarkDirty()`へ合流する箇所がある。
- `forceRenderingOff`、一時Material、Camera投影値のような一時出力を、後から動いた層がAuthoring正本として捕捉できる。
- キャッシュが古いかどうかを、値の見た目やUnity通知の偶然の順序で推測する箇所がある。
- staleを避けるため全走査を増やすとGarden/Galaxyの性能が回帰し、走査を減らすと通知漏れで表示・選択が壊れる二律背反になっていた。

## 検討した設計

### A. キャッシュを廃止して毎回再計算

整合性は単純になるが、Galaxy/Gardenの数千RendererをRepaint・Cameraごとに走査するため不採用。過去の1/10フレームレートへ戻る。

### B. 全描画状態を単一Global Epochで管理

stale判定は簡単だが、Camera移動だけでRenderer/Material/BRG一覧まで失効する。不要な再構築が連鎖し、性能要件と「Scene View操作では再走査しない」契約に反するため不採用。

### C. 領域別Version Vector＋所有者付きLease（採用）

正本を領域へ分け、各派生キャッシュは依存領域の世代だけを記録する。一時的なネイティブ状態変更は値の保存ではなく、所有者と世代を持つLeaseで取得・解放する。

## Target State

### 正本領域

| 領域 | 正本 | 代表的な変更 | 依存してはいけないもの |
| --- | --- | --- | --- |
| `SceneTopology` | loaded SceneとRenderer所属 | Scene open/load/unload、Hierarchy追加削除 | Camera移動、Repaint |
| `RendererCompatibility` | Mesh/Material/Shader/分類 | Material参照、Keyword、変換互換性 | 一時Materialの適用中状態 |
| `RendererState` | enabled/active/Transform/Logical revision | Authoring状態変更 | Camera固有の一時Bounds |
| `PersistentOwnership` | Legacy/BRG/Proxyの恒久所有 | BRG取得・解放、隔離状態 | Editor境界の1フレームhide |
| `BackendOwnership` | active Backend世代 | BRG activate/release | Culling callback回数 |
| `View` | Camera/Logical Pivot/Projection/Warp snapshot | Cameraごとのsnapshot発行・破棄 | Renderer所属 |
| `FrameTransient` | その描画スコープだけの一時値 | 境界hide、capture/picking用override | フレームを跨ぐ派生キャッシュ |

### 不変条件

1. 派生キャッシュは構築完了時に依存領域の`OmniRenderCacheStamp`を保存し、利用前に同じ依存集合だけを比較する。
2. `View`変更はRenderer所属・Material互換・BRG常駐データを失効させない。
3. `FrameTransient`は永続キャッシュの依存領域に含めず、次フレームへ値を持ち越さない。
4. 一時状態をAuthoring値へ昇格させない。取得と復元は所有者・世代付きLeaseを用い、古いLeaseの解放はno-opにする。
5. 不明な世代はfail-openで一度だけcold rebuildする。通常Repaintでポーリングや全Scene走査を追加しない。
6. 複数通知はdirty状態へ集約し、同じ確定世代で派生値を一度だけ再構築する。状態が不変ならRepaintを要求しない。
7. 公開API、Scene、Mesh、Material、Camera、元Shaderを正本のまま維持する。

## Ownership / Lifecycle / Failure Model

- Authoring正本はUnity Scene/Renderer/Materialにのみ存在する。
- BRG/Proxy/Editor境界は正本の所有者ではなく、明示Leaseを持つ派生出力の所有者である。
- Scene境界、Play Mode境界、Domain Reload前に全LeaseとCamera overrideを復元する。
- 世代不一致はstaleとして拒否し、依存キャッシュだけを次の安全な更新境界で再構築する。
- Lease不一致・古い世代の解放は現在所有権を変更しない。
- 致命的BRG障害は自動Legacy fallbackせず、従来の全対象停止契約を維持する。

## Migration State

### 実装済み

- `OmniRenderCacheVersionVector`と領域別`OmniRenderCacheStamp`。
- Renderer永続抑止とフレーム一時抑止の世代分離。
- Editor境界hideを所有者・世代付きLeaseへ移行。
- Scene Renderer所属／境界候補キャッシュを依存stampへ移行。
- Radial target/Material互換キャッシュをScene・Compatibility・Ownership・Backend stampへ移行。
- BRG activate/releaseを`BackendOwnership`へ接続。
- Radial View publish/removeを`View`へ接続。

### 次の移行対象

- Runtime Material cloneをMaterial override Leaseへ置換し、復元通知を自動発行する。
- Camera projection/culling matrix/bounds scopeをView/Frame Leaseへ統一する。
- Picking/capture/selection outlineの一時Materialと座標をframe-scoped recordへ統一する。
- 各旧revisionを診断互換だけに縮退し、中央stampと二重の鮮度判定を解消する。

## Implementation Contract

- 通知APIは`domain + reason`を必須とし、理由なしの新規dirty flagを追加しない。
- キャッシュ型は依存domain定数、構築stamp、`IsCurrent`判定を同じファイルに持つ。
- Camera/Repaint hot pathでは`FindObjectsByType`、`sharedMaterials`再読込、`Get/SetPropertyBlock`、配列/List生成を行わない。
- 一時Native状態を変更するAPIは、復元値だけを返さず世代付きLeaseを返す。
- テストは、無関係domainで失効しないこと、依存domainで一度だけ再構築すること、古いLeaseが新所有権を解放しないこと、安定時GC 0を必須にする。
- 段階シーンS00〜S05、Galaxy実入力、Play、DX12 Player、性能を同一run-idで再検証してから移行完了とする。

## Cache Source-of-Truth / Generation Contract

1. Logical EntityまたはRenderer Entity IDをAuthoring正本のIdentityとし、Resident Handleは`slot + generation`の派生Identityとする。1 Entityが複数SubMesh／Material slotを持つ場合だけ1対多を許可する。
2. `Entity -> Resident Handle集合`と`Resident Handle -> Entity/GPU slot`を同じcommitで原子的に更新し、片方向だけ成功した状態を公開しない。
3. 無効化理由は`SceneTopology / Compatibility / Transform / Logical / Visibility / Material / BatchLayout / View / FrameTransient`の型付きdomainで保持する。理由なしの全dirty化を追加しない。
4. Update、Patch、Rebind、Rebuildを別操作にし、容量・schema・Backend寿命が変わらない限りStable Handleを維持する。
5. stale generation、逆引き不一致、構築失敗はそのcommitを拒否する。通常Repaintで修復ポーリングや全Scene走査を行わない。
6. Scene View比較キャッシュもView Entity ID＋Scene世代で所有する。Scene生成/Fの遅延状態は有限収束で扱い、明示的fixture置換は比較基準だけを破棄する。

## 反復と設計見直しの運用契約

- 同じ不具合分類が2回発生した時点で局所修正を止め、正本、所有権、generation、無効化、再構築境界をレビューする。
- 通常イテレーションは対象Gateを30秒以内に保つ。現在はcache 24件が2.471秒、Galaxy入力118件が2.140秒。全1036件、総合49項目、Player Buildはマイルストーンまたは最終境界だけで実行する。
- 進捗報告は`完了/全タスク`、直近実測、残り予測、予測差を必須とする。
- 新分類の失敗は最小再現テストへ固定して短時間Gateへ追加し、同じ全回帰を修正ごとに繰り返さない。
