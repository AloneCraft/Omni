# Omni Radial Generator — セッション引継ぎプロンプト

## プロジェクト概要

Unity 6.5 プロジェクト `G:\Unity\6.5\Omni`。ScaleSpace（対数ワープレンダリング）から移植された
Omni システム。既存シーンのマテリアル・シェーダーを Radial 対数ワープ対応に一括変換する
Editor ツール群を開発中。

元ネタの ScaleSpace プロジェクト: `G:\Unity\6.5\ScaleSpace`

### 主要ディレクトリ
```
Assets/Omni/
├── Runtime/Sharders/     # シェーダー（RadialGlobalLit, RadialWarp.hlsl, RadialInject.hlsl, RadialWarpNode.hlsl）
├── Runtime/Render/       # RadialGlobalRenderSystem（MaterialPropertyBlock でカメラパラメータ配布）
├── Runtime/RadialCamera.cs  # namespace ScaleSpace（ScaleSpace のコードが混在）
├── Converter/            # RadialMaterialConverter, RadialMaterialApplier
├── Editor/Manager/       # OmniManagerWindow, MaterialsTab, ShadersTab, OmniShaderGenerator, OmniShaderGraphInjector
├── Editor/Overlay/       # SceneView オーバーレイ
├── Generated/            # 生成物出力 (Project/Packages/User)
└── Docs/                 # RadialGenerator_v1.md, RadialGenerator_v2.md
```

## これまでに完了した作業

### 1. バグ修正
- **ピンクマテリアル**: `RadialInject.hlsl` の未使用変数 `_RadialGlobal_Threshold` を削除
- **シーン参照欠如**: `RadialMaterialConverter.ConvertMaterial` で再生成時に `AssetDatabase.DeleteAsset` → 上書き更新（GUID維持）に変更
- **Play モードエラー**: `MaterialsTab.DrawDisplayModeBar` に `EditorApplication.isPlaying` ガード追加
- **Object 曖昧参照**: `Object` → `UnityEngine.Object` に明示（`System.Object` との競合回避）

### 2. OmniManager UI 改善
- **MaterialsTab / ShadersTab**: 列構成を4列統一「状態 / 名前 / 相対パス / 使用数」に再編成
- **生成ボタン**: 「状態」列に統合
- **[元][先] ボタン**: 各行に追加（Project ウィンドウで Ping）
- **列幅ドラッグ**: 両タブでリサイズ可能
- **行選択即時反映**: `SetHostWindow(EditorWindow)` → `Repaint()` でラグ解消
- **シェーダーサマリー**: 総数/手書き/ShaderGraph/生成済 を表示、MaterialsTab と高さ揃え

### 3. ダブルクリック機能
- **OmniDockedInspector**: 元アセット(左) + Omniアセット(右) をフローティングで左右配置
- **MaterialsTab ダブルクリック**: 2つの Property Editor を左右に開く
- **ShadersTab ダブルクリック**: 2つの ShaderGraph Editor を左右に開く（ShaderGraph は遅延検索）
- **ウィンドウ再利用**: 前回の窓を閉じて再生成、窓が増え続けない
- **InspectorWindow 保護**: メインのドッキング Inspector は触らない

### 4. ラッパー方式への一般化（v1→v2 ブリッジ）
- **ResolveRadialShader**: URP標準シェーダーを特別扱いせず、全 `.shader` をラッパー方式に統一
  - 優先: `Omni/Radial/{name}` ラッパー
  - フォールバック: `Omni/RadialGlobalLit`
- **OmniShaderGenerator**: SubShader Tags 引き継ぎ + CustomEditor 引き継ぎ
  - `"UniversalMaterialType" = "Lit"` → URP Lit インスペクター UI
  - `CustomEditor "UnityEditor.Rendering.Universal.ShaderGUI.LitShader"` → リッチ UI

### 5. ShaderGraph 自動注入（v2 — 部分的）
- **RadialWarpNode.hlsl**: ScaleSpace 版に更新（`RadialWarpToObject_float`, ShadowCaster/Meta ガード追加）
- **OmniShaderGraphInjector.cs**: プロパティ＋ノード注入（エッジ注入は未完了）
  - 7個の `_RadialGlobal_*` プロパティを Blackboard に追加
  - PositionNode + CustomFunctionNode（RadialWarpToObject）を挿入
  - `\n\n` 区切りで MultiJson 形式に対応
  - **⚠️ エッジ配線は未実装**（root JSON 文字列操作が ShaderGraph パーサーと競合するため）

## 残課題

