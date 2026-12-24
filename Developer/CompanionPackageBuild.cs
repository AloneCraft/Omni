using System.Buffers.Binary;
using System.Formats.Tar;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using static Omni.Developer.PackageArchiveChecks;

namespace Omni.Developer;

internal static partial class CompanionPackageBuild
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    private sealed record Asset(string Source, string Target, string? Meta, bool Folder);

    internal static int Run(string repo, string[] args, TextWriter? log)
    {
        if (args.Length == 0 || args[0] is not ("all" or "core" or "timeline" or "samples" or "experimental" or "demo" or "demo-unitypackage" or "demo-samples"))
            throw new ArgumentException("release build <all|core|timeline|samples|experimental|demo|demo-unitypackage|demo-samples>");
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        bool readConfiguration = false;
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i] == "--config-stdin")
            {
                readConfiguration = true;
                continue;
            }
            string[] option = args[i].Split('=', 2);
            if (option[0] is not ("--root" or "--out" or "--version" or "--tag" or "--epoch" or "--core-tgz" or "--experimental-tgz" or "--core-sha256" or "--moon-packs"))
                throw new ArgumentException("Unknown option: " + option[0]);
            string value = option.Length == 2 ? option[1] : ++i < args.Length ? args[i] : "";
            if (value.Length == 0 || value.StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException("Missing value for " + option[0]);
            options[option[0]] = value;
        }
        string root = Path.GetFullPath(options.GetValueOrDefault("--root", repo));
        string output = Path.GetFullPath(options.GetValueOrDefault("--out", "dist"));
        string? tag = options.TryGetValue("--version", out string? version) ? "v" + version : options.GetValueOrDefault("--tag") ?? ReleaseCheck.GetEnvironmentTag();
        version = ReleaseCheck.ParseTag(tag);
        if (!uint.TryParse(options.GetValueOrDefault("--epoch") ?? Environment.GetEnvironmentVariable("SOURCE_DATE_EPOCH") ?? "0",
            NumberStyles.None, CultureInfo.InvariantCulture, out uint epoch)) throw new ArgumentException("Invalid archive epoch");
        var config = readConfiguration ? JsonNode.Parse(Console.In.ReadToEnd())!.AsObject() : Read(root, "Packaging/packages.json");
        if (options.ContainsKey("--moon-packs") && args[0] is not ("demo" or "all"))
            throw new ArgumentException("--moon-packs applies to release build demo and release build all.");
        string[] moonPacks = args[0] is "demo" or "all"
            ? DemoMoonPacks(root, options.GetValueOrDefault("--moon-packs"))
            : [];
        if (args[0] == "all") return BuildAll(root, output, version, epoch, config, moonPacks, log);
        string path = args[0] switch
        {
            "demo" => BuildDemoZip(root, output, version, config, options.GetValueOrDefault("--core-tgz"), options.GetValueOrDefault("--experimental-tgz"), moonPacks),
            "demo-unitypackage" => BuildDemoUnityPackage(root, output, version, epoch, config),
            "demo-samples" => BuildDemoSamples(root, output, version, epoch, config, options.GetValueOrDefault("--core-tgz"), options.GetValueOrDefault("--core-sha256")),
            _ => Build(root, args[0], output, version, epoch, config)
        };
        Console.WriteLine(path);
        log?.WriteLine(path);
        return 0;
    }

    private static int BuildAll(string root, string output, string version, uint epoch, JsonObject config,
        string[] moonPacks, TextWriter? log)
    {
        string core = Build(root, "core", output, version, epoch, config);
        string timeline = Build(root, "timeline", output, version, epoch, config);
        string experimental = Build(root, "experimental", output, version, epoch, config);
        string samples = Build(root, "samples", output, version, epoch, config);
        string demo = BuildDemoZip(root, output, version, config, core, experimental, moonPacks);
        string importableDemo = BuildDemoUnityPackage(root, output, version, epoch, config);
        return ReleaseManifest.Run(root, ["--version", version, "--out", output, "--archive", core, "--archive", timeline,
            "--archive", experimental, "--archive", samples, "--archive", demo, "--archive", importableDemo], log);
    }

    private static string Build(string root, string kind, string output, string version, uint epoch, JsonObject config)
    {
        var package = config[kind]?.AsObject() ?? throw new InvalidDataException($"Missing package settings: {kind}");
        string name = Required(package, "name"), coreName = Required(config["core"]!.AsObject(), "name");
        string displayName = Required(package, "displayName");
        var minimum = Regex.Match(Required(config, "minimumUnity"), @"\A([0-9]+\.[0-9]+)\.([0-9]+[a-z][0-9]+)\z");
        if (!minimum.Success) throw new InvalidDataException("Invalid minimumUnity in packages.json");
        bool samples = kind == "samples";
        bool experimental = kind == "experimental";
        bool core = kind == "core";
        var entries = new List<Asset>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var sampleDescriptors = new JsonArray();
        var dependencies = new JsonObject();
        var rewrites = new List<(string Source, string Target)>();
        var urp = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (core)
        {
            string source = Required(package, "sourceRoot");
            string profiles = Path.GetFullPath(source + "/VersionedUrp~", root);
            if (Directory.Exists(profiles))
            {
                RequireOwnedFile(root, profiles);
                foreach (string file in OrderedFiles(profiles))
                {
                    RequireOwnedFile(root, file);
                    urp.Add(Path.GetRelativePath(profiles, file).Replace('\\', '/'), ReadContent(file));
                }
                UrpLayers.ValidateCanonical(urp);
            }

            foreach (string relative in Strings(package["roots"]))
            {
                for (int split = relative.IndexOf('/'); split >= 0; split = relative.IndexOf('/', split + 1))
                {
                    string parent = relative[..split];
                    AddAsset(root, Path.GetFullPath(source + "/" + parent, root), CoreTarget(parent), true, entries, seen);
                }
                Collect(root, source + "/" + relative, CoreTarget(relative), entries, seen,
                    path => CoreTarget(relative + "/" + path));
            }
            foreach (string file in Strings(package["files"]))
                AddAsset(root, Path.GetFullPath(source + "/" + file, root), CoreTarget(file), false, entries, seen);

            string timeline = Path.GetFullPath(Required(config["timeline"]!.AsObject(), "source"), root);
            entries.RemoveAll(entry => RecordingValidation.PathComparer.Equals(entry.Source, timeline) ||
                RecordingValidation.IsStrictChild(timeline, entry.Source));
            var quickStart = config["samples"]!["items"]![0]!.AsObject();
            string samplePath = "Samples~/" + Required(quickStart, "folder");
            Collect(root, Required(quickStart, "source"), samplePath, entries, seen);
            AddSample(quickStart, samplePath);
            sampleDescriptors.Add(new JsonObject { ["displayName"] = "Cinemachine Observer",
                ["description"] = "Observer rig for Unity Cinemachine.", ["path"] = "Samples~/CinemachineObserver" });

            foreach (var (asset, standIn) in package["standIns"]!.AsObject())
            {
                string original = Path.GetFullPath(asset, root);
                string replacement = Path.GetFullPath(Text(standIn)!, root);
                int index = entries.FindIndex(entry => RecordingValidation.PathComparer.Equals(entry.Source, original));
                if (index < 0 || !File.Exists(replacement))
                    throw new InvalidDataException($"Stand-in scene is missing: {standIn} (run build-package-sample-scenes in Unity)");
                RequireOwnedFile(root, replacement);
                entries[index] = entries[index] with { Source = replacement };
            }
            var targets = entries.Where(entry => !entry.Folder).Select(entry => entry.Target).ToHashSet(StringComparer.Ordinal);
            foreach (string required in Strings(package["requiredFiles"]))
            {
                const string UrpFolder = "VersionedUrp~/";
                if (required.StartsWith(UrpFolder, StringComparison.Ordinal) && urp.ContainsKey(required[UrpFolder.Length..])) continue;
                if (!targets.Contains(required)) throw new InvalidDataException("Required file is missing from the package: " + required);
            }
            if (!Strings(package["roots"]).Contains("Runtime")) urp.Clear();
        }
        if (experimental)
        {
            string source = Required(package, "sourceRoot");
            rewrites.Add(("Assets/Omni/Experimental/Core", "Packages/" + name));
            foreach (string relative in Strings(package["roots"]))
                Collect(root, source + "/" + relative, relative, entries, seen);
            foreach (JsonObject sample in package["samples"]!.AsArray().OfType<JsonObject>())
            {
                string target = "Samples~/" + Required(sample, "folder");
                string importedRoot = $"Assets/Samples/{displayName}/{version}/{Required(sample, "displayName")}";
                foreach (JsonObject part in sample["sources"]!.AsArray().OfType<JsonObject>())
                {
                    string origin = Required(part, "source");
                    const string DemoSource = "Assets/Omni/Experimental/Demos";
                    if (!origin.StartsWith(DemoSource + "/", StringComparison.Ordinal))
                        throw new InvalidDataException($"experimental: a sample source must be under {DemoSource}: {origin}");
                    string folder = Required(part, "folder");
                    Collect(root, origin, target + "/" + folder, entries, seen);
                    rewrites.Add((origin, importedRoot + "/" + folder));
                }
                AddSample(sample, target);
            }
            var targets = entries.Where(entry => !entry.Folder).Select(entry => entry.Target).ToArray();
            foreach (string required in Strings(package["requiredFiles"]))
                if (!targets.Contains(required, StringComparer.Ordinal))
                    throw new InvalidDataException("Required file is missing from the experimental package: " + required);
            if (targets.Distinct(StringComparer.Ordinal).Count() != targets.Length)
                throw new InvalidDataException("experimental: asset paths collide.");
        }
        if (samples)
        {
            foreach (JsonObject item in package["items"]!.AsArray().OfType<JsonObject>())
            {
                string target = "Samples~/" + Required(item, "folder");
                Collect(root, Required(item, "source"), target, entries, seen);
                AddSample(item, target);
            }
        }
        if (core || samples || experimental)
        {
            var populated = new HashSet<string>(StringComparer.Ordinal);
            foreach (Asset entry in entries.Where(entry => !entry.Folder))
                for (int split = entry.Target.IndexOf('/'); split >= 0; split = entry.Target.IndexOf('/', split + 1))
                    populated.Add(entry.Target[..split]);
            entries.RemoveAll(entry => entry.Folder && !populated.Contains(entry.Target));
        }
        if (!samples)
        {
            if (!experimental && !core) Collect(root, Required(package, "source"), "Runtime", entries, seen);
            var versions = Read(root, "Packages/manifest.json")["dependencies"]!.AsObject();
            string lockFile = "Packages/packages-lock.json";
            var indirect = experimental && File.Exists(Path.Combine(root, lockFile))
                ? Read(root, lockFile)["dependencies"] as JsonObject : null;
            foreach (string dependency in Strings(package["dependencies"]))
            {
                string? resolved = Text((indirect?[dependency] as JsonObject)?["version"]);
                dependencies[dependency] = versions[dependency]?.DeepClone() ??
                    (resolved != null && Regex.IsMatch(resolved, @"\A[0-9]+\.[0-9]+\.[0-9]+.*\z") ? JsonValue.Create(resolved) :
                        throw new InvalidDataException($"Dependency {dependency} is not in Packages/manifest.json."));
            }
        }
        if (!core) dependencies[coreName] = version;
        if (experimental)
            dependencies = new JsonObject(dependencies.OrderBy(item => item.Key, StringComparer.Ordinal)
                .Select(item => KeyValuePair.Create(item.Key, item.Value?.DeepClone())));
        var manifest = new JsonObject
        {
            ["name"] = name, ["displayName"] = displayName, ["version"] = version, ["unity"] = minimum.Groups[1].Value,
            ["unityRelease"] = minimum.Groups[2].Value, ["description"] = Required(package, "description"),
            ["keywords"] = package["keywords"]?.DeepClone(), ["dependencies"] = dependencies
        };
        manifest["author"] = new JsonObject { ["name"] = Required(config, "publisherName") };
        if (Text(config["license"]) is { Length: > 0 } license) manifest["license"] = license;
        string repository = Text(config["repository"]) ?? "";
        if (repository.Length > 0)
        {
            manifest["repository"] = new JsonObject { ["type"] = "git", ["url"] = $"https://github.com/{repository}.git" };
            manifest["changelogUrl"] = $"https://github.com/{repository}/blob/v{version}/CHANGELOG.md";
        }
        if (sampleDescriptors.Count > 0) manifest["samples"] = sampleDescriptors;

        Directory.CreateDirectory(output);
        string label = core ? "Omni" : experimental ? "Omni.Experimental" : samples ? "Omni.Samples" : "Omni.Timeline";
        string path = Path.Combine(output, $"{label}-{version}.tgz");
        string pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using (var gzip = new GZipStream(stream, CompressionLevel.SmallestSize, leaveOpen: true))
                using (var archive = new TarWriter(gzip, TarEntryFormat.Ustar))
                {
                    string demoRoot = core || samples || experimental ? $"Assets/Samples/Omni/{version}/Demos" : "";
                    foreach (Asset entry in entries.OrderBy(entry => entry.Target, StringComparer.Ordinal))
                    {
                        if (!entry.Folder) Add(archive, entry.Target, AssetContent(entry, config, demoRoot, samples || experimental ? coreName : name, experimental, rewrites), epoch);
                        if (entry.Meta != null) Add(archive, entry.Target + ".meta", ReadContent(entry.Meta), epoch);
                    }
                    foreach (var (relative, payload) in urp)
                        Add(archive, "VersionedUrp~/" + relative, payload, epoch);
                    AddGenerated(archive, name, "package.json", Utf8.GetBytes(manifest.ToJsonString(Json) + "\n"), epoch);
                    if (samples)
                        AddGenerated(archive, name, "README.md", Utf8.GetBytes($"# {displayName}\n\nSamples for [Omni](https://github.com/{repository}). " +
                            $"Install the Omni package (`{coreName}` {version}) first, then import the samples from the Samples tab of this package in the Package Manager.\n"), epoch);
                    if (experimental)
                        AddGenerated(archive, name, "README.md", Utf8.GetBytes($"# {displayName}\n\nExperimental and **unsupported**: building blocks and demos that show the logarithmic rendering of " +
                            $"[Omni](https://github.com/{repository}). APIs and behavior may change, and a part may move into Omni later.\n\n" +
                            $"Install the Omni package (`{coreName}` {version}) first, then this package. The demos are in the Samples tab of this package. " +
                            "The Void Debris and DOTS Radial demos need Entities (and Unity Physics, Entities Graphics); without them they are not compiled.\n"), epoch);
                    foreach (string legal in new[] { "CHANGELOG.md", "LICENSE.md", "LICENSE", "LICENSE.txt" })
                        if (File.Exists(Path.Combine(root, legal))) AddGenerated(archive, name, legal, ReadContent(Path.Combine(root, legal)), epoch);
                }
                Span<byte> value = stackalloc byte[4];
                BinaryPrimitives.WriteUInt32LittleEndian(value, epoch);
                stream.Position = 4;
                stream.Write(value);
            }
            File.Move(pending, path, overwrite: true);
        }
        finally { File.Delete(pending); }
        return path;

        void AddSample(JsonObject sample, string target)
        {
            sampleDescriptors.Add(new JsonObject { ["displayName"] = Required(sample, "displayName"),
                ["description"] = Required(sample, "description"), ["path"] = target });
        }
    }

    private static string CoreTarget(string path)
    {
        const string Observers = "Runtime/Observer/Prefabs";
        return path == Observers || path.StartsWith(Observers + "/", StringComparison.Ordinal)
            ? "Samples~/CinemachineObserver" + path[Observers.Length..] : path;
    }

    private static IEnumerable<string> OrderedFiles(string folder)
    {
        if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Package source contains a link: " + folder);
        foreach (string file in Directory.EnumerateFiles(folder).Order(StringComparer.Ordinal)) yield return file;
        foreach (string child in Directory.EnumerateDirectories(folder).Order(StringComparer.Ordinal))
            foreach (string file in OrderedFiles(child)) yield return file;
    }

    private static void Collect(string root, string source, string target, List<Asset> entries, HashSet<string> seen,
        Func<string, string>? relativeTarget = null)
    {
        string absolute = Path.GetFullPath(source, root);
        if (!RecordingValidation.IsStrictChild(root, absolute) || !Directory.Exists(absolute))
            throw new InvalidDataException("Required folder is missing: " + source);
        var pending = new Stack<string>();
        pending.Push(absolute);
        while (pending.TryPop(out string? folder))
        {
            Append(folder, isFolder: true);
            foreach (string child in Directory.EnumerateDirectories(folder)) pending.Push(child);
            foreach (string file in Directory.EnumerateFiles(folder))
                if (!file.EndsWith(".meta", StringComparison.Ordinal) && !(file.Contains("~RF", StringComparison.Ordinal) && file.EndsWith(".TMP", StringComparison.OrdinalIgnoreCase)))
                    Append(file, isFolder: false);
        }

        void Append(string file, bool isFolder)
        {
            string relative = Path.GetRelativePath(absolute, file).Replace('\\', '/');
            string destination = relative == "." ? target : relativeTarget?.Invoke(relative) ?? target + '/' + relative;
            AddAsset(root, file, destination, isFolder, entries, seen);
        }
    }

    private static void AddAsset(string root, string file, string target, bool folder,
        List<Asset> entries, HashSet<string> seen)
    {
        if (!seen.Add(file)) return;
        RequireOwnedFile(root, file);
        string? meta = Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar)
            .Any(part => part.EndsWith('~')) ? null : file + ".meta";
        if (meta != null && !File.Exists(meta)) throw new InvalidDataException("Missing .meta (open the project in Unity once): " + file);
        if (meta != null) RequireOwnedFile(root, meta);
        entries.Add(new Asset(file, target, meta, folder));
    }

    private static void RequireOwnedFile(string root, string file)
    {
        if (!RecordingValidation.IsStrictChild(root, file) ||
            (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0 ||
            !RecordingValidation.PathComparer.Equals(file, RecordingValidation.ResolvePath(file)))
            throw new InvalidDataException("Package source is outside the project or contains a link: " + file);
    }

    private static byte[] AssetContent(Asset entry, JsonObject config, string demoRoot, string package,
        bool rewriteCode, IReadOnlyList<(string Source, string Target)> rewrites, (string Old, string New)? documentRewrite = null)
    {
        byte[] data = ReadContent(entry.Source);
        string extension = Path.GetExtension(entry.Target).ToLowerInvariant();
        if (data.Length == 0 || data.Length > 64 * 1024 * 1024 || data.Contains((byte)0) || !Strings(config["textExtensions"]).Contains(extension)) return data;
        bool bom = data.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF });
        string original = Utf8.GetString(data, bom ? 3 : 0, data.Length - (bom ? 3 : 0));
        string text = original;
        if (rewriteCode || !Strings(config["codeExtensions"]).Contains(extension))
        {
            text = text.Replace("Assets/Omni/Demos", demoRoot, StringComparison.Ordinal)
                .Replace("Assets/Omni/Core", "Packages/" + package, StringComparison.Ordinal);
            foreach (var (source, target) in rewrites) text = text.Replace(source, target, StringComparison.Ordinal);
            if (documentRewrite is { } change)
            {
                int start = text.IndexOf(change.Old, StringComparison.Ordinal);
                if (start < 0 || text.IndexOf(change.Old, start + change.Old.Length, StringComparison.Ordinal) >= 0)
                    throw new InvalidDataException("demoSample document rewrite source is missing or ambiguous: " + entry.Source);
                text = text[..start] + change.New + text[(start + change.Old.Length)..];
            }
        }
        foreach (string marker in Strings(config["personalMarkers"]))
            if (text.Contains(marker, StringComparison.Ordinal)) throw new InvalidDataException($"Personal name or user folder (\"{marker}\") in shipped text: {entry.Source}");
        return text == original ? data : Utf8.GetBytes(bom ? "\uFEFF" + text : text);
    }

    private static void AddGenerated(TarWriter tar, string package, string path, byte[] data, uint epoch)
    {
        Add(tar, path, data, epoch);
        Add(tar, path + ".meta", GeneratedMeta(package, path), epoch);
    }

    private static byte[] GeneratedMeta(string package, string path)
    {
        string guid = Convert.ToHexStringLower(MD5.HashData(Utf8.GetBytes(package + '/' + path)));
        return Utf8.GetBytes($"fileFormatVersion: 2\nguid: {guid}\nTextScriptImporter:\n  externalObjects: {{}}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n");
    }

    private static void Add(TarWriter tar, string path, byte[] bytes, uint epoch)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        WriteTarFile(tar, Prefix + path, stream, epoch);
    }

    private static void WriteTarFile(TarWriter tar, string path, Stream stream, uint epoch)
    {
        tar.WriteEntry(new UstarTarEntry(TarEntryType.RegularFile, path)
        {
            DataStream = stream, ModificationTime = DateTimeOffset.FromUnixTimeSeconds(epoch),
            Mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead,
            Uid = 0, Gid = 0, UserName = "", GroupName = ""
        });
    }

    private static byte[] ReadContent(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        if (IsLfs(data)) throw new InvalidDataException("Git LFS pointer found instead of the file content: " + path);
        return data;
    }
    private static JsonObject Read(string root, string path) => Parse(File.ReadAllBytes(Path.Combine(root, path)))!.AsObject();
    private static string Required(JsonObject value, string key) => Text(value[key]) ?? throw new InvalidDataException("Missing package setting: " + key);
}
