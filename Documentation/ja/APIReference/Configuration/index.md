---
id: api.configuration
status: draft
description: "コンポーネントと資産の Inspector の項目の一覧。"
---
# 設定リファレンス

Omni のコンポーネントと資産が持つ、Inspector の項目(保存されるフィールド)の一覧です。項目の名前、型、既定値、属性は、ソースコードから自動で作っています。

各項目の意味は、型の名前のリンク先のページにあります。

- [プロジェクトに作られるファイル](project-files.md)
- [メニューとショートカット](editor-menus-and-shortcuts.md)

<!-- BEGIN GENERATED:api-index (自動生成。手で直さない) -->
### [RadialCamera](../CSharp/Runtime/components/radial-camera.md)

| 項目 | 型 | 既定値 | 属性 |
| --- | --- | --- | --- |
| Near Clip (`nearClip`) | `Omni.Logical.ScalarField` | `DefaultNearClip` |  |
| Far Clip (`farClip`) | `Omni.Logical.ScalarField` | `DefaultFarClip` |  |

### [RadialSettings](../CSharp/Runtime/components/radial-settings.md)

| 項目 | 型 | 既定値 | 属性 |
| --- | --- | --- | --- |
| Log2 View Scale (`m_Log2ViewScale`) | `float` |  |  |
| Far Clip (`m_FarClip`) | `Omni.Logical.ScalarField` |  |  |

### [RadialCameraToggle](../CSharp/Runtime/components/radial-camera-toggle.md)

| 項目 | 型 | 既定値 | 属性 |
| --- | --- | --- | --- |
| Target (`m_Target`) | `RadialCamera` |  | `[Tooltip("切り替えるRadialCameraです。空なら同じGameObjectのRadialCameraを使います。")]` |
| Show Button (`m_ShowButton`) | `bool` | `true` | `[Tooltip("Play中に画面左上へ切替ボタンを表示します。")]` |
| Theme (`m_Theme`) | `ThemeStyleSheet` |  | `[Tooltip("ボタンのUI Toolkitテーマです。既定でOmni同梱のRuntimeテーマを参照します。")]` |
| Sorting Order (`m_SortingOrder`) | `int` | `1000` | `[Tooltip("他のUI Toolkit画面より手前に表示するための並び順です。")]` |
| Toggle Key (`m_ToggleKey`) | `Key` | `Key.F8` | `[Tooltip("押すたびに切り替えるキーです。Noneならキー操作を使いません。")]` |

### [Logical Transform](../CSharp/Runtime/components/logical-transform.md)

| 項目 | 型 | 既定値 | 属性 |
| --- | --- | --- | --- |
| Position X (`m_PositionX`) | `ulong[]` | `new ulong[Omni.Logical.Precision.LimbCount]` |  |
| Position Y (`m_PositionY`) | `ulong[]` | `new ulong[Omni.Logical.Precision.LimbCount]` |  |
| Position Z (`m_PositionZ`) | `ulong[]` | `new ulong[Omni.Logical.Precision.LimbCount]` |  |
| Rotation X (`m_RotationX`) | `ulong[]` | `new ulong[Omni.Logical.IntRaw128.LimbCount]` |  |
| Rotation Y (`m_RotationY`) | `ulong[]` | `new ulong[Omni.Logical.IntRaw128.LimbCount]` |  |
| Rotation Z (`m_RotationZ`) | `ulong[]` | `new ulong[Omni.Logical.IntRaw128.LimbCount]` |  |
| Rotation W (`m_RotationW`) | `ulong[]` | `new ulong[Omni.Logical.IntRaw128.LimbCount]` |  |
| Scale X (`m_ScaleX`) | `ulong[]` | `new ulong[Omni.Logical.Precision.LimbCount]` |  |
| Scale Y (`m_ScaleY`) | `ulong[]` | `new ulong[Omni.Logical.Precision.LimbCount]` |  |
| Scale Z (`m_ScaleZ`) | `ulong[]` | `new ulong[Omni.Logical.Precision.LimbCount]` |  |

### [NavigationBounds](../CSharp/Runtime/components/navigation-bounds.md)

| 項目 | 型 | 既定値 | 属性 |
| --- | --- | --- | --- |
| Center (`m_Center`) | `UnityEngine.Vector3` | `UnityEngine.Vector3.zero` |  |
| Size (`m_Size`) | `UnityEngine.Vector3` | `UnityEngine.Vector3.one` |  |

### [OmniNearPatch](../CSharp/Runtime/components/omni-near-patch.md)

