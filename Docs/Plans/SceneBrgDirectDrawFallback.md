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
   - 元の風などの keyword を保持した sidecar に `DOTS_INSTANCING_ON` を有効化し、URP を選択したスコープ内で全 Pass を `ShaderUtil.CompilePass(material, pass, true)` により同期検査する。`true` は完了待ち。`ShaderUtil.GetShaderMessages` に Error があれば `DirectDraw` にする。
   - 検査前後に `ShaderUtil.ClearShaderMessages` を呼ばない。既に失敗した variant は再コンパイルされず、診断だけを消すと失敗を見逃す（段階1の実験Cで確認）。検査不能・生成例外は準備失敗を維持する。
   - 結果は `DependencyHash`（既存、元 Material・BRG Shader・基礎 Shader から計算）をキーに使い、変わらない間は再コンパイルしない（`IsEntryCurrent`）。
   - 生成器 schema は `radial-base-v8-direct-draw-all-passes`。既存 entry は一度再検査する。通常描画へ回した Material も準備用収集に残し、依存変更後は再検査して、再検査に成功した Shader は、ほかの所有条件を満たせば BRG の対象へ戻る。
   - Warning を 1 回だけ出す（Material 名、Shader 名、最初のエラー行）。握りつぶさない。
3. **実行時（Editor の Play と Player 共通）の扱い**（`RadialSceneBatchBackend.Build.cs`）
   - Renderer を評価する前（resident を取得する前）に、その Renderer の全 slot の Material を manifest で引き、1 つでも `DirectDraw` ならその Renderer を所有せず、通常の経路に残す。
   - 1 回だけ Log を出す（`LogNativeExclusionOnce` と同じ形）。
   - `DirectDraw` 判定がなく sidecar も無い Material は、従来どおり Activation を止める（Fail Closed を保つ）。
   - Editor の `IsEligible`（`RadialSceneBrgEditorIntegration.cs`、`OmniLightProbeSpaceValidator.cs`）も同じ判定を使い、候補の数え方を揃える。
4. **既存の名前による除外は残す**（SpeedTree 7／8 の完全一致）。manifest がまだ無いときの速い道として。

## 判定方法の実測と採用条件
- 実験Aで CustomTree の10 Passを検査して指定の重複バッファ宣言エラーを捕捉し、対照のURP Litの11 PassではErrorがなかった。保存済み診断は後続Passにも残るため、この記録だけから各Passの新規エラー件数は断定しない。
- 実験Bは Fantasy の44保存Material中、準備可能な29件で測定した。15件の準備不能は合格に含めない。同一の初期ShaderCacheで全Pass 296呼出し35.986秒、指定4種116呼出し19.584秒だったが、両測定は `Unavailable`、比較全体は `Failed`。準備時間を含まず完全なコールド計測でもないため、性能受入には使わない。診断消去ありの再利用値は失敗検出も失う。
- 実験Cで、診断保持時の初回・再検査はいずれも検出し、診断を消去した後だけ見逃すことを確認。
- ユーザー判断により、全Pass検査とDependencyHash再利用を採用。Pass制限は採用しない。
- 証跡: `TestResults/SampleProjects/20261103-brg-directdraw-stage1-01-result`、`20261103-brg-directdraw-stage1-b01-result`、`20261103-brg-directdraw-stage1-c01-result`。

## テスト
- 段階2の関連検証: `20261103-brg-directdraw-stage2-06-result`。当時のCoreソースを使った隔離プロジェクトで `Omni.Runtime.Tests` 11/11、`Omni.Manager.Tests` 3/3。完全修飾名、コンパイルログ、入力復元結果、当時のCoreとの照合は `stage2-summary.json` を参照。現行構成の全回帰やPlayer受入には拡張しない。
- 当時の診断消去の回帰は `CachedFailure_DiagnosticsSurviveRepeatedChecks_ThenShaderFixRecovers`。キャッシュ済み失敗を2回とも検出し、Shader修正後は成功へ戻ることを確認する。検査対象Pass名は指定4種に含まれない `CompileOnly`。
- 当時の `Preparation_CachesDirectDrawEmbedsNullSidecarAndRecoversAfterShaderChange` は準備処理を通し、null sidecarでの再利用、候補判定、収集の継続、Play検証、Scene埋め込み、依存変更後の復帰を確認する。
- Unit（Runtime）: manifest の `DirectDraw` entry が resolve されず、`IsDirectDraw(source)` が true を返す。シリアライズの往復。
- Unit（Runtime）: `DirectDraw` の Material を持つ Renderer と、通常の Renderer が混在しても、Activation が止まらず、通常のほうだけ resident になる。
- Editor: 同名の `UnityDOTSInstancing_UserPropertyMetadata` 定数バッファを宣言・参照する小さな fixture Shader で、sidecar 準備が `DirectDraw` を立てる。重ならない Shader は立てない。
- 段階3の収集結果（2026-11-04）: 12サンプルについて r62 の実行済み88項目の比較は完了したが、全機能合格ではない。本体Runtimeは191/191。Managerはクラス別分割で269クラス・2536メソッドを照合し、一意3444件のうち3325合格・116失敗・3未確定。通常分とExplicit追加分を分け、無フィルター単一プロセス完走とは同一条件としない。新規DirectDraw回帰3件は別途合格した。リリース受入は未承認であり、正式Coreは置換していない。正本は `TestResults/SampleProjects/20261103-brg-directdraw-stage3-core/stage3-summary.json` と `20261104-brg-stage3-manager04` の結果・coverage・失敗分類。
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


## PlayerでのDirectDraw専用Graphのvariant処理

