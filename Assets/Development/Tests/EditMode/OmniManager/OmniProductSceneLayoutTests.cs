using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Converter;
using Omni.Editor.Manager;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Tests
{
    public sealed class OmniProductSceneLayoutTests
    {
        // 製品デモ(Build Settings)はDemoSceneだけです。2026-09-25にEarthToMoon2へ切り替え、旧EarthToMoonは並存するデモとして残します。
        // 2026-09-26にSolarSystem(Build Settings未登録)を並存するデモとして追加しました。
        private const string DemoScene=OmniProductDemo.ScenePath;
        private static readonly string[] AllowedDemoScenes={OmniProductDemo.LegacyScenePath,DemoScene,OmniProductDemo.SolarSystemScenePath};
        private const string VerificationScene=
            "Assets/Omni/Verification/Functions/Shaders/StandardUrpShaders.unity";
        private const string MaterialRoot=
            "Assets/Omni/Verification/Functions/Shaders/Materials";
        private const string ModuleRoot=
            "Assets/Omni/Verification/Functions/Shaders/Modules";

        [Test]
        public void ProductDemoScenesAreAllowListedAndStandardShadersStayInVerification()
        {
            string[] demoScenes=Directory.GetFiles(
                    Path.GetFullPath("Assets/Omni/Demo"),"*.unity",SearchOption.AllDirectories)
                .Select(ToAssetPath)
                .OrderBy(path=>path)
                .ToArray();
            Assert.That(demoScenes,Does.Contain(DemoScene));
            Assert.That(demoScenes,Is.SubsetOf(AllowedDemoScenes));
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

        /// <summary>
        /// Assets/Omni/Demo配下のSceneが許可リストに収まり、Build Settingsの先頭が製品デモであることだけを確かめます。
        /// 上のテストはBuild Settingsの全件一致も要求していて、Terminal側のSceneの登録(bf1460ec)で以前から失敗しているため、
        /// 許可リストの変更をその既存の失敗と切り離して観測できるようにします。
        /// </summary>
        [Test]
        public void ProductDemoScenesAreAllowListed()
        {
            string[] demoScenes=Directory.GetFiles(
                    Path.GetFullPath("Assets/Omni/Demo"),"*.unity",SearchOption.AllDirectories)
                .Select(ToAssetPath)
                .OrderBy(path=>path)
                .ToArray();
            Assert.That(demoScenes,Does.Contain(DemoScene));
            Assert.That(demoScenes,Is.SubsetOf(AllowedDemoScenes));
            Assert.That(EditorBuildSettings.scenes.Length,Is.GreaterThan(0));
            Assert.That(EditorBuildSettings.scenes[0].path,Is.EqualTo(DemoScene));
            Assert.That(EditorBuildSettings.scenes.Select(scene=>scene.path),
                Has.None.EqualTo(OmniProductDemo.SolarSystemScenePath));
        }

        [Test]
        public void StandardShaderHubHasNoLeakedFixtureOrBakeBinding()
        {
            SceneSetup[] setup=EditorSceneManager.GetSceneManagerSetup();
            try
            {
                UnityEngine.SceneManagement.Scene scene=
                    EditorSceneManager.OpenScene(VerificationScene,OpenSceneMode.Single);
                GameObject[] roots=scene.GetRootGameObjects();

                GameObject[] planes=roots.Where(root=>root.name=="Plane").ToArray();
                Assert.That(planes,Has.Length.EqualTo(1),
                    "比較fixtureの影を確認する受け面はHubに1枚だけ必要です。");
                MeshRenderer shadowReceiver=planes[0].GetComponent<MeshRenderer>();
                Assert.That(shadowReceiver,Is.Not.Null);
                Assert.That(shadowReceiver.receiveShadows,Is.True);
                Assert.That(
                    AssetDatabase.GetAssetPath(shadowReceiver.sharedMaterial),
                    Is.EqualTo(
                        "Assets/Omni/Verification/Functions/Shaders/Materials/ShadowReceiver.mat"),
                    "Package Materialを直接参照するとProject Material切替をHardBlockします。");
                Assert.That(roots.Select(root=>root.name),
                    Has.None.EqualTo("RadialBakeBinding"),
                    "Hubに空のBake結果を残してはいけません。");
                Assert.That(
                    Object.FindObjectsByType<Omni.Bake.RadialBakeBinding>(
                        FindObjectsInactive.Include,FindObjectsSortMode.None),
                    Is.Empty);
            }
            finally
            {
                RestoreSceneSetup(setup);
            }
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
        public void DevelopmentHasNoAcceptanceOrRelocatedReferenceScenes_AndOnlyApprovedSample()
        {
            Assert.That(Directory.Exists(Path.GetFullPath("Assets/Development/ReferenceScenes")),Is.False);
            Assert.That(Directory.Exists(Path.GetFullPath("Assets/Development/ReferenceAssets")),Is.False);
            Assert.That(Directory.Exists(Path.GetFullPath("Assets/Development/Acceptance")),Is.False);
            string developmentSamples=Path.GetFullPath("Assets/Development/Samples");
            Assert.That(Directory.Exists(developmentSamples),Is.True);
            Assert.That(Directory.GetDirectories(developmentSamples)
                .Select(Path.GetFileName),Is.EquivalentTo(new[] { "DotsRadial" }));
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

        [Test]
        public void VerificationWindow_LoadAndUnloadModules_PreservesHub()
        {
            SceneSetup[] setup=EditorSceneManager.GetSceneManagerSetup();
            try
            {
                string loaded=OmniStandardUrpShaderVerificationWindow.
                    LoadHubAndModulesForAutomation();
                Assert.That(loaded,Does.Contain("22 Modules"));
                string[] paths=OmniStandardUrpShaderVerificationBuilder.GetModuleScenePaths();
                Assert.That(paths,Has.Length.EqualTo(22));
                Assert.That(paths.All(path=>
                    SceneManager.GetSceneByPath(path).isLoaded),Is.True);

                Assert.That(
                    OmniStandardUrpShaderVerificationWindow.TryUnloadModules(
                        out string unloaded),
                    Is.True,unloaded);
                Assert.That(unloaded,Does.Contain("Unloaded 22 Modules"));
                Assert.That(paths.All(path=>
                    !SceneManager.GetSceneByPath(path).isLoaded),Is.True);
                Assert.That(
                    SceneManager.GetSceneByPath(VerificationScene).isLoaded,Is.True);
            }
            finally
            {
                RestoreSceneSetup(setup);
            }
        }

        [Test]
        public void VerificationBuilder_WhenLoadedSceneIsDirty_RefusesBeforeOpeningFixtures()
        {
            SceneSetup[] setup=EditorSceneManager.GetSceneManagerSetup();
            try
            {
                UnityEngine.SceneManagement.Scene dirtyScene=EditorSceneManager.NewScene(
                    NewSceneSetup.EmptyScene,NewSceneMode.Single);
                new GameObject("Unsaved Verification Work");
                EditorSceneManager.MarkSceneDirty(dirtyScene);
                Assert.That(dirtyScene.isDirty,Is.True);

                System.InvalidOperationException exception=Assert.Throws<System.InvalidOperationException>(
                    ()=>OmniStandardUrpShaderVerificationBuilder.Build());
                Assert.That(exception.Message,Does.Contain("unsaved changes"));
                Assert.That(exception.Message,Does.Contain(dirtyScene.name));
            }
            finally
            {
                RestoreSceneSetup(setup);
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
