using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Unity.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.CosmicScale.Editor{
    /// <summary>
    /// CosmicScale 専用のファイル要求ブリッジ。Temp/CosmicScale/request.txt を読み、response.txt へ結果を書きます（Tools/Invoke-CosmicScale.ps1）。
    /// 他のデモのブリッジとは別のファイルを使い、要求を奪い合いません。Scene を開く・Play に入る操作は未保存の Scene があれば拒否します。
    /// コマンド: build | status | open | play | stop | test | seek:&lt;u&gt; | pause | resume | shots | shot:&lt;u&gt; | grab:&lt;名前&gt; | timing:&lt;u&gt;:&lt;フレーム数&gt; | gameview-rect
    /// | edittick:&lt;回数&gt;（Edit Mode の時間を進めて描き直す）| editu:&lt;u&gt;（Edit Mode で写す段）
    /// | fovdrag:&lt;溝の始め 0〜1&gt;:&lt;溝の終わり 0〜1&gt;:&lt;フレーム数&gt;
    /// | procedural:on | procedural:off（星雲を配布物と同じ手続きのガイドで描くか。Play 中に切り替える。Domain Reload で off に戻る）
    /// | procguide:&lt;名前&gt;（手続きのガイドの各スライスを Logs/CosmicScale/Screens/&lt;名前&gt;_&lt;星雲&gt;.png へ書き出す。符号化した値のまま）
    /// </summary>
    [InitializeOnLoad]
    public static class CosmicScaleAutomation{
        private const string Request="Temp/CosmicScale/request.txt";
        private const string Response="Temp/CosmicScale/response.txt";
        public const string LogFolder="Logs/CosmicScale";
        public const int CaptureWidth=1920,CaptureHeight=1080;
        private static double s_Next;
        private static Job s_Job;
        private static readonly string[] RelatedTests={
            "Omni.Editor.Tests.OmniProductSceneLayoutTests",
        };

        static CosmicScaleAutomation(){EditorApplication.update+=Poll;}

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
            public int Frames=6;
        }

        private static void Poll(){
            if(s_Job!=null){PollJob();return;}
            if(EditorApplication.timeSinceStartup<s_Next||EditorApplication.isCompiling||EditorApplication.isUpdating){return;}
            s_Next=EditorApplication.timeSinceStartup+0.3;
            if(!File.Exists(Request)){return;}
            string text=File.ReadAllText(Request).Trim();File.Delete(Request);
            try{
                if(text=="test"){RunTests();return;}
                if(text=="shots"){BeginShots(ShotPositions());return;}
                if(text.StartsWith("shot:",StringComparison.Ordinal)){BeginShots(new[]{Number(text.Substring(5))});return;}
                if(text.StartsWith("grab:",StringComparison.Ordinal)){BeginGrab(text.Substring(5));return;}
                if(text.StartsWith("screen:",StringComparison.Ordinal)){BeginScreen(text.Substring(7));return;}
                if(text.StartsWith("seekdrag:",StringComparison.Ordinal)){string[] p=text.Split(':');BeginSeekDrag((float)Number(p[1]),(float)Number(p[2]),int.Parse(p[3],CultureInfo.InvariantCulture));return;}
                if(text.StartsWith("fovdrag:",StringComparison.Ordinal)){string[] p=text.Split(':');BeginFovDrag((float)Number(p[1]),(float)Number(p[2]),int.Parse(p[3],CultureInfo.InvariantCulture));return;}
                if(text.StartsWith("inputdrag:",StringComparison.Ordinal)){string[] p=text.Split(':');BeginInputDrag(Number(p[1]),Number(p[2]),int.Parse(p[3],CultureInfo.InvariantCulture),int.Parse(p[4],CultureInfo.InvariantCulture));return;}
                if(text.StartsWith("timing:",StringComparison.Ordinal)){string[] p=text.Split(':');BeginTiming(Number(p[1]),int.Parse(p[2],CultureInfo.InvariantCulture));return;}
                Write("OK\n"+Execute(text));
            }catch(Exception e){
                Write("ERROR\n"+e);Debug.LogException(e);
            }
        }

        /// <summary>開いている Scene の最初の、Edit Mode で動く進行役（<see cref="ICosmicEditModeAnimated"/>）。無ければ null。</summary>
        private static MonoBehaviour FirstEditModeTarget(){
            for(int i=0;i<SceneManager.sceneCount;i++){
                Scene scene=SceneManager.GetSceneAt(i);
                if(!scene.isLoaded){continue;}
                foreach(GameObject root in scene.GetRootGameObjects()){
                    foreach(MonoBehaviour behaviour in root.GetComponentsInChildren<MonoBehaviour>(true)){
                        if(behaviour is ICosmicEditModeAnimated){return behaviour;}
                    }
                }
            }
            return null;
        }

        private static void Write(string body){Directory.CreateDirectory(Path.GetDirectoryName(Response));File.WriteAllText(Response,body);}
        private static double Number(string text)=>double.Parse(text,CultureInfo.InvariantCulture);

        /// <summary>受入ショットの再生位置: 各段の主役（整数）と、次の段が画面に入ってくる途中（+0.55）。</summary>
        public static double[] ShotPositions(){
            var list=new List<double>();
            for(int i=0;i<CosmicCatalog.Count;i++){list.Add(i);if(i+1<CosmicCatalog.Count){list.Add(i+0.55);}}
            return list.ToArray();
        }

        internal static string Execute(string text){
            if(text=="build"){return CosmicScaleSceneBuilder.Build();}
            // 3 つの Scene(CosmicScale・CosmicEvents・CosmicHierarchy)の自動再生の Timeline のアセット(並びの正本)を用意し、PlayableDirector へ結ぶ。
            // 読めるアセットの中身には触らない(無い・不正なときだけ既定の並びで作る)。Edit Mode で実行。
            if(text=="build-autoplay-timeline"){return CosmicScaleTimelineAuthoring.Build();}
            // Edit Mode で開いている Scene の Timeline を指定の秒で評価する(スクラブの確認)。end でプレビューを終える(位置がスクラブの前へ戻る)。
            if(text.StartsWith("autoplay-timeline-scrub:",StringComparison.Ordinal)){return CosmicScaleTimelineAuthoring.Scrub(Number(text.Substring("autoplay-timeline-scrub:".Length)));}
            if(text=="autoplay-timeline-scrub-end"){return CosmicScaleTimelineAuthoring.EndScrub();}
            if(text=="build-windows"){return CosmicScalePlayerBuilder.BuildWindows();}
            if(text=="build-webgpu"){return CosmicScalePlayerBuilder.BuildWebGpu();}
            if(text=="target:webgl"||text=="target:windows"){
                // ビルド対象の切り替え（WebGPU のビルドの前後）。取り込み直しが終わるまで応答を返しません。
                // ドメインの再読み込みはその後に起きるので、終わったかは status の BuildTarget で確かめます。
                bool web=text=="target:webgl";
                BuildTarget target=web?BuildTarget.WebGL:BuildTarget.StandaloneWindows64;
                BuildTargetGroup group=web?BuildTargetGroup.WebGL:BuildTargetGroup.Standalone;
                if(EditorApplication.isPlaying){throw new InvalidOperationException("Play を終えてから切り替えてください。");}
                if(EditorUserBuildSettings.activeBuildTarget==target){return "target already "+target;}
                bool switched=EditorUserBuildSettings.SwitchActiveBuildTarget(group,target);
                if(!switched){throw new InvalidOperationException("ビルド対象を切り替えられませんでした: "+target);}
                return "switched to "+target+" (active="+EditorUserBuildSettings.activeBuildTarget+")";
            }
            if(text=="gasmaps:on"||text=="gasmaps:off"){
                // 木星・海王星の NASA の画像を使うか（Windows）。off で手続きだけの描き方（WebGPU と同じ）と見比べる。
                CosmicGasGiantMaps.Enabled=text=="gasmaps:on";CosmicGasGiantMaps.Write();
                return "gasmaps="+CosmicGasGiantMaps.Enabled+" mix="+CosmicGasGiantMaps.Mix;
            }
            if(text=="procedural:on"||text=="procedural:off"){
                // 配布物（画像のガイドが無い）の星雲の見た目を、開発用のプロジェクトで確かめるための切り替え。焼き直しは次の EnsureBaked。
                CosmicVolumeAtlas.PreferProceduralGuides=text=="procedural:on";
                CosmicVolumeAtlas.Release();
                return "procedural="+CosmicVolumeAtlas.PreferProceduralGuides;
            }
            if(text.StartsWith("procguide:",StringComparison.Ordinal)){return DumpProceduralGuides(text.Substring(10));}
            if(text.StartsWith("poolcap:",StringComparison.Ordinal)){
                // 診断用: 月の地形の pool の slot 数を一時的に変えて作り直す（Play 中。保存しない）。WebGPU は binding の上限（128 MiB）で約 900 slot になる（VirtualGeometryClusterSource.ResolveCapacity）ので、その状態の再現に使う。
                int slots=(int)Number(text.Substring(8));
                foreach(CosmicMoonTerrain terrain in UnityEngine.Object.FindObjectsByType<CosmicMoonTerrain>()){
                    var source=terrain.Source;if(source==null){continue;}
                    var so=new SerializedObject(source);so.FindProperty("poolCapacity").intValue=slots;so.ApplyModifiedPropertiesWithoutUndo();
                    source.Configure(source.Heights,source.Radius,source.MaximumLevel,source.TargetPixels);
                    // 接地の領域の登録は pool の大きさで降り道の使う・使わないが変わる（PlanetLayerSource.SetContactRegions）ので、作り直した pool で登録し直す。
                    source.SetContactRegions(new System.Collections.Generic.List<VirtualGeometry.World.PlanetContactRegion>(source.ContactRegions),true);
                }
                return "poolcap="+slots;
            }
            if(text.StartsWith("selbudget:",StringComparison.Ordinal)){
                // 診断用: 月の地形の選択の上限（pool に対する割合）を一時的に変える（Play 中。保存しない）。
                foreach(CosmicMoonTerrain terrain in UnityEngine.Object.FindObjectsByType<CosmicMoonTerrain>()){if(terrain.Source!=null){terrain.Source.SelectedBudgetFraction=(float)Number(text.Substring(10));}}
                return "selbudget="+text.Substring(10);
            }
            if(text=="layoutdefault"){
                // 診断用: Editor の窓の並びを既定へ戻す（新しく起動した Editor で ProjectBrowser.OnGUI が NullReferenceException を出し続け、テストが「想定外のログ」で落ちたとき）。
                return EditorApplication.ExecuteMenuItem("Window/Layouts/Default")?"layout reset":"menu not found";
            }
            if(text=="golftextures"){CosmicScaleTextureBuilder.CreateAssets();return "golf textures written";}
            if(text.StartsWith("targetpx:",StringComparison.Ordinal)){
                // 診断用: 月の地形の画面の誤差の目標（画素）を一時的に変える（Play 中。保存しない）。
                foreach(CosmicMoonTerrain terrain in UnityEngine.Object.FindObjectsByType<CosmicMoonTerrain>()){if(terrain.Source!=null){terrain.Source.TargetPixels=(float)Number(text.Substring(9));}}
                return "targetpx="+text.Substring(9);
            }
            if(text=="status"){return Status();}
            if(text=="open"){OpenSceneSingle();return "opened "+CosmicScaleSceneBuilder.ScenePath;}
            if(text=="play"){OpenSceneSingle();EditorApplication.isPlaying=true;return "entering play";}
            if(text=="stop"){EditorApplication.isPlaying=false;return "exiting play";}
            if(text=="gameview-rect"){return GameViewRect();}
            if(text=="inputstate"){
                // 実入力の検証用: 入力がどこで止まるか（Editor の焦点、Input System の設定と装置、Director の抑止）を読みます。
                CosmicScaleDirector inputDirector=EditorApplication.isPlaying?UnityEngine.Object.FindAnyObjectByType<CosmicScaleDirector>():null;
                var mouse=UnityEngine.InputSystem.Mouse.current;var keyboard=UnityEngine.InputSystem.Keyboard.current;
                return "focused="+(EditorWindow.focusedWindow!=null?EditorWindow.focusedWindow.GetType().Name:"null")+
                    " appFocused="+Application.isFocused+
                    " behavior="+UnityEngine.InputSystem.InputSystem.settings.editorInputBehaviorInPlayMode+
                    " background="+UnityEngine.InputSystem.InputSystem.settings.backgroundBehavior+
                    " mouse="+(mouse!=null?mouse.position.ReadValue()+" left="+mouse.leftButton.isPressed:"null")+
                    " keyboard="+(keyboard!=null)+
                    " suppressed="+(inputDirector!=null&&inputDirector.InputSuppressed)+" anyInput="+(inputDirector!=null&&inputDirector.AnyInputSeen)+
                    " u="+(inputDirector!=null?inputDirector.U.ToString("0.###",CultureInfo.InvariantCulture):"-");
            }
            if(text.StartsWith("editgrab:",StringComparison.Ordinal)){return EditGrab(text.Substring(9));}
            if(text.StartsWith("edittick:",StringComparison.Ordinal)){
                // Edit Mode の表示とアニメーションの確認: Editor が背面でも、次の回数だけ時間を進めて描き直します（CosmicEditModeAnimation）。
                if(EditorApplication.isPlaying){throw new InvalidOperationException("Edit Mode で使います。");}
                int ticks=int.Parse(text.Substring(9),CultureInfo.InvariantCulture);
                CosmicEditModeAnimation.ForceTicks(ticks);
                return "edittick="+ticks;
            }
            if(text=="editstate"){
                // 開いている Scene の進行役（CosmicScale・CosmicHierarchy）の Edit Mode の状態。
                MonoBehaviour stateTarget=FirstEditModeTarget();
                var stateDirector=stateTarget as CosmicScaleDirector;
                Camera stateCamera=stateDirector!=null?stateDirector.RenderCamera:stateTarget is CosmicHierarchyDirector hierarchy?hierarchy.RenderCamera:null;
                return CosmicEditModeAnimation.Describe()+" target="+(stateTarget!=null?stateTarget.GetType().Name:"-")+
                    " updates="+(stateDirector!=null?stateDirector.EditModeUpdates:-1)+
                    " u="+(stateTarget!=null?((ICosmicEditModeAnimated)stateTarget).U.ToString("0.###",CultureInfo.InvariantCulture):"-")+
                    " mainRect="+(stateCamera!=null?stateCamera.rect.ToString():"-")+" frame="+Time.frameCount+" renderedFrame="+Time.renderedFrameCount;
            }
            if(text.StartsWith("editu:",StringComparison.Ordinal)){
                // Edit Mode で写す段（Inspector のスライダーと同じ。Scene には保存しない。CosmicScale・CosmicHierarchy）。
                if(EditorApplication.isPlaying){throw new InvalidOperationException("Edit Mode で使います。");}
                MonoBehaviour editTarget=FirstEditModeTarget();
                if(editTarget==null){throw new InvalidOperationException("Edit Mode で動く進行役がありません。");}
                CosmicEditModeAnimation.SetEditU(editTarget,Number(text.Substring(6)));
                return "editu="+((ICosmicEditModeAnimated)editTarget).U.ToString("0.###",CultureInfo.InvariantCulture)+" target="+editTarget.GetType().Name;
            }
            if(text=="close"){
                // 空の Scene だけにします（git で Scene ファイルを戻す前に、開いている Scene を閉じておくため。未保存なら中止）。
                if(EditorApplication.isPlaying){throw new InvalidOperationException("Play 中です。");}
                for(int i=0;i<SceneManager.sceneCount;i++){if(SceneManager.GetSceneAt(i).isDirty){throw new InvalidOperationException("未保存の Scene があります: "+SceneManager.GetSceneAt(i).path);}}
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
                return "closed";
            }
            if(text=="save-force"){
                // 未保存の変更が無くても保存します（保存の確認用）。
                Scene forced=SceneManager.GetSceneByPath(CosmicScaleSceneBuilder.ScenePath);
                if(EditorApplication.isPlaying||!forced.IsValid()){throw new InvalidOperationException("Play 中、または CosmicScale が開いていません。");}
                bool saved=EditorSceneManager.SaveScene(forced);
                return "saved="+saved+" dirtyAfter="+forced.isDirty;
            }
            if(text=="save"){
                // CosmicScale が開いていて未保存のときだけ保存します（描画方式の切替などで汚れた状態をビルド前に確定する検証用）。
                Scene scene=SceneManager.GetSceneByPath(CosmicScaleSceneBuilder.ScenePath);
                if(EditorApplication.isPlaying||!scene.IsValid()){throw new InvalidOperationException("Play 中、または CosmicScale が開いていません。");}
                return "saved="+(scene.isDirty&&EditorSceneManager.SaveScene(scene));
            }
            if(text=="gameview-float"){return FloatGameView();}
            if(text=="gameview-dock"){return DockGameView();}
            if(text.StartsWith("ssao:",StringComparison.Ordinal)){return SsaoDiagnostic(text.Substring(5));}
            if(text.StartsWith("debugview:",StringComparison.Ordinal)){
                // 診断の表示（Player の cosmic-debug= と同じ _CosmicDebugView）を Editor で切り替えます。
                int mode=int.Parse(text.Substring(10),NumberStyles.Integer,CultureInfo.InvariantCulture);
                Shader.SetGlobalFloat("_CosmicDebugView",mode);
                return "debugview="+mode;
            }
            if(text=="terrainstate"){
                // 月の VG の地形の状態（描いた Cell の数、接地の領域、接地の解、CPU の時間）。
                var report=new StringBuilder();
                report.Append("brgMode="+Omni.BatchRendering.RadialBatchRendererRegistry.Mode+" registered="+Omni.BatchRendering.RadialBatchRendererRegistry.RegisteredRendererCount);
                foreach(CosmicMoonTerrain terrain in UnityEngine.Object.FindObjectsByType<CosmicMoonTerrain>()){
                    var source=terrain.Source;
                    report.Append("\n"+terrain.name+": initialized="+terrain.Initialized+" landingAttempts="+terrain.LandingAttempts+" landingSolved="+terrain.LandingSolved+" landing="+terrain.LandingMilliseconds.ToString("0")+"ms report="+terrain.LandingReport);
                    if(source!=null){
                        report.Append(" drawn="+source.LastDrawnCells+" selected="+source.LastSelected.Count+" notReady="+source.LastNotReadyCells+" used="+source.UsedSlots+" pending="+source.PendingGeneration+
                            " built="+source.BuiltCells+" failed="+source.FailedCells+" starved="+source.StarvedRequests+" pinned="+source.PinnedCells+" contactReady="+source.ContactRegionsReady+" lastBuild="+source.LastFrameBuildMilliseconds.ToString("0.0")+"ms");
                        source.CollectCameraDiagnostics=true;
                        foreach(var pair in source.CameraDiagnostics){report.Append("\n  camera "+pair.Key+": "+pair.Value);}
                        string reason=Camera.main!=null?source.UnsupportedReason(Camera.main):null;
                        if(reason!=null){report.Append(" unsupported="+reason);}
                        if(source.LastError!=null){report.Append(" error="+source.LastError);}
                    }
                    if(terrain.LandingReport!=null){report.Append("\n  "+terrain.LandingReport);}
                }
                return report.ToString();
            }
            CosmicScaleDirector director=PlayingDirector();
            if(text.StartsWith("seek:",StringComparison.Ordinal)){director.Seek(Number(text.Substring(5)));return Status();}
            if(text.StartsWith("show:",StringComparison.Ordinal)){
                // 検証用: show:<役割ID の前方一致>:<0|1> で、生成物を Play 中だけ出し入れします（描画の切り分け）。
                string[] parts=text.Split(':');
                if(parts.Length!=3){throw new ArgumentException("show:<Id>:<0|1>");}
                bool on=parts[2]=="1";int count=0;
                foreach(CosmicScaleGeneratedRole role in UnityEngine.Object.FindObjectsByType<CosmicScaleGeneratedRole>(FindObjectsInactive.Include)){
                    if(role.Id.StartsWith(parts[1],StringComparison.Ordinal)){role.gameObject.SetActive(on);count++;}
                }
                return "show "+parts[1]+"="+on+" count="+count;
            }
            if(text.StartsWith("preset:",StringComparison.Ordinal)){
                // 検証用: 俯瞰の視点（0 真上、1 左の袖、2 左の果て、3 右の袖、4 右の果て、5 内部）へ移り、自動の切り替えを止めます。
                var view=director.GetComponent<CosmicObserverView>();
                if(view==null){throw new InvalidOperationException("CosmicObserverView がありません。");}
                view.Cycle=CosmicObserverView.OverviewCycle.Off;view.Preset=(CosmicObserverView.OverviewPreset)(int)Number(text.Substring(7));
                return "preset="+view.Preset;
            }
            if(text=="pause"){director.Playing=false;return Status();}
            if(text=="resume"){director.Playing=true;return Status();}
            throw new ArgumentException("未知のコマンド: "+text);
        }

        private static CosmicScaleDirector PlayingDirector(){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中だけ実行できます（play を先に実行してください）。");}
            CosmicScaleDirector director=UnityEngine.Object.FindAnyObjectByType<CosmicScaleDirector>();
            if(director==null||!director.Started){throw new InvalidOperationException("CosmicScale Director が開始していません。");}
            return director;
        }

        private static void OpenSceneSingle(){
            if(EditorApplication.isPlaying){throw new InvalidOperationException("既に Play 中です。");}
            Scene active=SceneManager.GetActiveScene();
            if(active.path==CosmicScaleSceneBuilder.ScenePath&&SceneManager.sceneCount==1){return;}
            var dirty=new List<string>();
            for(int i=0;i<SceneManager.sceneCount;i++){Scene scene=SceneManager.GetSceneAt(i);if(scene.isDirty){dirty.Add(string.IsNullOrEmpty(scene.path)?"(untitled)":scene.path);}}
            if(dirty.Count>0){throw new InvalidOperationException("未保存の Scene があるため CosmicScale を開きません: "+string.Join(", ",dirty));}
            EditorSceneManager.OpenScene(CosmicScaleSceneBuilder.ScenePath,OpenSceneMode.Single);
        }

        /// <summary>手続きのガイドの各スライス（ミップ 0）を PNG へ書き出します（平方根で符号化した値のまま。RGB = 光、塵は書きません）。</summary>
        private static string DumpProceduralGuides(string name){
            RenderTexture guide=CosmicVolumeAtlas.ProceduralGuide;
            if(guide==null){throw new InvalidOperationException("手続きのガイドがありません（Play 中に procedural:on）。");}
            string folder=Path.Combine("Logs","CosmicScale","Screens");
            Directory.CreateDirectory(folder);
            var flat=new RenderTexture(guide.width,guide.height,0,guide.format,RenderTextureReadWrite.Linear);
            var read=new Texture2D(guide.width,guide.height,TextureFormat.RGBA32,false,true);
            var written=new StringBuilder();
            try{
                foreach(CosmicVolumeAtlas.Slab slab in CosmicVolumeAtlas.All){
                    if(slab.Galaxy||CosmicVolumeAtlas.ModelOf(slab.Id)==0||slab.Index>=guide.volumeDepth){continue;}
                    Graphics.CopyTexture(guide,slab.Index,0,flat,0,0);
                    RenderTexture previous=RenderTexture.active;
                    RenderTexture.active=flat;
                    read.ReadPixels(new Rect(0,0,guide.width,guide.height),0,0);
                    RenderTexture.active=previous;
                    Color32[] pixels=read.GetPixels32();
                    for(int i=0;i<pixels.Length;i++){pixels[i].a=255;}
                    read.SetPixels32(pixels);read.Apply(false);
                    string path=Path.Combine(folder,name+"_"+slab.Id+".png");
                    File.WriteAllBytes(path,read.EncodeToPNG());
                    written.Append(path).Append('\n');
                }
            }finally{
                flat.Release();UnityEngine.Object.DestroyImmediate(flat);UnityEngine.Object.DestroyImmediate(read);
            }
            return written.ToString();
        }

        private static string Status(){
            var text=new StringBuilder();
            text.Append("PlayMode="+EditorApplication.isPlaying+"\nActiveScene="+SceneManager.GetActiveScene().path+"\nBuildTarget="+EditorUserBuildSettings.activeBuildTarget);
            text.Append(FormattableString.Invariant($"\nProceduralGuides={CosmicVolumeAtlas.ProceduralGuidesActive} prefer={CosmicVolumeAtlas.PreferProceduralGuides} guidedMask={CosmicVolumeAtlas.GuidedMask}"));
            CosmicScaleDirector director=EditorApplication.isPlaying?UnityEngine.Object.FindAnyObjectByType<CosmicScaleDirector>():null;
            if(director==null||!director.Started){return text.ToString();}
            CosmicShotState state=director.State;
            text.Append(FormattableString.Invariant($"\nU={state.U:0.####} focus={CosmicCatalog.All[Math.Clamp(state.Focus,0,CosmicCatalog.Count-1)].Id} playing={director.Playing} timeline={director.TimelineSeconds:0.###}"));
            text.Append("\nCameraLogical="+state.CameraPosition.X+" "+state.CameraPosition.Y+" "+state.CameraPosition.Z);
            // 描画が使う姿勢（RenderPose）と Director の状態の食い違いを見るための診断: カメラの RenderPose の位置と状態の差、
            // 主役の RenderPose の、カメラの RenderPose から見た位置と、配置（layout）から求めた位置。
            Camera renderCamera=director.RenderCamera;
            int focusIndex=Math.Clamp(state.Focus,0,CosmicCatalog.Count-1);
            if(renderCamera!=null&&Omni.Logical.RenderPose.TryResolve(renderCamera.transform,out Omni.Logical.RenderPose cameraPose)){
                CosmicVector cameraError=CosmicMath.Difference(cameraPose.Position.Value,state.CameraPosition);
                text.Append(FormattableString.Invariant($"\nCameraPoseMinusState=({cameraError.X:G6},{cameraError.Y:G6},{cameraError.Z:G6})"));
                GameObject subject=GameObject.Find(CosmicCatalog.All[focusIndex].Id);
                if(subject!=null&&Omni.Logical.RenderPose.TryResolve(subject.transform,out Omni.Logical.RenderPose subjectPose)){
                    CosmicVector posed=CosmicMath.Difference(subjectPose.Position.Value,cameraPose.Position.Value);
                    CosmicVector planned=CosmicMath.Difference(director.Layout[focusIndex].Center,state.CameraPosition);
                    text.Append(FormattableString.Invariant($"\nSubjectFromCameraPose=({posed.X:G6},{posed.Y:G6},{posed.Z:G6}) planned=({planned.X:G6},{planned.Y:G6},{planned.Z:G6})"));
                }
                // 並びの各天体の、Scene に保存された位置（RenderPose）と実行中の配置（layout）の差（x、メートル）。
                // Scene を作ったときと配置の計算が食い違うと、天の川（原点）より左の天体がそろってずれます。
                var drift=new StringBuilder("\nLayoutDrift=");
                for(int k=0;k<CosmicCatalog.Count;k++){
                    if(!CosmicCatalog.All[k].IsRowLike){continue;}
                    GameObject body=GameObject.Find(CosmicCatalog.All[k].Id);
                    if(body==null||!Omni.Logical.RenderPose.TryResolve(body.transform,out Omni.Logical.RenderPose bodyPose)){continue;}
                    // 月は近づく区間で Director が動かすので、並びの位置ではなく Director の状態の位置（CenterOf）と比べる。
                    CosmicVector d=CosmicMath.Difference(bodyPose.Position.Value,state.CenterOf(director.Layout,k));
                    drift.Append(FormattableString.Invariant($"{CosmicCatalog.All[k].Id}:{d.X:G4} "));
                }
                text.Append(drift);
            }
            text.Append(FormattableString.Invariant($"\nDistance={state.Distance:R} logicalNear={state.LogicalNear:G5} fov={state.VerticalFovDegrees:0.####} map={state.MapWeight:0.###} ev={state.ExposureEv:0.###} language={CosmicStrings.Language}"));
            text.Append("\nBRG="+Omni.BatchRendering.RadialSceneBatchRendererService.BackendState+" residents="+Omni.BatchRendering.RadialSceneBatchRendererService.ResidentInstanceCount);
            AudioSource music=UnityEngine.Object.FindAnyObjectByType<CosmicScaleMusic>()?.GetComponent<AudioSource>();
            text.Append("\nMusic="+(music==null?"none":(music.isPlaying?"playing":"stopped")+" mute="+music.mute+" clip="+(music.clip!=null?music.clip.name:"null")));
            var vfxDiagnostics=Omni.RadialVfxRendererRegistry.GetDiagnostics();
            var vfxState=Omni.Converter.RadialVfxBackend.ScanLoadedScenes();
            text.Append(FormattableString.Invariant($"\nVfx registered={vfxDiagnostics.Renderers} boundsBuilds={vfxDiagnostics.BoundsBuilds} failOpen={vfxDiagnostics.FailOpen} backend={vfxState.Backend} ready={vfxState.ReadyAssets}/{vfxState.RequiredAssets} stale={vfxState.StaleAssets} error={vfxState.LastError}"));
            return text.ToString();
        }

        private static string GameViewRect(){
            Type type=typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
            UnityEngine.Object[] windows=Resources.FindObjectsOfTypeAll(type);
            if(windows.Length==0){throw new InvalidOperationException("Game View がありません。");}
            var window=(EditorWindow)windows[0];
            float scale=EditorGUIUtility.pixelsPerPoint;Rect r=window.position;
            return FormattableString.Invariant($"x={r.x*scale:0} y={r.y*scale:0} width={r.width*scale:0} height={r.height*scale:0} pixelsPerPoint={scale:0.###}");
        }

        /// <summary>
        /// 検証用に、HUD を含む画面を 16:9 で撮れるよう、浮いた Game View を 1920x1080 の大きさで開きます（既存のレイアウトの Game View は変えません）。
        /// 隔離した検証用 Editor で使います。
        /// </summary>
        private const string SsaoSavedKey="Omni.CosmicScale.SsaoSaved";

        /// <summary>
        /// 診断: 今の URP の Renderer の SSAO（ScreenSpaceAmbientOcclusion）の設定を、WebGPU 版（Mobile High: Downsample・AfterOpaque・中品質のぼかし）へ
        /// 一時的に変える（"web"）、無効にする（"off"）、元へ戻す（"restore"）。メモリ上だけを変え、資産は保存しません（戻すまで保存しないこと）。
        /// 自前の不透明シェーダーは SSAO を読まないので、AfterOpaque の SSAO が Radial の圧縮深度から作る誤った遮蔽が画面全体の粒状ノイズになる、という仮説の検証用です。
        /// </summary>
        private static string SsaoDiagnostic(string mode){
            UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset asset=UnityEngine.Rendering.Universal.UniversalRenderPipeline.asset;
            if(asset==null){throw new InvalidOperationException("URP の資産がありません。");}
            var report=new StringBuilder();
            var saved=new Dictionary<string,string>();
            string previous=SessionState.GetString(SsaoSavedKey,"");
            if(!string.IsNullOrEmpty(previous)){
                foreach(string entry in previous.Split(';')){int split=entry.IndexOf('=');if(split>0){saved[entry.Substring(0,split)]=entry.Substring(split+1);}}
            }
            var so=new SerializedObject(asset);
            SerializedProperty list=so.FindProperty("m_RendererDataList");
            for(int i=0;i<list.arraySize;i++){
                var data=list.GetArrayElementAtIndex(i).objectReferenceValue as UnityEngine.Rendering.Universal.ScriptableRendererData;
                if(data==null){continue;}
                foreach(UnityEngine.Rendering.Universal.ScriptableRendererFeature feature in data.rendererFeatures){
                    if(feature==null||feature.GetType().Name!="ScreenSpaceAmbientOcclusion"){continue;}
                    var fso=new SerializedObject(feature);
                    string[] names={"m_Active","m_Settings.Downsample","m_Settings.AfterOpaque","m_Settings.BlurQuality","m_Settings.Samples"};
                    string key=data.name;
                    if(mode=="restore"){
                        foreach(string name in names){
                            if(saved.TryGetValue(key+"/"+name,out string value)){SetInt(fso,name,int.Parse(value,CultureInfo.InvariantCulture));}
                        }
                    }else{
                        if(!saved.ContainsKey(key+"/"+names[0])){
                            foreach(string name in names){saved[key+"/"+name]=GetInt(fso,name).ToString(CultureInfo.InvariantCulture);}
                        }
                        if(mode=="web"){SetInt(fso,"m_Active",1);SetInt(fso,"m_Settings.Downsample",1);SetInt(fso,"m_Settings.AfterOpaque",1);SetInt(fso,"m_Settings.BlurQuality",1);}
                        else if(mode=="off"){SetInt(fso,"m_Active",0);}
                        else{throw new ArgumentException("ssao:web / off / restore のどれかです。");}
                    }
                    fso.ApplyModifiedPropertiesWithoutUndo();
                    report.Append(key+": "+string.Join(" ",names.Select(name=>name+"="+GetInt(fso,name)))+"; ");
                }
            }
            SessionState.SetString(SsaoSavedKey,string.Join(";",saved.Select(pair=>pair.Key+"="+pair.Value)));
            return "ssao "+mode+" -> "+report;
        }

        private static int GetInt(SerializedObject so,string path){
            SerializedProperty property=so.FindProperty(path);
            return property==null?-1:property.propertyType==SerializedPropertyType.Boolean?(property.boolValue?1:0):property.intValue;
        }

        private static void SetInt(SerializedObject so,string path,int value){
            SerializedProperty property=so.FindProperty(path);
            if(property==null){return;}
            if(property.propertyType==SerializedPropertyType.Boolean){property.boolValue=value!=0;}else{property.intValue=value;}
        }

        /// <summary>
        /// 浮いた Game View（gameview-float や、保存されたレイアウトに残ったもの）を閉じて、Scene View の隣へ重ねた（ドッキングした）1つにします。
        /// Unity のウィンドウのレイアウトは、このマシンの全ての Unity が共有して保存する（Preferences/Layouts/current）ので、浮いた Game View を残したまま
        /// 終了すると、次に開く Editor にも浮いて出ます。検証のあとで戻すために使います。
        /// </summary>
        private static string DockGameView(){
            Type gameViewType=typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView",true);
            // Scene View が最大化されていると、他のウィンドウを隣へドッキングできず、Game View が浮いたまま閉じても出直す（検証が最大化を残すことがある）。
            int unmaximized=0;
            foreach(SceneView sceneView in SceneView.sceneViews){if(sceneView.maximized){sceneView.maximized=false;unmaximized++;}}
            int closed=0;
            foreach(UnityEngine.Object view in Resources.FindObjectsOfTypeAll(gameViewType)){
                var floating=(EditorWindow)view;
                if(!floating.docked){floating.Close();closed++;}
            }
            System.Reflection.MethodInfo open=null;
            foreach(System.Reflection.MethodInfo method in typeof(EditorWindow).GetMethods(System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.Public)){
                System.Reflection.ParameterInfo[] parameters=method.GetParameters();
                if(method.Name=="GetWindow"&&method.IsGenericMethodDefinition&&parameters.Length==1&&parameters[0].ParameterType==typeof(Type[])){open=method;break;}
            }
            if(open==null){throw new InvalidOperationException("EditorWindow.GetWindow<T>(params Type[]) が見つかりません。");}
            var window=(EditorWindow)open.MakeGenericMethod(gameViewType).Invoke(null,new object[]{new[]{typeof(SceneView)}});
            return "unmaximizedSceneViews="+unmaximized+" closedFloating="+closed+" docked="+window.docked;
        }

        private static string FloatGameView(){
            // Game View の解像度を 1920x1080 の固定にします（内部 API をリフレクションで呼ぶ検証専用の操作。失敗したら例外で止めます）。
            System.Reflection.Assembly editor=typeof(EditorWindow).Assembly;
            Type sizesType=editor.GetType("UnityEditor.GameViewSizes",true);
            object sizes=typeof(ScriptableSingleton<>).MakeGenericType(sizesType).GetProperty("instance").GetValue(null);
            object groupType=sizesType.GetProperty("currentGroupType").GetValue(sizes);
            object group=sizesType.GetMethod("GetGroup").Invoke(sizes,new[]{groupType});
            Type sizeType=editor.GetType("UnityEditor.GameViewSize",true);
            Type kindType=editor.GetType("UnityEditor.GameViewSizeType",true);
            const string Name="CosmicScale 1080p";
            int index=-1;
            int count=(int)group.GetType().GetMethod("GetTotalCount").Invoke(group,null);
            for(int i=0;i<count;i++){
                object size=group.GetType().GetMethod("GetGameViewSize").Invoke(group,new object[]{i});
                if((string)sizeType.GetProperty("baseText").GetValue(size)==Name){index=i;break;}
            }
            if(index<0){
                object created=Activator.CreateInstance(sizeType,Enum.ToObject(kindType,1),1920,1080,Name);
                group.GetType().GetMethod("AddCustomSize").Invoke(group,new[]{created});
                index=(int)group.GetType().GetMethod("GetTotalCount").Invoke(group,null)-1;
            }
            Type gameViewType=editor.GetType("UnityEditor.GameView",true);
            // 余分な Game View（それぞれが描画して計測を乱す）は閉じ、1つだけにします。
            UnityEngine.Object[] views=Resources.FindObjectsOfTypeAll(gameViewType);
            for(int i=1;i<views.Length;i++){((EditorWindow)views[i]).Close();}
            var window=EditorWindow.GetWindow(gameViewType);
            gameViewType.GetMethod("SizeSelectionCallback",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic)
                .Invoke(window,new object[]{index,null});
            return "gameview size index="+index+" "+GameViewRect();
        }

        // ─────────────────────────── 撮影 ───────────────────────────

        private static void BeginShots(double[] positions){
            CosmicScaleDirector director=PlayingDirector();
            var job=new Job{Folder=LogFolder+"/Shots/"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)};
            foreach(double u in positions){
                double position=u;
                job.Steps.Enqueue(new Step{
                    Setup=()=>{director.InputSuppressed=true;director.Playing=false;director.Seek(position);},
                    Capture=()=>CaptureShot(director,job,position),
                });
            }
            Start(job);
        }

        private static void BeginGrab(string label){
            CosmicScaleDirector director=PlayingDirector();
            foreach(char c in label){if(!char.IsLetterOrDigit(c)&&c!='-'&&c!='_'&&c!='.'){throw new ArgumentException("名前は英数字・-・_・.のみです。");}}
            var job=new Job{Folder=LogFolder+"/Captures"};
            job.Steps.Enqueue(new Step{Setup=()=>{},Capture=()=>"capture="+RenderPng(director.RenderCamera,job.Folder,label)});
            Start(job);
        }

        /// <summary>Game View をそのまま（HUD とラベルを含めて）PNG へ保存します（ScreenCapture は次の描画の後に書くので数フレーム待ちます）。</summary>
        private static void BeginScreen(string label){
            PlayingDirector();
            foreach(char c in label){if(!char.IsLetterOrDigit(c)&&c!='-'&&c!='_'&&c!='.'){throw new ArgumentException("名前は英数字・-・_・.のみです。");}}
            var job=new Job{Folder=LogFolder+"/Screens"};
            string path=Path.GetFullPath(job.Folder+"/"+label+".png");
            job.Steps.Enqueue(new Step{Setup=()=>{if(File.Exists(path)){File.Delete(path);}ScreenCapture.CaptureScreenshot(path);},Capture=()=>"",Frames=3});
            job.Steps.Enqueue(new Step{Setup=()=>{},Capture=()=>"screen="+path+" exists="+File.Exists(path),Frames=10});
            Start(job);
        }

        /// <summary>u に止めて frames フレームの間隔（秒）を測り、平均・p95・p99 を返します（Editor の Play は目安で、受入は Player で測る）。</summary>
        private static void BeginTiming(double u,int frames){
            CosmicScaleDirector director=PlayingDirector();
            var job=new Job{Folder=LogFolder+"/Timing"};
            var samples=new List<double>();
            // GPU値はEditor全体のフレーム時間であり、特定パスや純粋なGPU負荷ではありません。
            var gpu=new List<double>();
            var gpuTimestamps=new HashSet<ulong>();
            var raw=new StringBuilder("cpuIntervalMs,received,frameStartTimestamp,gpuFrameTimeMs,fresh\n");
            int gpuDuplicates=0,gpuInvalid=0,gpuUnavailable=0;
            var timings=new FrameTiming[1];
            job.Steps.Enqueue(new Step{Setup=()=>{director.InputSuppressed=true;director.Playing=false;director.Seek(u);},Capture=()=>"",Frames=10});
            for(int i=0;i<frames;i++){job.Steps.Enqueue(new Step{Setup=()=>{},Capture=()=>{
                double cpuInterval=Time.unscaledDeltaTime*1000.0;
                samples.Add(cpuInterval);
                FrameTimingManager.CaptureFrameTimings();
                bool received=FrameTimingManager.GetLatestTimings(1,timings)>0;
                ulong timestamp=received?timings[0].frameStartTimestamp:0;
                double gpuTime=received?timings[0].gpuFrameTime:0;
                bool valid=received&&timestamp!=0&&gpuTime>0&&double.IsFinite(gpuTime);
                bool fresh=valid&&gpuTimestamps.Add(timestamp);
                if(fresh){gpu.Add(gpuTime);}
                else if(!received){gpuUnavailable++;}
                else if(!valid){gpuInvalid++;}
                else{gpuDuplicates++;}
                raw.Append(FormattableString.Invariant($"{cpuInterval:R},{received},{timestamp},{gpuTime:R},{fresh}\n"));
                return null;
            },Frames=1});}
            job.Steps.Enqueue(new Step{Setup=()=>{},Frames=0,Capture=()=>{
                Directory.CreateDirectory(job.Folder);
                string rawCsv=Path.GetFullPath(Path.Combine(job.Folder,"timing-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff",CultureInfo.InvariantCulture)+"-"+Guid.NewGuid().ToString("N")+".csv"));
                File.WriteAllText(rawCsv,raw.ToString(),Encoding.UTF8);
                samples.Sort();gpu.Sort();
                double mean=samples.Average(),p95=samples[(int)(samples.Count*0.95)],p99=samples[Math.Min(samples.Count-1,(int)(samples.Count*0.99))];
                string gpuText=gpu.Count>0?FormattableString.Invariant($" gpuMean={gpu.Average():0.00}ms gpuP95={gpu[(int)(gpu.Count*0.95)]:0.00}ms"):" gpu=unavailable";
                return FormattableString.Invariant($"timing u={u:0.###} frames={samples.Count} mean={mean:0.00}ms p95={p95:0.00}ms p99={p99:0.00}ms max={samples[samples.Count-1]:0.00}ms")+gpuText+FormattableString.Invariant($" gpuSamples={gpu.Count} gpuDuplicates={gpuDuplicates} gpuInvalid={gpuInvalid} gpuUnavailable={gpuUnavailable} rawCSV={rawCsv}");
            }});
            Start(job);
        }

        /// <summary>
        /// Input System の入口（装置のイベントの列）へ、マウスの左ボタンのドラッグを 1 フレームずつ入れます（実入力の代わりの検証。
        /// OS から送った合成入力が Input System に届かない環境のため）。dx・dy は画面の幅・高さに対する比、frames は動かすフレーム数、
        /// hold は離す前に止めておくフレーム数。押す前と、離してから寄せ終わるまで待った後の再生位置を返します。
        /// 試験用のマウスを足して current にし、終わったら外します。
        /// </summary>
        /// <summary>
        /// 俯瞰の画角のスライダーの溝の位置 from から to へ、Input System の入口へマウスの左ボタンのドラッグを入れます（<see cref="BeginInputDrag"/> と同じ方法）。
        /// 押す前と離した後の画角と再生位置を返します（画角だけが変わり、段は動かないこと）。
        /// </summary>
        private static void BeginFovDrag(float from,float to,int frames){
            CosmicScaleDirector director=PlayingDirector();
            var hud=UnityEngine.Object.FindAnyObjectByType<CosmicScaleHud>();
            var view=director.GetComponent<CosmicObserverView>();
            if(hud==null||view==null){throw new InvalidOperationException("HUD か俯瞰が見つかりません。");}
            if(!hud.TryGetFovTrackScreen(from,out Vector2 start)||!hud.TryGetFovTrackScreen(to,out Vector2 end)){throw new InvalidOperationException("スライダーが画面にありません（俯瞰を表示してください）。");}
            var job=new Job{Folder=LogFolder+"/Input"};
            UnityEngine.InputSystem.Mouse device=null;
            double beforeU=0;float beforeFov=0;
            void Queue(Vector2 position,bool pressed){
                var state=new UnityEngine.InputSystem.LowLevel.MouseState{position=position};
                if(pressed){state=state.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left,true);}
                UnityEngine.InputSystem.InputSystem.QueueStateEvent(device,state);
            }
            job.Steps.Enqueue(new Step{Setup=()=>{
                device=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Mouse>("CosmicScaleTestMouse");
                device.MakeCurrent();beforeU=director.U;beforeFov=view.FieldOfView;Queue(start,false);
            },Capture=()=>"",Frames=2});
            job.Steps.Enqueue(new Step{Setup=()=>Queue(start,true),Capture=()=>"",Frames=2});
            for(int i=1;i<=Math.Max(frames,1);i++){
                int k=i;
                job.Steps.Enqueue(new Step{Setup=()=>Queue(Vector2.Lerp(start,end,k/(float)Math.Max(frames,1)),true),Capture=()=>"",Frames=1});
            }
            job.Steps.Enqueue(new Step{Setup=()=>Queue(end,false),Capture=()=>"",Frames=2});
            job.Steps.Enqueue(new Step{Setup=()=>{},Capture=()=>{
                string result=FormattableString.Invariant($"fovdrag start=({start.x:0},{start.y:0}) end=({end.x:0},{end.y:0}) fov {beforeFov:0.##}->{view.FieldOfView:0.##} u {beforeU:0.###}->{director.U:0.###} dragging={director.Drag.Dragging} coasting={director.Drag.Coasting}");
                UnityEngine.InputSystem.InputSystem.RemoveDevice(device);
                return result;
            },Frames=30});
            Start(job);
        }

        /// <summary>Play 中のシークバーの確認: 割合 from で押し、frames フレームかけて to まで動かして離します（Input System の仮想マウス）。</summary>
        private static void BeginSeekDrag(float from,float to,int frames){
            CosmicScaleDirector director=PlayingDirector();
            var hud=UnityEngine.Object.FindAnyObjectByType<CosmicScaleHud>();
            if(hud==null||!hud.TryGetSeekPanelPoint(from,out Vector2 a)||!hud.TryGetSeekPanelPoint(to,out Vector2 b)){throw new InvalidOperationException("シークバーが画面にありません。");}
            Vector2 start=hud.PanelToScreen(a),end=hud.PanelToScreen(b);
            var job=new Job{Folder=LogFolder+"/Input"};
            UnityEngine.InputSystem.Mouse device=null;
            double beforeU=0,duringU=0;bool beforePlaying=false,duringPlaying=false;
            void Queue(Vector2 position,bool pressed){
                var state=new UnityEngine.InputSystem.LowLevel.MouseState{position=position};
                if(pressed){state=state.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left,true);}
                UnityEngine.InputSystem.InputSystem.QueueStateEvent(device,state);
            }
            job.Steps.Enqueue(new Step{Setup=()=>{
                device=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Mouse>("CosmicScaleSeekMouse");
                device.MakeCurrent();beforeU=director.U;beforePlaying=director.Playing;Queue(start,false);
            },Capture=()=>"",Frames=2});
            job.Steps.Enqueue(new Step{Setup=()=>Queue(start,true),Capture=()=>"",Frames=2});
            for(int i=1;i<=Math.Max(frames,1);i++){
                int k=i;
                job.Steps.Enqueue(new Step{Setup=()=>Queue(Vector2.Lerp(start,end,k/(float)Math.Max(frames,1)),true),Capture=()=>"",Frames=1});
            }
            job.Steps.Enqueue(new Step{Setup=()=>{duringU=director.U;duringPlaying=director.Playing;},Capture=()=>"",Frames=1});
            job.Steps.Enqueue(new Step{Setup=()=>Queue(end,false),Capture=()=>"",Frames=2});
            job.Steps.Enqueue(new Step{Setup=()=>{},Capture=()=>{
                string result=FormattableString.Invariant($"seekdrag start=({start.x:0},{start.y:0}) end=({end.x:0},{end.y:0}) u {beforeU:0.###}->{duringU:0.###} (expected {to*CosmicShot.MaxU:0.###}) playing {beforePlaying}->{duringPlaying}->{director.Playing} dragging={director.Drag.Dragging}");
                UnityEngine.InputSystem.InputSystem.RemoveDevice(device);
                return result;
            },Frames=5});
            Start(job);
        }

        private static void BeginInputDrag(double dx,double dy,int frames,int hold){
            CosmicScaleDirector director=PlayingDirector();
            var job=new Job{Folder=LogFolder+"/Input"};
            UnityEngine.InputSystem.Mouse device=null;
            Vector2 start=new Vector2(Screen.width*0.6f,Screen.height*0.75f);
            Vector2 delta=new Vector2((float)dx*Screen.width,(float)dy*Screen.height);
            double before=0;
            void Queue(Vector2 position,bool pressed){
                var state=new UnityEngine.InputSystem.LowLevel.MouseState{position=position};
                if(pressed){state=state.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left,true);}
                UnityEngine.InputSystem.InputSystem.QueueStateEvent(device,state);
            }
            job.Steps.Enqueue(new Step{Setup=()=>{
                device=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Mouse>("CosmicScaleTestMouse");
                device.MakeCurrent();before=director.U;Queue(start,false);
            },Capture=()=>"",Frames=2});
            job.Steps.Enqueue(new Step{Setup=()=>Queue(start,true),Capture=()=>"",Frames=1});
            for(int i=1;i<=Math.Max(frames,1);i++){
                int k=i;
                job.Steps.Enqueue(new Step{Setup=()=>Queue(start+delta*k/Math.Max(frames,1),true),Capture=()=>"",Frames=1});
            }
            if(hold>0){job.Steps.Enqueue(new Step{Setup=()=>Queue(start+delta,true),Capture=()=>"",Frames=hold});}
            job.Steps.Enqueue(new Step{Setup=()=>Queue(start+delta,false),Capture=()=>
                FormattableString.Invariant($"released u={director.U:0.###} dragging={director.Drag.Dragging} coasting={director.Drag.Coasting} target={director.Drag.Target:0.###}"),Frames=1});
            job.Steps.Enqueue(new Step{Setup=()=>{},Capture=()=>{
                string result=FormattableString.Invariant($"inputdrag before={before:0.###} after={director.U:0.###} coasting={director.Drag.Coasting} anyInput={director.AnyInputSeen} playing={director.Playing}");
                UnityEngine.InputSystem.InputSystem.RemoveDevice(device);
                return result;
            },Frames=240});
            Start(job);
        }

        private static void Start(Job job){Directory.CreateDirectory(job.Folder);s_Job=job;}

        private static void PollJob(){
            Job job=s_Job;
            try{
                if(!EditorApplication.isPlaying){throw new InvalidOperationException("撮影中に Play が終了しました。");}
                if(job.WaitUntilFrame<0){
                    if(job.Steps.Count==0){Finish(job);return;}
                    Step next=job.Steps.Peek();
                    next.Setup();
                    job.WaitUntilFrame=Time.frameCount+next.Frames;return;
                }
                if(Time.frameCount<job.WaitUntilFrame){return;}
                Step step=job.Steps.Dequeue();job.WaitUntilFrame=-1;
                string line=step.Capture();
                if(!string.IsNullOrEmpty(line)){job.Report.AppendLine(line);}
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
            CosmicScaleDirector director=EditorApplication.isPlaying?UnityEngine.Object.FindAnyObjectByType<CosmicScaleDirector>():null;
            if(director!=null){director.InputSuppressed=false;}
        }

        /// <summary>
        /// 受入ショット: PNG（ポストエフェクトあり）と、黒背景・ポストエフェクトなしの線形値の検査。
        /// 合格条件: NaN/Inf が 0、主役の天体の投影位置のまわりに描画があること（背景だけの画像は不合格）。
        /// </summary>
        private static string CaptureShot(CosmicScaleDirector director,Job job,double u){
            Camera camera=director.RenderCamera;
            string label="u"+u.ToString("00.00",CultureInfo.InvariantCulture);
            string png=RenderPng(camera,job.Folder,label);
            float[] pixels=RenderLinear(camera);
            CosmicShotState state=director.State;
            int focus=Math.Clamp((int)Math.Round(u),0,CosmicCatalog.Count-1);
            CosmicLabelPlacement p=CosmicLabelProjection.Project(state.CameraPosition,Quaternion.Inverse(state.CameraRotation),state.TanHalfFov,
                CaptureWidth,CaptureHeight,director.Layout[focus].Center,CosmicShot.FrameRadius(CosmicCatalog.All[focus]),out _,out _);
            int nonFinite=0,lit=0,litNearFocus=0;
            double radius=Math.Max(p.RadiusPixels,4);
            for(int y=0;y<CaptureHeight;y++){
                for(int x=0;x<CaptureWidth;x++){
                    int i=(y*CaptureWidth+x)*3;
                    float r=pixels[i],g=pixels[i+1],b=pixels[i+2];
                    if(float.IsNaN(r)||float.IsNaN(g)||float.IsNaN(b)||float.IsInfinity(r)||float.IsInfinity(g)||float.IsInfinity(b)){nonFinite++;continue;}
                    float luminance=0.2126f*r+0.7152f*g+0.0722f*b;
                    if(luminance>0.01f){
                        lit++;
                        // 行は下から上なので、画面座標（上から下）へ直します。
                        double dx=x+0.5-p.X,dy=(CaptureHeight-1-y)+0.5-p.Y;
                        if(dx*dx+dy*dy<=radius*radius*1.2){litNearFocus++;}
                    }
                }
            }
            bool passed=nonFinite==0&&litNearFocus>0;
            if(passed){job.Passed++;}else{job.Failed++;}
            string line=FormattableString.Invariant($"{label} {CosmicCatalog.All[focus].Id}: {(passed?"PASS":"FAIL")} nonFinite={nonFinite} lit={lit} litNearFocus={litNearFocus} focusPx=({p.X:0},{p.Y:0}) r={p.RadiusPixels:0.0}");
            File.WriteAllText(job.Folder+"/"+label+".txt",line+"\npng="+png+"\n");
            return line;
        }

        /// <summary>Main Camera を 1920x1080 の RenderTexture へ描画し PNG で保存します（UI Toolkit の HUD とラベルは含みません）。</summary>
        /// <summary>
        /// Edit Mode のまま、開いている CosmicScale の主カメラで撮ります（Logs/CosmicScale/Captures/&lt;label&gt;.png）。
        /// </summary>
        private static string EditGrab(string label){
            if(EditorApplication.isPlaying){throw new InvalidOperationException("Edit Mode で使います（Play 中は grab）。");}
            foreach(char c in label){if(!char.IsLetterOrDigit(c)&&c!='-'&&c!='_'&&c!='.'){throw new ArgumentException("名前は英数字・-・_・.のみです。");}}
            CosmicScaleDirector director=UnityEngine.Object.FindAnyObjectByType<CosmicScaleDirector>();
            Camera camera=director!=null?director.RenderCamera:null;
            if(camera==null){throw new InvalidOperationException("CosmicScale の主カメラがありません。");}
            // Edit Mode の進行役が選んでいる段（Inspector のスライダー・editu。主カメラの姿勢はその段）の global を、時間 0 で書いてから撮ります
            // （時間を固定するので、シェーダーの変更の前後を画素で比べられる）。
            var state=new CosmicShotState(CosmicCatalog.Count);
            CosmicShot.Evaluate(CosmicLayout.Default,director.U,state);
            CosmicScaleDirector.WriteGlobals(state,0,new Vector4[CosmicScaleDirector.MaxBodies]);
            return "editgrab="+RenderPng(camera,LogFolder+"/Captures",label);
        }


        internal static string RenderPng(Camera camera,string folder,string label){
            var target=new RenderTexture(CaptureWidth,CaptureHeight,24,RenderTextureFormat.ARGB32){name="CosmicScaleCapture"};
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

        /// <summary>黒背景（星空なし）・ポストエフェクトなしで浮動小数の線形値として描画し、RGB 配列（行は下から上）を返します。</summary>
        internal static float[] RenderLinear(Camera camera){
            var target=new RenderTexture(CaptureWidth,CaptureHeight,24,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear){name="CosmicScaleMetrics"};
            RenderTexture previous=camera.targetTexture;CameraClearFlags flags=camera.clearFlags;Color background=camera.backgroundColor;
            var cameraData=camera.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            bool postProcessing=cameraData!=null&&cameraData.renderPostProcessing;
            try{
                camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.black;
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

        private static void RunTests(){
            var api=ScriptableObject.CreateInstance<TestRunnerApi>();
            var callbacks=new TestCallbacks(api);
            api.RegisterCallbacks(callbacks);
            api.Execute(new ExecutionSettings(
                new Filter{testMode=TestMode.EditMode,assemblyNames=new[]{"Omni.Demo.Tests"},testNames=new[]{"Omni.CosmicScale.Tests"}},
                new Filter{testMode=TestMode.EditMode,groupNames=RelatedTests}));
        }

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