### 優先度 高
1. **ShaderGraph エッジ注入の完成**: `OmniShaderGraphInjector` にエッジ配線を追加する
   - PositionNode → CFN worldPos, CFN out → VertexDescription.Position
   - PropertyNode → CFN 各パラメータ入力
   - 課題: 文字列操作で root JSON の `m_Edges` 配列を編集すると `MultiJsonInternal.Parse` が失敗する
   - 対策候補: JSON オブジェクトとして正しくパースして操作する、または Unity の `ShaderGraph` API を直接使う

2. **ShaderGraph ダブルクリックでドッキング解除**: 
   - 現在 `OmniDockedInspector` は ShaderGraph エディタを遅延検索して `position` 設定
   - `position` 設定でドッキング解除されるはずだが、要確認

### 優先度 中
3. **ScaleSpace 名前空間の分離**: `RadialCamera.cs` などが `namespace ScaleSpace` のまま `Omni.Runtime` に入っている
   - 本来は `Assets/ScaleSpace/` として独立パッケージにすべき
4. **Float Origin 移植**: ScaleSpace の `ScaleFloatOrigin`, `ScaleCamera`, `ScaleTransform` が未移植
5. **Terrain ストラテジパターン化** (v2): `RadialGlobalRenderSystem.RefreshTargets()` のハードコード収集を改善

### 優先度 低
6. **コリジョンワープ追従** (v2)
7. **Undo 完全対応** (v2)

## 主要ファイルと役割

| ファイル | 役割 |
|---|---|
| `Converter/RadialMaterialConverter.cs` | マテリアル複製＋シェーダー解決（`ResolveRadialShader`） |
| `Converter/RadialMaterialApplier.cs` | シーン Renderer/Terrain のマテリアル差し替え |
| `Editor/Manager/OmniManagerWindow.cs` | 統合管理ウィンドウ（`Window/Omni/Omni Manager`） |
| `Editor/Manager/MaterialsTab.cs` | マテリアルタブ（スキャン/生成/適用/復元） |
| `Editor/Manager/ShadersTab.cs` | シェーダータブ（スキャン/ラッパー生成） |
| `Editor/Manager/OmniShaderGenerator.cs` | 手書き `.shader` → ラッパー生成（HLSL抽出＋注入） |
| `Editor/Manager/OmniShaderGraphInjector.cs` | `.shadergraph` → ワープノード注入（v2、エッジ未完了） |
| `Editor/Manager/OmniDockedInspector.cs` | ダブルクリック時の左右フローティング表示 |
| `Editor/Manager/OmniMaterialScanner.cs` | マテリアルスキャン＋状態判定 |
| `Editor/Manager/OmniShaderScanner.cs` | シェーダースキャン（ShaderEntry, ShaderKind） |
| `Runtime/Sharders/RadialWarp.hlsl` | 対数ワープ純粋数学（HLSL） |
| `Runtime/Sharders/RadialWarpNode.hlsl` | ShaderGraph CFN 用ラッパー |
| `Runtime/Sharders/RadialInject.hlsl` | 手書きシェーダー用注入マクロ |
| `Runtime/Sharders/RadialGlobalLit.shader` | URP Lit フォーク（フォールバック用） |

## 注意点

- **`Object` 型**: `System.Object` と `UnityEngine.Object` が曖昧になるので必ず `UnityEngine.Object` と書く
- **`Editor` 型**: `namespace Omni.Editor.Manager` 内では `UnityEditor.Editor` と完全修飾が必要
- **ShaderGraph JSON**: オブジェクト間は `\n\n`（2改行）区切り。`MultiJsonInternal.Parse` が要求
- **カルチャ**: float → 文字列は `CultureInfo.InvariantCulture` 必須（日本語ロケールで `0,01` になる）
- **`InspectorWindow`**: メインのドッキング Inspector は絶対に触らない（`FindNewWindow` で除外済）
- **シェーダー生成の順序**: 先にシェーダータブでラッパー生成 → 次にマテリアルタブでマテリアル生成

## 2026-08-01 試行ログ（UnityMaterialBall原因特定）

### 目的
生成済みシェーダーを後から対数化するのではなく、製品機能として「元マテリアルを自動変換・自動適用・保存・検証」する。AIによる個別修正に依存せず、元の質感を保ったまま radial/対数ワープを段階的に適用する。

### 今回の確認結果
- `Temp/UnityMaterialBall.probe.log` の比較で、元材質と生成材質が大きく異なっていた（過去計測: `differentPixels=14341/262144`）。
- 生成linearと生成logがほぼ同一だった（過去計測: `differentPixels=1/262144`）。これは対数パラメータが効いていない、または対象マテリアルが実際のradial描画経路に乗っていない疑いを示す。
- UnityMaterialBallの11 Rendererの一部が、FBX内蔵の元 `Universal Render Pipeline/Lit` を直接参照していた。生成 `.mat` の置換対象から漏れていた。
- 通常の生成マテリアルが `Omni/RadialGlobalLit` にフォールバックしており、URP Litのプロパティ面・タグ・描画品質を保持できていなかった。

