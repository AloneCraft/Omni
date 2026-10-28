using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Omni.Editor.Build;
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
    /// SolarSystem の Player を作ります。Windows（D3D12 単独）と WebGPU（単独）の2種類で、EarthToMoonPlayerBuilder と同じ手順です
    /// （描画 API・圧縮・品質をビルドの間だけ変えて戻す、BRG sidecar の照合、Scene で使わないシェーダーの間引き、SSAO の shader cache の同期）。
    /// 共有 Editor のビルド対象を切り替えないよう、Tools/Build-SolarSystemPlayer.ps1 が同期した複製プロジェクトを -buildTarget で開いたバッチモードから呼びます。
    /// 出力は Build/SolarSystem/Windows/SolarSystem.exe と Build/SolarSystem/WebGPU、内訳は build-report.json です。WebGPU 版は 200MB 未満にします。
    /// </summary>
    public static class SolarSystemPlayerBuilder{
        private const string LogPrefix="[SolarSystemビルド] ";
        public const string WindowsOutput="Build/SolarSystem/Windows/SolarSystem.exe";
        public const string WebGpuOutput="Build/SolarSystem/WebGPU";
        /// <summary>null以外なら、WindowsのPlayerをこのexeのパスへ出します(開発用の実測censusが、通常のPlayerを上書きしないために使います)。</summary>
        internal static string WindowsOutputOverride{get;set;}
        public const long WebGpuSizeLimitBytes=200L*1024*1024;
        internal const WebGLCompressionFormat WebGpuCompression=WebGLCompressionFormat.Gzip;
        /// <summary>WebGPU 版の品質（Forward+ の Mobile High）。WebGL の対象には品質レベルが全部（Mobile High と PC High）入り、URP はその和でシェーダーの組み合わせを残すため、ビルドの間だけこの段だけにします。</summary>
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
                string output=WindowsOutputOverride??WindowsOutput;
                try{return Build(output,Path.GetDirectoryName(output),BuildTarget.StandaloneWindows64,BuildTargetGroup.Standalone,0);}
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
            using(var diskRestore=SolarWebGpuSettingsRestore.Capture(Path.GetFullPath(Path.Combine(Application.dataPath,"..")))){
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
                    PlayerSettings.WebGL.compressionFormat=WebGpuCompression;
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
        }

        /// <summary>
        /// Windowsのビルドが Direct3D12 単独であることを、コンパイルへ入る直前に確かめます。適用できていないと、Shaderを dx11 と dx12 の両方でコンパイルして
        /// 時間が倍以上になり、出来たPlayerも D3D11 で動きうるためです。Sceneの準備(sidecarの取り込みなど)の後に確かめるのは、設定の指定から時間が空くためです。
        /// </summary>
        private static void RequireDirect3D12Only(BuildTarget target){
            if(target!=BuildTarget.StandaloneWindows64){return;}
            GraphicsDeviceType[] applied=PlayerSettings.GetGraphicsAPIs(target);
            if(PlayerSettings.GetUseDefaultGraphicsAPIs(target)||applied.Length!=1||applied[0]!=GraphicsDeviceType.Direct3D12){
                throw new InvalidOperationException("Direct3D12単独の設定になっていません。");
            }
        }

        private static string Build(string location,string folder,BuildTarget target,BuildTargetGroup group,long sizeLimit){
            Dictionary<string,byte[]> notices=ReadDistributionNotices();
            PrepareScene();
            if(Directory.Exists(folder)){Directory.Delete(folder,true);}
            Debug.Log(LogPrefix+target+" のビルドを始めます。出力="+location);
            BuildReport report;
            RequireDirect3D12Only(target);
            OmniRadialBuildPreparation.Prepare(new[]{SolarSystemSceneBuilder.ScenePath});
            ConnectSsaoResource();
            Building=true;
            try{
                // デモのカメラは Forward+ の Renderer だけを使うので、ビルドの間だけ Forward の Renderer も Forward+ にする(OmniForwardPlusOnlyBuildScope)。
                using(OmniForwardPlusOnlyBuildScope.Begin(target,new[]{SolarSystemSceneBuilder.ScenePath}))
                using(OmniBuildShaderScope.Begin(CreateShaderRequest(target))){
                    report=BuildPipeline.BuildPlayer(new BuildPlayerOptions{scenes=new[]{SolarSystemSceneBuilder.ScenePath},locationPathName=location,target=target,targetGroup=group,options=BuildOptions.DetailedBuildReport});
                }
            }finally{Building=false;}
            if(report.summary.result!=BuildResult.Succeeded){
                throw new InvalidOperationException(target+" のビルドに失敗しました: "+report.summary.result+" エラー "+report.summary.totalErrors+" 件");
            }
            s_Renderers.Clear();
            // 地表の pack(.otp、月は約 31 MB)は Player に入れない（Windows は StreamingAssets/SolarSurfaces/<天体>、WebGPU はページの隣の SolarSurfaces/<天体> へ、ビルドの後で置く）。
            // 共有projectの他デモのpackも自動コピーされる。配布物だけから除外し、未知・埋込み・hash不一致のpackは成功にしない。
            // StreamingAssets はUnityが一括コピーする。地表packは外部配信なので、埋込みが無いことを確認して配布用のlooseコピーだけを除く。
            foreach(PackedAssets packed in report.packedAssets){
                foreach(PackedAssetInfo info in packed.contents){
                    if(string.Equals(Path.GetExtension(info.sourceAssetPath),".otp",StringComparison.OrdinalIgnoreCase)){
                        throw new InvalidOperationException("Playerデータ本体に外部packが埋め込まれています: "+info.sourceAssetPath);
                    }
                }
            }
            int excluded=SolarBuildPackFilter.ExcludeCopiedPacks(Path.GetFullPath(Path.Combine(Application.dataPath,"..")),folder);
            Debug.Log(LogPrefix+"配布出力から外部packのコピーを除外: "+excluded+"件（元Assetsは変更しません）。");
            string[] packs=Directory.GetFiles(folder,"*.otp",SearchOption.AllDirectories);
            if(packs.Length>0){throw new InvalidOperationException("出力に pack(.otp)が入っています(Player に入れない約束): "+packs[0]+" ほか "+(packs.Length-1)+" 件。複製プロジェクトの Assets/StreamingAssets を空にしてからビルドしてください。");}
            WriteDistributionNotices(folder,notices);
            long total=FolderBytes(folder);
            File.WriteAllText(Path.Combine(folder,"build-report.json"),Describe(report,target,total,sizeLimit),new UTF8Encoding(false));
            string result=target+" のビルドに成功しました。出力の合計="+(total/1048576.0).ToString("F1",System.Globalization.CultureInfo.InvariantCulture)+"MB";
            if(sizeLimit>0&&total>=sizeLimit){throw new InvalidOperationException(result+"。上限（"+sizeLimit/1048576+"MB）を超えています。内訳は "+folder+"/build-report.json。");}
            return result;
        }

        /// <summary>SolarSystem Player の Windows/WebGPU 共通の配布通知を、ビルド開始前に読み取ります。Core の商用条件は変更しません。</summary>
        private static Dictionary<string,byte[]> ReadDistributionNotices(){
            // 複製ビルドは Packaging を同期しない場合があるので、正本を環境変数で明示できます。
            string root=Environment.GetEnvironmentVariable("OMNI_SOLAR_DEMO_LEGAL_ROOT");
            if(string.IsNullOrEmpty(root)){root=Path.GetFullPath(Path.Combine(Application.dataPath,".."));}
            var sources=new Dictionary<string,string>{
                {"DEMO-LICENSE.md","Packaging/DEMO-LICENSE.md"},
                {"CORE-LICENSE.md","LICENSE.md"},
                {"Third-Party Notices.md","Assets/Omni/Core/Documentation/Third-Party Notices.md"},
                {"Third-Party Notices.txt","Assets/Omni/Core/Third-Party Notices.txt"},
                {"NotoSansCJKJP-LICENSE.txt","Assets/Omni/Demos/SolarSystem/Resources/SolarSystem/LICENSE.txt"},
            };
            var result=new Dictionary<string,byte[]>();
            foreach(var item in sources){
                string path=Path.Combine(root,item.Value);
                if(!File.Exists(path)){throw new FileNotFoundException("配布通知の正本がありません。複製ビルドでは OMNI_SOLAR_DEMO_LEGAL_ROOT に正本プロジェクトを指定してください。",path);}
                result.Add(item.Key,File.ReadAllBytes(path));
            }
            return result;
        }

        /// <summary>Player の実行ファイル/ページの隣に NC ライセンスと出典を置き、配布時にも保持します。</summary>
        private static void WriteDistributionNotices(string folder,Dictionary<string,byte[]> notices){
            foreach(var item in notices){File.WriteAllBytes(Path.Combine(folder,item.Key),item.Value);}
        }

        /// <summary>
        /// URP の共有 resource（SSAO）を、Omni の Radial 対応の SSAO shader へ接続します（Omni Manager の「SSAO: Omni Shader を導入」と同じ処理を名前で呼びます）。
        /// SSAO の feature を持つ Renderer（PC High）を使う Radial のカメラは、接続していないと Omni の描画経路の検査が止め、feature を無効にして
        /// ビルドしても Player は SSAO の resource を探して起動に失敗します（URP の Renderer は feature を無効でも Create します）。Scene は SSAO を使いません。
        /// 内部の処理が無ければ中止します。
        /// </summary>
        private static void ConnectSsaoResource(){
            Type adapter=Type.GetType("Omni.Editor.Build.OmniSsaoResourceAdapter, Omni.Editor");
            const BindingFlags flags=BindingFlags.Static|BindingFlags.NonPublic;
            MethodInfo install=adapter?.GetMethod("TryInstall",flags);
            MethodInfo synchronizeLoaded=adapter?.GetMethod("SynchronizeLoadedFeatures",flags);
            MethodInfo synchronizeDirty=adapter?.GetMethod("SynchronizeDirtyFeatures",flags);
            MethodInfo validate=adapter?.GetMethod("TryValidateInstalled",flags);
            if(install==null||synchronizeLoaded==null||synchronizeDirty==null||validate==null){throw new InvalidOperationException("OmniSsaoResourceAdapter の接続処理が見つかりません。");}
            var arguments=new object[]{null};
            if(!(bool)install.Invoke(null,arguments)){
                // 接続の直後は読み込み済みの feature の shader cache が古く、検査が「stale」で返る。同期は描画の直前に行われるが、WebGPU 版（Mobile High）のように
                // スクリプトのコンパイル待ち（プラットフォームのグラフィックス API の変更）の間は同期が止まるので、ここで明示的に揃えてから検査し直す。
                if(!(arguments[0] is string reason)||!reason.Contains("stale")){throw new InvalidOperationException("SSAO の resource を Omni の shader へ接続できません: "+arguments[0]);}
                synchronizeLoaded.Invoke(null,null);
                synchronizeDirty.Invoke(null,null);
                arguments=new object[]{null};
                if(!(bool)validate.Invoke(null,arguments)){throw new InvalidOperationException("SSAO の resource を Omni の shader へ接続できません（cache を揃えた後）: "+arguments[0]);}
            }
            Debug.Log(LogPrefix+"SSAO の resource を Omni の shader へ接続しました。");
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

        /// <summary>残すシェーダーの計算（OmniBuildShaderScope）へ渡す入力です。Scene の依存、対象ビルドの URP 資産、シェーダー自身の宣言から使うシェーダーを集めます。</summary>
        internal static OmniBuildShaderRequest CreateShaderRequest(BuildTarget target){
            // Terrainは置かず実行時にも作らないので、Terrain細部・草のShaderは残さない。理由の無いHidden/と、移行前から手書きで
            // 残していたURP Lit/Unlitなども残さない(EarthToMoonと同じ。理由はEarthToMoonPlayerBuilder.CreateShaderRequest)。
            var request=new OmniBuildShaderRequest{Label="SolarSystemビルド",Target=target,SkipTerrainDetailShadersWhenNoDetails=true,StripUnclassifiedHidden=true};
            request.RuntimeLookupAssemblies=new HashSet<string>(StringComparer.Ordinal){"Omni.SolarSystem.Runtime"};
            request.ScenePaths.Add(SolarSystemSceneBuilder.ScenePath);
            request.ExtraRootAssetPaths.Add(SolarSystemHudFontBuilder.AssetPath);
            return request;
        }

        /// <summary>
        /// SSAO の Renderer feature の shader cache を Omni の Radial 対応 SSAO へ合わせます（バッチモードでは描画が起きず、ビルドの検査で
        /// 「SSAO runtime shader cache is stale」として止まるため）。EarthToMoonPlayerBuilder と同じく内部の同期処理を名前で呼び、無ければ中止します。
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
}
