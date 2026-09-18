using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Converter;
using Omni.Editor.Manager;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Omni.Editor.Tests
{
    public sealed class OmniProductSceneLayoutTests
    {
        private const string DemoScene="Assets/Omni/Demo/EarthToMoon/EarthToMoon.unity";
        private const string VerificationScene=
            "Assets/Omni/Verification/Functions/Shaders/StandardUrpShaders.unity";
        private const string MaterialRoot=
            "Assets/Omni/Verification/Functions/Shaders/Materials";
        private const string ModuleRoot=
            "Assets/Omni/Verification/Functions/Shaders/Modules";

        [Test]
        public void ProductHasOneDemoSceneAndStandardShadersStayInVerification()
        {
            string[] demoScenes=Directory.GetFiles(
                    Path.GetFullPath("Assets/Omni/Demo"),"*.unity",SearchOption.AllDirectories)
                .Select(ToAssetPath)
                .OrderBy(path=>path)
                .ToArray();
            Assert.That(demoScenes,Is.EqualTo(new[] { DemoScene }));
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(VerificationScene),Is.Not.Null);
            Assert.That(EditorBuildSettings.scenes.Select(scene=>scene.path),
                Is.EqualTo(new[] { DemoScene }));
            Assert.That(EditorBuildSettings.scenes[0].enabled,Is.True);
            string[] modules=Directory.GetFiles(
                Path.GetFullPath(ModuleRoot),"*.unity",SearchOption.TopDirectoryOnly);
            Assert.That(modules.Length,Is.EqualTo(23));
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(
                OmniStandardUrpShaderVerificationBuilder.UnsupportedModuleScenePath),Is.Not.Null);
        }

        [Test]
        public void PositiveModulesUseDedicatedTmpUrpLitLabelsOnly()
        {
            SceneSetup[] setup=EditorSceneManager.GetSceneManagerSetup();
            var labelMaterials=new System.Collections.Generic.HashSet<Material>();
            try
            {
                string[] modules=OmniStandardUrpShaderVerificationBuilder.GetModuleScenePaths();
                Assert.That(modules,Has.Length.EqualTo(22));
                foreach(string module in modules)
                {
                    EditorSceneManager.OpenScene(module,OpenSceneMode.Single);
                    Assert.That(Object.FindObjectsByType<TextMesh>(FindObjectsInactive.Include),Is.Empty,
                        module+" must not contain legacy TextMesh.");
                    TextMeshPro[] labels=Object.FindObjectsByType<TextMeshPro>(FindObjectsInactive.Include);
                    Assert.That(labels,Has.Length.EqualTo(1),module);
                    Material material=labels[0].fontSharedMaterial;
                    Assert.That(material,Is.Not.Null,module);
                    Assert.That(AssetDatabase.GetAssetPath(material.shader),
                        Is.EqualTo("Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-URP Lit.shadergraph"),
                        module);
                    Assert.That(labelMaterials.Add(material),Is.True,
                        module+" must own a dedicated label Material.");
                }
            }
            finally
            {
                RestoreSceneSetup(setup);
            }
            Assert.That(labelMaterials,Has.Count.EqualTo(22));
        }

        [Test]
        public void UnsupportedModuleContainsOnlyTheThreeIntentionalNegativeFixtures()
        {
            SceneSetup[] setup=EditorSceneManager.GetSceneManagerSetup();
            try
            {
                EditorSceneManager.OpenScene(
                    OmniStandardUrpShaderVerificationBuilder.UnsupportedModuleScenePath,
                    OpenSceneMode.Single);
                Assert.That(Object.FindObjectsByType<TextMesh>(FindObjectsInactive.Include),
                    Has.Length.EqualTo(1));
                Assert.That(Object.FindObjectsByType<TextMeshPro>(FindObjectsInactive.Include),
                    Has.Length.EqualTo(1));
                AssertShader("LegacyGUIText","GUI/Text Shader");
                AssertShader("LegacyDiffuse","Legacy Shaders/Diffuse");
                AssertShader("UnsupportedUrpForward",
                    "Omni/Tests/Unsupported/UrpDeferredOnly");
            }
            finally
            {
                RestoreSceneSetup(setup);
            }
        }

        [Test]
        public void DevelopmentHasNoAcceptanceOrRelocatedReferenceScenes()
        {
            Assert.That(Directory.Exists(Path.GetFullPath("Assets/Development/ReferenceScenes")),Is.False);
            Assert.That(Directory.Exists(Path.GetFullPath("Assets/Development/ReferenceAssets")),Is.False);
            Assert.That(Directory.Exists(Path.GetFullPath("Assets/Development/Acceptance")),Is.False);
            Assert.That(Directory.Exists(Path.GetFullPath("Assets/Development/Samples")),Is.False);
            Assert.That(Directory.Exists(Path.GetFullPath("Assets/Samples/Universal Render Pipeline")),Is.True);
            Assert.That(Directory.Exists(Path.GetFullPath("Assets/SharedAssets")),Is.True);
            Assert.That(Directory.Exists(Path.GetFullPath("Assets/Settings")),Is.True);
            foreach(string template in new[] { "Cockpit", "Garden", "Oasis", "Terminal" })
            {
                Assert.That(Directory.Exists(Path.GetFullPath("Assets/Scenes/"+template)),Is.True,
                    template+" must remain at its imported default path.");
            }
            string[] developmentScenes=Directory.GetFiles(
                Path.GetFullPath("Assets/Development"),"*.unity",SearchOption.AllDirectories);
            Assert.That(developmentScenes.Any(path=>
                path.IndexOf("Acceptance",System.StringComparison.OrdinalIgnoreCase)>=0),Is.False);
        }

        [Test]
        public void VerificationMaterialsReferenceEveryCatalogShaderExactly()
        {
            OmniShaderCatalog catalog=AssetDatabase.LoadAssetAtPath<OmniShaderCatalog>(
                OmniGeneratedAssetPaths.ProductShaderCatalogPath);
            Assert.That(catalog,Is.Not.Null);
            Assert.That(catalog.Entries.Count,Is.EqualTo(22));
            Material[] materials=AssetDatabase.FindAssets("t:Material",new[] { MaterialRoot })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Select(AssetDatabase.LoadAssetAtPath<Material>)
                .Where(material=>material!=null&&
                    (material.name.EndsWith("_Source")||material.name.EndsWith("_Omni")))
                .ToArray();
            Assert.That(materials.Length,Is.EqualTo(44));
            foreach(OmniShaderCatalog.Entry entry in catalog.Entries)
            {
                Assert.That(materials.Count(material=>material.shader==entry.SourceShader),Is.EqualTo(1),
                    entry.SourcePath+" source reference");
                Assert.That(materials.Count(material=>material.shader==entry.OmniShader),Is.EqualTo(1),
                    entry.SourcePath+" Omni reference");
            }
        }

        private static void AssertShader(string objectName,string shaderName)
        {
            GameObject gameObject=GameObject.Find(objectName);
            Assert.That(gameObject,Is.Not.Null,objectName);
            Renderer renderer=gameObject.GetComponent<Renderer>();
            Assert.That(renderer,Is.Not.Null,objectName);
            Assert.That(renderer.sharedMaterial,Is.Not.Null,objectName);
            Assert.That(renderer.sharedMaterial.shader,Is.Not.Null,objectName);
            Assert.That(renderer.sharedMaterial.shader.name,Is.EqualTo(shaderName),objectName);
        }

        private static void RestoreSceneSetup(SceneSetup[] setup)
        {
            if(setup!=null&&setup.Any(item=>!string.IsNullOrEmpty(item.path)))
                EditorSceneManager.RestoreSceneManagerSetup(setup);
            else
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        }

        private static string ToAssetPath(string absolute)
        {
            string project=Path.GetFullPath(".").TrimEnd(Path.DirectorySeparatorChar)+
                Path.DirectorySeparatorChar;
            return absolute.Substring(project.Length).Replace('\\','/');
        }
    }
}
