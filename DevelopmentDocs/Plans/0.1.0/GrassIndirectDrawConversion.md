# Grass 間接描画の正規変換への統合

## 背景

SampleProjects の Grass は通常の Renderer ではなく、独自の CPU 選択・Compute 遮蔽・DrawMeshInstancedIndirect を使う。標準対Omniの欠落を解消し、版別の全対象受入へ戻るための設計作業。近距離の隔離修正は成立したが、製品統合は未実装である。

## 現状の観察

- `OmniMaterialShaderSwitchService.CollectLoadedSceneMaterials` は登録済み `OmniExternalMaterialSources` を列挙するが、Grass の ScriptableObject が持つMaterialの自動登録はない。実Sceneで登録前の欠落と登録後の列挙を観測済み。
  [収集・未対応診断の観測01](../../VerificationArtifacts/GrassIndirect/20261105-material-contract01/comparison.json)は候補Coreと入力を固定し、登録解除と入力復元も記録した。描画や製品受入は未実行。
  [Scene登録観測29](../../VerificationArtifacts/GrassIndirect/20261106-registry-binding29/comparison.json)では有効・無効のsource、登録・解除と変更・追加sourceの拒否を確認し、対象ファイルを復元した。候補Core `3807bf…` の隔離観測で、描画とPlayerの受入は含まない。
  [環境識別の観測32](../../VerificationArtifacts/GrassIndirect/20261106-urp-parity32/comparison.json)と[試験用profileでの登録観測33](../../VerificationArtifacts/GrassIndirect/20261106-native-registration33/comparison.json)は、同じURP内容の照合、登録・解除と拒否条件を記録する。製品profileの認定や描画・Playerの受入ではない。
- `OmniShaderPatcher` の `UnsupportedNoHookCallSite` は、URPでも既存マクロの呼出しがないPassを拒否する。Grassはworld位置を自前で構成して `mul(UNITY_MATRIX_VP, ...)` へ渡す。普通のobject頂点を受け取る関数へそのまま置換できない。
- 標準とOmniのView・Projection・GPU VP・Culling・6平面、CPU active9/visible5、対象5チャンクの位置・Bounds・生成数は一致した。Compute後の描画数だけ647,100から26,423へ減る。
- 元のComputeは通常投影のchunkDepthと、写像された `_CameraDepthTexture` を同じraw深度と仮定して比較する。[頂点写像だけの過去の直接変更06・07](../../VerificationArtifacts/GrassIndirect/20261105-direct-clip06-07/README.md)では草約1,959画素、影0のままで、初期化を30描画フレームまで増やしても欠落が残り製品修正として採用しなかった。後続の観測は以下に記す。
- [標準描画の基準05](../../VerificationArtifacts/GrassIndirect/20261105-native-baseline05/README.md)は草・影それぞれの非表示対照を持つ単一Sceneの観測であり、対数変換後や全対象の合格ではない。候補と入力の識別情報および代表画像を保存し、残りの原画像と生データは元Runに保持する。
- 同一プロセスで、Forward写像を保持したままsceneDepthを逆写像して通常投影のraw深度へ戻すと、Compute出力が642,196へ回復した。草151,396画素、影23,020画素、反復・非表示復帰・元Shader復帰は各差16超0。遮蔽条件、物理raw深度bias、影・霧を保持した。
- 正本の生データは `DevelopmentDocs/VerificationArtifacts/GrassIndirect/20261105-culling-observation08` と `20261105-depth-input11`。標準参考は別プロセス・別時刻であり、厳密な色一致を証明していない。
- 明示的なnative生成/破棄hookで256組のMaterial/Computeを登録し、重複拒否と一時登録の二重Disposeを確認した。既存DrawTransform.TryCreateを使うアンカー経路で草151,395画素・影23,021画素。合成1e21の相対packetとGPU RGBが一致した（20261105-resource-anchor12）。これは実Scene移動やPhysicsの成功ではない。
- 実Sceneの共通移動を検証するときは、Cameraと描画所有者が同じLogicalオフセットの対象であることを事前検査し、実際のraw座標を記録する。一部の所有者だけの移動から巨大座標の対応可否を判断しない。
- 実Scene全7ルートへ同じ1e21を加えた試験16では、Camera raw X=1000000000000000003112、所有者=1000000000000000004096を確認した。通常のUnity Camera入力はplaceholder(0,0,0)を読み、2チャンク/GPU322,851を選んで近距離と170,424画素異なる。既存DrawTransformで求めた所有者からCameraへのLogical差とnative初期フレームを使うCamera入力では5チャンク/GPU642,196へ戻り、近距離と巨大座標の全RGBが一致した。草152,512・影24,493、巨大座標/近距離の復帰とraw復元も成功した（20261105-actual-huge16）。時刻固定の描画であり、Physics/入力/巨大座標からの初回生成は未検証。

## 過去設計から引き継ぐ仕様

物理Camera/影とmapped raster/depthの分離、Camera Component単位のpacket所有権、履歴と復元を維持する。物理影と画面投影の代表観測は[製品4条件の証跡](../../VerificationArtifacts/SceneBrgColor/20261105-product-split-01/README.md)、Camera単位の状態は[共通不変条件](../../OmniUniversalInvariants.md)を参照する。`SceneBrgDirectDrawFallback.md` のDirectDrawはBRG登録を避ける判断であり、任意のComputeやShaderを自動で正しくする判断にはしない。外部描画は `ExternalDrawPaths.Register` に参加し、独自の共有Camera packet writerを追加しない。

## 目的

Materialの発見、Shader/Computeの正規生成、実行時のデータ配布、保存/復元を一つの対応契約として成立させる。元コーパスと第三者の作業コピーを変更せず、変換先または隔離コピーで検証する。既存の登録APIと未対応時の停止を維持する。

## 非目的

任意の第三者C#/Computeを名前だけで安全に変換できるとは扱わない。BRGへの強制移行、影や遮蔽の無効化、bias固定、再試行や待機延長による症状隠しを行わない。GPU数の近似や一つの近距離画像で全環境を合格にしない。

## 提案設計

1. Editorの外部資産アダプターは、実際のコンポーネント型、SerializedObjectのプロパティ、元Shader/Compute/C#の実体を検証してMaterialと依存関係を返す。既存 `IOmniExternalMaterialSource` は維持する。名前の一致だけでは対応と判定しない。通常の切替だけでなくScan、診断、再検査、Revertも同じ集合を扱う。
2. 生成器は元資産を保存してから独立したShader/HLSL/Compute forkを作り、参照を明示的に置換する。既存のShaderLab/include graph/HLSL island parserを再利用する。Forwardのworld位置を正規のRadial経路へ送り、物理ShadowCasterと物理照明入力を保持する。生成済みforkだけの直接修正を最終成果としない。
3. Computeの対応は「通常深度が必要な利用者」への明示的な変換として実装する。mapped scene raw → mapped view/radius → inverse radial map → physical eye depth → native GPU raw depth。元の遮蔽条件とnative biasを保持する。既存のDepth/Fog/SSAOが使うmapped深度を全体で置き換えない。
4. Runtimeは描画資産と所有するLogicalアンカー、Compute、Cameraの対応を明示する。登録/破棄/Domain Reloadで古い資源を残さない。現在の診断は専用コピーのnativeコード内からMaterial/Computeへ直接結合しており、この観測用hookをそのまま配布しない。実装前に、生成される明示的な資源hookと既存Camera packetの読み取り連携を小さいfixtureで成立させる。private reflectionや全Material/Computeの曖昧な名前探索を製品の正本にしない。
5. huge Logical位置は、native float worldを絶対Logical座標として扱わず、所有者アンカーからの有限差とLogical正本を合成する。`DrawTransform.TryCreate` と既存のGPU frame/transform書込みを再利用できるかを先に確認する。単にworldをCamera_OriginRelativeへ足した近距離用prototypeを巨大座標の実装として採用しない。
6. Camera、深度テクスチャ、曲線、投影Z行の世代を一致させる。別Cameraや別フレームの値を黙って流用しない。無効化・標準復帰・Scene破棄で全参照を解放する。複数Camera、Observer、任意投影を近距離の結果から対応済みにしない。
7. 版別変換器は独立したsource/profileとfingerprintを維持し、旧版を凍結できるようにする。保守するUnity/URPの全組合せは別途未確定であり、17.6/17.7だけの観測を一般化しない。

### 次の局所実装単位

- Runtime bridgeは既存Core公開API（ExternalDrawPaths、RenderPose、DrawTransform）を使う生成C#として構成する。Vendorのprivateフィールドを探索せず、生成/破棄の明示hookからMaterial/Compute/所有者を受け取る。新しいCore公開APIや独自packet writerを先に増やさない。
- 対応を確認したsource実体の版別fingerprintからだけ、Shader/HLSL、Compute、runtime bridgeと必要なsource hookを生成する。元コーパスは保持し、変換先の変更ファイル・原本hash・生成物hash・復元用原本をmanifestに記録する。source手動変更や不明なABIへ無条件で上書きしない。
- 初期nativeフレーム、Logical所有者、Camera、深度/投影packetの対応をデータとして保持する。試験16のCamera入力補正は通常のCamera表示値へ頼らない実装の根拠になる。rotated/scaled owner、複数Camera、active Physics、巨大座標からの初回生成を確認するまでは、その条件を成功と扱わない。
- 生成器では、診断/記録専用のGPU readback、合成オフセット切替、画像撮影コードをRuntimeへ持ち込まない。Material列挙だけでComputeやC#の未対応を隠さず、準備と復元を一つの対応契約へ繋ぐ。

## 影響範囲

### 現在の局所実装と次の接続境界

`Tools/NativeDrawAdapters/Grass` に、Unity非依存の計画器、版別source fingerprintとRuntime/HLSLテンプレート、生成/復元コマンドを実装した。観測用のreadback・合成座標切替・撮影コードは生成Runtimeへ含めない。既知17ファイルの実体と一意なhookを照合する局所方式で、一般のC#/HLSL解析への対応範囲を広げない。

制御21件は合格した。専用コピーのUnity6000.6.8f1/URP17.6.0/D3D12では11ファイルの生成とimport、全2 Pass、4 Compute kernel、Settings/Material各1件の参照変更、manifestによる25ファイルの原本復元を確認した。sourceと専用コピー全入力も復元済み。初回はUnity JsonUtilityのnull→空文字列による所有権検査で停止し、その差の正規化と回帰を加えた再実行で成功した。正本の証跡は `../VerificationArtifacts/GrassIndirect/20261105-canonical-generation20`。

