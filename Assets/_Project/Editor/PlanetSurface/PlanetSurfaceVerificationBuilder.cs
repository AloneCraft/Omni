using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using L=Omni.Logical;

namespace Omni.PlanetSurface.Editor{
    /// <summary>専用月面検証シーンを生成します。既存EarthToMoonシーンや旧資産は変更しません。</summary>
    [InitializeOnLoad]
    public static class PlanetSurfaceVerificationBuilder{
        public const string ScenePath="Assets/_Project/Scenes/PlanetSurface/MoonSurfaceVerification.unity";
        private const string DefinitionPath="Assets/_Project/ScriptableObjects/PlanetSurface/MoonProcedural.asset";
        private const string MaterialPath="Assets/_Project/Materials/PlanetSurface/MoonProcedural.mat";
        private const string Trial="Assets/Scenes/Demo/Earth to Moon/SurfaceTrial/";
        private const string Request="Temp/PlanetSurfaceVerification/request.txt";
        private const string Response="Temp/PlanetSurfaceVerification/response.txt";
        private const string OriginalTarget="PlanetSurfaceVerification.OriginalTarget";
        private const string DeferredResult="PlanetSurfaceVerification.DeferredResult";

        static PlanetSurfaceVerificationBuilder(){EditorApplication.update+=Poll;}

