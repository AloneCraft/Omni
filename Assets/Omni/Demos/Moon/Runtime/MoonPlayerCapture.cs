using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Omni.Streaming;
using UnityEngine;
using VirtualGeometry.World;

namespace Omni.Moon{
    /// <summary>
    /// 確認用の姿勢(周回の主な段階と、地面の近くの固定の姿勢)。Editor の確認(MoonPlayCheck)と Player の記録(<see cref="MoonPlayerCapture"/>)が同じ姿勢を撮る。
    /// </summary>
    public static class MoonCheckPoses{
        /// <summary>周回の経路の時刻(秒)。全球、高軌道、斜め、極、Tycho 接近、降下、低空、接地(2 m)、足元(約 20 cm と 1 cm、1 cm で見回す)、上昇、遠景。</summary>
        public static readonly double[] TourSeconds={0,22,45,60,80,98,110,121,131,140,150,178,200};
        /// <summary>地面の近くの固定の姿勢(緯度・経度は Ground の近く、向きは 20°)。</summary>
        public static readonly MoonWaypoint[] Ground={
            new MoonWaypoint("stand8",0,-43.28,-11.38,1.7,20,8),
            new MoonWaypoint("crawl3",0,-43.28,-11.38,0.3,20,3),
            new MoonWaypoint("crouch15",0,-43.28,-11.38,1.0,20,15),
            new MoonWaypoint("look60",0,-43.28,-11.38,1.7,20,60),
            new MoonWaypoint("down85",0,-43.28,-11.38,1.7,20,85),
            // 同じ真下の見下ろしを、向きだけ 90°・180° 回す(太陽の向きとの関係で、模様の伸びが回るか = 照明の見え方か、地面の形か を見る)。
            new MoonWaypoint("down85h110",0,-43.28,-11.38,1.7,110,85),
            new MoonWaypoint("down85h200",0,-43.28,-11.38,1.7,200,85),
            new MoonWaypoint("hover25",0,-43.28,-11.38,5.0,20,25),
            new MoonWaypoint("flight10",0,-43.28,-11.38,30.0,20,10),
            // 足元(目の高さ 1 cm、5 cm)。1 画素が約 0.0145 mm(1 cm)の距離で、POM の細部が足りているかを見る。
            new MoonWaypoint("ant1",0,-43.28,-11.38,0.01,20,10),
            new MoonWaypoint("ant1down",0,-43.28,-11.38,0.01,20,60),
            new MoonWaypoint("cm5",0,-43.28,-11.38,0.05,20,15),
        };
    }

    /// <summary>
    /// Windows の Player で、Editor の確認と同じ姿勢を撮り、周回を実時間で 1 回通して fps を記録する(Player の品質の確認用)。
    /// 起動引数 <c>-moonCapture &lt;フォルダー&gt;</c> があるときだけ動く(通常の再生には影響しない)。<c>-moonCaptureSkipTour</c> で実時間の周回を省く。
    /// 結果: フォルダーに still-*.png と report.txt。終わると Player を閉じる(終了コード 0 = 全部撮れた、2 = 時間切れがあった)。
    /// </summary>
    public sealed class MoonPlayerCapture:MonoBehaviour{
        private const double SettleTimeoutSeconds=40;
        private MoonStreamingSetup setup;
        private MoonOrbitTour tour;
        private string folder;
        private readonly StringBuilder report=new StringBuilder();
        private bool timedOut;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install(){
            if(Application.isEditor){return;}
            string target=Argument("-moonCapture");
            if(string.IsNullOrEmpty(target)){return;}
            MoonStreamingSetup found=FindAnyObjectByType<MoonStreamingSetup>();
            if(found==null){return;}
            var capture=new GameObject("Moon Player Capture").AddComponent<MoonPlayerCapture>();
            capture.setup=found;capture.tour=FindAnyObjectByType<MoonOrbitTour>();capture.folder=target;
            DontDestroyOnLoad(capture.gameObject);
        }

        private static string Argument(string name){
            string[] arguments=Environment.GetCommandLineArgs();
            for(int i=0;i+1<arguments.Length;i++){if(arguments[i]==name){return arguments[i+1];}}
            return null;
        }

        private static bool HasArgument(string name)=>Array.IndexOf(Environment.GetCommandLineArgs(),name)>=0;

