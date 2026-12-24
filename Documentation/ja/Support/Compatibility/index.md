---
id: support.compatibility
status: draft
description: "Unity と URP の版、ビルド対象と Graphics API、Rendering Path の対応状況の表。"
---
# 対応表

Omni 0.1.0 の対応状況です。状態は次の 5 つに分けます。

| 状態 | 意味 |
| --- | --- |
| 対応 | 検証済みで、正式にサポートする |
| 部分対応 | 動くが、制限がある(制限を併記する) |
| 実験的 | 配布するが、正式にはサポートしない。変わることがある |
| 未対応 | 動かない。多くは、ビルドや切替の時点で止まる |
| 未検証 | 止めはしないが、動作を確かめていない |

## Unity と URP の版

<!-- BEGIN GENERATED:compatibility-versions (自動生成。手で直さない) -->
### 開発と検証に使っている版

Omni をこの組み合わせで開発し、検証しています。

| 項目 | 版 |
| --- | --- |
| Unity | `6000.6.12f1` |
| Universal RP | `17.6.0` |
| Shader Graph | `17.6.0` |
| Visual Effect Graph | `17.6.0` |
| Input System | `1.20.1` |
| Timeline (任意) | `6.6.0` |
| Cinemachine (任意) | `6.6.0` |
| Burst | `2.0.0` |
| Mathematics | `1.4.0` |
| Entities (任意) | `6.6.0` |
| Entities Graphics (任意) | `6.6.0` |

### パッケージが指定する最低の Unity

`6000.6.0f1` 以上の Unity へ導入できます。導入できることと、すべての機能が検証済みであることは別です。

### 同梱するシェーダー変換器

変換器は、プロジェクトが解決した URP と関連パッケージの内容が一致する場合に使えます。「代表確認済み」は、Grass の検証用コピーで変換・復元と Direct3D 12 の代表描画を確認した状態です。全サンプルと Player の正式受入結果は別途確認します。

| Unity | Universal RP | URP Config | Shader Graph | 変換の対象 | 代表描画 |
| --- | --- | --- | --- | --- | --- |
| `6000.6.8f1` | `17.6.0` | `17.6.0` | `17.6.0` | ShaderLab、Shader Graph、Terrain、SSAO、Screen Space Shadows | 確認済み |
| `6000.6.8f1` | `17.6.0` | `17.0.1` | `17.6.0` | ShaderLab、Shader Graph、Terrain、SSAO、Screen Space Shadows | 確認済み |
| `6000.6.9f1` | `17.6.0` | `17.6.0` | `17.6.0` | ShaderLab、Shader Graph、Terrain、SSAO、Screen Space Shadows | 確認済み |
| `6000.6.9f1` | `17.6.0` | `17.0.1` | `17.6.0` | ShaderLab、Shader Graph、Terrain、SSAO、Screen Space Shadows | 確認済み |
| `6000.6.10f1` | `17.6.0` | `17.6.0` | `17.6.0` | ShaderLab、Shader Graph、Terrain、SSAO、Screen Space Shadows | 確認済み |
| `6000.6.10f1` | `17.6.0` | `17.0.1` | `17.6.0` | ShaderLab、Shader Graph、Terrain、SSAO、Screen Space Shadows | 確認済み |
| `6000.6.11f1` | `17.6.0` | `17.6.0` | `17.6.0` | ShaderLab、Shader Graph、Terrain、SSAO、Screen Space Shadows | 確認済み |
| `6000.6.11f1` | `17.6.0` | `17.0.1` | `17.6.0` | ShaderLab、Shader Graph、Terrain、SSAO、Screen Space Shadows | 確認済み |
| `6000.6.12f1` | `17.6.0` | `17.6.0` | `17.6.0` | ShaderLab、Shader Graph、Terrain、SSAO、Screen Space Shadows | 確認済み |
| `6000.6.12f1` | `17.6.0` | `17.0.1` | `17.6.0` | ShaderLab、Shader Graph、Terrain、SSAO、Screen Space Shadows | 確認済み |
| `6000.7.1f1` | `17.7.0` | `17.7.0` | `17.7.0` | ShaderLab、Shader Graph、Terrain、SSAO、Screen Space Shadows | 記録なし |

