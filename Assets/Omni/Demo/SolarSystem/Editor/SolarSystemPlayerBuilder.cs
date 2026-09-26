using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Rendering;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Omni.SolarSystem.Editor{
    /// <summary>
    /// SolarSystem の Player を作ります。Windows（D3D12 単独）と WebGPU（単独）の2種類で、EarthToMoon2PlayerBuilder と同じ手順です
    /// （描画 API・圧縮・品質をビルドの間だけ変えて戻す、BRG sidecar の照合、Scene で使わないシェーダーの間引き、SSAO の shader cache の同期）。
    /// 共有 Editor のビルド対象を切り替えないよう、Tools/Build-SolarSystemPlayer.ps1 が同期した複製プロジェクトを -buildTarget で開いたバッチモードから呼びます。
    /// 出力は Build/SolarSystem/Windows/SolarSystem.exe と Build/SolarSystem/WebGPU、内訳は build-report.json です。WebGPU 版は 200MB 未満にします。
    /// </summary>
    public static class SolarSystemPlayerBuilder{
        private const string LogPrefix="[SolarSystemビルド] ";
        public const string WindowsOutput="Build/SolarSystem/Windows/SolarSystem.exe";
        public const string WebGpuOutput="Build/SolarSystem/WebGPU";
        public const long WebGpuSizeLimitBytes=200L*1024*1024;
        /// <summary>WebGPU 版の品質（Forward+ の Mobile High。WebGL 既定の Mobile Low と PC Low は Deferred で Omni が受け付けない）。</summary>
        public const string WebGpuQualityLevel="Mobile High";
        /// <summary>Windows 版の品質（PC High、Forward+）。他の品質の URP 資産のシェーダーの組み合わせを入れないため、ビルドの間だけこの段だけにします。</summary>
        public const string WindowsQualityLevel="PC High";

        public static void BuildWindowsCommandLine(){Run(BuildWindows);}
        public static void BuildWebGpuCommandLine(){Run(BuildWebGpu);}

        private static void Run(Func<string> build){
            try{Debug.Log(LogPrefix+build());EditorApplication.Exit(0);}
            catch(Exception e){Debug.LogError(LogPrefix+"失敗しました: "+e);EditorApplication.Exit(1);}
        }

        public static string BuildWindows(){
            if(EditorUserBuildSettings.activeBuildTarget!=BuildTarget.StandaloneWindows64){
                throw new InvalidOperationException("ビルド対象が Windows ではありません（現在: "+EditorUserBuildSettings.activeBuildTarget+"）。-buildTarget Win64 で起動してください。");
            }
            bool automatic=PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64);
            GraphicsDeviceType[] apis=PlayerSettings.GetGraphicsAPIs(BuildTarget.StandaloneWindows64);
            bool frameTiming=PlayerSettings.enableFrameTimingStats;
            try{
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64,false);
                PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64,new[]{GraphicsDeviceType.Direct3D12});
                PlayerSettings.enableFrameTimingStats=true;
                Action restore=RestrictQuality("Standalone",WindowsQualityLevel);
                try{return Build(WindowsOutput,Path.GetDirectoryName(WindowsOutput),BuildTarget.StandaloneWindows64,BuildTargetGroup.Standalone,0);}
                finally{restore();}
            }finally{
                PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64,apis);
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64,automatic);
                PlayerSettings.enableFrameTimingStats=frameTiming;
            }
        }

        public static string BuildWebGpu(){
            if(EditorUserBuildSettings.activeBuildTarget!=BuildTarget.WebGL){
                throw new InvalidOperationException("ビルド対象が WebGL ではありません（現在: "+EditorUserBuildSettings.activeBuildTarget+"）。-buildTarget WebGL で起動してください。");
            }
            bool automatic=PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.WebGL);
            GraphicsDeviceType[] apis=PlayerSettings.GetGraphicsAPIs(BuildTarget.WebGL);
            WebGLCompressionFormat compression=PlayerSettings.WebGL.compressionFormat;
            bool fallback=PlayerSettings.WebGL.decompressionFallback;
            int maximumMemory=PlayerSettings.WebGL.maximumMemorySize;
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
                Action restore=RestrictQuality("WebGL",WebGpuQualityLevel);
                try{return Build(WebGpuOutput,WebGpuOutput,BuildTarget.WebGL,BuildTargetGroup.WebGL,WebGpuSizeLimitBytes);}
                finally{restore();}
            }finally{
                PlayerSettings.SetGraphicsAPIs(BuildTarget.WebGL,apis);
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL,automatic);
                PlayerSettings.WebGL.compressionFormat=compression;
                PlayerSettings.WebGL.decompressionFallback=fallback;
                PlayerSettings.WebGL.maximumMemorySize=maximumMemory;
            }
        }

        private static string Build(string location,string folder,BuildTarget target,BuildTargetGroup group,long sizeLimit){
            PrepareScene();
            if(Directory.Exists(folder)){Directory.Delete(folder,true);}
            Debug.Log(LogPrefix+target+" のビルドを始めます。出力="+location);
            BuildReport report;
            UsedShaders=CollectUsedShaders();
            s_Stripped.Clear();
            Building=true;
            try{
                report=BuildPipeline.BuildPlayer(new BuildPlayerOptions{scenes=new[]{SolarSystemSceneBuilder.ScenePath},locationPathName=location,target=target,targetGroup=group,options=BuildOptions.None});
            }finally{Building=false;UsedShaders=null;}
            if(s_Stripped.Count>0){Debug.Log(LogPrefix+"Scene で使わないシェーダー "+s_Stripped.Count+" 個の組み合わせ "+s_Stripped.Values.Sum()+" 個を外しました。");}
            if(report.summary.result!=BuildResult.Succeeded){
                throw new InvalidOperationException(target+" のビルドに失敗しました: "+report.summary.result+" エラー "+report.summary.totalErrors+" 件");
            }
            s_Renderers.Clear();
            long total=FolderBytes(folder);
            File.WriteAllText(Path.Combine(folder,"build-report.json"),Describe(report,target,total,sizeLimit),new UTF8Encoding(false));
            string result=target+" のビルドに成功しました。出力の合計="+(total/1048576.0).ToString("F1",System.Globalization.CultureInfo.InvariantCulture)+"MB";
            if(sizeLimit>0&&total>=sizeLimit){throw new InvalidOperationException(result+"。上限（"+sizeLimit/1048576+"MB）を超えています。内訳は "+folder+"/build-report.json。");}
            return result;
        }

        /// <summary>
        /// SolarSystem だけを開き、BRG sidecar を今のビルド対象で照合し直します（依存ハッシュはビルド対象で変わる）。変更がなくなるまで繰り返します。
        /// 保存ダイアログで止めないよう、未保存の Scene があれば中止します。
        /// </summary>
        private static void PrepareScene(){
            for(int i=0;i<SceneManager.sceneCount;i++){
                if(SceneManager.GetSceneAt(i).isDirty){throw new InvalidOperationException("未保存の Scene があります: "+SceneManager.GetSceneAt(i).path);}
            }
            EditorSceneManager.OpenScene(SolarSystemSceneBuilder.ScenePath,OpenSceneMode.Single);
            for(int pass=1;;pass++){
                string sidecars=Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
                AssetDatabase.SaveAssets();
                Debug.Log(LogPrefix+"BRG sidecar を照合しました（"+pass+" 回目）: "+sidecars);
                if(sidecars.Contains("changed=False")){break;}
                if(pass>=4){throw new InvalidOperationException("BRG sidecar の照合が 4 回で落ち着きません: "+sidecars);}
            }
        }

        internal static bool Building{get;private set;}
        internal static HashSet<string> UsedShaders{get;private set;}
        private static readonly Dictionary<string,int> s_Stripped=new Dictionary<string,int>();

        /// <summary>Scene の依存（材質が参照するシェーダー）とその BRG 版（Omni/Generated/BRG/&lt;GUID&gt;）の名前を集めます。</summary>
        private static HashSet<string> CollectUsedShaders(){
            var names=new HashSet<string>(StringComparer.Ordinal);
            foreach(string path in AssetDatabase.GetDependencies(new[]{SolarSystemSceneBuilder.ScenePath},true)){
                var shader=AssetDatabase.LoadAssetAtPath<Shader>(path);
                if(shader==null){continue;}
                names.Add(shader.name);
                names.Add("Omni/Generated/BRG/"+AssetDatabase.AssetPathToGUID(path));
            }
            Debug.Log(LogPrefix+"Scene が使うシェーダー: "+string.Join(", ",names.Where(n=>!n.StartsWith("Omni/Generated/BRG/",StringComparison.Ordinal))));
            return names;
        }

        internal static void RecordStripped(string shader,int variants){s_Stripped.TryGetValue(shader,out int count);s_Stripped[shader]=count+variants;}

        /// <summary>
        /// SSAO の Renderer feature の shader cache を Omni の Radial 対応 SSAO へ合わせます（バッチモードでは描画が起きず、ビルドの検査で
        /// 「SSAO runtime shader cache is stale」として止まるため）。EarthToMoon2PlayerBuilder と同じく内部の同期処理を名前で呼び、無ければ中止します。
        /// </summary>
        internal static void SynchronizeSsao(){
            s_Renderers.Clear();
            foreach(string guid in AssetDatabase.FindAssets("t:UniversalRendererData")){
                var data=AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(AssetDatabase.GUIDToAssetPath(guid));
                if(data!=null){s_Renderers.Add(data);}
            }
            Type adapter=Type.GetType("Omni.Editor.Build.OmniSsaoResourceAdapter, Omni.Editor");
            FieldInfo dirty=adapter?.GetField("s_BindingDirty",BindingFlags.Static|BindingFlags.NonPublic);
            MethodInfo synchronize=adapter?.GetMethod("SynchronizeInstalledFeatures",BindingFlags.Static|BindingFlags.NonPublic);
            if(dirty==null||synchronize==null){throw new InvalidOperationException("OmniSsaoResourceAdapter の同期処理が見つかりません。");}
            dirty.SetValue(null,true);
            synchronize.Invoke(null,null);
            Debug.Log(LogPrefix+"SSAO の shader cache を同期しました（Renderer "+s_Renderers.Count+" 個）。");
        }
        private static readonly List<ScriptableRendererData> s_Renderers=new List<ScriptableRendererData>();

        private static Action RestrictQuality(string platform,string levelName){
            int level=Array.IndexOf(QualitySettings.names,levelName);
            if(level<0){throw new InvalidOperationException("品質「"+levelName+"」がありません。");}
            int[] active=QualitySettings.GetActiveQualityLevelsForPlatform(platform);
            int previousDefault=SetPlatformDefaultQuality(platform,level);
            var excluded=new List<int>();
            try{
                foreach(int index in active){
                    if(index==level){continue;}
                    if(!QualitySettings.TryExcludePlatformAt(platform,index,out Exception error)){throw new InvalidOperationException("品質「"+QualitySettings.names[index]+"」を "+platform+" から外せません: "+error);}
                    excluded.Add(index);
                }
            }catch{Restore(platform,excluded,previousDefault);throw;}
            return ()=>Restore(platform,excluded,previousDefault);
        }
        private static void Restore(string platform,List<int> excluded,int previousDefault){
            foreach(int index in excluded){
                if(!QualitySettings.TryIncludePlatformAt(platform,index,out Exception error)){Debug.LogError(LogPrefix+"品質「"+QualitySettings.names[index]+"」を "+platform+" へ戻せません: "+error);}
            }
            SetPlatformDefaultQuality(platform,previousDefault);
            AssetDatabase.SaveAssets();
        }
        private static int SetPlatformDefaultQuality(string platform,int level){
            var settings=AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset");
            if(settings.Length==0){throw new InvalidOperationException("QualitySettings を読めません。");}
            var serialized=new SerializedObject(settings[0]);
            SerializedProperty defaults=serialized.FindProperty("m_PerPlatformDefaultQuality");
            for(int i=0;i<defaults.arraySize;i++){
                SerializedProperty element=defaults.GetArrayElementAtIndex(i);
                if(element.FindPropertyRelative("first").stringValue!=platform){continue;}
                SerializedProperty value=element.FindPropertyRelative("second");
                int previous=value.intValue;value.intValue=level;serialized.ApplyModifiedPropertiesWithoutUndo();
                return previous;
            }
            throw new InvalidOperationException(platform+" の既定の品質が見つかりません。");
        }

        private static string Describe(BuildReport report,BuildTarget target,long total,long limit){
            var bySource=new Dictionary<string,ulong>();var byType=new Dictionary<string,ulong>();
            foreach(PackedAssets packed in report.packedAssets){
                foreach(PackedAssetInfo info in packed.contents){
                    string source=string.IsNullOrEmpty(info.sourceAssetPath)?"(内蔵)":info.sourceAssetPath;
                    bySource.TryGetValue(source,out ulong size);bySource[source]=size+info.packedSize;
                    string type=info.type!=null?info.type.Name:"(不明)";
                    byType.TryGetValue(type,out ulong typeSize);byType[type]=typeSize+info.packedSize;
                }
            }
            var builder=new StringBuilder();
            builder.Append("{\n  \"target\": \"").Append(target).Append("\",\n  \"outputBytes\": ").Append(total).Append(",\n  \"limitBytes\": ").Append(limit).Append(",\n");
            builder.Append("  \"types\": [\n");
            AppendRows(builder,byType.OrderByDescending(p=>p.Value).Select(p=>(p.Key,p.Value)));
            builder.Append("  ],\n  \"assets\": [\n");
            AppendRows(builder,bySource.OrderByDescending(p=>p.Value).Take(60).Select(p=>(p.Key,p.Value)));
            builder.Append("  ]\n}\n");
            return builder.ToString();
        }
        private static void AppendRows(StringBuilder builder,IEnumerable<(string name,ulong bytes)> rows){
            bool first=true;
            foreach(var row in rows){
                if(!first){builder.Append(",\n");}first=false;
                builder.Append("    {\"name\": \"").Append(row.name.Replace("\\","/").Replace("\"","'")).Append("\", \"bytes\": ").Append(row.bytes).Append('}');
            }
            builder.Append('\n');
        }
        /// <summary>出力の合計（バイト）。IL2CPP のシンボルの控え（*_BackUpThisFolder_ButDontShipItWithYourGame、出荷しない）は数えません。</summary>
        private static long FolderBytes(string folder){
            long total=0;
            foreach(string path in Directory.GetFiles(folder,"*",SearchOption.AllDirectories)){
                if(path.EndsWith("build-report.json",StringComparison.Ordinal)||path.Contains("_BackUpThisFolder_ButDontShipItWithYourGame")){continue;}
                total+=new FileInfo(path).Length;
            }
            return total;
        }
    }

    /// <summary>SolarSystemPlayerBuilder のビルド中だけ、Omni の描画経路の検査（callbackOrder −300）の直前に SSAO の shader cache を同期し直します。</summary>
    internal sealed class SolarSystemBuildSsaoSynchronizer:IProcessSceneWithReport{
        public int callbackOrder=>-400;
        public void OnProcessScene(Scene scene,BuildReport report){
            if(report==null||!SolarSystemPlayerBuilder.Building){return;}
            SolarSystemPlayerBuilder.SynchronizeSsao();
        }
    }

    /// <summary>
    /// SolarSystemPlayerBuilder のビルド中だけ、Scene で使わないシェーダーの組み合わせを外します（EarthToMoon2BuildShaderStripper と同じ規則）。
    /// Hidden/ で始まる内部用、Unity 内蔵、Scene が使うシェーダーとその BRG 版、既定の材質で使われうる URP の Lit/Unlit は残します。
    /// </summary>
    internal sealed class SolarSystemBuildShaderStripper:IPreprocessShaders{
        private static readonly HashSet<string> s_Keep=new HashSet<string>(StringComparer.Ordinal){
            "Universal Render Pipeline/Lit","Universal Render Pipeline/Unlit","Omni/Radial/com.unity.render-pipelines.universal/Shaders/Unlit","Custom/StencilOnly",
        };
        public int callbackOrder=>10000;
        public void OnProcessShader(Shader shader,ShaderSnippetData snippet,IList<ShaderCompilerData> data){
            HashSet<string> used=SolarSystemPlayerBuilder.UsedShaders;
            if(!SolarSystemPlayerBuilder.Building||used==null||data.Count==0){return;}
            string name=shader.name;
            if(name.StartsWith("Hidden/",StringComparison.Ordinal)||used.Contains(name)||s_Keep.Contains(name)){return;}
            string path=AssetDatabase.GetAssetPath(shader);
            if(!path.StartsWith("Assets/",StringComparison.Ordinal)&&!path.StartsWith("Packages/",StringComparison.Ordinal)){return;}
            SolarSystemPlayerBuilder.RecordStripped(name,data.Count);
            data.Clear();
        }
    }
}
