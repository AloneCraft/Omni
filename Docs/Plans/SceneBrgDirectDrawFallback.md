# Scene BRG の自動「1 つずつ描き」への振り分け（設計、2026-11-03）

## 解決したいこと
- 印（`RadialSceneBatchRendererExclusion`）を付けなくても、Scene BRG（まとめ描き）で描けない Material の物を、自動で 1 つずつ描く経路（native Radial MeshRenderer、対数 Shader は使う）へ回す。
- 実装前の自動除外は、URP 付属の SpeedTree 7／8 の Shader 名の完全一致だけだった（`RadialSceneBatchRendererExclusion.s_SrpBatcherIncompatibleShaderNames`）。SpeedTree 9 の Shader Graph（Fantasy Kingdom の `CustomTree`）のように名前の違うものは、BRG 用の形のコンパイルが失敗していた。
- 経緯: `SPEEDTREE-BRG-001`（`Docs/CurrentWork.md`）。

## 失敗の条件（これで判定する）
- 名前や特定の部品ではなく、「その Material の BRG 用の形（`DOTS_INSTANCING_ON`）が、コンパイルできるか」で判定する。
- 根拠: `CustomTree` の失敗は `Duplicate constant buffer declaration: UnityDOTSInstancing_UserPropertyMetadata`（Pass: ShadowCaster、`DOTS_INSTANCING_ON`）。原因は Omni の `RadialInject.hlsl` と Unity の `SpeedTree8Wind.hlsl`／`SpeedTree9Wind.hlsl` の宣言の重なりで、一覧の名前は変えられない（`20261103-r65c-brg-block-name-result`）。
- コンパイルで判定すれば、SpeedTree 以外の同種の失敗（ほかの Shader の風の部品、Omni の宣言と重なる任意の Shader）も、URP の版が変わっても、名前の表を更新せずに拾える。

## 設計
1. **manifest の entry に「1 つずつ描き」の印を持たせる**（`RadialBrgMaterialManifestEntry`）。
   - 新しい保存項目: `m_DirectDraw`（bool）と `m_DirectDrawReason`（string、コンパイラの最初のエラー行）。
   - `DirectDraw` の entry は sidecar が null でよい。元 Material はそのまま entry に残す。
   - 準備時にDirectDrawと判定したentryはsidecar参照をnullにする。既存entryに参照が残っていても、Scene埋め込み時に外す。失敗したBRG ShaderをPlayerの依存へ追加しない。
   - Editor の manifest から、ビルド時に各 Scene の `RadialBrgSceneManifest` へ entry を埋め込む。Player はロードされた複数 Scene の entry を統合する。`ResourceName` は旧資産の移行名であり、Player への受け渡し経路ではない。
   - `DirectDraw`、理由、依存Hash、sidecar の対応が衝突した Scene は統合を失敗させる。null sidecar の `DirectDraw` entry は有効。
2. **Editor の sidecar 準備で、BRG 用の形をコンパイルして確かめる**（`RadialSceneBrgEditorIntegration.TryEnsureLoadedSceneSidecars` の、sidecar を作った後）。
   - sidecar Material の各 Pass を `DOTS_INSTANCING_ON` で `ShaderUtil.CompilePass` し、`ShaderUtil.GetShaderMessages` に Error があれば `DirectDraw` にする。
   - 結果は `DependencyHash`（既存、元 Material・BRG Shader・基礎 Shader から計算）をキーに使い、変わらない間は再コンパイルしない（`IsEntryCurrent`）。
   - Warning を 1 回だけ出す（Material 名、Shader 名、最初のエラー行）。握りつぶさない。
3. **実行時（Editor の Play と Player 共通）の扱い**（`RadialSceneBatchBackend.Build.cs`）
   - Renderer を評価する前（resident を取得する前）に、その Renderer の全 slot の Material を manifest で引き、1 つでも `DirectDraw` ならその Renderer を所有せず、通常の経路に残す。
   - 1 回だけ Log を出す（`LogNativeExclusionOnce` と同じ形）。
   - `DirectDraw` 判定がなく sidecar も無い Material は、従来どおり Activation を止める（Fail Closed を保つ）。
   - Editor の `IsEligible`（`RadialSceneBrgEditorIntegration.cs`、`OmniLightProbeSpaceValidator.cs`）も同じ判定を使い、候補の数え方を揃える。
4. **既存の名前による除外は残す**（SpeedTree 7／8 の完全一致）。manifest がまだ無いときの速い道として。

## 確かめること（実装の前に、小さな実験で）
- 実験 A: 専用コピーの `CustomTree` の sidecar Material を取り出し、`DOTS_INSTANCING_ON` を有効にして `ShaderUtil.CompilePass` すると、上のエラーが再現するか。
  - 再現しないなら、この設計の判定が使えないので、判定の方法を決め直す（例: 実行時に Unity が出すエラーを使う方法は不可。静的な include の走査へ切り替える）。
- 実験 B: 全 Pass のコンパイルにかかる時間。1 Material あたりと、`fantasy` 全体（Material 数十）。重ければ `DependencyHash` の再利用と、BRG が実際に使う Pass だけ（ForwardLit、ShadowCaster、DepthOnly、DepthNormals）に絞る。

## テスト
- Unit（Runtime）: manifest の `DirectDraw` entry が resolve されず、`IsDirectDraw(source)` が true を返す。シリアライズの往復。
- Unit（Runtime）: `DirectDraw` の Material を持つ Renderer と、通常の Renderer が混在しても、Activation が止まらず、通常のほうだけ resident になる。
- Editor: 重なりを起こす小さな fixture Shader（include 内で `UNITY_DOTS_INSTANCING_START(UserPropertyMetadata)` を宣言）で、sidecar 準備が `DirectDraw` を立てる。重ならない Shader は立てない。
- 回帰: 12 サンプルの受入が、r62 と全段階で同じになる。Omni 本体の EditMode（アセンブリ別）。
- 実描画: SpeedTree（印なし）が、近くと 1e21 で描かれ、影も出る（`20261103-r64e-speedtree` の印を外した版）。

## 範囲外・リスク
- 木が何百本もあると、1 つずつ描きは重くなる。速さは測っていない。重いと分かれば、まとめ描き側で風の値を送る方式（名前を合体する案）を別途検討する（`SPEEDTREE-BRG-001` の決定を参照）。
- `ShaderUtil.CompilePass` は Editor 専用。ビルド時に新しい Material が増えたときの再判断は、ビルド前の sidecar 準備（`OmniBuildShaderClosure`）で同じ判定を通す必要がある（実装の範囲に含める）。
- LOD／ビルボードの切り替え（遠距離）は未確認。

## 実装の順番
1. 実験 A・B（製品コードなし）。
2. manifest の保存項目と `IsDirectDraw`（Runtime）、テスト。
3. Build.cs の振り分けと Editor の `IsEligible` の統一、テスト。
4. Editor の判定（コンパイル確認）と fixture テスト。
5. 新しい候補 Core を書き出し、12 サンプル受入と SpeedTree（印なし）を確認。
