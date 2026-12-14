# URP Package Samples 17.6.0（コーパス ID: `urp`）

## 1. 概要・対象シーン

- **公式プロジェクト**: Unity 公式 `com.unity.render-pipelines.universal` 17.6.0 Package Manager サンプル（`Assets/Samples/Universal RP/17.6.0/URP Package Samples/`、全 18 シーン）
- **主な検証対象**: CameraStacking（3DSkybox / MixedFOV / SplitScreen）、Decals（BlobShadow / PaintSplat / ProxyLighting）、LensFlares、Reflection Probes、RendererFeatures（AO / BlitToRTHandle / DepthBlit / DistortTunnel / GlitchEffect / KeepFrame / OcclusionEffect / TrailEffect）、Lit Shader

| コーパス ID | シーンパス | 前回整理 | 現行/追跡の状況 | 備考・対象外理由 |
| --- | --- | --- | --- | --- |
| `urp` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/CameraStacking/3D Skybox/3DSkybox.unity` | 合格 | 合格 |  |
| `urp` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/CameraStacking/MixedFOV/MixedFOV.unity` | 合格 | 人間確認待ち |  |
| `urp` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/CameraStacking/SplitScreen/SplitScreen.unity` | 合格 | 合格 |  |
| `urp` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/Decals/BlobShadow/BlobShadow.unity` | 合格 | 合格 |  |
| `urp` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/Decals/PaintSplat/PaintSplat.unity` | 合格 | 合格（人間確認） |  |
| `urp` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/Decals/ProxyLighting/ProxyLighting.unity` | 合格 | 合格 |  |
| `urp` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/LensFlares/LensFlareShowroom.unity` | 合格 | 合格 |  |
| `urp` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/LensFlares/SunFlare.unity` | 合格 | 合格 |  |
| `urp` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/Lighting/Reflection Probes/Reflection Probes.unity` | 合格 | 合格 |  |
| `urp` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/AmbientOcclusion/AmbientOcclusion.unity` | 合格 | 合格 |  |
| `urp` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/BlitToRTHandle/BlitToRTHandle.unity` | 合格 | 合格 |  |
| `urp` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/DepthBlit/DepthBlit.unity` | 合格 | 合格 |  |
| `urp` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/DistortTunnel/DistortTunnel.unity` | 不合格 | 合格 | 標準との画像比較で許容画素数を超過した |
| `urp` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/GlitchEffect/GlitchEffect.unity` | 不合格 | 不合格 | 標準との画像比較で許容画素数を超過した |
| `urp` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/KeepFrame/KeepFrame.unity` | 判定不能 | 合格 | Standard image is near-uniform (0.0000% non-background) |
| `urp` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/OcclusionEffect/OcclusionEffect.unity` | 合格 | 合格 |  |
| `urp` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/TrailEffect/TrailEffect.unity` | 判定不能 | 合格 | Standard image is near-uniform (0.4275% non-background) |
| `urp` | `Assets/Samples/Universal RP/17.6.0/URP Package Samples/Shaders/Lit/Lit.unity` | 合格 | 合格（人間確認） |  |

## 2. 再インポート時の注意点・必須手順

- **既定パス維持**: `Assets/Samples/Universal RP/<version>/URP Package Samples/` に配置し、GUID と元ファイルを変更しません。
- **前提 URP 資産の切替（`PackageSamplesURPAsset`）**: サンプルの Camera は `PackageSamplesURPAsset` の Renderer 一覧（16 本）を番号参照し、`CheckAssignedRenderPipelineAsset` が別資産時に全カメラを停止します。開発環境では `Assets/Developer/Editor/ProjectMaintenance/OmniScenePipelineRequirements.asset` に登録し、`OmniScenePipelineSwitcher` で読み込み中のみ切り替えます（保存・ビルドへ持ち込まない）。
- **Forward+ への一時切替**: Samples の Renderer は既定で Forward であり Scene BRG が使えず Legacy になるため、登録表の `forwardPlusWhileLoaded` を有効にして読み込み中のみメモリ上で Forward+ 化します（元資産は未変更）。
- **変換不能 Shader の代替登録**: 固定機能の `3DText.shader` は変換不可のため、開発環境登録表 `Assets/Developer/Verification/UrpPackageSamples/OmniRadialShaderSubstitutes.asset` で代替 URP Shader を指定して切り替えます。
- **履歴系・距離系シーンの撮影手順**:
  - `KeepFrame` / `TrailEffect` は 1 フレーム撮影では背景一様になり判定不能となるため、履歴寄与を確認できる複数フレーム手順で撮影します。
  - `DistortTunnel` は通常視点と近接視点の 2 距離（各 1 秒・2 秒）の両方を必須とします。

## 3. 保証できた範囲

- **Editor（追跡計測・個別検証、Unity 6000.6.8f1 / URP 17.6.0）**:
  - 18 シーン中 14 シーンが機械判定合格、2 シーン（`PaintSplat` / `Lit`）が人間確認合格。
  - `KeepFrame`・`TrailEffect` は履歴寄与ありの隔離検証で 5 工程 0 画素差を確認。
  - `DistortTunnel` は署名済み `877d7f5d...` で通常（1,206 → 0 px）・近接（0 px）ともに全工程合格、標準復元完全一致、噴射軌跡の描画寄与（通常 2,957 px / 近接 12,579 px）を確認。

## 4. 既知の不具合・限界・未検証

- **`GlitchEffect`**: 現行の通常対数深度では 817 / 806 画素差で不合格。上書き描画のみをラスタ深度化した対照で 32 / 39 画素へ改善し目視許容（2026-12-12）されているが、生成器本体への統合・遮蔽回帰・再署名後の正式合格は未確認。
- **`KeepFrame` / `LensFlareShowroom` の Scene BRG**: KeepFrame は Particle のみ、LensFlareShowroom は変換対象材質なしのため BRG 対象物体が存在しません。
- **Windows Player**: 統合候補での正式 Windows Player 受入は未完了。

## 5. 関連証跡

- 全体台帳: `TestResults/SceneParity-20261208/29サンプル.md` / `251シーン受入台帳.csv`
- 外部検証プロジェクト導入契約: [ExternalVerificationProjects.md](../ExternalVerificationProjects.md)
