using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Omni.Editor.Build;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using VirtualizedGeometry.Editor;

namespace Omni.Moon.Editor{
    /// <summary>
    /// Moon の WebGPU(単独)と Windows(D3D12 単独)の Player を作る。<c>PrecisionPlayerBuilder</c> と同じ手順(デモどうしはコードを共有しないので複製):
    /// ビルドの間だけ描画 API と品質を 1 つにして戻す、BRG sidecar の照合、使わないシェーダーの間引き、VG 対応の URP 資産(Forward+、Depth Priming 無効、MSAA なし、
    /// Renderer Feature は VG だけ)への一時の差し替え。Renderer を新しく作るので SSAO の feature は入らない(Mobile High の SSAO は AfterOpaque で、
    /// Radial の圧縮した深度から粒状のノイズを作る。CosmicScale は既存の Renderer の SSAO を外している)。
    /// pack(.otp、約 31 MB)は Player に入れない: 取得元はビルドの間だけ相対 URL(<see cref="DefaultPackLocation"/>、ページの隣のフォルダー)にし、
    /// pack を含めてしまったら失敗にする。ビルド後に設定資産は元の値へ戻す。
    /// 隔離した複製プロジェクトの batchmode から呼ぶ(<c>Tools/Build-MoonPlayer.ps1</c>)。出力は Build/Moon/WebGPU(Windows は <see cref="WindowsOutput"/>)、内訳は build-report.json。
    /// </summary>
    public static class MoonPlayerBuilder{
        private const string LogPrefix="[Moonのビルド] ";
        public const string WebGpuOutput="Build/Moon/WebGPU";
        public const long WebGpuSizeLimitBytes=200L*1024*1024;
        public const string WebGpuQualityLevel="Mobile High";
        /// <summary>ビルドの間だけ設定へ入れる取得元。ページ(Build/Moon/WebGPU/index.html)から見た隣のフォルダー(Build/Moon/MoonPacks/)。</summary>
        public const string DefaultPackLocation="../MoonPacks/";
        private static readonly string[] ScenePaths={MoonSceneBuilder.ScenePath};

        /// <summary>Windows(D3D12 単独)の Player。pack は Player に入れず、ビルドの後に Tools/Build-MoonPlayer.ps1 が Moon_Data/StreamingAssets/MoonPacks へ写す(取得元はフォルダー)。</summary>
        public const string WindowsOutput="Build/Moon/Windows/Moon.exe";
        public const string WindowsQualityLevel="PC High";
        public const string WindowsPackLocation="StreamingAssets/MoonPacks";

        public static void BuildWebGpuCommandLine(){
            try{Debug.Log(LogPrefix+BuildWebGpu());EditorApplication.Exit(0);}
            catch(Exception e){Debug.LogError(LogPrefix+"失敗しました: "+e);EditorApplication.Exit(1);}
        }

        public static void BuildWindowsCommandLine(){
            try{Debug.Log(LogPrefix+BuildWindows());EditorApplication.Exit(0);}
            catch(Exception e){Debug.LogError(LogPrefix+"失敗しました: "+e);EditorApplication.Exit(1);}
        }

