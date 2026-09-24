# Omni 検証

## 証拠の原則

- 内部状態、GPU画像、実入力、選択結果、性能値は別の観測です。一つの成功から他を推定しません。
- Scene View、Game View、Playerは別経路です。変更した経路と同じ入口を通る検証を選びます。
- 画像差分の前に、比較対象が両画像に実際に描画されていることをID maskまたは対象画素で確認します。
- Pickingは`Hit`、`Miss`、`Unavailable`を区別します。UI Toolkit OverlayやToolbarが入力点を覆う場合、その点は空クリック検証に使いません。
- 明示的なテストフィルターを使う場合は、テスト本体とフィルターを同時に更新し、結果XMLの完全修飾名または実行件数で実行を確認します。
- コンパイル成功は`isCompiling == false`だけでは判定しません。変更後の最新`Tundra build success`が、最新の`error CS`より後にあることを確認します。

過去の結果XML、ログ、スクリーンショット、性能値は現在の合格証拠ではありません。現在のRun IDと結果を対応付けて評価します。

## 通常のGate

変更経路に最も近い短時間Gateを先に実行します。利用可能なコマンドは `Tools/Invoke-OmniOpenEditorCommand.ps1` のValidateScriptを正本とします。代表例は次のとおりです。

| 領域 | コマンド |
| --- | --- |
| EditMode全般 | `run-editmode-tests` |
| Radial Shader 変換・Forward制約 | `run-shader-pipeline-validator-tests` |
| 描画統合回帰の生成 | `build-rendering-regression` |
| 描画統合回帰の契約 | `run-rendering-regression-contract-tests` |
| 描画統合回帰 VFX 5資産 | `generate-rendering-regression-vfx`（5/5 Ready 必須） |
| 描画統合回帰 Play 状態 | `open-rendering-regression` → `enter-playmode` → `rendering-regression-state` |
| 描画統合回帰の証拠採取 | `capture-rendering-regression`（PNG/JSON。期待値未採点は `NotRun`） |
| 既存 Radial Shader の差分再生成 | `generate-stale-radial-shaders` |
| 生成 Shader のコンパイル診断 | `check-generated-shader-errors` |
| Logical投影 | `run-logical-projection-regression-test` |
| 段階Scene | `run-interaction-stage-tests` |
| BRG resident | `run-brg-resident-regression-tests` |
| Galaxy相互作用 | `run-galaxy-interaction-regression-tests` |
| Galaxy | `run-galaxy-tests` |
| Saturn | `run-saturn-editmode-tests`、`run-saturn-playmode-tests`、`run-saturn-gpu-tests` |

描画統合回帰の Case、Scene、結果状態と保証境界は [RenderingRegression.md](RenderingRegression.md) を参照します。`Unsupported` と `NotRun` は Passed に集約しません。

コマンド追加・削除時はこの表を更新する前に、実際のValidateScriptと自動化テストを照合します。
### 外部編集とStandard URP Module

複数のC#、テスト、asmdefを外部から変更する場合は、`begin-external-edit-batch`が返したtokenを保持し、編集完了時に`end-external-edit-batch:<token>`を1回だけ実行します。通常の`refresh`はAssetDatabaseによる変更検出へ委譲し、強制コンパイルは`diagnostic-force-script-compilation`だけで明示します。応答の`assetRefreshes`、`compilationRequests`、`tundraCompletions`が1編集バッチにつき各1回を超えた場合は合格にしません。

Standard URP Shader Verificationで`Load Hub + Modules`を使うと22 Module Sceneが加算ロードされ、Domain Reloadの復元負荷が増えます。比較後は`Unload Modules`を使います。Hub、Camera、影確認用Planeは残り、dirtyなModuleが1件でもあればUnloadは変更を捨てずに中止します。Builderは開始時のScene setupを成功・失敗の両方で復元し、開始前にdirty Sceneがある場合は実行しません。

自動受入では`load-standard-urp-modules`と`unload-standard-urp-modules`を使用します。Unload後はHubだけが残り、Moduleがdirtyならコマンドは失敗して変更を保持します。

## 段階Sceneと総合受入

