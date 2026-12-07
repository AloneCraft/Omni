# Scene BRG が Material の変更に追従しない件(調査)

2026-10-19。調査と実測のみ。製品コードは変更していない。
実験コード: `G:\Unity\6.6\Omni\Assets\Developer\Prototypes\PomSpike\Editor\PomSpikeBrgFollow.cs`(実行: `G:\Unity\6.6\Omni\Tools\Invoke-PomSpike.ps1 -Method PomSpike.Editor.PomSpikeRunner.RunBrgFollowCommandLine`)。結果: `G:\Unity\6.6\Omni\TestResults\PomSpike\20261019-203921\report.txt`。

## 結論(要約)

- **設計どおりの動作で、不具合とは言い切れない。** Scene に保存された MeshRenderer は、元 Material の複製(sidecar、`Assets/Radial/.../<guid>_BRG.mat`)を描く。sidecar は「保存した Material アセット」から作られ、メモリ上の変更(`SetFloat` など)は写されない。ランタイムで値を変える用途には、**ランタイム生成 Renderer を `RadialBatchRendererRegistry.Register` する別の経路**が用意されていて、そちらは毎フレーム同期される。
- ただし**利用者には不具合に見える点がある**: 追従しないとき、警告も失敗も出ない(下の「問題点」)。仕様として残すなら、診断と文書の補強が要る。

## 事実1: コードを読んで確認

