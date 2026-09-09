# Omni リファクタリング計画

## 文書情報

| 項目 | 値 |
| --- | --- |
| 対象プロジェクト | Omni |
| 計画作成日時 | 2026-09-08（Asia/Tokyo） |
| 調査基準コミット | `247ec8c75e9db26115a7140af6f454a6f777dbcc`（`レグレッション台帳に比較表示の再発と修正を記録`） |
| 対象ブランチ | `長時間バグ修正した` |
| Unity | 6000.5.10f1（revision `3bd4f66ad299`） |
| 主なパッケージ | URP 17.5.0、Input System 1.20.0、Test Framework 1.7.0、Burst 1.8.30、Collections 6.5.0、Mathematics 1.4.0、VFX Graph 17.5.0 |
| 入力文書 | `Docs/監査基準.md`、`Docs/レグレッションしたバグ.md`、`Docs/リファクタリング.md` |
| 本文書の性質 | 実装計画。監査合格、性能改善、バグ修正、将来機能の実装完了を意味しない |

### ステータスの定義

| ステータス | 意味 |
| --- | --- |
| Ready | 既知の契約と保護テストが揃い、実装に着手できる |
| Verification Required | 現状を示す静的根拠はあるが、実行時契約・基準値・再現条件の確認が必要 |
| Blocked | 先行するバグ修正、仕様決定、または安全な検証基盤がなければ着手できない |
| Deferred | 現時点の最小範囲に含めず、根拠が揃うまで保留する |

分類記号は `SAF`（保護作業）、`RF`（振る舞いを変えないリファクタリング）、`OPT`（振る舞いを維持する最適化）、`BF`（バグ修正）、`SPEC`（仕様・公開 API の決定）、`DOC`（文書整理）、`FUT`（将来作業）とする。分類の異なる変更を同一コミットへ混在させない。

---

## 1. Executive Summary / 最小の第一スコープ

Omni の中心的な問題は、単純なクラス数の多さではなく、次の二つの巨大な Editor/Runtime クラスへ複数の状態機械とリソース所有権が集約されていることである。

- `Omni.Logical.LinearReferenceMeshRenderer`（約 6,425 行）は、比較対象の収集、Legacy/BRG/Terrain の統合、描画、CPU/GPU ピッキング、SceneView の UI Toolkit/IMGUI 入力、マーキー、選択反映、非表示制御、GraphicsBuffer と各種キャッシュの生存期間を同時に扱う。
- `RadialGlobalRenderSystem`（約 6,199 行）は、カメラ開始・終了、ビュー派生状態、対象収集、可視性、bounds、互換レンダラー、Terrain/VFX、shader global、BRG packet 転送、復元処理を同時に扱う。

直近の `d9040b75` で BRG 所有下の authoring renderer を比較対象へ戻し、`a802e767` で Unity 6.5 の UI Toolkit イベント順序に対応して比較表示のクリック選択を復旧した。この領域を一度に再設計すると、R-01、R-02、R-06、R-07、R-19、およびカメラ A/B/A 分離を再発させる危険が高い。

したがって第一スコープは、以下の三段階だけに限定する。

1. `SAF-01`：既存シーンを保存・再生成せずに実行できる基準線と、直近の比較表示・クリック契約を固定する。
2. `RF-01`：Legacy、BRG の persistent suppression owner、Terrain を統合する「比較対象カタログ」を、具体クラスとして抽出する。対象集合や描画式は変えない。
3. `RF-02`：SceneView ごとの pointer routing と gesture state を具体クラスへ抽出する。hit test、選択順位、描画、座標変換は変えない。

最初の実装コミットは `SAF-01` とする。最初の製品コードのリファクタリングは `RF-01` とする。`RF-02` は `RF-01` の対象集合契約が固定された後に行う。

次の変更は第一スコープから明示的に除外する。

- `RadialGlobalRenderSystem` や比較レンダラーの全面書き換え
- DI コンテナ、service locator、汎用 event bus、用途のない interface の導入
- Fixed Point、radial/log-compressed depth、Near 判定、ピッキング順位、描画 pass の式変更
- DOTS Entities 化、Forward+/Deferred の新規対応、Terrain quadtree/LOD の新規実装、VFX simulation の置換
- 「ゼロアロケーション」を根拠なく達成目標にすること
- 現時点で削除根拠のない旧文書・旧コード・互換経路の削除

---

## 2. Investigation Scope

### 2.1 調査した範囲

- Git の現在地、直近コミット、直近の比較表示および入力修正差分
- `Assets/Omni/Runtime` の Omni.Logical.Transform、radial view、render system、suppression、bounds、Terrain、VFX registry
- `Assets/Omni/Runtime/Rendering/BatchRendering` の BRG service/backend、camera packet、NativeArray、culling、resource disposal
- `Assets/Omni/Editor` の比較表示、SceneView overlay、GPU picker、pick cycle、selection outline、space-look、shader generator
- HLSL radial depth rewrite、ForwardOnly/DepthOnly/DepthNormals/MotionVectors、ShadowCaster/Meta の境界
- `ProjectSettings`、`Packages/manifest.json`、`Packages/packages-lock.json`、embedded URP config package
- EditMode/automation の既存テスト名、保存済み XML/画像証跡、検証シーンを開く runner の実装
- `Docs` の invariant、Near、比較表示、回帰テスト gap、interaction scene、cache architecture、generator v1/v2/v3、checkpoint、handoff 文書

### 2.2 この計画作成時に実施していないこと

- Unity Editor の起動
- EditMode/PlayMode テスト、実機入力、GPU 画像比較、Profiler、Memory Profiler、benchmark の実行
- シーン、Prefab、Material、Shader、Generated asset、manifest、ProjectSettings の変更
- 現在の dirty scene を保存・再生成しての検証

したがって、保存済みのテスト XML と画像は「過去に得られた証跡」であり、本計画作成時点の作業ツリーに対する合格証明ではない。

### 2.3 作業ツリーと証拠汚染の注意

調査開始時に把握した未追跡ファイルは入力文書 `Docs/リファクタリング.md` だけだった。その後、調査者が編集していない次の変更が作業ツリーへ現れた。

- `Assets/Omni/Generated.manifest.json`
- `Assets/Omni/Resources/RadialBakeRegistry.asset`
- `Assets/Scenes/CameraCombinationVerification/CameraCombinationVerification.unity`

特に検証シーンは大きな差分を含むため、これらを基準コミットの挙動証拠として扱わない。実装開始前に所有者と意図を確認し、退避・復元・破棄を無断で行わない。本計画で変更するのはこの計画書だけである。

### 2.4 保存済み証跡の扱い

| 証跡 | 保存時の結果 | 本計画での扱い |
| --- | --- | --- |
| `Temp/OmniOpenEditorAutomation/TestResults.xml` | 2026-09-08 02:05、219/219 passed | `a802e767` 直後の限定 suite の回帰証拠。現作業ツリーの再検証ではない |
| `Temp/OmniOpenEditorAutomation/TestResults.Manager.EditMode.xml` | 1170 total、1156 passed、10 failed、4 skipped | 全 EditMode が完全合格ではないことの証拠。失敗の分類・固定が必要 |
| `TestResults/LogDepthVerification/EditMode.xml` | 179/179 passed | 2026-09-07 時点の log-depth 限定証拠 |
| `Temp/OverlayFix/comparison-brg.png` ほか | Legacy/BRG 比較表示と選択の画像 | 直近修正の目視証拠。将来の画像比較基準候補 |
| Galaxy full verification JSON | success | Git head が現基準と異なる履歴証拠。現在の合格証明には使わない |

