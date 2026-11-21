using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Omni.VersionedConversion
{
    [Serializable]
    public sealed class UrpProfileManifest
    {
        [Serializable]
        public sealed class Override
        {
            public string path;
            public string hash;
        }

        public int schemaVersion;
        public string profileId;
        public string kind;
        public string mode;
        public string parent;
        public string parentResolvedHash;
        public Override[] overrides;
        public string[] deletes;
        public string resolvedHash;
    }

    public sealed class ResolvedUrpProfileFiles
    {
        private readonly SortedDictionary<string, byte[]> files;

        internal ResolvedUrpProfileFiles(SortedDictionary<string, byte[]> files, string hash)
        {
            this.files = files;
            Hash = hash;
        }

        public string Hash { get; }
        public IEnumerable<string> Paths => files.Keys;
        public byte[] ReadFile(string path) => (byte[])files[path].Clone();
    }

    public static class UrpProfileManifestResolver
    {
        private static readonly Regex UnsafePath = new Regex(
            @"[<>:""\\|?*\x00-\x1f]|(?:^|/)(?:CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])(?:[./]|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static ResolvedUrpProfileFiles Resolve(string kind, string id,
            Func<string, string, UrpProfileManifest> readManifest, Func<string, string, string, byte[]> readOverride)
        {
            if (kind != "converter" && kind != "shaders") throw new ArgumentException("Unknown profile kind.", nameof(kind));
            var chain = new Stack<UrpProfileManifest>();
            var visited = new HashSet<string>(StringComparer.Ordinal);
            string current = id;
            while (true)
            {
                if (!UrpProfileVersion.TryParseId(current, out _, out _) || !visited.Add(current))
                    throw new InvalidDataException("Invalid or cyclic profile parent: " + current);
                UrpProfileManifest layer = readManifest(kind, current);
                if (layer == null || layer.schemaVersion != 1 || layer.profileId != current || layer.kind != kind ||
                    layer.overrides == null || layer.deletes == null || !IsSha256(layer.resolvedHash))
                    throw new InvalidDataException("Missing or invalid manifest: " + current);
                chain.Push(layer);
                if (layer.mode == "full" && string.IsNullOrEmpty(layer.parent) &&
                    string.IsNullOrEmpty(layer.parentResolvedHash) && layer.deletes.Length == 0)
                    break;
                if (layer.mode != "delta" || !IsSha256(layer.parentResolvedHash))
                    throw new InvalidDataException("Invalid inheritance fields: " + current);
                current = layer.parent;
            }

            var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
            string hash = null;
            while (chain.Count > 0)
            {
                UrpProfileManifest layer = chain.Pop();
                if (layer.mode == "delta" && !HashesMatch(hash, layer.parentResolvedHash))
                    throw new InvalidDataException("Parent hash changed: " + layer.profileId);
                ApplyLayer(layer, files, readOverride);
                hash = ComputeHash(files);
                if (!HashesMatch(hash, layer.resolvedHash))
                    throw new InvalidDataException("Resolved hash mismatch: " + layer.profileId);
            }
            return new ResolvedUrpProfileFiles(files, hash);
        }

        private static void ApplyLayer(UrpProfileManifest layer, SortedDictionary<string, byte[]> files,
            Func<string, string, string, byte[]> readOverride)
        {
            var edited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in layer.deletes)
            {
                ValidatePath(path);
                if (!edited.Add(path) || !files.Remove(path))
                    throw new InvalidDataException("Duplicate or missing deletion: " + path);
            }
            foreach (UrpProfileManifest.Override entry in layer.overrides)
            {
                if (entry == null) throw new InvalidDataException("Missing override record.");
                ValidatePath(entry.path);
                if (!edited.Add(entry.path) || !IsSha256(entry.hash))
                    throw new InvalidDataException("Conflicting or invalid override: " + entry.path);
                byte[] data = readOverride(layer.kind, layer.profileId, entry.path);
                if (data == null || !HashesMatch(FileHash(data), entry.hash))
                    throw new InvalidDataException("Missing or corrupt payload: " + entry.path);
                files[entry.path] = (byte[])data.Clone();
            }
            ValidateTree(files.Keys);
        }

        // 同名ファイルだけでなく、大文字小文字の異なる親ディレクトリとファイル・ディレクトリの衝突も拒否します。
        private static void ValidateTree(IEnumerable<string> paths)
        {
            var nodes = new Dictionary<string, (string path, bool file)>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in paths)
            {
                string node = path;
                bool file = true;
                while (true)
                {
                    if (nodes.TryGetValue(node, out var old))
                    {
                        if (old.path != node || old.file || file)
                            throw new InvalidDataException("Conflicting file or directory: " + node);
                        break;
                    }
                    nodes.Add(node, (node, file));
                    int slash = node.LastIndexOf('/');
                    if (slash < 0) break;
                    node = node.Substring(0, slash);
                    file = false;
                }
            }
        }

        internal static void ValidatePath(string path)
        {
            if (string.IsNullOrEmpty(path) || UnsafePath.IsMatch(path))
                throw new InvalidDataException("Unsafe relative payload path: " + path);
            foreach (string part in path.Split('/'))
            {
                if (part.Length == 0 || part.EndsWith(".", StringComparison.Ordinal) || part.EndsWith(" ", StringComparison.Ordinal))
                    throw new InvalidDataException("Unsafe relative payload path: " + path);
            }
            if (string.Equals(path, "manifest.json", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The manifest is outside the payload hash.");
        }

        // SHA-256 of the ordinally sorted UTF-8 paths, each followed by NUL and its raw 32-byte SHA-256.
        public static string ComputeHash(IEnumerable<KeyValuePair<string, byte[]>> payload)
        {
            var sorted = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var entry in payload) sorted.Add(entry.Key, entry.Value);
            using (var digest = SHA256.Create())
            using (var fileDigest = SHA256.Create())
            {
                foreach (var entry in sorted)
                {
                    byte[] path = Encoding.UTF8.GetBytes(entry.Key + "\0");
                    byte[] hash = fileDigest.ComputeHash(entry.Value);
                    digest.TransformBlock(path, 0, path.Length, null, 0);
                    digest.TransformBlock(hash, 0, hash.Length, null, 0);
                }
                digest.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                return Hex(digest.Hash);
            }
        }

        public static string FileHash(byte[] data)
        {
            using (var digest = SHA256.Create()) return Hex(digest.ComputeHash(data));
        }

        private static string Hex(byte[] bytes) => BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
        internal static bool IsSha256(string value) => value != null && value.Length == 64 && Regex.IsMatch(value, "\\A[0-9a-fA-F]+\\z");
        internal static bool HashesMatch(string left, string right) =>
            left != null && right != null && string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }
}
