using System.Collections;
using System.Collections.Generic;
using System.IO;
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

namespace Omni.Editor.Manager.Tests
{
    /// <summary>実際のScene ViewのOnGUIを通してクリック循環と領域外パンを検証します。</summary>
    public sealed class LogDepthSceneViewTests
    {
        [UnityTest]
        public IEnumerator Demo_RealSceneViewCyclesAndPansOutsideViewport() => VerifyDemo(false);

        [UnityTest]
        public IEnumerator Demo_OrthographicPansAndLooksOutsideViewport() => VerifyDemo(true);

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
                "Assets/Scenes/LogDepthVerification/LogDepthVerification.unity");
            SceneView view = SceneView.lastActiveSceneView;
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
            SceneViewWarpMode previousMode = state.SceneViewMode;
            OmniMeshDisplayMode previousStandard = state.StandardDisplayMode;
            OmniMeshDisplayMode previousRadial = state.RadialDisplayMode;
            bool previousConnections = state.ConnectionWireEnabled;
            Object[] previousSelection = Selection.objects;
            bool hasPreviousEye =
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    view, out Omni.Logical.Position3 previousEye);
            Directory.CreateDirectory("Temp/OmniLogDepthVerification");

            try
            {
                view.maximized = true;
                view.Focus();
                Tools.current = Tool.None;
                state.OverlayHidden = false;
                state.SceneViewMode = SceneViewWarpMode.Radial;
                state.ComparisonMode = true;
                state.UseGameCameraAsWarpCenter = true;
                state.ConnectionWireEnabled = true;
                view.orthographic = false;
                view.LookAtDirect(Vector3.forward * 20.0f, Quaternion.identity, 20.0f);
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
                }
            }
            finally
            {
                RadialSceneBatchRendererService.SetMode(previousBackend);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                Selection.objects = previousSelection;
                Tools.current = previousTool;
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
                Application.logMessageReceived -= captureError;
                LogAssert.ignoreFailingMessages = previousIgnoreFailingMessages;
            }

            Assert.That(errorLogs, Is.Empty, string.Join("\n---\n", errorLogs));
        }

        private static IEnumerator ClickAndAssertSelection(
            SceneView view, Vector2 point, string expectedName, string stage)
        {
            int revisionBefore = OmniInvariantMonitor.SelectionClickAppliedRevision;
            bool completed = false;
            bool succeeded = false;
            string report = null;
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

        private static IEnumerator CaptureSceneView(string path)
        {
            bool completed = false;
            bool succeeded = false;
            string report = null;
            OmniSceneViewCapture.Begin(
                path,
                (ok, evidence) =>
                {
                    completed = true;
                    succeeded = ok;
                    report = evidence;
                });
            for (int frame = 0; frame < 180 && !completed; frame++)
            {
                yield return null;
            }
            Assert.That(completed && succeeded, Is.True, report);
        }
        private IEnumerator VerifyDemo(bool orthographic)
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
            EditorSceneManager.OpenScene("Assets/Scenes/LogDepthVerification/LogDepthVerification.unity");
            var view=SceneView.lastActiveSceneView;
            Assert.That(view,Is.Not.Null);
            var previousBackend = RadialBatchRendererRegistry.Mode;
            Tool previousTool=Tools.current;
            Quaternion previousRotation=view.rotation;Vector3 previousPivot=view.pivot;
            float previousSize=view.size;bool previousOrtho=view.orthographic;bool previousMaximized=view.maximized;
            var previousState=OmniViewStateRegistry.GetOrCreate(view);
            bool previousHidden=previousState.OverlayHidden;bool previousObserver=previousState.UseGameCameraAsWarpCenter;
            bool previousComparison=previousState.ComparisonMode;var previousMode=previousState.SceneViewMode;
            bool hasPreviousEye=Omni.Logical.SceneViewViewportController.TryGetCameraPosition(view,out var previousEye);
            try
            {
                RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.Legacy);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                view.maximized=true;view.Focus();
                Tools.current=Tool.None;Selection.activeGameObject=null;
                var state=OmniViewStateRegistry.GetOrCreate(view);
                state.OverlayHidden=false;state.SceneViewMode=SceneViewWarpMode.Radial;
                state.ComparisonMode=false;state.UseGameCameraAsWarpCenter=false;
                view.orthographic=orthographic;view.LookAtDirect(Vector3.forward*20,Quaternion.identity,20);
                RadialGlobalRenderSystem.MarkDirty();
                for(int i=0;i<5;i++){view.Repaint();yield return null;}
                Omni.Logical.SceneViewViewportController.ResolveRenderContext(view.camera);
                Assert.That(Omni.Logical.SceneViewViewportController.TryMoveCamera(view,Omni.Logical.Position3.Zero,Quaternion.identity),Is.True);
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
                Assert.That(pick.Status,Is.EqualTo(OmniSelfCenteredRadialGpuPicker.PickStatus.Hit),pick.FailureStage.ToString());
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
                    "; resident="+RadialSceneBatchRendererService.ResidentInstanceCount);
                VerifyFrontColorClasses("Temp/OmniLogDepthVerification/demo-scene-view.png",
                    "Temp/OmniLogDepthVerification/demo-scene-view-brg.png");
                foreach(string expected in new[]{"A_Front_Click_1","B_Middle_Click_2","C_Back_Click_3","A_Front_Click_1"})
                {
                    string actual = null;
                    for (int attempt = 0; attempt < 3 && actual == null; attempt++)
                    {
                        bool clicked=false;bool clickOk=false;string clickReport=null;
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
                }
                Assert.That(Omni.Logical.SceneViewViewportController.TryGetCameraPosition(view,out var start),Is.True);
                Quaternion rotation=view.rotation;float size=view.size;float fov=view.camera.fieldOfView;
                Send(view,EventType.MouseDown,2,point,Vector2.zero);
                Assert.That(OmniSceneNavigationGestureRouter.IsGestureActive(view),Is.True,"MMB captures gesture");
                Send(view,EventType.MouseDrag,2,new Vector2(-100,-100),new Vector2(30,12));
                Send(view,EventType.MouseDrag,2,new Vector2(-150,-150),new Vector2(20,-5));
                Assert.That(OmniSceneNavigationGestureRouter.IsGestureActive(view),Is.True,"outside drag stays active");
                Send(view,EventType.MouseUp,2,new Vector2(-150,-150),Vector2.zero);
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
                Send(view,EventType.MouseDown,2,point,Vector2.zero);
                Send(view,EventType.MouseDrag,2,new Vector2(-150,-150),new Vector2(50,7));
                Send(view,EventType.MouseUp,2,new Vector2(-150,-150),Vector2.zero);
                Assert.That(Omni.Logical.SceneViewViewportController.TryGetCameraPosition(view,out var singleEnd),Is.True);
                Assert.That(Omni.Logical.Position3.TryDifference(singleEnd,end,out var splitError),Is.True);
                Assert.That(splitError.TryToFloat3(out var splitDifference),Is.True);
                Assert.That(math.length(splitDifference),Is.LessThan(0.0001f),"pan endpoint is independent of event splitting");
                bool dragged=false;bool dragOk=false;string dragReport=null;
                for (int inputAttempt = 0; inputAttempt < 3 && !dragOk; inputAttempt++)
                {
                    dragged=false;
                    OmniExternalInputBridge.RequestRightDrag(view,point,
                        new Vector2(view.camera.pixelWidth/EditorGUIUtility.pixelsPerPoint+100,point.y),
                        (ok,report)=>{dragged=true;dragOk=ok;dragReport=report;});
                    double dragDeadline=EditorApplication.timeSinceStartup+20;
                    while(!dragged&&EditorApplication.timeSinceStartup<dragDeadline)yield return null;
                }
                Assert.That(dragged&&dragOk,Is.True,dragReport);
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
                OmniSceneMenuShortcut.CancelPendingMenu(view);
                Send(view,EventType.MouseUp,1,point,Vector2.zero);
                File.WriteAllText("Temp/OmniLogDepthVerification/"+(orthographic?"ortho-":"")+"rmb-events.txt",dragReport+"\n"+look.Diagnostic+
                    "\nRound trip suppresses menu; next stationary RMB clears suppression; Escape releases capture.");
                File.WriteAllText("Temp/OmniLogDepthVerification/"+(orthographic?"ortho-":"")+"scene-view-events.txt",
                    (orthographic?"Orthographic navigation: ":"GPU front=A; SceneView MouseDown/Up: A -> B -> C -> A; ")+"outside MMB delta="+displacement+"; rotation/FOV/size unchanged; release completed; split/combined pan endpoint matched.");
            }
            finally
            {
                OmniSceneNavigationGestureRouter.CloseNavigatorGateWithoutPersisting(view);
                RadialSceneBatchRendererService.SetMode(previousBackend);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                Selection.activeGameObject=null;Tools.current=previousTool;
                previousState.UseGameCameraAsWarpCenter=previousObserver;previousState.ComparisonMode=previousComparison;
                previousState.SceneViewMode=previousMode;previousState.OverlayHidden=previousHidden;
                view.orthographic=previousOrtho;view.rotation=previousRotation;view.size=previousSize;view.pivot=previousPivot;
                if(hasPreviousEye)Omni.Logical.SceneViewViewportController.TryMoveCamera(view,previousEye,previousRotation,previousObserver);
                OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(view,!previousHidden);
                view.maximized=previousMaximized;view.Repaint();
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
                Selection.activeGameObject = null;
                Assert.That(Selection.activeGameObject, Is.Null);

                Vector2 end = dragOutsideViewport[index]
                    ? new Vector2(
                        view.camera.pixelWidth / EditorGUIUtility.pixelsPerPoint + 80.0f,
                        start.y)
                    : start + new Vector2(36.0f, 8.0f);
                Quaternion beforeRotation = view.rotation;
                bool completed = false;
                bool succeeded = false;
                string report = null;
                for (int inputAttempt = 0; inputAttempt < 3 && !succeeded; inputAttempt++)
                {
                    completed = false;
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
                        yield return null;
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
        [UnityTest]
        public IEnumerator OriginalYRotationCube_ReflectsEachAxisWithOverlayShownAndHidden()
        {
            var scene = EditorSceneManager.OpenScene("Assets/Scenes/Logical/OriginalTransform/LogicalOriginalTransform.unity");
            var cube = GameObject.Find("Y軸回転Cube");
            Assert.That(cube, Is.Not.Null);
            var view = SceneView.lastActiveSceneView;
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
                int covered=0, mismatches=0;
                for (int pixel=0; pixel<left.Length; pixel++)
                {
                    int a=FrontColor(left[pixel]), b=FrontColor(right[pixel]);
                    if (a==0 && b==0) continue;
                    // AAで複数面の色が混ざる輪郭1pxは、単一オブジェクトIDへ分類できません。
                    if (!StableColor(left, pixel, expected.width, expected.height) ||
                        !StableColor(right, pixel, actual.width, actual.height)) continue;
                    covered++;
                    if (a!=b) mismatches++;
                }
                File.AppendAllText("Temp/OmniLogDepthVerification/brg-comparison.txt",
                    $"\nFront color classes: covered={covered}, mismatches={mismatches}; illumination magnitude and 1px antialiased boundary excluded.");
                Assert.That(covered, Is.GreaterThan(10000));
                Assert.That(mismatches, Is.Zero, "BRG and Renderer must show the same front object at each colored pixel");
            }
            finally { Object.DestroyImmediate(expected); Object.DestroyImmediate(actual); }
        }
        private static bool StableColor(Color32[] colors, int pixel, int width, int height)
        {
            int x=pixel%width, y=pixel/width;
            if(x==0 || y==0 || x==width-1 || y==height-1) return false;
            int color=FrontColor(colors[pixel]);
            for(int dy=-1;dy<=1;dy++) for(int dx=-1;dx<=1;dx++)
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

        private static void Send(SceneView view,EventType type,int button,Vector2 point,Vector2 delta)
        {
            view.SendEvent(new Event{type=type,button=button,mousePosition=point,delta=delta});
        }
    }
}
