# URP の版ごとの例外的な知見と、版上げの懸念事項

この文書は、URP・Shader・Renderer Feature まわりの**例外的な知見**を、URP の版ごとに1か所へまとめる。目的は2つある。

1. URP / Unity を上げたとき、何が壊れ得るかを先に当たりを付けて、確認の漏れを防ぐ。
2. 新しい版向けの変換器（[RadialGenerator.md](../RadialGenerator.md) の「版の運用」）を足すとき、同じ落とし穴を踏まない。

ここに書くのは「URP の側が決めていて、Omni は合わせるしかないこと」だけである。Omni 自身の不変条件は [OmniUniversalInvariants.md](../OmniUniversalInvariants.md)、Lit の照明契約は [RadialLitLightingContract.md](RadialLitLightingContract.md)、生成の仕組みは [RadialGenerator.md](../RadialGenerator.md) を正本とし、重複して書かない。

記載の状態は次の3つで区別する。

- **確認済み**: 実プロジェクトまたは Player で再現・観測した。
- **コード契約**: Omni のコードと検査（Fail Closed）で守っている。実機の再確認は版上げのときに行う。
- **未確認**: 仮説。版上げで必ず確かめる。

## 版の運用（前提）

- 規約（`OmniConversionRuleRegistry`）は、Unity の版の文字列ではなく、URP・Shader Graph・VFX Graph・ugui の**パッケージの版の範囲**で選ぶ。`Urp.17_6` は URP 17.6.0 以上 17.7.0 未満。
- 保証表の行は、元と出力と約束の**ファイルの中身の指紋**で照合する。同じ版の文字列でも、パッチ版で中身が変われば「検査のみ合格」になる（例: Unity 6.6.3 と 6.6.4 は URP の文字列が 17.6.0 のまま、中身が変わった）。
- 新しい Unity では、既存の変換を直さず、**その版用の処理を追加する**。版ごとの処理は互いに依存させない（過去の版の保証を壊さないため）。
- URP の Shader の置き換えは、変換ルールへ入れる。不具合調査での生成物の一時編集と再検証は [Radial Shader Generator](../RadialGenerator.md#正本と生成物) の手順に従う。目印（anchor）が1つでも違えば、部分適用せず Fail Closed する。

## 版を横断する、URP 側の事実

### ScreenSpaceShadows Renderer Feature（影が消える）

状態: **確認済み**（URP 17.6 / Unity 6000.6.x）、**コード契約**で対策済み。

- URP の Screen Space Shadows Feature は、深度バッファから `unity_MatrixInvVP` でワールド位置を復元し、物理座標のシャドウマップを引く。Radial の深度バッファは**歪めた位置の深度**なので、そのままでは影の位置が合わず、**影が黙って消える**（Forward で再現。Feature を外すと標準と同じ影になる）。
- 例外性: SSAO と違い、この Shader は共有 resource ではなく、**Renderer の資産の中の Feature ごとの保存済み参照**（internal 型 `UnityEngine.Rendering.Universal.ScreenSpaceShadows` の private `m_Shader`）である。Renderer 資産に Feature が入っていないプロジェクトでは起きない。
- Omni の対応: `Omni.Editor.Build.OmniScreenSpaceShadowsAdapter` が、`Assets/Radial` に生成した Radial 対応版（`Hidden/Omni/Radial Screen Space Shadows`）へ参照を差し替える。生成は `OmniShaderGenerator.GenerateScreenSpaceShadows`、Radial の復元式は `Runtime/Sharders/RadialScreenSpaceShadows.hlsl`。対数への切替で接続し、元へ戻すときに戻す。別の所有者の Shader は上書きしない。
- ビルド側: 接続していない有効な Feature があると、Radial の Player ビルドは失敗する（`OmniForwardRenderingPathValidator.HasUnconnectedScreenSpaceShadows`）。
- **版上げの懸念事項（必ず確認する）**:
  1. URP の `ScreenSpaceShadows.shader` の次の3か所が、それぞれ**ちょうど1回**あること。無ければ生成は Fail Closed し、影は消えたままになる。
     - `Shader "Hidden/Universal Render Pipeline/ScreenSpaceShadows"`
     - `#include ".../ShaderLibrary/DeclareDepthTexture.hlsl"`
     - `ComputeWorldSpacePosition(input.texcoord.xy, deviceDepth, unity_MatrixInvVP)`（17.6 では 29 行目）
  2. Feature の型名と `m_Shader` の field（型は `Shader`）が変わっていないこと（`TryValidateContract`）。
  3. 影の経路が変わっていないこと（URP が Screen Space Shadows をやめる、別の入力で位置を復元する、など）。
  4. 実機で、Forward の Radial と標準の影が一致すること（接触影を含むシーン。URPDemo の `convsss`、`convsssfp`）。
- 確認する自動テスト: `Omni.Editor.Manager.Tests.OmniScreenSpaceShadowsTests`（実 URP のソースに対する置換の件数、目印を壊したときの Fail Closed、契約、ビルドの検査）。
- 新しい変換器を足すとき: この Feature の入力（深度から位置を復元）が同じなら、同じ復元ヘルパーを使える。入力が変わったときは、`RadialScreenSpaceShadows.hlsl` の復元式を、その版の URP の復元式へ合わせて足す（既存の版の式は変えない）。

### SSAO Renderer Feature

状態: **コード契約**（URP 17.6）。

- SSAO は共有 resource（`UniversalRendererResources`）の Shader を差し替える（`OmniSsaoResourceAdapter`、生成は `OmniShaderGenerator.GenerateSsao`）。URP 17.6 の field の契約が一致しないときは、検証用の slot が停止する（[Verification.md](../Verification.md)）。
- 版上げの懸念事項: SSAO の Shader の目印、resource の field 名、Renderer Feature の cache（ビルド前に `OmniRadialBuildPreparation.Prepare` で作り直す必要がある）。

### Camera MotionVectors（画面全体）

状態: **コード契約**（URP 17.6）。

- 公開 `UniversalRendererResources.cameraMotionVector` を、通常 Camera 互換の Omni-aware Shader へ差し替える。Radial の深度を、論理相対位置へ逆写像してから前フレームで再投影する。初回または履歴が無いときはゼロ速度に Fail Closed。
- XR の Camera MotionVectors は別 resource の経路で、**対応範囲に含めない**。
- URP 17.5 の標準 Particle Shader には MotionVectors の Pass が無い。変換器は架空の Pass を足さない。

### Scene BRG（BatchRendererGroup）と Shader variant の除去

状態: **確認済み**（Player ビルド、URPDemo の `convfplus`、`convsssfp`）、**コード契約**で対策済み。

- Forward+ では Scene BRG が有効になり、Omni が生成した BRG 用 sidecar Shader は全 Pass で `multi_compile DOTS_INSTANCING_ON` を使う。`GraphicsSettings` の `m_BrgStripping`（0 = Keep If Entities Graphics、1 = Strip All、2 = Keep All）が Keep All 以外で、Entities Graphics が無いと、その variant が Player から**全部除かれ**、プログラム数 0 になって、**物体が描かれない**。ビルドも smoke もエラーにならない。Forward では BRG を無効にするので起きない。
- Omni の開発リポジトリは `m_BrgStripping: 2` なので、自分たちの検証では出ない。**新規ユーザーの既定（0）でだけ出る**。
- Omni の対応: Radial の Player ビルドの間だけ `m_BrgStripping` を 2 にして、後で戻す（`OmniBrgShaderStrippingBuildCallback`）。戻せなければ失敗にする。保険として、Keep All にならない状態（Strip All、または Entities Graphics なしの 0）はビルドを止める（`OmniShaderBuildPolicy.TryValidateBrgStrippingSetting`）。
- `EditorGraphicsSettings.batchRendererGroupShaderStrippingMode` は getter のみで、setter が無い。値は `SerializedObject` で書く。
- 版上げの懸念事項: プロパティ名 `m_BrgStripping` と値の意味、setter の有無、Entities Graphics のパッケージ名（`com.unity.entities.graphics`）。URP の版ではなく Unity 側の設定だが、URPDemo で版を変えるたびに確認する。

### Renderer の種類

- **Forward と Forward+ だけ**が対応。Deferred / Deferred+ は Fail Closed（`OmniUniversalInvariants.md`）。
- **2D Renderer** は Radial カメラの Player ビルドで Fail Closed。2D 用 Shader（`Sprite-Lit-Default`）は**変換対象外（exempt）**で、切替後の検証でも標準のまま数える（`RadialSceneMaterialState.Count()` が exempt と比較用マテリアルを数えない。以前は数えてしまい、切替が必ず失敗して巻き戻っていた）。

### Shader 単位の例外

| 対象 | 例外 | 状態 |
| --- | --- | --- |
| Particle Pass（17.6） | `GetParticleVertexPositionInputs` が Radial の頂点フックより前に定義されるため変換されない。深度・選択の Pass でも、フック済みの `GetVertexPositionInputs` へ置き換える | コード契約 |
| `dynamic_branch`（17.6） | `Fog.hlsl`、`UberPost`、`FinalPost`、`BlitHDROverlay`、`HDRDebugView` の5ファイルだけ。Lit 系の Lighting keyword は `multi_compile` のまま。variant の見積りに効く | 確認済み（実ソース） |
| Lit の view direction | 頂点で正規化した方向を補間して使わない。画素ごとに再構成する（反射・parallax・APV の view bias） | コード契約（[RadialLitLightingContract.md](RadialLitLightingContract.md)） |
| ShadowCaster / Meta | 描画カメラ基準の Radial 投影をせず、physical 空間を維持する | コード契約 |
| Sprite / 2D 系 | exempt（上記） | 確認済み |

## URP 17.6（Unity 6000.6.x）

基準の版。規約 `Urp.17_6`、`UrpGraph.17_6`、`Vfx.17_6`。

- パッチ版で中身が変わる: Unity 6.6.3 と 6.6.4 は文字列が 17.6.0 のまま、中身が違う。保証表は指紋で判定するので、6.6.4 へ上げたときは「検査のみ合格」の行が出ていないかを見る。
- 17.6 で増えた機能が golden を変える: Particle Instancing 対応、SSR など。再生成した Lit 系 Shader で差分が出たときは、まず新機能の寄与かを確かめる（[CurrentWork.md](../CurrentWork.md) の UPGRADE-002 / 003）。
- VFX Graph 17.6: 外部化した `.vfxshader` を読み戻す仕組みが無い。パッケージが取り込みのコールバックの中で作るシェーダーを、internal な `VisualEffectResource.onCompileResource`（編集中は `onEarlyGetAuthoringCompileData`）の包みで作り直す。この2つの internal な名前が変わると、パッチ済みのシェーダーが使われないまま Ready と報告し得る。
- 実験的な `VFXBasicCubeOutput` は、17.6 では描画まで届かない（Unity 側の問題。Module の `KnownIssue`）。Unity を更新したら再確認する。
- `universal-config`: 組み込み版は `MAX_VISIBLE_LIGHT_COUNT_DESKTOP` が 256。古いテンプレート由来の埋め込み版（32）を持つプロジェクトでは、ShaderLab の項目が「検査のみ合格」になる（違うファイル `ShaderConfig.cs.hlsl`）。更新器は組み込みの原本と同じ入力でだけ動く。
- Unity 6.6 では `com.unity.entities` が組み込みの 6.6.0 に解決される。

## URP 17.3（Unity 6000.3 系）

状態: **未確認**。Omni の保証範囲に**入っていない**（規約は `Urp.17_6` のみ）。URPDemo の 6.3 系は、6.6 用の Omni が過去のどこまで使えるかを調べる場所で、結果は URPDemo の `Tools/build_matrix.md` に追記する。

版上げ（下げ）の確認項目は、上の「版を横断する事実」の各項目がそのまま当てはまるかである。特に、次の2点は版で形が違う可能性が高い。

- Renderer Feature の型・field（`ScreenSpaceShadows` の `m_Shader`、SSAO の resource）。
- `UniversalRendererResources` の有無と field 名（Camera MotionVectors）。

## URP 17.7 / Unity 7.0（将来）

状態: **未対応（Unity 7000.0.0a8 + URP 17.7.0 で確認、2026-10-13）**。6.6 用の Omni をそのまま使うと、URP Package Samples の材質 66 件のうち 39 件（Lit 36、Particles Unlit 2、固定機能の 3DText 1）が診断表示になり、SSAO も入らない。**その版用の規約と処理を追加する**（既存の `Urp.17_6` は変えない）。範囲は `17.7.0` 以上になるので、`Urp.17_6` には当たらず、保証表の行は無く、検査も通らない前提で始める。追加するときは、下の「版上げの確認表」を先に埋める。

確認できた事実（17.6.0 と 17.7.0 のソースの比較）:

- URP の `Shaders/`・`ShaderLibrary/` のほぼ全ファイルが変わっている。`GetShadowCoord`／`TransformWorldToShadowCoord` は `(…, isSurfaceTypeTransparent, normalWS)` の 3 引数になり、`LitForwardPass.hlsl` では `ShadowCoordInterpolatorAvailable() ? … : …` の三項式の中に入った。`HlslRewrite.FindAssignmentsWithCallNamed` は右辺が呼び出しそのものの代入しか拾わないので `found 0` で止まる。
- `HlslRewriteRules.ApplyAllRadialLightingSpaceRules` の 14 アンカーのうち 8 が外れる（シャドウ座標、`inputData.fogCoord` の廃止、`URP_LIGHT_ACCUM3`、`OUTPUT_SH4` が `SampleProbeSHVertex` へ、など）。SimpleLit・BakedLit・Particles・Terrain・SpeedTree・SSAO（`linearDepth`→`eyeDepth`）も一部外れる。Unlit・DepthOnly・DepthNormals 系はアンカーが通る。
- 実行時 HLSL `Runtime/Sharders/RadialShadowSpace.hlsl` は 1 引数版が前提で、17.7 では `_SURFACE_TYPE_TRANSPARENT` 判定が常に偽になる。fog（`positionCS.w` を eye depth とみなす）も Radial と食い違う。アンカーの更新だけでは済まず、再設計が要る。
- `EnsurePassFileSidecars` は fork を全部まとめて生成するので、Lit が 1 つ失敗すると、アンカーが通る Unlit なども変換できない。
- `optional` の置換（SpeedTree の `GetShadowCoord(vertexInput)`、Terrain の fog）は、アンカーが外れても黙ってスキップされ、契約が崩れたまま通る。17.7 対応では required 化か件数検証が要る。
- Omni は、対応範囲の外の版を `OmniVersionSupport` で検出して警告する（起動時・Omni Manager・切替の直前）。変換は止めない。

## 版上げの確認表

URP / Unity を上げたとき、この順に確認する。結果は、版ごとの節（上）へ「状態」つきで書き戻す。

| # | 確認 | 手段 | 壊れたときの症状 |
| --- | --- | --- | --- |
| 1 | 規約の範囲と指紋 | 変換の保証表（`OmniConversionGate`）、`OmniConversionGateTests` | 「検査のみ合格」「未対応」の表示、変換の拒否 |
| 2 | URP Shader の置換の目印 | `OmniShaderGenerator` のテスト、`OmniScreenSpaceShadowsTests`、`RadialSsaoCompatibilityTests` | 生成の Fail Closed、影・SSAO が標準と違う |
| 3 | Renderer Feature の型・field（SSAO、ScreenSpaceShadows、Camera MotionVectors） | 各 Adapter の `TryValidateContract` | 接続されず、ビルドが止まる |
| 4 | Player ビルドで物体が出る（Forward と Forward+） | URPDemo の `convsssfp`、`convfplus`（新規ユーザーの既定の設定で） | 物体が描かれない（BRG の variant 除去など、エラーなし） |
| 5 | 影・SSAO・反射・接触影が標準と一致 | URPDemo の `convsss`、`convssao`、`convrg`、`convdecal` | 影が消える、ずれる |
| 6 | VFX の取り込みフック | VFX の検査 | パッチが効かないまま Ready と報告 |
| 7 | 生成物の再生成 | 再生成して差分を見る | 古い生成物が残る |
| 8 | 新規ユーザーの手順 | Omni を UPM + デモの `.unitypackage` で入れた検証用プロジェクト（URPDemo 側の Tools） | 製品の配布物でしか出ない不具合 |

新しい変換器のテストも、この表の 2〜5 を、その版の URP に対して通すことを最低限とする。

## この文書の更新規則

- 例外を見つけたら、該当する版の節（版を特定できないときは「版を横断する事実」）へ、症状・原因・対応・**版上げの懸念事項**・確認するテストの順に書く。
- 解決済みの一時メモや否定された仮説は書かない。状態（確認済み / コード契約 / 未確認）を必ず付ける。
- 版を足すときは、`## URP <版>（Unity <版>）` の節を足し、既存の版の節は直さない。
