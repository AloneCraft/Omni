using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace Omni.Developer;

internal static class VerificationToolInventory
{
    private const int Schema = 2;
    private static readonly HashSet<string> ToolExtensions = new([".py", ".ps1", ".psm1", ".cs", ".cmd", ".bat", ".sh", ".js", ".exe", ".dll"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> ReferenceExtensions = new(ToolExtensions.Where(ext => ext is not (".exe" or ".dll"))
        .Concat([".md", ".json", ".xml", ".yml", ".yaml", ".toml", ".txt", ".asset"]), StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Exclusions = new([".git", "__pycache__", "node_modules", ".venv", "deps"], StringComparer.OrdinalIgnoreCase);
    private static readonly JsonSerializerOptions ReportJson = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private sealed record Signature(long[] stat, string sha256);
    private sealed record CachedReferences(long[] stat, string[][] targets);
    private sealed record FileReference(string source, string target, string evidence);
    private sealed record ProcessReference(int pid, string target, string evidence);
    private sealed record ProcessObservation(string status, ProcessReference[] references,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? unreadableProcesses = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? reason = null);
    private sealed record ReuseCache(int schema, string namesKey, string head, Dictionary<string, Signature> fingerprints,
        Dictionary<string, CachedReferences> referenceCache, string[] trackedSources, string[] changedSources);

    internal static int Run(string project, string[] args, TextWriter? receipt)
    {
        var scopes = new List<string>();
        bool process = false;
        for (int index = 0; index < args.Length; index++)
        {
            string option = args[index];
            if (option == "--observe-processes") process = true;
            else if (option == "--scope" && ++index < args.Length && !args[index].StartsWith("--", StringComparison.Ordinal))
                scopes.Add(DirectoryIn(project, args[index]));
            else throw new ArgumentException("tools inventory --scope <リポジトリからの相対フォルダー> [--observe-processes]");
        }
        if (scopes.Count == 0) throw new ArgumentException("--scope を指定してください。");
        string inventory = DirectoryIn(project, "TestResults/VerificationTooling/Inventory", create: true);
        string scopeKey = Digest(string.Join('\n', scopes.Order(StringComparer.Ordinal)))[..16];
        string output = Path.Combine(inventory, $"tools-{scopeKey}.json");
        if (Path.Exists(output) && IsLink(output)) throw new InvalidDataException($"Invalid inventory report path: {output}");
        string result = Audit(project, scopes, output, process);
        Console.WriteLine(result);
        receipt?.WriteLine(result);
        return 0;
    }

    private static string Audit(string project, List<string> scopes, string output, bool observeProcesses)
    {
        var tracked = Git(project, ["ls-files", "-z"]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var problems = new SortedSet<string>(StringComparer.Ordinal);
        var scoped = scopes.SelectMany(scope => Walk(project, scope, problems)).ToHashSet(StringComparer.Ordinal);
        string[] paths = scoped.Where(path => ToolExtensions.Contains(Path.GetExtension(path))).Order(StringComparer.Ordinal).ToArray();
        var candidates = paths.ToLookup(path => Path.GetFileName(path).ToLowerInvariant(), StringComparer.Ordinal);
        string namesKey = Digest(string.Join('\n', paths));
        string head = Git(project, ["rev-parse", "--verify", "HEAD"]).Single().Trim();
        ReuseCache? previous = ReadCache(output);
        var signatures = new Dictionary<string, Signature>(StringComparer.Ordinal);
        int reusedHashes = 0;
        foreach (string source in paths)
        {
            try
            {
                string path = Path.Combine(project, source);
                long[] current = Fingerprint(path);
                Signature? cached = previous?.fingerprints.GetValueOrDefault(source);
                if (cached?.stat != null && current.SequenceEqual(cached.stat) && cached.sha256?.Length == 64)
                {
                    signatures.Add(source, cached);
                    reusedHashes++;
                    continue;
                }
                using var stream = File.OpenRead(path);
                string digest = Convert.ToHexStringLower(SHA256.HashData(stream));
                if (current.SequenceEqual(Fingerprint(path))) signatures.Add(source, new Signature(current, digest));
                else problems.Add(source);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { problems.Add(source); }
        }

        var referenceCache = new Dictionary<string, CachedReferences>(StringComparer.Ordinal);
        var references = new List<FileReference>();
        var trackedSources = new SortedSet<string>(StringComparer.Ordinal);
        string[] changed = [];
        int reusedReferenceReads = 0;
        bool sameNames = previous?.namesKey == namesKey;
        if (paths.Length > 0)
        {
            string[] extensions = ReferenceExtensions.Order(StringComparer.Ordinal).Select(ext => ":(glob)**/*" + ext).ToArray();
            changed = Git(project, ["diff", "--no-ext-diff", "--name-only", "-z", "HEAD", "--", .. extensions]);
            if (sameNames && previous?.head == head)
            {
                trackedSources.UnionWith(previous.trackedSources);
                trackedSources.UnionWith(previous.changedSources);
            }
            else
                trackedSources.UnionWith(Git(project, ["grep", "--threads=2", "-lziIF", "-f", "-", "--", .. extensions],
                    string.Join('\n', candidates.Select(group => group.Key).Order(StringComparer.Ordinal)) + "\n"));
            trackedSources.UnionWith(changed);
            Regex pattern = NamesPattern(candidates, includeHyphen: false);
            foreach (string source in scoped.Union(trackedSources).Order(StringComparer.Ordinal))
            {
                if (!ReferenceExtensions.Contains(Path.GetExtension(source))) continue;
                string path = Path.GetFullPath(source, project);
                string relative = Path.GetRelativePath(project, path);
                if (Path.IsPathRooted(relative) || relative is "." or ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                { problems.Add(source); continue; }
                if (!File.Exists(path)) continue;
                try
                {
                    if (IsLink(path) || !RecordingValidation.PathComparer.Equals(path, RecordingValidation.ResolvePath(path)))
                    { problems.Add(source); continue; }
                    long[] current = Fingerprint(path);
                    CachedReferences? cached = sameNames ? previous?.referenceCache.GetValueOrDefault(source) : null;
                    string[][] matches;
                    if (cached?.stat != null && current.SequenceEqual(cached.stat) && cached.targets != null &&
                        cached.targets.All(edge => edge?.Length == 2 && edge[0] != null &&
                            candidates[Path.GetFileName(edge[0]).ToLowerInvariant()].Contains(edge[0]) && edge[1] is "path" or "name"))
                    {
                        matches = cached.targets;
                        reusedReferenceReads++;
                    }
                    else
                    {
                        if (current[0] > 4 * 1024 * 1024) { problems.Add(source); continue; }
                        matches = Classify(ReadText(path), source, pattern, candidates);
                        if (!current.SequenceEqual(Fingerprint(path))) { problems.Add(source); continue; }
                    }
                    referenceCache.Add(source, new CachedReferences(current, matches));
                    references.AddRange(matches.Select(edge => new FileReference(source, edge[0], edge[1])));
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { problems.Add(source); }
            }
        }

        string[][] duplicateGroups = signatures.GroupBy(entry => entry.Value.sha256, StringComparer.Ordinal)
            .Select(group => group.Select(entry => entry.Key).ToArray()).Where(group => group.Length > 1).ToArray();
        ProcessObservation process = observeProcesses ? ObserveProcesses(project, candidates) : new("not-requested", []);
        var live = process.references.Select(edge => edge.target).ToHashSet(StringComparer.Ordinal);
        var incoming = references.Select(edge => edge.target).ToHashSet(StringComparer.Ordinal);
        var inventory = paths.Select(path => new
        {
            path, gitTracked = tracked.Contains(path), processMention = live.Contains(path),
            disposition = live.Contains(path) ? "keep-process-reference" : tracked.Contains(path) ? "tracked" :
                incoming.Contains(path) ? "referenced" : "keep-unverified",
            size = signatures.GetValueOrDefault(path)?.stat[0]
        }).ToArray();
        var summary = new { tools = inventory.Length, tracked = inventory.Count(item => item.gitTracked), referenced = incoming.Count,
            referenceEdges = references.Count, processMentions = live.Count, duplicateGroups = duplicateGroups.Length, reusedHashes, reusedReferenceReads };
        WriteReport(output, new
        {
            schema = Schema, scopes = scopes.Select(scope => Relative(project, scope)), summary, inventory, duplicateGroups,
            references, unreadableOrChanged = problems, processAndExternalReferences = "unverified", processObservation = process,
            eligibleForAutomaticRemoval = Array.Empty<string>(), fingerprints = signatures, referenceCache, namesKey, head, trackedSources, changedSources = changed
        });
        return JsonSerializer.Serialize(new { report = output, summary.tools, summary.tracked, summary.referenced,
            summary.referenceEdges, summary.processMentions, summary.duplicateGroups, summary.reusedHashes, summary.reusedReferenceReads });
    }

    private static string[][] Classify(string text, string source, Regex pattern, ILookup<string, string> candidates)
    {
        string folded = text.ToLowerInvariant();
        string normalized = Regex.Replace(folded.Replace('\\', '/'), "/+", "/");
        string? directory = Path.GetDirectoryName(source);
        return pattern.Matches(folded).Select(match => match.Value).Distinct().Order(StringComparer.Ordinal)
            .SelectMany(name => candidates[name]).Where(target => target != source).Select(target =>
            {
                string relative = Relative(string.IsNullOrEmpty(directory) ? "." : directory, target).ToLowerInvariant();
                bool qualified = normalized.Contains(target.ToLowerInvariant(), StringComparison.Ordinal) ||
                    (relative.Contains('/') && normalized.Contains(relative, StringComparison.Ordinal));
                return new[] { target, qualified ? "path" : "name" };
            }).ToArray();
    }

    private static Regex NamesPattern(ILookup<string, string> candidates, bool includeHyphen)
    {
        string boundary = includeHyphen ? @"[\w.-]" : @"[\w.]";
        return new Regex($"(?<!{boundary})(?:{string.Join('|', candidates.Select(group => group.Key)
            .OrderByDescending(key => key.Length).ThenBy(key => key, StringComparer.Ordinal).Select(Regex.Escape))})(?!{boundary})",
            RegexOptions.CultureInvariant);
    }

    private static ProcessObservation ObserveProcesses(string project, ILookup<string, string> candidates)
    {
        if (!OperatingSystem.IsWindows()) return new("unavailable", [], reason: "Windows process inventory is required.");
        if (candidates.Count == 0) return new("empty-scope", []);
        return ObserveWindowsProcesses(project, candidates);
    }

    [SupportedOSPlatform("windows")]
    private static ProcessObservation ObserveWindowsProcesses(string project, ILookup<string, string> candidates)
    {
        try { return Task.Run(() => ReadWindowsProcesses(project, candidates)).WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult(); }
        catch (Exception error) when (error is ManagementException or COMException or TimeoutException or InvalidOperationException or UnauthorizedAccessException)
        { return new("unavailable", [], reason: $"Process inventory did not return a usable response ({error.GetType().Name}, 0x{error.HResult:X8})."); }
    }

    [SupportedOSPlatform("windows")]
    private static ProcessObservation ReadWindowsProcesses(string project, ILookup<string, string> candidates)
    {
        var pattern = NamesPattern(candidates, includeHyphen: true);
        string root = project.Replace('\\', '/').ToLowerInvariant();
        using var searcher = new ManagementObjectSearcher("SELECT ProcessId,ExecutablePath,CommandLine FROM Win32_Process");
        using ManagementObjectCollection processes = searcher.Get();
        int unreadable = 0;
        var result = new List<ProcessReference>();
        foreach (ManagementObject process in processes)
        {
            using var entry = process;
            string image = entry["ExecutablePath"] as string ?? "";
            string command = entry["CommandLine"] as string ?? "";
            if (image.Length == 0 && command.Length == 0) { unreadable++; continue; }
            int pid = Convert.ToInt32(entry["ProcessId"], System.Globalization.CultureInfo.InvariantCulture);
            if (pid <= 0) continue;
            image = image.Replace('\\', '/').ToLowerInvariant();
            command = command.Replace('\\', '/').ToLowerInvariant();
            var mentions = pattern.Matches(command).Select(match => match.Value).ToHashSet(StringComparer.Ordinal);
            foreach (string leaf in mentions.Append(Path.GetFileName(image)).Distinct())
                foreach (string target in candidates[leaf])
                {
                    string relative = target.ToLowerInvariant();
                    string absolute = root + '/' + relative;
                    if (image == absolute) result.Add(new(pid, target, "executable"));
                    else if (command.Contains(absolute) || (relative.Contains('/') && command.Contains(relative))) result.Add(new(pid, target, "command-path"));
                    else if (mentions.Contains(leaf)) result.Add(new(pid, target, "command-name"));
                }
        }
        return new("observed", result.OrderBy(edge => edge.target, StringComparer.Ordinal).ThenBy(edge => edge.pid)
            .ThenBy(edge => edge.evidence, StringComparer.Ordinal).ToArray(), unreadable);
    }

    private static IEnumerable<string> Walk(string project, string scope, SortedSet<string> problems)
    {
        var pending = new Stack<string>();
        pending.Push(scope);
        while (pending.TryPop(out string? parent))
        {
            FileSystemInfo[] entries;
            try { entries = new DirectoryInfo(parent).GetFileSystemInfos(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { problems.Add(parent); continue; }
            foreach (var entry in entries)
            {
                if (entry is DirectoryInfo && Exclusions.Contains(entry.Name)) continue;
                if (entry is not DirectoryInfo && !ToolExtensions.Contains(entry.Extension) && !ReferenceExtensions.Contains(entry.Extension)) continue;
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) { problems.Add(Relative(project, entry.FullName)); continue; }
                if (entry is DirectoryInfo) pending.Push(entry.FullName);
                else yield return Relative(project, entry.FullName);
            }
        }
    }

    private static string DirectoryIn(string root, string relative, bool create = false)
    {
        string[] parts = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        if (Path.IsPathRooted(relative) || parts.Contains("..")) throw new InvalidDataException($"Workspace-relative directory expected: {relative}");
        string path = root;
        foreach (string part in parts)
        {
            path = Path.Combine(path, part);
            if (!Path.Exists(path) && create) Directory.CreateDirectory(path);
            if (!Directory.Exists(path) || IsLink(path)) throw new InvalidDataException($"Unavailable directory: {path}");
        }
        return Path.GetFullPath(path);
    }

    private static string[] Git(string project, string[] args, string? input = null)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = project, CreateNoWindow = true, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = input != null,
            StandardOutputEncoding = Encoding.UTF8 };
        foreach (string argument in args) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("Git を起動できません。");
        Task<string> output = process.StandardOutput.ReadToEndAsync(), error = process.StandardError.ReadToEndAsync();
        if (input != null)
        {
            process.StandardInput.BaseStream.Write(Encoding.UTF8.GetBytes(input));
            process.StandardInput.Close();
        }
        process.WaitForExit();
        if (process.ExitCode == 1 && args[0] == "grep") return [];
        if (process.ExitCode != 0) throw new IOException($"Git {args[0]} failed ({process.ExitCode}). {error.GetAwaiter().GetResult().Trim()}");
        return output.GetAwaiter().GetResult().Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    private static string ReadText(string path)
    {
        using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static long[] Fingerprint(string path)
    {
        var info = new FileInfo(path);
        long length = info.Length;
        if (OperatingSystem.IsWindows())
        {
            using SafeFileHandle handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Write | FileShare.Delete);
            if (!GetFileInformationByHandle(handle, out var file)) throw new IOException($"Cannot identify file: {path}");
            if (!GetFileInformationByHandleEx(handle, 0, out var basic, (uint)Marshal.SizeOf<BasicFileInformation>()))
                throw new IOException($"Cannot read file change time: {path}");
            return [length, basic.lastWrite, basic.change, ((long)file.indexHigh << 32) | file.indexLow];
        }
        return [length, info.LastWriteTimeUtc.Ticks, info.CreationTimeUtc.Ticks, 0];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint attributes, createdLow, createdHigh, accessLow, accessHigh, writeLow, writeHigh,
            volume, sizeHigh, sizeLow, links, indexHigh, indexLow;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicFileInformation { public long creation, access, lastWrite, change; public uint attributes; }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInformation info);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int type, out BasicFileInformation info, uint size);

    private static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');
    private static bool IsLink(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
    private static string Digest(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static ReuseCache? ReadCache(string path)
    {
        try
        {
            ReuseCache? cache = JsonSerializer.Deserialize<ReuseCache>(File.ReadAllText(path));
            return cache?.schema == Schema && cache.fingerprints != null && cache.referenceCache != null &&
                cache.trackedSources != null && cache.changedSources != null ? cache : null;
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    private static void WriteReport<T>(string path, T report)
    {
        string pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(pending, JsonSerializer.Serialize(report, ReportJson).ReplaceLineEndings(Environment.NewLine) + Environment.NewLine);
            File.Move(pending, path, overwrite: true);
        }
        finally { File.Delete(pending); }
    }
}