`Tools/Invoke-OmniInteractionStageAcceptance.ps1` はS00〜S05を順に実行し、Logical、Radial、境界合成、Cache、BRGの最初の失敗層を切り分けます。S06以降のGalaxy累積fixtureと深度fixtureの役割は [Assets/Omni/Verification/README.md](../Assets/Omni/Verification/README.md) を参照してください。

Galaxyの最終受入は `Tools/Invoke-OmniGalaxyFull.ps1` を使用します。1回の実行は1つのRun IDに対応し、正本manifestは `TestResults/GalaxyFull/<RunId>/galaxy-full.json` です。結果XML、GPU Capture、Playerログ、性能JSONは同じRun IDに対応付けます。失敗を同じRun ID内で自動再試行して成功扱いにしません。

## 表示・ライフサイクルの確認

- Standard/Radial、Legacy/BRG、Depth/Shadow/Culling/Pickingを、対象の仕様に必要な組合せで確認します。
- 複数Camera、A→B→A、Scene Reload、Domain Reload、Scene View複数化、明示的Camera置換では、View Entity IDとScene世代ごとに状態を分離して確認します。
- Still Capture等の状態復元は、先に`SetActive`を終え、最後に親から順にLogical raw値を復元します。見た目だけでは精度保持を証明できません。
- Acceptance stateは全Scene ViewのView Entity ID、Logical pivot、rotation、size、投影、Radial状態とScene setupを同じsnapshotへ保存します。Scene setup、描画backend、各ViewのLogical raw値、Selectionの順で復元し、dirty Sceneを含む開始状態は変更を失わないよう専有セッション要求として拒否します。
- URP Render ObjectsがBRG対象レイヤーへOverride Material／Shaderを適用する場合、対象passはDOTS variant、instance ID初期化、Omni Radial BRG投影契約を満たす必要があります。Editor有効化・Player Build・製品RendererData監査は同じvalidatorでFail Closedします。
- 既知のDX12 upload buffer警告は、発生条件、GPU画像、GCへの影響を記録して製品回帰と検証基盤・Unity環境の問題を分離します。

## Light Probe空間診断

`Tools/Omni/Lighting/Validate Light Probe Space…` は、Radial Scene BRGが実際に補間へ渡すsample位置をProbe範囲と比較します。通常world空間で整合するSceneにはComponentを要求せず、単一の移動済み表示Rootを原点焼成空間へ戻すことで全sampleが整合すると証明できた場合だけ、対象Root、Renderer数、修復前後のsample範囲を表示します。追加は確認後のUndo可能な1操作で行い、Sceneをdirtyにしますが自動保存しません。

自動通知のキャンセルは永続的な無視指定ではありません。同じfingerprintの連続表示だけをEditorセッション内で抑止し、上記メニューの手動再検証は常に現在状態を再解析します。推定不一致はEditor／Build警告に留め、`OmniLightProbeSpaceRequirement` が保存されたRootについてだけ、Space欠落、baked root不一致、別Scene参照、非有限変換をPlayer Build時にFail Closedとします。

## APVとLight Probeの共通最小Scene

`AdaptiveProbeVolumes.unity` は同じ球と表示RootにAPVのProbe Volume、LegacyのLight Probe Group、および両空間契約を配置します。URP assetのLight Probe System設定により描画時はどちらか一方を選びます。移動済みRootのLegacy補間はScene BRG経路で検証し、通常MeshRendererだけの比較で保証しません。

`Tools/Omni/Verification/Bake Shared Probe Fixture Legacy Light Probes` と `Bake Adaptive Probe Volume Verification` で各データを保存した後、`Capture Shared APV and Light Probe Comparison` を実行します。LegacyベイクはGPUがあるEditorで行い、`-nographics`を使いません。このコマンドは同じ球をLegacy A0、APV B、Legacy A1の順でStandard／Radial CameraからHDR・Depth・Normal・GPU ID maskへ撮影し、APV時のみ表示Rootの平行移動を加えて公式worldOffsetの追従を確認します。RenderTexture要求ではURPが通常CameraのVolume更新を省くため、検証コードが要求中だけCamera固有stackを構成・復元し、実描画時のBaking SetとworldOffsetも確認します。結果は `TestResults/AdaptiveProbeComparison/<RunId>/summary.txt` と同じRun IDの画像・指標ファイルへ保存します。Light ProbeとAPVの色差、および既存のStandard/Radial色差は情報として記録し、同値の合格条件にはしません。

