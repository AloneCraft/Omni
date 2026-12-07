using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Converter;
using Omni.Editor.Manager;
using Omni.Verification.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Tests
{
    /// <summary>
    /// 比較Sceneは元（URP）のMaterialだけを保存し、Radialの列は比較スコープの間だけRadial版へ差し替える契約を固定します。
    /// </summary>
    public sealed class RadialComparisonScopeTests
    {
        private const string LightmapScene = "Assets/Developer/Verification/Core/Fixtures/Lighting/Lightmaps.unity";
        private const string LitModuleScene = "Assets/Developer/Verification/Core/Fixtures/Shaders/StandardModules/03_Lit.unity";

        private SceneSetup[] m_Setup;

        [SetUp]
        public void SetUp()
        {
            m_Setup = EditorSceneManager.GetSceneManagerSetup();
        }

        [TearDown]
        public void TearDown()
        {
            if (m_Setup != null && m_Setup.Length > 0)
            {
                EditorSceneManager.RestoreSceneManagerSetup(m_Setup);
            }
        }

        [Test]
        public void Scope_SwapsOnlyRadialCandidatesAndRestoresWithoutDirtyingTheScene()
        {
            Scene scene = EditorSceneManager.OpenScene(LightmapScene, OpenSceneMode.Single);
            Renderer[] renderers = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Renderer>(true))
                .ToArray();
            Material[][] before = renderers.Select(renderer => renderer.sharedMaterials).ToArray();
            LightingVerificationController controller = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<LightingVerificationController>(true))
                .Single();
            Material candidate = controller.OmniWitnessMaterial;
            byte[] candidateBytes = File.ReadAllBytes(Path.GetFullPath(AssetDatabase.GetAssetPath(candidate)));
            Assert.That(RadialComparisonAssets.IsCandidateMaterial(candidate), Is.True);
            Assert.That(RadialMaterialContract.DeclaresRadialTransform(candidate), Is.False);
            Assert.That(scene.isDirty, Is.False);

            using (RadialComparisonScope scope = RadialComparisonScope.Apply(scene))
            {
                Assert.That(scope.ReplacedRendererCount, Is.GreaterThan(0));
                Assert.That(RadialMaterialContract.DeclaresRadialTransform(controller.OmniWitnessMaterial),
                    Is.True);
                for (int index = 0; index < renderers.Length; index++)
                {
                    Material[] current = renderers[index].sharedMaterials;
                    for (int slot = 0; slot < current.Length; slot++)
                    {
                        bool wasCandidate = RadialComparisonAssets.IsCandidateMaterial(before[index][slot]);
                        if (wasCandidate)
                        {
                            Assert.That(RadialMaterialContract.DeclaresRadialTransform(current[slot]), Is.True,
                                renderers[index].name);
                        }
                        else
                        {
                            Assert.That(current[slot], Is.SameAs(before[index][slot]), renderers[index].name);
                        }
                    }
                }
            }

            Assert.That(controller.OmniWitnessMaterial, Is.SameAs(candidate));
            for (int index = 0; index < renderers.Length; index++)
            {
                Assert.That(renderers[index].sharedMaterials, Is.EqualTo(before[index]), renderers[index].name);
            }
            Assert.That(scene.isDirty, Is.False);
            Assert.That(File.ReadAllBytes(Path.GetFullPath(AssetDatabase.GetAssetPath(candidate))),
                Is.EqualTo(candidateBytes));
        }

        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator EditMode_ShowsRadialColumnsAfterOpeningWithoutDirtyingTheScene()
        {
            Scene scene = EditorSceneManager.OpenScene(LightmapScene, OpenSceneMode.Single);
            LightingVerificationController controller = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<LightingVerificationController>(true))
                .Single();
            Assert.That(RadialMaterialContract.DeclaresRadialTransform(controller.OmniWitnessMaterial), Is.False,
                "開いた直後の同じ処理の中では、まだ差し替えていません。");

            for (int frame = 0; frame < 5 &&
                 !RadialMaterialContract.DeclaresRadialTransform(controller.OmniWitnessMaterial); frame++)
            {
                yield return null;
            }

            Assert.That(RadialMaterialContract.DeclaresRadialTransform(controller.OmniWitnessMaterial), Is.True);
            Assert.That(scene.isDirty, Is.False);
            Renderer candidateRenderer = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Renderer>(true))
                .First(renderer => renderer.name == "Ceiling" || renderer.sharedMaterials.Any(material =>
                    material != null && material.name.StartsWith("Omni")));
            Assert.That(candidateRenderer.sharedMaterials.All(material =>
                material == null || !RadialComparisonAssets.IsCandidateMaterial(material)), Is.True,
                "候補のMaterialの枠はRadial版へ差し替わっています。");
        }

        [Test]
        public void LoadedSceneLogarithmicSwitch_RefusesComparisonScenesBeforeTouchingMaterials()
        {
            Scene scene = EditorSceneManager.OpenScene(LitModuleScene, OpenSceneMode.Single);
            Assert.That(RadialComparisonAssets.IsComparisonScene(scene), Is.True);
            Material[] before = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Renderer>(true))
                .SelectMany(renderer => renderer.sharedMaterials)
                .ToArray();
            string[] shadersBefore = before.Select(material => material != null ? material.shader.name : null).ToArray();

            RadialRenderingSwitch.RadialRenderingSwitchResult result =
                RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Logarithmic);

            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.Reason, Does.Contain(LitModuleScene));
            Assert.That(before.Select(material => material != null ? material.shader.name : null),
                Is.EqualTo(shadersBefore));
        }

        [Test]
        public void ApplyAll_SwapsOnlyRenderersTheSceneBrgDoesNotOwnAndRestores()
        {
            // 比較用でも外部所有でもない、パッケージの永続Material（Scene BRGの自動所有の候補になる）。
            const string litPath = "Packages/com.unity.render-pipelines.universal/Runtime/Materials/Lit.mat";
            Material source = AssetDatabase.LoadAssetAtPath<Material>(litPath);
            Assert.That(source, Is.Not.Null, litPath);
            Assert.That(RadialMaterialContract.DeclaresRadialTransform(source), Is.False);

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Renderer excluded = CreateCube("Excluded", source, true);
            Renderer owned = CreateCube("Owned", source, false);

            using (RadialComparisonScope scope = RadialComparisonScope.ApplyAll(scene, out var skipped))
            {
                Assert.That(skipped, Is.Empty);
                Assert.That(scope.ReplacedRendererCount, Is.EqualTo(1));
                Assert.That(RadialMaterialContract.DeclaresRadialTransform(excluded.sharedMaterial), Is.True,
                    "Scene BRGが所有しないRendererはRadial版へ差し替える。");
                Assert.That(owned.sharedMaterial, Is.SameAs(source),
                    "Scene BRGが所有するRendererは、sidecarの無いRadial版へ替えない（Play開始の検証が止まる）。");
            }

            Assert.That(excluded.sharedMaterial, Is.SameAs(source));
            Assert.That(owned.sharedMaterial, Is.SameAs(source));
        }

        private static Renderer CreateCube(string name, Material material, bool excludeFromSceneBrg)
        {
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = name;
            if (excludeFromSceneBrg)
            {
                cube.AddComponent<Omni.BatchRendering.RadialSceneBatchRendererExclusion>();
            }

            var renderer = cube.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            return renderer;
        }

        [Test]
        public void ComparisonMaterials_AreExcludedFromTheProjectSwitch()
        {
            Material source = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/Developer/Verification/Core/Fixtures/Shaders/Materials/03_Lit_Source.mat");
            Material candidate = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/Developer/Verification/Core/Generated/Lighting/Materials/OmniDiffuse.mat");
            Material terrain = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/Developer/Verification/Core/Generated/RenderingCoverage/Terrain/TerrainLit_Source.mat");
            Material unsupported = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/Developer/Verification/Core/Fixtures/Shaders/Materials/Unsupported/LegacyDiffuse.mat");
            Assert.That(OmniComparisonAssets.IsComparisonMaterial(source), Is.True);
            Assert.That(OmniComparisonAssets.IsComparisonMaterial(candidate), Is.True);
            Assert.That(OmniComparisonAssets.IsComparisonMaterial(terrain), Is.True);
            Assert.That(OmniComparisonAssets.IsComparisonMaterial(unsupported), Is.False,
                "変換不能の診断を見るModuleのMaterialは全体切替の対象に残します。");

            OmniMaterialShaderSwitchService.Plan plan =
                OmniMaterialShaderSwitchService.Analyze(new[] { source, candidate, terrain });
            Assert.That(plan.ExemptMaterials, Is.EquivalentTo(new[] { source, candidate, terrain }));
        }
    }
}