| 項目 | 型 | 既定値 | 属性 |
| --- | --- | --- | --- |
| Reach (`m_Reach`) | `float` | `100000f` | `[Tooltip("視点からこの距離(m)の箱に入る部分を作り直します。")]` |
| Long Edge (`m_LongEdge`) | `float` | `1.0e5f` | `[Tooltip("世界の辺の長さがこれ(m)を超える三角形だけを作り直します。")]` |

### [OmniLightProbeSpace](../CSharp/Runtime/lighting/omni-light-probe-space.md)

| 項目 | 型 | 既定値 | 属性 |
| --- | --- | --- | --- |
| Baked Space Root (`bakedSpaceRoot`) | `Transform` |  |  |

### [OmniLightingSpace](../CSharp/Runtime/lighting/omni-lighting-space.md)

| 項目 | 型 | 既定値 | 属性 |
| --- | --- | --- | --- |
| Logical Origin (`logicalOrigin`) | `Omni.Logical.Transform` |  |  |
| Lighting Space Root (`lightingSpaceRoot`) | `global::UnityEngine.Transform` |  |  |

### [RadialObserverRig](../CSharp/Runtime/observer/radial-observer-rig.md)

| 項目 | 型 | 既定値 | 属性 |
| --- | --- | --- | --- |
| Source (`m_Source`) | `RadialCamera` |  | `[Tooltip("ワープ中心と曲線を借りるRadialCamera。未設定ならMainCamera、無ければシーン内の有効なRadialCameraを探します。")]` |
| Distance In Scale (`m_DistanceInScale`) | `float` | `40f` | `[Tooltip("Cからカメラまでの距離をRadialの尺度S（RadialSettings.RadialScale、1で固定）の何倍にするか。")]` `[Range(5f, 200f)]` |
| Layout (`m_Layout`) | `ObserverLayoutPreset` | `ObserverLayoutPreset.OrbitWipe` |  |
| Corner (`m_Corner`) | `ObserverCorner` | `ObserverCorner.BottomRight` |  |
| Orbit Wipe Area (`m_OrbitWipeArea`) | `float` | `0.3f` | `[Tooltip("OrbitWipeの周回枠の一辺（画面幅・高さに対する比）。")]` `[Range(0.05f, 1f)]` |
| Grid Area (`m_GridArea`) | `float` | `0.6f` | `[Tooltip("FixedGrid／Combinedが占めるブロックの一辺（画面幅・高さに対する比）。")]` `[Range(0.1f, 1f)]` |
| Base Depth (`m_BaseDepth`) | `float` | `10f` | `[Tooltip("観察枠のCamera.depthの基準。主カメラより大きくします。")]` |
| Include Unwarped Culling Volume (`m_IncludeUnwarpedCullingVolume`) | `bool` | `true` | `[Tooltip("Observerカリングに通常の視錐台も含めます（Scene Viewの比較表示と同じ設定）。")]` |
| Run In Edit Mode (`m_RunInEditMode`) | `bool` |  | `[Tooltip("Editモード（Playしていないとき）でも観察枠を登録・表示します。オフならPlayモードだけで動作します。")]` |
| Focus (`m_Focus`) | `global::UnityEngine.Transform` |  | `[Tooltip("全枠が共有する注視点。Rig直下の子です。")]` |
| Slots (`m_Slots`) | `RadialObserverSlot[]` | `Array.Empty<RadialObserverSlot>()` |  |

### [RadialObserverSlot](../CSharp/Runtime/observer/radial-observer-slot.md)

| 項目 | 型 | 既定値 | 属性 |
| --- | --- | --- | --- |
| Camera (`m_Camera`) | `Camera` |  |  |
| Index (`m_Index`) | `int` |  | `[Range(0, RadialObserverLayout.SlotCount - 1)]` |
| Kind (`m_Kind`) | `ObserverSlotKind` | `ObserverSlotKind.Orbit` |  |
| Yaw (`m_Yaw`) | `float` |  | `[Tooltip("固定枠の水平角（度）。0でCから見て+Z側の世界を正面に見ます。")]` `[Range(-180f, 180f)]` |
| Pitch (`m_Pitch`) | `float` |  | `[Tooltip("固定枠の仰角（度、±89）。正の値で上から見下ろします。")]` `[Range(-89f, 89f)]` |
| Field Of View (`m_FieldOfView`) | `float` | `50f` | `[Range(5f, 120f)]` |

### [RadialObserverOrbit](../CSharp/Runtime/observer/radial-observer-orbit.md)