### 実装した対策
- `RadialMaterialConverter.GetOmniMaterialOutputPath(Material)` を追加。
  - 通常の `.mat` は従来の生成先を使用。
  - FBX等の埋め込みマテリアルは `<Model>_Materials/<MaterialName>.mat` として独立外部化。
- `RadialMaterialConverter.ConvertMaterial` を、パスだけでなくMaterial実体から出力先を解決するよう変更。
- `RadialMaterialApplier.ResolveRadialMaterial` を同じMaterial実体ベースの出力先へ変更。
- `OmniMaterialScanner` のシーン使用マップを `Dictionary<string,int>` から `Dictionary<Material,int>` に変更し、同一FBX内の複数埋め込みマテリアルを個別に走査。
- URP標準シェーダーは、生成済みの `Omni/Radial/Lit` などの標準エイリアスを優先して解決し、無い場合のみ `Omni/RadialGlobalLit` へフォールバック。
- `OmniCauseProbe` の元マテリアル解決を、外部化されたFBX内蔵マテリアルにも対応させた。
- `RadialGlobalRenderSystem.ApplyForCamera(Camera)` を使い、手動 `Camera.Render()` 前にもカメラ別MPBを適用して比較できる状態にした。

### 実行中の検証
- Unity 6000.5.6f1のbatchmodeで `OmniFullPass.RunTerminalScenePass` を実行中。
- 完了後に以下を確認する。
  1. FBX内蔵マテリアルの生成 `.mat` が作成されていること。
  2. UnityMaterialBallの全Rendererがradial対応シェーダーを参照していること。
  3. `source` / `generated-linear` / `generated-log` の画像差分が、意図した段階差になること。
  4. Game Viewキャプチャと `Temp/OmniFullPass.result` の結果を確認する。

### 未解決・次の判断
- 生成linearと生成logが同一の場合は、シェーダー側の頂点位置注入、対象パス（Forward/Depth/Shadow）、またはSRP描画経路を最小構成で切り分ける。
- まずUnityMaterialBallの1マテリアルを基準に、(A)元URP Lit、(B)コピーのみ、(C)コピー＋radial注入、(D)対数ワープ、の順で差分を取る。
- PureLogモードは、d<Sで符号反転し方向が壊れる未解決の不具合（純対数の式構造そのものに起因し、コード修正では直せない）のため、2026-08-08にRadialModeから削除済み。既存シーンで使われていた4箇所はSmoothLinearLogへ移行した。

### 週間上限1%時の引き継ぎ
週間利用上限が1%になった場合、このセクションと最新のUnityログ・`Temp/UnityMaterialBall.probe.log`・`Temp/OmniFullPass.result`を読み、同じ検証を継続する。Claude Sonnet 5への自動切替や利用上限の自動監視は、この作業環境からは実行できないため、切替時はこの記録を継続プロンプトとして使用する。## 2026-08-01 Claude Goal 継続プロンプト（費用対効果優先）

### 推奨設定
- Model: Claude Sonnet 5
- Goal / 目標モード: ON
- Effort: High（高）。最大相当しかない場合は最大、段階設定がある場合は高。
- Opus 5へ変更する前に、必ず実測ログを残す。

Opus 5はSonnet 5の約2.5倍（入力 $5/$2、出力 $25/$10、キャッシュ系も $6.25/$2.50、$0.50/$0.20）なので、現在のように原因候補と検証手順が明確なUnityデバッグではSonnet 5 Highが最も費用対効果がよい。Sonnetで同じ失敗を2回以上、ログ付きで切り分けても解決しない場合だけ、残った設計判断をOpus 5へ引き継ぐ。

### 目的
このプロジェクトの目的は、生成後のシェーダーを人手やAIで個別修正することではない。製品機能として、元のUnityマテリアルを自動解析し、元の質感を保ったコピーを生成し、対数レンダリング用の頂点ワープを自動注入し、シーンへ一括適用・保存・検証できる変換パイプラインを完成させること。

### 必ず最初に読むもの
1. Docs/session-handoff-prompt.md
2. Assets/Omni/Converter/RadialMaterialConverter.cs
3. Assets/Omni/Converter/RadialMaterialApplier.cs
4. Assets/Omni/Runtime/Render/RadialGlobalRenderSystem.cs
5. Assets/Omni/Runtime/Sharders/RadialInject.hlsl
6. Assets/Omni/Runtime/Sharders/RadialGlobalLit.shader
7. Assets/Omni/Generated/User/com.unity.render-pipelines.universal/Shaders/Lit.shader
8. Assets/Omni/Editor/Manager/OmniFullPass.cs
9. Assets/Omni/Editor/Manager/OmniCauseProbe.cs
10. Temp/UnityMaterialBall.probe.log と Temp/OmniFullPass.result

