using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Omni.Core;
using Omni.BatchRendering;
using Omni.Editor.Overlay;
using Omni.Editor.Diagnostics;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Omni.TestSupport;
using static Omni.TestSupport.SceneViewTestSupport;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>実際のScene ViewのOnGUIを通してクリック循環と領域外パンを検証します。</summary>
    public sealed class LogDepthSceneViewTests
    {
        [UnityTest]
        public IEnumerator Demo_RealSceneViewCyclesAndPansOutsideViewport() => VerifyDemo(false, false);

        [UnityTest]
        public IEnumerator Demo_OrthographicPansAndLooksOutsideViewport() => VerifyDemo(true, false);

        [UnityTest]
        public IEnumerator Demo_OrthographicPanSynchronizesSurfaceAndSuppressesAltMiddle() =>
            VerifyDemo(true, true);

        [UnityTest]
        public IEnumerator FlyModeReleaseOrders_DoNotLoseSceneViewContext()
        {
            SceneView view = SceneViewTestHost.AcquireLastActive();
            Assert.That(view, Is.Not.Null);

            var errorLogs = new List<string>();
            Application.LogCallback captureError = (condition, stackTrace, type) =>
            {
                if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
                {
                    errorLogs.Add(condition + "\n" + stackTrace);
                }
            };
            bool previousIgnoreFailingMessages = LogAssert.ignoreFailingMessages;
            Tool previousTool = Tools.current;
            Object[] previousSelection = Selection.objects;
            Quaternion previousRotation = view.rotation;
            Vector3 previousPivot = view.pivot;
            float previousSize = view.size;
            bool previousOrtho = view.orthographic;
            bool previousMaximized = view.maximized;
            bool previousNavigatorVisible =
                OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(view);
            bool hasPreviousEye =
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    view, out Omni.Logical.Position3 previousEye);

            LogAssert.ignoreFailingMessages = true;
            Application.logMessageReceived += captureError;
            try
            {
                view.maximized = true;
                view.Focus();
                Tools.current = Tool.None;
                Selection.objects = new Object[0];
                view.orthographic = false;
                view.LookAtDirect(Vector3.forward * 20.0f, Quaternion.identity, 20.0f);
                OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(view, true);
                for (int frame = 0; frame < 5; frame++)
                {
                    view.Repaint();
                    yield return null;
                }

                Vector2 point = new Vector2(view.camera.pixelWidth, view.camera.pixelHeight) /
                    (2.0f * EditorGUIUtility.pixelsPerPoint);
                yield return VerifyHeldFlyModeReleaseOrders(view, point);
            }
            finally
            {
                Tools.current = previousTool;
                Selection.objects = previousSelection;
                view.orthographic = previousOrtho;
                view.rotation = previousRotation;
                view.size = previousSize;
                view.pivot = previousPivot;
                if (hasPreviousEye)
                {
                    Omni.Logical.SceneViewViewportController.TryMoveCamera(
                        view, previousEye, previousRotation);
                }

                OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(
                    view, previousNavigatorVisible);
                view.maximized = previousMaximized;
                view.Repaint();
                Application.logMessageReceived -= captureError;
                LogAssert.ignoreFailingMessages = previousIgnoreFailingMessages;
            }

            Assert.That(errorLogs, Is.Empty, string.Join("\n---\n", errorLogs));
        }

        [UnityTest]
        public IEnumerator AltRightDolly_ContinuesAcrossSceneViewBoundaryUntilMouseUp()
        {
            SceneView view = SceneViewTestHost.AcquireLastActive();
            Assert.That(view, Is.Not.Null);
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);
            Tool previousTool = Tools.current;
            Quaternion previousRotation = view.rotation;
            Vector3 previousPivot = view.pivot;
            float previousSize = view.size;
            bool previousOrtho = view.orthographic;
            bool previousMaximized = view.maximized;
            bool previousHidden = state.OverlayHidden;
            bool previousObserver = state.UseGameCameraAsWarpCenter;
            bool previousComparison = state.ComparisonMode;
            bool previousExplore = state.ExploreFromSceneView;
            Camera previousWarpCamera = state.WarpCameraOverride;
            SceneViewWarpMode previousMode = state.SceneViewMode;
            Object[] previousSelection = Selection.objects;
            bool previousNavigatorVisible =
                OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(view);
            bool hasPreviousEye =
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    view, out Omni.Logical.Position3 previousEye);
            GameObject target = GameObject.CreatePrimitive(PrimitiveType.Cube);
            target.name = "__OmniAltRightBoundaryTarget";
            GameObject referenceObject = new("__OmniAltRightBoundaryReference");

            try
            {
                Camera referenceCamera = referenceObject.AddComponent<Camera>();
                referenceCamera.enabled = false;
                referenceObject.AddComponent<RadialCamera>();
                view.maximized = true;
                view.Focus();
                Tools.current = Tool.None;
                state.OverlayHidden = false;
                state.SceneViewMode = SceneViewWarpMode.Radial;
                state.WarpCameraOverride = referenceCamera;
                state.ExploreFromSceneView = true;
                view.orthographic = false;
                view.LookAtDirect(Vector3.zero, Quaternion.identity, 8f);
                OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(view, true);
                Selection.activeGameObject = target;
                Assert.That(
                    Omni.Logical.SceneViewViewportController.FocusSelection(view),
                    Is.True);

                for (int frame = 0; frame < 4; frame++)
                {
                    view.Repaint();
                    yield return null;
                }

                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                        view, out Omni.Logical.Position3 startEye),
                    Is.True);
                float pixelsPerPoint = Mathf.Max(
                    0.0001f, EditorGUIUtility.pixelsPerPoint);
                Vector2 start = new Vector2(
                    view.camera.pixelWidth * 0.5f,
                    view.camera.pixelHeight * 0.5f) / pixelsPerPoint;
                Vector2 returnedInside = start + new Vector2(36f, 12f);
                bool completed = false;
                bool succeeded = false;
                string report = null;
                RequireExternalInputHost();
                OmniExternalInputBridge.RequestAltRightDragAcrossBoundary(
                    view,
                    start,
                    returnedInside,
                    (ok, evidence) =>
                    {
                        completed = true;
                        succeeded = ok;
                        report = evidence;
                    });

                double deadline = EditorApplication.timeSinceStartup + 35d;
                while (!completed && EditorApplication.timeSinceStartup < deadline)
                {
                    view.Repaint();
                    yield return null;
                }

                Assert.That(completed && succeeded, Is.True, report);
                for (int frame = 0; frame < 3; frame++)
                {
                    view.Repaint();
                    yield return null;
                }

                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                        view, out Omni.Logical.Position3 endEye),
                    Is.True);
                Assert.That(
                    Omni.Logical.Position3.TryDifference(
                        endEye, startEye, out Omni.Logical.Vector3 eyeDelta),
                    Is.True);
                Assert.That(
                    Omni.Logical.Vector3.TryLength(
                        eyeDelta, out Omni.Logical.Scalar eyeDistance),
                    Is.True);
                Assert.That(eyeDistance, Is.GreaterThan(Omni.Logical.Scalar.Zero));
                Assert.That(
                    OmniSceneNavigationGestureRouter.IsGestureActive(view),
                    Is.False,
                    "RMB MouseUp must finish the latched Dolly gesture.");
                Assert.That(GUIUtility.hotControl, Is.Zero);
                StringAssert.Contains("observedDrag=9", report);
                TestContext.WriteLine("Alt+RMB boundary capture: " + report);
            }
            finally
            {
                OmniSceneNavigationGestureRouter.ResetAll();
                Selection.objects = previousSelection;
                Tools.current = previousTool;
                state.OverlayHidden = previousHidden;
                state.UseGameCameraAsWarpCenter = previousObserver;
                state.ComparisonMode = previousComparison;
                state.ExploreFromSceneView = previousExplore;
                state.WarpCameraOverride = previousWarpCamera;
                state.SceneViewMode = previousMode;
                view.orthographic = previousOrtho;
                view.LookAtDirect(previousPivot, previousRotation, previousSize);
                if (hasPreviousEye)
                {
                    Omni.Logical.SceneViewViewportController.TryMoveCamera(
                        view, previousEye, previousRotation);
                }
                view.maximized = previousMaximized;
                OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(
                    view, previousNavigatorVisible);
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(referenceObject);
            }
        }

        [UnityTest]
        public IEnumerator Demo_SelfCenteredRadialPerspectivePanSynchronizes512mSurface() =>
            VerifySelfCenteredRadialPerspectivePan(false);

        [UnityTest]
        public IEnumerator Demo_ExternalPointerHoverAndSurfacePanSynchronize512mSurface() =>
            VerifySelfCenteredRadialPerspectivePan(true);

        private IEnumerator VerifySelfCenteredRadialPerspectivePan(
            bool verifyExternalInput)
        {
            SceneView view = SceneViewTestHost.AcquireLastActive();
            Assert.That(view, Is.Not.Null);
            OmniViewState previousState = OmniViewStateRegistry.GetOrCreate(view);
            Tool previousTool = Tools.current;
            Quaternion previousRotation = view.rotation;
            Vector3 previousPivot = view.pivot;
            float previousSize = view.size;
            bool previousOrtho = view.orthographic;
            bool previousMaximized = view.maximized;
            bool previousHidden = previousState.OverlayHidden;
            bool previousObserver = previousState.UseGameCameraAsWarpCenter;
            bool previousComparison = previousState.ComparisonMode;
            SceneViewWarpMode previousMode = previousState.SceneViewMode;
            bool previousOrthoLog = previousState.OrthoLogGridEnabled;
            Object[] previousSelection = Selection.objects;
            bool hasPreviousEye =
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    view, out Omni.Logical.Position3 previousEye);

            EditorSceneManager.OpenScene(
                "Assets/Developer/Verification/Integration/Fixtures/Geometry/CameraCombinationVerification/CameraCombinationVerification.unity");
            // 標準状態で保存されたSceneを、Radialで操作するために切り替えます。
            RadialLoadedScenesScope radial = RadialLoadedScenesScope.Enter();
            view = SceneViewTestHost.AcquireLastActive();
            Assert.That(view, Is.Not.Null);
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);

            Rect previousWindow = SceneViewTestHost.EnsureOperableSize(view);
            try
            {
                view.maximized = true;
                view.Focus();
                Tools.current = Tool.None;
                state.OverlayHidden = false;
                state.SceneViewMode = SceneViewWarpMode.Radial;
                state.OrthoLogGridEnabled = false;
                state.WarpCameraOverride = RequireRadialSettingsSource();
                state.ExploreFromSceneView = true;
                view.orthographic = false;
                Quaternion topRotation = Quaternion.Euler(90f, 0f, 0f);
                view.LookAtDirect(Vector3.zero, topRotation, 20f);
                OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(view, true);
                Assert.That(
                    Omni.Logical.WarpCameraSelection.Resolve(state),
                    Is.SameAs(state.WarpCameraOverride));

                Assert.That(
                    GlobalObjectId.TryParse(
                        "GlobalObjectId_V1-2-6e8c34b876e3a7c4e88ad82e53ba7d50-858665308-0",
                        out GlobalObjectId targetId),
                    Is.True);
                GameObject target =
                    GlobalObjectId.GlobalObjectIdentifierToObjectSlow(targetId) as GameObject;
                Assert.That(target, Is.Not.Null);
                Assert.That(target.name, Is.EqualTo("5.1200e+02,7.6950e+02"));
                Assert.That(target.transform.parent.name, Is.EqualTo("Root"));
                Assert.That(
                    target.transform.parent.parent.name,
                    Is.EqualTo("5_Origin:Green:Camera"));
                Assert.That(target.GetComponent<Omni.Logical.Transform>(), Is.Null);
                Selection.activeGameObject = target;

                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryMoveCamera(
                        view, Omni.Logical.Position3.Zero, topRotation),
                    Is.True);
                for (int frame = 0; frame < 3; frame++)
                {
                    view.Repaint();
                    yield return null;
                }

                Assert.That(
                    OmniNavigationAnchorResolver.TryResolveObjectAnchor(
                        view,
                        state,
                        target,
                        OmniNavigationAnchorSource.ActiveSelection,
                        out OmniNavigationAnchor targetAnchor),
                    Is.True);
                Vector3 backward = -(topRotation * Vector3.forward);
                Assert.That(
                    Omni.Logical.Vector3.TryFromFloat3(
                        new float3(backward.x, backward.y, backward.z),
                        out Omni.Logical.Vector3 logicalBackward),
                    Is.True);
                Assert.That(
                    Omni.Logical.Scalar.TryFromFloat(3050f, out Omni.Logical.Scalar logicalDepth),
                    Is.True);
                Assert.That(
                    Omni.Logical.Vector3.TryScale(
                        logicalBackward, logicalDepth, out Omni.Logical.Vector3 eyeOffset),
                    Is.True);
                Assert.That(
                    Omni.Logical.Position3.TryAdd(
                        targetAnchor.Position, eyeOffset, out Omni.Logical.Position3 centeredEye),
                    Is.True);
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryMoveCamera(
                        view, centeredEye, topRotation),
                    Is.True);
                for (int frame = 0; frame < 4; frame++)
                {
                    view.Repaint();
                    yield return null;
                }

                float pixelsPerPoint = Mathf.Max(0.0001f, EditorGUIUtility.pixelsPerPoint);
                Vector2 viewportCenter =
                    new Vector2(view.camera.pixelWidth, view.camera.pixelHeight) * 0.5f;
                Vector2 pointerGui = viewportCenter / pixelsPerPoint;
                Assert.That(
                    OmniPointerSurfaceResolver.TryResolveSurfaceAnchor(
                        view, state, pointerGui, out OmniNavigationAnchor surfaceAnchor),
                    Is.EqualTo(OmniPointerSurfaceStatus.Hit));
                Assert.That(surfaceAnchor.Target, Is.SameAs(target));
                targetAnchor = surfaceAnchor;
                Assert.That(
                    Vector2.Distance(targetAnchor.GuiPosition, viewportCenter),
                    Is.LessThanOrEqualTo(1f));

                Object[] selectionConditions =
                {
                    null,
                    target.transform.parent.gameObject,
                    target,
                };
                for (int selectionIndex = 0;
                     selectionIndex < selectionConditions.Length;
                     selectionIndex++)
                {
                    Selection.activeObject = selectionConditions[selectionIndex];
                    Assert.That(
                        OmniPointerSurfaceResolver.TryResolveSurfaceAnchor(
                            view, state, pointerGui, out OmniNavigationAnchor conditionAnchor),
                        Is.EqualTo(OmniPointerSurfaceStatus.Hit));
                    Assert.That(conditionAnchor.Target, Is.SameAs(target));
                    Assert.That(conditionAnchor.Position, Is.EqualTo(targetAnchor.Position));
                }

                Transform unityTransform = target.transform;
                Transform originalParent = unityTransform.parent;
                Vector3 originalLocalPosition = unityTransform.localPosition;
                Quaternion originalLocalRotation = unityTransform.localRotation;
                Vector3 originalLocalScale = unityTransform.localScale;
                Quaternion cameraRotation = view.rotation;
                float cameraFov = view.camera.fieldOfView;
                float cameraSize = view.size;
                Omni.Logical.Position3 initialEye;
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                        view, out initialEye),
                    Is.True);

                Vector2 edgeDelta = new Vector2(
                    Mathf.Min(360f, view.camera.pixelWidth * 0.34f),
                    -Mathf.Min(220f, view.camera.pixelHeight * 0.28f));
                yield return VerifySelfCenteredRadialPerspectivePanPath(
                    view, state, targetAnchor.Position, edgeDelta, topRotation);
                yield return VerifySelfCenteredRadialPerspectivePanPath(
                    view, state, targetAnchor.Position, -edgeDelta, topRotation);

                if (verifyExternalInput)
                {
                    Vector2 externalDelta = new Vector2(120f, -72f);
                    yield return VerifyExternalMiddlePanPath(
                        view, state, target, targetAnchor.Position, externalDelta);
                    yield return VerifyExternalMiddlePanPath(
                        view, state, target, targetAnchor.Position, -externalDelta);
                }
                yield return VerifySelfCenteredRadialPerspectivePanPath(
                    view, state, targetAnchor.Position, -edgeDelta, topRotation);

                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                        view, out Omni.Logical.Position3 beforeDisabledEye),
                    Is.True);
                Assert.That(
                    OmniNavigationProjection.TryProject(
                        view,
                        state,
                        targetAnchor.Position,
                        out _,
                        out Vector2 disabledAnchorGui,
                        out _),
                    Is.True);
                Vector2 disabledMouse = disabledAnchorGui / pixelsPerPoint;
                SendCameraCanvasEvent(
                    view, EventType.MouseDown, 2, disabledMouse, Vector2.zero, alt: true);
                Assert.That(OmniSceneNavigationGestureRouter.IsGestureActive(view), Is.False);
                SendCameraCanvasEvent(
                    view,
                    EventType.MouseDrag,
                    2,
                    disabledMouse + new Vector2(80f, 45f),
                    new Vector2(160f, 90f),
                    alt: false);
                SendCameraCanvasEvent(
                    view,
                    EventType.MouseUp,
                    2,
                    disabledMouse + new Vector2(80f, 45f),
                    Vector2.zero);
                view.Repaint();
                yield return null;
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                        view, out Omni.Logical.Position3 afterDisabledEye),
                    Is.True);
                Assert.That(afterDisabledEye, Is.EqualTo(beforeDisabledEye));

                Assert.That(unityTransform.parent, Is.SameAs(originalParent));
                Assert.That(unityTransform.localPosition, Is.EqualTo(originalLocalPosition));
                Assert.That(unityTransform.localRotation, Is.EqualTo(originalLocalRotation));
                Assert.That(unityTransform.localScale, Is.EqualTo(originalLocalScale));
                Assert.That(Quaternion.Angle(view.rotation, cameraRotation), Is.LessThan(0.001f));
                Assert.That(view.camera.fieldOfView, Is.EqualTo(cameraFov).Within(0.0001f));
                Assert.That(view.size, Is.EqualTo(cameraSize).Within(0.0001f));
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                        view, out Omni.Logical.Position3 finalEye),
                    Is.True);
                Assert.That(finalEye, Is.Not.EqualTo(initialEye));
            }
            finally
            {
                radial.Dispose();
                OmniSceneNavigationGestureRouter.CloseNavigatorGateWithoutPersisting(view);
                Selection.objects = previousSelection;
                Tools.current = previousTool;
                state.UseGameCameraAsWarpCenter = previousObserver;
                state.ComparisonMode = previousComparison;
                state.SceneViewMode = previousMode;
                state.OverlayHidden = previousHidden;
                state.OrthoLogGridEnabled = previousOrthoLog;
                view.orthographic = previousOrtho;
                view.rotation = previousRotation;
                view.size = previousSize;
                view.pivot = previousPivot;
                if (hasPreviousEye)
                {
                    Omni.Logical.SceneViewViewportController.TryMoveCamera(
                        view, previousEye, previousRotation, previousObserver);
                }

                OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(view, !previousHidden);
                view.maximized = previousMaximized;
                SceneViewTestHost.RestoreSize(view, previousWindow);
                view.Repaint();
            }
        }

        /// <summary>
        /// 外部Observer（比較表示、基準カメラRを中心に写像）でも、MMBドラッグでPivotがカーソルの移動量へ
        /// 1:1で追従します（このとき表面Pickingは使えず、Pivotがアンカーになります）。
        /// </summary>
        [UnityTest]
        public IEnumerator ExternalObserverMiddlePan_SynchronizesPivotWithCursor() =>
            VerifyExternalObserverMiddlePan();

        private IEnumerator VerifyExternalObserverMiddlePan()
        {
            SceneView view = SceneViewTestHost.AcquireLastActive();
            Assert.That(view, Is.Not.Null);
            OmniViewState previousState = OmniViewStateRegistry.GetOrCreate(view);
            Tool previousTool = Tools.current;
            Quaternion previousRotation = view.rotation;
            Vector3 previousPivot = view.pivot;
            float previousSize = view.size;
            bool previousOrtho = view.orthographic;
            bool previousMaximized = view.maximized;
            bool previousHidden = previousState.OverlayHidden;
            bool previousObserver = previousState.UseGameCameraAsWarpCenter;
            bool previousComparison = previousState.ComparisonMode;
            SceneViewWarpMode previousMode = previousState.SceneViewMode;
            bool previousOrthoLog = previousState.OrthoLogGridEnabled;
            Camera previousWarpCamera = previousState.WarpCameraOverride;
            bool previousExplore = previousState.ExploreFromSceneView;
            Object[] previousSelection = Selection.objects;
            bool hasPreviousEye =
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    view, out Omni.Logical.Position3 previousEye);

            EditorSceneManager.OpenScene(
                "Assets/Developer/Verification/Integration/Fixtures/Geometry/CameraCombinationVerification/CameraCombinationVerification.unity");
            // 標準状態で保存されたSceneを、Radialで操作するために切り替えます。
            RadialLoadedScenesScope radial = RadialLoadedScenesScope.Enter();
            view = SceneViewTestHost.AcquireLastActive();
            Assert.That(view, Is.Not.Null);
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);

            try
            {
                view.maximized = true;
                view.Focus();
                Tools.current = Tool.None;
                state.OverlayHidden = false;
                state.SceneViewMode = SceneViewWarpMode.Radial;
                state.OrthoLogGridEnabled = false;
                state.WarpCameraOverride = RequireRadialSettingsSource();
                state.ExploreFromSceneView = false;
                state.ComparisonMode = true;
                view.orthographic = false;
                view.LookAtDirect(Vector3.zero, Quaternion.identity, 20f);
                OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(view, true);
                Selection.activeObject = null;

                Assert.That(
                    GlobalObjectId.TryParse(
                        "GlobalObjectId_V1-2-6e8c34b876e3a7c4e88ad82e53ba7d50-858665308-0",
                        out GlobalObjectId targetId),
                    Is.True);
                GameObject target =
                    GlobalObjectId.GlobalObjectIdentifierToObjectSlow(targetId) as GameObject;
                Assert.That(target, Is.Not.Null);

                // 基準カメラRから対象へ向かう線上にEyeを置いて対象を正面に見る。
                // 写像後のカメラ相対の奥行きは約1（距離が2倍になるごとに写像距離が1進む）で、
                // 対象がRの線形域の外にあっても、Rから離れた圧縮域の表面点を測れる。
                Assert.That(
                    Omni.Logical.WarpCameraSelection.TryResolveEffectiveRadialCenter(
                        state, view, Omni.Logical.SceneViewRenderContext.None,
                        out Omni.Logical.Position3 center),
                    Is.True);
                Assert.That(
                    OmniApproachDriver.TryResolveNavigationTarget(
                        view, target, out OmniNavigationTarget navigationTarget),
                    Is.True);
                Assert.That(
                    Omni.Logical.Position3.TryDifference(
                        navigationTarget.Position, center,
                        out Omni.Logical.Vector3 toTarget),
                    Is.True);
                Assert.That(
                    toTarget.TryToFloat3(out Unity.Mathematics.float3 toTargetFloat),
                    Is.True);
                Vector3 direction =
                    new Vector3(toTargetFloat.x, toTargetFloat.y, toTargetFloat.z).normalized;
                Assert.That(
                    direction.sqrMagnitude, Is.GreaterThan(0.5f),
                    "R must not coincide with the target.");
                Quaternion lookRotation = Quaternion.LookRotation(
                    direction, Mathf.Abs(direction.y) > 0.99f ? Vector3.forward : Vector3.up);
                // 対象の直径の2倍手前（Rと対象の中間より近ければその位置）に置き、対象を確実に描く。
                float targetDistance = new Vector3(
                    toTargetFloat.x, toTargetFloat.y, toTargetFloat.z).magnitude;
                float backOff = 0.5f * targetDistance;
                if (navigationTarget.Diameter.TryToDouble(out double targetDiameter) &&
                    targetDiameter > 0d)
                {
                    backOff = Mathf.Min(backOff, 2f * (float)targetDiameter);
                }
                Assert.That(
                    Omni.Logical.Scalar.TryFromFloat(
                        1f - (backOff / targetDistance), out Omni.Logical.Scalar half),
                    Is.True);
                Assert.That(
                    Omni.Logical.Vector3.TryScale(toTarget, half, out Omni.Logical.Vector3 halfWay),
                    Is.True);
                Assert.That(
                    Omni.Logical.Position3.TryAdd(
                        center, halfWay, out Omni.Logical.Position3 eye),
                    Is.True);
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryMoveCamera(
                        view, eye, lookRotation, preferObserverWarped: true),
                    Is.True);
                for (int frame = 0; frame < 4; frame++)
                {
                    view.Repaint();
                    yield return null;
                }

                Assert.That(
                    global::Omni.RadialGlobalRenderSystem.TryGetViewportVeto(out string vetoReason),
                    Is.False,
                    "The virtual viewport must be active: " + vetoReason);
                Assert.That(
                    OmniSceneNavigationGestureRouter.ResolvePanPolicy(view, state),
                    Is.EqualTo(OmniNavigationPanPolicy.ObserverRadialPerspective));
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetLogicalNavigationEye(
                        view, out Omni.Logical.Position3 beforeEye),
                    Is.True);
                Quaternion beforeRotation = view.rotation;
                float beforeSize = view.size;

                float pixelsPerPoint = Mathf.Max(0.0001f, EditorGUIUtility.pixelsPerPoint);
                Vector2 start = new(
                    view.camera.pixelWidth * 0.5f / pixelsPerPoint,
                    view.camera.pixelHeight * 0.5f / pixelsPerPoint);

                // 押下点の最前面表面を、MouseDownと同じ経路で確定する。表面点が押下カーソルの
                // 位置に描かれていなければ、Pan以前に写像空間の取り違えがある。
                Assert.That(
                    OmniNavigationAnchorResolver.TryResolvePan(
                        view, state, start, out OmniNavigationAnchor surface,
                        out OmniPointerSurfaceStatus surfaceStatus),
                    Is.True);
                Vector2 beforeGui = surface.GuiPosition;
                if (surfaceStatus == OmniPointerSurfaceStatus.Hit)
                {
                    Assert.That(
                        Vector2.Distance(beforeGui, start * pixelsPerPoint),
                        Is.LessThanOrEqualTo(1.5f),
                        "The picked surface point must be drawn under the cursor.");
                }

                Vector2 requestedGuiDelta = new(72f, 36f);
                bool completed = false;
                bool succeeded = false;
                string report = null;
                RequireExternalInputHost();
                OmniExternalInputBridge.RequestMiddleDrag(
                    view, start, start + requestedGuiDelta,
                    (ok, evidence) =>
                    {
                        completed = true;
                        succeeded = ok;
                        report = evidence;
                    });
                double deadline = EditorApplication.timeSinceStartup + 20d;
                while (!completed && EditorApplication.timeSinceStartup < deadline)
                {
                    view.Repaint();
                    yield return null;
                }
                Assert.That(completed && succeeded, Is.True, report);
                for (int frame = 0; frame < 4; frame++)
                {
                    view.Repaint();
                    yield return null;
                }

                // 押下した表面点の現在GUI位置が、押下GUI位置 + カーソル総移動量（描画ピクセル）に一致する。
                Assert.That(
                    OmniNavigationProjection.TryProject(
                        view, state, surface.Position,
                        out _, out Vector2 afterGui, out _),
                    Is.True);
                Vector2 actualGuiDelta = afterGui - beforeGui;
                Vector2 expectedGuiDelta = requestedGuiDelta * pixelsPerPoint;
                float syncError = Vector2.Distance(actualGuiDelta, expectedGuiDelta);
                TestContext.WriteLine(
                    "External observer MMB: anchor=" + surface.Source +
                    ", status=" + surfaceStatus + ", expected=" + expectedGuiDelta +
                    ", actual=" + actualGuiDelta + ", error=" + syncError +
                    ", report=" + report);
                Assert.That(
                    syncError,
                    Is.LessThanOrEqualTo(1.5f),
                    "anchor=" + surface.Source + ", status=" + surfaceStatus +
                    ", expected=" + expectedGuiDelta + ", actual=" + actualGuiDelta +
                    ", report=" + report);
                Assert.That(view.rotation, Is.EqualTo(beforeRotation));
                Assert.That(view.size, Is.EqualTo(beforeSize));
                Assert.That(OmniSceneNavigationGestureRouter.IsGestureActive(view), Is.False);
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetLogicalNavigationEye(
                        view, out Omni.Logical.Position3 afterEye),
                    Is.True);
                Assert.That(afterEye, Is.Not.EqualTo(beforeEye), "The Eye must have moved.");
            }
            finally
            {
                radial.Dispose();
                OmniSceneNavigationGestureRouter.CloseNavigatorGateWithoutPersisting(view);
                Selection.objects = previousSelection;
                Tools.current = previousTool;
                state.WarpCameraOverride = previousWarpCamera;
                state.ExploreFromSceneView = previousExplore;
                state.UseGameCameraAsWarpCenter = previousObserver;
                state.ComparisonMode = previousComparison;
                state.SceneViewMode = previousMode;
                state.OverlayHidden = previousHidden;
                state.OrthoLogGridEnabled = previousOrthoLog;
                view.orthographic = previousOrtho;
                view.rotation = previousRotation;
                view.size = previousSize;
                view.pivot = previousPivot;
                if (hasPreviousEye)
                {
                    Omni.Logical.SceneViewViewportController.TryMoveCamera(
                        view, previousEye, previousRotation, previousObserver);
                }

                OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(view, !previousHidden);
                view.maximized = previousMaximized;
                view.Repaint();
            }
        }

        [UnityTest]
        public IEnumerator Demo_RadialCameraSelectionIsSeparatedInGpuSceneView()
        {
            EditorSceneManager.OpenScene(
                "Assets/Developer/Verification/Integration/Fixtures/Geometry/LogDepthVerification/LogDepthVerification.unity");
            SceneView view = SceneViewTestHost.AcquireLastActive();
            Assert.That(view, Is.Not.Null);
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);
            Camera cameraA = GameObject.Find("Main Camera")?.GetComponent<Camera>();
            Assert.That(cameraA, Is.Not.Null);
            RadialCamera driverA = cameraA.GetComponent<RadialCamera>();
            Assert.That(driverA, Is.Not.Null);

            Camera oldOverride = state.WarpCameraOverride;
            bool oldExplore = state.ExploreFromSceneView;
            SceneViewWarpMode oldMode = state.SceneViewMode;
            bool oldHidden = state.OverlayHidden;
            Quaternion oldRotation = view.rotation;
            Vector3 oldPivot = view.pivot;
            float oldSize = view.size;
            bool oldOrtho = view.orthographic;
            bool oldDrawGizmos = view.drawGizmos;
            bool hasOldEye =
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    view, out Omni.Logical.Position3 oldEye);
            OmniMeshDisplayMode oldStandardDisplay = state.StandardDisplayMode;
            OmniMeshDisplayMode oldRadialDisplay = state.RadialDisplayMode;
            bool oldConnections = state.ConnectionWireEnabled;
            Omni.Logical.ScalarField oldNearClip = driverA.nearClip;
            bool oldDriverEnabled = driverA.enabled;
            Vector3 sourcePosition = cameraA.transform.position;
            Quaternion sourceRotation = cameraA.transform.rotation;
            Omni.Logical.Transform logicalCameraA = cameraA.GetComponent<Omni.Logical.Transform>();
            Omni.Logical.Position3 oldLogicalPosition = Omni.Logical.Position3.Zero;
            Omni.Logical.Quaternion oldLogicalRotation = Omni.Logical.Quaternion.Identity;
            Omni.Logical.Vector3 oldLogicalScale = Omni.Logical.Vector3.One;
            bool hasLogicalCameraA = logicalCameraA != null && logicalCameraA.TryGetWorldTrs(
                out oldLogicalPosition, out oldLogicalRotation, out oldLogicalScale);

            var cameraBObject = new GameObject("__WarpSelectionGpuCameraB");
            Camera cameraB = cameraBObject.AddComponent<Camera>();
            cameraB.enabled = false;
            RadialCamera driverB = cameraBObject.AddComponent<RadialCamera>();
            string outputDirectory = Path.GetFullPath("Temp/OmniLogDepthVerification");
            Directory.CreateDirectory(outputDirectory);
            string exploreSmallPath = Path.Combine(outputDirectory, "selection-explore-m2.png");
            string exploreLargePath = Path.Combine(outputDirectory, "selection-explore-m20.png");
            string observerBeforePath = Path.Combine(outputDirectory, "selection-observer-before.png");
            string observerMovedSourcePath = Path.Combine(outputDirectory, "selection-observer-moved-source.png");
            string cameraBPath = Path.Combine(outputDirectory, "selection-camera-b.png");
            string standardPath = Path.Combine(outputDirectory, "selection-camera-a-lost-standard.png");

            try
            {
                state.OverlayHidden = false;
                state.WarpCameraOverride = cameraA;
                state.ExploreFromSceneView = true;
                view.orthographic = false;
                view.drawGizmos = false;
                state.StandardDisplayMode = OmniMeshDisplayMode.None;
                state.RadialDisplayMode = OmniMeshDisplayMode.Shading;
                state.ConnectionWireEnabled = false;
                view.LookAtDirect(Vector3.forward * 20f, Quaternion.identity, 20f);
                PlaceLogicalEyeAtOrigin(view);
                view.Focus();

                // 写像の S は 1 に固定なので、圧縮の強さは View Scale（M）で変えます。
                driverA.SetViewScale(2f);
                driverA.enabled = true;
                cameraB.depth = cameraA.depth + 1000f;
                driverB.SetViewScale(2f);
                RadialGlobalRenderSystem.MarkDirty();

                yield return CaptureSceneView(exploreSmallPath);
                AssertColoredTargetPixels(exploreSmallPath);
                AssertIntendedTargetAtCenter(exploreSmallPath);

                driverA.SetViewScale(20f);
                RadialGlobalRenderSystem.MarkDirty();
                yield return CaptureSceneView(exploreLargePath);
                AssertColoredTargetPixels(exploreLargePath);
                AssertIntendedTargetAtCenter(exploreLargePath);
                RadialWarpSource exploreSource =
                    RadialGlobalEditorDriver.ResolveDriverForTesting(view.camera);
                Assert.That(exploreSource.IsSelfCentered, Is.True);
                Assert.That(exploreSource.Driver.EffectiveFarClip, Is.EqualTo(driverA.EffectiveFarClip));
                StringAssert.Contains(
                    "pass=true",
                    OmniSceneViewCapture.Compare(exploreSmallPath, exploreLargePath),
                    "探索ONは圧縮中心と観察視点が一致するため、放射圧縮の設定変更は視線上の深度だけを" +
                    "変え、透視投影後のXYを変えません。設定反映は上の描画Driver値で検証します。");
                Assert.That(cameraA.transform.position, Is.EqualTo(sourcePosition));
                Assert.That(cameraA.transform.rotation, Is.EqualTo(sourceRotation));

                driverA.SetViewScale(2f);
                state.ExploreFromSceneView = false;
                Assert.That(Omni.Logical.WarpCameraSelection.TryResolveEffectiveRadialCenter(
                    state, view, in Omni.Logical.SceneViewRenderContext.None,
                    out Omni.Logical.Position3 centerBeforeSourceMove), Is.True);

                if (hasLogicalCameraA)
                {
                    Assert.That(Omni.Logical.Vector3.TryFromFloat3(
                        new float3(15f, 3f, -7f), out Omni.Logical.Vector3 sourceDelta), Is.True);
                    Assert.That(Omni.Logical.Position3.TryAdd(
                        oldLogicalPosition, sourceDelta, out Omni.Logical.Position3 movedSource), Is.True);
                    Assert.That(logicalCameraA.SetWorld(
                        movedSource, oldLogicalRotation, oldLogicalScale), Is.True);
                }
                else
                {
                    cameraA.transform.position = sourcePosition + new Vector3(15f, 3f, -7f);
                }
                Assert.That(Omni.Logical.WarpCameraSelection.TryResolveEffectiveRadialCenter(
                    state, view, in Omni.Logical.SceneViewRenderContext.None,
                    out Omni.Logical.Position3 centerAfterSourceMove), Is.True);
                Assert.That(Omni.Logical.Position3.TryDifference(
                    centerAfterSourceMove, centerBeforeSourceMove,
                    out Omni.Logical.Vector3 sourceCenterDelta), Is.True);
                Assert.That(Omni.Logical.Vector3.TryLength(
                    sourceCenterDelta, out Omni.Logical.Scalar sourceCenterDistance), Is.True);
                Assert.That(sourceCenterDistance, Is.GreaterThan(Omni.Logical.Scalar.Zero),
                    "探索OFFの圧縮基準はRadialCamera A本体のLogical移動へ追従する必要があります。");

                state.WarpCameraOverride = cameraB;
                state.ExploreFromSceneView = false;
                RadialGlobalRenderSystem.MarkDirty();
                for (int frame = 0; frame < 6; frame++)
                {
                    view.Repaint();
                    yield return null;
                }
                RadialWarpSource observerSource =
                    RadialGlobalEditorDriver.ResolveDriverForTesting(view.camera);
                Assert.That(observerSource.Driver, Is.SameAs(driverB));
                Assert.That(observerSource.IsSelfCentered, Is.False);
                yield return CaptureSceneView(observerBeforePath);
                AssertColoredTargetPixels(observerBeforePath);
                AssertIntendedTargetAtCenter(observerBeforePath);

                cameraB.transform.position = new Vector3(100f, 30f, -20f);
                RadialGlobalRenderSystem.MarkDirty();
                for (int frame = 0; frame < 6; frame++)
                {
                    view.Repaint();
                    yield return null;
                }
                yield return CaptureSceneView(observerMovedSourcePath);
                StringAssert.Contains(
                    "pass=false",
                    OmniSceneViewCapture.Compare(observerBeforePath, observerMovedSourcePath),
                    "探索OFFでは非描画RadialCamera B本体の移動に圧縮形状が追従する必要があります。");

                state.ExploreFromSceneView = true;
                RadialGlobalRenderSystem.MarkDirty();
                yield return CaptureSceneView(cameraBPath);
                AssertColoredTargetPixels(cameraBPath);
                Assert.That(Omni.Logical.WarpCameraSelection.Resolve(state), Is.SameAs(cameraB));

                state.WarpCameraOverride = cameraA;
                state.ExploreFromSceneView = false;
                driverA.enabled = false;
                RadialGlobalRenderSystem.MarkDirty();
                for (int frame = 0; frame < 4; frame++)
                {
                    view.Repaint();
                    yield return null;
                }

                Assert.That(state.ExploreFromSceneView, Is.False);
                Assert.That(state.WarpCameraOverride, Is.Null);
                Assert.That(
                    RadialGlobalEditorDriver.ResolveDriverForTesting(view.camera).HasDriver,
                    Is.False,
                    "A喪失後はBを自動選択せず、Unity標準Scene Viewへ退避する必要があります。");
                yield return CaptureSceneView(standardPath);
                AssertColoredTargetPixels(standardPath);
            }
            finally
            {
                driverA.enabled = oldDriverEnabled;
                driverA.nearClip = oldNearClip;
                if (hasLogicalCameraA && logicalCameraA != null)
                    logicalCameraA.SetWorld(oldLogicalPosition, oldLogicalRotation, oldLogicalScale);
                else
                    cameraA.transform.SetPositionAndRotation(sourcePosition, sourceRotation);
                state.WarpCameraOverride = oldOverride;
                state.ExploreFromSceneView = oldExplore;
                state.SceneViewMode = oldMode;
                state.OverlayHidden = oldHidden;
                view.orthographic = oldOrtho;
                view.drawGizmos = oldDrawGizmos;
                state.StandardDisplayMode = oldStandardDisplay;
                state.RadialDisplayMode = oldRadialDisplay;
                state.ConnectionWireEnabled = oldConnections;
                view.LookAtDirect(oldPivot, oldRotation, oldSize);
                if (hasOldEye)
                {
                    Omni.Logical.SceneViewViewportController.TryMoveCamera(
                        view, oldEye, oldRotation, !oldExplore);
                }
                Object.DestroyImmediate(cameraBObject);
                RadialGlobalRenderSystem.MarkDirty();
                view.Repaint();
            }
        }

        [UnityTest]
        public IEnumerator Demo_ReferenceCameraComparison_SelectsStandardAndRadial()
        {
            var errorLogs = new List<string>();
            Application.LogCallback captureError = (condition, stackTrace, type) =>
            {
                if (type == LogType.Error || type == LogType.Exception ||
                    type == LogType.Assert)
                {
                    errorLogs.Add(condition + "\n" + stackTrace);
                }
            };
            bool previousIgnoreFailingMessages = LogAssert.ignoreFailingMessages;
            LogAssert.ignoreFailingMessages = true;
            Application.logMessageReceived += captureError;
            EditorSceneManager.OpenScene(
                "Assets/Developer/Verification/Integration/Fixtures/Geometry/LogDepthVerification/LogDepthVerification.unity");
            SceneView view = SceneViewTestHost.AcquireLastActive();
            Assert.That(view, Is.Not.Null);
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);
            RadialSceneBatchBackendMode previousBackend = RadialBatchRendererRegistry.Mode;
            Tool previousTool = Tools.current;
            Quaternion previousRotation = view.rotation;
            Vector3 previousPivot = view.pivot;
            float previousSize = view.size;
            bool previousOrtho = view.orthographic;
            bool previousMaximized = view.maximized;
            bool previousHidden = state.OverlayHidden;
            bool previousObserver = state.UseGameCameraAsWarpCenter;
            bool previousComparison = state.ComparisonMode;
            Camera previousWarpCamera = state.WarpCameraOverride;
            bool previousExplore = state.ExploreFromSceneView;
            SceneViewWarpMode previousMode = state.SceneViewMode;
            OmniMeshDisplayMode previousStandard = state.StandardDisplayMode;
            OmniMeshDisplayMode previousRadial = state.RadialDisplayMode;
            bool previousConnections = state.ConnectionWireEnabled;
            Object[] previousSelection = Selection.objects;
            bool hasPreviousEye =
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    view, out Omni.Logical.Position3 previousEye);
            Directory.CreateDirectory("Temp/OmniLogDepthVerification");
            RadialLoadedScenesScope radial = null;

            try
            {
                // Sceneは標準状態（RadialCameraは無効）で保存されています。
                radial = RadialLoadedScenesScope.Enter();
                Omni.Logical.LinearReferenceMeshRenderer
                    .RecoverStaleSceneViewHidingForTesting();
                view.maximized = true;
                view.Focus();
                Tools.current = Tool.None;
                state.OverlayHidden = false;
                state.SceneViewMode = SceneViewWarpMode.Radial;
                Camera explicitReference = Omni.Logical.ActiveCameraResolver.Resolve();
                Assert.That(explicitReference, Is.Not.Null);
                state.WarpCameraOverride = explicitReference;
                state.ComparisonMode = true;
                state.UseGameCameraAsWarpCenter = true;
                // 基準カメラを中心にした比較なので、Scene View自身を中心にしない（前のテストの値に依存しない）。
                state.ExploreFromSceneView = false;
                state.ConnectionWireEnabled = true;
                view.orthographic = false;
                view.LookAtDirect(Vector3.forward * 20.0f, Quaternion.identity, 20.0f);
                // LookAtDirectはUnityの視点だけを置き、Omniの論理Eyeは前のテストが残した位置のままです
                // （VerifyDemoのパンや飛行の後は、Eyeが数百m離れていてA_Front_Click_1が中央に来ませんでした）。
                // 論理Eyeも明示的に置きます（VerifyDemoと同じ、原点から正面を見る配置）。
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryMoveCamera(
                        view,
                        Omni.Logical.Position3.Zero,
                        Quaternion.identity,
                        preferObserverWarped: true),
                    Is.True);
                OmniInvariantMonitor.NotifyCameraDiscontinuity(
                    view, "Reference camera comparison fixture camera placement");
                Assert.That(Omni.Logical.WarpCameraSelection.Resolve(state), Is.Not.Null);

                foreach (RadialSceneBatchBackendMode backend in new[]
                         {
                             RadialSceneBatchBackendMode.Legacy,
                             RadialSceneBatchBackendMode.BatchRendererGroup,
                         })
                {
                    RadialSceneBatchRendererService.SetMode(backend);
                    RadialSceneBatchRendererService.ProcessPendingChanges();

                    state.StandardDisplayMode = OmniMeshDisplayMode.Shading;
                    state.RadialDisplayMode = OmniMeshDisplayMode.None;
                    Selection.activeGameObject = null;
                    RadialGlobalRenderSystem.MarkDirty();
                    for (int frame = 0; frame < 6; frame++)
                    {
                        view.Repaint();
                        yield return null;
                    }

                    Vector2 point = new(
                        view.camera.pixelWidth / (2.0f * EditorGUIUtility.pixelsPerPoint),
                        view.camera.pixelHeight / (2.0f * EditorGUIUtility.pixelsPerPoint));
                    yield return ClickAndAssertSelection(
                        view, point, "A_Front_Click_1", backend + " Standard");
                    yield return CaptureSceneView(
                        Path.GetFullPath(
                            "Temp/OmniLogDepthVerification/comparison-" +
                            backend + "-standard-selected.png"));

                    state.StandardDisplayMode = OmniMeshDisplayMode.None;
                    state.RadialDisplayMode = OmniMeshDisplayMode.Shading;
                    Selection.activeGameObject = null;
                    RadialGlobalRenderSystem.MarkDirty();
                    for (int frame = 0; frame < 6; frame++)
                    {
                        view.Repaint();
                        yield return null;
                    }

                    foreach (string expected in new[]
                             {
                                 "A_Front_Click_1",
                                 "B_Middle_Click_2",
                                 "C_Back_Click_3",
                                 "A_Front_Click_1",
                             })
                    {
                        yield return ClickAndAssertSelection(
                            view, point, expected, backend + " Radial");
                    }
                    yield return CaptureSceneView(
                        Path.GetFullPath(
                            "Temp/OmniLogDepthVerification/comparison-" +
                            backend + "-radial-selected.png"));

                    state.StandardDisplayMode = OmniMeshDisplayMode.Shading;
                    state.RadialDisplayMode = OmniMeshDisplayMode.Shading;
                    Selection.activeGameObject = null;
                    for (int frame = 0; frame < 4; frame++)
                    {
                        view.Repaint();
                        yield return null;
                    }
                    yield return ClickAndAssertSelection(
                        view, point, "A_Front_Click_1", backend + " Both");
                    Assert.That(
                        Omni.Logical.LinearReferenceMeshRenderer.StandardProxyCount,
                        Is.GreaterThan(0));
                    Assert.That(
                        Omni.Logical.LinearReferenceMeshRenderer.SkippedCount,
                        Is.Zero);

                    MeshRenderer[] comparisonRenderers =
                        Object.FindObjectsByType<MeshRenderer>(
                            FindObjectsInactive.Exclude);
                    bool[] rendererEnabled = new bool[comparisonRenderers.Length];
                    bool[] rendererActive = new bool[comparisonRenderers.Length];
                    bool[] rendererForceOff = new bool[comparisonRenderers.Length];
                    bool[] rendererHidden = new bool[comparisonRenderers.Length];
                    for (int index = 0; index < comparisonRenderers.Length; index++)
                    {
                        rendererEnabled[index] = comparisonRenderers[index].enabled;
                        rendererActive[index] =
                            comparisonRenderers[index].gameObject.activeInHierarchy;
                        rendererForceOff[index] =
                            comparisonRenderers[index].forceRenderingOff;
                        rendererHidden[index] =
                            SceneVisibilityManager.instance.IsHidden(
                                comparisonRenderers[index].gameObject);
                    }

                    state.StandardDisplayMode = OmniMeshDisplayMode.None;
                    state.RadialDisplayMode = OmniMeshDisplayMode.None;
                    state.ConnectionWireEnabled = false;
                    Selection.activeGameObject = null;
                    RadialGlobalRenderSystem.MarkDirty();
                    for (int frame = 0; frame < 6; frame++)
                    {
                        view.Repaint();
                        yield return null;
                    }

                    Omni.Logical.SceneViewRenderContext hiddenContext =
                        Omni.Logical.SceneViewViewportController
                            .GetLastRenderedContext(view.camera);
                    Assert.That(
                        hiddenContext.SuppressRadialComparisonTargets,
                        Is.True,
                        backend + " Both None must suppress only this camera.");
                    Assert.That(
                        Omni.Logical.LinearReferenceMeshRenderer.StandardProxyCount,
                        Is.Zero);
                    for (int index = 0; index < comparisonRenderers.Length; index++)
                    {
                        MeshRenderer renderer = comparisonRenderers[index];
                        if (renderer == null)
                        {
                            // Standard proxyはモード変更時に破棄される一時描画物です。
                            continue;
                        }

                        Assert.That(renderer.enabled, Is.EqualTo(rendererEnabled[index]));
                        Assert.That(
                            renderer.gameObject.activeInHierarchy,
                            Is.EqualTo(rendererActive[index]));
                        Assert.That(
                            renderer.forceRenderingOff,
                            Is.EqualTo(rendererForceOff[index]));
                        Assert.That(
                            SceneVisibilityManager.instance.IsHidden(
                                renderer.gameObject),
                            Is.EqualTo(rendererHidden[index]),
                            renderer.name + " hierarchy visibility must not be mutated.");
                    }

                    if (backend == RadialSceneBatchBackendMode.BatchRendererGroup)
                    {
                        Assert.That(
                            RadialSceneBatchRendererService
                                .TryGetCameraCullingDiagnosticsForView(
                                    RadialBatchViewKey.FromCamera(view.camera),
                                    out _,
                                    out int hiddenVisible,
                                    out int hiddenCommands),
                            Is.True);
                        Assert.That(hiddenVisible, Is.Zero);
                        Assert.That(hiddenCommands, Is.Zero);
                    }

                    yield return CaptureSceneView(
                        Path.GetFullPath(
                            "Temp/OmniLogDepthVerification/comparison-" +
                            backend + "-both-none.png"));

                    state.RadialDisplayMode = OmniMeshDisplayMode.Shading;
                    RadialGlobalRenderSystem.MarkDirty();
                    for (int frame = 0; frame < 6; frame++)
                    {
                        view.Repaint();
                        yield return null;
                    }

                    Omni.Logical.SceneViewRenderContext restoredContext =
                        Omni.Logical.SceneViewViewportController
                            .GetLastRenderedContext(view.camera);
                    Assert.That(
                        restoredContext.SuppressRadialComparisonTargets,
                        Is.False);
                    if (backend == RadialSceneBatchBackendMode.BatchRendererGroup)
                    {
                        Assert.That(
                            RadialSceneBatchRendererService
                                .TryGetCameraCullingDiagnosticsForView(
                                    RadialBatchViewKey.FromCamera(view.camera),
                                    out _,
                                    out int restoredVisible,
                                    out int restoredCommands),
                            Is.True);
                        Assert.That(restoredVisible, Is.GreaterThan(0));
                        Assert.That(restoredCommands, Is.GreaterThan(0));
                    }
                }
            }
            finally
            {
                radial?.Dispose();
                Omni.Logical.LinearReferenceMeshRenderer
                    .RestoreOwnedSceneViewHidingForTesting();
                RadialSceneBatchRendererService.SetMode(previousBackend);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                Selection.objects = previousSelection;
                Tools.current = previousTool;
                state.WarpCameraOverride = previousWarpCamera;
                state.UseGameCameraAsWarpCenter = previousObserver;
                state.ExploreFromSceneView = previousExplore;
                state.ComparisonMode = previousComparison;
                state.SceneViewMode = previousMode;
                state.StandardDisplayMode = previousStandard;
                state.RadialDisplayMode = previousRadial;
                state.ConnectionWireEnabled = previousConnections;
                state.OverlayHidden = previousHidden;
                view.orthographic = previousOrtho;
                view.rotation = previousRotation;
                view.size = previousSize;
                view.pivot = previousPivot;
                if (hasPreviousEye)
                {
                    Omni.Logical.SceneViewViewportController.TryMoveCamera(
                        view, previousEye, previousRotation, previousObserver);
                }
                view.maximized = previousMaximized;
                view.Repaint();
                Application.logMessageReceived -= captureError;
                LogAssert.ignoreFailingMessages = previousIgnoreFailingMessages;
            }

            Assert.That(errorLogs, Is.Empty, string.Join("\n---\n", errorLogs));
        }

        [UnityTest]
        public IEnumerator Demo_ReferenceCameraComparison_BothNoneHidesLegacyWithoutHierarchyMutation()
        {
            EditorSceneManager.OpenScene(
                "Assets/Developer/Verification/Integration/Fixtures/Geometry/LogDepthVerification/LogDepthVerification.unity");
            SceneView view = SceneViewTestHost.AcquireLastActive();
            Assert.That(view, Is.Not.Null);
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);
            RadialSceneBatchBackendMode previousBackend = RadialBatchRendererRegistry.Mode;
            Quaternion previousRotation = view.rotation;
            Vector3 previousPivot = view.pivot;
            float previousSize = view.size;
            bool previousOrtho = view.orthographic;
            bool previousMaximized = view.maximized;
            bool previousHidden = state.OverlayHidden;
            bool previousObserver = state.UseGameCameraAsWarpCenter;
            bool previousComparison = state.ComparisonMode;
            Camera previousWarpCamera = state.WarpCameraOverride;
            SceneViewWarpMode previousMode = state.SceneViewMode;
            OmniMeshDisplayMode previousStandard = state.StandardDisplayMode;
            OmniMeshDisplayMode previousRadial = state.RadialDisplayMode;
            bool previousConnections = state.ConnectionWireEnabled;
            bool hasPreviousEye =
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    view, out Omni.Logical.Position3 previousEye);
            string directory = Path.GetFullPath("Temp/OmniLogDepthVerification");
            string normalPath = Path.Combine(directory, "comparison-legacy-normal.png");
            string hiddenPath = Path.Combine(directory, "comparison-legacy-both-none.png");
            string restoredPath = Path.Combine(directory, "comparison-legacy-restored.png");
            Directory.CreateDirectory(directory);
            RadialLoadedScenesScope radial = null;

            try
            {
                // Sceneは標準状態（RadialCameraは無効）で保存されています。
                radial = RadialLoadedScenesScope.Enter();
                Omni.Logical.LinearReferenceMeshRenderer
                    .RecoverStaleSceneViewHidingForTesting();
                view.maximized = true;
                view.Focus();
                state.OverlayHidden = false;
                state.SceneViewMode = SceneViewWarpMode.Radial;
                Camera explicitReference = Omni.Logical.ActiveCameraResolver.Resolve();
                Assert.That(explicitReference, Is.Not.Null);
                state.WarpCameraOverride = explicitReference;
                state.ComparisonMode = true;
                state.UseGameCameraAsWarpCenter = true;
                state.StandardDisplayMode = OmniMeshDisplayMode.None;
                state.RadialDisplayMode = OmniMeshDisplayMode.Shading;
                state.ConnectionWireEnabled = false;
                view.orthographic = false;
                view.LookAtDirect(Vector3.forward * 20.0f, Quaternion.identity, 20.0f);
                PlaceLogicalEyeAtOrigin(view);
                RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.Legacy);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                RadialGlobalRenderSystem.MarkDirty();
                for (int frame = 0; frame < 6; frame++)
                {
                    view.Repaint();
                    yield return null;
                }

                yield return CaptureSceneView(normalPath);
                AssertColoredTargetPixels(normalPath);
                AssertIntendedTargetAtCenter(normalPath);
                MeshRenderer[] renderers =
                    Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude);
                bool[] enabled = new bool[renderers.Length];
                bool[] active = new bool[renderers.Length];
                bool[] forceOff = new bool[renderers.Length];
                bool[] hidden = new bool[renderers.Length];
                for (int index = 0; index < renderers.Length; index++)
                {
                    MeshRenderer renderer = renderers[index];
                    enabled[index] = renderer.enabled;
                    active[index] = renderer.gameObject.activeInHierarchy;
                    forceOff[index] = renderer.forceRenderingOff;
                    hidden[index] =
                        SceneVisibilityManager.instance.IsHidden(renderer.gameObject);
                }

                state.RadialDisplayMode = OmniMeshDisplayMode.None;
                RadialGlobalRenderSystem.MarkDirty();
                for (int frame = 0; frame < 6; frame++)
                {
                    view.Repaint();
                    yield return null;
                }

                Omni.Logical.SceneViewRenderContext hiddenContext =
                    Omni.Logical.SceneViewViewportController.GetLastRenderedContext(view.camera);
                Assert.That(hiddenContext.SuppressRadialComparisonTargets, Is.True);
                Assert.That(
                    Omni.Logical.LinearReferenceMeshRenderer.StandardProxyCount,
                    Is.Zero);
                for (int index = 0; index < renderers.Length; index++)
                {
                    MeshRenderer renderer = renderers[index];
                    if (renderer == null)
                    {
                        continue;
                    }

                    Assert.That(renderer.enabled, Is.EqualTo(enabled[index]));
                    Assert.That(
                        renderer.gameObject.activeInHierarchy,
                        Is.EqualTo(active[index]));
                    Assert.That(renderer.forceRenderingOff, Is.EqualTo(forceOff[index]));
                    Assert.That(
                        SceneVisibilityManager.instance.IsHidden(renderer.gameObject),
                        Is.EqualTo(hidden[index]));
                }

                yield return CaptureSceneView(hiddenPath);
                StringAssert.Contains(
                    "pass=false",
                    OmniSceneViewCapture.Compare(normalPath, hiddenPath));

                state.RadialDisplayMode = OmniMeshDisplayMode.Shading;
                RadialGlobalRenderSystem.MarkDirty();
                for (int frame = 0; frame < 6; frame++)
                {
                    view.Repaint();
                    yield return null;
                }

                yield return CaptureSceneView(restoredPath);
                StringAssert.Contains(
                    "pass=true",
                    OmniSceneViewCapture.Compare(normalPath, restoredPath));
            }
            finally
            {
                radial?.Dispose();
                Omni.Logical.LinearReferenceMeshRenderer
                    .RestoreOwnedSceneViewHidingForTesting();
                RadialSceneBatchRendererService.SetMode(previousBackend);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                state.WarpCameraOverride = previousWarpCamera;
                state.UseGameCameraAsWarpCenter = previousObserver;
                state.ComparisonMode = previousComparison;
                state.SceneViewMode = previousMode;
                state.StandardDisplayMode = previousStandard;
                state.RadialDisplayMode = previousRadial;
                state.ConnectionWireEnabled = previousConnections;
                state.OverlayHidden = previousHidden;
                view.orthographic = previousOrtho;
                view.rotation = previousRotation;
                view.size = previousSize;
                view.pivot = previousPivot;
                if (hasPreviousEye)
                {
                    Omni.Logical.SceneViewViewportController.TryMoveCamera(
                        view, previousEye, previousRotation, previousObserver);
                }
                view.maximized = previousMaximized;
                view.Repaint();
            }
        }

        private static IEnumerator ClickAndAssertSelection(
            SceneView view, Vector2 point, string expectedName, string stage)
        {
            int revisionBefore = OmniInvariantMonitor.SelectionClickAppliedRevision;
            bool completed = false;
            bool succeeded = false;
            string report = null;
            // 要求の間に他のアプリが前面を奪った回は、ブリッジが無効な入力として失敗を返します。
            // クリックは選択を置き換えるだけなので、その回だけやり直します（上限3回）。
            for (int focusAttempt = 0; focusAttempt < 3; focusAttempt++)
            {
                int lossBefore = OmniExternalInputBridge.ForegroundLossCount;
                revisionBefore = OmniInvariantMonitor.SelectionClickAppliedRevision;
                completed = false;
                succeeded = false;
                RequireExternalInputHost();
                OmniExternalInputBridge.Request(
                    view, point, OmniExternalInputKind.MouseClick, 0, 0,
                    (ok, evidence) =>
                    {
                        completed = true;
                        succeeded = ok;
                        report = evidence;
                    });
                double deadline = EditorApplication.timeSinceStartup + 20.0;
                while (!completed && EditorApplication.timeSinceStartup < deadline)
                {
                    yield return null;
                }
                if (OmniExternalInputBridge.ForegroundLossCount == lossBefore)
                {
                    break;
                }

                TestContext.WriteLine(
                    stage + ": foreground lost during the click " +
                    $"({OmniExternalInputBridge.LastForegroundLossDescription}); retry {focusAttempt + 1}");
                for (int frame = 0; frame < 3; frame++)
                {
                    view.Repaint();
                    yield return null;
                }
            }
            Assert.That(completed && succeeded, Is.True, stage + ": " + report);

            double repaintDeadline = EditorApplication.timeSinceStartup + 0.5;
            while (EditorApplication.timeSinceStartup < repaintDeadline)
            {
                view.Repaint();
                yield return null;
            }

            Assert.That(
                Selection.activeGameObject?.name,
                Is.EqualTo(expectedName),
                stage + ": " +
                Omni.Logical.LinearReferenceMeshRenderer.SelfCenteredPickingDiagnostic);
            Assert.That(
                OmniInvariantMonitor.SelectionClickAppliedRevision,
                Is.EqualTo(revisionBefore + 1),
                stage + " must apply one selection result per physical click.");
            Assert.That(GUIUtility.hotControl, Is.Zero, stage);
        }

        /// <summary>
        /// OSの実入力を送る直前に呼びます。バッチ実行には主画面が無く、入力を送れません。合格にも失敗にもせず、判定不能にします。
        /// 入力より前の確認は、そのまま働きます。
        /// </summary>
        private static void RequireExternalInputHost()
        {
            if (Application.isBatchMode)
                Assert.Inconclusive("OSの実入力が必要です。バッチ実行にはUnityの主画面が無いので、この先は確かめていません。画面のあるEditorで実行してください。");
        }

        private static Camera RequireRadialSettingsSource()
        {
            Camera source = Omni.Logical.ActiveCameraResolver.Resolve();
            Assert.That(source, Is.Not.Null,
                "Scene Viewの探索テストには、シーン内の設定元RadialCameraが必要です。");
            return source;
        }

        // LookAtDirectはUnityの視点だけを置き、Omniの論理Eyeは動かしません（前のテストや操作が残した位置のまま）。
        // 比較表示（客観）のRadial側は、基準カメラCの近傍へ畳んだ世界を視点Eから線形に見る契約なので
        // （DevelopmentDocs/RadialComparisonDisplay.md）、EがCから数百m以上離れると対象は視野外か1画素未満になり、
        // 背景だけの画像になります（UB-052。実測: |E-C|=50mで約4千、300mで約150、2885mで0画素）。
        // 論理Eyeを原点・正面へ明示してから撮ります（兄弟のSelectsStandardAndRadialと同じ配置）。
        private static void PlaceLogicalEyeAtOrigin(SceneView view)
        {
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryMoveCamera(
                    view,
                    Omni.Logical.Position3.Zero,
                    Quaternion.identity,
                    preferObserverWarped: true),
                Is.True);
            OmniInvariantMonitor.NotifyCameraDiscontinuity(
                view, "LogDepth fixture camera placement");
        }

        // 原点から正面を見る配置では、A_Front_Click_1（赤、(0,0,20)）が画面中央に写る
        // （中央クリックでAを選ぶテストと同じ前提）。遠方の巨大な箱だけが写った画像を通さないよう、
        // 画面中央の9x9画素が赤であることを確かめる。
        private static void AssertIntendedTargetAtCenter(string path)
        {
            var image = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            try
            {
                Assert.That(ImageConversion.LoadImage(image, File.ReadAllBytes(path), false), Is.True);
                int centerX = image.width / 2;
                int centerY = image.height / 2;
                int red = 0;
                for (int y = centerY - 4; y <= centerY + 4; y++)
                {
                    for (int x = centerX - 4; x <= centerX + 4; x++)
                    {
                        Color32 pixel = image.GetPixel(x, y);
                        if (pixel.r - Mathf.Max(pixel.g, pixel.b) >= 100)
                        {
                            red++;
                        }
                    }
                }

                Assert.That(red, Is.GreaterThanOrEqualTo(60),
                    "画面中央にA_Front_Click_1（赤）が写っていません。論理Eyeが原点・正面に無い可能性があります。" +
                    " red pixels(9x9)=" + red + ", path=" + path);
            }
            finally
            {
                Object.DestroyImmediate(image);
            }
        }

        private static void AssertColoredTargetPixels(string path)
        {
            var image = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            try
            {
                Assert.That(ImageConversion.LoadImage(image, File.ReadAllBytes(path), false), Is.True);
                // 背景（青い空は最大と最小の差が約75以下、地面は約15）を数えないよう、
                // 彩度の高い画素（差が100以上。検証Sceneの赤・青・緑の対象は約125以上）だけを数える。
                // 以前は「青が優勢」な画素を数えていたため、青い空だけの画像が通っていた（UB-052）。
                const int MinimumTargetPixels = 500;
                int colored = 0;
                foreach (Color32 pixel in image.GetPixels32())
                {
                    int max = Mathf.Max(pixel.r, Mathf.Max(pixel.g, pixel.b));
                    int min = Mathf.Min(pixel.r, Mathf.Min(pixel.g, pixel.b));
                    if (max - min >= 100)
                    {
                        colored++;
                    }
                }

                Assert.That(colored, Is.GreaterThanOrEqualTo(MinimumTargetPixels),
                    "背景だけの画像をScene View描画成功として扱ってはいけません。target pixels=" +
                    colored + ", path=" + path);
            }
            finally
            {
                Object.DestroyImmediate(image);
            }
        }

        private IEnumerator VerifyDemo(bool orthographic, bool panOnly)
        {
            var errorLogs = new List<string>();
            Application.LogCallback captureError = (condition, stackTrace, type) =>
            {
                if (type == LogType.Error || type == LogType.Exception ||
                    type == LogType.Assert)
                {
                    errorLogs.Add(condition + "\n" + stackTrace);
                }
            };
            bool previousIgnoreFailingMessages = LogAssert.ignoreFailingMessages;
            LogAssert.ignoreFailingMessages = true;
            Application.logMessageReceived += captureError;
            EditorSceneManager.OpenScene(
                panOnly
                    ? "Assets/Developer/Verification/Integration/Fixtures/Geometry/CameraCombinationVerification/CameraCombinationVerification.unity"
                    : "Assets/Developer/Verification/Integration/Fixtures/Geometry/LogDepthVerification/LogDepthVerification.unity");
            // どちらのSceneも標準状態（RadialCameraは無効）で保存されているので、Radialで操作するために切り替えます。
            RadialLoadedScenesScope radial = RadialLoadedScenesScope.Enter();
            var view=SceneViewTestHost.AcquireLastActive();
            Assert.That(view,Is.Not.Null);
            for (int sceneOpenFrame = 0; sceneOpenFrame < 3; sceneOpenFrame++)
            {
                view.Repaint();
                yield return null;
            }
            var previousBackend = RadialBatchRendererRegistry.Mode;
            Tool previousTool=Tools.current;
            Quaternion previousRotation=view.rotation;Vector3 previousPivot=view.pivot;
            float previousSize=view.size;bool previousOrtho=view.orthographic;bool previousMaximized=view.maximized;
            var previousState=OmniViewStateRegistry.GetOrCreate(view);
            bool previousHidden=previousState.OverlayHidden;bool previousObserver=previousState.UseGameCameraAsWarpCenter;
            bool previousComparison=previousState.ComparisonMode;var previousMode=previousState.SceneViewMode;
            bool previousOrthoLogGridEnabled = previousState.OrthoLogGridEnabled;
            bool hasPreviousEye=Omni.Logical.SceneViewViewportController.TryGetCameraPosition(view,out var previousEye);
            Rect previousWindow=view.position;
            try
            {
                Omni.Logical.LinearReferenceMeshRenderer
                    .RecoverStaleSceneViewHidingForTesting();
                RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.Legacy);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                view.maximized=true;previousWindow=SceneViewTestHost.EnsureOperableSize(view);view.Focus();
                Tools.current=Tool.None;Selection.activeGameObject=null;
                var state=OmniViewStateRegistry.GetOrCreate(view);
                state.OverlayHidden=false;state.SceneViewMode=SceneViewWarpMode.Radial;
                state.OrthoLogGridEnabled = orthographic;
                state.WarpCameraOverride = RequireRadialSettingsSource();
                state.ExploreFromSceneView = true;
                Quaternion navigationRotation = panOnly
                    ? Quaternion.Euler(90f, 0f, 0f)
                    : Quaternion.identity;
                view.orthographic=orthographic;
                view.LookAtDirect(Vector3.forward*20,navigationRotation,20);
                RadialGlobalRenderSystem.MarkDirty();
                for(int i=0;i<5;i++){view.Repaint();yield return null;}
                Omni.Logical.SceneViewViewportController.ResolveRenderContext(view.camera);
                Omni.Logical.Position3 navigationEye = Omni.Logical.Position3.Zero;
                if (panOnly)
                {
                    Assert.That(
                        Omni.Logical.Vector3.TryFromFloat3(
                            new float3(0f, 60f, 0f),
                            out Omni.Logical.Vector3 topEyeVector),
                        Is.True);
                    navigationEye = new Omni.Logical.Position3(topEyeVector);
                }
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryMoveCamera(
                        view,
                        navigationEye,
                        navigationRotation),
                    Is.True);
                OmniInvariantMonitor.NotifyCameraDiscontinuity(
                    view, "LogDepth verification fixture camera placement");
                OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(view,true);
                for(int i=0;i<5;i++){view.Repaint();yield return null;}
                Assert.That(view.camera.orthographic, Is.EqualTo(orthographic));
                var context=Omni.Logical.SceneViewViewportController.GetLastRenderedContext(view.camera);
                var point=new Vector2(view.camera.pixelWidth,view.camera.pixelHeight)/(2*EditorGUIUtility.pixelsPerPoint);
                // Orthographic Scene Viewは専用の軸別ワープpreviewを使用し、Radial snapshotを持ちません。
                // Radial GPU深度の直交投影はLogDepthGpuTests、ここでは直交の実操作を検証します。
                if (!orthographic)
                {
                var pick=OmniSelfCenteredRadialGpuPicker.TryPickDetailed(view,in context,point);
                Assert.That(
                    pick.Status,
                    Is.EqualTo(OmniSelfCenteredRadialGpuPicker.PickStatus.Hit),
                    pick.FailureStage + "; " +
                    OmniSelfCenteredRadialGpuPicker.LastCandidateDiagnostic);
                Assert.That(pick.Hit.name,Is.EqualTo("A_Front_Click_1"));
                Directory.CreateDirectory("Temp/OmniLogDepthVerification");
                OmniSelfCenteredRadialGpuPicker.SaveLastReadbackVisualization("Temp/OmniLogDepthVerification/demo-picker.png");
                bool captured=false;bool captureOk=false;string captureReport=null;
                OmniSceneViewCapture.Begin(Path.GetFullPath("Temp/OmniLogDepthVerification/demo-scene-view.png"),
                    (ok,report)=>{captureOk=ok;captureReport=report;captured=true;});
                for(int wait=0;wait<120&&!captured;wait++)yield return null;
                Assert.That(captured&&captureOk,Is.True,captureReport);
                RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.BatchRendererGroup);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                for (int frame = 0; frame < 5; frame++) { view.Repaint(); yield return null; }
                captured=false;captureOk=false;
                OmniSceneViewCapture.Begin(Path.GetFullPath("Temp/OmniLogDepthVerification/demo-scene-view-brg.png"),
                    (ok,report)=>{captureOk=ok;captureReport=report;captured=true;});
                for(int wait=0;wait<120&&!captured;wait++)yield return null;
                Assert.That(captured&&captureOk,Is.True,captureReport);
                Assert.That(RadialSceneBatchRendererService.IsActive, Is.True, RadialSceneBatchRendererService.LastFailureReason);
                Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.GreaterThan(0));
                string comparison=OmniSceneViewCapture.Compare("Temp/OmniLogDepthVerification/demo-scene-view.png",
                    "Temp/OmniLogDepthVerification/demo-scene-view-brg.png");
                File.WriteAllText("Temp/OmniLogDepthVerification/brg-comparison.txt", comparison+
                    "; resident="+RadialSceneBatchRendererService.ResidentInstanceCount+
                    "\nB="+GetResidentBufferDiagnostics("B_Middle_Click_2")+
                    "\nC="+GetResidentBufferDiagnostics("C_Back_Click_3"));
                VerifyFrontColorClasses("Temp/OmniLogDepthVerification/demo-scene-view.png",
                    "Temp/OmniLogDepthVerification/demo-scene-view-brg.png");
                foreach(string expected in new[]{"A_Front_Click_1","B_Middle_Click_2","C_Back_Click_3","A_Front_Click_1"})
                {
                    string actual = null;
                    for (int attempt = 0; attempt < 3 && actual == null; attempt++)
                    {
                        bool clicked=false;bool clickOk=false;string clickReport=null;
                        RequireExternalInputHost();
                        OmniExternalInputBridge.Request(view,point,OmniExternalInputKind.MouseClick,0,0,
                            (ok,report)=>{clicked=true;clickOk=ok;clickReport=report;});
                        double clickDeadline=EditorApplication.timeSinceStartup+15;
                        while(!clicked&&EditorApplication.timeSinceStartup<clickDeadline)yield return null;
                        Assert.That(clicked&&clickOk,Is.True,clickReport);
                        double repaintDeadline=EditorApplication.timeSinceStartup+0.4;
                        while(EditorApplication.timeSinceStartup<repaintDeadline){view.Repaint();yield return null;}
                        actual = Selection.activeGameObject?.name;
                    }
                    Assert.That(actual,Is.EqualTo(expected),Omni.Logical.LinearReferenceMeshRenderer.SelfCenteredPickingDiagnostic);
                }
                yield return VerifyHeldFlyModeReleaseOrders(view, point);
                // 飛行の検証（W/Aを押したままの右ドラッグ）でカメラが前進・横移動・回転するので、
                // 続くパンの検証は最初の固定配置から始めます（A_Front_Click_1が正面にある前提）。
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryMoveCamera(
                        view,
                        navigationEye,
                        navigationRotation),
                    Is.True);
                OmniInvariantMonitor.NotifyCameraDiscontinuity(
                    view, "LogDepth verification pan section camera placement");
                for(int i=0;i<5;i++){view.Repaint();yield return null;}
                }
                GameObject panTarget;
                if (panOnly)
                {
                    Assert.That(
                        GameObject.Find("1_Origin+Logical+Radial:Black:Camera"),
                        Is.Not.Null,
                        "The approved CameraCombinationVerification configuration is required.");
                    Assert.That(
                        GlobalObjectId.TryParse(
                            "GlobalObjectId_V1-2-6e8c34b876e3a7c4e88ad82e53ba7d50-187395321-0",
                            out GlobalObjectId targetId),
                        Is.True);
                    panTarget =
                        GlobalObjectId.GlobalObjectIdentifierToObjectSlow(targetId) as GameObject;
                    Assert.That(
                        panTarget,
                        Is.Not.Null,
                        "The Black camera hierarchy diameter 8m object was not resolved.");
                    Assert.That(panTarget.name, Does.StartWith("8.0000e+00,1.2"));
                    Assert.That(panTarget.transform.parent.name, Is.EqualTo("Root"));
                    Assert.That(
                        panTarget.transform.parent.parent.name,
                        Is.EqualTo("1_Origin+Logical+Radial:Black:Camera"));
                }
                else
                {
                    panTarget = GameObject.Find("A_Front_Click_1");
                    Assert.That(panTarget, Is.Not.Null);
                }

                Selection.activeGameObject = panTarget;
                Assert.That(
                    OmniNavigationAnchorResolver.TryResolveObjectAnchor(
                        view,
                        state,
                        panTarget,
                        OmniNavigationAnchorSource.ActiveSelection,
                        out var panAnchor),
                    Is.True);
                if (panOnly)
                {
                    Assert.That(
                        panAnchor.Source,
                        Is.EqualTo(OmniNavigationAnchorSource.ActiveSelection),
                        "The selected object center is used only to place the surface test target.");
                    Assert.That(
                        OmniOrthoNavigationFrame.TryCreate(
                            view,
                            state,
                            out OmniOrthoNavigationFrame startFrame),
                        Is.True);
                    Assert.That(
                        Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                            view,
                            out Omni.Logical.Position3 placementEye),
                        Is.True);
                    Vector2 approvedStartGui =
                        point + new Vector2(point.x * 0.55f, -point.y * 0.55f);
                    Assert.That(
                        startFrame.TryResolveEyeForTargetAtGui(
                            panAnchor.Position,
                            approvedStartGui,
                            panAnchor.MappedDepth,
                            placementEye,
                            out Omni.Logical.Position3 approvedStartEye),
                        Is.True);
                    Assert.That(
                        Omni.Logical.SceneViewViewportController.TryMoveCamera(
                            view,
                            approvedStartEye,
                            navigationRotation),
                        Is.True);
                    OmniInvariantMonitor.NotifyCameraDiscontinuity(
                        view, "Orthographic surface-pan fixture placement");
                    RadialGlobalRenderSystem.MarkDirty();
                    Omni.Logical.SceneViewViewportController.ResolveRenderContext(
                        view.camera);
                    bool placementConverged = false;
                    for (int frame = 0; frame < 30; frame++)
                    {
                        view.Repaint();
                        yield return null;
                        if (OmniNavigationAnchorResolver.TryResolveObjectAnchor(
                                view,
                                state,
                                panTarget,
                                OmniNavigationAnchorSource.ActiveSelection,
                                out panAnchor) &&
                            Vector2.Distance(
                                panAnchor.GuiPosition, approvedStartGui) <= 1f)
                        {
                            placementConverged = true;
                            break;
                        }
                    }

                    Assert.That(
                        placementConverged,
                        Is.True,
                        "The approved target must start in the upper-right before crossing center. " +
                        $"actual={panAnchor.GuiPosition}, expected={approvedStartGui}, " +
                        $"point={point}, ppp={EditorGUIUtility.pixelsPerPoint}, " +
                        $"camera={view.camera.pixelWidth}x{view.camera.pixelHeight}");
                }

                Vector2 panPointer = panAnchor.GuiPosition /
                    Mathf.Max(0.0001f, EditorGUIUtility.pixelsPerPoint);
                Assert.That(
                    OmniPointerSurfaceResolver.TryResolveSurfaceAnchor(
                        view, state, panPointer, out OmniNavigationAnchor surfacePanAnchor),
                    Is.EqualTo(OmniPointerSurfaceStatus.Hit));
                Assert.That(surfacePanAnchor.Target, Is.SameAs(panTarget));
                panAnchor = surfacePanAnchor;
                Vector2 panTargetStartGui = panAnchor.GuiPosition;
                Assert.That(Omni.Logical.SceneViewViewportController.TryGetCameraPosition(view,out var start),Is.True);
                Quaternion rotation=view.rotation;float size=view.size;float fov=view.camera.fieldOfView;
                Vector2 panMouseDown = panTargetStartGui;
                global::UnityEngine.Transform panTargetTransform = panTarget.transform;
                global::UnityEngine.Transform panTargetParent = panTargetTransform.parent;
                Vector3 panTargetLocalPosition = panTargetTransform.localPosition;
                Quaternion panTargetLocalRotation = panTargetTransform.localRotation;
                Vector3 panTargetLocalScale = panTargetTransform.localScale;
                Omni.Logical.Transform panLogical =
                    panTarget.GetComponent<Omni.Logical.Transform>();
                Omni.Logical.Vector3 panLogicalPosition = panLogical != null
                    ? panLogical.LocalPosition
                    : Omni.Logical.Vector3.Zero;
                Omni.Logical.Quaternion panLogicalRotation = panLogical != null
                    ? panLogical.LocalRotation
                    : Omni.Logical.Quaternion.Identity;
                Omni.Logical.Vector3 panLogicalScale = panLogical != null
                    ? panLogical.LocalScale
                    : Omni.Logical.Vector3.Zero;

                if (orthographic)
                {
                    Vector2 synchronizationDelta = panOnly
                        ? point - panTargetStartGui
                        : new Vector2(
                            Mathf.Min(240f, point.x * 0.6f),
                            -Mathf.Min(180f, point.y * 0.6f));
                    Vector2 eventStep = synchronizationDelta * 0.5f;
                    SendCameraCanvasEvent(
                        view, EventType.MouseDown, 2, panMouseDown, Vector2.zero);
                    Assert.That(
                        OmniSceneNavigationGestureRouter.IsGestureActive(view),
                        Is.True,
                        "MMB captures synchronized Pan.");
                    for (int sample = 1; sample <= 4; sample++)
                    {
                        float fraction = sample * 0.25f;
                        Vector2 cursor = panMouseDown +
                            (synchronizationDelta * fraction);
                        SendCameraCanvasEvent(
                            view, EventType.MouseDrag, 2, cursor, eventStep);
                        AssertProjectedGui(
                            view,
                            state,
                            panAnchor.Position,
                            panTargetStartGui + (synchronizationDelta * fraction),
                            "synchronized Pan sample " + sample);
                        if (panOnly && sample == 2)
                        {
                            AssertProjectedGui(
                                view,
                                state,
                                panAnchor.Position,
                                Vector2.Lerp(panTargetStartGui, point, 0.5f),
                                "At 50%, the target must remain at the exact midpoint and must not lead the cursor.");
                        }
                    }

                    SendCameraCanvasEvent(
                        view,
                        EventType.MouseUp,
                        2,
                        panMouseDown + synchronizationDelta,
                        Vector2.zero);
                    Assert.That(
                        OmniSceneNavigationGestureRouter.IsGestureActive(view),
                        Is.False);
                    Assert.That(panTargetTransform.parent, Is.SameAs(panTargetParent));
                    Assert.That(panTargetTransform.localPosition, Is.EqualTo(panTargetLocalPosition));
                    Assert.That(panTargetTransform.localRotation, Is.EqualTo(panTargetLocalRotation));
                    Assert.That(panTargetTransform.localScale, Is.EqualTo(panTargetLocalScale));
                    if (panLogical != null)
                    {
                        Assert.That(panLogical.LocalPosition, Is.EqualTo(panLogicalPosition));
                        Assert.That(panLogical.LocalRotation, Is.EqualTo(panLogicalRotation));
                        Assert.That(panLogical.LocalScale, Is.EqualTo(panLogicalScale));
                    }

                    Assert.That(Quaternion.Angle(view.rotation, rotation), Is.LessThan(0.001f));
                    Assert.That(view.size, Is.EqualTo(size).Within(0.0001f));
                    Assert.That(
                        Omni.Logical.SceneViewViewportController.TryMoveCamera(
                            view, start, rotation),
                        Is.True);
                    view.Repaint();
                    yield return null;
                }

                SendCameraCanvasEvent(
                    view, EventType.MouseDown, 2, panMouseDown, Vector2.zero);
                OmniSceneNavigationGestureRouter.TryGetDiagnostics(
                    view, out string panBeginDiagnostic);
                Assert.That(
                    OmniSceneNavigationGestureRouter.IsGestureActive(view),
                    Is.True,
                    "MMB captures gesture; " +
                    $"hotControl={GUIUtility.hotControl}, viewTool={Tools.viewTool}, " +
                    $"nativeFlying={Omni.Logical.SceneViewViewportController.IsNativeFlying(view)}, " +
                    $"router={panBeginDiagnostic}, freeFlight=" +
                    OmniFreeFlightDriver.GetInputDiagnosticForTesting());
                SendCameraCanvasEvent(
                    view,
                    EventType.MouseDrag,
                    2,
                    new Vector2(-100, -100),
                    new Vector2(30, 12));
                if (orthographic)
                {
                    AssertProjectedGui(
                        view, state, panAnchor.Position,
                        panTargetStartGui + new Vector2(30f, 12f), "first Pan sample");
                }
                SendCameraCanvasEvent(
                    view,
                    EventType.MouseDrag,
                    2,
                    new Vector2(-150, -150),
                    new Vector2(20, -5));
                if (orthographic)
                {
                    AssertProjectedGui(
                        view, state, panAnchor.Position,
                        panTargetStartGui + new Vector2(50f, 7f), "second Pan sample");
                }
                Assert.That(OmniSceneNavigationGestureRouter.IsGestureActive(view),Is.True,"outside drag stays active");
                SendCameraCanvasEvent(
                    view,
                    EventType.MouseUp,
                    2,
                    new Vector2(-150, -150),
                    Vector2.zero);
                Assert.That(OmniSceneNavigationGestureRouter.IsGestureActive(view),Is.False);
                Assert.That(Omni.Logical.SceneViewViewportController.TryGetCameraPosition(view,out var end),Is.True);
                Assert.That(Omni.Logical.Position3.TryDifference(end,start,out var delta),Is.True);
                Assert.That(delta.TryToFloat3(out var displacement),Is.True);
                Assert.That(math.length(displacement),Is.GreaterThan(0.0001f));
                Vector3 forward=rotation*Vector3.forward;
                Assert.That(math.abs(math.dot(displacement,new float3(forward.x,forward.y,forward.z))),Is.LessThan(0.0001f));
                Assert.That(Quaternion.Angle(view.rotation,rotation),Is.LessThan(0.001f));
                Assert.That(view.size,Is.EqualTo(size).Within(0.0001f));
                Assert.That(view.camera.fieldOfView,Is.EqualTo(fov).Within(0.0001f));
                Assert.That(Omni.Logical.SceneViewViewportController.TryMoveCamera(view,start,rotation),Is.True);
                double panSettle=EditorApplication.timeSinceStartup+0.3;
                while(EditorApplication.timeSinceStartup<panSettle){view.Repaint();yield return null;}
                SendCameraCanvasEvent(
                    view, EventType.MouseDown, 2, panMouseDown, Vector2.zero);
                SendCameraCanvasEvent(
                    view,
                    EventType.MouseDrag,
                    2,
                    new Vector2(-150, -150),
                    new Vector2(50, 7));
                SendCameraCanvasEvent(
                    view,
                    EventType.MouseUp,
                    2,
                    new Vector2(-150, -150),
                    Vector2.zero);
                Assert.That(Omni.Logical.SceneViewViewportController.TryGetCameraPosition(view,out var singleEnd),Is.True);
                Assert.That(Omni.Logical.Position3.TryDifference(singleEnd,end,out var splitError),Is.True);
                Assert.That(splitError.TryToFloat3(out var splitDifference),Is.True);
                Assert.That(math.length(splitDifference),Is.LessThan(0.0001f),"pan endpoint is independent of event splitting");
                if (orthographic)
                {
                    Assert.That(
                        Omni.Logical.SceneViewViewportController.TryMoveCamera(
                            view, start, rotation),
                        Is.True);
                    view.Repaint();
                    yield return null;
                    Assert.That(
                        OmniNavigationAnchorResolver.TryResolveObjectAnchor(
                            view,
                            state,
                            panTarget,
                            OmniNavigationAnchorSource.ActiveSelection,
                            out var disabledStartAnchor),
                        Is.True);
                    Assert.That(
                        Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                            view, out Omni.Logical.Position3 disabledStartEye),
                        Is.True);

                    Vector2 disabledDrag = new Vector2(50f, 30f);

                    SendCameraCanvasEvent(
                        view,
                        EventType.MouseDown,
                        2,
                        disabledStartAnchor.GuiPosition,
                        Vector2.zero,
                        alt: true);
                    Assert.That(
                        OmniSceneNavigationGestureRouter.IsGestureActive(view),
                        Is.False,
                        "Alt+MMB must not start a navigation gesture.");
                    SendCameraCanvasEvent(
                        view,
                        EventType.MouseDrag,
                        2,
                        disabledStartAnchor.GuiPosition + disabledDrag,
                        disabledDrag * 2f,
                        alt: false);
                    Assert.That(
                        Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                            view, out Omni.Logical.Position3 disabledDraggedEye),
                        Is.True);
                    Assert.That(disabledDraggedEye, Is.EqualTo(disabledStartEye));
                    Assert.That(
                        OmniNavigationAnchorResolver.TryResolveObjectAnchor(
                            view,
                            state,
                            panTarget,
                            OmniNavigationAnchorSource.ActiveSelection,
                            out var disabledDraggedAnchor),
                        Is.True);
                    Assert.That(
                        disabledDraggedAnchor.Position,
                        Is.EqualTo(disabledStartAnchor.Position));
                    Assert.That(
                        Vector2.Distance(
                            disabledDraggedAnchor.GuiPosition,
                            disabledStartAnchor.GuiPosition),
                        Is.LessThanOrEqualTo(0.001f));
                    Assert.That(panTargetTransform.parent, Is.SameAs(panTargetParent));
                    Assert.That(panTargetTransform.localPosition, Is.EqualTo(panTargetLocalPosition));
                    Assert.That(panTargetTransform.localRotation, Is.EqualTo(panTargetLocalRotation));
                    Assert.That(panTargetTransform.localScale, Is.EqualTo(panTargetLocalScale));
                    if (panLogical != null)
                    {
                        Assert.That(panLogical.LocalPosition, Is.EqualTo(panLogicalPosition));
                        Assert.That(panLogical.LocalRotation, Is.EqualTo(panLogicalRotation));
                        Assert.That(panLogical.LocalScale, Is.EqualTo(panLogicalScale));
                    }

                    SendCameraCanvasEvent(
                        view,
                        EventType.MouseUp,
                        2,
                        disabledStartAnchor.GuiPosition + disabledDrag,
                        Vector2.zero,
                        alt: false);
                    Assert.That(
                        OmniSceneNavigationGestureRouter.IsGestureActive(view),
                        Is.False);
                    Assert.That(
                        Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                            view, out Omni.Logical.Position3 disabledEndEye),
                        Is.True);
                    Assert.That(disabledEndEye, Is.EqualTo(disabledStartEye));
                    Assert.That(
                        Undo.GetCurrentGroupName(),
                        Is.Not.EqualTo("Move Selection with Omni Navigator"),
                        "Alt+MMB must not register the removed SelectionFollow Undo operation.");
                    Assert.That(Quaternion.Angle(view.rotation, rotation), Is.LessThan(0.001f));
                    Assert.That(view.size, Is.EqualTo(size).Within(0.0001f));
                }                if (panOnly)
                {
                    Assert.That(errorLogs, Is.Empty, string.Join("\\n---\\n", errorLogs));
                    yield break;
                }
                bool dragged=false;bool dragOk=false;string dragReport=null;
                int lookLossBefore = OmniExternalInputBridge.ForegroundLossCount;
                // 応答の後にフォーカスを失った実行は検証として無効なので、右ドラッグをやり直します（上限3回）。
                for (int focusAttempt = 0; focusAttempt < 3; focusAttempt++)
                {
                    lookLossBefore = OmniExternalInputBridge.ForegroundLossCount;
                    dragOk = false;
                    for (int inputAttempt = 0; inputAttempt < 3 && !dragOk; inputAttempt++)
                    {
                        dragged=false;
                        RequireExternalInputHost();
                        OmniExternalInputBridge.RequestRightDrag(view,point,
                            OutsideViewportOnScreenEnd(point,100.0f),
                            (ok,report)=>{dragged=true;dragOk=ok;dragReport=report;});
                        double dragDeadline=EditorApplication.timeSinceStartup+20;
                        while(!dragged&&EditorApplication.timeSinceStartup<dragDeadline)yield return null;
                        if (!dragged)
                        {
                            dragReport = "RMB external input did not complete before deadline";
                            OmniExternalInputBridge.CancelWithoutCallback();
                        }
                    }
                    Assert.That(dragged&&dragOk,Is.True,dragReport);
                    // 外部ホストはOSへMouseUpを投入した時点で応答できますが、Unity側の
                    // queued MouseUpは次のScene GUI境界でOmniSpaceLookDriverへ届きます。
                    // 応答callbackと同じEditor updateで未完了を断定せず、有限に配送を待ちます。
                    double lookCompletionDeadline = EditorApplication.timeSinceStartup + 2.0;
                    while (EditorApplication.timeSinceStartup < lookCompletionDeadline)
                    {
                        if (OmniSpaceLookDriver.TryGetLastDiagnostics(
                                view, out var pendingLook) &&
                            pendingLook.Completed)
                        {
                            break;
                        }
                        view.Repaint();
                        yield return null;
                    }
                    if (OmniExternalInputBridge.ForegroundLossCount == lookLossBefore)
                    {
                        break;
                    }

                    TestContext.WriteLine(
                        "RMB look: foreground lost during the gesture " +
                        $"({OmniExternalInputBridge.LastForegroundLossDescription}); retry {focusAttempt + 1}");
                }

                AssertForegroundKept(lookLossBefore, "RMB look");
                Assert.That(OmniSpaceLookDriver.TryGetLastDiagnostics(view,out var look),Is.True);
                Assert.That(look.Completed,Is.True,look.Diagnostic);
                Assert.That(look.AppliedDragEventCount,Is.GreaterThan(1),look.Diagnostic);
                Assert.That(OmniSpaceLookDriver.ShouldSuppressContextMenu(view),Is.True,"RMB drag suppresses menu");
                Send(view,EventType.MouseDown,1,point,Vector2.zero);
                Assert.That(OmniSpaceLookDriver.ShouldSuppressContextMenu(view),Is.False,"new stationary RMB clears suppression");
                Send(view,EventType.MouseDrag,1,point+new Vector2(25,0),new Vector2(25,0));
                Send(view,EventType.MouseDrag,1,point,new Vector2(-25,0));
                Send(view,EventType.MouseUp,1,point,Vector2.zero);
                Assert.That(OmniSpaceLookDriver.ShouldSuppressContextMenu(view),Is.True,"round trip drag suppresses menu");
                Assert.That(OmniSpaceLookDriver.TryGetLastDiagnostics(view,out var roundTrip),Is.True);
                Assert.That(roundTrip.CumulativeDelta.sqrMagnitude,Is.LessThan(0.001f));
                Send(view,EventType.MouseDown,1,point,Vector2.zero);
                Assert.That(OmniSpaceLookDriver.ShouldSuppressContextMenu(view),Is.False,"next stationary click remains allowed");
                view.SendEvent(new Event{type=EventType.KeyDown,keyCode=KeyCode.Escape});
                Send(view,EventType.MouseUp,1,point,Vector2.zero);
                File.WriteAllText("Temp/OmniLogDepthVerification/"+(orthographic?"ortho-":"")+"rmb-events.txt",dragReport+"\n"+look.Diagnostic+
                    "\nRound trip suppresses menu; next stationary RMB clears suppression; Escape releases capture.");
                File.WriteAllText("Temp/OmniLogDepthVerification/"+(orthographic?"ortho-":"")+"scene-view-events.txt",
                    (orthographic?"Orthographic navigation: ":"GPU front=A; SceneView MouseDown/Up: A -> B -> C -> A; ")+"outside MMB delta="+displacement+"; rotation/FOV/size unchanged; release completed; split/combined pan endpoint matched.");
            }
            finally
            {
                radial?.Dispose();
                OmniSceneNavigationGestureRouter.CloseNavigatorGateWithoutPersisting(view);
                Omni.Logical.LinearReferenceMeshRenderer
                    .RestoreOwnedSceneViewHidingForTesting();
                RadialSceneBatchRendererService.SetMode(previousBackend);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                Selection.activeGameObject=null;Tools.current=previousTool;
                previousState.UseGameCameraAsWarpCenter=previousObserver;previousState.ComparisonMode=previousComparison;
                previousState.SceneViewMode=previousMode;previousState.OverlayHidden=previousHidden;
                previousState.OrthoLogGridEnabled = previousOrthoLogGridEnabled;
                view.orthographic=previousOrtho;view.rotation=previousRotation;view.size=previousSize;view.pivot=previousPivot;
                if(hasPreviousEye)Omni.Logical.SceneViewViewportController.TryMoveCamera(view,previousEye,previousRotation,previousObserver);
                OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(view,!previousHidden);
                view.maximized=previousMaximized;view.Repaint();
                SceneViewTestHost.RestoreSize(view,previousWindow);
                Application.logMessageReceived -= captureError;
                LogAssert.ignoreFailingMessages = previousIgnoreFailingMessages;
            }
            Assert.That(errorLogs, Is.Empty, string.Join("\n---\n", errorLogs));
        }
        /// <summary>
        /// 選択なしのScene ViewでRMBとA/Wを同時保持し、両方の解放順がUnity標準
        /// Fly Modeのクラッチ状態を壊さないことを実Windows入力で検証します。
        /// </summary>
        private static IEnumerator VerifyHeldFlyModeReleaseOrders(
            SceneView view,
            Vector2 start)
        {
            int[] virtualKeys = { 0x41, 0x41, 0x57, 0x57 };
            bool[] releaseMouseBeforeKey = { false, true, false, true };
            bool[] dragOutsideViewport = { false, true, true, false };

            for (int index = 0; index < virtualKeys.Length; index++)
            {
                Vector2 end = default;
                Quaternion beforeRotation = default;
                bool completed = false;
                bool succeeded = false;
                string report = null;
                int lossBefore = OmniExternalInputBridge.ForegroundLossCount;
                // 応答の後にフォーカスを失った実行は検証として無効なので、そのケースだけやり直します（上限3回）。
                for (int focusAttempt = 0; focusAttempt < 3; focusAttempt++)
                {
                    Selection.activeGameObject = null;
                    Assert.That(Selection.activeGameObject, Is.Null);

                    end = dragOutsideViewport[index]
                        ? OutsideViewportOnScreenEnd(start, 80.0f)
                        : start + new Vector2(36.0f, 8.0f);
                    beforeRotation = view.rotation;
                    completed = false;
                    succeeded = false;
                    report = null;
                    lossBefore = OmniExternalInputBridge.ForegroundLossCount;
                    for (int inputAttempt = 0; inputAttempt < 3 && !succeeded; inputAttempt++)
                    {
                        completed = false;
                        RequireExternalInputHost();
                        OmniExternalInputBridge.RequestRightDragWithHeldKey(
                            view,
                            start,
                            end,
                            virtualKeys[index],
                            releaseMouseBeforeKey[index],
                            (ok, evidence) =>
                            {
                                completed = true;
                                succeeded = ok;
                                report = evidence;
                            });

                        double deadline = EditorApplication.timeSinceStartup + 20.0;
                        while (!completed && EditorApplication.timeSinceStartup < deadline)
                        {
                            view.Repaint();
                            yield return null;
                        }

                        if (!completed)
                        {
                            report = "held-key external input did not complete before deadline";
                            OmniExternalInputBridge.CancelWithoutCallback();
                        }
                    }

                    Assert.That(
                        completed && succeeded,
                        Is.True,
                        $"held-key case={index}, report={report}");
                    double settleDeadline = EditorApplication.timeSinceStartup + 0.3;
                    while (EditorApplication.timeSinceStartup < settleDeadline)
                    {
                        view.Repaint();
                        yield return null;
                    }
                    if (OmniExternalInputBridge.ForegroundLossCount == lossBefore)
                    {
                        break;
                    }

                    TestContext.WriteLine(
                        $"held-key case={index}: foreground lost during the gesture " +
                        $"({OmniExternalInputBridge.LastForegroundLossDescription}); retry {focusAttempt + 1}");
                }

                AssertForegroundKept(lossBefore, $"held-key case={index}");

                Assert.That(
                    OmniSpaceLookDriver.TryGetLastDiagnostics(view, out var diagnostics),
                    Is.True);
                Assert.That(diagnostics.Completed, Is.True, diagnostics.Diagnostic);
                Assert.That(
                    diagnostics.AppliedDragEventCount,
                    Is.GreaterThan(0),
                    diagnostics.Diagnostic);
                Assert.That(
                    Quaternion.Angle(beforeRotation, view.rotation),
                    Is.GreaterThan(0.01f),
                    $"held-key case={index} did not rotate the Scene View.");
                Assert.That(
                    OmniSpaceLookDriver.ShouldSuppressContextMenu(view),
                    Is.True,
                    $"held-key case={index} did not suppress the context menu.");
                Assert.That(GUIUtility.hotControl, Is.EqualTo(0));
                StringAssert.Contains(
                    "rmb=False",
                    OmniFreeFlightDriver.GetInputDiagnosticForTesting());
                StringAssert.Contains(
                    "keys=None",
                    OmniFreeFlightDriver.GetInputDiagnosticForTesting());
            }
        }
        /// <summary>
        /// 右ドラッグを「ビューポートの外」で終える終点（カメラ領域のGUI座標）です。テストはScene Viewを最大化するので、
        /// Unityが画面いっぱいのときはカメラ領域の右外が画面の外になります。右ドラッグは絶対座標で送るため画面外へは
        /// 届かず、経路の検査が必ず失敗していました。カメラ領域の上のツールバー（Scene Viewの中・カメラ領域の外）で
        /// 終えれば、どの配置でも画面内に収まります。
        /// </summary>
        private static Vector2 OutsideViewportOnScreenEnd(Vector2 start, float horizontalOffset)
        {
            return new Vector2(start.x + horizontalOffset, -12.0f);
        }

        /// <summary>
        /// 実入力の間にUnityがフォーカスを失っていないことを確かめます。他のアプリ（他セッションのEditorやPlayerなど）が
        /// 前面を奪うと、Omniは設計どおりRMB／MMBの操作を中断して診断情報を消します。その実行は検証として無効なので、
        /// 診断の欠落（素のFalse）ではなく、奪った相手つきで失敗させます。
        /// </summary>
        private static void AssertForegroundKept(int lossCountBefore, string context)
        {
            Assert.That(
                OmniExternalInputBridge.ForegroundLossCount,
                Is.EqualTo(lossCountBefore),
                context + ": 実入力の間にUnityがフォーカスを失いました（奪った相手: " +
                OmniExternalInputBridge.LastForegroundLossDescription +
                "）。製品はフォーカスを失うとRMB／MMBの操作を中断する仕様なので、この検証は無効です。" +
                "他のUnity／Playerが前面に出ない状態で再実行してください。");
        }

        [UnityTest]
        public IEnumerator OriginalYRotationCube_ReflectsEachAxisWithOverlayShownAndHidden()
        {
            var scene = EditorSceneManager.OpenScene("Assets/Developer/Verification/Integration/Fixtures/Geometry/Logical/OriginalTransform/LogicalOriginalTransform.unity");
            var cube = GameObject.Find("Y軸回転Cube");
            Assert.That(cube, Is.Not.Null);
            var view = SceneViewTestHost.AcquireLastActive();
            var state = OmniViewStateRegistry.GetOrCreate(view);
            bool hidden = state.OverlayHidden;
            Quaternion original = cube.transform.localRotation;
            Vector3 position = cube.transform.localPosition;
            Material material = cube.GetComponent<Renderer>().sharedMaterial;
            try
            {
                foreach (bool shown in new[] { true, false })
                {
                    OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(view, shown);
                    for (int axis = 0; axis < 3; axis++)
                    {
                        cube.transform.localRotation = Quaternion.identity;
                        Assert.That(Omni.Logical.RenderPose.TryResolve(cube.transform, out var before), Is.True);
                        Vector3 angles = Vector3.zero; angles[axis] = 37;
                        Undo.RecordObject(cube.transform, "Verify original cube rotation");
                        cube.transform.localRotation = Quaternion.Euler(angles);
                        Undo.FlushUndoRecordObjects();
                        RadialGlobalRenderSystem.MarkDirty();
                        for (int frame = 0; frame < 3; frame++) { view.Repaint(); yield return null; }
                        Assert.That(Omni.Logical.RenderPose.TryResolve(cube.transform, out var after), Is.True);
                        Assert.That(after.Basis, Is.Not.EqualTo(before.Basis), $"overlay={shown}, axis={axis}");
                        Assert.That(cube.transform.localPosition, Is.EqualTo(position));
                        Assert.That(cube.GetComponent<Renderer>().sharedMaterial, Is.SameAs(material));
                        for (int other = 0; other < 3; other++)
                            Assert.That(Mathf.Abs(Mathf.DeltaAngle(cube.transform.localEulerAngles[other], angles[other])), Is.LessThan(0.001f));
                        Undo.PerformUndo();
                        Assert.That(Quaternion.Angle(cube.transform.localRotation, Quaternion.identity), Is.LessThan(0.001f));
                        Undo.PerformRedo();
                        Assert.That(Quaternion.Angle(cube.transform.localRotation, Quaternion.Euler(angles)), Is.LessThan(0.001f));
                        Undo.ClearUndo(cube.transform);
                    }
                }
                Directory.CreateDirectory("Temp/OmniLogDepthVerification");
                File.WriteAllText("Temp/OmniLogDepthVerification/original-rotation.txt",
                    "LogicalOriginalTransform/Y軸回転Cube: X/Y/Z independent quaternion edits, logical rendering basis updates after repaint, Undo/Redo; overlay shown/hidden. Position and material retained. Scene was not saved by this test.");
            }
            finally
            {
                cube.transform.localRotation = original;
                Undo.ClearUndo(cube.transform);
                RadialGlobalRenderSystem.MarkDirty();
                OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(view, !hidden);
                view.Repaint();
            }
        }

        // BRGと通常Rendererでは環境光の供給が異なります。照明の明度ではなく、
        // 画素を占める赤/緑/青のオブジェクトを比較して深度の前後関係を検証します。
        private static void VerifyFrontColorClasses(string expectedPath, string actualPath)
        {
            var expected = new Texture2D(2, 2); var actual = new Texture2D(2, 2);
            try
            {
                Assert.That(ImageConversion.LoadImage(expected, File.ReadAllBytes(expectedPath)), Is.True);
                Assert.That(ImageConversion.LoadImage(actual, File.ReadAllBytes(actualPath)), Is.True);
                Assert.That(actual.width, Is.EqualTo(expected.width));
                Assert.That(actual.height, Is.EqualTo(expected.height));
                var left=expected.GetPixels32(); var right=actual.GetPixels32();
                int covered=0, mismatches=0, oneSidedColor=0;
                for (int pixel=0; pixel<left.Length; pixel++)
                {
                    int a=FrontColor(left[pixel]), b=FrontColor(right[pixel]);
                    if (a==0 && b==0) continue;
                    // Legacy RendererとBRGは照明・輪郭ラスタライズが異なります。実測では
                    // 一致する行列でも重なり境界の色クラスが最大3pxずれるため、その帯域は
                    // 単一オブジェクトIDとして扱わず、両画像で安定した内部画素だけを比較します。
                    if (!StableColor(left, pixel, expected.width, expected.height) ||
                        !StableColor(right, pixel, actual.width, actual.height)) continue;
                    if (a==0 || b==0)
                    {
                        oneSidedColor++;
                        continue;
                    }
                    covered++;
                    if (a!=b) mismatches++;
                }
                File.AppendAllText("Temp/OmniLogDepthVerification/brg-comparison.txt",
                    $"\nFront color classes: covered={covered}, mismatches={mismatches}, " +
                    $"oneSidedColor={oneSidedColor}; illumination magnitude and 3px " +
                    "raster boundary excluded.");
                Assert.That(covered, Is.GreaterThan(10000));
                Assert.That(mismatches, Is.Zero, "BRG and Renderer must show the same front object at each colored pixel");
            }
            finally { Object.DestroyImmediate(expected); Object.DestroyImmediate(actual); }
        }
        private static bool StableColor(Color32[] colors, int pixel, int width, int height)
        {
            const int radius = 3;
            int x=pixel%width, y=pixel/width;
            if(x<radius || y<radius || x>=width-radius || y>=height-radius) return false;
            int color=FrontColor(colors[pixel]);
            for(int dy=-radius;dy<=radius;dy++) for(int dx=-radius;dx<=radius;dx++)
                if(FrontColor(colors[pixel+dy*width+dx])!=color) return false;
            return true;
        }
        private static int FrontColor(Color32 color)
        {
            if(color.r>color.g+16 && color.r>color.b+16) return 1;
            if(color.g>color.r+16 && color.g>color.b+16) return 2;
            if(color.b>color.r+16 && color.b>color.g+16) return 3;
            return 0;
        }

        private static string GetResidentBufferDiagnostics(string rendererName)
        {
            MethodInfo method = typeof(RadialSceneBatchRendererService).GetMethod(
                "ResidentBufferDiagnosticsForBackend",
                BindingFlags.NonPublic | BindingFlags.Static);
            return method?.Invoke(null, new object[] { rendererName }) as string ??
                "diagnostic unavailable";
        }

        private static void Send(
            SceneView view,
            EventType type,
            int button,
            Vector2 point,
            Vector2 delta,
            bool alt = false)
        {
            view.SendEvent(new Event
            {
                type = type,
                button = button,
                mousePosition = point,
                delta = delta,
                modifiers = alt ? EventModifiers.Alt : EventModifiers.None,
            });
        }

        private static IEnumerator VerifySelfCenteredRadialPerspectivePanPath(
            SceneView view,
            OmniViewState state,
            Omni.Logical.Position3 anchorPosition,
            Vector2 totalPhysicalDelta,
            Quaternion cameraRotation)
        {
            Assert.That(
                OmniNavigationProjection.TryProject(
                    view, state, anchorPosition, out _, out Vector2 startAnchorGui, out _),
                Is.True);
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    view, out Omni.Logical.Position3 startEye),
                Is.True);
            Vector3 forward = cameraRotation * Vector3.forward;
            Assert.That(
                Omni.Logical.Vector3.TryFromFloat3(
                    new float3(forward.x, forward.y, forward.z),
                    out Omni.Logical.Vector3 logicalForward),
                Is.True);

            float pixelsPerPoint = Mathf.Max(0.0001f, EditorGUIUtility.pixelsPerPoint);
            Vector2 startMouse = startAnchorGui / pixelsPerPoint;
            Quaternion startRotation = view.rotation;
            const int SampleCount = 16;
            // 他のアプリが前面を奪うと、Omniは設計どおりPanを取り消して最後の姿勢を残します。
            // その回は検証として無効なので、カメラを開始位置へ戻してやり直します（上限3回）。
            for (int focusAttempt = 0; focusAttempt < 3; focusAttempt++)
            {
                if (focusAttempt > 0)
                {
                    Assert.That(
                        Omni.Logical.SceneViewViewportController.TryMoveCamera(
                            view, startEye, startRotation),
                        Is.True);
                    for (int frame = 0; frame < 3; frame++)
                    {
                        view.Repaint();
                        yield return null;
                    }
                }

                int panLossBefore = OmniExternalInputBridge.ForegroundLossCount;
                Vector2 previousMouse = startMouse;
                bool interrupted = false;
                float maximumGuiError = 0f;
                double maximumForwardError = 0d;
                SendCameraCanvasEvent(
                    view, EventType.MouseDown, 2, startMouse, Vector2.zero);
                Assert.That(OmniSceneNavigationGestureRouter.IsGestureActive(view), Is.True);
                for (int sample = 1; sample <= SampleCount; sample++)
                {
                    float fraction = sample / (float)SampleCount;
                    Vector2 mouse = startMouse + (totalPhysicalDelta * fraction / pixelsPerPoint);
                    Vector2 eventDelta = (mouse - previousMouse) * 2f;
                    SendCameraCanvasEvent(
                        view, EventType.MouseDrag, 2, mouse, eventDelta);
                    previousMouse = mouse;
                    view.Repaint();
                    yield return null;

                    bool processed = IsPanPointerProcessed(view, mouse - startMouse);
                    if (OmniExternalInputBridge.ForegroundLossCount != panLossBefore)
                    {
                        interrupted = true;
                        break;
                    }
                    Assert.That(
                        processed,
                        Is.True,
                        "Self-centered Radial Perspective sample " + sample +
                        ": the router did not apply the MouseDrag. " +
                        DescribePanInterruption(view, panLossBefore));

                    Vector2 expected = startAnchorGui + (totalPhysicalDelta * fraction);
                    Assert.That(
                        OmniNavigationProjection.TryProject(
                            view, state, anchorPosition, out _, out Vector2 actual, out _),
                        Is.True);
                    float guiError = Vector2.Distance(actual, expected);
                    maximumGuiError = Mathf.Max(maximumGuiError, guiError);
                    Assert.That(
                        guiError,
                        Is.LessThanOrEqualTo(1f),
                        "Self-centered Radial Perspective sample " + sample +
                        ": expected=" + expected + ", actual=" + actual + ". " +
                        DescribePanInterruption(view, panLossBefore));

                    Assert.That(
                        Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                            view, out Omni.Logical.Position3 currentEye),
                        Is.True);
                    Assert.That(
                        Omni.Logical.Position3.TryDifference(
                            currentEye, startEye, out Omni.Logical.Vector3 eyeDelta),
                        Is.True);
                    Assert.That(
                        Omni.Logical.Vector3.TryDot(
                            eyeDelta, logicalForward, out Omni.Logical.Scalar forwardDelta),
                        Is.True);
                    Assert.That(forwardDelta.TryToDouble(out double forwardMeters), Is.True);
                    maximumForwardError = System.Math.Max(
                        maximumForwardError, System.Math.Abs(forwardMeters));
                    Assert.That(
                        System.Math.Abs(forwardMeters),
                        Is.LessThanOrEqualTo(0.001d),
                        "Pan must not move the logical Eye along camera forward.");
                }

                SendCameraCanvasEvent(
                    view, EventType.MouseUp, 2, previousMouse, Vector2.zero);
                Assert.That(OmniSceneNavigationGestureRouter.IsGestureActive(view), Is.False);
                if (!interrupted)
                {
                    TestContext.WriteLine(
                        "Self-centered Radial Perspective MMB: maxGuiError=" + maximumGuiError +
                        ", maxForwardError=" + maximumForwardError);
                    yield break;
                }

                TestContext.WriteLine(
                    "Self-centered Radial Perspective MMB: foreground lost during the pan " +
                    $"({OmniExternalInputBridge.LastForegroundLossDescription}); retry {focusAttempt + 1}");
            }

            Assert.Fail(
                "Self-centered Radial Perspective MMB: another application took the foreground " +
                "in every attempt (" + OmniExternalInputBridge.LastForegroundLossDescription + ").");
        }

        private static string DescribePanInterruption(SceneView view, int lossCountBefore)
        {
            string router =
                OmniSceneNavigationGestureRouter.TryGetDiagnostics(view, out string diagnostic)
                    ? diagnostic
                    : "none";
            return "gestureActive=" + OmniSceneNavigationGestureRouter.IsGestureActive(view) +
                ", router=" + router +
                ", foregroundLost=" + (OmniExternalInputBridge.ForegroundLossCount - lossCountBefore) +
                " (" + OmniExternalInputBridge.LastForegroundLossDescription + ")";
        }

        private static bool IsPanPointerProcessed(SceneView view, Vector2 sentDelta)
        {
            return OmniSceneNavigationGestureRouter.TryGetActivePanPointerDeltaForTesting(
                    view, out Vector2 processedDelta) &&
                Vector2.Distance(processedDelta, sentDelta) <= 0.01f;
        }

        private static IEnumerator VerifyExternalMiddlePanPath(
            SceneView view,
            OmniViewState state,
            GameObject expectedTarget,
            Omni.Logical.Position3 anchorPosition,
            Vector2 totalPhysicalDelta)
        {
            Assert.That(
                OmniNavigationProjection.TryProject(
                    view, state, anchorPosition, out _, out Vector2 startAnchorGui, out _),
                Is.True);
            float pixelsPerPoint = Mathf.Max(0.0001f, EditorGUIUtility.pixelsPerPoint);
            Vector2 startMouse = startAnchorGui / pixelsPerPoint;
            Vector2 endMouse =
                (startAnchorGui + totalPhysicalDelta) / pixelsPerPoint;
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    view, out Omni.Logical.Position3 startEye),
                Is.True);
            Quaternion startRotation = view.rotation;
            int panLossBefore = OmniExternalInputBridge.ForegroundLossCount;
            string hoverReport = null;
            string report = null;
            int trackPointerBeforePan = 0;
            // 他のアプリが前面を奪った回は、Omniが設計どおりPanを取り消すため検証として無効です。
            // カメラを開始位置へ戻し、ホバーからやり直します（上限3回）。
            for (int focusAttempt = 0; focusAttempt < 3; focusAttempt++)
            {
                if (focusAttempt > 0)
                {
                    TestContext.WriteLine(
                        "External MMB: foreground lost during the gesture " +
                        $"({OmniExternalInputBridge.LastForegroundLossDescription}); retry {focusAttempt}");
                    Assert.That(
                        Omni.Logical.SceneViewViewportController.TryMoveCamera(
                            view, startEye, startRotation),
                        Is.True);
                    for (int frame = 0; frame < 3; frame++)
                    {
                        view.Repaint();
                        yield return null;
                    }
                }

                panLossBefore = OmniExternalInputBridge.ForegroundLossCount;
                bool hoverCompleted = false;
                bool hoverSucceeded = false;
                RequireExternalInputHost();
                OmniExternalInputBridge.Request(
                    view,
                    startMouse,
                    OmniExternalInputKind.MouseMove,
                    0,
                    0,
                    (ok, evidence) =>
                    {
                        hoverCompleted = true;
                        hoverSucceeded = ok;
                        hoverReport = evidence;
                    });
                double hoverDeadline = EditorApplication.timeSinceStartup + 20d;
                while (!hoverCompleted && EditorApplication.timeSinceStartup < hoverDeadline)
                {
                    view.Repaint();
                    yield return null;
                }
                for (int frame = 0; frame < 2; frame++)
                {
                    view.Repaint();
                    yield return null;
                }
                if (OmniExternalInputBridge.ForegroundLossCount != panLossBefore)
                {
                    continue;
                }
                Assert.That(hoverCompleted && hoverSucceeded, Is.True, hoverReport);
                Assert.That(OmniSceneHover.TryGetTarget(view, out GameObject hoveredBefore), Is.True);
                Assert.That(hoveredBefore, Is.SameAs(expectedTarget));

                bool completed = false;
                bool succeeded = false;
                trackPointerBeforePan = OmniSceneHover.TrackPointerCount;
                RequireExternalInputHost();
                OmniExternalInputBridge.RequestMiddleDrag(
                    view,
                    startMouse,
                    endMouse,
                    (ok, evidence) =>
                    {
                        completed = true;
                        succeeded = ok;
                        report = evidence;
                    });
                double deadline = EditorApplication.timeSinceStartup + 20d;
                while (!completed && EditorApplication.timeSinceStartup < deadline)
                {
                    view.Repaint();
                    yield return null;
                }
                for (int frame = 0; frame < 3; frame++)
                {
                    view.Repaint();
                    yield return null;
                }
                if (OmniExternalInputBridge.ForegroundLossCount != panLossBefore)
                {
                    continue;
                }
                Assert.That(completed && succeeded, Is.True, report);
                break;
            }

            AssertForegroundKept(panLossBefore, "MMB pan");
            Assert.That(
                OmniNavigationProjection.TryProject(
                    view, state, anchorPosition, out _, out Vector2 actual, out _),
                Is.True);
            Vector2 expected = startAnchorGui + totalPhysicalDelta;
            float error = Vector2.Distance(actual, expected);
            Assert.That(
                error,
                Is.LessThanOrEqualTo(1f),
                "External MMB expected=" + expected + ", actual=" + actual +
                ", evidence=" + report);
            Assert.That(
                OmniSceneHover.TryGetTarget(view, out GameObject hovered), Is.True,
                "UB-051 diag: trackPointerDuringPan=" +
                (OmniSceneHover.TrackPointerCount - trackPointerBeforePan) + ", " +
                DescribeHoverForDiagnostics(view, state));
            Assert.That(hovered, Is.SameAs(expectedTarget));
            TestContext.WriteLine(
                "External hover=" + hoverReport + "; MMB error=" + error +
                ", evidence=" + report);
        }

        /// <summary>UB-051の一時観測: ホバー状態と、再判定を止める条件の内訳を文字列にします。</summary>
        private static string DescribeHoverForDiagnostics(SceneView view, OmniViewState state)
        {
            var text = new System.Text.StringBuilder();
            text.Append("gestureActive=").Append(OmniSceneNavigationGestureRouter.IsGestureActive(view));
            text.Append(", wheelBurst=").Append(OmniSceneNavigationGestureRouter.IsWheelBurstActive(view));
            text.Append(", spaceLook=").Append(OmniSpaceLookDriver.IsActive(view));
            text.Append(", flightWasFlying=").Append(state != null && state.FlightWasFlying);
            text.Append(", overlayVisible=")
                .Append(OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(view));
            FieldInfo statesField = typeof(OmniSceneHover).GetField(
                "States", BindingFlags.NonPublic | BindingFlags.Static);
            if (statesField?.GetValue(null) is System.Collections.IDictionary states &&
                states.Contains(view))
            {
                object hoverState = states[view];
                foreach (FieldInfo field in hoverState.GetType().GetFields(
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    object value = field.GetValue(hoverState);
                    text.Append(", ").Append(field.Name).Append('=')
                        .Append(value == null ? "null" : value.ToString());
                }
            }
            else
            {
                text.Append(", hoverState=none");
            }

            return text.ToString();
        }

        /// <summary>Logical位置の現在GUI座標が期待値から1px以内であることを検証します。</summary>
        private static void AssertProjectedGui(
            SceneView view,
            OmniViewState state,
            in Omni.Logical.Position3 logicalPosition,
            Vector2 expected,
            string stage)
        {
            Assert.That(
                OmniNavigationProjection.TryProject(
                    view, state, logicalPosition, out _, out Vector2 actual, out _),
                Is.True,
                stage);
            Assert.That(Vector2.Distance(actual, expected), Is.LessThanOrEqualTo(1f),
                stage + ": expected=" + expected + ", actual=" + actual);
        }

        /// <summary>
        /// <see cref="SceneView.SendEvent"/>はEditorWindow座標を受け取り、SceneGUIではcamera
        /// IMGUIContainerローカル座標として配信します。GPU Pickerとナビゲーションが使う
        /// camera GUI座標を、実OS入力と同じ位置へ届けるためpanel offsetを加えます。
        /// </summary>
        private static void SendCameraCanvasEvent(
            SceneView view,
            EventType type,
            int button,
            Vector2 cameraGuiPoint,
            Vector2 delta,
            bool alt = false)
        {
            IMGUIContainer cameraRect = view?.rootVisualElement.Q<IMGUIContainer>(
                "unity-scene-view-camera-rect");
            Assert.That(cameraRect, Is.Not.Null);
            Send(
                view,
                type,
                button,
                cameraGuiPoint + cameraRect.worldBound.position,
                delta,
                alt);
        }
    }
}
