using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>シーンの Radial マテリアル適用状態の数え方を検証します。</summary>
    [TestFixture]
    public sealed class RadialSceneMaterialStateTests
    {
        private const string ExemptMaterialPath =
            "Packages/com.unity.render-pipelines.universal/Runtime/Materials/Sprite-Lit-Default.mat";

        private GameObject m_Object;
        private OmniMaterialShaderMappingStore m_Store;

        [SetUp]
        public void SetUp()
        {
            this.m_Store = ScriptableObject.CreateInstance<OmniMaterialShaderMappingStore>();
            OmniMaterialShaderSwitchService.SetStoreForTests(this.m_Store);
        }

        [TearDown]
        public void TearDown()
        {
            if (this.m_Object != null)
            {
                Object.DestroyImmediate(this.m_Object);
                this.m_Object = null;
            }
            if (this.m_Store != null)
            {
                OmniMaterialShaderSwitchService.SetStoreForTests(null);
                Object.DestroyImmediate(this.m_Store);
                this.m_Store = null;
            }
        }

        /// <summary>切替の計画が変換対象から外すマテリアルは、「変換できていない標準」として数えません。</summary>
        [Test]
        public void Scan()
        {
            {
                // URP の 2D Shader（exempt）。数えると IsFullyRadial が永久に満たされず、切替が必ず巻き戻される。
                Material exempt = AssetDatabase.LoadAssetAtPath<Material>(ExemptMaterialPath);
                Assert.That(exempt, Is.Not.Null, ExemptMaterialPath);
                Assert.That(OmniRadialExemptShaders.IsExempt(exempt.shader), Is.True);

                RadialSceneState before = RadialSceneMaterialState.Scan();
                this.m_Object = GameObject.CreatePrimitive(PrimitiveType.Cube);
                this.m_Object.GetComponent<MeshRenderer>().sharedMaterial = exempt;
                RadialSceneState after = RadialSceneMaterialState.Scan();

                Assert.That(after.StandardSlots, Is.EqualTo(before.StandardSlots));
                Assert.That(after.ApplicableSlots, Is.EqualTo(before.ApplicableSlots));
                Assert.That(after.AppliedSlots, Is.EqualTo(before.AppliedSlots));
            }
        }
    }
}
