using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Globalization;
using System.Text.RegularExpressions;
using static Omni.Developer.RecordingValidation;

namespace Omni.Developer;

internal static class ManagerEvidence
{
    private static readonly string[] ProjectRoots = ["Assets", "Packages", "ProjectSettings"];
    private static readonly string[] EvidenceFiles = ["nativeInput", "screen", "editorLog", "assetSnapshotBefore", "assetSnapshotAfter"];
    private static readonly (string Name, int Count, string Reason)[] Cases =
        [("zero", 0, "no-match"), ("multiple", 2, "multiple-matches"), ("unsupported", 0, "unsupported-environment")];

    internal static int Snapshot(string projectPath, string outputPath)
    {
        string project = ResolvePath(projectPath);
        string output = ResolvePath(outputPath);
        Require(!PathComparer.Equals(project, output) && !IsStrictChild(project, output), "Supply an output outside the isolated Unity project.");
        ValidateProject(project);
        string hash = DigestTree(project, ComparePathParts);
        // Keep snapshots byte-compatible with previous captures. Formal acceptance compares their SHA-256.
        string json = "{\n  \"project\": " + QuoteAsciiJson(project)
            + ",\n  \"roots\": [\n    \"Assets\",\n    \"Packages\",\n    \"ProjectSettings\"\n  ],\n  \"treeSha256\": \"" + hash + "\"\n}\n";
        using var file = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(file, new UTF8Encoding(false)) { NewLine = Environment.NewLine };
        writer.Write(json.Replace("\n", Environment.NewLine, StringComparison.Ordinal));
        return 0;
    }

    internal static int Assemble(string repo, string input, string destination)
    {
        string output = ResolvePath(destination);
        var draft = ReadObject(ResolvePath(input));
        var catalog = ReadObject(Path.Combine(repo, "Tools", "SampleProjectAcceptance", "profiles.json"));
        string environment = String(draft, "environment");
        var profile = catalog["UnityUpgrade"]!.AsObject();
        if (String(profile, "environment") != environment)
            profile = catalog["UnityUpgradeEnvironments"]?[environment]?.AsObject()
                ?? throw new InvalidDataException($"No registered UnityUpgrade environment: {environment}");
        Require(String(profile, "environment") == environment, $"No registered UnityUpgrade environment: {environment}");
        string unity = String(profile, "unity");
        string revision = String(profile, "revision");
        bool useOriginal = draft.ContainsKey("projectInputs");
        string sourceRoot = useOriginal ? ResolvePath(String(draft, "projectInputs"))
            : Path.Combine(ResolvePath(String(draft, "corpus")), "source");
        string source = ResolvePath(useOriginal ? Path.Combine(sourceRoot, "Universal3Dsample")
            : Path.Combine(sourceRoot, environment, String(profile, "representative")));
        Require(IsStrictChild(sourceRoot, source), "The sample source is outside the configured input directory.");
        ValidateProject(source);
        var packages = ReadObject(Path.Combine(source, "Packages", "manifest.json"))["dependencies"]!.AsObject();
        Require(!packages.ContainsKey("com.alonecraft.omni") &&
            !Directory.Exists(Path.Combine(source, "Packages", "com.alonecraft.omni")), $"Sample must start without Omni: {source}");
        if (!useOriginal)
        {
            Require(String(packages, "com.unity.render-pipelines.universal") == String(profile, "urp"),
                $"Unexpected URP declaration: {source}");
            string projectVersion = File.ReadAllText(Path.Combine(source, "ProjectSettings", "ProjectVersion.txt"));
            Require(Regex.IsMatch(projectVersion, @"(?m)^m_EditorVersion:\s*" + Regex.Escape(unity) + @"\s*$"),
                $"Unexpected source Editor version: {source}");
        }
        // The acceptance harness orders slash-separated relative paths by UTF-16 code unit.
        string baseline = DigestTree(source, StringComparer.Ordinal.Compare);
        string candidate = ResolvePath(String(draft, "package"));
        string sha = FileSha(candidate);
        Require(sha == String(draft, "packageSha256"), "The selected Omni package changed. Open a new Manager observation for this package.");

        string root = Path.GetDirectoryName(output)!;
        string artifacts = Path.Combine(root, "artifacts-" + Guid.NewGuid().ToString("N"));
        var cases = new JsonObject();
        var projects = new HashSet<string>(PathComparer);
        foreach ((string name, int count, string reason) in Cases)
        {
            var supplied = draft["cases"]?[name]?.AsObject() ?? throw new InvalidDataException($"Missing Manager case: {name}");
            var countField = supplied["matchCount"];
            Require(int.TryParse(countField?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int observed)
                && (observed == count || name == "multiple" && observed > count), $"Unexpected observed Manager match count: {name}");
            string reasonShown = String(supplied, "displayedReason");
            Require(!string.IsNullOrWhiteSpace(reasonShown), $"The observed Manager stop, count or visible reason is missing: {name}");
            string before = ResolvePath(String(supplied, "assetSnapshotBefore"));
            string after = ResolvePath(String(supplied, "assetSnapshotAfter"));
            var snapshot = ReadObject(before);
            string project = String(snapshot, "project");
            Require(Path.IsPathFullyQualified(project) && IsHash(String(snapshot, "treeSha256")) &&
                snapshot["roots"] is JsonArray roots && roots.Select(item => item!.GetValue<string>()).SequenceEqual(ProjectRoots),
                $"The snapshot must fingerprint all authored project roots: {before}");
            Require(projects.Add(ResolvePath(project)), "Capture the three Manager cases in separate isolated projects");
            Require(!PathComparer.Equals(before, after) && FileSha(before) == FileSha(after),
                $"Separate before and after snapshots must prove identical asset state: {name}");

            string folder = Path.Combine(artifacts, name);
            Directory.CreateDirectory(folder);
            var copied = new JsonObject();
            foreach (string kind in EvidenceFiles)
            {
                string original = ResolvePath(String(supplied, kind));
                string target = Path.Combine(folder, kind + Path.GetExtension(original));
                File.Copy(original, target);
                Require(new FileInfo(target).Length > 0, $"The Manager UI artifact is missing or changed: {name}/{kind}");
                copied[kind] = new JsonObject
                {
                    ["path"] = Path.GetRelativePath(root, target).Replace(Path.DirectorySeparatorChar, '/'),
                    ["sha256"] = FileSha(target)
                };
                if (kind == "editorLog")
                    Require(File.ReadLines(target).Contains($"Initialize engine version: {unity} ({revision})", StringComparer.Ordinal),
                        $"Manager UI Editor log does not identify the required revision: {name}");
            }
            Require(String(copied["assetSnapshotBefore"]!.AsObject(), "sha256") ==
                String(copied["assetSnapshotAfter"]!.AsObject(), "sha256"), $"Asset snapshots changed during capture: {name}");
            cases[name] = new JsonObject
            {
                ["matchCount"] = count, ["reason"] = reason, ["action"] = "switch-to-logarithmic",
                ["outcome"] = "BlockedBeforeAssetWrite", ["displayedReason"] = reasonShown, ["artifacts"] = copied
            };
        }
        string staged = output + "." + Guid.NewGuid().ToString("N") + ".pending";
        try
        {
            File.WriteAllBytes(staged, UrpLayers.JsonBytes(new JsonObject
            {
                ["schemaVersion"] = 2, ["packageSha256"] = sha,
                ["editor"] = new JsonObject { ["version"] = unity, ["revision"] = revision },
                ["inputRoute"] = "OS", ["representativeSourceSha256"] = baseline, ["cases"] = cases
            }));
            File.Move(staged, output, overwrite: true);
        }
        finally { File.Delete(staged); }
        return 0;
    }

