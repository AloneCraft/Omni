using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Omni.VersionedConversion;
using static Omni.Developer.UrpLayers;

namespace Omni.Developer;

internal static class UrpManufacture
{
    internal const string DefaultEditorRoot = @"C:\Program Files\Unity\Hub\Editor";
    private const string Source = "Assets/Omni/Core/VersionedUrp~";
    private const string GeneratedShaderFixture = "Assets/Developer/Verification/Core/Shaders/FacePlaneNearestVertex";
    private const string DistributionEditor = "6000.6.12f1";
    private const string DeltaTarget = "6000.7.1f1";
    private static readonly string[] Dependencies = ["com.unity.render-pipelines.universal",
        "com.unity.render-pipelines.core", "com.unity.render-pipelines.universal-config", "com.unity.shadergraph"];
    // Unity's native package bridges cannot be compiled against a different Editor release.
    private static readonly HashSet<string> ShaderSourceExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".shader", ".hlsl", ".cginc", ".compute", ".raytrace", ".urtshader", ".shadergraph", ".shadersubgraph" };
    private static readonly Regex EditorVersion = new(@"\A[0-9]{4}\.[0-9]+\.[0-9]+[abfp][0-9]+\z", RegexOptions.CultureInvariant);
    private static readonly Regex ShaderGuid = new(@"^guid:\s*([0-9a-fA-F]{32})\s*$", RegexOptions.Multiline);
    private sealed record ReusedVariant(string identity, string sha256);
    private sealed record Request(Dictionary<string, string> editors, Dictionary<string, JsonObject[]> editorsToGenerate,
        string[] packageRoots, ReusedVariant? reuse = null, bool lowMemory = false);
    private sealed record Outcome(string unity, string status,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? profiles = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? reason = null);
    private sealed record UnityProcess(int exitCode, int processId, long processStartFileTimeUtc, string started, string ended,
        string log, string[] compileErrors, int tundraSuccessCount, int lastTundraSuccess, int lastCompileError, string[] args);

    internal static int Run(string project, string[] arguments, TextWriter? receipt)
    {
        string? unity = null;
        string? reusePath = null, reuseSha256 = null;
        string editorRoot = DefaultEditorRoot;
        var roots = new List<string>();
        bool planOnly = false;
        bool lowMemory = false;
        for (int index = 0; index < arguments.Length; index++)
        {
            string option = arguments[index];
            if (option == "--plan-only") { planOnly = true; continue; }
            if (option == "--low-memory") { lowMemory = true; continue; }
            string name = option.Split('=', 2)[0];
            Require(name is "--unity" or "--editor-root" or "--package-root" or "--reuse-variant" or "--reuse-sha256",
                $"Unexpected URP generation option: {option}");
            string value = option.Length > name.Length ? option[(name.Length + 1)..] :
                index + 1 < arguments.Length && !arguments[index + 1].StartsWith("--", StringComparison.Ordinal) ? arguments[++index] : "";
            Require(value.Length > 0, $"Missing value for {name}");
            if (name == "--unity") unity = value;
            else if (name == "--editor-root") editorRoot = value;
            else if (name == "--reuse-variant") reusePath = Path.GetFullPath(value);
            else if (name == "--reuse-sha256") reuseSha256 = value;
            else
            {
                string path = Path.GetFullPath(value);
                Require(Path.Exists(path), $"Missing package root: {path}");
                roots.Add(path);
            }
        }
        var editors = Editors(Path.GetFullPath(editorRoot));
        Require(editors.Count > 0, "指定した Hub フォルダーに Unity Editor が見つかりません。");
        Require(unity == null || editors.ContainsKey(unity), $"指定した Hub フォルダーに Unity {unity} がありません。");
        string source = Path.Combine(project, Source);
        var snapshot = UrpDistribution.ObserveTree(source, strict: false);
        var requested = unity == null ? editors.Keys.ToDictionary(version => version, _ => Array.Empty<JsonObject>(), StringComparer.Ordinal)
            : new Dictionary<string, JsonObject[]>(StringComparer.Ordinal)
            {
                [unity] = Compatibility(snapshot).Select(item => item.Data)
                    .Where(record => Text(record, "unityVersion") == unity).ToArray()
            };
        Require((reusePath == null) == (reuseSha256 == null), "Supply --reuse-variant and --reuse-sha256 together.");
        Dictionary<string, byte[]>? reusedFiles = null;
        ReusedVariant? reuse = null;
        if (reusePath != null)
        {
            Require(unity != null && requested[unity].Length > 1, "Reusing one variant requires --unity with another environment to generate.");
            Require(Regex.IsMatch(reuseSha256!, "^[a-fA-F0-9]{64}$") &&
                string.Equals(PackageContentDigest.Compute(reusePath), reuseSha256, StringComparison.OrdinalIgnoreCase),
                "Reused variant tree SHA-256 does not match.");
            reusedFiles = UrpDistribution.ObserveTree(reusePath);
            _ = CompleteCandidate(reusedFiles);
            JsonObject observed = Compatibility(reusedFiles).Single().Data;
            Require(Text(observed, "unityVersion") == unity, "The reused variant uses a different Unity version.");
            string id = BaseId(Text(observed, "profileId"));
            var dependencies = Identities(observed);
            var variants = requested[unity!].Where(record => BaseId(Text(record, "profileId")) == id &&
                Identities(record).All(entry => dependencies[entry.Key] == entry.Value)).ToArray();
            Require(variants.Length == 1 && requested[unity!].Any(record =>
                !ReferenceEquals(record, variants[0]) && BaseId(Text(record, "profileId")) == id),
                "The reused dependencies must match one environment and leave another environment of the same profile to generate.");
            reuse = new ReusedVariant(Text(variants[0], "profileId"), reuseSha256!.ToLowerInvariant());
        }
        string[] manufacture = ManufacturingEditors(requested.Keys, editors);
        WriteLine(JsonSerializer.Serialize(new { baselines = new JsonObject(), manufacture, targets = requested.Keys.ToArray(), reuse, lowMemory }), receipt);
        if (planOnly) return 0;

        string results = Results(project);
        string run = Directory.CreateDirectory(Path.Combine(results, Guid.NewGuid().ToString("N"))).FullName;
        string lockPath = Path.Combine(results, "update.lock");
        var lease = new FileStream(lockPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            Require(Equivalent(snapshot, UrpDistribution.ObserveTree(source, strict: false)), "URP distribution changed before the update started");
            if (reuse != null)
            {
                string path = Path.Combine(run, "reuse");
                WriteTree(path, reusedFiles!);
                Require(PackageContentDigest.Compute(path) == reuse.sha256, "The frozen variant tree SHA-256 does not match.");
            }
            int code = Launch(project, run, snapshot, editors, requested, roots, receipt, reuse, lowMemory);
            if (code == 0 && unity != null)
                foreach (Outcome outcome in ReadOutcomes(run))
                    foreach (string profile in outcome.profiles ?? []) WriteLine("Generated candidate: " + Path.Combine(run, profile), receipt);
            return code;
        }
        finally { lease.Dispose(); File.Delete(lockPath); }
    }

    internal static Dictionary<string, string> Editors(string root) => Directory.Exists(root)
        ? Directory.EnumerateDirectories(root).Order(StringComparer.Ordinal).Where(path => EditorVersion.IsMatch(Path.GetFileName(path)))
            .Select(path => (Version: Path.GetFileName(path), Editor: Path.Combine(path, "Editor", "Unity.exe")))
            .Where(pair => File.Exists(pair.Editor)).ToDictionary(pair => pair.Version, pair => pair.Editor, StringComparer.Ordinal)
        : new(StringComparer.Ordinal);

    internal static Dictionary<string, JsonObject[]> ForProfiles(Dictionary<string, byte[]> files, string[] profiles,
        Dictionary<string, string> editors)
    {
        var catalogue = Compatibility(files).Select(item => item.Data).ToLookup(record => BaseId(Text(record, "profileId")), StringComparer.Ordinal);
        var requested = new Dictionary<string, List<JsonObject>>(StringComparer.Ordinal);
        foreach (string profile in profiles)
        {
            string unity = profile.Split("-URP", 2, StringSplitOptions.None)[0];
            Require(editors.ContainsKey(unity), $"Install Unity {unity} to regenerate {profile}");
            Require(catalogue.Contains(profile), $"Missing dependency identities for {profile}");
            if (!requested.TryGetValue(unity, out var records)) requested.Add(unity, records = []);
            records.AddRange(catalogue[profile]);
        }
        return requested.ToDictionary(item => item.Key, item => item.Value.ToArray(), StringComparer.Ordinal);
    }

    private static int Launch(string project, string run, Dictionary<string, byte[]> snapshot, Dictionary<string, string> editors,
        Dictionary<string, JsonObject[]> requested, IEnumerable<string> packageRoots, TextWriter? receipt, ReusedVariant? reuse,
        bool lowMemory = false)
    {
        WriteLine("Generation receipts: " + run, receipt);
        WriteTree(Path.Combine(run, "input"), snapshot);
        string[] roots = packageRoots.Concat(SamplePackageRoots(project)).Distinct(RecordingValidation.PathComparer).ToArray();
        File.WriteAllBytes(Path.Combine(run, "request.json"), JsonBytes(new Request(editors, requested, roots, reuse, lowMemory)));
        int code = new UrpManufactureHost(project, run).RunWorker();
        foreach (Outcome outcome in ReadOutcomes(run).Where(item => item.status != "Passed"))
            WriteLine($"Unity {outcome.unity} の同梱候補を生成できませんでした。{outcome.reason}", receipt);
        return code;
    }

    internal static int Launch(string project, string run, Dictionary<string, byte[]> snapshot, Dictionary<string, string> editors,
        Dictionary<string, JsonObject[]> requested, IEnumerable<string> packageRoots, TextWriter? receipt) =>
        Launch(project, run, snapshot, editors, requested, packageRoots, receipt, null);

    private static Outcome[] ReadOutcomes(string run) => JsonSerializer.Deserialize<Outcome[]>(
        File.ReadAllBytes(Path.Combine(run, "generation.json"))) ?? throw new InvalidDataException("同梱候補の生成結果がありません。");

    private static IEnumerable<string> SamplePackageRoots(string project)
    {
        string? selected = null;
        string settings = Path.Combine(project, "UserSettings", "OmniDeveloperAcceptance.json");
        try
        {
            if (File.Exists(settings)) selected = (string?)UrpManufactureHost.Read(settings)["corpus"];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            // The distribution tools may be used before the optional acceptance settings have been saved.
        }
        string adjacent = Path.GetFullPath(Path.Combine(project, "..", "SampleProjects"));
        string[] inputs = !string.IsNullOrWhiteSpace(selected) && Path.IsPathFullyQualified(selected) ? [selected, adjacent] : [adjacent];
        foreach (string corpus in inputs.Distinct(RecordingValidation.PathComparer))
        {
            string source = Path.Combine(corpus, "source");
            if (!Directory.Exists(source)) continue;
            foreach (string environment in Directory.EnumerateDirectories(source).Order(StringComparer.Ordinal))
                foreach (string relative in new[] { "base/Packages", "base/Library/PackageCache" })
                {
                    string root = Path.GetFullPath(relative, environment);
                    if (Directory.Exists(root)) yield return root;
                }
        }
    }

    internal static int Worker(string project, string requestedRun)
    {
        string run = Path.GetFullPath(requestedRun);
        string? parent = Path.GetDirectoryName(run);
        Require(parent != null && RecordingValidation.PathComparer.Equals(parent, Results(project)) &&
            Guid.TryParseExact(Path.GetFileName(run), "N", out _) && Directory.Exists(run) &&
            (File.GetAttributes(run) & FileAttributes.ReparsePoint) == 0 &&
            (File.GetAttributes(parent) & FileAttributes.ReparsePoint) == 0,
            "ワーカーの実行フォルダーが無効です。");
        var host = new UrpManufactureHost(project, run);
        string job = host.WorkerJob();
        using var activity = new UrpManufactureHost.MemoryLease(host);
        Require(!Path.Exists(host.WorkRoot), $"同梱候補の作業フォルダーが既にあります。{host.WorkRoot}");
        Directory.CreateDirectory(host.WorkRoot);
        File.WriteAllText(Path.Combine(run, "work-folder.txt"), host.WorkRoot + "\n");
        var request = JsonSerializer.Deserialize<Request>(File.ReadAllBytes(Path.Combine(run, "request.json")))
            ?? throw new InvalidDataException("同梱候補の生成条件がありません。");
        string metadata = Path.Combine(run, "metadata");
        WriteTree(metadata, ShaderMetadata(UrpDistribution.ObserveTree(Path.Combine(run, "input"), strict: false)));
        var outcomes = new List<Outcome>();
        int workspaceIndex = 0;
        foreach ((string unity, JsonObject[] requested) in request.editorsToGenerate)
        {
            try
            {
                string targetEditor = request.editors[unity];
                string revision = ReadEditorRevision(unity, targetEditor);
                string hostUnity = ManufacturingEditor(unity);
                string hostEditor = request.editors[hostUnity];
                if (hostUnity != unity)
                    revision = ReadEditorRevision(hostUnity, hostEditor);
                JsonObject?[] environments = requested.Length == 0 ? new JsonObject?[] { null } :
                    requested.OrderBy(record => Text(record, "profileId"), StringComparer.Ordinal).ToArray();
                var variants = new Dictionary<string, List<(string Identity, Dictionary<string, byte[]> Files)>>(StringComparer.Ordinal);
                int number = 0;
                foreach (JsonObject? record in environments)
                {
                    activity.Check();
                    string? requestedId = record == null ? null : Text(record, "profileId");
                    if (request.reuse != null && request.reuse.identity == requestedId)
                    {
                        string path = Path.Combine(run, "reuse");
                        Require(PackageContentDigest.Compute(path) == request.reuse.sha256, "The frozen variant tree SHA-256 does not match.");
                        var files = UrpDistribution.ObserveTree(path);
                        string reusedProfile = CompleteCandidate(files);
                        var observed = Identities(Compatibility(files).Single().Data);
                        Require(reusedProfile == BaseId(request.reuse.identity) &&
                            Identities(record!).All(entry => observed[entry.Key] == entry.Value), "Reused variant dependencies differ.");
                        foreach ((string file, byte[] data) in ShaderMetadata(files))
                            if (!File.Exists(Path.Combine(metadata, file))) WriteFile(metadata, file, data);
                        if (!variants.TryGetValue(reusedProfile, out var reusedGroup)) variants.Add(reusedProfile, reusedGroup = []);
                        reusedGroup.Add((request.reuse.identity, files));
                        continue;
                    }
                    var expected = record == null ? null : Identities(record);
                    var packages = PackageSources(project, targetEditor, expected, request.packageRoots);
                    if (hostUnity != unity)
                    {
                        var targetPackages = PackageSources(project, targetEditor, null, []);
                        Require(packages.All(entry => RecordingValidation.PathComparer.Equals(entry.Value, targetPackages[entry.Key]) &&
                            Text(UrpManufactureHost.Read(Path.Combine(entry.Value, "package.json")), "version") == "17.7.0"),
                            "Cross-version manufacturing requires the installed target's exact URP 17.7.0 dependencies.");
                        expected ??= packages.ToDictionary(entry => entry.Key,
                            entry => ("17.7.0", PackageContentDigest.Compute(entry.Value)), StringComparer.Ordinal);
                    }
                    string label = $"{unity}-{++number}";
                    var generated = Manufacture(host, activity, job, project, run, label,
                        (++workspaceIndex).ToString(System.Globalization.CultureInfo.InvariantCulture), hostEditor, hostUnity, unity, revision,
                        packages, metadata, expected, request.lowMemory);
                    activity.Check();
                    string profile = CompleteCandidate(generated);
                    string identity = requestedId ?? profile;
                    Require(profile == BaseId(identity), $"Unexpected generated profile: {profile}; expected {identity}");
                    foreach ((string path, byte[] data) in ShaderMetadata(generated))
                        if (!File.Exists(Path.Combine(metadata, path))) WriteFile(metadata, path, data);
                    if (!variants.TryGetValue(profile, out var list)) variants.Add(profile, list = []);
                    list.Add((identity, generated));
                }
                var prepared = variants.ToDictionary(item => item.Key, item => Combine(item.Key, item.Value), StringComparer.Ordinal);
                foreach (var (profile, files) in prepared) WriteTree(Path.Combine(run, profile), files);
                outcomes.Add(new Outcome(unity, "Passed", prepared.Keys.ToArray()));
            }
            catch (Exception error) when (error is IOException or InvalidDataException or InvalidOperationException
                or UnauthorizedAccessException or ArgumentException or JsonException or KeyNotFoundException or System.ComponentModel.Win32Exception)
            {
                outcomes.Add(new Outcome(unity, "Failed", reason: error.Message));
                Console.Error.WriteLine($"{unity}: {error.Message}");
            }
        }
        File.WriteAllBytes(Path.Combine(run, "generation.json"), JsonBytes(outcomes));
        return outcomes.Any(entry => entry.status != "Passed") ? 1 : 0;
    }

    private static string ReadEditorRevision(string unity, string editor)
    {
        Require(EditorVersion.IsMatch(unity) && Path.IsPathFullyQualified(editor) &&
            Path.GetFileName(editor).Equals("Unity.exe", StringComparison.OrdinalIgnoreCase) &&
            Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(editor))) == unity && File.Exists(editor),
            $"Unity Editor path does not match {unity}: {editor}");
        FileVersionInfo info = FileVersionInfo.GetVersionInfo(editor);
        string version = Regex.Escape(unity);
        Match product = Regex.Match(info.ProductVersion ?? "", $@"\A{version}_(?<revision>[0-9a-f]{{12}})\z");
        if (!product.Success) product = Regex.Match(info.Comments ?? "", $@"\A{version} \((?<revision>[0-9a-f]{{12}})\)\z");
        Require(product.Success, $"Unity Editor executable does not report the expected version and revision: {editor}");
        return product.Groups["revision"].Value;
    }

    internal static string[] ManufacturingEditors(IEnumerable<string> targets, Dictionary<string, string> editors)
    {
        string[] manufacture = targets.Select(ManufacturingEditor).Distinct(StringComparer.Ordinal).ToArray();
        foreach (string editor in manufacture)
            Require(editors.ContainsKey(editor), $"Install manufacturing Editor {editor}.");
        return manufacture;
    }

    private static string ManufacturingEditor(string targetUnity) => targetUnity == DeltaTarget ? DistributionEditor : targetUnity;

    private static Dictionary<string, (string Version, string Digest)> Identities(JsonObject record)
    {
        var entries = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
        foreach (JsonNode? value in record["dependencies"]?.AsArray() ?? throw new InvalidDataException("Missing dependencies."))
        {
            var entry = value!.AsObject();
            string name = Text(entry, "name"), digest = Text(entry, "contentSha256");
            Require(Dependencies.Contains(name) && Regex.IsMatch(digest, @"\A[0-9a-f]{64}\z") &&
                entries.TryAdd(name, (Text(entry, "version"), digest)), $"Invalid package identity: {name}");
        }
        Require(entries.Count == Dependencies.Length, "Missing render dependencies.");
        return entries;
    }

    private static Dictionary<string, string> PackageSources(string project, string editor,
        Dictionary<string, (string Version, string Digest)>? expected, string[] additionalRoots)
    {
        string builtin = BuiltInPackages(editor);
        string[] roots = expected == null ? [builtin] : [builtin, .. additionalRoots, Path.Combine(project, "Packages"), Path.Combine(project, "Library/PackageCache")];
        return Dependencies.ToDictionary(name => name, name =>
        {
            foreach (string root in roots.Where(Directory.Exists))
            {
                string[] children = [Path.Combine(root, name), .. Directory.GetDirectories(root, name + "@*").Order(StringComparer.Ordinal)];
                string folder = Path.GetFileName(Path.TrimEndingDirectorySeparator(root));
                if (folder == name || folder.StartsWith(name + "@", StringComparison.Ordinal)) children = [root, .. children];
                foreach (string path in children)
                {
                    string package = Path.Combine(path, "package.json");
                    if (!File.Exists(package)) continue;
                    JsonObject info = UrpManufactureHost.Read(package);
                    if (Text(info, "name") != name) continue;
                    if (expected != null && (Text(info, "version") != expected[name].Version ||
                        PackageContentDigest.Compute(path) != expected[name].Digest)) continue;
                    return path;
                }
            }
            throw new InvalidDataException($"Missing exact package {name} for {editor}; supply its containing folder with --package-root");
        }, StringComparer.Ordinal);
    }

    private static string BuiltInPackages(string editor) => Path.GetFullPath("Data/Resources/PackageManager/BuiltInPackages", Path.GetDirectoryName(editor)!);

    private static Dictionary<string, byte[]> ShaderMetadata(Dictionary<string, byte[]> files)
    {
        const string prefix = "Shaders/URP/";
        var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var guids = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach ((string name, byte[] data) in files)
        {
            if (!name.StartsWith(prefix, StringComparison.Ordinal) || !name.EndsWith(".meta", StringComparison.Ordinal)) continue;
            int slash = name.IndexOf('/', prefix.Length);
            if (slash < 0) continue;
            _ = ParseVersion(name[prefix.Length..slash]);
            string path = name[(slash + 1)..];
            Match match = ShaderGuid.Match(Encoding.UTF8.GetString(data));
            Require(match.Success, $"No GUID for published shader metadata: {path}");
            string guid = match.Groups[1].Value.ToLowerInvariant();
            Require(!guids.TryGetValue(path, out string? previous) || previous == guid, $"Conflicting published shader GUIDs: {path}");
            guids[path] = guid;
            result[path] = data;
        }
        return result;
    }

    private static Dictionary<string, byte[]> Combine(string profile, List<(string Identity, Dictionary<string, byte[]> Files)> variants)
    {
        var first = variants.FirstOrDefault(entry => entry.Identity == profile);
        if (first.Files == null) first = variants[0];
        var baseline = Compatibility(first.Files).Single().Data;
        var output = first.Files.Where(pair => !pair.Key.StartsWith("Compatibility/", StringComparison.Ordinal)).ToDictionary(StringComparer.Ordinal);
        foreach ((string identity, var files) in variants)
        {
            var record = Compatibility(files).Single().Data;
            foreach (string key in new[] { "converterResolvedHash", "shadersResolvedHash", "injectionSha256", "runtimeContract", "controllerInterfaceVersion" })
                Require(JsonNode.DeepEquals(baseline[key], record[key]), $"Dependency variants need distinct payloads for {identity}: {key}");
            string target = $"Compatibility/{identity}.json";
            if (identity == profile) output.Add(target, files[target]);
            else
            {
                record["profileId"] = identity;
                output.Add(target, JsonBytes(record));
            }
        }
        _ = CompleteCandidate(output);
        return output;
    }

    private static Dictionary<string, byte[]> Manufacture(UrpManufactureHost host, UrpManufactureHost.MemoryLease activity, string job,
        string source, string run, string label, string workspace, string editor, string hostUnity, string unity, string revision, Dictionary<string, string> packagePaths,
        string metadata, Dictionary<string, (string Version, string Digest)>? expected, bool lowMemory)
    {
        string work = Directory.CreateDirectory(Path.Combine(host.WorkRoot, workspace)).FullName;
        string project = Path.Combine(work, "p");
        string result = Directory.CreateDirectory(Path.Combine(run, "results", label)).FullName;
        Clone(host, source, result, project);
        File.Delete(Path.Combine(project, GeneratedShaderFixture) + ".meta");
        File.WriteAllText(Path.Combine(project, "ProjectSettings/ProjectVersion.txt"), $"m_EditorVersion: {hostUnity}\n");
        string manifestPath = Path.Combine(project, "Packages/manifest.json");
        JsonObject manifest = UrpManufactureHost.Read(manifestPath);
        bool separateTarget = hostUnity != unity;
        var buildPackages = separateTarget ? PackageSources(source, editor, null, []) : packagePaths;
        // 6.7.0f1 は開発元の Addressables 2.11.2 をコンパイルできないため、
        // 開発元を保持し、この版の生成用コピーには Unity 6.7 向け公式版を解決します。
        const string addressablesPackage = "com.unity.addressables";
        if (unity == "6000.7.0f1" && (string?)manifest["dependencies"]?[addressablesPackage] == "2.11.2")
        {
            manifest["dependencies"]![addressablesPackage] = "4.2.0";
        }

        foreach ((string name, string package) in buildPackages)
        {
            string embedded = Path.Combine(project, "Packages", name);
            if (Directory.Exists(embedded)) Directory.Move(embedded, Path.Combine(work, name + ".previous"));
            JsonObject info = UrpManufactureHost.Read(Path.Combine(package, "package.json"));
            manifest["dependencies"]![name] = Text(info, "version");

            // The Editor registers its own built-in packages. Embedding a cached copy would make it editable,
            // while repacking it as a local tarball would cause Package Manager to assign a different fingerprint.
            string sourceParent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(package))!;
            if (!separateTarget && RecordingValidation.PathComparer.Equals(sourceParent, BuiltInPackages(editor))) continue;
            string destination = !separateTarget && IsResolvedCache(package, info, name)
                ? Path.Combine(project, "Library", "PackageCache", Path.GetFileName(Path.TrimEndingDirectorySeparator(package))) : embedded;
            Copy(host, result, package, destination, []);
            if (separateTarget)
                OverlayTargetShaderSources(destination, packagePaths[name], expected![name].Digest);
            else if (expected != null)
                Require(PackageContentDigest.Compute(destination) == expected[name].Digest, $"Package contents changed while staging: {package}");
        }
        string? targetDependencies = null;
        if (separateTarget)
        {
            targetDependencies = Path.Combine(result, "target-dependencies.json");
            File.WriteAllBytes(targetDependencies, JsonBytes(new { dependencies = expected!.Select(entry => new
            {
                name = entry.Key, version = entry.Value.Version, contentSha256 = entry.Value.Digest
            }).ToArray() }));
        }
        File.WriteAllBytes(manifestPath, JsonBytes(manifest));
        File.Delete(Path.Combine(project, "Packages/packages-lock.json"));
        string candidate = Path.Combine(work, "candidate");
        string temp = Directory.CreateDirectory(Path.Combine(work, "temp")).FullName;
        activity.Check();
        var (process, log) = RunUnity(editor, project, result, temp, candidate, metadata, job, lowMemory, targetDependencies);
        bool failed = process.exitCode != 0 || process.lastTundraSuccess <= process.lastCompileError ||
            Regex.IsMatch(log, @"^\s*Shader error\b", RegexOptions.IgnoreCase | RegexOptions.Multiline);
        VerifyIsolation(result, job, process, failed);
        Require(!failed && UrpManufactureHost.Read(Path.Combine(result, "manufacture.json"))["passed"]?.GetValue<bool>() == true,
            $"Unity candidate generation failed: {process.log}");
        string editorIdentity = Regex.Escape($"Initialize engine version: {hostUnity} ({revision})");
        Require(Regex.IsMatch(log, "^" + editorIdentity + "\\r?$", RegexOptions.Multiline),
            $"Candidate ran with a different Unity Editor: {process.log}");
        var files = UrpDistribution.ObserveTree(candidate);
        string profile = CompleteCandidate(files);
        JsonObject observed = Compatibility(files).Single(record => record.Path == $"Compatibility/{profile}.json").Data;
        Require(Text(observed, "unityVersion") == unity, $"Candidate Unity version does not match the generation request: {profile}");
        if (expected != null)
        {
            var resolved = Identities(observed);
            foreach (string name in Dependencies)
                Require(expected[name] == resolved[name], $"Package {name} does not match the generation request for {profile}. " +
                    $"Expected {expected[name].Version} {expected[name].Digest}. Resolved {resolved[name].Version} {resolved[name].Digest}.");
        }
        return files;
    }

    private static void OverlayTargetShaderSources(string destination, string target, string expectedDigest)
    {
        static bool IsShaderSource(string path) => ShaderSourceExtensions.Contains(Path.GetExtension(
            path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(path) : path));

        foreach (string file in Directory.EnumerateFiles(destination, "*", SearchOption.AllDirectories).Where(IsShaderSource).ToArray())
            if (!File.Exists(Path.Combine(target, Path.GetRelativePath(destination, file))))
                File.Delete(file);
        foreach (string file in Directory.EnumerateFiles(target, "*", SearchOption.AllDirectories).Where(IsShaderSource))
        {
            string staged = Path.Combine(destination, Path.GetRelativePath(target, file));
            Directory.CreateDirectory(Path.GetDirectoryName(staged)!);
            File.Copy(file, staged, overwrite: true);
        }
        Require(PackageContentDigest.Compute(target) == expectedDigest, $"Target package changed while staging Shader sources: {target}");
    }

    private static bool IsResolvedCache(string path, JsonObject info, string name)
    {
        string folder = Path.TrimEndingDirectorySeparator(path);
        return Path.GetFileName(Path.GetDirectoryName(folder)) == "PackageCache" &&
            info["_fingerprint"]?.GetValue<string>() is { Length: >= 12 } fingerprint &&
            Path.GetFileName(folder) == name + "@" + fingerprint[..12];
    }

    private static void Clone(UrpManufactureHost host, string source, string work, string project)
    {
        Require(!Path.Exists(Path.Combine(source, "Assets/OmniAcceptance")), "The project already contains an OmniAcceptance fixture");
        string[] excludes = [Source, GeneratedShaderFixture, "Assets/Radial", "Assets/OmniActiveShaderConverter",
            "ProjectSettings/Omni/UrpProfileCandidates~", "ProjectSettings/Omni/UrpProfileActivation~"];
        string[] exclusions = excludes.Select(path => Path.GetFullPath(path, source)).ToArray();
        foreach (string folder in new[] { "Assets", "Packages", "ProjectSettings" })
            Copy(host, work, Path.Combine(source, folder), Path.Combine(project, folder), exclusions);
        foreach (string excluded in excludes)
            Require(!Directory.Exists(Path.Combine(project, excluded)), $"The isolated project copied an excluded folder: {excluded}");
        string renderingMode = Path.Combine(project, "ProjectSettings/Omni/RenderingMode.json");
        Directory.CreateDirectory(Path.GetDirectoryName(renderingMode)!);
        File.WriteAllBytes(renderingMode, JsonBytes(new { mode = "Standard" }));
        string harness = Directory.CreateDirectory(Path.Combine(project, "Assets/OmniAcceptance/Editor")).FullName;
        string harnessSource = Path.Combine(source, "Tools/SampleProjectAcceptance");
        foreach (string file in new[] { "SampleAcceptance.cs", "SampleRsuvInput.cs", "RepresentativeAcceptance.cs" })
            File.Copy(Path.Combine(harnessSource, file), Path.Combine(harness, file));
        File.Copy(Path.Combine(harnessSource, "SamplePlayerAcceptance.cs"),
            Path.Combine(project, "Assets/OmniAcceptance/SamplePlayerAcceptance.cs"));
    }

    private static void Copy(UrpManufactureHost host, string work, string source, string destination, string[] exclusions)
    {
        Require(Directory.Exists(source), $"Project input is unavailable: {source}");
        string[] filters = exclusions.Length > 0 ? ["/XD", .. exclusions] : [];
        string log = Path.Combine(work, "copy.log");
        string temporary = Path.Combine(work, "copy.utf16.log");
        try
        {
            var result = host.Tool("robocopy.exe", [source, destination, "/E", "/XJ", "/R:1", "/W:1", "/MT:2", "/NFL", "/NDL", "/NP", "/UNILOG:" + temporary, .. filters]);
            if (File.Exists(temporary)) File.AppendAllText(log, File.ReadAllText(temporary, Encoding.Unicode));
            File.AppendAllText(log, result.Output + result.Error);
            Require(result.ExitCode < 8, $"Project copy failed ({result.ExitCode}): {source}; see {log}");
        }
        finally { File.Delete(temporary); }
    }

    private static (UnityProcess Process, string Log) RunUnity(string editor, string project, string result, string temp, string candidate,
        string metadata, string job, bool lowMemory, string? targetDependencies)
    {
        string log = Path.Combine(result, "manufacture.log");
        string[] args = ["-batchmode", "-projectPath", project, "-logFile", log,
            "-job-worker-count", lowMemory ? "1" : "4", "-background-job-worker-count", lowMemory ? "1" : "2",
            "-acceptanceOutput", result, "-acceptanceStep", "manufacture", "-force-d3d12", "-executeMethod", "RepresentativeAcceptance.ManufactureLocalProfile",
            "-acceptanceLocalProfile", "-omniUrpCandidateOutput", candidate, "-omniUrpCandidateForDistribution", "-omniUrpPublishedShaderMetadata", metadata];
        if (targetDependencies != null)
            args = [.. args, "-omniUrpTargetUnity", DeltaTarget, "-omniUrpTargetDependencies", targetDependencies];
        ProcessStartInfo start = UrpManufactureHost.StartInfo(editor, args, project, temp);
        string buildWorkers = lowMemory ? "1" : "2";
        start.Environment["BEE_BUILD_THREADS"] = buildWorkers;
        start.Environment["DOTNET_PROCESSOR_COUNT"] = buildWorkers;
        start.Environment["UNITY_MCP_DISABLE_BATCH"] = "1";
        start.Environment["OMNI_ACCEPT_ISOLATION_REQUIRED"] = "1";
        start.Environment["OMNI_ACCEPT_BGO_JOB"] = job;
        string started = DateTimeOffset.UtcNow.ToString("o");
        using Process process = Process.Start(start) ?? throw new IOException("Unity could not be started.");
        using var stdout = File.Create(Path.Combine(result, "manufacture.stdout.log"));
        using var stderr = File.Create(Path.Combine(result, "manufacture.stderr.log"));
        Task output = process.StandardOutput.BaseStream.CopyToAsync(stdout), error = process.StandardError.BaseStream.CopyToAsync(stderr);
        long processStart;
        bool exited;
        try
        {
            processStart = process.StartTime.ToFileTimeUtc();
            File.WriteAllBytes(Path.Combine(result, "active-process.json"), JsonBytes(new { pid = process.Id, started, args = new[] { editor }.Concat(args) }));
            exited = process.WaitForExit((int)TimeSpan.FromHours(2).TotalMilliseconds);
        }
        finally
        {
            if (!process.HasExited) process.Kill();
            process.WaitForExit();
            Task.WhenAll(output, error).GetAwaiter().GetResult();
        }
        string content = ReadUnityLog(log);
        var summary = new UnityProcess(exited ? process.ExitCode : -1, process.Id, processStart, started,
            DateTimeOffset.UtcNow.ToString("o"), log, Regex.Matches(content, @"^.*error CS\d+.*$", RegexOptions.Multiline)
                .Select(match => match.Value).Distinct().Order(StringComparer.Ordinal).ToArray(),
            Regex.Matches(content, "Tundra build success").Count, content.LastIndexOf("Tundra build success", StringComparison.Ordinal),
            Regex.Matches(content, @"error CS\d+").Select(match => match.Index).DefaultIfEmpty(-1).Max(), [editor, .. args]);
        File.WriteAllBytes(Path.Combine(result, "manufacture.process.json"), JsonBytes(summary));
        return (summary, content);
    }

    private static string ReadUnityLog(string path)
    {
        if (!File.Exists(path)) return "";
        // Unity helper processes can still hold a writable handle as the Editor exits.
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(file);
        return reader.ReadToEnd();
    }

    private static void VerifyIsolation(string result, string job, UnityProcess process, bool failed)
    {
        string error = Path.Combine(result, "manufacture-isolation-error.txt");
        Require(!File.Exists(error), $"Process isolation check failed: {error}");
        string path = Path.Combine(result, "manufacture-isolation.json");
        if (failed && !File.Exists(path)) return;
        JsonObject receipt = UrpManufactureHost.Read(path);
        string desktop = Text(receipt, "threadDesktop"), input = Text(receipt, "inputDesktop");
        Require(receipt["pid"]?.GetValue<int>() == process.processId && receipt["processStartFileTimeUtc"]?.GetValue<long>() == process.processStartFileTimeUtc &&
            receipt["threadId"]?.GetValue<int>() > 0 && Text(receipt, "jobName") == job && receipt["inExpectedJob"]?.GetValue<bool>() == true &&
            desktop.StartsWith("BgoRender_", StringComparison.Ordinal) && input.Length > 0 && input != desktop,
            $"Unity isolation receipt does not match the launched process and owned BGO job: {path}");
    }

    private static string Results(string project) => Path.Combine(project, "TestResults", "UrpDistribution");

    private static void WriteTree(string root, Dictionary<string, byte[]> contents)
    {
        Require(!Path.Exists(root), $"Output folder already exists: {root}");
        Directory.CreateDirectory(root);
        foreach ((string path, byte[] data) in contents) WriteFile(root, path, data);
    }

    private static void WriteFile(string root, string path, byte[] data)
    {
        string target = Path.GetFullPath(path, root);
        string relative = Path.GetRelativePath(root, target);
        Require(relative != "." && !Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal), $"Output path escapes the candidate: {path}");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using var stream = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(data);
    }

    private static void WriteLine(string line, TextWriter? receipt)
    {
        Console.WriteLine(line);
        receipt?.WriteLine(line);
    }
}