警告比較ではnative8件/生成後9件を確認し、新規のCameraEyeSample警告1件をCoreの明示的なゼロsample初期化で解消した。局所変数への置換と全sampleのゼロ初期化は効かず不採用。実候補3807で全2 Passは元と同じ8件・新規0となり、主観/通常/恒等の3モードと2視点入力の全9 GPU値が元と一致した。Current-Coreの証跡は `../VerificationArtifacts/GrassIndirect/20261106-eye-sample24`。生成Runtimeの描画・Player・通常Manager入口は未検証。6000.7のsource/profile生成を同じ6000.6参照でコンパイルした結果を、6000.7環境の合格へ広げない。

通常入口への接続では、Shaderだけを返す既存の生成APIに加えて、SettingsのCompute参照・source hook・manifestの復元を同じライフサイクルへ結ぶ必要がある。ConverterはManagerへ逆参照しない。既存の `Converter/AssemblyInfo.cs` は `Omni.Manager` へinternal公開しているため、必要なEditor内の後処理はinternalな登録境界で構成できる。Runtimeの公開APIは増やさない。Material自体のshader復元は既存mapping storeと二重所有せず、既存の復元処理に揃える。限定Revertでは、同じfamilyに変換済みMaterialが残る間に共用fork/source hookを削除しない。失敗・dry-run・ユーザー編集の検査をMaterial変更前に行う。この接続はまだ未実装。

source 認証では、導入済み manifest の一部 source が原本に戻っていても受理する欠陥、および別の source root の manifest を受理する欠陥を制御試験で再現した。現在は導入済みの変更箇所の生成後 hash、source root と fingerprint の対応を照合する。2026-11-06 の32件の局所制御は成功したが、生成物・参照全体の検査や通常 Manager 入口、描画・Player の受入は含まない。[修正前後の制御結果](../../VerificationArtifacts/GrassIndirect/20261106-source-identity-restore/after.json)と同ディレクトリの入力 hash を保存した。[復旧 ZIP](../../VerificationArtifacts/GrassIndirect/NativeDrawArchive/NativeDraw.zip) を元の実行場所 `Artifacts/NativeDraw/` に展開すると、次の記録と実行入力を参照できる。対象の実行は `Artifacts/NativeDraw/20261106-identity-partial-red-01`、`20261106-identity-wrong-root-red-01`、`20261106-identity-roots-green-01`。

同日、明示的な Editor source binding に、manifest に記録済みの生成物と参照資産を読み取り専用で照合する処理を追加した。生成物の欠落・編集と参照資産の編集は、利用者の変更を維持して拒否する。局所34件成功（BGO task `10ee01b05c7a494db7aca124ff61c518`）、保存済み Unity 参照による独立コンパイル成功（`944963ea225a4084b49975ac4404155c`）。[局所結果](../../VerificationArtifacts/GrassIndirect/20261106-source-identity-restore/installed-after.json)。実 Editor の実行、未記録の参照、通常入口との統合、生成物の実描画は未検証である。

欠落・編集を元の生成後内容へ戻した場合は、検査が再び成功することも確認した（34件、`58710b64300842e7826f27babd1b7eed`）。[復帰を含む局所結果](../../VerificationArtifacts/GrassIndirect/20261106-source-identity-restore/installed-recovery-after.json)。検査自体は資産を変更しない。

計画 CLI が既知ファイルだけを読むため未知 source を見逃す問題を再現し、Editor と CLI で同じ source 列挙を使うよう変更した。拡張子の異なる C#、Shader include、assembly 定義等を含む未知の対象を計画前に拒否する。局所36件（`7a7bb94cbd004bfca484dd22be70cd70`）、実 CLI の既知入力・未知 source・不正 path（`a747a3d299004275aa4ac8a3c6d0269d`）、保存済み Editor 参照の独立コンパイル（`12f956e5d24c4075a94510119b5f7830`）は成功した。[結果](../../VerificationArtifacts/GrassIndirect/20261106-source-inventory/after.json)。これは通常 Manager への自動接続や実 Editor・Player の受入ではない。

CLI の manifest 書込みは同一ディレクトリーへの新規 staging と flush 後の置換に変更した。置換前の例外時に旧 manifest を保持し、新規作成の競合で他者のファイルを上書きしないことを確認した。局所38件（`706efebb1e0741f285d45b6d85794e4e`）と実 CLI の計画・適用・復元・再適用・再復元（`d4652b688d0e4634866347b082ea2987`）は成功した。[結果](../../VerificationArtifacts/GrassIndirect/20261106-atomic-manifest/cli-roundtrip.json)。プロセスが資産更新中に強制終了した場合の自動復旧や Unity による参照変更の検証ではない。

Core 配布対象に存在しなかった Grass の Editor 専用部品と両 profile のデータを、専用候補として `TestResults/SampleProjects/20261106-grass-core-stage-01` に準備した。保存済み Unity 参照による独立コンパイル（`835d1fbfc3f74f2ca90098ee85951475`）と、実配布 collector を使った隔離 package の16ファイル照合（`eae7b9a4c12d47beb47df9218fa64631`）は成功した。候補は自動登録しない。Core への配置試行（`1badf61a7a234dcc9181fafd32a37f00`）は、通常ユーザー側の Unity プロセスが動作中のためファイル変更前に停止した。対象プロセスの終了や Editor 操作は行っていない。その時点では Core 配置に至らず、後述の stage-04 を別途配置した。

ロード済み Scene の Grass controller から実スクリプトのパスを検査して source root を収集し、全 root の検証後に供給元を一括登録・解除する候補を `Tools/NativeDrawAdapters/Grass/Editor/GrassSceneProviderBatch.cs` に追加した。複数 root では別 root の同型 controller を誤認しない。登録失敗時には先に登録した供給元を解除する。実 Scene の登録・拒否・解除を確認する probe も拡張したが、実行はまだ `NotRun`。保存済み Unity 参照の独立コンパイルは成功（`7146a37824cd4a508f4fea2b8e4f66f5`）。この候補を含む stage-02 の17ファイルは独立コンパイル（`913a2a8ccb4a4713b6b8759605c15d24`）と配布 collector の検査（`177a51fa4f904897a2ac4062f168c806`）を通った。この時点では通常 Manager からの呼出しは未実施で、stage-01 は source が更新されているため再利用しない。

その後、Scene の Settings・Material・Compute の対応を検査する候補と、生成 Compute への参照切替候補を追加した。未保存編集、既存所有権、同一 asset を共有する複数 Settings は事前に拒否し、変更前 journal と manifest 保存を使う。制御用の代替オブジェクトでは保存失敗時の journal 保持を含む検査が成功した（`b9031352c6454b5abc27dab2597779c6`）。これは Unity 実環境の動作や障害時の自動回復を示さない。現在の source は stage-02 作成後に変更されており、stage-02 を現行候補として配置しない。Manager への接続、実 Unity での参照切替と復元、描画と Player の受入は未実施。

18ファイルを `20261106-grass-core-stage-03` として専用領域に準備し、保存済み Unity 参照による型検査（`a4cc5df2225042a0ab92349889df22f8`）と実配布 collector のファイル・hash 照合（`16df2b6bbdcf4729b50957af6c560d48`）が成功した。その後、複数設定の後続ファイルが読めない場合に先行設定だけが変更され得る境界を修正したため、stage-03 も現在の source より古い。全設定ファイルの事前読取りと変更検出を追加し、欠落ファイルによる部分変更を防ぐ制御試験は成功した（`8a9160eff4bb44d080ef6bbeaf34dab2`）。これらは公式 Core export や Unity import の成功ではない。これらの確認は後述の stage-04 で行った。

事前検査後の他者編集を上書きせず journal を保持する制御も成功した（`566cf8939d5f43d68a19f508441149fc`）。修正後の18ファイルを `20261106-grass-core-stage-04` に用意し、保存済み Unity 参照の型検査（`958e90158fc94d04a8231e8a2180d802`）と collector 照合（`d3026c9f077f4f7db1e9f63d183af0d9`）が成功した。

その後の変更を含む現在の Core 配下 Grass subtree を、現行の配布 collector と書出し処理で直接検査した。29 ファイルの内容・必要な metadata・隠しデータの扱いは一致した（`dd78722806244bd0ad4a65406153093f`、`TestResults/SampleProjects/20261106-grass-current-collector-01/result.json`）。これは部分収集の検査であり、Core 全体の正式 export、clean import、実行時の受入ではない。

ユーザーの Unity 起動・終了許可後、Editor が動作していないことと stage/source hash を確認し、stage-04 の Editor 部品18ファイルを Core ソースへ配置した（`d61d69635b334a6199906d80598c8054`）。Unity Hub の補助サービスは維持した。自動登録は無効で、通常 Manager の生成・参照変更・復元への接続、Unity import・コンパイル、実描画、Player と正式 Core export は未実施。

Core 側に配布 source profile の読取・検証と、一括登録へその fingerprint を渡す境界を追加した。現行 profile の17項目との一致、不明 profile・不正な schema／パス／hash／重複キーの拒否は .NET 制御試験で成功（`eb47ef5ab55e431dbd0e1c1de558306d`）、保存済み Unity 参照の型検査も成功した（`cd07064c14154389bcff04abb2a7df9c`）。これは環境の受入判定でも Unity 上の動作確認でもない。追加後の Core は stage-04 の配置時 hash と異なり、正式な Core export と受入は改めて必要。

配布 fingerprint・テンプレートと実 source を使い、環境選択後に副作用なしの生成計画を作る処理を Core に追加した。制御試験では実 6.6.8 Grass の17入力を変更せず計画し、未認定環境、異なる Editor、不正な profile ID、変更済み source を拒否した（`c778eb0d591e43d0a3e3fd6cffe58324`）。Editor 側には現在ロードされた Unity・URP の実体を観測して同じ処理へ渡す入口を追加し、保存済み Unity 参照で型検査した（`93819a1ac30c480490826ae2e9e4d2c8`）。試験で与えた仮の環境認定は製品の受入認定ではない。通常 Manager、保存・適用・復元、Unity 実行と描画は未接続または未実施。

Core の計画適用では、生成ファイルの最初の書込み前に原本と作成予定ディレクトリーの記録を永続化できる境界を追加した。manifest の先行保存、適用後の更新、内容照合後の復元と状態保存は実 source のコピーで制御試験が成功し（`f00c378179ce459783cf766de2e6bc79`）、保存済み Unity 参照の型検査も成功した（`7066497651814f17b0e503ea1c597d01`）。適用前記録からの復元と保存失敗時の無変更も確認した（`8e428c05a8c445dea3548ff8776f4e17`）。さらに専用コピーの制御用子プロセスを最初の asset 書込み直後に強制終了し、先行記録から原本と生成ディレクトリーを復元できた（`ef687306200e4de684478f754061c127`）。これは Unity の終了や書込み途中の全障害点を実証するものではない。Unity JsonUtility による manifest の往復、import 後の metadata 捕捉、通常 Manager との連携と Unity 強制終了からの回復は未検証。