---

## 3. Evidence and Classification

### 3.1 根拠の強さ

| レベル | 定義 | 例 |
| --- | --- | --- |
| E3 Confirmed | コード、テスト、履歴、保存証跡が同じ契約を支持する | 比較対象に BRG persistent suppression owner を含めること、pointer routing 修正の意図 |
| E2 Static | コード上の経路・所有権は確認できるが、現行ビルドで実行していない | BRG camera packet slot に個別解放経路が見当たらないこと |
| E1 Historical | 過去のテスト結果・画像・文書のみ | 保存済み 219/219、Galaxy checkpoint |
| E0 Unmeasured | 仮説または候補。Profiler/再現テストがない | `OmniPickCycle` の割り当て削減による体感効果 |

### 3.2 現時点の主要 evidence

| ID | 分類 | 根拠 | 計画上の結論 |
| --- | --- | --- | --- |
| EV-01 | E3 | `Omni.Logical.Transform` は固定128-bit。position/scaleはQ95.32、rotationは小数部126 bits。`Omni.Logical.RenderPose` で差分後に float 化 | canonical logical state と Unity Transform proxy を統合・置換しない |
| EV-02 | E3 | `RefreshRadialTargetLookups` が global targets と `AppendPersistentlySuppressed` と Terrain を統合し、描画・raycast・marquee・hide から参照される | 収集責務だけを `RF-01` で抽出し、集合の意味は維持する |
| EV-03 | E3 | `a802e767` が UI Toolkit `PointerDown` と `duringSceneGui` の順序差、Layout control、raw event、Repaint を跨ぐ click retention を修正 | `RF-02` の golden behavior として固定する |
| EV-04 | E2 | `RadialSceneBatchBackend.SetSharedCameraPacket` は slot/capacity/create failure で false を返すが、service 側転送は戻り値を使用しない | `BF-01`。単なるリファクタリングへ混ぜない |
| EV-05 | E2 | camera packet slot は固定容量で、backend 全体の dispose では解放されるが、dead camera 単位の解放経路を確認できない | 容量枯渇をまず再現・計測し、明示 release/prune の要否を決める |
| EV-06 | E2 | `RadialViewRegistry` は weak camera entry、current-frame/revision 読み取り、explicit remove/prune/clear を持つ | packet slot と registry の lifetime を無根拠に一体化しない |
| EV-07 | E2 | `OmniPickCycle.Pick` にクリック単位の HashSet/List/配列/delegate 生成候補がある | `OPT-01` は Profiler 後。フレーム単位の GC と誤認しない |
| EV-08 | E3 | Terrain fixed 33×33 LOD0 runtime patch と VFX presentation shader backend は既に存在する | 将来機能扱いして再実装しない。現行境界を保存する |
| EV-09 | E2 | automation と一部テストは `OpenScene(path)` を使用する | dirty scene/Scene setup の復元を確認するまで検証基盤を安全とみなさない |
| EV-10 | E2 | URP manifest/lock は 17.5.0 系だが embedded universal-config package metadata は 17.0.1 | `ISS-01` として別調査。リファクタリング中に package metadata を正規化しない |

---

## 4. Current Architecture

### 4.1 状態・処理フロー

```text
authoring / user input
        |
        v
Omni.Logical.Transform (canonical fixed-point state)
        |
        +--> Omni.Logical.RenderPose / camera-relative difference --[ここで float 化]--+
        |                                                                  |
        |                                                                  v
        |      Camera + view parameters --> Omni.Rendering.Radial.ViewSnapshot --> radial/log view state
        |                                                                  |
        |                                                                  v
        +--------------------------> RadialGlobalRenderSystem (per-camera begin/end)
                                             |
                  +--------------------------+---------------------------+
                  |                          |                           |
                  v                          v                           v
          Legacy renderer path      shared camera packet         Terrain/VFX registries
                  |                          |                           |
                  |                          v                           |
                  |             RadialSceneBatchRendererService          |
                  |                          |                           |
                  |             RadialSceneBatchBackend / BRG             |
                  +--------------------------+---------------------------+
                                             |
                                             v
                                 color/depth/normal/motion/picking

Editor comparison/picking:
global targets + persistent BRG suppression owners + Terrain
        -> effective comparison target set
        -> draw / CPU-GPU picking / marquee / SceneView hiding / UI availability
        -> selection + outline on the next repaint
```

### 4.2 状態所有権

| 状態 | 区分 | 現在の owner | 書き込み入口・寿命 | 計画上の扱い |
| --- | --- | --- | --- | --- |
| logical position/rotation/scale | canonical | `Omni.Logical.Transform` | authoring/runtime API、許可された EditMode reverse capture。component lifetime | 数式・bit 幅・書き込み条件を変更しない |
| Unity `Transform` | derived/compatibility proxy | `Omni.Logical.Transform` 同期経路と Unity | logical sync、許可された reverse edit | canonical へ昇格させない。すべての逆書き込みを禁止しない |
| per-camera radial view | derived, transient | `Omni.Rendering.Radial.ViewSnapshot` / `RadialViewRegistry` | camera/render revision 単位。remove/prune/clear | shared authoring state に書き戻さない |
| render-derived target state | derived/cache | `RadialGlobalRenderSystem` | dependency generation、camera/view、scene lifecycle | invalidation key を明文化してから分割する |
| persistent suppression lease | ownership state | `RadialRendererSuppressionRegistry` | owner lease。明示 release / lifecycle cleanup | 単なる bool として複製しない |
| BRG resident/batch/buffer | native/GPU resource | `RadialSceneBatchBackend` / service state | backend lifetime、rebuild、dispose | owner と release 順序を維持する |
| BRG camera packet slot | bounded native/GPU cache | `RadialSceneBatchBackend` | camera key から固定 slot。全 dispose は確認済み | dead camera lifetime は `BF-01` で検証 |
| comparison effective targets | transient/reused cache | `Omni.Logical.LinearReferenceMeshRenderer` | 操作・描画入口で refresh | `RF-01` で concrete catalog へ移す |
| SceneView pointer/gesture | transient Editor state | comparison renderer 内の router と辞書 | SceneView/panel/pointer lifetime、reload/quitting cleanup | `RF-02` で concrete input owner へ移す |
| picker cycle cursor | transient Editor state | `OmniPickCycle` static dictionary | SceneView/cursor/selection/lifecycle | `OPT-01` でも並び順と status を維持する |
| Terrain patch mesh/renderer | generated runtime resource | `RadialTerrainPatchRegistry` | Terrain record、rebuild、release、scene lifecycle | LOD0/quadtree を第一スコープで変えない |
| VFX presentation material | generated asset/cache | VFX backend/registry/generator | dependency hash、schema、Unity/VFX version、generation state | simulation asset と分離した現行境界を維持する |

### 4.3 座標・深度の境界

