---
id: support.troubleshooting-build
status: draft
description: "対応外のプラットフォームでビルドが止まる、2D が対数にならない、DOTS や Entities Graphics があると切替が止まる、の原因と直し方。"
---
# ビルドと環境の症状

ビルドが止まる、対象外の環境、2D や DOTS で切替が止まる、という症状を扱います。Deferred の Renderer でビルドが止まる場合は、[描画と照明の症状](rendering-and-lighting.md#deferreddeferred-の-renderer-を使うとビルドが止まる)を見てください。

## 対応していないプラットフォームでビルドが止まる

- **症状**: Android、iOS、tvOS、visionOS、WebGL 2、OpenGL ES 3.0 を含む設定で、RadialCamera を含む Scene のビルドが止まります。
- **原因**: Radial の Shader は、Shader Model 4.5(OpenGL ES 3.1 相当)を必要とします。モバイル(Android、iOS、tvOS、visionOS)は 0.1 では検証していないので、対象外として止めます。
- **確かめ方**: 止まったときのメッセージに、理由と現在の Graphics API の一覧が出ます。ビルドの開始時に止めます。
- **直し方**: Web は WebGPU だけを使います。Player Settings の Web の Other Settings で、Auto Graphics API を外し、WebGL 2 を一覧から外します。対応の一覧は[プラットフォーム](../../02_UserGuide/platforms.md)と[対応表](../Compatibility/index.md)を見てください。
- **標準の Unity では**: 標準の URP は、これらの環境でも動きます。Omni の対数描画の制約です。

## 2D(Sprite など)が対数にならない

- **症状**: Sprite や Mesh2D などの 2D 描画に、対数のワープが掛かりません。RadialCamera が有効な間、`Omni.Logical.Transform` の下にある 2D の Renderer は、そのカメラだけ非表示になります。
- **原因**: 0.1 では、2D の Shader と Renderer2D は、対数への変換の対象外です。
- **確かめ方**: Omni Manager で、2D の Material が「変換不要・対象外」になっています。変換も診断表示もされず、標準のまま残ります。
- **直し方**: 遠い位置の 2D は、RadialCamera の無い別のカメラで RenderTexture に描き、メインカメラで合成します。
- **標準の Unity では**: 標準の 2D は普通に動きます。

## DOTS／Entities Graphics を使うと切替が止まる

- **症状**: SubScene や Entities Graphics の描画があると、対数への切替が、理由を示して止まります。
- **原因**: Omni 0.1 は、DOTS／Entities Graphics の描画を対数の対象にしません。
- **確かめ方**: Scene 内の SubScene と、Editor の World の Entities Graphics の描画を数えて検出します。Camera・Material・VFX に触れる前に止めます。Entities パッケージが無い環境では、この検査は働きません。
- **直し方**: DOTS の物体は別の Scene に分けるか、0.1 の対象外として扱います。
- **標準の Unity では**: 標準の DOTS／Entities Graphics は普通に使えます。

## 関連

- [トラブルシューティング](index.md)
- [ビルド](../../02_UserGuide/build.md)
- [プラットフォーム](../../02_UserGuide/platforms.md)
- [対応表](../Compatibility/index.md)
- [できないこと](../../00_Overview/limitations.md)
- [不具合を報告する](report-an-issue.md)
