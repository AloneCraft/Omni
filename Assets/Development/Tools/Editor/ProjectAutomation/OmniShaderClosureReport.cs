using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Omni.Editor.Build;
using Omni.EarthToMoon2.Editor;
using Omni.SolarSystem.Editor;
using Omni.Verification.Editor;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Player ビルドで残す Shader の計算（<see cref="OmniBuildShaderClosure"/>）を、ビルドせずに実測して報告する開発専用の入口です。
/// 回帰 Player（ステージした Scene）、EarthToMoon2、SolarSystem について、残す理由の内訳、外す Shader、
/// 理由なしで Hidden/ の規則だけで残る Shader、移行前の名前による規則との差と、Scene の理由で残る Radial 以外の Shader の
/// 参照元（Scene からどの資産を辿って届いたか）を出します。
/// </summary>
internal static class OmniShaderClosureReport
{
    internal const string OutputDirectory = "TestResults/ShaderClosure";

    /// <summary>移行前の名前による規則。差分の確認にだけ使う（この規則で残していた Shader）。</summary>
    private static readonly string[] s_LegacyKeep =
    {
        "Universal Render Pipeline/Lit",
        "Universal Render Pipeline/Unlit",
        "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Unlit",
        "Custom/StencilOnly",
    };

    internal static string Run()
    {
        Directory.CreateDirectory(OutputDirectory);
        var text = new StringBuilder();
        text.AppendLine(Report("回帰Player(ステージ済みScene)", RenderingRegressionPlayerBuilder.WithStagedScene(scene =>
            Analyze(new[] { scene }, Array.Empty<string>(), true))));
        text.AppendLine(Report("EarthToMoon2(Windows)", Analyze(
            new[] { EarthToMoon2SceneBuilder.ScenePath }, Array.Empty<string>())));
        text.AppendLine(Report("EarthToMoon2(WebGPU)", Analyze(
            new[] { EarthToMoon2SceneBuilder.ScenePath }, new[] { EarthToMoon2PlayerBuilder.WebGpuMoonDefinitionPath })));
        text.AppendLine(Report("SolarSystem", Analyze(
            new[] { SolarSystemSceneBuilder.ScenePath }, Array.Empty<string>())));
        string path = OutputDirectory + "/closure-report.txt";
        File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
        return "Shader closure report: " + path + "\n" + text;
    }

    private sealed class Analysis
    {
        public string[] ScenePaths;
        public OmniBuildShaderClosure Closure;
        public List<string> NewlyKept = new List<string>();
        public List<string> NewlyStripped = new List<string>();
        public List<string> UnclassifiedHidden = new List<string>();
        public List<string> Stripped = new List<string>();
        public List<string> SceneOrigins = new List<string>();
        public Dictionary<string, int> KeepByReason = new Dictionary<string, int>();
    }

    private static Analysis Analyze(string[] scenes, string[] extraRoots, bool skipTerrainAddPass = false)
    {
        var request = new OmniBuildShaderRequest
        {
            Label = "closure-report",
            SkipTerrainAddPassWhenLayersUpToFour = skipTerrainAddPass,
            // 回帰・EarthToMoon2・SolarSystem のビルダーと同じく、細部の無い Terrain だけなら細部・草の Shader を残さない。
            SkipTerrainDetailShadersWhenNoDetails = true,
            // 3つのビルダーはどれも、理由の無い Hidden/ を外す。
            StripUnclassifiedHidden = true,
        };
        request.ScenePaths.AddRange(scenes);
        request.ExtraRootAssetPaths.AddRange(extraRoots);
        OmniBuildShaderClosure closure = OmniBuildShaderClosure.Compute(request);
        var result = new Analysis { ScenePaths = scenes, Closure = closure };
        foreach (KeyValuePair<string, string> pair in closure.KeepReasons)
        {
            string reason = pair.Value.Split(':', ' ')[0];
            result.KeepByReason.TryGetValue(reason, out int count);
            result.KeepByReason[reason] = count + 1;
        }

        // 移行前の規則: Scene 依存の Shader 名 + BRG 名 + Hidden/ + 手書きの保持リスト
        var legacyUsed = new HashSet<string>(StringComparer.Ordinal);
        foreach (string path in AssetDatabase.GetDependencies(scenes.Concat(extraRoots).ToArray(), true))
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            if (shader != null)
            {
                legacyUsed.Add(shader.name);
                legacyUsed.Add("Omni/Generated/BRG/" + AssetDatabase.AssetPathToGUID(path));
            }
        }

