using System.Text;
using Omni.Streaming;
using UnityEngine;
using UnityEngine.UIElements;
using VirtualGeometry.Streaming;

namespace Omni.Moon{
    /// <summary>
    /// 周回とストリーミングの状態を出す HUD(UI Toolkit)。周回の段階、高度、描いている Cell の階層、届いたデータの数・通信量・要求数・キャッシュの当たり、
    /// 取得元、待機(地形の高さが届くまで時刻を止めている間)。ボタンは周回の一時停止/再開、最初から、遅い回線の再現(擬似回線)。
    /// 表示は英語のみ(Web 版はフォントを同梱しないため)。マウスオーバーの説明は <see cref="OmniHudTooltip"/>。
    /// 画面への表示は PanelRenderer(Unity 6.6 で UIDocument の後を継いだ部品)。UI は PanelRenderer が作り直すたび(最初と Live Reload)に組み直す。
    /// </summary>
    [RequireComponent(typeof(PanelRenderer))]
    [DisallowMultipleComponent]
    public sealed class MoonHud:MonoBehaviour{
        [SerializeField] private MoonStreamingSetup setup;
        [SerializeField] private MoonOrbitTour tour;

        private Label status;
        private Button pauseButton,restartButton,networkButton;
        private readonly StringBuilder text=new StringBuilder();
        private float nextRefresh;
        private bool throttled;
        private float throttleLatency=0.15f,throttleMegabits=8f;

        public void Configure(MoonStreamingSetup streamingSetup,MoonOrbitTour orbitTour){this.setup=streamingSetup;this.tour=orbitTour;}

        private PanelRenderer panelRenderer;
        private VisualElement root;

        private void OnEnable(){
            this.panelRenderer=this.GetComponent<PanelRenderer>();
            this.panelRenderer.RegisterUIReloadCallback(this.OnUIReload);
        }

        private void OnDisable(){
            if(this.panelRenderer!=null){this.panelRenderer.UnregisterUIReloadCallback(this.OnUIReload);}
            if(this.root!=null&&this.root.panel!=null){this.root.Clear();}
            this.root=null;this.status=null;this.uiVersion=-1;
        }

        private int uiVersion=-1;

        // 版つきの通知(古い形の通知は Unity 6.6 で非推奨)。同じ root・同じ版の通知が重なっても、組み直しは 1 回にする。
        private void OnUIReload(PanelRenderer renderer,VisualElement reloaded,int version){
            if(this.root==reloaded&&this.uiVersion==version&&this.status!=null){return;}
            this.root=reloaded;this.uiVersion=version;
            this.Build(reloaded);
        }

        private void Build(VisualElement root){
            root.Clear();
            root.style.position=Position.Absolute;
            root.style.left=0;root.style.top=0;root.style.right=0;root.style.bottom=0;
            root.pickingMode=PickingMode.Ignore;

            var panel=new VisualElement();
            panel.style.position=Position.Absolute;
            panel.style.left=16;panel.style.top=16;
            panel.style.paddingLeft=12;panel.style.paddingRight=12;panel.style.paddingTop=10;panel.style.paddingBottom=10;
            panel.style.backgroundColor=new Color(0.02f,0.04f,0.03f,0.62f);
            panel.style.borderTopLeftRadius=6;panel.style.borderTopRightRadius=6;panel.style.borderBottomLeftRadius=6;panel.style.borderBottomRightRadius=6;
            panel.style.minWidth=420;
            root.Add(panel);

            var title=new Label("OMNI MOON  -  streaming demo");
            title.style.color=new Color(0.55f,1f,0.7f,1f);
            title.style.unityFontStyleAndWeight=FontStyle.Bold;
            title.style.fontSize=16;
            panel.Add(title);

            this.status=new Label();
            this.status.style.color=new Color(0.55f,1f,0.7f,1f);
            this.status.style.fontSize=13;
            this.status.style.whiteSpace=WhiteSpace.Normal;
            this.status.style.marginTop=6;
            panel.Add(this.status);

            var buttons=new VisualElement();
            buttons.style.flexDirection=FlexDirection.Row;
            buttons.style.marginTop=8;
            panel.Add(buttons);
            this.pauseButton=this.AddButton(buttons,"Pause","Pause or resume the orbit. The data keeps streaming.",this.OnPause);
            this.restartButton=this.AddButton(buttons,"Restart","Go back to the first view.",()=>{if(this.tour!=null){this.tour.Restart();}});
            this.networkButton=this.AddButton(buttons,"Slow network: off","Simulate a slow connection (150 ms latency, 8 Mbit/s) to see the coarse levels hold while the details stream in.",this.OnNetwork);

            // 組み直したときも、今の状態の文字にする(一時停止中・擬似回線の使用中に Live Reload しても戻らない)。
            if(this.tour!=null&&this.tour.Paused){this.pauseButton.text="Resume";}
            if(this.throttled){this.networkButton.text="Slow network: on";}

            var credits=new Label(MoonDefinition.Credits);
            credits.style.color=new Color(0.4f,0.8f,0.55f,1f);
            credits.style.fontSize=11;
            credits.style.marginTop=6;
            panel.Add(credits);
            OmniHudTooltip.Attach(root);
        }

