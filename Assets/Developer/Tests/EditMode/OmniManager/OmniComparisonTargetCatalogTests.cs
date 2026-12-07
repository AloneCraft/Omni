using System.Collections.Generic;
using NUnit.Framework;
using Omni.Editor.Overlay;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Standard/Radial比較表示がLegacy、BRG、Terrainを一つの操作スナップショットへ
    /// 統合する規約を固定します。
    /// </summary>
    [TestFixture]
    public sealed class OmniComparisonTargetCatalogTests
    {
        private readonly List<GameObject> m_Objects = new();

        [TearDown]
        public void TearDown()
        {
            for (int index = m_Objects.Count - 1; index >= 0; index--)
            {
                if (m_Objects[index] != null)
                {
                    Object.DestroyImmediate(m_Objects[index]);
                }
            }

            m_Objects.Clear();
        }

        /// <summary>
        /// Legacy順を保った後にBRG所有対象を追加し、同一Rendererとnullを重複させないことを
        /// 固定します。
        /// </summary>
        [Test]
        public void RefreshFromSources_Renderers_MergesInStableOrderWithoutDuplicates()
        {
            Renderer legacyA = CreateRenderer("Legacy A");
            Renderer shared = CreateRenderer("Shared");
            Renderer brgB = CreateRenderer("BRG B");
            var catalog = new OmniComparisonTargetCatalog();

            catalog.RefreshFromSources(
                new Renderer[] { legacyA, null, shared, legacyA },
                new Renderer[] { shared, brgB, null, brgB },
                System.Array.Empty<Terrain>());

            Assert.That(catalog.Renderers, Is.EqualTo(new[] { legacyA, shared, brgB }));
            Assert.That(catalog.Contains(legacyA), Is.True);
            Assert.That(catalog.Contains(shared), Is.True);
            Assert.That(catalog.Contains(brgB), Is.True);
            Assert.That(catalog.HasTargets, Is.True);
        }

        /// <summary>
        /// Terrainは元の列挙順と重複を描画側へそのまま公開しつつ、受け入れ判定では
        /// HashSetの同一性規約を使う現在挙動を固定します。
        /// </summary>
        [Test]
        public void RefreshFromSources_Terrains_PreservesEnumerationAndBuildsLookup()
        {
            Terrain terrainA = CreateTerrain("Terrain A");
            Terrain terrainB = CreateTerrain("Terrain B");
            var catalog = new OmniComparisonTargetCatalog();

            catalog.RefreshFromSources(
                System.Array.Empty<Renderer>(),
                System.Array.Empty<Renderer>(),
                new Terrain[] { terrainA, null, terrainB, terrainA });

            Assert.That(catalog.Terrains, Is.EqualTo(new[] { terrainA, terrainB, terrainA }));
            Assert.That(catalog.Contains(terrainA), Is.True);
            Assert.That(catalog.Contains(terrainB), Is.True);
            Assert.That(catalog.HasTargets, Is.True);
        }

        /// <summary>
        /// enabledは描画・選択consumerが判定するためcatalog収集条件にせず、
        /// Unity上で破棄済みとなった参照だけを除く従来契約を固定します。
        /// </summary>
        [Test]
        public void RefreshFromSources_DisabledRemainAndDestroyedAreDropped()
        {
            Renderer disabledRenderer = CreateRenderer("Disabled Renderer");
            disabledRenderer.enabled = false;
            Renderer destroyedRenderer = CreateRenderer("Destroyed Renderer");
            Object.DestroyImmediate(destroyedRenderer.gameObject);
            Terrain disabledTerrain = CreateTerrain("Disabled Terrain");
            disabledTerrain.enabled = false;
            Terrain destroyedTerrain = CreateTerrain("Destroyed Terrain");
            Object.DestroyImmediate(destroyedTerrain.gameObject);
            var catalog = new OmniComparisonTargetCatalog();

            catalog.RefreshFromSources(
                new[] { destroyedRenderer, disabledRenderer },
                System.Array.Empty<Renderer>(),
                new[] { destroyedTerrain, disabledTerrain });

            Assert.That(catalog.Renderers, Is.EqualTo(new[] { disabledRenderer }));
            Assert.That(catalog.Terrains, Is.EqualTo(new[] { disabledTerrain }));
            Assert.That(catalog.Contains(disabledRenderer), Is.True);
            Assert.That(catalog.Contains(disabledTerrain), Is.True);
        }

        [Test]
        public void RefreshFromSources_EmptySources_ClearsPreviousSnapshotAndAdvancesRevision()
        {
            Renderer renderer = CreateRenderer("Previous Renderer");
            var catalog = new OmniComparisonTargetCatalog();
            catalog.RefreshFromSources(
                new[] { renderer },
                System.Array.Empty<Renderer>(),
                System.Array.Empty<Terrain>());
            ulong previousRevision = catalog.Revision;

            catalog.RefreshFromSources(null, null, null);

            Assert.That(catalog.Renderers, Is.Empty);
            Assert.That(catalog.Terrains, Is.Empty);
            Assert.That(catalog.HasTargets, Is.False);
            Assert.That(catalog.Contains(renderer), Is.False);
            Assert.That(catalog.Revision, Is.GreaterThan(previousRevision));
        }

        private Renderer CreateRenderer(string name)
        {
            var owner = new GameObject(name);
            m_Objects.Add(owner);
            return owner.AddComponent<MeshRenderer>();
        }

        private Terrain CreateTerrain(string name)
        {
            var owner = new GameObject(name);
            m_Objects.Add(owner);
            return owner.AddComponent<Terrain>();
        }
    }
}
