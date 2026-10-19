using System.Globalization;
using System.Text;
using Omni.Streaming;
using UnityEngine;
using VirtualGeometry.Streaming;
using VirtualGeometry.World;

namespace Omni.Moon{
    /// <summary>
    /// Web 版(WebGL/WebGPU の Player)で、周回とストリーミングの状態を 1 秒ごとにブラウザのコンソールへ 1 行の JSON(接頭辞 <c>[MoonProbe]</c>)で書く。
    /// HUD は UI Toolkit の描画なので DOM から読めない。ブラウザの自動確認(Tools/Invoke-MoonBrowser.mjs)がこの行を集めて、通信ログ(206 の数)と突き合わせる。
    /// 画面や状態は変えない(読むだけ)。Scene には置かず、起動時に Moon の構成が見つかったときだけ作る。
    /// </summary>
    public sealed class MoonWebProbe:MonoBehaviour{
        private MoonStreamingSetup setup;
        private MoonOrbitTour tour;
        private float next;
        // 毎フレームの計数(1 フレームだけ Cell が描かれない欠けを探す)。選択が走った frame ごとに、未準備の Cell と描いた Cell の数の急な落ち込みを数える。
        private int lastSelectFrame=-1,selectFrames,notReadyFrames,maxNotReady,describeFailedFrames,dropFrames,eventsLogged;
        private int previousDrawn=-1,beforePreviousDrawn=-1,previousSelected=-1,beforePreviousSelected=-1,stalledSelectFrames,cullUnusableFrames,placementFailureFrames;
        private global::VirtualGeometry.Omni.OmniPlanetPlacement placement;
        private bool placementSearched;
        private const int MaximumEventLines=400;
        private readonly StringBuilder text=new StringBuilder();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install(){
            if(Application.platform!=RuntimePlatform.WebGLPlayer){return;}
            MoonStreamingSetup found=Object.FindFirstObjectByType<MoonStreamingSetup>();
            if(found==null){return;}
            var probe=new GameObject("Moon Web Probe").AddComponent<MoonWebProbe>();
            probe.setup=found;
            probe.tour=Object.FindFirstObjectByType<MoonOrbitTour>();
            DontDestroyOnLoad(probe.gameObject);
        }

        private void Track(){
            PlanetHeightTerrainSource terrain=this.setup.Terrain;
            if(terrain==null){return;}
            if(!this.placementSearched){this.placement=terrain.GetComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>();this.placementSearched=true;}
            // 前のフレームで選択が走らなかった(配置の TryBeginFrame が失敗して、地形を丸ごと描かなかったフレーム。最初の 2 フレームと、カメラを描かない間は除く)。
            if(this.lastSelectFrame>=0&&terrain.LastSelectFrame<Time.frameCount-1&&terrain.LastSelectFrame==this.lastSelectFrame){
                this.stalledSelectFrames++;this.LogEvent("selectStalled(last="+terrain.LastSelectFrame+")",terrain,terrain.LastDrawnCells,terrain.LastNotReadyCells);
            }
            if(this.placement!=null){
                if(!string.IsNullOrEmpty(this.placement.LastFailure)){this.placementFailureFrames++;this.LogEvent("placementFailure:"+this.placement.LastFailure,terrain,terrain.LastDrawnCells,terrain.LastNotReadyCells);}
                string cull=this.placement.LastCullState;
                if(cull!=null&&(cull.Contains("usable=False")||cull.Contains("cone=False"))){this.cullUnusableFrames++;this.LogEvent("cullState:"+cull,terrain,terrain.LastDrawnCells,terrain.LastNotReadyCells);}
            }
            if(terrain.LastSelectFrame==this.lastSelectFrame){return;}
            this.lastSelectFrame=terrain.LastSelectFrame;this.selectFrames++;
            int drawn=terrain.LastDrawnCells,notReady=terrain.LastNotReadyCells;
            if(notReady>0){this.notReadyFrames++;this.maxNotReady=Mathf.Max(this.maxNotReady,notReady);this.LogEvent("notReady",terrain,drawn,notReady);}
            if(terrain.LastDescribeFailedCells>0){this.describeFailedFrames++;this.LogEvent("describeFailed",terrain,drawn,notReady);}
            // 1 フレームだけ、描いた Cell(または選んだ Cell)が 1 個以上減って、次の frame で元以上に戻った(Cell 1 個の欠けも拾う)。
            int selected=terrain.LastSelected.Count;
            bool drawnDip=this.beforePreviousDrawn>=4&&this.previousDrawn<this.beforePreviousDrawn&&drawn>=this.beforePreviousDrawn;
            bool selectedDip=this.beforePreviousSelected>=4&&this.previousSelected<this.beforePreviousSelected&&selected>=this.beforePreviousSelected;
            if(drawnDip||selectedDip){
                this.dropFrames++;
                this.LogEvent("oneFrameDip(drawn "+this.beforePreviousDrawn+"->"+this.previousDrawn+"->"+drawn+" selected "+this.beforePreviousSelected+"->"+this.previousSelected+"->"+selected+" levels "+terrain.DescribeSelectedLevels()+")",terrain,drawn,notReady);
            }
            this.beforePreviousDrawn=this.previousDrawn;this.previousDrawn=drawn;
            this.beforePreviousSelected=this.previousSelected;this.previousSelected=selected;
        }

