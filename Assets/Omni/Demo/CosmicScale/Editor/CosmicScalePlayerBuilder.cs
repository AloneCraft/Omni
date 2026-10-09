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

namespace Omni.CosmicScale.Editor{
    /// <summary>
    /// CosmicScale の Windows（D3D12 単独）と WebGPU（単独）の Player を作ります。SolarSystemPlayerBuilder と同じ手順です（デモどうしはコードを共有しないため複製）:
    /// 描画 API と品質をビルドの間だけ変えて戻す、BRG sidecar の照合、Scene で使わないシェーダーの間引き、SSAO の shader cache の同期。
    /// 隔離した検証用 Editor の自動化コマンド build-windows（Windows がビルド対象）、build-webgpu（WebGL がビルド対象）から呼びます。
    /// 出力は Build/CosmicScale/Windows/CosmicScale.exe と Build/CosmicScale/WebGPU、内訳は build-report.json。WebGPU 版は 200MB 未満にします。
    /// 受入は出力した exe を -cosmic-acceptance で起動します（CosmicScalePlayerAcceptance）。
    /// </summary>
    public static class CosmicScalePlayerBuilder{
        private const string LogPrefix="[CosmicScaleビルド] ";
        public const string WindowsOutput="Build/CosmicScale/Windows/CosmicScale.exe";
        /// <summary>null以外なら、WindowsのPlayerをこのexeのパスへ出します(開発用の実測censusが、通常のPlayerを上書きしないために使います)。</summary>
        internal static string WindowsOutputOverride{get;set;}
        /// <summary>null以外なら、WebGPU の Player をこのフォルダーへ出します（CosmicHierarchyPlayerBuilder）。</summary>
        internal static string WebGpuOutputOverride{get;set;}
        /// <summary>null以外なら、この Scene をビルドします（同じデモの 2 つ目の Scene、CosmicHierarchyPlayerBuilder）。</summary>
        internal static string ScenePathOverride{get;set;}
        private static string ScenePath=>ScenePathOverride??CosmicScaleSceneBuilder.ScenePath;
        /// <summary>Windows 版の品質（PC High、Forward+）。他の品質の URP 資産のシェーダーの組み合わせを入れないため、ビルドの間だけこの段だけにします。</summary>
        public const string WindowsQualityLevel="PC High";
        public const string WebGpuOutput="Build/CosmicScale/WebGPU";
        public const long WebGpuSizeLimitBytes=200L*1024*1024;
        /// <summary>WebGPU 版の品質（Forward+ の Mobile High）。WebGL の対象には品質レベルが全部入り、URP はその和でシェーダーの組み合わせを残すため、ビルドの間だけこの段だけにします。</summary>
        public const string WebGpuQualityLevel="Mobile High";

        public static void BuildWindowsCommandLine(){Run(BuildWindows);}
        public static void BuildWebGpuCommandLine(){Run(BuildWebGpu);}

