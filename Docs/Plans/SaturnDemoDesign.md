# Saturn デモ設計書

> **この文書の位置づけ**
> 実装担当（Sol）向けの設計書です。**絶対仕様ではありません。**現在のコードと照合しながら実装してください。
> ただし、設計全体を再設計し直す必要がない精度まで判断を完了させてあります。
>
> **配置について**: 本リポジトリの既存の設計書は `Docs/` 直下フラット（`Docs/LogicalNearClip仕様.md` 等 14 本）です。
> 今回は依頼で `Docs/Plans/SaturnDemoDesign.md` が明示指定されたため、そちらに従いました。
> 既存規則へ寄せる場合は `Docs/SaturnDemoDesign.md` へ移動してください（参照している他文書はありません）。
>
> **ラベルの意味**
> - `[C]` CONFIRMED — 実ファイルを読んで確認した事実。ファイルパスと行番号を添えてあります
> - `[D]` DECISION — 本設計書での判断
> - `[A]` ASSUMPTION — 未確認の仮定。実装前に検証が必要
> - `[O]` OPEN — 実装前に残る未確定事項

---

## 1. Executive Summary

### 1.1 何を作るか

`Assets/Scenes/Saturn/Saturn.unity`（新規）を入口とする、地球からの打ち上げ〜土星リング内部までを一つの Logical World で辿るデモ。

**目的は映像美ではなく、次の 3 点です。**

1. Omni カリングの効果を視覚的に示す
2. カリングによる処理量削減を数値で測定する
3. カリング On/Off で可視結果が変わらないことを検証する

映像（180 秒）は、この 3 点を成立させるための舞台です。

### 1.2 前提となる最重要の発見

調査の結果、**この依頼の要求の多くは既に実装済み**でした。新規に作るべきものは想定よりずっと少ないです。

| 依頼の要求 | 実態 |
|---|---|
| 「決定的で、任意時刻から評価でき、Recorder で再現するシーケンサー」 | **既に存在** [C]。`GalaxyDirector.Evaluate(double)` が時刻の純関数として設計され、その理由も明文化されている（`Assets/Scenes/Galaxy/Scripts/GalaxyDirector.cs:8-23`） |
| 「巨大座標を float カーブへ損失保存しない」 | **既に達成** [C]。`GalaxyShot` は距離を `Omni.Logical.ScalarField` で保存（`Assets/Scenes/Galaxy/Scripts/GalaxyShot.cs:55-59`） |
| 「ベンチマーク基盤、CSV/JSON 出力、中央値と上位パーセンタイル」 | **既に存在** [C]。`ProfilerCaptureStatistics` が Mean/Median/P95/P99（nearest-rank）、Exporter が JSON + frames CSV + markers CSV |
| 「土星と環」 | **既に存在** [C]。環メッシュ・マテリアル・テクスチャ・内外縁の実測値・環専用カットまで実装済み |
| 「Omni カリング」 | **存在するが、動くオブジェクトには効かない** [C]。ここが本デモの主戦場（1.3 参照） |

したがって本設計の主眼は「新しいデモを作ること」ではなく、
**既存の Galaxy デモ基盤を壊さずに拡張し、動的な大量オブジェクトに対して機能するカリング層を新設すること**です。

### 1.3 中心にある技術的課題

Omni カリングは 2 層構造です [C]（`Assets/Omni/Runtime/Render/RadialCullingSystem.cs:11-42`）。

- **第 1 層**（broad phase・保守的）— `Camera.cullingMatrix` を上書き。錐台の側面 4 平面は対数ワープで不変（ワープはレイ上で距離だけを動かすため角度を変えない）なので Unity ネイティブに委譲し、near/far だけを補正する
- **第 2 層**（厳密）— ベイク済み Logical AABB と論理カメラ位置から放射距離レンジを求め、`Renderer.forceRenderingOff` で落とす

**問題は 2 つあります。**

1. **第 2 層は `IsStatic` なベイク済み Entry しか対象にしません** [C]（`RadialCullingSystem.cs:147`、理由は `:22-25`）。
   動的オブジェクトはベイク時 AABB が現在位置と一致する保証がないためです。
   **公転するリング粒子には第 2 層が一切効きません。**

2. **第 2 層は `Renderer.forceRenderingOff` と `MaterialPropertyBlock` に全面依存しています** [C]。
   どちらも `BatchRendererGroup`（以下 BRG）には存在しない API です。BRG との接続コードは現状ゼロです [C]（grep ヒット 0 件）。

さらに、**`MaterialPropertyBlock` を持つ Renderer は SRP Batcher から外れます** [C]（`Assets/Omni/Runtime/Render/RadialGlobalRenderSystem.cs:1636-1639`）。
Omni は Renderer ごとに MPB を書く設計なので、**通常の Renderer で数万個の粒子を扱うと確実に破綻します**。

→ この 3 点が、リング粒子を BRG で描く必然性の根拠です。

### 1.4 採用する方針（要約）

| 論点 | 決定 |
|---|---|
| 大量描画 | **BRG + Burst Jobs**。Entities（DOTS 本体）は導入しない |
| カリング | `BatchRendererGroup.OnPerformCulling` の中で Omni カリングを自前実行。**数学は既存から抽出して共有** |
| シーケンサー | Galaxy の `GalaxyShot`/`GalaxyShowDefinition`/`GalaxyDirector` を **EXTEND**。新規シーケンサーは作らない |
| 時刻 | `SequenceTime`（映像 0〜180s）と `MissionSimulationTime`（打上げ〜約 7 年）を分離。**両者の写像も純関数** |
| 粒子データ | **Logical 座標を粒子ごとに持たない**。土星中心の軌道要素で持ち、解析的に位置を求める |
| Galaxy デモ | **ファイルを移動・改名しない**。共通層を新設し、Galaxy は基準確認後に段階的に寄せる |

### 1.5 Sol が最初にやること

**Phase 4 以降を広く浅く実装しないでください。** 順序は次のとおりです。

```
Phase 0（基準確認・既存バグの是正）
  → Phase 1（シーケンサー拡張）
  → Phase 2（共通コア抽出 + シェーダー対応）
  → Phase 3（リング 1 セルの縦方向貫通）
```

Phase 3 で「リングセル 1 領域 → 決定論的粒子生成 → BRG 描画 → Omni カリング → On/Off 比較 → 計測 → テスト」が
**完全に動作するまで、Phase 4 以降へ進まないこと。**

---

## 2. 前回太陽系デモの特定結果

依頼では「前回このチャットで設計・実装した太陽系デモ」とされていました。名称から推測せず、実ファイルを調べた結果を示します。

### 2.1 候補は 3 系統あり、正本は Galaxy でした [C]

| 系統 | 判定 | 根拠 |
|---|---|---|
| **(A) `Assets/Scenes/Galaxy/`** | **これが正本** | 5,017 行の完成実装。独自シーケンサー・字幕・音声・テスト・シーン生成ツールが揃っている |
| (B) `Assets/Scenes/Demo/` + `Assets/_Project/DemoPlanetCameraTour*` | 旧世代・**現在無効** | `Assets/Scenes/Demo/Demo.unity:1617-1622` で `Planet Camera Tour` が `m_IsActive: 0`、`:1644` で `DemoPlanetCameraTourController` が `m_Enabled: 0` |
| (C) `Assets/Scenes/Scale/` | 太陽系ではない | 抽象的なスケール比較。`RadialCamera.nearClip` の対数掃引のみで、字幕・音声・Timeline を持たない |

**(B) の `DemoPlanetTour.playable` は孤児アセットです** [C]。
GUID `1015291d8f491e546a1c736e77654e57` を参照する `.unity` / `.prefab` はプロジェクト内に 1 つも存在せず、
`Demo.unity` に `PlayableDirector`（`!u!320`）もありません。`DemoPlanetCameraTourPlayback` もどのシーンにも配置されていません。

→ **Timeline 経路は既に放棄されています。** 本設計で Timeline を採らない判断（13 章）は、この事実と整合します。

### 2.2 Galaxy デモの全ファイル [C]

**ランタイム**（asmdef `Omni.Galaxy.Runtime`、`Assets/Scenes/Galaxy/Scripts/`）

| ファイル | 行 | 役割 |
|---|---|---|
| `GalaxyDirector.cs` | 295 | 進行の中枢。時刻 → カメラ/キャプション/自転 |
| `GalaxyBodyRegistry.cs` | 262 | 島 × 天体キーの索引、自転適用 |
| `GalaxyBodyCatalog.cs` | 207 | 天体データの唯一の正本（static 配列） |
| `GalaxyShot.cs` | 172 | 1 カット定義の struct |
| `GalaxyMath.cs` | 155 | 補間・イージングの純関数群 |
| `GalaxyShowDefinition.cs` | 129 | ショット列の ScriptableObject |
| `GalaxyAudioController.cs` | 98 | BGM / SE |
| `GalaxyCaptionController.cs` | 84 | TextMeshPro への反映 |

**エディタ**（asmdef `Omni.Galaxy.Editor`、`Assets/Scenes/Galaxy/Editor/`）

| ファイル | 行 | 役割 |
|---|---|---|
| `GalaxySceneBuilder.cs` | 624 | **シーンを丸ごと生成** |
| `GalaxyStillCapture.cs` | 463 | Play に入らず編集モードで同期 PNG 撮影 |
| `GalaxyShowAssetBuilder.cs` | 393 | Short / Standard / Long の 3 ショー生成 |
| `GalaxyScaleProbe.cs` | 335 | 回帰プローブ |
| `GalaxyPlayModeCapture.cs` | 301 | Play モード撮影 |
| `GalaxySphereMeshBuilder.cs` | 266 | 高分割 UV 球・環メッシュ生成 |
| `GalaxyMaterialBuilder.cs` | 196 | URP Lit → Radial 変換マテリアル生成 |
| `GalaxyDiagnostics.cs` | 163 | 「なぜ映らないか」の診断 |
| `GalaxyTextureImportConfigurer.cs` | 110 | 8K テクスチャの maxSize 引き上げ |
| `GalaxyAssetUtility.cs` | 27 | `EnsureFolder` |
| `GalaxyEditorAssemblyInfo.cs` | 6 | `InternalsVisibleTo("Omni.Galaxy.Tests")` |

**テスト**（asmdef `Omni.Galaxy.Tests`、EditMode 専用、20 件）
`GalaxyMathTests.cs`(217) / `GalaxyBodyCatalogTests.cs`(176) / `GalaxySphereMeshBuilderTests.cs`(175) / `GalaxyShowDefinitionTests.cs`(163)

**生成アセット**
`Shows/GalaxyShow_{Short,Standard,Long}.asset` / `Materials/Galaxy*.mat`（12 個）/
`Meshes/GalaxySphere_512x256.asset`・`GalaxySphere_1024x512.asset`・`GalaxyRing.asset` /
`PostFX/GalaxyVolumeProfile.asset` / `Textures/8k_moon.jpg`・`8k_saturn_ring_alpha.png`・`8k_stars_milky_way.jpg` /
`Galaxy.unity` / `ScaleProbe.unity`

**Galaxy 専用のドキュメントは存在しません** [C]。`Docs/` 内で "Galaxy" に言及するのは `Docs/LogicalTransform損失API廃止プロンプト.md` のみです。

### 2.3 Galaxy デモのデータフロー [C]

依頼で提示されたフローと実際は異なります。実際は次のとおりです。

```
SequenceTime（GalaxyDirector.m_Time、Update で += Time.deltaTime）
  ↓  GalaxyShowDefinition.TryResolveShot(t) → shotIndex / elapsedInShot / normalized
GalaxyShot（1 カットの定義）
  ↓  shot.ApplyEase(normalized) → eased
  ↓  距離: Omni.Logical.Scalar.TryMultiply(info.RadiusMeters, radii) → GalaxyMath.TryLerpDistanceLog2（log2 空間で補間）
  ↓  方向: GalaxyMath.TryDirectionFromYawPitch(yaw, pitch) → Omni.Logical.Vector3
  ↓  合成: Omni.Logical.Vector3.TryScale + Omni.Logical.Position3.TryAdd（すべて Logical のまま）
Omni.Logical.Transform.LocalPosition / LocalRotation へ書く（書き手はひとり）
  ↓  Omni.Logical.Transform.SyncUnityTransform()
Unity Transform（10,000 m 超では中立化され、正本ではなくなる）
  ↓
【ここから描画。RenderPipelineManager.beginCameraRendering】
  ↓  ① camera.cullingMatrix を「ワープ後の見え方から逆算した実距離ボリューム」へ上書き
  ↓  ② RadialCullingSystem.ApplyShellCulling（静的 Entry のみ、forceRenderingOff）
  ↓  ③ TryCreateCameraRelativeWarpParameters（目 − ワープ中心の Logical 差分 → 仮数/指数）
  ↓  ④ Renderer ごと: TryResolveLogicalRenderPose → Omni.Logical.PhysicalSafety.Evaluate
  ↓                    → localBounds 差し替え → MaterialPropertyBlock 書き込み
  ↓  ⑤ Shader.SetGlobal*（フルスクリーンパス用の保険）
Unity ネイティブのカリング（①の cullingMatrix と②の forceRenderingOff と④の localBounds が効く）
  ↓
URP DrawRenderers
  ↓
頂点シェーダーで対数ワープ（RadialWarp.hlsl）← 圧縮はここでしか起きない
```

**依頼の記述との差**（5 章で詳述）:
- 「ScaleLevel」という概念は**存在しません** [C]（grep 0 件）
- Logical → Render 変換は**カリングより後**に実行されます [C]（`RadialGlobalRenderSystem.cs:1163-1212` の後に `:1218`）

---

## 3. 前回チャットから復元できた設計意図

会話履歴から復元できた意図と、それが現在どうなっているかを対照します。

| 前回の意図 | 現状 |
|---|---|
| 「天体スケール比較を、動画映えする形で見せる」 | Galaxy デモとして実現済み。Standard 75 秒 / 8 カット |
| 「Cinemachine は未対応なのでスクリプトでカメラ制御」 | **表現は不正確だが、結論は正しい**（5.1 参照） |
| 「NASA 等のパブリックドメイン素材を使い、ライセンス不明なものは使わない」 | 遵守されている。クレジットは画面右下 1 行（`GalaxySceneBuilder.cs:510`） |
| 「BGM / SE を付ける」 | **構造だけ実装され、実クリップは全て未割当**（`{fileID: 0}`）。「音源未設定でもデモは破綻せず無音で進行する」という明示的な設計（`GalaxyAudioController.cs:6-10`） |
| 「Timeline は float なので使わない」 | 正しい。ただし理由はより深い（5.2 参照） |

---

## 4. 現在のリポジトリで確認した事実

### 4.1 環境 [C]

| 項目 | 値 | 出典 |
|---|---|---|
| Unity | **6000.5.9f1** | `ProjectSettings/ProjectVersion.txt:1` |
| Render Pipeline | **URP 17.5.0** | `Packages/manifest.json:13` |
| Color Space | **Linear** (`m_ActiveColorSpace: 1`) | `ProjectSettings/ProjectSettings.asset:49` |
| Scripting Backend (Standalone) | **IL2CPP** | 同 `:872-874` |
| Scripting Define Symbols | `APP_UI_EDITOR_ONLY;SENTIS_ANALYTICS_ENABLED` | 同 `:868-869` |
| Input Handler | New Input System 専用 | 同 `:975` |
| Rendering Path | Forward | 同 `:891` |

**パッケージの導入状況** [C]（`Packages/manifest.json` / `Packages/packages-lock.json`）

| パッケージ | 状態 |
|---|---|
| **`com.unity.entities`** | **未導入**（lock にも存在しない） |
| **`com.unity.entities.graphics`** | **未導入** |
| `com.unity.burst` | **1.8.30**（URP 経由の間接依存、depth 1） |
| `com.unity.collections` | **6.5.0**（同） |
| `com.unity.mathematics` | **1.4.0**（同） |
| `com.unity.cinemachine` | 3.1.6 |
| `com.unity.recorder` | 5.1.7 |
| `com.unity.timeline` | 1.8.12 |
| `com.unity.visualeffectgraph` | 17.5.0 |
| `com.unity.splines` | 2.9.0 |
| `com.unity.inputsystem` | 1.20.0 |
| `com.unity.test-framework` | 1.7.0 |
| `com.unity.test-framework.performance` | 3.5.0（間接、depth 2） |

**重要**: Burst / Collections / Mathematics は入っていますが、**Omni のどの asmdef からも参照されていません** [C]。
また **Omni 全体で `BurstCompile` / `IJobParallelFor` / `NativeArray<` の使用は 0 件**です [C]。前例がありません。

**URP アセット** [C]: Quality Level ごとに割り当て。`PC High` → `Assets/Settings/PC/PC_High.asset`。
`m_UseSRPBatcher: 1`(:74) / `m_SupportsDynamicBatching: 0`(:75) / **`m_GPUResidentDrawerMode: 0`**(:87、GPU Resident Drawer 無効) /
`m_SupportsHDR: 1`(:28) / `m_ShadowDistance: 50`(:59) / `m_EnableLODCrossFade: 1`(:34)。

**asmdef 構成** [C]

| asmdef | プラットフォーム | 備考 |
|---|---|---|
| `Radial.Runtime`（`Assets/Omni/Runtime/`） | 全 | Runtime 本体。`Runtime/Diagnostics/` もここ。`allowUnsafeCode: false` |
| `Omni.Editor` | Editor | |
| `Omni.Manager`（`Assets/Omni/Editor/Manager/`） | Editor | `Unity.Cinemachine` を参照。`Editor/Manager/Performance/` もここ |
| `Omni.Converter` | Editor | |
| `Omni.Galaxy.Runtime` / `.Editor` / `.Tests` | 全 / Editor / Editor | |

**Build Settings 登録シーン** [C]（`ProjectSettings/EditorBuildSettings.asset`、5 件）:
`Omni.Logical.Transform` / `TerminalScene` / `OasisScene` / `GardenScene` / `CockpitScene`。
**Galaxy も Scale も未登録**です。だから `OmniPerformancePlayerBuilder` が `BuildPlayerOptions.scenes` を明示指定します。

### 4.2 論理座標基盤 [C]

**精度**（`Assets/Omni/Runtime/Logical/Precision.cs`に固定。Project Settingsやコード生成は使用しない）

| 定数 | 値 |
|---|---|
| `TotalBits` | **128** |
| `FractionalBits` | **32**（位置・Scale） |
| `RotationFractionalBits` | **126**（回転） |
| `IntegerBits` | **95**（符号bitを除く） |
| `LimbCount` | **2** |

→ 表現範囲は約 ±3.96e28 m、分解能は約 2.33e-10 m。
**土星系（約 1e12 m）からリング粒子（約 1e-2 m）まで、1 つのスケールに余裕で収まります。**

**`Omni.Logical.Transform`**（`Assets/Omni/Runtime/Omni.Logical.Transform.cs`、1,804 行）[C]

- `public sealed class Omni.Logical.Transform : MonoBehaviour, Omni.Logical.ISceneViewPositionProvider, ISerializationCallbackReceiver`(`:18-19`)
- プロパティ: `LocalPosition`(Omni.Logical.Vector3, `:377`) / `LocalRotation`(Omni.Logical.Quaternion, `:387`) / `LocalScale`(Omni.Logical.Vector3, `:398`)
- World API: `TryGetWorldLogical`(`:467`) / `TryGetWorldLogicalTrs`(`:484`) / **`TryGetWorldLogicalAffine`**(`:497`、回転・非一様 Scale・Shear を含む基底。毎フレーム描画が使う本命) / `SetWorldLogical`(`:509`) / `TranslateWorldLogical`(`:567`)
- 同期: **`SyncUnityTransform()`**(`:634`) が論理値 → Unity Transform の唯一の正当な書き手
- シリアライズ: `[SerializeField] private ulong[] m_PositionX/Y/Z, m_RotationX/Y/Z/W, m_ScaleX/Y/Z`（**10 本**、`:48-57`）。YAML では 96 文字の hex ブロブ
- 階層規則: **祖先に `Omni.Logical.Transform` があるなら、それは必ず直接の親**（`Assets/Omni/Runtime/Omni.Logical.TransformHierarchy.cs:39-71`）。`Omni.Logical.Transform → 素の Transform → Omni.Logical.Transform` のサンドイッチは禁止
- キャッシュ: core（位置・回転・基底）と scale の 2 段メモ化。Scale 分解（Gram-Schmidt）は**要求した呼び出しだけが払う**
- **単一書き手の不変条件**: `CheckSingleWriterInvariant`(`:822-842`)。`WarnIfConflictingWriterPresent`(`:1199-1235`) が **CinemachineBrain / CinemachineCamera・CharacterController・非 kinematic Rigidbody** の同居を `LogError`

**`Omni.Logical.ScalarField`**（`Assets/Omni/Runtime/Core/Omni.Logical.ScalarField.cs`）[C]
`[Serializable] struct` + `ISerializationCallbackReceiver`。`ulong[] m_Limbs` にパックし `Omni.Logical.Scalar` と暗黙変換。
`FromString(string)` で任意精度 10 進文字列から構築。**Inspector に高精度値を出す唯一の型**です。
`RadialCamera.nearClip/farClip`、`GalaxyShot` の距離がこれを使っています。
なお **`LogicalPosition3Field` という型は存在しません** [C]。3 成分が要る箇所は `Omni.Logical.ScalarField` を 3 本並べます（`GalaxyShot.cs:57-59`）。

**Burst 互換性は部分的です** [C]（共通コア設計の最重要制約）

| 分類 | 内容 |
|---|---|
| **limb 演算のみ（BigInteger 不使用）** | `TryAdd` / `TrySubtract` / `TryMultiply` / `TryReciprocal` / `TrySqrt` / `TryReciprocalSqrt` / `TryScaleByPowerOfTwo` / 比較演算子 |
| **managed境界（文字列割当あり）** | `ToString`。`TryParse`は固定長wordとstackallocで処理し、Runtimeに`BigInteger`は持ち込まない |

`Omni.Logical.IntRaw.ToLimbArray()` は `ulong[]` を確保します。無割り当て版は `TryCopyTo(ulong[])` です。

**`TryLerpLog2` の方式** [C]（`Omni.Logical.Scalar.cs:379-440`）:
`exp2`/`log2` の超越関数近似を使わず、**t の 2 進展開による幾何平均の二分法**。
`guardBits = FractionalBits + 8 = 181` のガードを持ち、端点は raw までビット一致。
反復回数は t の最下位立ちビット依存（最大 173 回）。
テストで `100→10000` の t=0.5 が `1000` とビット一致することが確認済み（`Assets/Omni/Editor/Manager/Tests/Omni.Logical.ScalarTests.cs:104-142`）。

### 4.3 描画とカリング [C]

**URP への挿入点**: `ScriptableRendererFeature` **ではありません**。

```csharp
// Assets/Omni/Runtime/Render/RadialGlobalRenderSystem.cs:546-548
RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
RenderPipelineManager.endCameraRendering   += OnEndCameraRendering;
Camera.onPreCull                           += OnCameraPreCull;  // Built-in RP 互換のみ
```

`Assets/Omni/` に `ScriptableRendererFeature` / `ScriptableRenderPass` の実装はありません [C]。

**Play モード（Game View）で動作します** [C]。Scene View 専用ではありません。
必要なのは `Camera` + `RadialCamera`（enabled）+ 透視投影。Logical 座標で動かすならカメラにも `Omni.Logical.Transform`。
Radial 対応マテリアルを持つ Renderer は自動収集されるのでマーカー不要（`RefreshTargets`, `:634`）。

**高精度 → float に落ちる唯一の地点** [C]（`Assets/Omni/Runtime/Render/Omni.Rendering.Radial.DrawTransform.cs:247-256`）:

```csharp
private static bool TryScaleToFloat(in Omni.Logical.Scalar value, int exponent, out float scaled)
    => Omni.Logical.Scalar.TryScaleByPowerOfTwo(value, -exponent, out var normalized)  // 厳密なビットシフト
       && normalized.TryToFloat(out scaled);                                      // ここで初めて float
```

値を自分の最上位ビットで正規化してから float 化するため、**絶対座標の桁数に関係なく仮数 24 bit 分の相対精度が保たれます**。
**絶対 world 座標は GPU へ一度も渡りません。**

**`_RadialGlobal_*` の区分**（BRG 統合で決定的に効く）[C]（`Assets/Omni/Runtime/Sharders/RadialInject.hlsl:16-38`）

| 区分 | プロパティ |
|---|---|
| **カメラ単位** | `_RadialScale` `_Mode` `_LinearRadius` `_Log2ViewScale` `_EyeRelative`(float4) `_EyeRelativeExponent` `_ViewRow0/1/2`(float4) |
| **オブジェクト単位** | `_UseRadialTransform` `_RadialTransformRelative`(float4) `_RadialTransformExponents`(float4) `_RadialTransformBasisRow0/1/2` `_RadialTransformNormalRow0/1/2` `_UseRigidAnchor` |
| その他 | `_LabelVisible`（CBUFFER 外） |

配布は 2 系統 [C]: カメラ単位を `Shader.SetGlobal*` で配る `WriteGlobalWarpParameters`(`:2394`)、
Renderer ごとに MPB で配る `WriteWarpParameters`(`:2367`) / `WriteRadialTransformParameters`(`:2242-2264`)。

**シェーダーのディレクトリ名は `Assets/Omni/Runtime/Sharders/` です**（`Shaders` ではなく `Sharders`）[C]。

