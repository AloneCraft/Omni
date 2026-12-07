using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Omni.EarthToMoon.Editor;
using Omni.Editor.Build;
using Omni.SolarSystem.Editor;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Omni.Verification.Editor;
using Debug = UnityEngine.Debug;

/// <summary>
/// Player build で最終的に残る Shader variant のキーワード集合を記録する、開発専用の実測プローブです。
/// URP の stripper より後（OmniShaderBuildGuard の直前）で <see cref="ShaderCompilerData"/> を読むだけで、
/// variant は変更しません。対象を記録し終えた時点でビルドを打ち切るので、コンパイル段階（数十分）に入りません。
/// 「Compiling shader variants」の数を、キーワード群ごとの残数の積として説明するために使います。
/// <para>
/// census（<see cref="RunCensus"/>）は、間引き（<see cref="OmniBuildShaderScope"/>）を有効にしたまま、
/// コンパイルへ回る Shader・Pass・stage ごとの生き残り数を記録し、全部を外してコンパイルさせません。
/// </para>
/// </summary>
internal sealed class OmniShaderVariantProbe : IPreprocessShaders
{
    internal const string OutputDirectory = "TestResults/ShaderVariants";

    internal const string CensusDirectory = "TestResults/ShaderCensus";

    [Serializable]
    private sealed class CensusEntry
    {
        public string shader;
        public string assetPath;
        public string pass;
        public string stage;
        public int variants;
        public int calls;
        public int maxCall;
        public string[] keywordCounts;
        public bool radial;
        public string decision;
        public string reason;
    }

    [Serializable]
    private sealed class CensusReport
    {
        public string label;
        public string buildTarget;
        public string[] urpAssets;
        public string forwardPlusOnlyScope;
        public bool shaderScopeSeen;
        public string buildResult;
        public double elapsedSeconds;
        public string buildSteps;
        public int shaders;
        public int nonRadialShaders;
        public int totalVariants;
        public int radialVariants;
        public int nonRadialVariants;
        public CensusEntry[] entries;
        public string[] emptyArrivals;
    }

    private static Dictionary<string, CensusEntry> s_Census;
    private static SortedSet<string> s_CensusEmpty;
    private static Dictionary<CensusEntry, Dictionary<string, int>> s_CensusKeywords;
    private static bool s_CensusScopeSeen;

    [Serializable]
    private sealed class Record
    {
        public string shader;
        public string assetPath;
        public string pass;
        public string stage;
        public int count;
        public string buildTarget;
        public string[] urpAssets;
        public string[] variants;
    }

    private static bool s_Active;
    private static HashSet<string> s_Pending;
    private static HashSet<string> s_Targets;
    private static string[] s_UrpAssets = Array.Empty<string>();
    private static string s_BuildTarget = string.Empty;

    /// <summary>対象をすべて記録して打ち切ったか。</summary>
    internal static bool Completed { get; private set; }

    // URP の stripper（10000 前後）より後、OmniShaderBuildGuard（int.MaxValue）の直前。
    public int callbackOrder => int.MaxValue - 1;

