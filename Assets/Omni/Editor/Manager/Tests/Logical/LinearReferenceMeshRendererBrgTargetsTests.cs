using Omni.Editor.Manager.Tests;
using NUnit.Framework;
using Omni.Editor.Overlay;
using UnityEngine;

namespace Omni.Logical
{
    /// <summary>
    /// BRGが所有するAuthoring RendererもStandard/Radial比較表示の対象に残ることを固定します。
    /// </summary>
    [TestFixture]
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.Manager.Tests", sourceAssembly: null, sourceClassName: "LogicalLinearReferenceMeshRendererBrgTargetsTests")]
    public sealed class LinearReferenceMeshRendererBrgTargetsTests
    {
        private GameObject m_Owner;
        private Mesh m_Mesh;
        private MeshRenderer m_Renderer;
        private RadialRendererSuppressionLease m_Lease;

        [SetUp]
        public void SetUp()
        {
            m_Owner = new GameObject("BRG comparison target");
            MeshFilter filter = m_Owner.AddComponent<MeshFilter>();
            m_Renderer = m_Owner.AddComponent<MeshRenderer>();
            m_Mesh = new Mesh
            {
                name = "BRG comparison target mesh",
                vertices = new[]
                {
                    global::UnityEngine.Vector3.zero,
                    global::UnityEngine.Vector3.right,
                    global::UnityEngine.Vector3.up,
                },
                triangles = new[] { 0, 1, 2 },
            };
            filter.sharedMesh = m_Mesh;

            // Scene BRGが所有権を取得した直後と同じ状態を作ります。Legacy Targetsからは
            // 除外されますが、比較表示は恒久抑止レジストリからAuthoring正本を回収します。
            RadialGlobalRenderSystem.SetWarpExcluded(m_Renderer, true);
            m_Lease = RadialRendererSuppressionRegistry.AcquirePersistent(m_Renderer);
        }

        [TearDown]
        public void TearDown()
        {
            RadialRendererSuppressionRegistry.ReleasePersistent(m_Lease);
            if (m_Renderer != null)
            {
                RadialGlobalRenderSystem.SetWarpExcluded(m_Renderer, false);
            }

            if (m_Mesh != null)
            {
                Object.DestroyImmediate(m_Mesh);
            }

            if (m_Owner != null)
            {
                Object.DestroyImmediate(m_Owner);
            }

            RadialGlobalRenderSystem.MarkDirty();
        }

        [Test]
        public void BrgOwnedRenderer_RemainsEffectiveComparisonTarget()
        {
            Assert.That(
                RadialGlobalRenderSystem.IsWarpExcluded(m_Renderer),
                Is.True,
                "前提としてBRG所有RendererはLegacy収集から除外されている必要があります。");
            Assert.That(
                Omni.Logical.LinearReferenceMeshRenderer.IsEffectiveRadialTargetForTesting(m_Renderer),
                Is.True,
                "BRG所有のAuthoring Rendererを比較表示の実効一覧へ戻す必要があります。");
            Assert.That(
                Omni.Logical.LinearReferenceMeshRenderer.HasEffectiveComparisonTargets(),
                Is.True,
                "BRG対象だけのSceneを「Radial対象なし」と警告してはいけません。");
        }
    }
}