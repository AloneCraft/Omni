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
    /// 結果を exe の隣の CosmicScaleAcceptance/report.json へ書いて終了します。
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
            for(int i=0;i<CosmicCatalog.Count;i++){
                this.m_Director.Playing=false;this.m_Director.Seek(i);
                for(int k=0;k<WarmupFrames;k++){yield return null;}
                samples.Clear();
                for(int k=0;k<MeasuredFrames;k++){yield return null;samples.Add(Time.unscaledDeltaTime*1000.0);}
                string shot=Path.Combine(folder,"u"+i.ToString("00",CultureInfo.InvariantCulture)+".png");
                ScreenCapture.CaptureScreenshot(shot);
                yield return null;yield return null;
                if(rows.Length>0){rows.Append(",\n");}
                rows.Append(Row(CosmicCatalog.All[i].Id,samples));
            }
            // 通し再生（最初から最後まで、自動再生の速さ）。
            this.m_Director.Seek(0);this.m_Director.Playing=true;
            samples.Clear();
            while(this.m_Director.U<CosmicShot.MaxU-1e-6){yield return null;samples.Add(Time.unscaledDeltaTime*1000.0);}
            string through=Row("through",samples);
            string json="{\n  \"unity\": \""+Application.unityVersion+"\",\n  \"graphics\": \""+SystemInfo.graphicsDeviceType+" "+SystemInfo.graphicsDeviceName.Replace("\"","'")+"\",\n  \"screen\": \""+Screen.width+"x"+Screen.height+"\",\n"
                +"  \"brg\": \""+Omni.BatchRendering.RadialSceneBatchRendererService.BackendState+"\",\n  \"through\": "+through+",\n  \"positions\": [\n"+rows+"\n  ]\n}\n";
            File.WriteAllText(Path.Combine(folder,"report.json"),json,new UTF8Encoding(false));
            Debug.Log("[CosmicScale受入] 完了: "+folder);
            Application.Quit(0);
        }

        private static string Row(string id,List<double> samples){
            var sorted=samples.OrderBy(v=>v).ToList();
            double P(double q)=>sorted.Count==0?0:sorted[Math.Min(sorted.Count-1,(int)(sorted.Count*q))];
            return string.Format(CultureInfo.InvariantCulture,"{{\"id\": \"{0}\", \"frames\": {1}, \"meanMs\": {2:0.00}, \"p95Ms\": {3:0.00}, \"p99Ms\": {4:0.00}, \"maxMs\": {5:0.00}}}",
                id,sorted.Count,sorted.Count>0?sorted.Average():0,P(0.95),P(0.99),sorted.Count>0?sorted[sorted.Count-1]:0);
        }
    }
}
