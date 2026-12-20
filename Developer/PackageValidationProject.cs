using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Omni.Developer;

internal static class PackageValidationProject
{
    private const string TestFramework = "com.unity.test-framework";
    private const string ManifestPath = "Packages/manifest.json";
    private const string ExpectedPath = "OmniExpected.json";
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    internal static int Run(string repo, string[] arguments, TextWriter? receipt)
    {
        if (arguments.Length == 0 || arguments[0] is not ("core" or "packages" or "demo"))
            throw new ArgumentException("release prepare-validation <core|packages|demo> --out <新規フォルダー>");
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int index = 1; index < arguments.Length; index++)
        {
            string[] fields = arguments[index].Split('=', 2);
            string option = fields[0];
            if (option is not ("--dist" or "--urp-template" or "--tag" or "--version" or "--out" or "--unity" or "--urp"))
                throw new ArgumentException($"Unknown option: {option}");
            string value = fields.Length == 2 ? fields[1] : index + 1 < arguments.Length && !arguments[index + 1].StartsWith("--", StringComparison.Ordinal)
                ? arguments[++index] : "";
            if (string.IsNullOrEmpty(value)) throw new ArgumentException($"Missing value for {option}");
            options[option] = value;
        }
        if (!options.TryGetValue("--out", out string? destination)) throw new ArgumentException("--out を指定してください。");
        try
        {
            string tag = options.GetValueOrDefault("--tag") ?? ReleaseCheck.GetEnvironmentTag() ?? "";
            string version = ReleaseCheck.ParseTag(options.TryGetValue("--version", out string? explicitVersion) ? "v" + explicitVersion : tag);
            string dist = Path.GetFullPath(options.GetValueOrDefault("--dist") ?? "dist");
            string template = options.GetValueOrDefault("--urp-template") ?? Environment.GetEnvironmentVariable("OMNI_URP_TEMPLATE") ?? "";
            string output = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
            string? unity = options.GetValueOrDefault("--unity");
            string? urp = options.GetValueOrDefault("--urp");
            if ((unity != null || urp != null) && (arguments[0] != "core" || unity == null || urp == null ||
                !Regex.IsMatch(unity, @"\A[0-9]{4}\.[0-9]+\.[0-9]+[abfp][0-9]+\z") ||
                !Regex.IsMatch(urp, @"\A[0-9]+\.[0-9]+\.[0-9]+\z")))
                throw new InvalidDataException("Core の別版検証には --unity と --urp に完全な版を指定してください。");
            string project = Build(repo, arguments[0], dist, version, template, output, unity, urp);
            Console.WriteLine(project);
            receipt?.WriteLine(project);
            return 0;
        }
        catch (InvalidDataException error)
        {
            string message = "ERROR: " + error.Message;
            Console.Error.WriteLine(message);
            receipt?.WriteLine(message);
            return 1;
        }
    }

    private static string Build(string repo, string kind, string dist, string version, string template, string output,
        string? targetUnity, string? targetUrp)
    {
        if (kind == "core" && !File.Exists(template))
            throw new InvalidDataException("Core rendering validation requires --urp-template or OMNI_URP_TEMPLATE.");
        if (Path.Exists(output)) throw new InvalidDataException($"検証プロジェクトの出力先に新しいフォルダーを指定してください。{output}");
        string parent = Path.GetDirectoryName(output) ?? throw new InvalidDataException("出力フォルダーを指定してください。");
        var sourceManifest = Read(Path.Combine(repo, ManifestPath));
        string framework = (string?)sourceManifest["dependencies"]?[TestFramework] ?? "1.5.1";
        var config = Read(Path.Combine(repo, "Packaging/packages.json"));
        string unity = targetUnity ?? ReleaseCheck.ReadUnityVersion(repo);
        string staging = Directory.CreateDirectory(Path.Combine(parent, ".omni-validation-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            string project = staging;
            var dependencies = new Dictionary<string, string>(StringComparer.Ordinal) { [TestFramework] = framework };
            if (targetUrp != null)
            {
                dependencies.Add("com.unity.render-pipelines.universal", targetUrp);
                dependencies.Add("com.unity.visualeffectgraph", targetUrp);
            }
            if (kind == "demo")
            {
                string archive = Existing(Path.Combine(dist, $"Omni.Demo-{version}.zip"));
                ZipFile.ExtractToDirectory(archive, staging);
                project = Path.Combine(staging, $"Omni.Demo-{version}");
                if (!File.Exists(Path.Combine(project, ManifestPath))) throw new InvalidDataException("デモ ZIP に Unity プロジェクトがありません。");
            }
            else
            {
                string packages = Directory.CreateDirectory(Path.Combine(project, "Packages")).FullName;
                (string Key, string Prefix)[] artifacts = kind == "core"
                    ? [("core", "Omni")]
                    : [("core", "Omni"), ("samples", "Omni.Samples"), ("experimental", "Omni.Experimental"), ("timeline", "Omni.Timeline")];
                foreach (var (key, prefix) in artifacts)
                {
                    string name = $"{prefix}-{version}.tgz";
                    File.Copy(Existing(Path.Combine(dist, name)), Path.Combine(packages, name));
                    string packageName = (string?)config[key]?["name"] ?? throw new InvalidDataException($"Missing package name: {key}");
                    dependencies.Add(packageName, "file:" + name);
                }
                string settings = Directory.CreateDirectory(Path.Combine(project, "ProjectSettings")).FullName;
                File.WriteAllText(Path.Combine(settings, "ProjectVersion.txt"), "m_EditorVersion: " + unity + Environment.NewLine);
                if (kind == "core") InstallUrpSettings(project, template);
            }
            SetManifest(project, dependencies);
            CopyTests(repo, project);
            var expected = new JsonObject { ["version"] = version, ["core"] = true, ["samples"] = kind == "packages" };
            if (kind != "demo") expected["coreOnly"] = kind == "core";
            expected["demo"] = kind == "demo";
            if (targetUrp != null)
            {
                using var coreArchive = File.OpenRead(Path.Combine(project, "Packages", $"Omni-{version}.tgz"));
                expected["unity"] = unity;
                expected["urp"] = targetUrp;
                expected["coreSha256"] = Convert.ToHexString(SHA256.HashData(coreArchive)).ToLowerInvariant();
            }
            WriteJson(Path.Combine(project, ExpectedPath), expected, newline: false);
            string relativeProject = Path.GetRelativePath(staging, project);
            Directory.Move(staging, output);
            return relativeProject == "." ? output : Path.Combine(output, relativeProject);
        }
        finally { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
    }

    private static void SetManifest(string project, Dictionary<string, string> packages)
    {
        string path = Path.Combine(project, ManifestPath);
        JsonObject manifest = File.Exists(path) ? Read(path) : new JsonObject { ["dependencies"] = new JsonObject() };
        JsonObject dependencies = manifest["dependencies"]?.AsObject() ?? throw new InvalidDataException("Packages/manifest.json has no dependencies.");
        foreach (var (name, value) in packages) dependencies[name] = value;
        manifest["dependencies"] = new JsonObject(dependencies.OrderBy(entry => entry.Key, StringComparer.Ordinal)
            .Select(entry => KeyValuePair.Create(entry.Key, entry.Value?.DeepClone())));
        WriteJson(path, manifest, newline: true);
    }

    private static void InstallUrpSettings(string project, string template)
    {
        const string prefix = "package/ProjectData~/";
        var copied = new HashSet<string>(StringComparer.Ordinal);
        using var file = File.OpenRead(template);
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var archive = new TarReader(gzip);
        while (archive.GetNextEntry() is { } entry)
        {
            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) || !entry.Name.StartsWith(prefix, StringComparison.Ordinal)) continue;
            string name = entry.Name[prefix.Length..];
            if (name.Split('/').Any(part => part is "" or "." or ".." || part.Contains(':') || part.Contains('\\')))
                throw new InvalidDataException("Invalid template path: " + entry.Name);
            if (name is not ("Assets/Settings.meta" or "ProjectSettings/GraphicsSettings.asset" or "ProjectSettings/QualitySettings.asset")
                && !name.StartsWith("Assets/Settings/", StringComparison.Ordinal)) continue;
            string path = Path.Combine(project, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            entry.DataStream?.CopyTo(target);
            copied.Add(name);
        }
        if (!copied.IsSupersetOf(["ProjectSettings/GraphicsSettings.asset", "ProjectSettings/QualitySettings.asset"]))
            throw new InvalidDataException("The URP template does not contain graphics and quality settings.");
    }

    private static void CopyTests(string repo, string project)
    {
        string source = Path.Combine(repo, "Packaging/unity-validation/Assets/OmniValidation");
        string target = Path.Combine(project, "Assets/OmniValidation");
        if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
        Directory.CreateDirectory(target);
        foreach (string dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, dir)));
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(target, Path.GetRelativePath(source, file)));
    }

    private static string Existing(string path) => File.Exists(path) ? path : throw new InvalidDataException("Missing: " + path);

    private static JsonObject Read(string path) => JsonNode.Parse(File.ReadAllText(path))?.AsObject()
        ?? throw new InvalidDataException("JSON object missing: " + path);

    private static void WriteJson(string path, JsonObject value, bool newline) =>
        File.WriteAllText(path, value.ToJsonString(Indented).ReplaceLineEndings(Environment.NewLine) + (newline ? Environment.NewLine : ""));
}