追加試験では、所有子プロセスを１件目と３件目の書込み後にそれぞれ終了した。３件目までに原本の変更と新規生成の両方が含まれることを検査し、どちらも先行 manifest から元 source と生成ディレクトリーを復元した（`35d66a3555524f5893fb205dfa8278e7`）。対象は .NET 制御プロセスであり、Unity・import 後・ファイル書込み途中の停止を代替しない。

import 後の全生成 asset・作成ディレクトリーの metadata が存在し、記録済み asset が変更されていないことを確認してから、metadata を manifest に捕捉する処理を追加した。模擬 metadata の欠落時停止、捕捉・復元、捕捉後の編集を上書きしない停止は専用コピーで成功した（`ea222d950712406f8c09e43aab59d374`）。Unity `JsonUtility` による保存・読取の入口も加え、保存済み Unity 参照の型検査は成功した（`865361e61a924d84af4163ea7379fb1e`）。実 Unity import、JsonUtility の実行時往復、metadata 書込み中断時の回復、通常 Manager への接続は未検証。

Compute 参照変更を同じ manifest の復元契約へ接続した。各 Settings 変更前に journal を保存し、manifest の一致確認と atomic 更新後に journal を解放する。実 source コピーと Unity API の代替物を使う試験では、参照の記録・復元と、途中で manifest が編集された場合の上書き拒否・journal 保持が成功した（`c39fcffe689b419895ae8e469ac4442a`）。保存済み Unity 参照の型検査も成功した（`a5477b84844f4b3992e56eb438c315b0`）。実 Unity の SerializedObject 保存、異常終了後の journal 自動回復、通常 Manager による呼出しは未検証。

生成書込みを AssetDatabase の一括編集にまとめ、import 後の metadata 捕捉を別工程とする入口を追加した。開始前にコンパイル中・更新中・Play 移行中を拒否し、適用失敗時も一括編集を終了する。後続工程は idle に加えて呼出し側の明示的なコンパイル成功検査を要求する。代替 API で順序、失敗時の終了と検査失敗時の停止を確認し（`f7b8708ad1ed42c3b05bddb58dab4a8f`）、保存済み Unity 参照の型検査も成功した（`06ad8cb6126a4bdc931d3c47cb2761be`）。実際のコンパイル成功証拠を検査する呼出し側、domain reload を越えた再開、実 Unity import と通常 Manager の統合は未実装・未検証。

一括編集の解除前に Unity log の位置とそれまでの hash を対象 manifest の初期生成内容に結び付けて保存し、その後の `Tundra build success` が最後の `error CS` より後にあることを検査する処理を追加した。古い成功、ログの置換・切詰め、未完行、別 manifest や別 log の拒否は制御試験で確認した（`1cf6410f526b44ed81e7778762a143f4`、`614ee68fc5cf4625b7e9ee8f0916efb6`）。別アセンブリだけの成功を Grass の成功と混同しないため、後続には生成アセンブリの確認も要求する。順序と拒否の代替 API 試験（`5a7c0e9ed28c448ea95ef2b46f02367c`）および Unity 参照型検査（`8aca1069924747c0ada35e39b7d786e6`）は成功した。生成アセンブリの具体的な照合は後述する。実 Unity log と JsonUtility の動作、domain reload 後の再開は未検証。

後続で metadata や Compute 参照を manifest に追記しても再確認できるよう、checkpoint は初期生成内容と所有ディレクトリーを維持したまま追加を許す。初期生成内容や所有ディレクトリーの変更は拒否する。metadata 捕捉済みなら、同じ import 後処理の再実行で捕捉を重複しない。制御試験（`8dd840ea348e4188a9cfa0c4d25a05d2`、`05815d39eb7441dd850e9dfc04ede1ec`）と Manager 全体の保存済み Unity 参照コンパイル（`c26b92b399db40168aa46b77611b666b`）が成功した。実 Editor の domain reload・JsonUtility での再開は未実施。

生成する GrassInstancer、Controller、DrawResources の C# 本文から各識別値を計算してコンパイル時定数に埋め込み、manifest の生成内容・現ファイル・ロード済み型の３者を照合する処理を後続工程に追加した。合成アセンブリで一致・旧版・欠落・重複の拒否を確認し（`64507a5eb78e44f99cea6b865f84f779`）、実サンプルから生成した C# の保存済み Unity 参照コンパイル（`f8367666372d42f2a71b486ac111a980`）と、その成果物の３定数の metadata 照合（`81680ffe285a4c8ebb544fc74c1fc0d3`）は成功した。Unity Editor が実際にロードしたアセンブリ・domain reload・通常 Manager 操作は未検証で、旧 marker なし manifest はこの検査を通らない。

Grass の検証済み生成 Shader を既存 Material 変換・復元台帳へ渡すため、Material 単位の外部 Shader 対応登録を追加した。同じ元 Shader を使う未登録 Material には波及せず、元 Shader の変更時は拒否する。所有済みの生成物・Settings を検証してから登録し、解除時に Material 供給と対応先の両方を解除する。代替オブジェクト試験では対象限定・重複拒否・解除（`186a798ebbf24d3ebfad18adb41a793b`）と一括登録の選択・解除（`dc6f80eb704640dabac3f46dd32aa8ab`）が成功した。現行 Converter 全体（`460bd6dd210b480a971418b5e6388604`）と、それを参照する Manager 全体（`b2bcd0e5e9ee496aaf05a47cc247c190`）の保存済み Unity 6.6.8 参照コンパイルは成功した。最初の Manager 試行（`6a22ed7fba784f16bc9b894ce96623c8`）は旧保存環境に現行の版別変換参照がないため失敗し、現行インターフェースを別途コンパイルして再試験した。実 Unity の Material 保存・復元、Shader import と通常 Manager の起動導線は未検証。

登録後に Material の Shader が想定外へ変更された場合、通常の診断 Shader 適用へ進まず Material 変更前の hard issue とする。変換済み Shader での再走査は許容する。登録簿の制御試験（`2786b85bec54411b95360e624a3d593f`）、変更後 Converter（`8411e80ad12a4eb8ba9af6d95f7e572f`）とそれを参照する Manager（`1954bda871d04b3f926fd9a0e702fe1f`）の保存済み Unity 参照コンパイルが成功した。実 Unity での hard issue と復元台帳の検証は未実施。

Scene 内の Grass source root を登録なしで列挙する入口と、生成開始・import 後の確認・Compute 参照更新・Material/Shader 登録をつなぐ内部 workflow を追加した。異なる環境や元 Shader/Compute の不一致は後続の参照変更前に止める。制御試験では検出の副作用なし（`78e3dc190a4a4cc4a6333a8e932dff68`）、生成前条件・再開順序・登録所有期間（`62c3edf0887a4e84afee43e2e86a7762`）が成功し、Manager 全体の保存済み Unity 参照コンパイル（`14ae918e5b244b26baeceb966cdc83d2`）も成功した。現在の生成型名は root 間で共通のため、複数 root の同時適用は型衝突を避けて変更前に拒否する。これは製品受入前に解決または対象外根拠を合意すべき制限である。通常 Manager の UI・domain reload 後の呼出し、実 Unity での登録・描画・復元は未実装または未検証。

Compute 参照更新では、指定された生成先が今回の manifest に記録された新規 Compute であることを、Settings の書換え前に検証する。従来は別の永続 Compute が指定されても受け入れることを制御試験で再現した（`12967541abe048219bab60cf85d4835a`）。修正後の未所有・既存資産の拒否、通常更新、重複排除、復元 journal の制御（`46978a05e8404fcd8e91d6eede729685`）、実生成計画と manifest の結合制御（`3cc74609d59b4ce2a1b30bbdbb17592f`）、Manager 全体の保存済み Unity 参照コンパイル（`90efc576c82a43e3aab8707af5ae2703`）は成功した。Unity Editor の実 import と描画は未実施である。

再開時、生成 Shader が存在しなくても Compute 更新が呼ばれる問題を制御試験で再現した（`2e78057a9cfe416aac23cdf953a0e660`）。現在は Compute 更新より先に、生成 Shader の manifest 所有権と元・生成 Shader の永続実体を確認する。欠落、非永続、未所有の場合に Compute 更新前で停止する制御（`84084149967f4e3d977eeb3e65295a7f`）と Manager の保存済み Unity 参照コンパイル（`bcc85313716a41b8aad048ff8cd3dec0`）が成功した。実 Editor の import・再開は未検証である。

再開時の登録失敗が Compute 更新後に起きる順序も制御試験で再現した（`9fadd27d3d084944a3c20b20d8af8fd4`）。登録を先に確保し、Compute 更新に失敗した場合は登録を解除する。失敗注入を含む順序・解除の制御（`11858eafda0f4c0f9b59fe74a5a0e9af`）と Manager の保存済み Unity 参照コンパイル（`0624f8b640aa41ec951bb7f020cc7a80`）が成功した。Compute 更新の途中失敗で残る journal は従来どおり保持し、無条件に復元済みと扱わない。実 Editor での同期コールバックや domain reload は未検証。

コンパイル checkpoint 作成後に URP 内容が変わっても再開できる問題を制御試験で再現した（`bf6aca182532479a851703a71c51fa0e`）。checkpoint に Editor 版、URP 版、URP 内容 SHA-256 を保存し、再開前に現在値と照合する。版・内容変更の拒否と既存の manifest・ログ照合の制御（`3447f4cef69740a9b812d2051ead8492`）、Manager の保存済み Unity 参照コンパイル（`80c5526abe9d47db8044ebe75403ea10`）は成功した。旧 checkpoint に環境情報がない場合は拒否する。

計画時に観測した環境を保持し、資産の適用前と checkpoint 保存時にも比較するよう接続した。環境差のある場合の変更前停止、checkpoint の保存拒否、Scene workflow の引継ぎは制御試験で成功し（`233de5ddf5a9411b802e2d71393c2e42`、`3fe9dd57e5dc4dbd8ff635094952ab8d`、`bc7c846d602845c0a7b935ae05df5d55`）、Manager の保存済み Unity 参照コンパイルも成功した（`9bf7d6e482f14d1dabc7a9b3210ebcb4`）。途中での環境変更を常時監視するものではなく、安定したパッケージの共有読み取り lease が前提である。Editor revision の識別と実 Editor の reload は未検証。

Editor 完全版 API `InternalEditorUtility.GetFullUnityVersion()` の戻り値を環境観測・checkpoint に加え、計画時と再開時に一致を要求する。API の参照型検査（`e49b344899c2468c858c54b8780e3d0f`）、異なる完全版文字列の拒否を含む制御（`fa0df9de8a9246179fe2a025a9b95bef`）、Manager の保存済み Unity 参照コンパイル（`31e55f1b58f1467da3420ceb08186ccc`）は成功した。実 Editor で戻り値に revision `237b6593792b` が含まれるかはまだ確認しておらず、この追加だけで revision の受入を完了としない。完全版のない旧 checkpoint は拒否する。

