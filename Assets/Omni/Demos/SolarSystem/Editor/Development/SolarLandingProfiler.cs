using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Surface;
using Unity.Profiling;
using UnityEditor;
using UnityEngine;

namespace Omni.SolarSystem.Editor{
    /// <summary>着陸の1フレーム分の観測。<see cref="Advance"/> は着陸時計が進んだ秒数。</summary>
    public readonly struct SolarLandingFrame{
        public readonly double DeltaSeconds,Advance;
        /// <summary>地表側が「生成待ち」を表示していたフレーム。</summary>
        public readonly bool Waiting;
        public SolarLandingFrame(double deltaSeconds,double advance,bool waiting){this.DeltaSeconds=deltaSeconds;this.Advance=advance;this.Waiting=waiting;}
    }

    /// <summary>着陸の計測の集計。遅れを「待ち」「待っていないのに速度率で遅い」「停止」に分ける。</summary>
    [Serializable]
    public sealed class SolarLandingSummary{
        public double wallSeconds,pathSeconds;
        public int frames,waitFrames,rateLimitedFrames;
        public double waitSeconds,rateLimitedSeconds,rateLostSeconds,maxStallSeconds;
        public double frameMedianMs,frameP95Ms;
        public int cellsBuilt,workerCount;
        public double workerSeconds,workerMsPerCell;
        /// <summary>同じ枚数を全workerで休みなく作った場合の時間。最終の細かさのまま先読みしても、これより速くはならない。</summary>
        public double generationLowerBoundSeconds;

        /// <param name="tolerance">進みがdtのこの割合を下回ったら「遅い」とみなす。</param>
        public static SolarLandingSummary From(IReadOnlyList<SolarLandingFrame> frames,int cellsBuilt,double workerSeconds,int workerCount,double tolerance=0.02){
            if(frames==null)throw new ArgumentNullException(nameof(frames));
            if(workerCount<1)throw new ArgumentOutOfRangeException(nameof(workerCount));
            var summary=new SolarLandingSummary{frames=frames.Count,cellsBuilt=cellsBuilt,workerSeconds=workerSeconds,workerCount=workerCount};
            var times=new List<double>(frames.Count);double stall=0;
            foreach(var frame in frames){
                double dt=frame.DeltaSeconds;summary.wallSeconds+=dt;summary.pathSeconds+=frame.Advance;times.Add(dt*1000);
                if(frame.Advance<=1e-9){stall+=dt;summary.maxStallSeconds=Math.Max(summary.maxStallSeconds,stall);}else stall=0;
                if(frame.Waiting){summary.waitFrames++;summary.waitSeconds+=dt;}
                else if(frame.Advance<dt*(1-tolerance)){summary.rateLimitedFrames++;summary.rateLimitedSeconds+=dt;summary.rateLostSeconds+=dt-frame.Advance;}
            }
            times.Sort();
            summary.frameMedianMs=Percentile(times,.5);summary.frameP95Ms=Percentile(times,.95);
            summary.workerMsPerCell=cellsBuilt>0?workerSeconds*1000/cellsBuilt:0;
            summary.generationLowerBoundSeconds=workerSeconds/workerCount;
            return summary;
        }
        private static double Percentile(List<double> sorted,double p){
            if(sorted.Count==0)return 0;
            double index=(sorted.Count-1)*p;int low=(int)Math.Floor(index),high=(int)Math.Ceiling(index);
            return sorted[low]+(sorted[high]-sorted[low])*(index-low);
        }
    }

    /// <summary>
    /// 開いている Editor の Play 中に、地球へ移動 → 対象天体へ移動 → 着陸 を自動で行い、着陸の遅れの内訳を記録する。
    /// 結果は Logs/SolarSystem/LandingProfile/&lt;RunId&gt;/ の landing-profile.json と frames.csv。
    /// </summary>
    public static class SolarLandingProfiler{
        private const double PhaseTimeoutSeconds=60,LandingTimeoutSeconds=900,NoProgressSeconds=60;
        private static readonly string[] MarkerNames={"Omni.Terrain.Worker.Execute","Omni.Terrain.Height.Detail","Omni.Terrain.Cpu.Assemble","Omni.Solar.Motion.Advance","Omni.Terrain.Selection.Visible","Omni.Terrain.Selection.Flush"};
        private enum Phase{ToEarth,ToBody,Landing,Done}
        private static Phase s_Phase=Phase.Done;
        private static SolarBody s_Body;
        private static SolarSystemDirector s_Director;
        private static SolarSurfaceController s_Surface;
        private static double s_PhaseStart,s_SettleAt,s_Previous,s_PreviousElapsed,s_LastProgress;
        private static int s_LastFrame,s_BuiltStart;
        private static readonly List<SolarLandingFrame> s_Frames=new List<SolarLandingFrame>();
        private static readonly List<ProfilerRecorder> s_Recorders=new List<ProfilerRecorder>();
        private static StringBuilder s_Csv;
        private static string s_Folder,s_Result="idle";

