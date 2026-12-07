using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Omni.Development.ShaderManufacturing;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Omni Shader Variant Policy（DevelopmentDocs/ShaderVariantPolicy.md）の実測報告です。ビルドせずに、次を出します。
/// 目録の各組（URP 原本 → Radial fork）の Pass・stage ごとの keyword 集合の差、fork だけにある Pass、
/// 手書きの Omni Shader の本文の宣言上の積（Budget）と、名前に OMNI/RADIAL を含む keyword。
/// </summary>
internal static class OmniShaderKeywordReport
{
    internal const string OutputDirectory = "TestResults/ShaderKeywords";
    private const string ForkRoot = "Assets/Radial/";

    internal static string Run()
    {
        Directory.CreateDirectory(OutputDirectory);
        var text = new StringBuilder();
        var summary = new StringBuilder();

        text.AppendLine("=== 目録の組: URP 原本と Radial fork の keyword 集合（ShaderUtil.GetPassKeywords） ===");
        List<OmniShaderKeywordInventory.PairComparison> pairs = OmniShaderKeywordInventory.CompareCatalog();
        int matched = 0;
        foreach (OmniShaderKeywordInventory.PairComparison pair in pairs)
        {
            if (pair.Matches)
            {
                matched++;
            }

            text.AppendLine((pair.Matches ? "一致  " : "不一致") + " " + pair.Source.name + " -> " + pair.Fork.name +
                " (比較した Pass・stage " + pair.ComparedPassStages + ")");
            foreach (OmniShaderKeywordInventory.Difference difference in pair.Differences)
            {
                text.AppendLine("    差 " + difference.Key + ": fork だけ=[" + string.Join(" ", difference.OnlyFork) +
                    "] 原本だけ=[" + string.Join(" ", difference.OnlySource) + "]");
            }

            if (pair.SourceOnlyPasses.Count > 0)
            {
                text.AppendLine("    原本だけにある Pass・stage: " + string.Join(", ", pair.SourceOnlyPasses));
            }

            if (pair.ForkOnlyPasses.Count > 0)
            {
                text.AppendLine("    fork だけにある Pass・stage: " + string.Join(", ", pair.ForkOnlyPasses));
            }
        }

        summary.AppendLine("目録の組: " + pairs.Count + " 組のうち一致 " + matched + " 組、不一致 " + (pairs.Count - matched) + " 組: " +
            string.Join(", ", pairs.Where(pair => !pair.Matches).Select(pair => pair.Fork.name)));

        text.AppendLine();
        text.AppendLine("=== 手書きの Omni Shader: Omni が書いた軸だけの宣言上の積（URP の keyword だけの行は除く。Budget: 256 未満 Green / 4,096 まで Review / 超えると Fail）。all= は URP の軸も含む積 ===");
        HashSet<string> urpOwned = OmniShaderKeywordInventory.UrpOwnedKeywords();
        var review = new List<string>();
        var fail = new List<string>();
        var omniKeywords = new List<string>();
        foreach (string guid in AssetDatabase.FindAssets("t:Shader", new[] { "Assets/Omni/Core", "Assets/Omni/Demos" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!path.EndsWith(".shader", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(ForkRoot, StringComparison.Ordinal))
            {
                continue;
            }

            List<KeyValuePair<string, long>> products = OmniShaderKeywordInventory.DeclaredProducts(path, urpOwned);
            List<KeyValuePair<string, long>> allProducts = OmniShaderKeywordInventory.DeclaredProducts(path);
            long max = products.Count == 0 ? 1 : products.Max(pair => pair.Value);
            long allMax = allProducts.Count == 0 ? 1 : allProducts.Max(pair => pair.Value);
            string grade = max < 256 ? "Green" : max <= 4096 ? "Review" : "Fail";
            if (grade == "Review")
            {
                review.Add(path + "(" + max + ")");
            }
            else if (grade == "Fail")
            {
                fail.Add(path + "(" + max + ")");
            }

            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            var named = new SortedSet<string>(StringComparer.Ordinal);
            foreach (OmniShaderKeywordInventory.PassStage stage in OmniShaderKeywordInventory.Collect(shader))
            {
                foreach (string keyword in stage.Keywords)
                {
                    if (keyword.IndexOf("OMNI", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        keyword.IndexOf("RADIAL", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        named.Add(keyword);
                    }
                }
            }

            if (named.Count > 0)
            {
                omniKeywords.Add(path + ": " + string.Join(" ", named));
            }

            text.AppendLine(grade.PadRight(6) + " max=" + max + " all=" + allMax + " " + path + " [" +
                string.Join(", ", products.Select(pair => pair.Key + "=" + pair.Value)) + "]");
        }

        text.AppendLine();
        text.AppendLine("=== 名前に OMNI / RADIAL を含む keyword（Omni 由来の候補） ===");
        text.AppendLine(omniKeywords.Count == 0 ? "(なし)" : string.Join("\n", omniKeywords));
        summary.AppendLine("手書き Shader の Budget: Review " + review.Count + " 本 " + string.Join(", ", review));
        summary.AppendLine("手書き Shader の Budget: Fail " + fail.Count + " 本 " + string.Join(", ", fail));
        summary.AppendLine("OMNI/RADIAL を含む keyword: " + omniKeywords.Count + " 本の Shader");

        string path2 = OutputDirectory + "/keyword-report.txt";
        File.WriteAllText(path2, summary + "\n" + text, new UTF8Encoding(false));
        return "Shader keyword report: " + path2 + "\n" + summary;
    }
}