作業開始時に git status --short と対象ファイルの差分を確認し、既存のユーザー変更を壊さないこと。現在の実装が実験途中で不整合になっている可能性があるため、まず _RadialGlobal_* / _ScaleSpaceRadial_* の名前、Shader側の宣言、C#のShader.SetGlobal、MPB、Materialプロパティ設定が完全に一致しているか監査する。

### 既知の事実
- OmniFullPass.RunTerminalScenePass は、直近では sourceMaterials=45、generatedMaterials=45、failedMaterials=0、appliedRenderers=297、radialRenderers=297、gameViewCapture=True まで成功している。
- UnityMaterialBallの埋め込み Mat1 は外部化された生成マテリアルになり、11 Rendererが Omni/Radial/Lit を参照する状態まで進んだ。
- RadialGlobalLit.shader、Probe、生成Litに残っていた固定 positionWS + float3(0,2,0) は SCALESPACE_RADIAL_WARP_WORLD(positionWS) に修正済み。
- 元画像と生成linearには大きな差が残る（過去計測で約19050/262144 pixels）。
- 生成linearと生成logはほぼ同一（0〜4 pixels程度）で、対数パラメータが実際の頂点位置または描画経路に効いていない可能性が最重要。
- C#側でscale/mode/radiusの値がlinearとlogで変わっても、画像差が出ない実験結果がある。これは値の書き込み先とShaderの読み取り先の不一致、Shaderバリアント/キャッシュ、対象パス、またはワープ結果が頂点へ届いていないことを疑う。

### 作業手順
1. まずコンパイル可能な一貫状態に整理する。
   - _RadialGlobal_* と _ScaleSpaceRadial_* を混在させない。
   - Standard Lit alias、RadialInject、RadialGlobalRenderSystem、runtime Material clone、Probeの読み書きを同じ契約にする。
   - 共有 .mat を永続的に実験値で汚さない。必要なら一時Materialインスタンスを使い、検証後に必ず復元・破棄する。
   - Scene固有の色変更やマゼンタ化など、原因を隠すデバッグ用ハックを生成物へ残さない。

2. UnityMaterialBallを基準に4段階の比較を自動化する。
   - A: 元URP Litの元マテリアル
   - B: シェーダー/マテリアルをコピーしただけ（ワープなし）
   - C: コピー＋radialワープ（linear設定）
   - D: コピー＋radialワープ（log設定）
   各段階で同一カメラ、同一ライト、同一解像度、同一Transformを使い、PNG、使用Shader名、Material asset path、Renderer数、ワープパラメータをログに保存する。A/Bで質感が一致しない原因と、C/Dで画像が変わらない原因を別々に判定する。

3. DがCと異ならない原因を最小テストで特定する。
   - 頂点Positionが実際にワープ関数を通っているか。
   - Forward、DepthOnly、ShadowCaster、Meta等の必要パスへ正しく注入されているか。
   - Camera.Render前に値が適用され、描画中に別システムで上書きされていないか。
   - global uniform、Material property、MaterialPropertyBlockの優先順位とプロパティ名が一致しているか。
   - 生成Shaderが実際にコンパイルされているShaderであるか（Shader.Find名、asset path、variant、再import）。
   - ResetCullingMatrixを含むカリングと頂点変形の不整合がないか。
   数値のログだけでなく、ワープ前後の頂点または一時的な明確な診断色で「Shaderが実行された」ことを確認する。診断用変更は検証後に除去する。

4. 原因に対する製品実装を修正する。
   - FBX埋め込みマテリアルの外部化・元マテリアル復元・標準URP Lit alias解決を維持する。
   - 元Shaderのプロパティ、テクスチャ、キーワード、RenderQueue、Tags、Cull/ZWrite/ZTest、Forward/Depth/Shadow挙動を可能な限り保持する。
   - 単一アセットだけの特例ではなく、Converter/Applier/Runtime/Shader生成器へ一般化する。
   - ShaderGraphは文字列の壊れやすい直接編集を避け、MultiJsonInternal.Parseの区切り規則と正式なエッジ構造を守る。Object曖昧参照、Editor型、InvariantCultureにも注意する。

5. 最終検証を実行する。
   - Unity 6000.5.6f1でFullPassを実行。
   - UnityMaterialBall probeを実行。
   - Game Viewのキャプチャを確認。
   - source/generated-linear/generated-log の画像差分と、Material/Shader/Renderer数を記録。
   - git diff --check、Unityコンパイルエラー、Missing material、非radial material renderer、生成ファイルの保存先を確認。
   - 試行、失敗理由、数値結果、次の判断をこのファイルへ追記する。