    /// <summary>
    /// 対象の組（<paramref name="preset"/>）の ForwardLit を記録して、回帰 Player のビルドを打ち切ります。
    /// <c>tmp</c>（既定）は TMP_SDF-URP Lit、<c>terrain</c> は URP の Terrain/Lit とその Radial fork。
    /// 未使用 Shader の除去は止めます（対象を残すため）。
    /// </summary>
    internal static string Run(string preset = "tmp")
    {
        const string censusPrefix = "census";
        if (preset == censusPrefix)
        {
            return RunCensus("regression");
        }

        if (preset.StartsWith(censusPrefix + ":", StringComparison.Ordinal))
        {
            return RunCensus(preset.Substring(censusPrefix.Length + 1).Trim());
        }

        string[] shaders;
        switch (preset)
        {
            case "tmp":
                shaders = new[] { "TextMeshPro/SRP/TMP_SDF-URP Lit" };
                break;
            case "terrain":
                shaders = new[]
                {
                    "Universal Render Pipeline/Terrain/Lit",
                    "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLit",
                };
                break;
            default:
                throw new ArgumentException("Unknown probe preset: " + preset);
        }

        // GBuffer は対象に入れない。Deferred の Renderer を URP 資産から外したので Pass 自体が出ず、待ち続けてしまう。
        var targets = new List<string>();
        foreach (string shader in shaders)
        {
            targets.Add(shader + "|ForwardLit|Vertex");
            targets.Add(shader + "|ForwardLit|Fragment");
        }

        s_Targets = new HashSet<string>(targets, StringComparer.Ordinal);
        s_Pending = new HashSet<string>(targets, StringComparer.Ordinal);
        s_BuildTarget = EditorUserBuildSettings.activeBuildTarget.ToString();
        s_UrpAssets = DescribeUrpAssets(EditorUserBuildSettings.activeBuildTarget);
        Completed = false;
        Directory.CreateDirectory(OutputDirectory);
        bool previousStrip = RenderingRegressionPlayerBuilder.StripUnusedShaders;
        RenderingRegressionPlayerBuilder.StripUnusedShaders = false;
        s_Active = true;
        try
        {
            RenderingRegressionPlayerBuilder.BuildWindowsD3D12();
        }
        catch (Exception exception) when (Completed)
        {
            // 記録後の意図した打ち切り。
            Debug.Log("[ShaderVariantProbe] build stopped after recording: " + exception.Message);
        }
        finally
        {
            s_Active = false;
            RenderingRegressionPlayerBuilder.StripUnusedShaders = previousStrip;
        }

        if (!Completed)
        {
            throw new InvalidOperationException(
                "Shader variant probe did not reach: " + string.Join(", ", s_Pending));
        }

        return "Shader variants recorded under " + OutputDirectory + " (URP assets: " +
            string.Join(", ", s_UrpAssets) + ").";
    }

