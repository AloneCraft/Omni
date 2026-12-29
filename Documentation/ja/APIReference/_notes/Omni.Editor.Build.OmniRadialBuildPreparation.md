---
description: "対数が要る Player ビルドの前に、対数版の Shader が揃っているかを確かめ、足りない物を用意する Editor 用の入口です。"
---
`OmniRadialBuildPreparation` は、Player ビルドの前に、標準 URP Shader の対数版があなたの環境に揃っていることを確かめる、Editor 専用の静的クラスです。対数版は配布物に同梱していますが、使う場所は Assets/Radial です。Assets/Radial をバージョン管理に入れずに取得したプロジェクトや CI の作業ツリーでは、ビルドの前に用意が要ります。

- 通常のビルド(Build Settings、Build And Run)では、Omni が自動で [Prepare](api:Omni.Editor.Build.OmniRadialBuildPreparation.Prepare) を呼びます。CI やデモのビルダーが `BuildPipeline.BuildPlayer` を直接呼ぶときは、その前に自分で呼びます。
- 対数が要るかは、Omni Manager が対数を記録しているか、ビルドする Scene が有効な RadialCamera などを持つか、Assets/Radial の生成物を参照しているか、のどれかで決めます。判定できない Scene は、対数が要るものとして扱います。対数を使わないビルドでは何もしません。
- 準備せずに足りない状態でビルドを始めると、ビルドは理由を示して止まります。ビルドの最中には生成しません。
- Editor のメインスレッドで呼びます。

```csharp
using Omni.Editor.Build;
using UnityEditor;

OmniRadialBuildPreparation.Prepare(new[] { "Assets/Scenes/Main.unity" });
BuildPipeline.BuildPlayer(options);
```

手順は [ビルドする](doc:guide.build) を見てください。

<!-- members -->

### Prepare

対数が要るビルドの前に、対数版の Shader を確かめ、足りない物を用意します。同梱の標準 URP の対数版は、作り直さずに使います。すでにある自作の Shader の対数版は更新しないので、元を直したときは先に更新してください。変換保証の判定(保証済み、検査のみ合格、変換不能)を、ビルドログの `[Omni][Build Preparation]` に系統ごとに 1 行で出し、読み込み済みの SSAO Feature の shader cache を共有 resource へ揃えます。作り直せないとき、「変換不能」があるとき、作り直しても揃わないときは `BuildFailedException` を投げます。そのときはビルドを始めてはいけません。「検査のみ合格」では止めません。対数が要らなければ何もしません。引数 `scenePaths` はビルドする Scene で、省略するか空なら Build Settings で有効な Scene です。
