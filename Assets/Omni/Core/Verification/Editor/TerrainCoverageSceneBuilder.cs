using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace Omni.Verification.Editor
{
    /// <summary>地形面、木、mesh detail、grass、billboardを識別できる元資産の基準シーンです。</summary>
    public static class TerrainCoverageSceneBuilder
    {
        internal const string SceneRelativePath = "Fixtures/RenderingCoverage/TerrainVegetation.unity";

        public static string Build(string outputRoot=null)
        {
            string destination=(outputRoot??(OmniProductPaths.IsPackage?"Assets/OmniVerification":RenderingRegressionSceneBuilder.Root)).Replace('\\','/').TrimEnd('/');
            if(!destination.StartsWith("Assets/",StringComparison.Ordinal)||destination.Contains("..")||destination.Contains(":"))throw new ArgumentException("Output must be inside Assets.",nameof(outputRoot));
            string scenePath=destination+"/"+SceneRelativePath;
            Scene oldTarget=SceneManager.GetSceneByPath(scenePath);bool reload=oldTarget.IsValid()&&oldTarget.isLoaded;
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Generation requires Edit Mode.");
            for(int i=0;i<SceneManager.sceneCount;i++)
            {
                Scene scene=SceneManager.GetSceneAt(i);
                if(scene.isLoaded&&string.IsNullOrEmpty(scene.path))throw new InvalidOperationException("Save the untitled scene first.");
                if(scene.isDirty&&(reload||scene.path==scenePath))throw new InvalidOperationException("Loaded scene is dirty: "+scene.path);
            }
            var setup=EditorSceneManager.GetSceneManagerSetup();var active=SceneManager.GetActiveScene();
            var mode=LightmapSettings.lightmapsMode;var lightmaps=LightmapSettings.lightmaps.Select(m=>m==null?null:new LightmapData{lightmapColor=m.lightmapColor,lightmapDir=m.lightmapDir,shadowMask=m.shadowMask}).ToArray();
            Scene generated=default;
            try
            {
                generated=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);SceneManager.SetActiveScene(generated);
                string assets=destination+"/Generated/RenderingCoverage/Terrain";
                Folder(assets);Folder(Path.GetDirectoryName(scenePath).Replace('\\','/'));
                var lit=Shader.Find("Universal Render Pipeline/Lit");if(lit==null)throw new InvalidOperationException("URP Lit missing");
                Material bark=Material(assets+"/Bark_Source.mat",lit,new Color(.3f,.12f,.04f,1));
                Material leaves=Material(assets+"/Leaves_Source.mat",lit,new Color(.08f,.5f,.13f,1));
                Material grass=Material(assets+"/MeshDetail_Source.mat",lit,new Color(.1f,.7f,.2f,1));
                grass.enableInstancing=true;EditorUtility.SetDirty(grass);AssetDatabase.SaveAssetIfDirty(grass);
                Mesh treeMesh=TreeMesh(assets+"/TreeMesh.asset");Mesh detailMesh=DetailMesh(assets+"/DetailMesh.asset");
                GameObject tree=Prefab(assets+"/Tree.prefab",treeMesh,new[]{bark,leaves},true);
                GameObject detail=Prefab(assets+"/MeshDetail.prefab",detailMesh,new[]{grass});
                Texture2D blade=Texture(assets+"/GrassBlade.asset",true,Color.green);
                TerrainLayer layer0=Layer(assets+"/GroundBrown.asset",Texture(assets+"/GroundBrownTexture.asset",false,new Color(.3f,.18f,.08f,1)));
                TerrainLayer layer1=Layer(assets+"/GroundGreen.asset",Texture(assets+"/GroundGreenTexture.asset",false,new Color(.12f,.35f,.1f,1)));
                TerrainData data=Data(assets+"/TerrainData.asset",new[]{layer0,layer1},tree,detail,blade);
                Material builtin=Material(assets+"/TerrainLit_Source.mat",Shader.Find("Universal Render Pipeline/Terrain/Lit"),Color.white);
                const string terrainGraph="Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/GraphTemplates/Terrain Standard 4 Layers URP.shadergraph";
                Shader graphShader=AssetDatabase.LoadAssetAtPath<Shader>(terrainGraph);
                if(graphShader==null)throw new FileNotFoundException("Terrain Lit Graph template missing",terrainGraph);
                Material graph=Material(assets+"/TerrainGraph_Source.mat",graphShader,Color.white);
                string guid=AssetDatabase.AssetPathToGUID(scenePath);
                if(reload)EditorSceneManager.CloseScene(oldTarget,true);
                RenderSettings.skybox=null;RenderSettings.fog=false;RenderSettings.ambientMode=AmbientMode.Flat;RenderSettings.ambientLight=new Color(.2f,.2f,.2f,1);RenderSettings.reflectionIntensity=0;
                var root=new GameObject("Terrain Vegetation Coverage Fixture");root.AddComponent<Omni.Logical.Transform>();
                Terrain(root.transform,"BuiltIn Terrain + Trees + Detail",new Vector3(-17,0,0),data,builtin);
                Terrain(root.transform,"Terrain Lit Graph + Trees + Detail",new Vector3(1,0,0),data,graph);
                var cameraObject=new GameObject("Terrain Coverage Camera");cameraObject.transform.SetParent(root.transform,false);
                cameraObject.transform.SetPositionAndRotation(new Vector3(0,7,-20),Quaternion.LookRotation(new Vector3(0,-3,28)));cameraObject.tag="MainCamera";
                cameraObject.AddComponent<Omni.Logical.Transform>();var camera=cameraObject.AddComponent<Camera>();camera.clearFlags=CameraClearFlags.SolidColor;
                camera.backgroundColor=new Color(.02f,.025f,.035f,1);camera.nearClipPlane=.01f;camera.farClipPlane=1000;camera.allowMSAA=false;
                camera.GetUniversalAdditionalCameraData().requiresDepthTexture=true;cameraObject.AddComponent<RadialCamera>().SetIdentityViewScale();
                RenderingRegressionSceneBuilder.InstallVerificationPipeline(camera);OmniVerificationSceneControlsEditorUtility.Install(camera);
                var lightObject=new GameObject("Terrain Coverage Directional Light");lightObject.transform.SetParent(root.transform,false);lightObject.transform.localRotation=Quaternion.Euler(50,-30,0);
                lightObject.AddComponent<Omni.Logical.Transform>();var light=lightObject.AddComponent<Light>();light.type=LightType.Directional;light.intensity=1;light.shadows=LightShadows.Hard;RenderSettings.sun=light;
                if(!EditorSceneManager.SaveScene(generated,scenePath))throw new IOException(scenePath);
                if(!string.IsNullOrEmpty(guid)&&AssetDatabase.AssetPathToGUID(scenePath)!=guid)throw new IOException("Scene GUID changed");
            }
            finally
            {
                try{if(reload)EditorSceneManager.RestoreSceneManagerSetup(setup);else{if(active.IsValid()&&active.isLoaded)SceneManager.SetActiveScene(active);if(generated.IsValid()&&generated.isLoaded)EditorSceneManager.CloseScene(generated,true);}}
                finally{LightmapSettings.lightmapsMode=mode;LightmapSettings.lightmaps=lightmaps;}
            }
            return scenePath;
        }
        static void Terrain(Transform parent,string name,Vector3 position,TerrainData data,Material material)
        {
            var owner=UnityEngine.Terrain.CreateTerrainGameObject(data);owner.name=name;owner.transform.SetParent(parent,false);owner.transform.localPosition=position;owner.AddComponent<Omni.Logical.Transform>();
            var terrain=owner.GetComponent<UnityEngine.Terrain>();terrain.materialTemplate=material;terrain.drawInstanced=true;terrain.treeDistance=1000;terrain.treeBillboardDistance=1000;
            terrain.detailObjectDistance=100;terrain.detailObjectDensity=1;terrain.drawTreesAndFoliage=true;terrain.Flush();
        }
        static TerrainData Data(string path,TerrainLayer[] layers,GameObject tree,GameObject detail,Texture2D blade)
        {
            var data=AssetDatabase.LoadAssetAtPath<TerrainData>(path);
            if(data==null){data=new TerrainData{name="Terrain Vegetation Coverage Data"};AssetDatabase.CreateAsset(data,path);}
            data.heightmapResolution=33;data.alphamapResolution=32;data.baseMapResolution=32;data.size=new Vector3(16,3,16);data.terrainLayers=layers;
            var heights=new float[33,33];for(int z=0;z<33;z++)for(int x=0;x<33;x++)heights[z,x]=.08f+.12f*Mathf.Sin(x*.11f)*Mathf.Sin(z*.13f);
            data.SetHeights(0,0,heights);var maps=new float[32,32,2];for(int z=0;z<32;z++)for(int x=0;x<32;x++){float blend=x/31f;maps[z,x,0]=1-blend;maps[z,x,1]=blend;}data.SetAlphamaps(0,0,maps);
            data.treePrototypes=new[]{new TreePrototype{prefab=tree,bendFactor=.2f}};
            data.SetTreeInstances(new[]{Tree(.25f,.35f),Tree(.65f,.7f)},true);
            data.SetDetailResolution(32,8);data.SetDetailScatterMode(DetailScatterMode.InstanceCountMode);
            data.detailPrototypes=new[]{
                new DetailPrototype{prototype=detail,usePrototypeMesh=true,useInstancing=true,renderMode=DetailRenderMode.VertexLit,minWidth=.6f,maxWidth=.9f,minHeight=.7f,maxHeight=1.2f,healthyColor=Color.green,dryColor=Color.yellow,noiseSpread=.2f},
                new DetailPrototype{prototypeTexture=blade,usePrototypeMesh=false,renderMode=DetailRenderMode.GrassBillboard,minWidth=.6f,maxWidth=.9f,minHeight=.8f,maxHeight=1.3f,healthyColor=Color.green,dryColor=Color.yellow,noiseSpread=.2f},
                new DetailPrototype{prototypeTexture=blade,usePrototypeMesh=false,renderMode=DetailRenderMode.Grass,minWidth=.6f,maxWidth=.9f,minHeight=.8f,maxHeight=1.3f,healthyColor=Color.green,dryColor=Color.yellow,noiseSpread=.2f}};
            for(int prototype=0;prototype<3;prototype++)
            {
                var density=new int[32,32];for(int z=2;z<10;z++)for(int x=2+prototype*10;x<9+prototype*10;x++)density[z,x]=2;
                data.SetDetailLayer(0,0,prototype,density);
            }
            data.wavingGrassAmount=.3f;data.wavingGrassStrength=.7f;data.wavingGrassSpeed=.5f;data.wavingGrassTint=new Color(.8f,1,.8f,1);
            data.RefreshPrototypes();EditorUtility.SetDirty(data);AssetDatabase.SaveAssetIfDirty(data);return data;
        }
        static TreeInstance Tree(float x,float z)=>new TreeInstance{position=new Vector3(x,0,z),prototypeIndex=0,widthScale=1,heightScale=1,rotation=.4f,color=Color.white,lightmapColor=Color.white};
        static Material Material(string path,Shader shader,Color color)
        {
            if(shader==null)throw new InvalidOperationException("Missing source shader");var material=new Material(shader){name=Path.GetFileNameWithoutExtension(path)};
            if(material.HasProperty("_BaseColor"))material.SetColor("_BaseColor",color);return Save(path,material);
        }
        static TerrainLayer Layer(string path,Texture2D texture)=>Save(path,new TerrainLayer{diffuseTexture=texture,tileSize=new Vector2(4,4)});
        static Texture2D Texture(string path,bool alpha,Color color)
        {
            const int size=32;var texture=new Texture2D(size,size,TextureFormat.RGBA32,false){name=Path.GetFileNameWithoutExtension(path),wrapMode=TextureWrapMode.Clamp};
            var pixels=new Color[size*size];for(int y=0;y<size;y++)for(int x=0;x<size;x++)
            {
                float u=(x+.5f)/size*2-1,v=(y+.5f)/size;float opacity=alpha?Mathf.Clamp01((1-Mathf.Abs(u)*(1+v*2))*8):1;
                pixels[y*size+x]=new Color(color.r,color.g,color.b,opacity);
            }
            texture.SetPixels(pixels);texture.Apply(false,false);return Save(path,texture);
        }
        static Mesh TreeMesh(string path)
        {
            var cylinder=GameObject.CreatePrimitive(PrimitiveType.Cylinder);var sphere=GameObject.CreatePrimitive(PrimitiveType.Sphere);
            try
            {
                var mesh=new Mesh{name="Coverage Tree Mesh"};mesh.CombineMeshes(new[]{
                    new CombineInstance{mesh=cylinder.GetComponent<MeshFilter>().sharedMesh,transform=Matrix4x4.TRS(new Vector3(0,1,0),Quaternion.identity,new Vector3(.2f,1,.2f))},
                    new CombineInstance{mesh=sphere.GetComponent<MeshFilter>().sharedMesh,transform=Matrix4x4.TRS(new Vector3(0,2.2f,0),Quaternion.identity,new Vector3(1.2f,1.2f,1.2f))}},false,true);
                mesh.RecalculateBounds();return Save(path,mesh);
            }
            finally{Object.DestroyImmediate(cylinder);Object.DestroyImmediate(sphere);}
        }
        static Mesh DetailMesh(string path)
        {
            var mesh=new Mesh{name="Coverage Crossed Detail Mesh"};mesh.vertices=new[]{new Vector3(-.5f,0,0),new Vector3(.5f,0,0),new Vector3(-.5f,1,0),new Vector3(.5f,1,0),new Vector3(0,0,-.5f),new Vector3(0,0,.5f),new Vector3(0,1,-.5f),new Vector3(0,1,.5f)};
            // 表裏で頂点を共有すると法線再計算で相殺するため、両面を独立した頂点にする。
            var vertices=mesh.vertices;mesh.vertices=vertices.Concat(vertices).ToArray();
            var uv=new[]{new Vector2(0,0),new Vector2(1,0),new Vector2(0,1),new Vector2(1,1),new Vector2(0,0),new Vector2(1,0),new Vector2(0,1),new Vector2(1,1)};mesh.uv=uv.Concat(uv).ToArray();
            mesh.triangles=new[]{0,2,1,1,2,3,4,6,5,5,6,7,8,9,10,9,11,10,12,13,14,13,15,14};mesh.RecalculateNormals();mesh.RecalculateBounds();return Save(path,mesh);
        }
        static GameObject Prefab(string path,Mesh mesh,Material[] materials,bool treeLod=false)
        {
            var temporary=new GameObject(Path.GetFileNameWithoutExtension(path));
            try
            {
                temporary.AddComponent<MeshFilter>().sharedMesh=mesh;var renderer=temporary.AddComponent<MeshRenderer>();renderer.sharedMaterials=materials;
                if(treeLod){var group=temporary.AddComponent<LODGroup>();group.SetLODs(new[]{new LOD(.01f,new Renderer[]{renderer})});group.RecalculateBounds();}
                return PrefabUtility.SaveAsPrefabAsset(temporary,path);
            }
            finally{Object.DestroyImmediate(temporary);}
        }
        static T Save<T>(string path,T fresh)where T:Object
        {
            T existing=AssetDatabase.LoadAssetAtPath<T>(path);if(existing==null){AssetDatabase.CreateAsset(fresh,path);return fresh;}
            EditorUtility.CopySerialized(fresh,existing);Object.DestroyImmediate(fresh);EditorUtility.SetDirty(existing);AssetDatabase.SaveAssetIfDirty(existing);return existing;
        }
        static void Folder(string path){if(AssetDatabase.IsValidFolder(path))return;string parent=Path.GetDirectoryName(path).Replace('\\','/');Folder(parent);AssetDatabase.CreateFolder(parent,Path.GetFileName(path));}
    }
}
