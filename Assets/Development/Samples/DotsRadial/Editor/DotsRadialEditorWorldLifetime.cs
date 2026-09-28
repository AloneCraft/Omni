using Unity.Entities;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Development.DotsRadial.Editor
{
    /// <summary>
    /// 3D Research Baseと2D Laboratoryの編集用Entityを、現在のEditor Worldへ一重に所有させます。
    /// SceneにGeometry GameObjectを保存せず、Play移行とScene終了前に編集用Entityを解放します。
    /// </summary>
    [InitializeOnLoad]
    internal static class DotsRadialEditorWorldLifetime
    {
        private static World s_ObservedWorld;
        private static bool s_RefreshRequired = true;
        private static bool s_PlayTransition;

        static DotsRadialEditorWorldLifetime()
        {
            EditorSceneManager.sceneOpened -= OnSceneOpened;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorSceneManager.sceneClosing -= OnSceneClosing;
            EditorSceneManager.sceneClosing += OnSceneClosing;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            EditorApplication.update -= Update;
            EditorApplication.update += Update;
            AssemblyReloadEvents.beforeAssemblyReload -= BeforeAssemblyReload;
            AssemblyReloadEvents.beforeAssemblyReload += BeforeAssemblyReload;

            // Domain Reload直後はSceneとDefault Worldの復旧順が一定ではありません。
            // 最初のEditor updateで実際にロードされたSceneとWorldを照合します。
            DotsRadialSceneViewInitialFramer.ScheduleForInitialEditorSession();
        }

        private static void OnSceneOpened(Scene scene, OpenSceneMode mode)
        {
            if (!IsSampleScene(scene))
            {
                return;
            }

            s_RefreshRequired = true;
            if (!s_PlayTransition && !EditorApplication.isPlayingOrWillChangePlaymode)
            {
                DotsRadialSceneViewInitialFramer.ScheduleForScene(scene);
            }
        }

        private static void OnSceneClosing(Scene scene, bool removingScene)
        {
            // sceneClosingの時点でisLoadedが既に落ちたUnity版でも旧要求を消します。
            if (!IsSampleScenePath(scene))
            {
                return;
            }

            DotsRadialSceneViewInitialFramer.CancelForScene(scene);
            ReleaseSceneOwners(scene);
            s_RefreshRequired = true;
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            switch (state)
            {
                case PlayModeStateChange.ExitingEditMode:
                    s_PlayTransition = true;
                    DotsRadialSceneViewInitialFramer.Cancel();
                    EditorApplication.delayCall -= EnsureLoadedPlayOwners;
                    ReleaseLoadedOwners();
                    s_ObservedWorld = null;
                    s_RefreshRequired = true;
                    break;
                case PlayModeStateChange.EnteredPlayMode:
                    // Reloadを両方無効にするとOnEnableが再実行されません。Play用Worldが
                    // 世代交代した場合も同じ場合も、この境界で実Entityを一重に復元します。
                    EnsureLoadedPlayOwners();
                    EditorApplication.delayCall -= EnsureLoadedPlayOwners;
                    EditorApplication.delayCall += EnsureLoadedPlayOwners;
                    break;
                case PlayModeStateChange.ExitingPlayMode:
                    EditorApplication.delayCall -= EnsureLoadedPlayOwners;
                    break;
                case PlayModeStateChange.EnteredEditMode:
                    // Scene Reload無効時にも残存Bootstrapを現在のWorldへ直接復帰します。
                    // RestoreLoadedOwnersAfterEditorWorldReset()は以前のStress Presetを
                    // 一度生成し得るため、編集時はGallery固定のEnsureだけを使用します。
                    s_PlayTransition = false;
                    EditorApplication.delayCall -= EnsureLoadedPlayOwners;
                    s_ObservedWorld = null;
                    s_RefreshRequired = true;
                    break;
            }
        }

        private static void Update()
        {
            if (s_PlayTransition || EditorApplication.isPlayingOrWillChangePlaymode ||
                EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                return;
            }

            if (!HasLoadedSampleScene())
            {
                s_ObservedWorld = null;
                s_RefreshRequired = false;
                DotsRadialSceneViewInitialFramer.Cancel();
                return;
            }

            World currentWorld = World.DefaultGameObjectInjectionWorld;
            if (s_RefreshRequired || currentWorld == null || !currentWorld.IsCreated ||
                !ReferenceEquals(s_ObservedWorld, currentWorld))
            {
                DefaultWorldInitialization.DefaultLazyEditModeInitialize();
                currentWorld = World.DefaultGameObjectInjectionWorld;
                if (currentWorld == null || !currentWorld.IsCreated)
                {
                    return;
                }

                EnsureLoadedOwners();
                s_ObservedWorld = currentWorld;
                s_RefreshRequired = false;
            }

            DotsRadialBootstrap.RefreshActiveEditorPreviewProxies();
            DotsRadialSceneViewInitialFramer.Update();
        }

        private static bool HasLoadedSampleScene()
        {
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                if (IsSampleScene(SceneManager.GetSceneAt(index)))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsSampleScene(Scene scene)
        {
            return IsSampleScenePath(scene) && scene.isLoaded;
        }

        private static bool IsSampleScenePath(Scene scene)
        {
            return scene.IsValid() &&
                   (scene.path == DotsRadialSampleBuilder.ThreeDimensionalScenePath ||
                    scene.path == DotsRadialSampleBuilder.TwoDimensionalScenePath);
        }

        private static void EnsureLoadedOwners()
        {
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene scene = SceneManager.GetSceneAt(index);
                if (!IsSampleScene(scene))
                {
                    continue;
                }

                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    foreach (DotsRadialBootstrap owner in
                             root.GetComponentsInChildren<DotsRadialBootstrap>(true))
                    {
                        if (owner != null && owner.isActiveAndEnabled)
                        {
                            owner.EnsureEditorPreview();
                        }
                    }

                    foreach (DotsRadial2DBootstrap owner in
                             root.GetComponentsInChildren<DotsRadial2DBootstrap>(true))
                    {
                        if (owner != null && owner.isActiveAndEnabled)
                        {
                            owner.EnsureEditorPreview();
                        }
                    }
                }
            }
        }

        private static void EnsureLoadedPlayOwners()
        {
            EditorApplication.delayCall -= EnsureLoadedPlayOwners;
            if (!Application.isPlaying)
            {
                return;
            }

            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene scene = SceneManager.GetSceneAt(index);
                if (!IsSampleScene(scene))
                {
                    continue;
                }

                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    foreach (DotsRadialBootstrap owner in
                             root.GetComponentsInChildren<DotsRadialBootstrap>(true))
                    {
                        if (owner != null && owner.isActiveAndEnabled)
                        {
                            owner.EnsurePlayAfterEditorPreviewRelease();
                        }
                    }

                    foreach (DotsRadial2DBootstrap owner in
                             root.GetComponentsInChildren<DotsRadial2DBootstrap>(true))
                    {
                        if (owner != null && owner.isActiveAndEnabled)
                        {
                            owner.EnsurePlayAfterEditorPreviewRelease();
                        }
                    }
                }
            }
        }

        private static void ReleaseLoadedOwners()
        {
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                ReleaseSceneOwners(SceneManager.GetSceneAt(index));
            }
        }

        private static void ReleaseSceneOwners(Scene scene)
        {
            if (!IsSampleScene(scene))
            {
                return;
            }

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (DotsRadialBootstrap owner in
                         root.GetComponentsInChildren<DotsRadialBootstrap>(true))
                {
                    owner?.ReleaseEditorPreview();
                }

                foreach (DotsRadial2DBootstrap owner in
                         root.GetComponentsInChildren<DotsRadial2DBootstrap>(true))
                {
                    owner?.ReleaseEditorPreview();
                }
            }
        }

        private static void BeforeAssemblyReload()
        {
            EditorApplication.delayCall -= EnsureLoadedPlayOwners;
            DotsRadialSceneViewInitialFramer.Cancel();
            if (!EditorApplication.isPlayingOrWillChangePlaymode)
            {
                ReleaseLoadedOwners();
            }

            EditorSceneManager.sceneOpened -= OnSceneOpened;
            EditorSceneManager.sceneClosing -= OnSceneClosing;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.update -= Update;
            AssemblyReloadEvents.beforeAssemblyReload -= BeforeAssemblyReload;
        }
    }
}
