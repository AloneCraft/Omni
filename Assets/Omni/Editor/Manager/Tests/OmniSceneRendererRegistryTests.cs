using NUnit.Framework;
using Omni.Editor.SceneViewLogical;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="OmniSceneRendererRegistry"/>がScene Viewの遮蔽候補を安全に保持する回帰テストです。
    /// </summary>
    public sealed class OmniSceneRendererRegistryTests
    {
        [Test]
        public void GetSnapshot_RebuildsAfterDirtyAndContainsActiveRenderer()
        {
            var target = new GameObject("OmniSceneRendererRegistryTests Active Renderer");
            Renderer expected = target.AddComponent<MeshRenderer>();

            try
            {
                OmniSceneRendererRegistry.MarkDirty();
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
            }
            finally
            {
                Object.DestroyImmediate(target);
                OmniSceneRendererRegistry.MarkDirty();
            }
        }

        [Test]
        public void Enumerate_RebuildsWhenSnapshotContainsDestroyedReference()
        {
            var target = new GameObject("OmniSceneRendererRegistryTests Destroyed Renderer");
            target.AddComponent<MeshRenderer>();
            OmniSceneRendererRegistry.MarkDirty();
            Assert.That(OmniSceneRendererRegistry.GetSnapshot().Count, Is.GreaterThan(0));

            Object.DestroyImmediate(target);
            OmniSceneRendererRegistry.MarkDirty();

            try
            {
                OmniSceneRendererSnapshot snapshot = OmniSceneRendererRegistry.GetSnapshot();
                for (int i = 0; i < snapshot.Count; i++)
                {
                    Assert.That(snapshot[i], Is.Not.Null,
                        "破棄済みRendererをスナップショットから返してはいけません。");
                }
            }
            finally
            {
                OmniSceneRendererRegistry.MarkDirty();
            }
        }

        [Test]
        public void SpatialBoundary_DoesNotScanRenderersInCameraHotPath()
        {
            string boundaryPath = System.IO.Path.Combine(
                Application.dataPath, "Omni", "Editor", "SceneViewLogical",
                "OmniEditorSpatialBoundary.cs");
            Assert.That(System.IO.File.Exists(boundaryPath), Is.True,
                "Boundary source must be available for the static hot-path contract.");
            string source = System.IO.File.ReadAllText(boundaryPath);
            StringAssert.DoesNotContain("FindObjectsByType<Renderer>", source);
            StringAssert.DoesNotContain("FindObjectsOfType<Renderer>", source);
            StringAssert.DoesNotContain("OmniSceneRendererRegistry.GetSnapshot()", source,
                "Camera Boundaryが全Renderer membershipスナップショットへ戻っています。");
            StringAssert.Contains("OmniSceneRendererRegistry.GetBoundaryCandidates(mode)", source,
                "Camera Boundaryはmode別の派生候補だけを参照する必要があります。");
        }
    }

}
