using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Converter;
using Omni.Editor.Manager;
using Omni.Verification;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Tests
{
    public sealed class OmniProductSceneLayoutTests
    {
        // 製品デモ(Build Settings)はDemoSceneだけです。2026-09-25にEarthToMoonへ切り替え、2026-09-30に旧EarthToMoonを削除しました。
        // 2026-09-26にSolarSystem、2026-10-03にCosmicScaleとその2つ目のCosmicHierarchy、2026-10-06に3つ目のCosmicEvents(いずれもBuild Settings未登録)を並存するデモとして追加しました。
        // 2026-10-19にMoon(月の高さのストリーミング。Build Settings未登録)を並存するデモとして追加しました。
        private static readonly string DemoScene=OmniProductDemo.ScenePath;
        private static readonly string[] AllowedDemoScenes={DemoScene,OmniProductDemo.SolarSystemScenePath,OmniProductDemo.CosmicScaleScenePath,OmniProductDemo.CosmicHierarchyScenePath,OmniProductDemo.CosmicEventsScenePath,OmniProductDemo.MoonScenePath};
        // Build Settingsの正本（2026-09-29決定）: 先頭が製品デモ、続いてTerminalが実行時にロードする4 Scene。
        private static readonly string[] BuildScenes={
            DemoScene,
            "Assets/Scenes/Terminal/TerminalScene.unity",
            "Assets/Scenes/Cockpit/CockpitScene.unity",
            "Assets/Scenes/Oasis/OasisScene.unity",
            "Assets/Scenes/Garden/GardenScene.unity",
        };
        // 2026-09-29に全Moduleを単独で開けるSceneへ変え、Moduleを加算ロードする旧Hubを削除しました。
        private const string RemovedHubSceneName="StandardUrpShaders";
        private const string VerificationRoot="Assets/Omni/Core/Verification";
        private const string MaterialRoot=
            "Assets/Omni/Core/Verification/Fixtures/Shaders/Materials";
        private const string ModuleRoot=
            "Assets/Omni/Core/Verification/Fixtures/Shaders/StandardModules";

        // デモの配布物は Assets/Omni/Demos を丸ごと同梱します（Packaging/packages.json の demo.source）。
        // 製品に含めない開発用のデモ（Asteria など）は Assets/Omni/Development に置き、ここへ残骸を残さないことを保証します。
        // 2026-10-10: 初期の Asteria の寸法表が残っていてデモ配布物へ入る状態を、シーンだけを見る許可リストが拾えなかった。
        [Test]
        public void ProductDemoFolderHoldsOnlyProductDemos()
        {
            string[] folders=Directory.GetDirectories(Path.GetFullPath("Assets/Omni/Demos"))
                .Select(path=>Path.GetFileName(path))
                .OrderBy(name=>name)
                .ToArray();
            Assert.That(folders,
                // Shared は製品デモが共通で使う部品（天体の表面の値 Omni.Demos.Bodies。2026-11-12。同じ日に PlanetSurface を解体して外した）。
                Is.SubsetOf(new[]{"CosmicScale","EarthToMoon","Materials","Moon","Shared","SolarSystem"}),
                "Assets/Omni/Demos は製品のデモ配布物に丸ごと入ります。開発用のデモは Assets/Omni/Development に置いてください");
        }

        [Test]
        public void ProductDemoScenesAreAllowListedAndStandardShadersStayInVerification()
        {
            string[] demoScenes=Directory.GetFiles(
                    Path.GetFullPath("Assets/Omni/Demos"),"*.unity",SearchOption.AllDirectories)
                .Select(ToAssetPath)
                .OrderBy(path=>path)
                .ToArray();
            Assert.That(demoScenes,Does.Contain(DemoScene));
            Assert.That(demoScenes,Is.SubsetOf(AllowedDemoScenes));
            string[] legacyHubs=AssetDatabase.FindAssets("t:Scene "+RemovedHubSceneName,new[]{VerificationRoot})
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(path=>string.Equals(Path.GetFileNameWithoutExtension(path),RemovedHubSceneName,
                    System.StringComparison.OrdinalIgnoreCase))
                .ToArray();
            Assert.That(legacyHubs,Is.Empty,"廃止したシェーダー検証 Hub を配布用の検証フォルダに戻さないでください。");
            Assert.That(EditorBuildSettings.scenes.Select(scene=>scene.path),
                Is.EqualTo(BuildScenes));
            Assert.That(EditorBuildSettings.scenes.All(scene=>scene.enabled),Is.True);
            Assert.That(EditorBuildSettings.scenes.Select(scene=>scene.path),
                Has.None.EqualTo(OmniProductDemo.SolarSystemScenePath));
            Assert.That(EditorBuildSettings.scenes.Select(scene=>scene.path),
                Has.None.EqualTo(OmniProductDemo.CosmicScaleScenePath));
            Assert.That(EditorBuildSettings.scenes.Select(scene=>scene.path),
                Has.None.EqualTo(OmniProductDemo.CosmicHierarchyScenePath));
            Assert.That(EditorBuildSettings.scenes.Select(scene=>scene.path),
                Has.None.EqualTo(OmniProductDemo.CosmicEventsScenePath));
            string[] modules=Directory.GetFiles(
                Path.GetFullPath(ModuleRoot),"*.unity",SearchOption.TopDirectoryOnly);
            Assert.That(modules.Length,Is.EqualTo(OmniStandardUrpShaderVerificationBuilder.ModuleCount));
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(
                OmniStandardUrpShaderVerificationBuilder.UnsupportedModuleScenePath),Is.Not.Null);
        }

        /// <summary>
        /// 各Module Sceneが単独で確認できること        /// <summary>
        /// 各Module Sceneが単独で確認できること（ライト、影の受け面、主Cameraと共通操作、往復対象）と、
        /// 空のBake結果を残していないことを確かめます。
        /// </summary>
        [Test]
        public void ShaderModulesAreSelfContainedWithoutLeakedBakeBinding()
        {
            SceneSetup[] setup=EditorSceneManager.GetSceneManagerSetup();
            try
            {
                string[] modules=OmniStandardUrpShaderVerificationBuilder.GetModuleScenePaths()
                    .Append(OmniStandardUrpShaderVerificationBuilder.UnsupportedModuleScenePath)
                    .ToArray();
                Assert.That(modules,Has.Length.EqualTo(18));
                foreach(string module in modules)
                {
                    UnityEngine.SceneManagement.Scene scene=
                        EditorSceneManager.OpenScene(module,OpenSceneMode.Single);
                    GameObject[] roots=scene.GetRootGameObjects();

                    GameObject[] planes=roots.Where(root=>root.name=="Plane").ToArray();
                    Assert.That(planes,Has.Length.EqualTo(1),
                        module+": 比較fixtureの影を確認する受け面は1枚だけ必要です。");
                    MeshRenderer shadowReceiver=planes[0].GetComponent<MeshRenderer>();
                    Assert.That(shadowReceiver,Is.Not.Null,module);
                    Assert.That(shadowReceiver.receiveShadows,Is.True,module);
                    Assert.That(
                        AssetDatabase.GetAssetPath(shadowReceiver.sharedMaterial),
                        Is.EqualTo(
                            "Assets/Omni/Core/Verification/Fixtures/Shaders/Materials/ShadowReceiver.mat"),
                        module+": Package Materialを直接参照するとProject Material切替をHardBlockします。");
                    Assert.That(roots.Select(root=>root.name),
                        Has.None.EqualTo("RadialBakeBinding"),
                        module+": 空のBake結果を残してはいけません。");

                    Light[] lights=Object.FindObjectsByType<Light>(FindObjectsInactive.Include);
                    Assert.That(lights.Count(light=>light.type==LightType.Directional),Is.EqualTo(1),module);
                    Camera[] cameras=Object.FindObjectsByType<Camera>(FindObjectsInactive.Include);
                    Assert.That(cameras,Has.Length.EqualTo(1),module);
                    Assert.That(cameras[0].GetComponent<RadialCamera>(),Is.Not.Null,module);
                    Assert.That(cameras[0].GetComponent<Omni.Verification.OmniVerificationFlyCamera>(),
                        Is.Not.Null,module);
                    Omni.Verification.OmniVerificationSceneControls controls=
                        cameras[0].GetComponent<Omni.Verification.OmniVerificationSceneControls>();
                    Assert.That(controls,Is.Not.Null,module);
                    Assert.That(controls.RadialCamera,Is.SameAs(cameras[0].GetComponent<RadialCamera>()),module);
                    Assert.That(controls.Motion,Is.Not.Null,module);
                    bool unsupported=module==OmniStandardUrpShaderVerificationBuilder.UnsupportedModuleScenePath;
                    Assert.That(controls.Motion.HasTargets,Is.EqualTo(!unsupported),
                        module+": 比較の組だけを往復させ、変換診断Moduleは動かしません。");
                }
            }
            finally
            {
                RestoreSceneSetup(setup);
            }
        }

        [Test]
        public void PositiveModulesLabelTheirColumnsWithoutTextAssets()
        {
            SceneSetup[] setup=EditorSceneManager.GetSceneManagerSetup();
            try
            {
                string[] modules=OmniStandardUrpShaderVerificationBuilder.GetModuleScenePaths();
                Assert.That(modules,Has.Length.EqualTo(OmniStandardUrpShaderVerificationBuilder.ModuleCount));
                foreach(string module in modules)
                {
                    EditorSceneManager.OpenScene(module,OpenSceneMode.Single);
                    // 名札は3D文字の資産（TextMesh／TextMeshPro）を使わず、共通操作のUIで出す。
                    Assert.That(Object.FindObjectsByType<TextMesh>(FindObjectsInactive.Include),Is.Empty,module);
                    Assert.That(Object.FindObjectsByType<TextMeshPro>(FindObjectsInactive.Include),Is.Empty,module);
                    OmniVerificationSceneControls controls=
                        Object.FindAnyObjectByType<OmniVerificationSceneControls>(FindObjectsInactive.Include);
                    Assert.That(controls,Is.Not.Null,module);
                    Assert.That(controls.Description,Is.Not.Empty,module);
                    Assert.That(controls.ColumnLabels.Select(column=>column.text),
                        Is.EqualTo(new[] { "URP","Radial identity","Radial log" }),module);
                    Assert.That(controls.ColumnLabels.All(column=>column.anchor!=null),Is.True,module);
                }
            }
            finally
            {
                RestoreSceneSetup(setup);
            }
            Assert.That(AssetDatabase.IsValidFolder(MaterialRoot+"/Labels"),Is.False);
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
                // TextMeshは意図した負例（Legacy GUI/Text）の1つだけで、名札は共通操作のUIで出す。
                Assert.That(Object.FindObjectsByType<TextMesh>(FindObjectsInactive.Include),
                    Has.Length.EqualTo(1));
                Assert.That(Object.FindObjectsByType<TextMeshPro>(FindObjectsInactive.Include),
                    Is.Empty);
                OmniVerificationSceneControls controls=
                    Object.FindAnyObjectByType<OmniVerificationSceneControls>(FindObjectsInactive.Include);
                Assert.That(controls,Is.Not.Null);
                Assert.That(controls.Description,Is.EqualTo("Expected conversion errors"));
                Assert.That(controls.ColumnLabels.Select(column=>column.text),
                    Is.EqualTo(new[] { "Legacy GUI/Text","Legacy Diffuse","URP Deferred-only" }));
                Assert.That(controls.ColumnLabels.All(column=>column.anchor!=null),Is.True);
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
            Assert.That(Directory.Exists(Path.GetFullPath("Assets/Omni/Development/ReferenceScenes")),Is.False);
            Assert.That(Directory.Exists(Path.GetFullPath("Assets/Omni/Development/ReferenceAssets")),Is.False);
            Assert.That(Directory.Exists(Path.GetFullPath("Assets/Omni/Development/Acceptance")),Is.False);
            Assert.That(Directory.Exists(Path.GetFullPath("Assets/Omni/Development/Samples")),Is.False,
                "Samples was split into Experimental (DotsRadial) and Development/Distribution (UrpPackageSamples).");
            string experimental=Path.GetFullPath("Assets/Omni/Experimental");
            Assert.That(Directory.GetDirectories(experimental)
                .Select(Path.GetFileName),Is.EquivalentTo(new[] { "DotsRadial", "Exploration", "Nature", "VirtualGeometry", "VirtualObject" }),
                "Exploration は Omni.Exploration.Core（共通探索ID/カタログ/履歴、DevelopmentDocs/Plans/SolarSystemScalableExploration.md）。"+
                "VirtualGeometry（Streaming を含む）・VirtualObject・Nature は試験段階の部品として Core から分けた（2026-11-17、DevelopmentDocs/Architecture.md）。");
            // VG と Streaming は本体（UPM com.omni.rendering）に入らない。試験段階の部品として選んで取り込む。
            Assert.That(Directory.Exists(Path.GetFullPath("Assets/Omni/Core/VirtualGeometry")),Is.False);
            Assert.That(Directory.Exists(Path.GetFullPath("Assets/Omni/Core/Streaming")),Is.False);
            Assert.That(Directory.Exists(Path.GetFullPath("Assets/Omni/Experimental/Core/VirtualGeometry/Streaming/Common")),Is.True);
            string distribution=Path.GetFullPath("Assets/Omni/Development/Distribution");
            Assert.That(Directory.GetDirectories(distribution)
                .Select(Path.GetFileName),Is.EquivalentTo(new[] { "PackageSamples", "UrpPackageSamples" }));
            // UrpPackageSamples は URP Package Samples を対数（Radial）で描くための代わりのシェーダーの登録（006ae263、2026-10-01）。
            Assert.That(Directory.Exists(Path.GetFullPath("Assets/Samples/Universal Render Pipeline")),Is.True);
            Assert.That(Directory.Exists(Path.GetFullPath("Assets/SharedAssets")),Is.True);
            Assert.That(Directory.Exists(Path.GetFullPath("Assets/Settings")),Is.True);
            foreach(string template in new[] { "Cockpit", "Garden", "Oasis", "Terminal" })
            {
                Assert.That(Directory.Exists(Path.GetFullPath("Assets/Scenes/"+template)),Is.True,
                    template+" must remain at its imported default path.");
            }
            string[] developmentScenes=Directory.GetFiles(
                Path.GetFullPath("Assets/Omni/Development"),"*.unity",SearchOption.AllDirectories);
            Assert.That(developmentScenes.Any(path=>
                path.IndexOf("Acceptance",System.StringComparison.OrdinalIgnoreCase)>=0),Is.False);
        }

        [Test]
        public void VerificationMaterialsReferenceEverySourceShaderExactlyWithoutRadialMaterials()
        {
            System.Collections.Generic.IReadOnlyList<OmniStandardUrpShaderVerificationBuilder.ModuleSpec> modules=
                OmniStandardUrpShaderVerificationBuilder.GetModuleSpecs();
            Assert.That(modules.Count,Is.EqualTo(OmniStandardUrpShaderVerificationBuilder.ModuleCount));
            Material[] all=AssetDatabase.FindAssets("t:Material",new[] { MaterialRoot })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Select(AssetDatabase.LoadAssetAtPath<Material>)
                .Where(material=>material!=null)
                .ToArray();
            // 比較Sceneは全ての列で元のMaterialを保存し、Radialの列は比較スコープが撮影の間だけ差し替えます。
            Assert.That(all.Where(material=>RadialMaterialContract.DeclaresRadialTransform(material))
                .Select(material=>material.name),Is.Empty);
            Material[] materials=all.Where(material=>material.name.EndsWith("_Source")).ToArray();
            Assert.That(materials.Length,Is.EqualTo(OmniStandardUrpShaderVerificationBuilder.ModuleCount));
            foreach(OmniStandardUrpShaderVerificationBuilder.ModuleSpec entry in modules)
            {
                Assert.That(materials.Count(material=>material.shader==entry.SourceShader),Is.EqualTo(1),
                    entry.SourcePath+" source reference");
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
