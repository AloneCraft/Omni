using System.Collections;
using NUnit.Framework;
using Omni.Editor.Diagnostics;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.State;
using Omni.Logical;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Quaternion = UnityEngine.Quaternion;
using Vector2 = UnityEngine.Vector2;
using Vector3 = UnityEngine.Vector3;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>Scene View の RMB Look と pivot Orbit を投影に依存しない別契約として検証します。</summary>
    public sealed class SceneViewRotationContractTests
    {
        [UnityTest]
        public IEnumerator PerspectiveOrigin_LookKeepsEyeAndOrbitMovesEye() => Verify(false, false);

        [UnityTest]
        public IEnumerator OrthographicOrigin_LookKeepsEyeAndOrbitMovesEye() => Verify(true, false);

        [UnityTest]
        public IEnumerator PerspectiveHuge_LookKeepsEyeAndOrbitMovesEye() => Verify(false, true);

        [UnityTest]
        public IEnumerator OrthographicHuge_LookKeepsEyeAndOrbitMovesEye() => Verify(true, true);

        private static IEnumerator Verify(bool orthographic, bool huge)
        {
            var view = ScriptableObject.CreateInstance<SceneView>();
            EditorWindow previousFocus = EditorWindow.focusedWindow;
            try
            {
                view.titleContent = new GUIContent("Omni rotation contract fixture");
                view.position = new Rect(400, 100, 800, 600);
                view.Show();
                view.in2DMode = false;
                view.isRotationLocked = false;
                ProductSceneInteractionSmoke.SetViewFixture(
                    view, Vector3.zero, Quaternion.Euler(12, 25, 6), 50, orthographic);
                var state = OmniViewStateRegistry.GetOrCreate(view);
                state.WarpCameraOverride = null;
                OmniSceneNavigationGestureRouter.SetNavigatorGateVisibleWithoutPersisting(view, true);
                Assert.That(SceneViewViewportController.TrySetOverlayHiddenPreservingCoordinates(view, false), Is.True);
                Assert.That(Position3.TryFromFloat3(huge
                    ? new Unity.Mathematics.float3(130000000, -4440000, 42400000)
                    : new Unity.Mathematics.float3(0, 0, -100), out var requestedEye), Is.True);
                Assert.That(SceneViewViewportController.TryMoveCamera(view, requestedEye, view.rotation), Is.True);
                for (int frame = 0; frame < 3; frame++)
                {
                    view.Repaint();
                    yield return null;
                }

                Assert.That(view.camera.orthographic, Is.EqualTo(orthographic));
                Assert.That(SceneViewViewportController.TryGetCameraPosition(view, out var eyeBefore), Is.True);
                Quaternion rotationBefore = view.rotation;
                float sizeBefore = view.size;
                float distanceBefore = view.cameraDistance;
                OmniSpaceLookDriver.ResetDiagnosticsForTesting(view);
                var canvas = view.rootVisualElement.Q<IMGUIContainer>("unity-scene-view-camera-rect");
                Assert.That(canvas, Is.Not.Null);
                Assert.That(
                    ProductSceneInteractionSmoke.TryFindCanvasHorizontalPathForTesting(
                        canvas.contentRect.size,
                        60f,
                        candidate => OmniExternalInputBridge.IsCameraGuiPointOnSceneCanvas(
                            view, candidate, out string _),
                        out Vector2 localStart,
                        out Vector2 localEnd),
                    Is.True,
                    "Navigator OverlayやToolbarを避けたScene canvas上のRMB経路が必要です。");
                Vector2 point = canvas.LocalToWorld(localStart);
                Vector2 end = canvas.LocalToWorld(localEnd);
                Vector2 dragDelta = (end - point) / 3f;
                // Editor 結合テストのイベント配送。実 OS 入力の受入は別の smoke で行います。
                Send(view, EventType.MouseDown, point, Vector2.zero);
                for (int drag = 1; drag <= 3; drag++)
                {
                    Send(view, EventType.MouseDrag, point + dragDelta * drag, dragDelta);
                }
                Send(view, EventType.MouseUp, end, Vector2.zero);
                for (int frame = 0; frame < 3; frame++)
                {
                    view.Repaint();
                    yield return null;
                }

                Assert.That(OmniSpaceLookDriver.TryGetLastDiagnostics(view, out var look), Is.True);
                Assert.That(look.Completed, Is.True, look.Diagnostic);
                Assert.That(look.AppliedDragEventCount, Is.GreaterThanOrEqualTo(3), look.Diagnostic);
                Assert.That(SceneViewViewportController.TryGetCameraPosition(view, out var lookEye), Is.True);
                Assert.That(lookEye, Is.EqualTo(eyeBefore), "RMB alone must preserve the raw Logical eye in both projections.");
                Assert.That(Quaternion.Angle(rotationBefore, view.rotation), Is.GreaterThan(0.1f));
                Assert.That(view.size, Is.EqualTo(sizeBefore));
                Assert.That(view.cameraDistance, Is.EqualTo(distanceBefore));

                // Orbit の位置更新を RMB の eye 固定へ巻き込まないことをコア境界でも検証します。
                Assert.That(SceneViewViewportController.TryGetViewportStateSnapshot(view, out var beforeOrbit), Is.True);
                Vector3 physicalEye = view.camera.transform.position;
                Quaternion orbitStart = view.rotation;
                Quaternion orbitEnd = orbitStart * Quaternion.Euler(0, 25, 0);
                Assert.That(SceneViewViewportController.TryApplyTrackballOrbitAroundTarget(
                    view, TrackballOrbitTargetMode.PivotFallback, beforeOrbit.FocusPivot,
                    lookEye, orbitStart, distanceBefore, orbitEnd), Is.True);
                // GUI入力ではなくコア境界を直接駆動するfixtureなので、成功した置換だけを
                // 次のRepaintに対する比較基準から外します。違反ラッチ自体は消しません。
                OmniInvariantMonitor.NotifyCameraDiscontinuity(
                    view, "Rotation contract fixture direct orbit");
                for (int frame = 0; frame < 3; frame++)
                {
                    view.Repaint();
                    yield return null;
                }
                Assert.That(SceneViewViewportController.TryGetViewportStateSnapshot(view, out var afterOrbit), Is.True);
                Assert.That(SceneViewViewportController.TryGetCameraPosition(view, out var orbitEye), Is.True);
                Assert.That(orbitEye, Is.Not.EqualTo(lookEye), "Orbit must move Logical eye.");
                Assert.That(afterOrbit.FocusPivot, Is.EqualTo(beforeOrbit.FocusPivot), "Orbit keeps its focus pivot.");
                Assert.That(view.camera.transform.position, Is.Not.EqualTo(physicalEye), "Orbit must move the physical camera.");
                Assert.That(Quaternion.Angle(view.rotation, orbitEnd), Is.LessThan(0.001f));
                Assert.That(view.size, Is.EqualTo(sizeBefore));
                Assert.That(view.cameraDistance, Is.EqualTo(distanceBefore));
            }
            finally
            {
                if (view != null)
                {
                    view.SendEvent(new Event { type = EventType.MouseUp, button = 1 });
                    OmniSpaceLookDriver.ResetDiagnosticsForTesting(view);
                    view.Close();
                }
                if (previousFocus != null) previousFocus.Focus();
            }
        }

        private static void Send(SceneView view, EventType type, Vector2 point, Vector2 delta)
        {
            view.SendEvent(new Event { type = type, button = 1, mousePosition = point, delta = delta });
        }
    }
}