| 段階 | 代表 | 精度・契約 |
| --- | --- | --- |
| Logical | fixed-point position/rotation/scale | canonical。position/scaleは固定128 bits / fractional 32 bits |
| Camera relative | `Omni.Logical.RenderPose` と camera logical origin の差 | 巨大座標同士を先に高精度で減算する |
| Radial/log view | radial basis、log-compressed distance、Near contract | 既存式と mode 判定を保持する |
| Render/View/Clip | shader/BRG camera packet | camera A の値が camera B に漏れない。pass 間で同じ spatial contract |
| Screen/depth | color/depth/normal/picking | target pixel、depth ordering、outline ordering を結果基準にする |

精度低下が許される境界は、camera-relative の高精度差分を得た後の描画入力である。authoring logical position を float に丸めてキャッシュし、それを複数カメラの canonical source とする変更は禁止する。

---

## 5. Confirmed Golden Behavior and Invariants

以下をリファクタリング前後で不変とする。`Docs/監査基準.md` の AUD/INV/CON、`Docs/レグレッションしたバグ.md` の R 台帳と対応付ける。

| ID | Golden behavior / invariant | 主な保護対象 |
| --- | --- | --- |
| INV-01 | logical fixed-point の精度を保ち、camera-relative 差分より前に float 化しない | Omni.Logical.Transform、render pose、BRG packet |
| INV-02 | API から明示されない raw state 変更を起こさない。ただし許可された EditMode reverse capture は維持する | authoring、undo/redo、serialization |
| INV-03 | logical Near は `dot(P-C,F) >= N` の契約を維持する | culling、depth、picking、Scene/Game view |
| INV-04 | 成功基準は target pixel と見た目であり、draw count だけを合格根拠にしない | Legacy/BRG/Terrain/VFX、comparison |
| INV-05 | 最初の click は最前面の意図した root を選び、Miss/NotReady/Error を区別し、outline は次の repaint で見える | comparison/self-centered picking |
| INV-06 | camera A/B/A で view、shader global、bounds、visibility、sort、clip/culling、projection を分離・復元する | render begin/end、exception path |
| INV-07 | ローカル軸入力、最初の drag、累積 delta、WASD 継続を維持する | space-look、SceneView pointer routing |
| INV-08 | F focus は 1 回で安定し、far-near-far の投影誤差を抑え、10 repaint で振動しない | camera/navigation/cache invalidation |
| INV-09 | safe region の alpha/depth、線幅、selection outline の前後関係を維持する | shader pass、overlay/comparison |
| INV-10 | skip、background、internal API、draw count だけで false pass にしない | test runner、証跡、画像検証 |
| CON-01 | camera 固有の派生値を shared authoring transform へ保存しない | multi-camera、Scene/Game view |
| CON-02 | persistent cache は依存 generation だけで invalidation し、transient state を canonical 化しない | global render cache、comparison cache |
| CON-03 | color/depth/normal/picking は同一 camera spatial contract を使う。ShadowCaster/Meta の非 radial 境界は現状維持 | HLSL rewrite、generated shaders |
| CON-04 | original material/shader/GUID/scene/prefab reference を無断で置換しない | generator、proxy material、scene |

追加の直近契約は次のとおり。

- Legacy と BRG の比較表示で同じ authoring target を描画・選択できる。
- BRG が `forceRenderingOff` を所有していても、persistent suppression owner は comparison target から消えない。
- UI Toolkit panel の `PointerDown` を TrickleDown で捕捉し、Layout control と raw event fallback を保持する。
- 非 marquee click は Repaint を跨いでも失われず、IMGUI mouse-up fallback を含めて一回の物理 click につき選択適用は一回だけである。
- 空所 click、modifier、pointer capture、hot control、SceneView close/reload の後始末が現行結果と一致する。

---

## 6. Regression-Prone Boundaries

| 境界 | 関係する回帰 | 失敗しやすい理由 | 必須の防御 |
| --- | --- | --- | --- |
| Legacy target と BRG authoring renderer の統合 | R-01、R-02、R-06 | BRG 所有 renderer は通常描画を抑止され、単純な enabled/visible 検索から消える | persistent owner を含む集合契約と実画像 |
| UI Toolkit panel → `duringSceneGui` | R-06、R-07、R-19 | Unity 6.5 の event ordering、Layout/Repaint、raw event、pointer capture が混在する | 実入力、first click、one-click-one-apply、次 repaint outline |
| comparison draw と picking/hiding | R-01、R-02、R-06、R-10 | 描画だけ直して hit-test/hide の対象集合がずれる可能性 | 同一 catalog revision/snapshot を使うこと |
| camera begin/end と exception/disable | R-09、R-10、R-14、R-17、R-23 | shader global、bounds、visibility、sort、culling/projection の復元順序が分散 | A/B/A、例外、disable/reload、raw-state exact comparison |
| logical/camera-relative → float | R-03～R-05、R-08、R-18、R-20、R-22、R-23 | 早期 float 化、Near の world-z 化、shared transform への逆書き込み | 巨大座標、回転 camera、境界前後、raw-state snapshot |
| shader generation と source asset | R-15、R-21 | pass rewrite、GUID、manifest、package version、material proxy が連動 | Plan/Apply 分離、asset diff、pixel/depth、rollback |
| bounded BRG camera packet slot | R-09、R-14、R-17 候補 | camera registry と packet slot の cleanup 境界が別 | 容量まで camera create/destroy、明示診断、false path |
| test runner と dirty scene | INV-10 | `OpenScene(path)` がユーザーの Scene setup/dirty state を破壊または証跡を汚染し得る | 保存禁止、fixture copy/additive、setup restore の検証 |

R-01 の「接続線/接続数」は、線の可視性と数値カウンターの双方を意味し得る。現時点で一意の数値期待値が固定されていないため、実装前に `SPEC-03` で fixture ごとの期待値を定義する。

---

## 7. Responsibility, Coupling, and Complexity Findings

| ID | finding | 根拠 | 方向性 |
| --- | --- | --- | --- |
| CPL-01 | 比較 renderer が対象収集・入力・描画・選択・非表示・GPU resource を所有する | 約 6,425 行、`RefreshRadialTargetLookups` の多数 call site、panel router と各種 cache | target catalog と input state を先に抽出し、描画数式は残す |
| CPL-02 | global render system が per-camera scope と全 backend 調停を同時に持つ | 約 6,199 行、begin/end、cache、Terrain/VFX、shader global、packet sink | 第一スコープ後に per-camera restoration scope を concrete object へ分離 |
| CPL-03 | suppression registry が visibility ownership と Editor comparison membership の橋渡しをする | `AppendPersistentlySuppressed` | 最初は依存を catalog 内へ局所化。汎用 target service へ拡張しない |
| CPL-04 | view registry と BRG packet cache は camera identity を別々に管理する | weak camera registry と fixed slot backend | 容量バグを先に検証し、安易に owner を統合しない |
| CPL-05 | generator 文書と実装に世代/履歴が混在する | v1/v2/v3 文書、manifest/schema、package-specific patcher | current index と履歴ラベルを作る。生成式変更は別計画 |
| CPL-06 | 既存 runner の scene 操作が製品検証とユーザー環境保護を結びつける | `OpenScene(path)` call site | non-destructive fixture contract を先行させる |

### 複雑度削減の評価方法

「ファイルが短くなった」だけを成功にしない。各 RF で次を記録する。

- owner が一つに減った状態・resource・invalidation rule の数
- caller が知る必要のある concrete collaborator と state transition の数
- public/internal API の増減
- 分岐・早期 return・cleanup path の増減
- Unity callback から純粋な判定へ直接到達する dependency の減少
- 移動した行数ではなく、元クラスに残った責務と新クラスの単一目的

