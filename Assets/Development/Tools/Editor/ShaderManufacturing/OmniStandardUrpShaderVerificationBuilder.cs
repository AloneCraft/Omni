using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Omni.Converter;
using Omni.Verification;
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
        private const string MaterialRoot=
            "Assets/Omni/Verification/Functions/Shaders/Materials";
        private const string EvidenceRoot="TestResults/ShaderVerification";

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

        private readonly struct ImageMetrics
        {
            public ImageMetrics(int nonBackgroundPixels,int errorMagentaPixels,string imageSha256)
            {
                NonBackgroundPixels=nonBackgroundPixels;
                ErrorMagentaPixels=errorMagentaPixels;
                ImageSha256=imageSha256;
            }

            public int NonBackgroundPixels { get; }
            public int ErrorMagentaPixels { get; }
            public string ImageSha256 { get; }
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

        /// <summary>既存検証Sceneを再分類し、17組の比較fixtureを決定的に再構築します。</summary>
        public static string Build()
        {
            MigrateExistingVerificationAssets();
            SetProductBuildScene();
            OmniShaderCatalog catalog=AssetDatabase.LoadAssetAtPath<OmniShaderCatalog>(
                OmniGeneratedAssetPaths.ProductShaderCatalogPath);
            if(catalog==null||catalog.Entries.Count!=17)
            {
                throw new InvalidOperationException(
                    "Verified OmniShaderCatalog with 17 entries is required before building the verification scene.");
            }

            EnsureFolder(Path.GetDirectoryName(ScenePath)?.Replace('\\','/'));
            EnsureFolder(MaterialRoot);
            Scene scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            scene.name="StandardUrpShaders";
            new GameObject("Standard URP Shader Verification Hub");
            IReadOnlyList<OmniShaderCatalog.Entry> entries=catalog.Entries;
            CreateLightingAndCamera(entries.Count);
            if(!EditorSceneManager.SaveScene(scene,ScenePath,false))
            {
                throw new IOException("Could not save shader verification hub scene: "+ScenePath);
            }

            EnsureFolder(ModuleSceneRoot);
            var expectedModulePaths=new HashSet<string>(StringComparer.Ordinal);
            var moduleRoots=new List<GameObject>(entries.Count);
            var modulePaths=new List<string>(entries.Count);
            for(int index=0;index<entries.Count;index++)
            {
                string modulePath=GetModuleScenePath(entries[index],index);
                expectedModulePaths.Add(modulePath);
                modulePaths.Add(modulePath);
                Scene module=EditorSceneManager.NewScene(
                    NewSceneSetup.EmptyScene,NewSceneMode.Additive);
                module.name=Path.GetFileNameWithoutExtension(modulePath);
                var fixtureRoot=new GameObject(
                    $"{index+1:00} {Path.GetFileNameWithoutExtension(entries[index].SourcePath)} Module");
                moduleRoots.Add(fixtureRoot);
                SceneManager.MoveGameObjectToScene(fixtureRoot,module);
                CreatePair(fixtureRoot.transform,entries[index],index);
                if(!EditorSceneManager.SaveScene(module,modulePath,false))
                {
                    throw new IOException("Could not save shader verification module: "+modulePath);
                }
            }
            DeleteUnexpectedModuleScenes(expectedModulePaths);
            SceneManager.SetActiveScene(scene);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            CaptureReport capture=Capture(entries,moduleRoots,modulePaths);
            return $"Standard URP verification hub built: modules={entries.Count}, "+
                $"nonBackgroundPixels={capture.nonBackgroundPixels}, "+
                $"errorMagentaPixels={capture.errorMagentaPixels}, path={ScenePath}";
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
            CreateLabel(root.transform,sourceName+"\nSource                         Omni");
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
                       "/Terrain/TerrainLitBasemapGen.shader",StringComparison.OrdinalIgnoreCase);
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

        private static void CreateLabel(Transform parent,string text)
        {
            var labelObject=new GameObject("Label");
            labelObject.transform.SetParent(parent,false);
            labelObject.transform.localPosition=new Vector3(0f,3.4f,0f);
            labelObject.transform.localRotation=Quaternion.Euler(90f,0f,0f);
            TextMesh label=labelObject.AddComponent<TextMesh>();
            label.text=text;
            label.fontSize=48;
            label.characterSize=0.08f;
            label.anchor=TextAnchor.MiddleCenter;
            label.alignment=TextAlignment.Center;
            label.color=Color.white;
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
            TextMesh[] labels=moduleRoots
                .SelectMany(root=>root.GetComponentsInChildren<TextMesh>(true))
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
                        .Where(renderer=>renderer.GetComponent<TextMesh>()==null)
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
                    string visualStatus=visualVerified
                        ? RequiresTerrainClosureFixture(entries[index].SourcePath)
                            ? "OwnerTerrainClosureRendered"
                            : "Rendered"
                        : $"Failed: pixels={metrics.NonBackgroundPixels}, "+
                          $"magenta={metrics.ErrorMagentaPixels}, "+
                          $"graphics={SystemInfo.graphicsDeviceType}, "+
                          $"geometry={SystemInfo.supportsGeometryShaders}, "+
                          $"sourceSupported={entries[index].SourceShader.isSupported}, "+
                          $"omniSupported={entries[index].OmniShader.isSupported}";
                    if(!visualVerified)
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
                return new ImageMetrics(nonBackground,errorMagenta,ComputeHash(png));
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
