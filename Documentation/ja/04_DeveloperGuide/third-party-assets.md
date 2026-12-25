---
id: developer.third-party-assets
status: draft
description: "ほかのアセットのシェーダーと Material を対数描画に対応させる方法(代わりのシェーダー、外部 Material の供給元の登録)と、確かめた組み合わせ。確認していないアセットは対応済みと書かない。"
---
# ほかのアセットと連携する

Asset Store などのアセットを、Omni の対数描画で使う方法を書きます。結論を先に書きます。

- 対数描画に対応できるかは、アセットが**どんなシェーダーを使っているか**で決まります。アセットの名前では決まりません。
- 対応の方法は 2 つです。シェーダーを変換器に通す、または**代わりのシェーダー**を登録する。
- **確かめていないアセットは、対応済みと書きません。** このページの「確かめた組み合わせ」の表にあるものだけが、確かめたものです。

## 対応できるかを見分ける

アセットのシェーダーを、次の順に見ます。詳しい規則は[独自のシェーダーを対応させる](custom-shaders.md)にあります。

| アセットのシェーダー | 結果 |
| --- | --- |
| URP の標準シェーダー、URP 同梱の Shader Graph | 変換できる(保証表の対象) |
| URP 用の手書き HLSL(`Core.hlsl` を include し、頂点を URP の関数で作る) | 自動変換に任せ、確認する |
| Shader Graph(URP の Lit、Unlit、Fullscreen、Decal) | 変換できる([Shader Graph と連携する](shader-graph.md)) |
| Built-in 形式(CGPROGRAM、Surface Shader)、色を書く固定機能 | 変換できない。Shader Graph か、代わりのシェーダーへ |
| TextMesh Pro の既定の文字(`Distance Field`、`Mobile/Distance Field`) | 切り替えのときに、Omni の対数用の文字の Shader へ自動で替わる([TextMesh Pro の文字](../02_UserGuide/shader-graph.md#textmesh-pro-の文字)) |
| TextMesh Pro のほかの ShaderLab(Overlay、Bitmap など) | 変換せず拒否する。TMP_SDF-URP の Shader Graph を使うか、代わりのシェーダーを登録する |
| HDRP 専用、2D、Deferred 専用 | 対応できない |

アセットの `Packages/` 由来の Shader Graph は、`Assets/Radial/Packages/<パッケージ名>/` の下に写しが作られます。

## 方法 1: 代わりのシェーダーを登録する

変換できないシェーダーには、同じ見た目の URP HLSL シェーダーを自分で書き、**代わりのシェーダー**として登録します。

1. 元のシェーダーの全 Property を、同じ名前・同じ型で宣言した URP HLSL シェーダーを、別名で作る。
2. `Create > Omni > Radial Shader Substitutes` で資産を作り、元と代わりを登録する。
3. 対数へ切り替える。

登録が効くのは、`Assets/` か `Packages/` にあるシェーダーだけです。Unity 内蔵のシェーダーを使う Material には効きません。詳しくは[シェーダーの変換・注入の仕組みを使う](shader-injection.md)を見てください。

## 方法 2: 外部 Material の供給元を登録する

対数への切替は、ロード済みの Scene の Renderer、Terrain、Decal Projector から Material を集めます。Scene から**見えない永続 Material**(閉じた SubScene の依存 Material、実行時にコードで Entity を作る所有者の Material)は、集められません。

こうした Material を切替の対象にするには、**外部 Material の供給元**を登録します。

```csharp
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

public sealed class MyMaterialSource : Omni.Converter.IOmniExternalMaterialSource
{
    public Material[] Materials;

    public IEnumerable<Material> EnumerateMaterials() => Materials;
}

// 登録は Editor でだけ行う。解除するには、返ったハンドルを Dispose する。
// IDisposable handle = Omni.Converter.OmniExternalMaterialSources.Register(new MyMaterialSource { Materials = materials });
#endif
```

- 供給元は `IOmniExternalMaterialSource` を実装し、`EnumerateMaterials()` で切替の対象にする永続 Material を返します。`null` と重複は除かれます。永続でない Material(Scene 内で作ったものなど)は対象になりません。
- 登録は `OmniExternalMaterialSources.Register(source)` で行い、解除用の `IDisposable` が返ります。
- この型は Editor のアセンブリ(`Omni.Converter`)にあります。API リファレンスの正式な公開 API には載っていません。変わることがあります。

## 確かめた組み合わせ

確かめた範囲は、Omni の検証用 Scene と自動テストで根拠がある物だけです。

| 対象 | 状態 | 根拠と条件 |
| --- | --- | --- |
| URP 同梱の SpeedTree の Graph(`SpeedTree8_PBRLit`、`SpeedTree9_URP`) | 対応(変換保証表で「保証済み」) | Unity 6000.6.8f1 と組み込みの universal-config の 1 環境で保証表を作った。Sub Graph の中の視線の警告は別に出る |
| URP 同梱の SpeedTree 7、SpeedTree 8 の ShaderLab | 変換の対象(物理照明の書き換えが入る) | 保証表の判定は、Manager の表示で確かめる。Scene BRG の一括描画には載らず、通常の描画で描く |
| TMP_SDF-URP の Lit / Unlit の Shader Graph | 対応(検査のみ合格) | ugui 2.6.0 の原本と本文が一致する写しだけが対象。編集した写しや別の版は、自作と同じ扱い |
| TextMesh Pro の既定の 3D の文字 | 対応 | Omni の対数用の文字の Shader を使う材質の写しへ替える。元の材質と画面の文字は変えない |
| TextMesh Pro のほかの ShaderLab(Overlay、Bitmap など) | 未対応 | 変換せず拒否する |
| Asset Store の個別のアセット | **未検証** | Omni の検証用 Scene に、個別のアセットを使ったものはありません。個別のアセットの対応は確かめていません |

「保証済み」は、変換が再現することを意味し、見た目の正しさの保証ではありません。確かめたものでも、遠距離の実画面で確認してください。

## Asset Store のアセットで確かめる手順

1. アセットのシェーダーを、上の見分け方で分類する。
2. 変換が通らなければ、代わりのシェーダーを登録するか、Material のシェーダーを URP HLSL のものへ置き換える。
3. Omni Manager の Shaders タブと Materials タブで、状態と診断を確かめる。
4. 物体の実座標圏の外へ置いて、標準の URP Lit の基準物と比べる([独自のシェーダーを対応させる](custom-shaders.md)の「対応できたかを確かめる」)。
5. 結果は、利用者の環境の記録として残してください。確かめたアセットを、一般に「対応済み」と言うことはできません。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| 外部 Material の供給元 | `Assets/Omni/Core/Converter/OmniExternalMaterialSources.cs` | `IOmniExternalMaterialSource`、`OmniExternalMaterialSources.Register`、`Enumerate` |
| 代わりのシェーダー | `Assets/Omni/Core/Converter/OmniRadialShaderSubstitutes.cs` | `TryGetSubstitute` |
| 対応の範囲、TMP の扱い | `Assets/Omni/Core/Documentation/CustomShaderGuide.md` | 「このガイドの前提」 |
| 保証表、SpeedTree の Graph、TMP | `DevelopmentDocs/RadialGenerator.md` | 「変換保証」 |
| SpeedTree の Scene BRG の扱い | `Assets/Omni/Core/Documentation/KnownBehaviours.md` | 「SpeedTree が一括描画（Scene BRG）に載らない」 |

## 関連

- [独自のシェーダーを対応させる](custom-shaders.md)
- [シェーダーの変換・注入の仕組みを使う](shader-injection.md)
- [Shader Graph と連携する](shader-graph.md)
- [ECS(DOTS)と連携する](ecs.md)
- [対応するシェーダー](../01_QuickStart/supported-shaders.md)
