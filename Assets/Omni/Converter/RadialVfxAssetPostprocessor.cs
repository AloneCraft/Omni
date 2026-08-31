using System;
using UnityEditor;
using UnityEngine;

namespace Omni.Converter
{
    /// <summary>
    /// VFX Graph／Shader Graph更新後に、描画が落ち着いたEditor delayCallでのみ
    /// manifestを再評価します。Camera/Repaint callbackから生成処理は呼びません。
    /// </summary>
    internal sealed class RadialVfxAssetPostprocessor : AssetPostprocessor
    {
        private static bool s_Scheduled;

        private static void OnPostprocessAllAssets(
            string[] importedAssets,
            string[] deletedAssets,
            string[] movedAssets,
            string[] movedFromAssetPaths)
        {
            if (!ContainsVfxDependency(importedAssets) &&
                !ContainsVfxDependency(deletedAssets) &&
                !ContainsVfxDependency(movedAssets) &&
                !ContainsVfxDependency(movedFromAssetPaths))
            {
                return;
            }

            if (s_Scheduled) return;
            s_Scheduled = true;
            EditorApplication.delayCall += RevalidateAfterImport;
        }

        private static void RevalidateAfterImport()
        {
            s_Scheduled = false;
            if (Application.isPlaying || EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                s_Scheduled = true;
                EditorApplication.delayCall += RevalidateAfterImport;
                return;
            }

            RadialVfxSceneState state = RadialVfxBackend.ScanLoadedScenes();
            if (state.Backend != RadialVfxBackendState.Stale) return;
            if (!RadialVfxBackend.GenerateForLoadedScenes(out string error))
                Debug.LogError("[Omni VFX] Delayed regeneration failed: " + error);
        }

        private static bool ContainsVfxDependency(string[] paths)
        {
            if (paths == null) return false;
            for (int i = 0; i < paths.Length; i++)
            {
                string extension = System.IO.Path.GetExtension(paths[i]);
                if (string.Equals(extension, ".vfx", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(extension, ".shadergraph", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