        [MenuItem("Tools/Omni/Planet Surface/Build Moon Verification Scene")]
        public static void Build(){
            if(EditorApplication.isPlaying){throw new InvalidOperationException("Play中は検証シーンを生成できません。");}
            Scene existing=SceneManager.GetSceneByPath(ScenePath);
            if(existing.IsValid()){throw new InvalidOperationException("検証シーンを閉じてから再生成してください。");}
            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            Directory.CreateDirectory(Path.GetDirectoryName(DefinitionPath));
            Directory.CreateDirectory(Path.GetDirectoryName(MaterialPath));
            AssetDatabase.Refresh();
            var definition=AssetDatabase.LoadAssetAtPath<PlanetSurfaceDefinition>(DefinitionPath);
            if(definition==null){
                definition=ScriptableObject.CreateInstance<PlanetSurfaceDefinition>();
                AssetDatabase.CreateAsset(definition,DefinitionPath);
            }
            definition.Configure("Moon",1737400,20,6);
            definition.ConfigureBaseData(AssetDatabase.LoadAssetAtPath<TextAsset>(Trial+"Data/lola-5760x2880-meters.bytes"),
                AssetDatabase.LoadAssetAtPath<Texture2D>(Trial+"Textures/LrocGlobal4k.png"),5760,2880,
                "9d1cb932718f4f6f88d3367d45a0c1a0ac0b14f480ed49285c81d16fab1d5ec3",
                new SurfaceGenerationSettings{
                    Seed=20260911,AlgorithmVersion=1,LargestDetailMeters=64,ReliefRatio=0.035,BandCount=6
                });
            EditorUtility.SetDirty(definition);AssetDatabase.SaveAssetIfDirty(definition);
            var material=AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if(material==null){
                var original=AssetDatabase.LoadAssetAtPath<Material>(Trial+"LunarNasaGlobal.mat");
                if(original==null){throw new InvalidOperationException("既存Radial互換月材質がありません。");}
                material=new Material(original){name="MoonProcedural"};AssetDatabase.CreateAsset(material,MaterialPath);
            }
            // OmniのLogical座標を描くため既存Radial Lit互換を使用します。
            // asset-pipeline既定のURP Litを直接使用すると、巨大座標の既存描画経路を失います。
            var surfaceShader=AssetDatabase.LoadAssetAtPath<Shader>("Assets/_Project/Shaders/PlanetSurface/ProceduralSurface.shader");
            if(surfaceShader==null){throw new InvalidOperationException("専用地表シェーダーがありません。");}
            material.shader=surfaceShader;material.SetFloat("_SurfaceMorphEnabled",1);
            material.SetTexture("_BaseMap",definition.BaseAlbedo);
            material.SetColor("_BaseColor",Color.white);
            material.SetTexture("_PlanetAlbedoTiles",null);material.DisableKeyword("_PLANET_ALBEDO_ARRAY");
            material.SetTexture("_BumpMap",null);material.DisableKeyword("_NORMALMAP");
            material.SetFloat("_Smoothness",0.06f);
            EditorUtility.SetDirty(material);AssetDatabase.SaveAssetIfDirty(material);
            Scene previous=SceneManager.GetActiveScene();
            Scene scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
            try{
                SceneManager.SetActiveScene(scene);
                var planet=new GameObject("Planet");planet.AddComponent<L.Transform>();
                var cameraObject=new GameObject("Main Camera");cameraObject.tag="MainCamera";
                var pose=cameraObject.AddComponent<L.Transform>();
                var camera=cameraObject.AddComponent<Camera>();
                camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.black;
                camera.fieldOfView=55;camera.nearClipPlane=0.03f;camera.farClipPlane=1000;
                cameraObject.AddComponent<UniversalAdditionalCameraData>().SetRenderer(0);
                var radial=cameraObject.AddComponent<RadialCamera>();
                radial.mode=RadialMode.ThresholdLinearLog;radial.linearRadius=100;radial.octaveStep=20;
                radial.nearClip=L.ScalarField.FromString("0.03");radial.farClip=L.ScalarField.FromString("100000000");radial.autoRadialScale=true;
                var light=new GameObject("Low Sun").AddComponent<Light>();
                light.type=LightType.Directional;light.intensity=1.6f;light.shadows=LightShadows.Hard;
                // 月面は空気散乱で影が軟化しない。接写でクレーター縁と岩の投影影を保持します。
                light.shadowStrength=1;light.shadowBias=0.02f;light.shadowNormalBias=0.2f;light.shadowNearPlane=0.1f;
                // 球面の着地点で高度12度になる太陽です。UnityのXY平面基準では夜側になってしまいます。
                var landing=new Vector3((float)(Math.Sin(-0.3)*Math.Cos(0.1)),
                    (float)(Math.Cos(-0.3)*Math.Cos(0.1)),(float)Math.Sin(0.1));
                var east=new Vector3((float)Math.Cos(-0.3),(float)-Math.Sin(-0.3),0);
                Vector3 toSun=landing*Mathf.Sin(12*Mathf.Deg2Rad)-east*Mathf.Cos(12*Mathf.Deg2Rad);
                light.transform.rotation=Quaternion.LookRotation(-toSun,landing);
                RenderSettings.ambientMode=AmbientMode.Flat;RenderSettings.ambientLight=new Color(0.025f,0.025f,0.025f);
                RenderSettings.skybox=null;RenderSettings.fog=false;
                var verification=planet.AddComponent<MoonSurfaceVerification>();
                verification.Configure(definition,material,pose);
                var serialized=new SerializedObject(verification);
                serialized.FindProperty("detailShader").objectReferenceValue=AssetDatabase.LoadAssetAtPath<ComputeShader>(
                    "Assets/_Project/Scripts/PlanetSurface/SurfaceDetail.compute");
                serialized.ApplyModifiedPropertiesWithoutUndo();
                EditorSceneManager.SaveScene(scene,ScenePath);
            }finally{
                EditorSceneManager.CloseScene(scene,true);
                if(previous.IsValid()){SceneManager.SetActiveScene(previous);}
            }
            Debug.Log(SurfaceVerificationLog.Format("[PlanetSurfaceVerification] Dedicated scene created; EarthToMoon unchanged.",DateTimeOffset.UtcNow));
        }

