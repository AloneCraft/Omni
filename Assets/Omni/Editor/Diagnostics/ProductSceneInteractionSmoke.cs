#if UNITY_EDITOR
using System;
using System.IO;
using Omni.Core;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.State;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Diagnostics
{
    /// <summary>
    /// 製品Sceneを変更せず、実Windows入力によるScene Viewの基本操作とGPU提示を確認します。
    /// </summary>
    internal static class ProductSceneInteractionSmoke
    {
        private const int SettleUpdateCount = 5;
        private static bool s_Running;
        private static SceneView s_SceneView;
        private static Action<bool, string> s_Completion;
        private static string s_ScenePath;
        private static string s_BeforePath;
        private static string s_AfterPath;
        private static int s_RemainingUpdates;
        private static Quaternion s_StartRotation;
        private static Omni.Logical.Position3 s_StartEye;
        private static bool s_HasStartEye;
        private static Quaternion s_RestoreRotation;
        private static Omni.Logical.Position3 s_RestoreEye;
        private static bool s_HasRestoreEye;
        private static float s_RestoreSize;
        private static bool s_RestoreOrthographic;
        private static bool s_RestoreIn2DMode;
        private static bool s_RestoreRotationLocked;
        private static GameObject s_RestoreSelection;
        private static string s_InputEvidence;
        private static bool s_CaptureEvidence;
        private static string s_StartPivotWritePath;
        private static SceneViewRenderingEvidence s_Evidence;
        private static string s_RunDirectory;
        private static bool s_BridgeSucceeded;
        private static bool s_MouseDownObserved;
        private static bool s_NativeInputComplete;
        private static Camera s_RestoreWarpCamera;
        private static bool s_StaticOnly;
        private static string s_Variant;
        private static UnityEditor.Overlays.Overlay s_Overlay;
        private static bool s_RestoreOverlayDisplayed;
        private static SceneView s_CompanionView;

        internal static void Run(Action<bool, string> completion)
        {
            RunCore(captureEvidence: true, requireHugeNativePosition: false, completion);
        }

        internal static void RunMotionOnly(Action<bool, string> completion)
        {
            RunCore(captureEvidence: false, requireHugeNativePosition: false, completion);
        }

        internal static void RunHugeNative(Action<bool, string> completion)
        {
            RunCore(captureEvidence: true, requireHugeNativePosition: true, completion);
        }

        internal static void RunStatic(bool huge, Action<bool, string> completion) =>
            RunCore(false, huge, completion, staticOnly: true, nearOrigin: !huge);

        internal static void RunVariant(string variant, Action<bool, string> completion) =>
            RunCore(true, variant != "Origin", completion,
                nearOrigin: variant == "Origin", variant: variant);

        private static void RunCore(
            bool captureEvidence,
            bool requireHugeNativePosition,
            Action<bool, string> completion,
            bool staticOnly = false,
            bool nearOrigin = false,
            string variant = null)
        {
            if (s_Running)
            {
                throw new InvalidOperationException(
                    "A product Scene interaction smoke is already running.");
            }

            Scene scene = SceneManager.GetActiveScene();
            SceneView sceneView = SceneView.lastActiveSceneView;
            if (!scene.IsValid() || !scene.isLoaded || string.IsNullOrWhiteSpace(scene.path))
            {
                throw new InvalidOperationException("The active product Scene is unavailable.");
            }
            bool productScene =
                scene.path.StartsWith("Assets/Omni/Demo/", StringComparison.Ordinal) ||
                scene.path.StartsWith(
                    "Assets/Scenes/", StringComparison.Ordinal) ||
                scene.path.StartsWith(
                    "Assets/Development/Tests/Functions/", StringComparison.Ordinal);
            bool interactionStage = scene.path.StartsWith(
                "Assets/Development/Tests/Fixtures/OmniInteractionStages/Scenes/",
                StringComparison.Ordinal);
            bool cameraCombinationBisection = scene.path.StartsWith(
                "Assets/Development/Tests/Fixtures/CameraCombinationBisection/",
                StringComparison.Ordinal);
            bool tmpRadialDiagnostic = scene.path.StartsWith(
                "Assets/Development/Tests/Fixtures/TmpRadialDiagnostics/",
                StringComparison.Ordinal);
            if (!productScene && !interactionStage &&
                !cameraCombinationBisection && !tmpRadialDiagnostic)
            {
                throw new InvalidOperationException(
                    "Interaction smoke only accepts product or staged verification Scenes.");
            }
            if (scene.isDirty)
            {
                throw new InvalidOperationException(
                    "Product Scene smoke refuses an unsaved active Scene.");
            }
            if (sceneView == null || sceneView.camera == null)
            {
                throw new InvalidOperationException("An active Scene View is required.");
            }
            if (completion == null)
            {
                throw new ArgumentNullException(nameof(completion));
            }

            s_Running = true;
            s_SceneView = sceneView;
            s_Completion = completion;
            s_ScenePath = scene.path;
            s_RestoreRotation = sceneView.rotation;
            s_HasRestoreEye = Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                sceneView, out s_RestoreEye);
            s_RestoreSize = sceneView.size;
            s_RestoreOrthographic = sceneView.orthographic;
            s_RestoreIn2DMode = sceneView.in2DMode;
            s_RestoreRotationLocked = sceneView.isRotationLocked;
            s_RestoreSelection = Selection.activeGameObject;
            s_InputEvidence = string.Empty;
            s_CaptureEvidence = captureEvidence;
            s_StartPivotWritePath = "unavailable";
            s_BridgeSucceeded = false;
            s_MouseDownObserved = false;
            s_NativeInputComplete = false;
            s_StaticOnly = staticOnly;
            s_Variant = variant ?? "Default";
            s_RestoreWarpCamera = OmniViewStateRegistry.GetOrCreate(sceneView).WarpCameraOverride;
            sceneView.TryGetOverlay(Omni.Editor.Overlay.OmniSceneOverlay.OverlayId, out s_Overlay);
            s_RestoreOverlayDisplayed = s_Overlay != null && s_Overlay.displayed;
            if (!s_HasRestoreEye)
            {
                s_Running = false;
                s_SceneView = null;
                s_Completion = null;
                throw new InvalidOperationException("Logical eye must be available before the smoke.");
            }

            string slug = Path.GetFileNameWithoutExtension(scene.path);
            s_RunDirectory = Path.GetFullPath(Path.Combine(Application.dataPath, "..",
                "TestResults", "SceneSweep", "Interactions", slug,
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(s_RunDirectory);
            s_BeforePath = Path.Combine(s_RunDirectory, "before.png");
            s_AfterPath = Path.Combine(s_RunDirectory, "after.png");
            OmniExternalInputBridge.EvidenceDirectory = Path.Combine(s_RunDirectory, "input");
            s_Evidence = new SceneViewRenderingEvidence(s_RunDirectory);
            s_Evidence.Sample(sceneView.camera, "initial");
            AssemblyReloadEvents.beforeAssemblyReload += AbortForReload;
            EditorApplication.quitting += AbortForQuit;

            // Product Sceneの内容ではなくScene Viewの基本操作を検証するため、現在の
            // ユーザー設定に依存しない透視・回転可能状態へ一時的に揃えます。終了時に
            // 必ず保存値へ復元します。
            sceneView.in2DMode = false;
            sceneView.LookAt(sceneView.pivot, sceneView.rotation, sceneView.size,
                s_Variant == "HugeOrthographic", true);
            sceneView.isRotationLocked = false;
            if (requireHugeNativePosition || nearOrigin)
            {
                if (s_Variant != "HugeRadial")
                    OmniViewStateRegistry.GetOrCreate(sceneView).WarpCameraOverride = null;
                else if (s_RestoreWarpCamera == null)
                {
                    Finish(false, "HugeRadial requires an existing selected RadialCamera.");
                    return;
                }
                if (sceneView.cameraDistance > 0)
                    sceneView.size *= 100.0f / sceneView.cameraDistance;
                sceneView.rotation = Quaternion.Euler(5.408898f, 259.35961f, 6.431941f);
                var targetEye = new Omni.Logical.Position3(
                    new Omni.Logical.Vector3(
                        Omni.Logical.ScalarField.FromString(nearOrigin ? "0" : "130000000"),
                        Omni.Logical.ScalarField.FromString(nearOrigin ? "0" : "-4440000"),
                        Omni.Logical.ScalarField.FromString(nearOrigin ? "0" : "42400000")));
                if (!Omni.Logical.SceneViewViewportController.TryMoveCamera(
                        sceneView, targetEye, sceneView.rotation))
                {
                    Finish(false, "Could not establish the huge Scene View eye.");
                    return;
                }
                // fixtureによる明示的移動を、無入力の製品移動として比較しません。
                OmniInvariantMonitor.NotifyCameraDiscontinuity(sceneView, "RMB smoke fixture setup");
                // 非表示化自身のupright正規化を、fixtureの回転代入で上書きしません。
                if (s_Variant == "HugeHiddenOverlay" && s_Overlay != null)
                    s_Overlay.displayed = false;
            }
            if (s_Variant == "MultipleViews")
            {
                s_CompanionView = ScriptableObject.CreateInstance<SceneView>();
                s_CompanionView.Show();
                s_CompanionView.position = new Rect(40, 80, 320, 240);
                OmniViewStateRegistry.GetOrCreate(s_CompanionView).WarpCameraOverride = null;
                s_CompanionView.pivot = Vector3.zero;
                s_CompanionView.Repaint();
                sceneView.Focus();
            }
            sceneView.Repaint();

            if (s_CaptureEvidence)
            {
                RequestCapture(s_BeforePath, BeginInput);
            }
            else
            {
                BeginInput();
            }
        }

        internal static bool IsHorizontalLookDominantForTesting(
            Quaternion start,
            Quaternion actual,
            out string diagnostic)
        {
            float rotationDegrees = Quaternion.Angle(start, actual);
            Vector3 actualForward = actual * Vector3.forward;
            float horizontal = Vector3.Dot(actualForward, start * Vector3.right);
            float vertical = Vector3.Dot(actualForward, start * Vector3.up);
            float allowedVertical = Mathf.Max(0.02f, Mathf.Abs(horizontal) * 0.25f);
            bool valid = rotationDegrees >= 0.1f &&
                Mathf.Abs(horizontal) >= 0.01f &&
                Mathf.Abs(vertical) <= allowedVertical;
            diagnostic =
                $"rotation={rotationDegrees:G6}deg, horizontal={horizontal:G6}, " +
                $"vertical={vertical:G6}, allowedVertical={allowedVertical:G6}";
            return valid;
        }

        private static void BeginInput()
        {
            OmniSpaceLookDriver.ResetDiagnosticsForTesting(s_SceneView);
            s_StartRotation = s_SceneView.rotation;
            s_HasStartEye = Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                s_SceneView, out s_StartEye);
            if (Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                    s_SceneView,
                    out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot viewport))
            {
                s_StartPivotWritePath = viewport.PivotWritePath.ToString();
            }
            if (!s_HasStartEye)
            {
                Finish(false, "Logical eye unavailable before input.");
                return;
            }
            if (s_StaticOnly)
            {
                s_RemainingUpdates = SettleUpdateCount;
                EditorApplication.update += SettleAfterInput;
                s_SceneView.Repaint();
                return;
            }

            Camera camera = s_SceneView.camera;
            var start = new Vector2(camera.pixelWidth * 0.68f, camera.pixelHeight * 0.72f);
            var end = start + new Vector2(120.0f, 0.0f);
            string startDiagnostic = "not-checked";
            string endDiagnostic = "not-checked";
            if (!OmniExternalInputBridge.IsCameraGuiPointOnSceneCanvas(
                    s_SceneView, start, out startDiagnostic) ||
                !OmniExternalInputBridge.IsCameraGuiPointOnSceneCanvas(
                    s_SceneView, end, out endDiagnostic))
            {
                Finish(false,
                    $"Scene canvas rejected RMB path. start={startDiagnostic}, " +
                    $"end={endDiagnostic}");
                return;
            }

            s_Evidence.Sample(camera, "before-input");
            Action<bool, string> onInput = (succeeded, evidence) =>
                {
                    if (!s_Running)
                    {
                        return;
                    }
                    s_InputEvidence = evidence;
                    s_BridgeSucceeded = succeeded;
                    s_MouseDownObserved = OmniExternalInputBridge.LastResponse?.mouseDownObserved == true;
                    s_NativeInputComplete = HasCompleteInputEvidenceForTesting(
                        succeeded, s_MouseDownObserved, OmniExternalInputBridge.LastMouseUpObserved,
                        OmniExternalInputBridge.LastObservedDragCount);
                    if (!succeeded)
                    {
                        Finish(false, "External RMB drag failed: " + evidence);
                        return;
                    }

                    s_RemainingUpdates = SettleUpdateCount;
                    EditorApplication.update += SettleAfterInput;
                    s_SceneView.Repaint();
                };
            if (s_Variant == "FlightMouseFirst" || s_Variant == "FlightKeyFirst")
                OmniExternalInputBridge.RequestRightDragWithHeldKey(s_SceneView, start, end,
                    0x57, s_Variant == "FlightMouseFirst", onInput);
            else
                OmniExternalInputBridge.RequestRightDrag(s_SceneView, start, end, onInput);
        }

        private static void SettleAfterInput()
        {
            if (!s_Running)
            {
                EditorApplication.update -= SettleAfterInput;
                return;
            }

            s_SceneView.Repaint();
            if (--s_RemainingUpdates > 0)
            {
                return;
            }

            EditorApplication.update -= SettleAfterInput;
            s_Evidence.Sample(s_SceneView.camera, "after-settle");
            if (s_CaptureEvidence)
            {
                RequestCapture(s_AfterPath, EvaluateAfterCapture);
            }
            else
            {
                EvaluateAfterCapture();
            }
        }

        private static void EvaluateAfterCapture()
        {
            Quaternion actualRotation = s_SceneView.rotation;
            bool horizontal = IsHorizontalLookDominantForTesting(
                s_StartRotation, actualRotation, out string rotationDiagnostic);
            bool hasActualEye = Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                s_SceneView, out Omni.Logical.Position3 actualEye);
            bool eyeStable = s_HasStartEye && hasActualEye && actualEye.Equals(s_StartEye);
            bool flight = s_Variant == "FlightMouseFirst" || s_Variant == "FlightKeyFirst";
            bool eyeContract = HasValidEyeEvidenceForTesting(
                s_HasStartEye, hasActualEye, actualEye.Equals(s_StartEye), flight);
            RenderingErrorCapture.Snapshot errors = s_Evidence.Errors.Read();
            bool hasDriver = OmniSpaceLookDriver.TryGetLastDiagnostics(s_SceneView, out var driver);
            bool completeInput = hasDriver && HasCompleteInputEvidenceForTesting(
                s_BridgeSucceeded, s_MouseDownObserved,
                driver.Completed && driver.Diagnostic == "completed:mouse-up",
                driver.AppliedDragEventCount);
            if (s_Variant == "HugeHiddenOverlay") completeInput = s_NativeInputComplete;
            string driverDiagnostic = DescribeSpaceLookDriver();
            bool clutchReleased = !Omni.Logical.SceneViewViewportController.IsNativeFlying(s_SceneView);
            bool succeeded = (s_StaticOnly || (horizontal && completeInput)) &&
                eyeContract && clutchReleased && errors.Total == 0;
            string result =
                $"RMB scene={s_ScenePath}; variant={s_Variant}; staticOnly={s_StaticOnly}; " +
                $"horizontal={horizontal}; eyeStable={eyeStable}; eyeContract={eyeContract}; clutchReleased={clutchReleased}; " +
                $"completeInput={completeInput}; frustum={errors.frustum}; " +
                $"distanceForSort={errors.distanceForSort}; distanceAlongView={errors.distanceAlongView}; " +
                $"pivotWritePath={s_StartPivotWritePath}; " +
                $"{rotationDiagnostic}; spaceLook={driverDiagnostic}; {s_InputEvidence}";
            Finish(succeeded, result);
        }

        internal static bool HasCompleteInputEvidenceForTesting(
            bool bridgeSucceeded, bool mouseDownObserved, bool mouseUpObserved, int appliedDrags) =>
            bridgeSucceeded && mouseDownObserved && mouseUpObserved && appliedDrags >= 3;

        internal static bool HasValidEyeEvidenceForTesting(
            bool hasStart, bool hasEnd, bool sameEye, bool expectTravel) =>
            hasStart && hasEnd && (expectTravel ? !sameEye : sameEye);

        private static string DescribeSpaceLookDriver()
        {
            if (!OmniSpaceLookDriver.TryGetLastDiagnostics(
                    s_SceneView,
                    out OmniSpaceLookDriver.SpaceLookDiagnostics diagnostics))
            {
                return "unobserved";
            }

            return
                $"completed={diagnostics.Completed}, " +
                $"delta={diagnostics.CumulativeDelta}, " +
                $"applied={diagnostics.AppliedDragEventCount}, " +
                $"hasRotation={diagnostics.HasLastAppliedRotation}, " +
                $"state={diagnostics.Diagnostic}";
        }

        internal static bool IsTargetFrustumErrorForTesting(
            string condition, LogType type) =>
            RenderingErrorCapture.Classify(condition, type) >= 0;

        private static void RequestCapture(string path, Action continuation)
        {
            OmniExternalInputBridge.RequestSceneViewCapture(
                s_SceneView,
                path,
                (succeeded, evidence) =>
                {
                    if (!s_Running)
                    {
                        return;
                    }
                    if (!succeeded || !File.Exists(path) || new FileInfo(path).Length <= 0)
                    {
                        Finish(false,
                            $"Scene View GPU presentation capture failed: {path}; {evidence}");
                        return;
                    }
                    continuation();
                });
        }

        private static void Finish(bool succeeded, string message)
        {
            if (!s_Running)
            {
                return;
            }

            s_Running = false;
            Action<bool, string> completion = s_Completion;
            s_Completion = null;
            EditorApplication.update -= SettleAfterInput;
            AssemblyReloadEvents.beforeAssemblyReload -= AbortForReload;
            EditorApplication.quitting -= AbortForQuit;
            OmniExternalInputBridge.CancelWithoutCallback();
            try
            {
                if (s_SceneView != null)
                {
                    if (s_Overlay != null) s_Overlay.displayed = s_RestoreOverlayDisplayed;
                    OmniViewStateRegistry.GetOrCreate(s_SceneView).WarpCameraOverride = s_RestoreWarpCamera;
                    s_SceneView.in2DMode = s_RestoreIn2DMode;
                    s_SceneView.isRotationLocked = s_RestoreRotationLocked;
                    // 論理eye復元後に投影遷移でcameraDistanceが変わることを防ぎます。
                    s_SceneView.LookAt(s_SceneView.pivot, s_RestoreRotation,
                        s_RestoreSize, s_RestoreOrthographic, true);
                    if (s_HasRestoreEye)
                    {
                        if (!Omni.Logical.SceneViewViewportController.TryMoveCamera(
                                s_SceneView, s_RestoreEye, s_RestoreRotation))
                        {
                            throw new InvalidOperationException(
                                "Could not restore the logical Scene View camera.");
                        }
                    }
                    else
                    {
                        s_SceneView.rotation = s_RestoreRotation;
                    }
                    s_SceneView.Repaint();
                    OmniInvariantMonitor.NotifyCameraDiscontinuity(s_SceneView, "RMB smoke restore");
                }
                if (s_CompanionView != null) s_CompanionView.Close();
                s_CompanionView = null;
                Selection.activeGameObject = s_RestoreSelection;
                Scene active = SceneManager.GetActiveScene();
                if (!active.IsValid() || !string.Equals(
                        active.path, s_ScenePath, StringComparison.Ordinal) || active.isDirty)
                {
                    throw new InvalidOperationException(
                        "Product Scene identity or clean state changed during smoke verification.");
                }
            }
            catch (Exception restoreException)
            {
                succeeded = false;
                message += " Restore failed: " + restoreException;
            }
            finally
            {
                s_Evidence?.Sample(s_SceneView?.camera, "restored");
                s_Evidence?.Dispose();
                if (s_Evidence != null && s_Evidence.Errors.Read().Total != 0)
                    succeeded = false;
                message += "; evidence=" + s_RunDirectory;
                try { s_Evidence?.Save(succeeded, message); }
                catch (Exception exception)
                {
                    succeeded = false;
                    message += "; evidence-save-failed=" + exception.Message;
                }
                s_Evidence = null;
                OmniExternalInputBridge.EvidenceDirectory = null;
                s_SceneView = null;
                s_ScenePath = null;
                s_BeforePath = null;
                s_AfterPath = null;
                s_InputEvidence = null;
                s_CaptureEvidence = false;
                s_StartPivotWritePath = null;
                completion?.Invoke(succeeded, message);
            }
        }

        private static void AbortForReload() =>
            Finish(false, "Product Scene interaction smoke aborted by assembly reload.");

        private static void AbortForQuit() =>
            Finish(false, "Product Scene interaction smoke aborted because Unity is quitting.");
    }
}
#endif