    /// <summary>
    /// 開発用ビルド（<paramref name="target"/>）を、Shader をコンパイルせずに最後まで進め、コンパイルへ回る Shader を数えます。
    /// 対象: <c>regression</c>（回帰 Player）、<c>earthtomoon</c>／<c>earthtomoon-baseline</c>、
    /// <c>solarsystem</c>／<c>solarsystem-baseline</c>（baseline は Forward+ 専用スコープを止める）。
    /// 出力先は <c>Temp/OmniShaderCensus/&lt;target&gt;</c> で、通常の Player は上書きしません（中の Player は Shader が無く動きません）。
    /// 記録は <c>TestResults/ShaderCensus/&lt;target&gt;/census.json</c> と <c>summary.txt</c>。
    /// </summary>
    internal static string RunCensus(string target)
    {
        // earthtomoon-webgpu は、複製のプロジェクトを -buildTarget WebGL で開いて測る（WebGPU 版の大きさの内訳を調べるため。2026-11-16）。
        bool webGpu = target == "earthtomoon-webgpu";
        BuildTarget buildTarget = webGpu ? BuildTarget.WebGL : BuildTarget.StandaloneWindows64;
        if (EditorUserBuildSettings.activeBuildTarget != buildTarget)
        {
            throw new InvalidOperationException(
                "Switch the active target to " + buildTarget + " before the shader census (" + target + ").");
        }

        string outputFolder = "Temp/OmniShaderCensus/" + target;
        string forwardPlus = "not-used";
        Func<string> build;
        switch (target)
        {
            case "regression":
                build = () => RenderingRegressionPlayerBuilder.BuildWindowsD3D12();
                break;
            case "earthtomoon-webgpu":
                // 出力は Build/EarthToMoon/WebGPU（固定の場所）。census の Player は Shader が無く動かないので、測った後は作り直す。
                build = () => EarthToMoonPlayerBuilder.BuildWebGpu();
                break;
            case "earthtomoon":
            case "earthtomoon-baseline":
                build = () => EarthToMoonPlayerBuilder.BuildWindows();
                break;
            case "solarsystem":
            case "solarsystem-baseline":
                build = () => SolarSystemPlayerBuilder.BuildWindows();
                break;
            default:
                throw new ArgumentException("Unknown shader census target: " + target);
        }

        bool previousForwardPlus = OmniForwardPlusOnlyBuildScope.Enabled;
        // WebGPU は、実際のビルドと同じ条件で測るため、Forward+ だけに絞る切り替えに触らない。
        if (target != "regression" && !webGpu)
        {
            OmniForwardPlusOnlyBuildScope.Enabled = !target.EndsWith("-baseline", StringComparison.Ordinal);
            forwardPlus = "off";
            if (OmniForwardPlusOnlyBuildScope.Enabled)
            {
                forwardPlus = "on";
            }
        }

        RenderingRegressionPlayerBuilder.WindowsOutputOverride = outputFolder + "/OmniRenderingRegression.exe";
        EarthToMoonPlayerBuilder.WindowsOutputOverride = outputFolder + "/EarthToMoon.exe";
        SolarSystemPlayerBuilder.WindowsOutputOverride = outputFolder + "/SolarSystem.exe";
        s_Census = new Dictionary<string, CensusEntry>(StringComparer.Ordinal);
        s_CensusEmpty = new SortedSet<string>(StringComparer.Ordinal);
        s_CensusKeywords = new Dictionary<CensusEntry, Dictionary<string, int>>();
        s_CensusScopeSeen = false;
        string[] urpAssets = DescribeUrpAssets(buildTarget);
        DateTime censusStartUtc = DateTime.UtcNow;
        var stopwatch = Stopwatch.StartNew();
        string buildResult;
        try
        {
            buildResult = build();
        }
        catch (Exception exception)
        {
            // Shader が無いこと以外の理由でも、コンパイルへ回った分の記録は残す。
            buildResult = "failed: " + exception.Message;
        }
        finally
        {
            OmniForwardPlusOnlyBuildScope.Enabled = previousForwardPlus;
            RenderingRegressionPlayerBuilder.WindowsOutputOverride = null;
            EarthToMoonPlayerBuilder.WindowsOutputOverride = null;
            SolarSystemPlayerBuilder.WindowsOutputOverride = null;
            InvalidatePlayerDataCache(censusStartUtc);
        }

        Dictionary<string, CensusEntry> census = s_Census;
        SortedSet<string> empty = s_CensusEmpty;
        Dictionary<CensusEntry, Dictionary<string, int>> keywordCounts = s_CensusKeywords;
        s_Census = null;
        s_CensusEmpty = null;
        s_CensusKeywords = null;
        foreach (KeyValuePair<CensusEntry, Dictionary<string, int>> pair in keywordCounts)
        {
            pair.Key.keywordCounts = pair.Value
                .OrderByDescending(count => count.Value)
                .ThenBy(count => count.Key, StringComparer.Ordinal)
                .Select(count => count.Key + "=" + count.Value)
                .ToArray();
        }

        CensusEntry[] entries = census.Values
            .OrderByDescending(entry => entry.variants)
            .ThenBy(entry => entry.shader, StringComparer.Ordinal)
            .ToArray();
        var report = new CensusReport
        {
            label = target,
            buildTarget = buildTarget.ToString(),
            urpAssets = urpAssets,
            forwardPlusOnlyScope = forwardPlus,
            shaderScopeSeen = s_CensusScopeSeen,
            buildResult = buildResult,
            elapsedSeconds = stopwatch.Elapsed.TotalSeconds,
            shaders = entries.Select(entry => entry.assetPath + "|" + entry.shader).Distinct().Count(),
            nonRadialShaders = entries.Where(entry => !entry.radial)
                .Select(entry => entry.assetPath + "|" + entry.shader).Distinct().Count(),
            totalVariants = entries.Sum(entry => entry.variants),
            radialVariants = entries.Where(entry => entry.radial).Sum(entry => entry.variants),
            nonRadialVariants = entries.Where(entry => !entry.radial).Sum(entry => entry.variants),
            entries = entries,
            emptyArrivals = empty.ToArray(),
        };
        // Shader をコンパイルしないビルドの工程別の時間（スクリプトのコンパイル、資産の書き出しなど）。
        BuildReport latest = BuildReport.GetLatestReport();
        if (latest != null)
        {
            report.buildSteps = OmniBuildStepReport.Describe(latest, 1);
        }

        string folder = CensusDirectory + "/" + target;
        Directory.CreateDirectory(folder);
        File.WriteAllText(folder + "/census.json", JsonUtility.ToJson(report, true), new UTF8Encoding(false));
        string summary = DescribeCensus(report);
        File.WriteAllText(folder + "/summary.txt", summary, new UTF8Encoding(false));
        if (entries.Length == 0)
        {
            throw new InvalidOperationException("Shader census recorded nothing (" + buildResult + "). See " + folder);
        }

        return "Shader census written under " + folder + "\n" + summary;
    }

