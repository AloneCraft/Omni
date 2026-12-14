# URP ConversionTests 11 構成（コーパス ID: `convdecal`, `convssao`, `convfplus`, `convfwd`, `convlarge`, `convrg`, `convsss`, `convsssfp`, `convsssfwd`, `convsssoff`, `convxr`）

## 1. 概要・対象シーン

- **プロジェクト概要**: URP 各種レンダリング設定（Forward / Forward+ / RenderGraph / Screen Space Shadows ON・OFF / Decals / SSAO / LargeWorld / XR Interaction Toolkit）における Omni 変換・描画整合性を網羅検証する 11 構成コーパス（計 124 シーン枠）。
- **構成別の内訳**:
  - `convdecal` / `convssao`（各 26 シーン）: `ConversionTests` 8 シーン ＋ `URP Package Samples` 18 シーン
  - `convfplus` / `convfwd` / `convlarge` / `convrg` / `convsss` / `convsssfp` / `convsssfwd` / `convsssoff` / `convxr`（各 8 シーン）: `ConversionTests` 共通 8 シーンを各 URP パイプライン構成で検証

| コーパス ID | シーンパス | 前回整理 | 現行/追跡の状況 | 備考・対象外理由 |
| --- | --- | --- | --- | --- |
| `convdecal` | `Assets/ConversionTests/Scenes/Decals.unity` | 合格 | 合格 |  |
| `convdecal` | `Assets/ConversionTests/Scenes/LargeWorld.unity` | 合格 | 合格 |  |
| `convdecal` | `Assets/ConversionTests/Scenes/RenderGraphTint.unity` | 合格 | 合格 |  |
| `convdecal` | `Assets/ConversionTests/Scenes/RenderPath2D.unity` | 合格 | 合格 |  |
| `convdecal` | `Assets/ConversionTests/Scenes/RenderPath3D.unity` | 合格 | 合格 |  |
| `convdecal` | `Assets/ConversionTests/Scenes/ScreenSpaceShadows.unity` | 合格 | 合格 |  |
| `convdecal` | `Assets/ConversionTests/Scenes/SSAO.unity` | 合格 | 合格 |  |
| `convdecal` | `Assets/ConversionTests/Scenes/XRTest.unity` | 合格 | 合格 |  |
| `convdecal` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/CameraStacking/3D Skybox/3DSkybox.unity` | 合格 | 合格 |  |
| `convdecal` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/CameraStacking/MixedFOV/MixedFOV.unity` | 合格 | 合格 |  |
| `convdecal` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/CameraStacking/SplitScreen/SplitScreen.unity` | 合格 | 合格 |  |
| `convdecal` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/Decals/BlobShadow/BlobShadow.unity` | 合格 | 合格 |  |
| `convdecal` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/Decals/PaintSplat/PaintSplat.unity` | 合格 | 合格 |  |
| `convdecal` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/Decals/ProxyLighting/ProxyLighting.unity` | 合格 | 合格 |  |
| `convdecal` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/LensFlares/LensFlareShowroom.unity` | 合格 | 合格 |  |
| `convdecal` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/LensFlares/SunFlare.unity` | 合格 | 合格 |  |
| `convdecal` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/Lighting/Reflection Probes/Reflection Probes.unity` | 合格 | 合格 |  |
| `convdecal` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/AmbientOcclusion/AmbientOcclusion.unity` | 合格 | 合格 |  |
| `convdecal` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/BlitToRTHandle/BlitToRTHandle.unity` | 合格 | 合格 |  |
| `convdecal` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/DepthBlit/DepthBlit.unity` | 合格 | 合格 |  |
| `convdecal` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/DistortTunnel/DistortTunnel.unity` | 不合格 | 合格 | 標準との画像比較で許容画素数を超過した |
| `convdecal` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/GlitchEffect/GlitchEffect.unity` | 不合格 | 不合格 | 標準との画像比較で許容画素数を超過した |
| `convdecal` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/KeepFrame/KeepFrame.unity` | 判定不能 | 合格 | Standard image is near-uniform (0.0000% non-background) |
| `convdecal` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/OcclusionEffect/OcclusionEffect.unity` | 合格 | 合格 |  |
| `convdecal` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/TrailEffect/TrailEffect.unity` | 判定不能 | 合格 | Standard image is near-uniform (0.4275% non-background) |
| `convdecal` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/Shaders/Lit/Lit.unity` | 合格 | 合格 |  |
| `convssao` | `Assets/ConversionTests/Scenes/Decals.unity` | 合格 | 合格 |  |
| `convssao` | `Assets/ConversionTests/Scenes/LargeWorld.unity` | 合格 | 合格 |  |
| `convssao` | `Assets/ConversionTests/Scenes/RenderGraphTint.unity` | 合格 | 合格 |  |
| `convssao` | `Assets/ConversionTests/Scenes/RenderPath2D.unity` | 合格 | 合格 |  |
| `convssao` | `Assets/ConversionTests/Scenes/RenderPath3D.unity` | 合格 | 合格 |  |
| `convssao` | `Assets/ConversionTests/Scenes/ScreenSpaceShadows.unity` | 合格 | 合格 |  |
| `convssao` | `Assets/ConversionTests/Scenes/SSAO.unity` | 合格 | 合格 |  |
| `convssao` | `Assets/ConversionTests/Scenes/XRTest.unity` | 合格 | 合格 |  |
| `convssao` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/CameraStacking/3D Skybox/3DSkybox.unity` | 合格 | 合格 |  |
| `convssao` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/CameraStacking/MixedFOV/MixedFOV.unity` | 合格 | 合格 |  |
| `convssao` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/CameraStacking/SplitScreen/SplitScreen.unity` | 合格 | 合格 |  |
| `convssao` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/Decals/BlobShadow/BlobShadow.unity` | 合格 | 合格 |  |
| `convssao` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/Decals/PaintSplat/PaintSplat.unity` | 合格 | 合格 |  |
| `convssao` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/Decals/ProxyLighting/ProxyLighting.unity` | 合格 | 合格 |  |
| `convssao` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/LensFlares/LensFlareShowroom.unity` | 合格 | 合格 |  |
| `convssao` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/LensFlares/SunFlare.unity` | 合格 | 合格 |  |
| `convssao` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/Lighting/Reflection Probes/Reflection Probes.unity` | 合格 | 合格 |  |
| `convssao` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/AmbientOcclusion/AmbientOcclusion.unity` | 合格 | 合格 |  |
| `convssao` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/BlitToRTHandle/BlitToRTHandle.unity` | 合格 | 合格 |  |
| `convssao` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/DepthBlit/DepthBlit.unity` | 合格 | 合格 |  |
| `convssao` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/DistortTunnel/DistortTunnel.unity` | 不合格 | 合格 | 標準との画像比較で許容画素数を超過した |
| `convssao` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/GlitchEffect/GlitchEffect.unity` | 不合格 | 不合格 | 標準との画像比較で許容画素数を超過した |
| `convssao` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/KeepFrame/KeepFrame.unity` | 判定不能 | 合格 | Standard image is near-uniform (0.0000% non-background) |
| `convssao` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/OcclusionEffect/OcclusionEffect.unity` | 合格 | 合格 |  |
| `convssao` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/TrailEffect/TrailEffect.unity` | 判定不能 | 合格 | Standard image is near-uniform (0.4275% non-background) |
| `convssao` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/Shaders/Lit/Lit.unity` | 合格 | 合格 |  |
| `convfplus` | `Assets/ConversionTests/Scenes/Decals.unity` | 合格 | 合格 |  |
| `convfplus` | `Assets/ConversionTests/Scenes/LargeWorld.unity` | 合格 | 合格 |  |
| `convfplus` | `Assets/ConversionTests/Scenes/RenderGraphTint.unity` | 合格 | 合格 |  |
| `convfplus` | `Assets/ConversionTests/Scenes/RenderPath2D.unity` | 合格 | 合格 |  |
| `convfplus` | `Assets/ConversionTests/Scenes/RenderPath3D.unity` | 合格 | 合格 |  |
| `convfplus` | `Assets/ConversionTests/Scenes/ScreenSpaceShadows.unity` | 合格 | 合格 |  |
| `convfplus` | `Assets/ConversionTests/Scenes/SSAO.unity` | 合格 | 合格 |  |
| `convfplus` | `Assets/ConversionTests/Scenes/XRTest.unity` | 合格 | 合格 |  |
| `convfwd` | `Assets/ConversionTests/Scenes/Decals.unity` | 合格 | 合格 |  |
| `convfwd` | `Assets/ConversionTests/Scenes/LargeWorld.unity` | 合格 | 合格 |  |
| `convfwd` | `Assets/ConversionTests/Scenes/RenderGraphTint.unity` | 合格 | 合格 |  |
| `convfwd` | `Assets/ConversionTests/Scenes/RenderPath2D.unity` | 合格 | 合格 |  |
| `convfwd` | `Assets/ConversionTests/Scenes/RenderPath3D.unity` | 合格 | 合格 |  |
| `convfwd` | `Assets/ConversionTests/Scenes/ScreenSpaceShadows.unity` | 合格 | 合格 |  |
| `convfwd` | `Assets/ConversionTests/Scenes/SSAO.unity` | 合格 | 合格 |  |
| `convfwd` | `Assets/ConversionTests/Scenes/XRTest.unity` | 合格 | 合格 |  |
| `convlarge` | `Assets/ConversionTests/Scenes/Decals.unity` | 合格 | 合格 |  |
| `convlarge` | `Assets/ConversionTests/Scenes/LargeWorld.unity` | 合格 | 合格 |  |
| `convlarge` | `Assets/ConversionTests/Scenes/RenderGraphTint.unity` | 合格 | 合格 |  |
| `convlarge` | `Assets/ConversionTests/Scenes/RenderPath2D.unity` | 合格 | 合格 |  |
| `convlarge` | `Assets/ConversionTests/Scenes/RenderPath3D.unity` | 合格 | 合格 |  |
| `convlarge` | `Assets/ConversionTests/Scenes/ScreenSpaceShadows.unity` | 合格 | 合格 |  |
| `convlarge` | `Assets/ConversionTests/Scenes/SSAO.unity` | 合格 | 合格 |  |
| `convlarge` | `Assets/ConversionTests/Scenes/XRTest.unity` | 合格 | 合格 |  |
| `convrg` | `Assets/ConversionTests/Scenes/Decals.unity` | 合格 | 合格 |  |
| `convrg` | `Assets/ConversionTests/Scenes/LargeWorld.unity` | 合格 | 合格 |  |
| `convrg` | `Assets/ConversionTests/Scenes/RenderGraphTint.unity` | 合格 | 合格 |  |
| `convrg` | `Assets/ConversionTests/Scenes/RenderPath2D.unity` | 合格 | 合格 |  |
| `convrg` | `Assets/ConversionTests/Scenes/RenderPath3D.unity` | 合格 | 合格 |  |
| `convrg` | `Assets/ConversionTests/Scenes/ScreenSpaceShadows.unity` | 合格 | 合格 |  |
| `convrg` | `Assets/ConversionTests/Scenes/SSAO.unity` | 合格 | 合格 |  |
| `convrg` | `Assets/ConversionTests/Scenes/XRTest.unity` | 合格 | 合格 |  |
| `convsss` | `Assets/ConversionTests/Scenes/Decals.unity` | 合格 | 合格 |  |
| `convsss` | `Assets/ConversionTests/Scenes/LargeWorld.unity` | 合格 | 合格（人間確認） |  |
| `convsss` | `Assets/ConversionTests/Scenes/RenderGraphTint.unity` | 合格 | 合格 |  |
| `convsss` | `Assets/ConversionTests/Scenes/RenderPath2D.unity` | 合格 | 合格 |  |
| `convsss` | `Assets/ConversionTests/Scenes/RenderPath3D.unity` | 合格 | 合格 |  |
| `convsss` | `Assets/ConversionTests/Scenes/ScreenSpaceShadows.unity` | 合格 | 合格 |  |
| `convsss` | `Assets/ConversionTests/Scenes/SSAO.unity` | 合格 | 合格（人間確認） |  |
| `convsss` | `Assets/ConversionTests/Scenes/XRTest.unity` | 合格 | 合格 |  |
| `convsssfp` | `Assets/ConversionTests/Scenes/Decals.unity` | 合格 | 合格 |  |
| `convsssfp` | `Assets/ConversionTests/Scenes/LargeWorld.unity` | 合格 | 合格（人間確認） |  |
| `convsssfp` | `Assets/ConversionTests/Scenes/RenderGraphTint.unity` | 合格 | 合格 |  |
| `convsssfp` | `Assets/ConversionTests/Scenes/RenderPath2D.unity` | 合格 | 合格 |  |
| `convsssfp` | `Assets/ConversionTests/Scenes/RenderPath3D.unity` | 合格 | 合格 |  |
| `convsssfp` | `Assets/ConversionTests/Scenes/ScreenSpaceShadows.unity` | 合格 | 合格 |  |
| `convsssfp` | `Assets/ConversionTests/Scenes/SSAO.unity` | 合格 | 合格（人間確認） |  |
| `convsssfp` | `Assets/ConversionTests/Scenes/XRTest.unity` | 合格 | 合格 |  |
| `convsssfwd` | `Assets/ConversionTests/Scenes/Decals.unity` | 合格 | 合格 |  |
| `convsssfwd` | `Assets/ConversionTests/Scenes/LargeWorld.unity` | 合格 | 合格（人間確認） |  |
| `convsssfwd` | `Assets/ConversionTests/Scenes/RenderGraphTint.unity` | 合格 | 合格 |  |
| `convsssfwd` | `Assets/ConversionTests/Scenes/RenderPath2D.unity` | 合格 | 合格 |  |
| `convsssfwd` | `Assets/ConversionTests/Scenes/RenderPath3D.unity` | 合格 | 合格 |  |
| `convsssfwd` | `Assets/ConversionTests/Scenes/ScreenSpaceShadows.unity` | 合格 | 合格 |  |
| `convsssfwd` | `Assets/ConversionTests/Scenes/SSAO.unity` | 合格 | 合格（人間確認） |  |
| `convsssfwd` | `Assets/ConversionTests/Scenes/XRTest.unity` | 合格 | 合格 |  |
| `convsssoff` | `Assets/ConversionTests/Scenes/Decals.unity` | 合格 | 合格 |  |
| `convsssoff` | `Assets/ConversionTests/Scenes/LargeWorld.unity` | 合格 | 合格（人間確認） |  |
| `convsssoff` | `Assets/ConversionTests/Scenes/RenderGraphTint.unity` | 合格 | 合格 |  |
| `convsssoff` | `Assets/ConversionTests/Scenes/RenderPath2D.unity` | 合格 | 合格 |  |
| `convsssoff` | `Assets/ConversionTests/Scenes/RenderPath3D.unity` | 合格 | 合格 |  |
| `convsssoff` | `Assets/ConversionTests/Scenes/ScreenSpaceShadows.unity` | 合格 | 合格 |  |
| `convsssoff` | `Assets/ConversionTests/Scenes/SSAO.unity` | 合格 | 合格（人間確認） |  |
| `convsssoff` | `Assets/ConversionTests/Scenes/XRTest.unity` | 合格 | 合格 |  |
| `convxr` | `Assets/ConversionTests/Scenes/Decals.unity` | 合格 | 合格 |  |
| `convxr` | `Assets/ConversionTests/Scenes/LargeWorld.unity` | 合格 | 合格（人間確認） |  |
| `convxr` | `Assets/ConversionTests/Scenes/RenderGraphTint.unity` | 合格 | 合格 |  |
| `convxr` | `Assets/ConversionTests/Scenes/RenderPath2D.unity` | 合格 | 合格 |  |
| `convxr` | `Assets/ConversionTests/Scenes/RenderPath3D.unity` | 合格 | 合格 |  |
| `convxr` | `Assets/ConversionTests/Scenes/ScreenSpaceShadows.unity` | 合格 | 合格 |  |
| `convxr` | `Assets/ConversionTests/Scenes/SSAO.unity` | 合格 | 合格（人間確認） |  |
| `convxr` | `Assets/ConversionTests/Scenes/XRTest.unity` | 合格 | 合格 |  |

