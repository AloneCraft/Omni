using System;
using System.Reflection;
using NUnit.Framework;
using Omni.Editor.Overlay;
using Omni.Editor.State;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    public sealed class OmniSceneViewNativePickingPriorityRegistryTests
    {
        [Test]
        public void LiveNativePicker_YieldsComparisonImguiControlAndClearsItsLayout()
        {
            SceneView first = ScriptableObject.CreateInstance<SceneView>();
            SceneView second = ScriptableObject.CreateInstance<SceneView>();
            var source = new GameObject("Radial comparison source");
            IDisposable registration = null;
            Type renderer = typeof(Omni.Logical.LinearReferenceMeshRenderer);
            string[] layoutFieldNames =
            {
                "s_ComparisonLayoutControlId",
                "s_ComparisonLayoutSceneViewId",
                "s_ComparisonPanelLayoutNearestControl",
                "s_ComparisonPanelLayoutSceneViewId",
                "s_ComparisonPanelLayoutCaptureEligible",
            };
            var layoutFields = new FieldInfo[layoutFieldNames.Length];
            var originalLayout = new object[layoutFieldNames.Length];
            for (int index = 0; index < layoutFieldNames.Length; index++)
            {
                layoutFields[index] = renderer.GetField(
                    layoutFieldNames[index],
                    BindingFlags.NonPublic | BindingFlags.Static);
                Assert.That(layoutFields[index], Is.Not.Null, layoutFieldNames[index]);
                originalLayout[index] = layoutFields[index].GetValue(null);
            }
            try
            {
                Camera radialCamera = source.AddComponent<Camera>();
                radialCamera.enabled = false;
                source.AddComponent<Omni.RadialCamera>();
                var state = new OmniViewState
                {
                    WarpCameraOverride = radialCamera,
                    ExploreFromSceneView = false,
                    OverlayHidden = false,
                };

                Assert.That(
                    Omni.Logical.LinearReferenceMeshRenderer.ResolvePanelPickingRoute(
                        first, state),
                    Is.EqualTo(PanelPickingRoute.Comparison));
                Assert.That(
                    Omni.Logical.LinearReferenceMeshRenderer.YieldComparisonPickingToNative(first),
                    Is.False);

                layoutFields[0].SetValue(null, 12345);
                layoutFields[1].SetValue(null, first.GetEntityId());
                layoutFields[2].SetValue(null, 12345);
                layoutFields[3].SetValue(null, first.GetEntityId());
                layoutFields[4].SetValue(null, true);
                bool live = true;
                registration = OmniSceneViewNativePickingPriorityRegistry.Register(
                    first.camera, () => live);

                Assert.That(
                    Omni.Logical.LinearReferenceMeshRenderer.YieldComparisonPickingToNative(first),
                    Is.True);
                Assert.That(layoutFields[0].GetValue(null), Is.EqualTo(0));
                Assert.That(layoutFields[1].GetValue(null),
                    Is.EqualTo(UnityEngine.EntityId.None));
                Assert.That(layoutFields[2].GetValue(null), Is.EqualTo(0));
                Assert.That(layoutFields[3].GetValue(null),
                    Is.EqualTo(UnityEngine.EntityId.None));
                Assert.That(layoutFields[4].GetValue(null), Is.False);
                Assert.That(
                    Omni.Logical.LinearReferenceMeshRenderer.ResolvePanelPickingRoute(
                        first, state),
                    Is.EqualTo(PanelPickingRoute.None));
                Assert.That(
                    Omni.Logical.LinearReferenceMeshRenderer.YieldComparisonPickingToNative(second),
                    Is.False);

                live = false;
                Assert.That(
                    Omni.Logical.LinearReferenceMeshRenderer.YieldComparisonPickingToNative(first),
                    Is.False);
                Assert.That(
                    Omni.Logical.LinearReferenceMeshRenderer.ResolvePanelPickingRoute(
                        first, state),
                    Is.EqualTo(PanelPickingRoute.Comparison));
            }
            finally
            {
                registration?.Dispose();
                for (int index = 0; index < layoutFields.Length; index++)
                {
                    layoutFields[index].SetValue(null, originalLayout[index]);
                }
                UnityEngine.Object.DestroyImmediate(first);
                UnityEngine.Object.DestroyImmediate(second);
                UnityEngine.Object.DestroyImmediate(source);
            }
        }

        [Test]
        public void LiveNativePicker_BypassesPanelAndImguiControls_OnlyForItsSceneView()
        {
            SceneView first = ScriptableObject.CreateInstance<SceneView>();
            SceneView second = ScriptableObject.CreateInstance<SceneView>();
            var source = new GameObject("Radial settings source");
            IDisposable registration = null;
            try
            {
                Camera radialCamera = source.AddComponent<Camera>();
                radialCamera.enabled = false;
                source.AddComponent<Omni.RadialCamera>();

                Assert.That(first.camera, Is.Not.Null);
                Assert.That(second.camera, Is.Not.Null);
                first.orthographic = false;
                second.orthographic = false;
                var firstState = new OmniViewState
                {
                    WarpCameraOverride = radialCamera,
                    ExploreFromSceneView = true,
                    OverlayHidden = false,
                };
                var secondState = new OmniViewState
                {
                    WarpCameraOverride = radialCamera,
                    ExploreFromSceneView = true,
                    OverlayHidden = false,
                };

                Assert.That(
                    Omni.Logical.LinearReferenceMeshRenderer.ResolvePanelPickingRoute(
                        first, firstState),
                    Is.EqualTo(PanelPickingRoute.SelfCentered));
                Assert.That(
                    Omni.Logical.LinearReferenceMeshRenderer.ResolvePanelPickingRoute(
                        second, secondState),
                    Is.EqualTo(PanelPickingRoute.SelfCentered));
                Assert.That(IsSelfCenteredImguiPickerActive(first, firstState), Is.True);
                Assert.That(IsSelfCenteredImguiPickerActive(second, secondState), Is.True);

                bool live = true;
                registration = OmniSceneViewNativePickingPriorityRegistry.Register(
                    first.camera, () => live);
                Assert.That(
                    Omni.Logical.LinearReferenceMeshRenderer.ResolvePanelPickingRoute(
                        first, firstState),
                    Is.EqualTo(PanelPickingRoute.None));
                Assert.That(
                    Omni.Logical.LinearReferenceMeshRenderer.ResolvePanelPickingRoute(
                        second, secondState),
                    Is.EqualTo(PanelPickingRoute.SelfCentered));
                Assert.That(IsSelfCenteredImguiPickerActive(first, firstState), Is.False);
                Assert.That(IsSelfCenteredImguiPickerActive(second, secondState), Is.True);

                live = false;
                Assert.That(
                    Omni.Logical.LinearReferenceMeshRenderer.ResolvePanelPickingRoute(
                        first, firstState),
                    Is.EqualTo(PanelPickingRoute.SelfCentered));
                Assert.That(IsSelfCenteredImguiPickerActive(first, firstState), Is.True);

                live = true;
                registration.Dispose();
                registration = null;
                Assert.That(
                    Omni.Logical.LinearReferenceMeshRenderer.ResolvePanelPickingRoute(
                        first, firstState),
                    Is.EqualTo(PanelPickingRoute.SelfCentered));
                Assert.That(IsSelfCenteredImguiPickerActive(first, firstState), Is.True);
            }
            finally
            {
                registration?.Dispose();
                UnityEngine.Object.DestroyImmediate(first);
                UnityEngine.Object.DestroyImmediate(second);
                UnityEngine.Object.DestroyImmediate(source);
            }
        }

        private static bool IsSelfCenteredImguiPickerActive(
            SceneView sceneView, OmniViewState state)
        {
            MethodInfo mode = typeof(Omni.Logical.LinearReferenceMeshRenderer).GetMethod(
                "IsSelfCenteredRadialPickingMode",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(mode, Is.Not.Null);
            return (bool)mode.Invoke(null, new object[]
            {
                sceneView, state, new Event { type = EventType.Layout },
            });
        }
    }
}