### 完了条件
- AIや手作業による個別シェーダー修正なしで、元マテリアルから自動生成・自動適用・保存できる。
- UnityMaterialBallで、コピーのみの質感差とradial/logによる意図した差を分離して説明できる。
- linearとlogの設定差が実際の画像または頂点結果へ反映される。
- FullPass、保存、Game View検証が再実行可能で、ログから成功/失敗を判定できる。
- 失敗時も原因、再現コマンド、残課題を Docs/session-handoff-prompt.md に残す。

## 2026-08-01 続きのセッション: 2つの実バグを特定・修正、新たな重大な問題を発見

このセクションは上の「Claude Goal 継続プロンプト」を引き継いで実施した作業の記録です。
`/goal このmdファイルを実装して` で起動し、UnityMaterialBallのlinear/log問題を最後まで
検証した。**結論から言うと、根本原因は当初の想定（頂点ワープが効いていない）とは違う、
複数の独立した問題の組み合わせだった。** 以下、判明した順に記録する。

### 発見1（確定・修正済み）: `GenerateStandardAlias` に Properties 宣言漏れ

- `OmniShaderGenerator.GenerateStandardAlias`（URP標準 Lit/SimpleLit/BakedLit/ComplexLit を
  ラップする経路）は `RadialGlobalLit.shader` を丸ごとコピーするだけで、
  `GenerateWrapper`（カスタムシェーダー経路）が行っている `_RadialGlobal_*` の
  `Properties {}` 宣言追加を一切行っていなかった。
- 結果、`Omni/Radial/Lit`（実際に大半のマテリアルが使う、最も影響の大きいシェーダー）は
  `_RadialGlobal_CameraPos` 等が Properties 未宣言のままになり、`Material.HasProperty` が
  常に `false` を返していた（`OmniCauseProbe` の `hasCameraPos=False` ログで確認）。
- **修正**: `Assets/Omni/Runtime/Sharders/RadialGlobalLit.shader` の Properties ブロックに
  `[HideInInspector] _RadialGlobal_*` を追加（`OmniShaderGenerator.RadialProperties` と
  同じ内容）。`GenerateStandardAlias` はこのファイルを丸ごとコピーするだけなので、
  これで生成される全ての標準エイリアスに自動的に反映される。
- **これは実在のバグで、修正は妥当。ただし後述の通り、この宣言漏れは「linear/logの
  見た目が変わらない」症状の直接原因ではなかった**（下記「棄却した仮説」参照）。

### 発見2（確定・修正済み）: シェーダー名衝突バグ

`OmniShaderGenerator` の内部で、生成後のシェーダー名を「元シェーダーの `Shader "..."` 宣言
文字列の最後の `/` 以降だけ」から作っていた（`ExtractShaderName`）。これにより:

- `Universal Render Pipeline/Lit` → 標準エイリアス経路で `Omni/Radial/Lit`
- `Universal Render Pipeline/Particles/Lit`（実ファイル名は `ParticlesLit.shader`）→
  ラッパー経路で **同じく** `Omni/Radial/Lit`

**2つの全く異なるシェーダーアセットが同じ名前 `Omni/Radial/Lit` を名乗ってしまい**、
`Shader.Find("Omni/Radial/Lit")` や `RadialMaterialConverter.ResolveRadialShader` の
名前ベース解決が不定になっていた。実例: UnityMaterialBallの埋め込みマテリアル
`Mat1.mat` の `m_Shader` GUIDが、標準Litではなく **生成されたParticlesLitラッパー**
（同名 "Omni/Radial/Lit" を名乗る別アセット）を指していた。

**修正**:
1. `OmniShaderGenerator.GetUniqueShaderName(srcPath)`: 元ファイルの相対パス
   （`Packages/`/`Assets/` プレフィックスと拡張子を除いた部分）からシェーダー名を作る。
   `ExtractShaderName`（内部宣言名の末尾セグメントだけ使う版）は削除。
   これにより `Universal Render Pipeline/Particles/Lit` は
   `Omni/Radial/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesLit`
   のような一意な名前になる。
2. `RadialMaterialConverter.ResolveRadialShader`: `Shader.Find(name)` に頼る前に、
   `GetOmniOutputPath(srcPath)` で一意に導出した**アセットパスで直接ロード**するよう変更
   （名前ベース解決は名前衝突に弱いため、パスベース解決を優先）。
