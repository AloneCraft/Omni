using System;
using Omni.BatchRendering;
using Omni.Converter;
using UnityEditor;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// Rendering regression assets keep their generated outputs and manifests under
    /// the Verification package area instead of project-local OmniUserData.
    /// </summary>
    [InitializeOnLoad]
    internal static class RenderingRegressionAssetOwnership
    {
        internal const string VerificationVfxManifest =
            RenderingRegressionSceneBuilder.Generated + "/VFX/RadialVfxManifest.json";

        private static readonly string VerificationPrefix =
            RenderingRegressionSceneBuilder.Root + "/";

        static RenderingRegressionAssetOwnership()
        {
            Register();
        }

        internal static void Register()
        {
            RadialMaterialConverter.RegisterExternalAssetOwnership(IsVerificationAsset);
            RadialSceneBatchRendererExclusion.RegisterExternalMaterialOwnership(
                IsVerificationMaterial);
            RadialVfxBackend.RegisterManifestPathResolver(ResolveVfxManifest);
        }

        /// <summary>
        /// Removes stale cross-owner manifest entries. This runs only from the explicit
        /// regression builder command; generated files are deliberately left untouched.
        /// </summary>
        internal static string CleanupProductManifestEntries()
        {
            int materialEntries =
                OmniGuidManifest.RemoveEntriesForSourcePathPrefix(VerificationPrefix).Count;
            OmniGuidManifest.SaveIfDirty();
            int vfxEntries = RadialVfxBackend.RemoveManifestEntriesForAssetPathPrefix(
                RadialVfxBackend.ManifestPath,
                VerificationPrefix);
            return $"manifest ownership cleaned: material={materialEntries}, vfx={vfxEntries}";
        }

        private static bool IsVerificationAsset(string assetPath)
        {
            return !string.IsNullOrEmpty(assetPath) &&
                assetPath.StartsWith(VerificationPrefix, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsVerificationMaterial(UnityEngine.Material material)
        {
            return material != null &&
                IsVerificationAsset(AssetDatabase.GetAssetPath(material));
        }

        private static string ResolveVfxManifest(string assetPath)
        {
            return IsVerificationAsset(assetPath) ? VerificationVfxManifest : null;
        }
    }
}
