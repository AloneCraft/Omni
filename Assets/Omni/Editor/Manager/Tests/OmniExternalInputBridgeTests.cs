using System;
using System.IO;
using NUnit.Framework;
using Omni.Editor.Diagnostics;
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
        public void ValidateRequest_RightDragEndOutsideSceneView_RejectsRequest()
        {
            OmniExternalInputRequest request = CreateValidRequest();
            request.kind = OmniExternalInputKind.MouseRightDrag.ToString();
            request.screenEndY = request.sceneViewBottom;

            Assert.That(
                OmniExternalInputBridge.ValidateRequestForTesting(request, out string reason),
                Is.False);
            StringAssert.Contains("drag end", reason);
        }

        [TestCase((int)OmniExternalInputKind.MouseDown, 0, 0, true)]
        [TestCase((int)OmniExternalInputKind.MouseUp, 0, 0, true)]
        [TestCase((int)OmniExternalInputKind.MouseClick, 0, 0, true)]
        [TestCase((int)OmniExternalInputKind.MouseMove, 0, 0, true)]
        [TestCase((int)OmniExternalInputKind.MouseRightDrag, 0, 0, true)]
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
        public void PointerScript_UsesSharedPostFocusClutchReleaseAndCursorSettle()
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
                Is.EqualTo(3),
                "通常ポインター入力、RMB drag、共通メソッド宣言の3箇所が必要です。");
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
