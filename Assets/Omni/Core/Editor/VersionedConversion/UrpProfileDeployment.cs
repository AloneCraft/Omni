using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Omni.VersionedConversion
{
    // AssetDatabaseや切替対象のアセンブリから独立した、展開前後の永続記録です。
    internal sealed class UrpProfileDeployment
    {
        internal const string ConverterRoot = "Assets/OmniActiveShaderConverter/Editor/";
        internal const string ConverterAssembly = "Omni.ActiveShaderConverter";
        internal const string RecoveryRoot = "ProjectSettings/Omni/UrpProfileActivation~";
        private const string RadialRoot = "Assets/Radial/";
        private const string UrpPackage = "com.unity.render-pipelines.universal/";
        private const string CorePackage = "com.unity.render-pipelines.core/";

        [Serializable]
        internal sealed class FileState
        {
            public string path;
            public string hash;
        }

        [Serializable]
        internal sealed class Change
        {
            public string path;
            public string before;
            public string after;
            public bool Modified => !SameHash(before, after);
        }

        [Serializable]
        internal sealed class Journal
        {
            public string id;
            public string previousProfile;
            public string previousAssemblyMvid;
            public string nextProfile;
            public string previousConverterProfile;
            public string nextConverterProfile;
            public FileState[] previousFiles;
            public FileState[] nextFiles;
            public Change[] changes;
            public ShaderIdentity[] shaderIdentities;
        }

        [Serializable]
        internal sealed class ShaderIdentity
        {
            public string path;
            public string name;
            public string guid;
            public long localId;
        }

        [Serializable]
        internal sealed class State
        {
            public string activeProfile;
            public string activeConverterProfile;
            public string activeAssemblyMvid;
            public FileState[] activeFiles = Array.Empty<FileState>();
            public string previousJournal;
            public string pendingJournal;
            public string phase;
            public bool reverting;
            public bool manual;

            internal string ConverterProfile => ConverterProfileFor(activeConverterProfile, activeProfile, activeFiles);
        }

        private readonly string root;
        private readonly string data;

        internal UrpProfileDeployment(string projectRoot)
        {
            root = Path.GetFullPath(projectRoot);
            data = SafePath(root, RecoveryRoot);
        }

        internal State ReadState()
        {
            string path = SafePath(data, "state.json");
            return File.Exists(path) ? ReadJson<State>(path) : new State();
        }

        internal void SaveState(State state) => WriteFile(SafePath(data, "state.json"),
            System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(state)));

        internal Journal LoadJournal(string id)
        {
            Journal journal = ReadJson<Journal>(SafePath(JournalDirectory(id), "journal.json"));
            if (journal.id != id || journal.changes == null || journal.previousFiles == null || journal.nextFiles == null)
                throw new InvalidDataException("Invalid profile recovery journal.");
            return journal;
        }

        internal IDisposable AcquireLock()
        {
            Directory.CreateDirectory(data);
            return new FileStream(SafePath(data, "writer.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }

        internal Journal Prepare(State state, string profileId, ResolvedUrpProfileFiles converter,
            ResolvedUrpProfileFiles shaders, Action<string, byte[], byte[]> validateChange,
            List<ShaderIdentity> shaderIdentities)
        {
            if (!string.IsNullOrEmpty(state.pendingJournal))
                throw new InvalidOperationException("A profile transition is already pending.");
            if (!UrpProfileVersion.TryParseId(profileId, out _, out _))
                throw new InvalidDataException("Invalid profile ID: " + profileId);

            var target = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            if (converter != null)
            {
                foreach (string path in converter.Paths) target.Add(ConverterRoot + path, converter.ReadFile(path));
                ValidateConverterLayout(target);
            }
            else
            {
                foreach (FileState file in state.activeFiles.Where(file => IsConverterFile(file.path)))
                {
                    byte[] bytes = ReadIfPresent(SafePath(root, file.path));
                    if (bytes == null || !SameHash(file.hash, Hash(bytes)))
                        throw new InvalidDataException("Active file was changed outside the deployment: " + file.path);
                    target.Add(file.path, bytes);
                }
            }
            foreach (string path in shaders.Paths) target.Add(RadialRoot + path, shaders.ReadFile(path));
            if (!shaders.Paths.Any()) throw new InvalidDataException("No Shader payload was supplied.");
            foreach (string path in target.Keys)
            {
                ValidateDestination(path);
                if (!target.ContainsKey(path.EndsWith(".meta", StringComparison.Ordinal) ? AssetPath(path) : path + ".meta"))
                    throw new InvalidDataException("Asset and metadata must be deployed together: " + path);
            }

            var owned = state.activeFiles.ToDictionary(f => f.path, StringComparer.OrdinalIgnoreCase);
            CheckUnownedConverterFiles(owned);
            var all = target.Keys.Concat(owned.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(path => path, StringComparer.Ordinal).ToArray();
            var journal = new Journal
            {
                id = Guid.NewGuid().ToString("N"), previousProfile = state.activeProfile,
                previousAssemblyMvid = state.activeAssemblyMvid,
                nextProfile = profileId, previousFiles = state.activeFiles,
                previousConverterProfile = state.ConverterProfile,
                nextConverterProfile = converter == null ? state.ConverterProfile : profileId
            };
            string directory = JournalDirectory(journal.id);
            var changes = new List<Change>(all.Length);
            var nextFiles = new List<FileState>(target.Count);
            foreach (string path in all)
            {
                ValidateDestination(path);
                byte[] before = ReadIfPresent(SafePath(root, path));
                target.TryGetValue(path, out byte[] after);
                string beforeHash = Hash(before);
                string afterHash = Hash(after);
                if (owned.TryGetValue(path, out FileState expected))
                {
                    if (expected.path != path || !SameHash(expected.hash, beforeHash))
                        throw new InvalidDataException("Active file was changed outside the deployment: " + path);
                }
                // Assets/Radial にあるのは作り直せる写しなので、違っていても、下で控えを取って同梱の写しに入れ替えます。
                else if (before != null && !SameHash(beforeHash, afterHash) && IsConverterFile(path))
                {
                    throw new InvalidDataException("Existing asset must be adopted without overwriting differing contents: " + path);
                }

                validateChange(path, before, after);
                var change = new Change { path = path, before = beforeHash, after = afterHash };
                if (change.Modified)
                {
                    if (before != null) WriteFile(BackupPath(directory, changes.Count, false), before);
                    if (after != null) WriteFile(BackupPath(directory, changes.Count, true), after);
                }
                changes.Add(change);
                if (after != null) nextFiles.Add(new FileState { path = path, hash = afterHash });
            }
            journal.changes = changes.ToArray();
            journal.nextFiles = nextFiles.ToArray();
            journal.shaderIdentities = shaderIdentities.ToArray();
            if (profileId == state.activeProfile && journal.nextConverterProfile == state.ConverterProfile &&
                !changes.Any(change => change.Modified))
                return null;
            WriteFile(SafePath(directory, "journal.json"), System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(journal)));
            return journal;
        }

        /// <summary>切り替えの前後で GUID が変わる Shader です。前の GUID を使う参照は切れます。</summary>
        internal HashSet<string> ShadersWithChangedGuid(Journal journal)
        {
            string directory = JournalDirectory(journal.id);
            var result = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < journal.changes.Length; i++)
            {
                Change change = journal.changes[i];
                string asset = AssetPath(change.path);
                if (change.Modified && asset != change.path && IsShader(asset) &&
                    !string.IsNullOrEmpty(change.before) && !string.IsNullOrEmpty(change.after) &&
                    FindGuid(File.ReadAllBytes(BackupPath(directory, i, false))) !=
                    FindGuid(File.ReadAllBytes(BackupPath(directory, i, true))))
                    result.Add(asset);
            }
            return result;
        }

        internal static bool IsShader(string path) =>
            path.EndsWith(".shader", StringComparison.Ordinal) || path.EndsWith(".shadergraph", StringComparison.Ordinal);

        internal static string FindGuid(byte[] meta)
        {
            Match match = Regex.Match(System.Text.Encoding.UTF8.GetString(meta), @"(?m)^guid: ([0-9a-fA-F]{32})[ \t]*\r?$");
            return match.Success ? match.Groups[1].Value.ToLowerInvariant() : null;
        }

        internal static bool IsConverterFile(string path) => path.StartsWith(ConverterRoot, StringComparison.Ordinal);

        internal static string ConverterProfileFor(string recorded, string shaderProfile, FileState[] files) =>
            string.IsNullOrEmpty(recorded) && files.Any(file => IsConverterFile(file.path)) ? shaderProfile : recorded;

        internal void WriteFiles(Journal journal, bool forward)
        {
            string directory = JournalDirectory(journal.id);
            var writes = new List<(string path, byte[] data)>();
            var destinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < journal.changes.Length; i++)
            {
                Change entry = journal.changes[i];
                ValidateDestination(entry.path);
                if (!destinations.Add(entry.path))
                    throw new InvalidDataException("Duplicate recovery path: " + entry.path);
                string path = SafePath(root, entry.path);
                string current = Hash(ReadIfPresent(path));
                string requested = forward ? entry.after : entry.before;
                string other = forward ? entry.before : entry.after;
                if (SameHash(current, requested)) continue;
                if (!SameHash(current, other))
                    throw new IOException("File changed during the profile transition: " + entry.path);
                byte[] bytes = string.IsNullOrEmpty(requested) ? null : File.ReadAllBytes(BackupPath(directory, i, forward));
                if (!SameHash(requested, Hash(bytes)))
                    throw new IOException("Profile backup failed its hash check: " + entry.path);
                writes.Add((path, bytes));
            }
            foreach (var write in writes)
            {
                if (write.data == null) File.Delete(write.path);
                else WriteFile(write.path, write.data);
            }
        }

        internal void VerifyFiles(Journal journal, bool forward)
        {
            foreach (Change entry in journal.changes)
            {
                ValidateDestination(entry.path);
                if (!SameHash(Hash(ReadIfPresent(SafePath(root, entry.path))), forward ? entry.after : entry.before))
                    throw new IOException("Deployed bytes differ from the journal: " + entry.path);
            }
        }

        internal void VerifyConverterInputs(State state, IEnumerable<string> sourceFiles)
        {
            var files = state.activeFiles.Where(file => file.path.StartsWith(ConverterRoot, StringComparison.Ordinal))
                .ToDictionary(file => file.path, StringComparer.OrdinalIgnoreCase);
            CheckUnownedConverterFiles(files);
            var expected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (FileState file in files.Values)
            {
                ValidateDestination(file.path);
                string path = SafePath(root, file.path);
                if (!SameHash(file.hash, Hash(ReadIfPresent(path))))
                    throw new InvalidDataException("The active Converter input changed: " + file.path);
                if (file.path.EndsWith(".cs", StringComparison.Ordinal))
                    expected.Add(path);
            }
            if (expected.Count == 0 ||
                !expected.SetEquals(sourceFiles.Select(path => Path.GetFullPath(path, root))))
                throw new InvalidDataException("Unity compiled a different set of Converter source files.");
        }

        internal void PreserveLegacyShaderAdditions(Journal journal, Action<string, List<ShaderIdentity>> captureIdentities)
        {
            var keep = journal.changes.Where(change => change.path.StartsWith(RadialRoot, StringComparison.Ordinal) &&
                string.IsNullOrEmpty(change.before) && !string.IsNullOrEmpty(change.after)).ToArray();
            if (keep.Length == 0) return;
            var identities = new List<ShaderIdentity>(journal.shaderIdentities ?? Array.Empty<ShaderIdentity>());
            foreach (Change change in keep)
            {
                ValidateDestination(change.path);
                if (!SameHash(change.after, Hash(ReadIfPresent(SafePath(root, change.path)))))
                    throw new InvalidDataException("The Shader to retain differs from the activated profile: " + change.path);
                if (change.path.EndsWith(".shader", StringComparison.Ordinal) ||
                    change.path.EndsWith(".shadergraph", StringComparison.Ordinal))
                    captureIdentities(change.path, identities);
                change.before = change.after;
            }
            journal.shaderIdentities = identities.ToArray();
            // 変更しない項目として先に保存し、再起動や外部復旧でも削除対象に戻らないようにします。
            WriteFile(SafePath(JournalDirectory(journal.id), "journal.json"),
                System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(journal)));
        }

        private void CheckUnownedConverterFiles(Dictionary<string, FileState> owned)
        {
            string directory = SafePath(root, ConverterRoot.TrimEnd('/'));
            if (!Directory.Exists(directory)) return;
            var pending = new Stack<string>();
            pending.Push(directory);
            while (pending.Count > 0)
            {
                foreach (string entry in Directory.EnumerateFileSystemEntries(pending.Pop()))
                {
                    string relative = entry.Substring(root.Length + 1).Replace('\\', '/');
                    SafePath(root, relative);
                    if (Directory.Exists(entry)) pending.Push(entry);
                    else if (!owned.ContainsKey(relative) &&
                        !(relative.EndsWith(".meta", StringComparison.Ordinal) && Directory.Exists(AssetPath(entry))))
                        throw new InvalidDataException("Unowned file in the active Converter directory: " + relative);
                }
            }
        }

        [Serializable]
        private sealed class AssemblyDefinition
        {
            public string name;
            public string[] includePlatforms;
            public string[] excludePlatforms;
            public bool autoReferenced = true;
        }

        private static void ValidateConverterLayout(Dictionary<string, byte[]> target)
        {
            string asmdefPath = ConverterRoot + ConverterAssembly + ".asmdef";
            if (!target.TryGetValue(asmdefPath, out byte[] asmdef) || !target.Keys.Any(path =>
                path.StartsWith(ConverterRoot, StringComparison.Ordinal) && path.EndsWith(".cs", StringComparison.Ordinal)))
                throw new InvalidDataException("The profile needs the active Editor assembly definition and source.");
            AssemblyDefinition definition = JsonUtility.FromJson<AssemblyDefinition>(System.Text.Encoding.UTF8.GetString(asmdef));
            if (definition == null || definition.name != ConverterAssembly || definition.autoReferenced ||
                definition.includePlatforms == null || !definition.includePlatforms.SequenceEqual(new[] { "Editor" }) ||
                definition.excludePlatforms?.Length > 0)
                throw new InvalidDataException("The active Converter assembly must be Editor-only with Auto Referenced disabled.");
        }

        internal static string AssetPath(string path) =>
            path.EndsWith(".meta", StringComparison.Ordinal) ? path.Substring(0, path.Length - 5) : path;

        internal static void ValidateDestination(string path)
        {
            UrpProfileManifestResolver.ValidatePath(path);
            string asset = AssetPath(path);
            if (asset.StartsWith(ConverterRoot, StringComparison.Ordinal) &&
                (asset.EndsWith(".cs", StringComparison.Ordinal) || asset == ConverterRoot + ConverterAssembly + ".asmdef"))
                return;
            foreach (string prefix in new[] { "Packages/", "Hlsl/Packages/", "Hlsl/FacePlane/Packages/" })
            {
                if ((asset.StartsWith(RadialRoot + prefix + UrpPackage, StringComparison.Ordinal) ||
                     asset.StartsWith(RadialRoot + prefix + CorePackage, StringComparison.Ordinal)) &&
                    new[] { ".shader", ".shadergraph", ".hlsl" }.Contains(Path.GetExtension(asset), StringComparer.Ordinal))
                    return;
            }
            // GraphFunctions uses the source Graph GUID in the sidecar name.
            const string graphRoot = RadialRoot + "Hlsl/GraphFunctions/";
            if (asset.StartsWith(graphRoot, StringComparison.Ordinal) &&
                System.Text.RegularExpressions.Regex.IsMatch(asset.Substring(graphRoot.Length), @"\A[0-9a-f]{32}\.hlsl\z"))
                return;
            throw new InvalidDataException("Path is outside the deployable profile assets: " + path);
        }

        internal static string SafePath(string basePath, string relative)
        {
            UrpProfileManifestResolver.ValidatePath(relative);
            string path = basePath;
            RejectLink(path);
            foreach (string part in relative.Split('/'))
            {
                path = Path.Combine(path, part);
                RejectLink(path);
            }
            return path;
        }

        private static void RejectLink(string path)
        {
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Unexpected link in a profile path: " + path);
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }

        private string JournalDirectory(string id) => Guid.TryParseExact(id, "N", out _)
            ? SafePath(data, "journals/" + id) : throw new InvalidDataException("Invalid profile journal ID.");
        private static string BackupPath(string directory, int index, bool forward) =>
            SafePath(directory, index.ToString(System.Globalization.CultureInfo.InvariantCulture) + (forward ? ".after" : ".before"));
        private static T ReadJson<T>(string path) where T : class =>
            JsonUtility.FromJson<T>(File.ReadAllText(path)) ?? throw new InvalidDataException("Empty profile journal: " + path);
        private static byte[] ReadIfPresent(string path) => File.Exists(path) ? File.ReadAllBytes(path) : null;
        private static string Hash(byte[] bytes) => bytes == null ? null : UrpProfileManifestResolver.FileHash(bytes);
        private static bool SameHash(string left, string right) => string.Equals(
            string.IsNullOrEmpty(left) ? null : left, string.IsNullOrEmpty(right) ? null : right, StringComparison.Ordinal);

        private static void WriteFile(string path, byte[] bytes)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = Path.Combine(Path.GetDirectoryName(path), Guid.NewGuid().ToString("N") + "~");
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }
    }
}