3. `Assets/Omni/Generated/` を全削除し、`Tools/Omni/Regenerate All (Project-wide)`
   （新設: `OmniRegenerateAll.cs`、プロジェクト全体のマテリアル/ShaderGraphを
   `RadialMaterialConverter.ScanMaterials("Assets")` で再走査して再生成する）で
   356/356マテリアル・86/86 ShaderGraphを再生成。エラーは既知の1件のみ
   （後述「未修正の既知の問題」参照）。

### 棄却した仮説: `_RadialGlobal_*` を CBUFFER(UnityPerMaterial) の中へ

発見1の後も `generatedLinear_vs_generatedLog` の画像差分がほぼゼロのままだったため、
「MaterialPropertyBlock は CBUFFER の外（plain global）の変数を実際には上書きできず、
`UnityPerMaterial` の中に入れる必要があるのでは」という仮説を立てて **試した**。

**結果: この変更を適用すると `Omni/Radial/Lit` がマゼンタ（Unityのシェーダー
フォールバック色）で描画されるようになった。** `UnityPerMaterial` は SRP Batcher が
全シェーダーで同一レイアウトを期待する特別な CBUFFER であり、後から要素を追加すると
その前提が崩れて拒否されると見られる。**この変更は完全にリバートした**
（`RadialInject.hlsl` は元の plain global 宣言に戻っている。`OmniShaderGenerator.cs` の
`InjectRadialUniforms` も削除済み）。

**教訓**: `_RadialGlobal_*` を安全に per-instance 上書きしたい場合、`UnityPerMaterial`
に直接足すのは NG。別名の CBUFFER にする、ShaderGraph の Blackboard 方式に倣う等、
別アプローチが必要（未着手）。

### 数学的な整理: そもそも linear/log は「色」では区別できない

`RadialGlobalRenderSystem` は常に `_RadialGlobal_CameraPos` = **描画しているカメラ
自身の位置** を書き込む設計になっている。`RadialWarp` は「camPos からの方向を保った
まま距離だけを写像し直す」変換であり、ピンホールカメラでは**同一視線（レイ）上の点は
距離によらず同じ画素に投影される**。したがって warp center がカメラ自身の位置と
一致している限り、linear/log の設定差は**色（2D画面）には理論上一切現れず**、
深度バッファにしか現れない。

これを検証するため `OmniCauseProbeIsolated.CaptureOffset`
（warp center をカメラ位置から意図的に5ユニットずらすテスト）を実施し、
**warp center を変えても画像が一切変わらないこと**を確認した
→ これはズラした値が `camera.Render()` 直前まで正しくマテリアルに載っていることを
`materialCameraPos` ログで確認した上でのことなので、**「MPB/Materialの値がGPUに
届いていない」ことの証拠であり、同時に「camPos中心のwarpは色に出ない」という数学的
説明とも矛盾しない**（本来ズレたcamPosなら大きく見た目が変わるはずだが、それすら
再現しなかった＝そもそも値が使われていない、という状態だった）。

**つまり「linear vs log で画像が同じ」という当初の症状は、半分は仕様（camPos中心の
warpは色に出ない）、半分はバグ（発見1のProperties宣言漏れでGPUに値が届いていなかった）
の合わせ技だった。** 発見1を直しても色が変わらなかったのは「仕様通り」なので、
このテスト自体（1オブジェクト・1カメラの静止画比較）では warp の正しさを検証できない。
**深度バッファの比較か、複数カメラ/warp center オフセットのテストでないと検証にならない**
（`CaptureOffset` の仕組みは残してあるので、今後はこちらを使うこと）。

### 未修正の既知の問題（次のセッションへ）

1. **重大: `OmniFullPass.RunTerminalScenePass` 実行後、Game View 全体がマゼンタ主体の
   崩れたレンダリングになる**（`Temp/OmniGameView.png` で確認）。UnityMaterialBallの
   `Mat1`（`_BaseColor` は黒 `{0,0,0,1}` で本来は暗い球のはず）が単色マゼンタで
   描画される。原因未特定。試したこと・分かったこと:
   - シェーダー自体は正常（`new Material(Shader.Find("Omni/RadialGlobalLit"))` で
     作った素のマテリアルはUnityMaterialBallに正しく適用でき、普通に陰影が付いた
     灰色の球として描画される＝`OmniCauseProbeIsolated.CaptureFreshMaterial` で確認）。
   - `Mat1.mat` の `m_SavedProperties` を見ても NaN 等の異常値は無く、
     `_BaseColor`, `_Metallic`, `_Smoothness` 等は妥当な値。テクスチャスロットは
     全て `m_Texture: {fileID: 0}`（テクスチャなし）。
   - シェーダー名衝突（発見2）を直した後も再現する。Properties宣言（発見1）を
     直した後も再現する。つまり本セッションで直した2件のバグとは別の、独立した問題。
   - 疑うべき点（未検証）: (a) `m_Texture: {fileID: 0}` という「明示的にテクスチャ無し」
     という永続化のされ方が、新規作成マテリアル（シェーダーの既定値 "white" にフォール
     バックする）と挙動が違う可能性、(b) 同一プロセス内で `ForceRevert`→再生成→
     再適用を何度も繰り返したことによる状態の蓄積（本セッションは `OmniRegenerateAll`
     を複数回、`OmniFullPass` を複数回、同一プロジェクトに対して連続実行しており、
     クリーンな状態からの一発検証ができていない）。
   - **次のセッションでの推奨手順**: Unity Editor を一度完全に閉じ、
     `Library/` と `Assets/Omni/Generated/` を削除してから
     `Tools/Omni/Regenerate All (Project-wide)` → `Tools/Omni/Run Full Radial Pass`
     を1回だけ実行し、その1回の結果だけで問題が再現するか確認すること
     （本セッションのように何度も重ねて実行した状態からの判断は当てにならない）。