    /// <summary>
    /// 複製のプロジェクトのバッチモードから、EarthToMoon の WebGPU 版の census を取ります（-buildTarget WebGL で開く）。
    /// 結果は TestResults/ShaderCensus/earthtomoon-webgpu。終わったら Editor を終了します（失敗なら終了コード 1）。
    /// </summary>
    public static void EarthToMoonWebGpuCensusCommandLine()
    {
        int code = 0;
        try
        {
            Debug.Log(RunCensus("earthtomoon-webgpu"));
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            code = 1;
        }

        EditorApplication.Exit(code);
    }

    /// <summary>Shader が Radial 対象か（fork の置き場、生成物の置き場、Omni の Shader 名）。</summary>
    internal static bool IsRadialShader(string shaderName, string assetPath)
    {
        return (assetPath ?? string.Empty).StartsWith("Assets/Radial/", StringComparison.Ordinal) ||
            (shaderName ?? string.Empty).StartsWith("Omni/", StringComparison.Ordinal);
    }

    private static string DescribeCensus(CensusReport report)
    {
        var text = new StringBuilder();
        text.AppendLine("Shader census: " + report.label + " (" + report.buildTarget + ")");
        text.AppendLine("URP assets: " + string.Join(", ", report.urpAssets));
        text.AppendLine("Forward+ only scope: " + report.forwardPlusOnlyScope +
            ", shader scope seen: " + report.shaderScopeSeen);
        text.AppendLine("Build: " + report.buildResult);
        text.AppendLine("Elapsed: " + report.elapsedSeconds.ToString("F0") + " s");
        if (!string.IsNullOrEmpty(report.buildSteps))
        {
            text.Append(report.buildSteps);
        }
        text.AppendLine("Shaders reaching compilation: " + report.shaders + " (non-Radial " + report.nonRadialShaders + ")");
        text.AppendLine("Variants: total " + report.totalVariants + ", Radial " + report.radialVariants +
            ", non-Radial " + report.nonRadialVariants);
        text.AppendLine();
        text.AppendLine("variants\tradial\tdecision\treason\tshader\tassetPath");
        foreach (IGrouping<string, CensusEntry> group in report.entries
            .GroupBy(entry => entry.assetPath + "|" + entry.shader)
            .OrderByDescending(group => group.Sum(entry => entry.variants))
            .ThenBy(group => group.Key, StringComparer.Ordinal))
        {
            CensusEntry first = group.First();
            string radial = "-";
            if (first.radial)
            {
                radial = "R";
            }

            text.AppendLine(group.Sum(entry => entry.variants) + "\t" + radial + "\t" +
                first.decision + "\t" + first.reason + "\t" + first.shader + "\t" + first.assetPath);
        }

        text.AppendLine();
        text.AppendLine("Arrived with no variants (stripped earlier): " + report.emptyArrivals.Length);
        return text.ToString();
    }

    private static void RecordCensus(Shader shader, ShaderSnippetData snippet, IList<ShaderCompilerData> data)
    {
        if (shader == null || data == null)
        {
            return;
        }

        string assetPath = AssetDatabase.GetAssetPath(shader);
        if (data.Count == 0)
        {
            s_CensusEmpty.Add(shader.name + " (" + assetPath + ")");
            return;
        }

        string key = shader.name + "|" + assetPath + "|" + snippet.passName + "|" + snippet.shaderType;
        if (!s_Census.TryGetValue(key, out CensusEntry entry))
        {
            entry = new CensusEntry
            {
                shader = shader.name,
                assetPath = assetPath,
                pass = snippet.passName,
                stage = snippet.shaderType.ToString(),
                radial = IsRadialShader(shader.name, assetPath),
                decision = "(no scope)",
                reason = string.Empty,
            };
            OmniBuildShaderScope scope = OmniBuildShaderScope.Active;
            if (scope != null)
            {
                s_CensusScopeSeen = true;
                entry.decision = scope.Closure.Classify(shader).ToString();
                if (scope.Closure.KeepReasons.TryGetValue(assetPath, out string reason))
                {
                    entry.reason = reason;
                }
            }

            s_Census.Add(key, entry);
        }

        entry.variants += data.Count;
        entry.calls++;
        entry.maxCall = Math.Max(entry.maxCall, data.Count);
        // どのキーワードが何件に入っているかも残す（どのキーワードが組合せを増やしているかの切り分け用）。
        AddKeywordCounts(entry, data);

        // 数えるだけで、コンパイルはさせない。
        data.Clear();
    }

