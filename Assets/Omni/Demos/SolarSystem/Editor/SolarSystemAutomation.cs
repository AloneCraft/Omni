using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Omni.SolarSystem.Ephemeris;
using Unity.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.SolarSystem.Editor{
    /// <summary>
    /// SolarSystem 専用のファイル要求ブリッジ。Temp/SolarSystem/request.txt を読み、response.txt へ結果を書きます（Tools/Invoke-SolarSystem.ps1）。
    /// EarthToMoon など他のブリッジとは別のファイルを使い、要求を奪い合いません。共有 Editor で他の作業を止めないよう、
    /// Scene を開く・Play に入る操作は未保存の Scene や Play 中の他 Scene があれば拒否します。
    /// コマンド: build | validate | status | open | play | stop | test | epoch:&lt;ISO&gt; | timescale:&lt;x&gt; | jump:&lt;Body&gt; | preset:&lt;Id&gt; | measure:&lt;A&gt;:&lt;B&gt; | measure-off | compare:&lt;Id&gt;|off | free |
    /// pose:&lt;Body&gt;:&lt;半径倍&gt;:&lt;位相°&gt;:&lt;仰角°&gt; | shot:&lt;Id&gt; | shots | grab:&lt;名前&gt; | sweep:&lt;Body&gt; | labels:&lt;0|1&gt; | gameview-rect
    /// </summary>
    [InitializeOnLoad]
    public static class SolarSystemAutomation{
        private const string Request="Temp/SolarSystem/request.txt";
        private const string Response="Temp/SolarSystem/response.txt";
        public const string LogFolder="Logs/SolarSystem";
        public const int CaptureWidth=1920,CaptureHeight=1080;
        /// <summary>角張りの調査で撮る、表面からの高度（赤道半径の倍数）。</summary>
        public static readonly double[] SweepAltitudes={3,1,0.5,0.25,0.1,0.05,0.02};
        private static double s_Next;
        private static Job s_Job;
        private static readonly string[] RelatedTests={
            "Omni.Editor.Tests.OmniProductSceneLayoutTests.ProductDemoScenesAreAllowListedAndStandardShadersStayInVerification",
        };

        static SolarSystemAutomation(){EditorApplication.update+=Poll;}

        /// <summary>Play 中に数フレームかけて進める撮影の作業。</summary>
        private sealed class Job{
            public Queue<Step> Steps=new Queue<Step>();
            public StringBuilder Report=new StringBuilder();
            public int WaitUntilFrame=-1;
            public string Folder;
            public int Passed,Failed;
        }
        private sealed class Step{
            public Action Setup;
            public Func<string> Capture;
        }

        private static void Poll(){
            if(s_Job!=null){PollJob();return;}
            if(EditorApplication.timeSinceStartup<s_Next||EditorApplication.isCompiling||EditorApplication.isUpdating){return;}
            s_Next=EditorApplication.timeSinceStartup+0.3;
            if(!File.Exists(Request)){return;}
            string text=File.ReadAllText(Request).Trim();File.Delete(Request);
            try{
                if(text=="saturn-ring-test"){RunTests("Omni.SolarSystem.Tests.SaturnRingDistanceTests");return;}
                if(text=="saturn-ring-gpu-test"){RunTests("Omni.SolarSystem.Tests.SaturnRingReflectionGpuTests;Omni.SolarSystem.Tests.SaturnRingFreeCameraGpuTests");return;}
                if(text=="test"){RunTests();return;}
                if(text.StartsWith("shot:",StringComparison.Ordinal)){BeginShots(new[]{text.Substring(5)});return;}
                if(text=="shots"){BeginShots(SolarSystemShots.All.Select(s=>s.Id).ToArray());return;}
                if(text.StartsWith("sweep:",StringComparison.Ordinal)){BeginSweep(ParseBody(text.Substring(6)));return;}
                if(text.StartsWith("grab:",StringComparison.Ordinal)){BeginGrab(text.Substring(5));return;}
                Write("OK\n"+Execute(text));
            }catch(Exception e){
                Write("ERROR\n"+e);Debug.LogException(e);
            }
        }

        private static void Write(string body){Directory.CreateDirectory(Path.GetDirectoryName(Response));File.WriteAllText(Response,body);}

        internal static string Execute(string text){
            if(text=="saturn-ring-build"){return SolarSaturnRingAuthoring.Build();}
            // 背景の星（実在の恒星の表と材質）を作り、読み込み中の SolarSystem の背景をそれへ替える(Edit Mode)。
            if(text=="sky-build"){return SolarSkyAuthoring.BuildAndApply();}
            // 共有 profile のモーションブラー(奥行きを見る方式)と、それを描くレンダラーの機能を設定する(Edit Mode)。
            if(text=="configure-motion-blur"){
                if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Edit Mode で実行してください。");
                SolarSystemSceneBuilder.ConfigureSaturnMotionBlur();return "motion blur configured";
            }
            // shader-compile:<Shader 名> — 全 Pass を既定の keyword で同期コンパイルし、エラーと警告を返す(描く前にコンパイルの成否を確かめる)。
            if(text.StartsWith("shader-compile:",StringComparison.Ordinal)){
                string target=text.Substring("shader-compile:".Length);
                // 「Assets/」で始まれば資産のパス(変換した Graph は元と同じ Shader 名になるので、名前では区別できない)。
                var shader=target.StartsWith("Assets/",StringComparison.Ordinal)?AssetDatabase.LoadAssetAtPath<Shader>(target):Shader.Find(target);
                if(shader==null)throw new InvalidOperationException("Shader が見つかりません: "+text);
                var material=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
                try{for(int pass=0;pass<material.passCount;pass++)ShaderUtil.CompilePass(material,pass,true);}
                finally{UnityEngine.Object.DestroyImmediate(material);}
                var messages=ShaderUtil.GetShaderMessages(shader);
                var report=new StringBuilder("passes="+shader.passCount+" messages="+messages.Length);
                foreach(var m in messages)report.Append("\n").Append(m.severity).Append(" ").Append(m.file).Append(" line ").Append(m.line).Append(" platform ").Append(m.platform).Append(": ").Append(m.message);
                return report.ToString();
            }
            // shader-generate:<元の .shader のパス> — 利用者と同じ変換器で Radial 版を生成し、生成先のパスを返す(Edit Mode)。
            if(text.StartsWith("shader-generate:",StringComparison.Ordinal)){
                if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Edit Mode で実行してください。");
                string generated=Omni.Editor.Manager.OmniShaderGenerator.Generate(text.Substring("shader-generate:".Length));
                if(string.IsNullOrEmpty(generated))throw new InvalidOperationException("生成できませんでした: "+text);
                AssetDatabase.ImportAsset(generated,ImportAssetOptions.ForceSynchronousImport);
                var shader=AssetDatabase.LoadAssetAtPath<Shader>(generated);
                return "generated "+generated+" shader="+(shader!=null?shader.name:"(none)");
            }
            // shader-graph-text:<.shadergraph のパス> — Shader Graph の生成コードを Logs/SolarSystem/ShaderGraphText/ へ書き出し、そのパスを返す。
            if(text.StartsWith("shader-graph-text:",StringComparison.Ordinal)){
                string path=text.Substring("shader-graph-text:".Length);
                Type importer=AppDomain.CurrentDomain.GetAssemblies().Select(assembly=>assembly.GetType("UnityEditor.ShaderGraph.ShaderGraphImporter",false)).FirstOrDefault(type=>type!=null);
                var method=importer?.GetMethods(System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic)
                    .FirstOrDefault(m=>m.Name=="GetShaderText"&&m.GetParameters().Length==4&&m.GetParameters()[0].ParameterType==typeof(string));
                if(method==null)throw new InvalidOperationException("ShaderGraphImporter.GetShaderText が見つかりません: importer="+(importer!=null)+" overloads="+(importer==null?"":string.Join(" | ",importer.GetMethods(System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic).Where(m=>m.Name.Contains("ShaderText")).Select(m=>m.ToString()))));
                // (パス, out 画像の一覧, 資産の集まり, ref Graph)。Graph は null なら読み込んでくれる。
                object[] arguments={path,null,Activator.CreateInstance(method.GetParameters()[2].ParameterType,true),null};
                string code=(string)method.Invoke(null,arguments);
                string folder=Path.Combine(LogFolder,"ShaderGraphText");Directory.CreateDirectory(folder);
                string output=Path.Combine(folder,Path.GetFileNameWithoutExtension(path)+"-"+Math.Abs(path.GetHashCode()).ToString(CultureInfo.InvariantCulture)+".shader.txt");
                File.WriteAllText(output,code??"",new UTF8Encoding(false));
                return "graph text "+output+" length="+(code?.Length??0);
            }
            // blur-shader:<Shader 名か Assets/ のパス>|default — 確認用に、モーションブラーを付けたマテリアルの代わりにこの Fullscreen の Shader Graph で描く(Play 中も切り替えられる)。
            if(text.StartsWith("blur-shader:",StringComparison.Ordinal)){
                string name=text.Substring("blur-shader:".Length);
                SolarMotionBlurDebugMenu.SetReplacement(name=="default"?null:name);
                var current=Omni.Rendering.OmniMotionBlurFeature.DebugReplacementShader;
                return "blur shader "+(current!=null?current.name:"default");
            }
            if(text=="migrate-hud-panel-renderer"){return SolarSystemSceneBuilder.MigrateHudPanelRenderer();}
            if(text.StartsWith("solar-sceneview-ui-render:",StringComparison.Ordinal)){
                string[] parts=text.Substring("solar-sceneview-ui-render:".Length).Split(':');
                if(parts.Length!=2)throw new ArgumentException("Expected run-id:editor-pid");
                return SolarSceneViewUiRenderProbe.Start(parts[0],int.Parse(parts[1],CultureInfo.InvariantCulture));
            }
            if(text=="solar-sceneview-ui-render-status")return SolarSceneViewUiRenderProbe.Status();
            if(text=="solar-sceneview-ui-render-cancel")return SolarSceneViewUiRenderProbe.Cancel();
            if(text.StartsWith("solar-minor-ui-causal-capture:",StringComparison.Ordinal)){
                string[] parts=text.Substring("solar-minor-ui-causal-capture:".Length).Split(':');
                if(parts.Length!=2)throw new ArgumentException("Expected run-id:editor-pid");
                return SolarMinorUiMovementProbe.StartCausalCapture(parts[0],int.Parse(parts[1],CultureInfo.InvariantCulture));
            }
            if(text.StartsWith("solar-minor-ui-capture:",StringComparison.Ordinal)){
                string[] parts=text.Substring("solar-minor-ui-capture:".Length).Split(':');
                if(parts.Length!=2)throw new ArgumentException("Expected run-id:editor-pid");
                return SolarMinorUiMovementProbe.StartCapture(parts[0],int.Parse(parts[1],CultureInfo.InvariantCulture));
            }
            if(text.StartsWith("sceneview-minor-arrival:",StringComparison.Ordinal)){
                string[] parts=text.Substring("sceneview-minor-arrival:".Length).Split(':');
                if(parts.Length!=2)throw new ArgumentException("Expected run-id:editor-pid");
                return SolarSceneViewMinorProbe.StartArrival(parts[0],int.Parse(parts[1],CultureInfo.InvariantCulture));
            }
            if(text.StartsWith("sceneview-minor-probe:",StringComparison.Ordinal)){
                string[] parts=text.Substring("sceneview-minor-probe:".Length).Split(':');
                if(parts.Length!=2)throw new ArgumentException("Expected run-id:editor-pid");
                return SolarSceneViewMinorProbe.Start(parts[0],int.Parse(parts[1],CultureInfo.InvariantCulture));
            }
            if(text=="sceneview-minor-probe-status")return SolarSceneViewMinorProbe.Status();
            if(text=="sceneview-minor-probe-cancel")return SolarSceneViewMinorProbe.Cancel();
            if(text=="sceneview-catalog-show"||text=="sceneview-catalog-status")return SolarCatalogSceneViewCommands.Execute(text);
            if(text.StartsWith("sceneview-navigation-probe:",StringComparison.Ordinal)){
                string[] parts=text.Substring("sceneview-navigation-probe:".Length).Split(':');
                if(parts.Length!=2)throw new ArgumentException("Expected run-id:editor-pid");
                return SolarSceneViewNavigationProbe.Start(parts[0],int.Parse(parts[1],CultureInfo.InvariantCulture));
            }
            if(text=="sceneview-navigation-probe-status")return SolarSceneViewNavigationProbe.Status();
            if(text=="sceneview-navigation-probe-cancel")return SolarSceneViewNavigationProbe.Cancel();
            if(text.StartsWith("solar-minor-ui-movement:",StringComparison.Ordinal)){
                string[] parts=text.Substring("solar-minor-ui-movement:".Length).Split(':');
                if(parts.Length!=2)throw new ArgumentException("Expected run-id:editor-pid");
                return SolarMinorUiMovementProbe.Start(parts[0],int.Parse(parts[1],CultureInfo.InvariantCulture));
            }
            if(text=="solar-minor-ui-movement-status")return SolarMinorUiMovementProbe.Status();
            if(text=="solar-minor-ui-movement-cancel")return SolarMinorUiMovementProbe.Cancel();
            if(text=="solar-minor-ui-movement-cleanup")return SolarMinorUiMovementProbe.Cleanup();
            if(text=="europa-bake-full"){
                const string execution="TestResults/ChatConsolidation/20261026-163640/Execution02";
                return SolarEuropaRootBake.BuildFull(Path.GetFullPath(Path.Combine(execution,"SolarGroundAdapter/prepared-01")),Path.GetFullPath(Path.Combine(execution,"SolarEuropaFullGate/full-bake-01")));
            }
            if(text=="europa-bake-root"){
                const string stage="TestResults/ChatConsolidation/20261026-163640/Execution02/SolarGroundAdapter";
                return SolarEuropaRootBake.Build(Path.GetFullPath(Path.Combine(stage,"prepared-01")),Path.GetFullPath(Path.Combine(stage,"root-bake-01")));
            }
            if(text=="camera-pose-snapshot"){return SolarCameraPoseProbeCandidate.Snapshot();}
            if(text=="camera-pose-compare"){return SolarCameraPoseProbeCandidate.Compare();}
            if(text.StartsWith("solar-ui-exercise-",StringComparison.Ordinal)){return SolarUiExerciseCandidate.Execute(text);}
            if(text.StartsWith("solar-ui-dispatch-",StringComparison.Ordinal)){return SolarUiDispatchRevised.Execute(text);}
            if(text=="catalog-probe-capture-ui"){return SolarUiPanelCaptureCandidate.Start();}
            if(text=="catalog-probe-mount"||text=="catalog-probe-status"||text=="catalog-probe-unmount"){
                return SolarUiMountProbeCandidate.Execute(text);
            }
            if(text.StartsWith("europa-landing-gate:",StringComparison.Ordinal)){
                string[] parts=text.Substring("europa-landing-gate:".Length).Split(':');
                if(parts.Length!=2){throw new ArgumentException("Expected run-id:editor-pid");}
                return SolarEuropaRenderGate.Start(parts[0],int.Parse(parts[1],CultureInfo.InvariantCulture),SolarEuropaRenderGate.GateMode.LandingContact);
            }
            if(text=="europa-landing-gate-cancel"){return SolarEuropaRenderGate.CancelLanding();}
            if(text=="europa-landing-gate-status"){return SolarEuropaRenderGate.LandingStatus();}
            if(text.StartsWith("europa-render-gate:",StringComparison.Ordinal)){
                string[] parts=text.Substring("europa-render-gate:".Length).Split(':');
                if(parts.Length!=2){throw new ArgumentException("Expected run-id:editor-pid");}
                return SolarEuropaRenderGate.Start(parts[0],int.Parse(parts[1],CultureInfo.InvariantCulture));
            }
            if(text=="europa-render-gate-cancel"){return SolarEuropaRenderGate.Cancel();}
            if(text=="europa-render-gate-status"){return SolarEuropaRenderGate.Status();}
            if(text.StartsWith("europa-provider-gate:",StringComparison.Ordinal)){
                string[] parts=text.Substring("europa-provider-gate:".Length).Split(':');
                if(parts.Length!=2){throw new ArgumentException("Expected run-id:editor-pid");}
                return SolarEuropaProviderGate.Start(parts[0],int.Parse(parts[1],CultureInfo.InvariantCulture));
            }
            if(text=="europa-provider-gate-cancel"){return SolarEuropaProviderGate.Cancel();}
            if(text.StartsWith("europa-http-leaf-probe:",StringComparison.Ordinal)){return SolarEuropaHttpLeafProbe.Start(text.Substring("europa-http-leaf-probe:".Length));}
            if(text=="europa-http-leaf-probe-cancel"){return SolarEuropaHttpLeafProbe.Cancel();}
            if(text.StartsWith("content-http-probe:",StringComparison.Ordinal)){return SolarContentHttpProbe.Start(text.Substring("content-http-probe:".Length));}
            if(text=="content-http-probe-cancel"){return SolarContentHttpProbe.Cancel();}
            if(text=="build"){return SolarSystemSceneBuilder.Build();}
            if(text=="validate"){return SolarSystemValidation.Run();}
            if(text=="status"){return Status();}
            if(text=="open"){OpenSceneSingle();return "opened "+SolarSystemSceneBuilder.ScenePath;}
            if(text=="play"){OpenSceneSingle();EditorApplication.isPlaying=true;return "entering play";}
            if(text=="stop"){EditorApplication.isPlaying=false;return "exiting play";}
            // play-current — 今開いている Scene のまま Play に入る(Scene を開き直さない。他の Scene の見た目の確認用)。
            if(text=="play-current"){if(EditorApplication.isPlaying)throw new InvalidOperationException("既に Play 中です。");EditorApplication.isPlaying=true;return "entering play "+SceneManager.GetActiveScene().path;}
            // screenshot:<プロジェクトからのパス> — Play 中の Game View を撮る(書き出しは次のフレーム以降)。
            if(text.StartsWith("screenshot:",StringComparison.Ordinal)){
                if(!EditorApplication.isPlaying)throw new InvalidOperationException("Play 中に実行してください。");
                string output=text.Substring("screenshot:".Length);
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)));
                ScreenCapture.CaptureScreenshot(output);
                return "screenshot "+output+" scene="+SceneManager.GetActiveScene().path;
            }
            if(text=="gameview-rect"){return GameViewRect();}
            if(text=="build-webgpu"){return SolarSystemPlayerBuilder.BuildWebGpu();}
            if(text=="target:webgl"||text=="target:windows"){
                // ビルド対象の切り替え（WebGPU のビルドの前後）。取り込み直しが終わるまで応答を返しません（CosmicScale の同名の命令と同じ）。
                bool web=text=="target:webgl";
                BuildTarget target=web?BuildTarget.WebGL:BuildTarget.StandaloneWindows64;
                BuildTargetGroup group=web?BuildTargetGroup.WebGL:BuildTargetGroup.Standalone;
                if(EditorApplication.isPlaying){throw new InvalidOperationException("Play を終えてから切り替えてください。");}
                if(EditorUserBuildSettings.activeBuildTarget==target){return "target already "+target;}
                if(!EditorUserBuildSettings.SwitchActiveBuildTarget(group,target)){throw new InvalidOperationException("ビルド対象を切り替えられませんでした: "+target);}
                return "switched to "+target+" (active="+EditorUserBuildSettings.activeBuildTarget+")";
            }
            SolarSystemDirector director=PlayingDirector();
            if(text.StartsWith("epoch:",StringComparison.Ordinal)){
                DateTime utc=DateTime.Parse(text.Substring(6),CultureInfo.InvariantCulture,DateTimeStyles.AdjustToUniversal|DateTimeStyles.AssumeUniversal);
                director.SetEpoch(DateTime.SpecifyKind(utc,DateTimeKind.Utc));return Status();
            }
            if(text.StartsWith("timescale:",StringComparison.Ordinal)){director.Clock.SetScale(double.Parse(text.Substring(10),CultureInfo.InvariantCulture));return Status();}
            if(text.StartsWith("jump:",StringComparison.Ordinal)){director.JumpTo(ParseBody(text.Substring(5)));return "jump requested";}
            // tour — 8惑星ツアー(土星の環と最後の演出を含む)を今の位置から始める。tour-status — 段階・経過・拡大の重み・天体の表示の大きさ。
            if(text=="tour"){director.BeginExplorationTour();return "tour requested";}
            if(text=="tour-status"){
                return "running="+director.ExplorationRunning+" stage="+director.ExplorationStage+" body="+director.ExplorationBody+" visited="+director.ExplorationVisited+" stageSeconds="+director.ExplorationProgressSeconds.ToString("F2",CultureInfo.InvariantCulture)
                    +" enlargeWeight="+director.TourEnlargeWeight.ToString("F3",CultureInfo.InvariantCulture)+" enlargeApplied="+director.TourEnlargeApplied+" failure="+director.ExplorationFailure
                    +" diameterSun="+DiameterOf(director,SolarBody.Sun)+" diameterEarth="+DiameterOf(director,SolarBody.Earth)+" diameterMoon="+DiameterOf(director,SolarBody.Moon);
            }
            if(text.StartsWith("minor-screen:",StringComparison.Ordinal)){return MinorScreen(director,text.Substring(13));}
            if(text.StartsWith("texture:",StringComparison.Ordinal)){
                director.TextureQuality=int.Parse(text.Substring(8),CultureInfo.InvariantCulture);
                return "TextureQuality="+director.TextureQuality+" mipLimit="+QualitySettings.globalTextureMipmapLimit;
            }
            if(text.StartsWith("landing-profile:",StringComparison.Ordinal)){return SolarLandingProfiler.Start(ParseBody(text.Substring("landing-profile:".Length)));}
            if(text=="landing-profile-status"){return SolarLandingProfiler.Status;}
            // manual-profile:<天体>[:strict] — 着陸してから地表で前進の入力を与え、手動操作の止まり方を測る(strict は従来の厳しい判定との比較用)。
            if(text.StartsWith("manual-profile:",StringComparison.Ordinal)){
                string[] parts=text.Split(':');
                return SolarManualProfiler.Start(ParseBody(parts[1]),parts.Length>2&&parts[2]=="strict");
            }
            if(text=="manual-profile-status"){return SolarManualProfiler.Status;}
            // blur-probe:<天体>:<dx>:<dy>:<mv|color|depth>[:look][:time] —周回(または視点回転)の入力を与え、Motion Vector が画面上の実際の動きと合うかを確かめる。
            if(text.StartsWith("blur-probe:",StringComparison.Ordinal)){
                string[] parts=text.Split(':');
                return SolarBlurProbe.Start(ParseBody(parts[1]),float.Parse(parts[2],CultureInfo.InvariantCulture),float.Parse(parts[3],CultureInfo.InvariantCulture),parts[4]=="mv",Array.IndexOf(parts,"look")>4,Array.IndexOf(parts,"time")>4,parts[4]=="depth");
            }
            if(text=="blur-probe-status"){return SolarBlurProbe.Status;}
            // blur-exaggerate:on|off — 確認用にモーションブラーを強調する(メニュー Omni/SolarSystem/モーションブラーを強調 と同じ)。
            if(text.StartsWith("blur-exaggerate:",StringComparison.Ordinal)){
                SolarMotionBlurDebugMenu.Set(text.EndsWith(":on",StringComparison.Ordinal));
                return "blur exaggerate "+Omni.Rendering.OmniMotionBlurFeature.DebugExaggerate;
            }
            if(text.StartsWith("land:",StringComparison.Ordinal)){
                string[] parts=text.Split(':');
                SolarBody body=ParseBody(parts[1]);
                if(parts.Length==4){director.BeginLanding(body,Number(parts[2]),Number(parts[3]));}else{director.BeginLanding(body);}
                return "landing body="+body;
            }
            if(text.StartsWith("approach:",StringComparison.Ordinal)){
                SolarBody body=ParseBody(text.Substring(9));
                director.BeginApproach(body);
                return FormattableString.Invariant($"Approach body={body} textureWidth={director.LoadedTextureWidth(body)} stopAltitudeKm={director.ApproachStopAltitudeMeters/1000:0.###} mipLimit={QualitySettings.globalTextureMipmapLimit}");
            }
            if(text.StartsWith("overview:",StringComparison.Ordinal)){director.ShowOverview(ParseBody(text.Substring(9)));return "overview requested";}
            if(text.StartsWith("measure:",StringComparison.Ordinal)){
                string[] parts=text.Split(':');
                if(parts.Length!=3){throw new ArgumentException("measure:<A>:<B> の形で指定してください。");}
                director.BeginMeasure();director.MeasurePick(ParseBody(parts[1]));director.MeasurePick(ParseBody(parts[2]));
                SolarMeasurement? measurement=director.CurrentMeasurement;
                return measurement.HasValue?FormattableString.Invariant($"measure {measurement.Value.A}-{measurement.Value.B}: center={measurement.Value.CenterDistanceMeters:R} surface={measurement.Value.SurfaceDistanceMeters:R} lightSeconds={measurement.Value.LightSeconds:R}"):"measure not ready";
            }
            if(text=="measure-off"){director.CancelMeasure();return "measure off";}
            if(text.StartsWith("compare:",StringComparison.Ordinal)){
                string argument=text.Substring(8);
                if(argument=="off"){director.EndCompare();return "compare off";}
                SolarCompareSet set=SolarSystemCompare.Find(argument);
                if(set==null){throw new ArgumentException("未知の比較の組: "+argument);}
                director.BeginCompare(set);return "compare: "+set.Id;
            }
            if(text.StartsWith("preset:",StringComparison.Ordinal)){
                SolarPreset preset=SolarSystemPresets.Find(text.Substring(7));
                if(preset==null){throw new ArgumentException("未知の名場面: "+text.Substring(7));}
                director.ApplyPreset(preset);return "preset applied: "+preset.Id;
            }
            if(text=="free"){director.InjectInput(new SolarSystemInputSnapshot{Release=true});return "release requested";}
            if(text.StartsWith("labels:",StringComparison.Ordinal)){director.LabelsVisible=text.EndsWith("1",StringComparison.Ordinal);return "labels="+director.LabelsVisible;}
            if(text.StartsWith("pose:",StringComparison.Ordinal)){
                string[] parts=text.Split(':');
                if(parts.Length!=5){throw new ArgumentException("pose:<Body>:<半径倍>:<位相°>:<仰角°>");}
                director.PlaceShot(ParseBody(parts[1]),Number(parts[2]),Number(parts[3]),Number(parts[4]));return Status();
            }
            throw new ArgumentException("未知のコマンド: "+text);
        }

        private static double Number(string text)=>double.Parse(text,CultureInfo.InvariantCulture);
        private static SolarBody ParseBody(string text){
            if(!Enum.TryParse(text,true,out SolarBody body)){throw new ArgumentException("未知の天体: "+text);}
            return body;
        }

        private static SolarSystemDirector PlayingDirector(){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中だけ実行できます（play を先に実行してください）。");}
            SolarSystemDirector director=UnityEngine.Object.FindAnyObjectByType<SolarSystemDirector>();
            if(director==null||!director.Started){throw new InvalidOperationException("SolarSystem Director が開始していません。");}
            return director;
        }

        /// <summary>SolarSystem だけを開きます。未保存の Scene があれば開かずに中止します（共有 Editor で保存ダイアログを出さないため）。</summary>
        private static void OpenSceneSingle(){
            if(EditorApplication.isPlaying){throw new InvalidOperationException("既に Play 中です。");}
            Scene active=SceneManager.GetActiveScene();
            if(active.path==SolarSystemSceneBuilder.ScenePath&&SceneManager.sceneCount==1){return;}
            var dirty=new List<string>();
            for(int i=0;i<SceneManager.sceneCount;i++){Scene scene=SceneManager.GetSceneAt(i);if(scene.isDirty){dirty.Add(string.IsNullOrEmpty(scene.path)?"(untitled)":scene.path);}}
            if(dirty.Count>0){throw new InvalidOperationException("未保存の Scene があるため SolarSystem を開きません: "+string.Join(", ",dirty));}
            EditorSceneManager.OpenScene(SolarSystemSceneBuilder.ScenePath,OpenSceneMode.Single);
        }

        /// <summary>小天体 <paramref name="name"/> の画面上の位置（描画領域の画素、左上原点）。実入力でその点を押す検証に使います。</summary>
        private static string MinorScreen(SolarSystemDirector director,string name){
            SolarMinorBodySystem minor=director.MinorBodies;
            if(minor==null){throw new InvalidOperationException("小天体の層がありません。");}
            int index=minor.Find(name);
            if(index<0){throw new ArgumentException("小天体が見つかりません: "+name);}
            Camera camera=director.RenderCamera;
            bool visible=minor.TryScreenPoint(index,director.CameraController.Position,director.CameraController.Rotation,camera.fieldOfView,camera.pixelWidth,camera.pixelHeight,out double x,out double y);
            return FormattableString.Invariant($"MinorScreen name={name} visible={visible} x={x:0} y={y:0} screen={camera.pixelWidth}x{camera.pixelHeight}");
        }

        private static string DiameterOf(SolarSystemDirector director,SolarBody body)=>SolarSystemMath.Read(director.Bodies[(int)body].Pose.LocalScale).X.ToString("R",CultureInfo.InvariantCulture);
        private static string Status(){
            var text=new StringBuilder();
            text.Append("PlayMode="+EditorApplication.isPlaying+"\nActiveScene="+SceneManager.GetActiveScene().path);
            SolarSystemDirector director=EditorApplication.isPlaying?UnityEngine.Object.FindAnyObjectByType<SolarSystemDirector>():null;
            if(director==null||!director.Started){return text.ToString();}
            SolarSystemClock clock=director.Clock;SolarSystemCameraController camera=director.CameraController;
            double altitude=camera.SurfaceAltitude(camera.Position,director,out SolarBody nearest);
            text.Append("\nUtc="+clock.Utc.ToString("O",CultureInfo.InvariantCulture)+"\nTtSeconds="+clock.TtSeconds.ToString("R",CultureInfo.InvariantCulture)+"\nElapsedRaw="+clock.Elapsed);
            text.Append("\nScale="+clock.Scale.ToString("R",CultureInfo.InvariantCulture)+" ("+clock.ScaleLabel+") rangeLimited="+clock.RangeLimited);
            text.Append("\nCameraMode="+camera.CurrentMode+" target="+camera.Target+" speedFactor="+camera.SpeedFactor.ToString("R",CultureInfo.InvariantCulture));
            text.Append("\nCameraLogical="+camera.Position.X+" "+camera.Position.Y+" "+camera.Position.Z);
            text.Append("\nCameraRotation="+camera.Rotation.ToString("R"));
            text.Append("\nNearest="+nearest+" altitude="+altitude.ToString("R",CultureInfo.InvariantCulture));
            text.Append("\nLight target="+director.Lighting.Target+" intensity="+director.Lighting.Intensity.ToString("R",CultureInfo.InvariantCulture));
            text.Append("\nLabels="+director.LabelsVisible+" pointerOverUi="+director.PointerOverUi+" frame="+Time.frameCount);
            text.Append("\nSelected="+(director.SelectedBody.HasValue?director.SelectedBody.Value.ToString():"None")+" language="+SolarSystemStrings.Language+" ui="+(director.UiHidden?"Hidden":"Shown")+" tech="+director.TechVisible+" music="+(director.MusicMuted?"muted":"on")+" preset="+(director.ActivePreset!=null?director.ActivePreset.Id:"None")+" compare="+(director.CompareActive?director.CompareSet.Id:"None")+" measure="+(director.MeasureActive?(director.MeasureA.HasValue?director.MeasureA.Value.ToString():"-")+"/"+(director.MeasureB.HasValue?director.MeasureB.Value.ToString():"-"):"None")+" fov="+(director.RenderCamera!=null?director.RenderCamera.fieldOfView.ToString("0.###",CultureInfo.InvariantCulture):"?"));
            if(director.ApproachBody.HasValue){
                SolarBody approach=director.ApproachBody.Value;
                text.Append(FormattableString.Invariant($"\nApproach body={approach} stopAltitudeKm={director.ApproachStopAltitudeMeters/1000:0.###} textureWidth={director.LoadedTextureWidth(approach)} mipLimit={QualitySettings.globalTextureMipmapLimit}"));
            }
            SolarMinorBodySystem minor=director.MinorBodies;
            text.Append("\nMinor count="+(minor!=null?minor.Count:0)+" selected="+(minor!=null&&minor.Selected>=0?minor.Table[minor.Selected].Name.Replace(' ','_'):"None"));
            text.Append("\nBuildTarget="+EditorUserBuildSettings.activeBuildTarget);
            SolarSystemHud hud=UnityEngine.Object.FindAnyObjectByType<SolarSystemHud>();
            text.Append("\nHudButtons "+(hud!=null?hud.DescribeButtons():""));
            text.Append("\nBRG="+Omni.BatchRendering.RadialSceneBatchRendererService.BackendState+" residents="+Omni.BatchRendering.RadialSceneBatchRendererService.ResidentInstanceCount);
            return text.ToString();
        }

        /// <summary>Game View の画面上の矩形（物理画素、左上原点）。実入力の検証で入力点を決めるのに使います。</summary>
        private static string GameViewRect(){
            Type type=typeof(UnityEditor.EditorWindow).Assembly.GetType("UnityEditor.GameView");
            UnityEngine.Object[] windows=Resources.FindObjectsOfTypeAll(type);
            if(windows.Length==0){throw new InvalidOperationException("Game View がありません。");}
            var window=(EditorWindow)windows[0];
            float scale=EditorGUIUtility.pixelsPerPoint;Rect r=window.position;
            return FormattableString.Invariant($"x={r.x*scale:0} y={r.y*scale:0} width={r.width*scale:0} height={r.height*scale:0} pixelsPerPoint={scale:0.###}");
        }

        // ─────────────────────────── 撮影 ───────────────────────────

        private static void BeginShots(string[] ids){
            SolarSystemDirector director=PlayingDirector();
            var job=new Job{Folder=LogFolder+"/Acceptance/"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)};
            foreach(string id in ids){
                SolarSystemShot shot=SolarSystemShots.Resolve(id);
                job.Steps.Enqueue(new Step{
                    Setup=()=>{director.InputSuppressed=true;director.MinorBodiesVisible=false;director.Clock.SetScale(0);director.SetEpoch(shot.EpochUtc);director.PlaceShot(shot.Body,shot.DistanceInRadii,shot.PhaseDegrees,shot.ElevationDegrees);},
                    Capture=()=>CaptureShot(director,job,shot),
                });
            }
            Start(job);
        }

        private static void BeginSweep(SolarBody body){
            SolarSystemDirector director=PlayingDirector();
            var job=new Job{Folder=LogFolder+"/Sweep/"+body+"-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)};
            foreach(double altitude in SweepAltitudes){
                double h=altitude;
                job.Steps.Enqueue(new Step{
                    Setup=()=>{director.InputSuppressed=true;director.MinorBodiesVisible=false;director.Clock.SetScale(0);director.SetEpoch(SolarSystemShots.DefaultEpochUtc);director.PlaceShot(body,1+h,0,0,SweepYaw(h));},
                    Capture=()=>CaptureLimb(director,job,body,h),
                });
            }
            Start(job);
        }

        private static void BeginGrab(string label){
            SolarSystemDirector director=PlayingDirector();
            foreach(char c in label){if(!char.IsLetterOrDigit(c)&&c!='-'&&c!='_'){throw new ArgumentException("名前は英数字・-・_のみです。");}}
            var job=new Job{Folder=LogFolder+"/Captures"};
            job.Steps.Enqueue(new Step{Setup=()=>{},Capture=()=>"capture="+RenderPng(director.RenderCamera,job.Folder,label)});
            Start(job);
        }

        private static void Start(Job job){Directory.CreateDirectory(job.Folder);s_Job=job;}

        private static void PollJob(){
            Job job=s_Job;
            try{
                if(!EditorApplication.isPlaying){throw new InvalidOperationException("撮影中に Play が終了しました。");}
                if(job.WaitUntilFrame<0){
                    if(job.Steps.Count==0){Finish(job);return;}
                    job.Steps.Peek().Setup();
                    // 天体の書き込み・BRG の更新・描画が一巡するまで数フレーム待ちます。
                    job.WaitUntilFrame=Time.frameCount+5;return;
                }
                if(Time.frameCount<job.WaitUntilFrame){return;}
                Step step=job.Steps.Dequeue();job.WaitUntilFrame=-1;
                job.Report.AppendLine(step.Capture());
            }catch(Exception e){
                s_Job=null;RestoreInput();
                Write("ERROR\n"+job.Report+"\n"+e);Debug.LogException(e);
            }
        }

        private static void Finish(Job job){
            s_Job=null;RestoreInput();
            string summary=FormattableString.Invariant($"passed={job.Passed} failed={job.Failed} folder={Path.GetFullPath(job.Folder)}");
            File.WriteAllText(job.Folder+"/summary.txt",summary+"\n"+job.Report);
            Write((job.Failed>0?"ERROR\n":"OK\n")+summary+"\n"+job.Report+Status());
        }

        private static void RestoreInput(){
            SolarSystemDirector director=EditorApplication.isPlaying?UnityEngine.Object.FindAnyObjectByType<SolarSystemDirector>():null;
            if(director!=null){director.InputSuppressed=false;director.MinorBodiesVisible=true;}
        }

        private static string CaptureShot(SolarSystemDirector director,Job job,SolarSystemShot shot){
            string id=shot.Id;SolarBody body=shot.Body;bool checkDisk=shot.CheckDisk;
            Camera camera=director.RenderCamera;
            string png=RenderPng(camera,job.Folder,id);
            float[] pixels=RenderLinear(camera);
            SolarSystemLabelPlacement expected=Expected(director,camera,body);
            Double3 radii=SolarSystemEphemeris.RadiiMeters(body);
            SolarSystemImageMetrics metrics=SolarSystemImageAnalysis.Measure(pixels,CaptureWidth,CaptureHeight,expected,radii.Z/radii.X,checkDisk);
            bool passed=metrics.DiskPassed;
            string shadowNote="";
            if(shot.Shadow!=SolarShadowKind.None){
                // 同じ画面を影なしでも撮り、画素ごとの輝度比を CPU の予測と比べる。
                SolarSystemShading.SetShadowsOff(true);
                float[] unshadowed;
                try{unshadowed=RenderLinear(camera);}finally{SolarSystemShading.SetShadowsOff(false);}
                SolarShadowCheckResult shadow=SolarSystemShadowCheck.EvaluateShot(director,shot,pixels,unshadowed,CaptureWidth,CaptureHeight);
                passed&=shadow.Passed;
                shadowNote=" shadow["+(shadow.Passed?"PASS":"FAIL")+" "+shadow.Note+"]";
            }
            if(passed){job.Passed++;}else{job.Failed++;}
            string line=FormattableString.Invariant($"{id}: {(passed?"PASS":"FAIL")} nonFinite={metrics.NonFinite} lit={metrics.LitPixels} center=({metrics.CenterX:0.0},{metrics.CenterY:0.0}) expected=({metrics.ExpectedX:0.0},{metrics.ExpectedY:0.0}) r={metrics.EquivalentRadius:0.0}/{metrics.ExpectedRadius:0.0} meanLum={metrics.MeanLuminance:0.0000} {metrics.Note}")+shadowNote;
            File.WriteAllText(job.Folder+"/"+id+".txt",line+"\npng="+png+"\n");
            return line;
        }

        /// <summary>
        /// 角張りの調査で、天体の縁が画面に入るよう視線を振る角度（度）。見かけの半径が 20° を超える接近時は、縁が中心から 20° に来るよう振ります。
        /// </summary>
        public static double SweepYaw(double altitudeInRadii){
            double angular=Math.Asin(1/(1+altitudeInRadii))*180/Math.PI;
            return angular>20?angular-20:0;
        }

        /// <summary>
        /// 角張りの調査。満ちた円板の輪郭の画素ごとに、暦の三軸楕円体に接する視線からのずれ（画素）を測ります
        /// （<see cref="SolarSystemImageAnalysis.MeasureSilhouette"/>）。判定はせず、最大値・95% 値・平均の符号付き値を記録します
        /// （球の分割数と最低高度を決める材料。画素中心の量子化で完全な描画でも 1px 前後になります）。
        /// </summary>
        private static string CaptureLimb(SolarSystemDirector director,Job job,SolarBody body,double altitude){
            Camera camera=director.RenderCamera;
            string label=FormattableString.Invariant($"{body}-h{altitude:0.###}");
            RenderPng(camera,job.Folder,label);
            float[] pixels=RenderLinear(camera);
            Double3 bodyFromCamera=SolarSystemMath.Difference(director.Position(body),director.CameraController.Position);
            Double3 radii=SolarSystemEphemeris.RadiiMeters(body);
            SolarSystemImageAnalysis.MeasureSilhouette(pixels,CaptureWidth,CaptureHeight,camera.fieldOfView,director.CameraController.Rotation,bodyFromCamera,
                director.Simulation.Frame.UnityRotation(body),new Double3(radii.X,radii.Z,radii.Y),out int edges,out double max,out double p95,out double mean);
            string line=FormattableString.Invariant($"{label}: edgePixels={edges} maxDeviation={max:0.00}px p95={p95:0.00}px meanSigned={mean:0.00}px yaw={SweepYaw(altitude):0.0}deg");
            File.WriteAllText(job.Folder+"/"+label+".txt",line+"\n");
            return line;
        }

        private static SolarSystemLabelPlacement Expected(SolarSystemDirector director,Camera camera,SolarBody body){
            var placements=new SolarSystemLabelPlacement[SolarBodies.Count];
            SolarSystemLabelProjection.Project(director.CameraController.Position,director.CameraController.Rotation,camera.fieldOfView,CaptureWidth,CaptureHeight,director,placements);
            return placements[(int)body];
        }

        /// <summary>Main Camera を 1920x1080 の RenderTexture へ描画し PNG で保存します（UI Toolkit の HUD とラベルは含みません）。</summary>
        internal static string RenderPng(Camera camera,string folder,string label){
            var target=new RenderTexture(CaptureWidth,CaptureHeight,24,RenderTextureFormat.ARGB32){name="SolarSystemCapture"};
            RenderTexture previous=camera.targetTexture;
            try{
                camera.targetTexture=target;camera.Render();
                RenderTexture active=RenderTexture.active;RenderTexture.active=target;
                var image=new Texture2D(CaptureWidth,CaptureHeight,TextureFormat.RGB24,false);
                image.ReadPixels(new Rect(0,0,CaptureWidth,CaptureHeight),0,0);image.Apply();
                RenderTexture.active=active;
                Directory.CreateDirectory(folder);
                string path=Path.GetFullPath(folder+"/"+label+".png");
                File.WriteAllBytes(path,image.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(image);
                return path;
            }finally{camera.targetTexture=previous;target.Release();UnityEngine.Object.DestroyImmediate(target);}
        }

        /// <summary>黒背景（星空なし）・ポストエフェクトなしで浮動小数の線形値として描画し、RGB 配列（行は下から上）を返します。検査用で、保存はしません。</summary>
        internal static float[] RenderLinear(Camera camera){
            var target=new RenderTexture(CaptureWidth,CaptureHeight,24,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear){name="SolarSystemMetrics"};
            RenderTexture previous=camera.targetTexture;CameraClearFlags flags=camera.clearFlags;Color background=camera.backgroundColor;
            var cameraData=camera.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            bool postProcessing=cameraData!=null&&cameraData.renderPostProcessing;
            try{
                camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.black;
                // Bloom の滲みと ACES の階調変換を測定に入れないよう、この撮影だけポストエフェクトを切ります（太陽の半径が 8% 大きく測られた）。
                if(cameraData!=null){cameraData.renderPostProcessing=false;}
                camera.targetTexture=target;camera.Render();
                RenderTexture active=RenderTexture.active;RenderTexture.active=target;
                var image=new Texture2D(CaptureWidth,CaptureHeight,TextureFormat.RGBAFloat,false,true);
                image.ReadPixels(new Rect(0,0,CaptureWidth,CaptureHeight),0,0);image.Apply();
                RenderTexture.active=active;
                NativeArray<float> data=image.GetPixelData<float>(0);
                var rgb=new float[CaptureWidth*CaptureHeight*3];
                for(int i=0;i<CaptureWidth*CaptureHeight;i++){rgb[i*3]=data[i*4];rgb[i*3+1]=data[i*4+1];rgb[i*3+2]=data[i*4+2];}
                UnityEngine.Object.DestroyImmediate(image);
                return rgb;
            }finally{
                camera.clearFlags=flags;camera.backgroundColor=background;camera.targetTexture=previous;
                if(cameraData!=null){cameraData.renderPostProcessing=postProcessing;}
                target.Release();UnityEngine.Object.DestroyImmediate(target);
            }
        }

        // ─────────────────────────── テスト ───────────────────────────

        private static void RunTests(string selected=null){
            var api=ScriptableObject.CreateInstance<TestRunnerApi>();
            var callbacks=new TestCallbacks(api);
            api.RegisterCallbacks(callbacks);
            if(selected!=null){api.Execute(new ExecutionSettings(new Filter{testMode=TestMode.EditMode,assemblyNames=new[]{"Omni.Demo.Tests"},testNames=selected.Split(';')}));return;}
            api.Execute(new ExecutionSettings(
                new Filter{testMode=TestMode.EditMode,assemblyNames=new[]{"Omni.Demo.Tests"},testNames=new[]{"Omni.SolarSystem.Tests"}},
                new Filter{testMode=TestMode.EditMode,testNames=RelatedTests}));
        }

        /// <summary>TestRunnerApi の結果を集計し、失敗したテストの名前とメッセージを応答へ書きます。結果 XML も保存します。</summary>
        private sealed class TestCallbacks:ICallbacks{
            private readonly TestRunnerApi m_Api;
            public TestCallbacks(TestRunnerApi api){this.m_Api=api;}
            public void RunStarted(ITestAdaptor testsToRun){}
            public void RunFinished(ITestResultAdaptor result){
                var failures=new StringBuilder();var names=new StringBuilder();
                Collect(result,failures,names);
                string summary=FormattableString.Invariant($"passed={result.PassCount}; failed={result.FailCount}; skipped={result.SkipCount}; inconclusive={result.InconclusiveCount}; duration={result.Duration:0.00}s");
                string status=result.FailCount>0||result.PassCount==0?"ERROR":"OK";
                Directory.CreateDirectory(LogFolder+"/Tests");
                string body=status+"\n"+summary+"\n"+failures+"\nexecuted:\n"+names;
                File.WriteAllText(LogFolder+"/Tests/last.txt",body);
                TestRunnerApi.SaveResultToFile(result,Path.GetFullPath(LogFolder+"/Tests/last.xml"));
                Write(body);
                this.m_Api.UnregisterCallbacks(this);
                UnityEngine.Object.DestroyImmediate(this.m_Api);
            }
            public void TestStarted(ITestAdaptor test){}
            public void TestFinished(ITestResultAdaptor result){}
            private static void Collect(ITestResultAdaptor result,StringBuilder failures,StringBuilder names){
                if(!result.HasChildren){
                    names.AppendLine(result.TestStatus+" "+result.FullName);
                    if(result.TestStatus==TestStatus.Failed){failures.AppendLine("FAIL "+result.FullName+"\n  "+result.Message);}
                    return;
                }
                foreach(var child in result.Children){Collect(child,failures,names);}
            }
        }
    }
}