        foreach (string guid in AssetDatabase.FindAssets("t:Shader"))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!path.StartsWith("Assets/", StringComparison.Ordinal) && !path.StartsWith("Packages/", StringComparison.Ordinal))
            {
                continue;
            }

            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            if (shader == null)
            {
                continue;
            }

            string name = shader.name;
            bool legacyKept = name.StartsWith("Hidden/", StringComparison.Ordinal) || legacyUsed.Contains(name) ||
                s_LegacyKeep.Contains(name) || legacyUsed.Contains("Omni/Generated/BRG/" + guid);
            OmniBuildShaderClosure.Decision decision = closure.Classify(shader);
            bool newKept = decision != OmniBuildShaderClosure.Decision.Strip;
            if (decision == OmniBuildShaderClosure.Decision.UnclassifiedHidden)
            {
                result.UnclassifiedHidden.Add(name + " [" + path + "]");
            }

            if (!newKept)
            {
                result.Stripped.Add(name);
            }

            if (newKept && !legacyKept)
            {
                result.NewlyKept.Add(name + " (" + (closure.KeepReasons.TryGetValue(path, out string reason) ? reason : decision.ToString()) + ")");
            }
            else if (!newKept && legacyKept)
            {
                result.NewlyStripped.Add(name);
            }
        }

        // Scene の理由で残る Radial 以外の Shader は、Scene からの参照の連鎖を記録する（Editor 専用データの漏れを見分けるため）。
        string[] roots = scenes.Concat(extraRoots).ToArray();
        foreach (KeyValuePair<string, string> pair in closure.KeepReasons.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (pair.Value != "scene")
            {
                continue;
            }

            var shader = AssetDatabase.LoadAssetAtPath<Shader>(pair.Key);
            if (shader == null || OmniShaderVariantProbe.IsRadialShader(shader.name, pair.Key))
            {
                continue;
            }

            result.SceneOrigins.Add(shader.name + ": " + FindReferenceChain(roots, pair.Key));
        }

        result.NewlyKept.Sort(StringComparer.Ordinal);
        result.NewlyStripped.Sort(StringComparer.Ordinal);
        result.UnclassifiedHidden.Sort(StringComparer.Ordinal);
        result.Stripped.Sort(StringComparer.Ordinal);
        return result;
    }

    /// <summary>
    /// <paramref name="roots"/> から直接の依存（<c>AssetDatabase.GetDependencies(path, false)</c>）を幅優先で辿り、
    /// <paramref name="target"/> に届く最短の連鎖を「対象 &lt;- 親 &lt;- … &lt;- Scene」の形で返す。
    /// </summary>
    private static string FindReferenceChain(string[] roots, string target)
    {
        var parents = new Dictionary<string, string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        foreach (string root in roots)
        {
            if (parents.ContainsKey(root))
            {
                continue;
            }

            parents.Add(root, null);
            queue.Enqueue(root);
        }

        while (queue.Count > 0)
        {
            string current = queue.Dequeue();
            foreach (string child in AssetDatabase.GetDependencies(current, false))
            {
                if (parents.ContainsKey(child))
                {
                    continue;
                }

                parents.Add(child, current);
                if (child == target)
                {
                    var chain = new List<string>();
                    for (string node = child; node != null; node = parents[node])
                    {
                        chain.Add(node);
                    }

                    return string.Join(" <- ", chain);
                }

                queue.Enqueue(child);
            }
        }

        return "(参照元が見つかりません)";
    }

    private static string Report(string label, Analysis analysis)
    {
        var text = new StringBuilder();
        text.AppendLine("=== " + label + " ===");
        text.AppendLine("Scene: " + string.Join(", ", analysis.ScenePaths));
        text.AppendLine("残す Shader: " + analysis.Closure.KeepReasons.Count + " 個 / 理由別: " +
            string.Join(", ", analysis.KeepByReason.OrderBy(pair => pair.Key).Select(pair => pair.Key + "=" + pair.Value)) +
            " / 目録の対応: " + (analysis.Closure.CatalogUsable ? "使用" : "不使用"));
        foreach (string warning in analysis.Closure.Warnings)
        {
            text.AppendLine("警告: " + warning);
        }

        text.AppendLine("Terrain の層が少ないので残さなかった AddPassShader: " + analysis.Closure.SkippedAddPassShaders.Count + " 個 " +
            string.Join(", ", analysis.Closure.SkippedAddPassShaders));

        text.AppendLine("外す Shader (" + analysis.Stripped.Count + "): " + string.Join(", ", analysis.Stripped));
        text.AppendLine("残す Shader と理由: " + string.Join(" | ", analysis.Closure.KeepReasons
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => Path.GetFileNameWithoutExtension(pair.Key) + " <- " + pair.Value)));
        text.AppendLine("理由なしで Hidden/ の規則だけで残る Shader (" + analysis.UnclassifiedHidden.Count + "): " +
            string.Join(", ", analysis.UnclassifiedHidden));
        text.AppendLine("移行前は外していたが、今は残す (" + analysis.NewlyKept.Count + "): " + string.Join(", ", analysis.NewlyKept));
        text.AppendLine("移行前は残していたが、今は外す (" + analysis.NewlyStripped.Count + "): " + string.Join(", ", analysis.NewlyStripped));
        text.AppendLine("Scene の理由で残る Radial 以外の Shader と参照元 (" + analysis.SceneOrigins.Count + "):");
        foreach (string origin in analysis.SceneOrigins)
        {
            text.AppendLine("  " + origin);
        }
        return text.ToString();
    }
}