    /// <summary>
    /// census の Player はコンパイル済みの Shader を持ちません。Unity は入力が同じなら Library/PlayerDataCache のデータを次のビルドで使い回す
    /// （ログに「player data was not rebuilt」と出る）ので、census の直後に通常のビルドをすると Shader の無い Player ができます。
    /// census が書いたキャッシュを消して、次のビルドがデータを作り直すようにします。
    /// </summary>
    private static void InvalidatePlayerDataCache(DateTime sinceUtc)
    {
        const string root = "Library/PlayerDataCache";
        if (!Directory.Exists(root))
        {
            return;
        }

        DateTime threshold = sinceUtc.AddSeconds(-1);
        foreach (string folder in Directory.GetDirectories(root))
        {
            if (Directory.GetLastWriteTimeUtc(folder) >= threshold)
            {
                Directory.Delete(folder, true);
            }
        }
    }

    private static void AddKeywordCounts(CensusEntry entry, IList<ShaderCompilerData> data)
    {
        if (!s_CensusKeywords.TryGetValue(entry, out Dictionary<string, int> counts))
        {
            counts = new Dictionary<string, int>(StringComparer.Ordinal);
            s_CensusKeywords.Add(entry, counts);
        }

        counts.TryGetValue("(variants)", out int total);
        counts["(variants)"] = total + data.Count;
        for (int index = 0; index < data.Count; index++)
        {
            ShaderKeyword[] keywords = data[index].shaderKeywordSet.GetShaderKeywords();
            for (int keyword = 0; keyword < keywords.Length; keyword++)
            {
                string name = keywords[keyword].name;
                counts.TryGetValue(name, out int count);
                counts[name] = count + 1;
            }
        }
    }

    public void OnProcessShader(Shader shader, ShaderSnippetData snippet, IList<ShaderCompilerData> data)
    {
        if (s_Census != null)
        {
            RecordCensus(shader, snippet, data);
            return;
        }

        if (!s_Active || shader == null || data == null || data.Count == 0)
        {
            return;
        }

        string key = shader.name + "|" + snippet.passName + "|" + snippet.shaderType;
        if (!s_Targets.Contains(key))
        {
            // 対象でない Shader はコンパイルしない（実測のためのビルドで、対象に届くまで数十分かかるのを避ける）。
            // URP の stripper より後なので、対象の生き残りには影響しない。記録後はビルドを打ち切る。
            data.Clear();
            return;
        }

        var variants = new string[data.Count];
        var names = new List<string>();
        for (int index = 0; index < data.Count; index++)
        {
            names.Clear();
            foreach (ShaderKeyword keyword in data[index].shaderKeywordSet.GetShaderKeywords())
            {
                names.Add(keyword.name);
            }

            names.Sort(StringComparer.Ordinal);
            variants[index] = string.Join(" ", names);
        }

        string assetPath = AssetDatabase.GetAssetPath(shader);
        var record = new Record
        {
            shader = shader.name,
            assetPath = assetPath,
            pass = snippet.passName,
            stage = snippet.shaderType.ToString(),
            count = data.Count,
            buildTarget = s_BuildTarget,
            urpAssets = s_UrpAssets,
            variants = variants,
        };
        string file = OutputDirectory + "/" + Sanitize(shader.name) + "__" +
            Sanitize(Path.GetFileNameWithoutExtension(assetPath)) + "__" + snippet.passName + "__" +
            snippet.shaderType + ".json";
        File.WriteAllText(file, JsonUtility.ToJson(record, true), new UTF8Encoding(false));
        Debug.Log("[ShaderVariantProbe] recorded " + data.Count + " variants: " + file);
        if (s_Pending.Remove(key) && s_Pending.Count == 0)
        {
            Completed = true;
            throw new BuildFailedException("Shader variant probe complete.");
        }
    }

    private static string[] DescribeUrpAssets(BuildTarget target)
    {
        NamedBuildTarget named = NamedBuildTarget.FromBuildTargetGroup(BuildPipeline.GetBuildTargetGroup(target));
        QualitySettings.GetRenderPipelineAssetsForPlatform(
            named.TargetName, out HashSet<UniversalRenderPipelineAsset> assets, out bool _);
        var result = new List<string>();
        foreach (UniversalRenderPipelineAsset asset in assets)
        {
            if (asset != null)
            {
                result.Add(asset.name);
            }
        }

        return result.ToArray();
    }

    private static string Sanitize(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (char character in value)
        {
            builder.Append(char.IsLetterOrDigit(character) || character == '-' ? character : '_');
        }

        return builder.ToString();
    }
}