2. `Assets/Omni/Generated/User/SharedAssets/TextMeshPro/Shaders/TMP_SDF-Mobile.shader`:
   `Couldn't open include file 'TMPro_Properties.cginc'` エラー（相対includeパスが
   ラッパー生成でのフォルダ移動により解決できなくなっている）。本セッションの変更とは
   無関係の既存の問題。TMP Mobile SDFシェーダー特有で、影響範囲は限定的とみられる。

3. ShaderGraph のエッジ配線未実装（既存の残課題、変更なし）。

### 本セッションで追加/変更したファイル

- `Assets/Omni/Runtime/Sharders/RadialGlobalLit.shader`: Properties に `_RadialGlobal_*` 追加。
- `Assets/Omni/Editor/Manager/OmniShaderGenerator.cs`: `GetUniqueShaderName` 追加、
  `ExtractShaderName` 削除。
- `Assets/Omni/Converter/RadialMaterialConverter.cs`: `ResolveRadialShader` にパスベース
  ロードのフォールバックを追加。
- `Assets/Omni/Editor/Manager/OmniRegenerateAll.cs`（新規）: プロジェクト全体再生成ツール。
- `Assets/Omni/Editor/Manager/OmniCauseProbe.cs`（新規、旧セッションの複数の
  `OmniCauseProbeFreshN.cs` を統合・整理したもの）。
- `Assets/Omni/Editor/Manager/OmniCauseProbeIsolated.cs`（新規）: プロセスを分けた
  linear/log/offset/fresh-material 比較診断。同一プロセス内で連続 `camera.Render()`
  すると差分が出ないケースがあるため、別プロセスでの検証用に用意した。
  `Tools/Omni/Probe Isolated/*` から実行可能。出力は `ProbeOutput/`（gitignore済み、
  `Temp/` はUnity自身がクリアすることがあるため使っていない）。

## 2026-08-01 続きのセッション2: TerminalScene破損（GUIDダングリング）の根本原因と再発防止

### 発覚の経緯

前セクションの作業でTerminalSceneをコミット `7a047ae` の内容へ復元したが、ユーザーが
実機で "Center Floor Trim"（`Room_Prefab.prefab` → `SubRoom_Mesh.fbx` 内の
サブメッシュ）のMaterialsスロットが空（null）になっていることを発見した。
調査の結果、`7a047ae` 自体が既に壊れていたことが判明した。

### 根本原因

`RadialMaterialConverter.GetOmniOutputPath` / `GetOmniMaterialOutputPath` は
ソースパスから出力先パスを**決定的**に導出するが、これは「パスの対応付け」だけであり
「GUIDの安定性」は保証しない。`ConvertMaterial` は `File.Exists(dstPath)` で
既存判定をし、既存ファイルがあればGUIDを維持して上書きするが、**ファイルが存在しない
場合は無条件に新規GUIDを発行**する。`Assets/Omni/Generated/` は gitignore 対象で
丸ごと削除できてしまうため、削除→再生成すると出力パスは同じでもGUIDは全て変わる。

シーンファイル（`.unity`）は git 管理下にあり、`PrefabInstance` の `m_Modifications`
に生成物のGUIDが直接焼き込まれる。一度 `Assets/Omni/Generated/` を削除→再生成すると、
シーンが古いGUIDを参照したまま残り、そのGUIDに対応するファイルは二度と復活しない
（gitignore対象のため）。これが恒久的なダングリング参照になる。

