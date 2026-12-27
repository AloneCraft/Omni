using Omni.Editor.Manager.Tests;
using NUnit.Framework;
using Omni.Editor.Overlay;
using Omni.Editor.State;
using UnityEngine;
using UnityEngine.Rendering;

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

        /// <summary>
        /// Scene BRGは非アクティブのRendererもresidentとして保持し、恒久抑止leaseから比較一覧へ戻ります。
        /// 一覧に残っても、変形前Shading・Wireframe・Pickingは実物と同じく描かず拾わないことを固定します
        /// （VFX-012で、非アクティブのFixtureが変形前とWireframeにだけ出ていた）。
        /// </summary>
        [Test]
        public void BrgOwnedRenderer_InactiveOrDisabled_IsNotDrawnButComesBack()
        {
            Assert.That(
                Omni.Logical.LinearReferenceMeshRenderer.IsDrawnComparisonTargetForTesting(m_Renderer),
                Is.True,
                "前提として、アクティブで有効なBRG所有Rendererは比較表示に描かれる必要があります。");

            m_Owner.SetActive(false);
            Assert.That(
                Omni.Logical.LinearReferenceMeshRenderer.IsEffectiveRadialTargetForTesting(m_Renderer),
                Is.True,
                "一覧はactiveで絞らない契約です（OmniComparisonTargetCatalogTests）。");
            Assert.That(
                Omni.Logical.LinearReferenceMeshRenderer.IsDrawnComparisonTargetForTesting(m_Renderer),
                Is.False,
                "非アクティブのRendererを比較表示に描いてはいけません。");

            m_Owner.SetActive(true);
            m_Renderer.enabled = false;
            Assert.That(
                Omni.Logical.LinearReferenceMeshRenderer.IsDrawnComparisonTargetForTesting(m_Renderer),
                Is.False,
                "無効のRendererを比較表示に描いてはいけません。");

            m_Renderer.enabled = true;
            Assert.That(
                Omni.Logical.LinearReferenceMeshRenderer.IsDrawnComparisonTargetForTesting(m_Renderer),
                Is.True,
                "有効に戻したら比較表示へ戻る必要があります。");
        }

        [Test]
        public void StandardProxy_InheritsSourceRendererLightingStateAndPropertyBlock()
        {
            var proxyObject = new GameObject("Standard comparison proxy test");
            MeshRenderer proxy = proxyObject.AddComponent<MeshRenderer>();
            var sourceBlock = new MaterialPropertyBlock();
            var copiedBlock = new MaterialPropertyBlock();
            int sourceValueId = Shader.PropertyToID("_OmniStandardProxySourceValue");

            try
            {
                m_Owner.layer = 2;
                m_Renderer.receiveShadows = false;
                m_Renderer.lightmapIndex = 5;
                m_Renderer.lightmapScaleOffset = new Vector4(0.25f, 0.5f, 0.125f, 0.375f);
#if !UNITY_6000_7_OR_NEWER
                m_Renderer.realtimeLightmapIndex = 7;
                m_Renderer.realtimeLightmapScaleOffset = new Vector4(0.75f, 0.25f, 0.5f, 0.125f);
#endif
                m_Renderer.lightProbeUsage = LightProbeUsage.CustomProvided;
                m_Renderer.reflectionProbeUsage = ReflectionProbeUsage.Simple;
                m_Renderer.renderingLayerMask = 0x12u;
                m_Renderer.sortingLayerID = 0;
                m_Renderer.sortingOrder = 17;
                m_Renderer.rendererPriority = 9;
                sourceBlock.SetFloat(sourceValueId, 42.5f);
                m_Renderer.SetPropertyBlock(sourceBlock);

                Omni.Logical.LinearReferenceMeshRenderer
                    .SynchronizeStandardProxyRendererStateForTesting(
                        m_Renderer,
                        proxy,
                        copiedBlock);

                Assert.That(proxy.gameObject.layer, Is.EqualTo(m_Owner.layer));
                Assert.That(proxy.receiveShadows, Is.EqualTo(m_Renderer.receiveShadows));
                Assert.That(proxy.lightmapIndex, Is.EqualTo(m_Renderer.lightmapIndex));
                Assert.That(proxy.lightmapScaleOffset, Is.EqualTo(m_Renderer.lightmapScaleOffset));
#if !UNITY_6000_7_OR_NEWER // 実時間ライトマップ(Enlighten)は 6.7 で非推奨なので、製品も写さない
                Assert.That(proxy.realtimeLightmapIndex, Is.EqualTo(m_Renderer.realtimeLightmapIndex));
                Assert.That(
                    proxy.realtimeLightmapScaleOffset,
                    Is.EqualTo(m_Renderer.realtimeLightmapScaleOffset));
#endif
                Assert.That(proxy.lightProbeUsage, Is.EqualTo(m_Renderer.lightProbeUsage));
                Assert.That(proxy.reflectionProbeUsage, Is.EqualTo(m_Renderer.reflectionProbeUsage));
                Assert.That(proxy.renderingLayerMask, Is.EqualTo(m_Renderer.renderingLayerMask));
                Assert.That(proxy.sortingOrder, Is.EqualTo(m_Renderer.sortingOrder));
                Assert.That(proxy.rendererPriority, Is.EqualTo(m_Renderer.rendererPriority));
                Assert.That(copiedBlock.GetFloat(sourceValueId), Is.EqualTo(42.5f));
                Assert.That(
                    proxy.shadowCastingMode,
                    Is.EqualTo(ShadowCastingMode.Off),
                    "比較proxyが元Rendererの影所有権まで引き継いではいけません。");
            }
            finally
            {
                Object.DestroyImmediate(proxyObject);
            }
        }

        /// <summary>
        /// 選択外の対象へ描く物が無い表示設定でだけ、比較表示が全対象の走査を省けることを固定します。
        /// 既定のStandard=None／Radial=Shadingで全対象を走査すると、大規模Sceneの操作が重くなります。
        /// </summary>
        [TestCase(OmniMeshDisplayMode.None, OmniMeshDisplayMode.Shading, false, false)]
        [TestCase(OmniMeshDisplayMode.None, OmniMeshDisplayMode.None, false, false)]
        [TestCase(OmniMeshDisplayMode.None, OmniMeshDisplayMode.Wireframe, false, true)]
        [TestCase(OmniMeshDisplayMode.Shading, OmniMeshDisplayMode.Shading, false, true)]
        [TestCase(OmniMeshDisplayMode.Wireframe, OmniMeshDisplayMode.None, false, true)]
        [TestCase(OmniMeshDisplayMode.None, OmniMeshDisplayMode.Shading, true, true)]
        public void DrawsUnselectedTargets_OnlyForModesThatDrawEveryTarget(
            OmniMeshDisplayMode standard,
            OmniMeshDisplayMode radial,
            bool connectionWire,
            bool expected)
        {
            Assert.That(
                Omni.Logical.LinearReferenceMeshRenderer.DrawsUnselectedTargets(
                    standard, radial, connectionWire),
                Is.EqualTo(expected));
        }
    }
}
