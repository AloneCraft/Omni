---
id: guide.build
status: draft
description: "対数レンダリングを使う Player のビルドの前に自動で行われる準備、BuildPipeline.BuildPlayer を直接呼ぶときの準備、ビルドが止まる条件とメッセージの読み方。"
---
# ビルド

対数レンダリングを使う Player のビルドは、ビルドの前に、対数版のシェーダーを自動で作ります。準備ができない、または対応外の設定があるときは、理由を示してビルドを**始める前に止めます**(Fail Closed)。

## 目的

対数レンダリングの Player が、正しい対数版のシェーダーと設定で作られるようにすることです。

## 使う場面

- 対数レンダリングを使う Scene を Player にビルドするとき。
- ビルドが止まり、理由を読みたいとき。
- 自分のビルドスクリプトから `BuildPipeline.BuildPlayer` を呼ぶとき。

## どのビルドが対象か

対数レンダリングを使うビルドだけが対象です。ビルドする Scene に、有効な `RadialCamera` がある場合や、Omni Manager が対数を記録している場合などです。無効な `RadialCamera` だけを持つ Scene(標準レンダリングへ戻し、記録も標準の状態)は、対数を使わないものとして扱います。

**対数を使わないビルドには、Omni は関与しません。** 準備も検査も行いません。そのビルドの Player は、Unity の Mesh Renderer で描きます。例外は、「標準描画の Windows x64 Player に Scene BRG を組み込む」をオンにしたビルドです。このときは Scene BRG で描き、その互換性と Shader variant を検査します([Omni Manager の Scene BRG](omni-manager-scene-brg.md))。

## 操作

### 通常のビルド

Build Settings の「Build」「Build And Run」では、自動で準備されます。

1. Build Settings で、ビルドする Scene を選び、ビルド対象(プラットフォーム)を選びます。
2. 「Build」または「Build And Run」を押します。
3. ビルドの前に、標準の URP のシェーダーの対数版が `Assets/Radial` に揃っているかを確かめ、足りない物を用意します。同梱の対数版は、作り直さずに使います。変換の保証の判定が、ビルドログに系統ごとに 1 行で出ます。
4. 準備ができなければ、Console に `[Omni][Build Preparation]` で理由が出て、ビルドは始まりません。

### スクリプトから `BuildPipeline.BuildPlayer` を呼ぶとき

`BuildPipeline.BuildPlayer` を直接呼ぶスクリプトでは、その前に `OmniRadialBuildPreparation.Prepare()` を呼びます。引数はビルドする Scene のパスの一覧です。省略すると、Build Settings で有効な Scene を使います。

```csharp
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build.Reporting;
using Omni.Editor.Build;

public static class MyBuild
{
    public static void Build()
    {
        var scenes = new List<string> { "Assets/Scenes/Main.unity" };

        // 対数版のシェーダーを用意する。用意できなければ BuildFailedException が出る。
        OmniRadialBuildPreparation.Prepare(scenes);

        var options = new BuildPlayerOptions
        {
            scenes = scenes.ToArray(),
            locationPathName = "Builds/Main.exe",
            target = BuildTarget.StandaloneWindows64,
        };
        BuildReport report = BuildPipeline.BuildPlayer(options);
    }
}
```

準備を呼ばずにビルドを始めると、次の場合は、ビルドの開始の時点で止まります。標準のシェーダーの対数版が揃っていない場合と、ビルドに入る Scene などが、無くなった対数版のシェーダーか、Omni が作る Material の複製を参照している場合です。メッセージに「Call OmniRadialBuildPreparation.Prepare() before building, or build from Build Settings」と出ます。

## ビルドが止まる条件

