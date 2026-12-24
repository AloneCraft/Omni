---
id: api.editor-ui
status: draft
description: "Omni が Unity Editor に足す Add Component の項目、Create メニュー、ショートカット、Scene View の Overlay の一覧です。ソースの属性と同じ内容です。"
---
# メニューとショートカット

Omni が Unity Editor に足すメニュー、ショートカット、Overlay の一覧です。メニューのパスとショートカットの ID は、Editor の表示言語にかかわらず、英語のままです。

## 要点

- **Window メニューに、利用者向けの Omni の項目はありません。** Omni Manager は、Scene View の Omni Overlay から開きます。
- ショートカットは 8 つです。`F` 以外は、初期のキーを割り当てていません。
- Add Component の `Omni` の下に、14 の部品があります。そのほかの部品は、検索欄に型の名前を入れて追加します。
- 実験的機能は、`Assets` メニューと `Create` メニューに、別の項目を足します([実験的機能のメニュー](#実験的機能のメニュー))。

## ウィンドウと Overlay

### Omni Overlay

Scene View の Overlay です。名前は「Omni」で、初めから表示される設定です。

Overlay が見えないときは、Scene View の Overlays メニューで「Show Overlays」をオンにし、「Omni」を表示します。

Omni Overlay には、次の欄があります。

| 欄 | 内容 |
| --- | --- |
| Omni Manager | チェックを入れると、Omni Manager のウィンドウを開く(外すと閉じる) |
| デバッグ(Debug) | 描画範囲、Near、写像の状態などの診断を、Scene View ごとに確かめる。折りたたまれている |
| 操作・表示設定(Controls and Display) | Omni の表示言語、飛行、近づく操作、右ボタンの見回しの基準、グリッドなどの設定。折りたたまれている |

Omni の表示言語は、「操作・表示設定」のいちばん上の「言語」(Language)で選びます。既定の「自動」は、OS の言語に合わせます。Unity Editor の言語には従いません。Editor と OS の言語が違うときは、ここで選んでください。

「操作・表示設定」の値は、`ProjectSettings/OmniEditorSettings.asset` に保存されます([プロジェクトに作られるファイル](project-files.md))。

### Omni Verification Overlay

検証用の Scene を開いている間だけ、Scene View に出る Overlay です。名前は「Omni Verification」です。標準と対数の切り替え、Scene 固有の操作、検証一覧(Hub)を開く操作が入っています。Play 中は出ません。

### Solar System Overlay(デモ)

SolarSystem のデモを開いたときに使える Overlay です。名前は「Solar System」で、天体カタログを開きます。初めは表示されません。Overlays メニューから表示します。デモのプロジェクトにだけ入っています。

### Omni Manager

Omni Manager のウィンドウは、Omni Overlay の「Omni Manager」のチェックで開きます。Window メニューには出ません。ウィンドウの上部のボタンに、次のものがあります。

| ボタン | 内容 |
| --- | --- |
| 観察カメラを置く(Place Observer Camera) | 観察カメラ(Radial Observer Rig)の Prefab を Scene に置く。Cinemachine が入っていないときは、導入を確かめる画面が出る |
| Report Issue | 描画の不具合を報告するための、画面の撮影を始める |

「観察カメラを置く」は、Undo で取り消せます。選択中の GameObject があるときは、その子に置きます。

## ショートカット

Edit メニューの Shortcuts(Shortcut Manager)に出る項目です。キーは、Shortcut Manager で変えられます。どれも、文脈は Scene View です。

| ID | 初期のキー | 動き |
| --- | --- | --- |
| `Omni/Frame Logical Selection` | F | 選択した対象を、Logical 座標でフレーミングする |
| `Omni/Editing/OrbitLeft` | なし | 注視点と距離を保って、視点を左へ 15° 回す |
| `Omni/Editing/OrbitRight` | なし | 同じく、右へ 15° 回す |
| `Omni/Editing/OrbitUp` | なし | 同じく、上へ 15° 回す |
| `Omni/Editing/OrbitDown` | なし | 同じく、下へ 15° 回す |
| `Omni/Editing/Closer` | なし | 注視点までの距離を 5/6 倍にする。平行投影では、表示の範囲を 1/1.2 倍にする |
| `Omni/Editing/Further` | なし | 注視点までの距離を 6/5 倍にする。平行投影では、表示の範囲を 1.2 倍にする |
| `Omni/Editing/Restore` | なし | フォーカスする前の視点へ、1 つ戻る |

### 働く条件

どのショートカットも、次の間は働きません。

- Scene View にキーボードのフォーカスが無いとき。
- 文字を入力している欄があるとき。
- マウスのドラッグの途中のとき。
- 飛行の操作の途中のとき。

`Omni/Frame Logical Selection` は、Scene View の文脈のショートカットなので、同じ F を使う Unity 全体のショートカットより優先されます。

`Omni/Editing/*` には、さらに次の条件があります。

| ID | 条件 |
| --- | --- |
| すべて | Omni の対数の Scene View で、視点が Scene View 自身を中心にしているとき |
| `OrbitLeft`、`OrbitRight`、`OrbitUp`、`OrbitDown`、`Restore` | 2D モードでも、回転のロック中でもないとき |
| `Restore` | フォーカスの履歴があるとき |

`Omni/Editing/*` に初期のキーを割り当てていないのは、Unity の既存のキーを優先するためです。割り当てるときは、既存のキーと重ならない組み合わせを選んでください。

## Add Component

Add Component の `Omni` の下に、次の部品が出ます。

| パス | 部品 | 内容 | 必要なもの |
| --- | --- | --- | --- |
| `Omni/Logical Transform` | [Omni.Logical.Transform](../CSharp/Runtime/components/logical-transform.md) | Logical 座標(位置・回転・Scale の正本)を持つ | なし |
| `Omni/Navigation Bounds` | [NavigationBounds](../CSharp/Runtime/components/navigation-bounds.md) | Renderer を持たない対象に付け、Scene View の接近・飛行の基準になる大きさを宣言する | なし |
| `Omni/Radial Camera Toggle` | [RadialCameraToggle](../CSharp/Runtime/components/radial-camera-toggle.md) | 対数描画の入と切を、画面のボタン、キー、API で切り替える | なし |
| `Omni/Radial Switch Excluded Camera` | [RadialSwitchExcludedCamera](../CSharp/Runtime/components/radial-switch-excluded-camera.md) | この Camera を、対数への切り替えの対象から外す | なし |
| `Omni/Near Patch (Long Triangles)` | [OmniNearPatch](../CSharp/Runtime/components/omni-near-patch.md) | とても長い三角形を持つ物の、視点の近くを補う。Logical Transform の Inspector で大きな倍率を入れると、自動で付く | なし |
| `Omni/Rendering/Virtual Shadows Dynamic Caster` | [OmniVirtualShadowDynamicCaster](../CSharp/Runtime/lighting/omni-virtual-shadow-dynamic-caster.md) | 仮想シャドウマップへ、この物が動くことを知らせる | なし |
| `Omni/Rendering/Virtual Shadows Scene Switch` | [OmniVirtualShadowsSceneSwitch](../CSharp/Runtime/lighting/omni-virtual-shadows-scene-switch.md) | この Scene で、仮想シャドウマップを使う | なし |
| `Omni/Radial Observer Rig` | [RadialObserverRig](../CSharp/Runtime/observer/radial-observer-rig.md) | 縮んだ世界を別の場所から眺める観察カメラの、まとまり | なし |
| `Omni/Radial Observer Slot` | [RadialObserverSlot](../CSharp/Runtime/observer/radial-observer-slot.md) | 観察枠 1 つの設定 | なし |
| `Omni/Radial Observer Orbit` | [RadialObserverOrbit](../CSharp/Runtime/observer/radial-observer-orbit.md) | 観察枠の Cinemachine の仮想カメラを動かす | Cinemachine 3.0.0 以上、Input System 1.0.0 以上 |
| `Omni/Radial Observer Channel Guard` | [RadialObserverChannelGuard](../CSharp/Runtime/observer/radial-observer-channel-guard.md) | 観察枠の仮想カメラを、その枠の Brain だけが拾うようにする | Cinemachine 3.0.0 以上、Input System 1.0.0 以上 |

次の 3 つは、検証用の Scene の部品です。通常の作品では使いません。

| パス | 部品 |
| --- | --- |
| `Omni/Verification/Functions Verification Launcher` | FunctionsVerificationLauncher |
| `Omni/Verification/Verification Motion` | OmniVerificationMotion |
| `Omni/Verification/Verification Scene Controls` | OmniVerificationSceneControls |

`RadialObserverOrbit` と `RadialObserverChannelGuard` は、Cinemachine と Input System の両方が入っているときだけコンパイルされます。どちらかが無いと、メニューに出ません。

### メニューに出ない部品

次の部品には、メニューの項目がありません。Add Component の検索欄に、型の名前を入れて追加します。

| 部品 | 分類 |
| --- | --- |
| [RadialCamera](../CSharp/Runtime/components/radial-camera.md) | コンポーネント |
| [RadialIdentityWarp](../CSharp/Runtime/components/radial-identity-warp.md) | コンポーネント |
| [RadialRigidAnchor](../CSharp/Runtime/components/radial-rigid-anchor.md) | コンポーネント |
| [RadialSceneBatchRendererExclusion](../CSharp/Runtime/components/radial-scene-batch-renderer-exclusion.md) | コンポーネント |
| [OmniLightingSpace](../CSharp/Runtime/lighting/omni-lighting-space.md) | 照明 |
| [OmniLightProbeSpace](../CSharp/Runtime/lighting/omni-light-probe-space.md) | 照明 |
| [OmniLightProbeSpaceRequirement](../CSharp/Runtime/lighting/omni-light-probe-space-requirement.md) | 照明 |
| [OmniAdaptiveProbeVolumeSpace](../CSharp/Runtime/lighting/omni-adaptive-probe-volume-space.md) | 照明 |
| [OmniAdaptiveProbeVolumeSpaceRequirement](../CSharp/Runtime/lighting/omni-adaptive-probe-volume-space-requirement.md) | 照明 |
| [BakePlaybackController](../CSharp/Runtime/sequencer/bake-playback-controller.md) | Sequencer |

## Create メニュー

Project ウィンドウの Create(Assets > Create)の `Omni` の下に、次のアセットが出ます。

| パス | アセット | 既定のファイル名 |
| --- | --- | --- |
| `Omni/Celestial/Catalog` | [CelestialCatalogAsset](../CSharp/Runtime/celestial/celestial-catalog-asset.md) | `CelestialCatalog` |
| `Omni/Radial Shader Substitutes` | [OmniRadialShaderSubstitutes](../CSharp/Editor/conversion/omni-radial-shader-substitutes.md) | `OmniRadialShaderSubstitutes` |
| `Omni/Custom Shader Conversion Confirmations` | [OmniCustomShaderConversionConfirmations](../CSharp/Editor/conversion/omni-custom-shader-conversion-confirmations.md) | `OmniCustomShaderConversionConfirmations` |
| `Omni/Radial Graph Warning Acknowledgements` | [OmniRadialGraphWarningAcknowledgements](../CSharp/Editor/conversion/omni-radial-graph-warning-acknowledgements.md) | `OmniRadialGraphWarningAcknowledgements` |

- `OmniRadialShaderSubstitutes` は、Omni が変換できない Shader の代わりに使う、URP の Shader を登録する表です。
- 下の 2 つは、人が確かめた結果を記録する表です。Omni Manager が、必要なときに `Assets/Settings/Omni` へ自動で作ります。手で作る必要はありません([プロジェクトに作られるファイル](project-files.md))。

検証用の Create の項目もあります(`Omni/Comparison Test Axis`、`Omni/Verification/Effect Profile`、`Geometry Profile`、`Shader Profile`、`VFX Profile`)。検証 Scene の道具で、通常の作品では使いません。

Moon のデモには、`Omni/Moon/Streaming Settings` も入っています(デモのプロジェクトにだけあります)。

## 実験的機能のメニュー

**実験的機能は、正式にはサポートしません。** メニューの名前や置き場所は、変わることがあります。Omni Experimental を入れたときだけ出ます。

| パス | 内容 |
| --- | --- |
| `Assets/Create/Omni Experimental/Procedural Tree` | 手続きで作る木の定義(ProceduralTreeSpecies) |
| `Assets/Create/Omni Experimental/Procedural Plant` | 手続きで作る草の定義(ProceduralPlantSpecies) |
| `Assets/Create/Omni Experimental/Procedural Tree Preset/` の下 | 木の名前(トウヒ、カラマツ、ブナ、白樺、カエデ)ごとに、既定の値を持つ定義を作る |
| `Assets/Create/Omni Experimental/Procedural Plant Preset/` の下 | 草の名前(牧草地の草、高山の草花、シダ)ごとに、既定の値を持つ定義を作る |
| `Assets/Omni Experimental/Procedural Tree/シーンに置く` | 選んだ木の定義から、木を Scene に置く |
| `Assets/Omni Experimental/Procedural Tree/ベイク` | 選んだ木の定義を、ベイクして Prefab にする |
| `Assets/Virtual Geometry Shaderを作成` | 選んだ Shader から、VirtualGeometry 用の Shader(`.vgshader`)を作る |
| Add Component の `PcgWfc/PcgWfc Preview` | 手続き生成(PcgWfc)の結果を確かめる部品 |

「シーンに置く」と「ベイク」は、木の定義を選んでいるときだけ使えます。

## 根拠にしたソース

| 内容 | ファイル | 属性や関数 |
| --- | --- | --- |
| Overlay | `Assets/Omni/Core/Editor/Overlay/OmniSceneOverlay.cs`、`Assets/Developer/Verification/Core/Editor/OmniVerificationSceneControlsEditor.cs`、`Assets/Omni/Demos/SolarSystem/Editor/SolarCatalogSceneViewHost.cs` | `[Overlay]` |
| Omni Manager のチェックと折りたたみ | `Assets/Omni/Core/Editor/Overlay/OmniSceneOverlay.cs` | `ManagerToggleName`、`DebugFoldoutName`、`SettingsFoldoutName` |
| 観察カメラを置くボタン | `Assets/Omni/Core/Editor/Manager/OmniManagerWindow.cs`、`Assets/Omni/Core/Editor/OmniRadialObserverMenu.cs` | `DrawTabActions`、`CreateRig` |
| ショートカット | `Assets/Omni/Core/Editor/SceneViewNavigation/OmniEditingShortcuts.cs`、`Assets/Omni/Core/Editor/Viewport/Logical/SceneViewViewportController.cs` | `[Shortcut]`、`Execute`、`FrameSelectionShortcut` |
| 視点の操作の量 | `Assets/Omni/Core/Editor/Viewport/Logical/SceneViewEditingNavigation.cs` | `StepEditingDistance`、`RotateEditingView`、`RestoreEditingView` |
| Add Component | `Assets/Omni/Core/Runtime` の各部品 | `[AddComponentMenu]` |
| Cinemachine を要する部品 | `Assets/Omni/Core/Runtime/Observer/Cinemachine/Omni.RadialObserver.Cinemachine.asmdef` | `defineConstraints` |
| Create | `Assets/Omni/Core/Converter`、`Assets/Omni/Core/Runtime/Celestial/Runtime/CelestialCatalogAsset.cs`、`Assets/Developer/Verification/Core` | `[CreateAssetMenu]` |
| 実験的機能のメニュー | `Assets/Omni/Experimental/Core/Nature`、`Assets/Omni/Experimental/Core/VirtualGeometry/Editor/Shaders/VirtualGeometryShaderImporter.cs`、`Assets/Omni/Experimental/Core/PcgWfc/Preview/PcgWfcPreview.cs` | `[MenuItem]`、`[CreateAssetMenu]`、`[AddComponentMenu]` |

## 関連

- [ユーザーガイド: Omni Manager](../../02_UserGuide/omni-manager.md)
- [ユーザーガイド: Scene View](../../02_UserGuide/scene-view.md)
- [ユーザーガイド: 観察カメラ](../../02_UserGuide/observer-camera.md)
- [プロジェクトに作られるファイル](project-files.md)
- [AI にシェーダーの変換を依頼する](../../04_DeveloperGuide/ai-shader-conversion.md)