## 実行記録

### Scene View RMB描画エラー

`verify-sceneview:SceneCameraCullingProbe` はpreview Cameraの原点/巨大位置と自動/明示投影を比較する診断であり、製品受入ではない。`verify-sceneview:ProductSceneInteractionSmoke.HugeNative` はStandard・巨大Logical eye・報告時姿勢・cameraDistance約100で実Windows RMBを検証し、元の設定と視点へ復元する。経路名Nativeは修正前fixtureの名称であり、合格条件をその書込み方式に限定しない。

`ProductSceneInteractionSmoke.StaticOrigin`／`.StaticHuge` は静止比較。`.Variant.Origin`、`.Variant.HugeRadial`、`.Variant.HugeOrthographic`、`.Variant.HugeHiddenOverlay`、`.Variant.FlightMouseFirst`、`.Variant.FlightKeyFirst`、`.Variant.MultipleViews` は対応する実入力回帰で、HugeRadialは既存の設定元選択を必要とする。入力runは `Tools/Invoke-OmniGalaxyExternalInput.ps1 -Command verify-sceneview:<scenario>` から実行する。

各runの `TestResults/SceneSweep/Interactions/<Scene>/<RunId>/result.json` が正本。`progress.json` は途中経過であり合格証拠ではない。HEAD、対象ソースの開始・終了ハッシュ、View／Camera ID、Layoutごとのeye・pivot・offset・入力状態、入力要求／応答、ログ範囲を同じRun IDへ保存する。Consoleは消去しない。

`nativeMotion` はUnity標準飛行が計算した速度・使用済み時間と、同じLayout前後のpivotを記録する。`SceneNavigationInput.deltaTime` のgetterは時計を進めるため、計測にも使用しない。Unityの内部メンバーを解決できなければ`nativeMotionCapability=Unavailable`として記録し、例外や再解決を毎Repaintで繰り返さない。Overlay非表示のNative表示では、確認済みのnative並進をLogicalへ一度だけ積算してから表示用pivotへ書く。Camera置換、別所有者によるpivot／姿勢変更、非有限値は採用せず、Camera設定の速度・加速・イージングは変更しない。

3種類の描画エラーに加え、破棄済みCameraのMissingReference、`SceneViewMotion.SetInputVector` のNRE、その他のError／Assert／Exceptionをworker threadも含めて捕捉する。合否は入力完了・画像取得・状態復元後に確定する。Omni入力には適用済みDragと完了診断、Unity標準入力にはbridge成功・MouseDown・3回以上のDrag・MouseUpを要求し、途中で入力所有者が変われば失敗とする。Overlayの公開表示値だけから入力所有者を推定しない。RMB単独は取得済みLogical eyeのraw一致、RMB+Wは姿勢不変のLayout間での前進、両者ともclutch解放とScene cleanを要求する。並進はLogical差分吸収後に観測し、回転丸めだけによる最終eyeの変化を移動成功とみなさない。前提不足・入力証拠不足・製品不変条件・復元失敗は`acceptance`内で分離する。

通常RMBスモークはcanvas内の120物理pixel経路を探索し、Windowsの絶対座標SendInputで3段階に分けて送信する。各段階の実カーソル位置が要求点から1pixelを超えて逸脱した試行は失敗とする。相対mouse countを物理pixelと同一視せず、OSのマウス加速設定は変更しない。境界外へ出て戻る専用Alt+RMB試験の相対入力とは区別する。`.Variant.FlightKeyFirst.AtOrigin.HiddenOverlay`／`.Variant.FlightMouseFirst.AtOrigin.HiddenOverlay` で、Unity標準飛行を原点付近と巨大座標で比較できる。

表示した検証用Viewは作成側がEntity IDと所有マーカーを持ち、Cameraだけを破棄せず`Close()`で閉じる。表示済みEditorWindowに`DestroyImmediate()`だけを使うと、破棄されたScene View／CameraへのIMGUI呼出しがhost側へ残り得るため、EditMode fixtureのTearDownにも同じ規則を適用する。復元が例外になっても他の後始末を継続する。閉鎖後は最大30 Editor updateで所有View消滅、既存Camera生存、3回連続Repaintで新規エラーなし、元のeye・姿勢・投影・Overlay選択・Selectionの復元を確認する。Reload／終了で収束確認を完了できない試行は不合格として保存する。非表示のテスト用ScriptableObjectをOS入力先には選ばない。