    private static string DigestTree(string root, Comparison<string> comparePaths)
    {
        var paths = new List<string>();
        foreach (string folder in ProjectRoots)
        {
            var pending = new Stack<string>();
            pending.Push(Path.Combine(root, folder));
            while (pending.TryPop(out string? directory))
            {
                foreach (FileSystemInfo entry in new DirectoryInfo(directory).EnumerateFileSystemInfos())
                {
                    if (entry is DirectoryInfo)
                    {
                        if ((entry.Attributes & FileAttributes.ReparsePoint) == 0) pending.Push(entry.FullName);
                    }
                    else if (File.Exists(entry.FullName))
                        paths.Add(Path.GetRelativePath(root, entry.FullName).Replace(Path.DirectorySeparatorChar, '/'));
                }
            }
        }
        paths.Sort(comparePaths);
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string path in paths)
        {
            string absolute = Path.Combine(root, path);
            Require(IsStrictChild(root, ResolvePath(absolute)), $"Path is outside its owned root: {absolute}");
            digest.AppendData(Encoding.UTF8.GetBytes(path + "\0"));
            using var stream = File.OpenRead(absolute);
            digest.AppendData(SHA256.HashData(stream));
        }
        return Convert.ToHexStringLower(digest.GetHashAndReset());
    }

    private static int ComparePathParts(string left, string right)
    {
        string[] a = left.Split('/');
        string[] b = right.Split('/');
        for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            int order = PathComparer.Compare(a[i], b[i]);
            if (order != 0) return order;
        }
        return a.Length.CompareTo(b.Length);
    }

    private static string QuoteAsciiJson(string value)
    {
        var quoted = new StringBuilder("\"");
        foreach (char character in value)
        {
            quoted.Append(character switch
            {
                '\"' => "\\\"", '\\' => "\\\\", '\r' => "\\r", '\n' => "\\n", '\t' => "\\t",
                '\b' => "\\b", '\f' => "\\f", < ' ' or > '~' => $"\\u{(int)character:x4}", _ => character.ToString()
            });
        }
        return quoted.Append('\"').ToString();
    }

    private static void ValidateProject(string project)
    {
        foreach (string folder in ProjectRoots)
            Require(Directory.Exists(Path.Combine(project, folder)), $"Missing isolated project folder: {folder}");
    }

    private static JsonObject ReadObject(string file) =>
        JsonNode.Parse(File.ReadAllText(file))?.AsObject() ?? throw new InvalidDataException($"Missing JSON object: {file}");
    private static string String(JsonObject item, string key) =>
        item[key]?.GetValue<string>() ?? throw new InvalidDataException($"Missing {key}.");
}
