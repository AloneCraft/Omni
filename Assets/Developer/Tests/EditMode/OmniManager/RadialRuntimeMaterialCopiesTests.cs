using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Play中に元Materialの代わりに描く複製が、元Materialの変更に追従することを確かめます。
    /// </summary>
    public sealed class RadialRuntimeMaterialCopiesTests
    {
        private readonly List<Object> m_Objects = new();
        private RadialRuntimeMaterialCopies m_Copies;

        [SetUp]
        public void SetUp()
        {
            m_Copies = new RadialRuntimeMaterialCopies(" (Copy)");
        }

        [TearDown]
        public void TearDown()
        {
            m_Copies.DestroyAll();
            foreach (Object item in m_Objects)
            {
                Object.DestroyImmediate(item);
            }

            m_Objects.Clear();
        }

        /// <summary>元Materialへ書いた値は、種類によらず次のSyncで複製へ届きます。</summary>
        [Test]
        public void Sync_ChangedSource_ReachesCopy()
        {
            Material source = CreateSource();
            Material copy = m_Copies.GetOrCreate(source);
            Assert.That(copy, Is.Not.SameAs(source));
            Assert.That(copy.name, Is.EqualTo(source.name + " (Copy)"));

            source.SetColor("_BaseColor", Color.red);
            source.SetFloat("_Smoothness", 0.125f);
            source.SetTexture("_BaseMap", Texture2D.blackTexture);
            source.SetTextureScale("_BaseMap", new Vector2(2f, 3f));
            source.SetTextureOffset("_BaseMap", new Vector2(0.25f, 0.5f));
            source.EnableKeyword("_ALPHATEST_ON");
            source.SetShaderPassEnabled("DepthOnly", false);
            source.renderQueue = 2600;
            source.enableInstancing = true;
            m_Copies.Sync();

            Assert.That(m_Copies.GetOrCreate(source), Is.SameAs(copy), "同じ複製のまま");
            Assert.That(copy.GetColor("_BaseColor"), Is.EqualTo(Color.red));
            Assert.That(copy.GetFloat("_Smoothness"), Is.EqualTo(0.125f));
            Assert.That(copy.GetTexture("_BaseMap"), Is.SameAs(Texture2D.blackTexture));
            Assert.That(copy.GetTextureScale("_BaseMap"), Is.EqualTo(new Vector2(2f, 3f)));
            Assert.That(copy.GetTextureOffset("_BaseMap"), Is.EqualTo(new Vector2(0.25f, 0.5f)));
            Assert.That(copy.IsKeywordEnabled("_ALPHATEST_ON"), Is.True);
            Assert.That(copy.GetShaderPassEnabled("DepthOnly"), Is.False);
            Assert.That(copy.GetShaderPassEnabled("ShadowCaster"), Is.True);
            Assert.That(copy.renderQueue, Is.EqualTo(2600));
            Assert.That(copy.enableInstancing, Is.True);

            source.DisableKeyword("_ALPHATEST_ON");
            source.SetShaderPassEnabled("DepthOnly", true);
            source.SetTexture("_BaseMap", null);
            m_Copies.Sync();
            Assert.That(copy.IsKeywordEnabled("_ALPHATEST_ON"), Is.False);
            Assert.That(copy.GetShaderPassEnabled("DepthOnly"), Is.True);
            Assert.That(copy.GetTexture("_BaseMap"), Is.Null);
        }

        /// <summary>とても小さい変更も写します。Vector4の==は近い値を同じとみなすので、それでは比べません。</summary>
        [Test]
        public void Sync_TinyChange_ReachesCopy()
        {
            Material source = CreateSource();
            source.SetColor("_BaseColor", Color.black);
            Material copy = m_Copies.GetOrCreate(source);

            var tiny = new Color(1e-6f, 0f, 0f, 1f);
            source.SetColor("_BaseColor", tiny);
            m_Copies.Sync();

            Assert.That(copy.GetColor("_BaseColor").r, Is.EqualTo(source.GetColor("_BaseColor").r));
            Assert.That(copy.GetColor("_BaseColor").r, Is.GreaterThan(0f));
        }

        /// <summary>複製へ直接書いた値は、元Materialの別の値を変えても残します。同じ値は後から書いた方が出ます。</summary>
        [Test]
        public void Sync_ValueWrittenToCopy_StaysUntilSourceChangesThatValue()
        {
            Material source = CreateSource();
            Material copy = m_Copies.GetOrCreate(source);
            copy.SetColor("_BaseColor", Color.green);
            copy.EnableKeyword("_ALPHATEST_ON");
            copy.renderQueue = 2700;

            m_Copies.Sync();
            source.SetFloat("_Smoothness", 0.25f);
            m_Copies.Sync();
            Assert.That(copy.GetFloat("_Smoothness"), Is.EqualTo(0.25f));
            Assert.That(copy.GetColor("_BaseColor"), Is.EqualTo(Color.green));
            Assert.That(copy.IsKeywordEnabled("_ALPHATEST_ON"), Is.True);
            Assert.That(copy.renderQueue, Is.EqualTo(2700));

            source.SetColor("_BaseColor", Color.blue);
            m_Copies.Sync();
            Assert.That(copy.GetColor("_BaseColor"), Is.EqualTo(Color.blue));
        }

        /// <summary>元MaterialのShaderを替えたら、複製も同じShaderと値にします。その後の変更も届きます。</summary>
        [Test]
        public void Sync_SourceShaderReplaced_CopyFollows()
        {
            Material source = CreateSource();
            Material copy = m_Copies.GetOrCreate(source);

            source.shader = Shader.Find("Universal Render Pipeline/Unlit");
            source.SetColor("_BaseColor", Color.red);
            m_Copies.Sync();
            Assert.That(copy.shader, Is.SameAs(source.shader));
            Assert.That(copy.GetColor("_BaseColor"), Is.EqualTo(Color.red));

            source.SetColor("_BaseColor", Color.blue);
            m_Copies.Sync();
            Assert.That(copy.GetColor("_BaseColor"), Is.EqualTo(Color.blue));
        }

        /// <summary>複製のShaderを直接替えても、元Materialの変更で誤りを出しません。</summary>
        [Test]
        public void Sync_CopyShaderReplacedDirectly_KeepsItAndCopiesMatchingValues()
        {
            Material source = CreateSource();
            Material copy = m_Copies.GetOrCreate(source);
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
            copy.shader = unlit;

            source.SetColor("_BaseColor", Color.red);
            source.EnableKeyword("_ALPHATEST_ON");
            m_Copies.Sync();

            Assert.That(copy.shader, Is.SameAs(unlit));
            Assert.That(copy.GetColor("_BaseColor"), Is.EqualTo(Color.red));
            UnityEngine.TestTools.LogAssert.NoUnexpectedReceived();
        }

        /// <summary>元Materialが多いときは数回に分けて確かめます。続けて変わるMaterialは毎回写します。</summary>
        [Test]
        public void Sync_ManySources_AllArriveWithinEightRoundsAndRepeatedChangeIsImmediate()
        {
            Material first = CreateSource();
            var sources = new List<Material>();
            for (int index = 0; index < 700; index++)
            {
                var source = new Material(first) { name = "Source " + index };
                m_Objects.Add(source);
                sources.Add(source);
                m_Copies.GetOrCreate(source);
            }

            foreach (Material source in sources)
            {
                source.SetFloat("_Smoothness", 0.125f);
            }

            for (int round = 0; round < 8; round++)
            {
                m_Copies.Sync();
            }

            Assert.That(sources.Count(source => m_Copies.GetOrCreate(source).GetFloat("_Smoothness") != 0.125f), Is.Zero);
            foreach (float value in new[] { 0.25f, 0.375f, 0.5f })
            {
                sources[699].SetFloat("_Smoothness", value);
                m_Copies.Sync();
                Assert.That(m_Copies.GetOrCreate(sources[699]).GetFloat("_Smoothness"), Is.EqualTo(value));
            }
        }

        /// <summary>破棄された元Materialと複製があっても止まりません。複製は次に使うときに、いまの値で作り直します。</summary>
        [Test]
        public void GetOrCreate_DestroyedCopy_IsRecreatedWithCurrentValues()
        {
            Material source = CreateSource();
            Material gone = CreateSource();
            Material copy = m_Copies.GetOrCreate(source);
            m_Copies.GetOrCreate(gone);
            Object.DestroyImmediate(gone);
            Object.DestroyImmediate(copy);
            source.SetColor("_BaseColor", Color.red);

            m_Copies.Sync();
            Material recreated = m_Copies.GetOrCreate(source);

            Assert.That(recreated != null, Is.True);
            Assert.That(recreated.GetColor("_BaseColor"), Is.EqualTo(Color.red));
            m_Copies.DestroyAll();
            Assert.That(m_Copies.Count, Is.Zero);
            Assert.That(recreated == null, Is.True);
            Assert.That(source != null, Is.True);
        }

        private Material CreateSource()
        {
            var source = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Source" };
            m_Objects.Add(source);
            return source;
        }
    }
}
