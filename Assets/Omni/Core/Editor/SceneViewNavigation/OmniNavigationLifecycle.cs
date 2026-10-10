using Omni.Editor.State;
using Omni.Editor.SceneViewOrtho;
using UnityEditor;
using UnityEditor.SceneManagement;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// Scene Viewごとの統一Navigator・自由飛行・Orthographicハンドルの一時状態を、
    /// シーン／プレハブステージ／Play Modeの切替時にリセットします。
    /// </summary>
    /// <remarks>
    /// <para>
    /// Domain Reload・再コンパイルとScene Viewを閉じた場合は既存の仕組みが無償で満たします
    /// （<c>OmniViewStateRegistry</c>が<c>AssemblyReloadEvents.beforeAssemblyReload</c>で
    /// <c>ClearTransientStates</c>を呼び<c>OmniViewState</c>ごと破棄、閉じたScene Viewは
    /// 弱参照で回収されます）。ここではScene切替・Prefab Stage切替・Play Mode出入りだけを扱います。
    /// </para>
    /// <para>
    /// ジェスチャーのhotControlと飛行中に抑止したUnity標準速度は、それぞれの所有者
    /// （<see cref="OmniSceneNavigationGestureRouter"/>と<see cref="OmniFreeFlightDriver"/>）を
    /// 経由してここで同時に解放します。
    /// </para>
    /// </remarks>
    [InitializeOnLoad]
    internal static class OmniNavigationLifecycle
    {
        static OmniNavigationLifecycle()
        {
            // Domain Reloadのたびに静的コンストラクタが走るので、必ず解除してから購読します。
            // OmniViewStateRegistryと同じ作法です。
            EditorSceneManager.sceneOpened -= OnSceneOpened;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorSceneManager.sceneClosed -= OnSceneClosed;
            EditorSceneManager.sceneClosed += OnSceneClosed;
            EditorSceneManager.newSceneCreated -= OnNewSceneCreated;
            EditorSceneManager.newSceneCreated += OnNewSceneCreated;
            EditorSceneManager.activeSceneChangedInEditMode -= OnActiveSceneChanged;
            EditorSceneManager.activeSceneChangedInEditMode += OnActiveSceneChanged;
            PrefabStage.prefabStageOpened -= OnPrefabStageChanged;
            PrefabStage.prefabStageOpened += OnPrefabStageChanged;
            PrefabStage.prefabStageClosing -= OnPrefabStageChanged;
            PrefabStage.prefabStageClosing += OnPrefabStageChanged;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        /// <summary>開いている全Scene Viewの飛行・接近・Trackball Orbitの一時状態を初期値へ戻します。</summary>
        internal static void ResetAll()
        {
            // 旧Trackball状態も解放して互換性を保つが、実際の入力は統一ルーターが所有する。
            OmniTrackballOrbitDriver.ResetAll();
            OmniSceneNavigationGestureRouter.ResetAll();

            foreach (SceneView sceneView in SceneView.sceneViews)
            {
                if (sceneView == null)
                {
                    continue;
                }

                OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
                if (state == null)
                {
                    continue;
                }

                OrthoIdentityRegionHandle.Cancel(state);
                OmniFreeFlightDriver.Cancel(sceneView, state);
                state.FlightSpeedStep = 0;
                state.FlightScrollAccumulator = 0.0;
                state.FlightLastFrameTime = 0.0;
                state.FlightWasFlying = false;
                state.ApproachScrollAccumulator = 0.0;
            }
        }

        private static void OnSceneOpened(
            UnityEngine.SceneManagement.Scene scene, OpenSceneMode mode)
        {
            ResetAll();
            OmniSceneViewSceneRecovery.NotifySceneGenerationChanged();
        }

        private static void OnSceneClosed(UnityEngine.SceneManagement.Scene scene)
        {
            ResetAll();
            OmniSceneViewSceneRecovery.NotifySceneGenerationChanged();
        }

        private static void OnNewSceneCreated(
            UnityEngine.SceneManagement.Scene scene, NewSceneSetup setup, NewSceneMode mode)
        {
            ResetAll();
            OmniSceneViewSceneRecovery.NotifySceneGenerationChanged();
        }

        private static void OnActiveSceneChanged(
            UnityEngine.SceneManagement.Scene previous,
            UnityEngine.SceneManagement.Scene next)
        {
            ResetAll();
            OmniSceneViewSceneRecovery.NotifySceneGenerationChanged();
        }

        private static void OnPrefabStageChanged(PrefabStage stage)
        {
            ResetAll();
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            ResetAll();
        }
    }
}