### Unity と URP の系列(Unity 公式)

Unity の版ごとに、対応する URP の系列が決まっています(2026-11-27 に確認)。

| Unity | Universal RP | 出典 |
| --- | --- | --- |
| 6000.0 | 17.0 | <https://docs.unity3d.com/Packages/com.unity.render-pipelines.universal@17.0/manual/index.html> |
| 6000.1 | 17.1 | <https://docs.unity3d.com/Packages/com.unity.render-pipelines.universal@17.1/manual/index.html> |
| 6000.2 | 17.2 | <https://docs.unity3d.com/Packages/com.unity.render-pipelines.universal@17.2/manual/index.html> |
| 6000.3 | 17.3 | <https://docs.unity3d.com/Packages/com.unity.render-pipelines.universal@17.3/manual/index.html> |
| 6000.4 | 17.4 | <https://docs.unity3d.com/Packages/com.unity.render-pipelines.universal@17.4/manual/index.html> |
| 6000.5 | 17.5 | <https://docs.unity3d.com/Packages/com.unity.render-pipelines.universal@17.5/manual/index.html> |
| 6000.6 | 17.6 | <https://docs.unity3d.com/Packages/com.unity.render-pipelines.universal@17.6/manual/index.html> |
| 6000.7 | 17.7 | <https://docs.unity3d.com/Packages/com.unity.render-pipelines.universal@17.7/manual/index.html> |

### 手元で観測した組み合わせ(未対応の版を含む)

次は観測の記録で、対応を意味しません。

| Unity | Universal RP | 観測の方法 |
| --- | --- | --- |
| `7000.0.0a8` | `17.7.0` | `projectLockFile` |
| `7000.0.0a16` | `17.7.0` | `editorBundledPackage` |
<!-- END GENERATED:compatibility-versions -->

## ビルド対象と Graphics API

対数描画のシェーダーは Shader Model 4.5(OpenGL ES 3.1 相当)を必要とします。`RadialCamera` を含む Scene の Player のビルドは、未対応の対象のときに、ビルドの開始の時点で止まります。

| ビルド対象と Graphics API | 状態 | 補足 |
| --- | --- | --- |
| Windows(Direct3D 12) | 対応 | 受入済み |
| Web(WebGPU だけ) | 対応 | デモで受入済み。Auto Graphics API を外し、WebGL 2 を一覧から外す |
| Windows(Direct3D 11) | 対応の対象外 | ビルドは止めない |
| macOS(Metal) | 未検証 | ビルドは止めない |
| Linux(Vulkan、OpenGL Core) | 未検証 | ビルドは止めない |
| コンソール | 未検証 | ビルドは止めない |
| Android、iOS、tvOS、visionOS | 未対応 | ビルドが止まる |
| WebGL 2、OpenGL ES 3.0、macOS の OpenGL | 未対応 | Shader Model 4.5 未満のため、ビルドが止まる |

## Rendering Path

| Rendering Path | 状態 | 補足 |
| --- | --- | --- |
| Forward | 対応 | Forward のカメラがあるあいだ、Scene BRG(一括描画)は止まり、通常の描画になる([描画と照明の症状](../Troubleshooting/rendering-and-lighting.md)) |
| Forward+ | 対応 | Scene BRG も使える |
| Deferred、Deferred+ | 未対応 | ビルドが止まる |

## まだ表にしていない項目

次の対応状況は、この表にまだ入っていません。それぞれのページを見てください。

- シェーダーごとの対応: [シェーダーの管理](../../02_UserGuide/shaders.md)
- 照明の機能ごとの対応: [ライティング](../../02_UserGuide/lighting.md)
- エフェクトごとの対応: ユーザーガイドの各ページ

## 根拠にしたソース

| 内容 | ファイル |
| --- | --- |
| 版の表 | `ProjectSettings/ProjectVersion.txt`、`Packages/manifest.json`、`Packaging/packages.json`、`Assets/Omni/Core/VersionedUrp~/Compatibility`、`Assets/Omni/Core/Documentation/UrpCompatibility.json`(自動で作る) |
| ビルド対象と Graphics API、Rendering Path | `Assets/Omni/Core/Documentation/README.md`、`Assets/Omni/Core/Documentation/KnownBehaviours.md` |
