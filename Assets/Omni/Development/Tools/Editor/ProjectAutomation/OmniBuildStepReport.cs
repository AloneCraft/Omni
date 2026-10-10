using System;
using System.IO;
using System.Text;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// 直前の Player ビルドの工程ごとの時間（<see cref="BuildReport.steps"/>）を書き出す、開発専用の入口です。
/// Shader のコンパイル以外（Player 向けのスクリプトのコンパイル、資産の書き出しなど）がビルド時間のどれだけを占めるかを見るために使います。
/// ビルドの前の準備（ステージした Scene の保存と取り込みなど）は BuildReport の外なので含みません。
/// </summary>
internal static class OmniBuildStepReport
{
    internal const string OutputDirectory = "TestResults/BuildSteps";

    internal static string Run()
    {
        BuildReport report = BuildReport.GetLatestReport();
        if (report == null)
        {
            throw new InvalidOperationException("No Player build report is available.");
        }

        string text = Describe(report, 2);
        Directory.CreateDirectory(OutputDirectory);
        string path = OutputDirectory + "/latest-build-steps.txt";
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return "Build steps: " + path + "\n" + text;
    }

    /// <summary>工程を深さ <paramref name="maxDepth"/> まで、所要時間つきで並べる。</summary>
    internal static string Describe(BuildReport report, int maxDepth)
    {
        var text = new StringBuilder();
        BuildSummary summary = report.summary;
        text.AppendLine("Build: " + summary.platform + " " + summary.result + ", total " +
            summary.totalTime.TotalSeconds.ToString("F1") + " s, started " +
            summary.buildStartedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"));
        foreach (BuildStep step in report.steps)
        {
            if (step.depth > maxDepth)
            {
                continue;
            }

            text.AppendLine(new string(' ', step.depth * 2) + step.duration.TotalSeconds.ToString("F1") + " s  " + step.name);
        }

        // Player に収録した Shader の大きさ（Build Report の Shaders に当たる）。
        ulong shaderBytes = 0;
        int shaderCount = 0;
        foreach (PackedAssets packed in report.packedAssets)
        {
            foreach (PackedAssetInfo info in packed.contents)
            {
                if (info.type == typeof(Shader))
                {
                    shaderBytes += info.packedSize;
                    shaderCount++;
                }
            }
        }

        text.AppendLine("Shaders packed: " + shaderCount + ", " + (shaderBytes / 1048576.0).ToString("F1") + " MB");
        return text.ToString();
    }
}