        private Button AddButton(VisualElement parent,string label,string tooltip,System.Action onClick){
            var button=new Button(onClick){text=label,tooltip=tooltip};
            button.style.marginRight=6;
            button.style.color=new Color(0.55f,1f,0.7f,1f);
            button.style.backgroundColor=new Color(0.03f,0.1f,0.06f,0.9f);
            parent.Add(button);
            return button;
        }

        private void OnPause(){
            if(this.tour==null){return;}
            this.tour.Paused=!this.tour.Paused;
            this.pauseButton.text=this.tour.Paused?"Resume":"Pause";
        }

        private void OnNetwork(){
            MoonStreamingSetup s=this.setup;
            if(s==null||s.Streaming==null||s.Streaming.Impaired==null){
                // 擬似回線を組み込んでいない構成(設定で遅延と帯域が 0)。
                this.networkButton.text="Slow network: unavailable";
                return;
            }
            this.throttled=!this.throttled;
            s.Streaming.Impaired.LatencySeconds=this.throttled?this.throttleLatency:0;
            s.Streaming.Impaired.BytesPerSecond=this.throttled?this.throttleMegabits*1000000.0/8.0:0;
            this.networkButton.text=this.throttled?"Slow network: on":"Slow network: off";
        }

        private void Update(){
            if(Time.unscaledTime<this.nextRefresh||this.status==null){return;}
            this.nextRefresh=Time.unscaledTime+0.2f;
            this.text.Clear();
            MoonOrbitTour t=this.tour;
            if(t!=null){
                this.text.Append("Phase ").Append(t.PhaseIndex+1).Append('/').Append(MoonOrbitTour.Route.Length-1).Append("  ").Append(t.PhaseName).Append('\n');
                // 低い区間(地形の高さを足す区間)の高度は地面から、高い区間は月の平均半径から測る。
                this.text.Append(t.AltitudeMeters<MoonOrbitTour.GroundSamplingAltitudeMeters?"Height above ground ":"Altitude (above mean radius) ").Append(FormatDistance(t.AltitudeMeters))
                    .Append("   Lat ").Append(t.LatitudeDegrees.ToString("0.0")).Append("  Lon ").Append(t.LongitudeDegrees.ToString("0.0")).Append('\n');
                this.text.Append("Distance to ground at view centre ");
                if(t.TryMeasureViewCenter(out double viewDistance,out double pixelMeters)){this.text.Append(FormatDistance(viewDistance)).Append("   (1 pixel = ").Append(FormatDistance(pixelMeters)).Append(")\n");}
                else{this.text.Append("-- (sky, horizon or terrain data not ready)\n");}
                if(t.WaitingForTerrain){this.text.Append("Waiting for terrain data (holding the orbit)\n");}
            }
            MoonStreamingSetup s=this.setup;
            if(s!=null&&s.Initialized){
                StreamingStats stats=s.Streaming.Host.GetStats();
                var terrain=s.Geometry;
                this.text.Append("Cells drawn ").Append(terrain!=null?terrain.LastDrawnCells:0).Append("   waiting ").Append(terrain!=null?terrain.LastNotReadyCells:0).Append('\n');
                this.text.Append("Height tiles: ").Append(stats.Resident).Append(" resident, ").Append(stats.Pending).Append(" pending, ").Append(stats.Failed).Append(" failed\n");
                StreamedCellTileSource tiles=s.Tiles;
                if(tiles!=null){
                    this.text.Append("Color tiles: ").Append(tiles.Cache.Count).Append('/').Append(tiles.Cache.Capacity).Append(" on GPU (").Append(tiles.Cache.IsBc1?"BC1":"RGBA32")
                        .Append("), ").Append(tiles.Cache.Uploads).Append(" uploaded, drawn exact/coarser/none ").Append(tiles.ExactTiles).Append('/').Append(tiles.AncestorTiles).Append('/').Append(tiles.MissingTiles).Append('\n');
                }
                this.text.Append("Downloaded ").Append((stats.BytesReceived/1048576.0).ToString("0.00")).Append(" MB in ").Append(stats.RequestsCompleted).Append(" requests (")
                    .Append(stats.Coalesced).Append(" merged),  cache hits ").Append(stats.StoreHits).Append('\n');
                this.text.Append("Source: ").Append(s.Streaming.Location);
                if(s.Streaming.Impaired!=null&&(s.Streaming.Impaired.LatencySeconds>0||s.Streaming.Impaired.BytesPerSecond>0)){this.text.Append("  [simulated network]");}
            }else{
                this.text.Append("Streaming is not initialized.");
            }
            this.status.text=this.text.ToString();
        }

        private static string FormatDistance(double meters){
            if(meters>=1000){return (meters/1000.0).ToString(meters>=100000?"0":"0.0")+" km";}
            if(meters>=1){return meters.ToString("0.0")+" m";}
            if(meters>=0.01){return (meters*100).ToString("0.0")+" cm";}
            if(meters>=0.001){return (meters*1000).ToString("0.0")+" mm";}
            return (meters*1000000).ToString("0.0")+" um";
        }
    }
}
