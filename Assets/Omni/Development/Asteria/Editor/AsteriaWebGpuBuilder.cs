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
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Omni.Asteria.Editor{
    /// <summary>
    /// Asteria の WebGPU（単独）の Player を作ります。CosmicScalePlayerBuilder と同じ手順です（デモどうしはコードを共有しないため複製）:
    /// 描画 API・圧縮・品質・SSAO をビルドの間だけ変えて戻す、BRG sidecar の照合、Scene で使わないシェーダーの間引き、SSAO の shader cache の同期、合計 200 MB の検査。
    /// 共有の Editor のビルド対象を替えないよう、プロジェクトの複製（Tools/Build-AsteriaPlayer.ps1）を -buildTarget WebGL のバッチで開いて呼びます:
    /// -executeMethod Omni.Asteria.Editor.AsteriaWebGpuBuilder.BuildWebGpuCommandLine（-quit は付けない。成功 0、失敗 1 で終了する）。
    /// 容量は -asteriaTier（web・1gb・2gb、または 350mb のような任意値。既定は web = 200 MB）の予算で検査し、超えたら失敗にする（AsteriaQualityBudget）。
    /// ティアはキット（Blender 製の基礎メッシュと基準テクスチャ）の採用範囲も決める（AsteriaKitTierScope）。
    /// 出力は Build/Asteria/WebGPU、分類別の内訳は build-report.json。Windows の Player は AsteriaPlayerBuilder。
    /// </summary>
    public static class AsteriaWebGpuBuilder{
        private const string LogPrefix="[Asteriaビルド] ";
        public const string WebGpuOutput="Build/Asteria/WebGPU";
        /// <summary>ビルド引数: 容量ティア（web・1gb・2gb、または 350mb のような任意値）。</summary>
        public const string TierArgument="-asteriaTier";
        /// <summary>WebGPU 版の品質（Forward+ の Mobile High）。WebGL の対象には品質レベルが全部入り、URP はその和でシェーダーの組み合わせを残すため、ビルドの間だけこの段だけにする。</summary>
        public const string WebGpuQualityLevel="Mobile High";
        private static string ScenePath=>AsteriaSceneBuilder.ScenePath;

        public static void BuildWebGpuCommandLine(){Run(()=>BuildWebGpu(ReadTier(Environment.GetCommandLineArgs())));}

        /// <summary>コマンドラインから容量ティアを読む。引数が無ければ既定（web）。値が読めなければ例外（黙って既定に落とさない）。</summary>
        public static AsteriaQualityBudget ReadTier(string[] arguments){
            for(int i=0;i<arguments.Length;i++){
                if(arguments[i]!=TierArgument){continue;}
                if(i+1>=arguments.Length){throw new ArgumentException(TierArgument+" に値がありません。");}
                return AsteriaQualityBudget.Parse(arguments[i+1]);
            }
            return AsteriaQualityBudget.Parse(AsteriaQualityBudget.DefaultTierId);
        }

        private static void Run(Func<string> build){
            try{Debug.Log(LogPrefix+build());EditorApplication.Exit(0);}
            catch(Exception e){Debug.LogError(LogPrefix+"失敗しました: "+e);EditorApplication.Exit(1);}
        }

        /// <summary>WebGPU 単独、Brotli 圧縮（展開のフォールバックつき）、最大メモリ 4GB でビルドし、設定は元に戻します。容量は tier の予算で検査します。</summary>
        public static string BuildWebGpu(AsteriaQualityBudget tier){
            if(tier==null){throw new ArgumentNullException(nameof(tier));}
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
                // 途中の準備で失敗しても、それまでに変えた分は戻す（null はまだ変えていない）。
                Action restore=null,restoreSsao=null;
                Exception failure=null;
                try{
                    restore=RestrictQuality("WebGL",WebGpuQualityLevel);
                    restoreSsao=DisableSsao(WebGpuQualityLevel);
                    return Build(WebGpuOutput,BuildTarget.WebGL,BuildTargetGroup.WebGL,tier);
                }catch(Exception e){failure=e;throw;}
                finally{RestoreAll(failure,restoreSsao,restore);}
            }finally{
                PlayerSettings.SetGraphicsAPIs(BuildTarget.WebGL,apis);
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL,automatic);
                PlayerSettings.WebGL.compressionFormat=compression;
                PlayerSettings.WebGL.decompressionFallback=fallback;
                PlayerSettings.WebGL.maximumMemorySize=maximumMemory;
                AssetDatabase.SaveAssets();
            }
        }

        /// <summary>ビルドの間に変えた資産を全部戻す。1 つが戻せなくても残りを戻してから、失敗をまとめて投げる（ビルド自身の失敗も一緒に入れる）。</summary>
        private static void RestoreAll(Exception buildFailure,params Action[] restores){
            var failures=new List<Exception>();
            foreach(Action restore in restores){
                if(restore==null){continue;}
                try{restore();}catch(Exception e){failures.Add(e);}
            }
            if(failures.Count==0){return;}
            if(buildFailure!=null){failures.Insert(0,buildFailure);}
            throw new AggregateException("ビルドの間に変えた資産のうち "+failures.Count+" 件を元へ戻せませんでした。",failures);
        }

        private static string Build(string folder,BuildTarget target,BuildTargetGroup group,AsteriaQualityBudget tier){
            PrepareScene();
            if(Directory.Exists(folder)){Directory.Delete(folder,true);}
            Debug.Log(LogPrefix+target+" のビルドを始めます。出力="+folder);
            // Windows のビルダーと同じ順（接続 → Prepare）。複製プロジェクトでは追跡外の Omni 生成物が未接続から始まり、接続しないと描画経路の検査（SSAO）で止まる。
            AsteriaPlayerBuilder.ConnectSsao();
            OmniRadialBuildPreparation.Prepare(new[]{ScenePath});
            BuildReport report;
            Building=true;
            try{
                // カメラは Forward+ の Renderer だけを使うので、ビルドの間だけ Forward の Renderer も Forward+ にして、Lit 系の Forward 用の組合せを入れない。
                using(OmniForwardPlusOnlyBuildScope.Begin(target,new[]{ScenePath}))
                using(OmniBuildShaderScope.Begin(CreateShaderRequest(target)))
                using(AsteriaKitTierScope.Begin(tier))
                using(AsteriaContent.Begin(folder)){
                    report=BuildPipeline.BuildPlayer(new BuildPlayerOptions{scenes=new[]{ScenePath},locationPathName=folder,target=target,targetGroup=group,options=BuildOptions.None});
                }
            }finally{Building=false;}
            if(report.summary.result==BuildResult.Unknown){
                throw new InvalidOperationException(target+" のビルドが始まりませんでした（ドメインの再読み込みの待ちの可能性）。同じ複製をもう一度ビルドしてください。");
            }
            if(report.summary.result!=BuildResult.Succeeded){
                throw new InvalidOperationException(target+" のビルドに失敗しました: "+report.summary.result+" エラー "+report.summary.totalErrors+" 件");
            }
            s_Renderers.Clear();
            long total=FolderBytes(folder);
            File.WriteAllText(Path.Combine(folder,"build-report.json"),Describe(report,target,total,tier),new UTF8Encoding(false));
            string result=target+" のビルドに成功しました（ティア "+tier.Id+"）。出力の合計="+(total/1048576.0).ToString("F1",System.Globalization.CultureInfo.InvariantCulture)+"MB";
            if(AsteriaBuildReport.IsOverTarget(total,tier)){Debug.LogWarning(LogPrefix+result+"。目標（"+tier.TargetBytes/1048576+"MB）を超えています。内訳は "+folder+"/build-report.json。");}
            AsteriaBuildReport.PagesCheck pages=AsteriaBuildReport.EvaluatePages(OutputFiles(folder),tier);
            var invariant=System.Globalization.CultureInfo.InvariantCulture;
            string pagesText="Pages の検査: 合計 "+(pages.TotalBytes/1048576.0).ToString("F1",invariant)+"MB（リポジトリ予算 1 GB の "+(pages.RepositoryRatio*100).ToString("F1",invariant)+"%）、最大のファイル "+Path.GetFileName(pages.LargestName)+" "+(pages.LargestBytes/1048576.0).ToString("F1",invariant)+"MB（上限 100 MB 未満）";
            if(pages.Applies&&pages.FileWarning&&pages.FileOk){Debug.LogWarning(LogPrefix+pagesText+"。上限の 8 割を超えています。分割を検討してください。");}
            if(pages.Violated){throw new InvalidOperationException(result+"。"+pagesText+" を満たしません（ティア "+tier.Id+" は GitHub Pages へ公開するティアです）。内訳は "+folder+"/build-report.json。");}
            if(AsteriaBuildReport.IsOverLimit(total,tier)){throw new InvalidOperationException(result+"。上限（"+tier.LimitBytes/1048576+"MB）を超えています。内訳は "+folder+"/build-report.json。");}
            return result;
        }

        /// <summary>ビルドする Scene だけを開き、BRG sidecar を今のビルド対象で照合し直す（依存ハッシュはビルド対象で変わる）。変更がなくなるまで繰り返す。未保存の Scene があれば中止。</summary>
        private static void PrepareScene(){
            for(int i=0;i<SceneManager.sceneCount;i++){
                if(SceneManager.GetSceneAt(i).isDirty){throw new InvalidOperationException("未保存の Scene があります: "+SceneManager.GetSceneAt(i).path);}
            }
            EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);
            RequireWorldTable();
            for(int pass=1;;pass++){
                string sidecars=Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
                AssetDatabase.SaveAssets();
                Debug.Log(LogPrefix+"BRG sidecar を照合しました（"+pass+" 回目）: "+sidecars);
                if(sidecars.Contains("changed=False")){break;}
                if(pass>=4){throw new InvalidOperationException("BRG sidecar の照合が 4 回で落ち着きません: "+sidecars);}
            }
        }

        /// <summary>
        /// 開いた Scene の AsteriaShading が寸法表（AsteriaWorld.json）を参照していること、その参照が Scene の依存に入っていることを確かめる。
        /// 空のままビルドすると Player は起動時に例外を出し続けるので（2026-10-18 に web ティアのビルドで起きた。使用資産の一覧から AsteriaWorld.json が欠けていた）、ビルドの前に止める。
        /// </summary>
        internal static void RequireWorldTable(){
            AsteriaShading shading=UnityEngine.Object.FindAnyObjectByType<AsteriaShading>();
            if(shading==null){throw new InvalidOperationException("開いた Scene に AsteriaShading がありません: "+ScenePath);}
            UnityEngine.Object world=new SerializedObject(shading).FindProperty("m_World").objectReferenceValue;
            string worldPath=world!=null?AssetDatabase.GetAssetPath(world):null;
            bool inDependencies=!string.IsNullOrEmpty(worldPath)&&Array.IndexOf(AssetDatabase.GetDependencies(ScenePath,true),worldPath)>=0;
            Debug.Log(LogPrefix+"寸法表の参照: "+(world!=null?worldPath:"（空）")+" / Scene の依存に含まれる="+inDependencies);
            if(world==null){throw new InvalidOperationException("AsteriaShading.m_World（寸法表）が空です。Scene を開き直すか、AsteriaSceneBuilder を実行してください: "+ScenePath);}
            if(!inDependencies){throw new InvalidOperationException("寸法表 "+worldPath+" が Scene の依存に入っていません（Player に含まれません）。Scene の取り込みを確かめてください: "+ScenePath);}
        }

        internal static bool Building{get;private set;}

        /// <summary>残すシェーダーの計算（OmniBuildShaderScope）へ渡す入力。Scene の依存、対象ビルドの URP 資産、シェーダー自身の宣言から使うシェーダーを集める。</summary>
        private static OmniBuildShaderRequest CreateShaderRequest(BuildTarget target){
            // Terrain は置かず実行時にも作らないので、Terrain 細部・草のシェーダーは残さない。理由の無い Hidden/ と、手書きで残していた URP Lit/Unlit なども残さない。
            var request=new OmniBuildShaderRequest{Label="Asteria WebGPU",Target=target,SkipTerrainDetailShadersWhenNoDetails=true,StripUnclassifiedHidden=true};
            request.ScenePaths.Add(ScenePath);
            return request;
        }

        /// <summary>SSAO の Renderer feature の shader cache を Omni の Radial 対応 SSAO へ合わせる（バッチモードでは描画が起きず、ビルドの検査で「SSAO runtime shader cache is stale」になるため）。</summary>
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

        private const string SsaoFeatureTypeName="ScreenSpaceAmbientOcclusion";

        /// <summary>
        /// WebGPU 版の品質（Mobile High）の Renderer の SSAO を、ビルドの間だけ無効にして保存し、戻す Action を返す。
        /// Asteria の不透明な物は自前のシェーダーで SSAO を読まない。Mobile High の SSAO は AfterOpaque（描画した色へそのまま掛ける）なので、Radial の圧縮した深度から作る
        /// 誤った遮蔽が画面全体の粒状ノイズになる（CosmicScale の WebGPU 版で確かめた: bb32ee6b）。既知の副作用: Player の起動で「Couldn't find the required resources for
        /// the ScreenSpaceAmbientOcclusion render feature」が数回出る（描画への影響なし）。
        /// </summary>
        private static Action DisableSsao(string levelName){
            int level=Array.IndexOf(QualitySettings.names,levelName);
            var asset=level<0?null:QualitySettings.GetRenderPipelineAssetAt(level) as UniversalRenderPipelineAsset;
            if(asset==null){throw new InvalidOperationException("品質「"+levelName+"」の URP の資産がありません。");}
            SerializedProperty list=new SerializedObject(asset).FindProperty("m_RendererDataList");
            var renderers=new List<ScriptableRendererData>();
            for(int i=0;i<list.arraySize;i++){
                var data=list.GetArrayElementAtIndex(i).objectReferenceValue as ScriptableRendererData;
                if(data!=null){renderers.Add(data);}
            }
            // 戻せない Renderer（資産でないもの）があれば、何も変えないうちに止める。
            var paths=new List<string>();
            foreach(ScriptableRendererData data in renderers){
                string path=AssetDatabase.GetAssetPath(data);
                if(string.IsNullOrEmpty(path)){throw new InvalidOperationException("Renderer「"+data.name+"」は資産でないので、SSAO を無効にすると戻せません。");}
                paths.Add(path);
            }
            var changed=new List<(string path,int index)>();
            for(int r=0;r<renderers.Count;r++){
                ScriptableRendererData data=renderers[r];
                for(int i=0;i<data.rendererFeatures.Count;i++){
                    ScriptableRendererFeature feature=data.rendererFeatures[i];
                    if(feature==null||!feature.isActive||feature.GetType().Name!=SsaoFeatureTypeName){continue;}
                    feature.SetActive(false);
                    EditorUtility.SetDirty(feature);EditorUtility.SetDirty(data);
                    changed.Add((paths[r],i));
                }
            }
            AssetDatabase.SaveAssets();
            return ()=>RestoreSsao(changed);
        }

        /// <summary>覚えた SSAO を全部有効へ戻してから、戻せなかったものをまとめて投げる。</summary>
        private static void RestoreSsao(List<(string path,int index)> changed){
            var missing=new List<string>();
            foreach((string path,int index) in changed){
                var data=AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(path);
                ScriptableRendererFeature feature=data!=null&&index<data.rendererFeatures.Count?data.rendererFeatures[index]:null;
                if(feature==null||feature.GetType().Name!=SsaoFeatureTypeName){missing.Add(path+" の "+index+" 番目");continue;}
                feature.SetActive(true);
                EditorUtility.SetDirty(feature);EditorUtility.SetDirty(data);
            }
            AssetDatabase.SaveAssets();
            if(missing.Count>0){
                string message="SSAO を有効へ戻せません（読めない feature: "+string.Join(", ",missing)+"）。";
                Debug.LogError(LogPrefix+message);
                throw new InvalidOperationException(message);
            }
        }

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
            }catch{RestoreQuality(platform,excluded,previousDefault);throw;}
            return ()=>RestoreQuality(platform,excluded,previousDefault);
        }

        private static void RestoreQuality(string platform,List<int> excluded,int previousDefault){
            foreach(int index in excluded){
                if(!QualitySettings.TryIncludePlatformAt(platform,index,out Exception error)){Debug.LogError(LogPrefix+"品質「"+QualitySettings.names[index]+"」を "+platform+" へ戻せません: "+error);}
            }
            SetPlatformDefaultQuality(platform,previousDefault);
            AssetDatabase.SaveAssets();
        }

        private static int SetPlatformDefaultQuality(string platform,int level){
            UnityEngine.Object settings=QualitySettings.GetQualitySettings();
            if(settings==null){throw new InvalidOperationException("QualitySettings を読めません。");}
            var serialized=new SerializedObject(settings);
            SerializedProperty defaults=serialized.FindProperty("m_PerPlatformDefaultQuality");
            if(defaults==null||!defaults.isArray){throw new InvalidOperationException("QualitySettings に m_PerPlatformDefaultQuality がありません。");}
            var keys=new List<string>();
            for(int i=0;i<defaults.arraySize;i++){
                SerializedProperty element=defaults.GetArrayElementAtIndex(i);
                string key=element.FindPropertyRelative("first")?.stringValue;
                keys.Add(key??"<null>");
                if(key!=platform){continue;}
                SerializedProperty value=element.FindPropertyRelative("second");
                int previous=value.intValue;value.intValue=level;serialized.ApplyModifiedPropertiesWithoutUndo();
                return previous;
            }
            throw new InvalidOperationException(platform+" の既定の品質が見つかりません（ある項目: "+string.Join(", ",keys)+"）。");
        }

        private static string Describe(BuildReport report,BuildTarget target,long total,AsteriaQualityBudget tier){
            var packed=new List<(string source,string typeName,ulong bytes)>();
            foreach(PackedAssets packedAssets in report.packedAssets){
                foreach(PackedAssetInfo info in packedAssets.contents){
                    string source=string.IsNullOrEmpty(info.sourceAssetPath)?"(内蔵)":info.sourceAssetPath;
                    packed.Add((source,info.type!=null?info.type.Name:"(不明)",info.packedSize));
                }
            }
            return AsteriaBuildReport.Describe(target.ToString(),total,tier,packed,OutputFiles(report.summary.outputPath),AsteriaKitImport.Folder+"/");
        }

        /// <summary>出力フォルダの実ファイル（IL2CPP のシンボルの控え（出荷しない）と build-report.json は数えない）。</summary>
        private static IEnumerable<(string name,long bytes)> OutputFiles(string folder){
            foreach(string path in Directory.GetFiles(folder,"*",SearchOption.AllDirectories)){
                if(path.EndsWith("build-report.json",StringComparison.Ordinal)||path.Contains("_BackUpThisFolder_ButDontShipItWithYourGame")){continue;}
                yield return (path,new FileInfo(path).Length);
            }
        }

        /// <summary>出力の合計（バイト）。IL2CPP のシンボルの控え（出荷しない）と build-report.json は数えない。</summary>
        private static long FolderBytes(string folder){
            long total=0;
            foreach((string name,long bytes) in OutputFiles(folder)){total+=bytes;}
            return total;
        }
    }

    /// <summary>AsteriaWebGpuBuilder のビルド中だけ、Omni の描画経路の検査（callbackOrder −300）の直前に SSAO の shader cache を同期し直す。</summary>
    internal sealed class AsteriaWebBuildSsaoSynchronizer:IProcessSceneWithReport{
        public int callbackOrder=>-400;
        public void OnProcessScene(Scene scene,BuildReport report){
            if(report==null||!AsteriaWebGpuBuilder.Building){return;}
            AsteriaWebGpuBuilder.SynchronizeSsao();
        }
    }
}
