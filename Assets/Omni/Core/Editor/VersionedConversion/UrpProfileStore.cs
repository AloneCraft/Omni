using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Omni.VersionedConversion
{
    /// <summary>インポート対象外の版別ファイルを、Unityの資産登録を行わずに読み取ります。</summary>
    public sealed class UrpProfileStore
    {
        private readonly string root;

        public UrpProfileStore(string root)
        {
            this.root = PackageContentDigest.ToLongPath(Path.GetFullPath(root));
        }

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
                (_, profileId, path) => File.ReadAllBytes(GetPath(prefix + profileId + "/" + path)));
        }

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
