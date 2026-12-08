using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using static Omni.Developer.PackageArchiveChecks;

namespace Omni.Developer;

internal static class DemoSampleValidation
{
    internal static int Run(string root, string[] args, TextWriter? log)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
        {
            string[] option = args[i].Split('=', 2);
            if (option[0] is not ("--core" or "--sample" or "--version")) throw new ArgumentException("Unknown option: " + option[0]);
            string value = option.Length == 2 ? option[1] : ++i < args.Length ? args[i] : "";
            if (value.Length == 0 || value.StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException("Missing value for " + option[0]);
            options[option[0]] = value;
        }
        if (options.Count != 3) throw new ArgumentException("release validate-demo-sample --core <core.tgz> --sample <sample.tgz> --version <version>");
        var errors = new List<string>();
        Validate(root, options["--core"], options["--sample"], options["--version"], errors);
        string[] messages = errors.Count == 0 ? ["Static Demo Sample validation passed; runtime and redistribution rights remain unverified."] :
            errors.Select(error => "ERROR: " + error).ToArray();
        foreach (string message in messages) { Console.WriteLine(message); log?.WriteLine(message); }
        return errors.Count == 0 ? 0 : 1;
    }

    private static void Validate(string root, string corePath, string samplePath, string version, List<string> errors)
    {
        var config = Parse(File.ReadAllBytes(Path.Combine(root, "Packaging/packages.json")))!.AsObject();
        if (config["demoSample"] is not JsonObject sample) { errors.Add("demo-sample: configuration is missing"); return; }
        if (!File.Exists(corePath) || !File.Exists(samplePath)) { errors.Add("demo-sample: Core or Demo Sample archive is missing"); return; }
        Dictionary<string, byte[]> core, files;
        string coreHash;
        try
        {
            using var coreStream = File.OpenRead(corePath);
            using var sampleStream = File.OpenRead(samplePath);
            if (sampleStream.Length > config["limits"]!["tgzMaxBytes"]!.GetValue<long>()) errors.Add("demo-sample: archive exceeds the UPM size limit");
            coreHash = Convert.ToHexStringLower(SHA256.HashData(coreStream));
            coreStream.Position = 0;
            core = ReadArchive(coreStream, "core", errors);
            files = ReadArchive(sampleStream, "demo-sample", errors);
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        { errors.Add("demo-sample: archive unreadable: " + error.Message); return; }
        if (files.Keys.Any(path => !path.StartsWith(Prefix, StringComparison.Ordinal))) errors.Add("demo-sample: entry outside package/");
        if (CheckFiles(core, config, "core", errors).Overlaps(CheckFiles(files, config, "demo-sample", errors)))
            errors.Add("demo-sample: GUID shared with Core");
        foreach (string path in files.Keys.Where(path => path.StartsWith(Prefix + "Samples~/", StringComparison.Ordinal)))
            if (!path.EndsWith(".meta", StringComparison.Ordinal) && !files.ContainsKey(path + ".meta"))
                errors.Add("demo-sample: imported asset missing .meta: " + path);
        CheckAssemblies(files, "demo-sample", errors, CheckAssemblies(core, "core", errors));
        CheckMenus(files, "demo-sample", errors);

        JsonNode? package, identity, corePackage;
        try
        {
            package = Parse(files[Prefix + "package.json"]);
            identity = Parse(files[Prefix + "core-identity.json"]);
            corePackage = Parse(core[Prefix + "package.json"]);
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException)
        { errors.Add("demo-sample: package identity invalid: " + error.Message); return; }
        if (package is not JsonObject || corePackage is not JsonObject) { errors.Add("demo-sample: package manifests must be objects"); return; }
        string coreName = Text(config["core"]?["name"]) ?? throw new InvalidDataException("Core package name is missing");
        if (Text(corePackage["name"]) != coreName || Text(corePackage["version"]) != version) errors.Add("demo-sample: Core package name or version differs");
        if (Text(package["name"]) != Text(sample["name"]) || Text(package["version"]) != version || Text(package["license"]) != Text(sample["license"]))
            errors.Add("demo-sample: name, version or license differs from configuration");
        Match minimum = Regex.Match(Text(config["minimumUnity"]) ?? "", @"\A(\d+\.\d+)\.(\d+[a-z]\d+)\z");
        if (!minimum.Success) throw new InvalidDataException("Missing or invalid minimumUnity in packages.json");
        if (Text(package["unity"]) != minimum.Groups[1].Value || Text(package["unityRelease"]) != minimum.Groups[2].Value)
            errors.Add("demo-sample: minimum Unity version differs");
        var versions = Parse(File.ReadAllBytes(Path.Combine(root, "Packages/manifest.json")))?["dependencies"] as JsonObject;
        var dependencies = package["dependencies"] as JsonObject;
        if (Text(dependencies?[coreName]) != version) errors.Add("demo-sample: Core dependency version differs");
        foreach (string name in Strings(sample["dependencies"]))
            if (versions?.ContainsKey(name) != true || !JsonNode.DeepEquals(dependencies?[name], versions[name]))
                errors.Add("demo-sample: dependency version differs or is unavailable: " + name);
        if (!JsonNode.DeepEquals(identity, new JsonObject { ["name"] = coreName, ["version"] = version, ["sha256"] = coreHash }))
            errors.Add("demo-sample: Core identity or SHA-256 differs");
        if (package["samples"] is not JsonArray { Count: 1 } entries || entries[0] is not JsonObject entry || Text(entry["path"]) != "Samples~/Demo" ||
            !files.Keys.Any(path => path.StartsWith(Prefix + "Samples~/Demo/", StringComparison.Ordinal) && !path.EndsWith(".meta", StringComparison.Ordinal)))
            errors.Add("demo-sample: importable sample path is missing or ambiguous");
        var notices = new Dictionary<string, string?> { ["LICENSE.md"] = Text(sample["licenseFile"]) };
        if (sample["noticeFiles"] is JsonObject sources)
            foreach (var (name, path) in sources) notices[name] = Text(path);
        foreach (var (name, path) in notices)
        {
            try
            {
                byte[]? expected = path == null ? null : File.ReadAllBytes(Path.Combine(root, path));
                if (expected == null || !files.TryGetValue(Prefix + name, out var actual)) errors.Add("demo-sample: license or notice missing: " + name);
                else if (IsLfs(expected) || !actual.AsSpan().SequenceEqual(expected)) errors.Add("demo-sample: license or notice differs from its source: " + name);
            }
            catch (IOException) { errors.Add("demo-sample: license or notice missing: " + name); }
        }
    }
}
