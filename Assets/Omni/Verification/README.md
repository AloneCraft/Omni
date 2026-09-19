# Omni Verification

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

`Functions`には、Hubの結果を小さい構成へ切り分けるためのSceneを置いています。

| フォルダ | 用途 |
| --- | --- |
| `Functions/Depth` | eye plane、depth priming、巨大床の境界確認 |
| `Functions/Isolation` | VFX Decal、Scale Projection、Render Buffer、ECS/VFX履歴の分離確認 |
| `Functions/Diagnostics` | Scene View専用確認と性能計測 |
| `Functions/Shaders/StandardUrpShaders.unity` | 標準URP Shader単体Sceneを加算ロードするHub |
| `Functions/Shaders/Modules` | 標準URP 17 Shaderを1 Shaderずつ分離した単体Scene |
| `Functions/Shaders/EarthToMoonStandardComparison.unity` | EarthToMoon用材質の標準Renderer比較 |
| `Functions/PlanetSurface/MoonSurfaceVerification.unity` | 月面ShaderとLODの単独確認 |

機能別Sceneは原因の切り分けに使います。総合的な導入確認はHubから開始してください。

Decal検証はURP Package Samplesの`Assets/Samples/Universal Render Pipeline/17.5.0/URP Package Samples/Decals/PaintSplat`を標準入力とし、対数変換後のShader GraphとMaterialは`Assets/Radial/User/Samples`および`Assets/Radial/Project/Samples`から利用します。

標準URP Shaderの比較Sceneは開発環境でカタログ製造後に生成します。`Tools/Omni Development/Open Standard URP Shader Verification Hub`を開き、`Load Hub + Modules`で17個の単体Sceneを加算ロードします。UI ToolkitのToggleで各Sceneを個別表示、全表示、全非表示できます。各単体Sceneでは左がURP元Shader、右が同梱Omni Shaderです。Particle系はPlay ModeでParticle Systemも確認し、Scene保存後にMaterialのShader参照が変化していないことも確認してください。

## 判定上の注意

- `Passed`は、そのCaseで定義された独立測定が許容差内にあることを示します。
- `Unsupported`は、選択したRendererまたはExecution Pathを現在の環境で確認できない状態です。
- `Failed`は、fixture、描画サンプル、Renderer選択、測定値のいずれかが契約を満たさない状態です。
- 背景だけの画像一致は合格根拠にしません。`renderedSampleCount`と対象物の存在を先に確認してください。
