---
id: developer.editor-api
status: draft
description: "ビルドスクリプトから対数版を準備する、描画方式の記録を読み書きする、不具合報告の撮影を自動で行う、の 3 つを Editor API のコード例で示します。"
---
# Editor API の使い方

ここでは、Editorのスクリプトからよく使う3つの公開APIを取り上げます。ビルドの前に対数版を準備する `OmniRadialBuildPreparation`、描画方式を読み書きする `OmniRenderingModeSettings`、不具合報告の撮影を自動で行う `OmniIssueReport` です。このページは、それぞれの使い方をコード例で示します。

## 要点

- CI やスクリプトで `BuildPipeline.BuildPlayer` を直接呼ぶときは、その前に `OmniRadialBuildPreparation.Prepare` を呼びます。
- 描画方式(標準・対数)の記録は、`OmniRenderingModeSettings.Mode` で読み、`SetMode` で書きます。Material の変換などの切替の処理は行いません。記録して、`RadialCamera` の付け外しを反映するだけです。
- 不具合報告の撮影は、`OmniIssueReport.CaptureComparison` で自動化できます。Editor のメインスレッドから呼びます。
- これらは Editor 専用です。Player のコードからは呼べません。

<iframe class="omni-interactive" src="../../Shared/Interactive/api-map/index.html?area=editor" title="Editor で準備してビルドするまで" loading="lazy" height="360"></iframe>

図が表示されない場合は、[操作できる図を単独で開きます](../../Shared/Interactive/api-map/index.html?area=editor)。

## 前提

- 3 つとも、Editor のアセンブリにあります。`OmniRadialBuildPreparation` は Omni.Editor アセンブリ(名前空間は Omni.Editor.Build)、`OmniRenderingModeSettings` と `OmniIssueReport` は Omni.Manager アセンブリ(名前空間は Omni.Editor.Manager と Omni.Editor.Manager.Issues)にあります。独自の asmdef から呼ぶときは、その asmdef に参照を足してください。
- 標準の URP Shader の対数版は、版の組ごとに配布物へ同梱しています。使う時は、利用者の環境の `Assets/Radial` へ入れます。`Assets/Radial` はバージョン管理に入れてください([プロジェクトに作られるファイル](../APIReference/Configuration/project-files.md))。入れずに取得したプロジェクトや CI の作業ツリーでは、ビルドの前に用意する必要があります。

## ビルドスクリプトから対数版を準備する

`OmniRadialBuildPreparation.Prepare(scenePaths)` は、対数描画が要るビルドの前に、次のことをします。

1. Material、Scene、Prefab が参照しているのに無くなった、対数版の Shader と、Omni が作る Material の複製を、同じ GUID で作り直す。
2. 標準の URP Shader の対数版を確かめ、足りない物を用意する。同梱の対数版は、作り直さずに使う。
3. 変換保証の判定(保証済み、検査のみ合格、変換不能)を、ビルドのログに系統ごとに 1 行で出す。
4. 作れない、または「変換不能」の判定があるときは、`BuildFailedException` を投げる。ビルドを始めてはいけない状態です。

対数が要るかどうかは、Omni が判定します。対数を使わないビルドでは、`Prepare` は何もしません。

| 引数 | 内容 |
| --- | --- |
| `scenePaths` | ビルドする Scene のパス。`null` または空なら、Build Settings で有効な Scene を使います |

Build Settings の Build、Build And Run は、Omni が自動で `Prepare` を呼びます。`BuildPipeline.BuildPlayer` を自分で呼ぶときだけ、事前の `Prepare` が要ります。`Prepare` を通らずに足りない状態でビルドを始めると、Omni のビルドの検査が理由を示してビルドを止めます。

```csharp
using System;
using Omni.Editor.Build;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

public static class CiBuild
{
    // 例: unity -batchmode -projectPath . -executeMethod CiBuild.Windows -quit
    public static void Windows()
    {
        string[] scenes = { "Assets/Scenes/Main.unity" };

        try
        {
            OmniRadialBuildPreparation.Prepare(scenes);
        }
        catch (BuildFailedException exception)
        {
            UnityEngine.Debug.LogError(exception.Message);
            EditorApplication.Exit(1);
            return;
        }

        var options = new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = "Builds/Windows/Game.exe",
            target = BuildTarget.StandaloneWindows64,
        };

        BuildReport report = BuildPipeline.BuildPlayer(options);
        if (report.summary.result != BuildResult.Succeeded)
        {
            EditorApplication.Exit(1);
        }
    }
}
```

ビルドの前の確認と Player の対応環境は、[ビルド](../02_UserGuide/build.md) を見てください。

## 描画方式の記録を読み書きする

`OmniRenderingModeSettings` は、Omni Manager の「標準レンダリング／対数レンダリング」で選んだ方式を、`ProjectSettings/Omni/RenderingMode.json` に記録します。

| メンバー | 内容 |
| --- | --- |
| `OmniRenderingModeSettings.Mode` | 記録されている方式。`Unset`(記録が無い、または読めない)、`Standard`、`Logarithmic` |
| `OmniRenderingModeSettings.AutoApplyActive` | `RadialCamera` の自動の付与が働いているとき `true` |
| `OmniRenderingModeSettings.SetMode(mode)` | 方式を記録し、読み込んだ Scene へすぐ反映する |
| `OmniRenderingModeSettings.Suspend()`、`Resume()` | 自動の付与を一時的に止める・戻す。呼んだ回数を数えるので、同じ回数だけ `Resume` を呼ぶ |

```csharp
using Omni.Editor.Manager;
using UnityEditor;
using UnityEngine;

public static class RenderingModeCheck
{
    [MenuItem("Tools/My Project/Log Omni Rendering Mode")]
    private static void Log()
    {
        Debug.Log($"描画方式: {OmniRenderingModeSettings.Mode}");
    }
}
```