interface は複数実装、テスト境界、または package boundary が実在する場合だけ導入する。第一スコープは concrete Editor-only class と internal API で行う。

---

## 8. GC and Memory Findings / Measurement Plan

### 8.1 現時点で確認できること

- comparison renderer は `Plane[6]`、List、HashSet、Terrain/mesh/silhouette cache、GraphicsBuffer 等を再利用している。既存の再利用を「未最適化」と誤認して置換しない。
- BRG backend は persistent NativeArray/GPU buffer と upload scratch を owner として持つ。Culling には TempJob allocation があり、managed GC と区別する。
- `OmniPickCycle.Pick` は物理 click ごとに HashSet/List、reflection argument array、capturing delegate の割り当て候補を持つ。steady repaint ごとの割り当てではない。
- Terrain patch generation、VFX scan/generate、BRG rebuild は cold/rebuild cost であり、steady-state と分けて測定する。

現在の managed bytes/frame、allocation count、GC pause、native retained memory、GPU buffer resize/copy/sync の基準値は未計測である。従って、`OPT-01` を除く具体的な GC 削減量は約束しない。

### 8.2 実装前の測定マトリクス

| フェーズ | シナリオ | 分離する観測 |
| --- | --- | --- |
| Load/cold | test scene open、domain reload 後初回描画 | managed allocation、asset load、native/GPU buffer 作成、shader/material generation の有無 |
| Warm steady | SceneView idle repaint、GameView idle、camera A/B/A | bytes/frame、alloc count/frame、CPU main/render、GPU、buffer reallocation、retained memory |
| Input | comparison で単 click、連続 click、marquee、RMB look+WASD | click/gesture ごとの allocation、first-event latency、GC pause、selection result |
| Mode switch | Legacy↔BRG、standard↔radial、comparison on/off | rebuild count、allocation、buffer resize、proxy/material churn、raw-state restore |
| Lifecycle | camera create/destroy、SceneView close/open、disable/enable、scene change、domain reload | retained managed/native/GPU resource、registry/slot count、owner lease release |
| Rebuild | Terrain patch rebuild、VFX presentation generation、BRG resident rebuild | cold cost と steady cost、rollback 後の resource count |

測定は Editor と Player を分ける。Editor の Layout/Repaint、Profiler 自身、UI Toolkit の割り当てを Player の runtime cost と混同しない。Profiler marker、call stack、Memory Profiler snapshot、BRG diagnostics、GraphicsBuffer/NativeArray owner count を同一シナリオ名で保存する。

### 8.3 判定と停止条件

- RF の合格条件は「挙動維持かつ統計的に意味のある悪化がないこと」であり、根拠のない一定割合の高速化ではない。
- 変更後に新しい steady-state managed allocation site、毎 repaint の resource recreate、GPU buffer resize、camera slot 増加が現れた場合は停止する。
- ばらつきが大きいときは変更を追加せず、warm-up、sample window、Editor/Player、deep profile 有無を揃えて再測定する。
- 削減を主目的にする `OPT` は、baseline、再現操作、call stack、目標 metric を記録してから別コミットで実施する。

---

## 9. Future Extension Readiness

| 領域 | 現在の事実 | この計画で整える境界 | 非目標 |
| --- | --- | --- | --- |
| DOTS/Entities | Burst/Jobs/Collections、BRG、DOTS instancing macro は使用しているが、Entities/Entities Graphics package と ECS assembly dependency は確認できない | logical state、view snapshot、render packet の契約を明示し、authoring state を backend から独立させる | Entities を導入・移行しない。BRG を ECS と呼ばない |
| Forward+ | PC High renderer は Forward+ 設定。現行 radial pass をこの経路で維持する | pass と camera contract を test matrix に固定 | 新しい Forward+ feature を追加しない |
| Deferred | Low 系 renderer に Deferred 設定がある一方、generated radial Lit には `ForwardOnly` を用い GBuffer を無効化するテストがある | 「Deferred renderer 内の ForwardOnly fallback」と「native GBuffer radial」を区別して文書化 | native Deferred GBuffer 対応を実装したと主張しない |
| Terrain | TerrainData を canonical とし、non-saved runtime MeshRenderer patch、fixed 33×33 LOD0、Ready/Rebuilding/NativeFallback/Faulted state が既にある | catalog/resource ownership を局所化し、rebuild/release contract を保護 | quadtree、camera LOD、別 Terrain system を追加しない |
| VFX Graph | simulation asset は保持し、presentation shader を externalize/patch。schema/version/dependency/hash と state machine がある | registry/generation ownership と document index を明確化 | simulation の CPU 化、readback、新 backend を追加しない |

将来対応のための抽象化は、現在の二つ以上の backend が要求する最小データ契約に限定する。将来の可能性だけを理由に interface、generic pipeline、ECS-shaped data model を導入しない。

---

## 10. Candidate List and Selection

| ID | 候補 | 種別 | 優先度 | readiness | 選択 | 理由 |
| --- | --- | --- | --- | --- | --- | --- |
| SAF-01 | 非破壊 runner と比較入力 characterization baseline | SAF | R0 | Verification Required | 第一スコープ | dirty scene と保存証跡の不確実性を除かないと安全に変更できない |
| RF-01 | effective comparison target catalog 抽出 | RF | R0 | Verification Required | 第一スコープ | 直近回帰の原因境界を最小単位で局所化できる |
| RF-02 | SceneView pointer/gesture state 抽出 | RF | R0/R1 | Verification Required | 第一スコープ | `a802e767` の複雑な event ordering を描画責務から分離する |
| RF-03 | per-camera render scope/restoration 抽出 | RF | R1 | Verification Required | 後続 | 価値は高いが対象が広く、AUD-02/03 と A/B/A baseline が先 |
| BF-01 | BRG camera packet slot lifecycle/false return | BF | R0 候補 | Verification Required | 別トラック | 再現できれば correctness bug。RF と混ぜない |
| RF-04 | view registry と packet lifetime の調停 | RF | R1 | Blocked | 保留 | BF-01 の結果と lifetime contract が必要 |
| OPT-01 | `OmniPickCycle` click allocation 削減 | OPT | R1/R2 | Verification Required | 後続 | allocation 候補はあるが体感・GC 影響は未計測 |
| RF-05 | comparison renderer の GPU/cache resource owner 抽出 | RF | R1 | Verification Required | 後続 | Terrain/mesh/silhouette/buffer invalidation の characterization が必要 |
| RF-06 | shader generation の Plan/Apply 分離 | RF | R1 | Deferred | 保留 | asset/GUID/package/pass の範囲が広く、現在 generated files も dirty |
| OPT-02 | global render system の broad GC 最適化 | OPT | R2 | Deferred | 保留 | 既存再利用が多く、Profiler 根拠がない |
| DOC-01 | canonical document index と履歴ラベル | DOC | R2 | Verification Required | コード後 | unique rationale を失わず current/history を判別可能にする |

### 却下した大規模案

- 「Core を Unity 非依存へ一括移動」：logical contract と Unity lifecycle/resource を同時に動かし、精度・serialization・editor reverse capture の危険が高い。
- 「renderer service interface の全面導入」：現在の実装差より abstraction cost が大きく、owner/invalidation を隠す。
- 「global render system を先に分割」：camera restore と複数 backend の回帰面が広く、直近の比較回帰を守る最小単位ではない。
- 「旧文書・旧 generator を先に削除」：current adoption と inbound link を確認しておらず、固有の設計理由を失う可能性がある。