        private void LogEvent(string kind,PlanetHeightTerrainSource terrain,int drawn,int notReady){
            if(this.eventsLogged>=MaximumEventLines){return;}
            this.eventsLogged++;
            CultureInfo c=CultureInfo.InvariantCulture;
            Debug.Log("[MoonGlitch] {\"kind\":\""+kind+"\",\"frame\":"+Time.frameCount+",\"t\":"+Time.realtimeSinceStartup.ToString("0.000",c)
                +(this.tour!=null?",\"elapsed\":"+this.tour.Elapsed.ToString("0.00",c)+",\"alt\":"+this.tour.AltitudeMeters.ToString("0.###",c):"")
                +",\"drawn\":"+drawn+",\"notReady\":"+notReady+",\"evictions\":"+terrain.Evictions+",\"starved\":"+terrain.StarvedRequests
                +",\"used\":"+terrain.UsedSlots+",\"pool\":"+terrain.PoolCapacity+",\"free\":"+terrain.FreeSlots+",\"genPending\":"+terrain.PendingGeneration+"}");
        }

        private void Update(){
            if(this.setup!=null&&this.setup.Initialized){this.Track();}
            if(Time.unscaledTime<this.next){return;}
            this.next=Time.unscaledTime+1f;
            if(this.setup==null||!this.setup.Initialized){return;}
            StreamingStats stats=this.setup.Streaming.Host.GetStats();
            CultureInfo c=CultureInfo.InvariantCulture;
            this.text.Clear();
            this.text.Append("[MoonProbe] {\"t\":").Append(Time.realtimeSinceStartup.ToString("0.0",c));
            this.text.Append(",\"fps\":").Append((1f/Mathf.Max(1e-4f,Time.unscaledDeltaTime)).ToString("0",c));
            if(this.tour!=null){
                this.text.Append(",\"phase\":").Append(this.tour.PhaseIndex).Append(",\"name\":\"").Append(this.tour.PhaseName.Replace("\"","'"));
                this.text.Append("\",\"alt\":").Append(this.tour.AltitudeMeters.ToString("0.###",c));
                this.text.Append(",\"elapsed\":").Append(this.tour.Elapsed.ToString("0.0",c));
                this.text.Append(",\"waiting\":").Append(this.tour.WaitingForTerrain?"true":"false");
            }
            var terrain=this.setup.Terrain;
            if(terrain!=null){this.text.Append(",\"drawn\":").Append(terrain.LastDrawnCells).Append(",\"notReady\":").Append(terrain.LastNotReadyCells);}
            this.text.Append(",\"selFrames\":").Append(this.selectFrames).Append(",\"nrFrames\":").Append(this.notReadyFrames).Append(",\"nrMax\":").Append(this.maxNotReady)
                .Append(",\"dfFrames\":").Append(this.describeFailedFrames).Append(",\"dropFrames\":").Append(this.dropFrames).Append(",\"stalledSelect\":").Append(this.stalledSelectFrames)
                .Append(",\"cullUnusable\":").Append(this.cullUnusableFrames).Append(",\"placementFail\":").Append(this.placementFailureFrames);
            if(terrain!=null){
                this.text.Append(",\"evictions\":").Append(terrain.Evictions).Append(",\"starved\":").Append(terrain.StarvedRequests)
                    .Append(",\"used\":").Append(terrain.UsedSlots).Append(",\"pool\":").Append(terrain.PoolCapacity).Append(",\"drawSlots\":").Append(terrain.MaximumDrawSlots)
                    .Append(",\"free\":").Append(terrain.FreeSlots).Append(",\"genPending\":").Append(terrain.PendingGeneration);
            }
            this.text.Append(",\"resident\":").Append(stats.Resident).Append(",\"pending\":").Append(stats.Pending).Append(",\"failed\":").Append(stats.Failed);
            this.text.Append(",\"unavailable\":").Append(stats.Unavailable).Append(",\"inflight\":").Append(stats.InFlightRequests);
            this.text.Append(",\"started\":").Append(stats.RequestsStarted).Append(",\"completed\":").Append(stats.RequestsCompleted).Append(",\"requestsFailed\":").Append(stats.RequestsFailed);
            this.text.Append(",\"bytes\":").Append(stats.BytesReceived).Append(",\"merged\":").Append(stats.Coalesced).Append(",\"storeHits\":").Append(stats.StoreHits);
            StreamedCellTileSource tiles=this.setup.Tiles;
            if(tiles!=null){
                this.text.Append(",\"tilesOnGpu\":").Append(tiles.Cache.Count).Append(",\"tilesExact\":").Append(tiles.ExactTiles).Append(",\"tilesCoarser\":").Append(tiles.AncestorTiles).Append(",\"tilesNone\":").Append(tiles.MissingTiles);
            }
            if(this.setup.Streaming.Disk!=null){this.text.Append(",\"disk\":true");}
            this.text.Append(",\"src\":\"").Append(this.setup.Streaming.Location.Replace("\"","'")).Append("\"}");
            Debug.Log(this.text.ToString());
        }
    }
}