Unity での Grass 計画・登録は、選択した qualified profile に Editor 完全版を要求し、観測値との完全一致と revision 形式を確認する。完全版のない profile、別 revision、未認証 profile の拒否を制御試験し（`192fdf51b2be41269d555642b8caf5e3`）、Manager の保存済み Unity 参照コンパイルも成功した（`4891a1951aea480286201ac8dbe8fa58`）。従来の診断用 profile には完全版を明示するよう更新した。実 Editor API の文字列形式・実パッケージでの検証と、受入済み profile の配布は未実施であり、診断用の値を製品の受入済み値として登録していない。Unity 非依存の低レベル計画 API は実 Editor を観測できず、同 API の成功だけでは環境の受入を示さない。

表示版・URP 内容が同じで revision の異なる２ profile があると、従来は完全版を比較する前に重複として停止した（`766e00a47f754bb8a6c03d36a3429197`）。Unity 側の選択では revision を含めて一意に絞り、該当なしと同一 revision の重複を拒否する。低レベル計画には選択済み１件だけ渡す。選択の制御（`c4a8bc11ddcb4a3fb135f23f242c857c`）と Manager の保存済み Unity 参照コンパイル（`9cd2ab0ce03e4530bdd52330f0d5b5c5`）は成功した。実 Editor での複数 profile は未検証。

URP ハッシュ計算の開始後にファイルが追加されると旧実装では見逃すことを制御試験で再現した（`372c613811994f069a03f24b57b47f13`）。ハッシュ後に一覧を再取得し、追加・削除があれば結果を拒否する。追加・削除と既存形式の制御（`3efe49495e9147d18cf71f9330b62815`）、Manager の保存済み Unity 参照コンパイル（`4e5b180526e7494d9d06f75a85493e68`）、保存済み URP 17.6.0 で過去の独立観測値と一致する確認（`95252cbbe6b74f2fb61e9a265cef7fac`）が成功した。２回の列挙では、途中に作成・削除され元に戻る変更や既に読んだファイルの後続変更を完全には検出できず、安定した共有読み取り lease は引き続き必要である。実 Unity Mono 上での変更後の計算は未実施。

実装済みの一括登録クラスを Scene／登録の test double と組み合わせ、複数 root と重複、認識できない path、事前検査失敗、２件目の登録失敗後の解除、空 Scene・重複 Dispose を制御試験した（`df2dcd3eb1fc4b0199e02047d6d24107`）。初回はコンパイラ出力の文字コードが合わず実行前に失敗（`fe344feced8242abb690787f8667bb54`）し、UTF-8 出力を明示した再実行で成功した。[試験結果](../../VerificationArtifacts/GrassIndirect/20261106-scene-batch-controls/result.json)。これは実 Unity Scene や実際の vendor source 認証、Editor reload、描画の証明ではない。

通常入口の再確認では、`OmniManagerWindow.RequestSwitch` は Loaded Scenes と Project Assets を別経路へ渡し、後者はプロジェクトの Material 集合を直接切り替える。一方 `GrassSceneProviderBatch.DiscoverRoots` はロード済み Scene だけを列挙し、`GrassUnitySceneWorkflow` の Begin／Resume は通常 Manager から参照されていない。したがってロード済み Scene 向けの登録だけを接続しても、Project Assets 範囲や未ロード Scene の Grass 検出・生成・復元は実現しない。両範囲を同じものとして合格扱いせず、各入口で対象を確定し、変更開始前の検証と reload 後の継続・標準復帰まで接続する必要がある。Compute 参照切替の journal のうち安全に確定できない状態は残し、Manager 接続時に推測して削除・上書きしてはならない。これは静的な呼出し関係の確認であり、実際の Manager 操作の検証ではない。

Compute 参照切替の中断 journal について、manifest と asset を照合し、asset が保存前の原本のまま、または保存済み manifest の記録と完全一致する場合だけ journal を解消する入口を追加した。別プロジェクト、破損、実行中、manifest 不一致、未記録の変更、記録後のユーザー編集を拒否し、asset を書き換えない。制御試験（`9a5cc5b79844426bb24f824e33937c5f`）と保存済み Unity 6.6.8 参照での Manager コンパイル（`34b08bc85f194813804b765b0db1977a`）が成功した。呼出し側は workspace と journal の排他を保持する必要がある。曖昧な変更は未解決として保持する。

明示的な Scene workflow の Resume は、検出済み Settings の journal を登録・Compute 更新より先に検査する。解消不能な journal は保持し、後続処理を停止する。導入前の順序試験は期待した停止がなく失敗（`5bc26cfd74a9477986045e016d189055`）、変更後は拒否と正常順序の制御（`715d90bd46ce41638300bde849598107`）および保存済み Unity 参照での Manager コンパイル（`3fc9458ce4e740079dd12a637527bd29`）が成功した。検出対象はロード済み Scene の Settings に限られ、実 Unity・domain reload と通常 Manager の自動復旧は未検証・未接続。

複数 Settings が同じ journal を指す場合、先頭の journal を解消してから重複を検出する問題を制御試験で再現した（`a4121e83ff0c4b5486b3d70e681917f1`）。全対象の journal と asset path の重複に加え、全 journal の内容も先に検査し、その後で個別に再照合して解消する。後続 journal の事前検査が失敗した際に先行 journal を保持する制御（`e269ead4d2a6403198a3543e78b2947e`）、実 source コピーを使った読み取り検査と復元の制御（`9d382f590ed440ce9b6a1b9affade73d`）、保存済み Unity 参照の Manager コンパイル（`5060e627da88460d8eec4b9bf547bb36`）が成功した。事前検査後の外部変更や解消途中の障害について、全 journal を原子的に解消する保証はない。呼出し側は排他を保持し、未解決の記録を保護する。実 Unity と複数 root の対応は未検証。

Project Assets 向けに、ロード済み Scene に依存せず `GrassInstancerSettings` asset と sub-asset から対応する source root を読み取り専用で列挙する入口を追加した。重複排除、登録しないこと、認識できない source path の拒否を代替 AssetDatabase で確認し（`758f400109a84a878e2f0e336eed590e`）、保存済み Unity 6.6.8 参照での Manager コンパイルも成功した（`ce23d0ba1ce94fcc847be34419483246`）。実 Editor の型検索・読み込み、失われたスクリプトやアセットの検出、利用 Scene との対応、source fingerprint の認証は未検証。この一覧だけで Project Assets の変換対象範囲を確定せず、通常 Manager の検出・生成・復元にもまだ接続していない。

検索結果に Settings の実体がない場合を従来は黙って無視していたため、[修正前の代替 API 試験](../../VerificationArtifacts/GrassIndirect/NativeDrawArchive/20261106-grass-unresolved-settings-red-01/result.json)で拒否されないことを確認した（`6933ea81938d49df91388442cf8c56ba`）。現在は検索結果に認識できる Settings がない場合、または取得対象に解決できない object が含まれる場合に停止する。[修正後の制御](../../VerificationArtifacts/GrassIndirect/NativeDrawArchive/20261106-grass-unresolved-settings-green-01/result.json)では両ケースの拒否と従来の複数 root・登録解除・失敗時解除が成功した（`165c795140de46b394d3e6cded6b3b47`）。Unity の型検索に現れない missing script をこの検査で発見できるとは限らず、実 Editor での検索・ロードと通常 Manager への統合は未検証である。

Project Settings を source root ごとに分類し、その root の source fingerprint と、Scene と共通の永続 Settings・Material・Compute 参照検証へ渡す入口を追加した。未ロードの Settings、重複、不正な参照の制御（`f62aa522f40b494f9a26d6953a949af4`）、root 別分類の制御（`713a5550a3a448e8bfa5d0a94a58afa3`）、保存済み Unity 参照での Manager コンパイル（`2fe1fba5ef0d4a14b52a6431e36e5d0f`）が成功した。制御は各部品と代替 AssetDatabase に限り、実 Editor の検索から生成・登録までを実行した証拠ではない。通常 Manager と Player の統合は未完。

明示的 workflow に Project Assets 用の Begin／Resume を追加し、project Settings の検証・生成開始・import 後の登録と Compute 更新へ接続した。既存の Scene 範囲は従来経路を使う。登録対象は Settings の集合を固定し、登録後に対象の追加・削除や source 変更を検知した場合は列挙を拒否する。Scene／Project の経路と順序を代替部品で確認し（`814c3f5fdbba41dab6371331e666ddfa`）、固定集合・source 変更の拒否を独立制御で確認した（`44e2add99eca47b8914ba78f94519060`）。保存済み Unity 参照で Manager コンパイルは成功（`4dfbfdd6c540415796ee549df1a94984`）。実 Editor の domain reload、実 Material 登録・描画・復元は未検証。通常 Manager の UI／自動再開にはまだ接続していない。

Project Assets 全体での明示的復元入口を追加した。復元前に、同一環境・manifest・asset、標準 Shader への復帰、未保存の Settings／Material、未解消 journal、稼働中の登録、生成物への外部参照の確認結果を検査し、Compute が生成物を参照する場合は manifest に対象 Settings と Compute の記録を要求する。代替 Editor の制御では拒否条件、復元失敗時の編集バッチ終了と正常時の順序を確認し（`efbd2c8d9ba14619948c9476ec1fac4d`）、保存済み Unity 参照での Manager コンパイルも成功した（`e4c2c5dba8ba4752a5171a177af96820`）。checkpoint の退避と再適用の局所検証は下記のとおり追加済み。全外部参照を確認する呼出し側と通常 Manager との接続は未実装。実 Unity での復元、未ロード asset や動的参照を含む完全性は未検証であり、参照未確認なら復元へ進めない。

復元前に Unity AssetDatabase の保存済み直接依存を走査し、manifest 外の Assets／Packages が削除予定の生成 asset を参照していれば停止する処理を追加した。参照があるのに停止しない旧実装を再現し（`eefae6b342144b898eba7290c68f143d`）、修正後は外部参照、Packages、パスの大小文字、依存取得不能の拒否を代替 API で確認した（`c4af155c65a040c5b9ce4cfc48ba781e`）。保存済み Unity 参照での Manager コンパイルも成功（`e5c9174e12504245bca172c8b4e54b5d`）。この走査は Unity が公開する保存済み依存に限られ、未保存変更・文字列や動的な読み込み、破損した資産、実 Editor の依存 DB の完全性を証明しない。呼出し側の追加検査と実環境での確認は引き続き必要。

