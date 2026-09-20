using NUnit.Framework;
using Omni.Editor.Diagnostics;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    [TestFixture]
    public sealed class GalaxyAcceptanceStateContractTests
    {
        private static GalaxyAcceptanceEditorSnapshot CreateValidSnapshot()
        {
            return new GalaxyAcceptanceEditorSnapshot
            {
                activeScenePath = "Assets/Development/Tests/LegacyScenarios/Galaxy/Galaxy.unity",
                sceneViewSize = 10.0f,
                sceneViewRotation = Quaternion.identity,
                graphicsDeviceType = "Direct3D12",
                qualityName = "PC High",
            };
        }

        [Test]
        public void TryValidate_ValidCleanEditorState_Succeeds()
        {
            bool succeeded = GalaxyAcceptanceStateContract.TryValidate(
                CreateValidSnapshot(),
                out GalaxyAcceptanceFailureClass failureClass,
                out string reason);

            Assert.That(succeeded, Is.True);
            Assert.That(failureClass, Is.EqualTo(GalaxyAcceptanceFailureClass.Product));
            Assert.That(reason, Is.Empty);
        }

        [TestCase("active_scene_dirty", GalaxyAcceptanceFailureClass.RequiresExclusiveSession)]
        [TestCase("play_mode_active", GalaxyAcceptanceFailureClass.RequiresExclusiveSession)]
        [TestCase("editor_compiling", GalaxyAcceptanceFailureClass.RequiresExclusiveSession)]
        [TestCase("asset_database_updating", GalaxyAcceptanceFailureClass.RequiresExclusiveSession)]
        public void TryValidate_UnsafeEditorState_RequiresExclusiveSession(
            string fieldName,
            GalaxyAcceptanceFailureClass expected)
        {
            GalaxyAcceptanceEditorSnapshot snapshot = CreateValidSnapshot();
            switch (fieldName)
            {
                case "active_scene_dirty":
                    snapshot.activeSceneDirty = true;
                    break;
                case "play_mode_active":
                    snapshot.isPlaying = true;
                    break;
                case "editor_compiling":
                    snapshot.isCompiling = true;
                    break;
                case "asset_database_updating":
                    snapshot.isUpdating = true;
                    break;
            }

            bool succeeded = GalaxyAcceptanceStateContract.TryValidate(
                snapshot, out GalaxyAcceptanceFailureClass failureClass, out string reason);

            Assert.That(succeeded, Is.False);
            Assert.That(failureClass, Is.EqualTo(expected));
            Assert.That(reason, Is.EqualTo(fieldName));
        }

        [Test]
        public void TryValidate_MissingScene_IsInfrastructureFailure()
        {
            GalaxyAcceptanceEditorSnapshot snapshot = CreateValidSnapshot();
            snapshot.activeScenePath = string.Empty;

            bool succeeded = GalaxyAcceptanceStateContract.TryValidate(
                snapshot, out GalaxyAcceptanceFailureClass failureClass, out string reason);

            Assert.That(succeeded, Is.False);
            Assert.That(failureClass, Is.EqualTo(GalaxyAcceptanceFailureClass.Infrastructure));
            Assert.That(reason, Is.EqualTo("active_scene_missing"));
        }

        [Test]
        public void TryValidate_InvalidSceneViewSize_IsInfrastructureFailure()
        {
            GalaxyAcceptanceEditorSnapshot snapshot = CreateValidSnapshot();
            snapshot.sceneViewSize = 0.0f;

            bool succeeded = GalaxyAcceptanceStateContract.TryValidate(
                snapshot, out GalaxyAcceptanceFailureClass failureClass, out string reason);

            Assert.That(succeeded, Is.False);
            Assert.That(failureClass, Is.EqualTo(GalaxyAcceptanceFailureClass.Infrastructure));
            Assert.That(reason, Is.EqualTo("scene_view_size_invalid"));
        }

        [TestCase("direct3d12 device unavailable", GalaxyAcceptanceFailureClass.Environment)]
        [TestCase("input handshake timeout", GalaxyAcceptanceFailureClass.Infrastructure)]
        [TestCase("requires-exclusive-session: play_mode_active", GalaxyAcceptanceFailureClass.RequiresExclusiveSession)]
        [TestCase("selection outline missing", GalaxyAcceptanceFailureClass.Product)]
        public void ClassifyFailure_UsesStableWireClassification(
            string failure,
            GalaxyAcceptanceFailureClass expected)
        {
            Assert.That(
                GalaxyAcceptanceStateContract.ClassifyFailure(failure),
                Is.EqualTo(expected));
        }

        [Test]
        public void SerializeDeserialize_PreservesSnapshotContract()
        {
            GalaxyAcceptanceEditorSnapshot original = CreateValidSnapshot();
            original.selectionGlobalObjectIds = new[] { "GlobalObjectId_V1-abc" };
            original.sceneViewPivot = new Vector3(1.0f, 2.0f, 3.0f);
            original.navigatorOverlayVisible = true;
            original.hasSceneViewRadialState = true;
            original.sceneViewRadialCameraGlobalObjectId =
                "GlobalObjectId_V1-2-0123456789abcdef0123456789abcdef-123456789-0";
            original.sceneViewExploreFromSceneView = false;
            original.hasCursorPosition = true;
            original.cursorX = 120;
            original.cursorY = 240;
            original.sceneSetup = new[]
            {
                new GalaxyAcceptanceSceneSetupSnapshot
                {
                    path = original.activeScenePath,
                    isLoaded = true,
                    isActive = true,
                },
            };
            original.sceneViews = new[]
            {
                new GalaxyAcceptanceSceneViewSnapshot
                {
                    viewEntityId = 42UL,
                    pivot = original.sceneViewPivot,
                    rotation = original.sceneViewRotation,
                    size = original.sceneViewSize,
                    logicalPivotX = new ulong[] { 1UL, 2UL },
                },
            };

            string json = GalaxyAcceptanceStateContract.Serialize(original);
            GalaxyAcceptanceEditorSnapshot restored =
                GalaxyAcceptanceStateContract.Deserialize(json);

            Assert.That(restored, Is.Not.Null);
            Assert.That(restored.activeScenePath, Is.EqualTo(original.activeScenePath));
            Assert.That(restored.selectionGlobalObjectIds, Is.EqualTo(original.selectionGlobalObjectIds));
            Assert.That(restored.sceneViewPivot, Is.EqualTo(original.sceneViewPivot));
            Assert.That(restored.navigatorOverlayVisible, Is.True);
            Assert.That(restored.hasSceneViewRadialState, Is.True);
            Assert.That(
                restored.sceneViewRadialCameraGlobalObjectId,
                Is.EqualTo(original.sceneViewRadialCameraGlobalObjectId));
            Assert.That(restored.sceneViewExploreFromSceneView, Is.False);
            Assert.That(restored.cursorX, Is.EqualTo(120));
            Assert.That(restored.cursorY, Is.EqualTo(240));
            Assert.That(restored.schemaVersion, Is.EqualTo(2));
            Assert.That(restored.sceneSetup, Has.Length.EqualTo(1));
            Assert.That(restored.sceneSetup[0].isActive, Is.True);
            Assert.That(restored.sceneViews, Has.Length.EqualTo(1));
            Assert.That(restored.sceneViews[0].viewEntityId, Is.EqualTo(42UL));
            Assert.That(restored.sceneViews[0].logicalPivotX, Is.EqualTo(new ulong[] { 1UL, 2UL }));
        }

        [Test]
        public void TryValidate_DirtyAdditiveScene_RequiresExclusiveSession()
        {
            GalaxyAcceptanceEditorSnapshot snapshot = CreateValidSnapshot();
            snapshot.sceneSetup = new[]
            {
                new GalaxyAcceptanceSceneSetupSnapshot
                {
                    path = "Assets/Dirty.unity",
                    isLoaded = true,
                    isDirty = true,
                },
            };

            bool succeeded = GalaxyAcceptanceStateContract.TryValidate(
                snapshot,
                out GalaxyAcceptanceFailureClass failureClass,
                out string reason);

            Assert.That(succeeded, Is.False);
            Assert.That(
                failureClass,
                Is.EqualTo(GalaxyAcceptanceFailureClass.RequiresExclusiveSession));
            Assert.That(reason, Is.EqualTo("scene_setup_dirty:Assets/Dirty.unity"));
        }
    }
}
