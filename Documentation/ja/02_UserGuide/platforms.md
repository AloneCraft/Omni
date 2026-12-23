---
id: guide.platforms
status: draft
description: "ビルド対象と Graphics API ごとに Omni がどう扱うか(止める・止めない)と、Web(WebGPU)で必要な Player Settings。対応状況の表は対応表にあります。"
---
# プラットフォームの互換性

対数レンダリングのシェーダーは、Shader Model 4.5(OpenGL ES 3.1 相当)を必要とします。対応していない対象は、Player のビルドの**開始の時点**で止まります。

**対応状況の表(対応・未検証・未対応)は、[対応表](../Support/Compatibility/index.md)にあります。** このページでは表を繰り返さず、Omni がそれぞれの対象でどう動くかと、設定の仕方を説明します。

## 目的

自分のビルド対象で、対数レンダリングの Player が作れるかを確かめ、必要な設定を知ることです。

## 使う場面

- 新しいビルド対象(Web、macOS など)へビルドする前に、扱いを確かめるとき。
- ビルドが対応外の対象で止まったとき。
- Web(WebGPU)向けにビルドするとき。

## Omni の扱い

対象のビルドが、`RadialCamera` を含む Scene を持つときの動きです。

| 対象 | Omni の動き |
| --- | --- |
| 検証済みの対象(対応表で「対応」) | ビルドできる |
| 検証していない対象(対応表で「未検証」) | ビルドは止めません。動作は確かめていません |
| モバイル(Android、iOS)、tvOS、visionOS | ビルドが止まる |
| WebGL 2(Auto Graphics API が有効、または WebGPU 以外が含まれる) | ビルドが止まる |
| Graphics API に OpenGL ES 3.0 が含まれる | ビルドが止まる |
| macOS で Graphics API に OpenGL が含まれる | ビルドが止まる(Metal を使う) |

どの対象がどの状態かは、[対応表](../Support/Compatibility/index.md)の「ビルド対象と Graphics API」を見てください。

止まるときの Console のメッセージは、対象と直し方を含みます。たとえばモバイルでは「Omni 0.1 does not support logarithmic rendering on …」と出ます。メッセージの一覧は[ビルド](build.md)にあります。

## 操作

### Web(WebGPU)向けにビルドする

1. Build Settings で、ビルド対象を Web にします。
2. Project Settings > Player > Web > Other Settings を開きます。
3. **Auto Graphics API** を外します。
4. Graphics APIs の一覧を、**WebGPU だけ**にします。WebGL 2 を一覧から外します。
5. ビルドします。

Auto Graphics API が有効なまま、または WebGPU 以外が一覧に残っていると、「Omni Radial shaders require Shader Model 4.5, which WebGL 2 cannot run」というメッセージでビルドが止まります。

WebGPU の実行には、WebGPU に対応したブラウザー(Chrome、Edge など)が要ります。

### macOS 向けにビルドする

Graphics API は Metal を使います。macOS の OpenGL を含めると、ビルドが止まります。Metal は未検証です。

### Windows 向けにビルドする

Direct3D 12 が受入済みの経路です。Direct3D 11 は対応の対象外です(ビルドは止まりません)。

## 設定項目

| 項目 | 意味 | 既定値 | 範囲 |
| --- | --- | --- | --- |
| Auto Graphics API(Player Settings) | 対象の Graphics API を自動で選ぶ | プラットフォームごとの既定 | 有効 / 無効(Web では無効にする) |
| Graphics APIs(Player Settings) | ビルドに含める Graphics API | プラットフォームごとの既定 | Web: WebGPU だけ。macOS: Metal。OpenGL ES 3.0 は含めない |

## 設定を変えたときの結果

- Web で Auto Graphics API を外して WebGPU だけにすると、ビルドの検査を通ります。
- Graphics API に OpenGL ES 3.0 や、macOS の OpenGL を足すと、ビルドが止まります。

## ほかの機能との関係

- ビルドの手順と止まる条件は[ビルド](build.md)です。
- Rendering Path は[Forward と Forward+](forward-and-forward-plus.md)、URP の設定は[レンダリングパイプラインの設定](rendering-pipeline.md)です。
- Unity と URP の版の対応は[対応表](../Support/Compatibility/index.md)にあります。

## 注意

- 主な検証環境は Windows の Editor と Player です。
- Web の受入は、デモで行いました。製品の描画の統合回帰を WebGPU で行う受入は、Unity 6.6 へ移行した後は、まだ行っていません(開発の記録)。
- 検証していない対象でビルドが通っても、動作は保証されません。
- 対応環境を広げる予定を、このページでは約束しません。

## 関連

- [対応表](../Support/Compatibility/index.md)
- [ビルド](build.md)
- [ビルドと環境の症状](../Support/Troubleshooting/build-and-platform.md)
- [制限事項](limitations.md)