        /// <summary>検証シーンだけをWindowsへ出力します。アプリ全体の完了判定には使いません。</summary>
        public static string BuildWindows(){
            if(!File.Exists(ScenePath)){throw new InvalidOperationException("専用検証シーンが未生成です。");}
            Scene loaded=SceneManager.GetSceneByPath(ScenePath);
            bool opened=!loaded.IsValid();
            if(opened){loaded=EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Additive);}
            try{
                Debug.Log(SurfaceVerificationLog.Format(
                    Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation(),
                    DateTimeOffset.UtcNow));
            }finally{
                if(opened){EditorSceneManager.CloseScene(loaded,true);}
            }
            Directory.CreateDirectory("Build/PlanetSurfaceVerification");
            PlanetSurfaceBuildDataPipeline.ValidateProfileAssetPaths(AssetDatabase.GetDependencies(ScenePath,true),false);
            var report=BuildPipeline.BuildPlayer(new BuildPlayerOptions{
                scenes=new[]{ScenePath},locationPathName="Build/PlanetSurfaceVerification/PlanetSurfaceVerification.exe",
                target=BuildTarget.StandaloneWindows64,options=GetAuthoritativeBuildOptions()
            });
            if(report.summary.result!=BuildResult.Succeeded){throw new InvalidOperationException(report.summary.result.ToString());}
            PlanetSurfaceBuildDataPipeline.ValidateBuildReport(report,false);
            return $"Windows verification build succeeded: {report.summary.totalSize} bytes";
        }

        /// <summary>専用検証SceneをWebGPU標準の軽量基礎データだけでビルドします。</summary>
        public static string BuildWebGpu()=>BuildWebGpuScene(false);

        /// <summary>EarthToMoon本体のstaging SceneをWebGPU標準の軽量基礎データだけでビルドします。</summary>
        public static string BuildEarthToMoonWebGpu()=>BuildWebGpuScene(true);

