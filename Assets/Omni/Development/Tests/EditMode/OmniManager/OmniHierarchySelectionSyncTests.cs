using System;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Editor.SceneViewNavigation;
using Unity.Hierarchy;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>非GameObject選択から標準Hierarchyへの補完同期を検証します。</summary>
    public sealed class OmniHierarchySelectionSyncTests
    {
        private sealed class SelectionProxyStub : ScriptableObject
        {
        }

        private SelectionProxyStub m_Proxy;
        private Hierarchy m_Hierarchy;
        private HierarchyView m_View;
        private HierarchyNode m_Node;
        private IDisposable m_Registration;
        private UnityEngine.Object[] m_PreviousSelection;

        [SetUp]
        public void SetUp()
        {
            m_PreviousSelection = Selection.objects;
            m_Proxy = ScriptableObject.CreateInstance<SelectionProxyStub>();
            m_Hierarchy = new Hierarchy();
            HierarchyNode root = m_Hierarchy.Root;
            m_Node = m_Hierarchy.Add(in root);
            m_Hierarchy.SetName(in m_Node, "Entity proxy test node");
            m_View = new HierarchyView();
            m_View.SetSourceHierarchy(m_Hierarchy, HierarchyNodeFlags.None);
            m_View.Update();
        }

        [TearDown]
        public void TearDown()
        {
            m_Registration?.Dispose();
            m_Registration = null;
            Selection.objects = m_PreviousSelection;
            m_View?.Dispose();
            m_View = null;
            m_Hierarchy?.Dispose();
            m_Hierarchy = null;
            if (m_Proxy != null)
            {
                UnityEngine.Object.DestroyImmediate(m_Proxy);
            }
        }

        [Test]
        public void MissingUnitySync_SelectsAndFramesNodeWithoutReplacingGlobalSelection()
        {
            m_Registration = OmniNavigationSelectionTargetRegistry.RegisterHierarchyNodeResolver(
                (UnityEngine.Object selected, HierarchyView view, out HierarchyNode node) =>
                {
                    node = m_Node;
                    return selected == m_Proxy && view == m_View
                        ? OmniHierarchySelectionNodeResolution.Resolved
                        : OmniHierarchySelectionNodeResolution.NotHandled;
                });
            Selection.activeObject = m_Proxy;

            OmniHierarchySelectionSyncResult first =
                OmniHierarchySelectionSynchronizer.SynchronizeView(m_View, m_Proxy);

            Assert.That(first, Is.EqualTo(OmniHierarchySelectionSyncResult.Synchronized));
            Assert.That(m_View.IsSelected(in m_Node), Is.True);
            Assert.That(Selection.activeObject, Is.SameAs(m_Proxy),
                "Hierarchy表示同期はUnityグローバル選択を置き換えてはいけません。");

            OmniHierarchySelectionSyncResult second =
                OmniHierarchySelectionSynchronizer.SynchronizeView(m_View, m_Proxy);
            Assert.That(second,
                Is.EqualTo(OmniHierarchySelectionSyncResult.AlreadySynchronized),
                "Unity標準同期または初回補完で選択済みのnodeを再同期してはいけません。");
        }

        [Test]
        public void NullNodeFromClaimingResolver_FailsClosed()
        {
            m_Registration = OmniNavigationSelectionTargetRegistry.RegisterHierarchyNodeResolver(
                (UnityEngine.Object selected, HierarchyView _, out HierarchyNode node) =>
                {
                    node = HierarchyNode.Null;
                    return selected == m_Proxy
                        ? OmniHierarchySelectionNodeResolution.Resolved
                        : OmniHierarchySelectionNodeResolution.NotHandled;
                });
            Selection.activeObject = m_Proxy;

            Assert.That(
                OmniHierarchySelectionSynchronizer.SynchronizeView(m_View, m_Proxy),
                Is.EqualTo(OmniHierarchySelectionSyncResult.Unavailable));
            Assert.That(m_View.IsSelected(in m_Node), Is.False);
            Assert.That(Selection.activeObject, Is.SameAs(m_Proxy));
        }

        [Test]
        public void StaleRequestedSelection_DoesNotChangeHierarchyView()
        {
            var current = ScriptableObject.CreateInstance<SelectionProxyStub>();
            try
            {
                m_Registration =
                    OmniNavigationSelectionTargetRegistry.RegisterHierarchyNodeResolver(
                        (UnityEngine.Object selected, HierarchyView _, out HierarchyNode node) =>
                        {
                            node = m_Node;
                            return selected == m_Proxy
                                ? OmniHierarchySelectionNodeResolution.Resolved
                                : OmniHierarchySelectionNodeResolution.NotHandled;
                        });
                Selection.activeObject = current;

                Assert.That(
                    OmniHierarchySelectionSynchronizer.SynchronizeView(m_View, m_Proxy),
                    Is.EqualTo(OmniHierarchySelectionSyncResult.SelectionChanged));
                Assert.That(m_View.IsSelected(in m_Node), Is.False);
                Assert.That(Selection.activeObject, Is.SameAs(current));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(current);
            }
        }

        [Test]
        public void ThrowingHierarchyResolver_IsDisabledAndFallbackStillResolves()
        {
            IDisposable fallback =
                OmniNavigationSelectionTargetRegistry.RegisterHierarchyNodeResolver(
                    (UnityEngine.Object selected, HierarchyView _, out HierarchyNode node) =>
                    {
                        node = m_Node;
                        return selected == m_Proxy
                            ? OmniHierarchySelectionNodeResolution.Resolved
                            : OmniHierarchySelectionNodeResolution.NotHandled;
                    });
            IDisposable throwing =
                OmniNavigationSelectionTargetRegistry.RegisterHierarchyNodeResolver(
                    (UnityEngine.Object _, HierarchyView __, out HierarchyNode node) =>
                    {
                        node = HierarchyNode.Null;
                        throw new InvalidOperationException("hierarchy resolver failure");
                    });
            m_Registration = new CompositeRegistration(throwing, fallback);

            LogAssert.Expect(
                LogType.Exception,
                new Regex("InvalidOperationException: hierarchy resolver failure"));
            Assert.That(
                OmniNavigationSelectionTargetRegistry.ResolveHierarchyNode(
                    m_Proxy, m_View, out HierarchyNode first),
                Is.EqualTo(OmniHierarchySelectionNodeResolution.Resolved));
            Assert.That(first, Is.EqualTo(m_Node));

            Assert.That(
                OmniNavigationSelectionTargetRegistry.ResolveHierarchyNode(
                    m_Proxy, m_View, out HierarchyNode second),
                Is.EqualTo(OmniHierarchySelectionNodeResolution.Resolved),
                "例外を出した登録だけを無効化し、次回もfallbackを利用できる必要があります。");
            Assert.That(second, Is.EqualTo(m_Node));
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
