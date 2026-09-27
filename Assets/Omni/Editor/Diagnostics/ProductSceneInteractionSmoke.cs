#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using Omni.Core;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.State;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Omni.Editor.Diagnostics
{
    /// <summary>
    /// 製品Sceneを変更せず、実Windows入力によるScene Viewの基本操作とGPU提示を確認します。
    /// </summary>
    internal static class ProductSceneInteractionSmoke
    {
        private const int SettleUpdateCount = 5;
        private const int CleanupMaximumUpdateCount = 30;
        private const int CleanupRequiredRepaints = 3;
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
        private static bool s_RestoreNavigatorVisible;
        private static bool s_RestoreOverlayHidden;
        private static SceneView s_CompanionView;
        private static string s_CompanionViewEntityId;
        private static SceneView[] s_PreexistingViews;
        private static bool s_CleaningUp;
        private static bool s_PendingSucceeded;
        private static string s_PendingMessage;
        private static int s_CleanupUpdateCount;
        private static int s_CleanupRepaintCount;
        private static string s_CleanupDiagnostic;
        private static Vector2 s_InputStart;
        private static Vector2 s_InputEnd;
        private static string s_InputRoute;
        private static bool s_InputRouteChanged;
        private static bool s_WatchingInput;
        private static int s_LastCleanupErrorCount;
        private static UnityEngine.Object[] s_RestoreSelectionObjects;
        private const string OwnedViewSessionKey = "Omni.RmbSmoke.OwnedView";
        private static readonly System.Reflection.FieldInfo OverlayDisplayedField =
            typeof(UnityEditor.Overlays.Overlay).GetField("m_Displayed",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        private static bool s_RestoreOverlayIntendedDisplayed;
        private static bool s_ExpectedOverlayVisible;
        private static bool s_HasFlightSample;
        private static Omni.Logical.Position3 s_PreviousFlightEye;
        private static Quaternion s_PreviousFlightRotation;
        private static int s_ForwardFlightSamples;
        private static double s_ForwardFlightDistance;
        private static bool s_IsFlightVariant;
        private static KeyCode s_FlightKey;
        private static int s_FlightVirtualKey;
        private static bool s_ReleaseMouseBeforeFlyKey;
        private static Vector3 s_FlightLocalDirection;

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

        internal static void RunVariant(string variant, Action<bool, string> completion)
        {
            const string hiddenSuffix = ".HiddenOverlay";
            bool hidden = variant.EndsWith(hiddenSuffix, StringComparison.Ordinal);
            string baseVariant = hidden ? variant.Substring(0, variant.Length - hiddenSuffix.Length) : variant;
            const string originSuffix = ".AtOrigin";
            bool origin = baseVariant == "Origin" || baseVariant.EndsWith(originSuffix, StringComparison.Ordinal);
            if (baseVariant.EndsWith(originSuffix, StringComparison.Ordinal))
                baseVariant = baseVariant.Substring(0, baseVariant.Length - originSuffix.Length);
            RunCore(true, !origin, completion,
                nearOrigin: origin, variant: baseVariant, forceHiddenOverlay: hidden);
        }

        private static void RunCore(
            bool captureEvidence,
            bool requireHugeNativePosition,
            Action<bool, string> completion,
            bool staticOnly = false,
            bool nearOrigin = false,
            string variant = null,
            bool forceHiddenOverlay = false)
        {
            if (s_Running || s_CleaningUp)
            {
                throw new InvalidOperationException(
                    "A product Scene interaction smoke is already running.");
            }

            Scene scene = SceneManager.GetActiveScene();
            SceneView sceneView = FindVisibleSceneView();
            if (!scene.IsValid() || !scene.isLoaded || string.IsNullOrWhiteSpace(scene.path))
            {
                throw new InvalidOperationException("The active product Scene is unavailable.");
            }
            bool productScene =
                scene.path.StartsWith("Assets/Omni/Demo/", StringComparison.Ordinal) ||
                scene.path.StartsWith(
                    "Assets/Scenes/", StringComparison.Ordinal) ||
                scene.path.StartsWith(
                    "Assets/Development/Tests/Functions/", StringComparison.Ordinal) ||
                scene.path.StartsWith(
                    "Assets/Omni/Verification/Functions/Lighting/", StringComparison.Ordinal);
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
            s_InputRoute = "not-started";
            s_InputRouteChanged = false;
            s_WatchingInput = false;
            s_HasRestoreEye = false;
            s_HasFlightSample = false;
            s_ForwardFlightSamples = 0;
            s_ForwardFlightDistance = 0;
            s_Evidence = null;
            s_CompanionViewEntityId = null;
            try
            {
            s_ScenePath = scene.path;
            s_RestoreRotation = sceneView.rotation;
            s_HasRestoreEye = Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                sceneView, out s_RestoreEye);
            s_RestoreSize = sceneView.size;
            s_RestoreOrthographic = sceneView.orthographic;
            s_RestoreIn2DMode = sceneView.in2DMode;
            s_RestoreRotationLocked = sceneView.isRotationLocked;
            s_RestoreSelectionObjects = Selection.objects;
            s_InputEvidence = string.Empty;
            s_CaptureEvidence = captureEvidence;
            s_StartPivotWritePath = "unavailable";
            s_BridgeSucceeded = false;
            s_MouseDownObserved = false;
            s_NativeInputComplete = false;
            s_StaticOnly = staticOnly;
            s_Variant = variant ?? "Default";
            s_IsFlightVariant = TryGetFlightVariantForTesting(s_Variant,
                out s_FlightKey, out s_FlightVirtualKey, out s_ReleaseMouseBeforeFlyKey,
                out s_FlightLocalDirection);
            s_ExpectedOverlayVisible = !forceHiddenOverlay && s_Variant != "HugeHiddenOverlay";
            s_RestoreWarpCamera = OmniViewStateRegistry.GetOrCreate(sceneView).WarpCameraOverride;
            sceneView.TryGetOverlay(Omni.Editor.Overlay.OmniSceneOverlay.OverlayId, out s_Overlay);
            s_RestoreOverlayIntendedDisplayed = ReadIntendedOverlayDisplay();
            s_RestoreNavigatorVisible = OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(sceneView);
            s_RestoreOverlayHidden = OmniViewStateRegistry.GetOrCreate(sceneView).OverlayHidden;
            if (!s_HasRestoreEye)
            {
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
            s_PreexistingViews = SnapshotSceneViews();
            s_Evidence.SampleSceneViews("before-test-view-create");
            s_Evidence.Sample(sceneView.camera, "initial");
            s_Evidence.Checkpoint("initial");
            AssemblyReloadEvents.beforeAssemblyReload += AbortForReload;
            EditorApplication.quitting += AbortForQuit;
            SceneView.beforeSceneGui += ObserveInputRoute;
            SceneView.duringSceneGui += ObserveFlightTranslation;

            // Product Sceneの内容ではなくScene Viewの基本操作を検証するため、現在の
            // ユーザー設定に依存しない透視・回転可能状態へ一時的に揃えます。終了時に
            // 必ず保存値へ復元します。
            sceneView.in2DMode = false;
            SetViewFixture(sceneView, sceneView.pivot, sceneView.rotation, sceneView.size,
                s_Variant == "HugeOrthographic");
            sceneView.isRotationLocked = false;
            if (s_Overlay == null && !s_StaticOnly)
                throw new InvalidOperationException("The Omni Overlay fixture is unavailable.");
            SetFixtureOverlayVisible(s_ExpectedOverlayVisible);
            if (requireHugeNativePosition || nearOrigin)
            {
                if (s_Variant != "HugeRadial")
                    OmniViewStateRegistry.GetOrCreate(sceneView).WarpCameraOverride = null;
                else if (s_RestoreWarpCamera == null)
                {
                    s_Evidence.Outcome.inputStartCondition = "NotExecuted: selected RadialCamera fixture unavailable";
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
                    s_Evidence.Outcome.inputStartCondition = "NotExecuted: requested logical eye fixture unavailable";
                    Finish(false, "Could not establish the huge Scene View eye.");
                    return;
                }
                // fixtureによる明示的移動を、無入力の製品移動として比較しません。
                OmniInvariantMonitor.NotifyCameraDiscontinuity(sceneView, "RMB smoke fixture setup");
                // 非表示化自身のupright正規化を、fixtureの回転代入で上書きしません。
                SetFixtureOverlayVisible(s_ExpectedOverlayVisible);
            }
            if (s_Variant == "MultipleViews")
            {
                s_CompanionView = ScriptableObject.CreateInstance<SceneView>();
                s_CompanionViewEntityId = s_CompanionView.GetEntityId().ToString();
                s_CompanionView.titleContent = new GUIContent("Omni RMB verification " + Path.GetFileName(s_RunDirectory));
                SessionState.SetString(OwnedViewSessionKey,
                    s_CompanionViewEntityId + "|" + s_CompanionView.titleContent.text);
                s_CompanionView.Show();
                s_CompanionView.position = new Rect(40, 80, 320, 240);
                OmniViewStateRegistry.GetOrCreate(s_CompanionView).WarpCameraOverride = null;
                s_CompanionView.pivot = Vector3.zero;
                s_CompanionView.Repaint();
                sceneView.Focus();
                s_Evidence.SampleSceneViews("after-test-view-create");
                s_Evidence.Checkpoint("after-test-view-create");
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
            catch (Exception exception)
            {
                if (s_Evidence != null) s_Evidence.Outcome.inputStartCondition = "Failed: " + exception.Message;
                Finish(false, "Smoke setup failed: " + exception);
            }
        }

        internal static void SetViewFixture(SceneView view, Vector3 pivot, Quaternion rotation, float size, bool orthographic)
        {
            view.LookAt(pivot, rotation, size, orthographic, true);
            // LookAt は m_Ortho だけを同期し、実Cameraは次Repaintまで旧投影です。
            // その間の cameraDistance が FOV=0 の透視式を読むことを防ぎます。
            if (view.camera != null) view.camera.orthographic = orthographic;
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
            bool navigatorVisible = OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(s_SceneView);
            s_InputRoute = navigatorVisible ? "omni" : "unity-native";
            bool expectedVisible = s_ExpectedOverlayVisible;
            if (navigatorVisible != expectedVisible || s_Overlay == null || s_Overlay.displayed != expectedVisible)
            {
                s_Evidence.Outcome.inputStartCondition = "Failed: navigator fixture does not match requested route";
                Finish(false, s_Evidence.Outcome.inputStartCondition);
                return;
            }
            if (!TryFindSceneCanvasRightDragPath(
                    s_SceneView, camera, out s_InputStart, out s_InputEnd, out string pathDiagnostic))
            {
                s_Evidence.Outcome.inputStartCondition = "Failed: " + pathDiagnostic;
                Finish(false, "input-start-condition=scene-canvas-path-unavailable; " + pathDiagnostic);
                return;
            }

            s_Evidence.Sample(camera, "before-input");
            s_Evidence.Outcome.inputStartCondition = "Passed: route=" + s_InputRoute +
                "; overlayDisplayed=" + s_Overlay.displayed + "; overlayIntended=" + ReadIntendedOverlayDisplay() + "; " + pathDiagnostic;
            s_WatchingInput = true;
            s_Evidence.Checkpoint("before-input");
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
                    s_Evidence.Outcome.inputEvidence = "bridge=" + succeeded + "; nativeComplete=" + s_NativeInputComplete + "; " + evidence;
                    s_Evidence.Checkpoint("input-response");
                    if (!succeeded)
                    {
                        Finish(false, "External RMB drag failed: " + evidence);
                        return;
                    }

                    s_RemainingUpdates = SettleUpdateCount;
                    EditorApplication.update += SettleAfterInput;
                    s_SceneView.Repaint();
                };
            if (s_IsFlightVariant)
                OmniExternalInputBridge.RequestRightDragWithHeldKey(s_SceneView, s_InputStart, s_InputEnd,
                    s_FlightVirtualKey, s_ReleaseMouseBeforeFlyKey, onInput);
            else
                OmniExternalInputBridge.RequestRightDrag(s_SceneView, s_InputStart, s_InputEnd, onInput);
        }

        private static void SettleAfterInput()
        {
            if (!s_Running)
            {
                EditorApplication.update -= SettleAfterInput;
                return;
            }

            if (s_SceneView == null || s_SceneView.camera == null)
            {
                Finish(false, "Primary Scene View or Camera disappeared while settling input.");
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
            s_WatchingInput = false;
            if (s_SceneView == null || s_SceneView.camera == null)
            {
                Finish(false, "Primary Scene View or Camera disappeared during capture.");
                return;
            }
            Quaternion actualRotation = s_SceneView.rotation;
            bool horizontal = IsHorizontalLookDominantForTesting(
                s_StartRotation, actualRotation, out string rotationDiagnostic);
            bool hasActualEye = Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                s_SceneView, out Omni.Logical.Position3 actualEye);
            bool eyeStable = s_HasStartEye && hasActualEye && actualEye.Equals(s_StartEye);
            bool flight = s_IsFlightVariant;
            bool eyeContract = HasValidEyeEvidenceForTesting(
                s_HasStartEye, hasActualEye, actualEye.Equals(s_StartEye), flight);
            // A rounded float pivot can change the final eye during rotation alone.
            // 回転が変わらないサンプルで、指定キーのカメラローカル軸への移動を独立に確認します。
            eyeContract &= !flight || s_ForwardFlightSamples > 0;
            RenderingErrorCapture.Snapshot errors = s_Evidence.Errors.Read();
            bool hasDriver = OmniSpaceLookDriver.TryGetLastDiagnostics(s_SceneView, out var driver);
            bool omniInputComplete = hasDriver && HasCompleteInputEvidenceForTesting(
                s_BridgeSucceeded, s_MouseDownObserved,
                driver.Completed && driver.Diagnostic == "completed:mouse-up",
                driver.AppliedDragEventCount);
            bool canvasRouteStable = IsCurrentInputPathStillOnSceneCanvas(out string finalPathDiagnostic);
            bool completeInput = s_InputRoute == "omni" ? omniInputComplete :
                s_NativeInputComplete && (!hasDriver || driver.AppliedDragEventCount == 0);
            completeInput &= s_BridgeSucceeded && !s_InputRouteChanged;
            string driverDiagnostic = DescribeSpaceLookDriver();
            bool clutchReleased = !Omni.Logical.SceneViewViewportController.IsNativeFlying(s_SceneView);
            bool guardIdle = DescribeFlightGuardIdle(out string guardDiagnostic);
            bool succeeded = (s_StaticOnly || (horizontal && completeInput && canvasRouteStable)) &&
                eyeContract && clutchReleased && (!flight || guardIdle) && errors.Total == 0;
            string inputStartCondition = "route=" + s_InputRoute + "; path=" + finalPathDiagnostic;
            string inputEvidence = "native=" + s_NativeInputComplete + "; omni=" + omniInputComplete +
                "; selected=" + completeInput + "; " + s_InputEvidence;
            string productInvariant = "eyeContract=" + eyeContract + "; clutchReleased=" + clutchReleased +
                "; errors=" + errors.Total + "; forwardFlightSamples=" + s_ForwardFlightSamples +
                "; forwardFlightDistance=" + s_ForwardFlightDistance.ToString("R", System.Globalization.CultureInfo.InvariantCulture) +
                "; flightKey=" + s_FlightKey + "; flightLocalDirection=" + s_FlightLocalDirection +
                "; directionalFlightSamples=" + s_ForwardFlightSamples +
                "; directionalFlightDistance=" + s_ForwardFlightDistance.ToString("R", System.Globalization.CultureInfo.InvariantCulture) +
                "; guardIdle=" + guardIdle + "; " + guardDiagnostic;
            s_Evidence.Outcome.inputEvidence = (s_StaticOnly ? "NotApplicable" : completeInput ? "Passed" : "Failed") +
                ": " + inputEvidence + "; routeChanged=" + s_InputRouteChanged;
            s_Evidence.Outcome.productInvariant = (eyeContract && clutchReleased && (!flight || guardIdle) && errors.Total == 0 ? "Passed: " : "Failed: ") + productInvariant;
            string result =
                $"RMB scene={s_ScenePath}; variant={s_Variant}; staticOnly={s_StaticOnly}; " +
                $"horizontal={horizontal}; eyeStable={eyeStable}; {productInvariant}; " +
                $"inputStartCondition={inputStartCondition}; inputEvidence={inputEvidence}; " +
                $"completeInput={completeInput}; canvasRouteStable={canvasRouteStable}; frustum={errors.frustum}; " +
                $"distanceForSort={errors.distanceForSort}; distanceAlongView={errors.distanceAlongView}; " +
                $"destroyedSceneViewCamera={errors.destroyedSceneViewCamera}; " +
                $"sceneViewMotionSetInputVector={errors.sceneViewMotionSetInputVector}; " +
                $"otherErrorAssertOrException={errors.otherErrorAssertOrException}; " +
                $"pivotWritePath={s_StartPivotWritePath}; {rotationDiagnostic}; spaceLook={driverDiagnostic};";
            Finish(succeeded, result);
        }

        private static bool TryFindSceneCanvasRightDragPath(
            SceneView sceneView, Camera camera, out Vector2 start, out Vector2 end, out string diagnostic)
        {
            start = Vector2.zero;
            end = Vector2.zero;
            diagnostic = "camera-unavailable";
            if (sceneView == null || camera == null)
            {
                return false;
            }

            IMGUIContainer canvas = sceneView.rootVisualElement.Q<IMGUIContainer>("unity-scene-view-camera-rect");
            if (canvas == null || canvas.contentRect.width <= 0f) return false;
            Vector2 viewport = canvas.contentRect.size;
            float pixelsPerGuiPoint = camera.pixelWidth / viewport.x;
            bool found = TryFindCanvasHorizontalPathForTesting(
                viewport,
                120.0f / pixelsPerGuiPoint,
                point => OmniExternalInputBridge.IsCameraGuiPointOnSceneCanvas(
                    sceneView, point, out string _),
                out start,
                out end);
            diagnostic = "gui-viewport=" + viewport + "; start=" + start + "; end=" + end +
                "; physical-drag-pixels=120; pixelsPerGuiPoint=" + pixelsPerGuiPoint + "; found=" + found;
            return found;
        }

        private static bool IsCurrentInputPathStillOnSceneCanvas(out string diagnostic)
        {
            diagnostic = "not-applicable";
            if (s_StaticOnly)
            {
                return true;
            }

            const int samples = 8;
            for (int i = 0; i <= samples; i++)
            {
                Vector2 point = Vector2.Lerp(s_InputStart, s_InputEnd, i / (float)samples);
                if (!OmniExternalInputBridge.IsCameraGuiPointOnSceneCanvas(
                        s_SceneView, point, out diagnostic))
                {
                    diagnostic = "path-changed-at=" + point + "; " + diagnostic;
                    return false;
                }
            }
            diagnostic = "path-stable";
            return true;
        }

        internal static bool TryFindCanvasHorizontalPathForTesting(
            Vector2 viewport, float dragDistance, Func<Vector2, bool> isCanvas,
            out Vector2 start, out Vector2 end)
        {
            start = Vector2.zero;
            end = Vector2.zero;
            if (isCanvas == null || !float.IsFinite(viewport.x) || !float.IsFinite(viewport.y) ||
                !float.IsFinite(dragDistance) || dragDistance <= 0f || viewport.x <= dragDistance || viewport.y <= 0.0f)
            {
                return false;
            }

            float[] xs = { 0.20f, 0.32f, 0.44f, 0.56f, 0.68f };
            float[] ys = { 0.72f, 0.62f, 0.52f, 0.42f, 0.32f };
            const int samples = 8;
            foreach (float yFraction in ys)
            foreach (float xFraction in xs)
            {
                Vector2 candidate = new Vector2(viewport.x * xFraction, viewport.y * yFraction);
                Vector2 candidateEnd = candidate + Vector2.right * dragDistance;
                if (candidateEnd.x > viewport.x || candidate.y < 0.0f || candidate.y > viewport.y)
                {
                    continue;
                }

                bool allCanvas = true;
                for (int i = 0; i <= samples; i++)
                {
                    if (!isCanvas(Vector2.Lerp(candidate, candidateEnd, i / (float)samples)))
                    {
                        allCanvas = false;
                        break;
                    }
                }
                if (allCanvas)
                {
                    start = candidate;
                    end = candidateEnd;
                    return true;
                }
            }
            return false;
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
            RenderingErrorCapture.Classify(condition, type) is >= 0 and <= 2;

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
                    try { continuation(); }
                    catch (Exception exception) { Finish(false, "Capture continuation failed: " + exception); }
                });
        }

        private static void Finish(bool succeeded, string message)
        {
            if (!s_Running)
            {
                return;
            }

            s_Running = false;
            s_CleaningUp = true;
            s_PendingSucceeded = succeeded;
            s_PendingMessage = message;
            s_CleanupDiagnostic = string.Empty;
            s_CleanupUpdateCount = 0;
            s_CleanupRepaintCount = 0;
            s_LastCleanupErrorCount = s_Evidence?.Errors.Read().Total ?? 0;
            s_WatchingInput = false;
            EditorApplication.update -= SettleAfterInput;
            SceneView.beforeSceneGui -= ObserveInputRoute;
            SceneView.duringSceneGui -= ObserveFlightTranslation;
            string failures = RunCleanupActionsForTesting(
                () => s_Evidence?.Checkpoint("before-restore"),
                OmniExternalInputBridge.CancelWithoutCallback,
                () => s_Evidence?.SampleSceneViews("before-restore"),
                RestorePrimarySceneView,
                CloseOwnedCompanionView,
                () => Selection.objects = s_RestoreSelectionObjects ?? Array.Empty<UnityEngine.Object>(),
                RestoreOverlay,
                () => { if (s_SceneView != null) s_Evidence?.Sample(s_SceneView.camera, "restored"); },
                () => s_Evidence?.SampleSceneViews("after-close-request"),
                () => s_Evidence?.Checkpoint("after-close-request"));
            if (failures.Length != 0)
            {
                s_PendingSucceeded = false;
                s_CleanupDiagnostic = failures;
                s_PendingMessage += "; restoration-failed=" + failures;
            }
            EditorApplication.update += VerifyCleanupAfterClose;
            SceneView.duringSceneGui += CountCleanupRepaint;
            if (s_SceneView != null) s_SceneView.Repaint();
        }

        internal static string RunCleanupActionsForTesting(params Action[] actions)
        {
            var failures = new List<string>();
            foreach (Action action in actions)
            {
                try { action(); }
                catch (Exception exception) { failures.Add(exception.ToString()); }
            }
            return string.Join("; ", failures);
        }

        private static void RestorePrimarySceneView()
        {
            if (s_SceneView == null)
            {
                throw new InvalidOperationException("Primary Scene View was destroyed during smoke verification.");
            }

            RestoreOverlay();
            OmniViewStateRegistry.GetOrCreate(s_SceneView).WarpCameraOverride = s_RestoreWarpCamera;
            s_SceneView.in2DMode = s_RestoreIn2DMode;
            s_SceneView.isRotationLocked = s_RestoreRotationLocked;
            SetViewFixture(s_SceneView, s_SceneView.pivot, s_RestoreRotation,
                s_RestoreSize, s_RestoreOrthographic);
            if (s_HasRestoreEye)
            {
                if (!Omni.Logical.SceneViewViewportController.TryMoveCamera(
                        s_SceneView, s_RestoreEye, s_RestoreRotation))
                {
                    throw new InvalidOperationException("Could not restore the logical Scene View camera.");
                }
            }
            else
            {
                s_SceneView.rotation = s_RestoreRotation;
            }
            s_SceneView.Repaint();
            OmniInvariantMonitor.NotifyCameraDiscontinuity(s_SceneView, "RMB smoke restore");
        }

        private static void CloseOwnedCompanionView()
        {
            SceneView companion = s_CompanionView;
            CloseOwnedViewForTesting(companion, s_CompanionViewEntityId);
            if (companion == null) s_CompanionView = null;
        }

        internal static void CloseOwnedViewForTesting(SceneView view, string expectedId)
        {
            if (view != null && view.GetEntityId().ToString() == expectedId) view.Close();
        }

        internal static string DescribeLifecycle()
        {
            var samples = new List<string>();
            // Include unregistered windows: a destroyed camera can stop a window before
            // normal Scene GUI callbacks, so sceneViews alone is not a complete inventory.
            foreach (SceneView view in Resources.FindObjectsOfTypeAll<SceneView>())
                samples.Add(JsonUtility.ToJson(SceneViewRenderingEvidence.CaptureSceneView(view, "inventory")));
            if (!ReferenceEquals(SceneView.currentDrawingSceneView, null))
                samples.Add(JsonUtility.ToJson(SceneViewRenderingEvidence.CaptureSceneView(
                    SceneView.currentDrawingSceneView, "current-drawing-including-destroyed")));
            return $"running={s_Running}; cleaningUp={s_CleaningUp}; ownedView={s_CompanionViewEntityId};\n" + string.Join("\n", samples);
        }

        private static SceneView FindVisibleSceneView()
        {
            SceneView active = SceneView.lastActiveSceneView;
            if (HasSceneCanvas(active)) return active;
            foreach (SceneView view in SceneView.sceneViews) if (HasSceneCanvas(view)) return view;
            return null;
        }

        private static bool HasSceneCanvas(SceneView view) => view != null && view.camera != null &&
            view.rootVisualElement.Q<IMGUIContainer>("unity-scene-view-camera-rect")?.panel != null;

        private static void CountCleanupRepaint(SceneView view)
        {
            if (s_CleaningUp && ReferenceEquals(view, s_SceneView) &&
                Event.current?.type == EventType.Repaint)
            {
                int errors = s_Evidence?.Errors.Read().Total ?? 0;
                s_CleanupRepaintCount = errors == s_LastCleanupErrorCount ? s_CleanupRepaintCount + 1 : 0;
                s_LastCleanupErrorCount = errors;
            }
        }

        private static void VerifyCleanupAfterClose()
        {
            if (!s_CleaningUp)
            {
                EditorApplication.update -= VerifyCleanupAfterClose;
                return;
            }

            s_CleanupUpdateCount++;
            try
            {
            s_Evidence?.SampleSceneViews("cleanup-update-" + s_CleanupUpdateCount);
            bool ownedViewGone = !ContainsSceneViewEntity(s_CompanionViewEntityId);
            bool existingCamerasAlive = ArePreexistingSceneViewCamerasAlive(out string cameraDiagnostic);
            bool restored = IsRestored(out string restoreDiagnostic);
            if (s_SceneView != null)
            {
                s_SceneView.Repaint();
            }

            if (ownedViewGone && existingCamerasAlive && restored &&
                s_CleanupRepaintCount >= CleanupRequiredRepaints)
            {
                CompleteCleanup(s_PendingSucceeded,
                    "cleanup=completed; updates=" + s_CleanupUpdateCount +
                    "; repaints=" + s_CleanupRepaintCount + "; " + cameraDiagnostic + "; " + restoreDiagnostic);
                return;
            }

            if (s_CleanupUpdateCount >= CleanupMaximumUpdateCount)
            {
                s_CleanupDiagnostic = "cleanup-timeout; ownedViewGone=" + ownedViewGone +
                    "; existingCamerasAlive=" + existingCamerasAlive +
                    "; repaints=" + s_CleanupRepaintCount + "; " + cameraDiagnostic + "; " + restoreDiagnostic;
                CompleteCleanup(false, s_CleanupDiagnostic);
            }
            }
            catch (Exception exception) { CompleteCleanup(false, "cleanup-observation-failed=" + exception); }
        }

        private static bool IsRestored(out string diagnostic)
        {
            Scene active = SceneManager.GetActiveScene();
            bool sceneClean = active.IsValid() && active.path == s_ScenePath && !active.isDirty;
            bool eyeRestored = s_SceneView != null && s_HasRestoreEye &&
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(s_SceneView, out var eye) && eye.Equals(s_RestoreEye);
            bool viewRestored = s_SceneView != null && s_SceneView.orthographic == s_RestoreOrthographic &&
                s_SceneView.in2DMode == s_RestoreIn2DMode && s_SceneView.isRotationLocked == s_RestoreRotationLocked &&
                s_SceneView.rotation.Equals(s_RestoreRotation) && s_SceneView.size.Equals(s_RestoreSize) &&
                OmniViewStateRegistry.GetOrCreate(s_SceneView).WarpCameraOverride == s_RestoreWarpCamera;
            bool overlayRestored = s_SceneView != null && ReadIntendedOverlayDisplay() == s_RestoreOverlayIntendedDisplayed &&
                OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(s_SceneView) == s_RestoreNavigatorVisible &&
                OmniViewStateRegistry.GetOrCreate(s_SceneView).OverlayHidden == s_RestoreOverlayHidden;
            bool selectionRestored = SameSelection(Selection.objects, s_RestoreSelectionObjects);
            diagnostic = $"sceneClean={sceneClean}; eyeRestored={eyeRestored}; viewRestored={viewRestored}; overlayRestored={overlayRestored}; selectionRestored={selectionRestored}";
            return sceneClean && eyeRestored && viewRestored && overlayRestored && selectionRestored;
        }

        private static bool SameSelection(UnityEngine.Object[] actual, UnityEngine.Object[] expected)
        {
            if (expected == null || actual.Length != expected.Length) return false;
            for (int i = 0; i < actual.Length; i++) if (actual[i] != expected[i]) return false;
            return true;
        }

        private static void ObserveInputRoute(SceneView view)
        {
            if (!s_WatchingInput || !ReferenceEquals(view, s_SceneView)) return;
            string route = OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(view) ? "omni" : "unity-native";
            s_InputRouteChanged |= route != s_InputRoute ||
                (s_Overlay != null && s_Overlay.displayed != s_ExpectedOverlayVisible);
        }

        private static void ObserveFlightTranslation(SceneView view)
        {
            if (!s_WatchingInput || !ReferenceEquals(view, s_SceneView)) return;
            // The controller was initialized before this subscription. Observe after its
            // Layout absorption: beforeSceneGui pairs the new rotation with the previous
            // Logical eye and can misclassify a delayed rotation-rounding delta as travel.
            if (Event.current?.type != EventType.Layout || !s_IsFlightVariant) return;

            bool active = OmniSceneNavigationInputBridge.GetInputState(out var input) ==
                OmniSceneNavigationInputBridge.SceneNavigationInputState.Active &&
                Vector3.Dot(input.LocalDirection, s_FlightLocalDirection) > 0f;
            bool hasEye = Omni.Logical.SceneViewViewportController.TryGetCameraPosition(view, out var eye);
            if (active && hasEye && s_HasFlightSample &&
                Omni.Logical.Position3.TryDifference(eye, s_PreviousFlightEye, out var delta) &&
                delta.TryToFloat3(out var localDelta) &&
                IsDirectionalFlightEvidenceForTesting(s_PreviousFlightRotation, view.rotation,
                    new Vector3(localDelta.x, localDelta.y, localDelta.z),
                    s_FlightLocalDirection, out float distance))
            {
                s_ForwardFlightSamples++;
                s_ForwardFlightDistance += distance;
            }
            s_HasFlightSample = active && hasEye;
            s_PreviousFlightEye = eye;
            s_PreviousFlightRotation = view.rotation;
        }

        internal static bool IsForwardFlightEvidenceForTesting(
            Quaternion previousRotation, Quaternion rotation, Vector3 delta, out float distance)
        {
            return IsDirectionalFlightEvidenceForTesting(
                previousRotation, rotation, delta, Vector3.forward, out distance);
        }

        /// <summary>実飛行中の移動が、指定キーのカメラローカル方向へ進んだことを確認します。</summary>
        internal static bool IsDirectionalFlightEvidenceForTesting(
            Quaternion previousRotation, Quaternion rotation, Vector3 delta,
            Vector3 localDirection, out float distance)
        {
            distance = Vector3.Dot(delta, rotation * localDirection);
            return previousRotation.Equals(rotation) && float.IsFinite(distance) && distance > 0f;
        }

        /// <summary>既存のW飛行名と、末尾にW/A/S/D/Q/Eを付けた実入力variantを解決します。</summary>
        internal static bool TryGetFlightVariantForTesting(
            string variant, out KeyCode key, out int virtualKey,
            out bool releaseMouseBeforeKey, out Vector3 localDirection)
        {
            key = KeyCode.None;
            virtualKey = 0;
            releaseMouseBeforeKey = false;
            localDirection = Vector3.zero;
            const string mouseFirst = "FlightMouseFirst";
            const string keyFirst = "FlightKeyFirst";
            if (variant == null) return false;
            string prefix;
            if (variant.StartsWith(mouseFirst, StringComparison.Ordinal))
            {
                prefix = mouseFirst;
                releaseMouseBeforeKey = true;
            }
            else if (variant.StartsWith(keyFirst, StringComparison.Ordinal))
            {
                prefix = keyFirst;
            }
            else return false;

            string suffix = variant.Substring(prefix.Length);
            char letter = suffix.Length == 0 ? 'W' : suffix.Length == 1 ? suffix[0] : '\0';
            switch (letter)
            {
                case 'W': key = KeyCode.W; localDirection = Vector3.forward; break;
                case 'A': key = KeyCode.A; localDirection = Vector3.left; break;
                case 'S': key = KeyCode.S; localDirection = Vector3.back; break;
                case 'D': key = KeyCode.D; localDirection = Vector3.right; break;
                case 'Q': key = KeyCode.Q; localDirection = Vector3.down; break;
                case 'E': key = KeyCode.E; localDirection = Vector3.up; break;
                default: return false;
            }
            virtualKey = letter;
            return true;
        }

        /// <summary>実入力終了後に、Unity側と互換ガード側の両方がIdleへ収束した証拠を残します。</summary>
        private static bool DescribeFlightGuardIdle(out string diagnostic)
        {
            var guard = OmniCameraFlyModeContextGuard.GetSnapshotForTesting();
            var axes = OmniSceneNavigationInputBridge.GetInputState(out _);
            diagnostic = $"guardSupported={guard.IsSupported}; guardPhase={guard.Phase}; " +
                $"guardedView={guard.GuardedSceneViewEntityId}; guardHeldKey={guard.HasLatchedFlyKey}; " +
                $"guardPendingClutch={guard.HasPendingUnityFlyClutch}; guardContextActive={guard.IsCameraFlyContextActive}; " +
                $"guardReason={guard.LeaseReason}; navigationAxes={axes}";
            return guard.IsSupported && guard.Phase == "Idle" &&
                guard.GuardedSceneViewEntityId == 0UL && !guard.HasLatchedFlyKey &&
                !guard.HasPendingUnityFlyClutch && !guard.IsCameraFlyContextActive &&
                axes == OmniSceneNavigationInputBridge.SceneNavigationInputState.Idle;
        }

        private static void SetFixtureOverlayVisible(bool visible)
        {
            // The app's visibility command also updates the navigation gate. Unity's displayed
            // event can be suppressed when force-hidden already makes the public value false.
            OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(s_SceneView, visible);
            if (!Omni.Logical.SceneViewViewportController.TrySetOverlayHiddenPreservingCoordinates(s_SceneView, !visible))
                throw new InvalidOperationException("Could not establish the Overlay visibility fixture.");
        }

        private static void RestoreOverlay()
        {
            if (s_SceneView == null) return;
            if (s_Overlay != null) s_Overlay.displayed = s_RestoreOverlayIntendedDisplayed;
            OmniSceneNavigationGestureRouter.SetNavigatorGateVisibleWithoutPersisting(s_SceneView, s_RestoreNavigatorVisible);
            if (!Omni.Logical.SceneViewViewportController.TrySetOverlayHiddenPreservingCoordinates(s_SceneView, s_RestoreOverlayHidden))
                throw new InvalidOperationException("Could not restore Overlay rendering state.");
        }

        private static bool ReadIntendedOverlayDisplay() => s_Overlay != null &&
            (OverlayDisplayedField?.GetValue(s_Overlay) is bool intended ? intended : s_Overlay.displayed);

        private static bool ContainsSceneViewEntity(string entityId)
        {
            if (string.IsNullOrEmpty(entityId)) return false;
            foreach (SceneView view in SceneView.sceneViews)
            {
                if (view != null && view.GetEntityId().ToString() == entityId) return true;
            }
            return false;
        }

        private static bool ArePreexistingSceneViewCamerasAlive(out string diagnostic)
        {
            if (s_PreexistingViews == null)
            {
                diagnostic = "preexisting-views-unavailable";
                return false;
            }

            foreach (SceneView view in s_PreexistingViews)
            {
                if (view == null || view.camera == null)
                {
                    diagnostic = "preexisting-view-or-camera-destroyed";
                    return false;
                }
            }
            diagnostic = "preexisting-cameras-alive";
            return true;
        }

        private static SceneView[] SnapshotSceneViews()
        {
            var views = new List<SceneView>();
            foreach (SceneView view in SceneView.sceneViews)
            {
                if (view != null) views.Add(view);
            }
            return views.ToArray();
        }

        private static void CompleteCleanup(bool succeeded, string cleanupMessage)
        {
            if (!s_CleaningUp)
            {
                return;
            }

            s_CleaningUp = false;
            EditorApplication.update -= VerifyCleanupAfterClose;
            SceneView.duringSceneGui -= CountCleanupRepaint;
            SceneView.beforeSceneGui -= ObserveInputRoute;
            SceneView.duringSceneGui -= ObserveFlightTranslation;
            AssemblyReloadEvents.beforeAssemblyReload -= AbortForReload;
            EditorApplication.quitting -= AbortForQuit;
            RenderingErrorCapture.Snapshot errors = s_Evidence?.Errors.Read();
            if (errors != null && errors.Total != 0)
            {
                succeeded = false;
            }
            string message = s_PendingMessage + "; " + cleanupMessage +
                "; errors=" + (errors?.Total ?? 0) + "; evidence=" + s_RunDirectory;
            Action<bool, string> completion = s_Completion;
            s_Completion = null;
            try
            {
                if (s_Evidence != null) s_Evidence.Outcome.restoration = cleanupMessage + "; " + s_CleanupDiagnostic;
                s_Evidence?.SampleSceneViews("cleanup-complete");
                s_Evidence?.Save(succeeded, message);
            }
            catch (Exception exception)
            {
                succeeded = false;
                message += "; evidence-save-failed=" + exception.Message;
            }
            finally
            {
                s_Evidence?.Dispose();
                if (!ContainsSceneViewEntity(s_CompanionViewEntityId)) SessionState.EraseString(OwnedViewSessionKey);
                s_Evidence = null;
                OmniExternalInputBridge.EvidenceDirectory = null;
                s_SceneView = null;
                s_CompanionView = null;
                s_CompanionViewEntityId = null;
                s_PreexistingViews = null;
                s_ScenePath = null;
                s_BeforePath = null;
                s_AfterPath = null;
                s_InputEvidence = null;
                s_CaptureEvidence = false;
                s_StartPivotWritePath = null;
                s_PendingMessage = null;
                completion?.Invoke(succeeded, message);
            }
        }
        private static void AbortForReload()
        {
            if (s_Running) Finish(false, "Product Scene interaction smoke aborted by assembly reload.");
            if (s_CleaningUp) CompleteCleanup(false, "cleanup-aborted-by-assembly-reload; convergence-unverified");
        }

        private static void AbortForQuit()
        {
            if (s_Running) Finish(false, "Product Scene interaction smoke aborted because Unity is quitting.");
            if (s_CleaningUp) CompleteCleanup(false, "cleanup-aborted-by-editor-quit; convergence-unverified");
        }

        [InitializeOnLoadMethod]
        private static void RecoverOwnedViewAfterReload()
        {
            EditorApplication.delayCall += () =>
            {
                string marker = SessionState.GetString(OwnedViewSessionKey, string.Empty);
                if (string.IsNullOrEmpty(marker) || s_Running || s_CleaningUp) return;
                foreach (SceneView view in SnapshotSceneViews())
                    if (view.GetEntityId() + "|" + view.titleContent.text == marker) view.Close();
                SessionState.EraseString(OwnedViewSessionKey);
            };
        }
    }
}
#endif
