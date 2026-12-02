using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Surface;
using UnityEditor;
using UnityEngine;

namespace Omni.SolarSystem.Editor{
    /// <summary>
    /// 開いている Editor の Play 中に、天体へ移動 → 着陸 → 地表で前進の入力を一定時間与える、を自動で行い、手動操作が地表の生成待ちでどれだけ止まるかを記録する。
    /// 入力は監督クラスの入力差し替え(<see cref="SolarSystemDirector.InjectInput"/>)で毎フレーム与える(実 OS 入力の確認は別)。
    /// 進め方は粗い段階で進む(既定)か、比較用の従来の厳しい判定(<c>strict</c>、計測の間だけ切り替えて戻す)。
    /// 結果は Logs/SolarSystem/ManualProfile/&lt;RunId&gt;/ の manual-profile.json と frames.csv。
    /// </summary>
    public static class SolarManualProfiler{
        private const double PhaseTimeoutSeconds=120,SettleSeconds=2;
        /// <summary>前進の入力を与える実時間(秒)。</summary>
        public const double MoveSeconds=30;
        private enum Phase{ToBody,Landing,Settle,Move,Done}
        private static Phase s_Phase=Phase.Done;
        private static SolarBody s_Body;
        private static bool s_Strict,s_PreviousProgressive;
        private static SolarSystemDirector s_Director;
        private static SolarSurfaceController s_Surface;
        private static double s_PhaseStart,s_Previous;
        private static int s_LastFrame,s_BuiltStart;
        private static readonly List<(double dt,double requested,double moved,bool waiting)> s_Frames=new List<(double,double,double,bool)>();
        private static StringBuilder s_Csv;
        private static string s_Folder,s_Result="idle";

        public static string Status=>s_Phase==Phase.Done?s_Result:"running phase="+s_Phase+" frames="+s_Frames.Count+" folder="+s_Folder;

        public static string Start(SolarBody body,bool strict){
            if(!EditorApplication.isPlaying)throw new InvalidOperationException("Play 中に実行してください。");
            if(s_Phase!=Phase.Done)throw new InvalidOperationException("手動操作の計測は実行中です: "+Status);
            var director=UnityEngine.Object.FindAnyObjectByType<SolarSystemDirector>();
            var surface=UnityEngine.Object.FindAnyObjectByType<SolarSurfaceController>();
            if(director==null||surface==null||surface.Terrain==null)throw new InvalidOperationException("SolarSystem の Director と地表が見つかりません。");
            if(!director.CanLand(body))throw new InvalidOperationException("着陸できない天体です: "+body);
            s_Director=director;s_Surface=surface;s_Body=body;s_Strict=strict;
            s_Folder=Path.Combine(SolarSystemAutomation.LogFolder,"ManualProfile",DateTime.Now.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)+(strict?"-strict":"-coarse"));
            Directory.CreateDirectory(s_Folder);
            s_Frames.Clear();s_Csv=new StringBuilder("frame,realSeconds,dt,requestedSpeed,movedSpeed,waiting,status,altitudeMeters,builtCells,cellsInFlight,waitTiltDegrees\n");
            s_Phase=Phase.ToBody;s_PhaseStart=Time.realtimeSinceStartupAsDouble;s_LastFrame=-1;
            director.JumpTo(body);
            EditorApplication.update-=Tick;EditorApplication.update+=Tick;
            return "manual profile started body="+body+" policy="+(strict?"strict":"coarse")+" folder="+s_Folder;
        }

        private static void Tick(){
            try{
                if(!EditorApplication.isPlaying||s_Director==null||s_Surface==null){Finish("play stopped");return;}
                double now=Time.realtimeSinceStartupAsDouble;
                // 前進の入力は次の Update で読まれるので、フレームを待たず毎回差し込む。
                if(s_Phase==Phase.Move)s_Director.InjectInput(new SolarSystemInputSnapshot{Move=Vector3.forward});
                int frame=Time.frameCount;if(frame==s_LastFrame)return;s_LastFrame=frame;
                if(now-s_PhaseStart>PhaseTimeoutSeconds&&s_Phase!=Phase.Move)throw new TimeoutException("段階が終わりません: "+s_Phase);
                switch(s_Phase){
                    case Phase.ToBody:
                        if(now-s_PhaseStart>1&&s_Director.CameraController.CurrentMode!=SolarSystemCameraController.Mode.Travel){s_Director.BeginLanding(s_Body);s_Phase=Phase.Landing;s_PhaseStart=now;}
                        break;
                    case Phase.Landing:
                        if(!string.IsNullOrEmpty(s_Director.LandingFailure))throw new InvalidOperationException("着陸に失敗しました: "+s_Director.LandingFailure);
                        if(!s_Director.LandingBody.HasValue){s_Phase=Phase.Settle;s_PhaseStart=now;}
                        break;
                    case Phase.Settle:
                        if(now-s_PhaseStart>=SettleSeconds){
                            s_PreviousProgressive=s_Surface.ProgressiveExplorationEnabled;s_Surface.ProgressiveExplorationEnabled=!s_Strict;
                            s_BuiltStart=s_Surface.Terrain.BuiltCells;s_Phase=Phase.Move;s_PhaseStart=s_Previous=now;
                            s_Director.InjectInput(new SolarSystemInputSnapshot{Move=Vector3.forward});
                        }
                        break;
                    case Phase.Move:Record(now);break;
                }
            }catch(Exception error){Debug.LogException(error);Finish("error: "+error.Message);}
        }

