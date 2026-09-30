# Omni Verification

床の旧UV式を比べる場合は `Window > Omni Development > Verification > Decal Octave Demo` の下段から `Functions/FloorUvDemo.unity` を開きます。橙／青の同じ2三角形床で「現在の床 UV 補正」「実旧式の床 UV 補間」と `0.01 / 0.1 / 1` を比較します。対数描画はON、ProjectorはOFF、床だけNative/Legacy固定です。全体BRG設定は変更しません。投影デカールの対数OFFや元Terminalメッシュの完全再現とは区別してください。初回は別Sceneを開いた状態で下段の明示生成を実行します。材質とmeshは永続assetなので保存・再読込みでき、閉窓でも選択は戻りません。詳細な制約・検証は `Docs/Verification.md` を参照してください。

`Hub.unity`は、Omniを導入したプロジェクトで描画、深度、尺度、VFX、ECS/BRG、Cameraの状態を同じ操作系で確認する入口です。

## Hubの使い方

1. `Assets/Omni/Verification/Hub.unity`を開いてPlay Modeへ入ります。
2. `Case`で確認対象を選びます。`DEP`、`SHD`、`DEC`、`BUF`、`MOT`、`ALP`、`LIT`、`SCL`、`VFX`、`ECS`、`CAM`、`ED`の各系列があります。
3. `Preset`で尺度、距離、Camera条件、固定時間刻みを切り替えます。
4. `Execution Path`でGameObject、ECS/Omni BRG、VFX経路を切り替えます。
5. `Renderer Request`でForwardとForward+を比較します。画面の状態表示には要求値と実際に選択されたRendererが別々に表示されます。
6. `Play`、`Pause`、`Rewind`、`Step`で決定的な時計を操作します。
7. `A`は必要機能をすべて有効にし、`B`は選択中の診断機能だけを無効にします。
8. `Capture`で現在の画像と結果JSONを保存します。

Editorでは結果をプロジェクトの`Logs/OmniRenderingRegression`へ、Playerでは`Application.persistentDataPath/OmniRenderingRegression`へ保存します。画像だけで判断せず、`status`、`reason`、要求Renderer、実効Renderer、描画サンプル数も確認してください。

## プロファイル

Smoke、Regression、Stress、PerformanceはSceneの複製ではなく、Case、Preset、Renderer、Execution Path、インスタンス数の組み合わせです。同じfixtureと判定契約を使うため、プロファイルごとに内容がずれることを防ぎます。

## 機能別Scene

`Functions`には、Hubの結果を小さい構成へ切り分けるためのSceneを置いています。入口は `Functions/FunctionsVerification.unity` の一覧で、各Sceneは単独で開いてScene ViewとPlayの両方で確認できます。

| フォルダ | 用途 |
| --- | --- |
| `Functions/Decal.unity` | checker DecalのOctaveStep変更時の位置固定と原点依存性 |
| `Functions/DecalDemo.unity` | Terminalと同じGraphの橙／青16×16投影checkerによる目視比較（受入fixtureとは別Scene） |
| `Functions/Depth` | eye plane、depth priming、巨大床の境界確認 |
| `Functions/Isolation` | VFX Decal、Scale Projection、Render Buffer、ECS/VFX履歴の分離確認 |
| `Functions/Diagnostics` | Scene View専用確認と性能計測 |
| `Functions/FunctionsVerification.unity` | Functions配下の全Sceneの一覧（1つずつ開く入口） |
| `Functions/Lighting` | Reflection Probe、Realtime Shadow、Lightmapの確認 |
| `Functions/Shaders/Modules` | 標準URP Shader（3D 17、2D 5）を1 Shaderずつ分離した単体Sceneと、変換できないShaderの負例 |
| `Functions/Shaders/EarthToMoonStandardComparison.unity` | EarthToMoon用材質の標準Renderer比較 |
| `Functions/PlanetSurface/MoonSurfaceVerification.unity` | 月面ShaderとLODの単独確認 |

機能別Sceneは原因の切り分けに使います。総合的な導入確認はHubから開始してください。

### 共通操作

各Sceneの主Cameraには共通操作（`OmniVerificationSceneControls`）があります。

- Edit Mode: Scene Viewの「Omni Verification」OverlayとInspectorで、Radial（対数）と標準描画を切り替えます。BakeやCaptureなどScene固有の操作も同じ場所に出ます（メニューには置きません）。
- Play: 画面左上のパネルで、Radial／標準の切替、Motion（比較対象の往復）、Motion Vectors（URP Rendering Debuggerの全画面表示）、一覧へ戻る、を操作します。自由飛行は右ドラッグです。

