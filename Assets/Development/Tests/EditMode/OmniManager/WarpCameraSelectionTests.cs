using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Omni.Editor.Overlay;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>Scene Viewごとの設定元と探索・観察モードの分離を検証します。</summary>
    [TestFixture]
    public sealed class WarpCameraSelectionTests
    {
        private readonly List<GameObject> m_Objects = new();

        [TearDown]
        public void TearDown()
        {
            for (int index = m_Objects.Count - 1; index >= 0; index--)
            {
                if (m_Objects[index] != null)
                    Object.DestroyImmediate(m_Objects[index]);
            }
            m_Objects.Clear();
        }

        [Test]
        public void NewState_HasNoSourceAndStartsInExploreMode()
        {
            var state = new OmniViewState();

            Assert.That(state.ExploreFromSceneView, Is.True);
            Assert.That(Omni.Logical.WarpCameraSelection.Resolve(state), Is.Null);
            Assert.That(state.IsRadialSceneViewActive, Is.False);
        }

        [Test]
        public void SelectedSource_SuppliesTheSameSettingsToBothModes()
        {
            (Camera camera, RadialCamera driver) = CreateCamera(
                "Settings Source", 10f, RadialMode.ThresholdLinearLog, 17f, 23f);
            var state = new OmniViewState { WarpCameraOverride = camera };

            foreach (bool explore in new[] { true, false })
            {
                state.ExploreFromSceneView = explore;
                RadialSettings settings =
                    Omni.Logical.WarpCameraSelection.ResolveEffectiveRadialCurve(state);
                Assert.That(settings.Mode, Is.EqualTo(driver.mode));
                Assert.That(settings.RadialScale, Is.EqualTo(driver.EffectiveRadialScale));
                Assert.That(settings.LinearRadius, Is.EqualTo(driver.linearRadius));
                Assert.That(settings.Log2ViewScale, Is.EqualTo(driver.EffectiveLog2ViewScale));
                Assert.That(settings.FarClip, Is.EqualTo(driver.EffectiveFarClip));
            }
        }

        [Test]
        public void SceneViewNear_DoesNotOverrideSelectedSourceSettings()
        {
            (Camera camera, RadialCamera driver) = CreateCamera(
                "Near Source", 10f, RadialMode.SmoothLinearLog, 17f, 23f);
            var first = new OmniViewState
            {
                WarpCameraOverride = camera,
                NearClip = Logical("0.025"),
            };
            var second = new OmniViewState
            {
                WarpCameraOverride = camera,
                NearClip = Logical("0.2"),
            };

            Assert.That(
                Omni.Logical.WarpCameraSelection.ResolveEffectiveRadialCurve(first).Log2ViewScale,
                Is.EqualTo(driver.EffectiveLog2ViewScale));
            Assert.That(
                Omni.Logical.WarpCameraSelection.ResolveEffectiveRadialCurve(second).Log2ViewScale,
                Is.EqualTo(driver.EffectiveLog2ViewScale));
        }

        [Test]
        public void DisabledGameCamera_RemainsASelectableSettingsSource()
        {
            (Camera camera, RadialCamera driver) = CreateCamera(
                "Non Rendering Source", 10f, RadialMode.SmoothLinearLog, 7f, 11f);
            camera.enabled = false;
            var state = new OmniViewState { WarpCameraOverride = camera };
            var choices = new List<string>();
            var cameras = new List<Camera>();

            Omni.Logical.WarpCameraSelection.BuildChoices(choices, cameras);

            Assert.That(Omni.Logical.WarpCameraSelection.Resolve(state), Is.SameAs(camera));
            Assert.That(Omni.Logical.WarpCameraSelection.ResolveRadialCamera(state), Is.SameAs(driver));
            Assert.That(cameras, Does.Contain(camera));
            string label = choices[cameras.IndexOf(camera)];
            StringAssert.Contains(camera.name + " — ", label);
            StringAssert.Contains(camera.gameObject.scene.name, label);
            StringAssert.DoesNotContain("/", label);
        }

        [Test]
        public void InitialSelection_UsesPriorityThenRootDistanceThenHierarchyOrder()
        {
            (Camera lowerPriorityRoot, RadialCamera lowerPriorityDriver) = CreateCamera(
                "Lower Priority Root", 1f, RadialMode.SmoothLinearLog, 7f, 11f);
            (Camera firstPreferredRoot, RadialCamera firstPreferredDriver) = CreateCamera(
                "First Preferred Root", 2f, RadialMode.SmoothLinearLog, 7f, 11f);
            (Camera secondPreferredRoot, RadialCamera secondPreferredDriver) = CreateCamera(
                "Second Preferred Root", 3f, RadialMode.SmoothLinearLog, 7f, 11f);
            (Camera preferredChild, RadialCamera preferredChildDriver) = CreateCamera(
                "Preferred Child", 4f, RadialMode.SmoothLinearLog, 7f, 11f);
            var parent = new GameObject("Priority Parent");
            m_Objects.Add(parent);
            preferredChild.transform.SetParent(parent.transform);

            lowerPriorityDriver.sceneViewSelectionPriority = 900;
            firstPreferredDriver.sceneViewSelectionPriority = 1000;
            secondPreferredDriver.sceneViewSelectionPriority = 1000;
            preferredChildDriver.sceneViewSelectionPriority = 1000;
            firstPreferredRoot.transform.SetSiblingIndex(0);
            secondPreferredRoot.transform.SetSiblingIndex(1);

            var choices = new List<string>();
            var cameras = new List<Camera>();
            Omni.Logical.WarpCameraSelection.BuildChoices(choices, cameras);

            Assert.That(cameras[1], Is.SameAs(firstPreferredRoot));
            Assert.That(cameras.IndexOf(secondPreferredRoot), Is.LessThan(cameras.IndexOf(preferredChild)));
            Assert.That(cameras.IndexOf(preferredChild), Is.LessThan(cameras.IndexOf(lowerPriorityRoot)));
        }

        [Test]
        public void InitialSelection_RunsOnceAndDoesNotChaseLaterPriorityChanges()
        {
            (Camera first, RadialCamera firstDriver) = CreateCamera(
                "Initial Winner", 1f, RadialMode.SmoothLinearLog, 7f, 11f);
            (Camera later, RadialCamera laterDriver) = CreateCamera(
                "Later Priority Winner", 2f, RadialMode.SmoothLinearLog, 7f, 11f);
            firstDriver.sceneViewSelectionPriority = 1000;
            laterDriver.sceneViewSelectionPriority = 999;
            var state = new OmniViewState();

            Assert.That(
                Omni.Logical.WarpCameraSelection.TryApplyInitialSelection(state),
                Is.True);
            Assert.That(state.WarpCameraOverride, Is.SameAs(first));

            firstDriver.sceneViewSelectionPriority = -1000;
            laterDriver.sceneViewSelectionPriority = 2000;
            Assert.That(
                Omni.Logical.WarpCameraSelection.TryApplyInitialSelection(state),
                Is.False);
            Assert.That(state.WarpCameraOverride, Is.SameAs(first));
        }

        [Test]
        public void ExplicitNoSelection_PreventsAutomaticReselection()
        {
            (Camera candidate, RadialCamera driver) = CreateCamera(
                "Available Candidate", 1f, RadialMode.SmoothLinearLog, 7f, 11f);
            driver.sceneViewSelectionPriority = int.MaxValue;
            var state = new OmniViewState { WarpCameraOverride = null };

            Assert.That(
                Omni.Logical.WarpCameraSelection.TryApplyInitialSelection(state),
                Is.False);
            Assert.That(state.WarpCameraOverride, Is.Null);
            Assert.That(candidate, Is.Not.Null);
        }

        [Test]
        public void LostSource_DoesNotSelectAnotherCameraAndPreservesMode()
        {
            (Camera camera, RadialCamera driver) = CreateCamera(
                "Lost Source", 10f, RadialMode.SmoothLinearLog, 7f, 11f);
            (Camera fallback, _) = CreateCamera(
                "Other Source", 1000f, RadialMode.SmoothLinearLog, 70f, 110f);
            var state = new OmniViewState
            {
                WarpCameraOverride = camera,
                ExploreFromSceneView = false,
            };
            driver.enabled = false;

            Assert.That(Omni.Logical.WarpCameraSelection.Resolve(state), Is.Null);
            Assert.That(Omni.Logical.WarpCameraSelection.NormalizeInvalidReference(state), Is.True);
            Assert.That(state.WarpCameraOverride, Is.Null);
            Assert.That(state.ExploreFromSceneView, Is.False);
            Assert.That(Omni.Logical.WarpCameraSelection.Resolve(state), Is.Not.SameAs(fallback));
        }

        [Test]
        public void ThreeViewStates_DoNotShareSourceOrMode()
        {
            (Camera cameraA, _) = CreateCamera(
                "Source A", 10f, RadialMode.SmoothLinearLog, 7f, 11f);
            (Camera cameraB, _) = CreateCamera(
                "Source B", 20f, RadialMode.ThresholdLinearLog, 17f, 21f);
            var first = new OmniViewState { WarpCameraOverride = cameraA, ExploreFromSceneView = true };
            var second = new OmniViewState { WarpCameraOverride = cameraA, ExploreFromSceneView = false };
            var third = new OmniViewState { WarpCameraOverride = cameraB, ExploreFromSceneView = true };

            first.ExploreFromSceneView = false;
            first.WarpCameraOverride = cameraB;

            Assert.That(second.WarpCameraOverride, Is.SameAs(cameraA));
            Assert.That(second.ExploreFromSceneView, Is.False);
            Assert.That(third.WarpCameraOverride, Is.SameAs(cameraB));
            Assert.That(third.ExploreFromSceneView, Is.True);
        }

        [Test]
        public void EffectiveCenter_UsesSceneViewOnlyForExploreAndSourceOnlyForObserve()
        {
            SceneView view = ScriptableObject.CreateInstance<SceneView>();
            (Camera source, _) = CreateCamera(
                "Center Source", 10f, RadialMode.SmoothLinearLog, 7f, 11f);
            try
            {
                Assert.That(view.camera, Is.Not.Null);
                view.camera.transform.position = new Vector3(-10f, 5f, 7f);
                source.transform.position = new Vector3(100f, 200f, 300f);
                var state = new OmniViewState
                {
                    WarpCameraOverride = source,
                    ExploreFromSceneView = true,
                };

                Assert.That(Omni.Logical.WarpCameraSelection.TryResolveEffectiveRadialCenter(
                    state, view, in Omni.Logical.SceneViewRenderContext.None, out Omni.Logical.Position3 exploreCenter),
                    Is.True);
                AssertPosition(exploreCenter, view.camera.transform.position);

                state.ExploreFromSceneView = false;
                Assert.That(Omni.Logical.WarpCameraSelection.TryResolveEffectiveRadialCenter(
                    state, view, in Omni.Logical.SceneViewRenderContext.None, out Omni.Logical.Position3 observeCenter),
                    Is.True);
                AssertPosition(observeCenter, source.transform.position);

                view.camera.transform.position += new Vector3(50f, 60f, 70f);
                Assert.That(Omni.Logical.WarpCameraSelection.TryResolveEffectiveRadialCenter(
                    state, view, in Omni.Logical.SceneViewRenderContext.None, out Omni.Logical.Position3 afterViewMove),
                    Is.True);
                AssertPosition(afterViewMove, source.transform.position);

                source.transform.position += new Vector3(3f, 4f, 5f);
                Assert.That(Omni.Logical.WarpCameraSelection.TryResolveEffectiveRadialCenter(
                    state, view, in Omni.Logical.SceneViewRenderContext.None, out Omni.Logical.Position3 afterSourceMove),
                    Is.True);
                AssertPosition(afterSourceMove, source.transform.position);
            }
            finally
            {
                Object.DestroyImmediate(view);
            }
        }

        [Test]
        public void ViewRegistry_RestoresSourceAndModeAfterTransientClear()
        {
            const string SourceScenePath =
                "Assets/Development/Tests/Functions/LogDepthVerification/LogDepthVerification.unity";
            SceneView owner = ScriptableObject.CreateInstance<SceneView>();
            Scene sourceScene = SceneManager.GetSceneByPath(SourceScenePath);
            bool openedForTest = !sourceScene.IsValid() || !sourceScene.isLoaded;
            if (openedForTest)
                sourceScene = EditorSceneManager.OpenScene(SourceScenePath, OpenSceneMode.Additive);
            try
            {
                Camera camera = sourceScene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<RadialCamera>(true))
                    .Select(driver => driver.GetComponent<Camera>())
                    .First(candidate => candidate != null);
                OmniViewState before = OmniViewStateRegistry.GetOrCreate(owner);
                before.WarpCameraOverride = camera;
                before.ExploreFromSceneView = false;

                OmniViewStateRegistry.ClearTransientStates();
                OmniViewState restored = OmniViewStateRegistry.GetOrCreate(owner);

                Assert.That(restored.WarpCameraOverride, Is.SameAs(camera));
                Assert.That(restored.ExploreFromSceneView, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(owner);
                OmniViewStateRegistry.ClearTransientStates();
                if (openedForTest && sourceScene.IsValid() && sourceScene.isLoaded)
                    EditorSceneManager.CloseScene(sourceScene, true);
            }
        }

        [Test]
        public void SceneViewAnchors_AreIndependentPerRenderingCamera()
        {
            (Camera firstOwner, RadialCamera firstSource) = CreateCamera(
                "First View", 10f, RadialMode.SmoothLinearLog, 7f, 11f);
            (Camera secondOwner, RadialCamera secondSource) = CreateCamera(
                "Second View", 20f, RadialMode.ThresholdLinearLog, 17f, 21f);
            try
            {
                RadialCamera first = RadialGlobalEditorAnchor.Update(
                    firstOwner, new Vector3(1f, 2f, 3f), 0.1f,
                    firstSource.EffectiveNearClip,
                    RadialSettings.FromDriver(firstSource));
                RadialCamera second = RadialGlobalEditorAnchor.Update(
                    secondOwner, new Vector3(4f, 5f, 6f), 0.2f,
                    secondSource.EffectiveNearClip,
                    RadialSettings.FromDriver(secondSource));

                Assert.That(first, Is.Not.SameAs(second));
                Assert.That(RadialGlobalEditorAnchor.Get(firstOwner), Is.SameAs(first));
                Assert.That(RadialGlobalEditorAnchor.Get(secondOwner), Is.SameAs(second));
                Assert.That(first.mode, Is.EqualTo(firstSource.mode));
                Assert.That(first.EffectiveNearClip, Is.EqualTo(firstSource.EffectiveNearClip));
                Assert.That(first.transform.position, Is.EqualTo(new Vector3(1f, 2f, 3f)));
                Assert.That(second.mode, Is.EqualTo(secondSource.mode));
                Assert.That(second.EffectiveNearClip, Is.EqualTo(secondSource.EffectiveNearClip));
                Assert.That(second.transform.position, Is.EqualTo(new Vector3(4f, 5f, 6f)));
            }
            finally
            {
                RadialGlobalEditorAnchor.Dispose();
            }
        }

        [Test]
        public void ThreeSceneViewCameras_KeepSourcesModesAndAnchorsAcrossDrawOrder()
        {
            SceneView firstView = ScriptableObject.CreateInstance<SceneView>();
            SceneView secondView = ScriptableObject.CreateInstance<SceneView>();
            SceneView thirdView = ScriptableObject.CreateInstance<SceneView>();
            (Camera cameraA, RadialCamera driverA) = CreateCamera(
                "Shared Source A", 10f, RadialMode.SmoothLinearLog, 7f, 11f);
            (Camera cameraB, RadialCamera driverB) = CreateCamera(
                "Source B", 20f, RadialMode.ThresholdLinearLog, 17f, 21f);
            try
            {
                firstView.camera.transform.position = new Vector3(1f, 2f, 3f);
                secondView.camera.transform.position = new Vector3(40f, 50f, 60f);
                thirdView.camera.transform.position = new Vector3(-7f, -8f, -9f);

                OmniViewState first = OmniViewStateRegistry.GetOrCreate(firstView);
                OmniViewState second = OmniViewStateRegistry.GetOrCreate(secondView);
                OmniViewState third = OmniViewStateRegistry.GetOrCreate(thirdView);
                first.OverlayHidden = false;
                second.OverlayHidden = false;
                third.OverlayHidden = false;
                first.WarpCameraOverride = cameraA;
                first.ExploreFromSceneView = true;
                second.WarpCameraOverride = cameraA;
                second.ExploreFromSceneView = false;
                third.WarpCameraOverride = cameraB;
                third.ExploreFromSceneView = true;

                // 描画順を往復させても、各Viewは自分の状態だけから解決される必要があります。
                RadialWarpSource thirdFirst =
                    RadialGlobalEditorDriver.ResolveDriverForTesting(thirdView.camera);
                RadialWarpSource secondFirst =
                    RadialGlobalEditorDriver.ResolveDriverForTesting(secondView.camera);
                RadialWarpSource firstFirst =
                    RadialGlobalEditorDriver.ResolveDriverForTesting(firstView.camera);
                RadialWarpSource secondAgain =
                    RadialGlobalEditorDriver.ResolveDriverForTesting(secondView.camera);
                RadialWarpSource thirdAgain =
                    RadialGlobalEditorDriver.ResolveDriverForTesting(thirdView.camera);

                Assert.That(firstFirst.IsSelfCentered, Is.True);
                Assert.That(firstFirst.Driver.mode, Is.EqualTo(driverA.mode));
                Assert.That(secondFirst.IsSelfCentered, Is.False);
                Assert.That(secondFirst.Driver, Is.SameAs(driverA));
                Assert.That(secondAgain.Driver, Is.SameAs(driverA));
                Assert.That(secondAgain.IsSelfCentered, Is.False);
                Assert.That(thirdFirst.IsSelfCentered, Is.True);
                Assert.That(thirdFirst.Driver.mode, Is.EqualTo(driverB.mode));
                Assert.That(thirdAgain.IsSelfCentered, Is.True);
                Assert.That(thirdAgain.Driver.mode, Is.EqualTo(driverB.mode));

                RadialCamera firstAnchor = RadialGlobalEditorAnchor.Get(firstView.camera);
                RadialCamera thirdAnchor = RadialGlobalEditorAnchor.Get(thirdView.camera);
                Assert.That(firstAnchor, Is.Not.Null);
                Assert.That(thirdAnchor, Is.Not.Null);
                Assert.That(firstAnchor, Is.Not.SameAs(thirdAnchor));
                Assert.That(firstAnchor.transform.position,
                    Is.EqualTo(firstView.camera.transform.position));
                Assert.That(thirdAnchor.transform.position,
                    Is.EqualTo(thirdView.camera.transform.position));

                firstView.camera.transform.position = new Vector3(100f, 200f, 300f);
                RadialGlobalEditorDriver.ResolveDriverForTesting(firstView.camera);
                Assert.That(firstAnchor.transform.position,
                    Is.EqualTo(firstView.camera.transform.position));
                Assert.That(second.WarpCameraOverride, Is.SameAs(cameraA));
                Assert.That(second.ExploreFromSceneView, Is.False);
                Assert.That(thirdAnchor.transform.position,
                    Is.EqualTo(thirdView.camera.transform.position));
            }
            finally
            {
                Object.DestroyImmediate(firstView);
                Object.DestroyImmediate(secondView);
                Object.DestroyImmediate(thirdView);
                OmniViewStateRegistry.PruneDestroyedOwners();
                RadialGlobalEditorAnchor.Dispose();
            }
        }

        [Test]
        public void RenderDriver_SwitchesCenterRoleWithoutMovingSourceCamera()
        {
            SceneView view = SceneView.lastActiveSceneView;
            Assert.That(view, Is.Not.Null);
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);
            Camera oldOverride = state.WarpCameraOverride;
            bool oldExplore = state.ExploreFromSceneView;
            bool oldHidden = state.OverlayHidden;
            (Camera camera, RadialCamera driver) = CreateCamera(
                "Render Source", 10f, RadialMode.ThresholdLinearLog, 17f, 23f);
            camera.enabled = false;
            Vector3 oldPosition = camera.transform.position;
            Quaternion oldRotation = camera.transform.rotation;

            try
            {
                state.OverlayHidden = false;
                state.WarpCameraOverride = camera;
                state.ExploreFromSceneView = true;

                RadialWarpSource explore =
                    RadialGlobalEditorDriver.ResolveDriverForTesting(view.camera);
                Assert.That(explore.IsSelfCentered, Is.True);
                Assert.That(explore.Driver.mode, Is.EqualTo(driver.mode));
                Assert.That(explore.Driver.EffectiveRadialScale,
                    Is.EqualTo(driver.EffectiveRadialScale));

                state.ExploreFromSceneView = false;
                RadialWarpSource observe =
                    RadialGlobalEditorDriver.ResolveDriverForTesting(view.camera);
                Assert.That(observe.IsSelfCentered, Is.False);
                Assert.That(observe.Driver, Is.SameAs(driver));

                Assert.That(camera.transform.position, Is.EqualTo(oldPosition));
                Assert.That(camera.transform.rotation, Is.EqualTo(oldRotation));
            }
            finally
            {
                state.WarpCameraOverride = oldOverride;
                state.ExploreFromSceneView = oldExplore;
                state.OverlayHidden = oldHidden;
                RadialGlobalEditorAnchor.Dispose();
            }
        }

        [Test]
        public void RenderDriver_MissingSourceReturnsStandardRendering()
        {
            SceneView view = SceneView.lastActiveSceneView;
            Assert.That(view, Is.Not.Null);
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);
            Camera oldOverride = state.WarpCameraOverride;
            bool oldExplore = state.ExploreFromSceneView;
            bool oldHidden = state.OverlayHidden;
            try
            {
                state.OverlayHidden = false;
                state.WarpCameraOverride = null;
                state.ExploreFromSceneView = true;

                RadialWarpSource source =
                    RadialGlobalEditorDriver.ResolveDriverForTesting(view.camera);

                Assert.That(source.HasDriver, Is.False);
                Assert.That(source.IsSelfCentered, Is.False);
            }
            finally
            {
                state.WarpCameraOverride = oldOverride;
                state.ExploreFromSceneView = oldExplore;
                state.OverlayHidden = oldHidden;
            }
        }

        [Test]
        public void Status_DescribesExploreObserveAndStandardModes()
        {
            (Camera camera, _) = CreateCamera(
                "Status Source", 10f, RadialMode.SmoothLinearLog, 7f, 11f);
            var state = new OmniViewState { WarpCameraOverride = camera, ExploreFromSceneView = true };

            StringAssert.Contains("Scene View", OmniSceneOverlay.BuildRadialStatusText(state, camera));
            state.ExploreFromSceneView = false;
            StringAssert.Contains(camera.name, OmniSceneOverlay.BuildRadialStatusText(state, camera));
            Assert.That(
                OmniSceneOverlay.BuildRadialStatusText(state, null),
                Is.EqualTo(Omni.Localization.OmniL10n.Tr(
                    "Standard view: select a RadialCamera")));
        }

        private (Camera camera, RadialCamera driver) CreateCamera(
            string name, float depth, RadialMode mode, float octaveStep, float linearRadius)
        {
            var gameObject = new GameObject(name);
            m_Objects.Add(gameObject);
            Camera camera = gameObject.AddComponent<Camera>();
            camera.depth = depth;
            RadialCamera driver = gameObject.AddComponent<RadialCamera>();
            driver.mode = mode;
            driver.autoRadialScale = false;
            driver.octaveStep = octaveStep;
            driver.linearRadius = linearRadius;
            return (camera, driver);
        }

        private static Omni.Logical.Scalar Logical(string text)
        {
            Assert.That(Omni.Logical.Scalar.TryParse(text, out Omni.Logical.Scalar value), Is.True);
            return value;
        }

        private static void AssertPosition(Omni.Logical.Position3 actual, Vector3 expected)
        {
            Assert.That(actual.TryToFloat3(out Unity.Mathematics.float3 value), Is.True);
            Assert.That(value.x, Is.EqualTo(expected.x));
            Assert.That(value.y, Is.EqualTo(expected.y));
            Assert.That(value.z, Is.EqualTo(expected.z));
        }
    }
}
