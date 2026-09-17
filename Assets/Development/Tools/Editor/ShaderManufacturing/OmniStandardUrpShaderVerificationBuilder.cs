using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Omni.Converter;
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
            for(int index=0;index<entries.Count;index++)
            {
                string modulePath=GetModuleScenePath(entries[index],index);
                expectedModulePaths.Add(modulePath);
                Scene module=EditorSceneManager.NewScene(
                    NewSceneSetup.EmptyScene,NewSceneMode.Additive);
                module.name=Path.GetFileNameWithoutExtension(modulePath);
                var fixtureRoot=new GameObject(
                    $"{index+1:00} {Path.GetFileNameWithoutExtension(entries[index].SourcePath)} Module");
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
            CaptureReport capture=Capture(entries.Count);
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
            CreateFixture(root.transform,"Source",new Vector3(-1.6f,1.1f,0f),source,entry.SourcePath);
            CreateFixture(root.transform,"Omni",new Vector3(1.6f,1.1f,0f),omni,entry.SourcePath);
            CreateLabel(root.transform,sourceName+"\nSource                         Omni");
        }

        private static void CreateFixture(
            Transform parent,string name,Vector3 position,Material material,string sourcePath)
        {
            bool particle=sourcePath.IndexOf("/Particles/",StringComparison.OrdinalIgnoreCase)>=0;
            PrimitiveType type=sourcePath.IndexOf("Terrain",StringComparison.OrdinalIgnoreCase)>=0
                ? PrimitiveType.Plane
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

            if(!particle)
            {
                return;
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
            EditorUtility.SetDirty(material);
            return material;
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

        private static CaptureReport Capture(int catalogEntries)
        {
            const int width=1280;
            const int height=720;
            Camera camera=UnityEngine.Object.FindFirstObjectByType<Camera>();
            if(camera==null)
            {
                throw new InvalidOperationException("Verification camera is missing.");
            }
            foreach(ParticleSystem system in UnityEngine.Object.FindObjectsByType<ParticleSystem>(
                        FindObjectsInactive.Include,FindObjectsSortMode.None))
            {
                system.Simulate(1f,true,true,true);
            }

            var renderTexture=new RenderTexture(width,height,24,RenderTextureFormat.ARGB32);
            var texture=new Texture2D(width,height,TextureFormat.RGBA32,false,false);
            RenderTexture previousActive=RenderTexture.active;
            RenderTexture previousTarget=camera.targetTexture;
            try
            {
                camera.targetTexture=renderTexture;
                camera.Render();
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
                if(nonBackground<5000)
                {
                    throw new InvalidOperationException(
                        "Shader verification capture contains too few rendered pixels: "+nonBackground);
                }
                if(errorMagenta>50)
                {
                    throw new InvalidOperationException(
                        "Shader verification capture contains error-magenta pixels: "+errorMagenta);
                }

                Directory.CreateDirectory(Path.GetFullPath(EvidenceRoot));
                string imagePath=Path.GetFullPath(EvidenceRoot+"/StandardUrpShaders.png");
                byte[] png=texture.EncodeToPNG();
                File.WriteAllBytes(imagePath,png);
                var report=new CaptureReport
                {
                    unityVersion=Application.unityVersion,
                    scenePath=ScenePath,
                    catalogEntries=catalogEntries,
                    width=width,
                    height=height,
                    nonBackgroundPixels=nonBackground,
                    errorMagentaPixels=errorMagenta,
                    imageSha256=ComputeHash(png),
                };
                File.WriteAllText(
                    Path.GetFullPath(EvidenceRoot+"/StandardUrpShaders.json"),
                    JsonUtility.ToJson(report,true)+"\n",new UTF8Encoding(false));
                return report;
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