        private static string BuildWebGpuScene(bool earthToMoon){
            if(EditorApplication.isPlaying){throw new InvalidOperationException("Play中はビルドできません。");}
            if(EditorUserBuildSettings.activeBuildTarget!=BuildTarget.WebGL){
                throw new InvalidOperationException("Webへの切替と再インポートを完了してからビルドしてください。");
            }
            string sourceScene=earthToMoon?PlanetSurfaceBuildDataPipeline.SourceEarthToMoonScenePath:ScenePath;
            if(!File.Exists(sourceScene)){throw new InvalidOperationException("build元Sceneがありません: "+sourceScene);}
            if(!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.WebGL,BuildTarget.WebGL)){
                throw new InvalidOperationException("このEditorにはWeb Build Supportがありません。");
            }
            bool automatic=PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.WebGL);
            GraphicsDeviceType[] apis=PlayerSettings.GetGraphicsAPIs(BuildTarget.WebGL);
            WebGLCompressionFormat compression=PlayerSettings.WebGL.compressionFormat;
            try{
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL,false);
                PlayerSettings.SetGraphicsAPIs(BuildTarget.WebGL,new[]{GraphicsDeviceType.WebGPU});
                // ローカル受入用。配布時のHTTP圧縮設定とブラウザ機能の問題を混在させません。
                PlayerSettings.WebGL.compressionFormat=WebGLCompressionFormat.Disabled;
                GraphicsDeviceType[] applied=PlayerSettings.GetGraphicsAPIs(BuildTarget.WebGL);
                if(PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.WebGL)||applied.Length!=1||applied[0]!=GraphicsDeviceType.WebGPU){
                    throw new InvalidOperationException("WebGPU単独設定を適用できませんでした。");
                }
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                PlanetSurfaceBuildDataPipeline.PrepareWebGpuStaging();
                string buildScene=earthToMoon?PlanetSurfaceBuildDataPipeline.WebGpuEarthToMoonScenePath:
                    PlanetSurfaceBuildDataPipeline.WebGpuVerificationScenePath;
                Scene loaded=SceneManager.GetSceneByPath(buildScene);
                bool opened=!loaded.IsValid();
                if(opened){loaded=EditorSceneManager.OpenScene(buildScene,OpenSceneMode.Additive);}
                try{
                    Debug.Log(SurfaceVerificationLog.Format(
                        Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation(),DateTimeOffset.UtcNow));
                }finally{
                    if(opened){EditorSceneManager.CloseScene(loaded,true);}
                }
                string output=earthToMoon?"Build/EarthToMoonWebGpu":"Build/PlanetSurfaceWebGpu";
                Directory.CreateDirectory(output);
                var report=BuildPipeline.BuildPlayer(new BuildPlayerOptions{
                    scenes=new[]{buildScene},locationPathName=output,
                    target=BuildTarget.WebGL,targetGroup=BuildTargetGroup.WebGL,options=GetAuthoritativeBuildOptions()
                });
                if(report.summary.result!=BuildResult.Succeeded){throw new InvalidOperationException(report.summary.result.ToString());}
                PlanetSurfaceBuildDataPipeline.ValidateBuildReport(report,true);
                string product=earthToMoon?"EarthToMoon":"PlanetSurface verification";
                return $"{product} WebGPU build succeeded with webgpu-standard data: {report.summary.totalSize} bytes";
            }finally{
                PlayerSettings.SetGraphicsAPIs(BuildTarget.WebGL,apis);
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL,automatic);
                PlayerSettings.WebGL.compressionFormat=compression;
                Debug.Log(SurfaceVerificationLog.Format("[PlanetSurfaceVerification] Original Web graphics/compression settings restored.",DateTimeOffset.UtcNow));
            }
        }

        /// <summary>
        /// 最終packed asset一覧を省略する増分Player Data再利用を禁止し、梱包profileを実BuildReportで検証可能にします。
        /// </summary>
        private static BuildOptions GetAuthoritativeBuildOptions(){
            // 性能値と終了時GPU状態へDevelopment PlayerConnectionを混在させないRelease buildを正本とします。
            return BuildOptions.CleanBuildCache;
        }

        private static void Poll(){
            if(EditorApplication.isCompiling||EditorApplication.isUpdating||!File.Exists(Request)){return;}
            string command=File.ReadAllText(Request).Trim();File.Delete(Request);
            string response;
            try{
                if(command=="restore-build-target"){
                    var original=(BuildTarget)SessionState.GetInt(OriginalTarget,(int)EditorUserBuildSettings.activeBuildTarget);
                    if(EditorUserBuildSettings.activeBuildTarget!=original){
                        File.WriteAllText(Request,command);
                        if(!EditorUserBuildSettings.SwitchActiveBuildTarget(BuildPipeline.GetBuildTargetGroup(original),original)){
                            File.Delete(Request);throw new InvalidOperationException("元のビルド対象へ復元できませんでした。");
                        }
                        return;
                    }
                    response=SessionState.GetString(DeferredResult,"ERROR\nMissing build result.");
                    SessionState.EraseInt(OriginalTarget);SessionState.EraseString(DeferredResult);
                    File.WriteAllText(Response,response);return;
                }
                if(command=="restore-windows"){
                    EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Standalone,BuildTarget.StandaloneWindows64);
                    File.WriteAllText(Response,"OK\nWindows target restored.");return;
                }
                bool webGpuBuild=command=="build-webgpu"||command=="build-earth-webgpu";
                if(webGpuBuild){
                    if(SessionState.GetInt(OriginalTarget,-1)<0){SessionState.SetInt(OriginalTarget,(int)EditorUserBuildSettings.activeBuildTarget);}
                    if(EditorUserBuildSettings.activeBuildTarget!=BuildTarget.WebGL){
                        // Switchはdomain reloadを予約するため、この呼出しでBuildPlayerを続けません。
                        File.WriteAllText(Request,command);
                        if(!EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.WebGL,BuildTarget.WebGL)){
                            File.Delete(Request);throw new InvalidOperationException("Webへの切替に失敗しました。");
                        }
                        return;
                    }
                }
                string result="OK";
                if(command=="build-scene"){Build();}
                else if(command=="build-windows"){result=BuildWindows();}
                else if(command=="build-webgpu"){result=BuildWebGpu();}
                else if(command=="build-earth-webgpu"){result=BuildEarthToMoonWebGpu();}
                else if(command=="prepare-webgpu-data"){result=PlanetSurfaceBuildDataPipeline.PrepareWebGpuStaging();}
                else{throw new ArgumentException("Unknown verification command.");}
                response="OK\n"+result;
            }catch(Exception error){response="ERROR\n"+error;SurfaceVerificationLog.Error(error.ToString());}
            if((command=="build-webgpu"||command=="build-earth-webgpu")&&SessionState.GetInt(OriginalTarget,-1)>=0){
                SessionState.SetString(DeferredResult,response);
                File.WriteAllText(Request,"restore-build-target");return;
            }
            File.WriteAllText(Response,response);
        }
    }
}