復元済み manifest と一致する compilation checkpoint だけを同一フォルダーの未使用名へ退避する入口を追加した。適用中、別 source、既存の退避先は拒否し、元の checkpoint の内容を保持する。代替シリアライザーによる制御試験（`435e19ff473c4d76a295e5dabb3e1f8e`）と保存済み Unity 参照での Manager コンパイル（`c57d0470f75341fe8ffd6538b482ff0f`）が成功した。`Applied=false` は manifest 上の状態であり、呼出し側には資産が実際に復元済みであることと排他の確認が必要。

復元済み manifest を退避する入口と、状態フラグだけでなく元資産の内容・生成物の不在・保持対象 metadata を実ファイルで照合する検査を追加した。復元後のユーザー編集と既存の退避先を拒否し、manifest を上書きせず保持する制御（`fe365dc038d34899b5aacf4e00660530`）と保存済み Unity 参照での Manager コンパイル（`6968adacdc3445c88960dacd8a1db40f`）は成功した。

checkpoint と manifest の対を退避する際は、両ファイルの hash と退避先を先に intent として永続保存し、checkpoint、manifest の順に移動する。途中で中断しても同じ intent と内容を照合して再開し、変更・競合・破損を拒否する。実 source のコピーと代替 Unity シリアライザーを使う制御では、１件目の移動後の中断、途中の証跡や intent の変更拒否、再開・重複実行・次の生成開始を確認した（`2c0d23f975654cd0bdd7914ef6f7bfc7`）。保存済み Unity 参照での Manager コンパイルも成功（`c4f3940675cb438580c7a69ab6b4d634`）。実 Unity の強制終了や JsonUtility の実行、保持 metadata がある場合の再生成、通常 Manager からの呼出しは未検証・未接続。

明示的な Project workflow で、復元前の checkpoint 一致・退避先競合の確認、asset 復元、対の退避を順に接続した。復元後に退避が中断された場合は、次回 asset を再度変更せず退避処理へ進む。代替 API で拒否と再開順序（`ad31551d67fc45d7ba505f7f7cfdb3b2`）、checkpoint の適用状態判定（`0f6a833aa2484f2e94dacbf4184b879e`）を確認し、保存済み Unity 参照での Manager コンパイルも成功した（`0febb357b87b41248494bb82382af718`）。実 Unity の refresh・domain reload・実終了を越えた再開、通常 Manager からの起動、追加の外部参照検査は未検証・未接続。

実 Grass source のコピーと代替 API を用いる[局所試験](../../VerificationArtifacts/GrassIndirect/NativeDrawArchive/20261106-grass-retire-retained-user-01/result.json)では、生成先に利用者ファイルが残る状態で復元・退避・再適用・再復元し、ファイルと保持対象のフォルダー `.meta` が維持されることを確認した（BGO task `c895515828744c97a8578004db18e1c3`）。metadata は試験で模擬生成したもので、Unity import、実 Scene、Player、GPU の検証ではない。単独コンパイルでは未代入フィールドの CS0649 警告５件が出た。

Project workflow に、環境台帳を読み込んで生成と登録へ渡す入口を追加した。配布候補の `Data~/environment-profiles.json` は空であり、実証されていない環境を認定しない。台帳の版・revision・URP hash・重複・未認定の制御と警告なしの単独コンパイル（`cd9dc5f4e74d47babc9dc758ff71386b`）、代替 API による Project 入口の接続（`f46e0f7afd0d4309a1f8860a943d2040`）は成功した。現行 Grass subtree を正式 Core collector に通す[局所確認](../../../TestResults/SampleProjects/20261106-grass-environment-collector-02/result.json)では、環境台帳・source 台帳・６テンプレートを含む31ファイルの内容が一致した（`9814750750194c12b5ec479a90d5da1b`）。これは正式 Core export や Unity import ではない。認定レコード作成、通常 Manager の画面・自動再開、正式配布物への台帳同梱、Unity import と実環境での選択は未実装または未検証で、この入口だけでは利用者は Grass を変換できない。

Project workflow に `OmniProductPaths.AbsoluteRoot` を使うデータ所在の解決入口を追加した。台帳のいずれかが見つからない場合は生成前に停止する。代替 API による欠落時の拒否と存在時の Project workflow 接続は成功した（`f0ec5557b8264646b81a370946154ddb`）。現行 Manager source を保存済み Unity 6000.6.8 参照でコンパイルする確認も成功した（`9d130e4bb8c64752a078124d1f43d428`、出力エラー・警告なし）。参照は保存済みであり Unity の実 import ではない。実 UPM の PackageCache・embedded・開発配置での Unity 上の解決と、配布後のドメイン再読込みは未確認。

復元・記録退避にも製品配置の台帳を読む Project 入口を追加した。外部参照を確認できない場合は復元・退避に進まず、確認済みの場合は環境台帳、checkpoint、復元、退避の順に進むことを[代替 API の制御試験](../../VerificationArtifacts/GrassIndirect/NativeDrawArchive/20261106-grass-product-restore-workflow-01/result.json)で確認した（`5a526b5c0e144668948ad97cafdea3b6`）。保存済み Unity 6.6.8 参照の Manager 単独コンパイルも成功した（`d06ab0ee15284473bb5eec4c0c6071f2`）。最初のコンパイル試行（`5690abcbd41e4d8b9ac716e0e6b8ae87`）は古い応答ファイルに台帳ソースがなく失敗し、現行の入力を使い直した。通常 Manager からの呼出し、実 Unity の import・復元と外部参照の完全性は未検証で、空の製品環境台帳を認定扱いにはしない。

生成適用後の compilation checkpoint 保存が失敗すると適用済み資産が残る問題を、[修正前の制御試験](../../VerificationArtifacts/GrassIndirect/NativeDrawArchive/20261106-grass-checkpoint-rollback-red-01/result.json)で再現した。保存失敗時は記録済み manifest から復元を試みて import を更新し、復元にも失敗したときは両方の例外を残すよう変更した。[修正後の代替 API 試験](../../VerificationArtifacts/GrassIndirect/NativeDrawArchive/20261106-grass-checkpoint-rollback-green-01/result.json)は正常系・適用失敗・checkpoint 保存失敗・復元失敗の順序を通過した（BGO task `83346c631b2d4f3db189551790fd3a7c`）。さらに[実ファイルの試験](../../VerificationArtifacts/GrassIndirect/NativeDrawArchive/20261106-grass-checkpoint-real-files-02/result.json)では、Grass source のコピーを適用した後、存在しない Editor ログで checkpoint 保存を失敗させ、元の全 source のバイト列と復元済み manifest を照合した（`1d7af4d305d2405888f74874ad8aed73`）。Unity API は代替であり、Unity import 中の障害や終了中断からの復旧は未検証。単独コンパイルは CS0649 警告５件を出した。

checkpoint のない復元済み manifest を、記録された元資産と生成物の不在を照合して退避し、次の適用へ進める Project 入口を追加した。checkpoint、対の退避先、退避 intent の競合や記録対象の元資産の変更があれば停止する。Grass source コピーによる失敗・退避・再適用と競合拒否（`ba1c295a29a44a9fa6a6c2bed045ce53`）、Project 入口の代替 API 制御（`d4af325b018d43b7a84ce972eb4846f1`）、保存済み Unity 参照の Manager コンパイル（`72cf97321da54e388051b4b7db83ba7e`）が成功した。最初の対照（`048c5f4a9e99449c81f722638cc9a8d8`）は manifest の変更対象外を編集していたため期待した拒否にならず、対象を訂正した。通常 Manager UI、実 Unity import と、記録対象外 source の変更時の再計画は別途確認する。

生成開始時に、Settings の asset が `Assets/` 配下で一意であることを事前検査する。従来は同一 asset 内の複数 Settings が生成開始後の Resume で初めて拒否された。修正前の制御は拒否されず失敗し（`383dfbb2e1ac4609ab4299c52ba0b410`）、修正後は Scene／Project の重複と書込み対象外の拒否、および正常順序を確認した（`cff5f983c0484593aab9e485beaa4e2c`）。保存済み Unity 6000.6.8 参照の Manager 単独コンパイルも成功した（`a6469bd60e984af48f3643a0d5b2da4c`）。初回コンパイルは古い応答ファイルに環境台帳のソースがなく失敗した（`97093bc8e7a44fd480a19313c95dac01`）。これは同一 asset 内の複数 Settings をサポートしたことにはならず、実 Unity の生成・復元と通常 Manager への接続も未検証である。

未保存 Settings も従来は生成開始後の Compute 参照切替で初めて拒否されていた。生成前に検出する変更について、修正前の失敗（`3e14c6fd3f884d7bb2f9acc14d1c8c9d`）、修正後の制御（`c4ca2e4da94a4f30afa303496fb4bf57`）、保存済み Unity 参照の単独コンパイル（`db48b8234f044a269d52388717271fbd`）を記録した。複数 Settings 対応では同一 asset を１つの journal・保存・復元単位とし、全参照を事前検査したうえで変更する必要がある。実 Unity による sub-asset の保存と中断復旧が未検証のため、現在の拒否を取り除いて完了とは扱わない。

Compute 更新部は Settings を asset ごとにまとめ、全参照と元ファイルを検査後に asset ごとに１つの journal と復元記録を作る。２件をまとめて更新する制御は変更前に拒否され（`7e03c9b282ba4ad681f1768865ca4d14`）、変更後は２件の更新、再適用、２件目の競合時の書込み前停止と journal 保持が成功した（`ca9b07b114024d5680b9c8399bd9811f`）。保存済み Unity 6000.6.8 参照の Manager 単独コンパイルも成功（`be8285fb6be94d6e89113bc15bc247b5`）。試験は Unity API の代替であり、実 sub-asset が同時に保存・再読込み・復元される証明ではない。Scene workflow の生成・Resume・復元は引き続き同一 asset の複数 Settings を拒否する。

asset 単位の保存が他の sub-asset の未保存変更を巻き込まないよう、Compute 更新時は同じ asset の全 object を列挙し、未保存・取得不能なら保存前に拒否する。最初の検査後に変更された場合も journal を保持して停止する。代替 API の制御で、修正前に未保存 sub-asset を拒否しないことを再現し（`3d7e203e22c44d73aca75f394ceaf572`）、修正後の事前拒否と取引開始直後の競合検出を確認した（`8f9c9fdd93d141f1b6e042917d4be0c8`）。保存済み Unity 参照の単独コンパイルは成功（`c423997cb26449b8ae2a2050ed68fc7c`）。実 Editor の dirty 状態と sub-asset 保存・再読込みは未検証。

