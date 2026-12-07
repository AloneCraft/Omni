using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VirtualGeometry.World;

namespace VirtualGeometry.Omni.Editor{
    /// <summary>
    /// 精度シーン（MoonContactPrecision、PlanePrecision）を Play Mode で動かして確かめる。共有の Editor から、開発用の自動化コマンド
    /// <c>precision-check:moon</c>、<c>precision-check:plane</c>（<c>Tools/Invoke-OmniOpenEditorCommand.ps1</c>）で始める。
    /// Play の開始でドメインが再読み込みされるので、要求は SessionState に残し、再読み込みの後の <see cref="Resume"/> が続きを行う。
    /// 結果は <c>TestResults/VirtualGeometry/PrecisionScenes/&lt;名前&gt;/</c> の <c>result.txt</c>（1 行 1 項目）と、撮影した PNG。終わると Play を止める。
    /// 撮影は実際の URP の StandardRequest（<see cref="PrecisionCapture"/>）。画像ごとに「対象が実際に描かれているか」の画素数を数えて残す
    /// （背景だけの画像を比較の証拠にしない）。
    /// </summary>
    public static partial class PrecisionSceneChecks{
        public const string Results="TestResults/VirtualGeometry/PrecisionScenes";
        private const string RequestKey="PrecisionSceneChecks.Request";
        private const double TimeoutSeconds=1800;
        private static IEnumerator routine;
        private static string name;
        private static double started;
        private static StringBuilder report;
        private static string directory;
        private static bool failed;