`Window > Omni Development > Verification > Decal Octave Demo` では、Terminal同一Graphの橙／青と汎用シアン／マゼンタを切り替え、`1 / 0.1 / 0.01`を往復できます。デカールの対数対応OFFは未変換Graphの負例で、旧不具合の完全再現とは別です。目視デモSceneの変更はUndo可能ですが窓終了時には戻りません。保存しても自動テスト用Decal.unityは変えません。デモ生成にはこのcheckoutのTerminal元Graphが必要です。

デモ未生成時の初回Openは、固定fixtureと目視デモの両Scene・生成材質を作成します。通常のON/OFFやOctaveStep切替では材質assetは変更しません。共通比較のOFFで微小・巨大対象が表示範囲外へ出る場合も、ONへ戻して描画が復帰するか確認してください。

生成前に、開いている未命名Sceneは一度保存してください。未命名Sceneがある場合は資産生成前に停止します。保存先のある別Sceneの未保存変更とLightmap設定は保持します。

HubのDecal fixtureは、URPのDecal Graph（package内の資産をGUIDで参照）へOmniが生成した模様（中央の円だけ不透明）を割り当てた`Generated/Materials/RenderingRegression_Decal.mat`を使います。URP既定の`Decal.mat`は投影範囲の全面を白く塗り、同じ範囲に置いたVFXなど他のFixtureの色を上書きするため使いません。Radialへ切り替えると、同梱カタログのDecal Graph（`Assets/Omni/Radial/Universal Render Pipeline/Shaders/Decal.shadergraph`）を使うRadial版のMaterialが`Assets/Radial`配下にその場で作られます。

`Functions/Decal.unity`は、不透明なcyan／magentaの64×64投影checkerと、赤／緑の64×64床checkerを別々に測る専用Sceneです。`Tools/Invoke-OmniOpenEditorCommand.ps1 -Command build-decal-verification`で生成し、`-Command run-decal-verification-tests`で比較します。checker textureとMaterialは`Generated`に生成します。MaterialのShaderはURP既定のDecal Graphで、複製はしません。Radial版のMaterialは既存の変換器を通して`Assets/Radial`に生成され、Shaderには同梱カタログのDecal Graphを使います。

専用テストはForward／Forward+の設定済みDBuffer経路で、Legacy／BRG、原点／Terminal相当の平行移動 `(74, 364, -2419)`、Radialの`OctaveStep = 1 / 0.1 / 0.01`を比較します。床と投影のGPU ID mask、両色の可視性を確認してから模様の一致を判定し、`TestResults/DecalSurfaceOctave/<RunId>/`および`TestResults/DecalOctave/<RunId>/`へ結果とPNG／ID maskを保存します。詳細撮影はHDR EXRも保存しますが、反復する床入力8件は容量節約のためHDR／Depth／Normalsをメモリ上で比較し、PNG・JSON・数値結果と省略方針を保存します。Terminal本体は同一Game Camera／BRGで`capture-terminal-decal-octave-isolation`を別途実行し、Projector有効／無効の寄与を確認します。VFX Decal、Screen Space Decal、Scene View、Playerは別の検証です。

標準URP Shaderの比較Sceneは開発環境でカタログ製造後に `build-standard-urp-verification` で生成します。各Module Sceneを開くと、左がURP元Shader、中央がRadial恒等、右が同梱Omni Shader（Radial対数）です。各列の見出しとSceneの説明は、Play中は画面上に、Edit ModeではScene ViewとOverlayに出ます。Playで「Motion」をONにすると組が往復し、「Motion Vectors」で速度を確認できます。Particle系はPlay ModeでParticle Systemも確認し、Scene保存後にMaterialのShader参照が変化していないことも確認してください。

## 判定上の注意

- `Passed`は、そのCaseで定義された独立測定が許容差内にあることを示します。
- `Unsupported`は、選択したRendererまたはExecution Pathを現在の環境で確認できない状態です。
- `Failed`は、fixture、描画サンプル、Renderer選択、測定値のいずれかが契約を満たさない状態です。
- 背景だけの画像一致は合格根拠にしません。`renderedSampleCount`と対象物の存在を先に確認してください。

`Functions/Lighting` のLightmapとReflection ProbeのSceneは、専用のURP資産へ切り替えず、プロジェクトで有効なURP資産で描きます。Lightmapの確認にはLight Probe Systemが「Light Probe Groups」でMixed Lightingが有効なURP資産、Reflection Probeの確認にはReflection ProbeのBlendingとBox Projectionが有効なURP資産が必要です。足りない設定はSceneを開いたときにConsoleへ警告し、撮影はその理由を返して止まります。