**パス別の挙動** [C]

| パス | 挙動 |
|---|---|
| Forward / Depth / DepthNormals | ワープ有効 |
| **ShadowCaster / Meta** | **意図的にワープ無効**（`RadialVertexInject.hlsl:12-16`）。影は `_OmniRadialTrueWS`（実座標）で計算（`RadialShadowSpace.hlsl:38-51`） |
| Motion Vector | current = previous の fail-open（常にゼロモーション）。Radial 投影と Depth/Forward のスクリーン位置を一致させるため |

**数値安全弁** [C]: `MaxSafeCullingFarNearRatio = 2^20`。超えると射影行列の `m22` が -1.0f に潰れ、
"Screen position out of view frustum" が毎フレーム出ます（実機確認済みと記録あり）。

**10,000 m 境界** [C]（`Assets/Omni/Runtime/Render/Omni.Logical.PhysicalSafety.cs:58`、`DefaultLimit = 10000.0f`）

| しきい値 | 効果 |
|---|---|
| `Omni.Logical.PhysicalSafety.Limit`（10,000 m） | Transform が正本でなくなる。`localBounds` がカメラを包む有限の箱へ差し替わる（`Omni.Logical.RenderProxyRegistry.cs:466-515`）。**Radial 対応マテリアルでないと `forceRenderingOff` で消える**（`:224-234`） |
| `WorldPoseNativeLimit`（1e18 m） | `localPosition = zero` / `localScale = one` の完全な中立プレースホルダになる |

**土星系（約 1e12 m）は前者の領域に全て入り、後者には届きません。**

### 4.4 ベンチマーク基盤（未コミット）[C]

`Assets/Omni/Runtime/Diagnostics/` と `Assets/Omni/Editor/Manager/Performance/` は**未追跡（`??`）**です。

| ファイル | 行 | 役割 |
|---|---|---|
| `Runtime/Diagnostics/OmniPerformanceMarkers.cs` | 54 | `ProfilerMarker` 7 本 |
| `Runtime/Diagnostics/OmniPerformanceBenchmarkRunner.cs` | 714 | Player で `-omni-benchmark` 時のみ動く計測器 |
| `Editor/Manager/Performance/OmniProfilerCaptureExporter.cs` | 601 | `.data` → JSON + CSV |
| `Editor/Manager/Performance/ProfilerCaptureStatistics.cs` | 424 | Unity 非依存の純粋統計 |
| `Editor/Manager/Performance/OmniPerformancePlayerBuilder.cs` | 162 | IL2CPP 計測 Player ビルド |

**既存の ProfilerMarker 7 本** [C]:
`Omni.Logical.Transform.World` / `Omni.Logical.RenderPose` / `Omni.Radial.Camera.Prepare` /
**`Omni.Radial.Culling`** / `Omni.Radial.Render.Bindings` / `Omni.Galaxy.Director` / `Omni.Galaxy.BodyRegistry`

**計測の合格基準は既に定義済み** [C]（`OmniPerformanceBenchmarkRunner.cs:30-35, 437-453`）:
P95 ≤ **16.67 ms** / Max ≤ **33.3 ms**、CPU・GPU 両方、Quality `"PC High"`、1920×1080、vSync = 0。

**統計は非対称** [C]: Player 側 Runner は **P95 / Max のみ**、Editor 側 Exporter が **Mean / Median / P95 / P99**（nearest-rank）。
出力も Runner は **JSON のみ**、Exporter が **JSON + frames CSV + markers CSV**。

**CLI** [C]:
```
-omni-benchmark -omni-benchmark-scene Galaxy -omni-benchmark-warmup 120 -omni-benchmark-frames 600 -omni-benchmark-quit
```
`OmniPerformancePlayerBuilder` は **Galaxy / Scale の 2 シーンをハードコード**しています（`:15-16, 93-106`）。

### 4.5 テストと実行系 [C]

- **すべて EditMode**。PlayMode テストは 0 件、`[UnityTest]` も 0 件。理由は Domain Reload が無効化されていないため（`GalaxyStillCapture.cs:22-27`）
- `Omni.Manager.Tests` 452 件 / 65 ファイル、`Omni.Galaxy.Tests` 20 件 / 4 ファイル
- 属性の分布: `[Test]` 452 / `[TestFixture]` 55 / `[TearDown]` 31 / `[SetUp]` 14 / `[TestCase]` 9
- 実行は **`Tools/Invoke-OmniOpenEditorCommand.ps1`**（起動中の Editor へファイル IPC。batchmode 起動ではない）
  - `run-editmode-tests` → `Omni.Manager.Tests`
  - `run-galaxy-tests` → `Omni.Galaxy.Tests`
  - `build-performance:Galaxy|Scale` / `export-profiler:<絶対.dataパス>` / `galaxy-diagnose` / `galaxy-scale-probe` ほか

---

## 5. チャット内容と現在実装の差

依頼で示された設計意図・前回チャットの記述と、実装の実際の差を列挙します。

### 5.1 「Cinemachine 未対応」の正確な意味 [C]

前回チャットでは「既存の Cinemachine 未対応のため、カメラ制御はスクリプトで実装」とされていました。
**Cinemachine 3.1.6 は導入済みです。** 正確には次のとおりです。

> **Cinemachine と Omni.Logical.Transform は併用できません**
> （`Assets/Scenes/Galaxy/Editor/GalaxySceneBuilder.cs:342-343` に明記。
> 「Omni.Logical.Transform は Transform の唯一の書き手である必要があります」）

裏付け [C]:
- `Omni.Logical.Transform.WarnIfConflictingWriterPresent`(`:1199-1235`) が CinemachineBrain / CinemachineCamera の同居を `LogError`（型ではなく文字列で検出、`:1187-1191`）
- `Omni.Galaxy.Runtime.asmdef` は Cinemachine を参照していない
- `DemoPlanetCameraTourBuilder.cs:171-179` は Cinemachine を使うために **MainCamera から `Omni.Logical.Transform` を削除**している

→ **Saturn でも Cinemachine は使えません。** これは「パッケージが無い」ではなく「アーキテクチャ上の排他」です。

### 5.2 Timeline を使わない理由は「float だから」だけではない [C]

前回チャットでは「Timeline は float だから使わない」と整理しました。これは正しいですが、理由はもう 1 段深いです。

1. Timeline の標準 Animation Track は Unity `Transform` を書きます → **単一書き手の不変条件と正面衝突** [C]
2. カスタム `PlayableBehaviour` / `TrackAsset` の実装はプロジェクト内に **0 件** [C]（前例ゼロ）
3. `DemoPlanetTour.playable` は既に孤児アセット [C]（2.1 参照）

→ 「技術的には可能だがコストに見合わない」ではなく、**標準トラックはアーキテクチャ上使えず、カスタム実装は前例ゼロ**、が正確です。

### 5.3 「ScaleLevel」という概念は存在しない [C]

依頼では「ScaleLevel を反映する」「ScaleLevel の決定方法」「ScaleLevel 切り替え」が繰り返し登場しますが、
`scalelevel` / `scale_level` / `LevelOfScale` の grep は **0 件**です。

Omni は離散的なスケール階層を持たず、**連続的な対数圧縮 + 128bit固定Q95.32**で実現しています。
対応する概念は 3 種類の log2 量です [C]。

| 名前 | 場所 | 意味 |
|---|---|---|
| `RelativePositionExponent` / `BasisExponent` | `Omni.Rendering.Radial.DrawTransform.cs:14,17`（float） | **オブジェクトごと**の 2 進指数。値の最上位ビット位置そのもの |
| `EyeRelativeExponent` | `RadialGlobalRenderSystem.cs:1621` | 目 − ワープ中心の Logical 差分の指数 |
| `Log2ViewScale` | 同 `:1619` | View Scale M = `Camera.nearClipPlane / RadialCamera.nearClip` の log2 |

→ 本設計では「ScaleLevel」という語を使わず、上記 3 つの正確な名前を使います。

### 5.4 「カリング後にワープした」の正確な意味 [C]

コミット `698bc4a`「対数レンダリングのカリングを正常に直す。現状ワープ前でカリングしていたのをカリング後にした」について。

**実行順序自体は変わっていません。** CPU カリング → GPU ワープ、は Unity の不変な構造です。
このコミットが達成したのは、**「CPU カリングに渡す錐台を、ワープ後の見え方から逆算した実距離ボリュームに置き換えた」**ことです。

現行コードの順序 [C]（`RadialGlobalRenderSystem.OnBeginCameraRenderingCore`）:
カリング範囲の決定（`:1163-1212`）→ **Logical → Render 変換（`:1218`）** → MPB 配布 → Unity ネイティブカリング → GPU ワープ。

つまり **Logical → Render 変換はカリングより後**です。依頼の「7. 更新順」で示された論理順（カリング → Logical→Render 変換）とは一致しています。

### 5.5 損失 API 廃止は完了済み。関連文書は参照しないこと [C]

`Docs/LogicalTransform損失API廃止プロンプト.md` は**これから実施する計画書**で、`ExactLocalPosition` 等の API 名を使っています。
しかし `c5a880f` で `Exact` 接頭辞は落とされ、現在は `LocalPosition` / `TryGetWorldLogicalTrs` / `SetWorldLogical` です。
`ExactLocalPosition` はリポジトリ全体で **0 ヒット**。

→ **この文書を設計や実装の根拠に使わないでください。** 現行 API 名と食い違います。

### 5.6 未コミット状態について [C]

設計時点で次が未コミットです。

- **未追跡（`??`）**: `Assets/Omni/Runtime/Diagnostics/`、`Assets/Omni/Editor/Manager/Performance/`、対応テスト 4 本
- **変更（`M`）**: `RadialCullingSystem.cs` / `RadialGlobalRenderSystem.cs` / `Omni.Logical.Transform.cs` / `Omni.Logical.RenderPose.cs` / `GalaxyDirector.cs` / `GalaxyBodyRegistry.cs` / `AssemblyInfo.cs`（いずれも ProfilerMarker 計装の追加）
- `GalaxyStillCapture.cs`（`LogicalPoseScope` によるバグ修正）、`Galaxy.unity`（**撮影の副作用**：島 6 個の `m_IsActive` と回転 raw limb 3 件）

→ **Phase 0 でこの一式をコミットしてから着手してください。**未コミットのまま進めると、回帰の基準が取れません。

---

## 6. REUSE / EXTEND / REFACTOR / REPLACE Map

依頼で指定された 16 要素すべてを分類します。

| # | 要素 | 分類 | 対象 | 根拠・方針 |
|---|---|---|---|---|
| 1 | **シーケンサー** | **EXTEND** | `GalaxyDirector` / `GalaxyShowDefinition` / `GalaxyShot` | 時刻の純関数・`Omni.Logical.ScalarField` 保存・キャプション同居は要求を既に満たす。カメラ軌道表現だけが不足（13 章） |
| 2 | **Omni.Logical.Transform 制御** | **REUSE** | `Omni.Logical.Transform`（`Assets/Omni/Runtime/Omni.Logical.Transform.cs`） | 変更しない。単一書き手の規約に従う側が合わせる |
| 3 | **Camera 制御** | **EXTEND** | `GalaxyDirector.ApplyCamera`(`:203-258`) | 球面座標カットは REUSE。自由 Logical パスのカット種別を追加 |
| 4 | **Mission Time / デモ時間** | **新規（既存契約の上に）** | — | `SequenceTime` は既存。`MissionSimulationTime` を新設し、写像も純関数にする（14 章） |
| 5 | **軌道計算** | **新規** | — | Galaxy には自転（`ApplySpin`）しかなく公転が無い。共通コアへ新設（15 章） |
| 6 | **天体生成** | **EXTEND** | `GalaxyBodyCatalog` / `GalaxySphereMeshBuilder` | カタログに衛星を追加。氷塊メッシュ生成を追加 |
| 7 | **Scene 生成** | **REUSE（パターン）＋新規（実体）** | `GalaxySceneBuilder` を手本に `SaturnSceneBuilder`（新規） | Galaxy の生成器は Galaxy 専用。同じ作法で Saturn 用を書く。**共通化は `GalaxyAssetUtility.EnsureFolder` 等の小物のみ** |
| 8 | **Shader** | **EXTEND** | `Assets/Omni/Runtime/Sharders/RadialInject.hlsl` | DOTS instancing 対応のプロパティ経路を追加（16 章）。既存の非 instancing 経路は変更しない |
| 9 | **Lighting** | **REPLACE（Saturn 側のみ）** | `GalaxyDirector.ApplyKeyLight`(`:280-293`) | カメラ追従キーライトは「どの構図でも見える」ための演出上の妥協。Saturn は太陽直接光 + Planetshine の物理照明。**Galaxy 側は変更しない**（21 章） |
| 10 | **Caption** | **EXTEND** | `GalaxyCaptionController` / `GalaxyShot` の字幕フィールド | Screen Space Overlay の構成は REUSE。Mission Clock と通信ログの行を追加 |
| 11 | **Audio** | **EXTEND** | `GalaxyAudioController` / `GalaxySoundCue` | 「未設定でも無音で破綻しない」構造を維持。通信音声用のチャンネルと処理を追加（22 章） |
| 12 | **Recorder** | **REUSE（手動運用のまま）** | — | Recorder はコードから使われていない [C]。**自動化しない**（依頼にも要求なし）。撮影は `GalaxyStillCapture` パターンを踏襲した `SaturnStillCapture`（新規） |
| 13 | **UI** | **REUSE** | uGUI + TextMeshPro、`LiberationSansSDF` | Overlay Canvas は対数ワープの影響を受けない（`GalaxyCaptionController.cs:6-11`） |
| 14 | **Benchmark** | **EXTEND** | `OmniPerformanceBenchmarkRunner` / `OmniPerformancePlayerBuilder` / `OmniPerformanceMarkers` | シーン名に Saturn を追加、マーカーとカウンタを追加（20 章）。**新規ベンチ基盤は作らない** |
| 15 | **Culling** | **REFACTOR ＋ 新規 Adapter** | `RadialCullingSystem`（数学を抽出）＋ BRG 用カリング（新規） | **本設計の中心**（19 章） |
| 16 | **Asset 管理** | **REUSE** | `GalaxyAssetUtility` / `GalaxyTextureImportConfigurer` の作法 | 生成物は `Assets/Scenes/Saturn/` 配下に閉じる |

### 6.1 二重実装を作らないための境界

| 共通化する（1 つだけ持つ） | デモ固有に残す |
|---|---|
| カリング判定の数学 | カリングの**適用**（`forceRenderingOff` か BRG 可視配列か） |
| 軌道計算・粒子生成・決定論的乱数 | 粒子の**見た目**（Mesh / Material Variant） |
| `MissionSimulationTime` の写像 | 各章の時刻配分 |
| イージング・補間の純関数 | ショット定義の中身 |
| 高精度 → float の正規化（既存 `Omni.Rendering.Radial.DrawTransform`） | — |

**明示的に共通化しないもの** [D]:
- **シーン生成器**（`GalaxySceneBuilder` と `SaturnSceneBuilder`）— 生成するヒエラルキーが全く違い、共通化すると分岐だらけの巨大クラスになる。共有するのは `EnsureFolder` 等の小物のみ
- **天体カタログの構造**（`GalaxyBodyCatalog` と Saturn 系のカタログ）— 前者は「サイズ比較用の静的な表」、後者は「軌道要素を持つ動的な系」。意味が違う（17 章）

---

## 7. 要求の再解釈

依頼の要求のうち、リポジトリの実態に合わせて読み替えたものを明示します。

| 依頼の記述 | 再解釈 | 理由 |
|---|---|---|
| 「DOTS で大量描画」 | **BRG + Burst Jobs**（Entities 非導入） | Entities 未導入 [C]。Entities Graphics は独自カリングを持ち、Omni カリングと二重処理になる。BRG は Core Engine API で Entities 不要 |
| 「ScaleLevel を反映」 | `RelativePositionExponent` / `EyeRelativeExponent` / `Log2ViewScale` の 3 量を正しく扱う | ScaleLevel は存在しない [C]（5.3） |
| 「MonoBehaviour 用カリング数学と DOTS 用を二重実装しない」 | **既存 `RadialCullingSystem` から数学を抽出**し、両 Adapter が使う | 既存が先にある。新規側だけ作ると既存が取り残される |
| 「Timeline / シーケンサーに Omni.Logical.Transform を正式対応させる」 | **Galaxy の自作シーケンサーを拡張**。Timeline は使わない | 標準トラックは単一書き手と衝突、カスタムは前例ゼロ [C]（5.2） |
| 「土星の表面」 | **雲頂すれすれの飛行**（固体表面として扱わない） | 依頼自身が指定 |
| 「Culling On/Off で可視結果が一致することを検証」 | **Omni カリング On と全カリング Off** の 2 状態でスクリーンショット差分 | `Omni.Logical.OmniCullingDebug.DisableCulling` が既に存在 [C] |
| 「負荷 Preset の粒子数」 | **設計書には逆算式と計測手順のみ**。具体数は Phase 4 の実測で確定 | ユーザー確定事項 |

---

## 8. 重要な設計上の対立

設計の中で、両立しない要求が正面からぶつかる箇所です。それぞれ判断と理由を示します。

### 8.1 島の `SetActive` 切替 vs 「一つの Logical World の連続した旅」

**対立**: Galaxy は比較セットを「島」に分け、`SetActiveIsland` で対象以外を丸ごと `SetActive(false)` します [C]（`GalaxyBodyRegistry.cs:61-82`）。
理由は「対数レンダリングでは遠くの島も潰れずに見えるため、距離で分離できない」（`:52-59`）。
一方 Saturn は「一つの Logical World 内の連続した旅」を要求しており、途中でオブジェクトが消えたり現れたりしてはいけません。

**判断 [D]**: **Saturn では島切替を使いません。**

- **Reason**: 「Scene Load や暗転でスケール移動を隠す」ことが非交渉条件で禁止されており、島の突然の出現/消失はそれと同質の破綻に見えます
- **代替**: 天体は実距離で配置し、見えなくなるのは**カリングと見かけの大きさ**によって自然に起きるようにする。これはまさに本デモが実証したい性質そのもの
- **Repository Evidence**: `GalaxyBodyRegistry.SetActiveIsland`(`:61-82`)、`GalaxyDirector.Evaluate`(`:178`)
- **Affected Existing Code**: なし（Galaxy 側は変更しない）
- **Rejected Alternatives**: 島を残して Saturn 用に 1 島だけ使う案 → `GalaxyBodyRegistry` を無理に流用することになり、意味のない間接層が残る
- **Test**: Ch1〜Ch9 を通しで評価し、任意の連続する 2 時刻でオブジェクトの出現/消失が起きないことを EditMode テストで検証（30 章）
- **Rollback**: Saturn 側の実装のみ差し戻せばよい

### 8.2 カメラ追従キーライト vs 物理的に正しい照明

**対立**: Galaxy は主光源をカメラ向きから決めます [C]（`GalaxyDirector.ApplyKeyLight`, `:280-293`）。
理由は「天体は互いに何千万 km も離れているため、光源を空間に固定すると真っ暗な面しか見えないカットが簡単に生まれる」（`:271-279`）。
一方 Saturn は「太陽からの直接光」と「土星の反射光（Planetshine）」を要求しています。

**判断 [D]**: **Saturn は物理照明に置き換えます（Galaxy は変更しない）。**

- **Reason**: 本デモの見どころは「リング粒子が土星の影に入る」「衛星による食」など**照明そのものが情報を持つ**カット。カメラ追従では成立しない
- **リスクの認識**: Galaxy が回避した「真っ暗なカット」問題は Saturn でも起こり得ます。対策は演出側（カメラを太陽と対象の位置関係を考えて配置する）で吸収し、**ライトを動かして誤魔化さない**
- **Affected Existing Code**: なし
- **Test**: Ch5・Ch7 の代表時刻でスチルを撮り、被写体が視認できることを目視確認（自動化しない）

### 8.3 per-vertex ワープの破綻 vs 「雲頂すれすれの飛行」（Ch5）

**対立**: 土星は直径 1.16e8 m [C]（`GalaxyBodyCatalog.cs:102`）。雲頂すれすれではカメラから見た立体角がほぼ 2π sr になります。
これは per-vertex ワープの異方性による球の破綻の**最悪ケース**です。

既知の事実（`Docs/対数(Radial)ビューで巨大な球のper-vertexワープが崩れて見える根本原因と、却下済みの誤仮説.md`）:
圧縮 `f(d)=S·log2(1+d/S)` は動径方向の局所倍率 `f'(d)` と接線方向の `f(d)/d` が異なり、その比（異方性）は `ln(d/S)` で発散します。
原因は「原点からの絶対距離」ではなく「**球自身がワープ中心から見てどれだけの立体角を占めるか**」です。

さらに、per-vertex ワープと剛体アンカーは**数学的に両立しません**（`f'(d) = f(d)/d` が成り立つのは d→0 の極限のみ）。
剛体アンカーは形を保つ代わりに独立オブジェクト間の間隔がズレます。

**判断 [D]**: **(a) 雲頂用の高分割メッシュを用意し、寄る限界距離を設ける（(a)+(b) の併用）。**

- **Reason**: `GalaxySphereMeshBuilder.cs:6-12` に **「この破綻は分割数を上げるほど目立たなくなる」** と明記があり、既存の 512×256 / 1024×512 はまさにその対策 [C]。既存の作法の延長線上で解ける
- **具体**: 土星専用に更に高分割の球（例 2048×1024）を追加し、加えて Ch5 のカメラ最接近距離を「破綻が視認されない距離」として Phase 5 の実測で決める
- **Rejected Alternatives**:
  - (c) このカットだけ剛体アンカー → 独立オブジェクト（リング粒子・衛星）との間隔がズレる。ユーザーは過去に「間隔の正確さが重要」と判断し剛体アンカーの球への適用を全面的に取り消した経緯がある
  - 平面パッチで置き換え → 地平線の丸みが失われ、「土星にいる」感が消える
- **[O] OPEN**: 「破綻が視認されない距離」の具体値は Phase 5 で実測して決める。設計時点では未確定
- **Test**: Ch5 の最接近時刻のスチルを撮り、シルエットに折れが出ないことを目視確認

### 8.4 「カリング効果を測る」 vs 「可視物だけ生成してはいけない」

**対立**: カリングの効果を大きく見せたいなら、視界外に大量の粒子があるほど良い。
しかし非交渉条件で「可視物だけ生成してカリングが高速に見えるベンチマークにしてはいけない」と禁じられています。

**判断 [D]**: **Resident Benchmark と Streaming Benchmark を明確に分離し、両方を測る。**

- **Resident**: リング全周の粒子を**最初から全て生成した状態**で、純粋にカリング判定の効果だけを比較する
- **Streaming**: セルの生成・破棄・再利用を含む実運用性能を比較する
- 両者を同じ表に混ぜず、**別のレポートとして出力する**（20 章）

### 8.5 Burst 化 vs `Omni.Logical.Scalar` の BigInteger 依存

**対立**: カリング数学を Burst 化したいが、`RadialDistanceBounds` は平方根の境界ケースで `System.Numerics.BigInteger` を使います [C]（15 箇所）。
`Omni.Logical.Scalar.TryLerpLog2` も BigInteger 依存で Burst 不可です。

**判断 [D]**: **粒子ごとのホットループでは `Omni.Logical.Scalar` を使わない。**

- 粒子の位置は「土星中心からの軌道要素（`double`）」で持ち、カメラ − 土星の Logical 差分は**フレームに 1 回だけ**高精度で計算する（17 章・18 章）
- ホットループは `double` / `float` と `Unity.Mathematics` のみで構成し、Burst 互換にする
- **`Omni.Logical.Scalar` を使うのはフレームあたり数回の「アンカー計算」だけ**（Burst 外）
- **[A] ASSUMPTION**: この分離で精度が足りることは 17.2 で数値的に示しますが、実測での確認は Phase 3 で行います

---

## 9. 推奨アーキテクチャ

### 9.1 全体像

```
┌─────────────────────────────────────────────────────────────┐
│ 共通・純粋計算層（Unity 非依存 / Burst 互換 / GC 無し）       │
│  ・SaturnOrbitMath      軌道要素 → 位置（解析的）             │
│  ・SaturnRingGenerator  Seed → 粒子（決定論的）               │
│  ・OmniRadialCullMath   放射距離シェル判定（既存から抽出）     │
│  ・SaturnMissionTime    SequenceTime ⇄ MissionSimulationTime │
└───────────────┬───────────────────────┬─────────────────────┘
                │                       │
    ┌───────────▼──────────┐  ┌─────────▼────────────────────┐
    │ MonoBehaviour Adapter │  │ BRG Adapter                  │
    │ ・少数での正しさ確認   │  │ ・大量粒子の本番描画          │
    │ ・既存 forceRenderingOff│ │ ・OnPerformCulling で自前判定 │
    │ ・EditMode テストの基準 │  │ ・per-instance データ生成     │
    └───────────────────────┘  └──────────────────────────────┘
                │                       │
                └───────────┬───────────┘
                            ▼
              Omni 既存の描画基盤（変更しない）
              RadialGlobalRenderSystem / RadialWarp.hlsl
```

**設計の要点** [D]:
1. **計算層は Unity API に一切触れない**。これは既存の `GalaxyMath`（「Unity の Scene やコンポーネントに一切触れないため EditMode テストからそのまま検証できる」`GalaxyMath.cs:8-10`）と `ProfilerCaptureStatistics`（`:289-291`）で確立済みの作法 [C]
2. **MonoBehaviour 版は捨て実装ではない**。少数粒子での正しさ確認、BRG 版との結果比較、共通コアのテストという明確な役割を持つ
3. **既存の Omni 描画基盤は変更しない**。追加するのは BRG 経路と、シェーダーの instancing 対応（既存経路は保持）

