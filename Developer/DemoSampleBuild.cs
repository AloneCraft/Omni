using System.Buffers.Binary;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using static Omni.Developer.PackageArchiveChecks;

namespace Omni.Developer;

internal static partial class CompanionPackageBuild
{
    private static string BuildDemoSamples(string root, string output, string version, uint epoch, JsonObject config,
        string? coreArchive, string? sha256)
    {
        if (config["demoSample"] is not JsonObject sample) throw new InvalidDataException("demoSample configuration is required.");
        string package = Text(sample["name"]) ?? "";
        if (!Regex.IsMatch(package, @"\A[a-z0-9][a-z0-9-]*(\.[a-z0-9][a-z0-9-]*)+\z"))
            throw new InvalidDataException("demoSample package name is invalid.");
        const string License = "LicenseRef-Omni-Demo-NonCommercial";
        if (Text(sample["license"]) != License) throw new InvalidDataException("demoSample requires its separate non-commercial license.");
        string displayName = DemoSampleName(sample, "displayName"), sampleName = DemoSampleName(sample, "sampleName");
        var legal = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        AddLegal("LICENSE.md", sample["licenseFile"]);
        if (sample["noticeFiles"] is not JsonObject notices || notices.Count == 0)
            throw new InvalidDataException("demoSample third-party notices are required.");
        foreach (var (name, source) in notices)
        {
            if (name.Length == 0 || name.IndexOfAny(['/', '\\']) >= 0 || name is "." or ".." or "LICENSE.md" or "README.md" or "package.json" or "core-identity.json" ||
                name.EndsWith(".meta", StringComparison.Ordinal))
                throw new InvalidDataException("demoSample notice name is invalid or duplicated.");
            AddLegal(name, source);
        }

        string core = Required(config["core"]!.AsObject(), "name");
        if (coreArchive == null || sha256 == null || !Regex.IsMatch(sha256, @"\A[0-9a-f]{64}\z") ||
            !File.Exists(coreArchive) || RecordingValidation.FileSha(coreArchive) != sha256)
            throw new InvalidDataException("demoSample Core archive or SHA-256 is invalid.");
        var coreManifest = ReadDemoCoreManifest(coreArchive);
        if (Text(coreManifest["name"]) != core || Text(coreManifest["version"]) != version)
            throw new InvalidDataException("demoSample Core package identity does not match the sample.");

        string unity = Required(config, "minimumUnity");
        var minimum = ReleaseCheck.UnityVersion().Match(unity);
        if (!minimum.Success) throw new InvalidDataException("Invalid minimumUnity in packages.json");
        var resolved = Read(root, "Packages/manifest.json")["dependencies"]!.AsObject();
        var dependencies = new JsonObject();
        foreach (string dependency in Strings(sample["dependencies"]))
            dependencies[dependency] = resolved[dependency]?.DeepClone() ??
                throw new InvalidDataException($"Dependency {dependency} is not in Packages/manifest.json.");
        dependencies[core] = version;
        dependencies[Required(config["experimental"]!.AsObject(), "name")] = version;
        dependencies[Required(config["timeline"]!.AsObject(), "name")] = version;

        const string SourceRoot = "Assets/Omni/Demos";
        string? sourceRoot = Text(sample["source"]);
        _ = DemoSampleSource(root, sourceRoot);
        if (sourceRoot != SourceRoot) throw new InvalidDataException("demoSample source must be the configured demo root.");
        var assets = DemoAssets(root, sample, "Samples~/Demo/Demos");
        var available = assets.Where(asset => !asset.Folder).ToDictionary(asset => asset.Source, StringComparer.Ordinal);
        var excluded = new HashSet<string>(StringComparer.Ordinal);
        if (sample.ContainsKey("excludeAssets") && sample["excludeAssets"] is not JsonArray)
            throw new InvalidDataException("demoSample excludeAssets must be a list.");
        foreach (var item in sample["excludeAssets"]?.AsArray() ?? [])
        {
            string? relative = Text(item);
            string absolute = DemoSampleSource(root, relative);
            if (!relative!.StartsWith(SourceRoot + "/", StringComparison.Ordinal) || !relative.EndsWith(".cs", StringComparison.Ordinal) ||
                !available.Remove(absolute) || !excluded.Add(absolute))
                throw new InvalidDataException("demoSample exclusion is invalid, duplicated or missing: " + relative);
        }
        assets.RemoveAll(asset => excluded.Contains(asset.Source));
        var documentRewrites = new Dictionary<string, (string Old, string New)>(StringComparer.Ordinal);
        if (sample.ContainsKey("documentRewrites") && sample["documentRewrites"] is not JsonArray)
            throw new InvalidDataException("demoSample documentRewrites must be a list.");
        foreach (var node in sample["documentRewrites"]?.AsArray() ?? [])
        {
            if (node is not JsonObject document) throw new InvalidDataException("demoSample document rewrite is invalid.");
            string? relative = Text(document["asset"]);
            string absolute = DemoSampleSource(root, relative);
            string? old = Text(document["old"]), replacement = Text(document["new"]);
            if (!relative!.StartsWith(SourceRoot + "/", StringComparison.Ordinal) || Path.GetFileName(relative) != "README.md" ||
                !available.ContainsKey(absolute) || !ValidRewrite(old) || !ValidRewrite(replacement) || old == replacement ||
                !documentRewrites.TryAdd(absolute, (old!, replacement!)))
                throw new InvalidDataException("demoSample document rewrite is invalid: " + relative);
        }
        var populated = new HashSet<string>(StringComparer.Ordinal);
        foreach (Asset entry in assets.Where(asset => !asset.Folder))
            for (int split = entry.Target.IndexOf('/'); split >= 0; split = entry.Target.IndexOf('/', split + 1))
                populated.Add(entry.Target[..split]);
        assets.RemoveAll(asset => asset.Folder && !populated.Contains(asset.Target));
        if (assets.Select(asset => asset.Target).Distinct(StringComparer.Ordinal).Count() != assets.Count)
            throw new InvalidDataException("demoSample asset paths collide.");

        string description = Required(sample, "description");
        var manifest = new JsonObject
        {
            ["name"] = package, ["displayName"] = displayName, ["version"] = version,
            ["unity"] = minimum.Groups[1].Value + "." + minimum.Groups[2].Value,
            ["unityRelease"] = string.Concat(minimum.Groups[3].Value, minimum.Groups[4].Value, minimum.Groups[5].Value),
            ["description"] = description, ["keywords"] = sample["keywords"]?.DeepClone(),
            ["dependencies"] = dependencies, ["license"] = License
        };
        if (Text(config["repository"]) is { Length: > 0 } repository)
        {
            manifest["repository"] = new JsonObject { ["type"] = "git", ["url"] = $"https://github.com/{repository}.git" };
            manifest["changelogUrl"] = $"https://github.com/{repository}/blob/v{version}/CHANGELOG.md";
        }
        manifest["samples"] = new JsonArray(new JsonObject { ["displayName"] = sampleName, ["description"] = description, ["path"] = "Samples~/Demo" });
        string target = $"Assets/Samples/{displayName}/{version}/{sampleName}/Demos";
        string filename = $"Omni.DemoSamples-{version}.tgz";
        if (Path.Exists(Path.Combine(output, filename)) || Path.Exists(Path.Combine(output, filename + ".tmp")))
            throw new IOException("demoSample output already exists.");
        var rewrites = DemoRewrites(config);
        return PublishArchive(output, filename, stream =>
        {
            using (var gzip = new GZipStream(stream, CompressionLevel.SmallestSize, leaveOpen: true))
            using (var archive = new TarWriter(gzip, TarEntryFormat.Ustar))
            {
                foreach (Asset asset in assets)
                {
                    if (!asset.Folder)
                    {
                        using Stream data = OpenDemoAsset(asset, config, target, core, rewrites,
                            documentRewrites.TryGetValue(asset.Source, out var rewrite) ? rewrite : null);
                        WriteTarFile(archive, Prefix + asset.Target, data, epoch);
                    }
                    if (asset.Meta != null) Add(archive, asset.Target + ".meta", ReadContent(asset.Meta), epoch);
                }
                AddGenerated(archive, package, "package.json", Utf8.GetBytes(manifest.ToJsonString(Json) + "\n"), epoch);
                var identity = new JsonObject { ["name"] = core, ["version"] = version, ["sha256"] = sha256 };
                AddGenerated(archive, package, "core-identity.json", Utf8.GetBytes(identity.ToJsonString(Json) + "\n"), epoch);
                AddGenerated(archive, package, "README.md", Utf8.GetBytes($"# {displayName}\n\nInstall Omni Core {version} in the existing project, add this package, " +
                    "then import the sample from its Package Manager Samples tab. Check the Core archive SHA-256 in core-identity.json against the accepted release. " +
                    "The sample is non-commercial; see LICENSE.md and the third-party notices.\n"), epoch);
                foreach (var (name, contents) in legal) AddGenerated(archive, package, name, contents, epoch);
            }
            if (RecordingValidation.FileSha(coreArchive) != sha256)
                throw new InvalidDataException("demoSample Core archive changed during packaging.");
            Span<byte> timestamp = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(timestamp, epoch);
            stream.Position = 4;
            stream.Write(timestamp);
        }, overwrite: false);

        void AddLegal(string name, JsonNode? node)
        {
            string? relative = Text(node);
            string source = DemoSampleSource(root, relative);
            if (!File.Exists(source)) throw new InvalidDataException("demoSample license or notice is missing: " + relative);
            legal.Add(name, ReadContent(source));
        }
    }

