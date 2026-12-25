using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Converter
{
    /// <summary>
    /// 対数の Scene が使う VFX の写しを、足りないときに作ります。
    /// <para>
    /// 調べるのは、ドメインの読み込み、Scene を開いた時、保存した時です。有効な <see cref="RadialCamera"/> が読み込み済みの Scene に
    /// 1 つも無ければ、何も作りません。対象は使う VFX（<see cref="RadialVfxUsage"/>）だけで、プロジェクトの全部の VFX は作りません。
    /// Resources の VFX の写しは Player Build の準備が作ります。Addressables とコードからだけ読み込む VFX の写しは、Omni Manager の
    /// Shaders タブから作ります。
    /// </para>
    /// <para>
    /// 作れなかった VFX は、元の VFX か、使っている Shader Graph か .shader が変わるまで、もう一度は試しません（Scene を開くたびに同じ失敗を
    /// 繰り返さないため）。切替と Player Build は、変わらず止めます。どれも、描画が落ち着いた delayCall で行います。
    /// </para>
    /// </summary>
    internal sealed class RadialVfxAssetPostprocessor : AssetPostprocessor
    {
        private static bool s_CopiesScheduled;
        private static readonly HashSet<string> s_FailedPaths = new HashSet<string>(StringComparer.Ordinal);
        private static string s_FailedEnvironment;

        [InitializeOnLoadMethod]
        private static void Initialize()
        {
            EditorSceneManager.sceneOpened -= OnSceneOpened;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorSceneManager.sceneSaved -= OnSceneSaved;
            EditorSceneManager.sceneSaved += OnSceneSaved;
            EditorApplication.delayCall += RemoveLegacyImports;
            ScheduleCopies();
        }

        private static void OnSceneOpened(Scene scene, OpenSceneMode mode) => ScheduleCopies();

        private static void OnSceneSaved(Scene scene) => ScheduleCopies();

        /// <summary>対数の Scene が使う VFX の写しを、落ち着いてから調べて作るよう頼みます。</summary>
        internal static void ScheduleCopies()
        {
            if (s_CopiesScheduled) return;
            s_CopiesScheduled = true;
            EditorApplication.delayCall += PrepareCopiesWhenIdle;
        }

        private static void OnPostprocessAllAssets(
            string[] importedAssets,
            string[] deletedAssets,
            string[] movedAssets,
            string[] movedFromAssetPaths)
        {
            var changed = new List<string>(Concat(importedAssets, deletedAssets, movedAssets, movedFromAssetPaths));
            RadialVfxPatchCensus.Forget(changed);
            if (changed.Exists(AffectsCopies)) RadialVfxBackend.InvalidateStatuses();
            if (s_FailedPaths.Count > 0 && changed.Exists(IsCopySource))
            {
                s_FailedPaths.Clear();
                ScheduleCopies();
            }
        }

        private static bool Busy() =>
            Application.isPlaying || EditorApplication.isCompiling || EditorApplication.isUpdating;

        /// <summary>
        /// 前の版の Omni は、元の VFX の取り込みに割り込んで対数の処理を足していました。その結果が Library に残っていれば、依存の登録を
        /// 消して取り込み直し、URP 標準のままの結果に戻します。登録が無ければ何もしません。
        /// </summary>
        private static void RemoveLegacyImports()
        {
            if (Busy())
            {
                EditorApplication.delayCall += RemoveLegacyImports;
                return;
            }

            if (AssetDatabase.UnregisterCustomDependencyPrefixFilter("Omni/RadialVfx") > 0) AssetDatabase.Refresh();
        }

        private static void PrepareCopiesWhenIdle()
        {
            s_CopiesScheduled = false;
            if (Busy())
            {
                ScheduleCopies();
                return;
            }

            if (!RadialVfxUsage.HasEnabledRadialCamera()) return;
            if (!string.Equals(s_FailedEnvironment, OmniVfxCopyLedger.Environment, StringComparison.Ordinal))
            {
                s_FailedEnvironment = OmniVfxCopyLedger.Environment;
                s_FailedPaths.Clear();
            }

            List<string> used = RadialVfxUsage.CollectForLoadedScenes();
            if (used.Count == 0) return;
            List<string> missing = used.FindAll(path =>
                !s_FailedPaths.Contains(path) && !RadialVfxBackend.IsCopyReady(path, out _));
            if (missing.Count > 0 &&
                !RadialVfxBackend.GenerateForAssetPaths(missing, out Dictionary<string, string> failures))
            {
                s_FailedPaths.UnionWith(failures.Keys);
                OmniVfxCopyRefresher.Report(failures);
            }

            // Scene を開いた直後には写しが無かったものを、写しの表示へ替えます。
            OmniVfxCopySwitch.ApplyLoadedScenes();
        }

        private static IEnumerable<string> Concat(params string[][] lists)
        {
            foreach (string[] list in lists)
            {
                if (list == null) continue;
                foreach (string path in list) yield return path;
            }
        }

        /// <summary>写しの状態の判定に使うものか（対数版のシェーダーと、写し自身を含む）。</summary>
        private static bool AffectsCopies(string path) =>
            IsGraph(path) || HasExtension(path, ".shader") || IsInject(path);

        /// <summary>利用者が直すと、写しを作れるようになるかもしれないものか。</summary>
        private static bool IsCopySource(string path) =>
            (IsGraph(path) || HasExtension(path, ".shader")) && !path.StartsWith(OmniGeneratedAssetPaths.GeneratedRoot + "/", StringComparison.OrdinalIgnoreCase);

        private static bool IsGraph(string path) =>
            RadialVfxUsage.IsVfxPath(path) || HasExtension(path, ".shadergraph") || HasExtension(path, ".shadersubgraph");

        private static bool IsInject(string path) =>
            HasExtension(path, ".hlsl") && OmniProductPaths.IsUnder(path, "Runtime/Sharders");

        private static bool HasExtension(string path, string extension) =>
            path != null && path.EndsWith(extension, StringComparison.OrdinalIgnoreCase);
    }
}
