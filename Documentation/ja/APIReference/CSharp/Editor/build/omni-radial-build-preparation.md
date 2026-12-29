---
id: "api.type.Omni.Editor.Build.OmniRadialBuildPreparation"
generated: true
description: "対数が要る Player ビルドの前に、対数版の Shader が揃っているかを確かめ、足りない物を用意する Editor 用の入口です。"
---
# OmniRadialBuildPreparation

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Editor.Build.OmniRadialBuildPreparation.md に書く。 -->

> この型は一部のメンバーだけが正式な公開 API です。ここに無い public なメンバーは内部用で、予告なく変わります。

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Editor.Build` |
| アセンブリ | `Omni.Editor` |
| ソース | `Assets/Omni/Core/Editor/Build/OmniRadialBuildPreparation.cs` |

```csharp
public static class OmniRadialBuildPreparation
```

`OmniRadialBuildPreparation` は、Player ビルドの前に、標準 URP Shader の対数版があなたの環境に揃っていることを確かめる、Editor 専用の静的クラスです。対数版は配布物に同梱していますが、使う場所は Assets/Radial です。Assets/Radial をバージョン管理に入れずに取得したプロジェクトや CI の作業ツリーでは、ビルドの前に用意が要ります。

- 通常のビルド(Build Settings、Build And Run)では、Omni が自動で [Prepare](./omni-radial-build-preparation.md#prepare) を呼びます。CI やデモのビルダーが `BuildPipeline.BuildPlayer` を直接呼ぶときは、その前に自分で呼びます。
- 対数が要るかは、Omni Manager が対数を記録しているか、ビルドする Scene が有効な RadialCamera などを持つか、Assets/Radial の生成物を参照しているか、のどれかで決めます。判定できない Scene は、対数が要るものとして扱います。対数を使わないビルドでは何もしません。
- 準備せずに足りない状態でビルドを始めると、ビルドは理由を示して止まります。ビルドの最中には生成しません。
- Editor のメインスレッドで呼びます。

```csharp
using Omni.Editor.Build;
using UnityEditor;

OmniRadialBuildPreparation.Prepare(new[] { "Assets/Scenes/Main.unity" });
BuildPipeline.BuildPlayer(options);
```

手順は [ビルドする](../../../../02_UserGuide/build.md) を見てください。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=editor&amp;type=omni-radial-build-preparation" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=editor&type=omni-radial-build-preparation)

## 静的メソッド

### Prepare

```csharp
public static void Prepare(IReadOnlyList<string> scenePaths = null)
```

対数が要るビルドの前に、対数版の Shader を確かめ、足りない物を用意します。同梱の標準 URP の対数版は、作り直さずに使います。すでにある自作の Shader の対数版は更新しないので、元を直したときは先に更新してください。変換保証の判定(保証済み、検査のみ合格、変換不能)を、ビルドログの `[Omni][Build Preparation]` に系統ごとに 1 行で出し、読み込み済みの SSAO Feature の shader cache を共有 resource へ揃えます。作り直せないとき、「変換不能」があるとき、作り直しても揃わないときは `BuildFailedException` を投げます。そのときはビルドを始めてはいけません。「検査のみ合格」では止めません。対数が要らなければ何もしません。引数 `scenePaths` はビルドする Scene で、省略するか空なら Build Settings で有効な Scene です。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
