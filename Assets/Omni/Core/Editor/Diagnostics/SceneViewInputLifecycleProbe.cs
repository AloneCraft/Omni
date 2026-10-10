using System;
using System.Collections.Generic;
using System.IO;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.State;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Omni.Editor.Diagnostics
{
    /// <summary>
    /// TerminalSceneを保存せず、所有Viewの通常閉鎖／Camera再生成を実RMB+D中に検証します。
    /// 閉鎖操作自体は故障注入であり、OSの閉じるボタン操作とは区別します。
    /// </summary>
    internal static class SceneViewInputLifecycleProbe
    {
        private static Session s_Session;

        internal static void Run(string variant, Action<bool, string> completion)
        {
            if (s_Session != null || OmniExternalInputBridge.IsPending)
            {
                throw new InvalidOperationException("Another input lifecycle probe is active.");
            }
            if (variant != "CloseKeyFirst" && variant != "CloseMouseFirst" &&
                variant != "CameraRecreateKeyFirst" && variant != "CameraRecreateMouseFirst")
            {
                throw new ArgumentException("Unknown input lifecycle probe: " + variant);
            }
            s_Session = new Session(variant, completion);
            s_Session.Start();
        }

        /// <summary>所有IDが一致するViewだけをUnity自身の通常ライフサイクルで再有効化します。</summary>
        internal static bool RecreateOwnedCamera(SceneView view, string expectedId)
        {
            if (view == null || view.GetEntityId().ToString() != expectedId)
            {
                return false;
            }
            Camera previous = view.camera;
            string title = view.titleContent.text;
            view.OnDisable();
            view.OnEnable();
            view.titleContent = new GUIContent(title);
            return previous == null && view.camera != null && !ReferenceEquals(previous, view.camera);
        }

        private sealed class ViewSnapshot
        {
            internal SceneView View;
            internal Camera Camera;
            internal Omni.Logical.Position3 Eye;
            internal Quaternion Rotation;
            internal float Size;
            internal bool Orthographic;
            internal bool OverlayVisible;
            internal bool OverlayHidden;
        }

        private sealed class Session
        {
            private readonly string m_Variant;
            private readonly Action<bool, string> m_Completion;
            private readonly List<ViewSnapshot> m_Existing = new();
            private readonly List<string> m_Failures = new();
            private SceneView m_Owned;
            private string m_OwnedId;
            private string m_BeforeCameraId;
            private SceneViewRenderingEvidence m_Evidence;
            private string m_Directory;
            private string m_ScenePath;
            private UnityEngine.Object[] m_Selection;
            private EditorWindow m_Focus;
            private int m_Updates;
            private int m_Repaints;
            private int m_Drags;
            private bool m_Down;
            private bool m_Up;
            private bool m_InputStarted;
            private bool m_Transitioned;
            private bool m_BridgeSucceeded;
            private bool m_Cleanup;
            private int m_LastErrorCount;

            internal Session(string variant, Action<bool, string> completion)
            {
                m_Variant = variant;
                m_Completion = completion ?? throw new ArgumentNullException(nameof(completion));
            }

            internal void Start()
            {
                try
                {
                    Scene scene = SceneManager.GetActiveScene();
                    if (!scene.IsValid() || !scene.isLoaded || scene.isDirty || string.IsNullOrEmpty(scene.path))
                    {
                        throw new InvalidOperationException("A saved clean Scene is required.");
                    }
                    m_ScenePath = scene.path;
                    m_Selection = Selection.objects;
                    m_Focus = EditorWindow.focusedWindow;
                    foreach (SceneView view in SceneView.sceneViews)
                    {
                        if (view == null || view.camera == null ||
                            !Omni.Logical.SceneViewViewportController.TryGetCameraPosition(view, out var eye))
                        {
                            throw new InvalidOperationException("Existing View/Camera/Logical eye unavailable.");
                        }
                        m_Existing.Add(new ViewSnapshot
                        {
                            View = view, Camera = view.camera, Eye = eye, Rotation = view.rotation,
                            Size = view.size, Orthographic = view.orthographic,
                            OverlayVisible = OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(view),
                            OverlayHidden = OmniViewStateRegistry.GetOrCreate(view).OverlayHidden,
                        });
                    }
                    if (m_Existing.Count == 0)
                    {
                        throw new InvalidOperationException("An existing Scene View is required for restoration checks.");
                    }
                    m_Directory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "TestResults",
                        "RmbLifecycle", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")));
                    m_Evidence = new SceneViewRenderingEvidence(m_Directory);
                    m_Evidence.SampleSceneViews("before-owned-view-create");
                    m_Owned = ScriptableObject.CreateInstance<SceneView>();
                    m_OwnedId = m_Owned.GetEntityId().ToString();
                    m_Owned.titleContent = new GUIContent("Omni input lifecycle " + Path.GetFileName(m_Directory));
                    m_Owned.Show();
                    m_Owned.position = new Rect(500, 120, 720, 600);
                    ProductSceneInteractionSmoke.SetViewFixture(m_Owned, Vector3.zero, Quaternion.identity, 50f, false);
                    OmniViewStateRegistry.GetOrCreate(m_Owned).WarpCameraOverride = null;
                    OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(m_Owned, false);
                    if (!Omni.Logical.SceneViewViewportController.TrySetOverlayHiddenPreservingCoordinates(m_Owned, true))
                    {
                        throw new InvalidOperationException("Native input fixture unavailable.");
                    }
                    m_BeforeCameraId = m_Owned.camera.GetEntityId().ToString();
                    m_Evidence.SampleSceneViews("after-owned-view-create");
                    m_Owned.Focus();
                    SceneView.beforeSceneGui += Observe;
                    if (!OmniNativeFlightStepBridge.TrySubscribe(AfterSceneGui))
                    {
                        throw new InvalidOperationException("Scene View GUI completion hook unavailable.");
                    }
                    EditorApplication.update += Update;
                    AssemblyReloadEvents.beforeAssemblyReload += Abort;
                    m_Owned.Repaint();
                }
                catch (Exception exception)
                {
                    m_Failures.Add("setup: " + exception);
                    BeginCleanup();
                }
            }

            private void Observe(SceneView view)
            {
                Event current = Event.current;
                if (current == null)
                {
                    return;
                }
                if (current.type == EventType.Repaint &&
                    ((!m_Cleanup && ReferenceEquals(view, m_Owned)) ||
                     (m_Cleanup && ReferenceEquals(view, m_Existing[0].View))))
                {
                    int errors = m_Evidence?.Errors.Read().Total ?? 0;
                    m_Repaints = errors == m_LastErrorCount ? m_Repaints + 1 : 0;
                    m_LastErrorCount = errors;
                }
                if (!m_InputStarted || m_Cleanup || !ReferenceEquals(view, m_Owned))
                {
                    return;
                }
                EventType type = current.rawType;
                if (current.button == 1)
                {
                    if (type == EventType.MouseDown)
                    {
                        // Runnerの事前安全解放は、これから始まる操作のMouseUpではありません。
                        m_Down = true;
                        m_Up = false;
                        m_Drags = 0;
                    }
                    if (type == EventType.MouseDrag) m_Drags++;
                    if (type == EventType.MouseUp) m_Up = true;
                }
            }

            private void Update()
            {
                try
                {
                    m_Updates++;
                    if (m_Cleanup)
                    {
                        foreach (var snapshot in m_Existing)
                        {
                            if (snapshot.View != null) snapshot.View.Repaint();
                        }
                        if (m_Repaints >= 3 || m_Updates >= 30)
                        {
                            Finish(m_Repaints >= 3);
                        }
                        return;
                    }
                    if (m_Owned != null) m_Owned.Repaint();
                    if (!m_InputStarted)
                    {
                        if (m_Repaints >= 3)
                        {
                            BeginInput();
                        }
                        else if (m_Updates >= 30)
                        {
                            m_Failures.Add("owned-view-repaint-timeout");
                            BeginCleanup();
                        }
                        return;
                    }
                }
                catch (Exception exception)
                {
                    m_Failures.Add("update: " + exception);
                    BeginCleanup();
                }
            }

            private void BeginInput()
            {
                var canvas = m_Owned.rootVisualElement.Q<IMGUIContainer>("unity-scene-view-camera-rect");
                if (canvas == null || !ProductSceneInteractionSmoke.TryFindCanvasHorizontalPathForTesting(
                    canvas.worldBound.size, 120f / EditorGUIUtility.pixelsPerPoint,
                    point => OmniExternalInputBridge.IsCameraGuiPointOnSceneCanvas(m_Owned, point, out _),
                    out var start, out var end))
                {
                    throw new InvalidOperationException("No verified native canvas input path.");
                }
                m_InputStarted = true;
                m_Evidence.Outcome.inputStartCondition = "native; owned-view=" + m_OwnedId +
                    "; camera=" + m_BeforeCameraId + "; variant=" + m_Variant;
                OmniExternalInputBridge.EvidenceDirectory = Path.Combine(m_Directory, "input");
                OmniExternalInputBridge.RequestRightDragWithHeldKey(m_Owned, start, end, 0x44,
                    m_Variant.EndsWith("MouseFirst", StringComparison.Ordinal), (succeeded, evidence) =>
                    {
                        m_BridgeSucceeded = succeeded;
                        m_Evidence.Outcome.inputEvidence = "bridge=" + succeeded + "; down=" + m_Down +
                            "; drags=" + m_Drags + "; upOnOwnedView=" + m_Up + "; " + evidence;
                        BeginCleanup();
                    });
            }

            private void AfterSceneGui(SceneView view)
            {
                if (m_Cleanup || !ReferenceEquals(view, m_Owned) || m_Transitioned ||
                    !m_Down || m_Drags < 3 || m_Up ||
                    OmniSceneNavigationInputBridge.GetInputState(out _) !=
                        OmniSceneNavigationInputBridge.SceneNavigationInputState.Active)
                {
                    return;
                }
                // Native RMBのmodal区間ではEditor updateが停止するため、全GUI処理の
                // 終了境界を使います。入力や描画を処理している途中にはCameraを変更しません。
                try
                {
                    m_Evidence.SampleSceneViews("before-transition-held-D-onGUIEnded");
                    m_Transitioned = true;
                    if (m_Variant.StartsWith("Close", StringComparison.Ordinal))
                    {
                        ProductSceneInteractionSmoke.CloseOwnedViewForTesting(m_Owned, m_OwnedId);
                    }
                    else if (!RecreateOwnedCamera(m_Owned, m_OwnedId))
                    {
                        m_Failures.Add("owned-camera-recreation-failed");
                    }
                    m_Evidence.SampleSceneViews("after-transition-held-D-onGUIEnded");
                    m_Evidence.Checkpoint("transition-complete-awaiting-OS-release");
                }
                catch (Exception exception)
                {
                    m_Failures.Add("transition: " + exception);
                }
            }

            private void BeginCleanup()
            {
                if (m_Cleanup) return;
                m_Cleanup = true;
                m_Updates = 0;
                m_Repaints = 0;
                string failures = ProductSceneInteractionSmoke.RunCleanupActionsForTesting(
                    () => m_Evidence?.SampleSceneViews("before-cleanup"),
                    () => ProductSceneInteractionSmoke.CloseOwnedViewForTesting(m_Owned, m_OwnedId),
                    RestoreExisting,
                    () => { if (m_Selection != null) Selection.objects = m_Selection; },
                    () => { if (m_Focus != null) m_Focus.Focus(); });
                if (!string.IsNullOrEmpty(failures)) m_Failures.Add(failures);
                EditorApplication.update -= Update;
                EditorApplication.update += Update;
            }

            private void RestoreExisting()
            {
                foreach (var snapshot in m_Existing)
                {
                    if (snapshot.View == null || snapshot.View.camera != snapshot.Camera)
                    {
                        m_Failures.Add("existing-view-camera-changed");
                        continue;
                    }
                    if (!Omni.Logical.SceneViewViewportController.TryGetCameraPosition(snapshot.View, out var eye) ||
                        !eye.Equals(snapshot.Eye) || !snapshot.View.rotation.Equals(snapshot.Rotation))
                    {
                        m_Failures.Add("existing-view-moved-during-owned-input");
                        ProductSceneInteractionSmoke.SetViewFixture(snapshot.View, snapshot.View.pivot,
                            snapshot.Rotation, snapshot.Size, snapshot.Orthographic);
                        if (!Omni.Logical.SceneViewViewportController.TryMoveCamera(snapshot.View, snapshot.Eye, snapshot.Rotation))
                        {
                            m_Failures.Add("existing-view-restore-failed");
                        }
                    }
                    OmniSceneNavigationGestureRouter.SetNavigatorGateVisibleWithoutPersisting(snapshot.View, snapshot.OverlayVisible);
                    Omni.Logical.SceneViewViewportController.TrySetOverlayHiddenPreservingCoordinates(snapshot.View, snapshot.OverlayHidden);
                }
            }

            private void Finish(bool converged)
            {
                EditorApplication.update -= Update;
                SceneView.beforeSceneGui -= Observe;
                OmniNativeFlightStepBridge.Unsubscribe(AfterSceneGui);
                AssemblyReloadEvents.beforeAssemblyReload -= Abort;
                try
                {
                    var guard = OmniCameraFlyModeContextGuard.GetSnapshotForTesting();
                    var nativeState = OmniSceneNavigationInputBridge.GetInputState(out var nativeInput);
                    bool inputReleased = nativeState ==
                        OmniSceneNavigationInputBridge.SceneNavigationInputState.Idle &&
                        !guard.HasPendingUnityFlyClutch && guard.GuardedSceneViewEntityId == 0;
                    bool existingAlive = m_Existing.TrueForAll(x => x.View != null && x.View.camera == x.Camera);
                    Scene scene = SceneManager.GetActiveScene();
                    bool clean = scene.IsValid() && scene.path == m_ScenePath && !scene.isDirty;
                    bool passed = converged && m_Transitioned && m_BridgeSucceeded && m_Down && m_Drags >= 3 &&
                        m_Owned == null && existingAlive && inputReleased && clean && m_Failures.Count == 0 &&
                        m_Evidence != null && m_Evidence.Errors.Read().Total == 0;
                    string message = $"lifecycle={m_Variant}; passed={passed}; transition={m_Transitioned}; " +
                        $"bridge={m_BridgeSucceeded}; down={m_Down}; drags={m_Drags}; upOnOwned={m_Up}; " +
                        $"repaints={m_Repaints}; existingAlive={existingAlive}; inputReleased={inputReleased}; " +
                        $"sceneClean={clean}; nativeState={nativeState}; direction={nativeInput.LocalDirection}; " +
                        $"guard={guard.Phase}/{guard.GuardedSceneViewEntityId}/{guard.HasPendingUnityFlyClutch}; " +
                        $"failures={string.Join("; ", m_Failures)}; evidence={m_Directory}";
                    if (m_Evidence != null)
                    {
                        m_Evidence.Outcome.productInvariant = "transition=" + m_Transitioned + "; errors=" + m_Evidence.Errors.Read().Total;
                        m_Evidence.Outcome.restoration = $"converged={converged}; existingAlive={existingAlive}; inputReleased={inputReleased}; sceneClean={clean}";
                        m_Evidence.SampleSceneViews("cleanup-complete");
                        m_Evidence.Save(passed, message);
                    }
                    m_Completion(passed, message);
                }
                finally
                {
                    m_Evidence?.Dispose();
                    OmniExternalInputBridge.CancelWithoutCallback();
                    OmniExternalInputBridge.EvidenceDirectory = null;
                    s_Session = null;
                }
            }

            private void Abort()
            {
                m_Failures.Add("assembly-reload-interrupted-probe; convergence-unverified");
                BeginCleanup();
                Finish(false);
            }
        }
    }
}
