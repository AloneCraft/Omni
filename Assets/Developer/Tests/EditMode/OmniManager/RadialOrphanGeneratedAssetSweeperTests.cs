using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 元を失った <c>Assets/Radial</c> 生成物の掃除（<see cref="RadialOrphanGeneratedAssetSweeper"/>）を検証します。
    /// 元が消えたと証明できる・どこからも参照されていない生成物だけを消し、参照中と判定不能は残すことが不変条件です。
    /// </summary>
    [TestFixture]
    public class RadialOrphanGeneratedAssetSweeperTests
    {
        private const string SourceRoot = "Assets/__OrphanSweepTests";
        private const string ProjectRoot = "Assets/Radial/Project/__OrphanSweepTests";
        private const string UserRoot = "Assets/Radial/User/__OrphanSweepTests";
        private const string BrgSidecarPath =
            "Assets/Radial/BRG/Materials/0123456789abcdef0123456789abcdef_BRG.mat";
        private const string MissingGuid = "fedcba9876543210fedcba9876543210";

        private string m_ManifestPath;
        private OmniMaterialShaderMappingStore m_Store;

        [SetUp]
        public void SetUp()
        {
            m_ManifestPath = Path.Combine(Path.GetTempPath(), "OmniOrphanSweepTests.manifest.json");
            File.Delete(m_ManifestPath);
            OmniGuidManifest.SetManifestPathsForTests(m_ManifestPath, null);
            m_Store = ScriptableObject.CreateInstance<OmniMaterialShaderMappingStore>();
            RadialOrphanGeneratedAssetSweeper.SetStoreForTests(m_Store, true);
            RadialOrphanGeneratedAssetSweeper.SetPathFiltersForTests(
                SourceRoot + "/", ProjectRoot + "/", UserRoot + "/", BrgSidecarPath);
            RadialOrphanGeneratedAssetSweeper.SetTrashOverrideForTests((paths, failed) =>
            {
                foreach (string path in paths)
                    if (!AssetDatabase.DeleteAsset(path)) failed.Add(path);
                return failed.Count == 0;
            });
            CreateFolder(SourceRoot);
            CreateFolder(ProjectRoot);
            CreateFolder(UserRoot);
            CreateFolder("Assets/Radial/BRG/Materials");
        }

        [TearDown]
        public void TearDown()
        {
            RadialOrphanGeneratedAssetSweeper.SetTrashOverrideForTests(null);
            RadialOrphanGeneratedAssetSweeper.SetPathFiltersForTests(null);
            RadialOrphanGeneratedAssetSweeper.SetStoreForTests(null, false);
            OmniGuidManifest.SetManifestPathsForTests(null, null);
            Object.DestroyImmediate(m_Store);
            AssetDatabase.DeleteAsset(SourceRoot);
            AssetDatabase.DeleteAsset(ProjectRoot);
            AssetDatabase.DeleteAsset(UserRoot);
            AssetDatabase.DeleteAsset(BrgSidecarPath);
            File.Delete(m_ManifestPath);
        }

        [Test]
        public void TryClassify_OnlyAllowListedGeneratedAssets()
        {
            //削除対象になり得るのは許可リストの分類だけであることのテスト
            Assert.IsTrue(RadialOrphanGeneratedAssetSweeper.TryClassify(
                "Assets/Radial/Project/A/B.mat", out var kind));
            Assert.That(kind, Is.EqualTo(RadialOrphanGeneratedAssetSweeper.Kind.LegacyMaterialCopy));
            Assert.IsTrue(RadialOrphanGeneratedAssetSweeper.TryClassify(
                "Assets/Radial/User/A/Graph.shadergraph", out kind));
            Assert.That(kind, Is.EqualTo(RadialOrphanGeneratedAssetSweeper.Kind.UserShader));
            Assert.IsTrue(RadialOrphanGeneratedAssetSweeper.TryClassify(
                "Assets/Radial/User/A/Graph_Materials/Graph.mat", out kind));
            Assert.That(kind, Is.EqualTo(RadialOrphanGeneratedAssetSweeper.Kind.LegacyMaterialCopy));
            //Packages由来のShader／Shader GraphはRadial/Packagesに置かれ、Assets由来と同じ分類で掃除の対象になる
            Assert.IsTrue(RadialOrphanGeneratedAssetSweeper.TryClassify(
                "Assets/Radial/Packages/com.unity.x/Shaders/Lit.shader", out kind));
            Assert.That(kind, Is.EqualTo(RadialOrphanGeneratedAssetSweeper.Kind.UserShader));
            Assert.IsTrue(RadialOrphanGeneratedAssetSweeper.TryClassify(
                "Assets/Radial/Packages/com.unity.x/ShaderGraph/Decal.shadergraph", out kind));
            Assert.That(kind, Is.EqualTo(RadialOrphanGeneratedAssetSweeper.Kind.UserShader));
            Assert.IsTrue(RadialOrphanGeneratedAssetSweeper.TryClassify(BrgSidecarPath, out kind));
            Assert.That(kind, Is.EqualTo(RadialOrphanGeneratedAssetSweeper.Kind.BrgSidecar));
            Assert.IsTrue(RadialOrphanGeneratedAssetSweeper.TryClassify(
                "Assets/Radial/ManagedBuiltInMaterials/BuiltIn_0123456789abcdef.mat", out kind));
            Assert.That(kind, Is.EqualTo(RadialOrphanGeneratedAssetSweeper.Kind.ManagedMaterial));

            foreach (string path in new[]
                     {
                         "Assets/Radial/Mappings/MaterialShaderMappings.asset",
                         "Assets/Radial/Resources/RadialBakeRegistry.asset",
                         "Assets/Radial/Bake/Lit.RadialBake.asset",
                         "Assets/Radial/PlanetSurfaceBuild/WebGpuStandard/MoonProcedural.WebGpu.mat",
                         "Assets/Radial/BRG/Editor/RadialBrgMaterialManifest.asset",
                         "Assets/Radial/BRG/Hlsl/TerrainLitInput_0123.hlsl",
                         "Assets/Radial/BRG/Materials/NotAGuid_BRG.mat",
                         "Assets/Radial/User/A/NotEmbedded.mat",
                         "Assets/Radial/Tests/X.mat",
                         "Assets/Scenes/X.mat",
                     })
            {
                Assert.IsFalse(RadialOrphanGeneratedAssetSweeper.TryClassify(path, out _), path);
            }
        }

        [Test]
        public void UnreferencedOrphanCopy_IsTrashedAndManifestEntryRemoved()
        {
            //元が消えた参照の無い旧コピーと、生成物も元も消えたmanifestエントリが掃除されるテスト
            string orphan = ProjectRoot + "/Orphan.mat";
            string gone = ProjectRoot + "/Gone.mat";
            CreateMaterial(orphan, LitShader());
            WriteManifest(
                (orphan, AssetDatabase.AssetPathToGUID(orphan), MissingGuid),
                (gone, "00112233445566778899aabbccddeeff", MissingGuid));

            RadialOrphanGeneratedAssetSweeper.Plan plan = RadialOrphanGeneratedAssetSweeper.CollectPlan();
            AssertDecision(plan, orphan, RadialOrphanGeneratedAssetSweeper.Decision.Delete);
            CollectionAssert.Contains(plan.ManifestEntriesToRemove, gone);

            RadialOrphanGeneratedAssetSweeper.Result result = RadialOrphanGeneratedAssetSweeper.Execute(plan);
            CollectionAssert.Contains(result.Trashed, orphan);
            Assert.IsNull(AssetDatabase.LoadAssetAtPath<Material>(orphan));
            Assert.IsFalse(OmniGuidManifest.HasEntry(orphan));
            Assert.IsFalse(OmniGuidManifest.HasEntry(gone));
        }

        [Test]
        public void ReferencedOrphanCopy_IsKeptWithReferrer()
        {
            //元が消えていても、候補以外から参照されていれば残し参照元を報告するテスト
            string orphan = ProjectRoot + "/Referenced.mat";
            Material material = CreateMaterial(orphan, LitShader());
            string prefabPath = SourceRoot + "/Referrer.prefab";
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                go.GetComponent<MeshRenderer>().sharedMaterial = material;
                PrefabUtility.SaveAsPrefabAsset(go, prefabPath);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }

            RadialOrphanGeneratedAssetSweeper.Plan plan = RadialOrphanGeneratedAssetSweeper.CollectPlan();
            RadialOrphanGeneratedAssetSweeper.Item item =
                AssertDecision(plan, orphan, RadialOrphanGeneratedAssetSweeper.Decision.KeptReferenced);
            CollectionAssert.Contains(item.Referrers, prefabPath);

            RadialOrphanGeneratedAssetSweeper.Execute(plan);
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<Material>(orphan));
        }

        [Test]
        public void Execute_RechecksNewUnsavedSceneAndSavedPrefabReferences()
        {
            string scenePath = ProjectRoot + "/SceneMaterial.mat";
            string prefabPath = ProjectRoot + "/PrefabMaterial.mat";
            Material sceneMaterial = CreateMaterial(scenePath, LitShader());
            Material prefabMaterial = CreateMaterial(prefabPath, LitShader());
            RadialOrphanGeneratedAssetSweeper.Plan plan = RadialOrphanGeneratedAssetSweeper.CollectPlan();
            AssertDecision(plan, scenePath, RadialOrphanGeneratedAssetSweeper.Decision.Delete);
            AssertDecision(plan, prefabPath, RadialOrphanGeneratedAssetSweeper.Decision.Delete);

            Scene scene = SceneManager.GetActiveScene();
            // EditModeランナーが用意したuntitled Sceneだけを使用します。
            Assert.That(SceneManager.sceneCount, Is.EqualTo(1));
            Assert.That(scene.path, Is.Empty);
            Assert.That(scene.isLoaded, Is.True);
            GameObject cube = null;
            GameObject prefabRoot = null;
            try
            {
                cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.GetComponent<MeshRenderer>().sharedMaterial = sceneMaterial;
                EditorSceneManager.MarkSceneDirty(scene);
                prefabRoot = GameObject.CreatePrimitive(PrimitiveType.Cube);
                prefabRoot.GetComponent<MeshRenderer>().sharedMaterial = prefabMaterial;
                PrefabUtility.SaveAsPrefabAsset(prefabRoot, SourceRoot + "/AddedAfterPlan.prefab");
                Object.DestroyImmediate(prefabRoot);

                RadialOrphanGeneratedAssetSweeper.Result result = RadialOrphanGeneratedAssetSweeper.Execute(plan);
                Assert.That(result.KeptReferenced, Is.EqualTo(2));
                Assert.That(result.Trashed, Is.Empty);
                Assert.That(AssetDatabase.LoadAssetAtPath<Material>(scenePath) != null, Is.True);
                Assert.That(AssetDatabase.LoadAssetAtPath<Material>(prefabPath) != null, Is.True);
                Assert.That(scene.isDirty, Is.True);
            }
            finally
            {
                if (prefabRoot != null) Object.DestroyImmediate(prefabRoot);
                if (cube != null) Object.DestroyImmediate(cube);
            }
        }

        [Test]
        public void Execute_KeepsNewAssetAtPreviouslyApprovedPath()
        {
            string path = ProjectRoot + "/Replaced.mat";
            CreateMaterial(path, LitShader());
            RadialOrphanGeneratedAssetSweeper.Plan plan = RadialOrphanGeneratedAssetSweeper.CollectPlan();
            AssertDecision(plan, path, RadialOrphanGeneratedAssetSweeper.Decision.Delete);
            string originalGuid = AssetDatabase.AssetPathToGUID(path);
            string replacementPath = SourceRoot + "/Replacement.mat";
            CreateMaterial(replacementPath, LitShader());
            string replacementGuid = AssetDatabase.AssetPathToGUID(replacementPath);
            Assert.That(replacementGuid, Is.Not.EqualTo(originalGuid));
            Assert.That(AssetDatabase.DeleteAsset(path), Is.True);
            Assert.That(AssetDatabase.MoveAsset(replacementPath, path), Is.Empty);
            Assert.That(AssetDatabase.AssetPathToGUID(path), Is.EqualTo(replacementGuid));

            RadialOrphanGeneratedAssetSweeper.Result result = RadialOrphanGeneratedAssetSweeper.Execute(plan);
            Assert.That(result.Trashed, Is.Empty);
            Assert.That(AssetDatabase.LoadAssetAtPath<Material>(path) != null, Is.True);
            Assert.That(AssetDatabase.AssetPathToGUID(path), Is.EqualTo(replacementGuid));
        }

        [Test]
        public void Execute_KeepsChangedAssetWhenGuidIsUnchanged()
        {
            string path = ProjectRoot + "/ChangedAfterPlan.mat";
            Material material = CreateMaterial(path, LitShader());
            RadialOrphanGeneratedAssetSweeper.Plan plan = RadialOrphanGeneratedAssetSweeper.CollectPlan();
            AssertDecision(plan, path, RadialOrphanGeneratedAssetSweeper.Decision.Delete);
            string guid = AssetDatabase.AssetPathToGUID(path);
            Hash128 dependencyHash = AssetDatabase.GetAssetDependencyHash(path);

            material.renderQueue = 2457;
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssetIfDirty(material);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            Assert.That(AssetDatabase.AssetPathToGUID(path), Is.EqualTo(guid));
            Assert.That(AssetDatabase.GetAssetDependencyHash(path), Is.Not.EqualTo(dependencyHash));

            RadialOrphanGeneratedAssetSweeper.Result result = RadialOrphanGeneratedAssetSweeper.Execute(plan);
            Assert.That(result.Trashed, Is.Empty);
            Assert.That(AssetDatabase.LoadAssetAtPath<Material>(path) != null, Is.True);
        }

        [Test]
        public void SourceChange_UnrelatedFileDoesNotScanProjectOrSelectAnExistingOrphan()
        {
            string existingOrphan = ProjectRoot + "/ExistingOrphan.mat";
            CreateMaterial(existingOrphan, LitShader());
            int scans = RadialOrphanGeneratedAssetSweeper.ProjectScanCount;

            RadialOrphanGeneratedAssetSweeper.Plan plan =
                RadialOrphanGeneratedAssetSweeper.CollectSourceChangePlanForTests(SourceRoot + "/Icon.png", MissingGuid);

            Assert.That(RadialOrphanGeneratedAssetSweeper.ProjectScanCount, Is.EqualTo(scans));
            Assert.That(plan.Items, Is.Empty);
            Assert.That(AssetDatabase.LoadAssetAtPath<Material>(existingOrphan) != null, Is.True);
        }

        [Test]
        public void SourceChange_CollectsMirroredAndManifestOutputsInOneReferenceScan()
        {
            string sourcePath = SourceRoot + "/Source.mat";
            string mirroredPath = ProjectRoot + "/Source.mat";
            string manifestPath = ProjectRoot + "/MovedOutput.mat";
            string unrelatedPath = ProjectRoot + "/OtherOrphan.mat";
            CreateMaterial(sourcePath, LitShader());
            CreateMaterial(mirroredPath, LitShader());
            CreateMaterial(manifestPath, LitShader());
            CreateMaterial(unrelatedPath, LitShader());
            string sourceGuid = AssetDatabase.AssetPathToGUID(sourcePath);
            WriteManifest((manifestPath, AssetDatabase.AssetPathToGUID(manifestPath), sourceGuid));
            Assert.That(AssetDatabase.DeleteAsset(sourcePath), Is.True);
            int scans = RadialOrphanGeneratedAssetSweeper.ProjectScanCount;

            RadialOrphanGeneratedAssetSweeper.Plan plan =
                RadialOrphanGeneratedAssetSweeper.CollectSourceChangePlanForTests(sourcePath, sourceGuid);

            Assert.That(RadialOrphanGeneratedAssetSweeper.ProjectScanCount, Is.EqualTo(scans + 1));
            AssertDecision(plan, mirroredPath, RadialOrphanGeneratedAssetSweeper.Decision.Delete);
            AssertDecision(plan, manifestPath, RadialOrphanGeneratedAssetSweeper.Decision.Delete);
            Assert.That(Find(plan, unrelatedPath), Is.Null);
        }

        [Test]
        public void CopyWithExistingSource_IsNotACandidate()
        {
            //元が存在する生成物は判定結果に現れず、削除されないテスト
            CreateMaterial(SourceRoot + "/Alive.mat", LitShader());
            string generated = ProjectRoot + "/Alive.mat";
            CreateMaterial(generated, LitShader());

            RadialOrphanGeneratedAssetSweeper.Plan plan = RadialOrphanGeneratedAssetSweeper.CollectPlan();
            Assert.IsNull(Find(plan, generated));
            RadialOrphanGeneratedAssetSweeper.Execute(plan);
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<Material>(generated));
        }

        [Test]
        public void EmbeddedCopyWhoseContainerExists_IsUnverifiable()
        {
            //コンテナはあるが同名のMaterialが無い埋込みコピーは、判定不能として残すテスト
            CreateMaterial(SourceRoot + "/Container.mat", LitShader());
            string generated = ProjectRoot + "/Container_Materials/Other.mat";
            CreateFolder(ProjectRoot + "/Container_Materials");
            CreateMaterial(generated, LitShader());

            RadialOrphanGeneratedAssetSweeper.Plan plan = RadialOrphanGeneratedAssetSweeper.CollectPlan();
            AssertDecision(plan, generated, RadialOrphanGeneratedAssetSweeper.Decision.Unverifiable);
            RadialOrphanGeneratedAssetSweeper.Execute(plan);
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<Material>(generated));
        }

        [Test]
        public void OrphanShaderUsedOnlyByOrphanMaterial_AreBothTrashed()
        {
            //孤児Materialだけが使う孤児Shaderは、候補どうしの参照を数えずまとめて消えるテスト
            Shader shader = CreateShader(UserRoot + "/OrphanShader.shader", "Hidden/OmniOrphanSweepTests/A");
            string material = ProjectRoot + "/UsesOrphanShader.mat";
            CreateMaterial(material, shader);

            RadialOrphanGeneratedAssetSweeper.Plan plan = RadialOrphanGeneratedAssetSweeper.CollectPlan();
            AssertDecision(plan, UserRoot + "/OrphanShader.shader", RadialOrphanGeneratedAssetSweeper.Decision.Delete);
            AssertDecision(plan, material, RadialOrphanGeneratedAssetSweeper.Decision.Delete);

            RadialOrphanGeneratedAssetSweeper.Result result = RadialOrphanGeneratedAssetSweeper.Execute(plan);
            Assert.That(result.Trashed, Has.Count.EqualTo(2));
        }

        [Test]
        public void OrphanShaderUsedByLiveMaterial_IsKept()
        {
            //元が生きているMaterialが使う孤児Shaderは、参照中として残すテスト
            Shader shader = CreateShader(UserRoot + "/UsedShader.shader", "Hidden/OmniOrphanSweepTests/B");
            CreateMaterial(SourceRoot + "/LiveUser.mat", shader);

            RadialOrphanGeneratedAssetSweeper.Plan plan = RadialOrphanGeneratedAssetSweeper.CollectPlan();
            RadialOrphanGeneratedAssetSweeper.Item item = AssertDecision(
                plan, UserRoot + "/UsedShader.shader", RadialOrphanGeneratedAssetSweeper.Decision.KeptReferenced);
            CollectionAssert.Contains(item.Referrers, SourceRoot + "/LiveUser.mat");
        }

        [Test]
        public void BrgSidecarWithUnknownSourceGuid_IsTrashed()
        {
            //元MaterialのGUIDが解決できないBRG sidecarが掃除されるテスト
            CreateMaterial(BrgSidecarPath, LitShader());

            RadialOrphanGeneratedAssetSweeper.Plan plan = RadialOrphanGeneratedAssetSweeper.CollectPlan();
            AssertDecision(plan, BrgSidecarPath, RadialOrphanGeneratedAssetSweeper.Decision.Delete);
            RadialOrphanGeneratedAssetSweeper.Execute(plan);
            Assert.IsNull(AssetDatabase.LoadAssetAtPath<Material>(BrgSidecarPath));
        }

        [Test]
        public void StoreEntryWithDeletedMaterial_IsRemoved_LiveEntryIsKept()
        {
            //台帳の記録のうち、元Materialが消えたものだけを取り除くテスト
            Material live = CreateMaterial(SourceRoot + "/LiveLedger.mat", LitShader());
            var liveEntry = new OmniMaterialShaderMappingStore.Entry
            {
                Material = live,
                MaterialGuid = AssetDatabase.AssetPathToGUID(SourceRoot + "/LiveLedger.mat"),
            };
            var deadEntry = new OmniMaterialShaderMappingStore.Entry { MaterialGuid = MissingGuid };
            m_Store.Add(liveEntry);
            m_Store.Add(deadEntry);

            RadialOrphanGeneratedAssetSweeper.Plan plan = RadialOrphanGeneratedAssetSweeper.CollectPlan();
            Assert.That(plan.StoreRecordsToRemove, Is.EqualTo(1));
            RadialOrphanGeneratedAssetSweeper.Result result = RadialOrphanGeneratedAssetSweeper.Execute(plan);

            Assert.That(result.RecordsRemoved, Is.GreaterThanOrEqualTo(1));
            CollectionAssert.Contains((System.Collections.ICollection)m_Store.Entries, liveEntry);
            CollectionAssert.DoesNotContain((System.Collections.ICollection)m_Store.Entries, deadEntry);
        }

        [Test]
        public void ProjectDryRun_OnlyContainsAllowListedPaths()
        {
            //実プロジェクトの判定結果に、許可リスト外（Bake・Resources・Mappings等）が絶対に入らないテスト
            RadialOrphanGeneratedAssetSweeper.SetPathFiltersForTests(null);
            RadialOrphanGeneratedAssetSweeper.SetStoreForTests(null, false);
            OmniGuidManifest.SetManifestPathsForTests(null, null);

            RadialOrphanGeneratedAssetSweeper.Plan plan = RadialOrphanGeneratedAssetSweeper.CollectPlan();
            foreach (RadialOrphanGeneratedAssetSweeper.Item item in plan.Items)
            {
                Assert.IsTrue(RadialOrphanGeneratedAssetSweeper.TryClassify(item.Path, out _), item.Path);
                Assert.That(item.Reason, Is.Not.Null.And.Not.Empty, item.Path);
                if (item.Decision == RadialOrphanGeneratedAssetSweeper.Decision.KeptReferenced)
                    Assert.That(item.Referrers, Is.Not.Empty, item.Path);
            }

            foreach (string path in plan.ManifestEntriesToRemove)
                Assert.IsTrue(path.StartsWith("Assets/Radial/"), path);
        }

        private static RadialOrphanGeneratedAssetSweeper.Item AssertDecision(
            RadialOrphanGeneratedAssetSweeper.Plan plan, string path,
            RadialOrphanGeneratedAssetSweeper.Decision expected)
        {
            RadialOrphanGeneratedAssetSweeper.Item item = Find(plan, path);
            Assert.IsNotNull(item, "判定結果にありません: " + path);
            Assert.That(item.Decision, Is.EqualTo(expected), path + ": " + item.Reason);
            return item;
        }

        private static RadialOrphanGeneratedAssetSweeper.Item Find(
            RadialOrphanGeneratedAssetSweeper.Plan plan, string path)
        {
            foreach (RadialOrphanGeneratedAssetSweeper.Item item in plan.Items)
                if (item.Path == path) return item;
            return null;
        }

        private static Shader LitShader() => Shader.Find("Universal Render Pipeline/Lit");

        private static Material CreateMaterial(string path, Shader shader)
        {
            var material = new Material(shader);
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        private static Shader CreateShader(string path, string name)
        {
            File.WriteAllText(path,
                "Shader \"" + name + "\" { SubShader { Pass { Color (1,1,1,1) } } }\n");
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            return AssetDatabase.LoadAssetAtPath<Shader>(path);
        }

        private void WriteManifest(params (string path, string guid, string sourceGuid)[] entries)
        {
            var json = new System.Text.StringBuilder("{\"version\":2,\"entries\":[");
            for (int index = 0; index < entries.Length; index++)
            {
                if (index > 0) json.Append(',');
                json.Append("{\"path\":\"").Append(entries[index].path)
                    .Append("\",\"guid\":\"").Append(entries[index].guid)
                    .Append("\",\"sourceGuid\":\"").Append(entries[index].sourceGuid)
                    .Append("\",\"sourceLocalId\":2100000,\"sourceName\":\"x\"}");
            }

            json.Append("]}");
            File.WriteAllText(m_ManifestPath, json.ToString());
            // 書いたファイルを読み直させます。
            OmniGuidManifest.SetManifestPathsForTests(m_ManifestPath, null);
        }

        private static void CreateFolder(string path)
        {
            string[] parts = path.Split('/');
            string current = parts[0];
            for (int index = 1; index < parts.Length; index++)
            {
                string next = current + "/" + parts[index];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[index]);
                current = next;
            }
        }
    }
}
