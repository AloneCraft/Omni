using System.Linq;
using NUnit.Framework;
using Omni.Core;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Omni.TestSupport;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 所有する非表示Scene ViewがURPの実描画経路へ入るかを、OS入力なしで診断します。
    /// このテストはTerminal SSAOの見た目受入ではなく、その前提となる捕獲経路のGateです。
    /// </summary>
    public sealed class OwnedHiddenSceneViewRenderRequestTests
    {
        private const string TerminalScenePath = "Assets/Scenes/Terminal/TerminalScene.unity";

        [Test]
        public void HiddenOwnedView_SubmitsRadialSceneViewRenderRequest()
        {
            EditorWindow previousFocus = EditorWindow.focusedWindow;
            SceneView previousActiveView = SceneView.lastActiveSceneView;
            Scene previousActiveScene = SceneManager.GetActiveScene();
            int originalSceneCount = SceneManager.sceneCount;
            Scene[] originalScenes = new Scene[originalSceneCount];
            bool[] originalDirtyStates = new bool[originalSceneCount];
            for (int index = 0; index < originalSceneCount; index++)
            {
                originalScenes[index] = SceneManager.GetSceneAt(index);
                originalDirtyStates[index] = originalScenes[index].isDirty;
            }
            SceneView owned = null;
            Scene terminal = default;
            bool openedTerminal = false;
            RadialLoadedScenesScope radial = null;
            RenderTexture output = null;
            Texture2D readback = null;
            RenderTexture previousActiveTarget = RenderTexture.active;
            RenderTexture previousCameraTarget = null;
            Camera camera = null;
            int beginCount = 0;
            int endCount = 0;

            void OnBegin(ScriptableRenderContext _, Camera renderingCamera)
            {
                if (renderingCamera == camera) beginCount++;
            }

            void OnEnd(ScriptableRenderContext _, Camera renderingCamera)
            {
                if (renderingCamera == camera) endCount++;
            }

            try
            {
                owned = ScriptableObject.CreateInstance<SceneView>();
                camera = owned.camera;
                Assert.That(camera, Is.Not.Null, "非表示SceneViewがCameraを生成していない");
                Assert.That(owned.rootVisualElement.panel, Is.Null,
                    "診断用SceneViewが予期せず表示されている");
                AssertActiveViewIsOwnedOnlyWhenNoPriorView();
                Assert.That(EditorWindow.focusedWindow, Is.SameAs(previousFocus),
                    "非表示Viewの生成がEditorのフォーカスを変更した");
                Assert.That(camera.cameraType, Is.EqualTo(CameraType.SceneView),
                    "所有Cameraが実SceneView経路ではない");
                Assert.That(SceneView.sceneViews.Contains(owned), Is.True,
                    "RadialGlobalEditorDriverが所有Viewをcameraから逆引きできない");

                terminal = SceneManager.GetSceneByPath(TerminalScenePath);
                if (!terminal.IsValid() || !terminal.isLoaded)
                {
                    terminal = EditorSceneManager.OpenScene(
                        TerminalScenePath, OpenSceneMode.Additive);
                    openedTerminal = true;
                }
                Assert.That(terminal.IsValid() && terminal.isLoaded, Is.True,
                    "TerminalSceneを読み取りロードできない");
                if (SceneManager.GetActiveScene() != previousActiveScene)
                    Assert.That(SceneManager.SetActiveScene(previousActiveScene), Is.True,
                        "元のactive Sceneを復元できない");
                // TerminalSceneは標準状態で保存されているので、Radialで描くためにここで切り替えます。
                radial = RadialLoadedScenesScope.Enter(terminal);
                Camera sourceCamera = terminal.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                    .Single(item => item.name == "MainCamera" &&
                        item.GetComponent<RadialCamera>() != null);
                Assert.That(Omni.Logical.WarpCameraSelection.IsSelectableWarpCamera(
                    sourceCamera), Is.True, "Terminal MainCameraがRadial設定元として無効");
                OmniViewState state = OmniViewStateRegistry.GetOrCreate(owned);
                state.OverlayHidden = false;
                state.SceneViewMode = SceneViewWarpMode.Radial;
                state.WarpCameraOverride = sourceCamera;
                state.ExploreFromSceneView = true;
                Assert.That(RadialGlobalEditorDriver.ResolveDriverForTesting(camera).HasDriver,
                    Is.True, "非表示SceneViewにRadial driverが解決されない");
                owned.LookAtDirect(
                    sourceCamera.transform.position + sourceCamera.transform.forward * 10f,
                    sourceCamera.transform.rotation, 10f);

                camera.orthographic = false;
                camera.fieldOfView = sourceCamera.fieldOfView;
                camera.nearClipPlane = sourceCamera.nearClipPlane;
                camera.farClipPlane = sourceCamera.farClipPlane;
                camera.cullingMask = sourceCamera.cullingMask;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.magenta;
                output = new RenderTexture(256, 256, 24, RenderTextureFormat.ARGB32);
                Assert.That(output.Create(), Is.True, "GPU描画先RenderTextureを生成できない");
                var request = new UniversalRenderPipeline.SingleCameraRequest
                {
                    destination = output
                };
                Assert.That(RenderPipeline.SupportsRenderRequest(camera, request), Is.True,
                    "所有SceneView CameraのSingleCameraRequestをURPがサポートしない");

                previousCameraTarget = camera.targetTexture;
                RenderPipelineManager.beginCameraRendering += OnBegin;
                RenderPipelineManager.endCameraRendering += OnEnd;
                camera.targetTexture = output;
                // 非表示SceneViewの同期Requestは通常のSceneView Repaintを経由しない。
                // 事前のCaptureが共有stackを変更していても、要求専用stackで描画する。
                VolumeManager volumeManager = VolumeManager.instance;
                VolumeStack previousVolumeStack = volumeManager.stack;
                VolumeStack requestVolumeStack = volumeManager.CreateStack();
                try
                {
                    UniversalAdditionalCameraData sourceAdditional =
                        sourceCamera.GetComponent<UniversalAdditionalCameraData>();
                    LayerMask volumeMask = sourceAdditional != null
                        ? sourceAdditional.volumeLayerMask : (LayerMask)~0;
                    volumeManager.Update(requestVolumeStack, camera.transform, volumeMask);
                    volumeManager.stack = requestVolumeStack;
                    RenderPipeline.SubmitRenderRequest(camera, request);
                }
                finally
                {
                    if (previousVolumeStack != null)
                        volumeManager.stack = previousVolumeStack;
                    else
                        volumeManager.ResetMainStack();
                    volumeManager.DestroyStack(requestVolumeStack);
                }

                Assert.That(beginCount, Is.GreaterThan(0),
                    "所有SceneView CameraのbeginCameraRenderingが発火しない");
                // Unity 6ではSceneViewのendCameraRenderingを通知しない構成があるため
                // 同期requestの完了とGPU readbackを描画完了の根拠にします。
                TestContext.WriteLine($"SceneView render callbacks: begin={beginCount}, end={endCount}");
                Assert.That(RadialGlobalRenderSystem.TryGetSharedCameraPacket(
                    camera.GetEntityId(), out var packet), Is.True,
                    "所有SceneView CameraのRadial packetが発行されない");
                Assert.That(packet.Enabled, Is.True,
                    "所有SceneView CameraのRadial packetが無効");

                readback = new Texture2D(256, 256, TextureFormat.RGBA32, false);
                RenderTexture.active = output;
                readback.ReadPixels(new Rect(0, 0, 256, 256), 0, 0);
                readback.Apply(false, false);
                Color[] pixels = readback.GetPixels();
                int scenePixels = 0;
                foreach (Color pixel in pixels)
                {
                    if (Mathf.Abs(pixel.r - 1f) > 0.1f ||
                        Mathf.Abs(pixel.g) > 0.1f ||
                        Mathf.Abs(pixel.b - 1f) > 0.1f)
                        scenePixels++;
                }
                Assert.That(scenePixels, Is.GreaterThan(1024),
                    "GPU画像にTerminalSceneの描画画素が存在しない");
                Assert.That(EditorWindow.focusedWindow, Is.SameAs(previousFocus),
                    "RenderRequestがEditorのフォーカスを変更した");
                AssertActiveViewIsOwnedOnlyWhenNoPriorView();
                TestContext.WriteLine($"Hidden SceneView GPU evidence: Terminal scene pixels={scenePixels}");
            }
            finally
            {
                RenderPipelineManager.beginCameraRendering -= OnBegin;
                RenderPipelineManager.endCameraRendering -= OnEnd;
                if (camera != null)
                    camera.targetTexture = previousCameraTarget;
                RenderTexture.active = previousActiveTarget;
                if (readback != null) Object.DestroyImmediate(readback);
                if (output != null)
                {
                    output.Release();
                    Object.DestroyImmediate(output);
                }
                if (owned != null)
                {
                    if (owned.rootVisualElement.panel != null) owned.Close();
                    else Object.DestroyImmediate(owned);
                }
                radial?.Dispose();
                if (openedTerminal && terminal.IsValid() && terminal.isLoaded)
                {
                    if (previousActiveScene.IsValid() && previousActiveScene.isLoaded)
                        SceneManager.SetActiveScene(previousActiveScene);
                    EditorSceneManager.CloseScene(terminal, true);
                }
                if (previousActiveView == null)
                    Assert.That(SceneView.lastActiveSceneView == null, Is.True,
                        "所有Viewの破棄後もlastActiveSceneViewに残っている");
                else
                    Assert.That(SceneView.lastActiveSceneView, Is.SameAs(previousActiveView),
                        "既存のactive SceneViewが変更された");
                Assert.That(EditorWindow.focusedWindow, Is.SameAs(previousFocus),
                    "診断後のEditorフォーカスが変わった");
                AssertSceneStateUnchanged();
            }

            void AssertActiveViewIsOwnedOnlyWhenNoPriorView()
            {
                if (previousActiveView == null)
                    Assert.That(SceneView.lastActiveSceneView, Is.SameAs(owned),
                        "既存ViewのないEditorで所有View以外がactiveになった");
                else
                    Assert.That(SceneView.lastActiveSceneView, Is.SameAs(previousActiveView),
                        "診断が既存のactive SceneViewを変更した");
            }

            void AssertSceneStateUnchanged()
            {
                Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(previousActiveScene),
                    "診断がactive Sceneを変更した");
                Assert.That(SceneManager.sceneCount, Is.EqualTo(originalSceneCount),
                    "診断が既存Scene setupを変更した");
                for (int index = 0; index < originalSceneCount; index++)
                {
                    Assert.That(SceneManager.GetSceneAt(index), Is.EqualTo(originalScenes[index]),
                        $"診断が既存Sceneの順序を変更した: {index}");
                    Assert.That(originalScenes[index].isDirty, Is.EqualTo(originalDirtyStates[index]),
                        $"診断が既存Sceneのdirty状態を変更した: {originalScenes[index].path}");
                }
            }
        }
    }
}
