using System.Buffers.Binary;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using static Omni.Developer.PackageArchiveChecks;

namespace Omni.Developer;

internal static partial class CompanionPackageBuild
{
    private static List<Asset> DemoAssets(string root, JsonObject demo, string target)
    {
        var assets = new List<Asset>();
        Collect(root, Required(demo, "source"), target, assets, new HashSet<string>(StringComparer.Ordinal));
        var exclusions = Strings(demo["excludeFolders"]).Select(excluded => (Name: excluded, Path: Path.GetFullPath(excluded, root))).ToArray();
        foreach (var (excluded, folder) in exclusions)
        {
            if (!assets.Any(asset => RecordingValidation.PathComparer.Equals(asset.Source, folder)))
                throw new InvalidDataException("excludeFolders entry is missing: " + excluded);
        }
        assets.RemoveAll(asset => exclusions.Any(folder => RecordingValidation.PathComparer.Equals(asset.Source, folder.Path) ||
            RecordingValidation.IsStrictChild(folder.Path, asset.Source)));
        return assets.OrderBy(asset => asset.Target, StringComparer.Ordinal).ToList();
    }

    private static string BuildDemoUnityPackage(string root, string output, string version, uint epoch, JsonObject config)
    {
        var demo = config["demo"]!.AsObject();
        string target = $"Assets/Samples/Omni/{version}/Demos";
        string coreName = Required(config["core"]!.AsObject(), "name");
        var rewrites = DemoRewrites(config);
        var assets = DemoAssets(root, demo, target);
        var notices = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in demo["noticeFiles"]!.AsObject()) notices.Add(name, Text(value)!);
        notices["LICENSE.md"] = Required(demo, "licenseFile");
        notices["CORE-LICENSE.md"] = "LICENSE.md";
        if (assets.Any(asset => notices.Keys.Any(name => asset.Target == target + "/" + name)))
            throw new InvalidDataException("Demo legal files collide with a demo asset");
        var guids = new HashSet<string>(StringComparer.Ordinal);
        return PublishArchive(output, $"Omni-Demos-{version}.unitypackage", stream =>
        {
            using (var gzip = new GZipStream(stream, CompressionLevel.SmallestSize, leaveOpen: true))
            using (var archive = new TarWriter(gzip, TarEntryFormat.Ustar))
            {
                foreach (Asset asset in assets)
                {
                    if (asset.Meta == null) throw new InvalidDataException("Demo asset has no importable metadata: " + asset.Target);
                    string member = Header(archive, asset.Target, ReadContent(asset.Meta));
                    if (!asset.Folder)
                    {
                        using Stream content = OpenDemoAsset(asset, config, target, coreName, rewrites);
                        WriteTarFile(archive, member, content, epoch);
                    }
                }
                foreach (var (name, source) in notices)
                {
                    string path = target + "/" + name;
                    string member = Header(archive, path, GeneratedMeta(coreName, path));
                    using var content = new MemoryStream(ReadContent(Path.Combine(root, source)), writable: false);
                    WriteTarFile(archive, member, content, epoch);
                }
            }
            Span<byte> timestamp = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(timestamp, epoch);
            stream.Position = 4;
            stream.Write(timestamp);
        });