        private static void Record(double now){
            var camera=s_Director.CameraController;
            double dt=now-s_Previous;s_Previous=now;
            string status=s_Surface.MotionStatus;bool waiting=!string.IsNullOrEmpty(status);
            s_Frames.Add((dt,camera.RequestedSpeed,camera.LastSpeed,waiting));
            var terrain=s_Surface.Terrain;
            double altitude=SolarSystemMath.Difference(camera.Position,s_Director.Position(s_Body)).Length-s_Director.Radius(s_Body);
            s_Csv.Append(FormattableString.Invariant($"{Time.frameCount},{now-s_PhaseStart:R},{dt:R},{camera.RequestedSpeed:R},{camera.LastSpeed:R},{waiting},{status},{altitude:R},{terrain.BuiltCells},{terrain.CellsInFlight},{camera.WaitTiltDegrees:R}\n"));
            if(now-s_PhaseStart>=MoveSeconds)Finish("completed");
        }

        private static void Finish(string reason){
            EditorApplication.update-=Tick;
            var phase=s_Phase;s_Phase=Phase.Done;
            if(phase==Phase.Move&&s_Surface!=null)s_Surface.ProgressiveExplorationEnabled=s_PreviousProgressive;
            if(phase!=Phase.Move){s_Result="aborted before moving ("+phase+"): "+reason;return;}
            // 最初のフレームは入力が読まれる前なので数えない。
            var frames=s_Frames.Skip(1).ToList();
            double requested=frames.Sum(f=>f.requested*f.dt),moved=frames.Sum(f=>f.moved*f.dt);
            int waitFrames=frames.Count(f=>f.waiting);
            double stall=0,maxStall=0;foreach(var f in frames){if(f.requested>0&&f.moved<=f.requested*1e-6){stall+=f.dt;maxStall=Math.Max(maxStall,stall);}else stall=0;}
            var times=frames.Select(f=>f.dt*1000).OrderBy(v=>v).ToList();
            double Percentile(double p)=>times.Count==0?0:times[Math.Clamp((int)Math.Ceiling(p*times.Count)-1,0,times.Count-1)];
            int cells=s_Surface!=null&&s_Surface.Terrain!=null?s_Surface.Terrain.BuiltCells-s_BuiltStart:0;
            double ratio=requested>0?moved/requested:0;
            string json=FormattableString.Invariant($"{{\n  \"body\": \"{s_Body}\",\n  \"policy\": \"{(s_Strict?"strict":"coarse")}\",\n  \"reason\": \"{reason.Replace("\"","'")}\",\n  \"frames\": {frames.Count},\n  \"requestedMeters\": {requested:R},\n  \"movedMeters\": {moved:R},\n  \"movedRatio\": {ratio:R},\n  \"waitFrames\": {waitFrames},\n  \"maxStallSeconds\": {maxStall:R},\n  \"frameMedianMs\": {Percentile(.5):R},\n  \"frameP95Ms\": {Percentile(.95):R},\n  \"cellsBuilt\": {cells}\n}}\n");
            File.WriteAllText(Path.Combine(s_Folder,"manual-profile.json"),json,new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(s_Folder,"frames.csv"),s_Csv.ToString(),new UTF8Encoding(false));
            s_Result=FormattableString.Invariant($"done reason={reason} policy={(s_Strict?"strict":"coarse")} moved={ratio:P1} ({moved:F1}/{requested:F1} m) wait={waitFrames}/{frames.Count} maxStall={maxStall:F2}s frameMedian={Percentile(.5):F1}ms p95={Percentile(.95):F1}ms cells={cells} folder={s_Folder}");
        }
    }
}