### 9.2 新規アセンブリの構成 [D]

```
Assets/Scenes/Saturn/
  Scripts/
    Omni.Saturn.Runtime.asmdef          references: Radial.Runtime, Unity.Mathematics,
                                                    Unity.Burst, Unity.Collections,
                                                    Unity.RenderPipelines.Core/Universal.Runtime,
                                                    Unity.TextMeshPro
    Core/                               ← 純粋計算層（Unity 非依存を保つ）
    Adapters/                           ← MonoBehaviour / BRG
  Editor/
    Omni.Saturn.Editor.asmdef           references: Omni.Saturn.Runtime, Radial.Runtime,
                                                    Omni.Converter, ...
  Tests/
    Omni.Saturn.Tests.asmdef            includePlatforms: [Editor]
                                        defineConstraints: [UNITY_INCLUDE_TESTS]
                                        precompiledReferences: [nunit.framework.dll]
```

**`Radial.Runtime` に Burst / Collections への参照を追加するか** [D]: **追加しません。**
- **Reason**: `Radial.Runtime` は全プラットフォーム向けの基盤で、Saturn デモのためだけに依存を増やすと影響範囲が広がる
- 代わりに **`Omni.Saturn.Runtime` から Burst / Collections を参照**します
- **例外**: 19 章で抽出するカリング数学は `Radial.Runtime` 内に置く必要があります（既存 `RadialCullingSystem` が使うため）。この部分は **BigInteger を通らない実装に限定**し、Burst 属性は付けずに「Burst 互換な書き方」に留めます。`Omni.Saturn.Runtime` 側から `[BurstCompile]` を付けた Job で呼びます
- **[O] OPEN**: `Radial.Runtime`（`allowUnsafeCode: false`）で Burst 互換コードが問題なく書けるかは Phase 2 で検証

### 9.3 却下したアーキテクチャ

| 案 | 却下理由 |
|---|---|
| Entities + Entities Graphics | パッケージ追加が大きく、Entities Graphics 自身のカリングと Omni カリングが二重処理になる。「どちらの効果か」を切り分けられず、本デモの主目的（カリング効果の数値化）と噛み合わない |
| `Graphics.RenderMeshIndirect` 中心 | 可視判定も GPU へ寄るため「Omni カリングが CPU で何個落としたか」の計測が困難 |
| 既存 `RadialCullingSystem` をそのまま動的対応に拡張 | `Renderer.forceRenderingOff` 前提の構造で、Renderer を持たない BRG インスタンスには適用できない。また既存の静的経路の挙動を変えるリスクがある |
| Saturn 専用に全て新規実装 | 二重実装の禁止に抵触。既存のシーケンサー・ベンチマーク基盤が無駄になる |

---

## 10. 代替案との比較

### 10.1 描画方式の比較 [D]

| 観点 | A: Entities Graphics | **B: BRG + Burst（採用）** | C: RenderMeshIndirect | D: 近距離 BRG + 遠距離 GPU |
|---|---|---|---|---|
| パッケージ追加 | entities + entities.graphics | **なし** | なし | なし |
| Omni.Logical.Transform の保存場所 | Entity Component | **NativeArray（軌道要素）** | 同左 | 同左 |
| Camera Relative Render Pose の生成場所 | Entities Graphics 内部 | **自前の Burst Job** | 自前 | 自前 |
| Omni カリングの挿入位置 | 困難（内部カリングと二重） | **`OnPerformCulling`** | GPU 側 | BRG 側のみ |
| カリング効果の計測 | 切り分け困難 | **直接カウント可能** | 困難 | 近距離のみ |
| 既存 MPB 経路との関係 | 不可 | カメラ単位は `SetGlobal` で流用可 | MPB 使用可 | 混在 |
| Editor でのデバッグ性 | 低（SubScene 必須） | **中** | 低 | 中 |
| Phase 3 到達までの距離 | 遠い | **中** | 近い | 遠い（2 系統） |
| 既存 4 シーン + Galaxy への影響 | 大 | **なし** | なし | なし |

**採用 B の理由** [D]: 本デモの主目的が「カリング効果の数値化」であり、
`OnPerformCulling` で可視インスタンスを自分で決める構造が、目的と 1 対 1 に対応するため。

**B の最大のコスト** [C]: `_RadialGlobal_*` のオブジェクト単位プロパティを DOTS instancing 経路で渡すため、
`Assets/Omni/Runtime/Sharders/RadialInject.hlsl` に instancing 用の宣言を追加する必要があります（現行に記述なし）。
これは 16 章で詳述し、**Phase 2 で先に片付けます**。

### 10.2 シーケンサーの比較 [D]

| 観点 | Timeline カスタムトラック | **Galaxy 方式の拡張（採用）** | Saturn 専用に新規 |
|---|---|---|---|
| 高精度値の保存 | 自前で `Omni.Logical.ScalarField` を持てば可 | **既に達成** | 可 |
| 単一書き手との整合 | 標準トラック併用時に衝突 | **既に整合** | 可 |
| 任意時刻評価 | 可 | **既に達成**（`TryResolveShot`） | 可 |
| Recorder 決定性 | 可 | **既に達成** | 可 |
| Editor プレビュー | Timeline の資産が使える | `SaturnStillCapture`（`GalaxyStillCapture` パターン） | 同左 |
| 実装コスト | 高（前例ゼロ、Track/Clip/Mixer/Editor の 4 点セット） | **低** | 中 |
| 二重実装リスク | 中 | **なし** | **高（禁止事項に抵触）** |

---

## 11. 全体データフロー

```
[ユーザースクリプトの Update]

SaturnDirector.Update()
  m_SequenceTime += Time.deltaTime          ← 積算はこの 1 行だけ
  Evaluate(m_SequenceTime)                  ← 以降すべて時刻の純関数

  Evaluate(double sequenceTime):
    ① SaturnMissionTime.ToMissionTime(sequenceTime) → missionTime   [純関数]
    ② show.TryResolveShot(sequenceTime) → shot / elapsed / normalized
    ③ 天体の軌道評価  SaturnOrbitMath.Evaluate(missionTime)         [純関数]
         → 土星・衛星・探査機の Logical 位置
    ④ カメラ姿勢の決定（ショット種別により分岐）
         球面座標カット → 既存 GalaxyDirector 相当の経路
         自由パスカット → SaturnCameraPath.Evaluate(shot, normalized)
       → cameraLogicalTransform.LocalPosition / LocalRotation
       → SyncUnityTransform()
    ⑤ キャプション（Mission Clock・通信ログ含む）
    ⑥ 音（SE キュー・BGM フェード）
    ⑦ リング粒子系へ missionTime を渡す（位置は評価しない。描画時に解析的に求める）

[URP: RenderPipelineManager.beginCameraRendering]

RadialGlobalRenderSystem.OnBeginCameraRenderingCore(camera)     ← 既存・変更しない
    ⓐ camera.cullingMatrix を上書き
    ⓑ RadialCullingSystem.ApplyShellCulling（静的 Renderer のみ）
    ⓒ TryCreateCameraRelativeWarpParameters（目 − ワープ中心の Logical 差分）
    ⓓ Renderer ごとに MPB 配布
    ⓔ Shader.SetGlobal*（カメラ単位の _RadialGlobal_* が全体に効く）← BRG もこれを読む

SaturnRingRenderer（新規・BRG）                                  ← ⓔ の後に働く
    ⓕ フレームに 1 回: カメラ − 土星中心の Logical 差分を高精度で計算
         → double3 の「土星ローカル座標系でのカメラ位置」へ落とす
    ⓖ BatchRendererGroup.OnPerformCulling(cullingContext, ...)
         Burst Job で粒子ごとに:
           軌道要素 + missionTime → 土星ローカル位置（解析的）
           → カメラ相対ベクトル
           → OmniRadialCullMath で放射距離シェル判定 + 錐台判定
           → 可視なら per-instance データを書き出し
         → BatchCullingOutputDrawCommands
    ⓗ per-instance データ = オブジェクト単位の _RadialGlobal_* 相当

[URP: DrawRenderers / BRG のドローコマンド実行]

頂点シェーダー RadialWarp.hlsl                                   ← 圧縮はここでしか起きない
    positionOS → Basis 適用 → 中心相対の指数付き加算
    → RadialSampleRelativeExponent（対数圧縮）
    → objectMapped − eyeMapped → ViewRow 回転 → UNITY_MATRIX_P

[URP: endCameraRendering]
    cullingMatrix / projectionMatrix を復元
```

---

## 12. PlayerLoop および更新順

### 12.1 現状の確定した順序 [C]

`[DefaultExecutionOrder]` は Omni 内に**ゼロ**です（唯一 `Assets/SharedAssets/Scripts/Runtime/SceneTransitionManager.cs:14` の `-100`）。
順序は属性ではなく「どのコールバックで走るか」だけで決まっています。

```
[Update]
  ① ユーザースクリプトの Update()
       GalaxyDirector.Update() → Evaluate(t) → Omni.Logical.Transform へ書く → SyncUnityTransform()
       （Omni.Logical.Transform の world 解決はここでは走らない。pull 型でメモ化される）

[LateUpdate]
  ② Omni.Logical.Transform.DirectRemovalFallbackDispatcher.LateUpdate()（後始末のみ、通常は空振り）

[Rendering: URP がカメラを 1 台ずつ処理]
  ③ RenderPipelineManager.beginCameraRendering
       → RadialGlobalRenderSystem.OnBeginCameraRenderingCore   (:1040)
         a. Omni.Logical.OmniCullingDebug.BeginFrame / 各種 Restore          (:1045-1048)
         b. Preview / Reflection カメラは早期 return            (:1049-1054)
         c. ワープ元解決（Owner → Registry → SceneViewProvider）(:1062-1075)
         d. identity 判定                                       (:1093)
         e. cullingMatrix / projectionMatrix の上書き           (:1164-1192)
         f. RadialCullingSystem.ApplyShellCulling / ClearAll    (:1204-1212)
         g. TryCreateCameraRelativeWarpParameters               (:1218)  ← Logical→Render 変換
         h. RefreshTargets（dirty 時のみ、全 Renderer 走査）     (:1243-1246)
         j. WriteGlobalWarpParameters（Shader.SetGlobal*）      (:1265-1268)
         k. Renderer ごと: TryResolveLogicalRenderPose          (:1310)  ← world 解決が実際に走る
                           Omni.Logical.RenderProxyRegistry.TryPrepare (:1312)  ← localBounds 上書き
                           MPB 書き込み                          (:1319-1339)
  ④ URP: camera.TryGetCullingParameters → context.Cull
  ⑤ URP: DrawRenderers
  ⑥ RenderPipelineManager.endCameraRendering → 各種復元          (:1740-1766)
```

**③ が ④ より前**であることはコード内にも明記があります [C]（`:1285-1287`）。

### 12.2 Saturn での更新順 [D]

依頼が要求する論理順に、実際のコールバックを対応付けます。

| # | 依頼の論理順 | 実際の実行場所 |
|---|---|---|
| 1 | SequenceTime 評価 | `SaturnDirector.Update()`（積算 1 行） |
| 2 | MissionSimulationTime 決定 | `SaturnDirector.Evaluate()` 冒頭（純関数） |
| 3 | Omni.Logical.Transform Sequence 評価 | 同 `Evaluate()` 内 |
| 4 | 惑星・衛星・探査機・リング軌道評価 | 同 `Evaluate()` 内（リング粒子は**ここでは評価しない**） |
| 5 | 親子 Logical Transform 解決 | **pull 型**。③k の `TryResolveLogicalRenderPose` で必要時に解決 |
| 6 | Camera Logical Pose 確定 | 同 `Evaluate()` 内 → `SyncUnityTransform()` |
| 7 | Omni カリング | ③f（既存 Renderer）と ⓖ（BRG 粒子） |
| 8 | Logical → Render 変換 | ③g（カメラ相対）、③k（オブジェクト相対）、ⓕ（粒子のアンカー） |
| 9 | 描画データ更新 | ③k（MPB）、ⓖ（per-instance） |
| 10 | Rendering | ④⑤ |
| 11 | 計測結果記録 | `OmniPerformanceBenchmarkRunner` の `WaitForEndOfFrame` コルーチン |

**Galaxy の更新順と矛盾しません** [D]。`SaturnDirector` は `GalaxyDirector` と同じ位置（`Update`）に入り、
BRG 経路は既存の `beginCameraRendering` の**後**に働きます。

**BRG の登録タイミング** [D]: `SaturnRingRenderer` は `OnEnable` で `BatchRendererGroup` を生成し、`OnDisable` で `Dispose` します。
`OnPerformCulling` は Unity がカリング時に呼ぶので、`beginCameraRendering` で書かれた `Shader.SetGlobal*` の値は既に有効です。
- **[A] ASSUMPTION**: `beginCameraRendering` → `OnPerformCulling` の順序は URP の `RenderSingleCamera` が `BeginCameraRendering` 後に `context.Cull` を呼ぶことから導かれますが、**Phase 3 で実測確認が必要**です。もし逆なら、カメラ単位パラメータを `OnPerformCulling` 内で自前計算する必要があります

---

## 13. Omni.Logical.Transform 対応シーケンサー

### 13.1 現状の到達点と不足 [C]

**既に満たされている要求**:

| 要求 | 実装 |
|---|---|
| 高精度位置の損失なし保存 | `GalaxyShot` の `Omni.Logical.ScalarField` × 5（`GalaxyShot.cs:55-59`） |
| 任意時刻から評価可能 | `GalaxyShowDefinition.TryResolveShot(double)`（`:72-108`） |
| フレームレート非依存・Recorder 決定的 | `GalaxyDirector.Evaluate` が時刻の純関数（`:160-198`） |
| シーク | `SeekAndEvaluate(double)`（`:130-136`、効果音抑止付き） |
| Ease | `GalaxyEaseKind` 3 種 + `ApplyEase`（`GalaxyShot.cs:160-170`） |
| Scale の対数補間 | `GalaxyMath.TryLerpDistanceLog2` → `Omni.Logical.Scalar.TryLerpLog2` |
| Editor プレビュー | `GalaxyStillCapture` + `LogicalPoseScope`（raw limb 非破壊） |
| Undo/Redo・Scene 保存で値が変わらない | `LogicalPoseScope` が `CaptureRawLocalPose`/`RestoreRawLocalPose` で最下位ビットまで保持 |

**不足しているもの** [C]:

1. **カメラ軌道の表現力**。現状は「注視天体を中心とした球面座標（yaw / pitch / distance）」のみ（`GalaxyDirector.ApplyCamera:203-258`）。
   ロケット打ち上げ・惑星間航行・リング内飛行は表現できません
2. **Target Binding が文字列キー**。`TargetBody` / `TargetIsland` が `string`（`GalaxyShot.cs:45,48`）
3. **逆再生の明示的なサポート**がない（`Evaluate` は任意時刻を受けるので原理的には可能）
4. **Clip 間の Blend** がない（ショットは隙間なく連続する前提、`GalaxyShowDefinition.cs:66`）

### 13.2 設計判断: ショット種別の追加 [D]

**Decision**: `GalaxyShot` を直接拡張せず、**Saturn 用のショット型を新設**し、既存と同じ「時刻の純関数」契約を守る。

- **Reason**: `GalaxyShot` に自由パス用のフィールドを足すと、Galaxy 側の Show アセット 3 本のシリアライズが変わり、
  回帰リスクが生じます。非交渉条件「前回太陽系デモを壊して Saturn だけ成立させる」を避けます
- **Repository Evidence**: `Assets/Scenes/Galaxy/Shows/GalaxyShow_{Short,Standard,Long}.asset` が `GalaxyShot` を配列で保持
- **Compatibility**: Galaxy の Show アセットは一切変更されない
- **Rollback**: Saturn 側のファイルを削除するだけ

**新設する型**（`Assets/Scenes/Saturn/Scripts/` 配下、すべて新規）:

| 型 | 種別 | 責務 |
|---|---|---|
| `SaturnShotKind` | enum | `OrbitAroundTarget` / `FreePath` / `FollowSpacecraft` / `CullingCompare` |
| `SaturnShot` | `[Serializable] struct` + `ISerializationCallbackReceiver` | 1 カット。共通フィールド + 種別ごとのフィールド |
| `SaturnKeyframe` | `[Serializable] struct` | 自由パスの 1 キーフレーム。位置は `Omni.Logical.ScalarField` × 3 |
| `SaturnShowDefinition` | `ScriptableObject` | ショット列。`TryResolveShot` は `GalaxyShowDefinition` と同じ契約 |
| `SaturnDirector` | `MonoBehaviour` | `Evaluate(double)` が時刻の純関数 |
| `SaturnCameraPath` | `static class`（純関数） | キーフレーム列 + t → Logical 姿勢 |

### 13.3 位置・回転・スケールの補間方式 [D]

**一つの方式に統一しません。**それぞれ性質が違うためです。

| 対象 | 方式 | 理由 |
|---|---|---|
| **Logical Position（自由パス）** | セグメントごとに**高精度な基準点（アンカー）を持ち、そこからの相対を double で Catmull-Rom 補間** | 巨大絶対座標を毎回128bit固定小数点で補間するより、アンカー相対ならdoubleで十分（13.4で数値的に示す） |
| **Logical Position（軌道上）** | **解析的に軌道要素から求める**（補間しない） | 途中再生でも破綻しない。依頼の必須条件「任意時刻から評価可能」「前フレームからの積算だけに依存しない」を構造的に満たす |
| **距離（注視点からの寄り引き）** | **log2 空間で補間**（既存 `TryLerpDistanceLog2`） | 桁が動くため。既存で実証済み |
| **Rotation** | Slerp（`Omni.Logical.Quaternion` は正規化を保証） | 角度は float で十分（回転は無次元） |
| **Scale** | **log2 空間で補間** | 桁が動くため |
| **FOV** | 線形（float） | 無次元かつ狭い範囲 |

**アンカーの取り方** [D]: セグメント（連続するキーフレーム 2 点）ごとに、始点の Logical 位置をアンカーとする。
補間はアンカーからの相対ベクトル（double3）で行い、最後にアンカーへ Logical で足し戻す。
これは既存の `Omni.Logical.Move.cs:22-25` が採っている「基準値を一度だけ読み、以後そこからのみ再計算する（read-modify-write による正本劣化を避ける）」という作法と同じ思想です [C]。

### 13.4 アンカー相対を double で扱う精度の根拠 [D]

- double の仮数は 52 bit ≈ 4.5e15 の相対分解能
- Saturn デモの最長セグメントは Ch3 の惑星間航行で、約 1.5e12 m（10 AU 相当）
- アンカー相対で 1.5e12 m を double で表すと、分解能は 1.5e12 / 4.5e15 ≈ **3.3e-4 m（0.33 mm）**
- カメラ位置の 0.33 mm の誤差は、その距離では 1 ピクセルの 1e-9 以下に相当

→ **十分です。** float（仮数 24 bit ≈ 1.7e7）なら 1.5e12 / 1.7e7 ≈ 8.8e4 m（88 km）の誤差になり、**使えません**。

### 13.5 Target Binding [D]

**Decision**: **安定 ID（`SaturnBodyId` enum）を使う。**GUID や Binding Asset は使わない。

- **Reason**: 天体・衛星・探査機の集合は**設計時に確定し、実行時に増減しません**。
  GUID や Binding Asset は「実行時に対象が変わる」場合の仕組みで、ここでは過剰です。
  enum なら typo がコンパイルエラーになり、`GalaxyBodyCatalog.Get` が例外で検出する現在の方式（`GalaxyBodyCatalog.cs:151-161`）より早く気付けます
- **Rejected Alternatives**:
  - 文字列キー（Galaxy 現行）→ typo が実行時例外まで露見しない
  - GUID / Binding Asset → 動的な対象が無いのに複雑度だけ増える
  - Entity 生成時 Binding Map → Entities を導入しないので不要
- **リング粒子の扱い**: 粒子は個別に Binding せず、**セル単位で扱う**。粒子は Seed から決定論的に生成されるため、個体を指す ID は不要
- **Compatibility**: Galaxy の文字列キーはそのまま。Saturn 側だけ enum
- **Test**: 全ショットの `SaturnBodyId` が実体に解決できることを EditMode テストで検証（`GalaxyShowDefinitionTests` と同じ作法）

### 13.6 MonoBehaviour と Entity の両対応について [D]

依頼では「GameObject と Entity の両方を安定して指定できる仕組み」が求められていますが、
**Entities を導入しないため、Entity は存在しません。**

代わりに次の 2 種類を扱います。

| 対象 | 指定方法 | 姿勢の供給 |
|---|---|---|
| 個別オブジェクト（土星・衛星・探査機・カメラ） | `SaturnBodyId` | `Omni.Logical.Transform` へ書く（単一書き手） |
| リング粒子（大量） | セル ID + 粒子インデックス | **Transform を持たない**。BRG の per-instance データとして直接生成 |

依頼が示した `Sequence Evaluator → LogicalPoseCommand → Adapter` の構造は、
**個別オブジェクトについてはそのまま採用します**（`SaturnDirector` が `Omni.Logical.Transform` へ書く）。
リング粒子は Transform を持たないため、この経路を通りません。

---

## 14. SequenceTime と MissionSimulationTime

### 14.1 要求と設計 [D]

| 必須条件 | 満たし方 |
|---|---|
| 単調である | 写像を単調増加関数に限定し、EditMode テストで検証 |
| シーク結果が一意 | 写像が純関数。内部状態を持たない |
| フレームレート非依存 | `SequenceTime` のみが積算され、それ以外は全て `SequenceTime` の関数 |
| Recorder で決定的 | 同上。既存 `GalaxyDirector` の契約と同じ |
| 任意時刻から評価可能 | 写像が閉形式 |
| 途中再生でも軌道が破綻しない | 軌道は**解析的**に求める（積分しない） |
| Editor Preview と Runtime が一致 | 同じ純関数を呼ぶ |
| Camera・探査機・衛星・リングが同じ物理時間を使う | `Evaluate` の冒頭で 1 回だけ `missionTime` を求め、全員に配る |
| 前フレームからの積算だけに依存しない | 積算は `SaturnDirector.Update` の 1 行のみ |

### 14.2 写像の設計 [D]

**Decision**: **区分ごとの log 空間線形写像**（区分連続、単調増加）。

Mission 全体は打上げから約 7 年（Cassini の実績 6 年 9 ヶ月に相当）。
これを 180 秒に写すため、区分ごとに異なる時間圧縮率を使います。

| Ch | SequenceTime | MissionSimulationTime | 圧縮率の性格 |
|---|---|---|---|
| 1 | 0–20 s | T+0 〜 T+10 分 | ほぼ実時間（打上げは秒単位の出来事） |
| 2 | 20–38 s | T+10 分 〜 T+30 日 | 対数的に加速 |
| 3 | 38–60 s | T+30 日 〜 T+6.5 年 | 最大圧縮（航行は「何も起きない」時間） |
| 4 | 60–80 s | T+6.5 年 〜 T+6.6 年 | 減速（接近は見せ場） |
| 5–9 | 80–180 s | T+6.6 年 〜 T+7.0 年 | 日〜週単位（衛星の相対運動が見える速さ） |

**実装** [D]: 区分の境界を配列で持ち、区分内は
`missionTime = exp2(lerp(log2(m0), log2(m1), u))`（u は区間内の正規化時刻）で求めます。

- **Reason**: 時間の桁が 10 分 〜 7 年（約 3.7e5 倍）動くため、線形写像では Ch3 が支配的になり Ch1 が潰れます
- 区分の端点で連続、各区分内で単調増加 → **全体で単調**
- `log2` / `exp2` は `double` の標準関数で足ります（`Omni.Logical.Scalar.TryLerpLog2` は不要）。時間は128bit固定小数点の精度を要しません

**[D] 時刻の型**: `MissionSimulationTime` は **`double`（単位: 秒）** とします。
7 年 ≈ 2.2e8 秒。double の分解能は 2.2e8 / 4.5e15 ≈ **5e-8 秒**。十分です。

### 14.3 Ch1 の特別扱い [D]

Ch1 の打上げは「秒単位の出来事」で、他の章と時間スケールが違います。
区分内でさらに細かいイベント（点火・Max Q・ステージ分離・フェアリング分離・探査機分離）を持つため、
**Ch1 内は log 圧縮ではなく線形**とし、イベント時刻を明示的な表で持ちます。

### 14.4 検証 [D]

EditMode テストで次を検証します（`Omni.Saturn.Tests`）。

- 全区間で単調増加（1000 点サンプリングして `t[i+1] > t[i]`）
- 区分境界で連続（左右極限が一致、相対誤差 1e-12 以内）
- 端点が仕様値と一致（`ToMissionTime(0) == 0`、`ToMissionTime(180)` が T+7 年）
- 同じ入力で常に同じ出力（純関数性）
- 逆写像 `ToSequenceTime` との往復が誤差内で一致（シークバー用）

---

## 15. DOTS / MonoBehaviour 共通コア

### 15.1 共通化する範囲 [D]

```
Assets/Scenes/Saturn/Scripts/Core/     ← すべて Unity 非依存の純粋計算層（新規）
```

