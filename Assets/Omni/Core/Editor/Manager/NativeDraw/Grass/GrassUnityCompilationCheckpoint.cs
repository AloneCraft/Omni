using System;
using System.IO;
using System.Linq;
using System.Text;
using Omni.NativeDraw.Generation;
using UnityEngine;

namespace Omni.Editor.Manager.NativeDraw.Grass
{
    /// <summary>import 前の Unity ログ位置を、対象 manifest に結び付けて永続化する。</summary>
    internal static class GrassUnityCompilationCheckpoint
    {
        [Serializable]
        private sealed class Record
        {
            public string ManifestPath;
            public string SourceProfile;
            public string SourceIdentity;
            public string EditorVersion;
            public string FullEditorVersion;
            public string UrpVersion;
            public string UrpContentSha256;
            public string[] CreatedDirectories;
            public Entry[] InitialChanges;
            public GrassCompilationEvidence.Checkpoint Evidence;
        }

        [Serializable]
        private sealed class Entry
        {
            public string Path;
            public string OriginalSha256;
            public string GeneratedSha256;
            public bool Existed;
        }

        internal static void Save(string logPath, string manifestPath, string checkpointPath,
            GrassUnityEnvironment.Observation plannedEnvironment)
        {
            string fullManifest = Path.GetFullPath(manifestPath);
            var plan = GrassUnityManifestStore.Load(fullManifest);
            if (!plan.Data.Applied) throw new InvalidOperationException("Grass compilation checkpoint requires an applied plan.");
            var environment = GrassUnityEnvironment.Observe();
            GrassUnityEnvironment.RequireSame(plannedEnvironment, environment);
            var record = new Record { ManifestPath = fullManifest,
                SourceProfile = plan.Data.SourceProfile, SourceIdentity = plan.Data.SourceIdentity,
                EditorVersion = environment.EditorVersion, UrpVersion = environment.UrpVersion,
                FullEditorVersion = environment.FullEditorVersion,
                UrpContentSha256 = environment.UrpContentSha256,
                CreatedDirectories = (string[])plan.Data.CreatedDirectories.Clone(),
                InitialChanges = plan.Data.Changes.Select(change => new Entry { Path = change.Path,
                    OriginalSha256 = change.OriginalSha256, GeneratedSha256 = change.GeneratedSha256, Existed = change.Existed }).ToArray(),
                Evidence = GrassCompilationEvidence.Capture(logPath) };
            byte[] bytes = new UTF8Encoding(false, true).GetBytes(JsonUtility.ToJson(record, true));
            GrassManifestPersistence.Save(checkpointPath, bytes, true);
        }

