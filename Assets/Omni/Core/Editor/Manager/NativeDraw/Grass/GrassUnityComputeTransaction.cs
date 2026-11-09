using System;
using System.Collections.Generic;
using System.IO;
using Omni.NativeDraw.Generation;

namespace Omni.Editor.Manager.NativeDraw.Grass
{
    /// <summary>Compute 参照切替と manifest 更新を同じ復元契約へ接続する。</summary>
    internal static class GrassUnityComputeTransaction
    {
        internal static void ValidateJournal(string projectRoot, string assetPath, string journalPath,
            GrassIndirectPlan plan, string manifestPath, Func<GrassIndirectPlan.Manifest, byte[]> encode)
        {
            void Verify() => GrassManifestTransaction.VerifyManifest(plan, manifestPath, encode);
            Verify();
            plan.ValidateSerializedAssetJournal(projectRoot, assetPath, journalPath, Verify);
        }

        /// <summary>永続 manifest を照合し、所有 workspace の中断 journal を安全な場合だけ解消する。</summary>
        internal static void RecoverJournal(string projectRoot, string assetPath, string journalPath,
            GrassIndirectPlan plan, string manifestPath, Func<GrassIndirectPlan.Manifest, byte[]> encode)
        {
            void Verify() => GrassManifestTransaction.VerifyManifest(plan, manifestPath, encode);
            Verify();
            plan.RecoverSerializedAssetJournal(projectRoot, assetPath, journalPath, Verify);
        }

        internal static int Apply(string projectRoot, string sourceRoot, string generatedRoot,
            IReadOnlyList<GrassSceneMaterialSource.Binding> bindings, GrassIndirectPlan plan,
            string manifestPath, Func<string, string> journalPathForAsset,
            Func<GrassIndirectPlan.Manifest, byte[]> encode)
        {
            GrassManifestTransaction.VerifyManifest(plan, manifestPath, encode);
            string expectedHash = GrassIndirectPlan.Hash(File.ReadAllBytes(manifestPath));
            void VerifyCurrent()
            {
                if (!File.Exists(manifestPath) || GrassIndirectPlan.Hash(File.ReadAllBytes(manifestPath)) != expectedHash)
                    throw new InvalidOperationException("Grass manifest changed while updating Compute references; journal retained.");
            }
            return GrassComputeReferencePreparation.Apply(projectRoot, sourceRoot, generatedRoot, bindings, plan,
                journalPathForAsset, state => {
                    VerifyCurrent();
                    byte[] bytes = encode(state);
                    GrassManifestPersistence.Save(manifestPath, bytes, false, VerifyCurrent);
                    expectedHash = GrassIndirectPlan.Hash(bytes);
                });
        }
    }
}
