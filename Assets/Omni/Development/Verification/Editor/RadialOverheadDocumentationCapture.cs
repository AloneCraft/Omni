using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Omni.BatchRendering;
using Omni.Editor.Diagnostics;
using Omni.Editor.State;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    public static partial class LightingVerificationSceneBuilder
    {
        /// <summary>Play 中の Game View と、変形前の線を重ねた Scene View を同じカメラ位置で撮ります。</summary>
        public static IEnumerator CaptureRadialOverheadDocumentation(bool preview, Action<string> complete)
        {
            RequireQuietEditorForDocCapture();
            SceneView view = OpenOverheadCaptureView();
            var state = OmniViewStateRegistry.GetOrCreate(view);
            var oldSetup = EditorSceneManager.GetSceneManagerSetup();
            var oldBackend = RadialBatchRendererRegistry.Mode;
            var oldWarp = RadialGlobalRenderSystem.WarpEnabled;
            var oldEnterEnabled = EditorSettings.enterPlayModeOptionsEnabled;
            var oldEnter = EditorSettings.enterPlayModeOptions;
            var oldStartScene = EditorSceneManager.playModeStartScene;
            var oldSource = state.WarpCameraOverride;
            var oldSourceId = oldSource != null ? GlobalObjectId.GetGlobalObjectIdSlow(oldSource) : default;
            bool oldExplore = state.ExploreFromSceneView;
            bool oldFollow = state.FollowSourceCamera;
            bool oldConnection = state.ConnectionWireEnabled;
            bool oldGridXZ = state.GridShowPlaneXZ;
            bool oldGridXY = state.GridShowPlaneXY;
            bool oldGridYZ = state.GridShowPlaneYZ;
            var oldStandard = state.StandardDisplayMode;
            var oldRadial = state.RadialDisplayMode;
            bool oldOrtho = view.orthographic;
            bool old2D = view.in2DMode;
            var oldRotation = view.rotation;
            var oldPivot = view.pivot;
            float oldSize = view.size;
            bool oldGizmos = view.drawGizmos;
            bool hasLogicalPivot = OmniSceneViewVerification.TryGetAcceptancePivot(view, out var logicalPivot);
            string output = Path.GetFullPath(preview
                ? "TestResults/RadialMotionPreview/overhead-trial" : "TestResults/RadialMotionPreview/hd-staging");
            Directory.CreateDirectory(output);
            var reports = new List<string>();
            bool enteredPlayMode = false;
            void ObservePlayMode(PlayModeStateChange change)
            {
                if (change == PlayModeStateChange.EnteredPlayMode)
                    enteredPlayMode = true;
            }
            EditorApplication.playModeStateChanged += ObservePlayMode;
            try
            {
                // 撮影対象を先にロードし、その Scene のまま Unity の Play Mode へ移ります。
                EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload | EnterPlayModeOptions.DisableSceneReload;
                EditorSettings.enterPlayModeOptionsEnabled = true;
                EditorSceneManager.playModeStartScene = null;
                foreach (string name in new[] { "Terminal", "Oasis" })
                {
                    string scenePath = $"Assets/Scenes/{name}/{name}Scene.unity";
                    Scene editScene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                    Camera authoredCamera = FindOverheadCamera(editScene);
                    if (authoredCamera == null)
                        throw new InvalidOperationException("Scene に撮影用カメラがありません: " + scenePath);
                    Vector3 origin = authoredCamera.transform.position;
                    Quaternion rotation = authoredCamera.transform.rotation;
                    // デモ本編のシーン遷移で別のデモが先読みされないよう、今回の撮影中だけ止めます。
                    var loaders = editScene.GetRootGameObjects()
                        .SelectMany(root => root.GetComponentsInChildren<MonoBehaviour>(true))
                        .Where(loader => loader != null && loader.enabled && loader.GetType().FullName == "SceneLoader")
                        .ToArray();
                    foreach (MonoBehaviour loader in loaders)
                        loader.enabled = false;
                    enteredPlayMode = false;
                    EditorApplication.isPlaying = true;
                    yield return WaitForCaptureCondition(() => enteredPlayMode && EditorApplication.isPlaying &&
                        authoredCamera != null && SceneManager.GetSceneByPath(scenePath).isLoaded,
                        "Play Mode の Camera " + scenePath);
                    yield return null;
                    reports.Add(name + ": started Play Mode");
                    yield return RecordOverheadScene(name, view, state, output, preview, authoredCamera, origin, rotation, reports);
                    EditorApplication.isPlaying = false;
                    yield return WaitForCaptureCondition(() => !EditorApplication.isPlaying &&
                        !EditorApplication.isPlayingOrWillChangePlaymode, "Edit Mode");
                    foreach (MonoBehaviour loader in loaders)
                        if (loader != null)
                            loader.enabled = true;
                }
                complete(string.Join(Environment.NewLine, reports));
            }
            finally
            {
                EditorApplication.playModeStateChanged -= ObservePlayMode;
                if (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
                    EditorApplication.isPlaying = false;
                void Restore()
                {
                    EditorApplication.update -= RestoreWhenReady;
                    EditorSettings.enterPlayModeOptions = oldEnter;
                    EditorSettings.enterPlayModeOptionsEnabled = oldEnterEnabled;
                    EditorSceneManager.playModeStartScene = oldStartScene;
                    RadialGlobalRenderSystem.WarpEnabled = oldWarp;
                    RadialSceneBatchRendererService.SetMode(oldBackend);
                    EditorSceneManager.RestoreSceneManagerSetup(oldSetup);
                    RadialSceneBatchRendererService.ProcessPendingChanges();
                    if (view != null)
                    {
                        state.WarpCameraOverride = oldSource != null ? oldSource :
                            GlobalObjectId.GlobalObjectIdentifierToObjectSlow(oldSourceId) as Camera;
                        state.ExploreFromSceneView = oldExplore;
                        state.FollowSourceCamera = oldFollow;
                        state.ConnectionWireEnabled = oldConnection;
                        state.GridShowPlaneXZ = oldGridXZ;
                        state.GridShowPlaneXY = oldGridXY;
                        state.GridShowPlaneYZ = oldGridYZ;
                        state.StandardDisplayMode = oldStandard;
                        state.RadialDisplayMode = oldRadial;
                        view.drawGizmos = oldGizmos;
                        view.in2DMode = old2D;
                        view.LookAt(oldPivot, oldRotation, oldSize, oldOrtho, true);
                        if (hasLogicalPivot)
                            OmniSceneViewVerification.TryRestoreAcceptancePivot(view, logicalPivot, oldSize);
                        view.Close();
                    }
                }
                void RestoreWhenReady()
                {
                    if (!EditorApplication.isPlaying && !EditorApplication.isPlayingOrWillChangePlaymode)
                        Restore();
                }
                if (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
                    EditorApplication.update += RestoreWhenReady;
                else
                    Restore();
                File.WriteAllLines(Path.Combine(output, "overhead-report.txt"), reports);
            }
        }

        private static SceneView OpenOverheadCaptureView()
        {
            // 作業中の Scene View の幅を変えず、フォーカスを取らない撮影用ウィンドウを開きます。
            var method = typeof(EditorWindow).GetMethod("ShowPopupWithMode",
                BindingFlags.NonPublic | BindingFlags.Instance);
            if (method == null)
                throw new InvalidOperationException("撮影用 Scene View の開き方を確認できません。");
            var mode = Enum.Parse(method.GetParameters()[0].ParameterType, "Utility");
            var view = ScriptableObject.CreateInstance<SceneView>();
            view.titleContent = new GUIContent("Radial Overhead Capture");
            view.position = new Rect(80f, 70f, 1370f, 860f);
            try
            {
                method.Invoke(view, new[] { mode, (object)false });
                view.position = new Rect(80f, 70f, 1370f, 860f);
                return view;
            }
            catch
            {
                view.Close();
                throw;
            }
        }

        private static Camera FindOverheadCamera(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded)
                return null;
            return scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Where(camera => !camera.orthographic)
                .OrderByDescending(camera => camera.name == "MainCamera" || camera.CompareTag("MainCamera"))
                .ThenByDescending(camera => camera.isActiveAndEnabled).FirstOrDefault();
        }

        private static IEnumerator WaitForCaptureCondition(Func<bool> ready, string detail)
        {
            double deadline = EditorApplication.timeSinceStartup + 45;
            while (!ready())
            {
                if (EditorApplication.timeSinceStartup >= deadline)
                    throw new TimeoutException("撮影に必要な描画を確認できませんでした: " + detail);
                yield return null;
            }
        }

        private static IEnumerator RecordOverheadScene(string name, SceneView view, OmniViewState state,
            string output, bool preview, Camera source, Vector3 origin, Quaternion rotation, List<string> reports)
        {
            Scene scene = SceneManager.GetSceneByPath($"Assets/Scenes/{name}/{name}Scene.unity");
            Camera[] cameras = Camera.allCameras.Where(camera => camera.cameraType == CameraType.Game).ToArray();
            Camera gameCamera = CreateTerminalSsaoCamera(source, false, out GameObject owner, scene);
            owner.name = "Radial documentation camera";
            owner.transform.SetPositionAndRotation(origin, rotation);
            var radial = owner.AddComponent<RadialCamera>();
            radial.SetIdentityViewScale();
            gameCamera.enabled = true;
            float originalTimeScale = Time.timeScale;
            Time.timeScale = 0;
            var copies = new Dictionary<Material, Material>();
            var originals = new Dictionary<MeshRenderer, Material[]>();
            bool[] cameraEnabled = cameras.Select(camera => camera.enabled).ToArray();
            try
            {
                foreach (Camera camera in cameras)
                    camera.enabled = false;
                RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.Legacy);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                PrepareMotionMaterials(scene, name, copies, originals);
                RadialGlobalRenderSystem.WarpEnabled = true;
                RadialGlobalRenderSystem.MarkDirty();
                RadialGlobalRenderSystem.EnsureTargetsCollected();
                Omni.Logical.WarpCameraSelection.SetTransientComparisonCamera(gameCamera);
                state.WarpCameraOverride = gameCamera;
                state.OverlayHidden = false;
                state.ExploreFromSceneView = false;
                state.FollowSourceCamera = false;
                state.ConnectionWireEnabled = false;
                state.GridShowPlaneXZ = false;
                state.GridShowPlaneXY = false;
                state.GridShowPlaneYZ = false;
                state.StandardDisplayMode = OmniMeshDisplayMode.Wireframe;
                state.RadialDisplayMode = OmniMeshDisplayMode.Shading;
                if (Omni.Logical.WarpCameraSelection.Resolve(state) != gameCamera)
                    throw new InvalidOperationException("俯瞰の圧縮中心を Game View のカメラへ設定できません。");
                view.drawGizmos = false;
                Quaternion downward = Quaternion.LookRotation(Vector3.down, Vector3.forward);
                float height = name == "Terminal" ? 28f : 38f;
                if (!OmniSceneViewVerification.TryConfigureViewForAutomation(view, origin, height, downward, out string failure))
                    throw new InvalidOperationException(failure);

                string stem = Path.Combine(output, name.ToLowerInvariant() + "-overhead");
                using var recorder = new OverheadFrameRecorder(view, gameCamera, stem);
                int[] frames = preview ? new[] { 0, 45, 89 } : Enumerable.Range(0, 90).ToArray();
                foreach (int frame in frames)
                {
                    Vector3 offset = (rotation * Vector3.right * 0.8f + rotation * Vector3.forward * 0.6f) *
                        ((name == "Terminal" ? 2f : 3f) * Mathf.SmoothStep(-1f, 1f, Mathf.Clamp01((frame - 8f) / 73f)));
                    Vector3 position = origin + offset;
                    owner.transform.SetPositionAndRotation(position, rotation);
                    Vector3 observer = position + height * Vector3.up;
                    if (!Omni.Logical.Position3.TryFromFloat3(new Unity.Mathematics.float3(observer.x, observer.y, observer.z),
                            out var logical) ||
                        !OmniSceneViewVerification.TryMoveLogicalCameraForAutomation(view, logical, downward, out failure))
                        throw new InvalidOperationException("俯瞰カメラを配置できません: " + failure);
                    // 姿勢を変えずに Scene View の次の描画を待ち、同じ Repaint で Game View を描きます。
                    recorder.Request(frame);
                    yield return WaitForCaptureCondition(() => recorder.Ready, name + " frame " + frame);
                    recorder.ThrowIfFailed();
                }
                reports.Add($"{name}: frames={frames.Length}; height={height}; mappedMeshes={originals.Count}; {recorder.SourceSize}");
            }
            finally
            {
                Time.timeScale = originalTimeScale;
                Omni.Logical.WarpCameraSelection.SetTransientComparisonCamera(null);
                for (int i = 0; i < cameras.Length; i++)
                    if (cameras[i] != null)
                        cameras[i].enabled = cameraEnabled[i];
                foreach (var entry in originals)
                    if (entry.Key != null)
                        entry.Key.sharedMaterials = entry.Value;
                Object.DestroyImmediate(owner);
                foreach (Material material in copies.Values)
                    if (material != null)
                        Object.DestroyImmediate(material);
            }
        }

        private sealed class OverheadFrameRecorder : IDisposable
        {
            private const int Width = 1280;
            private const int Height = 720;
            private readonly SceneView view;
            private readonly Camera gameCamera;
            private readonly string path;
            private readonly RenderTexture staging = RenderTexture.GetTemporary(Width, Height, 0, RenderTextureFormat.ARGB32);
            private readonly Texture2D image = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
            private readonly FileStream gameFile;
            private readonly FileStream sceneFile;
            private readonly FileStream wireFile;
            private readonly FieldInfo sceneTarget = typeof(SceneView).GetField("m_SceneTargetTexture", BindingFlags.Instance | BindingFlags.NonPublic);
            private readonly Type gameViewType = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView", true);
            private readonly FieldInfo gameTarget = typeof(EditorWindow).Assembly.GetType("UnityEditor.PlayModeView", true)
                .GetField("m_TargetTexture", BindingFlags.Instance | BindingFlags.NonPublic);
            private int index;
            private bool sceneDone;
            private bool wireDone;
            private bool gameDone;
            private Exception error;
            internal bool Ready { get; private set; } = true;
            internal string SourceSize { get; private set; }

            public OverheadFrameRecorder(SceneView view, Camera gameCamera, string path)
            {
                this.view = view;
                this.gameCamera = gameCamera;
                this.path = path;
                gameFile = File.Create(path + "-game.rgba");
                sceneFile = File.Create(path + "-scene.rgba");
                wireFile = File.Create(path + "-wire.rgba");
                RenderPipelineManager.endCameraRendering += OnCameraEnd;
                SceneView.duringSceneGui += OnSceneGui;
            }

            internal void Request(int frame)
            {
                index = frame;
                Ready = false;
                sceneDone = false;
                wireDone = false;
                gameDone = false;
                view.Repaint();
                foreach (EditorWindow window in Resources.FindObjectsOfTypeAll(gameViewType).OfType<EditorWindow>())
                    window.Repaint();
                EditorApplication.QueuePlayerLoopUpdate();
            }

            internal void ThrowIfFailed()
            {
                if (error != null) throw new InvalidOperationException("俯瞰の同時撮影に失敗しました。", error);
            }

            private void OnCameraEnd(ScriptableRenderContext context, Camera camera)
            {
                if (Ready) return;
                if (camera == gameCamera && !gameDone)
                {
                    EditorApplication.delayCall -= ReadGameView;
                    EditorApplication.delayCall += ReadGameView;
                }
                if (camera != view.camera || sceneDone) return;
                try
                {
                    var texture = camera.targetTexture ?? sceneTarget?.GetValue(view) as RenderTexture;
                    if (texture == null || !texture.IsCreated()) return;
                    SourceSize = $"nativeScene={texture.width}x{texture.height}";
                    SaveFrame(texture, sceneFile, "scene");
                    sceneDone = true;
                }
                catch (Exception exception) { error = exception; Ready = true; }
            }

            private void OnSceneGui(SceneView sender)
            {
                if (Ready || wireDone || !sceneDone || sender != view || Event.current.type != EventType.Repaint) return;
                try
                {
                    var overlay = sceneTarget?.GetValue(view) as RenderTexture;
                    if (overlay == null)
                        throw new InvalidOperationException("Scene View の輪郭の描画先を確認できません。");
                    var state = OmniViewStateRegistry.GetOrCreate(view);
                    if (!state.IsRadialSceneViewActive || state.ExploreFromSceneView ||
                        Omni.Logical.WarpCameraSelection.Resolve(state) != gameCamera)
                        throw new InvalidOperationException("Scene View は Game View を基準にした客観表示になっていません。");
                    SaveFrame(overlay, wireFile, "wire");
                    wireDone = true;
                    Ready = gameDone;
                }
                catch (Exception exception) { error = exception; Ready = true; }
            }

            private void ReadGameView()
            {
                if (Ready || gameDone)
                    return;
                try
                {
                    var textures = Resources.FindObjectsOfTypeAll(gameViewType).OfType<EditorWindow>()
                        .Select(window => gameTarget?.GetValue(window) as RenderTexture)
                        .Where(texture => texture != null && texture.IsCreated()).Distinct().ToArray();
                    if (textures.Length != 1)
                        throw new InvalidOperationException($"Game View の描画先が一意ではありません: {textures.Length}");
                    SaveFrame(textures[0], gameFile, "game");
                    gameDone = true;
                    Ready = wireDone;
                }
                catch (Exception exception) { error = exception; Ready = true; }
            }

            private void SaveFrame(RenderTexture source, FileStream file, string label)
            {
                RenderTexture previous = RenderTexture.active;
                try
                {
                    float sourceAspect = source.width / (float)source.height;
                    float outputAspect = Width / (float)Height;
                    var scale = new Vector2(Mathf.Min(1, outputAspect / sourceAspect),
                        Mathf.Min(1, sourceAspect / outputAspect));
                    Graphics.Blit(source, staging, scale, (Vector2.one - scale) * 0.5f);
                    RenderTexture.active = staging;
                    image.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
                    file.Write(image.GetRawTextureData<byte>().ToArray());
                    if (index == 0 || index == 45 || index == 89)
                        File.WriteAllBytes($"{path}-{label}-{index:D2}.png", image.EncodeToPNG());
                }
                finally { RenderTexture.active = previous; }
            }

            public void Dispose()
            {
                SceneView.duringSceneGui -= OnSceneGui;
                RenderPipelineManager.endCameraRendering -= OnCameraEnd;
                EditorApplication.delayCall -= ReadGameView;
                gameFile.Dispose();
                sceneFile.Dispose();
                wireFile.Dispose();
                RenderTexture.ReleaseTemporary(staging);
                Object.DestroyImmediate(image);
            }
        }
    }
}