さらに `RadialMaterialApplier.ApplyToScene()` / `ForceRevert()` / `Validate()` は
いずれも `if (mats[j] == null) continue;` でスロットをスキップしており、Unityが
「参照先が無い」と判定した壊れたスロット（C#上ではfake-nullで通常のnullと区別できない）
を正常な空スロットと同一視して素通りする。そのため一度壊れると誰も直さず、
`OmniFullPass` が無条件に `SaveOpenScenes()` するため壊れたままシーンが
再保存され続ける。既存の `OmniValidator.ValidateMaterials()` は null マテリアル
スロットを検出できる作りだったが、`ValidateAll()` を呼び出すメニュー項目や
パイプライン組み込みが一切無く、事実上デッドコードだった。

`RadialMaterialApplier.ForceRevert()` の埋め込みマテリアル復元パス
（`ResolveGeneratedSourcePath`）も `.fbx` 拡張子をハードコードしており、FBX以外の
コンテナでは静かに失敗する別の脆弱性を発見した（今回の直接原因ではないが、
同種の別トラブルの種になり得る）。

### 復旧方法（今回実施）

1. `git checkout 9ffa461 -- Assets/Scenes/Terminal/TerminalScene.unity` で、
   Terminalシーンへの一括Radial変換自体が行われる直前のコミットまで復元した。
   ユーザーが別途 `G:\Unity\6.5\Omni - コピー` で独自に git を遡って確認した
   「マテリアルが正しく設定されている」コミットも、独立に同じ `9ffa461` に
   一致した（収束した2つの調査結果）。
2. Cockpit/Garden/Oasisの各シーンにも同様の「実体の無いGUID参照」が複数存在するが、
   `7a047ae`〜`d2256c9` 間でシーンファイル自体が一切変更されていないこと、および
   全ダングリングGUID（3シーン・24件）が `672c956 初回チェックイン`（リポジトリ
   最初のコミット、Omni/Radial導入前）で初めて現れていることを1件ずつ確認した。
   これはOmni/Radial変換とは無関係の、プロジェクト最初期からの既存データ不備であり、
   「戻すべき正しいコミット」が存在しないため今回は対象外とした（別課題）。

### 再発防止・復旧の仕組み（今回追加）

- `Assets/Omni/Converter/OmniGuidManifest.cs`（新規）: `Assets/Omni/Generated.manifest.json`
  （gitignore対象**外**＝コミットする）に「生成先パス→GUID」を記録する。
  `RadialMaterialConverter.ConvertMaterial` が新規作成する前にこのマニフェストを参照し、
  記録があれば同じGUIDで `.meta` を先に書き込んでから生成することで、
  `Assets/Omni/Generated/` を丸ごと削除して再生成してもGUIDが再現されるようにした。
  既存アセットの上書き更新時にも現在のGUIDを記録するため、使うたびに自然と
  マニフェストが埋まっていく（自己修復的）。バッチ処理の最後に
  `RadialMaterialConverter.SaveGuidManifest()` を呼ぶ必要がある
  （`OmniRegenerateAll` / `OmniFullPass` / `RadialMaterialApplier.MenuConvertAll` に
  組み込み済み）。
- `Assets/Omni/Editor/Manager/OmniValidator.cs`: `ValidateMaterials` を拡張し、
  null材質スロットが「PrefabInstanceのオーバーライドが壊れているケース」かどうかを
  区別して `IsFixable` フラグを立てるようにした。`Tools/Omni/Validate Scene`
  メニューを新設（これまでデッドコードだった `ValidateAll()` の初めての呼び出し口）。
  `OmniFullPass` の最後にも自動実行し、壊れた参照が残っていれば
  `SaveOpenScenes()` 前にログへ警告を出すようにした。
- `Assets/Omni/Editor/Manager/OmniRepairDanglingMaterials.cs`（新規）:
  `Tools/Omni/Repair Dangling Materials`。壊れたマテリアル参照を検出し、
  `PrefabUtility.RevertPropertyOverride` でそのオーバーライドだけを取り消して
  プレハブ本来のデフォルトマテリアルへ安全に戻す。GUIDの中身を推測する必要が無い。

### 未検証（次回引き継ぎ）

Unity Editorが開いていたため、このセッション内では以下を実機確認できていない。
次回セッションの最初に確認すること:

1. `Tools/Omni/Regenerate All (Project-wide)` を実行し、コンパイルエラーが無いこと。
2. Terminalシーンで "Center Floor Trim" のマテリアルが正しく表示されること
   （`BrushedMetal_02_Mat` 等、null でないこと）。
3. `Assets/Omni/Generated/` を丸ごと削除 → 上記2手順を再実行しても、
   `Assets/Omni/Generated.manifest.json` により同じGUIDが再現され、
   シーン参照が壊れないこと。
4. `Tools/Omni/Validate Scene` と `Tools/Omni/Repair Dangling Materials` が
   意図通り動作すること（意図的に上書きを壊したテストケースで確認するとよい）。