| 項目 | 型 | 既定値 | 属性 |
| --- | --- | --- | --- |
| Rig (`m_Rig`) | `RadialObserverRig` |  |  |
| Slot (`m_Slot`) | `RadialObserverSlot` |  |  |
| Virtual Camera (`m_VirtualCamera`) | `CinemachineCamera` |  |  |
| Orbital (`m_Orbital`) | `CinemachineOrbitalFollow` |  |  |
| Spin Degrees Per Second (`m_SpinDegreesPerSecond`) | `float` | `12f` | `[Header("Auto orbit (Orbit slot only)")]` `[Min(0f)]` |
| Resume Delay Seconds (`m_ResumeDelaySeconds`) | `float` | `3f` | `[Min(0f)]` |
| Drag Degrees Per Pixel (`m_DragDegreesPerPixel`) | `float` | `0.2f` | `[Header("Input (Orbit slot only)")]` `[Min(0f)]` |
| Zoom Per Scroll Unit (`m_ZoomPerScrollUnit`) | `float` | `0.0015f` | `[Min(0f)]` |
| Distance Smooth Seconds (`m_DistanceSmoothSeconds`) | `float` | `0.4f` | `[Header("Distance")]` `[Min(0.01f)]` |

### [RadialObserverChannelGuard](../CSharp/Runtime/observer/radial-observer-channel-guard.md)

| 項目 | 型 | 既定値 | 属性 |
| --- | --- | --- | --- |
| Slot (`m_Slot`) | `RadialObserverSlot` |  |  |
| Brain (`m_Brain`) | `CinemachineBrain` |  |  |
| Virtual Camera (`m_VirtualCamera`) | `CinemachineCamera` |  |  |

### [ScalarField](../CSharp/Runtime/logical/scalar-field.md)

| 項目 | 型 | 既定値 | 属性 |
| --- | --- | --- | --- |
| Limbs (`m_Limbs`) | `ulong[]` |  |  |

### [OmniMotionBlur](../CSharp/Runtime/rendering/omni-motion-blur.md)

| 項目 | 型 | 既定値 | 属性 |
| --- | --- | --- | --- |
| Intensity (`intensity`) | `ClampedFloatParameter` | `new ClampedFloatParameter(0f, 0f, 1f)` |  |
| Clamp (`clamp`) | `ClampedFloatParameter` | `new ClampedFloatParameter(0.05f, 0f, 0.2f)` |  |
| Quality (`quality`) | `MotionBlurQualityParameter` | `new MotionBlurQualityParameter(MotionBlurQuality.Low)` |  |

### [OmniMotionBlurFeature](../CSharp/Runtime/rendering/omni-motion-blur-feature.md)

| 項目 | 型 | 既定値 | 属性 |
| --- | --- | --- | --- |
| Blur Material (`blurMaterial`) | `Material` |  |  |

### [PoseBake](../CSharp/Runtime/sequencer/pose-bake.md)

| 項目 | 型 | 既定値 | 属性 |
| --- | --- | --- | --- |
| Format Version (`m_FormatVersion`) | `int` |  |  |
| Total Bits (`m_TotalBits`) | `int` |  |  |
| Fractional Bits (`m_FractionalBits`) | `int` |  |  |
| Rotation Fractional Bits (`m_RotationFractionalBits`) | `int` |  |  |
| Scene Guid (`m_SceneGuid`) | `string` | `""` |  |
| Source Guid (`m_SourceGuid`) | `string` | `""` |  |
| Source Content Hash (`m_SourceContentHash`) | `string` | `""` |  |
| Baked Utc (`m_BakedUtc`) | `string` | `""` |  |
| Start Time Seconds (`m_StartTimeSeconds`) | `double` |  |  |
| Sample Interval Seconds (`m_SampleIntervalSeconds`) | `double` |  |  |
| Sample Count (`m_SampleCount`) | `int` |  |  |
| Target Ids (`m_TargetIds`) | `string[]` | `Array.Empty<string>()` |  |
| Channels (`m_Channels`) | `Omni.Logical.PoseBakeChannel[]` | `Array.Empty<Omni.Logical.PoseBakeChannel>()` |  |

### [PoseBakeChannel](../CSharp/Runtime/sequencer/pose-bake-channel.md)

| 項目 | 型 | 既定値 | 属性 |
| --- | --- | --- | --- |
| Target Path (`m_TargetPath`) | `string` | `""` |  |
| Kind (`m_Kind`) | `Omni.Logical.PoseBakeChannelKind` | `Omni.Logical.PoseBakeChannelKind.CameraPose` |  |
| Sample Count (`m_SampleCount`) | `int` |  |  |
| Position Limbs (`m_PositionLimbs`) | `ulong[]` | `Array.Empty<ulong>()` |  |
| Rotation Limbs (`m_RotationLimbs`) | `ulong[]` | `Array.Empty<ulong>()` |  |
| Distance Limbs (`m_DistanceLimbs`) | `ulong[]` | `Array.Empty<ulong>()` |  |
| Look Offset Limbs (`m_LookOffsetLimbs`) | `ulong[]` | `Array.Empty<ulong>()` |  |
| Target Indices (`m_TargetIndices`) | `int[]` | `Array.Empty<int>()` |  |
| Field Of View (`m_FieldOfView`) | `float[]` | `Array.Empty<float>()` |  |
| Near Clip (`m_NearClip`) | `float[]` | `Array.Empty<float>()` |  |
| Far Clip (`m_FarClip`) | `float[]` | `Array.Empty<float>()` |  |
| Light Intensity (`m_LightIntensity`) | `float[]` | `Array.Empty<float>()` |  |
| Light Color (`m_LightColor`) | `Color[]` | `Array.Empty<Color>()` |  |

