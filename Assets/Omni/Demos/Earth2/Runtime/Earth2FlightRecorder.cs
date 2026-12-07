using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Omni.Earth.Demo;

namespace Omni.Earth2{
    /// <summary>
    /// Player で決まった飛行の 1 フレームの時間を記録する(DevelopmentDocs/Plans/0.2.0/Earth2Design.md の「測定と調整」)。
    /// 起動の引数に <c>-earth2Measure &lt;出力の名前(拡張子なし)&gt;</c> があるときだけ、<see cref="Earth2Flight"/> が自分に足す。
    /// 最初の 60 フレームは待ち(シェーダーの用意など)、最初から飛び直して、飛び終わるまでのフレームごとの値を書き、Player を終える。
    /// 区間の分け方と書く値は、Editor の測定(Earth2FlightMeasurement)と同じ。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Earth2FlightRecorder:MonoBehaviour{
        public const string Argument="-earth2Measure";
        /// <summary>起動の引数 <c>-earth2Weather &lt;プリセット名&gt;</c>(例: Thunderstorm)。測定の間、この天候にする。</summary>
        public const string WeatherArgument="-earth2Weather";
        private const int WarmupFrames=60;

        private struct Frame{public double Time,Altitude,FrameMs,CpuMs,GpuMs,PrepareMs,HeightSea,RawSea;public int Tiles;}