`.Variant.Origin.HiddenOverlay`、`.Variant.MultipleViews.HiddenOverlay`、`.Variant.FlightMouseFirst.HiddenOverlay`、`.Variant.FlightKeyFirst.HiddenOverlay` は各操作をUnity標準入力経路で行う。`verify-sceneview:ProductSceneInteractionSmoke.LifecycleState` は全Viewの読み取り専用インベントリを返す。Radial選択や正投影のfixtureが成立しない場合は未実施とし、別条件の成功で置き換えない。Camera帰属のないログは特定Cameraへ断定せず、timelineと照合する。背景だけのPNGを製品Renderer／BRG／Pickingの合格証拠にはしない。

`.Variant.HugeOrthographic` と `.Variant.HugeOrthographic.HiddenOverlay` は正投影RMBの同じeye固定契約を、それぞれOmni／Unity標準入力で検証する。`SceneViewRotationContractTests` は透視／正投影、原点／巨大位置のEditorイベント配送とOrbitコア境界を確認し、`run-camera-combination-regression-tests` に含める。このEditMode試験はAlt＋LMBの実OS入力を代替しない。

`verify-sceneview:SceneViewInputLifecycleProbe.CloseKeyFirst`／`.CloseMouseFirst`／`.CameraRecreateKeyFirst`／`.CameraRecreateMouseFirst` は、所有する検証用Viewへ実Windows RMB＋Dと3回のDragを送り、押下中のGUI終了境界で通常の`Close()`またはScene Viewの`OnDisable`／`OnEnable`を実行する。OSの閉じるボタン操作やDomain Reload試験とは区別する。`TestResults/RmbLifecycle/<RunId>/result.json` に所有View／Cameraの変化、既存Viewへの移動漏れ、入力解放、3回のRepaint、6種類のエラーと復元状態を保存する。浮動ウィンドウは同一Unityプロセス所有のrootと開始時foregroundを確認し、閉鎖後に消滅したHWNDを再照合して偽失敗にしない。

記録には、実行対象、入力条件、現在のrevision、テスト名またはRun ID、結果、未検証項目を残します。固定の過去件数や性能値を閾値にせず、必要な性能目標は対象デモの受入仕様で定めます。

## Terminal性能計測

`Tools/Invoke-OmniTerminalPerformance.ps1` は `Assets/Scenes/Terminal/TerminalScene.unity` のScene View性能を固定条件で採取します。開始前に未保存Scene、compile失敗、相対出力パスを拒否し、`TestResults/TerminalPerformance/<RunId>/` へmanifest、環境、workspace fingerprint、Profiler `.data`、summary、frames、markers、allocations、条件スクリーンショットを保存します。計測前に、Scene canvas上のRenderer画素と空背景画素のOSスクリーン座標を確認し、`RendererScreenX/Y` と `BackgroundScreenX/Y` へ渡します。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File Tools/Invoke-OmniTerminalPerformance.ps1 `
  -RendererScreenX 1200 -RendererScreenY 600 `
  -BackgroundScreenX 1700 -BackgroundScreenY 800
```

正式条件は120 warmup＋600 sampleを3回、正順・逆順・正順で実行します。`SV-04`だけはOverlayを表示したまま計測セッション限定hover停止を使用し、終了、例外、Play Mode遷移、Domain Reloadで通常値へ復元します。`SV-07`は3軸Grid平面だけを停止します。開始・終了のworkspace fingerprintが異なるrunは無効です。

Scene View hover原因を`CONFIRMED`とするには、`SV-03`が`SV-01`より3回ともP50またはP95で1 ms以上かつ15%以上悪化し、`SV-04`で差の80%以上が回復し、専用marker合計がMain Thread差の70%以上を説明する必要があります。修正後は`SV-03`と`SV-01`のP50/P95差を1 ms未満または10%未満とし、修正後P95へ15%または1 msの大きい方を回帰guard bandとして設定します。Standaloneは同じrevisionの`build-performance:Terminal`で生成したWindows 64-bit Development IL2CPP Playerだけを比較対象にします。
