using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Omni.BatchRendering.Tests
{
    /// <summary>PlayerへScene単位で埋め込むBRG Material対応表を検証します。</summary>
    [TestFixture]
    public sealed class RadialBrgSceneManifestTests
    {
        private readonly List<Object> m_Objects = new();
        private RadialSceneBatchManifestTestState m_PreviousManifestState;

        [SetUp]
        public void SetUp()
        {
            m_PreviousManifestState =
                RadialSceneBatchRendererService.CaptureManifestStateForTests();
            RadialSceneBatchRendererService.ResetManifestStateForTests();
        }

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
            RadialSceneBatchRendererService.ResetManifestStateForTests();
            RadialSceneBatchRendererService.RestoreManifestStateForTests(
                m_PreviousManifestState);
        }

        /// <summary>加算Scene間で同じ正本Materialを参照しても一つへ統合します。</summary>
        [Test]
        public void MergeSceneManifests_DeduplicatesSameSourceMaterial()
        {
            Material source = CreateMaterial("Garden Source");
            Material sidecar = CreateMaterial("Garden Sidecar");
            RadialBrgSceneManifest first = CreateSceneManifest(source, sidecar, "hash");
            RadialBrgSceneManifest second = CreateSceneManifest(source, sidecar, "hash");

            Assert.That(
                RadialBrgMaterialManifest.TryCreateMerged(
                    new[] { first, second }, out RadialBrgMaterialManifest merged,
                    out string reason),
                Is.True,
                reason);
            m_Objects.Add(merged);
            Assert.That(merged.Entries.Count, Is.EqualTo(1));
        }

        /// <summary>Scene Manifestの有効化と無効化が登録・解除へ一度だけ反映されます。</summary>
        [Test]
        public void SceneManifest_EnableDisableRegistersAndUnregisters()
        {
            Material source = CreateMaterial("Garden Source");
            Material sidecar = CreateMaterial("Garden Sidecar");
            RadialBrgSceneManifest manifest = CreateSceneManifest(source, sidecar, "hash");

            Assert.That(
                RadialSceneBatchRendererService.RegisteredSceneManifestCountForTests,
                Is.EqualTo(1));

            manifest.enabled = false;
            Assert.That(
                RadialSceneBatchRendererService.RegisteredSceneManifestCountForTests,
                Is.Zero);

            manifest.enabled = true;
            Assert.That(
                RadialSceneBatchRendererService.RegisteredSceneManifestCountForTests,
                Is.EqualTo(1));
        }

        private Material CreateMaterial(string name)
        {
            var material = new Material(Shader.Find("Hidden/InternalErrorShader"))
            {
                name = name
            };
            m_Objects.Add(material);
            return material;
        }

        private RadialBrgSceneManifest CreateSceneManifest(
            Material source,
            Material sidecar,
            string dependencyHash)
        {
            var owner = new GameObject("BRG Scene Manifest Test");
            owner.SetActive(false);
            m_Objects.Add(owner);
            RadialBrgSceneManifest manifest = owner.AddComponent<RadialBrgSceneManifest>();
            var entry = new RadialBrgMaterialManifestEntry();
            entry.Initialize(source, sidecar, dependencyHash);
            manifest.InitializeForBuild(
                new List<RadialBrgMaterialManifestEntry> { entry });
            owner.SetActive(true);
            return manifest;
        }
    }
}