        /// <summary>WebGPU 単独、Brotli 圧縮、最大メモリ 4GB でビルドし、設定は元に戻します。Web 版は英語だけ（フォントを同梱しない、CosmicFonts）。</summary>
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
                // 途中の準備で失敗しても、それまでに変えた分は戻します（null はまだ変えていない）。
                Action restore=null,restoreSsao=null,restoreMaps=null;
                Exception failure=null;
                try{
                    restore=RestrictQuality("WebGL",WebGpuQualityLevel);
                    restoreSsao=DisableSsao(WebGpuQualityLevel);
                    restoreMaps=StripGasGiantMaps();
                    string output=WebGpuOutputOverride??WebGpuOutput;
                    s_ExcludeGuides=true;
                    return Build(output,output,BuildTarget.WebGL,BuildTargetGroup.WebGL,WebGpuSizeLimitBytes);
                }catch(Exception e){failure=e;throw;}
                finally{s_ExcludeGuides=false;RestoreAll(failure,restoreMaps,restoreSsao,restore);}
            }finally{
                PlayerSettings.SetGraphicsAPIs(BuildTarget.WebGL,apis);
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL,automatic);
                PlayerSettings.WebGL.compressionFormat=compression;
                PlayerSettings.WebGL.decompressionFallback=fallback;
                PlayerSettings.WebGL.maximumMemorySize=maximumMemory;
                AssetDatabase.SaveAssets();
            }
        }

        /// <summary>
        /// ビルドの間だけ変えた資産を全部戻します。1つが戻せなくても残りを戻してから、失敗をまとめて投げます（Run を経て終了コード 1）。
        /// finally から投げると元の例外が消えるので、ビルド自身の失敗（<paramref name="buildFailure"/>）も一緒に入れます。
        /// </summary>
        internal static void RestoreAll(Exception buildFailure,params Action[] restores){
            var failures=new List<Exception>();
            foreach(Action restore in restores){
                if(restore==null){continue;}
                try{restore();}catch(Exception e){failures.Add(e);}
            }
            if(failures.Count==0){return;}
            string message="ビルドの間に変えた資産のうち "+failures.Count+" 件を元へ戻せませんでした。";
            if(buildFailure!=null){failures.Insert(0,buildFailure);}
            throw new AggregateException(message,failures);
        }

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
                // 戻した設定もファイルへ書きます（品質を戻すときの保存は API を戻す前に走るので、ビルド中の一時的な API の設定が
                // ProjectSettings.asset に残っていた）。
                AssetDatabase.SaveAssets();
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
            PrepareScene();
            if(Directory.Exists(folder)){Directory.Delete(folder,true);}
            Debug.Log(LogPrefix+target+" のビルドを始めます。出力="+location);
            BuildReport report;
            RequireDirect3D12Only(target);
            OmniRadialBuildPreparation.Prepare(new[]{ScenePath});
            Building=true;
            try{
                // デモのカメラは Forward+ の Renderer だけを使うので、ビルドの間だけ Forward の Renderer も Forward+ にする(OmniForwardPlusOnlyBuildScope)。
                using(OmniForwardPlusOnlyBuildScope.Begin(target,new[]{ScenePath}))
                using(OmniBuildShaderScope.Begin(CreateShaderRequest(target)))
                using(IncludeGuideLibrary()){
                    report=BuildPipeline.BuildPlayer(new BuildPlayerOptions{scenes=new[]{ScenePath},locationPathName=location,target=target,targetGroup=group,options=BuildOptions.None});
                }
            }finally{Building=false;}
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
        /// ビルドする Scene だけを開き、BRG sidecar を今のビルド対象で照合し直します（依存ハッシュはビルド対象で変わる）。変更がなくなるまで繰り返します。
        /// 保存ダイアログで止めないよう、未保存の Scene があれば中止します。
        /// </summary>
        private static void PrepareScene(){
            for(int i=0;i<SceneManager.sceneCount;i++){
                if(SceneManager.GetSceneAt(i).isDirty){throw new InvalidOperationException("未保存の Scene があります: "+SceneManager.GetSceneAt(i).path);}
            }
            EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);
            for(int pass=1;;pass++){
                string sidecars=Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
                AssetDatabase.SaveAssets();
                Debug.Log(LogPrefix+"BRG sidecar を照合しました（"+pass+" 回目）: "+sidecars);
                if(sidecars.Contains("changed=False")){break;}
                if(pass>=4){throw new InvalidOperationException("BRG sidecar の照合が 4 回で落ち着きません: "+sidecars);}
            }
        }

        internal static bool Building{get;private set;}

        /// <summary>
        /// 開発用の画像のガイドの一覧（CosmicGuideLibrary）があれば、ビルドの間だけ PlayerSettings の preloadedAssets に加えて Player に含めます
        /// （Resources に置くと、ガイドを使わない CosmicHierarchy の Player にも入った）。終わったら元の一覧へ戻します。配布物では資産が無いので何もしません。
        /// WebGPU のビルドは入れません（2026-10-08 のユーザーの判断: 実写の細部より容量を優先し、星雲は手続きのガイドで描く。約 39 MB）。
        /// </summary>
        private static bool s_ExcludeGuides;

        private static IDisposable IncludeGuideLibrary(){
            if(s_ExcludeGuides){return PreloadedAssetsRestore.None;}
            var library=AssetDatabase.LoadAssetAtPath<CosmicGuideLibrary>(CosmicGuideLibrary.EditorPath);
            if(library==null){return PreloadedAssetsRestore.None;}
            return IncludeInPreloadedAssets(library,PlayerSettings.GetPreloadedAssets,PlayerSettings.SetPreloadedAssets);
        }

        /// <summary>
        /// <paramref name="asset"/> を preloadedAssets（<paramref name="get"/>／<paramref name="set"/>）の最後に加え、Dispose で元の一覧へ戻します。
        /// 既に入っていれば何もしません。元の一覧は資産のパスとファイル内の ID で覚え、戻すときに読み直します（掴んだ参照で戻す作りは、
        /// ビルドの間に資産が読み直されて参照が偽の null になると、その要素を黙って空で書き戻していた）。資産でない要素があれば、何も変えずに止めます。
        /// </summary>
        internal static IDisposable IncludeInPreloadedAssets(UnityEngine.Object asset,Func<UnityEngine.Object[]> get,Action<UnityEngine.Object[]> set){
            UnityEngine.Object[] previous=get()??Array.Empty<UnityEngine.Object>();
            if(Array.IndexOf(previous,asset)>=0){return PreloadedAssetsRestore.None;}
            var remembered=new List<PreloadedEntry>();
            foreach(UnityEngine.Object item in previous){remembered.Add(PreloadedEntry.Capture(item));}
            var assets=new List<UnityEngine.Object>(previous){asset};
            set(assets.ToArray());
            return new PreloadedAssetsRestore(remembered,set);
        }

        /// <summary>preloadedAssets の 1 要素（資産のパスとファイル内の ID）。元から空の欄は空のまま戻します。</summary>
        private readonly struct PreloadedEntry{
            private PreloadedEntry(string path,long localId,string label){this.Path=path;this.LocalId=localId;this.Label=label;}
            internal readonly string Path;
            internal readonly long LocalId;
            internal readonly string Label;
            internal bool IsEmpty=>this.Path==null;

            internal static PreloadedEntry Capture(UnityEngine.Object item){
                if(item==null){return new PreloadedEntry(null,0,"<none>");}
                if(!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(item,out string guid,out long localId)||string.IsNullOrEmpty(AssetDatabase.GUIDToAssetPath(guid))){
                    throw new InvalidOperationException("preloadedAssets の「"+item.name+"」は資産でないので、一覧を変えると戻せません。");
                }
                return new PreloadedEntry(AssetDatabase.GUIDToAssetPath(guid),localId,item.name);
            }

            internal UnityEngine.Object Load(){
                foreach(UnityEngine.Object candidate in AssetDatabase.LoadAllAssetsAtPath(this.Path)){
                    if(candidate!=null&&AssetDatabase.TryGetGUIDAndLocalFileIdentifier(candidate,out string _,out long id)&&id==this.LocalId){return candidate;}
                }
                return null;
            }
        }

        private sealed class PreloadedAssetsRestore:IDisposable{
            internal static readonly IDisposable None=new PreloadedAssetsRestore(null,null);
            private List<PreloadedEntry> m_Previous;
            private readonly Action<UnityEngine.Object[]> m_Set;
            public PreloadedAssetsRestore(List<PreloadedEntry> previous,Action<UnityEngine.Object[]> set){this.m_Previous=previous;this.m_Set=set;}

            /// <summary>元の一覧を読み直して書き戻します。読めない要素があれば、読めた分で書き戻してから LogError と例外にします。</summary>
            public void Dispose(){
                if(this.m_Previous==null){return;}
                List<PreloadedEntry> previous=this.m_Previous;
                this.m_Previous=null;
                var restored=new List<UnityEngine.Object>();
                var missing=new List<string>();
                foreach(PreloadedEntry entry in previous){
                    if(entry.IsEmpty){restored.Add(null);continue;}
                    UnityEngine.Object item=entry.Load();
                    if(item==null){missing.Add(entry.Path+"（"+entry.Label+"）");continue;}
                    restored.Add(item);
                }
                this.m_Set(restored.ToArray());
                if(missing.Count>0){
                    string message="preloadedAssets を元へ戻せません（読めない資産: "+string.Join(", ",missing)+"）。読めた分だけで一覧を書き戻しました。";
                    Debug.LogError(LogPrefix+message);
                    throw new InvalidOperationException(message);
                }
            }
        }

        /// <summary>残すシェーダーの計算（OmniBuildShaderScope）へ渡す入力です。Scene の依存、対象ビルドの URP 資産、シェーダー自身の宣言から使うシェーダーを集めます。</summary>
        private static OmniBuildShaderRequest CreateShaderRequest(BuildTarget target){
            // Terrainは置かず実行時にも作らないので、Terrain細部・草のShaderは残さない。理由の無いHidden/と、移行前から手書きで
            // 残していたURP Lit/Unlitなども残さない(SolarSystem・EarthToMoonと同じ)。
            var request=new OmniBuildShaderRequest{Label="CosmicScaleビルド",Target=target,SkipTerrainDetailShadersWhenNoDetails=true,StripUnclassifiedHidden=true};
            request.ScenePaths.Add(ScenePath);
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

        /// <summary>
        /// ガス惑星の NASA の画像（<see cref="CosmicGasGiantMapSet"/>）の参照を外します（WebGPU のビルドは手続きで描き、大きな画像を入れない。
        /// 2026-10-08 のユーザーの指示）。返り値の Action で元へ戻す（ビルドの後に必ず呼ぶ）。資産が無ければ何もしない。
        /// 元の値は資産のパスで覚え、戻すときに読み直します（掴んだ参照で戻す作りは、ビルドの間に資産が読み直されて参照が偽の null になると、
        /// 黙って戻さなかった）。参照が空なら、前回の戻し損ねを固定しないよう Scene Builder の既定の画像を元の値にします。
        /// </summary>
        internal static Action StripGasGiantMaps(string path=null){
            path=path??CosmicGasGiantMapBuilder.SetPath;
            var set=AssetDatabase.LoadAssetAtPath<CosmicGasGiantMapSet>(path);
            if(set==null){return ()=>{};}
            string jupiter=OriginalMapPath(path,"Jupiter",set.Jupiter,CosmicGasGiantMapBuilder.JupiterPath);
            string neptune=OriginalMapPath(path,"Neptune",set.Neptune,CosmicGasGiantMapBuilder.NeptunePath);
            set.Jupiter=null;set.Neptune=null;
            EditorUtility.SetDirty(set);AssetDatabase.SaveAssets();
            return ()=>RestoreGasGiantMaps(path,jupiter,neptune);
        }

        /// <summary>戻す画像の資産パス。null は「画像なし」に戻す（既定の画像も無い環境: SolarSystem の画像を含まない配布物）。</summary>
        private static string OriginalMapPath(string setPath,string slot,Texture2D current,string defaultPath){
            if(current!=null){
                // 戻すときはパスから読み直すので、同じ画像が返るパスでなければ（資産でない、同じファイルの別の画像が先に返る）何も変えずに止めます。
                string path=AssetDatabase.GetAssetPath(current);
                if(string.IsNullOrEmpty(path)||AssetDatabase.LoadAssetAtPath<Texture2D>(path)!=current){
                    throw new InvalidOperationException(setPath+" の "+slot+" は資産パスから読み直せない画像（"+current.name+"）を参照しているので、外すと戻せません。");
                }
                return path;
            }
            if(AssetDatabase.LoadAssetAtPath<Texture2D>(defaultPath)==null){
                Debug.LogWarning(LogPrefix+setPath+" の "+slot+" の参照が空で、既定の画像（"+defaultPath+"）も無いので、画像なしのまま戻します。");
                return null;
            }
            Debug.LogWarning(LogPrefix+setPath+" の "+slot+" の参照が空でした（前回のビルドの戻し損ねの可能性）。ビルドの後は既定の画像（"+defaultPath+"）へ戻します。");
            return defaultPath;
        }

        private static void RestoreGasGiantMaps(string setPath,string jupiterPath,string neptunePath){
            var set=AssetDatabase.LoadAssetAtPath<CosmicGasGiantMapSet>(setPath);
            Texture2D jupiter=jupiterPath==null?null:AssetDatabase.LoadAssetAtPath<Texture2D>(jupiterPath);
            Texture2D neptune=neptunePath==null?null:AssetDatabase.LoadAssetAtPath<Texture2D>(neptunePath);
            var missing=new List<string>();
            if(set==null){missing.Add(setPath);}
            if(jupiterPath!=null&&jupiter==null){missing.Add(jupiterPath);}
            if(neptunePath!=null&&neptune==null){missing.Add(neptunePath);}
            if(missing.Count>0){
                string message="ガス惑星の画像の参照を戻せません（読めない資産: "+string.Join(", ",missing)+"）。";
                Debug.LogError(LogPrefix+message);
                throw new InvalidOperationException(message);
            }
            set.Jupiter=jupiter;set.Neptune=neptune;
            EditorUtility.SetDirty(set);AssetDatabase.SaveAssets();
        }

        /// <summary>
        /// WebGPU 版の品質（Mobile High）の Renderer の SSAO を、ビルドの間だけ無効にします（終わったら元へ戻して保存します）。
        /// このデモの不透明な天体は自前のシェーダーで SSAO を読みません。Mobile High の SSAO は AfterOpaque（描画した色へそのまま掛ける）なので、
        /// Radial の圧縮した深度から作る誤った遮蔽が、画面全体の粒状のノイズ（月とボールの重なる所で目立つ）になります（Windows の PC High は
        /// 照明の中だけに掛かるので出ない。Editor で WebGPU 版の設定にすると同じノイズが出ることを確かめた: 自動化 ssao:web）。
        /// 既知の副作用: 無効にすると URP が SSAO の資源を Player から外す一方、feature 自身の OnEnable が Create() を呼んで資源を探すので、
        /// Player の起動で「Couldn't find the required resources for the ScreenSpaceAmbientOcclusion render feature」が 6 回出る（描画への影響なし）。
        /// 一覧から外しても、資産ファイルに残る feature の OnEnable で同じエラーが出るので消えない（2026-10-08 に確かめた）。
        /// </summary>
        private static Action DisableSsao(string levelName){
            int level=Array.IndexOf(QualitySettings.names,levelName);
            var asset=level<0?null:QualitySettings.GetRenderPipelineAssetAt(level) as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
            if(asset==null){throw new InvalidOperationException("品質「"+levelName+"」の URP の資産がありません。");}
            SerializedProperty list=new SerializedObject(asset).FindProperty("m_RendererDataList");
            var renderers=new List<UnityEngine.Rendering.Universal.ScriptableRendererData>();
            for(int i=0;i<list.arraySize;i++){
                var data=list.GetArrayElementAtIndex(i).objectReferenceValue as UnityEngine.Rendering.Universal.ScriptableRendererData;
                if(data!=null){renderers.Add(data);}
            }
            return DisableSsao(renderers);
        }

        private const string SsaoFeatureTypeName="ScreenSpaceAmbientOcclusion";

        /// <summary>
        /// 渡した Renderer の有効な SSAO を無効にして保存し、戻す Action を返します。無効にした feature は（Renderer の資産パス、一覧の位置）で覚え、
        /// 戻すときに読み直します（掴んだ feature で戻す作りは、Renderer が読み直されて feature が偽の null になると、黙って飛ばしていた）。
        /// </summary>
        internal static Action DisableSsao(IReadOnlyList<UnityEngine.Rendering.Universal.ScriptableRendererData> renderers){
            // 戻せない Renderer（資産でないもの）があれば、何も変えないうちに止めます。
            var paths=new List<string>();
            foreach(UnityEngine.Rendering.Universal.ScriptableRendererData data in renderers){
                string path=AssetDatabase.GetAssetPath(data);
                if(string.IsNullOrEmpty(path)){throw new InvalidOperationException("Renderer「"+data.name+"」は資産でないので、SSAO を無効にすると戻せません。");}
                paths.Add(path);
            }
            var changed=new List<(string path,int index)>();
            for(int r=0;r<renderers.Count;r++){
                UnityEngine.Rendering.Universal.ScriptableRendererData data=renderers[r];
                for(int i=0;i<data.rendererFeatures.Count;i++){
                    UnityEngine.Rendering.Universal.ScriptableRendererFeature feature=data.rendererFeatures[i];
                    if(feature==null||!feature.isActive||feature.GetType().Name!=SsaoFeatureTypeName){continue;}
                    feature.SetActive(false);
                    EditorUtility.SetDirty(feature);EditorUtility.SetDirty(data);
                    changed.Add((paths[r],i));
                }
            }
            AssetDatabase.SaveAssets();
            return ()=>RestoreSsao(changed);
        }

        /// <summary>覚えた SSAO を全部有効へ戻してから、戻せなかったものをまとめて投げます。</summary>
        private static void RestoreSsao(List<(string path,int index)> changed){
            var missing=new List<string>();
            foreach((string path,int index) in changed){
                var data=AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.Universal.ScriptableRendererData>(path);
                UnityEngine.Rendering.Universal.ScriptableRendererFeature feature=data!=null&&index<data.rendererFeatures.Count?data.rendererFeatures[index]:null;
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
            // ProjectSettings/QualitySettings.asset の最初の要素を決め打ちせず、QualitySettings の本体から読みます
            // （同じ Editor で2回目のビルドのとき、最初の要素から既定の品質の表が見つからなかったため）。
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

    /// <summary>CosmicScalePlayerBuilder のビルド中だけ、Omni の描画経路の検査（callbackOrder −300）の直前に SSAO の shader cache を同期し直します。</summary>
    internal sealed class CosmicScaleBuildSsaoSynchronizer:IProcessSceneWithReport{
        public int callbackOrder=>-400;
        public void OnProcessScene(Scene scene,BuildReport report){
            if(report==null||!CosmicScalePlayerBuilder.Building){return;}
            CosmicScalePlayerBuilder.SynchronizeSsao();
        }
    }
}
