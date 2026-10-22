using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace Omni.CosmicScale{
    /// <summary>
    /// Player の受入（"CosmicScale Director" に付く。起動引数 -cosmic-acceptance のときだけ動きます）。
    /// 各段の主役の位置（u = 0..33）に止め、フレーム時間を測って画面を撮り、通し再生（自動再生と同じ速さ）でもフレーム時間を測り、
    /// 結果を exe の隣の CosmicScaleAcceptance/report.json へ書いて終了します。通し再生は段ごと（u の整数部）の内訳も書きます
    /// （止めた位置では軽いのに動かすと重い、という区間を見分けるため）。
    /// 止めた位置では、FrameTimingManager の GPU の時間（gpuMs）と CPU のメインスレッドの時間（cpuMainMs）も書きます
    /// （フレーム時間がどちらで決まっているかを見分けるため。取れない環境では 0）。
    /// </summary>
    public sealed class CosmicScalePlayerAcceptance:MonoBehaviour{
        public const string Argument="cosmic-acceptance";
        public const int WarmupFrames=30,MeasuredFrames=180;
        [SerializeField]private CosmicScaleDirector m_Director;

        public void Configure(CosmicScaleDirector director){this.m_Director=director;}

        private void Start(){
            if(!Environment.GetCommandLineArgs().Any(a=>a.TrimStart('-')==Argument)){return;}
            this.StartCoroutine(this.Run());
        }

        private IEnumerator Run(){
            string folder=Path.Combine(Path.GetDirectoryName(Application.dataPath)??".","CosmicScaleAcceptance");
            Directory.CreateDirectory(folder);
            while(this.m_Director==null||!this.m_Director.Started){yield return null;}
            this.m_Director.InputSuppressed=true;this.m_Director.UiHidden=false;
            var rows=new StringBuilder();
            var samples=new List<double>();
            var gpu=new List<double>();var cpu=new List<double>();
            var timings=new FrameTiming[1];
            for(int i=0;i<CosmicCatalog.Count;i++){
                this.m_Director.Playing=false;this.m_Director.Seek(i);
                for(int k=0;k<WarmupFrames;k++){yield return null;}
                samples.Clear();gpu.Clear();cpu.Clear();
                for(int k=0;k<MeasuredFrames;k++){
                    yield return null;samples.Add(Time.unscaledDeltaTime*1000.0);
                    FrameTimingManager.CaptureFrameTimings();
                    if(FrameTimingManager.GetLatestTimings(1,timings)>0){gpu.Add(timings[0].gpuFrameTime);cpu.Add(timings[0].cpuMainThreadFrameTime);}
                }
                string shot=Path.Combine(folder,"u"+i.ToString("00",CultureInfo.InvariantCulture)+".png");
                ScreenCapture.CaptureScreenshot(shot);
                yield return null;yield return null;
                if(rows.Length>0){rows.Append(",\n");}
                rows.Append(Row(CosmicCatalog.All[i].Id,samples,gpu,cpu));
            }
            // 通し再生（最初から最後まで、自動再生の速さ）。
            this.m_Director.Seek(0);this.m_Director.Playing=true;
            samples.Clear();
            double throughStart=Time.realtimeSinceStartupAsDouble;
            var segments=new List<double>[CosmicCatalog.Count];
            for(int i=0;i<segments.Length;i++){segments[i]=new List<double>();}
            while(this.m_Director.U<CosmicShot.MaxU-1e-6){
                int segment=Math.Clamp((int)Math.Floor(this.m_Director.U),0,segments.Length-1);
                yield return null;
                double ms=Time.unscaledDeltaTime*1000.0;
                samples.Add(ms);segments[segment].Add(ms);
            }
            string through=Row("through",samples);
            // 通し再生の実時間と、段の長さから見込む時間（最初から最後まで。止まりや遅れが無ければ近い値）、地形を待った時間、台詞を途中で切った記録。
            double throughSeconds=Time.realtimeSinceStartupAsDouble-throughStart;
            double expectedSeconds=CosmicShot.MaxU*CosmicScaleDirector.SegmentSeconds+(CosmicMoonApproach.SegmentSeconds-CosmicScaleDirector.SegmentSeconds);
            var cuts=new StringBuilder();
            foreach(string cut in CosmicScaleNarration.CutShort){if(cuts.Length>0){cuts.Append(", ");}cuts.Append('"').Append(cut).Append('"');}
            string playback="  \"throughSeconds\": "+throughSeconds.ToString("0.0",CultureInfo.InvariantCulture)+",\n  \"expectedSeconds\": "+expectedSeconds.ToString("0.0",CultureInfo.InvariantCulture)
                +",\n  \"terrainWaitSeconds\": "+this.m_Director.TerrainWaitedTotal.ToString("0.0",CultureInfo.InvariantCulture)+",\n  \"narrationCutShort\": ["+cuts+"],\n";
            var segmentRows=new StringBuilder();
            for(int i=0;i<segments.Length;i++){
                if(segments[i].Count==0){continue;}
                if(segmentRows.Length>0){segmentRows.Append(",\n");}
                segmentRows.Append("    ").Append(Row(CosmicCatalog.All[i].Id,segments[i]));
            }
            string json="{\n  \"unity\": \""+Application.unityVersion+"\",\n  \"graphics\": \""+SystemInfo.graphicsDeviceType+" "+SystemInfo.graphicsDeviceName.Replace("\"","'")+"\",\n  \"screen\": \""+Screen.width+"x"+Screen.height+"\",\n"
                +"  \"brg\": \""+Omni.BatchRendering.RadialSceneBatchRendererService.BackendState+"\",\n"+playback+"  \"through\": "+through+",\n  \"throughSegments\": [\n"+segmentRows+"\n  ],\n  \"positions\": [\n"+rows+"\n  ]\n}\n";
            File.WriteAllText(Path.Combine(folder,"report.json"),json,new UTF8Encoding(false));
            Debug.Log("[CosmicScale受入] 完了: "+folder);
            Application.Quit(0);
        }

        private static string Row(string id,List<double> samples,List<double> gpu=null,List<double> cpu=null){
            var sorted=samples.OrderBy(v=>v).ToList();
            double P(double q)=>sorted.Count==0?0:sorted[Math.Min(sorted.Count-1,(int)(sorted.Count*q))];
            string row=string.Format(CultureInfo.InvariantCulture,"{{\"id\": \"{0}\", \"frames\": {1}, \"meanMs\": {2:0.00}, \"p95Ms\": {3:0.00}, \"p99Ms\": {4:0.00}, \"maxMs\": {5:0.00}",
                id,sorted.Count,sorted.Count>0?sorted.Average():0,P(0.95),P(0.99),sorted.Count>0?sorted[sorted.Count-1]:0);
            if(gpu!=null&&cpu!=null){
                row+=string.Format(CultureInfo.InvariantCulture,", \"gpuMs\": {0:0.00}, \"cpuMainMs\": {1:0.00}",
                    gpu.Count>0?gpu.Average():0,cpu.Count>0?cpu.Average():0);
            }
            return row+"}";
        }
    }
}