        private readonly List<Frame> frames=new List<Frame>(8192);
        private readonly FrameTiming[] timings=new FrameTiming[1];
        private Earth2Flight flight;
        private EarthOrbitCamera orbit;
        private Earth2Surface surface;
        private string output;
        private int warmup;
        private bool recording,done;
        private string weatherName="(scene)";
        private int gcStart;
        private bool lowShot,flashShot;
        // 起動の引数 -earth2Cinematic があると、決まった飛行の代わりに脚本つきの飛行(Earth2Cinematic)を通して測り、幕の始まりごとに画面を撮る。
        public const string CinematicArgument="-earth2Cinematic";
        private Earth2Cinematic cinematic;
        private int shotAct=-1,flashCount;
        private bool flashWasHigh;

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
            string[] arguments=Environment.GetCommandLineArgs();
            if(Array.IndexOf(arguments,CinematicArgument)>=0){this.cinematic=this.GetComponent<Earth2Cinematic>();}
            int weatherAt=Array.IndexOf(arguments,WeatherArgument);
            if(weatherAt>=0&&weatherAt+1<arguments.Length){
                var weather=FindAnyObjectByType<Earth2Weather>();
                if(weather!=null&&Enum.TryParse(arguments[weatherAt+1],true,out Earth2WeatherPreset preset)){weather.Preset=preset;this.weatherName=preset.ToString();}
                else{Debug.LogError("[Earth2] 天候を設定できない: "+arguments[weatherAt+1]);}
            }
        }

        private void Update(){
            if(this.done||this.flight==null||this.output==null){return;}
            if(!this.recording){
                if(++this.warmup<WarmupFrames){return;}
                if(this.cinematic!=null){this.cinematic.Play();}else{this.flight.Play();}
                this.recording=true;this.gcStart=GC.CollectionCount(0);return;
            }
            double clock=this.cinematic!=null?this.cinematic.Time:this.flight.Time;
            if(this.cinematic!=null){
                int act=Earth2Cinematic.ActIndexAt(clock);
                if(act!=this.shotAct){this.shotAct=act;ScreenCapture.CaptureScreenshot(this.output+"-act"+(act+1)+".png");}
                bool high=Shader.GetGlobalFloat("_Earth2Flash")>0.3f;
                if(high&&!this.flashWasHigh){this.flashCount++;}
                this.flashWasHigh=high;
            }
            FrameTimingManager.CaptureFrameTimings();
            uint got=FrameTimingManager.GetLatestTimings(1,this.timings);
            this.frames.Add(new Frame{Time=clock,Altitude=this.orbit!=null?this.orbit.AltitudeMeters:0,FrameMs=Time.unscaledDeltaTime*1000.0,
                CpuMs=got>0?this.timings[0].cpuFrameTime:0,GpuMs=got>0?this.timings[0].gpuFrameTime:0,
                HeightSea=this.orbit!=null?this.orbit.HeightAboveSeaMeters:0,RawSea=this.orbit!=null&&this.cinematic!=null?this.orbit.GroundMeters+Earth2FlightPath.Evaluate(Earth2Cinematic.Keys,clock).AltitudeMeters:0,
                PrepareMs=this.surface!=null?this.surface.LastPrepareMilliseconds:0,Tiles=this.surface!=null?this.surface.LastStats.Selected:0});
            // 天候を指定した測定では、描かれているかを後で見られるよう、低い所(300 m 未満)と、稲妻の閃光の瞬間の画面を 1 枚ずつ撮る。
            if(this.weatherName!="(scene)"){
                double altitude=this.orbit!=null?this.orbit.AltitudeMeters:double.MaxValue;
                if(!this.lowShot&&altitude<300){this.lowShot=true;ScreenCapture.CaptureScreenshot(this.output+"-low.png");}
                if(!this.flashShot&&altitude<2000&&Shader.GetGlobalFloat("_Earth2Flash")>0.3f){this.flashShot=true;ScreenCapture.CaptureScreenshot(this.output+"-flash.png");}
            }
            if(!(this.cinematic!=null?this.cinematic.Finished:this.flight.Finished)){return;}
            this.done=true;
            this.Write();
            Application.Quit();
        }

        private void Write(){
            string directory=Path.GetDirectoryName(Path.GetFullPath(this.output));
            if(!string.IsNullOrEmpty(directory)){Directory.CreateDirectory(directory);}
            var csv=new StringBuilder("time,altitudeM,frameMs,cpuMs,gpuMs,prepareMs,tiles,heightSeaM,rawSeaM\n");
            foreach(Frame f in this.frames){
                csv.Append(F(f.Time)).Append(',').Append(F(f.Altitude)).Append(',').Append(F(f.FrameMs)).Append(',').Append(F(f.CpuMs)).Append(',')
                    .Append(F(f.GpuMs)).Append(',').Append(F(f.PrepareMs)).Append(',').Append(f.Tiles).Append(',').Append(f.HeightSea.ToString("0.####",CultureInfo.InvariantCulture)).Append(',').Append(f.RawSea.ToString("0.####",CultureInfo.InvariantCulture)).Append('\n');
            }
            File.WriteAllText(this.output+".csv",csv.ToString(),new UTF8Encoding(false));
            var text=new StringBuilder();
            text.Append("player screen=").Append(Screen.width).Append('x').Append(Screen.height).Append(" frames=").Append(this.frames.Count)
                .Append(" gpu=").Append(SystemInfo.graphicsDeviceName)
                .Append(" weather=").Append(this.weatherName).Append(" gcGen0Collections=").Append(GC.CollectionCount(0)-this.gcStart)
                .Append(" audioEvents=").Append(FindAnyObjectByType<Earth2Audio>()!=null?FindAnyObjectByType<Earth2Audio>().EventsPlayed:-1).Append(" cinematic=").Append(this.cinematic!=null).Append(" flashes=").Append(this.flashCount).Append('\n');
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
            if(this.cinematic!=null){
                text.Append("verticalAccelRms(altitude<500m): smoothed=").Append(F(VerticalAccelRms(false))).Append(" m/s2 raw(ground+key)=").Append(F(VerticalAccelRms(true))).Append(" m/s2").Append('\n');
            }
            File.WriteAllText(this.output+".txt",text.ToString(),new UTF8Encoding(false));
        }

        // 低空(地面から 500 m 未満)での、カメラの海面からの高さの上下の加速度(m/s²)の二乗平均の平方根。raw は、地面に直接追従した場合の高さ。
        private double VerticalAccelRms(bool raw){
            double sum=0;int n=0;double previousVelocity=double.NaN;
            for(int i=1;i<this.frames.Count;i++){
                Frame a=this.frames[i-1],b=this.frames[i];
                double dt=b.FrameMs*0.001;
                if(b.Altitude>=500||dt<=1e-4){previousVelocity=double.NaN;continue;}
                double velocity=((raw?b.RawSea:b.HeightSea)-(raw?a.RawSea:a.HeightSea))/dt;
                if(!double.IsNaN(previousVelocity)){double acceleration=(velocity-previousVelocity)/dt;sum+=acceleration*acceleration;n++;}
                previousVelocity=velocity;
            }
            return n>0?Math.Sqrt(sum/n):0;
        }

        private static double Average(List<double> values){double s=0;foreach(double v in values){s+=v;}return values.Count>0?s/values.Count:0;}
        private static double Percentile(List<double> values,double q){var c=new List<double>(values);c.Sort();return c[Math.Min(c.Count-1,(int)(q*c.Count))];}
        private static string F(double v)=>v.ToString("0.###",CultureInfo.InvariantCulture);
    }
}
