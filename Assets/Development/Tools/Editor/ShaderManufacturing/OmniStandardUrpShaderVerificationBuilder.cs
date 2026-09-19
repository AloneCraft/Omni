using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Omni.Converter;
using Omni.Verification;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 製造済み標準URP Shaderを元Shaderと並べて確認する、製品検証Sceneを構築します。
    /// SceneとMaterialはVerification配下へ固定し、Demo配下には生成しません。
    /// </summary>
    public static class OmniStandardUrpShaderVerificationBuilder
    {
        public const string ScenePath=
            "Assets/Omni/Verification/Functions/Shaders/StandardUrpShaders.unity";
        public const string ModuleSceneRoot=
            "Assets/Omni/Verification/Functions/Shaders/Modules";
        public const string UnsupportedModuleScenePath=
            ModuleSceneRoot+"/90_UnsupportedShaderConversion.unity";
        private const string MaterialRoot=
            "Assets/Omni/Verification/Functions/Shaders/Materials";
        private const string ShadowReceiverMaterialPath=
            MaterialRoot+"/ShadowReceiver.mat";
        private const string TerrainFixtureRoot=
            MaterialRoot+"/TerrainFixture";
        private const string TerrainDataPath=
            TerrainFixtureRoot+"/ComparisonTerrain.asset";
        private const string TmpFontPath=
            "Assets/SharedAssets/TextMeshPro/Resources/FontsAndMaterials/LiberationSansSDF.asset";
        private const string TmpUrpLitMaterialPath=
            "Assets/SharedAssets/TextMeshPro/Resources/FontsAndMaterials/TMP_SDF_URP_Lit_LiberationSans.mat";
        private const string EvidenceRoot="TestResults/ShaderVerification";
        private const string HubGenerationStamp=
            "__OmniStandardUrpVerificationHub_v2";
        private const string ModuleGenerationStamp=
            "__OmniStandardUrpVerificationModule_v2";
        private const string UnsupportedGenerationStamp=
            "__OmniUnsupportedShaderVerification_v3";

        [Serializable]
        private sealed class CaptureReport
        {
            public string unityVersion;
            public string scenePath;
            public int catalogEntries;
            public int width;
            public int height;
            public int nonBackgroundPixels;
            public int errorMagentaPixels;
            public string imageSha256;
            public ModuleCaptureReport[] modules;
        }

        [Serializable]
        private sealed class ModuleCaptureReport
        {
            public string name;
            public string scenePath;
            public string sourceShader;
            public string omniShader;
            public int rendererCount;
            public int particleSystemCount;
            public int nonBackgroundPixels;
            public int errorMagentaPixels;
            public bool visualVerified;
            public string visualStatus;
            public string imageSha256;
        }

        [Serializable]
        private sealed class UnsupportedCaptureReport
        {
            public string unityVersion;
            public string scenePath;
            public string outcome;
            public int conversionErrors;
            public int diagnosticSlots;
            public int yellowPixels;
            public int blackPixels;
            public int redPixels;
            public int errorMagentaPixels;
            public string imageSha256;
            public string captureCamera;
            public bool standardRestoreSucceeded;
        }

        private readonly struct ImageMetrics
        {
            public ImageMetrics(int nonBackgroundPixels,int errorMagentaPixels,string imageSha256,
                int yellowPixels=0,int blackPixels=0,int redPixels=0)
            {
                NonBackgroundPixels=nonBackgroundPixels;
                ErrorMagentaPixels=errorMagentaPixels;
                ImageSha256=imageSha256;
                YellowPixels=yellowPixels;
                BlackPixels=blackPixels;
                RedPixels=redPixels;
            }

            public int NonBackgroundPixels { get; }
            public int ErrorMagentaPixels { get; }
            public string ImageSha256 { get; }
            public int YellowPixels { get; }
            public int BlackPixels { get; }
            public int RedPixels { get; }
        }

        private static readonly (string Source,string Destination)[] s_VerificationMoves=
        {
            (
                "Assets/Omni/Demo/EarthToMoon/EarthToMoonStandardComparison.unity",
                "Assets/Omni/Verification/Functions/Shaders/EarthToMoonStandardComparison.unity"),
            (
                "Assets/Omni/Demo/EarthToMoon/StandardComparison",
                "Assets/Omni/Verification/Functions/Shaders/EarthToMoonStandardComparison"),
            (
                "Assets/Omni/Demo/EarthToMoon/Scenes/PlanetSurface/MoonSurfaceVerification.unity",
                "Assets/Omni/Verification/Functions/PlanetSurface/MoonSurfaceVerification.unity"),
            (
                "Assets/Omni/Verification/Functions/PlanetSurface/SurfaceTrial",
                "Assets/Omni/Demo/EarthToMoon/SurfaceTrial"),
        };

        [MenuItem("Tools/Omni Development/Build Standard URP Shader Verification")]
        public static void BuildMenu()
        {
            Debug.Log(Build());
        }

        /// <summary>既存17組と2D 5組の比較fixtureを決定的に再構築します。</summary>
        public static string Build()
        {
            SceneSetup[] previousSetup=EditorSceneManager.GetSceneManagerSetup();
            string[] dirtyScenes=Enumerable.Range(0,SceneManager.sceneCount)
                .Select(SceneManager.GetSceneAt)
                .Where(scene=>scene.IsValid()&&scene.isLoaded&&scene.isDirty)
                .Select(scene=>string.IsNullOrEmpty(scene.path)?scene.name:scene.path)
                .ToArray();
            if(dirtyScenes.Length>0)
            {
                throw new InvalidOperationException(
                    "Standard URP verification build refused because loaded Scenes have " +
                    "unsaved changes: "+string.Join(", ",dirtyScenes));
            }

            try
            {
                return BuildCore();
            }
            finally
            {
                if(previousSetup!=null&&previousSetup.Any(item=>!string.IsNullOrEmpty(item.path)))
                    EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
                else
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            }
        }

        private static string BuildCore()
        {
            MigrateExistingVerificationAssets();
            SetProductBuildScene();
            OmniShaderCatalog catalog=AssetDatabase.LoadAssetAtPath<OmniShaderCatalog>(
                OmniGeneratedAssetPaths.ProductShaderCatalogPath);
            if(catalog==null||catalog.Entries.Count!=22)
            {
                throw new InvalidOperationException(
                    "Verified OmniShaderCatalog with 22 entries is required before building the verification scene.");
            }

            EnsureFolder(Path.GetDirectoryName(ScenePath)?.Replace('\\','/'));
            EnsureFolder(MaterialRoot);
            IReadOnlyList<OmniShaderCatalog.Entry> entries=catalog.Entries;
            DeleteUnexpectedGeneratedMaterials(entries);
            Scene scene=OpenOrCreateHub(entries.Count);

            EnsureFolder(ModuleSceneRoot);
            var expectedModulePaths=new HashSet<string>(StringComparer.Ordinal);
            var moduleRoots=new List<GameObject>(entries.Count);
            var modulePaths=new List<string>(entries.Count);
            for(int index=0;index<entries.Count;index++)
            {
                string modulePath=GetModuleScenePath(entries[index],index);
                expectedModulePaths.Add(modulePath);
                modulePaths.Add(modulePath);
                string rootName=
                    $"{index+1:00} {Path.GetFileNameWithoutExtension(entries[index].SourcePath)} Module";
                if(TryOpenCurrentModule(
                       modulePath,rootName,entries[index],index,out _,out GameObject currentRoot))
                {
                    moduleRoots.Add(currentRoot);
                    continue;
                }

                Scene module=EditorSceneManager.NewScene(
                    NewSceneSetup.EmptyScene,NewSceneMode.Additive);
                module.name=Path.GetFileNameWithoutExtension(modulePath);
                var fixtureRoot=new GameObject(rootName);
                moduleRoots.Add(fixtureRoot);
                SceneManager.MoveGameObjectToScene(fixtureRoot,module);
                CreatePair(fixtureRoot.transform,entries[index],index);
                CreateGenerationStamp(fixtureRoot.transform,ModuleGenerationStamp);
                if(!EditorSceneManager.SaveScene(module,modulePath,false))
                {
                    throw new IOException("Could not save shader verification module: "+modulePath);
                }
            }
            expectedModulePaths.Add(UnsupportedModuleScenePath);
            SceneManager.SetActiveScene(scene);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            CaptureReport capture=Capture(entries,moduleRoots,modulePaths);
            if(!IsUnsupportedModuleCurrent())
                CreateUnsupportedShaderModule();
            AssetDatabase.DeleteAsset(
                MaterialRoot+"/Unsupported/UnsupportedUrp2D.mat");
            AssetDatabase.DeleteAsset(
                MaterialRoot+"/Unsupported/UnsupportedSprite.asset");
            SceneManager.SetActiveScene(scene);
            DeleteUnexpectedModuleScenes(expectedModulePaths);
            return $"Standard URP verification hub built: modules={entries.Count}, "+
                $"nonBackgroundPixels={capture.nonBackgroundPixels}, "+
                $"errorMagentaPixels={capture.errorMagentaPixels}, path={ScenePath}";
        }

        public static string CaptureUnsupportedModule()
        {
            SceneSetup[] previousSetup=EditorSceneManager.GetSceneManagerSetup();
            bool standardRestored=false;
            try
            {
                EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);
                EditorSceneManager.OpenScene(UnsupportedModuleScenePath,OpenSceneMode.Additive);
                GameObject root=GameObject.Find("90 Unsupported Shader Conversion Module");
                Camera camera=UnityEngine.Object.FindFirstObjectByType<Camera>();
                if(root==null||camera==null)
                    throw new InvalidOperationException("Unsupported module root or Hub camera is missing.");
                // RadialCamera追加時に現在のCamera poseをLogical正本へ取り込むため、先に配置します。
                Vector3 focus=new Vector3(0f,1.1f,0f);
                camera.transform.position=focus+new Vector3(0f,4.5f,-10f);
                camera.transform.rotation=Quaternion.LookRotation(
                    focus-camera.transform.position,Vector3.up);
                camera.fieldOfView=60f;
                RadialRenderingSwitch.RadialRenderingSwitchResult radial=
                    RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Logarithmic);
                if(radial.Outcome!=RadialRenderingSwitch.SwitchOutcome.CompletedWithConversionErrors||
                    radial.ConversionErrorCount!=3||radial.FinalState.Materials.DiagnosticSlots!=3)
                    throw new InvalidOperationException(
                        "Unsupported module did not produce exactly three conversion diagnostics: "+
                        radial.Reason);
                Renderer[] fixtures=root.GetComponentsInChildren<Renderer>(true)
                    .Where(renderer=>renderer.GetComponent<TextMeshPro>()==null).ToArray();
                int diagnosticRenderers=fixtures.Count(renderer=>renderer.sharedMaterials.Any(
                    material=>material!=null&&material.shader!=null&&
                    material.shader.name==OmniMaterialShaderSwitchService.DiagnosticShaderName));
                if(diagnosticRenderers!=3)
                    throw new InvalidOperationException(
                        $"Expected three diagnostic fixture renderers, observed {diagnosticRenderers}.");

                Directory.CreateDirectory(Path.GetFullPath(EvidenceRoot+"/Unsupported"));
                RadialGlobalRenderSystem.MarkDirty();
                RadialGlobalRenderSystem.ApplyForCamera(camera);
                camera.Render();
                ImageMetrics metrics=RenderCapture(camera,960,540,
                    EvidenceRoot+"/Unsupported/90_UnsupportedShaderConversion.png",1000,0);
                if(metrics.YellowPixels==0||metrics.BlackPixels==0||metrics.RedPixels==0)
                {
                    string fixtureState=string.Join(" | ",fixtures.Select(renderer=>
                        $"{renderer.name}: enabled={renderer.enabled}, forceOff={renderer.forceRenderingOff}, "+
                        $"center={renderer.bounds.center}, viewport="+
                        $"{camera.WorldToViewportPoint(renderer.bounds.center)}, "+
                        $"shaderSupported={renderer.sharedMaterial?.shader?.isSupported}, "+
                        $"passes={renderer.sharedMaterial?.passCount}, "+
                        $"useRadial="+(renderer.sharedMaterial!=null&&
                            renderer.sharedMaterial.HasProperty("_RadialGlobal_UseRadialTransform")
                            ?renderer.sharedMaterial.GetFloat("_RadialGlobal_UseRadialTransform")
                            :999f)));
                    throw new InvalidOperationException(
                        $"Diagnostic colors were not all visible: yellow={metrics.YellowPixels}, "+
                        $"black={metrics.BlackPixels}, red={metrics.RedPixels}. {fixtureState}");
                }

                RadialRenderingSwitch.RadialRenderingSwitchResult standard=
                    RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Standard);
                standardRestored=standard.Succeeded&&
                    standard.FinalState.Materials.DiagnosticSlots==0;
                if(!standardRestored)
                    throw new InvalidOperationException(
                        "Unsupported module did not restore to Standard: "+standard.Reason);

                var report=new UnsupportedCaptureReport
                {
                    unityVersion=Application.unityVersion,
                    scenePath=UnsupportedModuleScenePath,
                    outcome=radial.Outcome.ToString(),
                    conversionErrors=radial.ConversionErrorCount,
                    diagnosticSlots=radial.FinalState.Materials.DiagnosticSlots,
                    yellowPixels=metrics.YellowPixels,
                    blackPixels=metrics.BlackPixels,
                    redPixels=metrics.RedPixels,
                    errorMagentaPixels=metrics.ErrorMagentaPixels,
                    imageSha256=metrics.ImageSha256,
                    captureCamera="MainRadialCameraAfterLogarithmicApply",
                    standardRestoreSucceeded=true,
                };
                File.WriteAllText(
                    Path.GetFullPath(EvidenceRoot+"/Unsupported/90_UnsupportedShaderConversion.json"),
                    JsonUtility.ToJson(report,true)+"\n",new UTF8Encoding(false));
                return $"Unsupported Shader verification captured: diagnostics=3, "+
                    $"yellow={metrics.YellowPixels}, black={metrics.BlackPixels}, "+
                    $"red={metrics.RedPixels}, magenta={metrics.ErrorMagentaPixels}";
            }
            finally
            {
                if(!standardRestored&&RadialSceneMaterialState.Scan().DiagnosticSlots>0)
                    RadialRenderingSwitch.TrySwitch(
                        RadialRenderingSwitch.RenderingMode.Standard);
                if(previousSetup!=null&&previousSetup.Any(item=>!string.IsNullOrEmpty(item.path)))
                    EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
                else
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            }
        }

        private static void CreatePair(
            Transform parent,OmniShaderCatalog.Entry entry,int index)
        {
            if(entry==null||entry.SourceShader==null||entry.OmniShader==null)
            {
                throw new InvalidOperationException("Catalog entry has a missing Shader reference: "+index);
            }

            string sourceName=Path.GetFileNameWithoutExtension(entry.SourcePath);
            string safeName=Sanitize(sourceName);
            var root=new GameObject($"{index+1:00} {sourceName} - Source left, Omni right");
            root.transform.SetParent(parent,false);
            int column=index%4;
            int row=index/4;
            root.transform.position=new Vector3(column*7f,0f,row*7f);

            Material source=GetOrCreateMaterial(
                $"{MaterialRoot}/{index+1:00}_{safeName}_Source.mat",entry.SourceShader,index,false);
            Material omni=GetOrCreateMaterial(
                $"{MaterialRoot}/{index+1:00}_{safeName}_Omni.mat",entry.OmniShader,index,true);
            GameObject sourceFixture=CreateFixture(
                root.transform,"Source",new Vector3(-1.6f,1.1f,0f),source,entry.SourcePath);
            GameObject omniFixture=CreateFixture(
                root.transform,"Omni",new Vector3(1.6f,1.1f,0f),omni,entry.SourcePath);
            bool terrainShader=IsTerrainShader(entry.SourcePath);
            if(RequiresTerrainClosureFixture(entry.SourcePath))
            {
                sourceFixture.GetComponent<Renderer>().enabled=false;
                omniFixture.GetComponent<Renderer>().enabled=false;
                Shader sourceOwner=Shader.Find("Universal Render Pipeline/Terrain/Lit");
                Shader omniOwner=Shader.Find(
                    "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLit");
                if(sourceOwner==null||omniOwner==null)
                {
                    throw new InvalidOperationException(
                        "Terrain closure verification requires both source and Omni Terrain/Lit shaders.");
                }
                Material sourceClosure=GetOrCreateMaterial(
                    $"{MaterialRoot}/{index+1:00}_{safeName}_ClosureSource.mat",
                    sourceOwner,index,false);
                Material omniClosure=GetOrCreateMaterial(
                    $"{MaterialRoot}/{index+1:00}_{safeName}_ClosureOmni.mat",
                    omniOwner,index,true);
                CreateFixture(
                    root.transform,"Source Terrain/Lit closure owner",
                    new Vector3(-1.6f,1.1f,0f),sourceClosure,
                    "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLit.shader");
                CreateFixture(
                    root.transform,"Omni Terrain/Lit closure owner",
                    new Vector3(1.6f,1.1f,0f),omniClosure,
                    "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLit.shader");
                CreateTerrainFixture(
                    root.transform,"Source Terrain",new Vector3(-1.6f,1.1f,0f),
                    sourceClosure,entry.SourcePath);
                CreateTerrainFixture(
                    root.transform,"Omni Terrain",new Vector3(1.6f,1.1f,0f),
                    omniClosure,entry.SourcePath);
            }
            else if(terrainShader)
            {
                sourceFixture.GetComponent<Renderer>().enabled=false;
                omniFixture.GetComponent<Renderer>().enabled=false;
                CreateTerrainFixture(
                    root.transform,"Source Terrain",new Vector3(-1.6f,1.1f,0f),
                    source,entry.SourcePath);
                CreateTerrainFixture(
                    root.transform,"Omni Terrain",new Vector3(1.6f,1.1f,0f),
                    omni,entry.SourcePath);
            }
            else if(RequiresExplicitPassFixture(entry.SourcePath))
            {
                sourceFixture.GetComponent<Renderer>().enabled=false;
                omniFixture.GetComponent<Renderer>().enabled=false;
                Mesh mesh=sourceFixture.GetComponent<MeshFilter>().sharedMesh;
                var explicitPass=
                    root.AddComponent<StandardUrpShaderExplicitPassFixture>();
                explicitPass.Configure(
                    mesh,source,omni,
                    sourceFixture.transform.localPosition,
                    omniFixture.transform.localPosition,
                    sourceFixture.transform.localScale,0);
            }
            CreateLabel(root.transform,sourceName+"\nSource                         Omni",
                $"{MaterialRoot}/Labels/{index+1:00}_Label.mat");
        }

        private static void DeleteUnexpectedGeneratedMaterials(
            IReadOnlyList<OmniShaderCatalog.Entry> entries)
        {
            var expected=new HashSet<string>(StringComparer.Ordinal);
            for(int index=0;index<entries.Count;index++)
            {
                string safeName=Sanitize(
                    Path.GetFileNameWithoutExtension(entries[index].SourcePath));
                string prefix=$"{MaterialRoot}/{index+1:00}_{safeName}";
                expected.Add(prefix+"_Source.mat");
                expected.Add(prefix+"_Omni.mat");
                expected.Add($"{MaterialRoot}/Labels/{index+1:00}_Label.mat");
                if(RequiresTerrainClosureFixture(entries[index].SourcePath))
                {
                    expected.Add(prefix+"_ClosureSource.mat");
                    expected.Add(prefix+"_ClosureOmni.mat");
                }
            }
            expected.Add($"{MaterialRoot}/Labels/90_Label.mat");
            foreach(string guid in AssetDatabase.FindAssets(
                        "t:Material",new[] { MaterialRoot }))
            {
                string path=AssetDatabase.GUIDToAssetPath(guid);
                string file=Path.GetFileName(path);
                bool numbered=file.Length>3&&char.IsDigit(file[0])&&
                    char.IsDigit(file[1])&&file[2]=='_';
                bool generatedSuffix=
                    file.EndsWith("_Source.mat",StringComparison.Ordinal)||
                    file.EndsWith("_Omni.mat",StringComparison.Ordinal)||
                    file.EndsWith("_ClosureSource.mat",StringComparison.Ordinal)||
                    file.EndsWith("_ClosureOmni.mat",StringComparison.Ordinal)||
                    file.EndsWith("_Label.mat",StringComparison.Ordinal);
                if(numbered&&generatedSuffix&&!expected.Contains(path))
                {
                    AssetDatabase.DeleteAsset(path);
                }
            }
        }

        private static GameObject CreateFixture(
            Transform parent,string name,Vector3 position,Material material,string sourcePath)
        {
            bool particle=sourcePath.IndexOf("/Particles/",StringComparison.OrdinalIgnoreCase)>=0;
            PrimitiveType type=sourcePath.IndexOf("Terrain",StringComparison.OrdinalIgnoreCase)>=0
                ? PrimitiveType.Plane
                : sourcePath.IndexOf(
                    "SpatialMappingWireframe",StringComparison.OrdinalIgnoreCase)>=0
                    ? PrimitiveType.Cube
                : sourcePath.IndexOf("SpeedTree",StringComparison.OrdinalIgnoreCase)>=0
                    ? PrimitiveType.Capsule
                    : PrimitiveType.Sphere;
            GameObject fixture=GameObject.CreatePrimitive(type);
            fixture.name=name+" - "+material.shader.name;
            fixture.transform.SetParent(parent,false);
            fixture.transform.localPosition=position;
            fixture.transform.localScale=type==PrimitiveType.Plane
                ? new Vector3(0.3f,0.3f,0.3f)
                : Vector3.one*1.4f;
            fixture.GetComponent<Renderer>().sharedMaterial=material;

            if(sourcePath.IndexOf(
                    "SpatialMappingOcclusion",StringComparison.OrdinalIgnoreCase)>=0)
            {
                CreateOcclusionBackdrop(parent,name,position);
            }

            if(!particle)
            {
                return fixture;
            }

            var particleObject=new GameObject(name+" Particle System");
            particleObject.transform.SetParent(parent,false);
            particleObject.transform.localPosition=position+new Vector3(0f,2.3f,0f);
            ParticleSystem system=particleObject.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule main=system.main;
            main.loop=true;
            main.startLifetime=2.5f;
            main.startSpeed=0.35f;
            main.startSize=0.35f;
            ParticleSystem.EmissionModule emission=system.emission;
            emission.rateOverTime=12f;
            ParticleSystem.ShapeModule shape=system.shape;
            shape.shapeType=ParticleSystemShapeType.Sphere;
            shape.radius=0.7f;
            particleObject.GetComponent<ParticleSystemRenderer>().sharedMaterial=material;
            return fixture;
        }

        private static void CreateTerrainFixture(
            Transform parent,string name,Vector3 center,Material material,string sourcePath)
        {
            TerrainData terrainData=GetOrCreateTerrainData();
            GameObject terrainObject=Terrain.CreateTerrainGameObject(terrainData);
            terrainObject.name=name+" - "+material.shader.name;
            terrainObject.transform.SetParent(parent,false);
            terrainObject.transform.localPosition=
                center+new Vector3(-terrainData.size.x*0.5f,-0.15f,-terrainData.size.z*0.5f);
            Terrain terrain=terrainObject.GetComponent<Terrain>();
            terrain.materialTemplate=material;
            terrain.drawInstanced=true;
            terrain.allowAutoConnect=false;
            terrain.basemapDistance=
                sourcePath.EndsWith(
                    "/Terrain/TerrainLitBase.shader",StringComparison.OrdinalIgnoreCase)||
                sourcePath.EndsWith(
                    "/Terrain/TerrainLitBasemapGen.shader",StringComparison.OrdinalIgnoreCase)
                    ?0f
                    :1000f;
            terrain.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.On;
        }

        private static TerrainData GetOrCreateTerrainData()
        {
            EnsureFolder(TerrainFixtureRoot);
            TerrainData data=AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainDataPath);
            if(data==null)
            {
                data=new TerrainData { name="ComparisonTerrain" };
                AssetDatabase.CreateAsset(data,TerrainDataPath);
            }

            data.heightmapResolution=33;
            data.alphamapResolution=16;
            data.baseMapResolution=32;
            data.size=new Vector3(2.8f,0.6f,2.8f);

            var layers=new TerrainLayer[5];
            Color[] colors=
            {
                new Color(0.32f,0.46f,0.20f,1f),
                new Color(0.48f,0.36f,0.18f,1f),
                new Color(0.26f,0.38f,0.17f,1f),
                new Color(0.52f,0.44f,0.24f,1f),
                new Color(0.20f,0.30f,0.14f,1f),
            };
            for(int index=0;index<layers.Length;index++)
            {
                string layerPath=$"{TerrainFixtureRoot}/Layer{index}.terrainlayer";
                TerrainLayer layer=AssetDatabase.LoadAssetAtPath<TerrainLayer>(layerPath);
                if(layer==null)
                {
                    layer=new TerrainLayer { name=$"Comparison Layer {index}" };
                    AssetDatabase.CreateAsset(layer,layerPath);
                }
                layer.diffuseTexture=GetOrCreateSolidTexture(
                    $"{TerrainFixtureRoot}/Layer{index}Diffuse.asset",colors[index]);
                layer.tileSize=new Vector2(1.4f,1.4f);
                EditorUtility.SetDirty(layer);
                layers[index]=layer;
            }
            data.terrainLayers=layers;

            int heightResolution=data.heightmapResolution;
            var heights=new float[heightResolution,heightResolution];
            for(int y=0;y<heightResolution;y++)
            {
                float normalizedY=y/(float)(heightResolution-1);
                for(int x=0;x<heightResolution;x++)
                {
                    float normalizedX=x/(float)(heightResolution-1);
                    float dx=normalizedX-0.5f;
                    float dy=normalizedY-0.5f;
                    heights[y,x]=0.02f+
                        0.20f*Mathf.Exp(-(dx*dx+dy*dy)*10f);
                }
            }
            data.SetHeights(0,0,heights);

            int alphaWidth=data.alphamapWidth;
            int alphaHeight=data.alphamapHeight;
            var alphaMaps=new float[alphaHeight,alphaWidth,layers.Length];
            for(int y=0;y<alphaHeight;y++)
            {
                for(int x=0;x<alphaWidth;x++)
                {
                    float t=x/(float)Math.Max(1,alphaWidth-1);
                    alphaMaps[y,x,0]=0.35f;
                    alphaMaps[y,x,1]=0.25f;
                    alphaMaps[y,x,2]=0.15f;
                    alphaMaps[y,x,3]=0.15f*(1f-t);
                    alphaMaps[y,x,4]=0.10f+0.15f*t;
                }
            }
            data.SetAlphamaps(0,0,alphaMaps);
            EditorUtility.SetDirty(data);
            return data;
        }

        private static bool RequiresExplicitPassFixture(string sourcePath)
        {
            return sourcePath.IndexOf(
                       "SpatialMappingWireframe",StringComparison.OrdinalIgnoreCase)>=0;
        }

        private static bool RequiresTerrainClosureFixture(string sourcePath)
        {
            return sourcePath.EndsWith(
                       "/Terrain/TerrainLitAdd.shader",StringComparison.OrdinalIgnoreCase)||
                   sourcePath.EndsWith(
                       "/Terrain/TerrainLitBase.shader",StringComparison.OrdinalIgnoreCase)||
                   sourcePath.EndsWith(
                       "/Terrain/TerrainLitBasemapGen.shader",StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsTerrainShader(string sourcePath)
        {
            return sourcePath.IndexOf(
                "/Terrain/",StringComparison.OrdinalIgnoreCase)>=0;
        }

        private static void CreateOcclusionBackdrop(
            Transform parent,string name,Vector3 position)
        {
            const string path=MaterialRoot+"/SpatialMappingOcclusionBackdrop.mat";
            Material backdrop=AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader shader=Shader.Find("Universal Render Pipeline/Unlit");
            if(shader==null)
            {
                throw new InvalidOperationException("URP Unlit shader is required for the occlusion fixture.");
            }
            if(backdrop==null)
            {
                backdrop=new Material(shader);
                AssetDatabase.CreateAsset(backdrop,path);
            }
            else
            {
                backdrop.shader=shader;
            }
            if(backdrop.HasProperty("_BaseColor"))
            {
                backdrop.SetColor("_BaseColor",new Color(0.15f,0.8f,0.95f,1f));
            }
            EditorUtility.SetDirty(backdrop);

            GameObject panel=GameObject.CreatePrimitive(PrimitiveType.Quad);
            panel.name=name+" Occlusion Backdrop";
            panel.transform.SetParent(parent,false);
            panel.transform.localPosition=position+new Vector3(0f,0f,1.8f);
            panel.transform.localScale=new Vector3(2.8f,2.8f,1f);
            panel.GetComponent<Renderer>().sharedMaterial=backdrop;
        }

        private static Material GetOrCreateMaterial(
            string path,Shader shader,int index,bool omni)
        {
            Material material=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(material==null)
            {
                material=new Material(shader);
                AssetDatabase.CreateAsset(material,path);
            }
            else
            {
                material.shader=shader;
            }

            Color color=Color.HSVToRGB((index%17)/17f,0.58f,omni?0.95f:0.68f);
            if(material.HasProperty("_BaseColor"))
            {
                material.SetColor("_BaseColor",color);
            }
            if(material.HasProperty("_Color"))
            {
                material.SetColor("_Color",color);
            }
            if(material.HasProperty("_Smoothness"))
            {
                material.SetFloat("_Smoothness",0.45f);
            }
            if(material.HasProperty("_Metallic"))
            {
                material.SetFloat("_Metallic",0.15f);
            }
            if(material.HasProperty("_WireThickness"))
            {
                material.SetFloat("_WireThickness",800f);
            }
            if(material.HasProperty("_Control"))
            {
                material.SetTexture(
                    "_Control",GetOrCreateSolidTexture(
                        MaterialRoot+"/TerrainControl.asset",Color.red));
            }
            string[] whiteTextureProperties=
            {
                "_BaseMap","_MainTex","_Splat0","_Splat1","_Splat2","_Splat3",
                "_TerrainHolesTexture",
            };
            for(int propertyIndex=0;propertyIndex<whiteTextureProperties.Length;propertyIndex++)
            {
                string property=whiteTextureProperties[propertyIndex];
                if(material.HasProperty(property))
                {
                    material.SetTexture(
                        property,GetOrCreateSolidTexture(
                            MaterialRoot+"/TerrainSplat.asset",Color.white));
                }
            }
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Texture2D GetOrCreateSolidTexture(string path,Color color)
        {
            Texture2D texture=AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if(texture==null)
            {
                texture=new Texture2D(2,2,TextureFormat.RGBA32,false,false)
                {
                    name=Path.GetFileNameWithoutExtension(path),
                    wrapMode=TextureWrapMode.Repeat,
                    filterMode=FilterMode.Bilinear,
                };
                texture.SetPixels(new[] { color,color,color,color });
                texture.Apply(false,false);
                AssetDatabase.CreateAsset(texture,path);
            }
            return texture;
        }

        private static void CreateLabel(Transform parent,string text,string materialPath)
        {
            var labelObject=new GameObject("Label");
            labelObject.transform.SetParent(parent,false);
            labelObject.transform.localPosition=new Vector3(0f,3.4f,0f);
            labelObject.transform.localRotation=Quaternion.Euler(90f,0f,0f);
            TextMeshPro label=labelObject.AddComponent<TextMeshPro>();
            TMP_FontAsset font=AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(TmpFontPath);
            Material labelMaterial=GetOrCreateTmpLabelMaterial(materialPath);
            if(font==null||labelMaterial==null)
            {
                throw new InvalidOperationException(
                    "TMP LiberationSans SDF and TMP_SDF-URP Lit are required for verification labels.");
            }
            label.font=font;
            label.fontSharedMaterial=labelMaterial;
            label.text=text;
            label.fontSize=4f;
            label.alignment=TextAlignmentOptions.Center;
            label.color=Color.white;
            label.rectTransform.sizeDelta=new Vector2(12f,3f);
        }

        private static Material GetOrCreateTmpLabelMaterial(string path)
        {
            EnsureFolder(Path.GetDirectoryName(path)?.Replace('\\','/'));
            Material source=AssetDatabase.LoadAssetAtPath<Material>(TmpUrpLitMaterialPath);
            if(source==null)
                return null;
            Material material=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(material==null)
            {
                material=new Material(source) { name=Path.GetFileNameWithoutExtension(path) };
                AssetDatabase.CreateAsset(material,path);
            }
            else
            {
                material.shader=source.shader;
                material.CopyPropertiesFromMaterial(source);
            }
            EditorUtility.SetDirty(material);
            return material;
        }

        private static void CreateUnsupportedShaderModule()
        {
            Scene module=EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene,NewSceneMode.Additive);
            module.name=Path.GetFileNameWithoutExtension(UnsupportedModuleScenePath);
            var root=new GameObject("90 Unsupported Shader Conversion Module");
            SceneManager.MoveGameObjectToScene(root,module);

            CreateLegacyGuiText(root.transform);
            CreateUnsupportedMesh(root.transform,"LegacyDiffuse",Vector3.zero,
                "Legacy Shaders/Diffuse",new Color(0.2f,0.65f,1f,1f));
            CreateUnsupportedMesh(root.transform,"UnsupportedUrpForward",
                new Vector3(3.2f,0f,0f),
                "Omni/Tests/Unsupported/UrpDeferredOnly",
                new Color(1f,0.2f,0.1f,1f));
            CreateLabel(root.transform,
                "Expected conversion errors\nLegacy GUI/Text   Legacy Diffuse   URP Deferred-only",
                $"{MaterialRoot}/Labels/90_Label.mat");
            CreateGenerationStamp(root.transform,UnsupportedGenerationStamp);

            if(!EditorSceneManager.SaveScene(module,UnsupportedModuleScenePath,false))
                throw new IOException("Could not save unsupported shader module: "+
                    UnsupportedModuleScenePath);
        }

        private static void CreateLegacyGuiText(Transform parent)
        {
            Material material=GetOrCreateUnsupportedMaterial(
                $"{MaterialRoot}/Unsupported/LegacyGUIText.mat",
                "GUI/Text Shader",Color.white);
            var gameObject=new GameObject("LegacyGUIText");
            gameObject.transform.SetParent(parent,false);
            gameObject.transform.localPosition=new Vector3(-3.2f,1.1f,0f);
            gameObject.transform.localRotation=Quaternion.Euler(90f,0f,0f);
            TextMesh text=gameObject.AddComponent<TextMesh>();
            text.text="Legacy GUI/Text";
            text.font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize=48;
            text.characterSize=0.075f;
            text.anchor=TextAnchor.MiddleCenter;
            text.alignment=TextAlignment.Center;
            gameObject.GetComponent<MeshRenderer>().sharedMaterial=material;
        }

        private static void CreateUnsupportedMesh(Transform parent,string name,
            Vector3 position,string shaderName,Color color)
        {
            Material material=GetOrCreateUnsupportedMaterial(
                $"{MaterialRoot}/Unsupported/{name}.mat",shaderName,color);
            GameObject fixture=GameObject.CreatePrimitive(PrimitiveType.Sphere);
            fixture.name=name;
            fixture.transform.SetParent(parent,false);
            fixture.transform.localPosition=position+new Vector3(0f,1.1f,0f);
            fixture.transform.localScale=Vector3.one*1.4f;
            fixture.GetComponent<Renderer>().sharedMaterial=material;
        }

        private static void CreateUnsupportedSprite(Transform parent)
        {
            const string spritePath=MaterialRoot+"/Unsupported/UnsupportedSprite.asset";
            EnsureFolder(Path.GetDirectoryName(spritePath)?.Replace('\\','/'));
            Texture2D texture=AssetDatabase.LoadAssetAtPath<Texture2D>(spritePath);
            Sprite sprite=null;
            if(texture==null)
            {
                texture=new Texture2D(4,4,TextureFormat.RGBA32,false,false);
                texture.name="UnsupportedSpriteTexture";
                var pixels=Enumerable.Repeat(Color.white,16).ToArray();
                texture.SetPixels(pixels);
                texture.Apply(false,false);
                AssetDatabase.CreateAsset(texture,spritePath);
                sprite=Sprite.Create(texture,new Rect(0f,0f,4f,4f),
                    new Vector2(0.5f,0.5f),1f);
                sprite.name="UnsupportedSprite";
                AssetDatabase.AddObjectToAsset(sprite,texture);
            }
            if(sprite==null)
                sprite=AssetDatabase.LoadAllAssetsAtPath(spritePath).OfType<Sprite>().FirstOrDefault();
            Material material=GetOrCreateUnsupportedMaterial(
                $"{MaterialRoot}/Unsupported/UnsupportedUrp2D.mat",
                "Universal Render Pipeline/2D/Sprite-Unlit-Default",Color.white);
            var gameObject=new GameObject("UnsupportedUrp2D");
            gameObject.transform.SetParent(parent,false);
            gameObject.transform.localPosition=new Vector3(3.2f,1.1f,0f);
            gameObject.transform.localScale=Vector3.one*0.7f;
            SpriteRenderer renderer=gameObject.AddComponent<SpriteRenderer>();
            renderer.sprite=sprite;
            renderer.sharedMaterial=material;
        }

        private static Material GetOrCreateUnsupportedMaterial(
            string path,string shaderName,Color color)
        {
            EnsureFolder(Path.GetDirectoryName(path)?.Replace('\\','/'));
            Shader shader=Shader.Find(shaderName);
            if(shader==null)
                throw new InvalidOperationException("Required unsupported fixture Shader is missing: "+shaderName);
            Material material=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(material==null)
            {
                material=new Material(shader) { name=Path.GetFileNameWithoutExtension(path) };
                AssetDatabase.CreateAsset(material,path);
            }
            else
                material.shader=shader;
            if(material.HasProperty("_BaseColor")) material.SetColor("_BaseColor",color);
            if(material.HasProperty("_Color")) material.SetColor("_Color",color);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Scene OpenOrCreateHub(int entryCount)
        {
            if(SceneHasGenerationStamp(ScenePath,HubGenerationStamp))
            {
                Scene current=EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);
                bool hasRoot=current.GetRootGameObjects().Any(root=>
                    root.name=="Standard URP Shader Verification Hub");
                bool hasCamera=current.GetRootGameObjects().Any(root=>
                    root.GetComponentsInChildren<Camera>(true).Length>0);
                if(hasRoot&&hasCamera)
                {
                    // 空のBakeBindingは編集操作の漏出物なので除去する。Planeは比較fixtureの
                    // 影を読むために必要なHub所有物であり、後段で書換え可能な専用Materialへ
                    // 正規化する。
                    bool removedArtifacts=false;
                    foreach(GameObject root in current.GetRootGameObjects())
                    {
                        if(root.name!="RadialBakeBinding")
                            continue;

                        UnityEngine.Object.DestroyImmediate(root);
                        removedArtifacts=true;
                    }

                    bool repairedShadowReceiver=EnsureShadowReceiver(current);
                    if((removedArtifacts||repairedShadowReceiver)&&
                       !EditorSceneManager.SaveScene(current,ScenePath,false))
                    {
                        throw new IOException(
                            "Could not save cleaned shader verification hub scene: "+ScenePath);
                    }

                    return current;
                }
            }

            Scene scene=EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene,NewSceneMode.Single);
            scene.name="StandardUrpShaders";
            new GameObject("Standard URP Shader Verification Hub");
            CreateGenerationStamp(null,HubGenerationStamp);
            CreateLightingAndCamera(entryCount);
            EnsureShadowReceiver(scene);
            if(!EditorSceneManager.SaveScene(scene,ScenePath,false))
                throw new IOException("Could not save shader verification hub scene: "+ScenePath);
            return scene;
        }

        private static bool TryOpenCurrentModule(
            string modulePath,string rootName,OmniShaderCatalog.Entry entry,int index,
            out Scene module,out GameObject root)
        {
            module=default;
            root=null;
            if(!SceneHasGenerationStamp(modulePath,ModuleGenerationStamp))
                return false;

            module=EditorSceneManager.OpenScene(modulePath,OpenSceneMode.Additive);
            root=module.GetRootGameObjects().FirstOrDefault(item=>item.name==rootName);
            if(root!=null&&IsCurrentModuleStructure(root,entry,index))
                return true;

            EditorSceneManager.CloseScene(module,true);
            module=default;
            root=null;
            return false;
        }

        private static bool IsCurrentModuleStructure(
            GameObject root,OmniShaderCatalog.Entry entry,int index)
        {
            if(root.GetComponentsInChildren<TextMesh>(true).Length!=0)
                return false;
            TextMeshPro[] labels=root.GetComponentsInChildren<TextMeshPro>(true);
            string labelPath=$"{MaterialRoot}/Labels/{index+1:00}_Label.mat";
            if(labels.Length!=1||labels[0].fontSharedMaterial==null||
               AssetDatabase.GetAssetPath(labels[0].fontSharedMaterial)!=labelPath)
                return false;
            Renderer[] renderers=root.GetComponentsInChildren<Renderer>(true);
            bool shaderReferencesCurrent=
                renderers.Any(renderer=>renderer.sharedMaterials.Any(material=>
                       material!=null&&material.shader==entry.SourceShader))&&
                renderers.Any(renderer=>renderer.sharedMaterials.Any(material=>
                    material!=null&&material.shader==entry.OmniShader));
            if(!shaderReferencesCurrent||!IsTerrainShader(entry.SourcePath))
                return shaderReferencesCurrent;

            Terrain[] terrains=root.GetComponentsInChildren<Terrain>(true);
            if(terrains.Length!=2)
                return false;
            string safeName=Sanitize(Path.GetFileNameWithoutExtension(entry.SourcePath));
            string prefix=$"{MaterialRoot}/{index+1:00}_{safeName}";
            Material expectedSource=AssetDatabase.LoadAssetAtPath<Material>(
                prefix+(RequiresTerrainClosureFixture(entry.SourcePath)
                    ?"_ClosureSource.mat"
                    :"_Source.mat"));
            Material expectedOmni=AssetDatabase.LoadAssetAtPath<Material>(
                prefix+(RequiresTerrainClosureFixture(entry.SourcePath)
                    ?"_ClosureOmni.mat"
                    :"_Omni.mat"));
            return expectedSource!=null&&expectedOmni!=null&&
                terrains.Any(terrain=>terrain.materialTemplate==expectedSource)&&
                terrains.Any(terrain=>terrain.materialTemplate==expectedOmni);
        }

        private static bool IsUnsupportedModuleCurrent()
        {
            if(!SceneHasGenerationStamp(
                   UnsupportedModuleScenePath,UnsupportedGenerationStamp))
                return false;
            Material label=AssetDatabase.LoadAssetAtPath<Material>(
                $"{MaterialRoot}/Labels/90_Label.mat");
            Material gui=AssetDatabase.LoadAssetAtPath<Material>(
                $"{MaterialRoot}/Unsupported/LegacyGUIText.mat");
            Material diffuse=AssetDatabase.LoadAssetAtPath<Material>(
                $"{MaterialRoot}/Unsupported/LegacyDiffuse.mat");
            Material unsupportedUrp=AssetDatabase.LoadAssetAtPath<Material>(
                $"{MaterialRoot}/Unsupported/UnsupportedUrpForward.mat");
            Material tmpSource=AssetDatabase.LoadAssetAtPath<Material>(TmpUrpLitMaterialPath);
            return label!=null&&tmpSource!=null&&
                    gui?.shader?.name=="GUI/Text Shader"&&
                    diffuse?.shader?.name=="Legacy Shaders/Diffuse"&&
                    unsupportedUrp?.shader?.name==
                        "Omni/Tests/Unsupported/UrpDeferredOnly";
        }

        private static bool SceneHasGenerationStamp(string path,string stamp)
        {
            string fullPath=Path.GetFullPath(path);
            return File.Exists(fullPath)&&File.ReadAllText(fullPath,Encoding.UTF8)
                .Contains("m_Name: "+stamp,StringComparison.Ordinal);
        }

        private static void CreateGenerationStamp(Transform parent,string stamp)
        {
            var marker=new GameObject(stamp);
            if(parent!=null)
                marker.transform.SetParent(parent,false);
        }

        private static void CreateLightingAndCamera(int count)
        {
            int rows=(count+3)/4;
            Vector3 center=new Vector3(10.5f,0f,(rows-1)*3.5f);
            var lightObject=new GameObject("Verification Directional Light");
            Light light=lightObject.AddComponent<Light>();
            light.type=LightType.Directional;
            light.intensity=1.25f;
            lightObject.transform.rotation=Quaternion.Euler(48f,-32f,0f);

            var cameraObject=new GameObject("Main Camera");
            cameraObject.tag="MainCamera";
            Camera camera=cameraObject.AddComponent<Camera>();
            camera.clearFlags=CameraClearFlags.SolidColor;
            camera.backgroundColor=new Color(0.025f,0.035f,0.055f,1f);
            camera.nearClipPlane=0.1f;
            camera.farClipPlane=200f;
            camera.fieldOfView=52f;
            cameraObject.transform.position=center+new Vector3(0f,25f,-25f);
            cameraObject.transform.rotation=Quaternion.LookRotation(
                center+Vector3.up-cameraObject.transform.position,Vector3.up);
            Omni.Verification.OmniVerificationFlyCamera.GetOrAdd(camera);
        }

        private static bool EnsureShadowReceiver(Scene scene)
        {
            GameObject[] planes=scene.GetRootGameObjects()
                .Where(root=>root.name=="Plane").ToArray();
            GameObject plane=planes.FirstOrDefault();
            bool changed=false;
            for(int index=1;index<planes.Length;index++)
            {
                UnityEngine.Object.DestroyImmediate(planes[index]);
                changed=true;
            }

            if(plane==null||
               plane.GetComponent<MeshFilter>()==null||
               plane.GetComponent<MeshRenderer>()==null)
            {
                if(plane!=null)
                    UnityEngine.Object.DestroyImmediate(plane);
                plane=GameObject.CreatePrimitive(PrimitiveType.Plane);
                plane.name="Plane";
                SceneManager.MoveGameObjectToScene(plane,scene);
                changed=true;
            }

            Vector3 expectedScale=Vector3.one*100f;
            if(plane.transform.position!=Vector3.zero||
               plane.transform.rotation!=Quaternion.identity||
               plane.transform.localScale!=expectedScale)
            {
                plane.transform.SetPositionAndRotation(Vector3.zero,Quaternion.identity);
                plane.transform.localScale=expectedScale;
                changed=true;
            }

            Shader shader=Shader.Find("Universal Render Pipeline/Lit");
            if(shader==null)
                throw new InvalidOperationException("URP Lit Shader is required for the shadow receiver.");
            Material material=AssetDatabase.LoadAssetAtPath<Material>(
                ShadowReceiverMaterialPath);
            if(material==null)
            {
                material=new Material(shader)
                {
                    name=Path.GetFileNameWithoutExtension(ShadowReceiverMaterialPath),
                };
                AssetDatabase.CreateAsset(material,ShadowReceiverMaterialPath);
                changed=true;
            }
            else if(material.shader!=shader)
            {
                material.shader=shader;
                changed=true;
            }

            Color color=new Color(0.12f,0.14f,0.18f,1f);
            if(material.HasProperty("_BaseColor")&&material.GetColor("_BaseColor")!=color)
            {
                material.SetColor("_BaseColor",color);
                changed=true;
            }
            if(material.HasProperty("_Smoothness")&&
               !Mathf.Approximately(material.GetFloat("_Smoothness"),0.15f))
            {
                material.SetFloat("_Smoothness",0.15f);
                changed=true;
            }
            if(changed)
                EditorUtility.SetDirty(material);

            MeshRenderer renderer=plane.GetComponent<MeshRenderer>();
            if(renderer.sharedMaterial!=material)
            {
                renderer.sharedMaterial=material;
                changed=true;
            }
            if(!renderer.receiveShadows)
            {
                renderer.receiveShadows=true;
                changed=true;
            }
            if(renderer.shadowCastingMode!=UnityEngine.Rendering.ShadowCastingMode.Off)
            {
                renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
                changed=true;
            }
            if(changed)
                EditorSceneManager.MarkSceneDirty(scene);
            return changed;
        }

        private static CaptureReport Capture(
            IReadOnlyList<OmniShaderCatalog.Entry> entries,
            IReadOnlyList<GameObject> moduleRoots,
            IReadOnlyList<string> modulePaths)
        {
            const int width=1280;
            const int height=720;
            if(entries.Count!=moduleRoots.Count||entries.Count!=modulePaths.Count)
            {
                throw new InvalidOperationException("Shader verification module metadata is inconsistent.");
            }
            Camera camera=UnityEngine.Object.FindFirstObjectByType<Camera>();
            if(camera==null)
            {
                throw new InvalidOperationException("Verification camera is missing.");
            }
            Directory.CreateDirectory(Path.GetFullPath(EvidenceRoot));
            Directory.CreateDirectory(Path.GetFullPath(EvidenceRoot+"/Modules"));
            SimulateParticles(UnityEngine.Object.FindObjectsByType<ParticleSystem>(
                FindObjectsInactive.Include,FindObjectsSortMode.None));
            ImageMetrics aggregate=RenderCapture(
                camera,width,height,EvidenceRoot+"/StandardUrpShaders.png",5000,50);

            Vector3 previousPosition=camera.transform.position;
            Quaternion previousRotation=camera.transform.rotation;
            bool[] activeStates=moduleRoots.Select(root=>root.activeSelf).ToArray();
            TextMeshPro[] labels=moduleRoots
                .SelectMany(root=>root.GetComponentsInChildren<TextMeshPro>(true))
                .ToArray();
            bool[] labelStates=labels.Select(label=>label.gameObject.activeSelf).ToArray();
            var moduleReports=new ModuleCaptureReport[entries.Count];
            var visualFailures=new List<string>();
            try
            {
                for(int labelIndex=0;labelIndex<labels.Length;labelIndex++)
                {
                    labels[labelIndex].gameObject.SetActive(false);
                }
                for(int index=0;index<entries.Count;index++)
                {
                    for(int rootIndex=0;rootIndex<moduleRoots.Count;rootIndex++)
                    {
                        moduleRoots[rootIndex].SetActive(rootIndex==index);
                    }
                    GameObject root=moduleRoots[index];
                    Renderer[] renderers=root.GetComponentsInChildren<Renderer>(true);
                    Renderer[] fixtureRenderers=renderers
                        .Where(renderer=>renderer.GetComponent<TextMeshPro>()==null)
                        .ToArray();
                    if(fixtureRenderers.Length==0)
                    {
                        throw new InvalidOperationException(
                            "Shader verification module contains no fixture renderers: "+
                            modulePaths[index]);
                    }
                    Vector3 focus=Vector3.zero;
                    for(int rendererIndex=0;rendererIndex<fixtureRenderers.Length;rendererIndex++)
                    {
                        focus+=fixtureRenderers[rendererIndex].transform.position;
                    }
                    focus/=fixtureRenderers.Length;
                    camera.transform.position=focus+new Vector3(0f,4.8f,-9.5f);
                    camera.transform.rotation=Quaternion.LookRotation(
                        focus-camera.transform.position,Vector3.up);
                    SimulateParticles(root.GetComponentsInChildren<ParticleSystem>(true));
                    string safeName=Sanitize(
                        Path.GetFileNameWithoutExtension(modulePaths[index]));
                    ImageMetrics metrics=RenderCapture(
                        camera,640,360,$"{EvidenceRoot}/Modules/{safeName}.png",0,int.MaxValue);
                    bool sourceAssigned=renderers.Any(renderer=>
                        renderer.sharedMaterials.Any(material=>
                            material!=null&&material.shader==entries[index].SourceShader));
                    bool omniAssigned=renderers.Any(renderer=>
                        renderer.sharedMaterials.Any(material=>
                            material!=null&&material.shader==entries[index].OmniShader));
                    if(!sourceAssigned||!omniAssigned)
                    {
                        throw new InvalidOperationException(
                            "Shader verification module does not reference both shaders: "+
                            modulePaths[index]);
                    }
                    bool visualVerified=
                        metrics.NonBackgroundPixels>=200&&metrics.ErrorMagentaPixels<=20;
                    bool maskWriterStructuralOnly=entries[index].SourcePath.EndsWith(
                        "/Shaders/2D/Sprite-Mask.shader",
                        StringComparison.OrdinalIgnoreCase)&&
                        metrics.ErrorMagentaPixels==0&&
                        entries[index].SourceShader.isSupported&&
                        entries[index].OmniShader.isSupported;
                    string visualStatus=maskWriterStructuralOnly
                        ? "StructuralMaskWriterOnly; Renderer2D mask effect requires the dedicated 2D gate"
                        : visualVerified
                        ? RequiresTerrainClosureFixture(entries[index].SourcePath)
                            ? "OwnerTerrainClosureRendered"
                            : "Rendered"
                        : $"Failed: pixels={metrics.NonBackgroundPixels}, "+
                          $"magenta={metrics.ErrorMagentaPixels}, "+
                          $"graphics={SystemInfo.graphicsDeviceType}, "+
                          $"geometry={SystemInfo.supportsGeometryShaders}, "+
                          $"sourceSupported={entries[index].SourceShader.isSupported}, "+
                          $"omniSupported={entries[index].OmniShader.isSupported}";
                    if(!visualVerified&&!maskWriterStructuralOnly)
                    {
                        visualFailures.Add(modulePaths[index]+": "+visualStatus);
                    }
                    moduleReports[index]=new ModuleCaptureReport
                    {
                        name=Path.GetFileNameWithoutExtension(modulePaths[index]),
                        scenePath=modulePaths[index],
                        sourceShader=entries[index].SourceShader.name,
                        omniShader=entries[index].OmniShader.name,
                        rendererCount=renderers.Length,
                        particleSystemCount=
                            root.GetComponentsInChildren<ParticleSystem>(true).Length,
                        nonBackgroundPixels=metrics.NonBackgroundPixels,
                        errorMagentaPixels=metrics.ErrorMagentaPixels,
                        visualVerified=visualVerified,
                        visualStatus=visualStatus,
                        imageSha256=metrics.ImageSha256,
                    };
                }
            }
            finally
            {
                camera.transform.position=previousPosition;
                camera.transform.rotation=previousRotation;
                for(int index=0;index<moduleRoots.Count;index++)
                {
                    moduleRoots[index].SetActive(activeStates[index]);
                }
                for(int index=0;index<labels.Length;index++)
                {
                    labels[index].gameObject.SetActive(labelStates[index]);
                }
            }

            var report=new CaptureReport
            {
                unityVersion=Application.unityVersion,
                scenePath=ScenePath,
                catalogEntries=entries.Count,
                width=width,
                height=height,
                nonBackgroundPixels=aggregate.NonBackgroundPixels,
                errorMagentaPixels=aggregate.ErrorMagentaPixels,
                imageSha256=aggregate.ImageSha256,
                modules=moduleReports,
            };
            File.WriteAllText(
                Path.GetFullPath(EvidenceRoot+"/StandardUrpShaders.json"),
                JsonUtility.ToJson(report,true)+"\n",new UTF8Encoding(false));
            if(visualFailures.Count>0)
            {
                throw new InvalidOperationException(
                    "Shader verification module captures failed:\n"+
                    string.Join("\n",visualFailures));
            }
            return report;
        }

        private static void SimulateParticles(IEnumerable<ParticleSystem> systems)
        {
            foreach(ParticleSystem system in systems)
            {
                system.Simulate(1f,true,true,true);
            }
        }

        private static ImageMetrics RenderCapture(
            Camera camera,int width,int height,string relativePath,
            int minimumNonBackgroundPixels,int maximumErrorMagentaPixels)
        {
            var renderTexture=new RenderTexture(width,height,24,RenderTextureFormat.ARGB32);
            var texture=new Texture2D(width,height,TextureFormat.RGBA32,false,false);
            RenderTexture previousActive=RenderTexture.active;
            RenderTexture previousTarget=camera.targetTexture;
            try
            {
                camera.targetTexture=renderTexture;
                camera.Render();
                foreach(StandardUrpShaderExplicitPassFixture fixture in
                    Resources.FindObjectsOfTypeAll<StandardUrpShaderExplicitPassFixture>())
                {
                    if(fixture.isActiveAndEnabled)
                    {
                        fixture.DrawNow(camera,renderTexture);
                    }
                }
                RenderTexture.active=renderTexture;
                texture.ReadPixels(new Rect(0f,0f,width,height),0,0,false);
                texture.Apply(false,false);
                Color32[] pixels=texture.GetPixels32();
                Color32 background=camera.backgroundColor;
                int nonBackground=0;
                int errorMagenta=0;
                int yellow=0;
                int black=0;
                int red=0;
                for(int index=0;index<pixels.Length;index++)
                {
                    Color32 pixel=pixels[index];
                    int distance=Math.Abs(pixel.r-background.r)+
                        Math.Abs(pixel.g-background.g)+Math.Abs(pixel.b-background.b);
                    if(distance>15)
                    {
                        nonBackground++;
                    }
                    if(pixel.r>=250&&pixel.g<=5&&pixel.b>=250)
                    {
                        errorMagenta++;
                    }
                    if(pixel.r>=180&&pixel.g>=110&&pixel.b<=80) yellow++;
                    if(distance>15&&pixel.r<=35&&pixel.g<=35&&pixel.b<=35) black++;
                    if(pixel.r>=180&&pixel.g<=70&&pixel.b<=70) red++;
                }
                if(nonBackground<minimumNonBackgroundPixels)
                {
                    throw new InvalidOperationException(
                        $"{relativePath} contains too few rendered pixels: {nonBackground}");
                }
                if(errorMagenta>maximumErrorMagentaPixels)
                {
                    throw new InvalidOperationException(
                        $"{relativePath} contains error-magenta pixels: {errorMagenta}");
                }

                byte[] png=texture.EncodeToPNG();
                File.WriteAllBytes(Path.GetFullPath(relativePath),png);
                return new ImageMetrics(
                    nonBackground,errorMagenta,ComputeHash(png),yellow,black,red);
            }
            finally
            {
                camera.targetTexture=previousTarget;
                RenderTexture.active=previousActive;
                UnityEngine.Object.DestroyImmediate(texture);
                UnityEngine.Object.DestroyImmediate(renderTexture);
            }
        }

        private static string ComputeHash(byte[] bytes)
        {
            using(SHA256 sha=SHA256.Create())
            {
                return string.Concat(sha.ComputeHash(bytes).Select(value=>value.ToString("x2")));
            }
        }

        private static void MigrateExistingVerificationAssets()
        {
            foreach((string source,string destination) in s_VerificationMoves)
            {
                string sourceGuid=AssetDatabase.AssetPathToGUID(source);
                if(string.IsNullOrEmpty(sourceGuid))
                {
                    continue;
                }
                string destinationGuid=AssetDatabase.AssetPathToGUID(destination);
                if(!string.IsNullOrEmpty(destinationGuid))
                {
                    if(destinationGuid==sourceGuid)
                    {
                        continue;
                    }
                    throw new InvalidOperationException("Verification destination already exists: "+destination);
                }
                EnsureFolder(Path.GetDirectoryName(destination)?.Replace('\\','/'));
                string error=AssetDatabase.MoveAsset(source,destination);
                if(!string.IsNullOrEmpty(error))
                {
                    throw new IOException(source+" -> "+destination+": "+error);
                }
            }
        }

        public static string[] GetModuleScenePaths()
        {
            OmniShaderCatalog catalog=AssetDatabase.LoadAssetAtPath<OmniShaderCatalog>(
                OmniGeneratedAssetPaths.ProductShaderCatalogPath);
            if(catalog==null)
            {
                return Array.Empty<string>();
            }
            return catalog.Entries.Select(GetModuleScenePath).ToArray();
        }

        private static string GetModuleScenePath(OmniShaderCatalog.Entry entry,int index)
        {
            string name=Sanitize(Path.GetFileNameWithoutExtension(entry.SourcePath));
            return $"{ModuleSceneRoot}/{index+1:00}_{name}.unity";
        }

        private static void DeleteUnexpectedModuleScenes(HashSet<string> expected)
        {
            string fullRoot=Path.GetFullPath(ModuleSceneRoot);
            if(!Directory.Exists(fullRoot))
            {
                return;
            }
            foreach(string file in Directory.GetFiles(fullRoot,"*.unity",SearchOption.TopDirectoryOnly))
            {
                string path=ToAssetPath(file);
                if(!expected.Contains(path)&&!AssetDatabase.DeleteAsset(path))
                {
                    throw new IOException("Could not delete stale shader module scene: "+path);
                }
            }
        }

        private static void SetProductBuildScene()
        {
            const string demoScene="Assets/Omni/Demo/EarthToMoon/EarthToMoon.unity";
            if(string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(demoScene)))
            {
                throw new FileNotFoundException("EarthToMoon demo scene is missing.",demoScene);
            }
            EditorBuildSettings.scenes=new[] { new EditorBuildSettingsScene(demoScene,true) };
        }

        private static void EnsureFolder(string folder)
        {
            if(string.IsNullOrEmpty(folder)||AssetDatabase.IsValidFolder(folder))
            {
                return;
            }
            string parent=Path.GetDirectoryName(folder)?.Replace('\\','/');
            string name=Path.GetFileName(folder);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent,name);
        }

        private static string Sanitize(string value)
        {
            char[] invalid=Path.GetInvalidFileNameChars();
            return new string(value.Select(character=>invalid.Contains(character)?'_':character).ToArray());
        }

        private static string ToAssetPath(string absolute)
        {
            string project=Path.GetFullPath(".").TrimEnd(Path.DirectorySeparatorChar)+
                Path.DirectorySeparatorChar;
            return absolute.Substring(project.Length).Replace('\\','/');
        }
    }
}