        string Header(TarWriter archive, string path, byte[] meta)
        {
            Match match = Regex.Match(Encoding.ASCII.GetString(meta), @"^guid: ([0-9a-f]{32})", RegexOptions.Multiline);
            if (!match.Success || !guids.Add(match.Groups[1].Value))
                throw new InvalidDataException("Missing or duplicate Unity GUID: " + path);
            string folder = match.Groups[1].Value;
            using var pathname = new MemoryStream(Utf8.GetBytes(path), writable: false);
            using var metadata = new MemoryStream(meta, writable: false);
            WriteTarFile(archive, folder + "/pathname", pathname, epoch);
            WriteTarFile(archive, folder + "/asset.meta", metadata, epoch);
            return folder + "/asset";
        }
    }

    private static string BuildDemoZip(string root, string output, string version, JsonObject config,
        string? coreArchive, string? experimentalArchive, string[] moonPacks)
    {
        var demo = config["demo"]!.AsObject();
        var core = config["core"]!.AsObject();
        string coreName = Required(core, "name");
        string? license = Text(demo["licenseFile"]);
        if (Text(demo["license"]) != "LicenseRef-Omni-Demo-NonCommercial" || string.IsNullOrEmpty(license))
            throw new InvalidDataException("demo: a separate non-commercial license must be declared in packages.json.");
        if (demo["noticeFiles"] is not JsonObject notices || notices["Third-Party Notices.md"] == null || notices["Third-Party Notices.txt"] == null)
            throw new InvalidDataException("demo: both third-party notices must be declared in packages.json.");
        var legalSources = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["LICENSE.md"] = license, ["CORE-LICENSE.md"] = "LICENSE.md"
        };
        foreach (var (name, item) in notices) legalSources[name] = Text(item)!;
        var legal = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var (name, relative) in legalSources)
        {
            string source = Path.Combine(root, relative);
            if (!File.Exists(source)) throw new InvalidDataException("demo: required license or notice is missing: " + relative);
            legal.Add(name, ReadContent(source));
        }
        if (legal["LICENSE.md"].AsSpan().SequenceEqual(legal["CORE-LICENSE.md"]))
            throw new InvalidDataException("demo: the demo license must differ from the Core commercial license.");
        if (coreArchive == null || !File.Exists(coreArchive))
            throw new InvalidDataException("The demo project embeds the Core package. Build it first or pass --core-tgz.");
        if (experimentalArchive == null || !File.Exists(experimentalArchive))
            throw new InvalidDataException("The demo project embeds the Experimental package. Build it first or pass --experimental-tgz.");
        string timeline = Path.Combine(output, $"Omni.Timeline-{version}.tgz");
        if (!File.Exists(timeline))
            throw new InvalidDataException("Build the matching Timeline package in the output directory before the demo.");

        string editor = ReleaseCheck.ReadUnityVersion(root);
        Match editorVersion = ReleaseCheck.UnityVersion().Match(editor);
        if (!editorVersion.Success)
            throw new InvalidDataException($"Unexpected Unity version format in ProjectVersion.txt: '{editor}'");
        string minor = editorVersion.Groups[1].Value + "." + editorVersion.Groups[2].Value;
        var versions = Read(root, "Packages/manifest.json")["dependencies"]!.AsObject();
        var dependencies = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
        foreach (string dependency in Strings(demo["dependencies"]))
            dependencies[dependency] = versions[dependency]?.DeepClone() ??
                throw new InvalidDataException($"Dependency {dependency} is not in Packages/manifest.json.");
        dependencies[coreName] = JsonValue.Create("file:" + Path.GetFileName(coreArchive));
        dependencies[Required(config["experimental"]!.AsObject(), "name")] = JsonValue.Create("file:" + Path.GetFileName(experimentalArchive));
        dependencies[Required(config["timeline"]!.AsObject(), "name")] = JsonValue.Create("file:" + Path.GetFileName(timeline));
        var manifest = new JsonObject { ["dependencies"] = new JsonObject(dependencies) };
        string target = $"Assets/Samples/Omni/{version}/Demos";
        string folder = $"Omni.Demo-{version}";
        var assets = DemoAssets(root, demo, target);
        var rewrites = DemoRewrites(config);
        string template = Path.GetFullPath(Required(demo, "projectTemplate"), root);
        ValidateDemoTemplatePipeline(root, template);
        return PublishArchive(output, folder + ".zip", stream =>
        {
            using var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
            foreach (Asset asset in assets)
            {
                if (!asset.Folder)
                {
                    using var source = OpenDemoAsset(asset, config, target, coreName, rewrites);
                    Write(asset.Target, source);
                }
                if (asset.Meta != null) Copy(asset.Target + ".meta", asset.Meta);
            }
            foreach (string file in OrderedFiles(template))
            {
                RequireOwnedFile(root, file);
                string relative = Path.GetRelativePath(template, file).Replace('\\', '/');
                if (relative is not ("ProjectSettings/ProjectVersion.txt" or "Packages/manifest.json" or "README.md") &&
                    !legal.ContainsKey(relative)) Copy(relative, file);
            }
            Bytes("ProjectSettings/ProjectVersion.txt", Utf8.GetBytes($"m_EditorVersion: {editor}\n"));
            Bytes("Packages/manifest.json", Utf8.GetBytes(manifest.ToJsonString(Json) + "\n"));
            foreach (string package in new[] { coreArchive, experimentalArchive, timeline })
                Copy("Packages/" + Path.GetFileName(package), package);
            foreach (string pack in moonPacks)
                Copy("Assets/StreamingAssets/MoonPacks/" + Path.GetFileName(pack), pack);
            Bytes("README.md", DemoReadme(version, editor, minor, coreName, Path.GetFileName(coreArchive)));
            foreach (var (name, data) in legal) Bytes(name, data);

            void Write(string path, Stream source)
            {
                var entry = archive.CreateEntry(folder + "/" + path, CompressionLevel.SmallestSize);
                entry.LastWriteTime = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
                entry.ExternalAttributes = 0x1A4 << 16;
                using Stream destination = entry.Open();
                source.CopyTo(destination);
            }

            void Copy(string path, string source)
            {
                using var file = File.OpenRead(source);
                Write(path, file);
            }

            void Bytes(string path, byte[] value)
            {
                using var data = new MemoryStream(value, writable: false);
                Write(path, data);
            }
        });
    }

    private static string[] DemoMoonPacks(string root, string? input)
    {
        string folder = Path.GetFullPath(input ?? Path.Combine(root, "Assets/StreamingAssets/MoonPacks"));
        var paths = new List<string>(12);
        Span<byte> header = stackalloc byte[128];
        foreach (string layer in new[] { "height", "albedo" })
        {
            for (byte face = 0; face < 6; face++)
            {
                string path = Path.Combine(folder, $"moon-{layer}-f{face}.otp");
                if (!File.Exists(path))
                    throw new InvalidDataException($"Moon pack is missing: {path}. Generate the packs and pass --moon-packs.");
                RequireOwnedFile(folder, path);
                using var stream = File.OpenRead(path);
                if (stream.Length <= header.Length)
                    throw new InvalidDataException("Truncated Moon pack: " + path);
                stream.ReadExactly(header);
                // OTPK stores the cube face at byte 16 of its 128-byte header.
                if (!header[..4].SequenceEqual("OTPK"u8) || header[16] != face)
                    throw new InvalidDataException("Invalid Moon pack header: " + path);
                paths.Add(path);
            }
        }
        return paths.ToArray();
    }

    private static void ValidateDemoTemplatePipeline(string root, string template)
    {
        var availableAssets = new HashSet<string>(StringComparer.Ordinal);
        string templateAssets = Path.Combine(template, "Assets");
        if (Directory.Exists(templateAssets))
        {
            foreach (string meta in Directory.EnumerateFiles(templateAssets, "*.asset.meta", SearchOption.AllDirectories))
            {
                RequireOwnedFile(root, meta);
                Match guid = Regex.Match(File.ReadAllText(meta), @"^guid: ([0-9a-f]{32})", RegexOptions.Multiline);
                if (guid.Success && File.Exists(meta[..^5]))
                    availableAssets.Add(guid.Groups[1].Value);
            }
        }

        foreach (string setting in new[] { "GraphicsSettings.asset", "QualitySettings.asset" })
        {
            string path = Path.Combine(template, "ProjectSettings", setting);
            RequireOwnedFile(root, path);
            string settings = File.ReadAllText(path);
            var references = Regex.Matches(settings,
                @"^[\t ]*(?:m_CustomRenderPipeline|customRenderPipeline):[\t ]*\{fileID: [1-9]\d*, guid: ([0-9a-f]{32}),",
                RegexOptions.Multiline);
            if (setting == "GraphicsSettings.asset" && references.Count == 0)
                throw new InvalidDataException("The demo project template must configure a default render pipeline.");
            foreach (Match reference in references)
            {
                string guid = reference.Groups[1].Value;
                if (!availableAssets.Contains(guid))
                    throw new InvalidDataException($"Demo project template {setting} references missing render pipeline asset {guid}.");
            }
        }
    }

    private static string PublishArchive(string output, string name, Action<FileStream> build, bool overwrite = true)
    {
        Directory.CreateDirectory(output);
        string path = Path.Combine(output, name);
        string pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None)) build(stream);
            File.Move(pending, path, overwrite);
            return path;
        }
        finally { File.Delete(pending); }
    }

    private static (string Source, string Target)[] DemoRewrites(JsonObject config) =>
        [("Assets/Omni/Experimental/Core", "Packages/" + Required(config["experimental"]!.AsObject(), "name"))];

    private static Stream OpenDemoAsset(Asset asset, JsonObject config, string target, string core,
        IReadOnlyList<(string Source, string Target)> rewrites, (string Old, string New)? documentRewrite = null)
    {
        var file = File.OpenRead(asset.Source);
        try
        {
            string extension = Path.GetExtension(asset.Target).ToLowerInvariant();
            if (file.Length <= 64 * 1024 * 1024 && Strings(config["textExtensions"]).Contains(extension))
            {
                byte[] content = AssetContent(asset, config, target, core, true, rewrites, documentRewrite);
                file.Dispose();
                return new MemoryStream(content, writable: false);
            }
            if (file.Length < 1024)
            {
                var data = new byte[(int)file.Length];
                file.ReadExactly(data);
                if (IsLfs(data)) throw new InvalidDataException("Git LFS pointer in demo: " + asset.Target);
                file.Position = 0;
            }
            return file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    private static byte[] DemoReadme(string version, string editor, string minor, string core, string archive) =>
        Utf8.GetBytes($"# Omni Demo {version}\n\nA Unity {minor} project with the Omni demos (EarthToMoon, SolarSystem, CosmicScale).\n\n" +
            $"1. Open this folder with Unity {editor} in Unity Hub.\n" +
            $"2. Open a scene under `Assets/Samples/Omni/{version}/Demos`.\n" +
            "3. The demos are saved in the standard rendering state. Open Omni Manager from the Omni overlay in the Scene View " +
            "and choose **Logarithmic Rendering**: Omni generates the logarithmic shaders for this project and switches the " +
            "materials. Choose **Standard Rendering** to switch back.\n" +
            "4. Press Play.\n\n" +
            $"The Omni package ({core}) is installed from `Packages/{archive}`.\n\n" +
            "**Non-commercial demo and derived datasets only.** See `LICENSE.md`. " +
            "The embedded Core package retains its commercial license (`CORE-LICENSE.md`).\n\n" +
            "Mars imagery: ESA, J. Carter; ESA/Mars Express/OMEGA (PI J.-P. Bibring, IAS), Ody et al. (2012). " +
            "Adapted from the [ESA Planetary Science Archive](https://psa.esa.int/), " +
            "under [CC BY-NC 3.0 IGO](https://creativecommons.org/licenses/by-nc/3.0/igo/) and " +
            "[ESA archive terms](https://www.cosmos.esa.int/web/esdc/terms-and-conditions). " +
            "Changes: missing-data fill, stripe reduction, albedo-based false colour, resampling and tile baking. " +
            "See `Third-Party Notices.md` and `Third-Party Notices.txt` for full credits.\n");
}