| 型（新規） | 種別 | 責務 | Burst |
|---|---|---|---|
| `SaturnMissionTime` | `static class` | SequenceTime ⇄ MissionSimulationTime | 不要（フレーム 1 回） |
| `SaturnOrbitElements` | `readonly struct` | 軌道要素（半長径・離心率・傾斜・位相・周期） | 対応 |
| `SaturnOrbitMath` | `static class` | 軌道要素 + 時刻 → 位置（解析的） | **対応必須** |
| `SaturnRingParticle` | `readonly struct` | 粒子 1 個のデータ（17 章） | **対応必須** |
| `SaturnRingGenerator` | `static class` | Seed + セル → 粒子群（決定論的） | **対応必須** |
| `SaturnDeterministicRandom` | `readonly struct` | 決定論的乱数（xorshift 系） | **対応必須** |
| `SaturnRingCell` | `readonly struct` | セル境界（半径帯 × 角度扇 × 高さ層） | **対応必須** |
| `SaturnCameraPath` | `static class` | キーフレーム + t → 姿勢（アンカー相対 double） | 不要（フレーム 1 回） |
| `SaturnLodSelector` | `static class` | 画面上サイズ → 表現の選択 | **対応必須** |

**既存から抽出するもの**（19 章）:

| 抽出元 | 抽出先 | 内容 |
|---|---|---|
| `RadialCullingSystem.TryClassifySquaredShell`(`:385-437`) 等 | `Radial.Runtime` 内の新規 static class | 放射距離シェル判定の数学 |

### 15.2 Burst 制約への適合方針 [D]

ホットループ（粒子ごと）で守るルール:

- `Omni.Logical.Scalar` / `Omni.Logical.Vector3` / `Omni.Logical.Position3` を**使わない**（BigInteger 依存を避ける、8.5 参照）
- `double` / `float` / `Unity.Mathematics` の型のみ
- GC 確保なし、LINQ なし、managed interface なし、virtual dispatch なし、`UnityEngine.Object` 参照なし
- `NativeArray<T>` / `NativeSlice<T>` で入出力

**フレームに 1 回だけ払う高精度計算**（Burst 外）:
- カメラ − 土星中心の Logical 差分（`Omni.Logical.Position3.TryDifference`）
- その差分を土星ローカル座標系の `double3` へ落とす
- 各衛星・探査機の Logical 位置

### 15.3 MonoBehaviour 版の役割 [D]

**捨て実装ではありません。**次の 4 つの明確な役割を持ちます。

1. **少数オブジェクトでの正しさ確認** — 粒子 100 個程度を通常の Renderer で描き、BRG 版と見た目が一致することを確認
2. **Editor Authoring** — セル境界やリング帯をギズモで可視化
3. **共通コアのテスト** — EditMode テストから直接呼べる
4. **BRG 版との結果比較** — 同じ Seed・同じ時刻で、両者が同じ位置・同じ可視判定を返すことを検証（30 章）

**やらないこと** [D]: 大量の岩ごとに MonoBehaviour を付けることは**しません**（非交渉条件）。
MonoBehaviour 版は「セル 1 個ぶんの少数粒子」に限定し、粒子 1 個 = GameObject 1 個の構造は
`SaturnRingDebugView`（新規、テスト・検証専用）でのみ、上限個数を設けて使います。

---

## 16. 採用する DOTS 描画方式

### 16.1 決定 [D]

**Decision**: `BatchRendererGroup` + Burst Jobs。`com.unity.entities` は導入しない。

- **Reason**:
  1. `BatchRendererGroup` は Core Engine API で Entities 不要
  2. `OnPerformCulling` で**可視インスタンスを完全に自前で決められる** → Omni カリングの効果を排他的に計測できる
  3. パッケージ追加ゼロ → 既存 4 シーン + Galaxy への影響なし
  4. Entities Graphics の内部カリングとの二重処理を構造的に回避
- **Repository Evidence**:
  - `com.unity.entities` は `Packages/manifest.json` / `packages-lock.json` に不在 [C]
  - `Unity.Burst` 1.8.30 / `Unity.Collections` 6.5.0 / `Unity.Mathematics` 1.4.0 は利用可能 [C]
  - `BatchRendererGroup` の既存利用は 0 件 [C]
  - MPB を持つ Renderer は SRP Batcher から外れる（`RadialGlobalRenderSystem.cs:1636-1639`）[C]
- **Affected Existing Code**: `Assets/Omni/Runtime/Sharders/RadialInject.hlsl`（instancing 経路の**追加**。既存経路は保持）
- **Rejected Alternatives**: 10.1 の表を参照
- **Compatibility**: 既存の非 instancing 経路は変更しないため、Galaxy・Terminal・Cockpit・Garden・Oasis に影響なし
- **Test**: Phase 2 で「既存 5 シーンがマゼンタ化しない」ことを確認（シェーダーを触る回の既定の回帰確認）
- **Rollback**: `RadialInject.hlsl` の追加ブロックを削除し、Saturn 側を無効化

### 16.2 GPU パラメータの配布経路 [D]

4.3 で示した区分を、そのまま配布経路に対応させます。

| 区分 | プロパティ | 配布方法 |
|---|---|---|
| **カメラ単位** | `_RadialGlobal_RadialScale` `_Mode` `_LinearRadius` `_Log2ViewScale` `_EyeRelative` `_EyeRelativeExponent` `_ViewRow0/1/2` | **既存の `Shader.SetGlobal*` をそのまま利用**（`WriteGlobalWarpParameters`, `:2394`）。BRG からも読める |
| **オブジェクト単位** | `_RadialGlobal_UseRadialTransform` `_RadialTransformRelative` `_RadialTransformExponents` `_RadialTransformBasisRow0/1/2` `_RadialTransformNormalRow0/1/2` | **BRG の per-instance データ**として `GraphicsBuffer` に詰める |

**これが本方式の要点です** [D]: カメラ単位のパラメータは既に `Shader.SetGlobal*` で配られており、
**BRG 経路でも追加作業なしで効きます**。新規に必要なのはオブジェクト単位のみです。

**per-instance に必要な最小データ** [D]:

| 項目 | 型 | バイト |
|---|---|---|
| `_RadialTransformRelative`（仮数 xyz） | float3 | 12 |
| `_RadialTransformExponents`（位置指数・基底指数・予約・PrecisionGuaranteed） | float4 | 16 |
| `_RadialTransformBasisRow0/1/2` | float3 × 3 | 36 |
| **合計** | | **64 バイト/インスタンス** |

法線行（`NormalRow0/1/2`）は、リング粒子が**一様スケール**であれば基底から導出できるため送りません [D]。
氷塊を非一様に潰す場合は追加 36 バイトが必要です。

- **[D]** リング粒子は**一様スケールに限定**します。形の不規則さは**メッシュ Variant** で表現します。
  これで per-instance データが 64 バイトに収まり、100 万粒子で 64 MB です。

### 16.3 `RadialInject.hlsl` への追加 [D]

**現行**（`:19` 付近）:
```hlsl
#if !defined(SCALESPACE_RADIAL_SHADERGRAPH_PROPERTIES)
CBUFFER_START(RadialGlobalPerMaterial)
    float  _RadialGlobal_RadialScale;
    ...
CBUFFER_END
#endif
```

**追加する構造** [D]:
```hlsl
#if defined(UNITY_DOTS_INSTANCING_ON)
    // オブジェクト単位のみ DOTS instanced property として宣言する。
    // カメラ単位のパラメータは Shader.SetGlobal* が配るため、ここには入れない。
    UNITY_DOTS_INSTANCING_START(MaterialPropertyMetadata)
        UNITY_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformRelative)
        UNITY_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformExponents)
        UNITY_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformBasisRow0)
        UNITY_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformBasisRow1)
        UNITY_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformBasisRow2)
    UNITY_DOTS_INSTANCING_END(MaterialPropertyMetadata)
    // アクセサを instanced 版へ差し替える
#endif
```

そのうえで、既存のアクセサ関数（`ScaleSpaceRadialUsesLogicalTransform` `ScaleSpaceRadialBasis`
`ScaleSpaceRadialNormalBasis` `ScaleSpaceRadialObjectSample` 等、`RadialInject.hlsl:42-`）を、
`UNITY_DOTS_INSTANCING_ON` の有無で読み先を切り替える形にします。

- **[D]** **既存の非 instancing 経路は 1 文字も変えません。**`#if` の追加のみです
- **[D]** 法線基底は一様スケール前提で基底から導出（16.2 の決定に対応）
- **[O] OPEN**: `UNITY_DOTS_INSTANCING_ON` を有効にするには、シェーダーに `#pragma multi_compile _ DOTS_INSTANCING_ON` 相当が必要です。
  Omni のシェーダーは `OmniShaderPatcher` が生成するため、**パッチャー側にも対応が要るか**を Phase 2 冒頭で確認してください
- **[A] ASSUMPTION**: `RadialGlobalPerMaterial` CBUFFER と DOTS instanced property の共存が問題なく動くこと。
  Phase 2 で最小シェーダーを 1 本作って先に検証します

### 16.4 バッチ分割の単位 [D]

**Decision**: **（リングセル）×（Mesh Variant）×（Material Variant）** を 1 バッチとする。

- **Reason**:
  - セル単位にすると、カリングでセルごと落とせる（粗い判定で大量に落とせる）
  - Mesh / Material Variant はドローコールの都合上どのみち分ける必要がある
- **Rejected Alternatives**:
  - 全粒子を 1 バッチ → セル単位の粗いカリングができず、常に全粒子を個別判定することになる
  - 粒子ごと → バッチ数が爆発する
- **[O] OPEN**: セルの分割数（半径帯 × 角度扇 × 高さ層）の具体値は Phase 4 の実測で決めます。
  設計時点では「1 セルあたり数千〜数万粒子」を目安とします

### 16.5 `Camera.cullingMatrix` と BRG の関係 [O]

**[O] OPEN — Phase 3 で最初に検証すべき事項**

Omni は `Camera.cullingMatrix` を上書きして第 1 層カリングを行います [C]。
BRG の `OnPerformCulling` には `BatchCullingContext.cullingPlanes` が渡されます。

**確認すべきこと**: `cullingPlanes` が、上書き後の `cullingMatrix` から導出されたものか、
それとも元の `projectionMatrix` から導出されたものか。

- **前者なら**: Omni の第 1 層がそのまま BRG にも効きます。`cullingPlanes` をそのまま使えます
- **後者なら**: `cullingPlanes` を無視し、`OnPerformCulling` 内で Omni の論理錐台を自前で構築します

**どちらでも設計は成立します** [D]。第 2 層（放射距離シェル判定）は**どのみち自前で書く**ため、
第 1 層も自前にするコストは小さいです。ただし**どちらかを Phase 3 の最初に確定させてください**。
確定するまで、この部分の実装を「たぶん効く」で進めないこと。

---

## 17. リング粒子生成と軌道

### 17.1 粒子データのレイアウト

**Decision** [D]: 粒子は **Logical 座標を持たず、所属セルからの相対な軌道要素**で持つ。

**Reason**: `Omni.Logical.Position3` は 3 × 48 = 144 バイト。100 万粒子で 144 MB になり非現実的です。
また `Omni.Logical.Scalar` の演算は BigInteger 経路を含み Burst 化できません（8.5）。

| フィールド | 型 | バイト | 内容 |
|---|---|---|---|
| `RadiusOffset` | float | 4 | 所属セルの半径帯基準からの相対半径 |
| `PhaseOffset` | float | 4 | 所属セルの角度扇内の正規化位相（0〜1） |
| `Height` | float | 4 | リング面からの高さ |
| `Size` | float | 4 | 粒子半径 |
| `SpinAxis` | uint | 4 | 回転軸（八面体マップで packed） |
| `SpinRate` | float | 4 | 自転角速度 |
| `SpinPhase` | float | 4 | 初期自転位相 |
| `Variant` | uint | 4 | Mesh / Material Variant + 予備ビット |
| **合計** | | **32 バイト** | |

100 万粒子で **32 MB**（GPU へ送る per-instance データ 64 バイト = 64 MB とは別枠）。

**角速度は保持しません** [D]。軌道半径から Kepler の法則で導出できるためです（17.3）。

### 17.2 float で足りることの数値的根拠

これが「粒子ごとに高精度型を持たない」判断の要です。

**絶対値のまま float に持つと破綻します。**
リング半径は 7.4658e7 〜 1.3678e8 m [C]（`GalaxyBodyCatalog.cs:115,120`）。
float の相対分解能は仮数 24 bit ≈ 1.7e7 なので、1.4e8 / 1.7e7 ≈ **8.2 m の誤差**。
粒子サイズ 1e-2 〜 10 m に対して致命的です。

**セル相対なら足ります。**

| 量 | セル幅の目安 | float 相対での分解能 | 粒子サイズとの比較 |
|---|---|---|---|
| 半径 | 1e5 m | 1e5 / 1.7e7 ≈ **6e-3 m** | 1e-2 m の粒子に対し十分 |
| 位相 | 扇 1 個を 0〜1 に正規化 | 1 / 1.7e7 ≈ 6e-8 | 半径 1.4e8 m での弧長 ≈ 1.4e8 × (2π/64) × 6e-8 ≈ **8e-4 m** |
| 高さ | リング厚 10 m 〜 1 km | 十分 | — |

**セルの基準値（半径帯の内縁半径・扇の開始角）は `double` で持ちます** [D]。
double の相対分解能は 4.5e15 なので 1.4e8 / 4.5e15 ≈ **3e-8 m**。誤差の主因になりません。

→ **セル基準 double + 粒子相対 float** で、粒子サイズの 1/10 以下の精度が保てます。

### 17.3 軌道の解析的評価

**Decision** [D]: 粒子位置は **Kepler の第 3 法則から解析的に求める。積分しない。**

土星の重力定数 `GM = 3.7931187e16 m^3/s^2`（標準値）を定数として持ちます。

```
角速度          w(r) = sqrt(GM / r^3)
時刻 t での位相  theta(t) = theta0 + w(r) * t
土星ローカル位置 x = r*cos(theta),  y = height,  z = r*sin(theta)
                （土星の赤道面を XZ 平面とする）
```

**Reason**: 依頼の必須条件「途中再生でも軌道が破綻しない」「前フレームからの積算だけに依存しない」
「任意時刻から評価可能」を**構造的に**満たします。積分では成立しません。

**離心率・軌道傾斜は 0 とします** [D]。実際のリング粒子はほぼ円軌道・ほぼ赤道面上で、
離心率を入れても見た目に寄与せず、粒子データと計算量だけが増えます。

**自転**も同様に解析的です: `spinPhase(t) = SpinPhase + SpinRate * t`。

**差動回転が見どころになります**（実測半径からの計算）:

| 位置 | 半径 | 公転周期 |
|---|---|---|
| C 環内縁 | 7.4658e7 m | 約 **5.8 時間** |
| A 環外縁 | 1.3678e8 m | 約 **14.3 時間** |

内側が約 2.5 倍速い。Ch7 でカメラを止めても、この差動回転で絵が動き続けます。
依頼の「カメラを止めて MissionSimulationTime だけを進めても相対運動が確認できる」要求は、これで満たされます。

### 17.4 決定論的生成

**Decision** [D]: 粒子は **セル ID + グローバル Seed から決定論的に生成**する。シーンに保存しない。

```
particleSeed = Hash(globalSeed, cellId, particleIndex)
```

- ハッシュは xorshift 系または `Unity.Mathematics.Random`（Burst 互換）
- **同じ Seed・同じセル ID なら、いつ何度生成しても同一の粒子群**が得られます
- これにより次が同時に成立します:
  - 数百万個のオブジェクトをシーンに保存しない（非交渉条件）
  - Streaming（セルの生成・破棄・再利用）が可能
  - Resident と Streaming で**同じ粒子群**を扱えるため、両ベンチマークが比較可能
- **Test**: 同じ Seed で 2 回生成し、全粒子が bit 単位で一致することを EditMode テストで検証

### 17.5 サイズ分布

実際の土星リング粒子は、おおむね冪則分布（小さいものほど圧倒的に多い）です。

**Decision** [D]: 冪則分布（指数 q ≈ 3）を逆関数法でサンプリング。サイズと材質に相関を持たせる。

**Reason**: 一様分布だと「均一な岩が並ぶ」見た目になり、
非交渉条件「リングを均一な巨大岩の迷路にしてはいけない」に抵触します。
大きいものほど汚れた氷・岩石成分が多くなるよう Variant を選ぶことで、視覚的な多様性が出ます。

---

## 18. リング空間分割

### 18.1 セルの定義

既存 Omni に汎用の空間階層はありません [C]（`RadialCullingSystem` はベイク済み Entry の**線形全走査**、`:131-199`）。
そのため Saturn 用のセル分割を新設しますが、**将来汎用化できる形**にします。

```
セル = (Band, RadialSegment, AngularSector, VerticalLayer)
```

| 次元 | 意味 | 分割の考え方 |
|---|---|---|
| Band | C / B / A 環など物理的に異なる帯 | 実測の境界半径で区切る |
| RadialSegment | Band 内の半径方向の分割 | 幅 1e5 m 程度（17.2 の精度根拠） |
| AngularSector | 角度方向の扇 | 2π / 64 程度（18.3 の理由） |
| VerticalLayer | 高さ方向 | 通常 1 層。Ring Dive でのみ細分 |

セル ID は 4 つのインデックスを 1 つの `uint` にパックします [D]。

**セルの AABB は解析的に求まります** [D]。半径帯 × 角度範囲 × 高さ範囲から
土星ローカル座標系の AABB を閉形式で計算できるため、**セル単位の粗いカリングが可能**です。

### 18.2 セルも公転させる

**Decision** [D]: セルの角度扇は**固定せず、時刻の関数として公転させる**。

```
セルの角度範囲(t) = [theta0 + w(r_cell)*t,  theta1 + w(r_cell)*t]
```

**Reason**: セルを空間に固定すると、公転する粒子がセル境界をまたぎ**再割り当てが必要**になります。
セルも一緒に回せば**粒子は永久に同じセルに属し**、次が成立します。
- 再割り当てのコストがゼロ
- 粒子データが時刻に依存せず不変 → Streaming のキャッシュが単純になる

**Rejected Alternatives**: セル固定 + 毎フレーム再割り当て → 100 万粒子の再ソートは非現実的。

### 18.3 差動回転によるセルの引き伸ばし

セルを公転させると、**セル内でも内側と外側で角速度が違う**ため、時間経過でセルが角度方向に引き伸ばされます。

**数値**: `dw/dr = -1.5 * w / r`。r = 1e8 m, w ≈ 2e-4 rad/s とすると `dw/dr ≈ -3e-12 rad/(s*m)`。
セル幅 1e5 m では `Δw ≈ 3e-7 rad/s`。1 日（86400 s）で `Δtheta ≈ 0.026 rad ≈ 1.5 度`。

扇の幅が 2π/1024 ≈ 0.35 度だと、1 日で 4 セル分ずれてしまいます。

**Decision** [D]: 次の 2 つを併用します。

1. **扇の幅を広めに取る**（2π/64 ≈ 5.6 度）。1 日のドリフト 1.5 度は扇幅の 27% に収まる
2. **セルの AABB を、経過時間に応じたドリフト分だけ角度方向に膨らませる**（保守的に）

**Reason**: カリングは fail-open（迷ったら描く）が安全側です。
既存 `RadialCullingSystem.RegisterFailOpen`(`:472-477`) と同じ方針で、
AABB を保守的に膨らませるのは正しい方向の誤差です。

**[O] OPEN**: 扇幅・半径帯幅の具体値は Phase 4 の実測で最終決定します。
上記は「1 セルあたり数千〜数万粒子」を目安にした初期値です。

### 18.4 既存カリングとの関係

**Decision** [D]: セル分割は Saturn 側に置き、既存 `RadialCullingSystem` は変更しない。

**Reason**: 既存は「ベイク済み静的 Entry の線形走査」で、動的なセル階層とは前提が違います。
無理に統合すると既存の静的経路にリスクが及びます。

**将来の汎用化**: セル階層のインターフェース（AABB を返す・子を列挙する）は素直に切っておき、
将来 Omni 本体へ移す余地を残します。ただし**今回は移しません**。

---

## 19. Omni カリング統合

**本設計の中心です。**

### 19.1 何が問題か（再掲）[C]

- 第 2 層（`RadialCullingSystem`）は `IsStatic` なベイク済み Entry 専用（`:147`）→ **動く粒子に効かない**
- 第 2 層は `Renderer.forceRenderingOff` 依存 → BRG には `Renderer` が無い
- パラメータ配布は `MaterialPropertyBlock` 依存 → BRG には MPB が無い

### 19.2 カリング数学の共有方針

**Decision** [D]: **まず既存の Logical 実装が Burst 互換かを検証し、互換なら共有する。
非互換な場合にのみ double 版を作り、同値性をテストで縛る。**

**Reason**: 依頼の非交渉条件「MonoBehaviour 用カリング数学と DOTS 用カリング数学を二重実装しない」を最優先します。
検証せずに double 版を作るのは、この条件に抵触します。

**検証すべきこと** [O]: `RadialDistanceBounds.TryGetSquaredRange`
（`Assets/Omni/Runtime/Core/RadialDistanceBounds.cs:44`）は
「平方根と BigInteger を境界ケースまで遅延」する設計です [C]。
**通常経路が BigInteger を通らないなら、そのまま Burst Job から呼べる可能性があります。**
Phase 2 の最初にこれを確認してください。

**分岐**:

| 検証結果 | 対応 |
|---|---|
| **Burst 互換だった** | 既存をそのまま共有。理想的。追加実装なし |
| **非互換だった** | `OmniRadialCullMath`（新規・double 版）を作り、**既存 Logical 版と同じ入力で同じ判定を返すこと**を EditMode テストで検証。境界ケース（near ちょうど / far ちょうど / AABB がカメラを含む / 退化 AABB）を網羅する |

後者は「二重実装」ではなく、**精度違いの 2 実装が同一の意味論を持つことをテストで保証する**形にします。

**[A] ASSUMPTION**: どちらになるかは未確認です。
**Phase 2 で確定するまで、この部分の実装方針を決め打ちしないでください。**

### 19.3 BRG でのカリング構造

`BatchRendererGroup.OnPerformCulling` の中で **2 段階**で判定します。

```
【フレーム 1 回・Burst 外】
  カメラ − 土星中心の Logical 差分       Omni.Logical.Position3.TryDifference
  → 土星ローカル座標系でのカメラ位置 double3
  → 論理 near / far のしきい値（Omni.Logical.NearClipMath 由来）

【第 1 段: セル単位・Burst Job】
  各セルについて:
    セル AABB（解析的・ドリフト膨張込み） vs 錐台
    セル AABB の放射距離レンジ vs near/far シェル
    セルの画面上サイズ vs しきい値（表現の選択）
  → 可視セルのリスト + 各セルの表現種別（Macro / Meso / Micro / 非表示）

【第 2 段: 粒子単位・Burst Job（Meso のセルのみ）】
  各粒子について:
    軌道要素 + missionTime → 土星ローカル位置（解析的）
    → カメラ相対ベクトル
    → 放射距離判定 + 錐台判定 + 画面上サイズ判定
  → 可視粒子の per-instance データを書き出し

  → BatchCullingOutputDrawCommands へ詰める
```

**この構造の利点** [D]:
- セル単位で大量に落とせるため、粒子単位の判定回数が激減します
- **「Broad Phase 候補数」「個別判定数」「可視数」が自然にカウントできます**（依頼の計測要求そのもの）
- カリングを完全に自前で持つため、**Culling Off との比較が公平**です（同じコードパスで判定だけ飛ばす）

### 19.4 比較モードの実装

依頼が要求する比較モードを、**同一コードパス上のフラグ**で実現します。

| モード | 実装 |
|---|---|
| **Culling Off** | 第 1 段・第 2 段の判定を**行わず**、全セル・全粒子を可視として出力 |
| **Backend Standard Culling** | `BatchCullingContext.cullingPlanes` による錐台判定のみ（放射距離シェル判定を行わない） |
| **Omni Culling** | 第 1 段 + 第 2 段のフル判定 |
| **Omni Culling Debug** | フル判定 + 除外理由別のカウントと可視化 |
| Omni + Streaming | フル判定 + セルの動的生成・破棄 |

**Reason**: モードごとに別実装を作ると比較の公平性が崩れます。**判定だけを切り替える**のが正しい形です。

**同一にする条件**（依頼指定）: Camera Path / SequenceTime / MissionSimulationTime / Random Seed /
粒子数 / LOD / Light / Shader / Resolution。
これらは `SaturnDirector` と `SaturnRingConfig`（新規 ScriptableObject）が一元管理し、**モード切替では触りません**。

### 19.5 可視結果の一致検証

依頼の「Culling On/Off で可視結果が変わらないことを検証する」への対応です。

**Decision** [D]: **スクリーンショット差分による半自動検証。**

```
1. Culling Off で時刻 t のスチルを撮る     → off_t.png
2. Omni Culling で同じ時刻のスチルを撮る   → on_t.png
3. ピクセル差分を取り、許容差を超えるピクセル数を数える
4. Ch7 / Ch9 の代表 5 時刻で実施
```

撮影は `GalaxyStillCapture` のパターン（Play に入らず、`Evaluate(t)` が純関数であることを利用した同期撮影）を
踏襲した `SaturnStillCapture`（新規）で行います [C: 出典 `Assets/Scenes/Galaxy/Editor/GalaxyStillCapture.cs:41-132`]。

