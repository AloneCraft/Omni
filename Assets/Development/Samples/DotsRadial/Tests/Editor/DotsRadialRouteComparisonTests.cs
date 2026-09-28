using System.Collections.Generic;
using NUnit.Framework;
using Omni.Development.DotsRadial.Editor;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Development.DotsRadial.Tests
{
    /// <summary>
    /// 経路比較Sceneで、GameObject版とDOTS版が同じ展示集合・Material・Mesh・Logical姿勢を
    /// 持ち、GameObject版が製品の通常Renderer経路（Scene BRG対象外）に残ることを確認します。
    /// </summary>
    public sealed class DotsRadialRouteComparisonTests
    {
        private SceneSetup[] m_PreviousSceneSetup;

        [SetUp]
        public void SetUp()
        {
            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
            m_PreviousSceneSetup = EditorSceneManager.GetSceneManagerSetup();
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Assert.That(SceneManager.GetSceneAt(index).isDirty, Is.False,
                    "編集中のSceneを差し替えるテストではdirtyなSceneを保存せず保護します。");
            }
        }

        [TearDown]
        public void TearDown()
        {
            if (m_PreviousSceneSetup != null && m_PreviousSceneSetup.Length > 0 &&
                !string.IsNullOrEmpty(m_PreviousSceneSetup[0].path))
            {
                EditorSceneManager.RestoreSceneManagerSetup(m_PreviousSceneSetup);
            }
        }

        [Test]
        public void ComparisonCatalog_ContainsDarkExhibitsAndControlsWithoutRenderer2D()
        {
            DotsRadialCatalogAsset catalog =
                AssetDatabase.LoadAssetAtPath<DotsRadialCatalogAsset>(
                    DotsRadialSampleBuilder.CatalogPath);
            Assert.That(catalog, Is.Not.Null);
            var ids = new HashSet<string>();
            foreach (int index in DotsRadialSampleBuilder.ComparisonCatalogIndices)
            {
                DotsRadialCatalogAsset.Entry entry = catalog.Entries[index];
                Assert.That(entry.Route, Is.Not.EqualTo(DotsRadialRenderRoute.Renderer2D));
                Assert.That(ids.Add(entry.Id), Is.True, entry.Id);
            }

            // 暗く見えた展示（03,04,06,07〜10,13〜15）と、色の安定した対照（02,05）です。
            Assert.That(ids, Is.EquivalentTo(new[]
            {
                "02", "03", "04", "05", "06", "07", "08", "09", "10", "13", "14", "15",
            }));
        }

        [Test]
        public void ComparisonScene_GameObjectRouteMatchesDotsSubsetAndStaysOffSceneBrg()
        {
            DotsRadialCatalogAsset catalog =
                AssetDatabase.LoadAssetAtPath<DotsRadialCatalogAsset>(
                    DotsRadialSampleBuilder.CatalogPath);
            Assert.That(catalog, Is.Not.Null);
            Scene scene = EditorSceneManager.OpenScene(
                DotsRadialSampleBuilder.ComparisonScenePath, OpenSceneMode.Single);
            DotsRadialRouteComparison comparison = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                comparison ??= root.GetComponentInChildren<DotsRadialRouteComparison>(true);
            }

            Assert.That(comparison, Is.Not.Null);
            Assert.That(comparison.DotsRoute, Is.Not.Null);
            Assert.That(comparison.GameObjectRoute, Is.Not.Null);
            Assert.That(comparison.GameObjectRoute.activeInHierarchy, Is.True,
                "非activeでは除外マーカーが無効になり、共有BRG sidecarが生成されます。");

            MeshRenderer[] renderers =
                comparison.GameObjectRoute.GetComponentsInChildren<MeshRenderer>(true);
            Assert.That(renderers.Length,
                Is.EqualTo(DotsRadialSampleBuilder.ComparisonCatalogIndices.Length));
            for (int index = 0; index < renderers.Length; index++)
            {
                DotsRadialCatalogAsset.Entry entry =
                    catalog.Entries[DotsRadialSampleBuilder.ComparisonCatalogIndices[index]];
                MeshRenderer renderer = renderers[index];
                Assert.That(renderer.sharedMaterial, Is.SameAs(entry.Material), entry.Id);
                Assert.That(renderer.GetComponent<MeshFilter>().sharedMesh,
                    Is.SameAs(entry.Mesh), entry.Id);
                Assert.That(renderer.GetComponent<
                        Omni.BatchRendering.RadialSceneBatchRendererExclusion>(),
                    Is.Not.Null, entry.Id);

                Omni.Logical.Transform logical = renderer.GetComponent<Omni.Logical.Transform>();
                Assert.That(logical, Is.Not.Null, entry.Id);
                Assert.That(entry.TryGetLogicalPosition(out Omni.Logical.Position3 expected),
                    Is.True);
                Assert.That(expected.TryToFloat3(out float3 expectedPosition), Is.True);
                Assert.That(logical.TryGetWorld(
                        out Omni.Logical.Position3 world, out Omni.Logical.Quaternion _,
                        out Omni.Logical.Scalar _), Is.True, entry.Id);
                Assert.That(world.TryToFloat3(out float3 worldPosition), Is.True);
                Assert.That(math.distance(worldPosition, expectedPosition),
                    Is.LessThan(1.0e-4f), entry.Id);
                Assert.That(renderer.transform.lossyScale.x,
                    Is.EqualTo(entry.LogicalScale.x).Within(1.0e-4f), entry.Id);
                Assert.That(renderer.transform.lossyScale.y,
                    Is.EqualTo(entry.LogicalScale.y).Within(1.0e-4f), entry.Id);
            }
        }
    }
}
