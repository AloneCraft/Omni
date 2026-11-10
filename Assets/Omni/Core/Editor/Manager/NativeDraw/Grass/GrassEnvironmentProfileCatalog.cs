using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using Omni.NativeDraw.Generation;

namespace Omni.Editor.Manager.NativeDraw.Grass
{
    /// <summary>実環境の認定台帳を読み、環境と source の識別を呼び出し側へ渡す。</summary>
    internal static class GrassEnvironmentProfileCatalog
    {
        [DataContract]
        private sealed class Document
        {
            [DataMember(Name = "schema")] public string Schema = null;
            [DataMember(Name = "profiles")] public Entry[] Profiles = null;
        }

        [DataContract]
        private sealed class Entry
        {
            [DataMember(Name = "id")] public string Id = null;
            [DataMember(Name = "editorVersion")] public string EditorVersion = null;
            [DataMember(Name = "editorFullVersion")] public string EditorFullVersion = null;
            [DataMember(Name = "urpVersion")] public string UrpVersion = null;
            [DataMember(Name = "urpContentSha256")] public string UrpContentSha256 = null;
            // bool 型で直接読むと、Mono は文字列や数値も真偽値へ変換する。
            [DataMember(Name = "qualified")] public object Qualified;

            [OnDeserializing]
            private void SetDefaults(StreamingContext context) => Qualified = false;
        }

        internal static IReadOnlyList<GrassEnvironmentSelection.Profile> Load(string path)
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > 1024 * 1024 || (info.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Grass environment profile data is missing, unsafe or too large.");
            var serializer = new DataContractJsonSerializer(typeof(Document), new DataContractJsonSerializerSettings { MaxItemsInObjectGraph = 10000 });
            Document document;
            using (var file = info.OpenRead()) document = (Document)serializer.ReadObject(file);
            if (document == null || document.Schema != "grass-environment-v1" || document.Profiles == null)
                throw new InvalidOperationException("Grass environment profile schema is invalid.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var result = new List<GrassEnvironmentSelection.Profile>();
            foreach (var entry in document.Profiles)
            {
                if (entry == null || string.IsNullOrWhiteSpace(entry.Id) || !ids.Add(entry.Id) ||
                    string.IsNullOrWhiteSpace(entry.EditorVersion) || string.IsNullOrWhiteSpace(entry.EditorFullVersion) ||
                    string.IsNullOrWhiteSpace(entry.UrpVersion) || entry.UrpContentSha256 == null ||
                    entry.UrpContentSha256.Length != 64 || entry.UrpContentSha256.Any(ch =>
                        !((ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f'))))
                    throw new InvalidOperationException("Grass environment profile is incomplete or duplicated.");
                if (!(entry.Qualified is bool qualified))
                    throw new InvalidOperationException("Grass environment profile qualified must be a JSON boolean.");
                var profile = new GrassEnvironmentSelection.Profile { Id = entry.Id, EditorVersion = entry.EditorVersion,
                    EditorFullVersion = entry.EditorFullVersion, UrpVersion = entry.UrpVersion,
                    UrpContentSha256 = entry.UrpContentSha256, Qualified = qualified };
                if (profile.Qualified) GrassEnvironmentSelection.RequireFullEditorVersion(profile, profile.EditorFullVersion);
                result.Add(profile);
            }
            return result.AsReadOnly();
        }
    }
}