同じ asset にある同型 Settings の一部が対象集合から漏れた場合も、asset の一部だけを更新しない。代替 API の制御では変更前に拒否しないことを再現し（`f6a40ea6956b4d019d534950ffe36ee3`）、変更後は欠落と journal 作成直後の追加を拒否し、後者では元ファイルと journal の保持を確認した（`10b80650c8d54c9f9f05c6158068775e`）。保存済み Unity 6000.6.8 参照による Manager 単独コンパイルも成功した（`aef2e8c95ff048ef9ffa1d139dafcce1`）。実 Unity の asset 列挙、ドメイン再読込み、通常 Manager 経由の挙動は未検証。

実 Editor で保存動作を確かめるため、隔離プロジェクト専用の `Tools/NativeDrawAdapters/Grass/Tests/GrassSubassetSaveProbe.cs` と試験用 Settings を用いる。２つのオブジェクトの参照を変更し、１つの `SaveAssetIfDirty` 後に両方を再読込みして確認し、元バイト列の復元と両参照を確認する。明示的な専用プロジェクトのパスと marker を要求し、結果はプロジェクト外へ出力する。保存済み Unity 6000.6.8 参照で単独コンパイルは成功した（`682a1c7286df4bdd8233186203b3d164`）。

Unity 6000.6.8f1 の `-batchmode -nographics` と新規隔離プロジェクトで確認した。初回 `c449800077bd4671af6e7523da5b10cd` は旧 BGO の Job 上限による Bee 起動エラーで probe 未実行。上限256の候補では保存処理まで進んだが、試験が主アセット名を `First` と決め打ちしており失敗した（`f12b62bf6a11444e837e33034f3088b5`）。詳細観測 `2a8236fdd51b4a588721b9a20e926a17` で、Unity は主アセット名を `Settings` にしており、２件とも保存後・復元後の Compute 参照自体は一致すると確認。名前判定を修正した新規試験 `88d904744acf47d794b89b3b34f47ff3` は２件の保存、元バイト列と参照の復元、試験フォルダ削除のすべてに成功した。結果は `TestResults/SampleProjects/20261106-grass-subasset-save-04/result.json`。これは試験用 ScriptableObject に対する保存 API の単独観測であり、製品の journal、Grass 実データ、domain reload 後の挙動を通す証拠ではない。

複数 Settings の通常経路について、独立コピーの候補 `TestResults/SampleProjects/20261106-grass-grouped-journals-01` は Resume の journal 検査・復旧を asset ごとに重複排除し、復元時も各 Settings の参照を確認した上で journal を asset ごとに一度確認する。変更前の同一 asset 拒否を制御で再現（`c84954b04de444c98637919acb89fd33`）、候補では Resume と、２件目の未知 Compute 参照拒否・一括復元の制御が成功した（`f64b5ccb4392415d826b4315b274f970`）。途中 `491b52bfed6b494fa37b221a1a61e133` は前回試験が残した product フォルダによってテスト前提が崩れたもので、新規作業フォルダで再検証した。生成前の入口には同一 asset 拒否が残り、全同型 Settings の網羅・dirty 検査を生成前に維持する設計と実 Unity の journal 中断復旧は未検証。候補は製品コードへ未反映である。

同じ独立候補の生成前検査にも asset 単位の列挙を追加した。２件の Settings が揃う場合は生成を許し、未選択の同型 Settings、同一 asset 内の別 object の未保存状態、取得不能 object は生成前に拒否する。変更前の一律拒否を `60225012d1c94b34bc784fea36023d12` で再現し、変更後の制御は `055f6e0856134a558cce4d04675cad0a` で成功した。途中 `f4f7151f36824a4787ae2075e3ac2bab` は候補の型名未修飾によるコンパイル失敗で、修正後に新規作業フォルダで再実行した。この試験は Unity API の代替であり、実 Editor の asset 列挙・未保存判定、journal 中断復旧、製品反映を証明しない。

同じ候補の検査本体を取り出し、代替 API の制御（`7e0bca47cb5d4b83abb19ef647fa2f61`）と Unity 6000.6.8f1 の `-nographics` 隔離プローブ（`bc716673bae44e75b10700d97b24b211`）の双方で実行した。候補と Unity 内の検査ファイルの SHA-256 は共に `F3B2A943A54733090AF793E068CE227AAE88CCE951632D20E320A63F2EA56343`。実 Editor で２件の選択を受け入れ、１件の選択漏れと別 sub-asset の dirty を拒否し、その後２件の参照保存、バイト列と参照の復元、試験 asset の削除を確認した。これは試験用 ScriptableObject と同一検査コードについての証拠であり、実 Grass Settings、製品入口の全処理、domain reload や journal 中断復旧は未検証。候補は引き続き製品コードへ未反映。

同一 asset の復元はファイル単位であるため、Grass 以外の未保存 sub-asset を復元時に上書きする危険がある。独立候補では生成前だけでなく、journal 解消前と復元前にも同じ asset 全体の完全性・dirty 検査を適用する。未保存の別 sub-asset がある場合、journal 解消や復元に進まない制御は `ac9b4df405c04420ba3ae95d616141bb` で成功した。これは代替 API による制御で、実 Editor 上の journal 処理を通した証明ではない。

上記の独立候補を、現行ファイルのハッシュを照合し workspace 排他下の一括パッチ `c4ba1c635df643e18f1bb647682c15fc` で製品ツリーと制御テストへ反映した。反映後の製品ファイルを直接使用する制御 `c2de69757745490e84819964503bc3a0` は成功。保存済み Unity 6000.6.8 参照の単独コンパイルは、初回 `8c07c28e1dba43edb4bb55fef3eae786` が移動済み Radial の旧パス、次の `92b72539c55c4ba299fe68e4d22e08e1` が旧応答ファイルに環境 profile の現行 source が含まれないため失敗し、それぞれを修正した `f6c72d3a162e4e30bfd13a3f9c96f769` は診断なしで成功した。このコンパイルは保存済み参照による限定確認であり、Unity の完全な import、実 Grass の journal 中断復旧、描画・Player の受入を意味しない。

実 Unity のプロセス境界を跨ぐ journal の最小確認として、試験用２ Settings の変更前スナップショットと変更済み asset を残して Editor を終了し（`0b862f386d374970a0e998f697ecb436`）、別 Editor で未記録の変更を曖昧として拒否し、journal と変更済みバイト列を保持することを確認した。試験側が保存していた原本を明示的に戻した後、両参照とバイト列の一致、journal 解消、試験 asset 削除を確認した（`8b51ad1f1df64dcfb17f4eb19577ef02`）。使用した `GrassIndirectPlan.cs` は製品ファイルと SHA-256 `ABE7B242502BE176AB0A9E1CCE98EE1D0B0915F9CCD2164EF427DFD0F46C9A3B` が一致する。これは正常終了でプロセスを区切った試験用データの低水準 journal API 検証であり、原本復元は試験側の明示操作、manifest 検証 callback は空である。製品 workflow の manifest 照合、実 Grass データ、実際のクラッシュや domain reload の証拠には数えない。

さらに製品の `GrassUnityComputeTransaction` と `GrassManifestTransaction` を含む別の隔離プローブでは、Editor を2回に分け、保存済み manifest の改変を拒否し、manifest を戻しても未記録の asset 変更を拒否して journal を保持することを確認した。試験側で原本バイト列を明示的に戻した後、製品の `RecoverJournal` を通じた manifest 再照合・journal 解消、２参照の復元と試験 asset の削除が成功した（準備 `19d99012194241ffa06f525e3a3ddb56`、復旧 `11598efb174f4178b8c52d1ae79ecfd5`）。使用した plan、transaction、manifest transaction、persistence の４ source は製品ファイルと各 SHA-256 が一致する。未使用の Compute Apply は失敗する stub とし、この試験はそこを呼ばない。実 Grass Settings、製品 workflow の全入口、クラッシュ直後の自動復元を証明するものではない。

続いて、製品の Compute 参照準備・適用・manifest 復元を実際に通す隔離プローブを、Unity 6000.6.8f1 の `-batchmode -nographics` で実行した。最初の Editor で同一 asset 内の試験用 Settings ２件を更新し（`5139abe59d8a4fbe8d5ccdf583bddf7b`）、別 Editor で元バイト列と両参照の復元、生成物と journal の削除を確認した（`d6fb0d9d9bd94a0b824915c695d3e736`）。結果は `TestResults/SampleProjects/20261106-grass-compute-transaction-unity-01/result.json`。使用した計画、Compute 参照準備・transaction、manifest transaction・persistence の５ファイルは現行製品ファイルと SHA-256 が一致する。Settings、検出層、manifest 入力は試験用であり、実 Grass の通常入口、描画、Player、異常終了時の自動復旧は未検証である。

Project の検出に以前使っていた短い型名 `AssetDatabase.FindAssets("t:GrassInstancerSettings")` の境界を Unity 6000.6.8f1 の隔離プロジェクトで確認した（`07e8f36193244645874ae4afb7b5513f`）。同名の別型がない条件では、試験用 Settings を主 asset とするケースと、別型の主 asset 内に２つの Settings を置くケースの両方が検索結果に入り、後者は `LoadAllAssetsAtPath` で２件を列挙できた。結果は `TestResults/SampleProjects/20261106-grass-find-subassets-01/result-short-name.json`。これは Unity の検索・列挙 API の限定的な観測であり、実 Grass の検出処理全体、他の Unity 版や保存形式を保証しない。

その後、別 namespace の同名型が同居すると短い型名の検索が別型だけを返し、対象の Settings を見落とすことを Unity 6000.6.8f1 で再現した（`682012f2f26b4448b97144bf0f1568b3`）。完全修飾名では対象だけを返し（`a55a1eafb03d48d395498bb814376933`）、別型の主 asset に入った２件も取得できた（`89e0ef0de3234d76beddfe3805930935`）。製品の Project 検出を完全修飾名へ変更し（`a4b0cb4b51ac416986241a04ddd1b2b4`）、検索条件の検査と既存の重複排除・拒否・登録解除の制御が成功した（`1186bd18e993490ea5df9f83bb5a42d6`）。[Unity 観測](../../../TestResults/SampleProjects/20261106-grass-same-name-01/result.json)と[製品コード制御](../../../TestResults/SampleProjects/20261106-grass-qualified-search-fix-01/result.json)を保存した。実 Grass の通常 Manager 操作と他の Unity 版は未検証。

変更後の `GrassSceneProviderBatch.cs` 自体を現行ファイルと SHA-256 一致のコピーとして Unity 6000.6.8f1 の隔離プロジェクトで実行した（`acf54ab588b248d79c29c3d2b4b7f2c4`）。対象型の主 asset １件と別型の主 asset 内の sub-asset ２件を正しい source root に列挙し、別 namespace の同名型は除外した。[結果](../../../TestResults/SampleProjects/20261106-grass-product-discovery-unity-01/result.json)。登録・環境選択に関わる未使用の依存は試験用代替であり、実 Grass の source 認証、通常 Manager や描画は検証範囲外。

