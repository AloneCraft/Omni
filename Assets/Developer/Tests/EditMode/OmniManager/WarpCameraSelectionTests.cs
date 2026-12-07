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
            (Camera camera, RadialCamera driver) = CreateCamera("Settings Source", 10f);
            // 写像は Smooth Log（S = 1）だけなので、選んだ元の設定は View Scale と Far で見分けます。
            driver.SetViewScale(17f);
            var state = new OmniViewState { WarpCameraOverride = camera };

            foreach (bool explore in new[] { true, false })
            {
                state.ExploreFromSceneView = explore;
                RadialSettings settings =
                    Omni.Logical.WarpCameraSelection.ResolveEffectiveRadialCurve(state);
                Assert.That(settings.Log2ViewScale, Is.EqualTo(driver.EffectiveLog2ViewScale));
                Assert.That(settings.FarClip, Is.EqualTo(driver.EffectiveFarClip));
            }
        }

        [Test]
        public void SceneViewNear_DoesNotOverrideSelectedSourceSettings()
        {
            (Camera camera, RadialCamera driver) = CreateCamera("Near Source", 10f);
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
            (Camera camera, RadialCamera driver) = CreateCamera("Non Rendering Source", 10f);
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
        public void AutoAttachedRadialCamera_WithDontSaveInEditor_IsSelectableAndSelectedInitially()
        {
            // 「RadialCameraを自動で付ける」が付けた分はDontSaveInEditorを持ち、
            // FindObjectsByType<RadialCamera>には出ません。選択肢と初期選択から漏れてはいけません。
            (Camera camera, RadialCamera driver) = CreateCamera("Auto Attached Source", 10f);
            driver.hideFlags |= HideFlags.DontSaveInEditor;
            Assert.That(Object.FindObjectsByType<RadialCamera>(FindObjectsInactive.Include),
                Has.No.Member(driver), "前提: 隠しフラグ付きはFindObjectsByTypeに出ない");

            var choices = new List<string>();
            var cameras = new List<Camera>();
            Omni.Logical.WarpCameraSelection.BuildChoices(choices, cameras);
            Assert.That(cameras, Does.Contain(camera));

            var state = new OmniViewState();
            Assert.That(Omni.Logical.WarpCameraSelection.TryApplyInitialSelection(state), Is.True);
            Assert.That(state.WarpCameraOverride, Is.Not.Null);
        }

        [Test]
        public void RadialCameraFindAll_ReturnsDontSaveInEditorDriversAndRespectsInactive()
        {
            (_, RadialCamera visible) = CreateCamera("Find Visible", 1f);
            (_, RadialCamera hidden) = CreateCamera("Find Hidden Flag", 2f);
            hidden.hideFlags |= HideFlags.DontSaveInEditor;
            (_, RadialCamera inactive) = CreateCamera("Find Inactive", 3f);
            inactive.gameObject.SetActive(false);

            var excluded = new List<RadialCamera>();
            RadialCamera.FindAll(excluded);
            Assert.That(excluded, Does.Contain(visible));
            Assert.That(excluded, Does.Contain(hidden));
            Assert.That(excluded, Has.No.Member(inactive));

            var included = new List<RadialCamera>();
            RadialCamera.FindAll(included, FindObjectsInactive.Include);
            Assert.That(included, Does.Contain(inactive));
            Assert.That(RadialCamera.FindAny(FindObjectsInactive.Include), Is.Not.Null);
        }

        [Test]
        public void InitialSelection_UsesRootDistanceThenHierarchyOrder()
        {
            // 作成順ではなくsibling順で並ぶことを見るため、後に並べるルートを先に作ります。
            (Camera secondRoot, _) = CreateCamera("Second Root", 1f);
            (Camera firstRoot, _) = CreateCamera("First Root", 2f);
            (Camera child, _) = CreateCamera("Child", 3f);
            var parent = new GameObject("Hierarchy Parent");
            m_Objects.Add(parent);
            child.transform.SetParent(parent.transform);
            // depthが同じ中での順序を見るため、depthをそろえます（depthが違えば大きい方が先です）。
            secondRoot.depth = firstRoot.depth = child.depth = 0f;

            // 親をHierarchyの先頭に置いても、子は浅いルートより後になる必要があります。
            parent.transform.SetSiblingIndex(0);
            firstRoot.transform.SetSiblingIndex(1);
            secondRoot.transform.SetSiblingIndex(2);

            var choices = new List<string>();
            var cameras = new List<Camera>();
            Omni.Logical.WarpCameraSelection.BuildChoices(choices, cameras);

            Assert.That(cameras.IndexOf(firstRoot), Is.GreaterThan(0));
            Assert.That(cameras.IndexOf(firstRoot), Is.LessThan(cameras.IndexOf(secondRoot)));
            Assert.That(cameras.IndexOf(secondRoot), Is.LessThan(cameras.IndexOf(child)));
        }

        [Test]
        public void InitialSelection_PrefersHigherDepthAndSelectsSubjectiveViewpoint()
        {
            // Hierarchyでは後ろ・深いが、depthが最大のCameraをGame Viewと同じ優先順位で選びます。
            (Camera low, _) = CreateCamera("Low Depth Root", 1f);
            (Camera high, _) = CreateCamera("High Depth Child", 2f);
            var parent = new GameObject("Hierarchy Parent");
            m_Objects.Add(parent);
            high.transform.SetParent(parent.transform);
            low.depth = -1f;
            high.depth = 5f;
            var state = new OmniViewState { ExploreFromSceneView = false };

            Assert.That(
                Omni.Logical.WarpCameraSelection.TryApplyInitialSelection(state), Is.True);

            Assert.That(state.WarpCameraOverride, Is.SameAs(high));
            Assert.That(state.ExploreFromSceneView, Is.True, "The initial viewpoint is subjective.");
        }

        [Test]
        public void DestroyedSource_IsReselectedByPriorityButDisabledSourceIsNot()
        {
            (Camera destroyed, _) = CreateCamera("Destroyed Source", 1f);
            (Camera other, _) = CreateCamera("Other Priority", 2f);
            other.depth = 3f;
            var state = new OmniViewState { WarpCameraOverride = destroyed };
            Object.DestroyImmediate(destroyed.gameObject);

            Assert.That(Omni.Logical.WarpCameraSelection.TryApplyInitialSelection(state), Is.True);
            Assert.That(state.WarpCameraOverride, Is.SameAs(other));

            // 無効化されただけのCameraは、勝手に別カーブへ切り替えません。
            other.GetComponent<RadialCamera>().enabled = false;
            Assert.That(Omni.Logical.WarpCameraSelection.NormalizeInvalidReference(state), Is.True);
            Assert.That(Omni.Logical.WarpCameraSelection.TryApplyInitialSelection(state), Is.False);
            Assert.That(state.WarpCameraOverride, Is.Null);
        }

        [Test]
        public void InitialSelection_RunsOnceAndDoesNotChaseLaterHierarchyChanges()
        {
            (Camera first, _) = CreateCamera("Initial Winner", 1f);
            (Camera later, _) = CreateCamera("Later Hierarchy Winner", 2f);
            first.depth = later.depth = 0f;
            first.transform.SetSiblingIndex(0);
            later.transform.SetSiblingIndex(1);
            var state = new OmniViewState();

            Assert.That(
                Omni.Logical.WarpCameraSelection.TryApplyInitialSelection(state),
                Is.True);
            Assert.That(state.WarpCameraOverride, Is.SameAs(first));

            // 並び替えで順位が実際に入れ替わったことを確かめてから、再選択しないことを見ます。
            later.transform.SetSiblingIndex(0);
            var choices = new List<string>();
            var cameras = new List<Camera>();
            Omni.Logical.WarpCameraSelection.BuildChoices(choices, cameras);
            Assert.That(cameras.IndexOf(later), Is.LessThan(cameras.IndexOf(first)));

            Assert.That(
                Omni.Logical.WarpCameraSelection.TryApplyInitialSelection(state),
                Is.False);
            Assert.That(state.WarpCameraOverride, Is.SameAs(first));
        }

        [Test]
        public void ExplicitNoSelection_PreventsAutomaticReselection()
        {
            (Camera candidate, _) = CreateCamera("Available Candidate", 1f);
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
            (Camera camera, RadialCamera driver) = CreateCamera("Lost Source", 10f);
            (Camera fallback, _) = CreateCamera("Other Source", 1000f);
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
            (Camera cameraA, _) = CreateCamera("Source A", 10f);
            (Camera cameraB, _) = CreateCamera("Source B", 20f);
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
            (Camera source, _) = CreateCamera("Center Source", 10f);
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
                "Assets/Developer/Verification/Integration/Fixtures/Geometry/LogDepthVerification/LogDepthVerification.unity";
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
            (Camera firstOwner, RadialCamera firstSource) = CreateCamera("First View", 10f);
            (Camera secondOwner, RadialCamera secondSource) = CreateCamera("Second View", 20f);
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
                Assert.That(first.EffectiveFarClip, Is.EqualTo(firstSource.EffectiveFarClip));
                Assert.That(first.EffectiveNearClip, Is.EqualTo(firstSource.EffectiveNearClip));
                Assert.That(first.transform.position, Is.EqualTo(new Vector3(1f, 2f, 3f)));
                Assert.That(second.EffectiveFarClip, Is.EqualTo(secondSource.EffectiveFarClip));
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
            (Camera cameraA, RadialCamera driverA) = CreateCamera("Shared Source A", 10f);
            (Camera cameraB, RadialCamera driverB) = CreateCamera("Source B", 20f);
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
                Assert.That(firstFirst.Driver.EffectiveFarClip, Is.EqualTo(driverA.EffectiveFarClip));
                Assert.That(secondFirst.IsSelfCentered, Is.False);
                Assert.That(secondFirst.Driver, Is.SameAs(driverA));
                Assert.That(secondAgain.Driver, Is.SameAs(driverA));
                Assert.That(secondAgain.IsSelfCentered, Is.False);
                Assert.That(thirdFirst.IsSelfCentered, Is.True);
                Assert.That(thirdFirst.Driver.EffectiveFarClip, Is.EqualTo(driverB.EffectiveFarClip));
                Assert.That(thirdAgain.IsSelfCentered, Is.True);
                Assert.That(thirdAgain.Driver.EffectiveFarClip, Is.EqualTo(driverB.EffectiveFarClip));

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
            SceneView view = SceneViewTestHost.AcquireLastActive();
            Assert.That(view, Is.Not.Null);
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);
            Camera oldOverride = state.WarpCameraOverride;
            bool oldExplore = state.ExploreFromSceneView;
            bool oldHidden = state.OverlayHidden;
            (Camera camera, RadialCamera driver) = CreateCamera("Render Source", 10f);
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
                Assert.That(explore.Driver.EffectiveFarClip, Is.EqualTo(driver.EffectiveFarClip));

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
        public void ComparisonSource_KeepsSelfCenteredCurveWhenPositionSyncChanges()
        {
            SceneView view = SceneViewTestHost.AcquireLastActive();
            Assert.That(view, Is.Not.Null);
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);
            Camera previousOverride = state.WarpCameraOverride;
            bool previousExplore = state.ExploreFromSceneView;
            bool previousFollow = state.FollowSourceCamera;
            bool previousHidden = state.OverlayHidden;
            float previousNear = view.camera.nearClipPlane;
            var sources = new List<Camera>();
            Omni.Logical.WarpCameraSelection.BuildChoices(new List<string>(), sources);
            Camera previousComparison = sources.FirstOrDefault(Omni.Logical.WarpCameraSelection.IsTransientComparisonCamera);
            (Camera source, RadialCamera driver) = CreateCamera("Comparison Source", 10f);
            try
            {
                source.nearClipPlane = 0.03f;
                driver.SetViewScale(2f);
                view.camera.nearClipPlane = source.nearClipPlane;
                Omni.Logical.WarpCameraSelection.SetTransientComparisonCamera(source);
                state.WarpCameraOverride = source;
                state.OverlayHidden = false;
                state.ExploreFromSceneView = true;
                foreach (bool follow in new[] { true, false, true })
                {
                    state.FollowSourceCamera = follow;
                    RadialWarpSource frame = RadialGlobalEditorDriver.ResolveDriverForTesting(view.camera);
                    Assert.That(frame.IsSelfCentered, Is.True);
                    Assert.That(frame.Driver.EffectiveNearClip, Is.EqualTo(driver.EffectiveNearClip));
                    Assert.That(frame.Driver.EffectiveLog2ViewScale, Is.EqualTo(driver.EffectiveLog2ViewScale).Within(1e-6f));
                }
            }
            finally
            {
                Omni.Logical.WarpCameraSelection.SetTransientComparisonCamera(previousComparison);
                state.WarpCameraOverride = previousOverride;
                state.ExploreFromSceneView = previousExplore;
                state.FollowSourceCamera = previousFollow;
                state.OverlayHidden = previousHidden;
                view.camera.nearClipPlane = previousNear;
                RadialGlobalEditorAnchor.Dispose();
            }
        }

        [Test]
        public void RenderDriver_MissingSourceReturnsStandardRendering()
        {
            SceneView view = SceneViewTestHost.AcquireLastActive();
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
        public void BuildChoices_FirstEntryRepresentsStandardCamera()
        {
            var choices = new List<string>();
            var cameras = new List<Camera>();

            Omni.Logical.WarpCameraSelection.BuildChoices(choices, cameras);

            Assert.That(choices[0], Is.EqualTo(Omni.Localization.OmniL10n.Tr("Standard Camera")));
            Assert.That(cameras[0], Is.Null);
            Assert.That(Omni.Logical.WarpCameraSelection.NoRadialCameraChoiceLabel,
                Is.EqualTo(Omni.Localization.OmniL10n.Tr("Standard Camera")));
        }

        private (Camera camera, RadialCamera driver) CreateCamera(string name, float depth)
        {
            var gameObject = new GameObject(name);
            m_Objects.Add(gameObject);
            Camera camera = gameObject.AddComponent<Camera>();
            camera.depth = depth;
            RadialCamera driver = gameObject.AddComponent<RadialCamera>();
            return (camera, driver);
        }

        private static Omni.Logical.Scalar Logical(string text) => Omni.Editor.Manager.Tests.LogicalTestValues.Scalar(text);

        private static void AssertPosition(Omni.Logical.Position3 actual, Vector3 expected)
        {
            Assert.That(actual.TryToFloat3(out Unity.Mathematics.float3 value), Is.True);
            Assert.That(value.x, Is.EqualTo(expected.x));
            Assert.That(value.y, Is.EqualTo(expected.y));
            Assert.That(value.z, Is.EqualTo(expected.z));
        }
    }
}
