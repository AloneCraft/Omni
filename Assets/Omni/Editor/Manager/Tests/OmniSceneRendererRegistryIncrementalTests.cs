#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using Omni.Core;
using Omni.Editor.SceneViewLogical;
using Omni.Editor.State;
using UnityEngine;
using GC = System.GC;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Renderer所属変更がScene全走査へ戻らないことを固定する回帰テストです。
    /// </summary>
    public sealed class OmniSceneRendererRegistryIncrementalTests
    {
        [Test]
        public void BoundaryCandidates_FourThousandSafeRenderersAreNotRescannedByRepeatedCallbacks()
        {
            const int rendererCount = 4000;
            var root = new GameObject("OmniSceneRendererRegistryTests Boundary Cache Root");
            var safeRenderers = new Renderer[rendererCount];
            try
            {
                for (int i = 0; i < safeRenderers.Length; i++)
                {
                    var child = new GameObject("Safe Renderer");
                    child.transform.SetParent(root.transform, false);
                    safeRenderers[i] = child.AddComponent<MeshRenderer>();
                }

                OmniSceneRendererRegistry.MarkDirty();
                OmniSceneRendererSnapshot first =
                    OmniSceneRendererRegistry.GetBoundaryCandidates(SceneViewWarpMode.Unity);
                var candidates = new HashSet<Renderer>();
                for (int i = 0; i < first.Count; i++)
                {
                    candidates.Add(first[i]);
                }

                for (int i = 0; i < safeRenderers.Length; i++)
                {
                    Assert.That(candidates.Contains(safeRenderers[i]), Is.False,
                        $"安全域内Renderer {i} が境界候補へ混入しています。");
                }

                int buildCount = OmniSceneRendererRegistry.BoundaryCandidateBuildCount;
                long evaluationCount = OmniSceneRendererRegistry.BoundaryCandidateEvaluationCount;
                for (int i = 0; i < 16; i++)
                {
                    _ = OmniSceneRendererRegistry.GetBoundaryCandidates(SceneViewWarpMode.Unity).Count;
                }

                long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 1024; i++)
                {
                    _ = OmniSceneRendererRegistry.GetBoundaryCandidates(SceneViewWarpMode.Unity).Count;
                }
                long allocatedAfter = GC.GetAllocatedBytesForCurrentThread();

                Assert.That(
                    OmniSceneRendererRegistry.BoundaryCandidateBuildCount,
                    Is.EqualTo(buildCount),
                    "camera callback相当の反復問い合わせで候補を再構築しています。");
                Assert.That(
                    OmniSceneRendererRegistry.BoundaryCandidateEvaluationCount,
                    Is.EqualTo(evaluationCount),
                    "camera callback相当の反復問い合わせで4,000 Rendererを再走査しています。");
                Assert.That(allocatedAfter - allocatedBefore, Is.Zero,
                    "安定後の境界候補問い合わせでGC allocationが発生しています。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                OmniSceneRendererRegistry.MarkDirty();
            }
        }

        [Test]
        public void BoundaryCandidates_StateRevisionRebuildsWithoutMembershipFullRebuild()
        {
            var target = new GameObject("OmniSceneRendererRegistryTests Boundary State");
            Renderer renderer = target.AddComponent<MeshRenderer>();
            try
            {
                OmniSceneRendererRegistry.MarkDirty();
                Assert.That(
                    Contains(
                        OmniSceneRendererRegistry.GetBoundaryCandidates(SceneViewWarpMode.Unity),
                        renderer),
                    Is.False);
                int fullRebuildCount = OmniSceneRendererRegistry.FullRebuildCount;
                int snapshotRevision = OmniSceneRendererRegistry.SnapshotRevision;
                int candidateBuildCount = OmniSceneRendererRegistry.BoundaryCandidateBuildCount;

                target.transform.position =
                    Vector3.right * (OmniEditorSpatialBoundary.FloatLimit + 1.0f);

                Assert.That(
                    Contains(
                        OmniSceneRendererRegistry.GetBoundaryCandidates(SceneViewWarpMode.Unity),
                        renderer),
                    Is.False,
                    "通知を取りこぼしたstateは非表示へ推測せず、可視fail-openにする必要があります。");
                OmniSceneRendererRegistry.MarkBoundaryStateDirtyForTests();

                Assert.That(
                    Contains(
                        OmniSceneRendererRegistry.GetBoundaryCandidates(SceneViewWarpMode.Unity),
                        renderer),
                    Is.True);
                Assert.That(
                    OmniSceneRendererRegistry.FullRebuildCount,
                    Is.EqualTo(fullRebuildCount),
                    "Transform/enabled等のstate変更だけでmembership全走査へ戻っています。");
                Assert.That(OmniSceneRendererRegistry.SnapshotRevision, Is.EqualTo(snapshotRevision));
                Assert.That(
                    OmniSceneRendererRegistry.BoundaryCandidateBuildCount,
                    Is.EqualTo(candidateBuildCount + 1));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(target);
                OmniSceneRendererRegistry.MarkDirty();
            }
        }

        [Test]
        public void BoundaryCandidates_SceneViewCameraOnlyChangeDoesNotInvalidateRendererCandidates()
        {
            var target = new GameObject("OmniSceneRendererRegistryTests Stable Target");
            target.AddComponent<MeshRenderer>();
            var editorCameraObject = new GameObject("OmniSceneRendererRegistryTests Editor Camera")
            {
                hideFlags = HideFlags.HideAndDontSave,
            };
            Camera editorCamera = editorCameraObject.AddComponent<Camera>();
            try
            {
                OmniSceneRendererRegistry.MarkDirty();
                _ = OmniSceneRendererRegistry.GetBoundaryCandidates(SceneViewWarpMode.Unity);
                int buildCount = OmniSceneRendererRegistry.BoundaryCandidateBuildCount;

                editorCamera.transform.position = new Vector3(10.0f, 20.0f, 30.0f);
                OmniSceneRendererRegistry.NotifyBoundaryObjectChangeForTests(editorCamera.transform);
                _ = OmniSceneRendererRegistry.GetBoundaryCandidates(SceneViewWarpMode.Unity);

                Assert.That(
                    OmniSceneRendererRegistry.BoundaryCandidateBuildCount,
                    Is.EqualTo(buildCount),
                    "Scene View Camera移動だけで全Renderer候補を再構築しています。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(editorCameraObject);
                UnityEngine.Object.DestroyImmediate(target);
                OmniSceneRendererRegistry.MarkDirty();
            }
        }

        [Test]
        public void BoundaryCandidates_RendererStateGenerationRebuildsOnceWithoutMembershipScan()
        {
            var target = new GameObject("OmniSceneRendererRegistryTests State Generation");
            target.AddComponent<MeshRenderer>();
            try
            {
                OmniSceneRendererRegistry.MarkDirty();
                _ = OmniSceneRendererRegistry.GetBoundaryCandidates(SceneViewWarpMode.Unity);
                int fullRebuildCount = OmniSceneRendererRegistry.FullRebuildCount;
                int candidateBuildCount = OmniSceneRendererRegistry.BoundaryCandidateBuildCount;

                OmniRenderCacheCoherency.Invalidate(
                    OmniRenderCacheDomain.RendererState,
                    OmniRenderCacheChangeReason.RendererStateChanged);
                for (int index = 0; index < 100; index++)
                {
                    _ = OmniSceneRendererRegistry.GetBoundaryCandidates(
                        SceneViewWarpMode.Unity).Count;
                }

                Assert.That(
                    OmniSceneRendererRegistry.FullRebuildCount,
                    Is.EqualTo(fullRebuildCount),
                    "Transform/enabled世代だけでRenderer所属を全走査してはいけません。");
                Assert.That(
                    OmniSceneRendererRegistry.BoundaryCandidateBuildCount,
                    Is.EqualTo(candidateBuildCount + 1),
                    "同じ世代の100 Repaintで派生候補を繰り返し構築してはいけません。");
            }
            finally
            {
                Object.DestroyImmediate(target);
                OmniSceneRendererRegistry.PruneDestroyedForTests();
            }
        }

        [Test]
        public void Snapshot_ExternalSceneTopologyGenerationRebuildsOnceThenRemainsStable()
        {
            OmniSceneRendererRegistry.MarkDirty();
            _ = OmniSceneRendererRegistry.GetSnapshot();
            int fullRebuildCount = OmniSceneRendererRegistry.FullRebuildCount;

            OmniRenderCacheCoherency.Invalidate(
                OmniRenderCacheDomain.SceneTopology,
                OmniRenderCacheChangeReason.SceneTopologyChanged);
            for (int index = 0; index < 100; index++)
            {
                _ = OmniSceneRendererRegistry.GetSnapshot().Count;
            }

            Assert.That(
                OmniSceneRendererRegistry.FullRebuildCount,
                Is.EqualTo(fullRebuildCount + 1),
                "取りこぼしたScene世代は1回だけ再同期し、通常Repaintで再走査してはいけません。");
        }

        [Test]
        public void BoundaryCandidates_UnityRadialUnityQueriesDoNotMixModesOrRebuildForCameraOnlyChanges()
        {
            var root = new GameObject("OmniSceneRendererRegistryTests Logical Owner");
            root.AddComponent<LogicalTransform>();
            var child = new GameObject("OmniSceneRendererRegistryTests Logical Child");
            child.transform.SetParent(root.transform, false);
            child.transform.localPosition =
                Vector3.right * (OmniEditorSpatialBoundary.FloatLimit + 1.0f);
            Renderer renderer = child.AddComponent<MeshRenderer>();

            try
            {
                OmniSceneRendererRegistry.MarkDirty();
                OmniSceneRendererSnapshot unityA =
                    OmniSceneRendererRegistry.GetBoundaryCandidates(SceneViewWarpMode.Unity);
                int buildCount = OmniSceneRendererRegistry.BoundaryCandidateBuildCount;
                OmniSceneRendererSnapshot radial =
                    OmniSceneRendererRegistry.GetBoundaryCandidates(SceneViewWarpMode.Radial);
                OmniSceneRendererSnapshot unityB =
                    OmniSceneRendererRegistry.GetBoundaryCandidates(SceneViewWarpMode.Unity);

                Assert.That(Contains(unityA, renderer), Is.True);
                Assert.That(Contains(radial, renderer), Is.False,
                    "Radial modeへUnity modeの境界候補が混線しています。");
                Assert.That(Contains(unityB, renderer), Is.True);
                Assert.That(
                    OmniSceneRendererRegistry.BoundaryCandidateBuildCount,
                    Is.EqualTo(buildCount),
                    "mode切替やcamera側問い合わせだけで候補全再構築しています。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                OmniSceneRendererRegistry.MarkDirty();
            }
        }

        private static bool Contains(OmniSceneRendererSnapshot snapshot, Renderer expected)
        {
            for (int i = 0; i < snapshot.Count; i++)
            {
                if (snapshot[i] == expected)
                {
                    return true;
                }
            }

            return false;
        }

        [Test]
        public void IncrementalHierarchyChange_AddsRendererWithoutFullSceneRebuild()
        {
            OmniSceneRendererRegistry.MarkDirty();
            OmniSceneRendererRegistry.GetSnapshot();
            int rebuildCount = OmniSceneRendererRegistry.FullRebuildCount;
            var target = new GameObject("OmniSceneRendererRegistryTests Incremental Add");
            Renderer expected = target.AddComponent<MeshRenderer>();

            try
            {
                OmniSceneRendererRegistry.RefreshHierarchyForTests(target);
                OmniSceneRendererSnapshot snapshot = OmniSceneRendererRegistry.GetSnapshot();

                bool found = false;
                for (int i = 0; i < snapshot.Count; i++)
                {
                    if (snapshot[i] == expected)
                    {
                        found = true;
                        break;
                    }
                }

                Assert.That(found, Is.True);
                Assert.That(
                    OmniSceneRendererRegistry.FullRebuildCount,
                    Is.EqualTo(rebuildCount),
                    "単一Hierarchy変更でScene全Rendererを再検索してはいけません。");
            }
            finally
            {
                Object.DestroyImmediate(target);
                OmniSceneRendererRegistry.PruneDestroyedForTests();
            }
        }

        [Test]
        public void IncrementalDestroy_PrunesRendererWithoutFullSceneRebuild()
        {
            var target = new GameObject("OmniSceneRendererRegistryTests Incremental Destroy");
            target.AddComponent<MeshRenderer>();
            OmniSceneRendererRegistry.MarkDirty();
            OmniSceneRendererRegistry.GetSnapshot();
            int rebuildCount = OmniSceneRendererRegistry.FullRebuildCount;

            Object.DestroyImmediate(target);
            OmniSceneRendererRegistry.PruneDestroyedForTests();
            OmniSceneRendererSnapshot snapshot = OmniSceneRendererRegistry.GetSnapshot();

            for (int i = 0; i < snapshot.Count; i++)
            {
                Assert.That(snapshot[i], Is.Not.Null);
            }

            Assert.That(
                OmniSceneRendererRegistry.FullRebuildCount,
                Is.EqualTo(rebuildCount),
                "破棄通知の後始末でScene全Rendererを再検索してはいけません。");
        }

        [Test]
        public void RefreshUnchangedHierarchy_DoesNotReallocateSnapshot()
        {
            var target = new GameObject("OmniSceneRendererRegistryTests Stable Hierarchy");
            target.AddComponent<MeshRenderer>();

            try
            {
                OmniSceneRendererRegistry.MarkDirty();
                OmniSceneRendererRegistry.GetSnapshot();
                int snapshotRevision = OmniSceneRendererRegistry.SnapshotRevision;

                OmniSceneRendererRegistry.RefreshHierarchyForTests(target);
                OmniSceneRendererRegistry.GetSnapshot();

                Assert.That(
                    OmniSceneRendererRegistry.SnapshotRevision,
                    Is.EqualTo(snapshotRevision),
                    "所属不変のHierarchy通知でRenderer配列を再確保してはいけません。");
            }
            finally
            {
                Object.DestroyImmediate(target);
                OmniSceneRendererRegistry.PruneDestroyedForTests();
            }
        }

        [Test]
        public void IncrementalHierarchyChange_DoesNotTrackEditorOnlyRenderer()
        {
            var target = new GameObject("OmniSceneRendererRegistryTests Editor Only")
            {
                hideFlags = HideFlags.HideAndDontSave,
            };
            Renderer hiddenRenderer = target.AddComponent<MeshRenderer>();

            try
            {
                OmniSceneRendererRegistry.MarkDirty();
                OmniSceneRendererRegistry.GetSnapshot();
                OmniSceneRendererRegistry.RefreshHierarchyForTests(target);
                OmniSceneRendererSnapshot snapshot = OmniSceneRendererRegistry.GetSnapshot();

                for (int i = 0; i < snapshot.Count; i++)
                {
                    Assert.That(snapshot[i], Is.Not.SameAs(hiddenRenderer));
                }
            }
            finally
            {
                Object.DestroyImmediate(target);
                OmniSceneRendererRegistry.PruneDestroyedForTests();
            }
        }
    }
}
#endif