実 Grass サンプルと現行 Core の隔離コピーを作成し（`b50c18de58f04775a7102208f3c73a8e`）、Unity 6000.6.8f1 revision `237b6593792b`、URP 17.6.0 hash `8aa18fbe5fae6f920fff289c4cc811af5a619a0cbf3be920c56dd09883079ae8` で製品の Project Settings 検出と source 認証を確認した（`e468f285fe53443bad861bd23c227305`）。続いて製品の `BeginProject`、domain reload 後の `ResumeProject`、Compute 参照切替と Material 登録、登録解除後の `RestoreProject` が成功した（`c69c443799cf461f8663a5a94cbc05c2`）。[初回結果](../../../TestResults/SampleProjects/20261106-grass-real-workflow-01/workflow-result-first.json)、[元資産照合](../../../TestResults/SampleProjects/20261106-grass-real-workflow-01/post-workflow-originals.json)、[Core 入力照合](../../../TestResults/SampleProjects/20261106-grass-real-workflow-01/core-input-check.json)を保存した。実サンプル156ファイルは作業コピー・原本とも事前 hash と一致し、Core 2025ファイルも現行と一致する。環境 profile はこの試験だけで構築し、外部参照の追加確認 callback は試験側が `true` を返した。製品同梱台帳への認定、通常 Manager の接続、描画・Player、異常終了からの回復は未検証である。

初回の復元済み manifest と checkpoint を製品の `RestoreAndRetireProject` で退避し、同じ実 Grass コピーへ再適用した。domain reload 後の Compute 参照切替・Material 登録と再復元が成功し（`ac8195cbcea74c42b5a84731cecd9848`）、156ファイルはコピー・原本とも事前 hash に一致した。[再適用結果](../../../TestResults/SampleProjects/20261106-grass-real-workflow-01/workflow-result.json)、[再照合](../../../TestResults/SampleProjects/20261106-grass-real-workflow-01/post-reapply-originals.json)。この試験も上記と同じ試験用 profile・外部参照 callback・`-nographics` の範囲に限る。

実 Grass の再生成後、専用試験用 asset に生成 Compute への保存済み参照を持たせた場合と、追加の外部参照確認 callback が拒否した場合の双方で、製品の `RestoreProject` が復元を拒否し、manifest と生成物を保持することを確認した。参照の削除後は復元が成功し、156ファイルは作業コピー・原本とも事前 hash に一致した（`0b4dac277ab84c18a67b61a440fea935`）。[ガード結果](../../../TestResults/SampleProjects/20261106-grass-real-workflow-01/workflow-guards-result.json)、[元資産照合](../../../TestResults/SampleProjects/20261106-grass-real-workflow-01/post-guards-originals.json)。callback 自体の実装や未保存・動的参照の検出はこの試験では提供していない。

テンプレートとsource profileは版別コピーだが、計画器は共有している。共有計画器の変更が旧版へ影響しないことや、旧版を完全凍結できることは、現状の構成だけでは保証しない。

`OmniExternalMaterialSources`、Material switch/scan/revert、`OmniShaderPatcher` とHLSL sidecar生成、生成資産manifest/依存hash、外部描画のRuntime資源登録とCamera packet境界、SampleProjectsの版別代表fixture。既存のRenderer/BRG、標準復帰、Playerコンパイル境界を回帰対象とする。

## 移行手順

2026-11-06 の現行 `Assets/Omni/Core` の静的照合では、製品入口 `BeginProjectFromProduct`、`ResumeProjectFromProduct`、`RestoreAndRetireProjectFromProduct` の宣言外の C# 呼出しは各0件で、同梱環境台帳の profile は0件だった。対象ファイルの hash と検索範囲は [照合結果](../../../TestResults/SampleProjects/20261106-grass-manager-entry-audit-01/result.json) に固定した（BGO task `36256255971b4945afb7d926669360f5`）。反射・動的呼出しはこの静的照合の対象外であり、実際の Manager 操作や環境認定の合格を意味しない。通常入口への接続と候補環境の認定が別々に必要である。

通常 Project 切替の現行境界は `RadialRenderingSwitch.TrySwitchProjectToRadial` の `PrepareProjectAssets` → `Apply` → 再走査であり、検証失敗時は `RevertProjectAssets` で Material を戻す。標準復帰は同じクラスの `TrySwitchProjectToStandard` が dry-run → 復元 → 再走査を同期実行する。UI は `OmniManagerWindow.RequestSwitch` で呼出しを `delayCall` に移すが、完了・失敗表示はその同期結果を使う。一方、Grass の `GrassUnityImportLifecycle.Begin` は生成後に `AssetDatabase.Refresh` し、コンパイルと domain reload の後、`CaptureAfterImport` で今回の manifest・ログ・compiled source を照合する。したがって Grass の Begin と Resume を同期切替の同一呼出し内へ単純に追加するだけでは、再読込み後の再開、Material の適用、復元と失敗時の所有権を完結できない。次の接続では永続状態と再入防止を持つ段階的な再開を設け、少なくとも生成前検査・import 待ち・再開照合・Material 適用・標準復帰の各失敗で、既存の Material ロールバックと Grass manifest の所有権を別々に確認する。profile が空の間は未知環境として停止する。これは現行コードの静的な依存関係であり、Manager の実動作や新しい接続の実装・検証を意味しない。

切替 intent の独立候補を `TestResults/SampleProjects/20261106-grass-switch-intent-01` に作成し、操作 ID と Project/source/output、要求前後の段階を保持する局所制御を実行した（`698047cc66e84fd0b0839352fe7e350d`）。記録からの再読込み、段階飛越し・重複要求・異なる操作 ID・不正形式の拒否、外部変更された記録を上書きしないことを確認した。記録更新は既存の `GrassManifestPersistence` を使うが、競合防止には呼出し側の workspace 排他が必要であり、再読込み後の記録そのものの信頼性は別途検証する。候補は正常経路の状態記録のみで、途中失敗・domain reload 時の実操作と復旧、実行結果に基づく段階遷移、Manager・Unity 接続は未実装。この時点では製品ファイルには配置していなかった。

続いて同じ独立候補に `GrassSwitchDriver` を追加し、生成・適用・復元の操作前に要求段階を永続化する制御を作った。局所試験（`87105a7bda794ca0a6686dfdb97b4c53`）では生成や適用中の例外後に要求中の状態を保持し、別インスタンスでの再読込み後も重複実行を拒否した。import の確認 callback が失敗した場合と、適用途中に状態ファイルが変更された場合も次段階へ進まなかった。正常経路では復元完了まで遷移した。この callback は試験用であり、既存 Grass workflow・Manager・Unity の domain reload に接続されていない。要求中の状態から元資産と manifest を照合して復旧する処理、外部変更の検知範囲、状態ファイルの配置と workspace 排他も製品化前に必要である。

`ResumeProjectFromProduct` が返す登録の所有権を扱うため、独立候補に登録を返す適用入口を追加した。完了状態の記録後だけ登録を呼出し側へ返し、記録の競合・失敗時は取得済み登録を解除する。登録が得られない場合は要求中に留める。局所試験（`3e045dddf6934e119e2970b6e22b3d54`）で、正常時の所有権移譲、記録変更時の解除と変更内容の保持、登録欠落時の停止を確認した。使用した登録は試験用 `IDisposable` であり、実 `GrassProviderRegistration` や生成済み Compute の復元を証明しない。登録解除と資産復元は別の操作で、状態記録が変更された場合の復旧は未実装である。

上記候補の旧段階では、登録成功を Material 切替完了と同じ `Applied` にしていたため、通常 Manager に接続すると未適用を完了と誤認する。候補の記録形式を v2 に変更し、登録要求・登録完了と Material 適用要求・適用完了を別段階とした。登録が解除された後の適用と、Material 未適用のままの復元を拒否し、旧 v1 記録も自動的に v2 と解釈しない。局所試験 `53f77e2b92774bbab391a1d3471903e5` は成功。登録の有効性を実際に証明する callback、domain reload 後の再登録、実 Manager の Material 適用、旧記録の回復方法は未実装であり、候補を製品へ接続していない。

同じ独立候補に `GrassProductWorkflowBridge` を追加し、記録形式を v3 として manifest・Editor ログ・checkpoint のパスも操作に結び付けた。呼出し元の対象と保存された操作 ID・パスが一致する場合に限り、既存の製品 workflow にある Project 生成、checkpoint・compiled source の確認、Project 再開・登録へ渡す。代替 workflow を使う制御 `fac786c8769d4c9e9826b3a21cd41de2` と、現行の `GrassUnitySceneWorkflow.cs` 本体に Unity／環境等の代替を組み合わせた制御 `84cb4886ce9c48b9a9e9e6ba87a4ab7a` は成功した。後者は製品 workflow の生成・再開と登録解除の順序を通したが、実 Unity の asset import・コンパイル、同梱 profile の認定、実 Manager の Material 切替と標準復帰、domain reload 後の登録再確立は含まない。旧 v1/v2 intent の回復方法も未実装で、この時点では候補を製品ツリーに配置していなかった。

さらに独立候補の bridge から Project Material の既存切替入口を呼ぶ形にし、所有登録が有効な間だけ対数側への適用を許可した。標準復帰では、Material の標準切替の成功後に登録を解除し、既存 Grass workflow の復元・記録退避を呼ぶ。局所制御 `f09b4eab5e214f6fa40b4e5d8e9cae5a` は切替成功・失敗、登録解除後の拒否、標準復帰失敗時に Grass 復元へ進まないことを確認した。現行 Grass workflow 本体と代替 Manager／Unity を組み合わせた `88fc4ce3a9744ad19b07f69107b794e8` は登録解除・checkpoint 照合・Grass 復元・退避の順序まで成功した。前段の `5a42d17fb17c487aa4f68ff2533a4294` は前回試験のディレクトリーが残っており、初回データ欠落の前提を満たさず失敗した。専用の新しいディレクトリーで再実行した `b455cb217bd84af784c898a91db87e37` は成功している。Material 切替は代替実装であり、実 Manager・実 Unity・異常中断後の復旧、domain reload 後の再登録、同梱 profile の認定は引き続き未実装・未検証である。

独立候補に、確定済み `Registered`／`Applied` 状態から既存 Project 再開入口を使って登録を再確立する処理を追加した。登録が有効な間の重複再登録、処理途中の要求状態からの再登録を拒否し、Material の適用・標準復帰の前にも現行 root の登録状態を確認する。代替を使う制御 `e72a72ea77f2458982550da336426b02` と現行 Grass workflow 本体を通す制御 `dca4fb8b393345dda2260e8ce2c6147c` は成功した。後者は登録を明示的に解除して別 bridge インスタンスから再登録し、Material 切替と復元へ進む試験であり、実 Unity の domain reload ではない。実際の再読込みイベントからの呼出し、登録参照の保管、途中状態の復旧、実 Manager、環境認定は引き続き未実装である。

