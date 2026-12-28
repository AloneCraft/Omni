using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Omni.VersionedConversion
{
    /// <summary>インポート対象外の版別ファイルを、Unityの資産登録を行わずに読み取ります。</summary>
    public sealed class UrpProfileStore
    {
        private const string UrpPackageFolder = "/Packages/com.unity.render-pipelines.universal/";
        private const string UrpDiskFolder = "/Urp/";
        private const string UrpMaterialsPackageFolder = UrpPackageFolder + "Runtime/Materials/";
        private const string UrpMaterialsDiskFolder = "/UrpMat/";
        private readonly string root;

        public UrpProfileStore(string root)
        {
            this.root = PackageContentDigest.ToLongPath(Path.GetFullPath(root));
        }

        /// <summary>保存先だけで使う短い名前です。Asset Store のパス長の上限（150 文字未満）に収めます。manifest の名前とハッシュは元のままです。</summary>
        public static string ToDiskPath(string path) =>
            ("/" + path).Replace(UrpMaterialsPackageFolder, UrpMaterialsDiskFolder, StringComparison.Ordinal)
                .Replace(UrpPackageFolder, UrpDiskFolder, StringComparison.Ordinal).Substring(1);

        private static string ToManifestPath(string path) =>
            ("/" + path).Replace(UrpMaterialsDiskFolder, UrpMaterialsPackageFolder, StringComparison.Ordinal)
                .Replace(UrpDiskFolder, UrpPackageFolder, StringComparison.Ordinal).Substring(1);

        public IEnumerable<UrpProfileSelection.Candidate> ReadCandidates()
        {
            string directory = GetPath("Compatibility");
            if (!Directory.Exists(directory)) yield break;
            foreach (string file in Directory.EnumerateFiles(directory, "*.json", SearchOption.TopDirectoryOnly))
                yield return ReadCandidate(Path.GetFileNameWithoutExtension(file));
        }

        public UrpProfileSelection.Candidate ReadCandidate(string id)
        {
            var candidate = new UrpProfileSelection.Candidate();
            try
            {
                if (!UrpProfileVersion.TryParseId(id, out _, out _))
                    throw new InvalidDataException("Invalid compatibility profile ID: " + id);
                candidate.Profile = ReadJson<UrpProfileCompatibility>("Compatibility/" + id + ".json");
                if (candidate.Profile.profileId != id)
                    throw new InvalidDataException("Compatibility record does not match filename: " + id);
                candidate.ResolvedConverterHash = Resolve(candidate.Profile.converterManifest, "converter").Hash;
                candidate.ResolvedShadersHash = Resolve(candidate.Profile.shadersManifest, "shaders").Hash;
            }
            catch (Exception error) when (error is IOException || error is InvalidDataException ||
                error is UnauthorizedAccessException || error is ArgumentException)
            {
                candidate.IntegrityError = error.Message;
            }
            return candidate;
        }

        public ResolvedUrpProfileFiles Resolve(string manifest, string kind)
        {
            string prefix = Prefix(kind);
            const string suffix = "/manifest.json";
            if (manifest == null || !manifest.StartsWith(prefix, StringComparison.Ordinal) ||
                !manifest.EndsWith(suffix, StringComparison.Ordinal) || manifest.Length <= prefix.Length + suffix.Length)
                throw new InvalidDataException("Invalid manifest reference: " + manifest);
            string id = manifest.Substring(prefix.Length, manifest.Length - prefix.Length - suffix.Length);
            return UrpProfileManifestResolver.Resolve(kind, id,
                (_, profileId) => ReadJson<UrpProfileManifest>(prefix + profileId + suffix),
                (_, profileId, path) => File.ReadAllBytes(GetPath(prefix + profileId + "/" + ToDiskPath(path))));
        }

        /// <summary>Checks the physical distribution layer against its manifest and the shared baseline.</summary>
        internal void ValidateDistributionLayer(string reference, string kind, string profileId)
        {
            string id = profileId.Split('@')[0];
            string baseline = GetDistributionBaseline(id);
            string folder = Prefix(kind) + id + "/";
            if (reference != folder + "manifest.json")
                throw new InvalidDataException("Unexpected URP distribution manifest: " + reference);

            var manifest = ReadJson<UrpProfileManifest>(reference);
            bool isBaseline = id == baseline;
            if (manifest.mode != (isBaseline ? "full" : "delta") ||
                !string.Equals(manifest.parent ?? "", isBaseline ? "" : baseline, StringComparison.Ordinal))
                throw new InvalidDataException("Invalid URP distribution ancestry: " + reference);

            string rootPath = GetPath(folder.TrimEnd('/'));
            var diskPaths = Directory.EnumerateFiles(rootPath, "*", SearchOption.AllDirectories)
                .Select(path => path.Substring(rootPath.Length + 1).Replace('\\', '/'))
                .Where(path => path != "manifest.json")
                .ToArray();
            var files = diskPaths.Select(ToManifestPath).ToHashSet(StringComparer.Ordinal);
            if (!files.Select(ToDiskPath).ToHashSet(StringComparer.Ordinal).SetEquals(diskPaths))
                throw new InvalidDataException("URP distribution uses an unshortened folder: " + reference);
            var markers = files.Where(path => path.EndsWith(".delete", StringComparison.OrdinalIgnoreCase)).ToArray();
            var ordinary = files.Except(markers, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
            if (!ordinary.SetEquals(manifest.overrides.Select(entry => entry.path)))
                throw new InvalidDataException("URP distribution files differ from manifest: " + reference);
            if (isBaseline)
            {
                if (markers.Length != 0)
                    throw new InvalidDataException("URP baseline contains deletion markers: " + reference);
                return;
            }

            var parent = Resolve(Prefix(kind) + baseline + "/manifest.json", kind);
            var parentPaths = parent.Paths.ToHashSet(StringComparer.Ordinal);
            foreach (var entry in manifest.overrides)
            {
                if (parentPaths.Contains(entry.path) &&
                    UrpProfileManifestResolver.HashesMatch(entry.hash,
                        UrpProfileManifestResolver.FileHash(parent.ReadFile(entry.path))))
                    throw new InvalidDataException("Redundant URP distribution override: " + entry.path);
            }
            var deletions = new HashSet<string>(StringComparer.Ordinal);
            foreach (string marker in markers)
            {
                string target = marker.Substring(0, marker.Length - ".delete".Length);
                if (target.Length == 0 || target.EndsWith("/", StringComparison.Ordinal) ||
                    !marker.EndsWith(".delete", StringComparison.Ordinal) ||
                    new FileInfo(GetPath(folder + ToDiskPath(marker))).Length != 0)
                    throw new InvalidDataException("Invalid URP deletion marker: " + marker);
                var matched = parentPaths.Where(path => IsAtOrBelow(path, target)).ToArray();
                if (matched.Length == 0)
                    throw new InvalidDataException("URP deletion marker has no parent target: " + marker);
                var removed = matched.Concat(matched.Select(path => path + ".meta"))
                    .Append(target + ".meta").Where(parentPaths.Contains).ToHashSet(StringComparer.Ordinal);
                if (deletions.Overlaps(removed) ||
                    files.Any(path => path != marker && (removed.Contains(path) || IsAtOrBelow(path, target))))
                    throw new InvalidDataException("Conflicting URP deletion: " + marker);
                deletions.UnionWith(removed);
            }
            if (!deletions.SetEquals(manifest.deletes))
                throw new InvalidDataException("URP deletion markers differ from manifest: " + reference);
        }

        internal void ValidateDistributionInventory(IEnumerable<string> profileIds)
        {
            var recorded = profileIds.Select(profile => profile.Split('@')[0]).ToHashSet(StringComparer.Ordinal);
            var converters = DistributionFolders("converter").ToHashSet(StringComparer.Ordinal);
            var shaders = DistributionFolders("shaders").ToHashSet(StringComparer.Ordinal);
            if (recorded.Count == 0 || !recorded.SetEquals(converters) || !recorded.SetEquals(shaders))
                throw new InvalidDataException("URP converter, shader and compatibility profiles must be paired.");
        }

        private IEnumerable<string> DistributionFolders(string kind)
        {
            string directory = GetPath(Prefix(kind).TrimEnd('/'));
            if (Directory.EnumerateFiles(directory).Any())
                throw new InvalidDataException("URP layers must be organized in profile folders: " + kind);
            foreach (string folder in Directory.EnumerateDirectories(directory))
            {
                RejectReparsePoint(folder);
                string profile = Path.GetFileName(folder);
                if (profile.Contains("@") || !UrpProfileVersion.TryParseId(profile, out _, out _))
                    throw new InvalidDataException("Invalid URP distribution folder: " + profile);
                yield return profile;
            }
        }

        private string GetDistributionBaseline(string profile)
        {
            if (!UrpProfileVersion.TryParseId(profile, out var version, out _))
                throw new InvalidDataException("Invalid URP distribution profile: " + profile);
            string urp = profile.Substring(profile.IndexOf("-URP", StringComparison.Ordinal));
            string oldest = profile;
            foreach (string candidate in DistributionFolders("converter"))
            {
                UrpProfileVersion.TryParseId(candidate, out var other, out _);
                if (version.SameSeries(other) && candidate.Substring(candidate.IndexOf("-URP", StringComparison.Ordinal)) == urp &&
                    version.IsNewer(other))
                {
                    oldest = candidate;
                    version = other;
                }
            }
            return oldest;
        }

        private static bool IsAtOrBelow(string path, string target) =>
            path == target || path.StartsWith(target + "/", StringComparison.Ordinal);

        private T ReadJson<T>(string path) where T : class
        {
            T value = JsonUtility.FromJson<T>(File.ReadAllText(GetPath(path)));
            return value ?? throw new InvalidDataException("Empty manifest: " + path);
        }

        private string GetPath(string relative)
        {
            UrpProfileManifestResolver.ValidatePath(relative);
            string path = root;
            RejectReparsePoint(path);
            foreach (string component in relative.Split('/'))
            {
                path = Path.Combine(path, component);
                RejectReparsePoint(path);
            }
            return path;
        }

        private static void RejectReparsePoint(string path)
        {
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Profile path is a reparse point: " + path);
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }

        private static string Prefix(string kind)
        {
            switch (kind)
            {
                case "converter": return "Converter/";
                case "shaders": return "Shaders/URP/";
                default: throw new ArgumentException("Unknown profile kind.", nameof(kind));
            }
        }
    }
}
