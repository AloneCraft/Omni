using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Linq;
using Omni.NativeDraw.Generation;
using UnityEngine;

namespace Omni.Editor.Manager.NativeDraw.Grass
{
    /// <summary>Grass の復元情報を Unity のシリアライズ形式で読み書きする。</summary>
    internal static class GrassUnityManifestStore
    {
        [Serializable]
        private sealed class RetirementIntent
        {
            public string Schema, Manifest, Checkpoint, ManifestArchive, CheckpointArchive, ManifestSha256, CheckpointSha256;
        }
        internal static GrassIndirectPlan Load(string manifestPath)
        {
            string json = File.ReadAllText(manifestPath, new UTF8Encoding(false, true));
            return GrassIndirectPlan.FromManifest(JsonUtility.FromJson<GrassIndirectPlan.Manifest>(json));
        }

        internal static void Apply(string projectRoot, GrassIndirectPlan plan, string manifestPath) =>
            GrassManifestTransaction.Apply(projectRoot, plan, manifestPath, Encode);

        internal static void CaptureImportedMetadata(string projectRoot, GrassIndirectPlan plan, string manifestPath) =>
            GrassManifestTransaction.CaptureImportedMetadata(projectRoot, plan, manifestPath, Encode);

        internal static bool HasImportedMetadata(GrassIndirectPlan plan)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            var assets = plan.Data.Changes.Where(change => !change.Existed && !change.Path.EndsWith(".meta", StringComparison.Ordinal))
                .Select(change => change.Path).Concat(plan.Data.CreatedDirectories).Distinct(StringComparer.OrdinalIgnoreCase);
            return assets.All(asset => plan.Data.Changes.Any(change => !change.Existed &&
                string.Equals(change.Path, asset + ".meta", StringComparison.OrdinalIgnoreCase)));
        }

        internal static void Restore(string projectRoot, GrassIndirectPlan plan, string manifestPath) =>
            GrassManifestTransaction.Restore(projectRoot, plan, manifestPath, Encode);

        internal static void ArchiveRestored(string projectRoot, GrassIndirectPlan plan, string manifestPath, string archivePath) =>
            GrassManifestTransaction.ArchiveRestored(projectRoot, plan, manifestPath, archivePath, Encode);

        /// <summary>checkpoint 保存前に復元された計画を、checkpoint が無い場合だけ退避する。</summary>
        /// <remarks>呼出し側は workspace・manifest・checkpoint・退避先の排他を保持する。</remarks>
        internal static void ArchiveRestoredWithoutCheckpoint(string projectRoot, string manifestPath,
            string checkpointPath, string archivePath, string checkpointArchivePath)
        {
            string manifest = Path.GetFullPath(manifestPath), checkpoint = Path.GetFullPath(checkpointPath);
            string archive = Path.GetFullPath(archivePath), checkpointArchive = Path.GetFullPath(checkpointArchivePath);
            string intent = checkpointArchive + ".retire-intent";
            var paths = new[] { manifest, checkpoint, archive, checkpointArchive, intent };
            if (paths.Distinct(StringComparer.OrdinalIgnoreCase).Count() != paths.Length ||
                !string.Equals(Path.GetDirectoryName(checkpoint), Path.GetDirectoryName(checkpointArchive), StringComparison.OrdinalIgnoreCase) ||
                new[] { checkpoint, checkpointArchive, intent }.Any(path => File.Exists(path) || Directory.Exists(path)))
                throw new InvalidOperationException("Grass checkpoint exists or recovery paths are ambiguous.");
            var plan = Load(manifest);
            // 保存済み manifest と実際の元資産・生成物不在を照合し、既存退避先は上書きしない。
            GrassManifestTransaction.ArchiveRestored(projectRoot, plan, manifest, archive, Encode);
        }