        internal static void RequireSuccess(string logPath, string manifestPath, string checkpointPath)
        {
            string json = File.ReadAllText(checkpointPath, new UTF8Encoding(false, true));
            var record = JsonUtility.FromJson<Record>(json);
            string fullManifest = Path.GetFullPath(manifestPath);
            if (record == null || !string.Equals(record.ManifestPath, fullManifest, StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(fullManifest) || record.InitialChanges == null || record.InitialChanges.Length == 0 || record.CreatedDirectories == null)
                throw new InvalidOperationException("Grass compilation checkpoint does not match the current manifest.");
            var plan = GrassUnityManifestStore.Load(fullManifest);
            var environment = GrassUnityEnvironment.Observe();
            if (string.IsNullOrEmpty(record.EditorVersion) || string.IsNullOrEmpty(record.UrpVersion) ||
                string.IsNullOrEmpty(record.UrpContentSha256) || string.IsNullOrWhiteSpace(record.FullEditorVersion) ||
                !string.Equals(record.EditorVersion, environment.EditorVersion, StringComparison.Ordinal) ||
                !string.Equals(record.FullEditorVersion, environment.FullEditorVersion, StringComparison.Ordinal) ||
                !string.Equals(record.UrpVersion, environment.UrpVersion, StringComparison.Ordinal) ||
                !string.Equals(record.UrpContentSha256, environment.UrpContentSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Grass environment changed since the compilation checkpoint.");
            if (!plan.Data.Applied || plan.Data.SourceProfile != record.SourceProfile || plan.Data.SourceIdentity != record.SourceIdentity ||
                !plan.Data.CreatedDirectories.SequenceEqual(record.CreatedDirectories, StringComparer.Ordinal) ||
                record.InitialChanges.Any(entry => entry == null ||
                    !plan.Data.Changes.Any(change => change.Path == entry.Path && change.Existed == entry.Existed &&
                        (change.OriginalSha256 ?? string.Empty) == (entry.OriginalSha256 ?? string.Empty) &&
                        change.GeneratedSha256 == entry.GeneratedSha256)))
                throw new InvalidOperationException("Grass compilation checkpoint does not match the current manifest.");
            GrassCompilationEvidence.RequireSuccess(record.Evidence, logPath);
        }

        /// <summary>復元済み manifest に一致する checkpoint だけを、同一フォルダーへ退避する。</summary>
        /// <remarks>呼出し側は manifest・checkpoint・退避先の排他を保持する。</remarks>
        internal static void RetireAfterRestore(string manifestPath, string checkpointPath, string archivePath)
        {
            string manifest = Path.GetFullPath(manifestPath);
            string checkpoint = Path.GetFullPath(checkpointPath);
            string archive = Path.GetFullPath(archivePath);
            if (string.Equals(manifest, checkpoint, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(manifest, archive, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(checkpoint, archive, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Path.GetDirectoryName(checkpoint), Path.GetDirectoryName(archive), StringComparison.OrdinalIgnoreCase) ||
                (File.GetAttributes(checkpoint) & FileAttributes.ReparsePoint) != 0 ||
                (File.GetAttributes(manifest) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Grass checkpoint retirement paths are unsafe.");
            var plan = GrassUnityManifestStore.Load(manifest);
            RequireRestoredMatch(manifest, plan, checkpoint);
            // Move は既存の退避先を上書きせず、元の証跡を保持する。
            File.Move(checkpoint, archive);
        }

        /// <summary>checkpoint の元 manifest 識別と、復元済み計画の一致を確認する。</summary>
        internal static void RequireRestoredMatch(string manifestPath, GrassIndirectPlan plan, string checkpointPath) =>
            RequirePlanMatch(manifestPath, plan, checkpointPath, false);

        /// <summary>復元前に、checkpoint が現在の適用済み計画に属することを確認する。</summary>
        internal static void RequireAppliedMatch(string manifestPath, GrassIndirectPlan plan, string checkpointPath) =>
            RequirePlanMatch(manifestPath, plan, checkpointPath, true);

        private static void RequirePlanMatch(string manifestPath, GrassIndirectPlan plan, string checkpointPath, bool applied)
        {
            string manifest = Path.GetFullPath(manifestPath);
            string checkpoint = Path.GetFullPath(checkpointPath);
            if ((File.GetAttributes(checkpoint) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Grass checkpoint is a reparse point.");
            var record = JsonUtility.FromJson<Record>(File.ReadAllText(checkpoint, new UTF8Encoding(false, true)));
            if (record == null || record.Evidence == null || record.InitialChanges == null || record.InitialChanges.Length == 0 ||
                record.CreatedDirectories == null || !string.Equals(record.ManifestPath, manifest, StringComparison.OrdinalIgnoreCase) ||
                plan.Data.Applied != applied || plan.Data.SourceProfile != record.SourceProfile || plan.Data.SourceIdentity != record.SourceIdentity ||
                !plan.Data.CreatedDirectories.SequenceEqual(record.CreatedDirectories, StringComparer.Ordinal) ||
                record.InitialChanges.Any(entry => entry == null || !plan.Data.Changes.Any(change =>
                    change.Path == entry.Path && change.Existed == entry.Existed &&
                    (change.OriginalSha256 ?? string.Empty) == (entry.OriginalSha256 ?? string.Empty) &&
                    change.GeneratedSha256 == entry.GeneratedSha256)))
                throw new InvalidOperationException("Grass restored manifest does not match the checkpoint.");
        }
    }
}
