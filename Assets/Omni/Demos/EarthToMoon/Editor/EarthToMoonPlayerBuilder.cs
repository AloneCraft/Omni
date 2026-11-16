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

namespace Omni.EarthToMoon.Editor{
    /// <summary>
    /// EarthToMoonのPlayerを作ります。Windows(D3D12単独、P12の計測用)とWebGPU(単独、P11の縮退版)の2種類です。
    /// どちらもEditorの設定(描画API、圧縮、フレーム時間の統計)をビルドの間だけ変えて、終わったら戻します。
    /// ビルドの後に、出力の合計サイズと資産ごとの大きさ(BuildReportのpackedAssets)をbuild-report.jsonへ書きます。
    /// WebGPU版はUnity Playへ上げられるよう、出力の合計を200MB未満にします(超えたら失敗にします)。
    /// 共有Editorのビルド対象を切り替えないよう、別の複製プロジェクトで-buildTargetを指定して起動したバッチモードから呼ぶことを想定しています。
    /// </summary>
    public static class EarthToMoonPlayerBuilder{
        private const string LogPrefix="[EarthToMoonビルド] ";
        public const string WindowsOutput="Build/EarthToMoon/Windows/EarthToMoon.exe";
        public const string WebGpuOutput="Build/EarthToMoon/WebGPU";
        /// <summary>null以外なら、WindowsのPlayerをこのexeのパスへ出します(開発用の実測censusが、通常のPlayerを上書きしないために使います)。</summary>
        internal static string WindowsOutputOverride{get;set;}
        /// <summary>Unity Playへ上げられるWebGPU版の出力の上限(バイト)。</summary>
        public const long WebGpuSizeLimitBytes=200L*1024*1024;
        /// <summary>
        /// WebGPU版の品質。WebGLの対象には品質レベルが全部(Mobile HighとPC High)入り、URPはそのURP資産の和でシェーダーの組み合わせを残すため、
        /// ビルドの間だけこの段だけにします。Mobile HighはForward+で、HDR、描画解像度0.8倍、影は1段(1024)です。
        /// </summary>
        public const string WebGpuQualityLevel="Mobile High";
        /// <summary>
        /// Windows版の品質(デモの最高品質)。既定ではStandaloneの品質(PC LowとPC High)のURP資産の機能を合わせたシェーダーの組み合わせが入り、
        /// Radial LitのForwardLitが9216通りになってOmniの上限(8192)で止まったため、ビルドの間だけPC Highだけにします
        /// (当時はPC Highに開発用のRendererが入り、PC LowはDeferredでした。PC Lowは2026-10-01に削除しました)。
        /// </summary>
        public const string WindowsQualityLevel="PC High";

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
            // SSAO の接続と保存は、品質を絞る前・ビルドを始める前に済ませる(SynchronizeSsao の説明)。
            SynchronizeSsao(true);
            try{
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64,false);
                PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64,new[]{GraphicsDeviceType.Direct3D12});
                PlayerSettings.enableFrameTimingStats=true;
                Action restoreQuality=RestrictQuality("Standalone",WindowsQualityLevel);
                try{
                    string output=WindowsOutputOverride??WindowsOutput;
                    return Build(output,Path.GetDirectoryName(output),BuildTarget.StandaloneWindows64,BuildTargetGroup.Standalone,0);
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
            // SSAO の接続と保存は、品質を絞る前・ビルドを始める前に済ませる(SynchronizeSsao の説明)。
            SynchronizeSsao(true);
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
            // 乗り物Bake(gitで管理しない)が無ければ、Sceneを開く前に固定GUIDで作る。バッチモードの-executeMethodでは起動時の作り直し(delayCall)が先に走らないため。
            EarthToMoonRideBakeAssets.EnsureExist();
            PrepareScene();
            OmniRadialBuildPreparation.Prepare(new[]{EarthToMoonSceneBuilder.ScenePath});
            if(Directory.Exists(folder)){Directory.Delete(folder,true);}
            Debug.Log(LogPrefix+target+"のビルドを始めます。出力="+location);
            BuildReport report;
            RequireDirect3D12Only(target);
            Building=true;
            try{
                // デモのカメラは Forward+ の Renderer だけを使うので、ビルドの間だけ URP 資産の Forward の Renderer も Forward+ にして、
                // Lit 系の Forward 用の組合せを入れない(OmniForwardPlusOnlyBuildScope)。
                // 月面は仮想シャドウマップを使う。標準の受け手(施設・乗り物)が影を受ける Shader の組合せを、Player に残す
                // (OmniVirtualShadowVariantsBuildScope。残さないと、月面の近くで施設と乗り物が青一色になる)。
                using(OmniVirtualShadowVariantsBuildScope.Begin(target))
                using(OmniForwardPlusOnlyBuildScope.Begin(target,new[]{EarthToMoonSceneBuilder.ScenePath}))
                using(OmniBuildShaderScope.Begin(CreateShaderRequest(target))){
                    report=BuildPipeline.BuildPlayer(new BuildPlayerOptions{
                        scenes=new[]{EarthToMoonSceneBuilder.ScenePath},locationPathName=location,target=target,targetGroup=group,options=BuildOptions.None
                    });
                }
            }finally{
                Building=false;
            }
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
        /// EarthToMoonだけを開き、BRG sidecarを今のビルド対象で照合し直します。sidecarの依存ハッシュ(AssetDatabase.GetAssetDependencyHash)は
        /// ビルド対象で変わるため、Windowsで記録した値のままWebGLでビルドすると「sidecarが古い」として止まります。
        /// 保存ダイアログで止めないよう、未保存のSceneがあれば開かずに中止します。
        /// </summary>
        private static void PrepareScene(){
            for(int i=0;i<SceneManager.sceneCount;i++){
                if(SceneManager.GetSceneAt(i).isDirty){throw new InvalidOperationException("未保存のSceneがあります: "+SceneManager.GetSceneAt(i).path);}
            }
            EditorSceneManager.OpenScene(EarthToMoonSceneBuilder.ScenePath,OpenSceneMode.Single);
            // 作り直した直後のsidecarはシェーダーの取り込み後にハッシュが確定するため、変更がなくなるまで照合を繰り返します(ガラスの材質で1回では足りなかった)。
            for(int pass=1;;pass++){
                string sidecars=Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
                AssetDatabase.SaveAssets();
                Debug.Log(LogPrefix+"BRG sidecarを照合しました("+pass+"回目): "+sidecars);
                if(sidecars.Contains("changed=False")){break;}
                if(pass>=4){throw new InvalidOperationException("BRG sidecarの照合が4回で落ち着きません: "+sidecars);}
            }
        }

        /// <summary>このビルダーのBuildPlayerの実行中か(EarthToMoonBuildSsaoSynchronizerが見ます)。</summary>
        internal static bool Building{get;private set;}
        /// <summary>このビルダーのWebGPU版を作っている間か。</summary>
        internal static bool BuildingWebGpu{get;private set;}
        /// <summary>
        /// 残すシェーダーの計算(OmniBuildShaderScope)へ渡す入力です。Sceneの依存、
        /// 対象ビルドのURP資産、シェーダー自身のDependency/UsePass/Fallbackの宣言から、使うシェーダーを集めます。
        /// </summary>
        /// <summary>
        /// EarthToMoon が使わない描き方のキーワード。含む variant をビルドに入れない(<see cref="OmniBuildShaderRequest.StripKeywords"/>)。
        /// ライトマップ(焼いた照明が無い)、霧(Scene の霧は切ってある)、LOD の切り替えのぼかし(LODGroup が無い)、ライトのクッキー、デカール。
        /// どれかを使い始めたら、ここから外す(EarthToMoonBuildKeywordTests が知らせる)。
        /// </summary>
        internal static readonly string[] UnusedKeywords={
            "LIGHTMAP_ON","DIRLIGHTMAP_COMBINED","DYNAMICLIGHTMAP_ON","SHADOWS_SHADOWMASK","LIGHTMAP_SHADOW_MIXING",
            "FOG_LINEAR","FOG_EXP","FOG_EXP2",
            "LOD_FADE_CROSSFADE",
            "_LIGHT_COOKIES",
            "_DBUFFER_MRT1","_DBUFFER_MRT2","_DBUFFER_MRT3",
        };

        private static OmniBuildShaderRequest CreateShaderRequest(BuildTarget target){
            // 地表は表面LODで描き、Terrainの細部を実行時に足さないので、細部のあるTerrainが無ければTerrain細部・草のShaderは残さない。
            // 理由の無いHidden/も外す: censusで、理由なしに残るのはTerrainの無いSceneでのURP原本のTerrainと細部・草、Editor専用の2個、
            // Shader GraphのFallbackだけと確認した(2026-09-30)。移行前から手書きで残していたURP Lit/Unlitなどは、Playerに変換が無く、
            // 実行時に既定の材質を使うコードも無いので残さない(使うならSceneか実行時の名前検索の宣言の理由で残る)。
            var request=new OmniBuildShaderRequest{Label="EarthToMoonビルド",Target=target,SkipTerrainDetailShadersWhenNoDetails=true,StripUnclassifiedHidden=true};
            request.ScenePaths.Add(EarthToMoonSceneBuilder.ScenePath);
            // 実行時に名前で探す Shader の宣言(OmniRuntimeShaderLookup)は、EarthToMoon が使うアセンブリに無い。VG のメッシュ版
            // (VirtualGeometryRenderer、URP の .vgshader 4 本、圧縮前で約 110 MB)・SolarSystem・検証の宣言で残していたので、どれも対象にしない
            // (2026-11-14、WebGPU 版が 270.8 MB で上限 200 MB を超えたため。EarthToMoon は VG を地形の .vgshader の材質でだけ使う)。
            request.RuntimeLookupAssemblies=new HashSet<string>(StringComparer.Ordinal);
            // EarthToMoon が使わない描き方のキーワードを含む variant は作らない(2026-11-16、WebGPU 版の大きさを減らすため)。
            // census で、BRG 用 Lit の ForwardLit の 1,024 通りを倍々に増やしていたもの。使わないことは EarthToMoonBuildKeywordTests で確かめる。
            foreach(string keyword in UnusedKeywords){request.StripKeywords.Add(keyword);}
            return request;
        }

        /// <summary>
        /// SSAOのRenderer featureが持つshaderのcacheを、OmniのRadial対応SSAOシェーダーへ合わせます。Omniはこの同期を描画の直前に行います
        /// (OmniSsaoResourceAdapter)が、バッチモードでは描画が起きないため、ビルドの検査(OmniForwardRenderingPathValidator)で
        /// 「SSAO runtime shader cache is stale」として止まります。全Rendererを読み込んでから同期を明示的に呼びます。
        /// 同期はOmni.Editorの内部の処理なので、名前で呼び、見つからなければ中止します。
        /// </summary>
        /// <param name="allowInstall">
        /// true なら、未接続のとき接続して保存する(ビルドを始める前だけ)。ビルドの途中(Scene の処理中)に接続して保存すると、Player にはもう集めた
        /// URP 標準の SSAO が入り、さらに Unity が書き出し先向けに絞っている品質設定がそのまま保存されて壊れた(2026-11-16 に確認)。
        /// ビルドの途中は false で呼び、未接続ならビルドを止める。
        /// </param>
        internal static void SynchronizeSsao(bool allowInstall){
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
                // URP の GlobalSettings は、保存された状態では URP 標準の SSAO の Shader を指す(Omni の生成物へは、使うときに接続する)。
                // 未接続のまま(複製プロジェクト、Omni Manager を開いていない Editor)だとビルドの検査で止まるので、ここで接続する(Asteria のビルダーと同じ)。
                if(!valid&&!allowInstall){
                    throw new InvalidOperationException("SSAO の resource が Omni の生成物へ接続されていません(ビルドの途中では接続しません。"+arguments[0]+")。");
                }
                if(!valid){
                    MethodInfo install=adapter.GetMethod("TryInstall",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public);
                    if(install!=null){
                        var installArguments=new object[]{null};
                        bool installed=(bool)install.Invoke(null,installArguments);
                        Debug.Log(LogPrefix+"SSAOのresourceを接続しました(結果="+installed+" "+installArguments[0]+")。");
                        AssetDatabase.SaveAssets();
                        dirty.SetValue(null,true);
                        synchronize.Invoke(null,null);
                        valid=(bool)validate.Invoke(null,arguments);
                    }
                }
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
    /// EarthToMoonPlayerBuilderのビルド中だけ、Omniの描画経路の検査(OmniForwardRenderingPathValidator、callbackOrder -300)の直前に
    /// SSAOのshader cacheを同期し直します。ビルドの途中でRenderer featureが作り直されると、ビルド前に同期したcacheが失われるためです。
    /// </summary>
    internal sealed class EarthToMoonBuildSsaoSynchronizer:IProcessSceneWithReport{
        public int callbackOrder=>-400;
        public void OnProcessScene(Scene scene,BuildReport report){
            if(report==null||!EarthToMoonPlayerBuilder.Building){return;}
            EarthToMoonPlayerBuilder.SynchronizeSsao(false);
        }
    }
}
