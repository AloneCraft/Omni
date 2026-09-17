using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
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
            Assert.That(modules.Length,Is.EqualTo(17));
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
            Assert.That(catalog.Entries.Count,Is.EqualTo(17));
            Material[] materials=AssetDatabase.FindAssets("t:Material",new[] { MaterialRoot })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Select(AssetDatabase.LoadAssetAtPath<Material>)
                .Where(material=>material!=null&&
                    (material.name.EndsWith("_Source")||material.name.EndsWith("_Omni")))
                .ToArray();
            Assert.That(materials.Length,Is.EqualTo(34));
            foreach(OmniShaderCatalog.Entry entry in catalog.Entries)
            {
                Assert.That(materials.Count(material=>material.shader==entry.SourceShader),Is.EqualTo(1),
                    entry.SourcePath+" source reference");
                Assert.That(materials.Count(material=>material.shader==entry.OmniShader),Is.EqualTo(1),
                    entry.SourcePath+" Omni reference");
            }
        }

        private static string ToAssetPath(string absolute)
        {
            string project=Path.GetFullPath(".").TrimEnd(Path.DirectorySeparatorChar)+
                Path.DirectorySeparatorChar;
            return absolute.Substring(project.Length).Replace('\\','/');
        }
    }
}