        /// <summary>復元済みの checkpoint と manifest を退避し、途中中断後も同じパスで再開する。</summary>
        /// <remarks>呼出し側は workspace と４ファイルの排他を保持する。</remarks>
        internal static void RetireRestoredPair(string projectRoot, string manifestPath, string checkpointPath,
            string manifestArchivePath, string checkpointArchivePath, Action afterCheckpoint = null)
        {
            string manifest = Path.GetFullPath(manifestPath), checkpoint = Path.GetFullPath(checkpointPath);
            string manifestArchive = Path.GetFullPath(manifestArchivePath), checkpointArchive = Path.GetFullPath(checkpointArchivePath);
            string intentPath = checkpointArchive + ".retire-intent";
            var paths = new[] { manifest, checkpoint, manifestArchive, checkpointArchive, intentPath };
            if (paths.Distinct(StringComparer.OrdinalIgnoreCase).Count() != paths.Length ||
                !string.Equals(Path.GetDirectoryName(manifest), Path.GetDirectoryName(manifestArchive), StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Path.GetDirectoryName(checkpoint), Path.GetDirectoryName(checkpointArchive), StringComparison.OrdinalIgnoreCase) ||
                paths.Any(Directory.Exists))
                throw new InvalidOperationException("Grass retirement paths are unsafe or ambiguous.");
            bool liveManifest = File.Exists(manifest), archivedManifest = File.Exists(manifestArchive);
            bool liveCheckpoint = File.Exists(checkpoint), archivedCheckpoint = File.Exists(checkpointArchive);
            if (liveManifest == archivedManifest || liveCheckpoint == archivedCheckpoint || (!liveManifest && liveCheckpoint))
                throw new InvalidOperationException("Grass retirement files are missing or ambiguous.");
            string currentManifest = liveManifest ? manifest : manifestArchive;
            string currentCheckpoint = liveCheckpoint ? checkpoint : checkpointArchive;
            if ((File.GetAttributes(currentManifest) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Grass manifest is a reparse point.");
            var plan = Load(currentManifest);
            GrassManifestTransaction.VerifyManifest(plan, currentManifest, Encode);
            plan.ValidateRestoredState(projectRoot);
            GrassUnityCompilationCheckpoint.RequireRestoredMatch(manifest, plan, currentCheckpoint);
            string manifestHash = GrassIndirectPlan.Hash(File.ReadAllBytes(currentManifest));
            string checkpointHash = GrassIndirectPlan.Hash(File.ReadAllBytes(currentCheckpoint));
            if (!File.Exists(intentPath))
            {
                if (!liveManifest || !liveCheckpoint)
                    throw new InvalidOperationException("Grass retirement intent is missing for a partially archived pair.");
                var intent = new RetirementIntent { Schema = "grass-retirement-v1", Manifest = manifest,
                    Checkpoint = checkpoint, ManifestArchive = manifestArchive, CheckpointArchive = checkpointArchive,
                    ManifestSha256 = manifestHash, CheckpointSha256 = checkpointHash };
                GrassManifestPersistence.Save(intentPath, new UTF8Encoding(false, true).GetBytes(JsonUtility.ToJson(intent, true)), true);
            }
            else
            {
                if ((File.GetAttributes(intentPath) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("Grass retirement intent is a reparse point.");
                var intent = JsonUtility.FromJson<RetirementIntent>(File.ReadAllText(intentPath, new UTF8Encoding(false, true)));
                if (intent == null || intent.Schema != "grass-retirement-v1" || intent.Manifest != manifest ||
                    intent.Checkpoint != checkpoint || intent.ManifestArchive != manifestArchive || intent.CheckpointArchive != checkpointArchive ||
                    intent.ManifestSha256 != manifestHash || intent.CheckpointSha256 != checkpointHash)
                    throw new InvalidOperationException("Grass retirement intent or archived records changed.");
            }
            if (!liveManifest) return; // 両方が退避済みの場合も証跡を再照合する。
            if (liveCheckpoint)
            {
                GrassUnityCompilationCheckpoint.RetireAfterRestore(manifest, checkpoint, checkpointArchive);
                afterCheckpoint?.Invoke();
            }
            // ここで中断しても、次回は退避済み checkpoint を照合して継続する。
            GrassManifestTransaction.ArchiveRestored(projectRoot, plan, manifest, manifestArchive, Encode);
        }

        internal static int PrepareCompute(string projectRoot, string sourceRoot, string generatedRoot,
            IReadOnlyList<GrassSceneMaterialSource.Binding> bindings, GrassIndirectPlan plan,
            string manifestPath, Func<string, string> journalPathForAsset) =>
            GrassUnityComputeTransaction.Apply(projectRoot, sourceRoot, generatedRoot, bindings, plan,
                manifestPath, journalPathForAsset, Encode);

        internal static void RecoverComputeJournal(string projectRoot, string assetPath, string journalPath,
            GrassIndirectPlan plan, string manifestPath) =>
            GrassUnityComputeTransaction.RecoverJournal(projectRoot, assetPath, journalPath, plan, manifestPath, Encode);

        internal static void ValidateComputeJournal(string projectRoot, string assetPath, string journalPath,
            GrassIndirectPlan plan, string manifestPath) =>
            GrassUnityComputeTransaction.ValidateJournal(projectRoot, assetPath, journalPath, plan, manifestPath, Encode);

        private static byte[] Encode(GrassIndirectPlan.Manifest manifest)
        {
            if (manifest == null) throw new ArgumentNullException(nameof(manifest));
            return new UTF8Encoding(false, true).GetBytes(JsonUtility.ToJson(manifest, true));
        }
    }
}