Shader Graphでは通常RadialとBRGが同じShaderを参照する。DirectDraw entryのsidecar参照をnullにしても、通常描画が使うShader内部のDOTS版は残る。BRGを保つためのKeepAll設定で、その不適合版もPlayerビルドへ入る場合がある。

Build前処理では保存済みmanifestから、DirectDrawのSource Graphであり、非DirectDraw entryのBRG Shaderとして必要とされていないAssetパスだけを求める。そのGraphを公開APIで正規再Importし、依存ハッシュが変われば古い判定でビルドを続けない。Import時は呼出元の`Shader.globalRenderPipeline`を維持する。ここだけURPへ切り替えると、ファイル内容・meta・依存一覧が不変でもGraph自身の依存hashが変わることを3条件で確認した。PassのURP選択はコンパイル検査のscopeで行い、Importのscopeへ混ぜない。Shader列挙時はAssetパスで照合し、そのGraphのDOTS_INSTANCING_ONだけを除外する。通常版、手書きShader、未知Shader、正常BRGが必要とするGraphは残す。通常のShaderコンパイルErrorを成功表示で上書きしない。

診断だけを消すAPIは使わない。DependencyHashとDirectDraw判定を保存した後の正規再Importでビルドが古い失敗programを持ち越さないようにし、同じ不適合版を再検査したときには実際のErrorを再検出できることを要求する。DirectDrawと正常BRGが同じGraphを必要とする混在は一括除外しない。その保護で残る不適合variantの問題は別条件として扱い、正常BRGを落として解決にしない。

限定実験07では通常24・正常control DOTS20を保持して対象DOTS20を除外し、Build Error0、依存hash不変、その後の不適合再検出と全入力復元を確認した。これは少数variantのAssetBundle実験であり、製品のPlayer受入を代替しない。製品実装の限定Main Gateと新候補Player Gateの結果は工程別に記録する。

## 描画証跡と適用範囲

- 表示の追検証（2026-11-04、霧・太陽の修正時点）: 木と影の存在数は標準対Omniの誤差ではない。色差の原因はFullscreen霧Materialの切替漏れだった。FullScreenPassRendererFeature.passMaterialを収集し、太陽のcascadeに必要な物理Boundsも要求する修正を加えた。当時の影・霧あり４条件では、近距離65・100mで1・巨大座標450画素（RGB差>16）の境界残差を記録した。[当時の画像・測定・根拠](../VerificationArtifacts/SceneBrgColor/20261104/README.md)。 2026-11-06 の保存画像の再集計では、当初の Omni 近距離対巨大座標は435画素、候補13の同じ比較は0画素（RGB差>16）。当初と後続候補の標準近距離同士にも628画素の差があり、撮影をまたいだ標準画像の差を単一の修正の効果として扱わない。[再集計の要約と入力画像のハッシュ](../VerificationArtifacts/SceneBrgColor/20261106-450-trace/summary.json)を参照。再集計の入力と結果はローカルの `Docs/VerificationArtifacts/SceneBrgColor/20261106-450-trace/audit.json` に保管する。
- 巨大座標の追検証（2026-11-04）: LODGroupの参照点・sizeへCamera相対のLogical位置・大きさを描画中だけ渡し、Cameraは既存placeholder所有権APIで有限な物理原点を保持する。強制LODやLogical正本の直接上書きは採用しない。修正候補の限定EditMode9/9・PlayMode2/2と全入力復元を確認し、Omni近距離対巨大座標はRGBA全画素一致。標準対Omniは近距離44・100mで1・巨大座標44画素（RGB差>16）の境界差が残る。起動時Time.timeは標準とOmniで異なるため、標準対Omniの残差は別途切り分ける。[固定保存画像・測定](../VerificationArtifacts/SceneBrgColor/20261104-edge13/README.md)。
- 物理影投影を分離した候補では、同じ標準画像を基準に近距離のRGB差>16が44画素から0画素へ減った。[診断28の4条件と差分位置](../VerificationArtifacts/SceneBrgColor/20261104-edge28/README.md)。
- 後続の候補 `3807bf…` では、霧・SSAO・太陽影を維持し、同一プロセス・同時刻で撮影した標準近距離とOmni近距離のRGB差>16は０画素、最大差４、標準100mとの同条件比較は０画素、最大差３だった。Omni近距離と共通 `1e21` はRGBA全画素一致した。木と影の存在は別の非表示対照で確認した。[４条件の画像と限定結果](../VerificationArtifacts/SceneBrgColor/20261106-product-latest-38/README.md)。撮影候補と2026-11-06の照合対象では `RadialLodGroupPresentation.cs` が異なる。照合した７ファイルと差分の内訳は [地形樹木の候補照合](TerrainTreeMaterialDiagnostics.md#2026-11-06-の候補照合) を参照する。画像の適用範囲は撮影時の候補と条件に限る。Terrainの地面にも別の差が残っているため、現行候補の再撮影・Player・全サンプルは未完了。
- 小規模Playerの限定結果（2026-11-05）: 候補 `9847a6e71a34f5e29c6d912857dfe25cb8dd8282eee202d0911d08b5247cf7c0` をUnity6000.6.8f1／URP17.6.0で準備・変換・ビルド・実行し、1シーン失敗0、Build Error0・Warning40、実行時Shader Error0、DirectDraw4件、木3本と影の独立対照、全入力復元を確認。SpeedTree9の限定試験であり7/8・全サンプル・LOD受入とは分ける。[当時の原画像と結果](../VerificationArtifacts/SceneBrgColor/20261105-product-split-01/README.md)。