独立候補の intent・driver・bridge を現行 Manager ソースへ加え、保存済み Unity 6000.6.8 参照で独立出力へコンパイルした（`328a9cc5a49e493199b8b89a2136379b`、[結果](../../../TestResults/SampleProjects/20261106-grass-switch-intent-01/unityref-02/result.json)）。初回 `3582dc2cf2fb422ebb0f9c4b7fa384f4` は保存済み応答ファイルに現行 `GrassSettingsAssetPreflight.cs` がなく CS0103 で失敗し、その現行 source を追加して再実行した。出力と候補 source の hash はコンパイル後に記録しており、実 Unity の import・実行や前後の入力不変性はこの結果だけでは証明しない。この時点では製品への配置と通常 Manager 接続は未完だった。

独立候補に `RegistrationRequested` で中断した登録の再確立を追加した。同じ操作の対象を照合し、既存登録がない場合だけ既存 Project workflow へ渡す。workflow は環境・生成物・Settings と全 journal を確認した後に journal を解消し、登録と Compute 参照の準備を行う。状態記録の競合時は取得した登録を解除し、変更された記録は保持する。局所制御 `91ad19f40ad94d9e8aa84019118f4e20` は null・重複・記録競合・登録解除を確認した。実 workflow 本体と Unity 等の代替を組み合わせた `49cdd13c58b244929239af0caae3da4a` では journal 解消失敗時に要求状態と journal が残り、登録前に停止すること、次回は検査・解消・登録・Compute の順に進むことを確認した。保存済み Unity 6000.6.8 参照で Manager と候補の単独コンパイルも成功した（`f72407de48d14a999c774a82b85b377e`）。これは代替環境での制御と型検査であり、Unity の実 journal／domain reload、Manager 経路、描画・Player の実証ではない。`ApplyRequested` と `RestoreRequested` の復旧、通常入口への接続は未完。

Project Material 切替は渡された集合を変更した後、Project 全体の走査結果で完了判定する。現行の切替メソッドと集計コードを抽出し、Unity／Material サービスを代替した[制御](../../../TestResults/SampleProjects/20261106-grass-project-scope-01/result-02.json)では、Grass だけを渡して別の標準 Material が残ると `PostValidation` 失敗・切替復元となり、全 Project 集合では成功した（`be5311be1bee46b6a92ecd9527b9f450`）。これは実 Unity の再現ではなく、代替側のフィールド未設定に由来する CS0649 警告５件を含む。初回 `7871567e24c448dd9bcb815e37c4fa27` は終了コード０だったが、出力の文字コード解釈が失敗したため合格に使わず、UTF-8 と明示的な実行結果の検査を追加して再実行した。

この不整合を防ぐため、独立 bridge 候補の適用・標準復帰は、状態変更前に `ScanWritableProjectAssets` の切替対象集合と指定集合の完全一致を要求する。欠落・余分・空・解決不能の対象は停止する。局所制御 `ccf392de16d7499797f5f03cfdbae472` は一部のみや余分な Material を拒否して要求状態へ移らず、完全な集合で切替と復帰に進むことを確認した。現行 Grass workflow 本体と Unity 等の代替による制御 `e762a8b21efc42b28999fded95b24cc1` および保存済み Unity 参照の型検査 `d169290a0c4c4c6a928e6df3d1730a61` も成功した。この検査は Grass の必要 Material 自体が Project 走査へ含まれることや、実 Unity の切替成功を保証しない。通常 Manager 側で完全な対象集合を取得し、Grass Settings との対応を実検証する必要がある。

独立 bridge 候補ではさらに、登録中の source と同じ manifest・source fingerprint から Grass Settings を再検証し、その全 Material が Project 走査と一致した切替集合に含まれることを適用・標準復帰の前に要求する。空の Settings と集合外の Material は拒否する。代替環境の制御 `847200a4fe3d459aa0dd1136bc54698a` と `655d42dc168b43e7980943a2bc17ee37` は、適用時と標準復帰時の対象漏れを状態記録や登録所有権を維持したまま拒否することを確認した。現行 workflow 本体と代替 Unity を組み合わせた制御 `31af5a57d1934b2795068250460787de` と、保存済み Unity 6000.6.8 参照による Manager の型検査 `c72a81af24aa431a8946a68feacf82ea` も成功した。これらは代替環境の観測であり、実 Project の Settings 発見・scanner との一致、domain reload、実切替・Player は未検証。bridge は通常 Manager へ未接続である。

通常 Manager は `IsExcluded` の Material を切替集合から除くが、当初の bridge 候補は全走査項目を要求していた。除外項目を含む制御 `6c2208fb98b54b13acb5d40c1fc0ef5b` では、除外対象を渡した場合を誤って受け入れる失敗を再現した。候補の照合集合から `IsExcluded` を除外し、同じ制御 `84c85b0bc4b74678ac7a9d396f552827` は成功した。実 workflow 本体と代替 Unity の制御 `e4624dd0e7764affb006945d21d14757`、保存済み Unity 参照の型検査 `16891cc00e6143c6b0e724aba07bbea2` も成功した。実 Manager のスナップショットと新しい走査の一致、実 Project の Material と Grass Settings の照合、Unity import と描画は未検証である。

生成・コンパイル待ち・登録・適用・復元を保存済み状態に従って一段ずつ進める coordinator を追加した。代替環境 `07ced829b2db49acbdfd9811f3483bdc` ではコンパイル未確認時の停止、登録後と適用後の再登録、適用済み操作の重複実行防止、適用要求中の自動再実行拒否を確認した。実 workflow 本体と代替 Unity の `770dc74a8af248cbb4620d815294a34b`、保存済み Unity 参照の `02d82998892349e7839d10633d436f5f` も成功した。呼出し元による Editor idle・workspace 排他と再読込み後の呼出しが必要であり、coordinator 自体は待機や自動イベント登録をしない。

上記の intent・driver・bridge・coordinator の４ファイルを、既存ファイル・GUID の非衝突と Unity Editor が開いていないことを確認して製品ツリーへ配置した（`9a64047793af4713b021d9c4ff80cdb3`、[ファイル hash](../../../TestResults/SampleProjects/20261106-grass-lifecycle-product-01/result.json)）。配置した製品ファイルを直接使った代替環境の制御２件 `d35d52609d8249f5ace041c20b02d1dc` と、保存済み Unity 6000.6.8 参照による Manager 型検査 `d50c854ca4ec4d9fb929b690065d7a51` は成功した。通常 Manager の入口と domain reload イベントへの接続、実 Unity import・実操作・描画、`ApplyRequested`／`RestoreRequested` の復旧は未実装または未検証。空の環境 profile を認定済みとしない。

生成開始前の環境・入力・出力衝突を、操作要求を永続化する前にも検査する。検査と実際の適用は同じ衝突判定を使い、未認定環境や既存 meta では資産を変更せず `Prepared` を維持する。生成開始後に中断した要求は自動再実行しない。反映後の回帰は `GrassSwitchPreflightTests` 2件。実 Grass の隔離コピーでは、未認定環境の拒否（333）、試験用 profile の正常検査（335）、既存 meta の拒否と保持（337）を確認した。試験用 profile を明示した下位 workflow の生成・登録・復元（341）でも、元156ファイルの一致を確認した。これらは Manager の通常入口、Grass 描画・Player、同梱 profile の認定を示さない。

- 観測用patchと根拠を固定する（完了）。
- 次に、明示的なMaterial/Compute資源hookとLogicalアンカーの配布を隔離した最小fixtureで確かめる。元のnativeアルゴリズムは保持する。
- 資源登録、符号化アンカー、時刻固定の実Scene共通1e21とnative Camera入力は隔離条件で成立した。既存APIを使う生成bridgeへ落とし、collectorとShader/Compute/source hookの生成を同じ対応契約へ接続する。本文はその前提を記録する設計であり、まだ広い製品実装を開始したとは扱わない。
- 正規生成後の同じ近距離再現、依存変更時の再生成、参照/設定の復元、Playerまで確認する。
- 関連代表試験を通した候補を固定し、全対象の版別受入へ戻る。

## テスト計画

変更に近い境界から進め、毎回全件受入を繰り返さない。Material登録/解除、ScriptableObjectの参照保持、native/変換後の全Passコンパイル、Compute資源の所有/破棄、世代違いの拒否を確認する。その後、霧と影を維持した標準近距離・Omni近距離・100m・共通1e21を撮影し、草と影をそれぞれ非表示の対照との差で証明する。Camera A→B→A、無効化/再有効化、標準復帰、Scene/Domain Reload、複数所有者、依存変更後の再生成、Player結果を個別に記録する。未実行をPassedへ数えない。

## リスクと対策

- raw深度の空間混在：型/入口名、CameraとTextureの対応、GPU対照で検査する。
- 参照の隠れた所有：診断用のprivate-fieldアクセスを配布せず、明示登録と解除へ移す。
- 巨大座標の早期float化：Logical差を求めてから仮数/指数へ符号化する。
- sourceの手動改変：依存実体とhashで再検査し、不明な構造は拒否する。
- 検証の偽陽性：Runtime/Shaderの正しい分岐選択、実際の対象/影、復帰と入力復元を必須にする。

## 未決事項

技術的な未検証点は、資源hookの最小形、Logicalアンカーとnative物理表現の整合、複数CameraでのCompute実行順、原本C#を変更せず実現できる範囲。製品仕様の選択としてユーザーへ転嫁せず、既存APIと小さいfixtureで決定する。現時点で未対応条件を対応済みにしない。

通常入口の接続では、`OmniManagerWindow` の既存の早期 return も対象にする。現在は Material と Camera が切替済みと判定されると `RadialRenderingSwitch` を呼ばずに戻るため、未完了の Grass 操作がある場合に単に `TrySwitch` の内部へ処理を追加するだけでは、登録・復元まで進められない。Project 範囲では Material と Camera を別々に切り替えるため、Grass の段階進行を同期的な切替成功として返さず、再コンパイル後に同じ対象と操作を確認してから後続へ進める必要がある。これは現行コードから確認した接続上の制約であり、通常入口の実装・動作確認は未完了である。

## 合意状態

ユーザーの承認済み目的は、影/霧を保持した修正と全対象の変換・実動作確認。近距離の原因と隔離修正は確認済み。本書は実装境界を具体化する作業中の設計であり、新しい公開APIや広いコード変更への合意を既に得たと主張しない。未検証の境界を詰め、具体的な最小変更へ落としてから正規実装へ移る。
