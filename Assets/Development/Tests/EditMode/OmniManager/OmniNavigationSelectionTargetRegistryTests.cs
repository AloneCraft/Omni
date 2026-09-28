using System;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Editor.SceneViewNavigation;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// GameObjectを持たないEditor選択をLogicalナビゲーションへ接続する登録境界の回帰です。
    /// </summary>
    public sealed class OmniNavigationSelectionTargetRegistryTests
    {
        private sealed class SelectionProxyStub : ScriptableObject
        {
        }

        private SelectionProxyStub m_Proxy;
        private GameObject m_SecondaryGameObject;
        private GameObject m_RadialCameraObject;
        private IDisposable m_Registration;
        private SceneView m_SceneView;
        private UnityEngine.Object[] m_PreviousSelection;

        [SetUp]
        public void SetUp()
        {
            m_PreviousSelection = Selection.objects;
        }

        [TearDown]
        public void TearDown()
        {
            m_Registration?.Dispose();
            m_Registration = null;
            Selection.objects = m_PreviousSelection;
            if (m_SceneView != null)
            {
                UnityEngine.Object.DestroyImmediate(m_SceneView);
            }
            if (m_Proxy != null)
            {
                UnityEngine.Object.DestroyImmediate(m_Proxy);
            }
            if (m_SecondaryGameObject != null)
            {
                UnityEngine.Object.DestroyImmediate(m_SecondaryGameObject);
            }
            if (m_RadialCameraObject != null)
            {
                UnityEngine.Object.DestroyImmediate(m_RadialCameraObject);
            }
        }

        [Test]
        public void RegisteredScriptableObject_ResolvesThroughApproachDriver()
        {
            m_Proxy = ScriptableObject.CreateInstance<SelectionProxyStub>();
            Omni.Logical.Position3 expectedPosition = Position("1e12", "-2e12", "3e12");
            Omni.Logical.Scalar expectedDiameter = Scalar("64");
            m_Registration = OmniNavigationSelectionTargetRegistry.Register(
                (UnityEditor.SceneView _, UnityEngine.Object selected,
                    out OmniNavigationTarget target) =>
                {
                    target = default;
                    if (selected != m_Proxy)
                    {
                        return OmniNavigationSelectionTargetResolution.NotHandled;
                    }

                    target = new OmniNavigationTarget(expectedPosition, expectedDiameter);
                    return OmniNavigationSelectionTargetResolution.Resolved;
                });

            Assert.That(
                OmniApproachDriver.TryResolveNavigationTarget(
                    (UnityEngine.Object)m_Proxy, out OmniNavigationTarget resolved),
                Is.True);
            Assert.That(resolved.Position, Is.EqualTo(expectedPosition));
            Assert.That(resolved.Diameter, Is.EqualTo(expectedDiameter));

            Assert.That(
                OmniApproachDriver.TryResolveApproachFocus(
                    (UnityEngine.Object)m_Proxy,
                    out Omni.Logical.Position3 focus,
                    out Omni.Logical.Scalar radius),
                Is.True);
            Assert.That(focus, Is.EqualTo(expectedPosition));
            Assert.That(radius, Is.EqualTo(Scalar("32")));
        }

        [Test]
        public void RegisteredScriptableObject_FrameSelectionUsesActiveObjectAndPreservesIdentity()
        {
            m_Proxy = ScriptableObject.CreateInstance<SelectionProxyStub>();
            m_SceneView = ScriptableObject.CreateInstance<SceneView>();
            Omni.Logical.Position3 expectedPosition = Position("1200", "-30", "7000");
            Omni.Logical.Scalar expectedDiameter = Scalar("8.5");
            m_Registration = OmniNavigationSelectionTargetRegistry.Register(
                (SceneView _, UnityEngine.Object selected, out OmniNavigationTarget target) =>
                {
                    target = default;
                    if (selected != m_Proxy)
                    {
                        return OmniNavigationSelectionTargetResolution.NotHandled;
                    }

                    target = new OmniNavigationTarget(expectedPosition, expectedDiameter);
                    return OmniNavigationSelectionTargetResolution.Resolved;
                });
            Selection.activeObject = m_Proxy;

            Assert.That(
                Omni.Logical.SceneViewViewportController.FocusSelection(m_SceneView),
                Is.True);
            Assert.That(Selection.activeObject, Is.SameAs(m_Proxy));
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryGetFocusFrameSelectionForTesting(
                    m_SceneView, out UnityEngine.Object framed, out bool near),
                Is.True);
            Assert.That(framed, Is.SameAs(m_Proxy));
            Assert.That(near, Is.False);

            Assert.That(
                Omni.Logical.SceneViewViewportController.FocusSelection(m_SceneView),
                Is.True);
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryGetFocusFrameSelectionForTesting(
                    m_SceneView, out framed, out near),
                Is.True);
            Assert.That(framed, Is.SameAs(m_Proxy));
            Assert.That(near, Is.True,
                "同じEntity proxyへの2回目FもGameObjectと同じ遠近サイクルを使います。");
        }

        [Test]
        public void RegisteredScriptableObject_FrameSelectionPreservesMixedSelectionSet()
        {
            m_Proxy = ScriptableObject.CreateInstance<SelectionProxyStub>();
            m_SecondaryGameObject = new GameObject("Secondary GameObject selection");
            m_RadialCameraObject = new GameObject("Radial Camera source");
            Camera radialCamera = m_RadialCameraObject.AddComponent<Camera>();
            radialCamera.enabled = false;
            m_RadialCameraObject.AddComponent<Omni.RadialCamera>();
            m_SceneView = ScriptableObject.CreateInstance<SceneView>();
            Omni.Editor.State.OmniViewState state =
                Omni.Editor.State.OmniViewStateRegistry.GetOrCreate(m_SceneView);
            state.OverlayHidden = false;
            state.SceneViewMode = Omni.Editor.State.SceneViewWarpMode.Radial;
            state.WarpCameraOverride = radialCamera;
            state.ExploreFromSceneView = true;
            m_SceneView.orthographic = false;
            m_Registration = OmniNavigationSelectionTargetRegistry.Register(
                (SceneView _, UnityEngine.Object selected, out OmniNavigationTarget target) =>
                {
                    target = default;
                    if (selected is not SelectionProxyStub)
                    {
                        return OmniNavigationSelectionTargetResolution.NotHandled;
                    }

                    target = new OmniNavigationTarget(Position("1200", "-30", "7000"), Scalar("8.5"));
                    return OmniNavigationSelectionTargetResolution.Resolved;
                });
            Selection.objects = new UnityEngine.Object[] { m_Proxy, m_SecondaryGameObject };
            if (!ReferenceEquals(Selection.activeObject, m_Proxy))
            {
                Selection.objects = new UnityEngine.Object[] { m_SecondaryGameObject, m_Proxy };
            }
            Assert.That(Selection.activeObject, Is.SameAs(m_Proxy));
            Assert.That(Selection.gameObjects, Has.Member(m_SecondaryGameObject));
            Assert.That(state.IsSelfCenteredRadialSceneViewActive, Is.True);
            UnityEngine.Object activeBefore = Selection.activeObject;
            UnityEngine.Object[] selectionBefore = Selection.objects;

            Assert.That(
                Omni.Logical.SceneViewViewportController.FocusSelection(m_SceneView),
                Is.True);
            Assert.That(Selection.activeObject, Is.SameAs(activeBefore));
            Assert.That(Selection.objects, Is.EqualTo(selectionBefore),
                "FはLogicalフレーミングだけを行い、混在複数選択を縮退させません。");
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryGetFocusFrameSelectionForTesting(
                    m_SceneView, out UnityEngine.Object framed, out _),
                Is.True);
            Assert.That(framed, Is.SameAs(m_Proxy),
                "active Entity proxyはsecondary GameObjectより優先してフレーミングします。");
        }

        [Test]
        public void DisposedRegistration_NoLongerClaimsSelection()
        {
            m_Proxy = ScriptableObject.CreateInstance<SelectionProxyStub>();
            m_Registration = OmniNavigationSelectionTargetRegistry.Register(
                (UnityEditor.SceneView _, UnityEngine.Object selected,
                    out OmniNavigationTarget target) =>
                {
                    target = new OmniNavigationTarget(Position("1", "2", "3"), Scalar("4"));
                    return selected == m_Proxy
                        ? OmniNavigationSelectionTargetResolution.Resolved
                        : OmniNavigationSelectionTargetResolution.NotHandled;
                });

            Assert.That(
                OmniApproachDriver.TryResolveNavigationTarget(
                    (UnityEngine.Object)m_Proxy, out _),
                Is.True);

            m_Registration.Dispose();
            m_Registration = null;

            Assert.That(
                OmniApproachDriver.TryResolveNavigationTarget(
                    (UnityEngine.Object)m_Proxy, out _),
                Is.False);
        }

        [Test]
        public void ContextualResolver_CanDeferStandardSceneViewToUnity()
        {
            m_Proxy = ScriptableObject.CreateInstance<SelectionProxyStub>();
            SceneView sceneView = ScriptableObject.CreateInstance<SceneView>();
            Omni.Logical.Position3 expectedPosition = Position("10", "20", "30");
            Omni.Logical.Scalar expectedDiameter = Scalar("12");
            try
            {
                m_Registration = OmniNavigationSelectionTargetRegistry.Register(
                    (SceneView candidate, UnityEngine.Object selected,
                        out OmniNavigationTarget target) =>
                    {
                        target = default;
                        if (selected != m_Proxy)
                        {
                            return OmniNavigationSelectionTargetResolution.NotHandled;
                        }

                        if (candidate == sceneView)
                        {
                            return OmniNavigationSelectionTargetResolution.DeferToUnity;
                        }

                        target = new OmniNavigationTarget(expectedPosition, expectedDiameter);
                        return OmniNavigationSelectionTargetResolution.Resolved;
                    });

                Assert.That(
                    OmniApproachDriver.ResolveNavigationTarget(
                        sceneView, m_Proxy, out _),
                    Is.EqualTo(OmniNavigationSelectionTargetResolution.DeferToUnity));
                Assert.That(
                    OmniApproachDriver.TryResolveNavigationTarget(
                        sceneView, m_Proxy, out _),
                    Is.False,
                    "Unity委譲をLogical target成功として扱ってはいけません。");
                Assert.That(
                    OmniApproachDriver.TryResolveApproachFocus(
                        sceneView, m_Proxy, out _, out _),
                    Is.False,
                    "Overlay診断も入力と同じScene View文脈でUnity委譲を尊重する必要があります。");
                Assert.That(
                    OmniApproachDriver.TryResolveApproachFocus(
                        m_Proxy, out Omni.Logical.Position3 focus,
                        out Omni.Logical.Scalar radius),
                    Is.True,
                    "文脈なし互換入口はresolverのLogical targetを維持します。");
                Assert.That(focus, Is.EqualTo(expectedPosition));
                Assert.That(radius, Is.EqualTo(Scalar("6")));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(sceneView);
            }
        }

        [Test]
        public void ThrowingResolver_IsDisabledAndNextResolverStillResolves()
        {
            m_Proxy = ScriptableObject.CreateInstance<SelectionProxyStub>();
            Omni.Logical.Position3 expectedPosition = Position("5", "6", "7");
            Omni.Logical.Scalar expectedDiameter = Scalar("8");
            IDisposable fallback = OmniNavigationSelectionTargetRegistry.Register(
                (UnityEditor.SceneView _, UnityEngine.Object selected,
                    out OmniNavigationTarget target) =>
                {
                    target = new OmniNavigationTarget(expectedPosition, expectedDiameter);
                    return selected == m_Proxy
                        ? OmniNavigationSelectionTargetResolution.Resolved
                        : OmniNavigationSelectionTargetResolution.NotHandled;
                });
            IDisposable throwing = OmniNavigationSelectionTargetRegistry.Register(
                (UnityEditor.SceneView _, UnityEngine.Object __,
                    out OmniNavigationTarget target) =>
                {
                    target = default;
                    throw new InvalidOperationException("selection resolver failure");
                });
            m_Registration = new CompositeRegistration(throwing, fallback);

            LogAssert.Expect(
                LogType.Exception,
                new Regex("InvalidOperationException: selection resolver failure"));
            Assert.That(
                OmniApproachDriver.TryResolveNavigationTarget(
                    (UnityEngine.Object)m_Proxy, out OmniNavigationTarget first),
                Is.True);
            Assert.That(first.Position, Is.EqualTo(expectedPosition));

            Assert.That(
                OmniApproachDriver.TryResolveNavigationTarget(
                    (UnityEngine.Object)m_Proxy, out OmniNavigationTarget second),
                Is.True,
                "壊れたresolverを最初の例外で無効化し、後続候補でナビゲーションを継続します。");
            Assert.That(second.Diameter, Is.EqualTo(expectedDiameter));
        }

        [Test]
        public void GameObjectSelection_DoesNotAllowRegistryToOverrideExistingResolution()
        {
            GameObject selected = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            try
            {
                Omni.Logical.Position3 wrongPosition = Position("99", "99", "99");
                m_Registration = OmniNavigationSelectionTargetRegistry.Register(
                    (UnityEditor.SceneView _, UnityEngine.Object __,
                        out OmniNavigationTarget target) =>
                    {
                        target = new OmniNavigationTarget(wrongPosition, Scalar("99"));
                        return OmniNavigationSelectionTargetResolution.Resolved;
                    });

                Assert.That(
                    OmniApproachDriver.TryResolveNavigationTarget(
                        (UnityEngine.Object)selected, out OmniNavigationTarget resolved),
                    Is.True);
                Assert.That(resolved.Position, Is.Not.EqualTo(wrongPosition));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(selected);
            }
        }

        private static Omni.Logical.Scalar Scalar(string text)
        {
            Assert.That(Omni.Logical.Scalar.TryParse(text, out Omni.Logical.Scalar result), Is.True);
            return result;
        }

        private static Omni.Logical.Position3 Position(string x, string y, string z)
        {
            return new Omni.Logical.Position3(
                new Omni.Logical.Vector3(Scalar(x), Scalar(y), Scalar(z)));
        }

        private sealed class CompositeRegistration : IDisposable
        {
            private readonly IDisposable m_First;
            private readonly IDisposable m_Second;

            internal CompositeRegistration(IDisposable first, IDisposable second)
            {
                m_First = first;
                m_Second = second;
            }

            public void Dispose()
            {
                m_First?.Dispose();
                m_Second?.Dispose();
            }
        }
    }
}