`G:\Unity\6.6\Omni\Assets\Omni\Core\` 配下。

- sidecar は元 Material の GUID から決まる `<guid>_BRG.mat`(`Editor\BatchRendering\RadialSceneBrgEditorIntegration.cs` 1354・1803 行付近)。
- 古さの判定は `ComputeDependencyHash`(同 3150 行)。**保存済みアセットの `AssetDatabase.GetAssetDependencyHash`** と生成器の版(`SidecarGeneratorSchema`)と Shader のハッシュから作る。メモリ上の変更はハッシュに入らない。
- ビルド時の Material の解決(`Runtime\BatchRendering\RadialSceneBatchBackend.Build.cs` 127〜165 行): (1) Manifest の sidecar、(2) 実行時の元 Material、(3) **`RadialBatchRendererRegistry` に明示登録された Renderer だけ**ランタイム複製(`RadialBrgRuntimeMaterialCache`)。どれも無ければ「BRG sidecar is missing」で BRG の有効化を中止する。
- ランタイム複製の経路だけ、`UpdateResidentData` が毎フレーム `SyncProperties()`(`CopyMatchingPropertiesFromMaterial`)で元 Material から値を写す(`RadialBrgRuntimeMaterialCache.cs` 51〜60 行、`RadialSceneBatchBackend.Data.cs` 58〜62 行)。コメントに「WashiLightController のように毎フレーム強度を書き換える Provider でも、BRG 描画が生成時点の値に固定されないように」とある。つまり**動的な値は設計上想定されていて、その入口が Register**。
- `RadialBatchRendererRegistry` のコメント: 「Scene に保存された MeshRenderer は backend が自動登録するため、この API は生成物専用」。
- ランタイム複製の条件(`RadialBrgRuntimeMaterialCache.TryResolveShader`): **元 Material の `enableInstancing` が true**、かつ Manifest の中に**同じ Shader の元 Material を持つ entry**があること(つまり同じ Shader の Material が Scene に1つは保存されている)。
- MaterialPropertyBlock: ビルド時に、Omni が配った MPB 以外の外部 MPB があり、Provider 登録も無い Renderer は、BRG の有効化を中止する(`Build.cs` 101〜112 行)。値を渡す正規の入口は `IRadialBatchInstanceDataProvider`(float と Vector4 だけ。Texture は不可)。

## 事実2: 実測(Editor D3D12、PomSpike の平面1枚、Radial M=1000、画像の平均差 0〜255)

基準: Legacy で `_PomMode` を 0 と 2 にしたときの画像差が 14.50。各条件の画像を Legacy の mode 0 / mode 2 と比べた。

| 条件 | 結果 | 追従 |
|---|---|---|
| A. Legacy、メモリ上の `SetFloat` | mode 0 と 2 で差 14.50 | する |
| B. Scene BRG 有効、メモリ上の `SetFloat` だけ(保存しない) | `SetFloat(2)` 後の画像が Legacy の mode 0 と**完全一致**(差 0.00)。mode 0 と 2 の画像の差も 0.00 | **しない** |
| C. BRG 有効、アセットへ保存 → `PrepareLoadedSceneSidecarsForAutomation` | 画像が Legacy の mode 2 と**完全一致**(0.00)。mode 0 へ戻して再保存・再 Prepare でも Legacy mode 0 と一致 | する(保存+sidecar 再生成後) |
| D. ランタイム複製 Material(`enableInstancing=true`)を Renderer に割り当て、`Register` | BRG が有効のまま(`forceRenderingOff=True`、resident 2)、mode 0 → 2 で画像差 14.50、mode 2 は Legacy と一致 | する(毎フレーム同期) |
| D'. 同上、ただし `enableInstancing=false` | BRG の有効化を中止(「submesh 0 のBRG用Materialがありません; registered=True」)。Legacy へ戻る | 描画は BRG でなくなる |
| E. 保存済み Renderer に有効化**後**に `MaterialPropertyBlock`(`_PomMode=2`)を設定 | active=True のまま、画像は Legacy の mode 0 と一致(差 0.00)。ブロックは**黙って無視** | しない |

| F. BRG 有効、アセットを保存(`SaveAssets` + `Refresh`)しただけで Prepare を呼ばない | 10 秒待っても画像は Legacy の mode 0 のまま(差 0.00)。自動では sidecar が作り直されない(バッチ Editor) | **しない** |
| G. BRG 有効化**前**に保存済み Renderer へ `MaterialPropertyBlock`(`_PomMode=2`)を付けておく | BRG は有効(`active=True`)だが、その Renderer は BRG に取り込まれず(`forceRenderingOff=False`)通常描画のまま。画像は Legacy の mode 2 と一致 | MPB は効く(BRG の対象外になる) |

B・E はどちらもエラーや警告を出さない。G は E と違い、有効化前に MPB が付いていた Renderer を BRG が通常描画に残すので、MPB が効く(コードの読み(101〜112 行で有効化を中止)とは異なり、観測では有効化は中止されず、その Renderer だけ外れた。理由は未確認)。

## 判断

- **仕様か不具合か:** コード・コメント・既存文書(`G:\Unity\6.6\Omni\DevelopmentDocs\Plans\AsteriaBlenderKit.md` 147 行「BRG の sidecar は材質の変更に追従しない」)から、保存済み Renderer の固定は**意図した設計**(推測を含む。設計者の意図を明記した文書は見つけていない)。動的値の入口(Register)も実装・実測で成立している。
- **問題点(不具合として扱える部分):**
  1. B と E が**無言**で効かない。Editor で値を触ると画面が変わらず、原因が分からない。実際に今回のスパイクで偽の測定結果(被覆 0.1%)を出し、原因の特定に時間を取られた。
  2. 保存済み Renderer では、アセットを保存しても **sidecar の再生成を明示的に呼ぶまで**(Manager の Scene BRG タブ、または Prepare)反映されない(F: バッチ Editor で保存・Refresh のあと 10 秒待っても自動では反映されなかった)。GUI の Editor では `projectChanged` の購読がある(`OnProjectChanged`)ので動きが違う可能性があるが、GUI は未確認。
  2b. 同じ MPB でも、BRG の有効化前に付いていれば効き(G)、有効化後に付けると黙って無視される(E)。順序で結果が変わる。
  3. ランタイム複製は `enableInstancing=true` と Manifest 内の同 Shader entry が必要で、満たさないと BRG 全体の有効化が止まる。エラー文にヒントはあるが、`enableInstancing` の指摘は無い(D')。

## 推奨

1. **仕様として残す**(動的値は Register 経路、Scene の保存値は固定)。変更検知と sidecar の自動再同期は、依存ハッシュ・生成・Refresh が絡み、他セッションの BRG 作業と衝突しやすいので、今は推奨しない。
2. 診断を足す(低リスク): (a) Editor で BRG 有効時に、保存済み Renderer の Material がメモリ上で変更されたら(Dirty かつ sidecar と値が違う)警告を1回出す、(b) 有効化後に外部 MPB が付いたら警告、(c) D' のエラー文に `enableInstancing` を加える。
3. 文書を足す: `DevelopmentDocs\Architecture.md` か `DevelopmentDocs\RadialGenerator.md` に、本書の表(経路ごとの追従)と「動的値は Register、またはランタイム複製+同期」を追記する。

## Moon.unity(POM)への示唆

- 層数など**固定の値**は、Cell の Material へ保存した値でよい(sidecar が正本になる)。
- **ランタイムで変える値**(視線による層数など)は、(a) 層数をシェーダー内で視線から決める(Material の値を変えない。本スパイクの `PomTrace` は、`_PomSteps` を最大値として視線で減らしている)、(b) ランタイム複製+Register、(c) `IRadialBatchInstanceDataProvider` で float を渡す(sidecar Shader のインスタンス属性対応は**未検証**)のいずれか。最も単純なのは (a)。
- 仮説(未検証): 層数を UnityPerMaterial の外のグローバル変数(`Shader.SetGlobalFloat`)にすれば、BRG でも Legacy でも同じ値が届く。ただし Omni の sidecar 生成が CBUFFER の外の変数をどう扱うかは未確認。

## 限界

- 画像1枚(平らな地面)の測定。Lit(PBR・影)、複数 Renderer、Play Mode、Player は未測定。
- Editor の自動再生成(`projectChanged` → sidecar)は、バッチ Editor で「保存だけ」(F)を測った。GUI の Editor では測っていない。
- MPB を有効化前に付けた場合(G)は、Renderer が BRG に取り込まれず通常描画に残ると観測した。その理由(コードの読みとの食い違い)は未確認。
- Radial 有無による差は測っていない(M=1000 のみ)。BRG 追従の機構自体は Radial と独立と見ているが、確認していない。