    private static bool ValidRewrite(string? value) =>
        value is { Length: > 0 and <= 4096 } && value.IndexOfAny(['\0', '\r', '\n']) < 0;

    private static string DemoSampleName(JsonObject sample, string key)
    {
        string? value = Text(sample[key]);
        if (string.IsNullOrWhiteSpace(value) || value is "." or ".." || value.IndexOfAny("/\\<>:\"|?*\r\n".ToCharArray()) >= 0)
            throw new InvalidDataException($"demoSample {key} is invalid.");
        return value;
    }

    private static string DemoSampleSource(string root, string? relative)
    {
        if (string.IsNullOrEmpty(relative) || relative.IndexOfAny(['\\', ':']) >= 0 ||
            relative.Split('/').Any(part => part is "" or "." or ".."))
            throw new InvalidDataException("demoSample source path is invalid: " + relative);
        string path = Path.GetFullPath(relative, root);
        if (!RecordingValidation.IsStrictChild(root, RecordingValidation.ResolvePath(path)))
            throw new InvalidDataException("demoSample source escapes the project: " + relative);
        return path;
    }

    private static JsonObject ReadDemoCoreManifest(string path)
    {
        JsonObject? manifest = null;
        try
        {
            using var file = File.OpenRead(path);
            using var gzip = new GZipStream(file, CompressionMode.Decompress);
            using var tar = new TarReader(gzip);
            while (tar.GetNextEntry() is { } entry)
            {
                if (entry.Name != Prefix + "package.json" || entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile)) continue;
                if (manifest != null || entry.Length > 1024 * 1024)
                    throw new InvalidDataException("demoSample Core package manifest is missing or ambiguous.");
                using var data = new MemoryStream();
                entry.DataStream!.CopyTo(data);
                manifest = Parse(data.ToArray()) as JsonObject ??
                    throw new InvalidDataException("demoSample Core package identity does not match the sample.");
            }
        }
        catch (JsonException error) { throw new InvalidDataException("demoSample Core archive is invalid.", error); }
        return manifest ?? throw new InvalidDataException("demoSample Core package manifest is missing or ambiguous.");
    }
}