**許容差を 0 にはしません** [D]。浮動小数の非決定性やソート順の違いで最下位ビットが揺れうるためです。
**しきい値と「差分が出たピクセルの位置」を記録**し、輪郭に集中していれば許容、面で出ていれば不合格とします。

**[O] OPEN**: 許容しきい値の具体値は Phase 3 の実測で決めます。

既存の `Omni.Logical.OmniCullingDebug.DisableCulling` [C] を Culling Off に流用します。

### 19.6 既存 MonoBehaviour 経路への影響

**Decision** [D]: **既存 `RadialCullingSystem` の挙動を 1 ビットも変えない。**

- 19.2 で共有できた場合、抽出は**呼び出し先を移すだけ**でアルゴリズムを書き換えません
- **Test**: 抽出の前後で既存の `Omni.Manager.Tests`（452 件）が全て通ること。
  特にカリング関連テストと `RadialDistanceBoundsTests` を重点確認
- **Rollback**: 抽出をやめて元のファイルに戻す（1 コミットで戻せる粒度に保つ）

### 19.7 計測の接続点

既存の `OmniPerformanceMarkers`（`ProfilerMarker` 7 本）[C] に追加します。

| 追加する `ProfilerMarker` | 名前 |
|---|---|
| リングのセル判定 | `Omni.Saturn.Ring.CellCull` |
| リングの粒子判定 | `Omni.Saturn.Ring.ParticleCull` |
| per-instance データ生成 | `Omni.Saturn.Ring.InstanceWrite` |
| 軌道評価 | `Omni.Saturn.Orbit` |
| Director | `Omni.Saturn.Director` |

**カウンタ系は `ProfilerCounterValue<int>` を使います** [D]（時間ではなく個数のため）。

| カウンタ | 内容 |
|---|---|
| `Omni.Saturn.Cells.Total` / `.Tested` / `.Visible` | セル数 |
| `Omni.Saturn.Particles.Total` / `.Tested` / `.Visible` | 粒子数 |
| `Omni.Saturn.Rejected.Frustum` / `.Near` / `.Far` / `.ScreenSize` | 除外理由別 |
| `Omni.Saturn.DrawCommands` | 描画提出数 |

**[A] ASSUMPTION**: 既存 Runner は**時間系のマーカーのみ**を扱っています
（`ReadRecorderValue`, `OmniPerformanceBenchmarkRunner.cs:236`、`ProfilerMarkerDataUnit.TimeNanoseconds` で分岐）。
**カウンタ対応（`ProfilerMarkerDataUnit.Count` の分岐）の追加が必要**です。

---

## 20. Macro / Meso / Micro 表現

### 20.1 三層の役割

| 層 | 対象 | 実装 | 個数の目安 |
|---|---|---|---|
| **Macro** | 遠距離から見たリング全体 | **既存の円盤メッシュ**（`Assets/Scenes/Galaxy/Meshes/GalaxyRing.asset` + `Materials/GalaxyRing.mat`）を流用 | 1 |
| **Meso** | 個別に認識できる氷塊 | **BRG**（本設計の主役） | 数万〜数百万 |
| **Micro** | 微細な氷粒・粉塵 | **VFX Graph**（17.5.0 導入済み [C]）または GPU パーティクル | カメラ近傍のみ |

**Macro は REUSE です** [C]。環メッシュ・マテリアル（AlphaClip + Cull Off）・
テクスチャ（`Textures/8k_saturn_ring_alpha.png`）が既に存在します。

### 20.2 層の切り替え

**Decision** [D]: 切り替えは**距離ではなく「セルの画面上サイズ」**で行う。

```
セルの画面上サイズ = セル AABB の見かけの角直径 / カメラの垂直画角
```

| 画面上サイズ | 表現 |
|---|---|
| しきい値未満 | Macro に吸収（個別粒子を出さない） |
| 中間 | Meso（BRG） |
| 大きい かつ カメラ至近 | Meso + Micro |

**Reason**: 対数レンダリングでは「距離」と「見かけの大きさ」が線形に対応しません。
画面上サイズで判定すれば、対数圧縮の影響を受けずに一貫した基準になります。
これは既存 `GalaxyStillCapture.DescribeFraming`(`:242-319`) が
`screen={画面占有率}` を診断値として出している思想と同じです [C]。

**[O] OPEN**: しきい値の具体値は Phase 4 の実測で決めます。

### 20.3 二重描画の防止

**Decision** [D]: **Macro が描く領域では Meso を出さない。** セル単位で排他的に決める。

Macro（円盤メッシュ）は連続面としてリング全体を描くため、
同じ領域に Meso の粒子を出すと二重に見えます。
セルごとに「Macro / Meso / Micro / 非表示」のいずれか **1 つだけ**を選びます。

**遷移の見せ方** [D]: しきい値でパチンと切り替えると popping が出ます。
遷移帯を設け、Macro のアルファを落としながら Meso を出す**クロスフェード**にします。
Ch7 の「リング全景から個別粒子への連続移行」はこの遷移そのものが見どころです。

**Test**: Ch7 を通しで評価し、遷移帯で明滅や急な密度変化が起きないことを目視確認。

### 20.4 Micro 層の扱い

**Decision** [D]: Micro は**すべてを実体として持たない**。カメラ近傍のみ、VFX Graph で生成する。

依頼にも「Micro Layer をすべて Entity にする必要はありません」とあります。
Micro は「空気感」を出す装飾で、カリング検証の対象ではありません。

**[D]** Micro は**ベンチマークの計測対象から外します**。
理由は、VFX Graph の GPU パーティクルは Omni カリングの効果測定と無関係で、
含めると数値が濁るためです。ベンチマーク時は Micro を無効にできるフラグを持たせます。

---

## 21. Lighting / Shader / Shadow

### 21.1 光源の構成

**Decision** [D]: 次の 2 系統。Galaxy のカメラ追従キーライトは使いません（8.2）。

| 光源 | 実装 |
|---|---|
| **太陽の直接光** | `Directional Light` 1 基 |
| **土星の反射光（Planetshine）** | **シェーダーで解析的に計算**。Light は使わない |

**太陽を Directional Light にする根拠** [D]:
土星軌道（約 9.5 AU）から見た太陽の視直径は約 0.056 度。ほぼ点光源で、
リング全域（直径 2.7e8 m）に対して十分に平行光と見なせます。
照度は地球の約 1/90（距離の逆二乗）なので、露出設定でそれを表現します。

### 21.2 Planetshine

**Decision** [D]: 土星の方向・見かけの大きさ・位相から、**シェーダーで解析的に**計算する。

依頼で禁止されている「巨大な Point Light 1 つで済ませる」も
「岩ごとに Light を生成する」も採りません。

**渡すパラメータ**（`Shader.SetGlobal*` でカメラ単位に配る。per-instance 不要）[D]:

| プロパティ（新規） | 内容 |
|---|---|
| `_SaturnGlobal_PlanetCenterRelative` | 土星中心のカメラ相対（仮数） |
| `_SaturnGlobal_PlanetCenterExponent` | 同（指数） |
| `_SaturnGlobal_PlanetRadius` | 土星半径 |
| `_SaturnGlobal_PlanetshineColor` | 反射光の色（土星のアルベドと大気色） |
| `_SaturnGlobal_SunDirection` | 太陽方向 |

シェーダー側では、粒子位置から土星への方向と立体角、太陽との位相角から
反射光の強度を求めます。**Light コンポーネントを介さないので、粒子数に依存しません。**

**Reason**: `Shader.SetGlobal*` は既存の `WriteGlobalWarpParameters` と同じ配布経路で、
BRG からも通常 Renderer からも読めます [C]。追加コストがほぼゼロです。

### 21.3 影

依頼が挙げた 6 種類それぞれの扱いです。

| 影 | 方式 | 理由 |
|---|---|---|
| **土星本体の影がリングに落ちる** | **解析的**（円柱影） | 太陽方向と土星半径から、粒子が影錐の中にいるかを数行で判定できる。シャドウマップ不要 |
| **リングが土星に落とす影** | **解析的**（リングのアルファテクスチャを土星のシェーダーでサンプル） | 同上 |
| **土星がリングへ落とす影** | 上の 1 番目と同じ | — |
| **衛星による食** | **実装しない** [D] | 発生頻度が低く、実装コストに対して画面への寄与が小さい。演出上必要なら Ch6 で個別対応 |
| **近距離粒子の動的影** | URP シャドウマップ。**近景のみ** | 21.4 の制約による |
| **遠距離の影** | 解析影のみ | シャドウマップの解像度が到底足りない |

**Decision** [D]: **太陽系全体を 1 枚のシャドウマップで処理しません**（依頼の非交渉条件）。
解析影を主役にし、シャドウマップは近景の氷塊同士に限定します。

### 21.4 ShadowCaster がワープしないことの影響

**重要な既存の制約** [C]: `ShadowCaster` と `Meta` パスは**意図的にワープが無効**です
（`Assets/Omni/Runtime/Sharders/RadialVertexInject.hlsl:12-16` で `OMNI_RADIAL_HOOKS_DISABLED` を定義）。
影の受け手側は `_OmniRadialTrueWS`（実座標）を保持し、
`OmniGetShadowCoordTrue()` で影座標だけを実座標から計算します（`RadialShadowSpace.hlsl:38-51`）。

**含意** [D]: シャドウマップは**実座標空間**で動きます。
リング全体（直径 2.7e8 m）を覆うシャドウマップは現実的でなく、
`PC_High.asset:59` の `m_ShadowDistance: 50` からも、遠景の影は最初から想定外です。

→ **動的影はカメラ至近の氷塊のみ**。これが 21.3 の判断の根拠です。

### 21.5 露出とトーンマッピング

**Decision** [D]: Galaxy の `PostFX/GalaxyVolumeProfile.asset` を**複製して Saturn 用を作る**（共有しない）。

**Reason**: 土星軌道の照度は地球の約 1/90 で、露出設定が Galaxy と根本的に違います。
共有すると Galaxy 側の見た目が変わり、回帰になります。

Ch1（地球上・明るい）から Ch7（土星リング・暗い）まで照度が大きく変わるため、
**露出をショットごとに制御**できるようにします（`SaturnShot` に露出フィールドを持たせる）。

---

## 22. Audio / BGM / SE / 通信台本

### 22.1 全体方針

**Decision** [D]: Galaxy の「**音源が未設定でもデモは破綻せず、無音で進行する**」構造を踏襲する
[C]（`Assets/Scenes/Galaxy/Scripts/GalaxyAudioController.cs:6-10`）。

**Reason**: ライセンスが確定した素材だけを後から差し込めます。
依頼の「ライセンスが不明なら使わない」を、構造として保証できます。

### 22.2 大気圏内と真空中の区別

依頼の非交渉条件「真空中の外部爆音を常時鳴らさない」への対応です。

| 区間 | 鳴らすもの |
|---|---|
| **Ch1（大気圏内）** | ロケットの低周波音、点火、構造振動、空気抵抗、ステージ分離、発射管制音声 |
| **Ch2 以降（真空）** | **機体内部**の振動・機械音、姿勢制御スラスターの**機体伝達音**、テレメトリ音、通信、UI 音、BGM |

**Decision** [D]: 音源に「大気圏内 / 真空」のフラグを持たせ、
**Ch1 終了時点で大気圏内グループを一括フェードアウト**します。
真空移行は「音が消える」こと自体を演出として使います（静寂への転換が印象に残ります）。

### 22.3 通信音声の処理

**Decision** [D]: 素の音声に次のチェーンを掛けます（AudioMixer のグループとして構成）。

```
Narrow Band（帯域制限） → Band Pass → 軽い Down Sampling
  → Codec Compression 感（軽い歪みとプリエコー）
  → Noise（距離に応じて増加）
  → Packet Drop（確率的な短い欠落）
```

**Signal Lock / Unlock** [D]: 通信の確立・喪失を音で表現します。
Ch3 の航行中に一度 Unlock → Lock を入れると、距離が伸びたことが体感できます。

**Uplink / Downlink の区別** [D]: 音色と定位で分けます。
- Uplink（地球 → 探査機）: 左寄り、やや低域
- Downlink（探査機 → 地球）: 右寄り、より強いノイズ

### 22.4 One-way Light Time（片道光時間）

**依頼の非交渉条件「土星と地球のリアルタイム会話をしない」への対応です。**

| 距離 | 片道光時間 |
|---|---|
| 地球近傍（Ch1-2） | 0.0 〜 1.3 秒 |
| 航行中（Ch3） | 数分 〜 数十分 |
| 土星到着後（Ch4-9） | **約 79 分**（9.5 AU） |

**Decision** [D]: 通信は**常に一方向**として演出します。

- 地球からの音声は「**79 分前に送信されたもの**」
- 探査機からの報告は「**79 分後に地球へ届くもの**」
- 字幕に **`OWLT: 79 min`** と **送信タイムスタンプ**を表示し、時間差を明示する
- **問いかけと応答を対にしない**。これがリアルタイム会話に見えないための構造的な担保です

`SaturnMissionTime` から片道光時間を計算する純関数を持ちます（距離 / 光速）。

### 22.5 通信台本

音源が未設定でも字幕だけで成立します。以下は**字幕テキストの原案**です [D]。

| Ch | 種別 | テキスト（英語） |
|---|---|---|
| 1 | Uplink | `T-10... 9... 8... Main engine start.` |
| 1 | Uplink | `Liftoff. We have cleared the tower.` |
| 1 | Uplink | `Max Q. Vehicle is nominal.` |
| 1 | Uplink | `Stage separation confirmed.` |
| 1 | Uplink | `Spacecraft separation. You are on your own now.` |
| 2 | Downlink | `Earth departure burn complete. Coasting.` |
| 2 | Downlink | `Signal strong. OWLT 1.2 seconds.` |
| 3 | Downlink | `Cruise phase. All systems nominal.` |
| 3 | Downlink | `Gravity assist complete. New trajectory confirmed.` |
| 3 | Downlink | `Signal weakening. OWLT now 41 minutes.` |
| 4 | Downlink | `Saturn acquisition. Rings resolved.` |
| 4 | Downlink | `Orbit insertion burn complete. We are in orbit.` |
| 5 | Downlink | `Cloud-top pass. Atmospheric data streaming.` |
| 6 | Downlink | `Titan flyby. Enceladus plume detected.` |
| 7 | Downlink | `Entering ring plane. Particle density rising.` |
| 7 | Downlink | `OWLT 79 minutes. This message reaches Earth after the pass.` |
| 9 | Downlink | `All instruments nominal. Transmitting.` |

**注意** [D]: 実在の探査機名（Cassini 等）や実在の管制官の発話を**引用しません**。
台本はすべてオリジナルの汎用的な文言にします。

### 22.6 BGM の章立て

依頼が指定した 10 章に対応する Cue を定義します [D]。
実クリップは未設定でも動きます（22.1）。

| Cue | 性格 |
|---|---|
| `Launch` | 静かな緊張から解放へ |
| `EarthDeparture` | 広がり。振り返り |
| `Cruise` | 反復的・時間の経過。最小限の音数 |
| `SaturnAcquisition` | 期待の高まり |
| `OrbitalInsertion` | 到達の実感 |
| `CloudTopSkim` | 浮遊感 |
| `MoonPassage` | 神秘 |
| `RingDive` | **本編の山。密度と速度** |
| `CullingDemonstration` | **抑制。数字を読ませるため主張しない** |
| `FinalHeroShot` | 余韻 |

`CullingDemonstration` を意図的に抑えるのは、
**このカットが技術デモの核心で、視聴者に数値を読ませたい**ためです [D]。

### 22.7 SE キュー

既存の `GalaxySoundCue`（None / Whoosh / Impact / Rumble）[C] を拡張します。

| 追加する Cue | 用途 |
|---|---|
| `Ignition` | Ch1 点火 |
| `Separation` | Ch1 分離 |
| `ThrusterBurst` | 姿勢制御 |
| `SignalLock` / `SignalLost` | 通信 |
| `ParticleImpact` | Ch7 の微小衝突 |
| `UiTick` | Ch8 のモード切替 |

---

## 23. 詳細 Beat Sheet

全体 **180 秒** [D]（依頼指定 150〜210 秒の中央）。
カリング検証が主目的のため、Ring Dive + Culling Demonstration に **52 秒（29%）**を配分します。

列の意味: SeqT = SequenceTime（秒）、MissT = MissionSimulationTime。

### Chapter 1: Launch（0–20 s / T+0 〜 T+10 分）

| SeqT | MissT | Camera | Target | 位置関係 | Logical Scale | 主な表示対象 | 物理イベント | カリング検証 | Lighting | BGM | SE | 通信 | 字幕 | 実装依存 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 0–4 | T-10s〜T+0 | 固定・地表 | ロケット | 地表 200 m | 1 | ロケット、地平線 | 点火 | — | 朝の太陽 | Launch | Ignition | Uplink 秒読み | `T-10...` | 自由パス |
| 4–10 | T+0〜T+2m | 追従・上昇 | ロケット | 200 m→80 km | 1 | 大気の層、曲がる地平線 | Max Q | — | 大気散乱 | Launch | Rumble | `Max Q` | Mission Clock 開始 | 自由パス |
| 10–15 | T+2m〜T+5m | 追従 | ロケット | 80→400 km | 1 | 地球の丸み | ステージ分離 | — | 昼夜境界 | Launch | Separation | `Stage separation` | — | 自由パス |
| 15–20 | T+5m〜T+10m | 引き | 探査機 | 400 km | 1 | 探査機、地球 | 探査機分離 | — | 同上 | Launch | Separation | `You are on your own` | — | 自由パス |

### Chapter 2: Earth Departure（20–38 s / T+10 分 〜 T+30 日）

| SeqT | MissT | Camera | Target | 位置関係 | 主な表示対象 | 物理イベント | カリング検証 | Lighting | BGM | 字幕 |
|---|---|---|---|---|---|---|---|---|---|---|
| 20–26 | T+10m〜T+2h | 探査機肩越し | 地球 | 400 km→2e4 km | 地球全景 | **有限時間の離脱噴射** | — | 太陽固定 | EarthDeparture | `Earth departure burn` |
| 26–32 | T+2h〜T+3d | 引き | 地球+月 | 2e4→4e5 km | 地球と月 | **エンジン停止・慣性航行** | — | 同上 | EarthDeparture | `384,400 km apart` |
| 32–38 | T+3d〜T+30d | 引き続き | 地球 | 4e5→1e7 km | 縮む地球 | 慣性航行 | 遠方天体の可視/不可視 | 同上 | EarthDeparture | `OWLT 1.2 seconds` |

**重要** [D]: 依頼の「画角変更だけで距離変化をごまかさない」に従い、
**FOV は固定**し、実際に論理距離を変えます。
「星を高速な線として流し続けない」に従い、恒星は背景（スカイボックス）として静止させます。

### Chapter 3: Interplanetary Cruise（38–60 s / T+30 日 〜 T+6.5 年）

| SeqT | MissT | Camera | 主な表示対象 | 物理イベント | カリング検証 | 字幕 |
|---|---|---|---|---|---|---|
| 38–45 | T+30d〜T+1y | 探査機の傍 | 探査機、遠い太陽 | 軌道修正（短い噴射） | — | `Cruise phase` / 経過日数 |
| 45–52 | T+1y〜T+3y | 引き | 内惑星系 | **重力アシスト** | — | `Gravity assist complete` |
| 52–60 | T+3y〜T+6.5y | 引き | 縮む太陽、増える闇 | 慣性航行 | 遠距離の可視判定 | `OWLT now 41 minutes` |

**重要** [D]: 依頼の「土星到着まで加速し続けない」に従い、
**噴射は有限時間のイベントとしてのみ発生**し、その他は慣性航行です。
経過時間は Mission Clock に**年単位で表示**します。

### Chapter 4: Saturn Acquisition（60–80 s / T+6.5 年 〜 T+6.6 年）

| SeqT | MissT | Camera | 位置関係 | 主な表示対象 | 物理イベント | カリング検証 | 字幕 |
|---|---|---|---|---|---|---|---|
| 60–66 | — | 探査機視点 | 5e7 km | **点にしか見えない土星** | — | — | `Saturn acquisition` |
| 66–72 | — | ゆっくり寄る | 5e7→5e6 km | **リングが識別できる瞬間** | — | Macro 層のみ | `Rings resolved` |
| 72–76 | — | 寄る | 5e6→1e6 km | 衛星の相対運動 | — | 衛星が可視に入る | — |
| 76–80 | — | 減速 | 1e6→3e5 km | 土星とリング | **軌道投入噴射** | Macro→Meso 遷移開始 | `Orbit insertion complete` |

**Ch4 が「点 → リング識別」の連続変化を見せる場面です** [D]。
ここで Omni の対数レンダリングの価値（極端な距離比を 1 カットで繋ぐ）が最初に伝わります。

### Chapter 5: Cloud-top Skim（80–98 s）

| SeqT | Camera | 位置関係 | 主な表示対象 | カリング検証 | Lighting | 字幕 |
|---|---|---|---|---|---|---|
| 80–86 | 降下 | 3e5→1e5 km | 雲頂の帯構造 | — | 斜光で立体感 | `Cloud-top pass` |
| 86–93 | **雲頂すれすれ** | 高度 数千 km | 雲の流れ、地平線の曲率 | — | 同上 | `No solid surface` |
| 93–98 | 上昇・引き | → 2e5 km | リングを下から見上げる | Macro | リングの影が本体に落ちる | — |

**Ch5 は 8.3 のリスクを抱えるカットです** [D]。
最接近距離は Phase 5 の実測で決定し、**per-vertex ワープの破綻が視認されない距離**を上限とします。
固体表面として着陸させません（依頼の非交渉条件）。

### Chapter 6: Moon Passage（98–116 s）

| SeqT | Camera | 主な表示対象 | 物理イベント | カリング検証 | 字幕 |
|---|---|---|---|---|---|
| 98–105 | 移動 | **Titan**（大気を持つ橙色） | 相対通過 | 衛星と土星の同時可視 | `Titan flyby` |
| 105–111 | 移動 | **Enceladus**（明るい氷) | プルーム | — | `Enceladus plume detected` |
| 111–116 | 引き | 2 衛星 + 土星 + リング | — | 複数対象の可視判定 | — |

**衛星の選定理由** [D]: Titan（大気を持ち色が明確に違う）と Enceladus（極端に明るい氷、プルームで動きがある）。
**視覚的な差が最も大きい 2 つ**を選びました。Rhea / Dione / Mimas は灰色の岩氷で互いに似ており、
制作コストに対して画面の情報量が増えません。

### Chapter 7: Ring Dive（116–146 s）— **本編の山**

| SeqT | Camera | 位置関係 | 主な表示対象 | カリング検証 | 字幕 |
|---|---|---|---|---|---|
| 116–122 | リング面へ接近 | 1e5 km | **リング全景（Macro）** | Macro のみ。粒子ゼロ | `Entering ring plane` |
| 122–128 | 遷移帯 | 1e4→1e3 km | **Macro → Meso のクロスフェード** | **セル単位の可視が動的に変化** | `Particle density rising` |
| 128–136 | **リング面内を飛行** | リング内部 | **個別の氷塊（Meso）** | **粒子単位の判定がフル稼働** | — |
| 136–142 | 至近 | 数 m | **凹凸が分かる氷塊 + Micro** | 近距離高密度 | — |
| 142–146 | リング面に沿って離脱 | → 1e3 km | 粒子が流れる | 可視粒子数が急変 | `OWLT 79 minutes` |

**Ch7 の設計意図** [D]:
- **Macro → Meso → Micro の連続移行**が、依頼の「遠景の連続リング → 中景の大量粒子 → 近景の氷塊 → 極近景の粉塵」に対応します
- カメラと粒子の**相対運動**（差動回転、17.3）で、止まっていても絵が動きます
- **カリング結果が最も動的に変化する場面**で、次章の比較の説得力を作ります

### Chapter 8: Culling Demonstration（146–168 s）— **技術デモの核心**

**カメラは Ch7 の代表的な位置に固定**し、モードだけを切り替えます [D]。

| SeqT | モード | 画面 | 計測表示 |
|---|---|---|---|
| 146–150 | **Culling Off** | 全粒子を描画 | 総数 / 可視数 / フレーム時間 / Draw Call |
| 150–155 | **Backend Standard** | 錐台カリングのみ | 同上（差分がハイライト） |
| 155–161 | **Omni Culling** | フル判定 | 同上 + **削減率** |
| 161–165 | **Omni Culling Debug** | 除外理由を色分け表示 | 理由別カウント |
| 165–168 | **On/Off 並置** | 画面分割で可視結果が同一であることを示す | 差分ピクセル数 |

**この章の設計上の要点** [D]:
- **Camera Path / SequenceTime / MissionSimulationTime / Seed / 粒子数 / LOD / Light / Shader / Resolution を完全に同一に保ちます**（19.4）
- 最後の 3 秒で「**カリングしても見た目が変わらない**」ことを画面で示します。
  これが依頼の 3 つ目の目的（正しさの検証）を視聴者に伝える唯一のカットです
- BGM を抑制し、数値を読ませます（22.6）

### Chapter 9: Final Hero Shot（168–180 s）

**1 画面（または連続パン）に次を同時に収めます** [D]:

| 要素 | 距離帯 |
|---|---|
| 近距離の大きな氷塊 | 数 m |
| 中距離の大量リング粒子 | 数 km 〜 数千 km |
| 極めて遠距離の粒子 | 1e5 km |
| 土星本体 | 1e5 km |
| 2 つの衛星 | 1e6 km |
| 探査機 | 近傍 |
| 太陽方向 | 1.4e12 m |

