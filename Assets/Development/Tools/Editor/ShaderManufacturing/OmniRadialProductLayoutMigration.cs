using Omni.Converter;
using UnityEditor;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 製品URP資産をGUIDを維持したまま正規配置へ移します。
    /// 所有者不明または移行先競合がある場合は変更せずFail Closedします。
    /// </summary>
    internal static class OmniRadialProductLayoutMigration
    {
        private const string LegacyRoot = "Assets/Omni/Radial/StandardUrp";

        internal static bool TryMigrate(out string error)
        {
            error = string.Empty;
            string productRoot =
                OmniGeneratedAssetPaths.ProductUniversalRenderPipelineRoot;
            if (AssetDatabase.IsValidFolder(LegacyRoot))
            {
                if (AssetDatabase.IsValidFolder(productRoot))
                {
                    error = "Both legacy and canonical product URP folders exist. " +
                        "Resolve ownership before manufacturing.";
                    return false;
                }
                string moveError = AssetDatabase.MoveAsset(LegacyRoot, productRoot);
                if (!string.IsNullOrEmpty(moveError))
                {
                    error = "Could not move product URP assets: " + moveError;
                    return false;
                }
            }

            string nestedHlsl = productRoot + "/Hlsl";
            if (AssetDatabase.IsValidFolder(nestedHlsl))
            {
                if (AssetDatabase.IsValidFolder(OmniGeneratedAssetPaths.ProductHlslRoot))
                {
                    error = "Both nested and canonical product HLSL folders exist. " +
                        "Resolve ownership before manufacturing.";
                    return false;
                }
                string moveError = AssetDatabase.MoveAsset(
                    nestedHlsl, OmniGeneratedAssetPaths.ProductHlslRoot);
                if (!string.IsNullOrEmpty(moveError))
                {
                    error = "Could not move product HLSL assets: " + moveError;
                    return false;
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            return true;
        }
    }
}