        /// <summary>開発用コマンドの入口（反射で呼ばれる）。Scene を開いて Play を始める。結果は result.txt。</summary>
        public static string Start(string request){
            request=(request??string.Empty).Trim().ToLowerInvariant();
            if(request=="state"){return DescribeState();}
            if(request.StartsWith("mesh-bench-",StringComparison.Ordinal)){return MeshBench.Start(request);}
            if(request=="build-mesh-player"){return MeshPlayerSceneBuilder.Build();}
            if(request=="build"){
                // 2 つのシーンを作り直す(材質・物体の構成を変えたあと)。保存していない Scene があれば何もしない。
                if(EditorApplication.isPlayingOrWillChangePlaymode){return "Play Mode 中は作り直せません。";}
                for(int i=0;i<UnityEngine.SceneManagement.SceneManager.sceneCount;i++){
                    if(UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).isDirty){return "保存していない Scene があります。";}
                }
                MoonContactSceneBuilder.BuildScene();
                PlanePrecisionSceneBuilder.BuildScene();
                VirtualObjectLadderSceneBuilder.BuildScene();
                return "built "+MoonContactSceneBuilder.ScenePath+", "+PlanePrecisionSceneBuilder.ScenePath+" and "+VirtualObjectLadderSceneBuilder.ScenePath;
            }
            bool playOnly=request.EndsWith("-play",StringComparison.Ordinal);
            if(playOnly){request=request.Substring(0,request.Length-"-play".Length);}
            if(request!="moon"&&request!="plane"&&request!="plane-far"&&request!="plane-scale"&&request!="plane-center"&&request!="vo"){return "unknown request: "+request+" (moon | plane | plane-far | plane-scale | vo | moon-play | plane-play | vo-play | state)";}
            if(EditorApplication.isPlayingOrWillChangePlaymode){return "Play Mode 中は始められません。";}
            for(int i=0;i<UnityEngine.SceneManagement.SceneManager.sceneCount;i++){
                UnityEngine.SceneManagement.Scene loaded=UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if(loaded.isDirty){return "保存していない Scene があります: "+loaded.name;}
            }
            bool isMoon=request=="moon";
            bool isLadder=request=="vo";
            string scenePath=isLadder?VirtualObjectLadderSceneBuilder.ScenePath:isMoon?MoonContactSceneBuilder.ScenePath:PlanePrecisionSceneBuilder.ScenePath;
            ScaleComparisonPipeline.Ensure();
            if(AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath)==null){
                if(isLadder){VirtualObjectLadderSceneBuilder.BuildScene();}else if(isMoon){MoonContactSceneBuilder.BuildScene();}else{PlanePrecisionSceneBuilder.BuildScene();}
            }
            EditorSceneManager.OpenScene(scenePath,OpenSceneMode.Single);
            if(playOnly){
                // 確認の手順は走らせず、Play したままにする(OS 入力で操作して、state で読む)。
                EditorApplication.EnterPlaymode();
                return "playing "+request+" (no routine); read with precision-check:state";
            }
            Directory.CreateDirectory(Results+"/"+request);
            File.WriteAllText(Results+"/"+request+"/result.txt","RUNNING\n");
            SessionState.SetString(RequestKey,request);
            // Play の開始でドメインを再読み込みしない設定(Enter Play Mode Options)のときは Resume が走らないので、状態の変化でも始める。
            EditorApplication.playModeStateChanged-=OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged+=OnPlayModeStateChanged;
            EditorApplication.EnterPlaymode();
            return "started "+request+"; read "+Results+"/"+request+"/result.txt";
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange change){
            if(change==PlayModeStateChange.EnteredPlayMode){Resume();}
        }

        /// <summary>Play 中のシーンの状態（HUD の本文、視点、接触の組、ボタンの画面位置）を文字列で返す。OS 入力の結果の確認用。</summary>
        public static string DescribeState(){
            if(!EditorApplication.isPlaying){return "not playing";}
            var text=new StringBuilder();
            var moon=UnityEngine.Object.FindAnyObjectByType<MoonContactDemo>();
            if(moon!=null){
                text.Append("scene=moon initialized=").Append(moon.IsInitialized).Append(" pair=").Append(moon.Pair)
                    .Append(" camera=").Append(moon.CameraPosition.x.ToString("R",CultureInfo.InvariantCulture)).Append(',').Append(moon.CameraPosition.y.ToString("R",CultureInfo.InvariantCulture)).Append(',').Append(moon.CameraPosition.z.ToString("R",CultureInfo.InvariantCulture))
                    .Append(" viewDistance=").Append(moon.ViewDistance.ToString("R",CultureInfo.InvariantCulture)).Append('\n');
                AppendHud(text,moon.Hud,MoonContactDemo.ButtonNames);
            }
            var ladder=UnityEngine.Object.FindAnyObjectByType<VirtualObjectLadderDemo>();
            if(ladder!=null){
                text.Append("scene=vo initialized=").Append(ladder.IsInitialized).Append(" focus=").Append(ladder.Focus).Append(" distance=").Append(ladder.Distance.ToString("R",CultureInfo.InvariantCulture))
                    .Append(" fov=").Append(ladder.FovDegrees.ToString("R",CultureInfo.InvariantCulture)).Append(" auto=").Append(ladder.AutoRun).Append(" slow=").Append(ladder.SlowPrepare).Append(" failure=").Append(ladder.FailureActive).Append(" radial=").Append(ladder.RadialActive).Append('\n');
                AppendHud(text,ladder.Hud,VirtualObjectLadderLayout.ButtonNames);
            }
            var plane=UnityEngine.Object.FindAnyObjectByType<PlanePrecisionDemo>();
            if(plane!=null){
                text.Append("scene=plane side=").Append(plane.Side).Append(" ballX=").Append(plane.BallX.ToString("R",CultureInfo.InvariantCulture)).Append(" embedUnits=").Append(plane.EmbedUnits).Append('\n');
                AppendHud(text,plane.Hud,PlanePrecisionDemo.ButtonNames);
            }
            return text.ToString();
        }

        private static void AppendHud(StringBuilder text,PrecisionHud hud,string[] buttons){
            if(hud==null||!hud.IsBuilt){text.Append("hud not built\n");return;}
            if(hud.TryGetPanelRect(out Rect panel)){text.Append("hudPanel=").Append(panel.ToString()).Append('\n');}
            foreach(string name in buttons){
                if(hud.TryGetButtonScreenCenter(name,out Vector2 center)){text.Append("button[").Append(name).Append("]=").Append(center.x.ToString("0.0",CultureInfo.InvariantCulture)).Append(',').Append(center.y.ToString("0.0",CultureInfo.InvariantCulture)).Append('\n');}
                else{text.Append("button[").Append(name).Append("]=unavailable\n");}
            }
            text.Append("screen=").Append(Screen.width).Append('x').Append(Screen.height).Append('\n');
            text.Append("body: ").Append(hud.BodyText.Replace("\n"," | ")).Append('\n');
        }

        [InitializeOnLoadMethod]
        private static void Resume(){
            string request=SessionState.GetString(RequestKey,string.Empty);
            if(string.IsNullOrEmpty(request)||!EditorApplication.isPlayingOrWillChangePlaymode||routine!=null){return;}
            name=request;
            directory=Results+"/"+request;
            Directory.CreateDirectory(directory);
            report=new StringBuilder();
            failed=false;
            started=EditorApplication.timeSinceStartup;
            routine=Flatten(request=="vo"?LadderRoutine():request=="moon"?MoonRoutine():PlaneRoutine(request));
            EditorApplication.update+=Tick;
        }

        // 手順の中の `yield return Wait(...)` のように、IEnumerator を yield したら、その中身を最後まで進めてから続ける
        // （Tick は最上位の MoveNext しか呼ばないので、入れ子を展開しないと待ちが 1 フレームで終わる）。
        private static IEnumerator Flatten(IEnumerator root){
            var stack=new Stack<IEnumerator>();
            stack.Push(root);
            while(stack.Count>0){
                IEnumerator top=stack.Peek();
                if(!top.MoveNext()){stack.Pop();continue;}
                if(top.Current is IEnumerator inner){stack.Push(inner);continue;}
                yield return null;
            }
        }

        private static void Tick(){
            try{
                if(EditorApplication.timeSinceStartup-started>TimeoutSeconds){throw new TimeoutException("precision check timeout");}
                if(!routine.MoveNext()){Finish(null);}
            }catch(Exception error){
                Finish(error);
            }
        }

        private static void Finish(Exception error){
            EditorApplication.update-=Tick;
            EditorApplication.playModeStateChanged-=OnPlayModeStateChanged;
            routine=null;
            SessionState.EraseString(RequestKey);
            if(error!=null){failed=true;Line("EXCEPTION",error.ToString().Replace("\n"," | "));}
            Line("UTC",DateTime.UtcNow.ToString("O",CultureInfo.InvariantCulture));
            Line("GPU",SystemInfo.graphicsDeviceName+" "+SystemInfo.graphicsDeviceType);
            Line("RESULT",failed?"FAILED":"PASSED");
            File.WriteAllText(directory+"/result.txt",report.ToString());
            EditorApplication.isPlaying=false;
        }

        private static void Line(string key,string value){
            report.Append(key).Append('=').Append(value).Append('\n');
        }

        private static void Check(string label,bool condition,string detail){
            Line("CHECK "+label,(condition?"ok":"FAIL")+" "+detail);
            if(!condition){failed=true;}
        }

        private static string F(double value,string format="0.000000")=>value.ToString(format,CultureInfo.InvariantCulture);

        private static IEnumerator Wait(double seconds){
            double until=EditorApplication.timeSinceStartup+seconds;
            while(EditorApplication.timeSinceStartup<until){yield return null;}
        }

        /// <summary>画像の色の分類（背景、赤い線、緑、青、灰）の画素数。対象が描かれているかの証拠。</summary>
        public struct ImageCounts{
            public int Total,Dark,Red,Green,Blue,Grey,White,CenterLit;
        }

        public static ImageCounts Count(Color32[] pixels){
            var counts=new ImageCounts{Total=pixels.Length};
            foreach(Color32 c in pixels){
                int max=Math.Max(c.r,Math.Max(c.g,c.b)),min=Math.Min(c.r,Math.Min(c.g,c.b));
                if(max<40){counts.Dark++;continue;}
                if(c.r>190&&c.g<100&&c.b<100){counts.Red++;continue;}
                if(max-min<22){if(max>200){counts.White++;}else{counts.Grey++;}continue;}
                if(c.g>c.r+15&&c.g>=c.b){counts.Green++;continue;}
                if(c.b>c.r+20&&c.b>c.g){counts.Blue++;}
            }
            // 画面中央（1280×720 の 240×240）の、暗くない画素の数。ボールは中央を覆うので、光と反対側（暗い側）を向いていて赤が出ない回でも、描かれていることが分かる。
            counts.CenterLit=0;
            if(pixels.Length==1280*720){
                for(int y=240;y<480;y++){for(int x=520;x<760;x++){Color32 c=pixels[y*1280+x];if(Math.Max(c.r,Math.Max(c.g,c.b))>=40){counts.CenterLit++;}}}
            }
            return counts;
        }

        private static string Describe(ImageCounts counts){
            return "dark="+counts.Dark+" red="+counts.Red+" green="+counts.Green+" blue="+counts.Blue+" grey="+counts.Grey+" white="+counts.White+" centerLit="+counts.CenterLit+" total="+counts.Total;
        }

        private static Texture2D Shoot(Camera camera,int width,int height,string file){
            Texture2D image=PrecisionCapture.Capture(camera,width,height);
            File.WriteAllBytes(directory+"/"+file,image.EncodeToPNG());
            return image;
        }

        // ---- 月 ----

        private static IEnumerator MoonRoutine(){
            Line("SCENE",UnityEngine.SceneManagement.SceneManager.GetActiveScene().path);
            var demo=UnityEngine.Object.FindAnyObjectByType<MoonContactDemo>();
            if(demo==null){throw new InvalidOperationException("MoonContactDemo がありません。");}
            Camera camera=demo.GetComponent<Camera>();
            int waited=0;
            while(!demo.IsInitialized){
                if(waited++>3000){throw new TimeoutException("MoonContactDemo が初期化されません: "+(demo.Failure??"(理由なし)"));}
                yield return null;
            }
            Line("PLAYING",Application.isPlaying.ToString());
            Line("INITIALIZED_FRAMES",waited.ToString(CultureInfo.InvariantCulture));
            Line("ORDINARY_SEPARATION_M",F(demo.OrdinarySeparationMeters,"R"));
            Line("ORDINARY_MESH_GAP_M",F(demo.MeshGapMeters,"R"));
            Check("ordinary separation solved",demo.OrdinarySeparationSolved,"");
            Check("demo failure empty",string.IsNullOrEmpty(demo.Failure),demo.Failure??"");
            foreach(MoonContactPair pair in new[]{MoonContactPair.OrdinaryAndVgA,MoonContactPair.VgAAndVgB}){
                foreach(double distance in MoonContactDemo.DistancePresets){
                    string label=pair+"_"+distance.ToString("0.#",CultureInfo.InvariantCulture)+"m";
                    demo.Teleport(pair,distance);
                    demo.Apply();
                    // VG の Cell が揃うまで待つ(階層 26 まで細分される)。
                    yield return Wait(6);
                    for(int i=0;i<30;i++){demo.Apply();yield return null;}
                    Texture2D image=Shoot(camera,1280,720,label+".png");
                    ImageCounts counts=Count(image.GetPixels32());
                    UnityEngine.Object.DestroyImmediate(image);
                    MoonContactReport report=demo.BuildReport();
                    Line("SHOT "+label,Describe(counts));
                    Line("REPORT "+label,"gap_mm="+F(report.GapMeters*1000)+" centerDistance="+F(report.CenterDistance,"R")+" viewpointToContact="+F(report.ViewpointToContact,"R")+" ballToContact="+F(report.BallToContact,"R")
                        +" ballToFirst_mm="+F(report.BallToFirstSurface*1000)+" ballToSecond_mm="+F(report.BallToSecondSurface*1000));
                    Line("VG "+label,"A drawn="+demo.VgA.LastDrawnCells+" notReady="+demo.VgA.LastNotReadyCells+" used="+demo.VgA.UsedSlots+" | B drawn="+demo.VgB.LastDrawnCells+" notReady="+demo.VgB.LastNotReadyCells+" used="+demo.VgB.UsedSlots);
                    Check(label+" not black",counts.Dark<counts.Total*0.97,"dark fraction "+F((double)counts.Dark/counts.Total,"0.000"));
                    if(distance<=1){Check(label+" ball drawn (centre not dark)",counts.CenterLit>=10000,"centerLit="+counts.CenterLit+" red="+counts.Red);}
                    Check(label+" gap ~ 0 (<1 µm)",Math.Abs(report.GapMeters)<1e-6,"gap_mm="+F(report.GapMeters*1000));
                }
            }
            // 全景: 3 つの月の全体を太陽の側から見る。水平に見る接触点の近くでは上の月の面が光の反対を向いて暗いので、月が描かれていることはこの絵で確かめる。
            demo.Overview();
            demo.Apply();
            yield return Wait(8);
            for(int i=0;i<30;i++){demo.Apply();yield return null;}
            Texture2D overview=Shoot(camera,1280,720,"Overview.png");
            ImageCounts overviewCounts=Count(overview.GetPixels32());
            UnityEngine.Object.DestroyImmediate(overview);
            Line("SHOT Overview",Describe(overviewCounts));
            Line("VG Overview","A drawn="+demo.VgA.LastDrawnCells+" used="+demo.VgA.UsedSlots+" | B drawn="+demo.VgB.LastDrawnCells+" used="+demo.VgB.UsedSlots);
            double fraction=0.005*overviewCounts.Total;
            Check("Overview ordinary moon drawn (grey)",overviewCounts.Grey>fraction,"grey="+overviewCounts.Grey);
            Check("Overview VG A drawn (green)",overviewCounts.Green>fraction,"green="+overviewCounts.Green);
            Check("Overview VG B drawn (blue)",overviewCounts.Blue>fraction,"blue="+overviewCounts.Blue);
        }

        // ---- 平面 ----

        // mode: plane（食い込みの量とガタつき）、plane-far（内側の辺から遠い位置）、plane-scale（面の倍率）。
        private static IEnumerator PlaneRoutine(string mode){
            if(mode=="plane-scale"||mode=="plane-center"){return PlaneScaleRoutine(mode);}
            return PlaneBasicRoutine(mode);
        }

        private static IEnumerator PlaneScaleRoutine(string mode){
            var demo=UnityEngine.Object.FindAnyObjectByType<PlanePrecisionDemo>();
            if(demo==null){throw new InvalidOperationException("PlanePrecisionDemo がありません。");}
            Camera camera=demo.GetComponent<Camera>();
            int waited=0;
            while(!demo.IsInitialized){
                if(waited++>3000){throw new TimeoutException("PlanePrecisionDemo が初期化されません: "+(demo.Failure??"(理由なし)"));}
                yield return null;
            }
            Line("SCENE",UnityEngine.SceneManagement.SceneManager.GetActiveScene().path);
            demo.SetCamera(0,PlanePrecisionDemo.DefaultPitch,PlanePrecisionDemo.DefaultCameraDistance);
            demo.SetEmbed(100);
            // 面の倍率 N（一辺 10 m × N）を 10^5、10^6、10^7 にして、内側の辺から離れた位置で、指示 10 mm の食い込みの面の高さを測る。
            // さらに、左の面を細かく分けた版（一辺 100 quad = 1 quad が 1/10）でも測り、誤差が三角形の大きさで決まるかを見る（精度の原因の確認）。
            foreach(int subdivisions in mode=="plane-center"?new[]{10}:new[]{10,100}){
            foreach(double scale in mode=="plane-center"?new[]{1e6,1e7}:new[]{1e5,1e6,1e7}){
                for(int side=0;side<(mode=="plane-center"?1:2);side++){
                    var which=(PlaneSide)side;
                    if(subdivisions==100&&(scale<1e6||side==1)){continue;}
                    demo.SetLeftSubdivisions(subdivisions);
                    demo.SetScales(scale,scale);
                    yield return Wait(4);
                    foreach(double far in mode=="plane-center"?new[]{demo.Layout.FaceSize(which)*0.5,demo.Layout.FaceSize(which)*0.499,demo.Layout.FaceSize(which)*0.45,demo.Layout.FaceSize(which)*0.25,demo.Layout.FaceSize(which)*0.1}:new[]{1.37,30.0,1000.0,30000.0,1000000.0,25000000.0}){
                        if(mode!="plane-center"&&far>demo.Layout.FaceSize(which)*0.45){continue;}
                        demo.GoToSide(which,far);
                        yield return Wait(2.5);
                        for(int i=0;i<10;i++){yield return null;}
                        string label="N"+scale.ToString("0e0",CultureInfo.InvariantCulture)+(subdivisions==10?"":"_fine")+"_"+which+"_"+far.ToString("0");
                        demo.MeasureImagePath=directory+"/"+label+"_measure.png";
                        PlanePixelMeter.Result result=demo.MeasureNow();
                        demo.MeasureImagePath=null;
                        Texture2D view=Shoot(camera,1280,720,label+"_view.png");
                        ImageCounts counts=Count(view.GetPixels32());
                        UnityEngine.Object.DestroyImmediate(view);
                        Line("SCALE "+label,"x="+F(demo.BallX,"0.000")+" valid="+result.Valid+" boundary_mm="+F(result.BoundaryHeightMeters*1000)+" columns="+result.Columns+"/"+result.BoundaryColumns+" scatter_mm="+F(result.ScatterMeters*1000)+" spread_mm="+F(result.SpreadMeters*1000)+" planeFraction="+F(result.PlaneFraction,"0.0000")+" "+(result.Reason??"")+" | "+Describe(counts));
                    }
                }
            }
            }
            demo.SetLeftSubdivisions(10);
        }

        private static IEnumerator PlaneBasicRoutine(string mode){
            Line("SCENE",UnityEngine.SceneManagement.SceneManager.GetActiveScene().path);
            var demo=UnityEngine.Object.FindAnyObjectByType<PlanePrecisionDemo>();
            if(demo==null){throw new InvalidOperationException("PlanePrecisionDemo がありません。");}
            Camera camera=demo.GetComponent<Camera>();
            int waited=0;
            while(!demo.IsInitialized){
                if(waited++>3000){throw new TimeoutException("PlanePrecisionDemo が初期化されません: "+(demo.Failure??"(理由なし)"));}
                yield return null;
            }
            Line("PLAYING",Application.isPlaying.ToString());
            Check("demo failure empty",string.IsNullOrEmpty(demo.Failure),demo.Failure??"");
            foreach(PlaneSide side in new[]{PlaneSide.Left,PlaneSide.Right}){
                demo.GoToSide(side);
                demo.SetCamera(0,PlanePrecisionDemo.DefaultPitch,PlanePrecisionDemo.DefaultCameraDistance);
                demo.SetEmbed(0);
                yield return Wait(5);
                foreach(long units in mode=="plane"?new long[]{0,10,30,100,300,600}:new long[0]){
                    demo.SetEmbed(units);
                    yield return Wait(1.5);
                    for(int i=0;i<10;i++){yield return null;}
                    string label=side+"_embed"+units;
                    // 見せる絵(三人称)。
                    Texture2D view=Shoot(camera,1280,720,label+"_view.png");
                    ImageCounts viewCounts=Count(view.GetPixels32());
                    UnityEngine.Object.DestroyImmediate(view);
                    PlanePixelMeter.Result result=demo.MeasureNow();
                    Line("SHOT "+label,Describe(viewCounts));
                    Line("MEASURE "+label,"valid="+result.Valid+" boundary_mm="+F(result.BoundaryHeightMeters*1000)+" columns="+result.Columns+" mm/px="+F(result.MetersPerPixel*1000)+" spread_mm="+F(result.SpreadMeters*1000)+" pitch="+F(demo.LastMeasurePitch,"0.00")+" reason="+(result.Reason??""));
                    Check(label+" ball drawn",viewCounts.Red>=50,"red="+viewCounts.Red);
                    Check(label+" face drawn",(side==PlaneSide.Left?viewCounts.Blue:viewCounts.Green)>20000,"blue="+viewCounts.Blue+" green="+viewCounts.Green);
                }
                // 端から遠い位置(1 km、100 km、面の中央 500 km)で、食い込み 10 mm の面の高さを測る。
                demo.SetEmbed(100);
                foreach(double far in mode=="plane-far"?new[]{1.37,3.0,10.0,30.0,100.0,300.0,1000.0,3000.0,10000.0,30000.0,100000.0,300000.0,499000.0}:new double[0]){
                    demo.GoToSide(side,far);
                    yield return Wait(2);
                    for(int i=0;i<10;i++){yield return null;}
                    demo.MeasureImagePath=directory+"/"+side+"_far"+far.ToString("0.##")+"_measure.png";
                    PlanePixelMeter.Result farResult=demo.MeasureNow();
                    demo.MeasureImagePath=null;
                    Texture2D farView=Shoot(camera,1280,720,side+"_far"+far.ToString("0")+"_view.png");
                    ImageCounts farCounts=Count(farView.GetPixels32());
                    UnityEngine.Object.DestroyImmediate(farView);
                    Line("FAR "+side+"_"+far.ToString("0"),"x="+F(demo.BallX,"0.000")+" valid="+farResult.Valid+" boundary_mm="+F(farResult.BoundaryHeightMeters*1000)+" columns="+farResult.Columns+" spread_mm="+F(farResult.SpreadMeters*1000)+" planeFraction="+F(farResult.PlaneFraction,"0.0000")+" "+(farResult.Reason??"")+" | "+Describe(farCounts));
                }
                demo.GoToSide(side);
                // ガタつき: ボールを x に細かく動かして(食い込み 10 mm)、描画上の面の高さがどう動くかを測る。
                demo.SetEmbed(100);
                var heights=new List<double>();
                double baseX=demo.BallX;
                for(int step=0;step<(mode=="plane"?12:0);step++){
                    demo.SetBallPosition(baseX+step*0.0007,demo.BallZ);
                    yield return Wait(0.5);
                    PlanePixelMeter.Result result=demo.MeasureNow();
                    if(result.Valid){heights.Add(result.BoundaryHeightMeters);}
                    Line("JITTER "+side+"_"+step,"x="+F(demo.BallX,"0.0000")+" valid="+result.Valid+" boundary_mm="+F(result.BoundaryHeightMeters*1000)+" "+(result.Reason??""));
                }
                if(heights.Count>0){
                    double low=double.PositiveInfinity,high=double.NegativeInfinity,sum=0;
                    foreach(double h in heights){low=Math.Min(low,h);high=Math.Max(high,h);sum+=h;}
                    Line("JITTER_SUMMARY "+side,"n="+heights.Count+" min_mm="+F(low*1000)+" max_mm="+F(high*1000)+" mean_mm="+F(sum/heights.Count*1000)+" range_mm="+F((high-low)*1000));
                }else if(mode=="plane"){
                    Check(side+" jitter measurable",false,"測定できた回が 0");
                }
            }
        }
    }
}