**Decision** [D]: このカットで**カメラを最後の 4 秒間停止**させ、
MissionSimulationTime だけを進めます。
差動回転する粒子・公転する衛星・自転する土星がすべて動き続けることで、
依頼の「カメラを止めても相対運動が確認できる」要求を画面で証明します。

字幕: `Explore scale with Omni` / サブ: `Logarithmic rendering for Unity`

**距離比の桁数**: 数 m 〜 1.4e12 m = **約 12 桁**を 1 画面に収めます。
これが Omni の価値を最も端的に示す絵です。

---

## 24. Saturn.unity 構成

### 24.1 推奨ヒエラルキー [D]

**大量のオブジェクトを直接シリアライズしません**（非交渉条件）。
シーンに保存するのは**構造だけ**で、粒子は実行時に生成します。

```
Saturn.unity（すべて SaturnSceneBuilder が生成。手編集しない前提）
├─ Sun Light                [Transform, Light(Directional), UniversalAdditionalLightData]
├─ Universe                 [Transform, Omni.Logical.Transform]        ← 論理原点
│   ├─ Earth                [Transform, Omni.Logical.Transform, MeshFilter, MeshRenderer]
│   │   └─ Launch Site      [Transform]                          ← Ch1 用の基準点
│   ├─ Moon                 [Transform, Omni.Logical.Transform, MeshFilter, MeshRenderer]
│   ├─ Saturn               [Transform, Omni.Logical.Transform, MeshFilter, MeshRenderer]
│   │   ├─ Ring Macro       [Transform, MeshFilter, MeshRenderer] ← 既存 GalaxyRing.asset
│   │   └─ Ring System      [Transform, SaturnRingRenderer]       ← BRG。子オブジェクトを持たない
│   ├─ Titan                [Transform, Omni.Logical.Transform, MeshFilter, MeshRenderer]
│   ├─ Enceladus            [Transform, Omni.Logical.Transform, MeshFilter, MeshRenderer]
│   └─ Spacecraft           [Transform, Omni.Logical.Transform, MeshFilter, MeshRenderer]
├─ Global Volume            [Transform, Volume]                   ← Saturn 専用プロファイル
├─ Main Camera              [Transform, Camera, UniversalAdditionalCameraData,
│                            AudioListener, RadialCamera, Omni.Logical.Transform]
├─ Caption Canvas           [RectTransform, Canvas(ScreenSpaceOverlay), CanvasScaler,
│   │                        SaturnCaptionController]
│   ├─ Letterbox            [RectTransform, CanvasGroup]
│   ├─ TitleGroup           [RectTransform, CanvasGroup] → TitleText
│   ├─ LowerThirdGroup      [RectTransform, CanvasGroup] → CaptionMain, CaptionSub
│   ├─ MissionClock         [RectTransform, TextMeshProUGUI]      ← 新規（Ch1 で開始）
│   ├─ CommsLog             [RectTransform, CanvasGroup]          ← 新規（通信＋OWLT）
│   ├─ BenchmarkHud         [RectTransform, CanvasGroup]          ← 新規（Ch8 の数値表示）
│   └─ Credit               [RectTransform, TextMeshProUGUI]
├─ Saturn Audio             [Transform, AudioSource×3, SaturnAudioController]
└─ Saturn Director          [Transform, SaturnBodyRegistry, SaturnDirector]
```

**Galaxy との構造上の差** [D]:

| 項目 | Galaxy | Saturn |
|---|---|---|
| 島（比較セット） | 7 島を `SetActive` で切替 | **島を使わない**（8.1）。単一の連続した世界 |
| 天体の配置 | 比較用に人為的な間隔 | **実距離** |
| 天体の運動 | 自転のみ | **自転 + 公転**（解析的） |
| 大量オブジェクト | なし | `SaturnRingRenderer`（BRG、子を持たない） |
| キーライト | カメラ追従 | 太陽固定 + Planetshine |

### 24.2 SubScene を使わない [D]

**Decision**: SubScene（Entities の仕組み）は使いません。

**Reason**: Entities を導入しないため SubScene の仕組み自体が存在しません。
リング粒子は実行時生成なので、シーン分割の必要もありません。

### 24.3 カメラ設定 [D]

Galaxy の実績値を出発点にします [C]（`GalaxySceneBuilder.cs:339-374`）。

```
Camera        nearClipPlane = 0.3, farClipPlane = 1000, fieldOfView = 49, 透視投影
RadialCamera  mode = SmoothLinearLog, octaveStep = 1, linearRadius = 10,
              nearClip = "0.03", farClip = "1e30", autoRadialScale = true
              → View Scale M = 0.3 / 0.03 = 10
Omni.Logical.Transform（カメラ自身の論理位置。SaturnDirector が唯一の書き手）
```

**[O] OPEN**: Ch7 でリング粒子（1e-2 m）を至近で見るには、
`nearClip` を Galaxy より小さくする必要がある可能性があります。
`ScaleSweepFlyThrough` が実証した「nearClip を掃引して View Scale を動かす」手法 [C] を、
**ショットごとの `nearClip` 指定**として `SaturnShot` に持たせます。具体値は Phase 5 で決定します。

### 24.4 マテリアルとシェーダーの経路 [D]

すべての天体・粒子は **Radial 対応マテリアル**である必要があります。
10,000 m を超えると非対応マテリアルは `forceRenderingOff` で消えるためです [C]
（`Omni.Logical.RenderProxyRegistry.cs:224-234`）。土星系は全てこの領域です。

生成は Galaxy と同じ経路を使います [C]:
`GalaxyMaterialBuilder` と同様に、URP Lit を作って `RadialMaterialConverter.ConvertMaterial` に通します。

---

## 25. Editor 生成ツール

### 25.1 メニュー構成 [D]

既存の命名規則 `Tools/Omni/<デモ名>/...` に従います [C]
（`Tools/Omni/Galaxy/Build Galaxy Scene` 等。唯一の例外は `Window/Omni/Omni Manager`）。

| メニューパス | 対応クラス（新規） | 内容 |
|---|---|---|
| `Tools/Omni/Saturn/Build Saturn Demo` | `SaturnSceneBuilder` | シーンを丸ごと生成 |
| `Tools/Omni/Saturn/Rebuild Ring Data` | `SaturnRingDataBuilder` | セル定義・粒子 Seed・LOD しきい値の再生成 |
| `Tools/Omni/Saturn/Rebuild Shows` | `SaturnShowAssetBuilder` | ショット列（Short / Standard / Long）の生成 |
| `Tools/Omni/Saturn/Rebuild Meshes` | `SaturnMeshBuilder` | 氷塊 Variant・高分割球の生成 |
| `Tools/Omni/Saturn/Rebuild Materials` | `SaturnMaterialBuilder` | Radial 対応マテリアルの生成 |
| `Tools/Omni/Saturn/Validate Saturn Demo` | `SaturnValidator` | 生成物の整合性検査 |

**依頼の想定メニュー名との対応** [D]: 依頼では `Omni/Samples/Build Saturn Demo` が例示されていましたが、
**既存規則に合わせて `Tools/Omni/Saturn/...` にします**。`Omni/Samples/` という階層は存在しません [C]。

### 25.2 生成処理の条件 [D]

依頼が挙げた条件それぞれへの対応です。

| 条件 | 実装方針 |
|---|---|
| 再実行しても重複しない | `EditorSceneManager.NewScene(EmptyScene, Single)` から作り直す（Galaxy と同じ [C] `GalaxySceneBuilder.cs:94`） |
| 途中失敗後に再実行できる | 生成は「アセット生成 → シーン構築 → 保存」の順。前段が失敗したら例外で止め、シーンを保存しない |
| Seed を保存する | `SaturnRingConfig`（新規 ScriptableObject）に保存 |
| Scene / Sequence / Material / Mesh / Audio 設定を再生成できる | 各 Rebuild メニューが独立して動く |
| 手作業依存を減らす | シーンは 100% コード生成。手編集しない前提を doc コメントに明記 |
| 巨大 Scene を作らない | 粒子は実行時生成。シーンには構造のみ |
| Runtime で外部サイトへ接続しない | ネットワークアクセスを一切実装しない |
| Asset ライセンス情報を保持する | `SaturnAssetManifest`（新規、33 章） |
| 前回の太陽系デモを破壊しない | Galaxy のファイルを一切変更しない。生成物は `Assets/Scenes/Saturn/` 配下に閉じる |
| 共通 Asset と Saturn 固有 Asset を区別する | 24.4・33 章の表で明示 |

**Galaxy との違い** [D]: `CameraCombinationVerificationSceneBuilder` は既存シーンがあれば
`NewScene` で潰さず開いて保存し直します [C]（`:40-46`、手動追加物を失わないため）。
一方 Galaxy は毎回作り直します [C]（`:94`、手編集しない前提）。
**Saturn は Galaxy 方式（毎回作り直す）**を採ります。手編集を許すと再現性が落ちるためです。

### 25.3 検証ツール [D]

| クラス（新規） | 役割 | 出典パターン |
|---|---|---|
| `SaturnStillCapture` | Play に入らず任意時刻の PNG を同期撮影 | `GalaxyStillCapture` [C] |
| `SaturnDiagnostics` | 「なぜ映らないか」の診断 | `GalaxyDiagnostics` [C] |
| `SaturnCullingProbe` | カリング On/Off の可視結果比較（19.5） | `GalaxyScaleProbe` [C] |

`SaturnStillCapture` は `GalaxyStillCapture` の重要な作法を引き継ぎます [C]:
- `Camera.Render()` を**使わない**。SRP では `beginCameraRendering` が発火せず Radial が効かないため、
  `UniversalRenderPipeline.SingleCameraRequest` + `RenderPipeline.SubmitRenderRequest` を使う（`:320-343`）
- `RenderThroughPipeline` を **2 回**呼ぶ。カリング用 Bounds がカメラ位置基準で書き換わるため、
  1 回目は前フレーム位置基準になる（`:95-96`）
- `LogicalPoseScope` で全 `Omni.Logical.Transform` の raw limb を退避・復元し、**保存済みシーンを汚さない**（`:145-237`）

### 25.4 Editor 自動化コマンドへの登録 [D]

`Assets/_Project/Editor/OmniOpenEditorAutomation.cs` にコマンドを追加し、
`Tools/Invoke-OmniOpenEditorCommand.ps1` の許可リストにも追加します [C]。

| コマンド（新規） | 対応 |
|---|---|
| `build-saturn-scene` | `SaturnSceneBuilder` |
| `rebuild-saturn-ring` | `SaturnRingDataBuilder` |
| `run-saturn-tests` | `Omni.Saturn.Tests` の EditMode テスト |
| `saturn-diagnose` | `SaturnDiagnostics` |
| `verify-saturn[:<preset>[:<times>]]` | `SaturnStillCapture` |
| `build-performance:Saturn` | `OmniPerformancePlayerBuilder`（**既存の許可値に Saturn を追加**） |

---

## 26. 新規・変更・再利用ファイル一覧

**推測のファイル名を実在するかのように書かないこと**という依頼に従い、
**新規**は「これから作るもの」、**変更**・**再利用**は実在パスを明記します。

### 26.1 新規ファイル

すべて `Assets/Scenes/Saturn/` 配下（まだ存在しません）。

**Scripts/Core/（純粋計算層・Unity 非依存）**

| ファイル | 種別 | 責務 |
|---|---|---|
| `SaturnMissionTime.cs` | static class | SequenceTime ⇄ MissionSimulationTime、片道光時間 |
| `SaturnOrbitElements.cs` | readonly struct | 軌道要素 |
| `SaturnOrbitMath.cs` | static class | 軌道要素 + 時刻 → 位置（解析的） |
| `SaturnRingParticle.cs` | readonly struct | 粒子 1 個（32 バイト、17.1） |
| `SaturnRingCell.cs` | readonly struct | セル境界と AABB の解析的計算 |
| `SaturnRingGenerator.cs` | static class | Seed + セル → 粒子群（決定論的） |
| `SaturnDeterministicRandom.cs` | readonly struct | Burst 互換の決定論的乱数 |
| `SaturnCameraPath.cs` | static class | キーフレーム + t → 姿勢（アンカー相対 double） |
| `SaturnLodSelector.cs` | static class | 画面上サイズ → 表現の選択 |
| `SaturnSystemCatalog.cs` | static class | 土星系のデータ（衛星の軌道要素、リング帯の境界） |
| `SaturnBodyId.cs` | enum | 安定 ID（13.5） |

**Scripts/（ランタイム）**

| ファイル | 種別 | 責務 |
|---|---|---|
| `SaturnDirector.cs` | MonoBehaviour | 進行の中枢。`Evaluate(double)` は時刻の純関数 |
| `SaturnShot.cs` | struct | 1 カット定義 |
| `SaturnShotKind.cs` | enum | ショット種別 |
| `SaturnKeyframe.cs` | struct | 自由パスのキーフレーム |
| `SaturnShowDefinition.cs` | ScriptableObject | ショット列 |
| `SaturnRingConfig.cs` | ScriptableObject | Seed・セル分割・LOD しきい値・負荷プリセット |
| `SaturnBodyRegistry.cs` | MonoBehaviour | `SaturnBodyId` → 実体の索引 |
| `SaturnCaptionController.cs` | MonoBehaviour | 字幕 + Mission Clock + 通信ログ |
| `SaturnAudioController.cs` | MonoBehaviour | BGM / SE / 通信音声 |
| `SaturnBenchmarkHud.cs` | MonoBehaviour | Ch8 の数値表示 |
| `Omni.Saturn.Runtime.asmdef` | asmdef | 9.2 の構成 |

