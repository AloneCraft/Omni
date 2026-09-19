using System;
using Omni.BatchRendering;
using Omni.Converter;
using UnityEditor;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// Rendering regression VFX keeps its manifest under the Verification package area.
    /// Materials and shaders remain normal project inputs and must generate their Radial
    /// counterparts under Assets/Radial like every other used project asset.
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
            RadialVfxBackend.RegisterManifestPathResolver(ResolveVfxManifest);
        }

        /// <summary>
        /// Removes stale VFX entries from the product manifest. Material and shader entries
        /// are product-owned Assets/Radial outputs and must remain registered.
        /// </summary>
        internal static string CleanupProductManifestEntries()
        {
            int vfxEntries = RadialVfxBackend.RemoveManifestEntriesForAssetPathPrefix(
                RadialVfxBackend.ManifestPath,
                VerificationPrefix);
            return $"manifest ownership cleaned: vfx={vfxEntries}";
        }

        private static bool IsVerificationAsset(string assetPath)
        {
            return !string.IsNullOrEmpty(assetPath) &&
                assetPath.StartsWith(VerificationPrefix, StringComparison.OrdinalIgnoreCase);
        }

        private static string ResolveVfxManifest(string assetPath)
        {
            return IsVerificationAsset(assetPath) ? VerificationVfxManifest : null;
        }
    }
}