        private IEnumerator Start(){
            Directory.CreateDirectory(this.folder);
            CultureInfo c=CultureInfo.InvariantCulture;
            while(!this.setup.Initialized||this.tour==null){yield return null;}
            this.report.AppendLine("Moon player capture  "+DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss",c));
            this.report.AppendLine("graphics: "+SystemInfo.graphicsDeviceType+"  "+SystemInfo.graphicsDeviceName+"  screen "+Screen.width+"x"+Screen.height+"  source: "+this.setup.Streaming.Location);
            this.report.AppendLine("detail: enabled="+this.setup.DetailEnabled+" compensate="+this.setup.DetailCompensate+"  displacement="+this.setup.Displacement+" range="+this.setup.DisplacementRange.ToString("R",c));
            this.tour.Paused=true;
            var stills=new List<(string name,double seconds,MoonWaypoint? pose)>();
            for(int i=0;i<MoonCheckPoses.TourSeconds.Length;i++){stills.Add(("tour"+i.ToString("00"),MoonCheckPoses.TourSeconds[i],null));}
            foreach(MoonWaypoint pose in MoonCheckPoses.Ground){stills.Add((pose.Name,0,pose));}
            foreach(var still in stills){
                this.tour.ManualPose=still.pose;
                if(still.pose==null){this.tour.Seek(still.seconds);}
                yield return this.Settle();
                string file=Path.Combine(this.folder,"still-"+still.name+".png");
                ScreenCapture.CaptureScreenshot(file);
                yield return null;yield return null;
                PlanetHeightTerrainSource terrain=this.setup.Terrain;
                string view=this.tour.TryMeasureViewCenter(out double viewDistance,out double pixelMeters)?"  viewDistance="+viewDistance.ToString("0.####",c)+" m  pixel="+(pixelMeters*1000).ToString("0.####",c)+" mm":"  viewDistance=n/a";
                this.report.AppendLine(still.name+"  altitude="+this.tour.AltitudeMeters.ToString("0.###",c)+" m"+view+"  levels="+terrain.DescribeSelectedLevels()+"  drawn="+terrain.LastDrawnCells+
                    " starved="+terrain.StarvedRequests+" unavailable="+terrain.UnavailableCells+" -> "+file);
            }
            this.tour.ManualPose=null;
            if(!HasArgument("-moonCaptureSkipTour")){
                // 実時間の周回: 1 秒ごとの fps(その秒のフレーム数)を記録する。
                this.tour.Restart();this.tour.Paused=false;
                var perSecond=new List<int>();
                float second=Time.unscaledTime+1f;int frames=0;
                double previousElapsed=-1;
                float giveUp=Time.realtimeSinceStartup+600f;
                while(this.tour.Elapsed<this.tour.Duration-0.01&&this.tour.Elapsed>=previousElapsed){
                    if(Time.realtimeSinceStartup>giveUp){this.timedOut=true;this.report.AppendLine("  ** tour timed out at "+this.tour.Elapsed.ToString("0.0",c)+" s **");break;}
                    previousElapsed=this.tour.Elapsed;
                    yield return null;
                    frames++;
                    if(Time.unscaledTime>=second){perSecond.Add(frames);frames=0;second+=1f;}
                }
                perSecond.Sort();
                if(perSecond.Count>0){
                    this.report.AppendLine("tour: seconds="+perSecond.Count+" fps median="+perSecond[perSecond.Count/2]+" min="+perSecond[0]+" p5="+perSecond[perSecond.Count/20]+
                        "  waited="+this.tour.WaitedSeconds.ToString("0.0",c)+" s");
                }
            }
            StreamingStats stats=this.setup.Streaming.Host.GetStats();
            this.report.AppendLine("streaming: requests="+stats.RequestsCompleted+" failed="+stats.RequestsFailed+" downloaded="+(stats.BytesReceived/1048576.0).ToString("0.00",c)+" MB storeHits="+stats.StoreHits);
            this.report.AppendLine("result: "+(this.timedOut?"timed out":"done"));
            File.WriteAllText(Path.Combine(this.folder,"report.txt"),this.report.ToString());
            Application.Quit(this.timedOut?2:0);
        }

        // ストリーミングと Cell の分割が落ち着くまで待つ(20 フレーム続けて Pending 0・未準備 0・地形待ちなし・Cell の生成待ちなし・選んだ Cell の階層の構成が変わらない)。
        // 子の生成中は親を描き続けるので、未準備の数だけでは分割の途中で撮ってしまう(Editor の MoonPlayCheck と同じ条件)。
        private IEnumerator Settle(){
            float start=Time.realtimeSinceStartup;
            int calm=0;
            string lastLevels=null;
            int lastPending=-1,lastResident=-1;
            yield return null;
            while(calm<20){
                StreamingStats stats=this.setup.Streaming.Host.GetStats();
                PlanetHeightTerrainSource terrain=this.setup.Terrain;
                string levels=terrain.DescribeSelectedLevels();
                if(Time.realtimeSinceStartup-start>SettleTimeoutSeconds){
                    this.timedOut=true;
                    // どの条件が満たされなかったかを残す(原因の切り分け用)。
                    this.report.AppendLine("  ** settle timed out ** pending="+stats.Pending+" inFlight="+stats.InFlightRequests+" notReady="+terrain.LastNotReadyCells+" waitingForTerrain="+this.tour.WaitingForTerrain+
                        " pendingGeneration="+terrain.PendingGeneration+" levelsStable="+(levels==lastLevels)+" calm="+calm);
                    yield break;
                }
                // Pending は「まだ欲しがられている未到着の payload」で、存在しない色タイル(祖先で代用して描く Cell の分)などが 1〜2 件残り続けることがある。
                // 0 を待つと撮影が毎回 40 秒の時間切れになるので、取得中(InFlight)が 0 で、Pending と届いた数が変わらなければ落ち着いたとみなす。
                bool pendingQuiet=stats.Pending==0||(stats.Pending==lastPending&&stats.Resident==lastResident);
                bool quiet=pendingQuiet&&stats.InFlightRequests==0&&terrain.LastNotReadyCells==0&&!this.tour.WaitingForTerrain&&terrain.PendingGeneration==0&&levels==lastLevels;
                lastLevels=levels;lastPending=stats.Pending;lastResident=stats.Resident;
                calm=quiet?calm+1:0;
                yield return null;
            }
        }
    }
}
