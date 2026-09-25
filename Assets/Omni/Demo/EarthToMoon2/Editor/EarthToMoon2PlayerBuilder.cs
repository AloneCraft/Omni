using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Omni.PlanetSurface;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Rendering;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Omni.EarthToMoon2.Editor{
    /// <summary>
    /// EarthToMoon2のPlayerを作ります。Windows(D3D12単独、P12の計測用)とWebGPU(単独、P11の縮退版)の2種類です。
    /// どちらもEditorの設定(描画API、圧縮、フレーム時間の統計)をビルドの間だけ変えて、終わったら戻します。
    /// ビルドの後に、出力の合計サイズと資産ごとの大きさ(BuildReportのpackedAssets)をbuild-report.jsonへ書きます。
    /// WebGPU版はUnity Playへ上げられるよう、出力の合計を200MB未満にします(超えたら失敗にします)。
    /// 共有Editorのビルド対象を切り替えないよう、別の複製プロジェクトで-buildTargetを指定して起動したバッチモードから呼ぶことを想定しています。
    /// </summary>
    public static class EarthToMoon2PlayerBuilder{
        private const string LogPrefix="[EarthToMoon2ビルド] ";
        public const string WindowsOutput="Build/EarthToMoon2/Windows/EarthToMoon2.exe";
        public const string WebGpuOutput="Build/EarthToMoon2/WebGPU";
        /// <summary>Unity Playへ上げられるWebGPU版の出力の上限(バイト)。</summary>
        public const long WebGpuSizeLimitBytes=200L*1024*1024;
        /// <summary>
        /// WebGPU版の品質。WebGLの既定(Mobile Low)とPC LowはDeferredで、Omniは受け付けません(OmniForwardRenderingPathValidator)。
        /// Mobile HighはForward+で、HDR、描画解像度0.8倍、影は1段(1024)です。
        /// </summary>
        public const string WebGpuQualityLevel="Mobile High";
        /// <summary>
        /// Windows版の品質(製品の最高品質)。既定では全品質(Mobile Low/High、PC Low/High)のURP資産の機能を合わせたシェーダーの組み合わせが入り、
        /// Radial LitのForwardLitが9216通りになってOmniの上限(8192)で止まったため、ビルドの間だけPC Highだけにします。
        /// </summary>
        public const string WindowsQualityLevel="PC High";
        /// <summary>
        /// WebGPU版の月の定義。元の定義(MoonProcedural)と設定は同じで、標高(LOLA 5760x2880、63MB)とアルベド(4k)だけを
        /// 2880x1440と2kに縮めたもの(Earth to MoonのWebGPU版と共有、PlanetSurfaceBuildDataPipelineが生成)。
        /// 縮めた分の細部は、表面LODの手続き的な詳細(SurfaceDetail.compute)と着陸地点付近の地域標高(SLDEM)が補います。
        /// </summary>
        public const string WebGpuMoonDefinitionPath="Assets/Radial/PlanetSurfaceBuild/WebGpuStandard/MoonProcedural.WebGpu.asset";

        /// <summary>バッチモード用の入口です(-executeMethod)。失敗したら終了コード1で終わります。</summary>
        public static void BuildWindowsCommandLine(){Run(BuildWindows);}
        public static void BuildWebGpuCommandLine(){Run(BuildWebGpu);}

        private static void Run(Func<string> build){
            try{
                Debug.Log(LogPrefix+build());
                EditorApplication.Exit(0);
            }catch(Exception e){
                Debug.LogError(LogPrefix+"失敗しました: "+e);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>Windows(D3D12単独)のPlayerを作ります。Playerでフレーム時間の統計(GPU時間)を取れるようにします。</summary>
        public static string BuildWindows(){
            if(EditorUserBuildSettings.activeBuildTarget!=BuildTarget.StandaloneWindows64){
                throw new InvalidOperationException("ビルド対象がWindowsではありません(現在: "+EditorUserBuildSettings.activeBuildTarget+")。-buildTarget Win64で起動してください。");
            }
            bool automatic=PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64);
            GraphicsDeviceType[] apis=PlayerSettings.GetGraphicsAPIs(BuildTarget.StandaloneWindows64);
            bool frameTiming=PlayerSettings.enableFrameTimingStats;
            try{
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64,false);
                PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64,new[]{GraphicsDeviceType.Direct3D12});
                PlayerSettings.enableFrameTimingStats=true;
                Action restoreQuality=RestrictQuality("Standalone",WindowsQualityLevel);
                try{
                    return Build(WindowsOutput,Path.GetDirectoryName(WindowsOutput),BuildTarget.StandaloneWindows64,BuildTargetGroup.Standalone,0);
                }finally{
                    restoreQuality();
                }
            }finally{
                PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64,apis);
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64,automatic);
                PlayerSettings.enableFrameTimingStats=frameTiming;
            }
        }

        /// <summary>
        /// WebGPU単独(WebGL2への切り替えなし)のPlayerを作ります。圧縮はBrotliで、配信側がContent-Encodingを付けなくても
        /// 読み込めるよう展開のフォールバックを有効にします(Unity Playとローカルの検証用サーバーの両方で動かすため)。
        /// </summary>
        public static string BuildWebGpu(){
            if(EditorUserBuildSettings.activeBuildTarget!=BuildTarget.WebGL){
                throw new InvalidOperationException("ビルド対象がWebGLではありません(現在: "+EditorUserBuildSettings.activeBuildTarget+")。-buildTarget WebGLで起動してください。");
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
                    throw new InvalidOperationException("WebGPU単独の設定を適用できませんでした。");
                }
                PlayerSettings.WebGL.compressionFormat=WebGLCompressionFormat.Brotli;
                PlayerSettings.WebGL.decompressionFallback=true;
                PlayerSettings.WebGL.maximumMemorySize=4096;
                Action restoreQuality=RestrictQuality("WebGL",WebGpuQualityLevel);
                try{
                    BuildingWebGpu=true;
                    try{
                        return Build(WebGpuOutput,WebGpuOutput,BuildTarget.WebGL,BuildTargetGroup.WebGL,WebGpuSizeLimitBytes);
                    }finally{
                        BuildingWebGpu=false;
                    }
                }finally{
                    restoreQuality();
                }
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
            Debug.Log(LogPrefix+target+"のビルドを始めます。出力="+location);
            BuildReport report;
            UsedShaders=CollectUsedShaders();
            s_Stripped.Clear();
            Building=true;
            try{
                report=BuildPipeline.BuildPlayer(new BuildPlayerOptions{
                    scenes=new[]{EarthToMoon2SceneBuilder.ScenePath},locationPathName=location,target=target,targetGroup=group,options=BuildOptions.None
                });
            }finally{
                Building=false;
                UsedShaders=null;
            }
            LogStripped();
            if(report.summary.result!=BuildResult.Succeeded){
                throw new InvalidOperationException(target+"のビルドに失敗しました: "+report.summary.result+" エラー"+report.summary.totalErrors+"件");
            }
            s_Renderers.Clear();
            long total=FolderBytes(folder);
            string json=Describe(report,target,total,sizeLimit);
            File.WriteAllText(Path.Combine(folder,"build-report.json"),json,new UTF8Encoding(false));
            string result=target+"のビルドに成功しました。出力の合計="+Megabytes(total)+"MB";
            if(sizeLimit>0){
                result+=" (上限"+Megabytes(sizeLimit)+"MB)";
                if(total>=sizeLimit){throw new InvalidOperationException(result+"。上限を超えています。内訳は"+folder+"/build-report.jsonを見てください。");}
            }
            return result;
        }

        /// <summary>
        /// EarthToMoon2だけを開き、BRG sidecarを今のビルド対象で照合し直します。sidecarの依存ハッシュ(AssetDatabase.GetAssetDependencyHash)は
        /// ビルド対象で変わるため、Windowsで記録した値のままWebGLでビルドすると「sidecarが古い」として止まります。
        /// 保存ダイアログで止めないよう、未保存のSceneがあれば開かずに中止します。
        /// </summary>
        private static void PrepareScene(){
            for(int i=0;i<SceneManager.sceneCount;i++){
                if(SceneManager.GetSceneAt(i).isDirty){throw new InvalidOperationException("未保存のSceneがあります: "+SceneManager.GetSceneAt(i).path);}
            }
            EditorSceneManager.OpenScene(EarthToMoon2SceneBuilder.ScenePath,OpenSceneMode.Single);
            // 作り直した直後のsidecarはシェーダーの取り込み後にハッシュが確定するため、変更がなくなるまで照合を繰り返します(ガラスの材質で1回では足りなかった)。
            for(int pass=1;;pass++){
                string sidecars=Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
                AssetDatabase.SaveAssets();
                Debug.Log(LogPrefix+"BRG sidecarを照合しました("+pass+"回目): "+sidecars);
                if(sidecars.Contains("changed=False")){break;}
                if(pass>=4){throw new InvalidOperationException("BRG sidecarの照合が4回で落ち着きません: "+sidecars);}
            }
        }

        /// <summary>このビルダーのBuildPlayerの実行中か(EarthToMoon2BuildSsaoSynchronizerとEarthToMoon2BuildShaderStripperが見ます)。</summary>
        internal static bool Building{get;private set;}
        /// <summary>このビルダーのWebGPU版を作っている間か(EarthToMoon2WebGpuSceneDegraderが見ます)。</summary>
        internal static bool BuildingWebGpu{get;private set;}
        /// <summary>EarthToMoon2のSceneから使われるシェーダーの名前(とそのBRG版)。ビルドの間だけ設定します。</summary>
        internal static HashSet<string> UsedShaders{get;private set;}
        private static readonly Dictionary<string,int> s_Stripped=new Dictionary<string,int>();

        /// <summary>
        /// Sceneの依存(材質とコンポーネントが参照するシェーダー。WebGPU版では差し替える月の定義の依存も)から、使うシェーダーの名前を集めます。
        /// BRGのsidecarシェーダーは元のシェーダーのGUIDで名付けられる(Omni/Generated/BRG/&lt;GUID&gt;)ので、それも加えます。
        /// </summary>
        private static HashSet<string> CollectUsedShaders(){
            var names=new HashSet<string>(StringComparer.Ordinal);
            var roots=new List<string>{EarthToMoon2SceneBuilder.ScenePath};
            if(BuildingWebGpu){roots.Add(WebGpuMoonDefinitionPath);}
            foreach(string path in AssetDatabase.GetDependencies(roots.ToArray(),true)){
                var shader=AssetDatabase.LoadAssetAtPath<Shader>(path);
                if(shader==null){continue;}
                names.Add(shader.name);
                names.Add("Omni/Generated/BRG/"+AssetDatabase.AssetPathToGUID(path));
            }
            Debug.Log(LogPrefix+"Sceneが使うシェーダーは"+(names.Count/2)+"個です: "+string.Join(", ",names.Where(name=>!name.StartsWith("Omni/Generated/BRG/",StringComparison.Ordinal))));
            return names;
        }

        internal static void RecordStripped(string shader,int variants){
            s_Stripped.TryGetValue(shader,out int count);
            s_Stripped[shader]=count+variants;
        }

        private static void LogStripped(){
            if(s_Stripped.Count==0){return;}
            Debug.Log(LogPrefix+"Sceneで使わないシェーダー"+s_Stripped.Count+"個の組み合わせ"+s_Stripped.Values.Sum()+"個を外しました: "+
                string.Join(", ",s_Stripped.OrderByDescending(pair=>pair.Value).Select(pair=>pair.Key+"("+pair.Value+")")));
        }

        /// <summary>
        /// SSAOのRenderer featureが持つshaderのcacheを、OmniのRadial対応SSAOシェーダーへ合わせます。Omniはこの同期を描画の直前に行います
        /// (OmniSsaoResourceAdapter)が、バッチモードでは描画が起きないため、ビルドの検査(OmniForwardRenderingPathValidator)で
        /// 「SSAO runtime shader cache is stale」として止まります。全Rendererを読み込んでから同期を明示的に呼びます。
        /// 同期はOmni.Editorの内部の処理なので、名前で呼び、見つからなければ中止します。
        /// </summary>
        internal static void SynchronizeSsao(){
            // 同期したcacheはRendererの読み込み中だけ有効なので、ビルドが終わるまで参照を持ち続けて解放させません。
            s_Renderers.Clear();
            foreach(string guid in AssetDatabase.FindAssets("t:UniversalRendererData")){
                var data=AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(AssetDatabase.GUIDToAssetPath(guid));
                if(data!=null){s_Renderers.Add(data);}
            }
            Type adapter=Type.GetType("Omni.Editor.Build.OmniSsaoResourceAdapter, Omni.Editor");
            FieldInfo dirty=null;MethodInfo synchronize=null;
            if(adapter!=null){
                dirty=adapter.GetField("s_BindingDirty",BindingFlags.Static|BindingFlags.NonPublic);
                synchronize=adapter.GetMethod("SynchronizeInstalledFeatures",BindingFlags.Static|BindingFlags.NonPublic);
            }
            if(dirty==null||synchronize==null){throw new InvalidOperationException("OmniSsaoResourceAdapterの同期処理が見つかりません。Omni側の実装が変わった可能性があります。");}
            dirty.SetValue(null,true);
            synchronize.Invoke(null,null);
            string state="検査の入口なし";
            MethodInfo validate=adapter.GetMethod("TryValidateInstalled",BindingFlags.Static|BindingFlags.NonPublic);
            if(validate!=null){
                var arguments=new object[]{null};
                bool valid=(bool)validate.Invoke(null,arguments);
                state="検査="+valid+" "+arguments[0];
            }
            Debug.Log(LogPrefix+"SSAOのshader cacheを同期しました(Renderer "+s_Renderers.Count+"個を読み込み済み、"+state+")。");
        }
        private static readonly List<ScriptableRendererData> s_Renderers=new List<ScriptableRendererData>();

        /// <summary>
        /// 指定したプラットフォームの品質を1段だけにします(既定をその段にし、ほかの段を外します)。使わない品質のURP資産とシェーダーの組み合わせを
        /// ビルドへ入れないためです。戻り値を呼ぶと元の既定と有効な段へ戻します。
        /// </summary>
        private static Action RestrictQuality(string platform,string levelName){
            int level=Array.IndexOf(QualitySettings.names,levelName);
            if(level<0){throw new InvalidOperationException("品質「"+levelName+"」がありません。");}
            int[] active=QualitySettings.GetActiveQualityLevelsForPlatform(platform);
            int previousDefault=SetPlatformDefaultQuality(platform,level);
            var excluded=new List<int>();
            try{
                foreach(int index in active){
                    if(index==level){continue;}
                    if(!QualitySettings.TryExcludePlatformAt(platform,index,out Exception error)){throw new InvalidOperationException("品質「"+QualitySettings.names[index]+"」を"+platform+"から外せません: "+error);}
                    excluded.Add(index);
                }
            }catch{
                Restore(platform,excluded,previousDefault);
                throw;
            }
            Debug.Log(LogPrefix+platform+"の品質を「"+levelName+"」だけにしました(元の既定: "+QualitySettings.names[previousDefault]+")。");
            return ()=>Restore(platform,excluded,previousDefault);
        }

        private static void Restore(string platform,List<int> excluded,int previousDefault){
            foreach(int index in excluded){
                if(!QualitySettings.TryIncludePlatformAt(platform,index,out Exception error)){Debug.LogError(LogPrefix+"品質「"+QualitySettings.names[index]+"」を"+platform+"へ戻せません: "+error);}
            }
            SetPlatformDefaultQuality(platform,previousDefault);
            AssetDatabase.SaveAssets();
        }

        /// <summary>プラットフォームの既定の品質(QualitySettingsのm_PerPlatformDefaultQuality)を設定し、元の値を返します。</summary>
        private static int SetPlatformDefaultQuality(string platform,int level){
            var settings=AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset");
            if(settings.Length==0){throw new InvalidOperationException("QualitySettingsを読めません。");}
            var serialized=new SerializedObject(settings[0]);
            SerializedProperty defaults=serialized.FindProperty("m_PerPlatformDefaultQuality");
            for(int i=0;i<defaults.arraySize;i++){
                SerializedProperty element=defaults.GetArrayElementAtIndex(i);
                if(element.FindPropertyRelative("first").stringValue!=platform){continue;}
                SerializedProperty value=element.FindPropertyRelative("second");
                int previous=value.intValue;
                value.intValue=level;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                return previous;
            }
            throw new InvalidOperationException(platform+"の既定の品質が見つかりません。");
        }

        /// <summary>出力の合計と、資産ごと(圧縮前のパック後サイズ)と型ごとの大きさの上位をJSONにします。</summary>
        private static string Describe(BuildReport report,BuildTarget target,long total,long limit){
            var bySource=new Dictionary<string,ulong>();
            var byType=new Dictionary<string,ulong>();
            foreach(PackedAssets packed in report.packedAssets){
                foreach(PackedAssetInfo info in packed.contents){
                    string source=info.sourceAssetPath;
                    if(string.IsNullOrEmpty(source)){source="(内蔵)";}
                    bySource.TryGetValue(source,out ulong size);bySource[source]=size+info.packedSize;
                    string type="(不明)";
                    if(info.type!=null){type=info.type.Name;}
                    byType.TryGetValue(type,out ulong typeSize);byType[type]=typeSize+info.packedSize;
                }
            }
            var builder=new StringBuilder();
            builder.Append("{\n  \"target\": \"").Append(target).Append("\",\n");
            builder.Append("  \"outputBytes\": ").Append(total).Append(",\n");
            builder.Append("  \"limitBytes\": ").Append(limit).Append(",\n");
            builder.Append("  \"reportTotalSize\": ").Append(report.summary.totalSize).Append(",\n");
            builder.Append("  \"files\": [\n");
            string outputFolder=report.summary.outputPath;
            if(outputFolder.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)){outputFolder=Path.GetDirectoryName(outputFolder);}
            var files=Directory.GetFiles(outputFolder,"*",SearchOption.AllDirectories)
                .Select(path=>new FileInfo(path)).OrderByDescending(file=>file.Length).Take(15).ToArray();
            AppendRows(builder,files.Select(file=>(file.FullName.Replace('\\','/'),(ulong)file.Length)));
            builder.Append("  ],\n  \"types\": [\n");
            AppendRows(builder,byType.OrderByDescending(pair=>pair.Value).Select(pair=>(pair.Key,pair.Value)));
            builder.Append("  ],\n  \"assets\": [\n");
            AppendRows(builder,bySource.OrderByDescending(pair=>pair.Value).Take(60).Select(pair=>(pair.Key,pair.Value)));
            builder.Append("  ]\n}\n");
            return builder.ToString();
        }

        private static void AppendRows(StringBuilder builder,IEnumerable<(string name,ulong bytes)> rows){
            bool first=true;
            foreach(var row in rows){
                if(!first){builder.Append(",\n");}
                first=false;
                builder.Append("    {\"name\": \"").Append(row.name.Replace("\\","/").Replace("\"","'")).Append("\", \"bytes\": ").Append(row.bytes).Append('}');
            }
            builder.Append('\n');
        }

        private static long FolderBytes(string folder){
            long total=0;
            foreach(string path in Directory.GetFiles(folder,"*",SearchOption.AllDirectories)){
                if(path.EndsWith("build-report.json",StringComparison.Ordinal)){continue;}
                total+=new FileInfo(path).Length;
            }
            return total;
        }

        private static string Megabytes(long bytes){return (bytes/1048576.0).ToString("F1",System.Globalization.CultureInfo.InvariantCulture);}
    }

    /// <summary>
    /// EarthToMoon2PlayerBuilderのビルド中だけ、Omniの描画経路の検査(OmniForwardRenderingPathValidator、callbackOrder -300)の直前に
    /// SSAOのshader cacheを同期し直します。ビルドの途中でRenderer featureが作り直されると、ビルド前に同期したcacheが失われるためです。
    /// </summary>
    internal sealed class EarthToMoon2BuildSsaoSynchronizer:IProcessSceneWithReport{
        public int callbackOrder=>-400;
        public void OnProcessScene(Scene scene,BuildReport report){
            if(report==null||!EarthToMoon2PlayerBuilder.Building){return;}
            EarthToMoon2PlayerBuilder.SynchronizeSsao();
        }
    }

    /// <summary>
    /// EarthToMoon2PlayerBuilderのビルド中だけ、EarthToMoon2のSceneで使わないシェーダーの組み合わせを外します。
    /// プロジェクトのResourcesなどから、TerrainやParticles、SpeedTree、ComplexLit、SimpleLit、TextMeshProのURP Litなどの
    /// Radial版と元のURP版が入り、WebGPU版では圧縮前で約150MBを占めていました。Hidden/で始まる内部用のシェーダー、
    /// Unity内蔵のシェーダー、Sceneが使うシェーダーとそのBRG版、下の一覧は残します。
    /// </summary>
    internal sealed class EarthToMoon2BuildShaderStripper:IPreprocessShaders{
        /// <summary>Sceneの依存には現れないが、実行時に既定の材質や変換で使われうるため残すシェーダー。</summary>
        private static readonly HashSet<string> s_Keep=new HashSet<string>(StringComparer.Ordinal){
            "Universal Render Pipeline/Lit","Universal Render Pipeline/Unlit","Omni/Radial/com.unity.render-pipelines.universal/Shaders/Unlit","Custom/StencilOnly"
        };
        public int callbackOrder=>10000;
        public void OnProcessShader(Shader shader,ShaderSnippetData snippet,IList<ShaderCompilerData> data){
            HashSet<string> used=EarthToMoon2PlayerBuilder.UsedShaders;
            if(!EarthToMoon2PlayerBuilder.Building||used==null||data.Count==0){return;}
            string name=shader.name;
            if(name.StartsWith("Hidden/",StringComparison.Ordinal)||used.Contains(name)||s_Keep.Contains(name)){return;}
            string path=AssetDatabase.GetAssetPath(shader);
            if(!path.StartsWith("Assets/",StringComparison.Ordinal)&&!path.StartsWith("Packages/",StringComparison.Ordinal)){return;}
            EarthToMoon2PlayerBuilder.RecordStripped(name,data.Count);
            data.Clear();
        }
    }

    /// <summary>
    /// EarthToMoon2PlayerBuilderのWebGPU版のビルド中だけ、ビルド用のSceneのコピーで月の定義をWebGPU用(標高2880x1440、アルベド2k)へ差し替えます。
    /// 元のScene資産は変えません。
    /// </summary>
    internal sealed class EarthToMoon2WebGpuSceneDegrader:IProcessSceneWithReport{
        public int callbackOrder=>-500;
        public void OnProcessScene(Scene scene,BuildReport report){
            if(report==null||!EarthToMoon2PlayerBuilder.BuildingWebGpu){return;}
            var definition=AssetDatabase.LoadAssetAtPath<PlanetSurfaceDefinition>(EarthToMoon2PlayerBuilder.WebGpuMoonDefinitionPath);
            if(definition==null){throw new BuildFailedException("WebGPU用の月の定義がありません: "+EarthToMoon2PlayerBuilder.WebGpuMoonDefinitionPath);}
            int swapped=0;
            foreach(GameObject root in scene.GetRootGameObjects()){
                foreach(EarthToMoon2MoonSurface moon in root.GetComponentsInChildren<EarthToMoon2MoonSurface>(true)){
                    var serialized=new SerializedObject(moon);
                    serialized.FindProperty("m_Definition").objectReferenceValue=definition;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                    swapped++;
                }
            }
            if(swapped!=1){throw new BuildFailedException("月の表面が1つではありません("+swapped+"個)。");}
            Debug.Log("[EarthToMoon2ビルド] 月の定義をWebGPU用(標高2880x1440、アルベド2k)へ差し替えました。細部は表面LODの手続き的な詳細が補います。");
        }
    }
}
