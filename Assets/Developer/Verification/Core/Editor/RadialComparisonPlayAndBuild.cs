using System;
using System.Collections.Generic;
using Omni.Converter;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// Edit Mode、Play、Player Buildで、比較SceneのRadialの列をRadial版へ差し替えます（<see cref="RadialComparisonScope"/>）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 比較Sceneは元（URP）のMaterialだけを保存します。Edit Modeでは、比較Sceneを開くと次のEditor更新でRadialの列を差し替え、
    /// 保存の直前・閉じる時・Domain Reloadの前・Playへ入る前に元へ戻します（保存の後とEdit Modeへ戻った後に差し替え直す）。
    /// Sceneは未保存の変更にしません。差し替えている間にRadialの列のRendererのMaterialを手で替えると、戻す時に保存していた
    /// 元のMaterialへ戻ります。開いた直後に同じ処理の中でSceneを調べる自動化とテストは、差し替える前の状態を見ます。
    /// </para>
    /// <para>
    /// Playでは開始時とPlay中に読み込まれたSceneへ、Player BuildではBuild用のSceneの写しへ差し替えます（戻さない。
    /// PlayのSceneは終了で捨てられ、Buildの写しは元のSceneファイルではない）。Radial版は<c>Assets/Radial</c>に作る
    /// 追跡しない生成物で、Player Buildの前にRadial版の候補を用意します。
    /// </para>
    /// </remarks>
    [InitializeOnLoad]
    internal static class RadialComparisonPlayAndBuild
    {
        private static readonly Dictionary<Scene, RadialComparisonScope> s_EditScopes =
            new Dictionary<Scene, RadialComparisonScope>();

        static RadialComparisonPlayAndBuild()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            EditorSceneManager.sceneOpened -= OnSceneOpened;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorSceneManager.sceneSaving -= OnSceneSaving;
            EditorSceneManager.sceneSaving += OnSceneSaving;
            EditorSceneManager.sceneSaved -= OnSceneSaved;
            EditorSceneManager.sceneSaved += OnSceneSaved;
            EditorSceneManager.sceneClosing -= OnSceneClosing;
            EditorSceneManager.sceneClosing += OnSceneClosing;
            AssemblyReloadEvents.beforeAssemblyReload -= RestoreAllEditScopes;
            AssemblyReloadEvents.beforeAssemblyReload += RestoreAllEditScopes;
            // 起動時のScene復元とDomain Reloadの後は sceneOpened を通らないため、ロード済みSceneへ当て直します。
            ScheduleEditApply();
        }

        /// <summary>Edit Modeで差し替えている比較Sceneの数です。</summary>
        internal static int EditScopeCount => s_EditScopes.Count;

        private static void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            switch (change)
            {
                case PlayModeStateChange.ExitingEditMode:
                    // Play用のSceneは編集中の状態から作られるので、元のMaterialへ戻してから入ります。
                    RestoreAllEditScopes();
                    break;
                case PlayModeStateChange.EnteredPlayMode:
                    for (int index = 0; index < SceneManager.sceneCount; index++)
                    {
                        ApplyForPlay(SceneManager.GetSceneAt(index));
                    }
                    break;
                case PlayModeStateChange.EnteredEditMode:
                    ScheduleEditApply();
                    break;
            }
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (EditorApplication.isPlaying)
            {
                ApplyForPlay(scene);
            }
        }

        private static void OnSceneOpened(Scene scene, OpenSceneMode mode)
        {
            ScheduleEditApply();
        }

        private static void OnSceneSaving(Scene scene, string path)
        {
            RestoreEditScope(scene);
        }

        private static void OnSceneSaved(Scene scene)
        {
            ScheduleEditApply();
        }

        private static void OnSceneClosing(Scene scene, bool removingScene)
        {
            RestoreEditScope(scene);
        }

        private static void ScheduleEditApply()
        {
            EditorApplication.delayCall -= ApplyToLoadedScenesInEditMode;
            EditorApplication.delayCall += ApplyToLoadedScenesInEditMode;
        }

        private static void ApplyToLoadedScenesInEditMode()
        {
            if (Application.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode ||
                BuildPipeline.isBuildingPlayer)
            {
                return;
            }

            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                // コンパイルや取り込みの最中は、次の更新でやり直します（Domain Reloadなら静的コンストラクタが当て直す）。
                ScheduleEditApply();
                return;
            }

            int applied = s_EditScopes.Count;
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene scene = SceneManager.GetSceneAt(index);
                if (!RadialComparisonAssets.IsComparisonScene(scene))
                {
                    continue;
                }

                try
                {
                    PrepareEditScene(scene);
                }
                catch (Exception exception)
                {
                    Debug.LogWarning("[Omni] Could not show the Radial columns of a comparison scene: " +
                        scene.path + ". " + exception.Message);
                }
            }

            if (s_EditScopes.Count == applied)
            {
                return;
            }

            // 差し替えた Radial 版には、Scene BRG の補助の Material がまだ無い。次の描画の更新で一括描画が作り直される前に、
            // この場で用意します（QueueRefresh の予約では間に合わない）。
            try
            {
                Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
            }
            catch (InvalidOperationException exception)
            {
                Debug.LogWarning("[Omni] Could not prepare Scene BRG for the Radial columns: " + exception.Message);
            }
        }

        /// <summary>比較カメラを有効にする前に、対数列が描ける材質を揃えます。</summary>
        internal static void PrepareEditScene(Scene scene)
        {
            if (!s_EditScopes.ContainsKey(scene))
                s_EditScopes.Add(scene, RadialComparisonScope.Apply(scene));
        }

        private static void RestoreEditScope(Scene scene)
        {
            if (s_EditScopes.TryGetValue(scene, out RadialComparisonScope scope))
            {
                s_EditScopes.Remove(scene);
                scope.Dispose();
            }
        }

        private static void RestoreAllEditScopes()
        {
            var scopes = new List<RadialComparisonScope>(s_EditScopes.Values);
            s_EditScopes.Clear();
            for (int index = scopes.Count - 1; index >= 0; index--)
            {
                scopes[index].Dispose();
            }
        }

        private static void ApplyForPlay(Scene scene)
        {
            if (!RadialComparisonAssets.IsComparisonScene(scene))
            {
                return;
            }

            try
            {
                // PlayのSceneは終了で捨てられるので戻しません。
                RadialComparisonScope.Apply(scene);
            }
            catch (Exception exception)
            {
                Debug.LogError("[Omni] Could not apply the Radial columns of a comparison scene for Play: " +
                    scene.path + ". " + exception.Message);
            }
        }

        internal static void ApplyForBuild(Scene scene)
        {
            if (!RadialComparisonAssets.IsComparisonScene(scene))
            {
                return;
            }

            // Build用のSceneの写しなので戻しません。用意できなければBuildを止めます（Fail Closed）。
            RadialComparisonScope.Apply(scene);
        }
    }

    /// <summary>
    /// Player Buildの前にRadial版の候補を用意し、Build用の比較SceneのRadialの列を差し替えます。
    /// 対数を使わないPlayer Build（<see cref="OmniBuildRadialScope"/>。比較SceneはRadialCameraを持つので、含むビルドは対数を使う）では、
    /// Radial版を<c>Assets/Radial</c>へ作らず、何もしません。
    /// </summary>
    internal sealed class RadialComparisonBuildProcessor : IPreprocessBuildWithReport, IProcessSceneWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            if (OmniBuildRadialScope.IsStandardPlayerBuild(report))
            {
                return;
            }

            foreach (string path in RadialComparisonAssets.CandidatePaths)
            {
                if (AssetDatabase.LoadAssetAtPath<Material>(path) != null)
                {
                    RadialComparisonAssets.LoadRadialCandidate(path);
                }
            }
        }

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (report == null || !BuildPipeline.isBuildingPlayer ||
                OmniBuildRadialScope.IsStandardPlayerBuild(report))
            {
                return;
            }

            try
            {
                RadialComparisonPlayAndBuild.ApplyForBuild(scene);
            }
            catch (Exception exception)
            {
                throw new BuildFailedException(
                    "Could not apply the Radial columns of a comparison scene: " + scene.path + ". " +
                    exception.Message);
            }
        }
    }
}
