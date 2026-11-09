using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace Omni.Editor.Manager.NativeDraw.Grass
{
    /// <summary>配布データの source fingerprint を読み、環境の受入とは別に検査する。</summary>
    internal static class GrassSourceProfileCatalog
    {
        [DataContract]
        private sealed class Document
        {
            [DataMember(Name = "schema")] public string Schema;
            [DataMember(Name = "profiles")] public Dictionary<string, Dictionary<string, string>> Profiles;
        }

        internal static IReadOnlyDictionary<string, string> Load(string path, string profileId)
        {
            if (string.IsNullOrWhiteSpace(profileId)) throw new ArgumentException("Grass source profile is required.");
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > 1024 * 1024) throw new InvalidOperationException("Grass profile data is missing or too large.");
            var serializer = new DataContractJsonSerializer(typeof(Document), new DataContractJsonSerializerSettings {
                UseSimpleDictionaryFormat = true, MaxItemsInObjectGraph = 10000
            });
            Document document;
            using (var file = info.OpenRead()) document = (Document)serializer.ReadObject(file);
            if (document == null || document.Schema != "grass-native-source-v1" || document.Profiles == null ||
                !document.Profiles.TryGetValue(profileId, out var entries) || entries == null || entries.Count == 0)
                throw new InvalidOperationException("Grass source profile is missing or has an unsupported schema.");
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var entry in entries)
            {
                string key = entry.Key;
                if (string.IsNullOrEmpty(key) || key.Contains('\\') || key.Contains(':') ||
                    !(key.StartsWith("Scripts/", StringComparison.Ordinal) || key.StartsWith("Shaders/", StringComparison.Ordinal)) ||
                    key.Split('/').Any(part => part.Length == 0 || part == "." || part == "..") ||
                    entry.Value == null || entry.Value.Length != 64 ||
                    entry.Value.Any(ch => !((ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f'))))
                    throw new InvalidOperationException("Grass source profile contains an unsafe path or invalid SHA-256.");
                result.Add(key, entry.Value);
            }
            return result;
        }
    }
}
