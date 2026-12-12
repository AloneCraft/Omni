using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.VFX;

namespace Omni.Converter
{
    /// <summary>
    /// VFX の Radial のパッチ（<see cref="RadialVfxImportHook"/>）を、注入シェーダーの変更と、フックより前に取り込まれた「使う VFX」へ行き渡らせます。
    /// <para>
    /// ・注入シェーダー（<see cref="RadialVfxImportHook.InjectDirectory"/> の HLSL）が変わったら、依存の hash を更新して Refresh します
    ///   （hash に依存する VFX が取り込み直されます）。
    /// ・ドメインの読み込み、Scene を開く・保存する、Build Settings の Scene の一覧が変わる、のたびに、使う VFX（<see cref="RadialVfxUsage"/>:
    ///   読み込み済みの Scene と、Build Settings の Radial Scene が参照する VFX）のうち、描画シェーダーにパッチが無いもの
    ///   （フックより前に取り込まれたもの）を取り込み直します。プロジェクトの全ての VFX は取り込み直しません（IMPORT-SPEED-001、
    ///   2026-10-09 のユーザー判断の案C）。Resources・Addressables・コードからだけ読み込む未適用 VFX は、Project ウィンドウで
    ///   対象の .vfx を取り込み直します。未適用の一覧は <see cref="RadialVfxPatchCensus"/> が提供します。
    /// ・Build Settings の Scene の依存を辿るのは、依存の hash か有効な Scene の一覧が、前回の確認（<c>Library/OmniRadialVfxPatch.hash</c>）から
    ///   変わったときだけです。読み込み済みの Scene は毎回確かめます。
    /// ・取り込み・削除・移動のあった <c>.vfx</c> は、<see cref="RadialVfxPatchCensus"/> の結果から外します（次の表示で数え直します）。
    /// どれも Camera や Repaint の中からは行わず、描画が落ち着いた delayCall で行います。
    /// </para>
    /// </summary>
    internal sealed class RadialVfxAssetPostprocessor : AssetPostprocessor
    {
        private const string MigrationMarkerPath = "Library/OmniRadialVfxPatch.hash";
        private static bool s_RefreshScheduled, s_MigrationScheduled;

        // 取り込み直してもパッチが付かなかった使う VFX です。同じ依存の hash の間は、待機中の取り込み直しで再び試しません
        // （Scene を開くたびに同じ失敗を繰り返さないため）。切替と Player Build は、変わらず Fail Closed で止めます。
        private static readonly HashSet<string> s_FailedPaths = new HashSet<string>(StringComparer.Ordinal);
        private static string s_FailedHash;

        [InitializeOnLoadMethod]
        private static void Initialize()
        {
            EditorSceneManager.sceneOpened -= OnSceneOpened;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorSceneManager.sceneSaved -= OnSceneSaved;
            EditorSceneManager.sceneSaved += OnSceneSaved;
            EditorBuildSettings.sceneListChanged -= ScheduleMigration;
            EditorBuildSettings.sceneListChanged += ScheduleMigration;
            ScheduleMigration();
        }

        private static void OnSceneOpened(Scene scene, OpenSceneMode mode) => ScheduleMigration();

        private static void OnSceneSaved(Scene scene) => ScheduleMigration();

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
            RadialVfxPatchCensus.Forget(Concat(importedAssets, deletedAssets, movedAssets, movedFromAssetPaths));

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
            if (!string.Equals(s_FailedHash, hash, StringComparison.Ordinal))
            {
                s_FailedHash = hash;
                s_FailedPaths.Clear();
            }

            string buildKey = RadialVfxUsage.BuildScenesKeyForEditor(hash);
            bool includeBuildScenes = !MarkerMatches(buildKey);
            // パッチの無いものだけを渡します（全てパッチ済みなら、依存の hash の計算も取り込みもしない）。
            var stale = new List<string>();
            foreach (string path in RadialVfxUsage.CollectForEditor(includeBuildScenes))
            {
                if (s_FailedPaths.Contains(path)) continue;
                VisualEffectAsset asset = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(path);
                if (asset == null) continue;
                RadialVfxBackend.CountPatchedShaders(asset, out int renderShaders, out int patchedShaders);
                if (patchedShaders < renderShaders) stale.Add(path);
            }

            if (stale.Count > 0 &&
                !RadialVfxBackend.GenerateForAssetPaths(stale, out string error, out List<string> failedPaths))
            {
                // 失敗は Console に1回出し、Build の印は書きます（失敗した資産の Player Build は RadialVfxBuildValidator が止めます）。
                Debug.LogError("[Omni VFX] " + error);
                s_FailedPaths.UnionWith(failedPaths);
            }

            if (!includeBuildScenes) return;
            try
            {
                File.WriteAllText(MigrationMarkerPath, buildKey);
            }
            catch (IOException exception)
            {
                Debug.LogWarning("[Omni VFX] 確認済みの印を書けませんでした: " + exception.Message);
            }
        }

        private static bool MarkerMatches(string buildKey)
        {
            try
            {
                return File.Exists(MigrationMarkerPath) &&
                    string.Equals(File.ReadAllText(MigrationMarkerPath), buildKey, StringComparison.Ordinal);
            }
            catch (IOException)
            {
                return false;
            }
        }

        private static IEnumerable<string> Concat(params string[][] lists)
        {
            foreach (string[] list in lists)
            {
                if (list == null) continue;
                foreach (string path in list) yield return path;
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
