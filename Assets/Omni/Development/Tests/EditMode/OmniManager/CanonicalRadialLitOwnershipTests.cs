using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Converter;
using Omni.Editor.BatchRendering;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    [TestFixture]
    public sealed class CanonicalRadialLitOwnershipTests
    {
        private const string SourceLitGuid =
            "933532a4fcc9baf4fa0491de14d08ed7";
        // 標準URPのLitから利用者の環境で生成した、対数のLitの資産パス（生成は各テストがRadialTestShadersで行う）。
        private static readonly string CanonicalLitPath =
            OmniStandardUrpSources.GetGeneratedShaderPath("Shaders/Lit.shader");
        private const string DuplicateShaderPath =
            "Assets/Omni/Development/Tests/EditMode/OmniManager/CanonicalRadialLitDuplicate.Temp.shader";
        private const string SourceMaterialPath =
            "Assets/Omni/Development/Tests/EditMode/OmniManager/CanonicalRadialLitSource.Temp.mat";
        private const string ManifestPath =
            "Temp/OmniTests/GuidManifest/CanonicalRadialLitOwnership.json";

        [TearDown]
        public void TearDown()
        {
            AssetDatabase.DeleteAsset(DuplicateShaderPath);
            AssetDatabase.DeleteAsset(SourceMaterialPath);
            OmniGuidManifest.RemoveEntriesForSourcePathPrefix(SourceMaterialPath);
            OmniGuidManifest.SetManifestPathForTests(null);
            string manifestAbsolute = Path.GetFullPath(ManifestPath);
            if (File.Exists(manifestAbsolute))
            {
                File.Delete(manifestAbsolute);
            }
        }

        [Test]
        public void Resolver_MapsPackageLitToTheGeneratedShader()
        {
            RadialTestShaders.Load("Shaders/Lit.shader");
            string sourcePath = AssetDatabase.GUIDToAssetPath(SourceLitGuid);
            Assert.That(
                sourcePath,
                Is.EqualTo(
                    "Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader"));

            Shader source = AssetDatabase.LoadAssetAtPath<Shader>(sourcePath);
            Shader canonical = AssetDatabase.LoadAssetAtPath<Shader>(CanonicalLitPath);
            Assert.That(source, Is.Not.Null, sourcePath);
            Assert.That(canonical, Is.Not.Null, CanonicalLitPath);
            Assert.That(
                OmniShaderCatalogResolver.TryResolve(
                    source, out Shader resolved, out string reason),
                Is.True,
                reason);
            Assert.That(resolved, Is.SameAs(canonical));
        }

        [Test]
        public void AssetContract_HasNoLegacyLitReferencesOrGeneratedNameCollisions()
        {
            RadialTestShaders.Load("Shaders/Lit.shader");
            string retiredGuid = string.Concat(
                "0a450276aa1ad5b4d", "a9aa415f33c64b2");
            foreach (string materialGuid in AssetDatabase.FindAssets(
                         "t:Material", new[] { "Assets" }))
            {
                string materialPath = AssetDatabase.GUIDToAssetPath(materialGuid);
                Assert.That(
                    File.ReadAllText(Path.GetFullPath(materialPath)),
                    Does.Not.Contain(retiredGuid),
                    materialPath);
            }

            string legacyGeneratedRoot = string.Join(
                "/", "Assets", "Omni", "Demos", "EarthToMoon", "Generated");
            Assert.That(AssetDatabase.IsValidFolder(legacyGeneratedRoot), Is.False);

            Shader[] managedShaders = AssetDatabase.FindAssets(
                    "t:Shader", new[] { "Assets" })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Select(AssetDatabase.LoadAssetAtPath<Shader>)
                .Where(shader => shader != null)
                .ToArray();
            foreach (string sourcePath in OmniShaderCatalogResolver.SourcePaths)
            {
                Shader source = AssetDatabase.LoadAssetAtPath<Shader>(sourcePath);
                if (source == null ||
                    !OmniShaderCatalogResolver.TryResolve(source, out Shader generated, out _))
                {
                    continue;
                }

                Shader[] collisions = managedShaders.Where(shader =>
                        shader != generated &&
                        string.Equals(
                            shader.name,
                            generated.name,
                            StringComparison.Ordinal))
                    .ToArray();
                Assert.That(
                    collisions,
                    Is.Empty,
                    $"{generated.name}: " +
                    string.Join(", ", collisions.Select(AssetDatabase.GetAssetPath)));
            }
        }

        [Test]
        public void Preparation_RepairsExistingMaterialWithWrongShaderReference()
        {
            RadialTestShaders.Load("Shaders/Lit.shader");
            Shader sourceShader = AssetDatabase.LoadAssetAtPath<Shader>(
                AssetDatabase.GUIDToAssetPath(SourceLitGuid));
            Assert.That(sourceShader, Is.Not.Null);
            var source = new Material(sourceShader) { name = "Canonical Lit Source Temp" };
            AssetDatabase.CreateAsset(source, SourceMaterialPath);
            OmniGuidManifest.SetManifestPathForTests(ManifestPath);

            Assert.That(
                OmniShaderCatalogResolver.TryResolve(
                    sourceShader, out Shader expected, out string catalogReason),
                Is.True,
                catalogReason);
            Assert.That(
                RadialMaterialPreparationService.TryEnsure(
                    source,
                    regenerateShader: false,
                    out Material generated,
                    out _,
                    out string firstReason),
                Is.True,
                firstReason);
            string generatedPath = AssetDatabase.GetAssetPath(generated);
            try
            {
                Shader wrongShader = Shader.Find("Universal Render Pipeline/Unlit");
                Assert.That(wrongShader, Is.Not.Null);
                Assert.That(wrongShader, Is.Not.SameAs(expected));
                generated.shader = wrongShader;
                EditorUtility.SetDirty(generated);
                AssetDatabase.SaveAssetIfDirty(generated);

                Assert.That(
                    RadialMaterialPreparationService.TryEnsure(
                        source,
                        regenerateShader: false,
                        out Material repaired,
                        out bool changed,
                        out string repairReason),
                    Is.True,
                    repairReason);
                Assert.That(changed, Is.True);
                Assert.That(repaired.shader, Is.SameAs(expected));
                Assert.That(
                    AssetDatabase.LoadAssetAtPath<Material>(generatedPath).shader,
                    Is.SameAs(expected));
            }
            finally
            {
                AssetDatabase.DeleteAsset(generatedPath);
            }
        }

        [Test]
        public void Scanner_AggregatesCanonicalLitAndRejectsSameNameDifferentShader()
        {
            RadialTestShaders.Load("Shaders/Lit.shader");
            Shader canonical = AssetDatabase.LoadAssetAtPath<Shader>(CanonicalLitPath);
            Assert.That(canonical, Is.Not.Null, CanonicalLitPath);
            Shader duplicate = CreateDuplicateShader(canonical.name);
            Assert.That(duplicate, Is.Not.Null, DuplicateShaderPath);
            Assert.That(duplicate, Is.Not.SameAs(canonical));
            Assert.That(
                OmniShaderCatalogResolver.TryResolveConflictingOmniName(
                    duplicate, out Shader source, out Shader expected),
                Is.True);
            Assert.That(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(source)),
                Is.EqualTo(SourceLitGuid));
            Assert.That(expected, Is.SameAs(canonical));

            var canonicalObject = new GameObject("Canonical Lit Scanner Test");
            var invalidObject = new GameObject("Invalid Lit Scanner Test");
            var canonicalMaterial = new Material(canonical);
            var invalidMaterial = new Material(duplicate);
            try
            {
                canonicalObject.AddComponent<MeshRenderer>().sharedMaterial = canonicalMaterial;
                invalidObject.AddComponent<MeshRenderer>().sharedMaterial = invalidMaterial;

                var entries = OmniShaderScanner.ScanUsedInScene();
                ShaderEntry entry = entries.Single(item =>
                    string.Equals(
                        item.SourcePath,
                        AssetDatabase.GUIDToAssetPath(SourceLitGuid),
                        StringComparison.OrdinalIgnoreCase));
                Assert.That(entry.OmniPath, Is.EqualTo(CanonicalLitPath));
                Assert.That(entry.AppliedInScene, Is.True);
                Assert.That(entry.SceneUsageCount, Is.GreaterThanOrEqualTo(2));
                Assert.That(entry.Status, Is.EqualTo(ShaderStatus.InvalidReference));
                Assert.That(entry.ActualShaderPath, Is.EqualTo(DuplicateShaderPath));
                Assert.That(entry.ProblemDetail, Does.Contain(CanonicalLitPath));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(canonicalMaterial);
                UnityEngine.Object.DestroyImmediate(invalidMaterial);
                UnityEngine.Object.DestroyImmediate(canonicalObject);
                UnityEngine.Object.DestroyImmediate(invalidObject);
            }
        }

        [Test]
        public void CanonicalLitBrgSidecar_ReloadsWithExpectedShaderAndDotsState()
        {
            RadialTestShaders.Load("Shaders/Lit.shader");
            // sidecarは追跡しない生成物（Assets/Radial/BRG）なので、正規Litの一時Materialを
            // Rendererへ割り当ててsidecar準備を実行し、その場で作られたsidecarを検証します。
            Shader canonical = AssetDatabase.LoadAssetAtPath<Shader>(CanonicalLitPath);
            var source = new Material(canonical);
            AssetDatabase.CreateAsset(source, SourceMaterialPath);
            var owner = new GameObject("Canonical Lit BRG Source");
            try
            {
                owner.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
                owner.AddComponent<MeshRenderer>().sharedMaterial = source;
                bool prepared = RadialSceneBrgEditorIntegration.TryEnsureLoadedSceneSidecarsForTests(
                    false, out RadialSceneBrgPreparationFailure failure);
                string failureReason = string.Empty;
                if (failure != null)
                {
                    failureReason = failure.Reason;
                }
                Assert.That(prepared, Is.True, failureReason);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(owner);
            }
            string sidecarPath =
                "Assets/Radial/BRG/Materials/" + AssetDatabase.AssetPathToGUID(SourceMaterialPath) + "_BRG.mat";
            Shader expected = RadialSceneBrgEditorIntegration
                .GetExpectedBrgShaderForTests(canonical);
            Material sidecar = AssetDatabase.LoadAssetAtPath<Material>(sidecarPath);
            Assert.That(expected, Is.Not.Null, CanonicalLitPath);
            Assert.That(sidecar, Is.Not.Null, sidecarPath);
            bool dotsEnabled = sidecar.IsKeywordEnabled("DOTS_INSTANCING_ON");
            string state =
                $"actual={AssetDatabase.GetAssetPath(sidecar.shader)}, " +
                $"expected={AssetDatabase.GetAssetPath(expected)}, " +
                $"instancing={sidecar.enableInstancing}, dots={dotsEnabled}";
            Assert.That(sidecar.shader, Is.SameAs(expected), state);
            Assert.That(sidecar.enableInstancing, Is.True, state);
            Assert.That(
                sidecar.IsKeywordEnabled("DOTS_INSTANCING_ON"),
                Is.True,
                state);
        }
        private static Shader CreateDuplicateShader(string shaderName)
        {
            File.WriteAllText(
                Path.GetFullPath(DuplicateShaderPath),
                "Shader \"" + shaderName + "\" { SubShader { Pass { } } }",
                new System.Text.UTF8Encoding(false));
            AssetDatabase.ImportAsset(
                DuplicateShaderPath,
                ImportAssetOptions.ForceSynchronousImport |
                ImportAssetOptions.ForceUpdate);
            return AssetDatabase.LoadAssetAtPath<Shader>(DuplicateShaderPath);
        }
    }
}