---

## 11. Selected Refactoring Scope / Detailed Work Items

### 11.1 SAF-01 非破壊 runner と characterization baseline

1. **ID・名称・種別・優先度・readiness**
   `SAF-01` / Non-destructive verification baseline / SAF / R0 / Verification Required。製品リファクタリングではなく、着手条件を整える保護作業。

2. **問題・根拠・原因・回帰との関係**
   一部 runner/test が `OpenScene(path)` を使用し、現在の dirty Scene setup を保全することが証明されていない。保存済み限定 suite は 219/219 だが、全 EditMode 保存結果は 10 failed/4 skipped であり、さらに検証シーンが計画作成中に外部変更された。INV-10 と AUD-01 の前提を満たす必要がある。

3. **対象ファイル・symbol・現在→将来の責務・依存**
   `Assets/Omni/Editor/Automation/OmniOpenEditorAutomation.cs`、`LogDepthSceneViewTests` および comparison/real-input harness の scene open/restore symbol。現在は fixture 起動と Scene setup 管理が同じ経路にある。将来は fixture の作業コピーまたは additive/test-owned scene を runner が所有し、ユーザーの open scene/dirty state を変更しない契約にする。具体的な方式は既存 runner の全 call site を確認して最小変更を選ぶ。

4. **正確な変更・削除・保持・非変更**
   scene setup、active scene、dirty flags、selection、SceneView state の前後 snapshot/restore assertion を追加する。fixture を保存する場合は test-owned temporary copy のみに限定する。既存検証シーン、製品 scene、ProjectSettings は変更しない。既存 failure を成功扱いにする skip/ignore は追加しない。

5. **不変条件・互換性・精度**
   テスト対象の logical/radial/rendering 結果を変えない。元の scene GUID/reference とユーザーの未保存変更を保持する。runner 終了、例外、失敗、domain reload の各経路で復元する。

6. **resource owner・寿命・invalidation・release**
   test-owned scene copy、temporary object、SceneView/camera は runner が owner。各 test run または fixture scope で生成し、成功/失敗を問わず teardown する。ユーザー所有 scene は非所有であり、保存・破棄しない。

7. **複雑度・依存削減・コスト**
   scene open helper を一つに集約し、各 test の暗黙依存を減らす。新 framework は導入しない。runner 内の小さな concrete scope/helper と assertion に限定する。

8. **GC・性能・memory**
   harness の allocation は製品性能と分ける。fixture copy による実行時間・temporary asset 数を記録するが、製品 GC の改善項目には数えない。

9. **将来利益・非目標**
   RF-01/02/03、BF-01 の再現を安全にする。CI 全体の再設計、test framework の置換、既存 10 failure の便宜的 suppression は行わない。

10. **事前・最小・関連・広域テスト**
    事前に現在の failure/skip を test 名と理由で固定する。最小は、dirty test scene を用意した状態で runner を成功・意図的失敗させ、open scene、dirty flag、selection が同一であること。関連は comparison 219 suite と log-depth suite。広域は全 EditMode と lifecycle mode matrix。現在 dirty なユーザー scene では実行しない。

11. **回帰・停止・rollback**
    scene content/hash、open scene set、dirty flag のいずれかが変わる場合は停止。test-owned copy を超える保存が発生したら rollback。helper と test の単独コミットを revert 可能にする。

12. **依存・bug/spec/docs**
    AUD-01、INV-10 に依存。製品 bug とは分離する。runner の保証は `Docs/OmniInteractionTestScenes.md` または専用 verification guide へ追記する。

13. **完了証拠・未解決**
    成功/失敗/例外の各ログ、scene setup 前後比較、限定 suite 結果、全 EditMode の baseline 一覧を保存する。domain reload 中断時の完全復元が Unity 制約上不可能なら、その制約と事前拒否条件を明記する。

### 11.2 RF-01 Effective Comparison Target Catalog の抽出

1. **ID・名称・種別・優先度・readiness**
   `RF-01` / Extract effective comparison target catalog / RF / R0 / Verification Required。`SAF-01` 合格後の最初の製品コード変更。

2. **問題・根拠・原因・回帰との関係**
   `Omni.Logical.LinearReferenceMeshRenderer.RefreshRadialTargetLookups` が global targets、BRG persistent suppression owners、Terrain を統合し、draw、raycast、marquee、hiding、availability 判定の各所から呼ばれる。対象集合を一か所修正し忘れると R-01/R-02/R-06/R-10/R-19 が再発する。

3. **対象ファイル・symbol・現在→将来の責務・依存**
   主対象は `Omni.Logical.LinearReferenceMeshRenderer.cs` の `RefreshRadialTargetLookups`、`HasEffectiveComparisonTargets`、standard raycast、draw/marquee/hiding call site、`RadialRendererSuppressionRegistry.AppendPersistentlySuppressed`。Editor-only concrete class `OmniComparisonTargetCatalog`（最終命名は既存 namespace 規約へ合わせる）を同一 assembly に追加する。現在 renderer が持つ renderer list/lookup と Terrain lookup の所有を catalog へ移し、renderer は current catalog snapshot/revision を読む。

4. **正確な変更・削除・保持・非変更**
   catalog は既存の `RadialGlobalRenderSystem.Targets`、persistent suppression owner、`TerrainTargets` を既存順序・重複排除規則で収集する。renderer 内の重複した list/hashset field と refresh 本体だけを削除する。draw、bounds、mesh filter、silhouette、raycast、selection、hiding の判定式は保持する。suppression lease API と BRG ownership を変更しない。第一段階では interface、event bus、runtime service にしない。

5. **不変条件・互換性・精度**
   Legacy/BRG/Terrain の effective membership、列挙順、duplicate 処理、disabled/destroyed/null の扱いを byte-for-byte ではなく object identity/order の契約として固定する。同一操作中に draw と picking と hiding が異なる集合 revision を読まない。logical coordinate、camera-relative、depth、target pixel は変更しない。

6. **resource owner・寿命・invalidation・release**
   catalog が reusable List/HashSet を owner とし、Editor session または comparison renderer lifetime で保持する。依存は global target generation、persistent suppression ownership generation、Terrain target generation、destroy/null cleanup。最初は既存 refresh entry points と同じタイミングで明示更新し、未確認の自動 event 購読を増やさない。dispose 時に参照を clear するが、renderer/Terrain/suppression lease 自体は非所有。

7. **複雑度・依存削減・コスト**
   renderer から「どこから対象を集めるか」を除去し、consumer は catalog の renderer/terrain view だけを知る。依存数と call-site refresh 重複を計測する。catalog が単なる薄い forwarding wrapper になった場合は抽出を中止する。

8. **GC・性能・memory**
   現在の reusable collection を移管し、refresh ごとの新規 List/HashSet を作らない。変更前後で Layout/Repaint、comparison on、click、marquee の managed allocation と refresh count を計測する。値は現在未計測であり、改善量を約束しない。

9. **将来利益・非目標**
   RF-02 の input owner が対象 source の詳細を知らずに hit-test を要求でき、RF-05 の resource owner も同一集合を利用できる。DOTS target provider、汎用 query system、suppression registry の全面再設計は行わない。