## 2. 再インポート時の注意点・必須手順

- **依存アセット参照の確認（`sample_dependency_policy.json`）**:
  - `Assets/ConversionTests/Scenes/Decals.unity` および `SSAO.unity` は、`Assets/Samples/Universal RP/{urp}/URP Package Samples/` 配下の 7 資産（`Floor.mat`, `Blue.mat`, `LightGray.mat`, `BlobShadow_Mat.mat`, `BlobShadow_Graph.shadergraph`, `Capsule.controller`, `BlobShadowAnimation.anim`）を GUID 参照します。
  - 再インポート時は `URP Package Samples` を同じ URP バージョンで導入し、`Tools/SampleProjectAcceptance/sample_dependency_policy.json` の GUID 参照切れが 0 件であることを確認してください。
- **重複 4 シーンの共通条件**: `convdecal` / `convssao` / `urp` の `TrailEffect`・`KeepFrame`・`GlitchEffect`・`DistortTunnel` は同一 SHA-256 のシーンですが、Graphics/Quality Settings が異なるため各プロジェクトで独立検証します。
- **既承認の境界許容**: `SSAO` の建物の縁 1 画素（`convrg` は着色版 1 画素）、`LargeWorld` 左列最上段下辺の輪郭 1 画素、`convdecal`/`convssao` の `Lit` 比較画像が利用者承認済みです。

