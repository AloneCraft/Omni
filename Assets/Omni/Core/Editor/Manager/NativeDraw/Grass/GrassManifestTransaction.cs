using System;
using System.IO;
using System.Linq;
using Omni.NativeDraw.Generation;

namespace Omni.Editor.Manager.NativeDraw.Grass
{
    /// <summary>asset の変更に先立って復元情報を永続化し、成功後の状態へ更新する。</summary>
    internal static class GrassManifestTransaction
    {
        internal static void Apply(string projectRoot, GrassIndirectPlan plan, string manifestPath,
            Func<GrassIndirectPlan.Manifest, byte[]> encode)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (encode == null) throw new ArgumentNullException(nameof(encode));
            if (plan.Data.Applied) throw new InvalidOperationException("Grass installation is already applied.");
            plan.Apply(projectRoot, beforeWrite: state => GrassManifestPersistence.Save(manifestPath, encode(state), true));
            GrassManifestPersistence.Save(manifestPath, encode(plan.Data), false);
        }

        internal static void Restore(string projectRoot, GrassIndirectPlan plan, string manifestPath,
            Func<GrassIndirectPlan.Manifest, byte[]> encode)
        {
            VerifyManifest(plan, manifestPath, encode);
            // 失敗や中断時も従前の manifest は残り、再度照合してから再試行できる。
            plan.Restore(projectRoot);
            GrassManifestPersistence.Save(manifestPath, encode(plan.Data), false);
        }

        /// <summary>実 asset の復元を照合し、復元済み manifest を既存ファイルを上書きせず退避する。</summary>
        internal static void ArchiveRestored(string projectRoot, GrassIndirectPlan plan, string manifestPath,
            string archivePath, Func<GrassIndirectPlan.Manifest, byte[]> encode)
        {
            string manifest = Path.GetFullPath(manifestPath);
            string archive = Path.GetFullPath(archivePath);
            if (string.Equals(manifest, archive, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Path.GetDirectoryName(manifest), Path.GetDirectoryName(archive), StringComparison.OrdinalIgnoreCase) ||
                (File.GetAttributes(manifest) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Grass manifest archive paths are unsafe.");
            VerifyManifest(plan, manifest, encode);
            plan.ValidateRestoredState(projectRoot);
            VerifyManifest(plan, manifest, encode);
            // 呼出し側が workspace・manifest・退避先の排他を保持する。
            File.Move(manifest, archive);
        }

        internal static void CaptureImportedMetadata(string projectRoot, GrassIndirectPlan plan, string manifestPath,
            Func<GrassIndirectPlan.Manifest, byte[]> encode)
        {
            VerifyManifest(plan, manifestPath, encode);
            plan.ValidateInstalledState(projectRoot);
            var assets = plan.Data.Changes.Where(change => !change.Existed && !change.Path.EndsWith(".meta", StringComparison.Ordinal))
                .Select(change => change.Path).Concat(plan.Data.CreatedDirectories).Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (string asset in assets)
            {
                string metadata = Path.Combine(projectRoot, (asset + ".meta").Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(metadata) || (File.GetAttributes(metadata) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("Grass import metadata is missing or unsafe: " + asset);
            }
            plan.CaptureCreatedMetadata(projectRoot);
            GrassManifestPersistence.Save(manifestPath, encode(plan.Data), false);
        }

        internal static void VerifyManifest(GrassIndirectPlan plan, string manifestPath,
            Func<GrassIndirectPlan.Manifest, byte[]> encode)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (encode == null) throw new ArgumentNullException(nameof(encode));
            if (!File.Exists(manifestPath) ||
                GrassIndirectPlan.Hash(File.ReadAllBytes(manifestPath)) != GrassIndirectPlan.Hash(encode(plan.Data)))
                throw new InvalidOperationException("Grass persisted manifest is missing or differs from the restoration plan.");
        }
    }
}
