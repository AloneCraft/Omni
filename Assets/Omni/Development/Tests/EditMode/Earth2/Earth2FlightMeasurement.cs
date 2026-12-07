using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using NUnit.Framework;
using Omni.Earth.Demo;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Omni.Earth2.Tests{
    /// <summary>
    /// Earth2.unity の決まった飛行(<see cref="Earth2Flight"/>、約 60 秒)を Play で通し、1 フレームの時間を区間(高さ)ごとに記録する(DevelopmentDocs/Plans/0.2.0/Earth2Design.md の「測定と調整」)。
    /// 1 フレームの時間は実際のフレームの間隔(Time.unscaledDeltaTime)。GPU の時間は FrameTimingManager と、地表の描く段の Recorder(取れる環境だけ)。
    /// 画面の大きさは Game View の今の大きさ(結果に書く)。通常の回帰には入れず、名前を指定して動かす
    /// (<c>run-earth2-tests:Omni.Earth2.Tests.Earth2FlightMeasurement.FlightFrameTimes</c>)。結果は <c>TestResults/Earth2Flight/</c>。
    /// </summary>
    public sealed class Earth2FlightMeasurement{
        private const string ScenePath="Assets/Omni/Demos/Earth2/Earth2.unity";
        private const double StartTimeoutSeconds=60,FlightTimeoutSeconds=300;
        private static readonly string[] GpuSamplers={"Earth2 Terrain Prepass","Earth2 Terrain"};

        private sealed class Frame{
            public double Time,Altitude,FrameMs,CpuMs,GpuMs,PrepareMs;public int Tiles;public double[] Gpu;public long GcBytes,GcCount;
        }

        /// <summary>測定を頼む印のファイル。ある時だけ測る(Explicit だけでは、まとめて流す試験の実行に混ざって Play が動いた。2026-11-22)。測ると消す。</summary>
        public const string RequestPath="Temp/Earth2FlightMeasurement.request";

        [UnityTest,Explicit("実際の飛行を Play で再生する測定(約 1〜2 分)。Temp/Earth2FlightMeasurement.request を置いて、名前を指定して動かす。")]
        public IEnumerator FlightFrameTimes(){
            if(!File.Exists(RequestPath)){Assert.Ignore("測定を頼む印("+RequestPath+")が無いので測らない。");}
            // 印の中身で、比べるための設定を変えられる(行ごとに「split=2」。場面は保存しない)。
            float split=0;bool tilesView=false;int prepass=-1;
            foreach(string line in File.ReadAllLines(RequestPath)){
                string[] pair=line.Split('=');
                if(pair.Length==2&&pair[0].Trim()=="split"){split=float.Parse(pair[1].Trim(),CultureInfo.InvariantCulture);}
                // debug=tiles: 画素の計算がほぼ無い区画の色分けで測る(頂点と画素のどちらが重いかを分ける)
                if(pair.Length==2&&pair[0].Trim()=="debug"&&pair[1].Trim()=="tiles"){tilesView=true;}
                // prepass=on|off: 奥行きを先に書く段でも地表を描くか
                if(pair.Length==2&&pair[0].Trim()=="prepass"){prepass=pair[1].Trim()=="on"?1:0;}
            }
            File.Delete(RequestPath);
            var setup=EditorSceneManager.GetSceneManagerSetup();
            Scene scene=EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);
            Assert.IsTrue(scene.IsValid());
            yield return new EnterPlayMode();
            var frames=new List<Frame>(8192);
            string screen="?";string failure=null;
            Earth2Flight flight=null;Earth2Surface surface=null;EarthOrbitCamera orbit=null;
            double start=Time.realtimeSinceStartupAsDouble;
            while(flight==null){
                flight=UnityEngine.Object.FindAnyObjectByType<Earth2Flight>();
                surface=UnityEngine.Object.FindAnyObjectByType<Earth2Surface>();
                orbit=UnityEngine.Object.FindAnyObjectByType<EarthOrbitCamera>();
                if(Time.realtimeSinceStartupAsDouble-start>StartTimeoutSeconds){failure="Earth2Flight が見つからない";break;}
                yield return null;
            }
            if(failure==null){
                if(split>0){surface.SplitDistance=split;}
                if(tilesView){surface.DebugView=Earth2DebugView.Tiles;}
                if(prepass>=0){surface.DepthPrepass=prepass==1;}
                screen="split="+surface.SplitDistance.ToString(CultureInfo.InvariantCulture)+" view="+surface.DebugView+" prepass="+surface.DepthPrepass+" ";
                // 最初の数フレームはシェーダーの用意などで遅いので、飛び直してから測る
                for(int i=0;i<30;i++){yield return null;}
                flight.Play();
                var recorders=new Recorder[GpuSamplers.Length];
                for(int g=0;g<recorders.Length;g++){recorders[g]=Recorder.Get(GpuSamplers[g]);recorders[g].enabled=true;}
                var timings=new FrameTiming[1];
                // GC の確保(プロセス全体。重いフレームが GC と重なるかを見る)
                using var gcBytes=Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Memory,"GC Allocated In Frame");
                using var gcCount=Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Memory,"GC Allocation In Frame Count");
                start=Time.realtimeSinceStartupAsDouble;
                screen+=Screen.width+"x"+Screen.height;
                while(!flight.Finished){
                    yield return null;
                    FrameTimingManager.CaptureFrameTimings();
                    uint got=FrameTimingManager.GetLatestTimings(1,timings);
                    var frame=new Frame{Time=flight.Time,Altitude=orbit.AltitudeMeters,FrameMs=Time.unscaledDeltaTime*1000.0,
                        CpuMs=got>0?timings[0].cpuFrameTime:0,GpuMs=got>0?timings[0].gpuFrameTime:0,PrepareMs=surface.LastPrepareMilliseconds,Tiles=surface.LastStats.Selected,Gpu=new double[recorders.Length],
                        GcBytes=gcBytes.LastValue,GcCount=gcCount.LastValue};
                    for(int g=0;g<recorders.Length;g++){frame.Gpu[g]=recorders[g].isValid?recorders[g].gpuElapsedNanoseconds/1e6:0;}
                    frames.Add(frame);
                    if(Time.realtimeSinceStartupAsDouble-start>FlightTimeoutSeconds){failure="飛行が終わらない";break;}
                }
                for(int g=0;g<recorders.Length;g++){recorders[g].enabled=false;}
            }
            yield return new ExitPlayMode();
            string report=Write(frames,screen,failure);
            TestContext.WriteLine(report);
            // 前の場面を開き直す(保存していない無題の場面だったときは、空の場面にする)
            bool restorable=setup.Length>0&&Array.TrueForAll(setup,s=>!string.IsNullOrEmpty(s.path));
            if(restorable){EditorSceneManager.RestoreSceneManagerSetup(setup);}else{EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);}
            Assert.IsNull(failure,failure);
            Assert.Greater(frames.Count,100,"記録したフレームが少ない");
        }

        // 区間ごと(高さで分ける)の平均と 95% の値を書く。
        private static string Write(List<Frame> frames,string screen,string failure){
            string directory=Path.Combine(Directory.GetParent(Application.dataPath).FullName,"TestResults","Earth2Flight");
            Directory.CreateDirectory(directory);
            string stamp=DateTime.Now.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture);
            var csv=new StringBuilder("time,altitudeM,frameMs,cpuMs,gpuMs,prepareMs,tiles,gcBytes,gcCount,"+string.Join(",",GpuSamplers)+"\n");
            foreach(Frame f in frames){
                csv.Append(F(f.Time)).Append(',').Append(F(f.Altitude)).Append(',').Append(F(f.FrameMs)).Append(',').Append(F(f.CpuMs)).Append(',').Append(F(f.GpuMs)).Append(',')
                    .Append(F(f.PrepareMs)).Append(',').Append(f.Tiles).Append(',').Append(f.GcBytes).Append(',').Append(f.GcCount);
                foreach(double g in f.Gpu){csv.Append(',').Append(F(g));}
                csv.Append('\n');
            }
            File.WriteAllText(Path.Combine(directory,stamp+".csv"),csv.ToString(),new UTF8Encoding(false));
            var text=new StringBuilder();
            text.Append("screen=").Append(screen).Append(" frames=").Append(frames.Count).Append(" failure=").Append(failure??"-").Append('\n');
            var bands=new[]{("space >100km",100000.0,double.MaxValue),("high 10-100km",10000.0,100000.0),("mid 1-10km",1000.0,10000.0),("low 50m-1km",50.0,1000.0),("ground <50m",0.0,50.0)};
            foreach(var band in bands){
                var ms=new List<double>();var gpu=new List<double>();var prep=new List<double>();var tiles=new List<double>();var pass=new List<double>();
                foreach(Frame f in frames){
                    if(f.Altitude<band.Item2||f.Altitude>=band.Item3){continue;}
                    ms.Add(f.FrameMs);gpu.Add(f.GpuMs);prep.Add(f.PrepareMs);tiles.Add(f.Tiles);
                    double p=0;foreach(double g in f.Gpu){p+=g;}pass.Add(p);
                }
                if(ms.Count==0){continue;}
                text.Append(band.Item1).Append(": frames=").Append(ms.Count).Append(" frameMs avg=").Append(F(Average(ms))).Append(" p95=").Append(F(Percentile(ms,0.95)))
                    .Append(" gpuMs avg=").Append(F(Average(gpu))).Append(" terrainGpuMs avg=").Append(F(Average(pass)))
                    .Append(" prepareMs avg=").Append(F(Average(prep))).Append(" tiles avg=").Append(F(Average(tiles))).Append('\n');
            }
            File.WriteAllText(Path.Combine(directory,stamp+".txt"),text.ToString(),new UTF8Encoding(false));
            return text.ToString();
        }

        private static double Average(List<double> values){double s=0;foreach(double v in values){s+=v;}return values.Count>0?s/values.Count:0;}
        private static double Percentile(List<double> values,double q){var c=new List<double>(values);c.Sort();return c[Math.Min(c.Count-1,(int)(q*c.Count))];}
        private static string F(double v)=>v.ToString("0.###",CultureInfo.InvariantCulture);
    }
}
