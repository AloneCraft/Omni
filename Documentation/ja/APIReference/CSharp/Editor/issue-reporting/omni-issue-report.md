---
id: "api.type.Omni.Editor.Manager.Issues.OmniIssueReport"
generated: true
description: "描画の不具合の報告(標準と対数の比較画像、環境、匿名の診断)を、ローカルでまとめる Editor 用の入口です。"
---
# OmniIssueReport

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Editor.Manager.Issues.OmniIssueReport.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Editor.Manager.Issues` |
| アセンブリ | `Omni.Manager` |
| ソース | `Assets/Omni/Core/Editor/Manager/IssueReporting/OmniIssueReport.cs` |

```csharp
public sealed class OmniIssueReport
```

`OmniIssueReport` は、描画の不具合の報告を、あなたのコンピューターの中だけでまとめる入口です。比較画像と環境情報の撮影、選んだ Renderer の匿名の診断、隔離したプロジェクトでの再現の確認、提出用フォルダーの書き出しができます。Omni Manager の **Report Issue** と同じ処理を、コードから呼べます。

- 報告は `Library/OmniIssueReports/<報告ID>/` に保存されます。ネットワークへの送信、Issue の作成は行いません。
- 全ての操作は、Editor のメインスレッドで呼びます。
- 流れは、[CaptureComparison](./omni-issue-report.md#capturecomparison) で撮影し、[GetAffectedRenderers](./omni-issue-report.md#getaffectedrenderers) で診断し、[CreateReproductionScene](./omni-issue-report.md#createreproductionscene) で再現用の隔離プロジェクトを作り、隔離先で検証した結果を [ImportValidation](./omni-issue-report.md#importvalidation) で取り込み、最後に [ExportDiagnosticPackage](./omni-issue-report.md#exportdiagnosticpackage) で書き出します。
- 実際に実行された GPU Pass と、最終的な Shader Variant は、この API では観測できません。
- 外部の AI が起動中の Editor を操作する手順は、ガイドの「Editor API と AI」にあります。全体は [描画の不具合を報告する](../../../../Support/Troubleshooting/report-an-issue.md) を見てください。

```csharp
using Omni.Editor.Manager.Issues;
using UnityEngine;

OmniIssueReport report = OmniIssueReport.CaptureComparison();
string environment = report.GetEnvironment();               // 環境と描画設定(JSON)
string dependencies = report.GetAffectedRenderers(renderers); // 匿名の構造と Shader の対応(JSON)
string exported = report.ExportDiagnosticPackage();         // ローカルの提出フォルダー
```

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=editor&amp;type=omni-issue-report" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=editor&type=omni-issue-report)

## プロパティ

### DirectoryPath

```csharp
public string DirectoryPath { get; }
```

この報告のフォルダーの、フルパスです。プロジェクトの `Library/OmniIssueReports/<報告ID>` の下にあります。

## 静的メソッド

### CaptureComparison

```csharp
public static OmniIssueReport CaptureComparison(Camera camera = null)
```

標準と対数の比較を撮影して、新しい報告を返します。引数の `camera` を省くと、今表示している比較を優先します。明示した Camera は、その視点の、同じフレームの比較として撮ります(一般のカメラの経路)。Editor が Compile 中、またはアセットを更新中のときは、`InvalidOperationException` を投げます。撮影中の警告とエラーは、種類別の件数として環境 JSON に記録します。

### Resume

```csharp
public static OmniIssueReport Resume(string id)
```

撮影した Editor で、保存したときの指紋を照合して、報告を再開します。`id` は、報告 ID(ハイフン無しの GUID)です。ID の形が違う、または報告が無いときは `null` を返します。指紋やファイルの内容が保存時と違うときは、`InvalidDataException` を投げます。

## メソッド

### GetEnvironment

```csharp
public string GetEnvironment()
```

この撮影の環境と、実際に使った描画設定を、JSON の文字列で返します。

### GetAffectedRenderers

```csharp
public string GetAffectedRenderers(Renderer[] candidates)
```

選んだ Renderer の、匿名の構造と、Shader の対応、依存関係を、JSON の文字列で返します。`candidates` が `null` または空のとき、`null` を含むとき、読み込み済みの Scene に無い Renderer を含むときは、`ArgumentException` を投げます。

### CreateReproductionScene

```csharp
public string CreateReproductionScene(Renderer[] candidates)
```

選んだ Renderer の匿名のシーンと、独立した作業用のプロジェクトを、ローカルに作ります。作った作業用プロジェクトのパスを返します。引数の条件は [GetAffectedRenderers](./omni-issue-report.md#getaffectedrenderers) と同じです。

### ImportValidation

```csharp
public void ImportValidation()
```

隔離したプロジェクトで保存した、反復の試験の結果を照合して、再現の判定を報告に反映します。先に [CreateReproductionScene](./omni-issue-report.md#createreproductionscene) を呼んでいないときは、`InvalidOperationException` を投げます。結果が元のシーンや画像の解像度と合わないときは、`InvalidDataException` を投げます。

### ExportDiagnosticPackage

```csharp
public string ExportDiagnosticPackage()
```

プレビューで確認した内容だけを、新しいローカルの提出フォルダー(`exports/<ID>/OmniBugReport/`)に書き出して、そのパスを返します。送信はしません。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