`SetMode` は、記録するだけです。Material の変換、Shader の準備など、Omni Manager の切り替えの処理はしません。Material の切り替えまで自動化したいときは、Omni Manager の切り替えと同じ手順が要ります。現在、その手順を 1 回の呼び出しで行う公開 API は、API リファレンスにありません。

```csharp
using Omni.Editor.Manager;

public static class RecordLogarithmicMode
{
    public static void Run()
    {
        // 記録して、読み込み済みの Scene の Camera へ RadialCamera を自動で付ける
        OmniRenderingModeSettings.SetMode(OmniRenderingModeSettings.RenderingMode.Logarithmic);
    }
}
```

テストの実行中など、自動の付与を止めたいときは、`Suspend` と `Resume` を対にして使います。

```csharp
using Omni.Editor.Manager;

public static class WithoutAutoApply
{
    public static void Run(System.Action body)
    {
        OmniRenderingModeSettings.Suspend();
        try
        {
            body();
        }
        finally
        {
            OmniRenderingModeSettings.Resume();
        }
    }
}
```

## 不具合報告の撮影を自動で行う

`OmniIssueReport` は、Omni Manager の「不具合を報告する」と同じ報告を、コードから作ります。比較画像と環境情報を、プロジェクトの `Library/OmniIssueReports/<報告 ID>/` に保存します。サポートへ送る操作は報告ウィンドウにあります。報告の中身と読み方は、[不具合を報告する](../Support/Troubleshooting/report-an-issue.md) を見てください。

| メンバー | 内容 |
| --- | --- |
| `OmniIssueReport.CaptureComparison(camera = null)` | 標準・対数・差分の画像と環境を撮影し、報告を返す。`camera` を渡すと、その Camera の同一フレームの比較にする |
| `OmniIssueReport.Resume(id)` | 同じ端末で、保存時の指紋を照合して報告を再開する。見つからなければ `null`。指紋が合わなければ例外 |
| `OmniIssueReport.DirectoryPath` | 報告の保存先 |
| `GetEnvironment()` | 環境と、実際に使った描画設定の JSON |
| `GetAffectedRenderers(Renderer[])` | 選んだ Renderer の匿名の構造と、Shader の対応・依存の JSON |
| `CreateReproductionScene(Renderer[])` | 選んだ範囲から、匿名の Scene と独立した作業場所を作る。作業場所のパスを返す |
| `ImportValidation()` | 独立した作業場所の検証結果を取り込む |
| `ExportDiagnosticPackage()` | 確認した内容だけを、ローカルの提出フォルダー(`OmniBugReport`)へ書き出す。そのパスを返す |

```csharp
using Omni.Editor.Manager.Issues;
using UnityEditor;
using UnityEngine;

public static class IssueCaptureExample
{
    [MenuItem("Tools/My Project/Capture Omni Issue Report")]
    private static void Capture()
    {
        // 撮影は、Editor が更新やコンパイルをしていないときだけできます
        OmniIssueReport report = OmniIssueReport.CaptureComparison(Camera.main);
        Debug.Log("保存先: " + report.DirectoryPath);
        Debug.Log(report.GetEnvironment());
    }
}
```

- **すべて Editor のメインスレッドから呼びます。**
- コンパイル中や更新中は、`CaptureComparison` が例外を投げます。待ってから呼んでください。
- 撮影の間の警告とエラーは、環境の JSON に、種類別の件数として記録されます。
- `ExportDiagnosticPackage` は、ローカルに書き出すだけです。ネットワークへの送信、Issue の作成、フォルダーの再帰的な添付はしません。提出する前に、画像に顧客名や第三者の作品が写っていないかを確かめてください。
- GPU で実際に実行された Pass と、最終的な Shader Variant は、この API の観測の対象外です。

## 注意

- **Editor 専用です。** `#if UNITY_EDITOR` で囲むか、Editor フォルダーに置きます。
- **`Prepare` は、ビルドの最中には呼びません。** ビルドを始める前に呼びます。
- **`SetMode` と `Suspend` は、呼んだ回数を数える部分があります。** `Suspend` を呼んだら、同じ回数の `Resume` を呼びます。止めている間は、`SetMode` も記録を変えません。
- **Omni Manager の画面の操作を、この API で完全に再現できるとは限りません。** 公開しているのは、ここに書いた入口だけです。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| ビルドの前の準備 | `Assets/Omni/Core/Editor/Build/OmniRadialBuildPreparation.cs` | `Prepare`、`RegisterBuildPlayerHandler` |
| 描画方式の記録 | `Assets/Omni/Core/Editor/Manager/OmniRenderingModeSettings.cs` | `Mode`、`SetMode`、`Suspend`、`Resume` |
| 不具合報告 | `Assets/Omni/Core/Editor/Manager/IssueReporting/OmniIssueReport.cs` | `CaptureComparison`、`Resume`、`ExportDiagnosticPackage` |
| 不具合報告の手順 | `Assets/Omni/Core/Documentation/IssueReporting.md` | 「Editor API と AI」 |

## 関連

- [OmniRadialBuildPreparation(API リファレンス)](../APIReference/CSharp/Editor/build/omni-radial-build-preparation.md)
- [OmniRenderingModeSettings(API リファレンス)](../APIReference/CSharp/Editor/settings/omni-rendering-mode-settings.md)
- [OmniIssueReport(API リファレンス)](../APIReference/CSharp/Editor/issue-reporting/omni-issue-report.md)
- [ビルド](../02_UserGuide/build.md)
- [不具合を報告する](../Support/Troubleshooting/report-an-issue.md)
- [独自の Editor 拡張を作る](editor-extensions.md)
