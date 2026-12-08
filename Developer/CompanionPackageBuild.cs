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

internal static class CompanionPackageBuild
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    private sealed record Asset(string Source, string Target, string? Meta, bool Folder);

    internal static int Run(string repo, string[] args, TextWriter? log)
    {
        if (args.Length == 0 || args[0] is not ("timeline" or "samples")) throw new ArgumentException("release build <timeline|samples>");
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
            if (option[0] is not ("--root" or "--out" or "--version" or "--tag" or "--epoch")) throw new ArgumentException("Unknown option: " + option[0]);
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
        string path = Build(root, args[0], output, version, epoch, config);
        Console.WriteLine(path);
        log?.WriteLine(path);
        return 0;
    }

    private static string Build(string root, string kind, string output, string version, uint epoch, JsonObject config)
    {
        var package = config[kind]?.AsObject() ?? throw new InvalidDataException($"Missing package settings: {kind}");
        string name = Required(package, "name"), coreName = Required(config["core"]!.AsObject(), "name");
        string displayName = Required(package, "displayName");
        var minimum = Regex.Match(Required(config, "minimumUnity"), @"\A([0-9]+\.[0-9]+)\.([0-9]+[a-z][0-9]+)\z");
        if (!minimum.Success) throw new InvalidDataException("Invalid minimumUnity in packages.json");
        bool samples = kind == "samples";
        var entries = new List<Asset>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var sampleDescriptors = new JsonArray();
        var dependencies = new JsonObject();
        if (samples)
        {
            foreach (JsonObject item in package["items"]!.AsArray().OfType<JsonObject>())
            {
                string target = "Samples~/" + Required(item, "folder");
                Collect(root, Required(item, "source"), target, entries, seen);
                sampleDescriptors.Add(new JsonObject { ["displayName"] = Required(item, "displayName"),
                    ["description"] = Required(item, "description"), ["path"] = target });
            }
            var populated = new HashSet<string>(StringComparer.Ordinal);
            foreach (Asset entry in entries.Where(entry => !entry.Folder))
                for (int split = entry.Target.IndexOf('/'); split >= 0; split = entry.Target.IndexOf('/', split + 1))
                    populated.Add(entry.Target[..split]);
            entries.RemoveAll(entry => entry.Folder && !populated.Contains(entry.Target));
        }
        else
        {
            Collect(root, Required(package, "source"), "Runtime", entries, seen);
            var versions = Read(root, "Packages/manifest.json")["dependencies"]!.AsObject();
            foreach (string dependency in Strings(package["dependencies"]))
                dependencies[dependency] = versions[dependency]?.DeepClone() ?? throw new InvalidDataException($"Dependency {dependency} is not in Packages/manifest.json.");
        }
        dependencies[coreName] = version;
        var manifest = new JsonObject
        {
            ["name"] = name, ["displayName"] = displayName, ["version"] = version, ["unity"] = minimum.Groups[1].Value,
            ["unityRelease"] = minimum.Groups[2].Value, ["description"] = Required(package, "description"),
            ["keywords"] = package["keywords"]?.DeepClone(), ["dependencies"] = dependencies
        };
        if (Text(config["license"]) is { Length: > 0 } license) manifest["license"] = license;
        string repository = Text(config["repository"]) ?? "";
        if (repository.Length > 0)
        {
            manifest["repository"] = new JsonObject { ["type"] = "git", ["url"] = $"https://github.com/{repository}.git" };
            manifest["changelogUrl"] = $"https://github.com/{repository}/blob/v{version}/CHANGELOG.md";
        }
        if (sampleDescriptors.Count > 0) manifest["samples"] = sampleDescriptors;

        Directory.CreateDirectory(output);
        string path = Path.Combine(output, $"Omni.{(samples ? "Samples" : "Timeline")}-{version}.tgz");
        string pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using (var gzip = new GZipStream(stream, CompressionLevel.SmallestSize, leaveOpen: true))
                using (var archive = new TarWriter(gzip, TarEntryFormat.Ustar))
                {
                    string demoRoot = samples ? $"Assets/Samples/Omni/{version}/Demos" : "";
                    foreach (Asset entry in entries.OrderBy(entry => entry.Target, StringComparer.Ordinal))
                    {
                        if (!entry.Folder) Add(archive, entry.Target, AssetContent(entry, config, demoRoot, samples ? coreName : name), epoch);
                        if (entry.Meta != null) Add(archive, entry.Target + ".meta", ReadContent(entry.Meta), epoch);
                    }
                    AddGenerated(archive, name, "package.json", Utf8.GetBytes(manifest.ToJsonString(Json) + "\n"), epoch);
                    if (samples)
                        AddGenerated(archive, name, "README.md", Utf8.GetBytes($"# {displayName}\n\nSamples for [Omni](https://github.com/{repository}). " +
                            $"Install the Omni package (`{coreName}` {version}) first, then import the samples from the Samples tab of this package in the Package Manager.\n"), epoch);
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
    }

    private static void Collect(string root, string source, string target, List<Asset> entries, HashSet<string> seen)
    {
        string absolute = Path.GetFullPath(source, root);
        if (!RecordingValidation.IsStrictChild(root, absolute) || !Directory.Exists(absolute))
            throw new InvalidDataException("Required folder is missing: " + source);
        var pending = new Stack<string>();
        pending.Push(absolute);
        while (pending.TryPop(out string? folder))
        {
            AddAsset(folder, folder: true);
            foreach (string child in Directory.EnumerateDirectories(folder)) pending.Push(child);
            foreach (string file in Directory.EnumerateFiles(folder))
                if (!file.EndsWith(".meta", StringComparison.Ordinal) && !(file.Contains("~RF", StringComparison.Ordinal) && file.EndsWith(".TMP", StringComparison.OrdinalIgnoreCase)))
                    AddAsset(file, folder: false);
        }

        void AddAsset(string file, bool folder)
        {
            var attributes = File.GetAttributes(file);
            if ((attributes & FileAttributes.ReparsePoint) != 0 || !RecordingValidation.PathComparer.Equals(file, RecordingValidation.ResolvePath(file)))
                throw new InvalidDataException("Package source contains a link: " + file);
            if (!seen.Add(file)) return;
            string relative = Path.GetRelativePath(absolute, file).Replace('\\', '/');
            string? meta = Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar).Any(part => part.EndsWith('~')) ? null : file + ".meta";
            if (meta != null && !File.Exists(meta)) throw new InvalidDataException("Missing .meta (open the project in Unity once): " + file);
            entries.Add(new Asset(file, relative == "." ? target : target + '/' + relative, meta, folder));
        }
    }

    private static byte[] AssetContent(Asset entry, JsonObject config, string demoRoot, string package)
    {
        byte[] data = ReadContent(entry.Source);
        string extension = Path.GetExtension(entry.Target).ToLowerInvariant();
        if (data.Length == 0 || data.Length > 64 * 1024 * 1024 || data.Contains((byte)0) || !Strings(config["textExtensions"]).Contains(extension)) return data;
        bool bom = data.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF });
        string original = Utf8.GetString(data, bom ? 3 : 0, data.Length - (bom ? 3 : 0));
        string text = Strings(config["codeExtensions"]).Contains(extension) ? original : original
            .Replace("Assets/Omni/Demos", demoRoot, StringComparison.Ordinal)
            .Replace("Assets/Omni/Core", "Packages/" + package, StringComparison.Ordinal);
        foreach (string marker in Strings(config["personalMarkers"]))
            if (text.Contains(marker, StringComparison.Ordinal)) throw new InvalidDataException($"Personal name or user folder (\"{marker}\") in shipped text: {entry.Source}");
        return text == original ? data : Utf8.GetBytes(bom ? "\uFEFF" + text : text);
    }

    private static void AddGenerated(TarWriter tar, string package, string path, byte[] data, uint epoch)
    {
        Add(tar, path, data, epoch);
        string guid = Convert.ToHexStringLower(MD5.HashData(Utf8.GetBytes(package + '/' + path)));
        Add(tar, path + ".meta", Utf8.GetBytes($"fileFormatVersion: 2\nguid: {guid}\nTextScriptImporter:\n  externalObjects: {{}}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n"), epoch);
    }

    private static void Add(TarWriter tar, string path, byte[] bytes, uint epoch)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        tar.WriteEntry(new UstarTarEntry(TarEntryType.RegularFile, Prefix + path)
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