**Scripts/Adapters/**

| ファイル | 種別 | 責務 |
|---|---|---|
| `SaturnRingRenderer.cs` | MonoBehaviour | **BRG の生成・OnPerformCulling・per-instance データ生成** |
| `SaturnRingCullJob.cs` | struct (IJobParallelFor) | セル / 粒子の可視判定（Burst） |
| `SaturnRingInstanceJob.cs` | struct (IJobParallelFor) | per-instance データ書き出し（Burst） |
| `SaturnRingDebugView.cs` | MonoBehaviour | 少数粒子を通常 Renderer で描く検証用（15.3） |
| `SaturnCullingMode.cs` | enum | 比較モード（19.4） |

**Editor/**

| ファイル | 責務 |
|---|---|
| `SaturnSceneBuilder.cs` | シーン生成 |
| `SaturnRingDataBuilder.cs` | リングデータ生成 |
| `SaturnShowAssetBuilder.cs` | ショー生成 |
| `SaturnMeshBuilder.cs` | 氷塊 Variant・高分割球 |
| `SaturnMaterialBuilder.cs` | Radial 対応マテリアル |
| `SaturnStillCapture.cs` | 同期 PNG 撮影 |
| `SaturnDiagnostics.cs` | 診断 |
| `SaturnCullingProbe.cs` | On/Off 可視一致検証 |
| `SaturnValidator.cs` | 整合性検査 |
| `SaturnAssetManifest.cs` | ライセンス情報の保持（33 章） |
| `Omni.Saturn.Editor.asmdef` | asmdef |

**Tests/**

| ファイル | 対象 |
|---|---|
| `SaturnMissionTimeTests.cs` | 時刻写像（14.4） |
| `SaturnOrbitMathTests.cs` | 軌道計算 |
| `SaturnRingGeneratorTests.cs` | 決定論的生成 |
| `SaturnRingCellTests.cs` | セル AABB |
| `SaturnCameraPathTests.cs` | パス補間 |
| `SaturnShowDefinitionTests.cs` | ショット解決 |
| `SaturnCullMathEquivalenceTests.cs` | **Logical 版と double 版の同値性**（19.2） |
| `Omni.Saturn.Tests.asmdef` | asmdef |

### 26.2 変更するファイル（実在）

| ファイル | 変更内容 | リスク |
|---|---|---|
| `Assets/Omni/Runtime/Sharders/RadialInject.hlsl` | **DOTS instancing 経路の `#if` ブロックを追加**。既存経路は変更しない（16.3） | **中**。シェーダーは全シーンに影響。Phase 2 で 5 シーンの回帰確認必須 |
| `Assets/Omni/Runtime/Diagnostics/OmniPerformanceMarkers.cs` | ProfilerMarker 5 本とカウンタを追加（19.7） | 低 |
| `Assets/Omni/Runtime/Diagnostics/OmniPerformanceBenchmarkRunner.cs` | **カウンタ系（`ProfilerMarkerDataUnit.Count`）の対応を追加**。Saturn 用マーカーの Recorder 追加 | 低 |
| `Assets/Omni/Editor/Manager/Performance/OmniPerformancePlayerBuilder.cs` | シーン対応表に Saturn を追加（`:15-16, 93-106`） | 低 |
| `Assets/_Project/Editor/OmniOpenEditorAutomation.cs` | Saturn 用コマンドの追加（25.4） | 低 |
| `Tools/Invoke-OmniOpenEditorCommand.ps1` | 許可コマンドの追加（`build-performance` に Saturn を追加） | 低 |
| `Assets/Omni/Runtime/Omni.Logical.Transform.cs` | **`[ExecuteAlways]` の復旧のみ**（Phase 0、5.6・29.1） | 低（ただし挙動が変わるので要確認） |
| `Assets/Omni/Runtime/Core/RadialDistanceBounds.cs` | 19.2 の検証結果次第。**Burst 互換なら変更なし** | 条件付き |
| `Assets/Omni/Editor/Manager/Tests/OmniPerformanceBenchmarkRunnerTests.cs` ほか | 上記変更に対応するテスト更新 | 低 |

### 26.3 再利用するファイル（変更しない）

| ファイル | 用途 |
|---|---|
| `Assets/Scenes/Galaxy/Meshes/GalaxyRing.asset` | Macro 層のリング円盤 |
| `Assets/Scenes/Galaxy/Materials/GalaxyRing.mat` | 同マテリアル |
| `Assets/Scenes/Galaxy/Textures/8k_saturn_ring_alpha.png` | リングのアルファテクスチャ |
| `Assets/Scenes/Demo/8k_saturn.jpg` | 土星のアルベド |
| `Assets/Scenes/Demo/8k_earth_daymap.jpg` / `8k_earth_nightmap.jpg` | 地球 |
| `Assets/Scenes/Galaxy/Textures/8k_moon.jpg` | 月 |
| `Assets/Scenes/Galaxy/Textures/8k_stars_milky_way.jpg` | 星空 |
| `Assets/Omni/Runtime/**` | Omni 基盤（26.2 の例外を除き変更しない） |
| `Assets/Scenes/Galaxy/**` | **一切変更しない**（32 章） |
| `Assets/SharedAssets/TextMeshPro/Resources/FontsAndMaterials/LiberationSansSDF.asset` | フォント |

**[D]** `GalaxyBodyCatalog` は**参照のみ**（土星の直径・リング半径・地球/月のデータを読む）。
`Omni.Saturn.Runtime.asmdef` から `Omni.Galaxy.Runtime` を参照します。

**[O] OPEN**: Saturn が Galaxy に依存する形を許容するか。
代替は「共通カタログを新規に作り、両者が参照する」ですが、それは Galaxy の変更を伴います。
**Phase 0 でユーザーに確認するか、Saturn → Galaxy の一方向参照で進めてください**（36 章の質問 2）。

---

## 27. 各型・System・Component・Asset の責務

主要なものだけを挙げます（全型は 26.1 の表）。

### 27.1 ランタイムの責務分担

| 型 | 責務 | やらないこと |
|---|---|---|
| `SaturnDirector` | 時刻の解決、カメラ姿勢の決定、字幕・音の駆動 | 粒子の位置計算（BRG 側の仕事） |
| `SaturnBodyRegistry` | `SaturnBodyId` → `Omni.Logical.Transform` の索引 | 姿勢の決定 |
| `SaturnRingRenderer` | BRG の生存管理、カリング Job の起動、per-instance 生成 | 軌道の数学（Core の仕事） |
| `SaturnOrbitMath` | 軌道要素 + 時刻 → 位置 | Unity への書き込み |
| `SaturnMissionTime` | 時刻写像、片道光時間 | 状態の保持 |
| `SaturnCaptionController` | 文字列の表示とフェード | 表示内容の決定（Director の仕事） |

### 27.2 「書き手はひとり」の遵守 [D]

`Omni.Logical.Transform` は単一書き手を不変条件とします [C]（`Omni.Logical.Transform.cs:822-842`）。

| 対象 | 唯一の書き手 |
|---|---|
| Main Camera の `Omni.Logical.Transform` | `SaturnDirector` |
| 天体・衛星・探査機の `Omni.Logical.Transform` | `SaturnDirector`（`SaturnBodyRegistry` 経由で解決した参照へ書く） |
| リング粒子 | **`Omni.Logical.Transform` を持たない**（BRG の per-instance データのみ） |

**Cinemachine は使いません** [C]（5.1）。

---

## 28. 縦方向の最小完成経路

**これが Phase 3 の完了条件そのものです。**

```
① SaturnDirector が SequenceTime を評価           → 純関数であることをテストで確認
② SaturnMissionTime が MissionSimulationTime へ写像 → 単調性・連続性をテストで確認
③ カメラの Logical Pose が決まる                   → Omni.Logical.Transform へ書かれる
④ リングセル 1 領域が定義される                    → セル AABB が解析的に求まる
⑤ Seed から粒子が決定論的に生成される              → 2 回生成して bit 一致をテスト
⑥ BRG が粒子を描画する                            → 画面に氷塊が見える
⑦ Omni カリングが粒子を落とす                      → 可視数 < 総数 になる
⑧ Logical→Render 変換が正しい                     → 対数圧縮された位置に描かれる
⑨ URP の Forward / Depth / Shadow で破綻しない      → マゼンタ化・消失がない
⑩ Culling On/Off で可視結果が一致する               → スクリーンショット差分が許容内
⑪ 計測値が取れる                                   → 総数・可視数・カリング時間が JSON に出る
⑫ 上記すべてが EditMode テストで検証される          → run-saturn-tests が緑
```

### 28.1 各ステップの完了条件 [D]

| # | 完了条件（検証可能な形） |
|---|---|
| ① | `SaturnDirector.Evaluate(t)` を同じ t で 2 回呼び、全出力が一致する |
| ② | 1000 点サンプリングで単調増加、区分境界で相対誤差 1e-12 以内の連続性 |
| ③ | `Evaluate(t)` 後にカメラの `LocalPosition` が期待値と raw limb 単位で一致 |
| ④ | セル AABB の 8 頂点が、粒子群の実際の座標範囲を包含する |
| ⑤ | 同一 Seed の 2 回生成で全粒子が bit 一致 |
| ⑥ | `SaturnStillCapture` の PNG に氷塊が写る（目視 + 非背景ピクセル数のしきい値） |
| ⑦ | `Omni.Saturn.Particles.Visible < .Total` かつ視界外の粒子が落ちている |
| ⑧ | 既知の距離に置いた粒子のスクリーン座標が、解析解と一致 |
| ⑨ | マゼンタ（Fallback Error）が 0 ピクセル。Depth / Shadow パスで例外が出ない |
| ⑩ | 差分ピクセル数がしきい値以内、かつ差分が輪郭に集中している |
| ⑪ | `-omni-benchmark -omni-benchmark-scene Saturn` の JSON に Saturn 系カウンタが含まれる |
| ⑫ | `run-saturn-tests` が passed のみで完了 |

### 28.2 この経路が通るまでやらないこと [D]

- ロケット・全衛星・探査機の作り込み
- BGM / SE / 通信音声
- Ch1〜Ch9 の全シーケンス
- Macro / Micro 層
- Streaming（セルの動的生成・破棄）
- 負荷プリセット

**これらは Phase 4 以降です。**

---

## 29. 実装フェーズ

### Phase 0: 基準確認と前提整備

**目的**: 回帰の基準を確定し、既存の不具合を潰す。

**前提**: なし（最初に行う）

**変更対象**:
- `Assets/Omni/Runtime/Omni.Logical.Transform.cs`（`[ExecuteAlways]` の復旧のみ）

**実装内容**:
1. **未コミット一式をコミットする** [C]（5.6）。
   `Assets/Omni/Runtime/Diagnostics/`、`Assets/Omni/Editor/Manager/Performance/`、対応テスト 4 本、
   および ProfilerMarker 計装の変更 7 ファイル。
   `Galaxy.unity` の差分は**撮影の副作用**（島 6 個の `m_IsActive`、回転 raw limb 3 件）なので、
   意図した状態に戻してからコミットする
2. **`[ExecuteAlways]` を復旧する** [C]。`Omni.Logical.Transform.cs:15` が
   `/// </summary>    [ExecuteAlways]` となっており属性として効いていない。
   混入元は `c5a880f`。行を分割して属性を復活させる
3. **Galaxy デモの基準を取る**:
   - `run-galaxy-tests` と `run-editmode-tests` を実行し、全て緑であることを記録
   - `verify-galaxy:standard` で全ショットの中央時刻の PNG を撮り、**基準画像として保存**
   - `galaxy-scale-probe` を実行し、結果を記録
   - `build-performance:Galaxy` → `-omni-benchmark` で JSON を取り、**基準数値として保存**
4. **Saturn 用のフォルダとアセンブリを作る**（空でよい）

**テスト**: 既存テスト全件（Manager 452 + Galaxy 20）が緑。

**完了条件**:
- `git status` がクリーン
- 基準画像・基準 JSON・テスト結果が保存されている
- `[ExecuteAlways]` 復旧後も既存テストが緑

**回帰リスク**: `[ExecuteAlways]` の復旧で Edit Mode の挙動が変わる。
Scene View でオブジェクトをドラッグして論理値が更新されることを目視確認する。

**失敗時の戻し方**: `[ExecuteAlways]` の変更のみ revert。

**次フェーズへの依存**: 基準がないと Phase 2 以降の回帰判定ができない。**必須**。

---

### Phase 1: シーケンサー拡張

**目的**: `SaturnDirector` と時刻機構を、時刻の純関数として成立させる。

**前提**: Phase 0 完了。

**新規ファイル**: `SaturnMissionTime.cs` / `SaturnShot.cs` / `SaturnShotKind.cs` / `SaturnKeyframe.cs` /
`SaturnShowDefinition.cs` / `SaturnDirector.cs` / `SaturnCameraPath.cs` / `SaturnBodyId.cs` /
`SaturnBodyRegistry.cs` / `Omni.Saturn.Runtime.asmdef` / 対応テスト 4 本

**再利用**: `GalaxyMath`（イージング・角度補間・フェード）、`Omni.Logical.Scalar.TryLerpLog2`

**実装内容**:
1. `SaturnMissionTime` の写像（14 章）
2. `SaturnShot` / `SaturnShowDefinition`（距離は `Omni.Logical.ScalarField`、13.2）
3. `SaturnCameraPath`（アンカー相対 double の Catmull-Rom、13.3-13.4）
4. `SaturnDirector.Evaluate(double)` を純関数として実装
5. **この時点ではカメラだけを動かす**。天体は静止でよい

**テスト**（EditMode）:
- 時刻写像の単調性・連続性・端点・純関数性（14.4）
- パス補間の端点一致・連続性
- `TryResolveShot` の境界（ショット境界ちょうど、範囲外）
- `Evaluate(t)` を 2 回呼んで同一結果

**完了条件**: 空のシーンで `SaturnDirector` がカメラを 180 秒間動かし、
任意時刻へシークして同じ絵になることを確認できる。

**回帰リスク**: なし（新規ファイルのみ）。

**失敗時の戻し方**: `Assets/Scenes/Saturn/` を削除。

**次フェーズへの依存**: Phase 3 の①②③がこれに依存。

---

### Phase 2: 共通コア抽出とシェーダー対応

**目的**: Burst 互換の計算層を用意し、BRG がシェーダーを使える状態にする。

**前提**: Phase 1 完了。

**このフェーズの最初にやること** [O]:
1. **`RadialDistanceBounds.TryGetSquaredRange` が Burst 互換かを検証する**（19.2）。
   これで以降の実装方針が分岐する
2. **`RadialGlobalPerMaterial` CBUFFER と DOTS instanced property が共存できるかを、最小シェーダー 1 本で検証する**（16.3）
3. **`OmniShaderPatcher` が `DOTS_INSTANCING_ON` の multi_compile を扱えるかを確認する**（16.3 の OPEN）

**変更対象**: `Assets/Omni/Runtime/Sharders/RadialInject.hlsl`（`#if` ブロックの追加のみ）

**新規ファイル**: `SaturnOrbitMath.cs` / `SaturnOrbitElements.cs` / `SaturnRingParticle.cs` /
`SaturnRingCell.cs` / `SaturnRingGenerator.cs` / `SaturnDeterministicRandom.cs` /
`SaturnSystemCatalog.cs` / `SaturnLodSelector.cs` /（必要なら）`OmniRadialCullMath.cs`

**実装内容**:
1. 上記 3 つの検証
2. 軌道計算・粒子生成・セル定義（Burst 互換で書く。この時点では Job にしなくてよい）
3. カリング数学の共有または double 版の作成（検証結果に従う）
4. `RadialInject.hlsl` への instancing 経路追加

**テスト**（EditMode）:
- 軌道計算: 既知の半径で周期が理論値と一致（17.3 の表）
- 粒子生成: 同一 Seed で bit 一致
- セル AABB: 粒子群を包含する
- **カリング数学の同値性**（double 版を作った場合。境界ケース網羅）

**完了条件**:
- 3 つの検証結果が記録され、方針が確定している
- **既存 5 シーン（Terminal / Cockpit / Garden / Oasis / Galaxy）でマゼンタ化が起きない**
- 既存テスト全件が緑

**回帰リスク**: **高**。シェーダー変更は全シーンに影響する。
プロジェクトの慣習として「シェーダーを触る回は必ず Terminal / Cockpit / Garden / Oasis の 4 シーンで
マゼンタ化の回帰確認をする」ことになっており、これに Galaxy を加えて 5 シーンで確認する。

**失敗時の戻し方**: `RadialInject.hlsl` の追加ブロックを削除（`#if` で囲ってあるので削除は容易）。

**次フェーズへの依存**: Phase 3 の④⑤⑥⑦⑧がこれに依存。

---

### Phase 3: リング 1 セルの縦方向実装

**目的**: **28 章の縦方向経路を完全に成立させる。**

**前提**: Phase 2 完了。

**新規ファイル**: `SaturnRingRenderer.cs` / `SaturnRingCullJob.cs` / `SaturnRingInstanceJob.cs` /
`SaturnCullingMode.cs` / `SaturnRingDebugView.cs` / `SaturnRingConfig.cs` /
`SaturnSceneBuilder.cs`（最小版）/ `SaturnStillCapture.cs` / `SaturnCullingProbe.cs` / `Omni.Saturn.Editor.asmdef`

**このフェーズの最初にやること** [O]:
**`BatchCullingContext.cullingPlanes` が Omni の上書き後 `cullingMatrix` 由来かを確認する**（16.5）。

**実装内容**:
1. 上記の確認
2. BRG の生成・Dispose・バッチ登録
3. `OnPerformCulling` の 2 段階カリング（19.3）
4. per-instance データ生成（16.2）
5. 比較モードのフラグ（19.4）
6. 最小シーンの生成（リング 1 セル + カメラ + ライトのみ）
7. 計測カウンタの接続（19.7）

**テスト**（EditMode）:
- 27 章までの全テスト
- カリング判定の境界（錐台の縁、near ちょうど、far ちょうど）
- MonoBehaviour 版（`SaturnRingDebugView`）と BRG 版が同じ粒子位置・同じ可視判定を返す

**完了条件**: **28.1 の①〜⑫すべて。**

**回帰リスク**: 低（Saturn 側に閉じる）。ただし BRG が既存の SRP Batcher と干渉しないことを確認する。

**失敗時の戻し方**:
- BRG が動かない場合 → **`Graphics.RenderMeshInstanced` へのフォールバック**（34 章のリスク R-1）
- シェーダー統合が失敗した場合 → Phase 2 の判断へ戻る

**次フェーズへの依存**: **Phase 4 以降のすべて。ここが通らなければ先へ進まない。**

---

### Phase 4: リング全体の階層化

**目的**: Macro / Meso / Micro とセル階層を実装し、負荷プリセットを実測で決める。

**前提**: **Phase 3 の完了条件を全て満たしていること。**

**新規ファイル**: `SaturnRingDataBuilder.cs` / `SaturnMeshBuilder.cs` / `SaturnMaterialBuilder.cs`

**実装内容**:
1. セル階層の全体構築（18 章）
2. Macro 層（既存リングメッシュの流用）と遷移のクロスフェード（20.3）
3. Micro 層（VFX Graph、ベンチマーク対象外）
4. Streaming（セルの生成・破棄・再利用）
5. **Resident / Streaming の両ベンチマークを実測**
6. **負荷プリセット（Small / Medium / Large / Extreme）を実測から決定**

**負荷プリセットの決め方** [D]（依頼の「根拠なく固定個数を約束しない」への対応）:
```
目標フレーム時間から逆算する:
  1. 粒子数を段階的に増やしながら P95 フレーム時間を計測
  2. P95 ≤ 16.67 ms（既存の合格基準 [C]）を満たす最大粒子数を Large とする
  3. Small = Large / 8、Medium = Large / 2、Extreme = Large × 4
  4. 計測環境（GPU 名・ドライバ・解像度）を JSON に必ず記録する
```

**テスト**: 遷移帯で popping が起きないこと（目視 + フレーム間の可視数変化率のしきい値）。

**完了条件**: 4 プリセットの粒子数が実測に基づいて決まり、計測環境とともに記録されている。

**回帰リスク**: 低。

---

### Phase 5: 土星・衛星・探査機・Lighting

**目的**: 天体と照明を揃える。

**前提**: Phase 4 完了。

**実装内容**:
1. 土星本体（高分割球）、Titan、Enceladus、探査機、ロケット
2. 太陽 Directional Light、Planetshine のシェーダー実装（21.2）
3. 解析影（土星の影・リングの影、21.3）
4. **Ch5 の最接近距離を実測で決める**（8.3 の OPEN）
5. 露出のショットごと制御（21.5）

**テスト**: Ch5 の最接近時刻のスチルでシルエットに折れが出ないこと。

**完了条件**: 8.3 の OPEN が解消し、具体的な最接近距離が決まっている。

**回帰リスク**: 低。

---

### Phase 6: シーケンス構築

**目的**: Ch1〜Ch9 を組む。

**前提**: Phase 5 完了。

**新規ファイル**: `SaturnShowAssetBuilder.cs`

**実装内容**: 23 章の Beat Sheet に従ってショットを生成。Short / Standard / Long の 3 プリセット。

**テスト**:
- 全ショットの `SaturnBodyId` が解決できる
- ショットの尺の合計が想定と一致
- **任意の連続する 2 時刻でオブジェクトの出現/消失が起きない**（8.1 の検証）

**完了条件**: 180 秒を通しで再生でき、任意時刻へシークして同じ絵になる。

---

### Phase 7: Audio と字幕

**目的**: 音と文字を入れる。

**前提**: Phase 6 完了。

**新規ファイル**: `SaturnAudioController.cs` / `SaturnCaptionController.cs`

**実装内容**: 22 章。Mission Clock、通信ログ、OWLT 表示、AudioMixer の構成。

**重要** [D]: **音源が未設定でも全て動くこと**を完了条件に含めます。
ライセンスが確定した素材だけを後から差し込みます。

**完了条件**: 音源ゼロの状態で 180 秒が破綻なく再生でき、字幕が全て正しく出る。

---

### Phase 8: Benchmark と検証

**目的**: 計測と正しさの検証を仕上げる。

**前提**: Phase 7 完了。

**変更対象**: `OmniPerformanceBenchmarkRunner.cs` / `OmniPerformancePlayerBuilder.cs` /
`OmniOpenEditorAutomation.cs` / `Tools/Invoke-OmniOpenEditorCommand.ps1`

**実装内容**:
1. Saturn を PlayerBuilder のシーン表へ追加
2. カウンタ系マーカーの対応（19.7 の ASSUMPTION）
3. `SaturnBenchmarkHud`（Ch8 の画面表示）
4. Resident / Streaming の分離レポート
5. On/Off 可視一致検証の自動化（19.5）

**完了条件**: `build-performance:Saturn` → `-omni-benchmark -omni-benchmark-scene Saturn` で
Saturn 系カウンタを含む JSON が出る。可視一致検証が自動で判定を返す。

---

### Phase 9: 回帰・Recorder・ドキュメント

**目的**: 全体を確定させる。

**前提**: Phase 8 完了。

**実装内容**:
1. **全テスト実行**（Manager / Galaxy / Saturn）
2. **Galaxy デモの回帰確認**（32 章）
3. Recorder での録画手順を文書化（**自動化はしない**、6 章の #12）
4. `Assets/Scenes/Saturn/README.md`（新規）に使い方を書く
5. `SaturnAssetManifest` にライセンス情報を確定させる

**完了条件**: 35 章の全項目。

---

## 30. テスト

### 30.1 テストの作法（既存に合わせる）[C]

| 項目 | 既存の作法 |
|---|---|
| モード | **すべて EditMode**。PlayMode テストは 0 件、`[UnityTest]` も 0 件 |
| フレームワーク | NUnit。`[Test]` 452 件 / `[TestFixture]` 55 件（`Omni.Manager.Tests`） |
| クラス名 | **被テスト型と同名**（例: `public class GalaxyMath`）。呼び出しは完全修飾 |
| 属性の書き方 | `[Test,Category("Unit")]public void MethodName(){` のように**同一行**（`GalaxyMathTests.cs:14`） |
| ケース分け | **1 メソッド内をブロック `{}` で区切り、各ブロック先頭に日本語コメント** |
| 後始末 | `[SetUp]`/`[TearDown]` より `try/finally` を好む（`GalaxyMathTests.cs:154,182-184`） |
| asmdef | `includePlatforms: ["Editor"]`、`defineConstraints: ["UNITY_INCLUDE_TESTS"]`、`precompiledReferences: ["nunit.framework.dll"]`、`autoReferenced: false` |

**依頼の指示との差** [D]: 依頼では「テストメソッドの順序はテスト対象の public メンバー順に合わせる」
「`#if` でバージョン差分を分岐しない」とありますが、これは `AI_SYNTAX_RULES.md` の規約です。
本リポジトリの既存テストもこれに沿っているため、そのまま従います。

### 30.2 前回太陽系デモの回帰テスト

**32 章で詳述します。** 概要のみ:

| 検証 | 手段 |
|---|---|
| 既存 Scene が開く | `Galaxy.unity` / `ScaleProbe.unity` を開いて例外が出ない |
| 既存 Sequence が再生できる | `SaturnDirector` とは無関係に `GalaxyDirector` が 75 秒動く |
| Camera Path が変化していない | **Phase 0 の基準画像との差分**（`verify-galaxy:standard`） |
| Logical 位置が変化していない | `Galaxy.unity` の `m_PositionX` 等が raw limb 単位で不変（git diff） |
| Shader 表示が変化していない | 5 シーンでマゼンタ化ゼロ |
| Scene View と Game View が破綻していない | `galaxy-diagnose` / `galaxy-scale-probe` |
| Recorder 出力が維持される | 手動運用のため変更なし（自動化しない） |
| 旧 Sequence Asset を読み込める | `GalaxyShow_{Short,Standard,Long}.asset` を**変更しない**ため自明 |
| Migration 不要であること | `GalaxyShot` の構造を変更しないため（13.2） |

### 30.3 Omni.Logical.Transform のテスト

依頼が挙げた項目への対応です。

| 項目 | 対応 |
|---|---|
| 高精度値の保存と再読み込み | **既存テストで担保済み** [C]。`GalaxyMathTests.cs:152-185` が `LogicalPoseScope` の raw limb 復元を最下位 1 bit まで検証 |
| 極端な距離での補間 | `SaturnCameraPathTests` で 1e-2 m 〜 1e12 m のアンカー相対補間を検証 |
| Segment 境界 | パスのセグメント境界で位置が連続（左右極限が一致） |
| Clip Blend | **実装しない** [D]（13.1 の不足 #4）。ショットは隙間なく連続する前提を維持 |
| Relative Anchor | `SaturnCameraPathTests` でアンカー相対の往復が誤差内 |
| Seek | `Evaluate(t)` を任意順で呼んで同じ結果 |
| Reverse | 時刻を降順に評価して、昇順と同じ値が得られる |
| Loop | `SaturnShowDefinition` の範囲外時刻が最終ショットへ丸められる |
| Editor Preview | `SaturnStillCapture` が保存済みシーンの raw limb を変えない |
| Recorder | 同じ時刻列で 2 回撮って PNG が bit 一致 |
| MonoBehaviour Target | `SaturnBodyRegistry` が全 `SaturnBodyId` を解決できる |
| **Entity Target** | **該当なし** [D]。Entities を導入しないため |
| 親子 Transform | 既存 `Omni.Logical.TransformCompositionTests` で担保 [C] |
| float への損失変換がない | `SaturnShot` の距離が `Omni.Logical.ScalarField` であることを型で保証 |

### 30.4 共通コアのテスト

| 検証 | 内容 |
|---|---|
| MonoBehaviour 版と BRG 版が同じ Logical Pose を返す | 同じ Seed・同じ時刻で、`SaturnRingDebugView` と `SaturnRingRenderer` の粒子位置が一致（許容誤差 float の 1 ULP） |
| 同じ Seed で同じ粒子を生成 | 2 回生成して **bit 一致** |
| 軌道計算が一致 | 既知の半径での周期が理論値と 1e-9 以内で一致 |
| カリング判定が一致 | **`SaturnCullMathEquivalenceTests`**（19.2）。Logical 版と double 版が同じ判定を返す。境界ケース網羅 |
| 任意時刻の直接評価が一意 | 同じ t で 2 回評価して全出力一致 |

### 30.5 カリングのテスト

| 検証 | 内容 |
|---|---|
| Frustum 境界 | 錐台の縁ちょうどに置いた粒子が fail-open（可視）側に倒れる |
| Near / Far 境界 | 論理 near / far ちょうどの粒子の扱いが既存 `RadialCullingSystem` と一致 |
| 画面サイズ境界 | しきい値ちょうどで表現が切り替わり、往復してもヒステリシスで振動しない |
| 対数レンダリング時の境界 | 線形域と対数域の境界（`linearRadius`）をまたぐ粒子が正しく判定される |
| 親セル除外 | セルが不可視なら、その中の粒子は判定されない（`Particles.Tested` が減る） |
| 動く粒子 | 時刻を進めて可視粒子集合が変化する |
| 動く Camera | カメラを動かして可視粒子集合が変化する |
| **On/Off で可視結果が一致** | 19.5 のスクリーンショット差分 |
| Scene View と Game View | 両方で描画され、カリングが破綻しない |
| 複数 Camera | 2 台のカメラで交互に描画しても状態が壊れない [C]（`forceRenderingOff` の非対称扱いと同じ注意） |

**[D]** 「ScaleLevel 切り替え」は該当概念がないため（5.3）、
代わりに **`nearClip` を変えて View Scale M を切り替えたときにカリングが追随すること**を検証します。

### 30.6 描画のテスト

| 検証 | 内容 |
|---|---|
| Forward | 氷塊が正しく陰影付きで描かれる |
| Depth | 深度が正しく書かれ、前後関係が保たれる |
| ShadowCaster | 近景で影が落ちる（遠景は解析影、21.4） |
| DOTS 大量描画 | プリセット Large で目標フレーム時間を満たす |
| 太陽光 / 土星反射光 | Planetshine が土星の位相に応じて変化する |
| 土星の影 / リングの影 | 解析影が正しい位置に出る |
| Render Bounds | BRG のバッチ Bounds が可視判定と矛盾しない |
| Popping | 遷移帯でフレーム間の可視数変化率がしきい値以内 |
| Recorder | 同じ時刻で 2 回撮って一致 |

### 30.7 負荷プリセット

Phase 4 の実測で決めます（29 章 Phase 4）。**設計時点で固定個数を約束しません。**

---

## 31. Benchmark

### 31.1 既存基盤の EXTEND [D]

**新規のベンチマーク基盤は作りません**（二重実装の禁止）。

| 既存 | 変更内容 |
|---|---|
| `OmniPerformanceMarkers.cs` | ProfilerMarker 5 本 + カウンタを追加（19.7） |
| `OmniPerformanceBenchmarkRunner.cs` | **カウンタ系（`ProfilerMarkerDataUnit.Count`）の対応**、Saturn 用 Recorder 追加 |
| `OmniPerformancePlayerBuilder.cs` | シーン対応表に Saturn を追加（`:15-16, 93-106`） |
| `OmniProfilerCaptureExporter.cs` | 変更不要（マーカー名は動的に集計されるため） |
| `ProfilerCaptureStatistics.cs` | 変更不要 |

### 31.2 Resident と Streaming の分離 [D]

**依頼の非交渉条件「Resident と Streaming の計測を混同しない」への対応です。**

| ベンチマーク | 条件 | 測るもの |
|---|---|---|
| **Resident** | 全セルの粒子を**事前に生成済み**。生成・破棄を行わない | 純粋なカリング判定の効果 |
| **Streaming** | セルの生成・破棄・再利用が動作する | 実運用性能 |

**別のレポートとして出力します。**同じ表に混ぜません。
JSON のトップレベルに `benchmarkKind: "resident" | "streaming"` を持たせます [D]。

**「可視領域だけを最初から生成する」ことをしない担保** [D]:
Resident では**リング全周のセルを生成**します。
カメラの視界内は全体のごく一部なので、カリングの効果が正しく現れます。
生成した総粒子数を JSON に記録し、**可視数との比を必ず出力**します。

### 31.3 計測項目 [D]

依頼が挙げた項目それぞれの取得方法です。

| 項目 | 取得方法 |
|---|---|
| 総 Logical Object 数 | `SaturnBodyRegistry.Count`（天体のみ。数個） |
| **総 Entity 数** | **該当なし**（Entities 非導入） |
| 総粒子数 | `Omni.Saturn.Particles.Total` |
| Broad Phase 候補数 | `Omni.Saturn.Cells.Tested` |
| 個別判定数 | `Omni.Saturn.Particles.Tested` |
| 可視数 | `Omni.Saturn.Particles.Visible` |
| 描画提出数 | `Omni.Saturn.DrawCommands` |
| 理由別除外数 | `Omni.Saturn.Rejected.{Frustum,Near,Far,ScreenSize}` |
| Logical→Render 変換数 | `Omni.Saturn.Ring.InstanceWrite` の呼び出し回数（= 可視数） |
| Main Thread 時間 | 既存 `cpuMainThreadFrameTimeMs` [C] |
| Job Worker 時間 | カリング Job の `ProfilerMarker` |
| Render Thread 時間 | 既存 `cpuRenderThreadFrameTimeMs` [C] |
| GPU 時間 | 既存 `gpuFrameTimeMs` [C] |
| Draw Call / Batch 数 | `UnityStats`（Editor）または BRG のドローコマンド数 |
| Triangle 数 | 可視粒子数 × Mesh の三角形数（計算で出す） |
| メモリ / Native Memory | `Profiler.GetTotalAllocatedMemoryLong` 等 |
| GC Allocation | `ProfilerRecorder` の `GC.Alloc` |
| **Structural Change 数** | **該当なし**（Entities 非導入） |
| カリング時間 | `Omni.Saturn.Ring.CellCull` + `.ParticleCull` |
| Render Pose 生成時間 | `Omni.Saturn.Ring.InstanceWrite` |

### 31.4 統計と出力 [D]

**既存の非対称を解消します** [C]:
現状 Player 側 Runner は **P95 / Max のみ**、Editor 側 Exporter が **Mean / Median / P95 / P99**。

**Decision** [D]: Runner 側にも Mean / Median / P99 を追加します。
`ProfilerCaptureStatistics.SummarizeValues`（Unity 非依存の純粋ロジック [C]）を
**Runtime からも呼べる場所へ移すか、同等の実装を Runner に持たせる**かは Phase 8 で判断します。

- **[D] 推奨**: `ProfilerCaptureStatistics` は `Omni.Manager`（Editor 専用 asmdef）にあるため [C]、
  **統計ロジックを `Radial.Runtime` の Diagnostics へ移し、Editor 側から参照する**形にします。
  これで二重実装を避けられます
- **[O] OPEN**: 移動が既存テスト（`ProfilerCaptureStatisticsTests`）に与える影響を Phase 8 で確認

**出力**: 既存どおり JSON（Runner）+ JSON / frames CSV / markers CSV（Exporter）。
Saturn 用に **`saturn` セクション**を JSON へ追加し、31.3 のカウンタを収めます。

### 31.5 ウォームアップと計測条件 [C][D]

既存の条件をそのまま使います [C]:
- ウォームアップ **120 フレーム**、採取 **600 フレーム**（既定値）
- 期待環境: Quality `"PC High"`、1920×1080、vSync = 0
- 合格基準: **P95 ≤ 16.67 ms / Max ≤ 33.3 ms**（CPU・GPU 両方）

**追加する条件** [D]: 計測環境（GPU 名・ドライバ・OS）を JSON に記録します。
負荷プリセットの数値は環境依存なので、**環境情報なしの数値は意味を持ちません**。

### 31.6 可視結果の一致検証

19.5 のスクリーンショット差分を、`SaturnCullingProbe` で半自動化します。

**判定** [D]:
- 差分ピクセル数がしきい値以内 → **合格**
- しきい値超過だが差分が輪郭に集中（近傍に非差分ピクセルが多い）→ **要確認**として報告
- 面で差分が出ている → **不合格**（カリングが可視物を落としている）

---

## 32. 前回太陽系デモの回帰計画

**非交渉条件「前回太陽系デモを壊して Saturn だけ成立させる」を防ぐための計画です。**

### 32.1 基準動作（Phase 0 で取得・保存）

| 基準 | 取得方法 | 保存先 |
|---|---|---|
| テスト結果 | `run-galaxy-tests` / `run-editmode-tests` | テキストで記録 |
| 全ショットの絵 | `verify-galaxy:standard`（全ショット中央時刻の PNG） | **基準画像として退避**（`Temp/` は消えるので別の場所へ） |
| スケールプローブ | `galaxy-scale-probe` | `Temp/GalaxyVerification/probe.txt` を退避 |
| 性能 | `build-performance:Galaxy` → `-omni-benchmark` | JSON を退避 |
| Logical 値 | `git diff Assets/Scenes/Galaxy/Galaxy.unity` が空であること | — |

### 32.2 再利用する機能と影響範囲

| 再利用するもの | Galaxy への影響 |
|---|---|
| `GalaxyRing.asset` / `GalaxyRing.mat` / `8k_saturn_ring_alpha.png` | **参照するだけ。変更しない** |
| `GalaxyBodyCatalog`（土星・地球・月のデータ） | **読むだけ**。26.3 の OPEN を参照 |
| `GalaxyMath`（イージング等） | **読むだけ** |
| `GalaxyStillCapture` のパターン | コードをコピーせず、**同じ作法で新規に書く** |

### 32.3 変更による影響範囲

| 変更 | Galaxy への影響 | 確認方法 |
|---|---|---|
| `RadialInject.hlsl` への instancing 追加 | **あり得る**（全シェーダーに影響） | 5 シーンでマゼンタ化ゼロ + 基準画像との差分 |
| `Omni.Logical.Transform.cs` の `[ExecuteAlways]` 復旧 | **あり得る**（Edit Mode の挙動） | 既存テスト全件 + Scene View での目視 |
| `OmniPerformanceMarkers.cs` へのマーカー追加 | ほぼなし | 既存テスト |
| `OmniPerformanceBenchmarkRunner.cs` のカウンタ対応 | ほぼなし | `OmniPerformanceBenchmarkRunnerTests` |
| `ProfilerCaptureStatistics` の移動（31.4） | **あり得る**（asmdef をまたぐ） | `ProfilerCaptureStatisticsTests` |
| `RadialDistanceBounds.cs` の抽出（19.2、条件付き） | **あり得る** | `RadialDistanceBoundsTests` + カリング関連テスト |

### 32.4 既存 Asset の移動・改名の可否 [D]

**Decision**: **Galaxy 配下のファイルを一切移動・改名しません。**

- **Reason**: `.meta` の GUID が変わると `Galaxy.unity` と 3 つの Show アセットの参照が壊れます。
  また `GalaxyBodyCatalog` はテクスチャを**文字列パスで参照**しています [C]（`:77-89`）。
  移動すると実行時に解決できなくなります
- **共通化したくなった場合**: ファイルを移さず、**新しい共通層を作って Galaxy 側が段階的に寄る**形にします。
  ただし**今回の Saturn 実装ではその移行を行いません**（Phase 9 完了後の別作業）

### 32.5 Serialization 互換性 [D]

| 対象 | 互換性 |
|---|---|
| `GalaxyShot` | **構造を変更しない** → 互換 |
| `GalaxyShowDefinition` | 同上 |
| `Galaxy.unity` の `Omni.Logical.Transform` | 変更しない → 互換 |
| `RadialCamera.nearClip` 等 | 変更しない → 互換 |

**旧 Sequence Asset の Migration は不要です** [D]。`GalaxyShot` を変更しないためです。

**注意** [C]: `m_ExactPositionX` → `m_PositionX` の改名（`c5a880f`）に `[FormerlySerializedAs]` が付いていません。
リポジトリ内は全て再保存済みで実害はありませんが、
**外部や古いブランチの資産を持ち込むと無言でゼロ化**します。Saturn 実装中に古いブランチをマージしないでください。

### 32.6 共通コード化による挙動差の検証方法 [D]

19.2 でカリング数学を抽出した場合の検証です。

```
1. 抽出前に、既存 RadialCullingSystem の判定結果をダンプする仕組みを一時的に入れる
   （代表的なシーン・カメラ位置で、全 Entry の可視/不可視を記録）
2. 抽出後、同じ条件でダンプし、bit 単位で一致することを確認する
3. 一致したらダンプの仕組みを外す
```

**これを Phase 2 の完了条件に含めます。**

### 32.7 回帰確認の実行タイミング [D]

| タイミング | 実行するもの |
|---|---|
| Phase 2 完了時（シェーダー変更後） | **5 シーンのマゼンタ確認 + 全テスト + 基準画像差分** |
| Phase 8 完了時（既存ファイル変更後） | 全テスト + 基準画像差分 + 基準 JSON との性能比較 |
| Phase 9 | 上記すべて + `galaxy-scale-probe` |

---

## 33. Asset と License

### 33.1 既存の帰属表示 [C]

現在の帰属表示は**画面右下のクレジット 1 行のみ**です。

```csharp
// Assets/Scenes/Galaxy/Editor/GalaxySceneBuilder.cs:510
credit.text = "Planetary textures: Solar System Scope (CC BY 4.0)";
```

**リポジトリに `LICENSE` ファイルはありません** [C]。`Docs/` にもライセンス記載はありません。

### 33.2 Saturn での方針 [D]

**Decision**: 同じ方式（画面右下のクレジット）を踏襲し、加えて **`SaturnAssetManifest`（新規）に出典表を持つ**。

**Reason**: クレジット 1 行では複数の出典を書ききれません。
コード側に構造化した出典表を持てば、テストで「全アセットに出典が記載されている」ことを検証できます。

### 33.3 アセットの出典と扱い

| アセット | 出典 | ライセンス | 扱い |
|---|---|---|---|
| `8k_saturn.jpg` | Solar System Scope | CC BY 4.0（商用可・帰属要） | **既存を再利用** [C] |
| `8k_saturn_ring_alpha.png` | 同上（推定）| 同上 | **既存を再利用** [C] |
| `8k_earth_daymap.jpg` / `8k_earth_nightmap.jpg` | 同上 | 同上 | 既存を再利用 |
| `8k_moon.jpg` | 同上 | 同上 | 既存を再利用 |
| `8k_stars_milky_way.jpg` | 同上 | 同上 | 既存を再利用 |
| **Titan のテクスチャ** | **未取得** | — | **新規取得が必要**（33.4） |
| **Enceladus のテクスチャ** | **未取得** | — | 同上 |
| **氷塊メッシュ** | — | — | **手続き生成**（ライセンス問題なし） |
| **探査機 / ロケットのモデル** | — | — | **手続き生成または簡易自作**（ライセンス問題なし） |
| **BGM / SE / 通信音声** | **未取得** | — | **未設定でも動く**（22.1） |

**[A] ASSUMPTION**: `8k_saturn_ring_alpha.png` の出典が Solar System Scope であることは、
既存クレジットの文言と他テクスチャとの一貫性からの推定です。
**Phase 9 で実際の出典を確認し、`SaturnAssetManifest` に確定値を記載してください。**

### 33.4 新規素材の取得方針 [D]

**非交渉条件「無許可素材を導入しない」への対応です。**

```
1. 商用利用可能かつ帰属表示で足りるライセンス（CC BY / CC0 / Public Domain）のみを使う
2. ライセンスが確認できない素材は使わない
3. 取得できなかった場合は、単色 + 手続き生成のノイズ法線で代替する
   （Titan は橙色の霞、Enceladus は高アルベドの白）
4. 取得したものは SaturnAssetManifest に URL・ライセンス・取得日を記録する
```

**代替が成立することを設計の前提にします** [D]。
Titan / Enceladus は Ch6 の 18 秒間しか映らず、
**テクスチャが無くても色と明るさの差だけで 2 天体を識別できます**。
素材が手に入らないことを理由に Phase 5 が止まらないようにしてください。

**Runtime での外部接続は行いません** [D]（依頼の生成処理の条件）。
素材取得は開発時の手作業か Editor スクリプトで行い、実行時にネットワークへ触れません。

### 33.5 実在機の模倣を避ける [D]

探査機・ロケットのモデルは**実在の機体を模倣しません**。
通信台本も実在のミッションの記録を引用しません（22.5）。
汎用的な形状・文言にします。

---

## 34. リスクと回避策

| ID | リスク | 影響 | 兆候 | 回避策 / 代替 | 判断時期 |
|---|---|---|---|---|---|
| **R-1** | **BRG と Radial シェーダーの統合が失敗する** | **致命的**（Phase 3 が通らない） | Phase 2 の最小シェーダー検証で instanced property が読めない | **`Graphics.RenderMeshInstanced` へフォールバック**。カリングは自前のまま、描画だけ差し替える。per-instance は MPB + 配列で渡す。スケールは落ちるが Phase 3 は通る | **Phase 2 の最初** |
| **R-2** | `RadialDistanceBounds` が Burst 非互換 | 中 | Phase 2 の検証で BigInteger 経路に入る | double 版を作り、同値性テストで縛る（19.2） | Phase 2 の最初 |
| **R-3** | `BatchCullingContext.cullingPlanes` が Omni の cullingMatrix を反映しない | 中 | Phase 3 の確認で不一致 | 第 1 層も自前で構築する（16.5。どちらでも設計は成立） | Phase 3 の最初 |
| **R-4** | **Ch5 で土星の球が破綻する** | 中（1 カットの見栄え） | 雲頂接近時にシルエットが折れる | 高分割メッシュ + 最接近距離の制限（8.3）。それでも駄目なら構図で回避 | Phase 5 |
| **R-5** | シェーダー変更で既存 5 シーンが壊れる | **高**（回帰） | マゼンタ化 | `#if` で囲った追加のみに留める。5 シーンで必ず確認 | Phase 2 完了時 |
| **R-6** | 粒子数が目標に届かない | 低（プリセットで調整） | Phase 4 の実測 | プリセットの数値を下げる。**数値を約束していないので設計は破綻しない** | Phase 4 |
| **R-7** | Titan / Enceladus の素材が入手できない | 低 | Phase 5 | 単色 + 手続き法線で代替（33.4） | Phase 5 |
| **R-8** | 音源が入手できない | 低 | Phase 7 | **無音で動く構造**（22.1）。字幕だけで成立する | Phase 7 |
| **R-9** | `[ExecuteAlways]` 復旧で既存の挙動が変わる | 中 | Phase 0 のテストで失敗 | 変更を revert し、別途調査する。**Saturn 実装とは切り離す** | Phase 0 |
| **R-10** | `ProfilerCaptureStatistics` の移動で既存テストが壊れる | 低 | Phase 8 | 移動せず、Runner 側に同等実装を持つ（二重実装になるが影響は小さい）。**移動を先に試す** | Phase 8 |
| **R-11** | 100 万粒子でメモリが不足する | 中 | Phase 4 | 32 MB（粒子）+ 64 MB（GPU）で計 96 MB。**Streaming で常駐セルを絞る** | Phase 4 |
| **R-12** | Galaxy への依存（26.3 の OPEN）が問題になる | 低 | Phase 1 | 必要な定数を `SaturnSystemCatalog` へ複製する（値の重複だが依存が消える） | Phase 1 |

### 34.1 R-1 が最大のリスク [D]

**BRG × Radial シェーダーの統合が、この設計で唯一「やってみないと分からない」部分です。**

そのため:
- **Phase 2 の最初に、最小シェーダー 1 本で検証します**（29 章 Phase 2）
- 失敗した場合のフォールバック（`Graphics.RenderMeshInstanced`）を**設計に織り込んであります**
- フォールバックしても、**カリング層・共通コア・シーケンサーはそのまま使えます**。
  差し替わるのは描画の提出方法だけです

**フォールバック時に失われるもの** [D]: スケール（数百万粒子 → 数万〜数十万粒子）。
本デモの主目的（カリング効果の数値化）は**フォールバックでも達成できます**。

---

## 35. 完了条件

### 35.1 Phase 3（縦方向経路）の完了条件

**28.1 の①〜⑫すべて。** これが最優先のマイルストーンです。

### 35.2 全体の完了条件

| # | 条件 | 検証方法 |
|---|---|---|
| 1 | `Saturn.unity` が `Tools/Omni/Saturn/Build Saturn Demo` で再生成できる | メニュー実行 → 例外なし |
| 2 | 180 秒を通しで再生でき、任意時刻へシークして同じ絵になる | `verify-saturn` で複数時刻を撮影 |
| 3 | Ch8 で 4 モードの比較ができ、数値が画面に出る | 目視 |
| 4 | Culling On/Off で可視結果が一致する | `SaturnCullingProbe` が合格を返す |
| 5 | `-omni-benchmark-scene Saturn` で JSON が出る | CLI 実行 |
| 6 | Resident / Streaming が別レポートで出る | JSON の `benchmarkKind` |
| 7 | 負荷プリセット 4 種が実測に基づいて決まっている | `SaturnRingConfig` + 計測環境の記録 |
| 8 | **Galaxy デモが Phase 0 の基準と一致する** | 32 章の全項目 |
| 9 | 全テストが緑（Manager / Galaxy / Saturn） | `run-editmode-tests` / `run-galaxy-tests` / `run-saturn-tests` |
| 10 | 音源ゼロでも破綻しない | 音源未設定で通し再生 |
| 11 | ライセンス情報が `SaturnAssetManifest` に記録されている | テストで全アセットの出典を検証 |
| 12 | `Assets/Scenes/Saturn/README.md` に使い方がある | 目視 |
| 13 | 仮実装・空メソッド・TODO が残っていない | grep で `TODO` / `NotImplementedException` がゼロ |

### 35.3 完了と見なさないもの [D]

依頼の非交渉条件に従い、次は**完了と見なしません**。

- 空メソッドや `throw new NotImplementedException()` が残っている
- 「検討する」で終わり、方式を決めていない箇所がある
- Phase 3 の縦方向経路が通っていないのに Phase 4 以降に着手している
- Galaxy デモの回帰確認をしていない
- 計測環境を記録せずに粒子数だけを報告している

---

## 36. Sol への引き継ぎ事項

### 36.1 最初に読むファイル [D]

実装を始める前に、次を**この順で**読んでください。

| 順 | ファイル | 何を確認するか |
|---|---|---|
| 1 | `Assets/Scenes/Galaxy/Scripts/GalaxyDirector.cs`（295 行） | **時刻の純関数という契約**。`:8-23` の doc が設計の核心 |
| 2 | `Assets/Scenes/Galaxy/Scripts/GalaxyShot.cs`（172 行） | `Omni.Logical.ScalarField` での高精度保存、キャプション同居の理由 |
| 3 | `Assets/Scenes/Galaxy/Scripts/GalaxyShowDefinition.cs`（129 行） | `TryResolveShot` の契約 |
| 4 | `Assets/Omni/Runtime/Render/RadialCullingSystem.cs`（524 行） | **2 層カリングと、静的 Entry 限定であること**（`:11-42`, `:147`） |
| 5 | `Assets/Omni/Runtime/Render/Omni.Rendering.Radial.DrawTransform.cs`（292 行） | **float に落ちる唯一の地点**（`:247-256`） |
| 6 | `Assets/Omni/Runtime/Sharders/RadialInject.hlsl`（209 行） | `_RadialGlobal_*` の CBUFFER 構造 |
| 7 | `Assets/Scenes/Galaxy/Editor/GalaxySceneBuilder.cs`（624 行） | シーン生成の作法。`:342-343` の Cinemachine 併用不可 |
| 8 | `Assets/Omni/Runtime/Diagnostics/OmniPerformanceBenchmarkRunner.cs`（714 行） | 計測の既存契約 |

### 36.2 実装前に必ず検証すること [O]

**設計書に書いてあっても、次の 3 つは未確認です。実装前に確かめてください。**

| # | 検証事項 | いつ | 外した場合の影響 |
|---|---|---|---|
| 1 | `RadialDistanceBounds.TryGetSquaredRange` の通常経路が BigInteger を通らないか | **Phase 2 の最初** | カリング数学の共有可否が変わる（19.2） |
| 2 | `RadialGlobalPerMaterial` CBUFFER と DOTS instanced property が共存できるか | **Phase 2 の最初** | R-1。失敗ならフォールバック |
| 3 | `BatchCullingContext.cullingPlanes` が Omni の上書き後 cullingMatrix 由来か | **Phase 3 の最初** | 第 1 層を自前で作るかが変わる（16.5） |

**これらを「たぶんこうだろう」で進めないでください。**

### 36.3 この設計書を疑うべき箇所 [D]

Sol は設計書を絶対仕様として機械的に実装するのではなく、現在のコードと照合してください。
特に次は**設計時点の情報が古くなっている可能性**があります。

- **未コミット状態**（5.6）— Phase 0 の時点で既にコミット済みかもしれません
- **行番号**— ファイルが変更されていれば当然ずれます。シンボル名で探してください
- **パッケージバージョン**— `packages-lock.json` を再確認してください
- **`[ExecuteAlways]` のバグ**（29 章 Phase 0）— 既に修正済みかもしれません

### 36.4 判断を委ねる箇所 [D]

次は設計で決め切らず、実装時の判断に委ねます。**ただし決めたら記録してください。**

- セルの分割数の具体値（18.3 の OPEN）
- 表現切り替えのしきい値（20.2 の OPEN）
- スクリーンショット差分の許容しきい値（19.5 の OPEN）
- Ch5 の最接近距離（8.3 の OPEN）
- ショットごとの `nearClip`（24.3 の OPEN）

### 36.5 ユーザーへの質問（最大 3 件）

リポジトリと過去の記録を調べても決定できず、設計全体を分岐させる事項です。

---

**質問 1: `Omni.Saturn.Runtime` から `Omni.Galaxy.Runtime` を参照してよいか**

Saturn は土星の直径・リング内外縁半径・地球/月のデータを `GalaxyBodyCatalog` から読むのが自然です [C]
（`GalaxyBodyCatalog.cs:102,115,120,143`）。しかしこれは「デモ A がデモ B に依存する」構造になります。

- **案 A（推奨）**: Saturn → Galaxy の一方向参照を許す。値の唯一性が保たれる
- **案 B**: 必要な定数を `SaturnSystemCatalog` へ複製する。依存は消えるが値が二重化する
- **案 C**: 共通カタログを新設し、Galaxy を移行する。最も綺麗だが **Galaxy の変更を伴う**（回帰リスク）

**推奨は A です。**理由は、値の重複が「キャプションの倍率表記と実データの食い違い」を生むリスクを避けられ、
かつ Galaxy を変更しないためです。

---

**質問 2: Ch1 のロケット打ち上げを実装範囲に含めるか**

Ch1 は 20 秒で、ロケット・発射台・大気の表現が必要です。
一方 Ch1 は**カリング検証にはまったく寄与しません**（対象が数個）。

- **案 A（推奨）**: Phase 6 で簡易に作る。低ポリのロケットと単純な上昇軌道で足りる
- **案 B**: Ch1 を省略し、Ch2（地球周回軌道上）から始める。180 秒 → 160 秒
- **案 C**: フル実装する（大気散乱・段分離の VFX 等）

**推奨は A です。**掴みとして Ch1 の価値は高いですが、作り込むほどの技術的必然性はありません。

---

**質問 3: Ch8（カリング比較）の見せ方を「映像的」と「計測的」のどちらに寄せるか**

Ch8 は本デモの核心ですが、映像作品としてはグラフや数値が並ぶ 22 秒は退屈になり得ます。

- **案 A（推奨）**: 計測的に寄せる。数値と色分けを大きく出す。**技術デモとしての説得力を優先**
- **案 B**: 映像的に寄せる。数値は控えめにし、粒子の消え方の対比で見せる
- **案 C**: 2 バージョン作り、用途で使い分ける（Standard は映像的、Long は計測的）

**推奨は A です。**依頼の 3 つの目的のうち 2 つ（数値で測る・正しさを検証する）が
このカットに集中しているためです。

---

## 37. Sol 用実行指示

### 37.1 作業の順序

```
1. この設計書を読む
2. 36.1 の 8 ファイルを読む
3. git status を確認し、未コミットの状態を把握する
4. Phase 0 を実行する（基準取得が最重要）
5. Phase 1 → Phase 2 → Phase 3 を順に実行する
6. Phase 3 の完了条件（28.1 の①〜⑫）を全て満たすまで、Phase 4 以降に着手しない
7. Phase 3 完了後、ユーザーに報告し、Phase 4 以降の進め方を確認する
```

### 37.2 各 Phase での共通手順

```
a. 変更前に git status がクリーンであることを確認
b. 実装
c. コンパイル確認（refresh コマンド）
d. EditMode テスト実行
e. git diff レビュー
f. 問題があれば修正
g. 次フェーズへの影響を確認
h. コミット（1 Phase = 複数コミットでよいが、Phase 境界では必ずコミット）
```

### 37.3 実行コマンド

すべて `Tools/Invoke-OmniOpenEditorCommand.ps1` 経由です（**起動中の Editor へファイル IPC**）[C]。

```powershell
# コンパイル
./Tools/Invoke-OmniOpenEditorCommand.ps1 -Command refresh

# テスト
./Tools/Invoke-OmniOpenEditorCommand.ps1 -Command run-editmode-tests
./Tools/Invoke-OmniOpenEditorCommand.ps1 -Command run-galaxy-tests
./Tools/Invoke-OmniOpenEditorCommand.ps1 -Command run-saturn-tests    # Phase 1 で追加

# Galaxy の回帰確認（Phase 0 で基準取得、Phase 2/8/9 で比較）
./Tools/Invoke-OmniOpenEditorCommand.ps1 -Command "verify-galaxy:standard"
./Tools/Invoke-OmniOpenEditorCommand.ps1 -Command galaxy-scale-probe
./Tools/Invoke-OmniOpenEditorCommand.ps1 -Command galaxy-diagnose

# Saturn の生成と検証（Phase 3 以降）
./Tools/Invoke-OmniOpenEditorCommand.ps1 -Command build-saturn-scene
./Tools/Invoke-OmniOpenEditorCommand.ps1 -Command "verify-saturn:standard"

# 性能計測
./Tools/Invoke-OmniOpenEditorCommand.ps1 -Command "build-performance:Saturn"
# → 生成された exe を実行
#   OmniPerformanceSaturn.exe -omni-benchmark -omni-benchmark-scene Saturn \
#     -omni-benchmark-warmup 120 -omni-benchmark-frames 600 -omni-benchmark-quit
```

### 37.4 守るべき規約

| 規約 | 出典 |
|---|---|
| インデントはスペース 4、タブ禁止 | `AI_SYNTAX_RULES.md` |
| 波括弧は K&R、制御文には必ず `{}` | 同上 |
| インスタンスメンバーへは `this.` を付ける | 同上 |
| **識別子と記号の間にスペースを入れない**（`if(a>b){` の形） | 同上 |
| **三項演算子を使わず `if{}else{}`** | 同上 |
| 日本語コメント。クラスには `/// <summary>` | `unity-dev` スキル |
| **テストクラス名は被テスト型と同名** | `AI_SYNTAX_RULES.md` + 既存実装 |
| ファイル末尾に改行 | `AI_SYNTAX_RULES.md` |
| PowerShell で日本語を読むときは `-Encoding UTF8` | `AGENTS.md` |

**既存コードの局所的な書き方がある場合は、既存を優先してください。**

### 37.5 報告してほしいこと

Phase 3 完了時に、次を報告してください。

1. 36.2 の 3 つの検証結果（何が分かったか）
2. R-1（BRG 統合）が成功したか、フォールバックしたか
3. 28.1 の①〜⑫のうち、達成したもの / できなかったもの
4. Galaxy デモの回帰確認の結果
5. 計測で得られた実際の数値（粒子数・可視数・カリング時間・フレーム時間）
6. 設計書と実装が食い違った箇所と、その理由
7. 36.4 の OPEN 項目で決めた値

---

## 付録: 自己監査

依頼で指定された 10 項目の自己確認です。

| # | 項目 | 結果 |
|---|---|---|
| 1 | 前回太陽系デモを実際に参照しているか | **はい**。2 章で 3 候補を実ファイルで判別し、Galaxy を正本と特定。以降、全章で `GalaxyDirector` / `GalaxyShot` / `GalaxyBodyCatalog` 等の実装を根拠に設計 |
| 2 | 単なる新規デモ設計になっていないか | **なっていない**。6 章で 16 要素を分類し、EXTEND / REUSE を優先。1.2 で「要求の多くが既に実装済み」と明示 |
| 3 | 二重実装を防いでいるか | **6.1 で境界を定義**。19.2 でカリング数学の共有を最優先とし、共有できない場合も同値性テストで縛る。31.1 でベンチ基盤の新規作成を禁止 |
| 4 | Sol が最初に触るファイルを特定できるか | **36.1 で 8 ファイルを順序付きで指定**。37.1 で作業順序を明示 |
| 5 | 各フェーズの完了条件が検証可能か | **29 章の各 Phase に完了条件**。28.1 で Phase 3 の 12 項目を検証可能な形で記述 |
| 6 | 縦方向経路が具体的か | **28 章で 12 ステップ**、各ステップの完了条件付き。28.2 で「やらないこと」も明示 |
| 7 | 未確認事項が確認済み事実として書かれていないか | **[C]/[D]/[A]/[O] のラベルを全体に付与**。36.2 で未確認の 3 点を再掲し「たぶんで進めるな」と明記 |
| 8 | 旧デモの回帰条件が定義されているか | **32 章に専用の計画**。基準の取得方法・影響範囲・確認タイミングを表で定義 |
| 9 | 仮実装を完成扱いする余地がないか | **35.3 で「完了と見なさないもの」を明示**。35.2 の #13 で `TODO` / `NotImplementedException` のゼロを条件化 |
| 10 | 実装担当が上から順に実行できるか | **37 章に実行指示**。コマンドを実際のパスで記載 |

### 自己監査で修正した点

- 初稿では「カリング数学を double 版として新規作成する」と決め打っていましたが、
  **それ自体が二重実装の禁止に抵触**するため、19.2 を「まず既存が Burst 互換かを検証する」に改めました
- 初稿では負荷プリセットに具体的な粒子数を書いていましたが、
  **依頼の「根拠なく固定個数を約束しない」に反する**ため、Phase 4 の逆算式のみに改めました
- 初稿では Ch5 の破綻リスクを「注意」に留めていましたが、
  **既知の数学的制約であり回避できない**ため、8.3 として独立した設計上の対立に格上げしました