        public static string Status=>s_Phase==Phase.Done?s_Result:"running phase="+s_Phase+" frames="+s_Frames.Count+" folder="+s_Folder;

        public static string Start(SolarBody body){
            if(!EditorApplication.isPlaying)throw new InvalidOperationException("Play 中に実行してください。");
            if(s_Phase!=Phase.Done)throw new InvalidOperationException("着陸の計測は実行中です: "+Status);
            var director=UnityEngine.Object.FindAnyObjectByType<SolarSystemDirector>();
            var surface=UnityEngine.Object.FindAnyObjectByType<SolarSurfaceController>();
            if(director==null||surface==null||surface.Terrain==null)throw new InvalidOperationException("SolarSystem の Director と地表が見つかりません。");
            if(!director.CanLand(body))throw new InvalidOperationException("着陸できない天体です: "+body);
            s_Director=director;s_Surface=surface;s_Body=body;
            s_Folder=Path.Combine(SolarSystemAutomation.LogFolder,"LandingProfile",DateTime.Now.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture));
            Directory.CreateDirectory(s_Folder);
            s_Frames.Clear();s_Csv=new StringBuilder("frame,realSeconds,dt,landingElapsed,advance,waiting,status,readySeconds,rate,altitudeMeters,builtCells,cellsInFlight,waitReason\n");
            s_Phase=Phase.ToEarth;s_PhaseStart=Time.realtimeSinceStartupAsDouble;s_SettleAt=-1;s_LastFrame=-1;
            director.JumpTo(SolarBody.Earth);
            EditorApplication.update-=Tick;EditorApplication.update+=Tick;
            return "landing profile started body="+body+" folder="+s_Folder;
        }

        private static void Tick(){
            try{
                if(!EditorApplication.isPlaying||s_Director==null||s_Surface==null){Finish("play stopped");return;}
                int frame=Time.frameCount;if(frame==s_LastFrame)return;s_LastFrame=frame;
                double now=Time.realtimeSinceStartupAsDouble;
                switch(s_Phase){
                    case Phase.ToEarth:if(Settled(now)){s_Phase=Phase.ToBody;s_PhaseStart=now;s_SettleAt=-1;s_Director.JumpTo(s_Body);}break;
                    case Phase.ToBody:if(Settled(now))BeginLanding(now);break;
                    case Phase.Landing:Record(now);break;
                }
            }catch(Exception error){Debug.LogException(error);Finish("error: "+error.Message);}
        }

        /// <summary>移動が終わってから1秒置く。移動中の生成を着陸の計測へ混ぜない。</summary>
        private static bool Settled(double now){
            if(now-s_PhaseStart>PhaseTimeoutSeconds)throw new TimeoutException("移動が終わりません: "+s_Phase);
            if(now-s_PhaseStart<1||s_Director.CameraController.CurrentMode==SolarSystemCameraController.Mode.Travel){s_SettleAt=-1;return false;}
            if(s_SettleAt<0)s_SettleAt=now+1;
            return now>=s_SettleAt;
        }

        private static void BeginLanding(double now){
            foreach(var recorder in s_Recorders)recorder.Dispose();s_Recorders.Clear();
            foreach(string name in MarkerNames)s_Recorders.Add(ProfilerRecorder.StartNew(ProfilerCategory.Scripts,name,65536));
            s_BuiltStart=s_Surface.Terrain.BuiltCells;
            s_Director.BeginLanding(s_Body);
            s_Phase=Phase.Landing;s_PhaseStart=s_Previous=s_LastProgress=now;s_PreviousElapsed=0;
        }

