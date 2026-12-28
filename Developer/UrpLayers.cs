using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Omni.Developer;

internal static partial class UrpLayers
{
    internal static readonly (string Prefix, string Kind)[] Kinds = [("Converter", "converter"), ("Shaders/URP", "shaders")];
    internal static readonly JsonSerializerOptions IndentedJson = new()
    {
        WriteIndented = true, IndentSize = 4, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    private const string Marker = ".delete";
    private const string UrpPackageFolder = "Packages/com.unity.render-pipelines.universal/";
    private const string UrpDiskFolder = "Urp/";
    private const string UrpMaterialsPackageFolder = UrpPackageFolder + "Runtime/Materials/";
    private const string UrpMaterialsDiskFolder = "UrpMat/";
    // Asset Store のパス長の上限(150 文字未満)に収めるため、保存先のフォルダー名だけを短くします。manifest の名前とハッシュは元のままです。
    internal static string DiskPath(string path) => ("/" + path)
        .Replace("/" + UrpMaterialsPackageFolder, "/" + UrpMaterialsDiskFolder, StringComparison.Ordinal)
        .Replace("/" + UrpPackageFolder, "/" + UrpDiskFolder, StringComparison.Ordinal)[1..];
    internal static string ManifestPath(string path) => ("/" + path)
        .Replace("/" + UrpMaterialsDiskFolder, "/" + UrpMaterialsPackageFolder, StringComparison.Ordinal)
        .Replace("/" + UrpDiskFolder, "/" + UrpPackageFolder, StringComparison.Ordinal)[1..];

    internal sealed record Layer(string Profile, string Kind, string Mode, string Parent,
        Dictionary<string, byte[]> Files, JsonObject Manifest)
    {
        internal bool IsFull => Mode == "full";
    }

    internal readonly record struct Version(int Major, int Minor, string Urp, int Patch, int Channel, int Revision)
    {
        internal (int Major, int Minor, string Urp) Series => (Major, Minor, Urp);
        internal (int Patch, int Channel, int Revision) Order => (Patch, Channel, Revision);
    }

    [GeneratedRegex(@"\A(?<major>[0-9]{4})\.(?<minor>0|[1-9][0-9]*)\.(?<patch>0|[1-9][0-9]*)(?<channel>[abfp])(?<revision>0|[1-9][0-9]*)-URP(?<urp>(?<urpMajor>0|[1-9][0-9]*)\.(?<urpMinor>0|[1-9][0-9]*)\.(?<urpPatch>0|[1-9][0-9]*)(?:-[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?)\z", RegexOptions.CultureInvariant)]
    private static partial Regex ProfilePattern();

    [GeneratedRegex(@"[<>:""\\|?*\x00-\x1f]|\A(?:CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])(?:\.|\z)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UnsafePath();

    internal static Version ParseVersion(string id)
    {
        Match match = ProfilePattern().Match(id);
        Require(match.Success, $"Invalid URP profile folder: {id}");
        int Number(string group) => int.TryParse(match.Groups[group].Value, out int value)
            ? value : throw new InvalidDataException($"Invalid URP profile version: {id}");
        _ = Number("urpMajor"); _ = Number("urpMinor"); _ = Number("urpPatch");
        return new Version(Number("major"), Number("minor"), match.Groups["urp"].Value,
            Number("patch"), "abfp".IndexOf(match.Groups["channel"].Value[0]), Number("revision"));
    }

    internal static Dictionary<string, Layer>[] ReadLayers(Dictionary<string, byte[]> tree)
    {
        var result = new List<Dictionary<string, Layer>>();
        foreach ((string prefix, string kind) in Kinds)
        {
            var layers = new Dictionary<string, Dictionary<string, byte[]>>(StringComparer.Ordinal);
            foreach ((string path, byte[] data) in tree)
            {
                if (!path.StartsWith(prefix + "/", StringComparison.Ordinal)) continue;
                string tail = path[(prefix.Length + 1)..];
                int slash = tail.IndexOf('/');
                Require(slash > 0 && slash < tail.Length - 1, $"Expected a URP profile folder: {path}");
                string profile = tail[..slash];
                if (!layers.TryGetValue(profile, out var files))
                {
                    _ = ParseVersion(profile);
                    layers.Add(profile, files = new(StringComparer.Ordinal));
                }
                Require(files.TryAdd(ManifestPath(tail[(slash + 1)..]), data), $"Conflicting URP payload path: {path}");
            }
            result.Add(layers.ToDictionary(pair => pair.Key, pair => ReadLayer(pair.Key, kind, pair.Value), StringComparer.Ordinal));
        }
        Require(result[0].Keys.ToHashSet(StringComparer.Ordinal).SetEquals(result[1].Keys),
            "Converter and shader folders must be paired.");
        return result.ToArray();
    }

    private static Layer ReadLayer(string profile, string kind, Dictionary<string, byte[]> files)
    {
        Require(files.Remove("manifest.json", out byte[]? payload), $"Missing {kind} manifest: {profile}; use a generated complete candidate to add a version");
        var manifest = ParseObject(payload!);
        string mode = Text(manifest, "mode");
        string parent = Text(manifest, "parent");
        string parentHash = Text(manifest, "parentResolvedHash");
        string[] deletes = manifest["deletes"]?.AsArray().Select(item => item!.GetValue<string>()).ToArray()
            ?? throw new InvalidDataException($"Invalid {kind} manifest: {profile}");
        Require(manifest["schemaVersion"]?.GetValue<int>() == 1 && Text(manifest, "profileId") == profile &&
            Text(manifest, "kind") == kind && manifest["overrides"] is JsonArray &&
            (mode == "full" && parent.Length == 0 && parentHash.Length == 0 && deletes.Length == 0 ||
             mode == "delta" && parent.Length > 0), $"Invalid {kind} manifest: {profile}");
        return new Layer(profile, kind, mode, parent, files, manifest);
    }

    internal static Dictionary<string, string> Baselines(IEnumerable<string> profiles)
    {
        var sorted = profiles.Select(profile => (Profile: profile, Version: ParseVersion(profile)))
            .OrderBy(item => item.Version.Major).ThenBy(item => item.Version.Minor)
            .ThenBy(item => item.Version.Urp, StringComparer.Ordinal).ThenBy(item => item.Version.Order)
            .ThenBy(item => item.Profile, StringComparer.Ordinal);
        return sorted.GroupBy(item => item.Version.Series)
            .SelectMany(group => group.Select(item => (item.Profile, Base: group.First().Profile)))
            .ToDictionary(item => item.Profile, item => item.Base, StringComparer.Ordinal);
    }

    internal static string[] ProfilesWithMissingParents(Dictionary<string, Layer>[] groups)
    {
        var missing = new HashSet<string>(StringComparer.Ordinal);
        foreach (var layers in groups)
        {
            foreach (Layer start in layers.Values)
            {
                var visited = new HashSet<string>(StringComparer.Ordinal) { start.Profile };
                Layer current = start;
                while (!current.IsFull)
                {
                    Require(visited.Add(current.Parent), $"Cyclic URP inheritance: {start.Profile}");
                    if (!layers.TryGetValue(current.Parent, out Layer? parent))
                    {
                        missing.Add(start.Profile);
                        break;
                    }
                    current = parent;
                }
            }
        }
        return Baselines(missing).Keys.ToArray();
    }

    internal static Dictionary<string, byte[]> Build(Dictionary<string, byte[]> input) => Build(input, null);

    private static Dictionary<string, byte[]> Build(Dictionary<string, byte[]> input, string? standaloneProfile)
    {
        var groups = ReadLayers(input);
        var baselines = standaloneProfile == null ? Baselines(groups[0].Keys) :
            new Dictionary<string, string>(StringComparer.Ordinal) { [standaloneProfile] = standaloneProfile };
        var output = input.Where(pair => !Kinds.Any(kind => pair.Key.StartsWith(kind.Prefix + "/", StringComparison.Ordinal)))
            .ToDictionary(StringComparer.Ordinal);
        for (int index = 0; index < Kinds.Length; index++)
        {
            string prefix = Kinds[index].Prefix;
            var layers = groups[index];
            var expanded = new Dictionary<string, Dictionary<string, byte[]>>(StringComparer.Ordinal);
            var visiting = new HashSet<string>(StringComparer.Ordinal);
            Dictionary<string, byte[]> Expand(string profile)
            {
                if (expanded.TryGetValue(profile, out var cached)) return cached;
                Require(visiting.Add(profile), $"Cyclic URP inheritance: {profile}");
                Layer layer = layers[profile];
                Dictionary<string, byte[]>? parent = null;
                if (!layer.IsFull)
                {
                    Version childVersion = ParseVersion(profile);
                    Version parentVersion = ParseVersion(layer.Parent);
                    Require(childVersion.Series == parentVersion.Series && childVersion.Order.CompareTo(parentVersion.Order) > 0,
                        $"Invalid URP parent: {profile}: {layer.Parent}");
                    parent = Expand(layer.Parent);
                }
                var state = BuildLayer(layer, layer.Files, parent, layer.Parent);
                if (layer.IsFull)
                    foreach (var entry in layer.Manifest["overrides"]!.AsArray())
                        Require(state.Payload.ContainsKey(Text(entry!.AsObject(), "path")),
                            $"Complete {layer.Kind} profile {profile} is missing a file; regenerate it.");
                visiting.Remove(profile);
                return expanded[profile] = state.Resolved;
            }

            foreach ((string profile, string baseline) in baselines)
            {
                Layer layer = layers[profile];
                Dictionary<string, byte[]> complete = Expand(profile);
                Dictionary<string, byte[]>? parent = baseline == profile ? null : Expand(baseline);
                Dictionary<string, byte[]> payload = parent == null ? complete :
                    layer.Parent == baseline ? layer.Files : Rebase(complete, parent, layer.Files);
                var next = BuildLayer(layer, payload, parent, parent == null ? "" : baseline);
                Require(Equivalent(next.Resolved, complete), $"Cannot preserve {layer.Kind} payload while changing its parent: {profile}");
                string directory = $"{prefix}/{profile}/";
                output.Add(directory + "manifest.json", JsonBytes(next.Manifest));
                foreach ((string path, byte[] data) in next.Payload)
                    output.Add(directory + DiskPath(path), data);
            }
        }
        var descriptors = new HashSet<string>(StringComparer.Ordinal);
        foreach ((string path, JsonObject descriptor) in Compatibility(input))
        {
            string id = Text(descriptor, "profileId");
            string primary = BaseId(id);
            _ = ParseVersion(primary);
            Require(path == $"Compatibility/{id}.json", $"Compatibility profile ID does not match its filename: {path}");
            if (!baselines.ContainsKey(primary))
            {
                output.Remove(path);
                continue;
            }
            descriptors.Add(primary);
            bool changed = false;
            foreach ((string prefix, string kind) in Kinds)
            {
                string expected = $"{prefix}/{primary}/manifest.json";
                Require(Text(descriptor, kind + "Manifest") == expected, $"Unexpected URP manifest reference: {path}");
                string hash = Text(ParseObject(output[expected]), "resolvedHash");
                string field = kind + "ResolvedHash";
                if (Text(descriptor, field) == hash) continue;
                descriptor[field] = hash;
                changed = true;
            }
            if (changed) output[path] = JsonBytes(descriptor);
        }
        Require(descriptors.SetEquals(baselines.Keys), "Missing compatibility records.");
        return output;
    }

    private static (JsonObject Manifest, Dictionary<string, byte[]> Payload, Dictionary<string, byte[]> Resolved) BuildLayer(
        Layer layer, Dictionary<string, byte[]> files, Dictionary<string, byte[]>? parent, string parentId)
    {
        ValidatePaths(files.Keys);
        var markers = files.Where(pair => pair.Key.EndsWith(Marker, StringComparison.OrdinalIgnoreCase)).ToDictionary(StringComparer.Ordinal);
        Require(parent != null || markers.Count == 0, $"URP base contains deletion markers: {layer.Profile}");
        string[] deleted = parent == null ? [] : Deletions(parent, files).Order(StringComparer.Ordinal).ToArray();
        var overrides = files.Where(pair => !markers.ContainsKey(pair.Key) &&
            (parent == null || !parent.TryGetValue(pair.Key, out byte[]? previous) || !pair.Value.AsSpan().SequenceEqual(previous)))
            .ToDictionary(StringComparer.Ordinal);
        var resolved = parent == null ? new Dictionary<string, byte[]>(StringComparer.Ordinal) : new(parent, StringComparer.Ordinal);
        foreach (string path in deleted) resolved.Remove(path);
        foreach ((string path, byte[] data) in overrides) resolved[path] = data;
        ValidatePaths(resolved.Keys);
        var manifest = new JsonObject
        {
            ["schemaVersion"] = 1, ["profileId"] = layer.Profile, ["kind"] = layer.Kind,
            ["mode"] = parent == null ? "full" : "delta", ["parent"] = parentId,
            ["parentResolvedHash"] = parent == null ? "" : Hash(parent),
            ["overrides"] = JsonSerializer.SerializeToNode(overrides.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new { path = pair.Key, hash = Digest(pair.Value) })),
            ["deletes"] = JsonSerializer.SerializeToNode(deleted), ["resolvedHash"] = Hash(resolved)
        };
        foreach ((string path, byte[] data) in markers) overrides.Add(path, data);
        return (manifest, overrides, resolved);
    }

    private static Dictionary<string, byte[]> Rebase(Dictionary<string, byte[]> complete, Dictionary<string, byte[]> parent,
        Dictionary<string, byte[]> previous)
    {
        var payload = new Dictionary<string, byte[]>(complete, StringComparer.Ordinal);
        foreach (var marker in previous.Where(pair => pair.Key.EndsWith(Marker, StringComparison.Ordinal)))
        {
            string target = marker.Key[..^Marker.Length];
            var visible = parent.Keys.Where(path => SameOrChild(path, target) || path == target + ".meta").ToArray();
            if (visible.Length > 0 && !visible.Any(complete.ContainsKey)) payload.Add(marker.Key, marker.Value);
        }
        HashSet<string> removed = Deletions(parent, payload);
        var missing = parent.Keys.Where(path => !complete.ContainsKey(path) && !removed.Contains(path)).ToHashSet(StringComparer.Ordinal);
        foreach (string path in missing.Order(StringComparer.Ordinal))
        {
            if (removed.Contains(path)) continue;
            payload.Add(path + Marker, []);
            if (missing.Contains(path + ".meta")) removed.Add(path + ".meta");
        }
        return payload;
    }

    private static HashSet<string> Deletions(Dictionary<string, byte[]> parent, Dictionary<string, byte[]> files)
    {
        var all = new HashSet<string>(StringComparer.Ordinal);
        foreach ((string marker, byte[] data) in files.Where(pair => pair.Key.EndsWith(Marker, StringComparison.OrdinalIgnoreCase)))
        {
            string target = marker[..^Marker.Length];
            Require(data.Length == 0 && marker.EndsWith(Marker, StringComparison.Ordinal) && target.Length > 0 && !target.EndsWith('/'),
                $"Invalid URP deletion marker: {marker}");
            var removed = parent.Keys.Where(path => SameOrChild(path, target)).ToHashSet(StringComparer.Ordinal);
            Require(removed.Count > 0, $"URP deletion marker has no parent target: {marker}");
            var sidecars = removed.Append(target).Select(path => path + ".meta").Where(parent.ContainsKey).ToArray();
            removed.UnionWith(sidecars);
            Require(!all.Overlaps(removed) && !files.Keys.Any(path => path != marker && (removed.Contains(path) || SameOrChild(path, target))),
                $"Conflicting URP deletion: {marker}");
            all.UnionWith(removed);
        }
        return all;
    }

    private static void ValidatePaths(IEnumerable<string> paths)
    {
        var nodes = new Dictionary<string, (string Path, bool File)>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in paths)
        {
            string[] parts = path.Split('/');
            Require(!string.Equals(path, "manifest.json", StringComparison.OrdinalIgnoreCase) &&
                !parts.Any(part => part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') || UnsafePath().IsMatch(part)),
                $"Invalid URP payload path: {path}");
            for (int count = 1; count <= parts.Length; count++)
            {
                string name = string.Join('/', parts.Take(count));
                var node = (name, count == parts.Length);
                Require(!nodes.TryGetValue(name, out var previous) || previous == node, $"Conflicting URP payload path: {name}");
                nodes[name] = node;
            }
        }
    }

    internal static void ValidateCanonical(Dictionary<string, byte[]> tree)
    {
        Require(ReadLayers(tree)[0].Count > 0, "Core distribution has no URP profiles");
        CompareCanonical(tree, Build(tree));
    }

    internal static string CompleteCandidate(Dictionary<string, byte[]> tree)
    {
        var layers = ReadLayers(tree);
        Require(layers[0].Count == 1 && layers.All(group => group.Values.All(layer => layer.IsFull)),
            "A complete candidate must contain exactly one complete Unity/URP folder pair");
        string profile = layers[0].Keys.Single();
        CompareCanonical(tree, Build(tree, profile));
        return profile;
    }

    private static void CompareCanonical(Dictionary<string, byte[]> tree, Dictionary<string, byte[]> expected)
    {
        foreach (string path in tree.Keys.Union(expected.Keys).Order(StringComparer.Ordinal))
        {
            if (tree.TryGetValue(path, out byte[]? left) && expected.TryGetValue(path, out byte[]? right))
            {
                if (left.AsSpan().SequenceEqual(right)) continue;
                if (path.EndsWith("/manifest.json", StringComparison.Ordinal) &&
                    JsonNode.DeepEquals(ManifestOrdered(left), ManifestOrdered(right))) continue;
            }
            throw new InvalidDataException($"URP distribution layer is not up to date: {path}");
        }
    }

    private static JsonObject ManifestOrdered(byte[] payload)
    {
        var document = ParseObject(payload);
        document["overrides"] = new JsonArray(document["overrides"]!.AsArray()
            .OrderBy(entry => Text(entry!.AsObject(), "path"), StringComparer.Ordinal)
            .Select(entry => entry!.DeepClone()).ToArray());
        document["deletes"] = JsonSerializer.SerializeToNode(document["deletes"]!.AsArray()
            .Select(entry => entry!.GetValue<string>()).Order(StringComparer.Ordinal));
        return document;
    }

    internal static IEnumerable<(string Path, JsonObject Data)> Compatibility(Dictionary<string, byte[]> files) =>
        files.Where(pair => pair.Key.StartsWith("Compatibility/", StringComparison.Ordinal) && pair.Key.EndsWith(".json", StringComparison.Ordinal))
            .Select(pair => (pair.Key, ParseObject(pair.Value)));

    internal static string BaseId(string id) => id.Split('@', 2)[0];
    internal static string Text(JsonObject value, string key) =>
        value[key]?.GetValue<string>() ?? throw new InvalidDataException($"Missing {key}.");
    private static JsonObject ParseObject(byte[] bytes) => JsonNode.Parse(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'))?.AsObject()
        ?? throw new InvalidDataException("Invalid URP profile JSON.");
    private static bool SameOrChild(string path, string target) =>
        path == target || path.StartsWith(target + "/", StringComparison.Ordinal);
    internal static byte[] JsonBytes<T>(T value) => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, IndentedJson) + "\n");
    internal static string Digest(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    internal static string Hash(Dictionary<string, byte[]> tree)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach ((string path, byte[] data) in tree.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(path + "\0"));
            hash.AppendData(SHA256.HashData(data));
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
    internal static bool Equivalent(Dictionary<string, byte[]> left, Dictionary<string, byte[]> right) =>
        left.Count == right.Count && left.All(pair => right.TryGetValue(pair.Key, out byte[]? data) && pair.Value.AsSpan().SequenceEqual(data));

    internal static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }
}
