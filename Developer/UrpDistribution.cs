using System.Text.Json;
using System.Text.Json.Nodes;
using static Omni.Developer.UrpLayers;

namespace Omni.Developer;

internal static class UrpDistribution
{
    private sealed record Options(string[] Candidates, bool Replace, string? RequiredPlan, string EditorRoot, string[] PackageRoots);
    private sealed record Differences(string[] added, string[] changed, string[] removed, string planToken);

    internal static int Run(string project, string action, IEnumerable<string> arguments, TextWriter? receipt)
    {
        Options options = ParseOptions(arguments.ToArray());
        string source = Path.Combine(project, "Assets", "Omni", "Core", "VersionedUrp~");
        var original = ObserveTree(source);
        var combined = original;
        foreach (string candidatePath in options.Candidates)
            combined = WithCandidate(combined, ObserveTree(Path.GetFullPath(candidatePath)), options.Replace);
        var groups = ReadLayers(combined);
        string[] missingProfiles = ProfilesWithMissingParents(groups);
        var baselines = Baselines(groups[0].Keys);
        Require(baselines.Count != 0, "No profile folders remain; use urp generate to manufacture fresh candidates");
        string[] manufacture = [];
        Dictionary<string, string>? editors = null;
        Dictionary<string, JsonObject[]>? requested = null;
        Dictionary<string, byte[]>? output = null;
        Differences? difference = null;
        if (missingProfiles.Length == 0)
        {
            output = Build(combined);
            ValidateCanonical(output);
            difference = Compare(original, output);
        }
        else
        {
            editors = UrpManufacture.Editors(Path.GetFullPath(options.EditorRoot));
            requested = UrpManufacture.ForProfiles(combined, missingProfiles, editors);
            manufacture = requested.Keys.ToArray();
        }
        Require(options.RequiredPlan == null || options.RequiredPlan == difference?.planToken,
            "URP distribution or candidate changed after preview. Preview the changes again.");
        if (difference == null) Write(JsonSerializer.Serialize(new { baselines, manufacture }), receipt);
        else Write(JsonSerializer.Serialize(new
        {
            baselines, manufacture, difference.added, difference.changed,
            difference.removed, difference.planToken
        }), receipt);
        if (action == "plan") return 0;

        string results = Path.Combine(project, "TestResults", "UrpDistribution");
        Directory.CreateDirectory(results);
        string run = Path.Combine(results, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(run);
        string lockPath = Path.Combine(results, "update.lock");
        var lease = new FileStream(lockPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            if (requested != null)
            {
                Require(Equivalent(ObserveTree(source), original), "URP distribution changed before the update started");
                int code = UrpManufacture.Launch(project, run, combined, editors!, requested, options.PackageRoots, receipt);
                if (code != 0) return code;
                foreach (string profile in missingProfiles)
                    combined = WithCandidate(combined, ObserveTree(Path.Combine(run, profile)), replace: true);
                output = Build(combined);
                ValidateCanonical(output);
            }
            Publish(source, run, original, output!);
        }
        finally
        {
            lease.Dispose();
            File.Delete(lockPath);
        }
        Write("URP distribution verified. Work directory: " + run, receipt);
        return 0;
    }

    private static Options ParseOptions(string[] arguments)
    {
        var candidates = new List<string>();
        var roots = new List<string>();
        bool replace = false;
        string? requiredPlan = null;
        string editorRoot = UrpManufacture.DefaultEditorRoot;
        for (int i = 0; i < arguments.Length; i++)
        {
            string option = arguments[i];
            if (option == "--replace")
            {
                replace = true;
                continue;
            }
            string name = option.Split('=', 2)[0];
            Require(name is "--candidate" or "--package-root" or "--editor-root" or "--require-plan",
                $"Unexpected URP option: {option}");
            string argument = option.Length > name.Length ? option[(name.Length + 1)..] :
                i + 1 < arguments.Length && !arguments[i + 1].StartsWith("--", StringComparison.Ordinal)
                    ? arguments[++i] : "";
            Require(argument.Length > 0, $"Missing value for {name}");
            switch (name)
            {
                case "--candidate": candidates.Add(argument); break;
                case "--package-root":
                    string path = Path.GetFullPath(argument);
                    Require(Path.Exists(path), $"Missing package root: {path}");
                    roots.Add(path);
                    break;
                case "--editor-root": editorRoot = argument; break;
                case "--require-plan": requiredPlan = argument; break;
            }
        }
        Require(!replace || candidates.Count > 0, "--replace requires a complete --candidate");
        return new Options(candidates.ToArray(), replace, requiredPlan, editorRoot, roots.ToArray());
    }

    internal static Dictionary<string, byte[]> ObserveTree(string root, bool strict = true)
    {
        if (File.Exists(root))
            throw new InvalidDataException($"Expected a URP distribution folder: {root}");
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (!Directory.Exists(root)) return files;
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(root));
        while (pending.TryPop(out DirectoryInfo? directory))
        {
            Require((directory.Attributes & FileAttributes.ReparsePoint) == 0, $"URP profile data contains a link: {directory}");
            foreach (FileSystemInfo entry in directory.EnumerateFileSystemInfos())
            {
                Require((entry.Attributes & FileAttributes.ReparsePoint) == 0, $"URP profile data contains a link: {entry}");
                if (entry is DirectoryInfo subdirectory)
                    pending.Push(subdirectory);
                else
                    files.Add(Path.GetRelativePath(root, entry.FullName).Replace(Path.DirectorySeparatorChar, '/'),
                        File.ReadAllBytes(entry.FullName));
            }
        }
        foreach ((string prefix, _) in strict ? Kinds : [])
        {
            string group = Path.Combine(root, prefix);
            if (!Directory.Exists(group)) continue;
            foreach (FileSystemInfo entry in new DirectoryInfo(group).EnumerateFileSystemInfos())
                Require(entry is DirectoryInfo && File.Exists(Path.Combine(entry.FullName, "manifest.json")),
                    $"Expected a generated URP layer with a manifest: {entry}");
        }
        return files;
    }