## 3. 保証できた範囲

- **Editor（Unity 6000.6.8f1 / URP 17.6.0）**:
  - 現行採点条件（既承認境界画素反映）では、`convfplus` / `convfwd` / `convlarge` / `convrg` が **各 8/8 合格**、`convdecal` / `convssao` が **各 25/26 合格**（残 1 件は `GlitchEffect`）。
  - `convsss` / `convsssfp` / `convsssfwd` / `convsssoff` / `convxr` は追跡計測で **各 8/8 合格**（機械 6 + 人間確認 2）。
  - `DistortTunnel` は `convdecal` / `convssao` ともに通常・近接で 0 画素差合格。

## 4. 既知の不具合・限界・未検証

- **`convdecal` / `convssao` の `GlitchEffect`**: `URPPackageSamples.md` と同様、ラスタ深度対照（32/39 px）の生成器統合と正式再測定が未完了。
- **`convdecal / PaintSplat` の反射プローブ Far 回帰注意**: 反射プローブ Far 拡張試作では青いデカールが部分欠落（3 → 6,012 px）した履歴があるため、Far 変更時は要再検証。
- **`convsss` 以降の正式一括実行**: `s668-877d7f5d4f-direct` では `convsss` でメモリ 80.6% 超過により停止したため、正式一括 Run と Windows Player 受入が未完了。

## 5. 関連証跡

- 全体台帳: `TestResults/SceneParity-20261208/29サンプル.md` / `251シーン受入台帳.csv`
- 外部検証プロジェクト導入契約: [ExternalVerificationProjects.md](../ExternalVerificationProjects.md)
