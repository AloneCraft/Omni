using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Editor
{
    /// <summary>Examples のアセットを開いたときだけ、共通シーンを追加して比較を接続します。</summary>
    [InitializeOnLoad]
    internal static class OmniComparisonSceneLoader
    {
        internal static readonly string SharedCameraPath = OmniProductPaths.Combine("Verification/SharedScenes/3Cameras.unity");
        private static readonly string ExamplesDirectory = OmniProductPaths.Combine("Verification/Examples");
        private const string OwnedScenesKey = "Omni.Comparison.AutoOpenedScenes";
        private static readonly HashSet<string> s_Owned = new HashSet<string>(
            SessionState.GetString(OwnedScenesKey, "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries),
            StringComparer.Ordinal);
        private static readonly Dictionary<Scene, ulong> s_OriginalMasks = new Dictionary<Scene, ulong>();

        private static DistanceComparisonPresentation s_Presentation;
        private static string s_PendingPath;
        private static Scene s_LastActiveScene;
        private static bool s_ConnectRequested;
        private static bool s_Connecting;

        static OmniComparisonSceneLoader()
        {
            EditorSceneManager.sceneOpened += (_, _) => Schedule();
            EditorSceneManager.activeSceneChangedInEditMode += (_, _) => Schedule();
            EditorSceneManager.sceneClosing += OnSceneClosing;
            EditorSceneManager.sceneClosed += OnSceneClosed;
            EditorSceneManager.sceneSaving += OnSceneSaving;
            EditorSceneManager.sceneSaved += _ => Schedule();
            EditorApplication.update += UpdateConnection;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload += Disconnect;
            EditorApplication.quitting += Disconnect;
            Schedule();
        }

        [OnOpenAsset]
        private static bool OnOpenAsset(EntityId entityId, int line)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode ||
                PrefabStageUtility.GetCurrentPrefabStage() != null ||
                EditorUtility.EntityIdToObject(entityId) is not SceneAsset scene) return false;
            string path = AssetDatabase.GetAssetPath(scene);
            if (!IsExamplePath(path)) return false;
            s_PendingPath = path;
            Schedule();
            return true;
        }

        internal static DistanceComparisonPresentation GetPresentation(Scene sample)
        {
            return s_Presentation != null && s_Presentation.Sample != null &&
                s_Presentation.Sample.gameObject.scene == sample ? s_Presentation : null;
        }

        private static bool IsExamplePath(string path) =>
            !string.IsNullOrEmpty(path) && Path.GetDirectoryName(path)?.Replace('\\', '/') == ExamplesDirectory;

        private static void Schedule()
        {
            if (!s_Connecting) s_ConnectRequested = true;
        }

        private static void UpdateConnection()
        {
            Scene active = SceneManager.GetActiveScene();
            if (s_Connecting || (!s_ConnectRequested && active == s_LastActiveScene)) return;
            if (BuildPipeline.isBuildingPlayer || PrefabStageUtility.GetCurrentPrefabStage() != null ||
                EditorApplication.isCompiling || EditorApplication.isUpdating ||
                (EditorApplication.isPlayingOrWillChangePlaymode && !EditorApplication.isPlaying)) return;

            s_ConnectRequested = false;
            s_Connecting = true;
            try
            {
                if (s_PendingPath != null && !EditorApplication.isPlaying)
                {
                    string path = s_PendingPath;
                    s_PendingPath = null;
                    Scene scene = Open(path);
                    if (scene != SceneManager.GetActiveScene()) SceneManager.SetActiveScene(scene);
                }

                Scene sampleScene = SceneManager.GetActiveScene();
                if (!sampleScene.IsValid() || !sampleScene.isLoaded) return;
                if (GetPresentation(sampleScene) != null) return;
                Disconnect();
                if (!IsExamplePath(sampleScene.path))
                {
                    CloseUnusedScenes(new HashSet<string> { sampleScene.path });
                    return;
                }

                OmniComparisonSample sample = FindComponent<OmniComparisonSample>(sampleScene);
                if (sample == null) return;
                ConnectSample(sampleScene, sample);
            }
            catch (Exception exception)
            {
                Disconnect();
                Debug.LogError($"[Omni] {SceneManager.GetActiveScene().name} の比較を開けません。{exception.Message}");
            }
            finally
            {
                s_LastActiveScene = SceneManager.GetActiveScene();
                s_Connecting = false;
            }
        }

        private static void ConnectSample(Scene sampleScene, OmniComparisonSample sample)
        {
            var paths = new HashSet<string>(StringComparer.Ordinal) { sampleScene.path };
            var dependencies = new List<string>();
            foreach (OmniComparisonSample.SharedScene dependency in sample.SharedScenes)
            {
                string path = dependency?.Asset != null ? AssetDatabase.GetAssetPath(dependency.Asset) : string.Empty;
                if (string.IsNullOrEmpty(path))
                    throw new InvalidOperationException($"必須の共通シーン「{dependency?.AssetName ?? "未設定のシーン"}」が見つかりません。");
                if (path == sampleScene.path)
                    throw new InvalidOperationException($"「{dependency.AssetName}」自身を共通シーンに指定できません。");
                if (paths.Add(path)) dependencies.Add(path);
            }
            if (!paths.Contains(SharedCameraPath))
                throw new InvalidOperationException("必須の共通シーン「3Cameras.unity」が共通シーン一覧にありません。");

            var openedHere = new List<Scene>();
            try
            {
                var subjects = new List<Scene> { sampleScene };
                Scene cameraScene = default;
                foreach (string path in dependencies)
                {
                    Scene scene = SceneManager.GetSceneByPath(path);
                    if (!scene.isLoaded)
                    {
                        if (EditorApplication.isPlaying)
                            throw new InvalidOperationException($"Play 前に共通シーン「{Path.GetFileName(path)}」を開いてください。");
                        try { scene = Open(path); }
                        catch (Exception error)
                        {
                            throw new InvalidOperationException($"共通シーン「{Path.GetFileName(path)}」を開けません。{error.Message}", error);
                        }
                        openedHere.Add(scene);
                    }
                    if (path == SharedCameraPath) cameraScene = scene;
                    else subjects.Add(scene);
                }

                s_Presentation = FindComponent<DistanceComparisonPresentation>(cameraScene);
                if (s_Presentation == null)
                    throw new InvalidOperationException("3Cameras.unity に比較表示がありません。");
                ulong sampleMask = ReserveMask(subjects, preserveDefaultVisibility: true);
                ulong cameraMask = ReserveMask(new[] { cameraScene }, preserveDefaultVisibility: false);
                s_Presentation.Bind(sample, sampleMask, cameraMask);
                Omni.Logical.WarpCameraSelection.SetTransientComparisonCamera(s_Presentation.LogarithmicCamera);
                CloseUnusedScenes(paths);
                EditorApplication.QueuePlayerLoopUpdate();
                UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
            }
            catch
            {
                Disconnect();
                foreach (Scene scene in openedHere)
                {
                    if (scene.isLoaded && !scene.isDirty) EditorSceneManager.CloseScene(scene, true);
                }
                throw;
            }
        }

        private static T FindComponent<T>(Scene scene) where T : Component
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.TryGetComponent(out T component)) return component;
            }
            return null;
        }

        private static Scene Open(string path)
        {
            Scene scene = SceneManager.GetSceneByPath(path);
            if (scene.isLoaded) return scene;
            bool wasInHierarchy = EditorSceneManager.GetSceneManagerSetup().Any(setup => setup.path == path);
            scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            if (!wasInHierarchy && s_Owned.Add(path)) SaveOwnership();
            return scene;
        }

        private static ulong ReserveMask(IEnumerable<Scene> scenes, bool preserveDefaultVisibility)
        {
            ulong bit = EditorSceneManager.CalculateAvailableSceneCullingMask();
            if (bit == 0) throw new InvalidOperationException("比較表示に使えるシーンのカリングビットがありません。");
            foreach (Scene scene in scenes)
            {
                ulong previous = EditorSceneManager.GetSceneCullingMask(scene);
                s_OriginalMasks.Add(scene, previous);
                // Game View の UI を描けるようにしたまま、CPU の表示面を Scene View から外します。
                ulong visibility = preserveDefaultVisibility ? previous : previous & ~SceneCullingMasks.MainStageSceneViewObjects;
                EditorSceneManager.SetSceneCullingMask(scene, visibility | bit);
            }
            return bit;
        }

        private static void Disconnect()
        {
            Omni.Logical.WarpCameraSelection.SetTransientComparisonCamera(null);
            if (s_Presentation != null) s_Presentation.Unbind();
            s_Presentation = null;
            foreach ((Scene scene, ulong mask) in s_OriginalMasks)
            {
                if (scene.IsValid() && scene.isLoaded) EditorSceneManager.SetSceneCullingMask(scene, mask);
            }
            s_OriginalMasks.Clear();
        }

        private static void CloseUnusedScenes(HashSet<string> keep)
        {
            if (EditorApplication.isPlaying) return;
            foreach (string path in s_Owned.ToArray())
            {
                if (keep.Contains(path)) continue;
                Scene scene = SceneManager.GetSceneByPath(path);
                if (scene.isLoaded && !scene.isDirty && scene != SceneManager.GetActiveScene())
                    EditorSceneManager.CloseScene(scene, true);
            }
        }

        private static void OnSceneSaving(Scene scene, string path)
        {
            if (s_OriginalMasks.ContainsKey(scene)) Disconnect();
        }

        private static void OnSceneClosing(Scene scene, bool removing)
        {
            if (s_OriginalMasks.ContainsKey(scene)) Disconnect();
        }

        private static void OnSceneClosed(Scene scene)
        {
            if (s_Owned.Remove(scene.path)) SaveOwnership();
        }

        private static void SaveOwnership() => SessionState.SetString(OwnedScenesKey, string.Join("\n", s_Owned));

        private static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingEditMode || change == PlayModeStateChange.ExitingPlayMode)
            {
                s_ConnectRequested = false;
                Disconnect();
            }
            else Schedule();
        }
    }
}