        private static void Record(double now){
            double elapsed=s_Director.LandingElapsedSeconds,dt=now-s_Previous,advance=Math.Max(0,elapsed-s_PreviousElapsed);
            string status=s_Surface.MotionStatus;bool waiting=!string.IsNullOrEmpty(status);
            s_Frames.Add(new SolarLandingFrame(dt,advance,waiting));
            if(advance>1e-9)s_LastProgress=now;
            var terrain=s_Surface.Terrain;
            double altitude=SolarSystemMath.Difference(s_Director.CameraController.Position,s_Director.Position(s_Body)).Length-s_Director.Radius(s_Body);
            s_Csv.Append(FormattableString.Invariant($"{Time.frameCount},{now-s_PhaseStart:R},{dt:R},{elapsed:R},{advance:R},{waiting},{status},{s_Surface.ReadyMotionSeconds:R},{s_Surface.Rate:R},{altitude:R},{terrain.BuiltCells},{terrain.CellsInFlight},{s_Surface.MotionWaitReason}\n"));
            s_Previous=now;s_PreviousElapsed=elapsed;
            if(elapsed>=SolarSystemDirector.LandingSeconds-1e-6){Finish("completed");return;}
            if(!string.IsNullOrEmpty(s_Director.LandingFailure)){Finish("landing failure: "+s_Director.LandingFailure);return;}
            if(now-s_LastProgress>NoProgressSeconds){Finish("no progress for "+NoProgressSeconds+"s; motion failure: "+s_Surface.MotionFailure);return;}
            if(now-s_PhaseStart>LandingTimeoutSeconds){Finish("timeout");}
        }

        private static void Finish(string reason){
            EditorApplication.update-=Tick;
            var phase=s_Phase;s_Phase=Phase.Done;
            try{
                if(phase!=Phase.Landing){s_Result="aborted before landing ("+phase+"): "+reason;return;}
                var markers=new StringBuilder("{");double workerSeconds=0;
                for(int i=0;i<s_Recorders.Count;i++){
                    var recorder=s_Recorders[i];long nanoseconds=0,calls=0;
                    if(recorder.Valid)foreach(var sample in recorder.ToArray()){nanoseconds+=sample.Value;calls+=sample.Count;}
                    if(MarkerNames[i]=="Omni.Terrain.Worker.Execute")workerSeconds=nanoseconds*1e-9;
                    markers.Append(i>0?",":"").Append(FormattableString.Invariant($"\"{MarkerNames[i]}\":{{\"milliseconds\":{nanoseconds*1e-6:R},\"calls\":{calls},\"wrapped\":{(recorder.Valid&&recorder.WrappedAround?"true":"false")}}}"));
                }
                markers.Append('}');
                int cells=s_Surface!=null&&s_Surface.Terrain!=null?s_Surface.Terrain.BuiltCells-s_BuiltStart:0;
                var summary=SolarLandingSummary.From(s_Frames,cells,workerSeconds,WorkerCount());
                string json=JsonUtility.ToJson(summary,true);
                json=json.Substring(0,json.LastIndexOf('}')).TrimEnd()+FormattableString.Invariant($",\n    \"body\": \"{s_Body}\",\n    \"reason\": \"{reason.Replace("\"","'")}\",\n    \"backend\": \"{s_Surface?.Terrain?.CpuBuildBackend}\",\n    \"markers\": {markers}\n}}\n");
                File.WriteAllText(Path.Combine(s_Folder,"landing-profile.json"),json,new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(s_Folder,"frames.csv"),s_Csv.ToString(),new UTF8Encoding(false));
                s_Result=FormattableString.Invariant($"done reason={reason} wall={summary.wallSeconds:F1}s path={summary.pathSeconds:F2}s wait={summary.waitFrames}/{summary.frames} rateLimited={summary.rateLimitedFrames} lost={summary.rateLostSeconds:F1}s maxStall={summary.maxStallSeconds:F2}s frameMedian={summary.frameMedianMs:F1}ms p95={summary.frameP95Ms:F1}ms cells={summary.cellsBuilt} worker={summary.workerSeconds:F1}s perCell={summary.workerMsPerCell:F1}ms lowerBound={summary.generationLowerBoundSeconds:F1}s folder={s_Folder}");
            }finally{
                foreach(var recorder in s_Recorders)recorder.Dispose();s_Recorders.Clear();
            }
        }

        private static int WorkerCount(){
            var terrain=s_Surface!=null?s_Surface.Terrain:null;if(terrain==null)return 1;
            var property=new SerializedObject(terrain).FindProperty("workerCount");
            return property!=null?Math.Max(1,property.intValue):1;
        }
    }
}