        /// <summary>
        /// Windows の Player(D3D12 単独)。WebGPU と同じ VG 対応の URP 資産(Forward+、Depth Priming 無効、MSAA なし、SSAO なし)で、品質は PC High の 1 つ。
        /// Editor と Player の見た目の差を、描画 API とビルドの違いだけにするための確認用。
        /// </summary>
        public static string BuildWindows(){
            if(EditorUserBuildSettings.activeBuildTarget!=BuildTarget.StandaloneWindows64){
                throw new InvalidOperationException("ビルド対象が Windows ではありません(現在: "+EditorUserBuildSettings.activeBuildTarget+")。-buildTarget Win64 で起動してください。");
            }
            bool automatic=PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64);
            GraphicsDeviceType[] apis=PlayerSettings.GetGraphicsAPIs(BuildTarget.StandaloneWindows64);
            Action restoreSettings=null;
            try{
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64,false);
                PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64,new[]{GraphicsDeviceType.Direct3D12});
                GraphicsDeviceType[] applied=PlayerSettings.GetGraphicsAPIs(BuildTarget.StandaloneWindows64);
                if(PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64)||applied.Length!=1||applied[0]!=GraphicsDeviceType.Direct3D12){
                    throw new InvalidOperationException("Direct3D12 単独の設定を適用できませんでした。");
                }
                restoreSettings=UsePackLocation(WindowsPackLocation);
                using(UseVirtualGeometryPipeline("Standalone",WindowsQualityLevel)){
                    return Build(WindowsOutput,Path.GetDirectoryName(WindowsOutput),BuildTarget.StandaloneWindows64,BuildTargetGroup.Standalone,0);
                }
            }finally{
                try{restoreSettings?.Invoke();}
                finally{
                    PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64,apis);
                    PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64,automatic);
                    AssetDatabase.SaveAssets();
                }
            }
        }

        public static string BuildWebGpu(){
            if(EditorUserBuildSettings.activeBuildTarget!=BuildTarget.WebGL){
                throw new InvalidOperationException("ビルド対象が WebGL ではありません(現在: "+EditorUserBuildSettings.activeBuildTarget+")。-buildTarget WebGL で起動してください。");
            }
            bool automatic=PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.WebGL);
            GraphicsDeviceType[] apis=PlayerSettings.GetGraphicsAPIs(BuildTarget.WebGL);
            WebGLCompressionFormat compression=PlayerSettings.WebGL.compressionFormat;
            bool fallback=PlayerSettings.WebGL.decompressionFallback;
            int maximumMemory=PlayerSettings.WebGL.maximumMemorySize;
            string location=Environment.GetEnvironmentVariable("MOON_PACK_LOCATION");
            if(string.IsNullOrEmpty(location)){location=DefaultPackLocation;}
            Action restoreSettings=null;
            try{
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL,false);
                PlayerSettings.SetGraphicsAPIs(BuildTarget.WebGL,new[]{GraphicsDeviceType.WebGPU});
                GraphicsDeviceType[] applied=PlayerSettings.GetGraphicsAPIs(BuildTarget.WebGL);
                if(PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.WebGL)||applied.Length!=1||applied[0]!=GraphicsDeviceType.WebGPU){
                    throw new InvalidOperationException("WebGPU 単独の設定を適用できませんでした。");
                }
                PlayerSettings.WebGL.compressionFormat=WebGLCompressionFormat.Brotli;
                PlayerSettings.WebGL.decompressionFallback=true;
                PlayerSettings.WebGL.maximumMemorySize=4096;
                restoreSettings=UsePackLocation(location);
                using(UseVirtualGeometryPipeline("WebGL",WebGpuQualityLevel)){
                    return Build(WebGpuOutput,WebGpuOutput,BuildTarget.WebGL,BuildTargetGroup.WebGL,WebGpuSizeLimitBytes);
                }
            }finally{
                try{restoreSettings?.Invoke();}
                finally{
                    PlayerSettings.SetGraphicsAPIs(BuildTarget.WebGL,apis);
                    PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL,automatic);
                    PlayerSettings.WebGL.compressionFormat=compression;
                    PlayerSettings.WebGL.decompressionFallback=fallback;
                    PlayerSettings.WebGL.maximumMemorySize=maximumMemory;
                    AssetDatabase.SaveAssets();
                }
            }
        }

        /// <summary>設定資産の取得元をビルドの間だけ <paramref name="location"/> にする。戻す Action は資産を読み直して元の値を書く。</summary>
        private static Action UsePackLocation(string location){
            var settings=AssetDatabase.LoadAssetAtPath<MoonStreamingSettings>(MoonSceneBuilder.SettingsPath);
            if(settings==null){throw new InvalidOperationException("Moon の設定資産がありません: "+MoonSceneBuilder.SettingsPath);}
            string previous=settings.BaseLocation;
            settings.BaseLocation=location;
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
            Debug.Log(LogPrefix+"取得元を「"+location+"」にしました(元: 「"+previous+"」)。");
            return ()=>{
                var again=AssetDatabase.LoadAssetAtPath<MoonStreamingSettings>(MoonSceneBuilder.SettingsPath);
                if(again==null){throw new InvalidOperationException("設定資産を読み直せないので、取得元を戻せません: "+MoonSceneBuilder.SettingsPath);}
                again.BaseLocation=previous;
                EditorUtility.SetDirty(again);
                AssetDatabase.SaveAssets();
            };
        }

        private static string Build(string location,string folder,BuildTarget target,BuildTargetGroup group,long sizeLimit){
            PrepareScenes();
            if(Directory.Exists(folder)){Directory.Delete(folder,true);}
            Debug.Log(LogPrefix+target+" のビルドを始めます。出力="+location);
            OmniRadialBuildPreparation.Prepare(ScenePaths);
            var request=new OmniBuildShaderRequest{Label="Moonのビルド",Target=target,SkipTerrainDetailShadersWhenNoDetails=true,StripUnclassifiedHidden=true};
            foreach(string scene in ScenePaths){request.ScenePaths.Add(scene);}
            BuildReport report;
            using(OmniBuildShaderScope.Begin(request)){
                report=BuildPipeline.BuildPlayer(new BuildPlayerOptions{scenes=ScenePaths,locationPathName=location,target=target,targetGroup=group,options=BuildOptions.None});
            }
            if(report.summary.result!=BuildResult.Succeeded){
                throw new InvalidOperationException(target+" のビルドに失敗しました: "+report.summary.result+" エラー "+report.summary.totalErrors+" 件");
            }
            var packList=new List<string>();
            foreach(string pattern in new[]{"moon-height-*.otp","moon-albedo-*.otp"}){packList.AddRange(Directory.GetFiles(folder,pattern,SearchOption.AllDirectories));}
            string[] packs=packList.ToArray();
            if(packs.Length>0){throw new InvalidOperationException("出力に pack(.otp)が入っています(Player に入れない約束): "+packs[0]+" ほか "+(packs.Length-1)+" 件。複製プロジェクトへ Assets/StreamingAssets/MoonPacks を写していませんか。");}
            long total=FolderBytes(folder);
            File.WriteAllText(Path.Combine(folder,"build-report.json"),"{\n  \"target\": \""+target+"\",\n  \"outputBytes\": "+total+",\n  \"limitBytes\": "+sizeLimit+"\n}\n",new UTF8Encoding(false));
            string result=target+" のビルドに成功しました。出力の合計="+(total/1048576.0).ToString("F1",System.Globalization.CultureInfo.InvariantCulture)+"MB";
            if(sizeLimit>0&&total>=sizeLimit){throw new InvalidOperationException(result+"。上限("+sizeLimit/1048576+"MB)を超えています。");}
            return result;
        }

        // Scene を開いて BRG sidecar を今のビルド対象で照合し直す(依存ハッシュはビルド対象で変わる)。変更がなくなるまで繰り返す。
        private static void PrepareScenes(){
            for(int i=0;i<SceneManager.sceneCount;i++){
                if(SceneManager.GetSceneAt(i).isDirty){throw new InvalidOperationException("未保存の Scene があります: "+SceneManager.GetSceneAt(i).path);}
            }
            foreach(string path in ScenePaths){
                EditorSceneManager.OpenScene(path,OpenSceneMode.Single);
                for(int pass=1;;pass++){
                    string sidecars=global::Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
                    AssetDatabase.SaveAssets();
                    Debug.Log(LogPrefix+path+" の BRG sidecar を照合しました("+pass+" 回目): "+sidecars);
                    if(sidecars.Contains("changed=False")){break;}
                    if(pass>=4){throw new InvalidOperationException("BRG sidecar の照合が 4 回で落ち着きません: "+sidecars);}
                }
            }
        }

        /// <summary>
        /// ビルドの間だけ、品質を <paramref name="levelName"/> の 1 つにし、その URP 資産を VG 対応資産へ差し替える。
        /// Dispose で、品質の一覧・既定・URP 資産を元へ戻して保存する。
        /// </summary>
        private static IDisposable UseVirtualGeometryPipeline(string platform,string levelName){
            int level=Array.IndexOf(QualitySettings.names,levelName);
            if(level<0){throw new InvalidOperationException("品質「"+levelName+"」がありません。");}
            UniversalRenderPipelineAsset pipeline=CreateBuildPipeline();
            RenderPipelineAsset previousAsset=QualitySettings.GetRenderPipelineAssetAt(level);
            GlobalObjectId? previousAssetId=previousAsset==null?(GlobalObjectId?)null:GlobalObjectId.GetGlobalObjectIdSlow(previousAsset);
            int[] active=QualitySettings.GetActiveQualityLevelsForPlatform(platform);
            int previousDefault=SetPlatformDefaultQuality(platform,level);
            var excluded=new List<int>();
            try{
                foreach(int index in active){
                    if(index==level){continue;}
                    if(!QualitySettings.TryExcludePlatformAt(platform,index,out Exception error)){throw new InvalidOperationException("品質「"+QualitySettings.names[index]+"」を "+platform+" から外せません: "+error);}
                    excluded.Add(index);
                }
                SetLevelPipeline(level,pipeline);
            }catch{Restore(platform,level,excluded,previousDefault,previousAssetId);throw;}
            return new Restorer(()=>Restore(platform,level,excluded,previousDefault,previousAssetId));
        }

        private sealed class Restorer:IDisposable{
            private Action restore;
            public Restorer(Action restore){this.restore=restore;}
            public void Dispose(){Action r=this.restore;this.restore=null;r?.Invoke();}
        }

        private static void Restore(string platform,int level,List<int> excluded,int previousDefault,GlobalObjectId? previousAssetId){
            foreach(int index in excluded){
                if(!QualitySettings.TryIncludePlatformAt(platform,index,out Exception error)){Debug.LogError(LogPrefix+"品質「"+QualitySettings.names[index]+"」を "+platform+" へ戻せません: "+error);}
            }
            RenderPipelineAsset previousAsset=previousAssetId.HasValue
                ?GlobalObjectId.GlobalObjectIdentifierToObjectSlow(previousAssetId.Value) as RenderPipelineAsset:null;
            if(previousAssetId.HasValue&&previousAsset==null){throw new InvalidOperationException("元の品質の URP 資産を再取得できません: "+previousAssetId.Value);}
            SetLevelPipeline(level,previousAsset);
            SetPlatformDefaultQuality(platform,previousDefault);
            AssetDatabase.DeleteAsset(TemporaryFolder);
            AssetDatabase.SaveAssets();
        }

        // 検証器(OmniForwardRenderingPathValidator)は、ビルドに入る URP 資産の Renderer が Assets/Omni/Development・Experimental にあると拒否する。
        // 同じ設定の資産を一時の場所へ作ってビルドに使う(終了時に消す)。
        private const string TemporaryFolder="Assets/MoonBuildTemp";
        private static UniversalRenderPipelineAsset CreateBuildPipeline(){
            AssetDatabase.DeleteAsset(TemporaryFolder);
            AssetDatabase.CreateFolder("Assets","MoonBuildTemp");
            var renderer=ScriptableObject.CreateInstance<UniversalRendererData>();
            AssetDatabase.CreateAsset(renderer,TemporaryFolder+"/MoonRenderer.asset");
            renderer.renderingMode=RenderingMode.ForwardPlus;renderer.depthPrimingMode=DepthPrimingMode.Disabled;renderer.copyDepthMode=CopyDepthMode.AfterOpaques;
            // 後処理(SMAA・FXAA は後処理の最終パス)の shader の資源。新しく作った Renderer が null のまま Player に入ると、アンチエイリアスが効かない。
            if(renderer.postProcessData==null){
                renderer.postProcessData=AssetDatabase.LoadAssetAtPath<PostProcessData>("Packages/com.unity.render-pipelines.universal/Runtime/Data/PostProcessData.asset");
            }
            if(renderer.postProcessData==null){throw new InvalidOperationException("ビルド用の Renderer に後処理の資源(PostProcessData)がありません。アンチエイリアスが効きません。");}
            VirtualGeometryRendererSetup.EnsureFeature(renderer);
            foreach(ScriptableRendererFeature feature in renderer.rendererFeatures){
                if(feature!=null&&feature.GetType().Name=="ScreenSpaceAmbientOcclusion"){throw new InvalidOperationException("ビルド用の Renderer に SSAO が入っています。");}
            }
            EditorUtility.SetDirty(renderer);
            UniversalRenderPipelineAsset pipeline=UniversalRenderPipelineAsset.Create(renderer);
            AssetDatabase.CreateAsset(pipeline,TemporaryFolder+"/MoonPipeline.asset");
            pipeline.msaaSampleCount=1;pipeline.supportsHDR=false;pipeline.supportsCameraDepthTexture=true;pipeline.renderScale=1;
            EditorUtility.SetDirty(pipeline);
            AssetDatabase.SaveAssets();
            return pipeline;
        }

        // QualitySettings に品質ごとの URP 資産の setter が無いので、シリアライズ経由で書く。
        private static void SetLevelPipeline(int level,RenderPipelineAsset asset){
            var serialized=new SerializedObject(QualitySettings.GetQualitySettings());
            SerializedProperty levels=serialized.FindProperty("m_QualitySettings");
            if(levels==null||level<0||level>=levels.arraySize){throw new InvalidOperationException("品質 "+level+" の設定が見つかりません。");}
            SerializedProperty pipeline=levels.GetArrayElementAtIndex(level).FindPropertyRelative("customRenderPipeline");
            if(pipeline==null){throw new InvalidOperationException("品質に customRenderPipeline がありません。");}
            pipeline.objectReferenceValue=asset;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static int SetPlatformDefaultQuality(string platform,int level){
            UnityEngine.Object settings=QualitySettings.GetQualitySettings();
            if(settings==null){throw new InvalidOperationException("QualitySettings を読めません。");}
            var serialized=new SerializedObject(settings);
            SerializedProperty defaults=serialized.FindProperty("m_PerPlatformDefaultQuality");
            if(defaults==null||!defaults.isArray){throw new InvalidOperationException("QualitySettings に m_PerPlatformDefaultQuality がありません。");}
            for(int i=0;i<defaults.arraySize;i++){
                SerializedProperty element=defaults.GetArrayElementAtIndex(i);
                if(element.FindPropertyRelative("first")?.stringValue!=platform){continue;}
                SerializedProperty value=element.FindPropertyRelative("second");
                int previous=value.intValue;value.intValue=level;serialized.ApplyModifiedPropertiesWithoutUndo();
                return previous;
            }
            throw new InvalidOperationException(platform+" の既定の品質が見つかりません。");
        }

        private static long FolderBytes(string folder){
            long total=0;
            foreach(string path in Directory.GetFiles(folder,"*",SearchOption.AllDirectories)){
                if(path.EndsWith("build-report.json",StringComparison.Ordinal)||path.Contains("_BackUpThisFolder_ButDontShipItWithYourGame")){continue;}
                total+=new FileInfo(path).Length;
            }
            return total;
        }
    }
}
