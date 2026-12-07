using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.Asteria.Editor{
    /// <summary>
    /// 夜の通りの段の切り替えの計測（計画書 DevelopmentDocs/Plans/AsteriaNightStreet.md「E4 の実験手順」の 5）。
    /// street:descent:&lt;秒&gt;[:up] は、物語の D2 と同じ経路（台の北の縁 s = 3.35 m・x = 0、目の高さ 901.7 m → 1.7 m を smoothstep、視線は s = 150 m の目の高さ）で
    /// カメラを動かし（昇降台も目の高さ − 1.7 m に付ける）、street:record:&lt;秒&gt; はカメラを動かさない。どちらもフレームごとに
    /// 時刻・目の高さ・外接直方体までの距離・画素・望まれた段・今の段・遷移の回数・Prepare の ms・登録した Renderer の数・BRG の常駐数と世代・描く三角形・常駐の容量・
    /// フレーム時間（Time.unscaledDeltaTime）・FrameTimingManager の CPU と GPU を Logs/Asteria/street-descent-&lt;時刻&gt;.csv に書き、要約（段の切り替えの時刻と高さ、
    /// 切り替えのフレームと前後のフレーム時間、準備待ちのフレーム数、33.3 ms 超の数）を Logs/Asteria/street-descent.txt に足す。Editor の値は Player の目安。
    /// </summary>
    internal static class AsteriaStreetDescent{
        private const double StartEye=901.7,EndEye=1.7,StandS=3.35,LookS=150.0;
        private static readonly FrameTiming[] timing=new FrameTiming[1];
        private static AsteriaStreet street;
        private static double startTime,seconds;
        private static bool drive,up;
        private static int lastFrame,missed;
        private static StringBuilder csv;
        private static string csvPath;
        private static readonly List<(double T,double Eye,double Dt,int Tier,int Desired,double Prepare,int Registered)> rows=new();
        private static string SummaryPath=>Path.GetFullPath(Path.Combine(AsteriaAutomation.LogFolder,"street-descent.txt"));

        public static string StartDescent(AsteriaStreet s,double durationSeconds,bool ascend){
            if(!(durationSeconds>=1)||durationSeconds>600){throw new ArgumentException("street:descent の秒は 1〜600 です。");}
            if(!s.Shown){s.Show();}
            Begin(s,durationSeconds,true,ascend);
            Place(0);
            return FormattableString.Invariant($"street descent started seconds={durationSeconds} {(ascend?"up":"down")} -> {csvPath}");
        }

        public static string StartRecord(AsteriaStreet s,double durationSeconds){
            if(!(durationSeconds>0)||durationSeconds>600){throw new ArgumentException("street:record の秒は 0〜600 です。");}
            Begin(s,durationSeconds,false,false);
            return FormattableString.Invariant($"street record started seconds={durationSeconds} -> {csvPath}");
        }

        private static void Begin(AsteriaStreet s,double durationSeconds,bool move,bool ascend){
            street=s;seconds=durationSeconds;drive=move;up=ascend;
            startTime=EditorApplication.timeSinceStartup;
            lastFrame=Time.frameCount;missed=0;rows.Clear();
            csv=new StringBuilder("frame,t,eye,distance,pixels,desired,tier,transitions,prepareMs,registered,residents,generation,triangles,residentMB,dtMs,cpuMs,gpuMs\n");
            csvPath=Path.GetFullPath(Path.Combine(AsteriaAutomation.LogFolder,"street-descent-"+DateTime.Now.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)+".csv"));
            if(move){UnityEngine.Object.FindAnyObjectByType<AsteriaFreeCamera>()?.Release();}
            EditorApplication.update-=Update;EditorApplication.update+=Update;
        }

        /// <summary>経路の目の高さ（u = 0〜1 の smoothstep。D2 と同じ形）。</summary>
        public static double EyeAt(double u,bool ascend){
            u=Math.Clamp(u,0,1);
            double k=u*u*(3-2*u);
            return ascend?EndEye+(StartEye-EndEye)*k:StartEye+(EndEye-StartEye)*k;
        }

        private static void Place(double u){
            double eye=EyeAt(u,up);
            Camera camera=Camera.main;
            if(camera==null||street==null){return;}
            L.Transform pose=camera.GetComponent<L.Transform>();
            if(pose==null){return;}
            street.Frame.ToBody(0,eye,StandS,out double x,out double y,out double z);
            pose.LocalPosition=AsteriaMath.Vector(x,y,z);
            // 視線: 北へ、s = LookS の目の高さを見る（着いたときは水平）
            float pitch=(float)(Math.Atan2(eye-EndEye,LookS-StandS)*180.0/Math.PI);
            pose.LocalRotation=AsteriaMath.Rotation(street.Rotation*Quaternion.Euler(pitch,0f,0f));
            pose.SyncUnityTransform();
            AsteriaLandmarks landmarks=UnityEngine.Object.FindAnyObjectByType<AsteriaLandmarks>();
            if(landmarks!=null&&landmarks.ElevatorAvailable){landmarks.SetElevatorHeight(AsteriaElevatorModel.PlatformHeightForEye(eye,landmarks.ElevatorTopHeight));}
        }

        private static void Update(){
            if(!EditorApplication.isPlaying||street==null){EditorApplication.update-=Update;return;}
            double t=EditorApplication.timeSinceStartup-startTime;
            if(drive){Place(t/seconds);}
            int frame=Time.frameCount;
            if(frame!=lastFrame){
                if(frame-lastFrame>1){missed+=frame-lastFrame-1;}
                lastFrame=frame;
                FrameTimingManager.CaptureFrameTimings();
                double cpu=double.NaN,gpu=double.NaN;
                if(FrameTimingManager.GetLatestTimings(1,timing)>0){cpu=timing[0].cpuFrameTime;gpu=timing[0].gpuFrameTime;}
                double dt=Time.unscaledDeltaTime*1000.0;
                double eye=double.NaN;
                Camera camera=Camera.main;
                AsteriaShading shading=UnityEngine.Object.FindAnyObjectByType<AsteriaShading>();
                if(camera!=null&&shading!=null&&AsteriaMath.TryGetWorldPosition(camera.transform,out L.Position3 e)&&
                   AsteriaMath.TryGetWorldPosition(shading.PlanetTransform,out L.Position3 c)&&AsteriaMath.TryDifference(e,c,out double ex,out double ey,out double ez)){
                    street.Frame.ToLocal(ex,ey,ez,out _,out eye,out _);
                }
                rows.Add((t,eye,dt,street.Tier,street.DesiredTier,street.LastPrepareMilliseconds,street.LastRegistered));
                csv.Append(FormattableString.Invariant($"{frame},{t:0.###},{eye:0.###},{(double.IsInfinity(street.Distance)?-1:street.Distance):0.###},{Math.Min(street.Pixels,1e9):0.#},{street.DesiredTier},{street.Tier},{street.Transitions},{street.LastPrepareMilliseconds:0.###},{street.LastRegistered},{Omni.BatchRendering.RadialSceneBatchRendererService.ResidentInstanceCount},{Omni.BatchRendering.RadialSceneBatchRendererService.BackendGeneration},{street.TriangleCount},{street.ResidentBytes/1048576.0:0.##},{dt:0.###},{cpu:0.###},{gpu:0.###}\n"));
            }
            if(t<seconds+(drive?2.0:0.0)){return;}
            EditorApplication.update-=Update;
            Finish();
        }

        private static void Finish(){
            var b=new StringBuilder();
            b.Append(FormattableString.Invariant($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} street {(drive?(up?"ascent":"descent"):"record")} seconds={seconds} frames={rows.Count} missed={missed} transitions={street.Transitions}"));
            int waiting=0,over33=0;double maxDt=0,maxPrepare=0,maxTail=0;int maxRegistered=0;
            for(int i=0;i<rows.Count;i++){
                var r=rows[i];
                if(r.Desired>r.Tier){waiting++;}
                if(r.Dt>33.3){over33++;}
                maxDt=Math.Max(maxDt,r.Dt);maxPrepare=Math.Max(maxPrepare,r.Prepare);maxRegistered=Math.Max(maxRegistered,r.Registered);
                if(r.T>2.0){maxTail=Math.Max(maxTail,r.Dt);}
            }
            b.Append(FormattableString.Invariant($" waitingFrames={waiting} over33={over33} maxDtMs={maxDt:0.0} maxDtAfter2sMs={maxTail:0.0} maxPrepareMs={maxPrepare:0.00} maxRegistered={maxRegistered}"));
            // 段の切り替え: 時刻・高さと、切り替えのフレームの前後（f−1, f, f+1, f+15）のフレーム時間
            for(int i=1;i<rows.Count;i++){
                if(rows[i].Tier==rows[i-1].Tier){continue;}
                string Dt(int k)=>k>=0&&k<rows.Count?rows[k].Dt.ToString("0.0",CultureInfo.InvariantCulture):"-";
                b.Append(FormattableString.Invariant($" | {rows[i-1].Tier}->{rows[i].Tier} t={rows[i].T:0.00}s eye={rows[i].Eye:0.0}m dt(f-1,f,f+1,f+15)={Dt(i-1)},{Dt(i)},{Dt(i+1)},{Dt(i+15)}ms registered={rows[i].Registered}"));
            }
            b.Append(" csv="+csvPath+"\r\n");
            Directory.CreateDirectory(Path.GetDirectoryName(SummaryPath));
            File.WriteAllText(csvPath,csv.ToString());
            File.AppendAllText(SummaryPath,b.ToString());
            Debug.Log("[AsteriaStreetDescent] "+b);
        }
    }
}