10. **事前・最小・関連・広域テスト**
    事前 characterization は Legacy only、BRG owned/suppressed、Terrain、混在、duplicate、disabled、destroyed、empty の membership/order。最小 post test は全 consumer が同一 catalog revision を使うこと。関連は comparison availability、draw、CPU/GPU picking、marquee、SceneView hiding、R-01/R-02/R-06/R-07/R-19。広域は 219 suite、log-depth、GameView 非干渉、Legacy↔BRG 切替、SceneView close/reopen、reload。behavior gap が見つかった場合だけ、修正前に failed-first regression test を追加し、RF から BF へ分離する。

11. **回帰・停止・rollback**
    target count/order、target pixel、first selection、hide/restore、allocation site、refresh frequency のいずれかが意図なく変われば停止する。新 class と renderer adapter を一コミットにし、単独 revert で元の field/refresh に戻せるようにする。

12. **依存・bug/spec/docs**
    `SAF-01`、AUD-09、INV-04/05/10、CON-02、R-01/02/06/10/19 に依存。R-01 の数値期待は `SPEC-03`。packet slot の `BF-01` とは独立。

13. **完了証拠・未解決**
    membership matrix、同一 revision assertion、限定/関連/広域テスト結果、Legacy/BRG の target-pixel 画像、Profiler comparison、resource count を保存する。suppression owner 以外の正式な BRG authoring target source を設けるべきかは、この変更では未解決のまま記録する。

### 11.3 RF-02 SceneView Selection Input State の抽出

1. **ID・名称・種別・優先度・readiness**
   `RF-02` / Extract SceneView selection input state / RF / R0/R1 / Verification Required。`RF-01` 合格後に着手する。

2. **問題・根拠・原因・回帰との関係**
   panel-level `PointerDown` router、SceneView ごとの cached Layout control、raw event fallback、pointer capture、Repaint を跨ぐ pending click、IMGUI mouse-up fallback、marquee state が renderer の描画・hit-test と同居する。Unity 6.5 の event 順序差が R-06 を再発させた直後であり、状態遷移を明示しない移動は危険である。

3. **対象ファイル・symbol・現在→将来の責務・依存**
   `Omni.Logical.LinearReferenceMeshRenderer.cs` の `SceneViewPanelPointerRouter`、SceneView state dictionaries、route resolution、ensure/process/dispose、self-centered/comparison click entry。concrete Editor-only `OmniSceneViewSelectionInput` と `SelectionGestureState`（仮称）へ panel subscription と gesture lifecycle を移す。renderer は hit-test、selection application、draw data を保持し、input owner から一回だけ gesture command を受ける。

4. **正確な変更・削除・保持・非変更**
   TrickleDown pointer registration、cached Layout control ID、`rawType` fallback、pointer capture/release、pending non-marquee click、IMGUI mouse-up fallback、hotControl、SceneView cleanup を同じ条件式のまま移動する。hit candidate ordering、root resolution、pick cycle status、modifier semantics、empty click、marquee rectangle、self-centered/comparison の適用結果を変更しない。最初は gesture command を小さな concrete value とし、汎用 input framework を作らない。

5. **不変条件・互換性・精度**
   一回の物理 click は一回だけ選択へ適用される。最初の click で front/root を選び、outline は次 repaint で出る。Layout/Repaint、mouse down/up、PointerDown/PointerUp の二重経路でも重複しない。RMB look、WASD、drag threshold、modifier、empty click を維持する。screen→ray→logical/render 座標の式は触らない。

6. **resource owner・寿命・invalidation・release**
   input owner が SceneView/panel ごとの subscription、pointer id、pending event、gesture state、cached control id を所有する。SceneView close、panel detach、comparison disable、assembly reload、Editor quit で解除する。catalog、Camera、renderer、selection object は非所有の弱参照または呼び出し時引数とし、static strong reference の残留を検査する。

7. **複雑度・依存削減・コスト**
   Unity callback と renderer の巨大な分岐を状態遷移へ集約する。renderer から panel API と pointer capture の詳細を除く。self-centered と comparison の差は mode-specific command application に残し、共通化のために selection semantics を歪めない。

8. **GC・性能・memory**
   steady Layout/Repaint で新規 delegate/state/collection を生成しない。panel subscription を繰り返さない。入力 50 回、marquee、RMB look で allocation site、event count、duplicate apply count、retained SceneView reference を比較する。具体値は未計測。

9. **将来利益・非目標**
   Unity event-ordering への対応箇所が一つになり、comparison renderer の描画責務を後続で分離しやすい。runtime Input System との統合、操作仕様の変更、新 shortcut system の導入は行わない。

10. **事前・最小・関連・広域テスト**
    事前に `a802e767` が追加した Layout/Repaint/raw event/pointer capture/one-click tests と実入力手順を baseline 化する。最小は first click、hold→Repaint→release、panel+IMGUI duplicate、marquee、empty、modifier、SceneView close。関連は self-centered、comparison Legacy/BRG、selection outline、pick cycle Miss/NotReady/Error、RMB+WASD。広域は 219 suite、全 EditMode baseline、実入力 screenshot/video、domain reload。イベント順序の仕様差を発見したら failed-first test を先に追加する。

11. **回帰・停止・rollback**
    click loss、double apply、hotControl/pointer capture 残留、WASD 停止、allocation の repaint 化、SceneView leak が一つでも出たら停止する。抽出と振る舞い変更を別コミットにし、adapter を戻すだけで rollback できるようにする。

12. **依存・bug/spec/docs**
    `SAF-01`、`RF-01`、INV-05/07/10、R-06/07/11/12/13/19 に依存。pick cycle の候補順を変更する場合は `SPEC-01` と別 BF が必要。

13. **完了証拠・未解決**
    state transition table、event trace、duplicate apply assertion、限定/関連/広域結果、Legacy/BRG 実入力画像、allocation/retained reference 比較を保存する。UI Toolkit と IMGUI の片方を将来廃止できるかは、Unity version support policy がないため未解決。

---

## 12. Implementation Order, Gates, Stop Conditions, and Rollback

| 順序 | 作業 | entry gate | exit gate | commit 境界 |
| --- | --- | --- | --- | --- |
| 0 | 作業ツリー・package・証跡固定 | 外部 dirty files の所有者確認 | 対象 diff と baseline hash を記録 | 記録のみ |
| 1 | `SAF-01` | dirty scene を破壊せず検証可能な方針確定 | 成功/失敗/例外で Scene setup 不変 | runner/helper/test のみ |
| 2 | RF-01 characterization | 安全な runner | membership/order/consumer matrix が変更前に通る | test only |
| 3 | `RF-01` 抽出 | characterization green | target pixel、pick、hide、allocation に意図しない差なし | catalog + adapter only |
| 4 | RF-02 characterization/event trace | RF-01 green | click/drag/capture state が固定 | test/trace only |
| 5 | `RF-02` 抽出 | event baseline green | one-click-one-apply、WASD、cleanup、memory green | input state + adapter only |
| 6 | 最小→関連→広域回帰 | すべての限定 test green | baseline より新しい failure/skip がない | 必要なら証跡/doc 別 commit |
| 7 | 後続候補の再優先付け | profiler と回帰結果あり | RF-03/BF-01/OPT-01 の readiness 更新 | 計画更新のみ |

### 共通停止条件

