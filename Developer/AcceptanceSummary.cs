using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Omni.Developer;

internal static class AcceptanceSummary
{
    private static readonly string[] Stages = ["baseline", "baseline-build", "import", "installed", "convert", "repeat", "restore", "reenter", "build"];
    private static readonly HashSet<string> Switching = new(["convert", "repeat", "restore", "reenter", "project-convert", "project-restore"], StringComparer.Ordinal);
    private static readonly Regex ConsoleErrors = new(@"^(?:[\w.]*Exception:|Shader error in|Assertion failed).*$", RegexOptions.Multiline);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    internal static int Run(string folder, TextWriter? log)
    {
        string run = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!Directory.Exists(run)) throw new DirectoryNotFoundException(run);
        string input = Path.Combine(run, "results");
        string[] samples = Directory.Exists(input) ? Directory.GetDirectories(input).Order(StringComparer.Ordinal).ToArray() : [];
        var markdown = new List<string> { "# SampleProjects acceptance", "", $"Run: `{Path.GetFileName(run)}`", "",
            "構造・実行の結果。画像による受入は別途必要。未実行・中断・比較不能を合格に数えない。", "",
            "| Sample | Stage | Structural result | Observed scenes | Details |", "|---|---|---|---:|---|" };
        var results = new JsonObject();
        foreach (string sample in samples)
        {
            string name = Path.GetFileName(sample);
            var stages = new JsonObject();
            foreach (string step in Stages)
            {
                var result = Classify(Read(sample, step + ".process.json"), Read(sample, step + ".json"), step);
                stages[step] = result;
                markdown.Add($"| {name} | {step} | {result["outcome"]} | {result["sceneCount"]} | {result["details"]} |");
            }
            results[name] = new JsonObject
            {
                ["stages"] = stages, ["restorationComparisons"] = Restoration(sample),
                ["overallAcceptance"] = "RequiresSeparateVisualAndPlayerReview"
            };
        }
        string summary = Path.Combine(run, "summary.json");
        File.WriteAllText(summary, results.ToJsonString(Json).ReplaceLineEndings(Environment.NewLine));
        File.WriteAllText(Path.Combine(run, "summary.md"), string.Join(Environment.NewLine, markdown) + Environment.NewLine);
        foreach (string sample in samples) AcceptanceSummaryVisuals.ContactSheets(sample);
        log?.WriteLine(summary);
        return 0;
    }

    private static JsonObject Classify(JsonObject? receipt, JsonObject? report, string step)
    {
        if (receipt?["exitCode"] == null) return Result("Unavailable", "No completed process receipt");
        int exit = Number(receipt["exitCode"]);
        int compileErrors = Items(receipt["compileErrors"]).Count;
        if (compileErrors != 0 || exit != 0) return Result("Failed", $"Process exit={exit}; compile errors={compileErrors}");
        string? log = Text(receipt["log"]);
        bool logMissing = string.IsNullOrEmpty(log) || !File.Exists(log);
        const string missingLog = "Console log missing; exception check not performed";
        JsonArray scenes = Items(report?["scenes"]);
        if (!logMissing)
        {
            string[] errors = ConsoleErrors.Matches(File.ReadAllText(log!).ReplaceLineEndings("\n")).Select(match => match.Value).ToArray();
            if (errors.Length > 0)
            {
                var failed = Result("Failed", $"Exception/shader/assert log entries={errors.Length} (includes shutdown)", scenes.Count);
                failed["logErrors"] = JsonSerializer.SerializeToNode(errors);
                return failed;
            }
        }
        if (step == "import") return logMissing ? Result("Unavailable", missingLog) : Result("Passed", "Process completed; identity checked in installed stage");
        if (report == null) return Result("Unavailable", "No structured stage report");
        if (report.ContainsKey("result"))
        {
            if (Text(report["result"]) != "Succeeded" || Truth(report["errors"]))
                return Result("Failed", $"Build result={Text(report["result"]) ?? "None"}; errors={report["errors"]?.ToString() ?? "None"}", scenes.Count);
            if (scenes.Count == 0) return Result("Unavailable", "Build contains no scenes");
            return logMissing ? Result("Unavailable", missingLog, scenes.Count) : Result("Passed", "Process and structured observations completed", scenes.Count);
        }
        if (scenes.Count == 0 || scenes.Any(scene => scene is not JsonObject)) return Result("Unavailable", "No scene observations", scenes.Count);
        JsonObject[] eligible = scenes.OfType<JsonObject>().Where(scene => !Truth(scene["exclusion"])).ToArray();
        if (eligible.Length == 0)
        {
            var excluded = Result("Unavailable", "All discovered scenes were excluded");
            excluded["excludedSceneCount"] = scenes.Count;
            return excluded;
        }
        int logged = Items(report["errors"]).Count;
        int defects = eligible.Count(scene => Truth(scene["exception"]) || Number(scene["missingScripts"]) > 0 ||
            Truth(scene["shaderErrors"]) || Number(scene["nullMaterials"]) > 0);
        JsonObject[] switches = eligible.Where(scene => Truth(scene["outcome"])).ToArray();
        int rejected = switches.Count(scene => !Truth(scene["switchSucceeded"]) || Number(scene["conversionErrors"]) > 0);
        int missingSwitches = Switching.Contains(step) ? eligible.Length - switches.Length : 0;
        int missingImages = eligible.Count(scene => Items(scene["captures"]).Count == 0 || Items(scene["captures"]).Any(path => !File.Exists(Text(path))));
        int missingSubjects = eligible.Count(scene => Number(scene["activeRenderers"]) == 0);
        string details = $"logged errors={logged}; rejected={rejected}; defects={defects}; missing actions={missingSwitches}; " +
            $"missing captures={missingImages}; no active Renderer observations={missingSubjects}";
        if (logMissing) details += "; console log missing, exception check not performed";
        bool failedObservation = logged > 0 || defects > 0 || rejected > 0;
        bool visualMissing = missingImages > 0 || missingSubjects > 0;
        var result = Result(failedObservation ? "Failed" : visualMissing || missingSwitches > 0 || logMissing ? "Unavailable" : "Passed", details, eligible.Length);
        result["excludedSceneCount"] = scenes.Count - eligible.Length;
        result["visualOutcome"] = visualMissing ? "Unavailable" : "RequiresVisualReview";
        result["visualCaveat"] = "Procedural/ECS/VFX subjects require separate observations; Renderer count is not universal visibility proof";
        return result;
    }

    private static JsonArray Restoration(string sample)
    {
        var results = new JsonArray();
        JsonObject? baseline = Read(sample, "baseline.json"), restored = Read(sample, "restore.json");
        if (baseline == null || restored == null) return results;
        var originals = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (JsonObject scene in Items(baseline["scenes"]).OfType<JsonObject>())
            if (Text(scene["path"]) is string path) originals[path] = scene;
        JsonObject? visibility = Read(sample, "visibility.json");
        foreach (JsonObject scene in Items(restored["scenes"]).OfType<JsonObject>())
        {
            if (Text(scene["path"]) is not string path || !originals.TryGetValue(path, out JsonObject? original)) continue;
            var left = Items(original["captures"]);
            var right = Items(scene["captures"]);
            for (int index = 0; index < Math.Max(left.Count, right.Count); index++)
            {
                JsonObject comparison;
                if (index >= left.Count || index >= right.Count) comparison = AcceptanceSummaryVisuals.Unavailable("Missing matching camera capture");
                else
                {
                    string first = Text(left[index]) ?? "", second = Text(right[index]) ?? "";
                    JsonObject? proof = visibility?[$"{path}#{index}"] as JsonObject;
                    comparison = proof?["subjectsVisible"]?.ToJsonString() == "true" &&
                        JsonNode.DeepEquals(JsonValue.Create(Digest(first)), proof["baselineSha256"]) &&
                        JsonNode.DeepEquals(JsonValue.Create(Digest(second)), proof["restoreSha256"])
                        ? AcceptanceSummaryVisuals.Compare(first, second)
                        : AcceptanceSummaryVisuals.Unavailable("Subject visibility not verified in both exact captures");
                }
                comparison["scene"] = path;
                comparison["cameraIndex"] = index;
                comparison["materialReferencesEqual"] = JsonNode.DeepEquals(original["materials"], scene["materials"]);
                results.Add(comparison);
            }
        }
        return results;
    }

    private static string? Digest(string path)
    {
        if (!File.Exists(path)) return null;
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    internal static JsonObject? Read(string folder, string name)
    {
        string path = Path.Combine(folder, name);
        return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path))?.AsObject() : null;
    }

    internal static string? Text(JsonNode? value) => value is JsonValue node && node.TryGetValue<string>(out var text) ? text : null;
    internal static JsonArray Items(JsonNode? value) => value as JsonArray ?? [];
    private static int Number(JsonNode? value) => value is JsonValue node && node.TryGetValue<int>(out int number) ? number : 0;
    private static bool Truth(JsonNode? value) => value switch
    {
        null => false, JsonArray items => items.Count > 0, JsonObject fields => fields.Count > 0,
        JsonValue v when v.TryGetValue<bool>(out bool flag) => flag,
        JsonValue v when v.TryGetValue<decimal>(out decimal number) => number != 0,
        JsonValue v when v.TryGetValue<string>(out string? text) => !string.IsNullOrEmpty(text), _ => true
    };
    private static JsonObject Result(string outcome, string details, int sceneCount = 0) =>
        new() { ["outcome"] = outcome, ["details"] = details, ["sceneCount"] = sceneCount };
}
