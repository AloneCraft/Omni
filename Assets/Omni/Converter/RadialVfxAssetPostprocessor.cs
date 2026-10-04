using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.VFX;

namespace Omni.Converter
{
    /// <summary>
    /// VFX の Radial のパッチ（<see cref="RadialVfxImportHook"/>）を、注入シェーダーの変更と、フックより前に取り込まれた VFX へ行き渡らせます。
    /// <para>
    /// ・注入シェーダー（<see cref="RadialVfxImportHook.InjectDirectory"/> の HLSL）が変わったら、依存の hash を更新して Refresh します
    ///   （hash に依存する VFX が取り込み直されます）。
    /// ・依存の hash が前回の確認から変わったとき（初回を含む）に1回だけ、プロジェクトの全ての VFX から、描画シェーダーにパッチが無いもの
    ///   （フックより前に取り込まれたもの）を探して取り込み直します。確認済みの hash は Library に残します。
    /// どちらも Camera や Repaint の中からは行わず、描画が落ち着いた delayCall で行います。
    /// </para>
    /// </summary>
    internal sealed class RadialVfxAssetPostprocessor : AssetPostprocessor
    {
        private const string MigrationMarkerPath = "Library/OmniRadialVfxPatch.hash";
        private static bool s_RefreshScheduled, s_MigrationScheduled;

        [InitializeOnLoadMethod]
        private static void ScheduleMigration()
        {
            if (s_MigrationScheduled) return;
            s_MigrationScheduled = true;
            EditorApplication.delayCall += MigrateWhenIdle;
        }

        private static void OnPostprocessAllAssets(
            string[] importedAssets,
            string[] deletedAssets,
            string[] movedAssets,
            string[] movedFromAssetPaths)
        {
            if (!TouchesInject(importedAssets) && !TouchesInject(deletedAssets) &&
                !TouchesInject(movedAssets) && !TouchesInject(movedFromAssetPaths))
            {
                return;
            }

            if (s_RefreshScheduled) return;
            s_RefreshScheduled = true;
            EditorApplication.delayCall += RefreshAfterInjectChange;
        }

        private static bool Busy() =>
            Application.isPlaying || EditorApplication.isCompiling || EditorApplication.isUpdating;

        private static void RefreshAfterInjectChange()
        {
            s_RefreshScheduled = false;
            if (Busy())
            {
                s_RefreshScheduled = true;
                EditorApplication.delayCall += RefreshAfterInjectChange;
                return;
            }

            if (RadialVfxImportHook.RefreshDependency()) AssetDatabase.Refresh();
            ScheduleMigration();
        }

        private static void MigrateWhenIdle()
        {
            s_MigrationScheduled = false;
            if (Busy())
            {
                s_MigrationScheduled = true;
                EditorApplication.delayCall += MigrateWhenIdle;
                return;
            }
            if (!RadialVfxImportHook.IsInstalled) return;

            string hash = RadialVfxImportHook.DependencyHash.ToString();
            try
            {
                if (File.Exists(MigrationMarkerPath) &&
                    string.Equals(File.ReadAllText(MigrationMarkerPath).Trim(), hash, StringComparison.Ordinal))
                {
                    return;
                }
            }
            catch (IOException)
            {
            }

            string[] guids = AssetDatabase.FindAssets("t:VisualEffectAsset");
            var paths = new string[guids.Length];
            for (int i = 0; i < guids.Length; i++) paths[i] = AssetDatabase.GUIDToAssetPath(guids[i]);
            if (!RadialVfxBackend.GenerateForAssetPaths(paths, out string error))
            {
                Debug.LogError("[Omni VFX] " + error);
                return;
            }

            try
            {
                File.WriteAllText(MigrationMarkerPath, hash);
            }
            catch (IOException exception)
            {
                Debug.LogWarning("[Omni VFX] 確認済みの印を書けませんでした: " + exception.Message);
            }
        }

        private static bool TouchesInject(string[] paths)
        {
            if (paths == null) return false;
            string prefix = RadialVfxImportHook.InjectDirectory + "/";
            for (int i = 0; i < paths.Length; i++)
            {
                string path = paths[i];
                if (path != null &&
                    path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                    path.EndsWith(".hlsl", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
