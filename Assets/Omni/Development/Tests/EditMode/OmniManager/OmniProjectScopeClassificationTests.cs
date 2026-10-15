using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 「プロジェクト全体」の切替対象の分類を検証します。Omniの生成物（Assets/Radial）と、標準版の無い
    /// 対数専用Materialは対象外にし、管理Material（写し）で置き換え済みのMaterial Variantは対数と数えます。
    /// 標準へ戻すと、写しと台帳の記録も消えます。
    /// </summary>
    public sealed class OmniProjectScopeClassificationTests
    {
        // Assets/Radial配下は生成物として除外されるので、利用者のMaterialを模す置き場はその外に作ります。
        private const string UserRoot = "Assets/Omni/Development/Tests/Temp/ProjectScopeClassification";
        private const string GeneratedTestRoot = OmniGeneratedAssetPaths.GeneratedRoot + "/Tests/ProjectScopeClassification";

        private OmniMaterialShaderMappingStore m_Store;
        private Shader m_Source;
        private Shader m_Target;

        [SetUp]
        public void SetUp()
        {
            DeleteFolders();
            EnsureFolder(UserRoot);
            EnsureFolder(GeneratedTestRoot);
            m_Source = Shader.Find("Universal Render Pipeline/Lit");
            m_Target = Shader.Find("Universal Render Pipeline/Unlit");
            Assert.That(m_Source, Is.Not.Null);
            Assert.That(m_Target, Is.Not.Null);

            OmniShaderCatalogResolver.SetPairForTests(m_Source, m_Target);
            m_Store = ScriptableObject.CreateInstance<OmniMaterialShaderMappingStore>();
            OmniMaterialShaderSwitchService.SetStoreForTests(m_Store);
            OmniMaterialShaderSwitchService.SetProjectDirtySceneGuardOverrideForTests(true);
        }

        [TearDown]
        public void TearDown()
        {
            OmniShaderCatalogResolver.ResetForTests();
            OmniMaterialShaderSwitchService.SetProjectDirtySceneGuardOverrideForTests(false);
            OmniMaterialShaderSwitchService.SetStoreForTests(null);
            Object.DestroyImmediate(m_Store);
            DeleteFolders();
            AssetDatabase.Refresh();
        }

        [Test]
        public void ProjectScan_ExcludesOmniGeneratedMaterials()
        {
            Material user = CreateMaterial(UserRoot + "/User.mat", m_Source);
            Material generated = CreateMaterial(GeneratedTestRoot + "/Generated.mat", m_Source);

            ProjectMaterialScanResult result = OmniMaterialScanner.ScanWritableProjectAssets();

            Assert.That(result.Entries.Exists(entry => entry.SourceMaterial == user), Is.True,
                "A user Material must stay a switch target.");
            Assert.That(result.Entries.Exists(entry => entry.SourceMaterial == generated), Is.False,
                "Omni generated Materials must not be counted as switch targets.");
            Assert.That(result.Exclusions.Exists(
                    exclusion => exclusion.AssetPath == GeneratedTestRoot + "/Generated.mat"), Is.True);
        }

        [Test]
        public void ProjectScan_ExcludesRadialOnlyShaderWithoutStandardVersion()
        {
            Shader radialOnly = Shader.Find("Omni/RadialGlobalLit");
            Assert.That(radialOnly, Is.Not.Null);
            Material material = CreateMaterial(UserRoot + "/RadialOnly.mat", radialOnly);

            ProjectMaterialScanResult result = OmniMaterialScanner.ScanWritableProjectAssets();
            MaterialEntry entry = result.Entries.Find(candidate => candidate.SourceMaterial == material);

            Assert.That(entry, Is.Not.Null);
            Assert.That(entry.ShaderUsage, Is.EqualTo(MaterialShaderUsageKind.Excluded));
            Assert.That(entry.IsExcluded, Is.True,
                "A Radial-only Material has nothing to switch to or back from; it must not leave the project 'mixed'.");
        }

        [Test]
        public void ProjectScan_FlagsRadialOnlyShaderAsNativeRadial_AndOtherMaterialsAreNotFlagged()
        {
            // UB-009: Shader自身が対数契約を実装し、台帳にも標準版にも対応しないMaterialは「ネイティブ」。
            Shader radialOnly = Shader.Find("Omni/RadialGlobalLit");
            Shader standard = Shader.Find("Universal Render Pipeline/Lit");
            Assert.That(radialOnly, Is.Not.Null);
            Assert.That(standard, Is.Not.Null);
            Material native = CreateMaterial(UserRoot + "/NativeFlag_Radial.mat", radialOnly);
            Material plain = CreateMaterial(UserRoot + "/NativeFlag_Standard.mat", standard);

            ProjectMaterialScanResult result = OmniMaterialScanner.ScanWritableProjectAssets();
            MaterialEntry nativeEntry = result.Entries.Find(candidate => candidate.SourceMaterial == native);
            MaterialEntry plainEntry = result.Entries.Find(candidate => candidate.SourceMaterial == plain);

            Assert.That(nativeEntry, Is.Not.Null);
            Assert.That(nativeEntry.IsNativeRadial, Is.True);
            Assert.That(nativeEntry.NeedsPreparation, Is.False);
            Assert.That(nativeEntry.HasProblem, Is.False);
            Assert.That(plainEntry, Is.Not.Null);
            Assert.That(plainEntry.IsNativeRadial, Is.False);
        }

        [Test]
        public void ProjectScan_VariantReplacedByManagedCopyCountsAsRadial()
        {
            Material variant = CreateVariant(out Material managed);
            try
            {
                ProjectMaterialScanResult result = OmniMaterialScanner.ScanWritableProjectAssets();
                MaterialEntry entry = result.Entries.Find(candidate => candidate.SourceMaterial == variant);

                Assert.That(entry, Is.Not.Null);
                Assert.That(entry.ShaderUsage, Is.EqualTo(MaterialShaderUsageKind.UrpRadial));
                Assert.That(entry.RadialState, Is.EqualTo(RadialVersionState.InUse));
                Assert.That(entry.OmniMaterial, Is.SameAs(managed));
            }
            finally
            {
                DeleteAsset(managed);
            }
        }

        [Test]
        public void ProjectRevert_RemovesManagedCopyAndRecord_LoadedSceneRevertKeepsThem()
        {
            Material variant = CreateVariant(out Material managed);
            string managedPath = AssetDatabase.GetAssetPath(managed);
            try
            {
                {
                    // ロード済みScene範囲では、ほかのSceneがまだ写しを参照し得るので写しと記録を残します。
                    OmniMaterialShaderSwitchService.Result result =
                        OmniMaterialShaderSwitchService.Revert(new[] { variant }, dryRun: false);
                    Assert.That(result.Succeeded, Is.True, result.Reason);
                    Assert.That(m_Store.FindBuiltIn(variant, m_Target), Is.Not.Null);
                    Assert.That(AssetDatabase.LoadAssetAtPath<Material>(managedPath), Is.Not.Null);
                }
                {
                    // Project範囲は全参照を元へ戻すので、写しも記録も消えて、元Materialは標準と数えられます。
                    OmniMaterialShaderSwitchService.Result result =
                        OmniMaterialShaderSwitchService.RevertProjectAssets(new[] { variant }, dryRun: false);
                    Assert.That(result.Succeeded, Is.True, result.Reason);
                    Assert.That(m_Store.FindBuiltIn(variant, m_Target), Is.Null);
                    Assert.That(AssetDatabase.LoadAssetAtPath<Material>(managedPath), Is.Null);

                    ProjectMaterialScanResult scan = OmniMaterialScanner.ScanWritableProjectAssets();
                    MaterialEntry entry = scan.Entries.Find(candidate => candidate.SourceMaterial == variant);
                    Assert.That(entry, Is.Not.Null);
                    Assert.That(entry.ShaderUsage, Is.EqualTo(MaterialShaderUsageKind.UrpStandard));
                }
            }
            finally
            {
                DeleteAsset(managed);
            }
        }

        // 親を持つMaterial Variantを作り、Project範囲の管理Material（写し）へ置き換え済みの状態にします。
        private Material CreateVariant(out Material managed)
        {
            Material parent = CreateMaterial(UserRoot + "/VariantParent.mat", m_Source);
            var variant = new Material(parent) { name = "Variant", parent = parent };
            AssetDatabase.CreateAsset(variant, UserRoot + "/Variant.mat");
            variant = AssetDatabase.LoadAssetAtPath<Material>(UserRoot + "/Variant.mat");
            Assert.That(variant.isVariant, Is.True);

            OmniMaterialShaderSwitchService.Plan plan =
                OmniMaterialShaderSwitchService.PrepareProjectAssets(new[] { variant });
            Assert.That(plan.IsApplicable, Is.True, string.Join("\n", plan.Issues));
            OmniMaterialShaderSwitchService.Result applied = OmniMaterialShaderSwitchService.Apply(plan);
            Assert.That(applied.Succeeded, Is.True, applied.Reason);
            OmniMaterialShaderMappingStore.BuiltInReplacement replacement = m_Store.FindBuiltIn(variant, m_Target);
            Assert.That(replacement, Is.Not.Null);
            managed = replacement.ManagedMaterial;
            Assert.That(managed, Is.Not.Null);
            return variant;
        }

        private static Material CreateMaterial(string path, Shader shader)
        {
            var material = new Material(shader) { name = Path.GetFileNameWithoutExtension(path) };
            AssetDatabase.CreateAsset(material, path);
            return AssetDatabase.LoadAssetAtPath<Material>(path);
        }

        private static void DeleteAsset(Material material)
        {
            if (material != null)
            {
                AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(material));
            }
        }

        private static void DeleteFolders()
        {
            AssetDatabase.DeleteAsset(UserRoot);
            AssetDatabase.DeleteAsset(GeneratedTestRoot);
        }

        private static void EnsureFolder(string path)
        {
            string[] parts = path.Split('/');
            string current = parts[0];
            for (int index = 1; index < parts.Length; index++)
            {
                string next = current + "/" + parts[index];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[index]);
                }

                current = next;
            }
        }
    }
}
