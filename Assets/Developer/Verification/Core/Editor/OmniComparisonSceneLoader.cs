using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Omni.Verification.Editor.AxisTests;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Editor
{
    /// <summary>比較用のアセットを開いたとき、共通シーンを追加してカメラを接続します。</summary>
    [InitializeOnLoad]
    internal static class OmniComparisonSceneLoader
    {
        internal static readonly string SharedCameraPath = OmniProductPaths.Combine("Verification/SharedScenes/3Cameras.unity");
        private static readonly string ExamplesDirectory = OmniProductPaths.Combine("Verification/Examples");
        internal const string DevelopmentExamplesDirectory = "Assets/Developer/Verification/Integration/Examples";
        internal const string TransientSamplePath = "Assets/Developer/Verification/Core/Editor/AxisTests/ComparisonScratch.unity";
        private const string OwnedScenesKey = "Omni.Comparison.AutoOpenedScenes";
        private static readonly HashSet<string> s_Owned = new HashSet<string>(
            SessionState.GetString(OwnedScenesKey, "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries),
            StringComparer.Ordinal);
        private static readonly Dictionary<Scene, ulong> s_OriginalMasks = new Dictionary<Scene, ulong>();

        private static DistanceComparisonPresentation s_Presentation;
        private static IDisposable s_ApvEnvironment;
        private static string s_PendingPath;
        private static Scene s_LastActiveScene;
        private static Scene s_TransientSample;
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

        internal static bool IsExamplePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string directory = Path.GetDirectoryName(path)?.Replace('\\', '/');
            return directory == ExamplesDirectory || directory == DevelopmentExamplesDirectory;
        }

        /// <summary>組み合わせテストが所有する一時シーンを接続対象にします。</summary>
        internal static void SetTransientSample(Scene scene)
        {
            if (scene.IsValid() && (!scene.isLoaded ||
                (!string.IsNullOrEmpty(scene.path) && scene.path != TransientSamplePath)))
                throw new ArgumentException("比較用の一時シーンを指定してください。", nameof(scene));
            s_TransientSample = scene;
            Schedule();
        }

        internal static void ReleaseTransientDependencies()
        {
            SetTransientSample(default);
            Scene active = SceneManager.GetActiveScene();
            var keep = new HashSet<string>(StringComparer.Ordinal) { active.path };
            var sample = IsExamplePath(active.path) ? FindComponent<OmniComparisonSample>(active) : null;
            if (sample != null)
            {
                foreach (OmniComparisonSample.SharedScene dependency in sample.SharedScenes)
                {
                    if (dependency?.Asset != null) keep.Add(AssetDatabase.GetAssetPath(dependency.Asset));
                }
            }
            CloseUnusedScenes(keep);
        }

        private static void Schedule()
        {
            if (!s_Connecting) s_ConnectRequested = true;
        }

        private static void UpdateConnection()
        {
            Scene active = SceneManager.GetActiveScene();
            if (s_Connecting || (!s_ConnectRequested && active == s_LastActiveScene)) return;
            if (BasicsComparisonSceneBuilder.IsBuildingExamples || BuildPipeline.isBuildingPlayer || PrefabStageUtility.GetCurrentPrefabStage() != null ||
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
                if (!IsExamplePath(sampleScene.path) && sampleScene != s_TransientSample)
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
                s_ApvEnvironment = ComparisonAxisApvFixture.OpenEnvironment(subjects);
                ulong sampleMask = ReserveMask(subjects, preserveDefaultVisibility: true);
                ulong cameraMask = ReserveMask(new[] { cameraScene }, preserveDefaultVisibility: false);
                if (!Application.isPlaying)
                    RadialComparisonPlayAndBuild.PrepareEditScene(sampleScene);
                long generation = s_Presentation.Prepare(sample, sampleMask, cameraMask);
                DecalRegistration.Connect(subjects);
                Omni.Logical.WarpCameraSelection.SetTransientComparisonCamera(s_Presentation.LogarithmicCamera);
                CloseUnusedScenes(paths);
                Omni.BatchRendering.RadialSceneBatchRendererService.ProcessPendingChanges();
                s_Presentation.Publish(generation);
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
                SetSceneCullingMask(scene, visibility | bit);
            }
            return bit;
        }

        private static void SetSceneCullingMask(Scene scene, ulong mask)
        {
            if (EditorSceneManager.GetSceneCullingMask(scene) != mask)
            {
                EditorSceneManager.SetSceneCullingMask(scene, mask);
                // BRG の DrawRange も、比較シーンへの接続と解除でマスクを取り直す。
                Omni.BatchRendering.RadialSceneBatchRendererService.RequestRebuild();
            }
            DecalRegistration.RefreshMasks(scene);
        }

        private static class DecalRegistration
        {
            private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            private static readonly FieldInfo SharedManager = typeof(DecalRendererFeature).GetField(
                "sharedDecalEntityManager", BindingFlags.Static | BindingFlags.NonPublic);
            private static readonly FieldInfo Manager = SharedManager?.FieldType.GetField("m_DecalEntityManager", Instance);
            private static readonly FieldInfo Chunks = Manager?.FieldType.GetField("entityChunks", Instance);
            private static readonly Type Chunk = Chunks?.FieldType.GetGenericArguments().SingleOrDefault();
            private static readonly FieldInfo Projectors = Chunk?.GetField("decalProjectors", Instance);
            private static readonly PropertyInfo Count = Chunk?.GetProperty("count", Instance);
            private static readonly PropertyInfo Entity = typeof(DecalProjector).GetProperty("decalEntity", Instance);
            private static readonly MethodInfo Add = SharedManager?.FieldType.GetMethod("OnDecalAdd", Instance);
            private static readonly object EmptyEntity = Entity != null ? Activator.CreateInstance(Entity.PropertyType) : null;

            private static DecalProjector[] s_Projectors = Array.Empty<DecalProjector>();
            private static object s_ObservedManager;
            private static bool s_ObservedManagerSet;

            internal static void Connect(IEnumerable<Scene> scenes)
            {
                if (Projectors == null || Count == null || Entity == null || Add == null) return;
                s_Projectors = scenes.SelectMany(FindProjectors).ToArray();
                if (s_Projectors.Length != 0) RenderPipelineManager.beginCameraRendering += BeforeCamera;
            }

            internal static void Disconnect()
            {
                RenderPipelineManager.beginCameraRendering -= BeforeCamera;
                s_Projectors = Array.Empty<DecalProjector>();
                s_ObservedManager = null;
                s_ObservedManagerSet = false;
            }

            internal static void RefreshMasks(Scene scene)
            {
                DecalProjector[] sceneProjectors = FindProjectors(scene).ToArray();
                if (sceneProjectors.Length == 0 || Projectors == null || Count == null) return;
                object shared = SharedManager.GetValue(null);
                object manager = shared != null ? Manager.GetValue(shared) : null;
                if (manager == null) return;
                var registered = FindRegistered(manager);
                foreach (DecalProjector projector in sceneProjectors)
                    if (registered.Contains(projector)) projector.material = projector.material;
            }

            private static IEnumerable<DecalProjector> FindProjectors(Scene scene) => scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<DecalProjector>())
                .Where(projector => projector.isActiveAndEnabled);

            private static void BeforeCamera(ScriptableRenderContext context, Camera camera)
            {
                if (s_Presentation == null || (camera != s_Presentation.StandardCamera &&
                    camera != s_Presentation.LogarithmicCamera)) return;
                object shared = SharedManager.GetValue(null);
                object manager = shared != null ? Manager.GetValue(shared) : null;
                if (s_ObservedManagerSet && ReferenceEquals(manager, s_ObservedManager)) return;
                s_ObservedManager = manager;
                s_ObservedManagerSet = true;

                // URP 17.6 の登録 ID は index/version だけです。Renderer を切り替えると、
                // 旧 manager の ID が新 manager の別の投影体と一致し、登録が飛ばされることがあります。
                var registered = manager != null ? FindRegistered(manager) : null;
                foreach (DecalProjector projector in s_Projectors)
                {
                    if (projector == null || !projector.isActiveAndEnabled) continue;
                    if (registered?.Contains(projector) == true)
                    {
                        projector.material = projector.material;
                        continue;
                    }

                    // 旧 ID で削除を通知すると別の投影体を消すため、ID を空にして登録だけを通知します。
                    Entity.SetValue(projector, EmptyEntity);
                    if (manager != null) Add.Invoke(shared, new object[] { projector });
                }
            }

            private static HashSet<DecalProjector> FindRegistered(object manager)
            {
                var registered = new HashSet<DecalProjector>();
                foreach (object chunk in (IEnumerable)Chunks.GetValue(manager))
                {
                    var projectors = (DecalProjector[])Projectors.GetValue(chunk);
                    int count = (int)Count.GetValue(chunk);
                    for (int index = 0; index < count; index++) registered.Add(projectors[index]);
                }
                return registered;
            }
        }

        private static void Disconnect()
        {
            DecalRegistration.Disconnect();
            Omni.Logical.WarpCameraSelection.SetTransientComparisonCamera(null);
            if (s_Presentation != null) s_Presentation.Unbind();
            s_Presentation = null;
            s_ApvEnvironment?.Dispose();
            s_ApvEnvironment = null;
            foreach ((Scene scene, ulong mask) in s_OriginalMasks)
            {
                if (scene.IsValid() && scene.isLoaded) SetSceneCullingMask(scene, mask);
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
            if (scene == s_TransientSample) s_TransientSample = default;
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