- canonical logical state、serialized raw state、GUID/reference、source Material/Shader が意図なく変わる。
- camera A/B/A、Scene/Game view、Legacy/BRG、standard/radial のいずれかで target pixel または復元状態が変わる。
- 既存 test を skip/ignore する、assertion を弱める、draw count だけへ置換することで green にする。
- 毎 Layout/Repaint の managed allocation、resource recreation、buffer resize、registry/slot leak が新規発生する。
- 現在ユーザーが変更中の scene/generated asset を保存・上書きする必要が生じる。
- RF 中に実バグを発見し、振る舞い変更なしでは test を通せない。この場合は RF を止め、failed-first test と BF を別 commit/計画にする。

### rollback 原則

- characterization test、production refactor、bug fix、optimization、document update を別 commit にする。
- asset migration を第一スコープに含めないため、rollback は code adapter の revert で完結させる。
- native/GPU resource owner を後続で変更する場合は、旧 path を一段階残して A/B 診断可能にし、所有権を二重化しない。
- rollback 後も新しい回帰 test は、誤った仕様を固定していない限り残す。

---

## 13. Regression and Performance Test Strategy

### 13.1 テストの順序

1. 変更対象の characterization test を変更前に実行する。
2. pure refactor では既存挙動を表現する test が変更前後とも green であることを求める。人工的な failed test は作らない。
3. 調査中に既存挙動と要求の gap を発見した場合は、まず再現する failed-first regression test を作り、BF/SPEC として分離する。
4. production code は最小変更で通し、限定 test → 関連 subsystem → 広域 suite → 実入力/GPU → lifecycle → performance の順に広げる。

### 13.2 カバレッジマトリクス

| レイヤー | 主な検証 |
| --- | --- |
| Pure/EditMode | target membership/order/dedup、gesture transition、one-click-one-apply、owner/invalidation、camera slot key |
| Editor integration | SceneView Layout/Repaint、UI Toolkit/IMGUI、Legacy/BRG、comparison/self-centered、hiding/restore、selection outline |
| Render integration | standard/radial、Forward+、Deferred renderer 上の ForwardOnly、color/depth/normal/motion/picking、target pixel |
| Camera/lifecycle | A/B/A、Scene/Game view、camera create/destroy、close/open、enable/disable、scene change、domain reload、exception |
| Precision/boundary | 巨大座標、Near 前後、回転 camera、far-near-far、F focus、10 repaint |
| Assets | GUID/reference、manifest/hash、material/shader source、generated diff、pink shader absence |
| Performance/memory | Editor/Player、cold/warm、input/mode switch/repaint、managed/native/GPU、buffer resize/copy/sync |

### 13.3 回帰台帳との必須対応

- `RF-01`：R-01、R-02、R-06、R-10、R-19を最低限対象とする。
- `RF-02`：R-06、R-07、R-11、R-12、R-13、R-19を最低限対象とする。
- `RF-03`：R-03～R-05、R-09、R-10、R-14、R-17、R-18、R-22、R-23を対象とする。
- generator 関連：R-08、R-15、R-21と CON-03/04 を対象とする。

各実装 PR/commit は、該当 R-ID、test 名、fixture、期待 target pixel/selection/raw state、保存証跡への link を持つ。`Docs/レグレッションしたバグ.md` は append-only の回帰台帳として扱い、既存記録を編集して整合させない。

### 13.4 合格証拠

- XML/JSON の test result と実行時 Git commit/hash
- Unity/package/version、active renderer/mode、scene fixture hash
- target-pixel の画像比較。draw count は補助情報
- raw logical/Unity/render state の前後 dump
- Profiler marker と allocation call stack、Memory snapshot、native/GPU owner count
- skip/failure の全件一覧と、既知 baseline か新規かの分類

---

## 14. Legacy and Unused Cleanup

現時点で即時削除できるコード・asset・文書は確認していない。名前が古い、長い、使用頻度が低いという理由だけでは削除しない。

| 候補 | readiness | 削除前の確認 |
| --- | --- | --- |
| generator v1/v2/v3 の重複説明 | Verification Required | current implementation がどの世代を採用したか、固有 rationale、inbound link、テスト名 |
| cache architecture の migration-before 記述 | Verification Required | 履歴として必要な decision と current architecture の差 |
| ChatGPTProject current snapshot / session handoff | Verification Required | 他の運用からの参照、現行情報の canonical doc への移送 |
| 旧 compatibility/render path | Blocked | active renderer/mode matrix、scene/prefab/material reference、fallback/lifecycle test |
| unused serialized field / editor menu / automation command | Verification Required | Unity serialization、reflection、menu discovery、CLI/CI、`link.xml`、string reference |

削除手順は、静的 reference 検索だけでなく、serialized YAML、GUID、reflection/string lookup、menu/automation、package/build path、実行時 mode matrix を確認し、削除前 test → 削除 →同一 test の順に行う。大規模な cleanup を RF-01/02 に混ぜない。

---

## 15. Documentation Consolidation

### 15.1 文書の役割

| 文書 | 役割 | 方針 |
| --- | --- | --- |
| `監査基準.md` | 監査方法・合格基準 | 監査結果と混同しない。AUD/INV/CON の正本 |
| `レグレッションしたバグ.md` | append-only 回帰台帳 | R-ID の履歴正本。書き換え・圧縮をしない |
| `OmniUniversalInvariants.md` | universal invariant | audit と相互 link し、重複値の差異を検査 |
| `LogicalNearClip仕様.md` | Near の要求正本 | 実装説明の ISS-02/03 を検証して更新候補化 |
| `RadialComparisonDisplay.md` | comparison の要求/運用 | `d9040b75` と `a802e767` の effective targets/input ordering を反映 |
| `RegressionTestGaps.md` | 未閉塞の test gap 履歴 | R 台帳へ統合削除せず、相互 link |
| `OmniInteractionTestScenes.md` | fixture/scenario catalog | SAF-01 の non-destructive contract と fixture hash を追記 |
| `GalaxyFullVerificationCheckpoint.md` | 過去の checkpoint | current pass と誤解しないよう commit/date を前面化 |
| cache architecture plans | migration rationale と段階計画 | current/obsolete/completed phase を見出しで区別 |
| generator v1/v2/v3 | 世代別仕様・提案・parser rationale | index を作り current canonical と history を明示。固有 rationale を保持 |
| ChatGPTProject status/handoff | session snapshot | snapshot date/commit を明示し、current architecture の正本にしない |

### 15.2 DOC-01 の順序

1. `Docs` 内の canonical/history/checkpoint/proposal/operation を一覧化する。
2. 各文書へ owner、対象 commit/version、superseded-by、関連 AUD/R-ID を付ける。
3. current index から一意に到達できるようにする。
4. 重複内容は正本へ link し、固有の decision rationale は history に残す。
5. inbound link と current adoption を確認できた文書だけ archive 候補にする。削除は別変更とする。

---

## 16. Bug Fix Required, Specification Change, and Deferred Work

### 16.1 Bug Fix Required / 要再現

