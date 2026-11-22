using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Omni.Earth.Demo;

namespace Omni.Earth2{
    /// <summary>
    /// Player で決まった飛行の 1 フレームの時間を記録する(Docs/Plans/0.2.0/Earth2Design.md の「測定と調整」)。
    /// 起動の引数に <c>-earth2Measure &lt;出力の名前(拡張子なし)&gt;</c> があるときだけ、<see cref="Earth2Flight"/> が自分に足す。
    /// 最初の 60 フレームは待ち(シェーダーの用意など)、最初から飛び直して、飛び終わるまでのフレームごとの値を書き、Player を終える。
    /// 区間の分け方と書く値は、Editor の測定(Earth2FlightMeasurement)と同じ。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Earth2FlightRecorder:MonoBehaviour{
        public const string Argument="-earth2Measure";
        private const int WarmupFrames=60;

        private struct Frame{public double Time,Altitude,FrameMs,CpuMs,GpuMs,PrepareMs;public int Tiles;}

        private readonly List<Frame> frames=new List<Frame>(8192);
        private readonly FrameTiming[] timings=new FrameTiming[1];
        private Earth2Flight flight;
        private EarthOrbitCamera orbit;
        private Earth2Surface surface;
        private string output;
        private int warmup;
        private bool recording,done;

        /// <summary>起動の引数の出力の名前(無ければ null)。</summary>
        public static string RequestedOutput(){
            string[] arguments=Environment.GetCommandLineArgs();
            int at=Array.IndexOf(arguments,Argument);
            return at>=0&&at+1<arguments.Length?arguments[at+1]:null;
        }

        private void Start(){
            this.output=RequestedOutput();
            this.flight=this.GetComponent<Earth2Flight>();
            this.orbit=this.GetComponent<EarthOrbitCamera>();
            this.surface=FindAnyObjectByType<Earth2Surface>();
            if(this.flight!=null){this.flight.Stop();}
        }

        private void Update(){
            if(this.done||this.flight==null||this.output==null){return;}
            if(!this.recording){
                if(++this.warmup<WarmupFrames){return;}
                this.flight.Play();this.recording=true;return;
            }
            FrameTimingManager.CaptureFrameTimings();
            uint got=FrameTimingManager.GetLatestTimings(1,this.timings);
            this.frames.Add(new Frame{Time=this.flight.Time,Altitude=this.orbit!=null?this.orbit.AltitudeMeters:0,FrameMs=Time.unscaledDeltaTime*1000.0,
                CpuMs=got>0?this.timings[0].cpuFrameTime:0,GpuMs=got>0?this.timings[0].gpuFrameTime:0,
                PrepareMs=this.surface!=null?this.surface.LastPrepareMilliseconds:0,Tiles=this.surface!=null?this.surface.LastStats.Selected:0});
            if(!this.flight.Finished){return;}
            this.done=true;
            this.Write();
            Application.Quit();
        }

        private void Write(){
            string directory=Path.GetDirectoryName(Path.GetFullPath(this.output));
            if(!string.IsNullOrEmpty(directory)){Directory.CreateDirectory(directory);}
            var csv=new StringBuilder("time,altitudeM,frameMs,cpuMs,gpuMs,prepareMs,tiles\n");
            foreach(Frame f in this.frames){
                csv.Append(F(f.Time)).Append(',').Append(F(f.Altitude)).Append(',').Append(F(f.FrameMs)).Append(',').Append(F(f.CpuMs)).Append(',')
                    .Append(F(f.GpuMs)).Append(',').Append(F(f.PrepareMs)).Append(',').Append(f.Tiles).Append('\n');
            }
            File.WriteAllText(this.output+".csv",csv.ToString(),new UTF8Encoding(false));
            var text=new StringBuilder();
            text.Append("player screen=").Append(Screen.width).Append('x').Append(Screen.height).Append(" frames=").Append(this.frames.Count)
                .Append(" gpu=").Append(SystemInfo.graphicsDeviceName).Append('\n');
            var bands=new[]{("space >100km",100000.0,double.MaxValue),("high 10-100km",10000.0,100000.0),("mid 1-10km",1000.0,10000.0),("low 50m-1km",50.0,1000.0),("ground <50m",0.0,50.0)};
            foreach(var band in bands){
                var ms=new List<double>();var gpu=new List<double>();var cpu=new List<double>();double tiles=0;
                foreach(Frame f in this.frames){
                    if(f.Altitude<band.Item2||f.Altitude>=band.Item3){continue;}
                    ms.Add(f.FrameMs);gpu.Add(f.GpuMs);cpu.Add(f.CpuMs);tiles+=f.Tiles;
                }
                if(ms.Count==0){continue;}
                text.Append(band.Item1).Append(": frames=").Append(ms.Count).Append(" frameMs avg=").Append(F(Average(ms))).Append(" p95=").Append(F(Percentile(ms,0.95)))
                    .Append(" cpuMs avg=").Append(F(Average(cpu))).Append(" gpuMs avg=").Append(F(Average(gpu))).Append(" gpuMs p95=").Append(F(Percentile(gpu,0.95)))
                    .Append(" tiles avg=").Append(F(tiles/ms.Count)).Append('\n');
            }
            File.WriteAllText(this.output+".txt",text.ToString(),new UTF8Encoding(false));
        }

        private static double Average(List<double> values){double s=0;foreach(double v in values){s+=v;}return values.Count>0?s/values.Count:0;}
        private static double Percentile(List<double> values,double q){var c=new List<double>(values);c.Sort();return c[Math.Min(c.Count-1,(int)(q*c.Count))];}
        private static string F(double v)=>v.ToString("0.###",CultureInfo.InvariantCulture);
    }
}
