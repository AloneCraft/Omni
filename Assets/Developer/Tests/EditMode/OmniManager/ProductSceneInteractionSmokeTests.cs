#if UNITY_EDITOR
using NUnit.Framework;
using Omni.Editor.Diagnostics;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    public sealed class ProductSceneInteractionSmokeTests
    {
        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator CameraLifecycle_RecreatesOwnedCameraAndPreservesOtherViews()
        {
            var owned = ScriptableObject.CreateInstance<UnityEditor.SceneView>();
            var other = ScriptableObject.CreateInstance<UnityEditor.SceneView>();
            try
            {
                owned.Show();
                other.Show();
                string id = owned.GetEntityId().ToString();
                Camera prior = owned.camera;
                Camera unrelated = other.camera;
                Assert.That(SceneViewInputLifecycleProbe.RecreateOwnedCamera(other, id), Is.False);
                Assert.That(other.camera, Is.SameAs(unrelated));
                Assert.That(SceneViewInputLifecycleProbe.RecreateOwnedCamera(owned, id), Is.True);
                Assert.That(prior == null, Is.True, "Scene View itself must release its old Camera.");
                Assert.That(owned.GetEntityId().ToString(), Is.EqualTo(id));
                for (int frame = 0; frame < 3; frame++)
                {
                    owned.Repaint();
                    other.Repaint();
                    yield return null;
                    Assert.That(owned != null && owned.camera != null, Is.True);
                    Assert.That(other.camera, Is.SameAs(unrelated));
                }
            }
            finally
            {
                if (owned != null) owned.Close();
                if (other != null) other.Close();
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ProjectionFixture_SynchronizesCameraBeforeReadingDistance(bool orthographic)
        {
            var view = ScriptableObject.CreateInstance<UnityEditor.SceneView>();
            try
            {
                view.camera.orthographic = !orthographic;
                ProductSceneInteractionSmoke.SetViewFixture(view, Vector3.zero, Quaternion.identity, 50f, orthographic);
                Assert.That(view.orthographic, Is.EqualTo(orthographic));
                Assert.That(view.camera.orthographic, Is.EqualTo(orthographic));
                Assert.That(float.IsFinite(view.cameraDistance), Is.True);
                Assert.That(view.cameraDistance, Is.GreaterThan(0f).And.LessThan(1000f));
                if (orthographic) Assert.That(view.cameraDistance, Is.EqualTo(100f));
            }
            finally { Object.DestroyImmediate(view); } // Never shown; no window host exists.
        }

        [Test]
        public void RestorationFailure_StillClosesOwnedViewAndRunsRemainingCleanup()
        {
            var actions = new System.Collections.Generic.List<string>();
            var owned = ScriptableObject.CreateInstance<UnityEditor.SceneView>();
            owned.Show();
            string id = owned.GetEntityId().ToString();
            try
            {
            string failure = ProductSceneInteractionSmoke.RunCleanupActionsForTesting(
                () => { actions.Add("restore"); throw new System.InvalidOperationException("injected restoration failure"); },
                () => { actions.Add("close-owned-view"); ProductSceneInteractionSmoke.CloseOwnedViewForTesting(owned, id); },
                () => actions.Add("restore-selection"),
                () => actions.Add("unsubscribe"));
            CollectionAssert.AreEqual(new[] { "restore", "close-owned-view", "restore-selection", "unsubscribe" }, actions);
            StringAssert.Contains("injected restoration failure", failure);
            Assert.That(owned == null, Is.True, "A failed restore must not leave the shown test window behind.");
            }
            finally { if (owned != null) owned.Close(); }
        }

        [Test]
        public void OwnedViewClose_RejectsAnotherViewAndLeavesItsCameraAlive()
        {
            var owned = ScriptableObject.CreateInstance<UnityEditor.SceneView>();
            var existing = ScriptableObject.CreateInstance<UnityEditor.SceneView>();
            try
            {
                // Close is the window-owner API; hidden ScriptableObjects have no host to close.
                owned.Show();
                existing.Show();
                string id = owned.GetEntityId().ToString();
                ProductSceneInteractionSmoke.CloseOwnedViewForTesting(existing, id);
                Assert.That(existing != null && existing.camera != null, Is.True);
                ProductSceneInteractionSmoke.CloseOwnedViewForTesting(owned, id);
                Assert.That(owned == null, Is.True);
                Assert.That(existing != null && existing.camera != null, Is.True);
                ProductSceneInteractionSmoke.CloseOwnedViewForTesting(owned, id);
            }
            finally
            {
                if (owned != null) owned.Close();
                if (existing != null) existing.Close();
            }
        }

        [TestCase(0f)]
        [TestCase(-120f)]
        [TestCase(float.NaN)]
        public void CanvasPathSearch_RejectsInvalidDragDistance(float distance)
        {
            Assert.That(ProductSceneInteractionSmoke.TryFindCanvasHorizontalPathForTesting(
                new Vector2(1000, 800), distance, _ => true, out _, out _), Is.False);
        }

        [TestCase(false, true, true, false, false)]
        [TestCase(true, false, true, false, false)]
        [TestCase(true, true, true, false, true)]
        [TestCase(true, true, false, false, false)]
        [TestCase(true, true, false, true, true)]
        public void EyeAcceptance_RequiresAvailableRawValues(
            bool start, bool end, bool same, bool travel, bool expected)
        {
            Assert.That(ProductSceneInteractionSmoke.HasValidEyeEvidenceForTesting(
                start, end, same, travel), Is.EqualTo(expected));
        }

        [Test]
        public void RenderingErrors_WorkerThreadsRetainCountsAndFirstEvidence()
        {
            var capture = new RenderingErrorCapture();
            System.Threading.Tasks.Parallel.For(0, 100, _ =>
            {
                capture.Observe("Screen position out of view frustum (sample)", "frustum-stack", LogType.Error);
                capture.Observe("Assertion failed on expression: 'IsFinite(distanceForSort)'", "sort-stack", LogType.Assert);
                capture.Observe("Assertion failed on expression: 'IsFinite(distanceAlongView)'", "view-stack", LogType.Assert);
            });
            var snapshot = capture.Read();
            Assert.That(snapshot.frustum, Is.EqualTo(100));
            Assert.That(snapshot.distanceForSort, Is.EqualTo(100));
            Assert.That(snapshot.distanceAlongView, Is.EqualTo(100));
            Assert.That(snapshot.firstStacks[0], Is.EqualTo("frustum-stack"));
            Assert.That(snapshot.firstStacks[1], Is.EqualTo("sort-stack"));
            Assert.That(snapshot.firstStacks[2], Is.EqualTo("view-stack"));
            capture.Observe("Assertion failed on expression: 'IsFinite(distanceForSort)'", "later", LogType.Assert);
            Assert.That(snapshot.distanceForSort, Is.EqualTo(100), "判定snapshotを後続ログで書き換えてはいけません。");
            Assert.That(capture.Read().distanceForSort, Is.EqualTo(101));
            Assert.That(capture.Read().firstStacks[1], Is.EqualTo("sort-stack"));
        }

        [TestCase(0f, 1f, true)]
        [TestCase(10f, 1f, false)]
        [TestCase(0f, 0f, false)]
        [TestCase(0f, -1f, false)]
        [TestCase(0f, float.NaN, false)]
        public void FlightEvidence_RejectsRotationOnlyDriftAndWrongDirection(float rotationDegrees, float forward, bool expected)
        {
            var rotation = Quaternion.AngleAxis(rotationDegrees, Vector3.up);
            Assert.That(ProductSceneInteractionSmoke.IsForwardFlightEvidenceForTesting(
                Quaternion.identity, rotation, Vector3.forward * forward, out _), Is.EqualTo(expected));
        }

        [TestCase(true, true, true, 3, true)]
        [TestCase(false, true, true, 3, false)]
        [TestCase(true, false, true, 3, false)]
        [TestCase(true, true, false, 3, false)]
        [TestCase(true, true, true, 2, false)]
        public void InputAcceptance_RequiresBridgeDownThreeDragsAndUp(
            bool bridge, bool down, bool up, int drags, bool expected)
        {
            Assert.That(ProductSceneInteractionSmoke.HasCompleteInputEvidenceForTesting(
                bridge, down, up, drags), Is.EqualTo(expected));
        }

        [TestCase("Assertion failed on expression: 'IsFinite(distanceForSort)'")]
        [TestCase("Assertion failed on expression: 'IsFinite(distanceAlongView)'")]
        public void RenderingError_SortAssertion_IsDetected(string message)
        {
            Assert.That(
                ProductSceneInteractionSmoke.IsTargetFrustumErrorForTesting(
                    message, LogType.Assert),
                Is.True, "描画ソートassertionも実入力受入を失敗にする必要があります。");
        }

        [Test]
        public void HorizontalLookDominance_PureYaw_Passes()
        {
            Quaternion start = Quaternion.Euler(23.0f, 47.0f, 11.0f);
            Quaternion actual = Quaternion.AngleAxis(8.0f, start * Vector3.up) * start;

            Assert.That(
                ProductSceneInteractionSmoke.IsHorizontalLookDominantForTesting(
                    start, actual, out string diagnostic),
                Is.True,
                diagnostic);
        }

        [Test]
        public void HorizontalLookDominance_PurePitch_Fails()
        {
            Quaternion start = Quaternion.Euler(23.0f, 47.0f, 11.0f);
            Quaternion actual = Quaternion.AngleAxis(8.0f, start * Vector3.right) * start;

            Assert.That(
                ProductSceneInteractionSmoke.IsHorizontalLookDominantForTesting(
                    start, actual, out string diagnostic),
                Is.False,
                diagnostic);
        }

        [Test]
        public void RenderingErrors_CameraLifetimeAndFlyShortcutAreClassified()
        {
            var capture = new RenderingErrorCapture();
            capture.Observe(
                "MissingReferenceException: The object of type 'UnityEngine.Camera' has been destroyed but you are still trying to access it.",
                "UnityEditor.SceneOrientationGizmo.SetupCamera", LogType.Exception);
            capture.Observe(
                "NullReferenceException: Object reference not set to an instance of an object",
                "UnityEditor.SceneViewMotion.SetInputVector", LogType.Exception);
            capture.Observe("ordinary error", "ordinary-stack", LogType.Error);

            RenderingErrorCapture.Snapshot snapshot = capture.Read();
            Assert.That(snapshot.destroyedSceneViewCamera, Is.EqualTo(1));
            Assert.That(snapshot.sceneViewMotionSetInputVector, Is.EqualTo(1));
            Assert.That(snapshot.otherErrorAssertOrException, Is.EqualTo(1));
            Assert.That(snapshot.Total, Is.EqualTo(3));
        }

        [Test]
        public void CanvasPathSearch_SkipsBlockedFixedStartAndKeepsEverySegmentInside()
        {
            var inspected = new System.Collections.Generic.List<Vector2>();
            bool found = ProductSceneInteractionSmoke.TryFindCanvasHorizontalPathForTesting(
                new Vector2(1000.0f, 800.0f), 120.0f,
                point =>
                {
                    inspected.Add(point);
                    return point.x >= 300.0f && point.x < 600.0f;
                },
                out Vector2 start, out Vector2 end);

            Assert.That(found, Is.True);
            Assert.That(start.x, Is.GreaterThanOrEqualTo(300.0f));
            Assert.That(start.x, Is.LessThan(600.0f));
            Assert.That(end.x, Is.LessThan(600.0f));
            Assert.That(inspected.Count, Is.GreaterThan(8));
        }

        [Test]
        public void TargetFrustumError_RequiresErrorTypeAndExactPrefix()
        {
            Assert.That(
                ProductSceneInteractionSmoke.IsTargetFrustumErrorForTesting(
                    "Screen position out of view frustum (screen pos 0, 0, 1000000)",
                    LogType.Error),
                Is.True);
            Assert.That(
                ProductSceneInteractionSmoke.IsTargetFrustumErrorForTesting(
                    "[Omni] Screen position out of view frustum", LogType.Error),
                Is.False);
            Assert.That(
                ProductSceneInteractionSmoke.IsTargetFrustumErrorForTesting(
                    "Screen position out of view frustum", LogType.Warning),
                Is.False);
        }
    }
}
#endif
