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
    /// CosmicHierarchy の Player の受入（"CosmicHierarchy Director" に付く。起動引数 -hierarchy-acceptance のときだけ動きます）。
    /// 各場面（u = 0..24）と突入の代表の時点に止めてフレーム時間を測り、画面を撮ります。続けて、自動再生と同じ速さで最初から突入の終わりまで通しで測り、
    /// 突入の区間は別に集計します。結果は exe の隣の CosmicHierarchyAcceptance/report.json（エラーとNaNの数を含む）へ書いて終了します。
    /// </summary>
    public sealed class CosmicHierarchyPlayerAcceptance:MonoBehaviour{
        public const string Argument="hierarchy-acceptance";
        public const int WarmupFrames=30,MeasuredFrames=180;
        /// <summary>突入の測る時点（中心からの半径 Rs）: 近づく途中、円盤の外縁、円盤の内側、地平面の手前、地平面の内側。</summary>
        public static readonly double[] PlungeRadii={50,12,3.8,1.3,0.8};
        /// <summary>通し再生の上限（実時間の秒）。自動再生は約 7 分で突入の終わりまで行く。</summary>
        public const double ThroughLimitSeconds=1800;
        [SerializeField]private CosmicHierarchyDirector m_Director;
        private int m_Errors;
        private string m_FirstError;

        public void Configure(CosmicHierarchyDirector director){this.m_Director=director;}

        private void Start(){
            if(!Environment.GetCommandLineArgs().Any(a=>a.TrimStart('-')==Argument)){return;}
            Application.logMessageReceived+=this.OnLog;
            this.StartCoroutine(this.Run());
        }

        private void OnDestroy(){Application.logMessageReceived-=this.OnLog;}

        private void OnLog(string message,string stackTrace,LogType type){
            if(type!=LogType.Error&&type!=LogType.Exception&&type!=LogType.Assert){return;}
            this.m_Errors++;
            this.m_FirstError??=message;
        }

        private IEnumerator Run(){
            string folder=Path.Combine(Path.GetDirectoryName(Application.dataPath)??".","CosmicHierarchyAcceptance");
            Directory.CreateDirectory(folder);
            while(this.m_Director==null||!this.m_Director.Started){yield return null;}
            CosmicHierarchyDirector director=this.m_Director;
            director.InputSuppressed=true;director.UiHidden=false;
            var rows=new StringBuilder();
            var samples=new List<double>();
            for(int k=0;k<CosmicHierarchyShot.Keys.Length;k++){
                director.Playing=false;director.Seek(k);
                yield return this.Measure(samples);
                Capture(folder,"u"+k.ToString("00",CultureInfo.InvariantCulture));
                yield return null;yield return null;
                Append(rows,Row(CosmicHierarchyShot.Keys[k].CaptionId,samples));
            }
            CosmicPlungeTrajectory trajectory=CosmicPlungeTrajectory.Default;
            foreach(double radius in PlungeRadii){
                director.Playing=false;director.SeekPlunge(trajectory.TauAtRadius(radius));
                yield return this.Measure(samples);
                string id="plunge-r"+radius.ToString("0.0",CultureInfo.InvariantCulture);
                Capture(folder,id);
                yield return null;yield return null;
                Append(rows,Row(id,samples));
            }
            // 通し再生: 最初から自動再生と同じ速さで、1 周目の突入を経て、2 周目（光速に近い旅、光行差の描き替えあり）の突入の始まりまで。
            // 突入の区間と 2 周目は別に集計します。
            // 起動引数 -hierarchy-acceptance-quick では通し再生を省き（場面と突入の時点だけ測る）、設定を変えた比較を短時間で回せるようにします。
            bool quick=Environment.GetCommandLineArgs().Any(a=>a.TrimStart('-')=="hierarchy-acceptance-quick");
            director.Restart();director.Playing=!quick;
            samples.Clear();
            var plunge=new List<double>();var lap2=new List<double>();
            bool plunged=false;
            double elapsed=0;
            while(!quick&&elapsed<ThroughLimitSeconds){
                yield return null;
                double ms=Time.unscaledDeltaTime*1000.0;
                elapsed+=ms/1000.0;
                if(director.RelativisticLap){
                    if(director.Plunging){break;}
                    lap2.Add(ms);continue;
                }
                samples.Add(ms);
                if(director.Plunging){plunged=true;plunge.Add(ms);}
            }
            bool completed=quick||(plunged&&director.RelativisticLap&&director.Plunging);
            string json="{\n  \"unity\": \""+Application.unityVersion+"\",\n  \"graphics\": \""+SystemInfo.graphicsDeviceType+" "+SystemInfo.graphicsDeviceName.Replace("\"","'")+"\",\n"
                +"  \"screen\": \""+Screen.width+"x"+Screen.height+"\",\n  \"brg\": \""+Omni.BatchRendering.RadialSceneBatchRendererService.BackendState+"\",\n"
                +"  \"throughCompleted\": "+(completed?"true":"false")+",\n  \"throughSeconds\": "+elapsed.ToString("0.0",CultureInfo.InvariantCulture)+",\n"
                +"  \"errors\": "+this.m_Errors+",\n  \"firstError\": \""+(this.m_FirstError??"").Replace("\\","/").Replace("\"","'").Replace("\n"," ")+"\",\n"
                +"  \"through\": "+Row("through",samples)+",\n  \"plungeThrough\": "+Row("plunge",plunge)+",\n  \"lap2Through\": "+Row("lap2",lap2)+",\n  \"positions\": [\n"+rows+"\n  ]\n}\n";
            File.WriteAllText(Path.Combine(folder,"report.json"),json,new UTF8Encoding(false));
            Debug.Log("[CosmicHierarchy受入] 完了: "+folder);
            Application.Quit(0);
        }

        private IEnumerator Measure(List<double> samples){
            for(int i=0;i<WarmupFrames;i++){yield return null;}
            samples.Clear();
            for(int i=0;i<MeasuredFrames;i++){yield return null;samples.Add(Time.unscaledDeltaTime*1000.0);}
        }

        private static void Capture(string folder,string name){ScreenCapture.CaptureScreenshot(Path.Combine(folder,name+".png"));}

        private static void Append(StringBuilder rows,string row){
            if(rows.Length>0){rows.Append(",\n");}
            rows.Append("    ").Append(row);
        }

        private static string Row(string id,List<double> samples){
            var sorted=samples.OrderBy(v=>v).ToList();
            double P(double q)=>sorted.Count==0?0:sorted[Math.Min(sorted.Count-1,(int)(sorted.Count*q))];
            return string.Format(CultureInfo.InvariantCulture,"{{\"id\": \"{0}\", \"frames\": {1}, \"meanMs\": {2:0.00}, \"p50Ms\": {3:0.00}, \"p95Ms\": {4:0.00}, \"p99Ms\": {5:0.00}, \"maxMs\": {6:0.00}}}",
                id,sorted.Count,sorted.Count>0?sorted.Average():0,P(0.5),P(0.95),P(0.99),sorted.Count>0?sorted[sorted.Count-1]:0);
        }
    }
}