    private static Dictionary<string, byte[]> WithCandidate(Dictionary<string, byte[]> original,
        Dictionary<string, byte[]> candidate, bool replace)
    {
        ValidateCanonical(candidate);
        var groups = ReadLayers(candidate);
        Require(groups[0].Count == 1 && groups.All(group => group.Values.All(layer => layer.IsFull)),
            "A complete candidate must contain exactly one complete Unity/URP folder pair");
        string profile = groups[0].Keys.Single();
        if (!replace)
            Require(!ReadLayers(original)[0].ContainsKey(profile), $"Candidate already exists in the distribution: {profile}");
        var oldDescriptors = Compatibility(original).Where(item => BaseId(Text(item.Data, "profileId")) == profile).ToArray();
        var candidateIds = Compatibility(candidate).Select(item => Text(item.Data, "profileId")).ToHashSet(StringComparer.Ordinal);
        string[] missing = oldDescriptors.Select(item => Text(item.Data, "profileId"))
            .Where(id => !candidateIds.Contains(id)).Order(StringComparer.Ordinal).ToArray();
        Require(missing.Length == 0, $"Candidate omits existing environments: {string.Join(", ", missing)}");
        bool ProfilePayload(string path) => Kinds.Any(kind => path.StartsWith($"{kind.Prefix}/{profile}/", StringComparison.Ordinal));
        var descriptorsToReplace = oldDescriptors.Select(item => item.Path).ToHashSet(StringComparer.Ordinal);
        var output = original.Where(pair => !ProfilePayload(pair.Key) && !descriptorsToReplace.Contains(pair.Key))
            .ToDictionary(StringComparer.Ordinal);
        foreach ((string path, byte[] data) in candidate)
            if (ProfilePayload(path) || path.StartsWith("Compatibility/", StringComparison.Ordinal))
                output[path] = data;
        return output;
    }

    private static Differences Compare(Dictionary<string, byte[]> original, Dictionary<string, byte[]> output) => new(
        output.Keys.Except(original.Keys).Order(StringComparer.Ordinal).ToArray(),
        original.Keys.Intersect(output.Keys).Where(path => !original[path].AsSpan().SequenceEqual(output[path]))
            .Order(StringComparer.Ordinal).ToArray(),
        original.Keys.Except(output.Keys).Order(StringComparer.Ordinal).ToArray(),
        Digest(JsonBytes(new[] { Hash(original), Hash(output) })));

    private static void Publish(string source, string run, Dictionary<string, byte[]> original, Dictionary<string, byte[]> output)
    {
        Require(Equivalent(ObserveTree(source), original), "URP distribution changed before the update started");
        if (Equivalent(original, output)) return;
        string staged = Path.Combine(run, "candidate");
        Directory.CreateDirectory(staged);
        foreach ((string name, byte[] data) in output)
        {
            string path = Path.GetFullPath(name, staged);
            string relative = Path.GetRelativePath(staged, path);
            Require(relative != "." && !Path.IsPathRooted(relative) && relative != ".." &&
                !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal),
                $"Output path escapes the candidate: {name}");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, data);
        }
        Require(Equivalent(ObserveTree(staged), output), "URP candidate changed during staging");
        Require(Equivalent(ObserveTree(source), original), "URP distribution changed during the update; reopen the current folders and try again");
        string previous = Path.Combine(run, "previous");
        bool hadSource = Directory.Exists(source);
        if (hadSource) Directory.Move(source, previous);
        try { RenameIntoVacatedPath(staged, source); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (hadSource)
            {
                try { RenameIntoVacatedPath(previous, source); }
                catch (Exception restoration) when (restoration is IOException or UnauthorizedAccessException)
                {
                    throw new IOException($"URP publication failed ({error.Message}); restore the original bundle from {previous}.", restoration);
                }
            }
            throw;
        }
    }

    private static void RenameIntoVacatedPath(string from, string to)
    {
        int[] pauses = [20, 100, 300];
        for (int attempt = 0; ; attempt++)
        {
            try { Directory.Move(from, to); return; }
            catch (Exception error) when (OperatingSystem.IsWindows() &&
                (error is IOException or UnauthorizedAccessException) && (error.HResult & 0xffff) is 5 or 32 &&
                attempt < pauses.Length && Directory.Exists(from) && !Directory.Exists(to) && !File.Exists(to))
            {
                Thread.Sleep(pauses[attempt]);
            }
        }
    }

    private static void Write(string message, TextWriter? receipt)
    {
        Console.WriteLine(message);
        receipt?.WriteLine(message);
    }
}
