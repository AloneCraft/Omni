using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Omni.EarthToMoon;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.PlanetSurface.Editor{
    /// <summary>
    /// 高解像度の開発正本から、対象Playerだけが参照する低周波基礎データとstaging Sceneを生成します。
    /// 生成物はAssets/OmniUserData/Generated配下に置き、Gitでは共有しません。
    /// </summary>
    public static class PlanetSurfaceBuildDataPipeline{
        public const string SourceDefinitionPath="Assets/Omni/Demo/EarthToMoon/Configuration/PlanetSurface/MoonProcedural.asset";
        public const string SourceMaterialPath="Assets/Omni/Demo/EarthToMoon/Materials/PlanetSurface/MoonProcedural.mat";
        public const string SourceHeightPath="Assets/Omni/Demo/EarthToMoon/SurfaceTrial/Data/lola-5760x2880-meters.bytes";
        public const string SourceAlbedoPath="Assets/Omni/Demo/EarthToMoon/SurfaceTrial/Textures/LrocGlobal4k.png";
        public const string SourceEarthToMoonScenePath="Assets/Omni/Demo/EarthToMoon/EarthToMoon.unity";
        public const string WebGpuRoot="Assets/OmniUserData/Generated/PlanetSurfaceBuild/WebGpuStandard/";
        public const string WebGpuDefinitionPath=WebGpuRoot+"MoonProcedural.WebGpu.asset";
        public const string WebGpuMaterialPath=WebGpuRoot+"MoonProcedural.WebGpu.mat";
        public const string WebGpuHeightPath=WebGpuRoot+"MoonHeight2880x1440-meters.bytes";
        public const string WebGpuAlbedoPath=WebGpuRoot+"MoonAlbedo2k.png";
        public const string WebGpuVerificationScenePath=WebGpuRoot+"MoonSurfaceVerification.WebGpu.unity";
        public const string WebGpuEarthToMoonScenePath=WebGpuRoot+"EarthToMoon.WebGpu.unity";
        private const string StampPath=WebGpuRoot+"WebGpuStandard.build-data.json";
        private const string Algorithm="webgpu-standard-v1|box-2x2-float32-v1|box-2x2-rgb8-v1";

        [Serializable]
        private sealed class BuildDataStamp{
            public string algorithm;
            public string sourceHeightHash;
            public string sourceAlbedoHash;
            public string heightHash;
            public string albedoHash;
        }

        /// <summary>WebGPU標準の基礎データ・定義・材質・両検証Sceneを決定論的に準備します。</summary>
        public static string PrepareWebGpuStaging(){
            if(EditorApplication.isPlaying||EditorApplication.isCompiling){
                throw new InvalidOperationException("Playまたはコンパイル中はbuild data profileを生成できません。");
            }
            var sourceDefinition=AssetDatabase.LoadAssetAtPath<PlanetSurfaceDefinition>(SourceDefinitionPath);
            var sourceMaterial=AssetDatabase.LoadAssetAtPath<Material>(SourceMaterialPath);
            if(sourceDefinition==null||sourceMaterial==null||sourceDefinition.BaseHeight==null||sourceDefinition.BaseAlbedo==null){
                throw new InvalidOperationException("Windows標準の月面基礎資産が不足しています。");
            }
            if(sourceDefinition.HeightWidth!=5760||sourceDefinition.HeightHeight!=2880||
                AssetDatabase.GetAssetPath(sourceDefinition.BaseHeight)!=SourceHeightPath||
                AssetDatabase.GetAssetPath(sourceDefinition.BaseAlbedo)!=SourceAlbedoPath){
                throw new InvalidOperationException("Windows標準の月面基礎データ契約が変化しています。");
            }
            string sourceHeightHash=Hash(SourceHeightPath),sourceAlbedoHash=Hash(SourceAlbedoPath);
            if(!string.Equals(sourceDefinition.BaseDataHash,sourceHeightHash,StringComparison.OrdinalIgnoreCase)){
                throw new InvalidOperationException("Windows標準の全球標高hashが定義と一致しません。");
            }
            Directory.CreateDirectory(WebGpuRoot);
            BuildDataStamp stamp=ReadStamp();
            if(!IsCurrent(stamp,sourceHeightHash,sourceAlbedoHash)){
                GenerateHeight(sourceDefinition);
                GenerateAlbedo();
                stamp=new BuildDataStamp{
                    algorithm=Algorithm,sourceHeightHash=sourceHeightHash,sourceAlbedoHash=sourceAlbedoHash,
                    heightHash=Hash(WebGpuHeightPath),albedoHash=Hash(WebGpuAlbedoPath)
                };
                File.WriteAllText(StampPath,JsonUtility.ToJson(stamp,true),new UTF8Encoding(false));
            }
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport|ImportAssetOptions.ForceUpdate);
            ConfigureAlbedoImporter();
            var webHeight=AssetDatabase.LoadAssetAtPath<TextAsset>(WebGpuHeightPath);
            var webAlbedo=AssetDatabase.LoadAssetAtPath<Texture2D>(WebGpuAlbedoPath);
            if(webHeight==null||webAlbedo==null||webAlbedo.width!=2048||webAlbedo.height!=1024){
                throw new InvalidOperationException("WebGPU標準の派生データをUnityへ取り込めませんでした。");
            }
            var webDefinition=CreateDefinition(sourceDefinition,webHeight,webAlbedo,stamp.heightHash);
            var webMaterial=CreateMaterial(sourceMaterial,webAlbedo);
            StageScene(PlanetSurfaceVerificationBuilder.ScenePath,WebGpuVerificationScenePath,webDefinition,webMaterial,webHeight);
            StageScene(SourceEarthToMoonScenePath,WebGpuEarthToMoonScenePath,webDefinition,webMaterial,webHeight);
            AssetDatabase.SaveAssets();
            ValidateProfileAssetPaths(AssetDatabase.GetDependencies(WebGpuVerificationScenePath,true),true);
            ValidateProfileAssetPaths(AssetDatabase.GetDependencies(WebGpuEarthToMoonScenePath,true),true);
            string result=SurfaceVerificationLog.Format(
                $"[PlanetSurfaceBuildData] profile=webgpu-standard; height=2880x1440/{new FileInfo(WebGpuHeightPath).Length} bytes; albedo=2048x1024/{new FileInfo(WebGpuAlbedoPath).Length} bytes; sourceHeightHash={sourceHeightHash}; derivedHeightHash={stamp.heightHash}; stagedScenes=2",
                DateTimeOffset.UtcNow);
            Directory.CreateDirectory("Logs/PlanetSurface");
            File.WriteAllText("Logs/PlanetSurface/BuildDataProfile.WebGpu.txt",result,new UTF8Encoding(false));
            Debug.Log(result);return result;
        }

        /// <summary>Scene依存またはBuildReportに、選択していないprofileの基礎データが混入していないことを検査します。</summary>
        public static void ValidateProfileAssetPaths(string[] paths,bool webGpu){
            if(paths==null){throw new ArgumentNullException(nameof(paths));}
            var set=new HashSet<string>(paths.Where(p=>!string.IsNullOrWhiteSpace(p)).Select(Normalize),StringComparer.OrdinalIgnoreCase);
            if(webGpu){
                Require(set,WebGpuDefinitionPath);Require(set,WebGpuMaterialPath);Require(set,WebGpuHeightPath);Require(set,WebGpuAlbedoPath);
                Reject(set,SourceDefinitionPath);Reject(set,SourceMaterialPath);Reject(set,SourceHeightPath);Reject(set,SourceAlbedoPath);
            }else{
                Require(set,SourceDefinitionPath);Require(set,SourceMaterialPath);Require(set,SourceHeightPath);Require(set,SourceAlbedoPath);
                Reject(set,WebGpuDefinitionPath);Reject(set,WebGpuMaterialPath);Reject(set,WebGpuHeightPath);Reject(set,WebGpuAlbedoPath);
            }
        }

        /// <summary>Unityの実BuildReportを使い、staging Sceneだけでなく最終packed assetも検査します。</summary>
        public static void ValidateBuildReport(BuildReport report,bool webGpu){
            if(report==null){throw new ArgumentNullException(nameof(report));}
            string[] paths=report.packedAssets.SelectMany(p=>p.contents).Select(p=>p.sourceAssetPath)
                .Where(p=>!string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            ValidateProfileAssetPaths(paths,webGpu);
        }

        private static bool IsCurrent(BuildDataStamp stamp,string sourceHeightHash,string sourceAlbedoHash){
            if(stamp==null||stamp.algorithm!=Algorithm||stamp.sourceHeightHash!=sourceHeightHash||
                stamp.sourceAlbedoHash!=sourceAlbedoHash||!File.Exists(WebGpuHeightPath)||!File.Exists(WebGpuAlbedoPath)){
                return false;
            }
            return string.Equals(stamp.heightHash,Hash(WebGpuHeightPath),StringComparison.OrdinalIgnoreCase)&&
                string.Equals(stamp.albedoHash,Hash(WebGpuAlbedoPath),StringComparison.OrdinalIgnoreCase);
        }

        private static BuildDataStamp ReadStamp(){
            if(!File.Exists(StampPath)){return null;}
            try{return JsonUtility.FromJson<BuildDataStamp>(File.ReadAllText(StampPath,Encoding.UTF8));}
            catch(Exception){return null;}
        }

        private static void GenerateHeight(PlanetSurfaceDefinition source){
            var input=source.BaseHeight.GetData<float>();
            if(input.Length!=5760L*2880){throw new InvalidOperationException("全球標高の要素数が不正です。");}
            var output=new float[2880*1440];
            for(int y=0;y<1440;y++){int sy=y*2;
                for(int x=0;x<2880;x++){int sx=x*2;
                    output[y*2880+x]=(input[sy*5760+sx]+input[sy*5760+sx+1]+
                        input[(sy+1)*5760+sx]+input[(sy+1)*5760+sx+1])*0.25f;
                }
            }
            if(!BitConverter.IsLittleEndian){throw new PlatformNotSupportedException("little-endian Editorが必要です。");}
            var bytes=new byte[output.Length*4];Buffer.BlockCopy(output,0,bytes,0,bytes.Length);File.WriteAllBytes(WebGpuHeightPath,bytes);
        }

        private static void GenerateAlbedo(){
            var source=new Texture2D(2,2,TextureFormat.RGB24,false,false);
            var output=new Texture2D(2048,1024,TextureFormat.RGB24,false,false);
            try{
                if(!ImageConversion.LoadImage(source,File.ReadAllBytes(SourceAlbedoPath),false)||source.width!=4096||source.height!=2048){
                    throw new InvalidOperationException("4K月面カラーPNGを読み取れません。");
                }
                Color32[] input=source.GetPixels32(),pixels=new Color32[2048*1024];
                for(int y=0;y<1024;y++){int sy=y*2;
                    for(int x=0;x<2048;x++){int sx=x*2;
                        Color32 a=input[sy*4096+sx],b=input[sy*4096+sx+1],c=input[(sy+1)*4096+sx],d=input[(sy+1)*4096+sx+1];
                        pixels[y*2048+x]=new Color32(Average(a.r,b.r,c.r,d.r),Average(a.g,b.g,c.g,d.g),Average(a.b,b.b,c.b,d.b),255);
                    }
                }
                output.SetPixels32(pixels);output.Apply(false,false);File.WriteAllBytes(WebGpuAlbedoPath,output.EncodeToPNG());
            }finally{UnityEngine.Object.DestroyImmediate(source);UnityEngine.Object.DestroyImmediate(output);}
        }

        private static byte Average(byte a,byte b,byte c,byte d)=>(byte)((a+b+c+d+2)/4);

        private static void ConfigureAlbedoImporter(){
            var importer=AssetImporter.GetAtPath(WebGpuAlbedoPath) as TextureImporter;
            if(importer==null){throw new InvalidOperationException("WebGPUカラーのTextureImporterがありません。");}
            bool changed=!importer.sRGBTexture||importer.alphaSource!=TextureImporterAlphaSource.None||importer.mipmapEnabled||
                importer.isReadable||importer.maxTextureSize!=2048||importer.textureCompression!=TextureImporterCompression.Compressed;
            if(!changed){return;}
            importer.textureType=TextureImporterType.Default;importer.sRGBTexture=true;
            importer.alphaSource=TextureImporterAlphaSource.None;importer.mipmapEnabled=false;importer.isReadable=false;
            importer.npotScale=TextureImporterNPOTScale.None;importer.maxTextureSize=2048;
            importer.textureCompression=TextureImporterCompression.Compressed;importer.crunchedCompression=false;
            importer.SaveAndReimport();
        }

        private static PlanetSurfaceDefinition CreateDefinition(PlanetSurfaceDefinition source,TextAsset height,Texture2D albedo,string hash){
            var target=AssetDatabase.LoadAssetAtPath<PlanetSurfaceDefinition>(WebGpuDefinitionPath);
            if(target==null){target=ScriptableObject.CreateInstance<PlanetSurfaceDefinition>();AssetDatabase.CreateAsset(target,WebGpuDefinitionPath);}
            EditorJsonUtility.FromJsonOverwrite(EditorJsonUtility.ToJson(source),target);target.name="MoonProcedural.WebGpu";
            var generation=new SurfaceGenerationSettings{
                Seed=source.Generation.Seed,AlgorithmVersion=source.Generation.AlgorithmVersion,
                LargestDetailMeters=source.Generation.LargestDetailMeters,ReliefRatio=source.Generation.ReliefRatio,
                BandCount=source.Generation.BandCount
            };
            target.ConfigureBaseData(height,albedo,2880,1440,hash,generation);
            EditorUtility.SetDirty(target);AssetDatabase.SaveAssetIfDirty(target);return target;
        }

        private static Material CreateMaterial(Material source,Texture2D albedo){
            var target=AssetDatabase.LoadAssetAtPath<Material>(WebGpuMaterialPath);
            if(target==null){target=new Material(source);AssetDatabase.CreateAsset(target,WebGpuMaterialPath);}
            else{EditorUtility.CopySerialized(source,target);}
            target.name="MoonProcedural.WebGpu";
            // Shaderから外れた旧propertyもMaterial YAMLには残り、依存関係として4Kを梱包し得ます。
            // 現行propertyだけでなく、保存済みの全ObjectReferenceから元albedoを置換します。
            Texture sourceAlbedo=source.GetTexture("_BaseMap");
            var serialized=new SerializedObject(target);SerializedProperty iterator=serialized.GetIterator();
            while(iterator.Next(true)){
                if(iterator.propertyType==SerializedPropertyType.ObjectReference&&iterator.objectReferenceValue==sourceAlbedo){
                    iterator.objectReferenceValue=albedo;
                }
            }
            serialized.ApplyModifiedPropertiesWithoutUndo();
            if(target.HasProperty("_BaseMap")){target.SetTexture("_BaseMap",albedo);}
            if(target.HasProperty("_MainTex")){target.SetTexture("_MainTex",albedo);}
            if(target.HasProperty("_PlanetAlbedoTiles")){target.SetTexture("_PlanetAlbedoTiles",null);}
            target.DisableKeyword("_PLANET_ALBEDO_ARRAY");EditorUtility.SetDirty(target);AssetDatabase.SaveAssetIfDirty(target);return target;
        }

        private static void StageScene(string sourcePath,string destinationPath,PlanetSurfaceDefinition definition,Material material,TextAsset height){
            Scene source=SceneManager.GetSceneByPath(sourcePath);
            if(source.IsValid()&&source.isDirty){throw new InvalidOperationException("未保存Sceneはstagingしません: "+sourcePath);}
            Scene old=SceneManager.GetSceneByPath(destinationPath);
            if(old.IsValid()){if(old.isDirty){throw new InvalidOperationException("未保存staging Sceneがあります: "+destinationPath);}EditorSceneManager.CloseScene(old,true);}
            File.Copy(sourcePath,destinationPath,true);AssetDatabase.ImportAsset(destinationPath,ImportAssetOptions.ForceSynchronousImport|ImportAssetOptions.ForceUpdate);
            Scene previous=SceneManager.GetActiveScene();Scene staged=EditorSceneManager.OpenScene(destinationPath,OpenSceneMode.Additive);
            try{
                var verification=Find<MoonSurfaceVerification>(staged);
                var lunar=Find<EarthToMoonLunarSurface>(staged);
                if(verification==null&&lunar==null){throw new InvalidOperationException("月面コンポーネントがないSceneです: "+sourcePath);}
                if(verification!=null){
                    var serialized=new SerializedObject(verification);
                    Set(serialized,"definition",definition);Set(serialized,"material",material);
                    SerializedProperty budget=serialized.FindProperty("webGpuBudget");
                    if(budget==null){throw new MissingFieldException(typeof(MoonSurfaceVerification).FullName,"webGpuBudget");}
                    budget.boolValue=true;serialized.ApplyModifiedPropertiesWithoutUndo();
                }
                if(lunar!=null){var serialized=new SerializedObject(lunar);Set(serialized,"m_Definition",definition);Set(serialized,"m_Material",material);Set(serialized,"m_GlobalHeight",height);serialized.ApplyModifiedPropertiesWithoutUndo();}
                foreach(var root in staged.GetRootGameObjects())foreach(var renderer in root.GetComponentsInChildren<Renderer>(true)){
                    Material[] values=renderer.sharedMaterials;bool changed=false;
                    for(int i=0;i<values.Length;i++){if(AssetDatabase.GetAssetPath(values[i])==SourceMaterialPath){values[i]=material;changed=true;}}
                    if(changed){renderer.sharedMaterials=values;EditorUtility.SetDirty(renderer);}
                }
                EditorSceneManager.MarkSceneDirty(staged);
                if(!EditorSceneManager.SaveScene(staged,destinationPath)){throw new InvalidOperationException("staging Sceneを保存できません: "+destinationPath);}
            }finally{
                if(staged.IsValid()){EditorSceneManager.CloseScene(staged,true);}
                if(previous.IsValid()&&previous.isLoaded){SceneManager.SetActiveScene(previous);}
            }
        }

        private static T Find<T>(Scene scene) where T:Component=>scene.GetRootGameObjects()
            .SelectMany(g=>g.GetComponentsInChildren<T>(true)).SingleOrDefault();
        private static void Set(SerializedObject value,string field,UnityEngine.Object reference){
            SerializedProperty property=value.FindProperty(field);
            if(property==null){throw new MissingFieldException(value.targetObject.GetType().FullName,field);}
            property.objectReferenceValue=reference;
        }
        private static string Hash(string path){using(var stream=File.OpenRead(path))using(var sha=SHA256.Create()){
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-",string.Empty).ToLowerInvariant();
        }}
        private static string Normalize(string path)=>path.Replace('\\','/');
        private static void Require(HashSet<string> paths,string path){if(!paths.Contains(path)){throw new InvalidOperationException("profile資産が梱包対象にありません: "+path);}}
        private static void Reject(HashSet<string> paths,string path){if(paths.Contains(path)){throw new InvalidOperationException("別profileの資産が混入しています: "+path);}}
    }
}