| ID | 内容 | 根拠 | 次の行動 | RF との境界 |
| --- | --- | --- | --- | --- |
| BF-01 | BRG camera packet slot の dead-camera release と failure visibility | fixed capacity、個別 release 未確認、`SetSharedCameraPacket` false が service 側で未使用 | capacity まで camera create/destroy する failed-first test、slot count/false diagnostics、registry prune との時系列確認 | 再現後に明示 release/prune と error reporting を修正。RF-04 はその後 |
| BF-02 | runner が dirty Scene setup を保全しない可能性 | `OpenScene(path)` call site | SAF-01 の意図的 dirty/失敗 test | 製品挙動ではなく検証基盤修正として分離 |
| BF-03 | TerrainData 編集後の patch 更新契約が限定的である可能性 | fixed patch/rebuild state と「scene reopen」相当の運用記述 | Terrain dirty/rebuild generation の実コードと実操作を再現 | RF-05 へ推測で混ぜない |

BF-01 は静的には強い疑いがあるが、現行 runtime で容量枯渇を再現していないため「確認済みバグ」とはまだ断定しない。

### 16.2 Specification / Public API Decision Required

| ID | 決定事項 | 理由 |
| --- | --- | --- |
| SPEC-01 | overlapping target の pick-cycle 順、root resolution、modifier の正式仕様 | 実装を最適化すると順序が変わり得る |
| SPEC-02 | Observer/特殊 camera を含む logical Near の適用範囲 | Near 文書の要求と実装説明の差を閉じる必要がある |
| SPEC-03 | R-01 の接続「数」と「線」の fixture ごとの期待値 | target pixel と numeric counter を別 assertion にする必要がある |
| SPEC-04 | BRG camera packet 容量超過時に fallback、skip、error のどれを契約とするか | false を可視化するだけでは recovery policy が決まらない |
| SPEC-05 | supported Unity/URP version と embedded universal-config metadata の正本 | manifest/lock と package metadata に差がある |

### 16.3 Deferred / Future

- `RF-03` per-camera restoration scope：AUD-02/03、A/B/A、exception/lifecycle baseline 後。
- `RF-04` camera registry/packet lifetime coordination：BF-01/SPEC-04 後。
- `RF-05` comparison resource owner：Terrain/GraphicsBuffer invalidation と memory baseline 後。
- `RF-06` generator Plan/Apply：generated asset の dirty 状態解消、AUD-11/12、package version policy 後。
- `OPT-01/02`：Profiler 根拠と目標 metric 後。
- DOTS Entities、native Deferred GBuffer、Terrain quadtree/LOD、VFX simulation backend：別の機能要求・設計・acceptance が提示された場合のみ。

---

## 17. Non-goals and Unresolved Decisions

### 非目標

- 外部挙動、精度、serialized layout、GUID/reference、public API を意図的に変更すること
- class 数や行数だけを目標にした分割
- すべてを interface 化すること、test のためだけの production DI を導入すること
- managed GC、native allocation、GPU memory を同じ「allocation」指標で扱うこと
- existing Terrain/VFX/BRG support を未実装とみなし、別実装で置換すること
- 保存済み 219/219 を現在の full-suite 合格と表現すること
- リファクタリング計画の作成を監査完了、性能改善完了、将来対応完了と表現すること

### 未解決事項

1. 計画作成中に変更された scene/generated asset の所有者・意図と、実装開始時の正しい baseline。
2. 全 EditMode の既存 10 failures / 4 skips の test 名別分類と、現 head での再現性。
3. suppression registry を comparison target source とする現在の橋渡しを恒久契約にするか、BRG service から明示 authoring target view を公開するか。
4. BRG camera packet slot が実際に容量枯渇する lifecycle と、容量超過時の recovery policy。
5. Unity 6.5/URP 17.5 と embedded universal-config 17.0.1 metadata の意図。
6. generator v1/v2/v3 のどれを current normative specification とするか。
7. native Deferred GBuffer、Terrain advanced LOD、Entities を将来ロードマップに含めるか。現要求からは判断しない。

---

## 18. Acceptance Criteria

### 18.1 この計画書の完了条件

- 19 セクションが存在し、現状 architecture、golden behavior、回帰境界、候補、選択範囲、検証、rollback、非目標を相互参照できる。
- Refactoring、Optimization、Bug Fix、Specification/Public API、Documentation、Future を分類している。
- 最初の安全な実装単位とその prerequisite、停止条件、rollback を明記している。
- GC/性能は測定済みと未測定を区別し、未測定値を改善実績としていない。
- DOTS/Forward+/Deferred/Terrain/VFX の現在の実装境界と非目標を記載している。
- この作業では本計画書以外を変更していない。

### 18.2 第一スコープ実装の完了条件

- SAF-01 が成功/失敗/例外でユーザーの Scene setup、dirty state、selection を変えない。
- RF-01 後も Legacy/BRG/Terrain の target membership/order、draw/pick/hide が同一 catalog revision で一致する。
- RF-02 後も first click、one-click-one-apply、marquee、empty、modifier、RMB+WASD、capture/hotControl cleanup が一致する。
- INV-01～10、CON-01～04 と該当 R-ID の限定・関連・広域検証で、新規 failure/skip がない。
- target pixel、selection/root、raw logical state、camera A/B/A restore、GUID/reference に意図しない差がない。
- warm steady repaint に新規 managed allocation site、resource recreation、buffer resize、SceneView/camera retained reference がない。
- characterization、RF、BF、OPT、DOC が別 commit で、各 selected RF を単独 rollback できる。
- 実装後の数値・画像・XML/JSON・Profiler evidence に Git commit、Unity/package、fixture hash が付く。

「既存 full suite の全 failure がゼロ」「GC が一定割合減少」「全 future renderer/backend 対応完了」は第一スコープの完了条件ではない。ただし新規 failure を既知 failure に偽装してはならない。

---

## 19. Document Update Triggers

次の場合は、本計画の該当 evidence、readiness、候補優先度、acceptance を更新する。

- HEAD、Unity、URP/Input/Test Framework、active renderer、supported platform が変わる。
- R 台帳へ新しい回帰が追加される、または既存 R-ID の正式仕様が確定する。
- full EditMode/PlayMode、real-input、GPU image、Profiler/Memory Profiler の新しい基準証跡が得られる。
- `Omni.Logical.Transform` の bit layout、Near/depth formula、camera packet schema、shader pass policy、serialized/public API を変える提案が出る。
- BF-01 の容量枯渇が再現または否定され、camera lifetime contract が確定する。
- Terrain/VFX/Deferred/Entities の新しい製品要件が承認される。
- generator や cache 文書の canonical/history 区分が確定する。
- 外部変更中の `CameraCombinationVerification.unity`、generated manifest、bake registry の baseline が確定する。

更新時は、計画の記述だけを現実に合わせて直し、過去の回帰台帳・checkpoint・実行証跡を遡及的に書き換えない。実装の完了を本計画の作成日から推測せず、各 ID の commit と証跡で判定する。

---

## 実装開始時の短いチェックリスト

- [ ] 外部 dirty files の所有者と baseline を確認した
- [ ] Unity/package/renderer/scene fixture hash を記録した
- [ ] SAF-01 の非破壊 runner が通った
- [ ] 既存 failure/skip を名前と理由で分類した
- [ ] 対象 RF の characterization が変更前に通った
- [ ] RF と BF/OPT/DOC を別 commit にした
- [ ] target pixel、selection、raw state、camera restore を確認した
- [ ] Editor/Player、cold/warm、managed/native/GPU を分けて計測した
- [ ] 停止条件に触れた場合、範囲を拡張せず rollback/再分類した
- [ ] R-ID、test、画像/XML/Profiler、commit を相互にリンクした
