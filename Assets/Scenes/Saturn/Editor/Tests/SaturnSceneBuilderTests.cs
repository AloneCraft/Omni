using System.IO;
using NUnit.Framework;
using Omni.Celestial;
using UnityEditor.SceneManagement;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Saturn.Editor.Tests{
    /// <summary>
    /// Saturn Scene Builderが使う生成MeshとAuthoring AssetからCore定義への変換を検証します。
    /// </summary>
    public sealed class SaturnSceneBuilderTests{
        [Test,Category("Unit")]
        public void CreateMacroRingMesh_土星本体の外側に両面リングを生成する(){
            Mesh mesh=SaturnMacroMeshBuilder.CreateMacroRingMesh(
                "TestRing",
                74658000.0,
                136780000.0,
                116460000.0,
                64,
                4);
            try{
                Assert.Greater(mesh.vertexCount,0);
                Assert.Greater(mesh.triangles.Length,0);
                Assert.Greater(mesh.bounds.extents.x,0.5f);
                Assert.Greater(mesh.bounds.extents.z,0.5f);

                Vector3[] normals=mesh.normals;
                bool hasTop=false;
                bool hasBottom=false;
                for(int i=0;i<normals.Length;i++){
                    hasTop|=normals[i].y>0.9f;
                    hasBottom|=normals[i].y<-0.9f;
                }

                Assert.IsTrue(hasTop);
                Assert.IsTrue(hasBottom);
            }finally{
                Object.DestroyImmediate(mesh);
            }
        }

        [Test,Category("Unit")]
        public void CreateParticleQuad_原点中心のMeso粒子Quadを生成する(){
            Mesh mesh=SaturnMesoBrgAssetBuilder.CreateParticleQuad();
            try{
                Assert.AreEqual(4,mesh.vertexCount);
                Assert.AreEqual(6,mesh.triangles.Length);
                Assert.AreEqual(1.0f,mesh.bounds.size.x,1e-6f);
                Assert.AreEqual(1.0f,mesh.bounds.size.y,1e-6f);
                Assert.AreEqual(0.0f,mesh.bounds.center.z,1e-6f);
            }finally{
                Object.DestroyImmediate(mesh);
            }
        }

        [Test,Category("Asset")]
        public void SourceLockEvidence_規約とダウンロード証跡をTextAssetとして保持する(){
            TextAsset license=AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Scenes/Saturn/Configuration/SaturnLicenseSourceSnapshot.txt");
            TextAsset downloadEvidence=AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Scenes/Saturn/Configuration/SaturnDownloadEvidence.txt");

            Assert.IsNotNull(license);
            Assert.IsNotNull(downloadEvidence);
            StringAssert.Contains("https://voicevox.hiroshiba.jp/term/",license.text);
            StringAssert.Contains("https://pixabay.com/service/license-summary/",license.text);
            StringAssert.Contains("https://pixabay.com/music/ambient-space-ambient-cinematic-music-338203/",downloadEvidence.text);
            StringAssert.Contains("VOICEVOX:九州そら",downloadEvidence.text);
        }

        [Test,Category("Unit")]
        public void DemoDefinitionAsset_小規模設定から有効な不変Core定義を生成できる(){
            CelestialCatalogAsset catalog=ScriptableObject.CreateInstance<CelestialCatalogAsset>();
            SaturnRingDefinitionAsset ring=ScriptableObject.CreateInstance<SaturnRingDefinitionAsset>();
            SaturnShowDefinitionAsset show=ScriptableObject.CreateInstance<SaturnShowDefinitionAsset>();
            SaturnDemoDefinitionAsset demo=ScriptableObject.CreateInstance<SaturnDemoDefinitionAsset>();
            try{
                catalog.ConfigureForEditor(1,new[]{
                    new CelestialBodyAuthoring("Sun","Sun","1392700000","1988500000000000000000000000000","7.25"),
                    new CelestialBodyAuthoring("Saturn","Saturn","116460000","568340000000000000000000000000","26.73",true,"Sun","1433530000000","929596608","0.0565","2.485"),
                });
                ring.ConfigureForEditor(74658000.0,136780000.0,5000.0,128,64,0.000325);
                show.ConfigureForEditor(180.0,1000.0,0.0,0.00015);
                demo.ConfigureForEditor(catalog,"Saturn",1234U,1U,8,ring,show,0.25f,3.0f,0.0f,2.0f,3.7931187e16);

                Assert.IsTrue(demo.TryCreateCoreDefinition(out SaturnDemoDefinition definition,out string error),error);
                Assert.IsTrue(definition.IsValid);
                Assert.AreEqual(8,definition.ResidentParticleCount);
                Assert.AreEqual(180.0,definition.Show.DurationSeconds,1e-12);
            }finally{
                Object.DestroyImmediate(demo);
                Object.DestroyImmediate(show);
                Object.DestroyImmediate(ring);
                Object.DestroyImmediate(catalog);
            }
        }

        [Test,Category("Unit")]
        public void DemoDefinitionAsset_未設定Catalogを検証エラーとして返す(){
            SaturnDemoDefinitionAsset demo=ScriptableObject.CreateInstance<SaturnDemoDefinitionAsset>();
            try{
                Assert.IsFalse(demo.TryCreateCoreDefinition(out _,out string error));
                Assert.IsFalse(string.IsNullOrWhiteSpace(error));
            }finally{
                Object.DestroyImmediate(demo);
            }
        }

        [Test,Category("Asset")]
        public void DefinitionAssets_永続Assetとして読み込める(){
            SaturnRingDefinitionAsset ring=AssetDatabase.LoadAssetAtPath<SaturnRingDefinitionAsset>(SaturnRingSnapshotProvider.AssetPath);
            SaturnShowDefinitionAsset show=AssetDatabase.LoadAssetAtPath<SaturnShowDefinitionAsset>("Assets/Scenes/Saturn/Configuration/SaturnShowDefinition.asset");
            SaturnDemoDefinitionAsset demo=AssetDatabase.LoadAssetAtPath<SaturnDemoDefinitionAsset>("Assets/Scenes/Saturn/Configuration/SaturnDemoDefinition.asset");

            Assert.IsNotNull(ring);
            Assert.IsNotNull(show);
            Assert.IsNotNull(demo);
            Assert.IsTrue(ring.TryCreateCoreDefinition(out _,out string ringError),ringError);
            Assert.IsTrue(show.TryCreateCoreDefinition(out _,out string showError),showError);
            Assert.IsTrue(demo.TryValidate(out string demoError),demoError);
        }

        [Test,Category("Integration")]
        public void Build_同一入力を再実行してもSceneのバイト列を変更しない(){
            string firstPath=SaturnSceneBuilder.Build();
            SaturnSceneValidationResult validation=SaturnSceneValidator.ValidateBuiltScene();
            Assert.IsTrue(validation.IsValid,validation.ToDisplayString());
            byte[] firstBytes=File.ReadAllBytes(firstPath);

            string secondPath=SaturnSceneBuilder.Build();
            byte[] secondBytes=File.ReadAllBytes(secondPath);

            Assert.AreEqual(firstPath,secondPath);
            CollectionAssert.AreEqual(firstBytes,secondBytes);
        }

        [Test,Category("Integration")]
        public void Build_通常ショーから分離した無効benchmarkCameraを生成する(){
            string path=SaturnSceneBuilder.Build();
            Scene scene=EditorSceneManager.OpenScene(path,OpenSceneMode.Additive);
            try{
                SaturnBenchmarkCameraRig rig=FindInScene<SaturnBenchmarkCameraRig>(scene);
                Assert.IsNotNull(rig);
                Camera benchmarkCamera=rig.BenchmarkCamera;
                Assert.IsNotNull(benchmarkCamera);
                Assert.IsFalse(benchmarkCamera.gameObject.activeSelf);
                Assert.IsFalse(benchmarkCamera.enabled);
                global::Omni.RadialCamera radialCamera=benchmarkCamera.GetComponent<global::Omni.RadialCamera>();
                Assert.IsNotNull(radialCamera);
                Assert.IsFalse(radialCamera.enabled);
                Assert.IsNotNull(benchmarkCamera.GetComponent("UniversalAdditionalCameraData"));
                Assert.AreNotEqual("MainCamera",benchmarkCamera.tag);
            }finally{
                if(scene.IsValid()&&scene.isLoaded){
                    EditorSceneManager.CloseScene(scene,true);
                }
            }
        }

        [Test,Category("Unit")]
        public void BenchmarkCameraRig_EnterAndExit_RestoresShowCameraAndRingTarget(){
            var ringObject=new GameObject("Test Saturn Meso BRG");
            var showCameraObject=new GameObject("Test Show Camera");
            var benchmarkCameraObject=new GameObject("Test Benchmark Camera");
            var rigObject=new GameObject("Test Benchmark Rig");
            try{
                SaturnRingRenderer ringRenderer=ringObject.AddComponent<SaturnRingRenderer>();
                Camera showCamera=showCameraObject.AddComponent<Camera>();
                Camera benchmarkCamera=benchmarkCameraObject.AddComponent<Camera>();
                ringRenderer.SetRenderingCameras(new[]{showCamera});

                SaturnBenchmarkCameraRig rig=rigObject.AddComponent<SaturnBenchmarkCameraRig>();
                rig.Configure(ringRenderer,benchmarkCamera);

                Assert.IsTrue(rig.TryEnterBenchmark(out string error),error);
                CollectionAssert.AreEqual(new[]{benchmarkCamera},ringRenderer.GetRenderingCameras());
                Assert.IsFalse(showCamera.enabled);
                Assert.IsTrue(benchmarkCamera.gameObject.activeSelf);
                Assert.IsTrue(benchmarkCamera.enabled);

                rig.ExitBenchmark();
                CollectionAssert.AreEqual(new[]{showCamera},ringRenderer.GetRenderingCameras());
                Assert.IsTrue(showCamera.enabled);
                Assert.IsFalse(benchmarkCamera.gameObject.activeSelf);
                Assert.IsFalse(benchmarkCamera.enabled);
            }finally{
                Object.DestroyImmediate(rigObject);
                Object.DestroyImmediate(benchmarkCameraObject);
                Object.DestroyImmediate(showCameraObject);
                Object.DestroyImmediate(ringObject);
            }
        }

        /// <summary>
        /// 通常seekおよび評価時にbenchmark専用CameraとBRG対象を復帰することを確認します。
        /// </summary>
        [Test,Category("Unit")]
        public void SaturnDirector_NormalSeekAndEvaluation_ExitBenchmarkCameraRig(){
            var ringObject=new GameObject("Test Director Saturn Meso BRG");
            var showCameraObject=new GameObject("Test Director Show Camera");
            var benchmarkCameraObject=new GameObject("Test Director Benchmark Camera");
            var rigObject=new GameObject("Test Director Benchmark Rig");
            var directorObject=new GameObject("Test Saturn Director");
            try{
                SaturnRingRenderer ringRenderer=ringObject.AddComponent<SaturnRingRenderer>();
                Camera showCamera=showCameraObject.AddComponent<Camera>();
                Camera benchmarkCamera=benchmarkCameraObject.AddComponent<Camera>();
                ringRenderer.SetRenderingCameras(new[]{showCamera});

                SaturnBenchmarkCameraRig rig=rigObject.AddComponent<SaturnBenchmarkCameraRig>();
                rig.Configure(ringRenderer,benchmarkCamera);
                SaturnDirector director=directorObject.AddComponent<SaturnDirector>();
                director.ConfigureBenchmarkCameraRig(rig);

                Assert.IsTrue(rig.TryEnterBenchmark(out string seekEnterError),seekEnterError);
                Assert.IsFalse(director.SeekAndEvaluate(0.0));
                Assert.IsFalse(rig.IsBenchmarkActive);
                CollectionAssert.AreEqual(new[]{showCamera},ringRenderer.GetRenderingCameras());
                Assert.IsTrue(showCamera.enabled);
                Assert.IsFalse(benchmarkCamera.gameObject.activeSelf);

                Assert.IsTrue(rig.TryEnterBenchmark(out string evaluateEnterError),evaluateEnterError);
                Assert.IsFalse(director.EvaluateSequenceTime(0.0,false));
                Assert.IsFalse(rig.IsBenchmarkActive);
                CollectionAssert.AreEqual(new[]{showCamera},ringRenderer.GetRenderingCameras());
                Assert.IsTrue(showCamera.enabled);
                Assert.IsFalse(benchmarkCamera.gameObject.activeSelf);
            }finally{
                Object.DestroyImmediate(directorObject);
                Object.DestroyImmediate(rigObject);
                Object.DestroyImmediate(benchmarkCameraObject);
                Object.DestroyImmediate(showCameraObject);
                Object.DestroyImmediate(ringObject);
            }
        }

        [Test,Category("Unit")]
        public void SaturnDirector_EvaluateSequenceTime_PreservesNormalPlayback(){
            SaturnDemoDefinitionAsset definition=AssetDatabase.LoadAssetAtPath<SaturnDemoDefinitionAsset>("Assets/Scenes/Saturn/Configuration/SaturnDemoDefinition.asset");
            Assert.IsNotNull(definition);
            var directorObject=new GameObject("Test Evaluate Saturn Director");
            try{
                SaturnDirector director=directorObject.AddComponent<SaturnDirector>();
                director.Configure(definition,null,null,null);

                Assert.IsTrue(director.BeginPlayback(10.0),director.LastError);
                Assert.IsTrue(director.IsPlaying);
                Assert.IsTrue(director.EvaluateSequenceTime(11.0,false),director.LastError);
                Assert.IsTrue(director.IsPlaying);
            }finally{
                Object.DestroyImmediate(directorObject);
            }
        }
        private static T FindInScene<T>(Scene scene) where T:Component{
            GameObject[] roots=scene.GetRootGameObjects();
            for(int rootIndex=0;rootIndex<roots.Length;rootIndex++){
                T component=roots[rootIndex].GetComponentInChildren<T>(true);
                if(component!=null){
                    return component;
                }
            }

            return null;
        }
    }
}
