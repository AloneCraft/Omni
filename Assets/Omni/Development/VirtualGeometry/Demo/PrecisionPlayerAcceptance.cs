using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace VirtualGeometry.Omni{
    /// <summary>
    /// 月の接触・平面の精度シーンを、Player（Windows D3D12、WebGPU）で確かめる受入。<c>PrecisionSceneChecks</c>（Editor）と同じ手順を実行時に行う。
    /// 起動: Windows は <c>-precision-acceptance moon|plane</c>（出力先は <c>-precision-output &lt;フォルダー&gt;</c>、既定は persistentDataPath）。
    /// WebGPU は URL に <c>?precision-acceptance=moon|plane</c>（結果は console の <c>[PrecisionAcceptance]</c> 行）。
    /// 対象が実際に描かれているか（画素の分類）を数えて残す。Windows は終わると終了する（終了コード 0 = 合格、1 = 不合格）。
    /// </summary>
    public sealed class PrecisionPlayerAcceptance:MonoBehaviour{
        public const string Prefix="[PrecisionAcceptance] ";
        private const string MoonScene="MoonContactPrecision";
        private const string PlaneScene="PlanePrecision";
        private const string MeshScene="MeshPlayer";
        private readonly StringBuilder report=new StringBuilder();
        private bool failed;
        private string request;
        private string output;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap(){
            string request=ReadRequest();
            if(string.IsNullOrEmpty(request)){return;}
            var host=new GameObject("PrecisionPlayerAcceptance");
            DontDestroyOnLoad(host);
            var acceptance=host.AddComponent<PrecisionPlayerAcceptance>();
            acceptance.request=request;
            acceptance.output=ReadValue("-precision-output","precision-output")??Application.persistentDataPath;
            acceptance.StartCoroutine(acceptance.Run());
        }

        private static string ReadRequest(){
            return ReadValue("-precision-acceptance","precision-acceptance");
        }

        // コマンド引数（-name value）か、URL の query（name=value）から読む。
        private static string ReadValue(string argument,string query){
            string[] args=Environment.GetCommandLineArgs();
            for(int i=0;i+1<args.Length;i++){if(args[i]==argument){return args[i+1];}}
            string url=Application.absoluteURL;
            if(!string.IsNullOrEmpty(url)){
                int q=url.IndexOf('?');
                if(q>=0){
                    foreach(string pair in url.Substring(q+1).Split('&')){
                        int eq=pair.IndexOf('=');
                        if(eq>0&&pair.Substring(0,eq)==query){return Uri.UnescapeDataString(pair.Substring(eq+1));}
                    }
                }
            }
            return null;
        }

        private void Line(string key,string value){
            report.Append(key).Append('=').Append(value).Append('\n');
            Debug.Log(Prefix+key+"="+value);
        }

        private void Check(string label,bool condition,string detail){
            Line("CHECK "+label,(condition?"ok":"FAIL")+" "+detail);
            if(!condition){failed=true;}
        }

        private static string F(double value,string format="0.000000")=>value.ToString(format,CultureInfo.InvariantCulture);

        private IEnumerator Wait(float seconds){
            float until=Time.realtimeSinceStartup+seconds;
            while(Time.realtimeSinceStartup<until){yield return null;}
        }

        private IEnumerator Run(){
            Line("REQUEST",request);
            Line("PLATFORM",Application.platform+" "+SystemInfo.graphicsDeviceType+" "+SystemInfo.graphicsDeviceName);
            string target=request=="moon"?MoonScene:request=="mesh"?MeshScene:PlaneScene;
            if(SceneManager.GetActiveScene().name!=target){
                AsyncOperation load=SceneManager.LoadSceneAsync(target);
                if(load==null){Check("scene "+target,false,"cannot load");}
                else{while(!load.isDone){yield return null;}}
            }
            yield return Wait(2);
            IEnumerator routine=request=="moon"?MoonRoutine():request=="mesh"?MeshRoutine():PlaneRoutine();
            while(true){
                bool more;
                try{more=routine.MoveNext();}
                catch(Exception exception){failed=true;Line("EXCEPTION",exception.ToString().Replace("\n"," | "));break;}
                if(!more){break;}
                yield return routine.Current;
            }
            Line("RESULT",failed?"FAILED":"PASSED");
            Finish();
        }

        private void Finish(){
            try{
                Directory.CreateDirectory(output);
                File.WriteAllText(Path.Combine(output,"result-"+request+".txt"),report.ToString());
            }catch(Exception exception){
                // WebGL は書けない。console の行が結果。
                Debug.Log(Prefix+"result file not written: "+exception.Message);
            }
            if(Application.platform==RuntimePlatform.WindowsPlayer){Application.Quit(failed?1:0);}
        }

        // ---- 画像 ----

        private struct Counts{public int Total,Dark,Red,Green,Blue,Grey,White,CenterLit;}

        private static Counts Count(Color32[] pixels){
            var counts=new Counts{Total=pixels.Length};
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

        private static string Describe(Counts c)=>"dark="+c.Dark+" red="+c.Red+" green="+c.Green+" blue="+c.Blue+" grey="+c.Grey+" white="+c.White+" centerLit="+c.CenterLit+" total="+c.Total;

        /// <summary>WebGPU は同期の ReadPixels を持たない（"Texture Readback is not supported by WebGPU"）ので、非同期の読み戻しで撮る。</summary>
        private static bool SyncReadbackAvailable=>SystemInfo.graphicsDeviceType!=UnityEngine.Rendering.GraphicsDeviceType.WebGPU;

        private IEnumerator ShootInto(Camera camera,string name,Action<Counts> done){
            if(SyncReadbackAvailable){done(this.Shoot(camera,name));yield break;}
            Texture2D image=null;
            yield return PrecisionCapture.CaptureAsync(camera,1280,720,result=>image=result);
            if(image==null){throw new InvalidOperationException("非同期の読み戻しに失敗しました。");}
            try{done(Count(image.GetPixels32()));}finally{Destroy(image);}
        }

        private Counts Shoot(Camera camera,string name){
            Texture2D image=PrecisionCapture.Capture(camera,1280,720);
            try{
                try{File.WriteAllBytes(Path.Combine(output,request+"-"+name+".png"),image.EncodeToPNG());}catch(Exception){/* WebGL は書けない */}
                return Count(image.GetPixels32());
            }finally{Destroy(image);}
        }

        // ---- ビルド済み mesh(階層選択・streaming・影・遮蔽)----

        private IEnumerator LogStatistics(string label,VirtualizedGeometry.VirtualGeometryRenderer renderer,Camera camera){
            bool done=false;uint[] values=null;
            renderer.DiagnosticRequestStatistics(camera,v=>{values=v;done=true;});
            float until=Time.realtimeSinceStartup+5;
            while(!done&&Time.realtimeSinceStartup<until){yield return null;}
            Line("STATS "+label,values==null?"unavailable":"considered="+values[0]+" frustumCulled="+values[1]+" occlusionCulled="+values[2]+" drawn="+values[3]);
            bool argumentsDone=false;uint[] rows=null;
            renderer.DiagnosticRequestArguments(camera,v=>{rows=v;argumentsDone=true;});
            until=Time.realtimeSinceStartup+5;
            while(!argumentsDone&&Time.realtimeSinceStartup<until){yield return null;}
            Line("ARGS "+label,rows==null?"unavailable":"first(vertexCount,instanceCount,startVertex,startInstance)="+string.Join(",",new System.ArraySegment<uint>(rows,0,4))+" second="+string.Join(",",new System.ArraySegment<uint>(rows,rows.Length/2,4)));
        }

        private IEnumerator MeshRoutine(){
            Line("LIMITS","maxComputeBufferInputsCompute="+SystemInfo.maxComputeBufferInputsCompute+" maxComputeWorkGroupSize="+SystemInfo.maxComputeWorkGroupSize+" supportsAsyncGPUReadback="+SystemInfo.supportsAsyncGPUReadback);
            var renderers=FindObjectsByType<VirtualizedGeometry.VirtualGeometryRenderer>(FindObjectsSortMode.None);
            Check("renderers exist",renderers.Length>0,"count="+renderers.Length);
            Camera camera=Camera.main;
            Check("camera exists",camera!=null,"");
            if(renderers.Length==0||camera==null){yield break;}
            // 読み込み(WebGL は HTTP の Range)が終わり、専用描画の項目が出るまで待つ。
            float limit=Time.realtimeSinceStartup+120;float nextLog=0;bool drawn=false;
            while(Time.realtimeSinceStartup<limit){
                drawn=true;
                foreach(var renderer in renderers){if(!renderer.DiagnosticDrewVirtualRecently){drawn=false;}}
                if(drawn){break;}
                if(Time.realtimeSinceStartup>nextLog){nextLog=Time.realtimeSinceStartup+10;Line("WAIT",renderers[0].DiagnosticStatus);}
                yield return null;
            }
            Line("STATUS",renderers[0].DiagnosticStatus);
            Check("virtual geometry drawn",drawn,"status="+renderers[0].DiagnosticStatus);
            // 精細化が進む(streaming)のを待つ。
            yield return Wait(8);
            yield return this.LogStatistics("main view",renderers[0],camera);
            Line("STATUS after refinement",renderers[0].DiagnosticStatus);
            // WebGPU は、撮影用の render texture を初めて使う描画で pipeline を非同期に作るため、最初の 1 枚は描かれないことがある。捨て撮りを 1 枚入れる。
            Counts warmup=default;yield return this.ShootInto(camera,"mesh-warmup",c=>warmup=c);
            Line("SHOT warmup",Describe(warmup));
            yield return Wait(1);
            yield return this.LogStatistics("before capture",renderers[0],camera);
            Counts counts=default;yield return this.ShootInto(camera,"mesh",c=>counts=c);
            Line("SHOT mesh",Describe(counts));
            yield return this.LogStatistics("after capture",renderers[0],camera);
            // 画面中央(1280×720 の 240×240 = 57600 画素)の大半が、物体で明るくなっていること(粗い段でも球は中央を覆う)。
            Check("object drawn",counts.CenterLit>=30000,Describe(counts));
            // 参考: 遮蔽を切った撮影(遮蔽の判定が撮影を壊していないかの比較)。合否には使わない。
            foreach(var renderer in renderers){renderer.SetCullingSettings(true,false);}
            yield return Wait(1);
            Counts noOcclusion=default;yield return this.ShootInto(camera,"mesh-no-occlusion",c=>noOcclusion=c);
            Line("SHOT mesh no occlusion",Describe(noOcclusion));
            foreach(var renderer in renderers){renderer.SetCullingSettings(true,true);}
            Check("still virtual after refinement",renderers[0].DiagnosticDrewVirtualRecently,renderers[0].DiagnosticStatus);
        }

        // ---- 月 ----

        private IEnumerator MoonRoutine(){
            var demo=FindAnyObjectByType<MoonContactDemo>();
            if(demo==null){throw new InvalidOperationException("MoonContactDemo がありません。");}
            Camera camera=demo.GetComponent<Camera>();
            float limit=Time.realtimeSinceStartup+120;
            while(!demo.IsInitialized){
                if(Time.realtimeSinceStartup>limit){throw new TimeoutException("MoonContactDemo が初期化されません: "+(demo.Failure??"(理由なし)"));}
                yield return null;
            }
            Check("ordinary separation solved",demo.OrdinarySeparationSolved,"separation_m="+F(demo.OrdinarySeparationMeters,"R"));
            Check("demo failure empty",string.IsNullOrEmpty(demo.Failure),demo.Failure??"");
            foreach(MoonContactPair pair in new[]{MoonContactPair.OrdinaryAndVgA,MoonContactPair.VgAAndVgB}){
                foreach(double distance in MoonContactDemo.DistancePresets){
                    string label=pair+"_"+distance.ToString("0.#",CultureInfo.InvariantCulture)+"m";
                    demo.Teleport(pair,distance);demo.Apply();
                    yield return Wait(6);
                    for(int i=0;i<30;i++){demo.Apply();yield return null;}
                    Counts counts=default;yield return this.ShootInto(camera,label,c=>counts=c);
                    MoonContactReport report=demo.BuildReport();
                    Line("SHOT "+label,Describe(counts));
                    Line("REPORT "+label,"gap_mm="+F(report.GapMeters*1000)+" ballToContact="+F(report.BallToContact,"R"));
                    Line("VG "+label,"A drawn="+demo.VgA.LastDrawnCells+" notReady="+demo.VgA.LastNotReadyCells+" | B drawn="+demo.VgB.LastDrawnCells+" notReady="+demo.VgB.LastNotReadyCells);
                    Check(label+" not black",counts.Dark<counts.Total*0.97,"dark="+counts.Dark);
                    if(distance<=1){Check(label+" ball drawn (centre not dark)",counts.CenterLit>=10000,"centerLit="+counts.CenterLit+" red="+counts.Red);}
                    Check(label+" gap ~ 0",Math.Abs(report.GapMeters)<1e-6,"gap_mm="+F(report.GapMeters*1000));
                }
            }
            demo.Overview();demo.Apply();
            yield return Wait(8);
            for(int i=0;i<30;i++){demo.Apply();yield return null;}
            Counts overview=default;yield return this.ShootInto(camera,"Overview",c=>overview=c);
            Line("SHOT Overview",Describe(overview));
            double minimum=0.005*overview.Total;
            Check("Overview ordinary moon (grey)",overview.Grey>minimum,"grey="+overview.Grey);
            Check("Overview VG A (green)",overview.Green>minimum,"green="+overview.Green);
            Check("Overview VG B (blue)",overview.Blue>minimum,"blue="+overview.Blue);
        }

        // ---- 平面 ----

        private IEnumerator PlaneRoutine(){
            var demo=FindAnyObjectByType<PlanePrecisionDemo>();
            if(demo==null){throw new InvalidOperationException("PlanePrecisionDemo がありません。");}
            Camera camera=demo.GetComponent<Camera>();
            float limit=Time.realtimeSinceStartup+120;
            while(!demo.IsInitialized){
                if(Time.realtimeSinceStartup>limit){throw new TimeoutException("PlanePrecisionDemo が初期化されません: "+(demo.Failure??"(理由なし)"));}
                yield return null;
            }
            Check("demo failure empty",string.IsNullOrEmpty(demo.Failure),demo.Failure??"");
            // 実験用: ?vg-target-pixels=N（または -vg-target-pixels N）で VG の面の細かさ（目標の画素）を変える（WebGPU の pool が小さいときの切り分け）。
            string pixelsText=ReadValue("-vg-target-pixels","vg-target-pixels");
            if(!string.IsNullOrEmpty(pixelsText)&&float.TryParse(pixelsText,System.Globalization.NumberStyles.Float,CultureInfo.InvariantCulture,out float pixelsValue)&&demo.RightFace!=null){
                var layer=demo.RightFace.GetComponent<VirtualGeometry.World.PlanarTerrainSource>();
                if(layer!=null){ScaleComparisonDemo.TargetPixelsOverride=pixelsValue;layer.TargetPixels=pixelsValue;Line("VG_TARGET_PIXELS",pixelsValue.ToString(CultureInfo.InvariantCulture));}
            }
            {
                // 投影の規約（WebGPU の近クリップの調査）: GPU の投影行列の z 行・w 行と、near / far での clip z / w。
                Matrix4x4 gpuProjection=GL.GetGPUProjectionMatrix(camera.projectionMatrix,true);
                string nearClip="";
                foreach(float distance in new[]{camera.nearClipPlane,0.5f*(camera.nearClipPlane+camera.farClipPlane),camera.farClipPlane}){
                    Vector4 clip=gpuProjection*new Vector4(0,0,-distance,1);
                    nearClip+=" d="+distance.ToString("R",CultureInfo.InvariantCulture)+":z="+clip.z.ToString("R",CultureInfo.InvariantCulture)+",w="+clip.w.ToString("R",CultureInfo.InvariantCulture);
                }
                Line("PROJ","device="+SystemInfo.graphicsDeviceType+" reversedZ="+SystemInfo.usesReversedZBuffer+" near="+camera.nearClipPlane.ToString("R",CultureInfo.InvariantCulture)+" far="+camera.farClipPlane.ToString("R",CultureInfo.InvariantCulture)+" row2=("+gpuProjection.m20+","+gpuProjection.m21+","+gpuProjection.m22+","+gpuProjection.m23+") row3=("+gpuProjection.m30+","+gpuProjection.m31+","+gpuProjection.m32+","+gpuProjection.m33+")"+nearClip);
            }
            // 実験用: ?vg-frustum=0 / ?vg-occlusion=0 で VG の GPU cull の Frustum / HZB を個別に切る（WebGPU の遠方欠けの A/B）。
            {
                var layer=demo.RightFace!=null?demo.RightFace.GetComponent<VirtualGeometry.World.PlanarTerrainSource>():null;
                if(layer!=null){
                    if(ReadValue("-vg-frustum","vg-frustum")=="0"){layer.EnableFrustumCulling=false;Line("VG_FRUSTUM","off");}
                    if(ReadValue("-vg-occlusion","vg-occlusion")=="0"){layer.EnableOcclusionCulling=false;Line("VG_OCCLUSION","off");}
                }
            }
            demo.SetCamera(0,PlanePrecisionDemo.DefaultPitch,PlanePrecisionDemo.DefaultCameraDistance);
            // 1) 食い込みの量: 指示 1 / 3 / 10 / 30 mm。
            foreach(PlaneSide side in new[]{PlaneSide.Left,PlaneSide.Right}){
                demo.SetScales(1e5,1e5);
                demo.GoToSide(side);
                foreach(long units in new long[]{10,30,100,300}){
                    demo.SetEmbed(units);
                    yield return Wait(2);
                    for(int i=0;i<10;i++){yield return null;}
                    string label=side+"_embed"+units;
                    Counts view=default;yield return this.ShootInto(camera,label+"_view",c=>view=c);
                    PlanePixelMeter.Result? measured=SyncReadbackAvailable?demo.MeasureNow():(PlanePixelMeter.Result?)null;
                    if(!measured.HasValue){Line("MEASURE "+label,"skipped (WebGPU has no synchronous readback; the image-based measurement runs on Windows)");}
                    Line("SHOT "+label,Describe(view));
                    PlanePixelMeter.Result result=measured.GetValueOrDefault();
                    if(measured.HasValue)Line("MEASURE "+label,"valid="+result.Valid+" boundary_mm="+F(result.BoundaryHeightMeters*1000)+" scatter_mm="+F(result.ScatterMeters*1000)+" columns="+result.Columns+"/"+result.BoundaryColumns+" planeFraction="+F(result.PlaneFraction,"0.0000")+" "+(result.Reason??""));
                    Check(label+" ball drawn",view.Red>=50,"red="+view.Red);
                    Check(label+" face drawn",(side==PlaneSide.Left?view.Blue:view.Green)>20000,"blue="+view.Blue+" green="+view.Green);
                }
            }
            // 2) 内側の辺から遠い位置(左の面の描画欠け・VG の面の描画)。
            demo.SetEmbed(100);
            foreach(PlaneSide side in new[]{PlaneSide.Left,PlaneSide.Right}){
                foreach(double far in new[]{1.37,30.0,1000.0,100000.0}){
                    demo.GoToSide(side,far);
                    yield return Wait(2);
                    for(int i=0;i<10;i++){yield return null;}
                    // 右の面（VG）は Cell が揃うまで待つ（WebGPU は frame が遅く、固定の待ちでは足りない）。最大 40 秒。
                    var vg=demo.RightFace!=null?demo.RightFace.GetComponent<VirtualGeometry.World.PlanarTerrainSource>():null;
                    float settleUntil=Time.realtimeSinceStartup+40;
                    while(side==PlaneSide.Right&&vg!=null&&(vg.PendingGeneration>0||vg.LastNotReadyCells>0)&&Time.realtimeSinceStartup<settleUntil){yield return null;}
                    if(side==PlaneSide.Right&&vg!=null){Line("VG "+side+"_"+far.ToString("0"),"drawn="+vg.LastDrawnCells+" notReady="+vg.LastNotReadyCells+" describeFailed="+vg.LastDescribeFailedCells+" skipped="+vg.LastSkippedCells+" drawSlots="+vg.MaximumDrawSlots+" placementFailure="+(demo.RightFace.GetComponent<VirtualGeometry.Omni.OmniPlanetPlacement>()?.LastFailure??"none")+" pending="+vg.PendingGeneration+" used="+vg.UsedSlots+" pool="+vg.PoolCapacity+" starved="+vg.StarvedRequests+" evictions="+vg.Evictions+" targetPixels="+vg.TargetPixels+" projScale="+vg.LastProjectionScale.ToString("0.0",CultureInfo.InvariantCulture)+" levels=["+vg.DescribeSelectedLevels()+"] selectFrame="+vg.LastSelectFrame+" frame="+Time.frameCount+" cull=["+(demo.RightFace.GetComponent<VirtualGeometry.Omni.OmniPlanetPlacement>()?.LastCullState??"none")+"] unsupported="+(vg.UnsupportedReason(camera)??"none"));}
                    if(side==PlaneSide.Right&&vg!=null){
                        // 直近の GPU cull の結果（候補 / Frustum 棄却 / HZB 棄却 / 可視 / 間接描画の index 数 / draw 数）。
                        uint[] cullResult=null;bool cullDone=false;
                        vg.RequestCullReadbackForDiagnostics(camera,r=>{cullResult=r;cullDone=true;});
                        float cullLimit=Time.realtimeSinceStartup+10;
                        while(!cullDone&&Time.realtimeSinceStartup<cullLimit){yield return null;}
                        Line("GPUCULL "+side+"_"+far.ToString("0"),cullResult==null?(cullDone?"failed":"timeout"):"candidates="+cullResult[0]+" frustumCulled="+cullResult[1]+" occluded="+cullResult[2]+" visible="+cullResult[3]+" indexSum="+cullResult[4]+" draws="+cullResult[5]);
                    }
                    PlanePixelMeter.Result? measured=SyncReadbackAvailable?demo.MeasureNow():(PlanePixelMeter.Result?)null;
                    if(!measured.HasValue){
                        Texture2D farImage=null;
                        yield return PrecisionCapture.CaptureAsync(camera,1280,720,t=>farImage=t);
                        double fraction=farImage!=null?PlanePixelMeter.PlaneFraction(farImage.GetPixels32(),demo.PlaneHueDegrees(side)):0;
                        if(farImage!=null){Destroy(farImage);}
                        Line("FAR "+side+"_"+far.ToString("0"),"x="+F(demo.BallX,"0.000")+" planeFraction="+F(fraction,"0.0000"));
                        Check(side+"_"+far.ToString("0")+" face drawn",fraction>0.3,"planeFraction="+F(fraction,"0.0000"));
                        continue;
                    }
                    PlanePixelMeter.Result result=measured.Value;
                    Line("FAR "+side+"_"+far.ToString("0"),"x="+F(demo.BallX,"0.000")+" valid="+result.Valid+" boundary_mm="+F(result.BoundaryHeightMeters*1000)+" scatter_mm="+F(result.ScatterMeters*1000)+" planeFraction="+F(result.PlaneFraction,"0.0000")+" "+(result.Reason??""));
                    Check(side+"_"+far.ToString("0")+" face drawn",result.PlaneFraction>0.3,"planeFraction="+F(result.PlaneFraction,"0.0000"));
                }
            }
            // 3) 面の倍率 N = 10^6(左は崩れ、右は崩れない)。
            demo.SetScales(1e6,1e6);
            foreach(PlaneSide side in new[]{PlaneSide.Left,PlaneSide.Right}){
                demo.GoToSide(side,30);
                yield return Wait(3);
                for(int i=0;i<10;i++){yield return null;}
                if(!SyncReadbackAvailable){Line("SCALE N1e6_"+side+"_30","skipped (WebGPU has no synchronous readback)");continue;}
                PlanePixelMeter.Result result=demo.MeasureNow();
                Line("SCALE N1e6_"+side+"_30","valid="+result.Valid+" boundary_mm="+F(result.BoundaryHeightMeters*1000)+" scatter_mm="+F(result.ScatterMeters*1000)+" planeFraction="+F(result.PlaneFraction,"0.0000")+" "+(result.Reason??""));
            }
            demo.SetScales(1e5,1e5);
        }
    }
}
