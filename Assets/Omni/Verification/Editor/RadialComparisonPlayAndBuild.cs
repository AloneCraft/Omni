using System;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// PlayとPlayer Buildで、比較SceneのRadialの列をRadial版へ差し替えます（<see cref="RadialComparisonScope"/>）。
    /// </summary>
    /// <remarks>
    /// 比較Sceneは元（URP）のMaterialだけを保存します。Lightingの検証のように実行中にURPとRadialを切り替えて見比べる
    /// Sceneは、実行の前にRadial版が要ります。Playでは開始時とPlay中に読み込まれたSceneへ、Player Buildでは
    /// Build用のSceneの写しへ差し替えます。どちらも元のSceneファイルは変えません（PlayのSceneは終了で捨てられる）。
    /// Radial版は<c>Assets/Radial</c>に作る追跡しない生成物で、Player Buildの前にRadial版の候補を用意します。
    /// </remarks>
    [InitializeOnLoad]
    internal static class RadialComparisonPlayAndBuild
    {
        static RadialComparisonPlayAndBuild()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.EnteredPlayMode)
            {
                return;
            }

            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                ApplyForPlay(SceneManager.GetSceneAt(index));
            }
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (EditorApplication.isPlaying)
            {
                ApplyForPlay(scene);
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

    /// <summary>Player Buildの前にRadial版の候補を用意し、Build用の比較SceneのRadialの列を差し替えます。</summary>
    internal sealed class RadialComparisonBuildProcessor : IPreprocessBuildWithReport, IProcessSceneWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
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
            if (report == null || !BuildPipeline.isBuildingPlayer)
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