### [BakePlaybackController](../CSharp/Runtime/sequencer/bake-playback-controller.md)

| 項目 | 型 | 既定値 | 属性 |
| --- | --- | --- | --- |
| Expected Scene Guid (`m_ExpectedSceneGuid`) | `string` | `""` |  |
| Expected Source Guid (`m_ExpectedSourceGuid`) | `string` | `""` |  |
| Expected Content Hash (`m_ExpectedContentHash`) | `string` | `""` |  |

### [PoseBakeTrack](../CSharp/Runtime/sequencer/pose-bake-track.md)

| 項目 | 型 | 既定値 | 属性 |
| --- | --- | --- | --- |
| Channel Target Path (`m_ChannelTargetPath`) | `string` | `""` |  |

### [PoseBakeClip](../CSharp/Runtime/sequencer/pose-bake-clip.md)

| 項目 | 型 | 既定値 | 属性 |
| --- | --- | --- | --- |
| Bake (`m_Bake`) | `Omni.Logical.PoseBake` |  |  |
| Channel Target Path (`m_ChannelTargetPath`) | `string` | `""` |  |

### [LightBakeTrack](../CSharp/Runtime/sequencer/light-bake-track.md)

| 項目 | 型 | 既定値 | 属性 |
| --- | --- | --- | --- |
| Channel Target Path (`m_ChannelTargetPath`) | `string` | `""` |  |

### [CelestialCatalogAsset](../CSharp/Runtime/celestial/celestial-catalog-asset.md)

| 項目 | 型 | 既定値 | 属性 |
| --- | --- | --- | --- |
| Revision (`m_Revision`) | `int` | `1` |  |
| Bodies (`m_Bodies`) | `CelestialBodyAuthoring[]` | `new CelestialBodyAuthoring[0]` |  |

### [CelestialBodyAuthoring](../CSharp/Runtime/celestial/celestial-body-authoring.md)

| 項目 | 型 | 既定値 | 属性 |
| --- | --- | --- | --- |
| Key (`m_Key`) | `string` | `string.Empty` |  |
| Display Name (`m_DisplayName`) | `string` | `string.Empty` |  |
| Diameter Meters (`m_DiameterMeters`) | `string` | `string.Empty` |  |
| Mass Kilograms (`m_MassKilograms`) | `string` | `string.Empty` |  |
| Axial Tilt Degrees (`m_AxialTiltDegrees`) | `string` | `"0"` |  |
| Has Orbit Record (`m_HasOrbitRecord`) | `bool` |  |  |
| Orbit Center Key (`m_OrbitCenterKey`) | `string` | `string.Empty` |  |
| Semi Major Axis Meters (`m_SemiMajorAxisMeters`) | `string` | `string.Empty` |  |
| Orbital Period Seconds (`m_OrbitalPeriodSeconds`) | `string` | `string.Empty` |  |
| Eccentricity (`m_Eccentricity`) | `string` | `"0"` |  |
| Orbital Inclination Degrees (`m_OrbitalInclinationDegrees`) | `string` | `"0"` |  |

### [OmniRadialShaderSubstitutes](../CSharp/Editor/conversion/omni-radial-shader-substitutes.md)

| 項目 | 型 | 既定値 | 属性 |
| --- | --- | --- | --- |
| Entries (`entries`) | `List<Entry>` | `new List<Entry>()` |  |

### [OmniCustomShaderConversionConfirmations](../CSharp/Editor/conversion/omni-custom-shader-conversion-confirmations.md)

| 項目 | 型 | 既定値 | 属性 |
| --- | --- | --- | --- |
| Entries (`entries`) | `List<Entry>` | `new List<Entry>()` |  |

### [OmniRadialGraphWarningAcknowledgements](../CSharp/Editor/conversion/omni-radial-graph-warning-acknowledgements.md)

| 項目 | 型 | 既定値 | 属性 |
| --- | --- | --- | --- |
| Entries (`entries`) | `List<Entry>` | `new List<Entry>()` |  |
<!-- END GENERATED:api-index -->
