using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Omni.Developer;

internal static class PackageArchiveChecks
{
    internal const string Prefix = "package/";
    private const string ProfilePrefix = "VersionedUrp~/";
    private static readonly string[] UnityPrefixes = ["Unity.", "UnityEngine", "UnityEditor", "System", "mscorlib", "nunit."];
    private const string Development = "OMNI_DEVELOPMENT";
    private static readonly Regex Menu = new("""\b(?:UnityEditor\.)?MenuItem(?:Attribute)?\s*\(\s*("(?:[^"\\]|\\.)*"|[A-Za-z_][A-Za-z0-9_.]*)""");
    private static readonly Regex Constant = new("""\bconst\s+string\s+([A-Za-z_][A-Za-z0-9_]*)\s*=\s*("(?:[^"\\]|\\.)*")""");
    private static readonly Regex Directive = new(@"^\s*#\s*(if|elif|else|endif)\b(.*)$");

    internal static Dictionary<string, byte[]> ReadArchive(Stream stream, string label, List<string> errors)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        using var gzip = new GZipStream(stream, CompressionMode.Decompress, leaveOpen: true);
        using var tar = new TarReader(gzip);
        while (tar.GetNextEntry() is { } entry)
        {
            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile)) continue;
            byte[] data = entry.Length <= 8 * 1024 * 1024 ? new byte[checked((int)entry.Length)] : [];
            if (data.Length > 0) entry.DataStream!.ReadExactly(data);
            if (!files.TryAdd(entry.Name, data)) errors.Add($"{label}: duplicate archive entry: {entry.Name}");
        }
        if (files.Count == 0) errors.Add($"{label}: the archive is empty");
        return files;
    }

    internal static HashSet<string> CheckFiles(Dictionary<string, byte[]> files, JsonObject config, string label, List<string> errors)
    {
        var guids = new Dictionary<string, string>(StringComparer.Ordinal);
        var textExtensions = Strings(config["textExtensions"]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rootForbidden = Strings(config["forbiddenRootParts"]).ToHashSet(StringComparer.Ordinal);
        var forbidden = Strings(config["forbiddenAnywhere"]).ToHashSet(StringComparer.Ordinal);
        string[] markers = Strings(config["personalMarkers"]).ToArray();
        foreach ((string path, byte[] data) in files)
        {
            string relative = path.StartsWith(Prefix, StringComparison.Ordinal) ? path[Prefix.Length..] : path;
            string[] segments = relative.Split('/');
            if (rootForbidden.Contains(segments[0]) || segments.Any(forbidden.Contains)) errors.Add($"{label}: forbidden path: {path}");
            if (IsLfs(data)) errors.Add($"{label}: Git LFS pointer instead of content: {path}");
            if (data.Length != 0 && textExtensions.Contains(Path.GetExtension(path)))
            {
                string content = Encoding.UTF8.GetString(data);
                foreach (string marker in markers)
                    if (content.Contains(marker, StringComparison.Ordinal)) errors.Add($"{label}: personal name or user folder \"{marker}\" in {path}");
            }
            if (relative.StartsWith(ProfilePrefix, StringComparison.Ordinal)) continue;
            if (path.EndsWith(".meta", StringComparison.Ordinal))
            {
                string? guid = GuidOf(data);
                if (guid == null) errors.Add($"{label}: no guid in {path}");
                else if (!guids.TryAdd(guid, path)) errors.Add($"{label}: duplicate guid {guid}: {guids[guid]} and {path}");
            }
            else if (!(label == "core" && relative == ".attestation.p7m") && !segments.SkipLast(1).Any(part => part.EndsWith('~')) && !files.ContainsKey(path + ".meta"))
                errors.Add($"{label}: missing .meta for {path}");
        }
        return guids.Keys.ToHashSet(StringComparer.Ordinal);
    }

    internal static HashSet<string> CheckAssemblies(Dictionary<string, byte[]> files, string label, List<string> errors, HashSet<string>? external = null)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var references = new List<(string Path, string Reference)>();
        foreach ((string path, byte[] data) in files)
        {
            if (!path.EndsWith(".asmdef", StringComparison.Ordinal) || path.StartsWith(Prefix + ProfilePrefix, StringComparison.Ordinal)) continue;
            JsonObject? definition;
            try { definition = Parse(data) as JsonObject; }
            catch (JsonException) { errors.Add($"{label}: invalid asmdef JSON: {path}"); continue; }
            string? name = Text(definition?["name"]);
            if (string.IsNullOrWhiteSpace(name)) { errors.Add($"{label}: invalid assembly name in {path}"); continue; }
            if (external?.Contains(name) == true || !names.Add(name)) errors.Add($"{label}: duplicate assembly {name} in {path}");
            references.AddRange(Strings(definition?["references"]).Select(reference => (path, reference)));
        }
        foreach (var (path, reference) in references)
        {
            if (reference.StartsWith("GUID:", StringComparison.Ordinal) || names.Contains(reference) || external?.Contains(reference) == true ||
                UnityPrefixes.Any(prefix => reference.StartsWith(prefix, StringComparison.Ordinal))) continue;
            errors.Add($"{label}: {path} references unknown assembly {reference}");
        }
        return names;
    }

    internal static void CheckMenus(Dictionary<string, byte[]> files, string label, List<string> errors)
    {
        foreach ((string path, byte[] data) in files)
        {
            if (!path.EndsWith(".cs", StringComparison.Ordinal) || data.Length == 0) continue;
            string source = Encoding.UTF8.GetString(data).TrimStart('\uFEFF');
            if (!source.Contains("MenuItem", StringComparison.Ordinal)) continue;
            var constants = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Match match in Constant.Matches(source)) constants[match.Groups[1].Value] = match.Groups[2].Value[1..^1];
            string[] lines = source.Split('\n');
            var gates = new Stack<(bool Active, bool ElseActive)>();
            var gated = new bool[lines.Length];
            for (int i = 0; i < lines.Length; i++)
            {
                Match match = Directive.Match(lines[i]);
                string condition = match.Groups[2].Value.Split("//", 2)[0].Trim();
                switch (match.Groups[1].Value)
                {
                    case "if": gates.Push((Regex.IsMatch(condition, @"\AOMNI_DEVELOPMENT(\s*&&[^|]*)?\z"),
                        Regex.IsMatch(condition, @"\A!\s*OMNI_DEVELOPMENT\z"))); break;
                    case "elif" when gates.Count > 0: gates.Pop(); gates.Push((false, false)); break;
                    case "else" when gates.Count > 0: gates.Push((gates.Pop().ElseActive, false)); break;
                    case "endif" when gates.Count > 0: gates.Pop(); break;
                }
                gated[i] = gates.Any(gate => gate.Active);
            }
            foreach (Match match in Menu.Matches(source))
            {
                int line = source.AsSpan(0, match.Index).Count('\n');
                int lineStart = match.Index == 0 ? 0 : source.LastIndexOf('\n', match.Index - 1) + 1;
                if (gated[line] || source.AsSpan(lineStart, match.Index - lineStart).TrimStart().StartsWith("//")) continue;
                string argument = match.Groups[1].Value;
                string? menu = argument.StartsWith('"') ? argument[1..^1] : constants.GetValueOrDefault(argument.Split('.')[^1]);
                if (menu != null && !menu.StartsWith("Window/Omni Development/", StringComparison.Ordinal)) continue;
                errors.Add($"{label}: development menu {menu ?? $"<{argument}: not a literal or a const in the same file>"} is registered outside #if {Development}: {path}:{line + 1}");
            }
        }
    }

    internal static bool IsLfs(byte[] data) => data.Length < 1024 && data.AsSpan().StartsWith("version https://git-lfs.github.com/spec/v1"u8);
    private static string? GuidOf(byte[] data) => Regex.Match(Encoding.UTF8.GetString(data), @"^guid: ([0-9a-f]{32})", RegexOptions.Multiline) is { Success: true } match
        ? match.Groups[1].Value : null;
    internal static JsonNode? Parse(byte[] data) => JsonNode.Parse(Encoding.UTF8.GetString(data).TrimStart('\uFEFF'));
    internal static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
    internal static IEnumerable<string> Strings(JsonNode? node) => node is JsonArray values ? values.Select(Text).OfType<string>() : [];
}