| 条件 | メッセージの手がかり | 直し方 |
| --- | --- | --- |
| 対数版の標準 URP のシェーダーが揃っていない | 「The Player build was stopped because the logarithmic versions of the standard URP Shaders are incomplete」 | `Prepare()` を呼ぶ、または Build Settings からビルドする |
| 変換できない Material・シェーダー・VFX が残っている | 「some items cannot be converted to logarithmic rendering」、Console の `[OmniShaderGen]` | Omni Manager で原因を直す。直せなければ「標準レンダリング」へ戻す |
| 変換の診断表示(黄色と黒の斜線)が未復元 | 「変換エラーの診断表示が未復元のためPlayer Buildを中止しました」 | 「標準レンダリング」で元に戻す |
| ビルド対象や Graphics API が対応外 | 「Omni 0.1 does not support logarithmic rendering on …」など | [プラットフォームの互換性](platforms.md) |
| Deferred / Deferred+ の Renderer がある | 「Omni supports only URP Forward and Forward+」 | Rendering Path を Forward+(または Forward)にする([Forward と Forward+](forward-and-forward-plus.md)) |
| URP 以外のパイプライン | 「Omni Radial requires Universal Render Pipeline for Player builds.」 | URP を使う |
| Strip Unused Variants が無効 | 「URP Global Settings の Strip Unused Variants が無効です」 | 有効にする |
| BatchRendererGroup Variants が Keep All にならない | 「BatchRendererGroup Variants が … BRG の variant が Player から除かれます」 | Project Settings > Graphics で Keep All にする |
| Shader variant が上限を超える | 「Shader variant上限超過」(1 つの Pass・stage で 65,536、累計で 500,000) | [レンダリングパイプラインの設定](rendering-pipeline.md)の「品質レベルの間でそろえる設定」 |
| Render Objects の上書き Pass が Scene BRG の契約を満たさない | 「Omni stopped the Player build: … Render Objects」 | その feature を無効にするか、Layer Mask を Nothing にする |
| BRG 用の Material が足りない、または古い | 「Open Omni Manager > Scene BRG, press "Generate Scene BRG sidecars" …」(日本語表示では「Scene BRG用Materialの全体生成」を押す案内) | Omni Manager の「一括描画(BRG)」タブで「Build SettingsのSceneを含めて全体生成…」を押してから、もう一度ビルドする |
| 対数の Scene と DOTS の SubScene が同じビルドにある | 「cannot build logarithmic rendering together with DOTS SubScenes」 | Scene を分けるか、対象外として扱う([制限事項](limitations.md)) |

メッセージは [Omni の表示言語](../APIReference/Configuration/editor-menus-and-shortcuts.md#omni-overlay)で出ます。上の手がかりの英語は、英語表示のときの文面です。

## 設定項目

ビルドのための Omni 専用の設定項目は、Inspector にはありません。次を使います。

| 項目 | 意味 | 既定値 | 範囲 |
| --- | --- | --- | --- |
| `OmniRadialBuildPreparation.Prepare` の引数 `scenePaths` | 対数版を用意する Scene のパス | `null`(Build Settings で有効な Scene) | Scene のパスの一覧 |

## 設定を変えたときの結果

- Scene の一覧を変えると、準備の対象も変わります。対数を使わない Scene だけにすると、準備は行われません。
- 標準レンダリングへ戻す切替をしたあとのビルドは、無効な `RadialCamera` だけなら、対数を使わないビルドとして扱われます。

## ほかの機能との関係

- 対象のプラットフォームは[プラットフォームの互換性](platforms.md)、URP の設定は[レンダリングパイプラインの設定](rendering-pipeline.md)です。
- 対数版のシェーダーの作り方は[シェーダー変換](shader-conversion.md)にあります。
- 生成物(`Assets/Radial`)は、バージョン管理とバックアップへ含めてください。生成物が無くなっても、対数用の Shader と Omni の Material の複製は対数への切り替えで、ベイクのデータは新しくベイクしたときに、いつも同じ GUID で作られます。

## 注意

- `BuildPipeline.BuildPlayer` を直接呼ぶとき、`Prepare()` を呼ばないと、ビルドが止まることがあります。
- 使っていない品質レベルの Renderer が原因でも、Deferred のためにビルドは止まります。
- Player での受入の範囲は、[対応表](../Support/Compatibility/index.md)を見てください。

## 関連

- [プラットフォームの互換性](platforms.md)
- [レンダリングパイプラインの設定](rendering-pipeline.md)
- [Forward と Forward+](forward-and-forward-plus.md)
- [Scene BRG](scene-brg.md)
- [ビルドと環境の症状](../Support/Troubleshooting/build-and-platform.md)
- [OmniRadialBuildPreparation(API)](../APIReference/CSharp/Editor/build/omni-radial-build-preparation.md)
