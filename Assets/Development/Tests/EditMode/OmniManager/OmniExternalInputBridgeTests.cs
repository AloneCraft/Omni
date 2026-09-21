using System;
using System.IO;
using NUnit.Framework;
using Omni.Editor.Diagnostics;
using Omni.Editor.SceneViewNavigation;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Galaxyと段階Sceneの実入力検証で、Unityプロセス外から受け付ける入力要求の契約を固定します。
    /// </summary>
    [TestFixture]
    public sealed class OmniExternalInputBridgeTests
    {
        [Test]
        public void ExternalInputHandshakePath_IsAnchoredToUnityProjectRoot()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string source = File.ReadAllText(Path.Combine(
                projectRoot,
                "Assets",
                "Omni",
                "Editor",
                "Diagnostics",
                "OmniExternalInputBridge.cs"));

            StringAssert.Contains(
                "Path.Combine(Application.dataPath, \"..\", \"Temp\", \"OmniGalaxyExternalInput\")",
                source);
            StringAssert.DoesNotContain(
                "Path.Combine(\"Temp\", \"OmniGalaxyExternalInput\")",
                source);
        }

        [Test]
        public void ValidateRequest_ClickInsideSceneView_AcceptsRequest()
        {
            OmniExternalInputRequest request = CreateValidRequest();

            Assert.That(
                OmniExternalInputBridge.ValidateRequestForTesting(request, out string reason),
                Is.True,
                reason);
        }

        [Test]
        public void ValidateRequest_TargetOutsideSceneView_RejectsRequest()
        {
            OmniExternalInputRequest request = CreateValidRequest();
            request.screenX = request.sceneViewRight + 1;

            Assert.That(
                OmniExternalInputBridge.ValidateRequestForTesting(request, out string reason),
                Is.False);
            StringAssert.Contains("outside", reason);
        }

        [Test]
        public void ValidateRequest_RightDragEndOutsideSceneView_AllowsCapturedRelativeDrag()
        {
            OmniExternalInputRequest request = CreateValidRequest();
            request.kind = OmniExternalInputKind.MouseRightDrag.ToString();
            request.screenEndY = request.sceneViewBottom;

            Assert.That(
                OmniExternalInputBridge.ValidateRequestForTesting(request, out string reason),
                Is.True);
            Assert.That(reason, Is.Null.Or.Empty);
        }

        [Test]
        public void ValidateRequest_AltRightDragAcrossBoundary_LatchesAltAndReturnsInside()
        {
            OmniExternalInputRequest request = CreateValidRequest();
            request.kind =
                OmniExternalInputKind.MouseAltRightDragAcrossBoundary.ToString();
            request.virtualKey = 0x12;
            request.holdVirtualKeyDuringDrag = true;
            request.releaseMouseBeforeKey = true;

            Assert.That(
                OmniExternalInputBridge.ValidateRequestForTesting(
                    request, out string reason),
                Is.True,
                reason);

            request.virtualKey = 0x11;
            Assert.That(
                OmniExternalInputBridge.ValidateRequestForTesting(
                    request, out reason),
                Is.False,
                "専用操作はAlt以外の修飾キーを受け入れてはいけません。");
        }

        [Test]
        public void ValidateRequest_LeftDragEndOutsideSceneView_RejectsRequest()
        {
            OmniExternalInputRequest request = CreateValidRequest();
            request.kind = "MouseLeftDrag";
            request.screenEndX = request.sceneViewRight;

            Assert.That(
                OmniExternalInputBridge.ValidateRequestForTesting(request, out string reason),
                Is.False);
            StringAssert.Contains("drag end", reason);
        }

        [TestCase((int)OmniExternalInputKind.MouseDown, 0, 0, true)]
        [TestCase((int)OmniExternalInputKind.MouseUp, 0, 0, true)]
        [TestCase((int)OmniExternalInputKind.MouseClick, 0, 0, true)]
        [TestCase((int)OmniExternalInputKind.MouseDoubleClick, 0, 0, true)]
        [TestCase((int)OmniExternalInputKind.MouseMove, 0, 0, true)]
        [TestCase((int)OmniExternalInputKind.MouseRightDrag, 0, 0, true)]
        [TestCase((int)OmniExternalInputKind.MouseRightDrag, 0x57, 0, true)]
        [TestCase((int)OmniExternalInputKind.MouseRightDrag, -1, 0, false)]
        [TestCase((int)OmniExternalInputKind.MouseRightDrag, 0x10000, 0, false)]
        [TestCase(9, 0, 0, true)]
        [TestCase((int)OmniExternalInputKind.MouseWheel, 0, 120, true)]
        [TestCase((int)OmniExternalInputKind.KeyDown, 0x46, 0, true)]
        [TestCase((int)OmniExternalInputKind.KeyUp, 0x46, 0, true)]
        [TestCase((int)OmniExternalInputKind.MouseWheel, 0, 0, false)]
        [TestCase((int)OmniExternalInputKind.KeyDown, 0, 0, false)]
        public void ValidateRequest_InputPayload_EnforcesKindSpecificContract(
            int kindValue,
            int virtualKey,
            int wheelDelta,
            bool expected)
        {
            OmniExternalInputRequest request = CreateValidRequest();
            request.kind = ((OmniExternalInputKind)kindValue).ToString();
            request.virtualKey = virtualKey;
            request.wheelDelta = wheelDelta;

            Assert.That(
                OmniExternalInputBridge.ValidateRequestForTesting(request, out string _),
                Is.EqualTo(expected));
        }

        [TestCase(0x41, true, false, true)]
        [TestCase(0x57, true, true, true)]
        [TestCase(0, true, false, false)]
        [TestCase(0x41, false, true, false)]
        public void ValidateRequest_HeldRightDrag_RequiresKeyAndConsistentReleaseOrder(
            int virtualKey,
            bool holdVirtualKeyDuringDrag,
            bool releaseMouseBeforeKey,
            bool expected)
        {
            OmniExternalInputRequest request = CreateValidRequest();
            request.kind = OmniExternalInputKind.MouseRightDrag.ToString();
            request.virtualKey = virtualKey;
            request.holdVirtualKeyDuringDrag = holdVirtualKeyDuringDrag;
            request.releaseMouseBeforeKey = releaseMouseBeforeKey;

            Assert.That(
                OmniExternalInputBridge.ValidateRequestForTesting(request, out string _),
                Is.EqualTo(expected));
        }
        [Test]
        public void ValidateResponse_MismatchedNonce_RejectsStaleResponse()
        {
            var response = new OmniExternalInputResponse
            {
                protocolVersion = OmniExternalInputBridge.ProtocolVersion,
                requestId = "stale",
                succeeded = true,
            };

            Assert.That(
                OmniExternalInputBridge.ValidateResponseForTesting(
                    response, "expected", out string reason),
                Is.False);
            StringAssert.Contains("requestId", reason);
        }

        [Test]
        public void ScreenRectConversion_InsideEditorWindow_Accepts()
        {
            Assert.That(
                OmniExternalInputBridge.IsConvertedScreenRectPlausibleForTesting(
                    new Rect(360.0f, 80.0f, 1000.0f, 790.0f),
                    new Vector2(371.0f, 87.0f),
                    new Vector2(1350.0f, 850.0f),
                    new Vector2(948.0f, 454.0f),
                    out string reason),
                Is.True,
                reason);
        }

        [Test]
        public void ScreenRectConversion_CorruptedGuiClipOutsideWindow_Rejects()
        {
            Assert.That(
                OmniExternalInputBridge.IsConvertedScreenRectPlausibleForTesting(
                    new Rect(360.0f, 80.0f, 1000.0f, 790.0f),
                    new Vector2(371.0f, -24.0f),
                    new Vector2(1017.0f, 710.0f),
                    new Vector2(836.0f, 343.0f),
                    out string reason),
                Is.False);
            StringAssert.Contains("converted", reason);
        }

        [Test]
        public void CameraGuiToScreen_IncludesSceneViewCameraRectOffset()
        {
            Vector2 converted = OmniExternalInputBridge.ConvertCameraGuiToScreenForTesting(
                guiScreenOrigin: new Vector2(370.0f, 86.0f),
                cameraPanelOffset: new Vector2(0.0f, 51.0f),
                cameraGuiPosition: new Vector2(465.5f, 256.9f));

            Assert.That(converted.x, Is.EqualTo(835.5f).Within(0.001f));
            Assert.That(converted.y, Is.EqualTo(393.9f).Within(0.001f));
        }

        [Test]
        public void CapturePixel_UsesPublishedPhysicalSceneViewRectOrigin()
        {
            OmniExternalInputRequest request = CreateValidRequest();
            request.sceneViewLeft = 373;
            request.sceneViewTop = 137;
            request.screenX = 838;
            request.screenY = 443;

            Vector2Int pixel =
                OmniExternalInputBridge.ConvertRequestTargetToCapturePixelForTesting(request);

            Assert.That(pixel, Is.EqualTo(new Vector2Int(465, 306)));
        }

        [Test]
        public void BoundaryCapturePixel_ConvertsTopLeftPngToBottomLeftTexture()
        {
            Assert.That(
                InteractionStageBoundaryGpu.TryConvertCapturePixelToTextureForTesting(
                    new Vector2Int(465, 306),
                    930,
                    588,
                    out Vector2Int texturePixel),
                Is.True);
            Assert.That(texturePixel, Is.EqualTo(new Vector2Int(465, 281)));
        }

        [Test]
        public void CompletionCallbackThrows_ReleasesPendingAndPropagates()
        {
            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
                () => OmniExternalInputBridge.CompleteForTesting(
                    (_, _) => throw new InvalidOperationException("callback failure")));

            Assert.That(exception.Message, Is.EqualTo("callback failure"));
            Assert.That(OmniExternalInputBridge.IsPending, Is.False);
        }

        [Test]
        public void RequestCleanup_WhenExternalReaderDeniesDelete_DoesNotThrowAndRetriesLater()
        {
            string directory = Path.GetFullPath(Path.Combine(
                Application.dataPath,
                "..",
                "Temp",
                "OmniExternalInputBridgeTests"));
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(path, "{}");

            try
            {
                using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    Assert.That(
                        OmniExternalInputBridge.TryDeleteIfExistsForTesting(path),
                        Is.False,
                        "外部readerとのdelete sharing競合は例外ではなく有限再試行へ渡します。");
                    Assert.That(File.Exists(path), Is.True);
                }

                Assert.That(
                    OmniExternalInputBridge.TryDeleteIfExistsForTesting(path),
                    Is.True);
                Assert.That(File.Exists(path), Is.False);
            }
            finally
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }

        [Test]
        public void SceneCanvasHit_RejectsOverlayAndAcceptsCameraRectDescendant()
        {
            var root = new VisualElement();
            var cameraRect = new IMGUIContainer { name = "unity-scene-view-camera-rect" };
            var canvasChild = new VisualElement { name = "canvas-child" };
            var overlay = new VisualElement { name = "unity-overlay" };
            root.Add(cameraRect);
            cameraRect.Add(canvasChild);
            root.Add(overlay);

            Assert.That(
                OmniExternalInputBridge.IsSceneCanvasHitForTesting(
                    cameraRect, cameraRect),
                Is.True);
            Assert.That(
                OmniExternalInputBridge.IsSceneCanvasHitForTesting(
                    canvasChild, cameraRect),
                Is.True);
            Assert.That(
                OmniExternalInputBridge.IsSceneCanvasHitForTesting(
                    overlay, cameraRect),
                Is.False);
        }

        [Test]
        public void RightDragScript_ReleasesStaleClutchAndSettlesCursorBeforeMeasuredDown()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string source = File.ReadAllText(Path.Combine(
                projectRoot,
                "Tools",
                "Invoke-OmniGalaxyExternalInput.ps1"));

            int rightDrag = source.IndexOf(
                "public static Result SendRightDrag(",
                StringComparison.Ordinal);
            int settledStart = source.IndexOf(
                "TryPreparePointerAfterFocus(",
                rightDrag + 1,
                StringComparison.Ordinal);
            int measuredDown = source.IndexOf(
                "input.Union.Mouse = new MouseInput { Flags = MouseRightDown }",
                settledStart + 1,
                StringComparison.Ordinal);

            Assert.That(rightDrag, Is.GreaterThanOrEqualTo(0));
            Assert.That(settledStart, Is.GreaterThan(rightDrag));
            Assert.That(measuredDown, Is.GreaterThan(settledStart));
            StringAssert.Contains("CursorSettleRequiredStableSamples = 2", source);
            StringAssert.Contains(
                "attempt <= CursorSettleAttempts",
                source);
            StringAssert.Contains(
                "stableSamples >= CursorSettleRequiredStableSamples",
                source);
            StringAssert.Contains("int settleAttempts;", source);
            StringAssert.DoesNotContain("out int settleAttempts", source);
            StringAssert.Contains("cursor = default(Point);", source);
            StringAssert.DoesNotContain("cursor = default;", source);
        }

        [Test]
        public void LeftDragScript_SettlesCursorAndSendsCompleteButtonGesture()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string source = File.ReadAllText(Path.Combine(
                projectRoot,
                "Tools",
                "Invoke-OmniGalaxyExternalInput.ps1"));

            int leftDrag = source.IndexOf(
                "public static Result SendLeftDrag(",
                StringComparison.Ordinal);
            int settledStart = source.IndexOf(
                "TryPreparePointerAfterFocus(",
                leftDrag + 1,
                StringComparison.Ordinal);
            int measuredDown = source.IndexOf(
                "input.Union.Mouse = new MouseInput { Flags = MouseLeftDown }",
                settledStart + 1,
                StringComparison.Ordinal);
            int measuredUp = source.IndexOf(
                "input.Union.Mouse = new MouseInput { Flags = MouseLeftUp }",
                measuredDown + 1,
                StringComparison.Ordinal);

            Assert.That(leftDrag, Is.GreaterThanOrEqualTo(0));
            Assert.That(settledStart, Is.GreaterThan(leftDrag));
            Assert.That(measuredDown, Is.GreaterThan(settledStart));
            Assert.That(measuredUp, Is.GreaterThan(measuredDown));
        }

        [Test]
        public void PointerScript_RetriesOneBoundedClutchReleaseBeforeInfrastructureFailure()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string source = File.ReadAllText(Path.Combine(
                projectRoot,
                "Tools",
                "Invoke-OmniGalaxyExternalInput.ps1"));

            StringAssert.Contains("CursorReleaseAttempts = 2", source);
            StringAssert.Contains(
                "releaseAttempt <= CursorReleaseAttempts",
                source);
            StringAssert.Contains("result.CursorReleaseAttempts = releaseAttempts;", source);
            StringAssert.Contains("cursorReleaseAttempts = [int]$native.CursorReleaseAttempts", source);
            StringAssert.Contains("releaseAttempts=", source);
            StringAssert.DoesNotContain("while (true)", source);
        }

        [Test]
        public void HierarchyDoubleClickScript_SettlesCursorWithoutSendingRmbPreflight()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string source = File.ReadAllText(Path.Combine(
                projectRoot,
                "Tools",
                "Invoke-OmniGalaxyExternalInput.ps1"));

            int branchStart = source.IndexOf(
                "if (pointerInput && kind == InputKind.MouseDoubleClick)",
                StringComparison.Ordinal);
            int nextBranch = source.IndexOf(
                "else if (pointerInput)",
                branchStart + 1,
                StringComparison.Ordinal);
            Assert.That(branchStart, Is.GreaterThanOrEqualTo(0));
            Assert.That(nextBranch, Is.GreaterThan(branchStart));

            string doubleClickPreparation = source.Substring(
                branchStart,
                nextBranch - branchStart);
            StringAssert.Contains("pointerPrepared = TrySettleCursor(", doubleClickPreparation);
            StringAssert.DoesNotContain("TryPreparePointerAfterFocus(", doubleClickPreparation);
            StringAssert.DoesNotContain("MouseRightDown", doubleClickPreparation);
            StringAssert.DoesNotContain("MouseRightUp", doubleClickPreparation);
        }

        [Test]
        public void ExternalResponsePolling_ConsumesMatchingResponseBeforeElapsedDeadline()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string source = File.ReadAllText(Path.Combine(
                projectRoot,
                "Assets",
                "Omni",
                "Editor",
                "Diagnostics",
                "OmniExternalInputBridge.cs"));
            int pump = source.IndexOf(
                "internal static bool PumpPendingResponse()",
                StringComparison.Ordinal);
            Assert.That(pump, Is.GreaterThanOrEqualTo(0));
            int responseExists = source.IndexOf(
                "File.Exists(ResponsePath)",
                pump,
                StringComparison.Ordinal);
            int validResponse = source.IndexOf(
                "Complete(response.succeeded, evidence)",
                responseExists,
                StringComparison.Ordinal);
            int deadline = source.IndexOf(
                "EditorApplication.timeSinceStartup >= s_Deadline",
                pump,
                StringComparison.Ordinal);

            Assert.That(responseExists, Is.GreaterThan(pump));
            Assert.That(validResponse, Is.GreaterThan(responseExists));
            Assert.That(deadline, Is.GreaterThan(validResponse));
        }

        [Test]
        public void ExternalResponsePolling_DoesNotTimeoutBeforeRequestPublication()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string source = File.ReadAllText(Path.Combine(
                projectRoot,
                "Assets",
                "Omni",
                "Editor",
                "Diagnostics",
                "OmniExternalInputBridge.cs"));
            int pump = source.IndexOf(
                "internal static bool PumpPendingResponse()",
                StringComparison.Ordinal);
            int publicationGuard = source.IndexOf(
                "if (s_WaitingForScreenRect)",
                pump,
                StringComparison.Ordinal);
            int deadline = source.IndexOf(
                "EditorApplication.timeSinceStartup >= s_Deadline",
                pump,
                StringComparison.Ordinal);

            Assert.That(pump, Is.GreaterThanOrEqualTo(0));
            Assert.That(publicationGuard, Is.GreaterThan(pump));
            Assert.That(deadline, Is.GreaterThan(publicationGuard));
        }

        [Test]
        public void ExternalInputOwners_PumpPublishedResponseBeforeOverallTimeout()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            AssertOwnerPumpsBeforeDeadline(
                projectRoot,
                "InteractionStageSpaceLookGpu.cs",
                "private static void Tick()",
                "EditorApplication.timeSinceStartup >= s_Deadline");
            AssertOwnerPumpsBeforeDeadline(
                projectRoot,
                "InteractionStageFocusGpu.cs",
                "private static void Watchdog()",
                "EditorApplication.timeSinceStartup < s_Deadline");
            AssertOwnerPumpsBeforeDeadline(
                projectRoot,
                "InteractionStageBoundaryGpu.cs",
                "private static void Tick()",
                "EditorApplication.timeSinceStartup > s_Deadline");
            AssertOwnerPumpsBeforeDeadline(
                projectRoot,
                "GalaxyWheelGpu.cs",
                "private static void Watchdog()",
                "EditorApplication.timeSinceStartup < s_Deadline");
        }

        [Test]
        public void RightDragScript_PacesThreeMeaningfulSegmentsForSlowSceneView()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string source = File.ReadAllText(Path.Combine(
                projectRoot,
                "Tools",
                "Invoke-OmniGalaxyExternalInput.ps1"));

            // 重いBRG Sceneでも全moveが1つへ潰れない間隔を設けます。同時に1 segmentだけ
            // 配送されてもU-08の5度以上を満たせるよう、120pxを3回へ分けます。
            StringAssert.Contains("RightDragMoveSteps = 3", source);
            StringAssert.Contains("RightDragMoveDelayMilliseconds = 1000", source);
            StringAssert.Contains(
                ": RightDragMoveDelayMilliseconds);",
                source);
            StringAssert.Contains(
                "RightDragHeldKeyMoveDelayMilliseconds = 500",
                source);
            StringAssert.Contains(
                "RightDragPreFirstMoveDelayMilliseconds = 250",
                source);
            StringAssert.Contains(
                "RightDragPreMouseUpDelayMilliseconds = 1000",
                source);
            StringAssert.Contains(
                "bool synchronizeDragObservation = traverseOutsideAndReturn;",
                source);
            StringAssert.Contains(
                "if (observeThisMove)",
                source);
            StringAssert.Contains(
                "synchronizeDragObservation || observationStep == 1",
                source);
            StringAssert.DoesNotContain("Thread.Sleep(25);", source);
        }

        [Test]
        public void SceneMenuShortcut_InstalledUnitySupportsIndividualMenuReset()
        {
            Assert.That(OmniSceneMenuShortcut.IsSupported, Is.True);
        }
        [Test]
        public void SceneMenuShortcut_DoesNotResetUnityMouseShortcutGraph()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string shortcutSource = File.ReadAllText(Path.Combine(
                projectRoot,
                "Assets",
                "Omni",
                "Editor",
                "SceneViewNavigation",
                "OmniSceneMenuShortcut.cs"));
            string lookSource = File.ReadAllText(Path.Combine(
                projectRoot,
                "Assets",
                "Omni",
                "Editor",
                "SceneViewNavigation",
                "OmniSpaceLookDriver.cs"));

            StringAssert.DoesNotContain("ResetMouseShortcuts", shortcutSource);
            StringAssert.DoesNotContain("ReleasePendingCandidates", shortcutSource);
            StringAssert.DoesNotContain("ReleasePendingCandidates", lookSource);
            StringAssert.Contains("ResetActiveMouseActionEntry", shortcutSource);
            StringAssert.Contains("Scene View/Menu", shortcutSource);
        }
        [Test]
        public void RightDragScript_PressesAndReleasesRequestedKeyBeforeMouseDrag()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string source = File.ReadAllText(Path.Combine(
                projectRoot,
                "Tools",
                "Invoke-OmniGalaxyExternalInput.ps1"));
            int rightDrag = source.IndexOf(
                "public static Result SendRightDrag(",
                StringComparison.Ordinal);
            int mouseDown = source.IndexOf(
                "Flags = MouseRightDown",
                rightDrag,
                StringComparison.Ordinal);
            int keyDown = source.IndexOf(
                "VirtualKey = checked((ushort)preDragVirtualKey)",
                mouseDown,
                StringComparison.Ordinal);
            int keyUp = source.IndexOf(
                "Flags = KeyUp",
                keyDown,
                StringComparison.Ordinal);
            int mouseMove = source.IndexOf(
                "Flags = MouseMove",
                keyUp,
                StringComparison.Ordinal);
            int mouseUp = source.IndexOf(
                "Flags = MouseRightUp",
                mouseMove,
                StringComparison.Ordinal);

            Assert.That(rightDrag, Is.GreaterThanOrEqualTo(0));
            Assert.That(mouseDown, Is.GreaterThan(rightDrag));
            Assert.That(keyDown, Is.GreaterThan(mouseDown));
            Assert.That(keyUp, Is.GreaterThan(keyDown));
            Assert.That(mouseMove, Is.GreaterThan(keyUp));
            Assert.That(mouseUp, Is.GreaterThan(mouseMove));
            StringAssert.Contains("RightDragPreDragKeyHoldMilliseconds = 400", source);
            StringAssert.Contains("RightDragWithPreDragKeyExpectedInputCount", source);
            StringAssert.Contains(
                "if (preDragVirtualKey != 0)",
                source);
            StringAssert.DoesNotContain("accepted += cleanupKeyUpAccepted", source);
        }

        [Test]
        public void RightDragScript_HoldsKeyThroughDragAndReleasesBothDevicesInFinally()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string source = File.ReadAllText(Path.Combine(
                projectRoot,
                "Tools",
                "Invoke-OmniGalaxyExternalInput.ps1"));

            StringAssert.Contains("bool holdVirtualKeyDuringDrag", source);
            StringAssert.Contains("bool releaseMouseBeforeKey", source);
            StringAssert.Contains(
                "if (holdVirtualKeyDuringDrag && releaseMouseBeforeKey)",
                source);
            StringAssert.Contains(
                "if (preDragVirtualKey != 0 && holdVirtualKeyDuringDrag)",
                source);
            StringAssert.Contains(
                "Always release both devices after a partial or failed test gesture.",
                source);
            StringAssert.Contains("if (keyDownSent && !keyUpSent)", source);
            StringAssert.Contains("if (rightDownSent && !rightUpSent)", source);
            StringAssert.Contains("ActivateUnityWindow(main);", source);
            StringAssert.Contains("System.Threading.Thread.Sleep(500);", source);
            StringAssert.Contains(
                "foreground != main && foreground != IntPtr.Zero",
                source);
        }
        [Test]
        public void U08Acceptance_ExercisesForwardThenLookInThreeAcceptanceScenes()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string source = File.ReadAllText(Path.Combine(
                projectRoot,
                "Tools",
                "Invoke-OmniGalaxyU08Acceptance.ps1"));
            int scenarioCount = 0;
            int searchIndex = 0;
            const string scenario = "'upright-horizontal-w'";
            while ((searchIndex = source.IndexOf(
                       scenario,
                       searchIndex,
                       StringComparison.Ordinal)) >= 0)
            {
                scenarioCount++;
                searchIndex += scenario.Length;
            }

            Assert.That(
                scenarioCount,
                Is.EqualTo(3),
                "S00、CameraCombinationVerification、Galaxyの3段階に必要です。");
            StringAssert.Contains("scene = 'CameraCombinationVerification'", source);
            StringAssert.Contains("setupCommands = @('scene-brg-legacy')", source);
        }

        private static void AssertOwnerPumpsBeforeDeadline(
            string projectRoot,
            string fileName,
            string ownerMethod,
            string deadlineExpression)
        {
            string source = File.ReadAllText(Path.Combine(
                projectRoot,
                "Assets",
                "Omni",
                "Editor",
                "Diagnostics",
                fileName));
            int owner = source.IndexOf(ownerMethod, StringComparison.Ordinal);
            int pump = source.IndexOf(
                "OmniExternalInputBridge.PumpPendingResponse()",
                owner,
                StringComparison.Ordinal);
            int deadline = source.IndexOf(
                deadlineExpression,
                owner,
                StringComparison.Ordinal);

            Assert.That(owner, Is.GreaterThanOrEqualTo(0), fileName);
            Assert.That(pump, Is.GreaterThan(owner), fileName);
            Assert.That(deadline, Is.GreaterThan(pump), fileName);
        }

        [Test]
        public void PointerScript_UsesSharedPostFocusPreparationWithHierarchyException()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string source = File.ReadAllText(Path.Combine(
                projectRoot,
                "Tools",
                "Invoke-OmniGalaxyExternalInput.ps1"));
            int callAndDeclarationCount = 0;
            int searchIndex = 0;
            const string sharedPreparation = "TryPreparePointerAfterFocus(";
            while ((searchIndex = source.IndexOf(
                       sharedPreparation,
                       searchIndex,
                       StringComparison.Ordinal)) >= 0)
            {
                callAndDeclarationCount++;
                searchIndex += sharedPreparation.Length;
            }

            Assert.That(
                callAndDeclarationCount,
                Is.EqualTo(5),
                "通常ポインター入力、RMB/LMB/MMB drag、共通メソッド宣言の5箇所が必要です。" +
                "Hierarchy double-clickはRMB解放を通りません。");
            StringAssert.Contains(
                "preflightRelease.Union.Mouse = new MouseInput { Flags = MouseRightUp }",
                source);
            StringAssert.Contains("TrySettleCursor(", source);
        }

        [Test]
        public void PointerScript_MouseUpReleasesWithoutRepositionOrRefocus()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string source = File.ReadAllText(Path.Combine(
                projectRoot,
                "Tools",
                "Invoke-OmniGalaxyExternalInput.ps1"));
            int sendStart = source.IndexOf(
                "public static Result Send(",
                StringComparison.Ordinal);
            int mouseUpBranch = source.IndexOf(
                "if (kind == InputKind.MouseUp)",
                sendStart + 1,
                StringComparison.Ordinal);
            int activate = source.IndexOf(
                "ActivateUnityWindow(main);",
                sendStart + 1,
                StringComparison.Ordinal);

            Assert.That(sendStart, Is.GreaterThanOrEqualTo(0));
            Assert.That(mouseUpBranch, Is.GreaterThan(sendStart));
            Assert.That(activate, Is.GreaterThan(mouseUpBranch));
            StringAssert.Contains("SendMouseUpWithoutReposition(", source);
        }

        [Test]
        public void KeyboardScript_PositionsCursorOverRequestedUnityChildBeforeShortcutInput()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string source = File.ReadAllText(Path.Combine(
                    projectRoot,
                    "Tools",
                    "Invoke-OmniGalaxyExternalInput.ps1"))
                .Replace("\r\n", "\n");
            int sendStart = source.IndexOf(
                "public static Result Send(",
                StringComparison.Ordinal);
            int cursorPosition = source.IndexOf(
                "if (!SetCursorPos(x, y))",
                sendStart,
                StringComparison.Ordinal);
            int targetWindowLookup = source.IndexOf(
                "IntPtr atPoint = WindowFromPoint(targetPoint);",
                cursorPosition,
                StringComparison.Ordinal);

            Assert.That(sendStart, Is.GreaterThanOrEqualTo(0));
            Assert.That(cursorPosition, Is.GreaterThan(sendStart));
            Assert.That(targetWindowLookup, Is.GreaterThan(cursorPosition));
            StringAssert.Contains(
                "Scene View shortcuts use the window under the physical cursor",
                source.Substring(sendStart, targetWindowLookup - sendStart));
            StringAssert.Contains(
                "Point targetPoint = new Point { X = x, Y = y };",
                source.Substring(sendStart, targetWindowLookup - sendStart));
        }

        private static OmniExternalInputRequest CreateValidRequest()
        {
            return new OmniExternalInputRequest
            {
                protocolVersion = OmniExternalInputBridge.ProtocolVersion,
                requestId = "0123456789abcdef0123456789abcdef",
                processId = 1234,
                mainWindowHandle = 5678,
                sceneViewLeft = 100,
                sceneViewTop = 200,
                sceneViewRight = 900,
                sceneViewBottom = 800,
                screenX = 500,
                screenY = 400,
                screenEndX = 620,
                screenEndY = 430,
                kind = OmniExternalInputKind.MouseDown.ToString(),
            };
        }
    }
}
