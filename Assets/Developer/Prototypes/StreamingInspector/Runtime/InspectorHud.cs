using System;
using System.Collections.Generic;
using System.Text;
using Omni.Streaming;
using Omni.Streaming.Unity;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.StreamingInspector{
    /// <summary>
    /// 試験台の画面(UI Toolkit。表示は英語のみ: Web 版はフォントを同梱しない)。左 = 統計・状態の凡例・不変条件、中 = 状態の格子(<see cref="StateGridView"/>)、
    /// 右 = 条件の操作(回線・故障・上限・操作・台本)、下 = 時系列と転送のログ。マウスオーバーの説明は <see cref="OmniHudTooltip"/>。
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    [DisallowMultipleComponent]
    public sealed class InspectorHud:MonoBehaviour{
        private static readonly Color Text=new Color(0.78f,0.95f,0.84f,1f);
        private static readonly Color Dim=new Color(0.55f,0.72f,0.62f,1f);
        private static readonly Color Panel=new Color(0.02f,0.04f,0.03f,0.82f);
        private static readonly Color Good=new Color(0.45f,0.95f,0.55f,1f);
        private static readonly Color Bad=new Color(1f,0.35f,0.35f,1f);

        [SerializeField] private InspectorSetup setup;
        [SerializeField] private InterestDriver driver;
        [SerializeField] private InvariantMonitor monitor;
        [SerializeField] private InspectorScenario scenario;

        private StateGridView grid;
        private Label stats,invariants,legendCounts,logLabel,scenarioLabel,preloadLabel,pendingLabel;
        private Label chip,scriptChip;
        private Toggle tourToggle,secondToggle,pinToggle;
        private Slider zoomSlider;
        private DropdownField layerDropdown,sourceDropdown;
        private Sparkline inFlightLine,residentLine,throughputLine;
        private readonly StringBuilder builder=new StringBuilder();
        private float nextText,nextSample,nextProbe;
        private long lastBytes;
        private float lastSampleTime;
        private bool built;
        private bool settingZoom;

        public void Configure(InspectorSetup inspectorSetup,InterestDriver interestDriver,InvariantMonitor invariantMonitor,InspectorScenario inspectorScenario){
            this.setup=inspectorSetup;this.driver=interestDriver;this.monitor=invariantMonitor;this.scenario=inspectorScenario;
        }

        private void OnEnable(){this.built=false;}

        private void Update(){
            if(!this.built){
                if(this.setup==null||!this.setup.Initialized||this.setup.Host==null){return;}
                this.built=true;
                try{this.Build();}
                catch(Exception error){Debug.LogError("[StreamingInspector] the screen could not be built: "+error);this.built=false;this.enabled=false;return;}
            }
            this.grid.Tick();
            this.SyncControls();
            if(Time.unscaledTime>=this.nextSample){this.nextSample=Time.unscaledTime+0.25f;this.Sample();}
            if(Time.unscaledTime>=this.nextText){this.nextText=Time.unscaledTime+0.2f;this.RefreshText();}
            if(Application.platform==RuntimePlatform.WebGLPlayer&&Time.unscaledTime>=this.nextProbe){this.nextProbe=Time.unscaledTime+1f;this.Probe();}
        }

        // Web の外部確認用(Tools/Invoke-StreamingInspectorBrowser.mjs がコンソールから読む)。1 秒に 1 行、機械可読の JSON。
        private void Probe(){
            StreamingHost host=this.setup.Host;
            if(host==null){return;}
            StreamingStats s=host.GetStats();
            var text=new StringBuilder(384);
            text.Append("{\"t\":").Append(Time.realtimeSinceStartup.ToString("F1",System.Globalization.CultureInfo.InvariantCulture));
            text.Append(",\"fps\":").Append((1f/Mathf.Max(0.0001f,Time.unscaledDeltaTime)).ToString("F1",System.Globalization.CultureInfo.InvariantCulture));
            text.Append(",\"source\":\"").Append(this.setup.Source).Append('"');
            text.Append(",\"resident\":").Append(s.Resident).Append(",\"pending\":").Append(s.Pending).Append(",\"failed\":").Append(s.Failed);
            text.Append(",\"absent\":").Append(s.Absent).Append(",\"unavailable\":").Append(s.Unavailable);
            text.Append(",\"inFlight\":").Append(s.InFlightRequests).Append(",\"started\":").Append(s.RequestsStarted).Append(",\"completed\":").Append(s.RequestsCompleted);
            text.Append(",\"requestsFailed\":").Append(s.RequestsFailed).Append(",\"canceled\":").Append(s.RequestsCanceled).Append(",\"merged\":").Append(s.Coalesced);
            text.Append(",\"bytes\":").Append(s.BytesReceived).Append(",\"storeHits\":").Append(s.StoreHits);
            text.Append(",\"integrityFailures\":").Append(s.IntegrityFailures).Append(",\"decodeFailures\":").Append(s.DecodeFailures);
            text.Append(",\"version\":").Append(this.setup.Version).Append(",\"rebuilds\":").Append(this.setup.Rebuilds);
            text.Append(",\"gcHeap\":").Append(GC.GetTotalMemory(false)).Append(",\"gc0\":").Append(GC.CollectionCount(0)).Append(",\"gc2\":").Append(GC.CollectionCount(2));
            text.Append(",\"monoUsed\":").Append(UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong()).Append(",\"monoHeap\":").Append(UnityEngine.Profiling.Profiler.GetMonoHeapSizeLong()).Append(",\"nativeAlloc\":").Append(UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong()).Append(",\"nativeReserved\":").Append(UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong());
            text.Append(",\"bgPumps\":").Append(WebBackgroundPump.Pumps);
            text.Append(",\"diskFiles\":").Append(this.setup.DiskStore!=null?this.setup.DiskStore.Count:-1);
            text.Append(",\"invariantFrames\":").Append(this.monitor.FramesChecked).Append(",\"violations\":").Append(this.monitor.ViolatingFrames);
            text.Append(",\"scriptRunning\":").Append(this.scenario.IsRunning?"true":"false").Append(",\"scriptFinished\":").Append(this.scenario.IsFinished?"true":"false");
            text.Append(",\"step\":\"").Append(this.scenario.CurrentStep).Append('"');
            text.Append('}');
            Debug.Log("[InspectorProbe] "+text);
        }

        // ---- 組み立て ----
        private void Build(){
            var document=this.GetComponent<UIDocument>();
            VisualElement root=document.rootVisualElement;
            root.Clear();
            root.style.position=Position.Absolute;
            root.style.left=0;root.style.top=0;root.style.right=0;root.style.bottom=0;
            root.pickingMode=PickingMode.Ignore;

            // 左: 統計
            VisualElement left=this.Column(root,12,12,380);
            left.Add(this.Title("STREAMING INSPECTOR"));
            this.chip=new Label("");this.chip.style.fontSize=14;this.chip.style.unityFontStyleAndWeight=FontStyle.Bold;this.chip.style.marginTop=4;
            this.chip.tooltip="Invariants I1 determinism, I2 explicit states, I3 budgets, I4 integrity and payload lifetime, checked every frame.";
            left.Add(this.chip);
            // 台本の結果は右の列の下(スクロールが要る)にもあるが、Web の小さい画面でも読めるよう、不変条件の下に 1 行で常に出す。
            this.scriptChip=new Label("SCRIPT: not run");this.scriptChip.style.fontSize=12;this.scriptChip.style.unityFontStyleAndWeight=FontStyle.Bold;this.scriptChip.style.color=Dim;
            this.scriptChip.tooltip="The scripted check (10 stages + invariants over the whole run): PASS/FAIL count. Start it with Run scripted check (right column, Checks) or ?inspector-script=1.";
            left.Add(this.scriptChip);
            this.invariants=this.Body(left);
            this.stats=this.Body(left);
            this.pendingLabel=this.Body(left);this.pendingLabel.style.color=Dim;this.pendingLabel.style.fontSize=11;
            left.Add(this.Heading("Tile states (this layer)"));
            this.BuildLegend(left);

            // 中: 状態の格子
            VisualElement center=this.Column(root,404,12,0);
            center.style.right=388;center.style.width=StyleKeyword.Auto;
            center.Add(this.Heading("Quadtree levels - drag to move the view, wheel to zoom"));
            float size=this.setup.MaximumLevel>=7?186f:230f;
            this.grid=new StateGridView(this.setup,this.driver,size);
            center.Add(this.grid.Root);
            VisualElement series=new VisualElement();
            series.style.flexDirection=FlexDirection.Row;series.style.marginTop=4;
            this.inFlightLine=new Sparkline("In-flight requests",new Color(0.35f,0.65f,1f,1f));
            this.residentLine=new Sparkline("Resident tiles",new Color(0.3f,0.9f,0.45f,1f));
            this.throughputLine=new Sparkline("Download KB/s",new Color(1f,0.7f,0.25f,1f));
            series.Add(this.inFlightLine.Root);series.Add(this.residentLine.Root);series.Add(this.throughputLine.Root);
            center.Add(series);
            center.Add(this.Heading("Transfers and events"));
            this.logLabel=this.Body(center);this.logLabel.style.fontSize=11;

            // 右: 操作
            ScrollView right=new ScrollView(ScrollViewMode.Vertical);
            right.style.position=Position.Absolute;right.style.right=12;right.style.top=12;right.style.bottom=12;right.style.width=364;
            right.style.backgroundColor=Panel;
            right.style.paddingLeft=10;right.style.paddingRight=10;right.style.paddingTop=8;right.style.paddingBottom=8;
            this.Round(right);
            root.Add(right);
            this.BuildControls(right);

            OmniHudTooltip.Attach(root);
        }

        private VisualElement Column(VisualElement root,float left,float top,float width){
            var column=new VisualElement();
            column.style.position=Position.Absolute;
            column.style.left=left;column.style.top=top;
            if(width>0){column.style.width=width;}
            column.style.backgroundColor=Panel;
            column.style.paddingLeft=10;column.style.paddingRight=10;column.style.paddingTop=8;column.style.paddingBottom=8;
            this.Round(column);
            root.Add(column);
            return column;
        }

        private void Round(VisualElement element){
            element.style.borderTopLeftRadius=6;element.style.borderTopRightRadius=6;element.style.borderBottomLeftRadius=6;element.style.borderBottomRightRadius=6;
        }

        private Label Title(string text){
            var label=new Label(text);label.style.color=Good;label.style.unityFontStyleAndWeight=FontStyle.Bold;label.style.fontSize=16;
            return label;
        }

        private Label Heading(string text){
            var label=new Label(text);label.style.color=Good;label.style.unityFontStyleAndWeight=FontStyle.Bold;label.style.fontSize=12;label.style.marginTop=8;label.style.marginBottom=2;
            return label;
        }

        private Label Body(VisualElement parent){
            var label=new Label();label.style.color=Text;label.style.fontSize=12;label.style.whiteSpace=WhiteSpace.Normal;label.style.marginTop=4;
            parent.Add(label);
            return label;
        }

        private void BuildLegend(VisualElement parent){
            AddLegend(parent,StateColors.Unknown,"Unknown",PayloadState.Unknown);
            AddLegend(parent,StateColors.PendingQueued,"Pending: queued or waiting for the catalog",PayloadState.Pending);
            AddLegend(parent,StateColors.PendingInFlight,"Pending: transfer in flight",PayloadState.Pending);
            AddLegend(parent,StateColors.PendingDecoding,"Pending: arrived, waiting to decode",PayloadState.Pending);
            AddLegend(parent,StateColors.ResidentWanted,"Resident, wanted now",PayloadState.Resident);
            AddLegend(parent,StateColors.ResidentCached,"Resident, kept as cache",PayloadState.Resident);
            AddLegend(parent,StateColors.Failed,"Failed (retries used up)",PayloadState.Failed);
            AddLegend(parent,StateColors.Absent,"Absent (the catalog says none)",PayloadState.Absent);
            AddLegend(parent,StateColors.Unavailable,"Unavailable (no way to fetch)",PayloadState.Unavailable);
            this.legendCounts=this.Body(parent);this.legendCounts.style.color=Dim;this.legendCounts.style.fontSize=11;
        }

        private static void AddLegend(VisualElement parent,Rgba color,string text,PayloadState state){
            var row=new VisualElement();row.style.flexDirection=FlexDirection.Row;row.style.alignItems=Align.Center;row.style.marginTop=2;
            row.tooltip=StateColors.Describe(state);
            var swatch=new VisualElement();swatch.style.width=14;swatch.style.height=14;swatch.style.marginRight=6;
            swatch.style.backgroundColor=(Color)new Color32(color.R,color.G,color.B,255);
            swatch.style.borderTopWidth=1;swatch.style.borderBottomWidth=1;swatch.style.borderLeftWidth=1;swatch.style.borderRightWidth=1;
            Color edge=new Color(0.45f,0.5f,0.5f,1f);
            swatch.style.borderTopColor=edge;swatch.style.borderBottomColor=edge;swatch.style.borderLeftColor=edge;swatch.style.borderRightColor=edge;
            var label=new Label(text);label.style.color=Text;label.style.fontSize=11;
            row.Add(swatch);row.Add(label);
            parent.Add(row);
        }

        // ---- 操作 ----
        private void BuildControls(VisualElement parent){
            parent.Add(this.Title("Conditions"));
            parent.Add(this.Heading("View"));
            this.tourToggle=this.AddToggle(parent,"Auto tour","Move the view along a fixed route (zooming in and out).",false,v=>this.driver.StartTour(v));
            this.secondToggle=this.AddToggle(parent,"Second interest writer","A second writer asks for a different place (the opposite side of the world). The host merges both with the highest priority per tile.",false,v=>this.driver.SecondWriter=v);
            this.pinToggle=this.AddToggle(parent,"Pin visible tiles (hold leases)","Hold a lease on every resident tile in view. A leased payload must never be disposed, even when the memory budget forces evictions.",false,v=>this.driver.PinVisible=v);
            this.zoomSlider=this.AddSlider(parent,"Zoom","Zoom of the view (0 = the whole world).",0,(float)Math.Max(1.0,this.driver.MaximumZoom),0,"0.00",v=>{if(!this.settingZoom){var c=this.driver.Camera;this.driver.SetCamera(c.CenterX,c.CenterY,v);}});
            this.layerDropdown=new DropdownField("Layer",new List<string>{"1 normal (pack)","2 not registered","3 pack unreadable"},0);
            this.layerDropdown.tooltip="Which layer is requested. Layer 2 has no catalog (Unavailable). Layer 3's pack always fails (Unavailable after the retries). Neither is Absent.";
            this.layerDropdown.RegisterValueChangedCallback(e=>this.driver.Layer=(uint)(this.layerDropdown.index+1));
            this.StyleField(this.layerDropdown);parent.Add(this.layerDropdown);

            parent.Add(this.Heading("Network (simulated on top of the source)"));
            this.AddSlider(parent,"Latency ms","Delay added to every request.",0,1000,0,"0",v=>this.setup.SetLatencyMilliseconds(v));
            this.AddSlider(parent,"Bandwidth Mbit/s","Shared line speed. 0 = unlimited.",0,100,0,"0.0",v=>this.setup.SetMegabits(v));
            this.AddSlider(parent,"Failure rate %","Share of requests that fail at random.",0,100,0,"0",v=>this.setup.SetFailureRate(v/100.0));
            this.AddButtons(parent,
                ("Fail next 5","The next 5 requests fail (retried automatically).",()=>this.setup.FailNext(5)),
                ("Damage next 3","The first byte of the next 3 downloads is changed. The content id check must catch them and the tiles are fetched again.",()=>this.setup.CorruptNext(3)));

            parent.Add(this.Heading("Host limits"));
            this.AddSliderInt(parent,"Concurrent requests","How many transfers run at once.",1,12,this.setup.ConcurrentRequests,v=>this.setup.SetConcurrency(v));
            this.AddSliderInt(parent,"In-flight MB limit","Bytes allowed in flight. 0 = unlimited.",0,64,(int)(this.setup.Options.MaximumInFlightBytes/1048576),v=>this.setup.SetMaximumInFlightMegabytes(v));
            this.AddSlider(parent,"Decoded memory MB","Budget for decoded tiles. Unused tiles are evicted oldest first.",0.05f,192f,(float)(this.setup.Options.DecodedMemoryBudget/1048576.0),"0.00",v=>this.setup.SetDecodedBudgetMegabytes(v));
            this.AddSlider(parent,"Frame CPU ms","CPU time per frame allowed for decoding.",0.1f,8f,(float)this.setup.FrameBudgetMilliseconds,"0.0",v=>this.setup.SetFrameBudgetMilliseconds(v));
            this.AddSliderInt(parent,"Coalesce gap bytes","Neighbouring ranges closer than this are fetched as one request.",0,65536,this.setup.Options.MaximumCoalesceGap,v=>this.setup.SetCoalesceGapBytes(v));
            this.AddSliderInt(parent,"Retries","How many times a failed transfer is retried.",0,6,this.setup.Options.MaximumRetries,v=>this.setup.SetMaximumRetries(v));
            this.AddToggle(parent,"Verify content ids","Check every downloaded content against its id. Turn off to see damaged data reach the decoder (the decoder rejects it, so the tile fails instead of the download being repeated).",this.setup.Options.VerifyIntegrity,v=>this.setup.SetVerifyIntegrity(v));

            parent.Add(this.Heading("Actions"));
            this.AddButtons(parent,
                ("Preload region","Ask for the tiles one level finer than the view, with the ring, at low priority. Progress is shown below.",()=>this.preloadLabel.text="Preload: "+this.driver.StartPreload()+" tiles requested"),
                ("Cancel preload","Stop asking for the preloaded tiles.",()=>{this.driver.CancelPreload();this.preloadLabel.text="Preload: cancelled";}));
            this.preloadLabel=new Label("Preload: none");this.preloadLabel.style.color=Dim;this.preloadLabel.style.fontSize=11;parent.Add(this.preloadLabel);
            this.AddButtons(parent,
                ("Invalidate all","Forget every tile's state. Tiles in view are fetched again (from the cache when it still has them).",()=>this.setup.InvalidateAll()),
                ("Update data to v2","Switch to a new version of the pack. Contents change, so the content ids change and everything is fetched again.",()=>this.setup.UpdateVersion()));
            this.AddButtons(parent,
                ("Clear caches","Empty the memory and disk stores (already decoded tiles stay until invalidated).",()=>this.setup.ClearCaches()),
                ("Clear + invalidate","Empty the stores and invalidate everything: a cold start without restarting.",()=>{this.setup.ClearCaches();this.setup.InvalidateAll();}));
            this.AddButtons(parent,
                ("Restart","Rebuild the host. The disk cache is kept: the same view should be served from the cache.",()=>this.setup.Restart(false)),
                ("Cold restart","Rebuild the host after emptying the caches.",()=>this.setup.Restart(true)));
            this.sourceDropdown=new DropdownField("Source",new List<string>{"memory (synthetic)","real pack (file / HTTP Range)"},this.setup.Source==InspectorSource.Memory?0:1);
            this.sourceDropdown.tooltip="Where the bytes come from. Switching rebuilds the host.";
            this.sourceDropdown.RegisterValueChangedCallback(e=>{
                InspectorSource wanted=this.sourceDropdown.index==0?InspectorSource.Memory:InspectorSource.Real;
                if(wanted!=this.setup.Source){this.setup.Restart(wanted,false);}
            });
            this.StyleField(this.sourceDropdown);parent.Add(this.sourceDropdown);

            parent.Add(this.Heading("Checks"));
            this.AddButtons(parent,
                ("Run scripted check","Run all 10 stages (cold start, pan, slow network, failures, damage, absent/unavailable, preload, pin and budget, data update, restart) and show PASS/FAIL.",()=>this.scenario.Run()),
                ("Reset invariants","Clear the invariant violation history.",()=>this.monitor.ResetHistory()));
            this.scenarioLabel=new Label("Script: not run");this.scenarioLabel.style.color=Text;this.scenarioLabel.style.fontSize=11;this.scenarioLabel.style.whiteSpace=WhiteSpace.Normal;
            parent.Add(this.scenarioLabel);
            if(InspectorWebQuery.Get("inspector-script")=="1"){this.scenario.Run();}
            if(InspectorWebQuery.Get("inspector-tour")=="1"){this.tourToggle.value=true;}
        }

        private Toggle AddToggle(VisualElement parent,string label,string tooltip,bool value,Action<bool> onChange){
            try{
                var toggle=new Toggle(label){value=value,tooltip=tooltip};
                toggle.labelElement.style.color=Text;toggle.labelElement.style.minWidth=230;
                toggle.RegisterValueChangedCallback(e=>onChange(e.newValue));
                parent.Add(toggle);
                return toggle;
            }catch(Exception error){
                Debug.LogError("[StreamingInspector] could not build the control '"+label+"': "+error);
                return null;
            }
        }

        private Slider AddSlider(VisualElement parent,string label,string tooltip,float min,float max,float value,string format,Action<float> onChange){
            try{
                var slider=new Slider(label,min,max){value=Mathf.Clamp(value,min,max),showInputField=true,tooltip=tooltip};
                slider.labelElement.style.color=Text;slider.labelElement.style.minWidth=120;
                slider.RegisterValueChangedCallback(e=>onChange(e.newValue));
                parent.Add(slider);
                return slider;
            }catch(Exception error){
                Debug.LogError("[StreamingInspector] could not build the control '"+label+"': "+error);
                return null;
            }
        }

        private SliderInt AddSliderInt(VisualElement parent,string label,string tooltip,int min,int max,int value,Action<int> onChange){
            try{
                var slider=new SliderInt(label,min,max){value=Mathf.Clamp(value,min,max),showInputField=true,tooltip=tooltip};
                slider.labelElement.style.color=Text;slider.labelElement.style.minWidth=120;
                slider.RegisterValueChangedCallback(e=>onChange(e.newValue));
                parent.Add(slider);
                return slider;
            }catch(Exception error){
                Debug.LogError("[StreamingInspector] could not build the control '"+label+"': "+error);
                return null;
            }
        }

        private void AddButtons(VisualElement parent,params (string label,string tooltip,Action onClick)[] items){
            var row=new VisualElement();row.style.flexDirection=FlexDirection.Row;row.style.marginTop=4;
            for(int i=0;i<items.Length;i++){
                var button=new Button(items[i].onClick){text=items[i].label,tooltip=items[i].tooltip};
                button.style.flexGrow=1;button.style.marginRight=4;
                button.style.color=Good;button.style.backgroundColor=new Color(0.03f,0.1f,0.06f,0.9f);
                row.Add(button);
            }
            parent.Add(row);
        }

        private void StyleField(DropdownField field){
            field.labelElement.style.color=Text;field.labelElement.style.minWidth=70;
            field.style.marginTop=4;
        }

        // ---- 更新 ----
        private void SyncControls(){
            // カメラが外(ドラッグ・ホイール・巡回)で動いたとき、スライダーを合わせる。
            if(this.zoomSlider==null||this.tourToggle==null||this.secondToggle==null||this.pinToggle==null||this.layerDropdown==null){return;}
            float zoom=(float)this.driver.Camera.Zoom;
            if(Mathf.Abs(this.zoomSlider.value-zoom)>0.01f){this.settingZoom=true;this.zoomSlider.SetValueWithoutNotify(zoom);this.settingZoom=false;}
            if(this.tourToggle.value!=this.driver.Tour){this.tourToggle.SetValueWithoutNotify(this.driver.Tour);}
            if(this.secondToggle.value!=this.driver.SecondWriter){this.secondToggle.SetValueWithoutNotify(this.driver.SecondWriter);}
            if(this.pinToggle.value!=this.driver.PinVisible){this.pinToggle.SetValueWithoutNotify(this.driver.PinVisible);}
            int layerIndex=(int)this.driver.Layer-1;
            if(this.layerDropdown.index!=layerIndex){this.layerDropdown.SetValueWithoutNotify(this.layerDropdown.choices[layerIndex]);}
        }

        private void Sample(){
            StreamingHost host=this.setup.Host;
            if(host==null){return;}
            StreamingStats s=host.GetStats();
            float now=Time.unscaledTime;
            float dt=Mathf.Max(0.05f,now-this.lastSampleTime);
            float kilobytesPerSecond=this.lastSampleTime>0f?Mathf.Max(0f,(s.BytesReceived-this.lastBytes)/1024f/dt):0f;
            this.lastBytes=s.BytesReceived;this.lastSampleTime=now;
            this.inFlightLine.Add(s.InFlightRequests);
            this.residentLine.Add(s.Resident);
            this.throughputLine.Add(kilobytesPerSecond);
        }

        private void RefreshText(){
            StreamingHost host=this.setup.Host;
            if(host==null){this.stats.text="No host.";return;}
            StreamingStats s=host.GetStats();
            StreamingOptions o=this.setup.Options;
            // 不変条件
            bool healthy=this.monitor.Healthy&&this.monitor.ViolatingFrames==0;
            this.chip.text=this.monitor.Healthy?(this.monitor.ViolatingFrames==0?"INVARIANTS OK":"INVARIANTS OK NOW (violated "+this.monitor.ViolatingFrames+" frames before)"):"INVARIANT VIOLATED";
            this.chip.style.color=healthy?Good:Bad;
            if(this.scenario.IsRunning){this.scriptChip.text="SCRIPT: running "+this.scenario.CurrentStep+" ("+this.scenario.Steps.Count+" done)";this.scriptChip.style.color=Text;}
            else if(this.scenario.IsFinished){
                int failed=0;for(int i=0;i<this.scenario.Steps.Count;i++){if(!this.scenario.Steps[i].Passed){failed++;}}
                this.scriptChip.text=this.scenario.AllPassed?"SCRIPT: ALL PASSED ("+this.scenario.Steps.Count+" checks)":"SCRIPT: FAILED ("+failed+" of "+this.scenario.Steps.Count+")";
                this.scriptChip.style.color=this.scenario.AllPassed?Good:Bad;
            }
            this.builder.Clear();
            this.builder.Append(this.monitor.FramesChecked).Append(" frames checked, ").Append(this.monitor.ResidentChecked).Append(" resident payloads re-verified\n");
            for(int i=0;i<this.monitor.History.Count;i++){this.builder.Append("! ").Append(this.monitor.History[i]).Append('\n');}
            this.invariants.text=this.builder.ToString();
            this.invariants.style.color=this.monitor.History.Count>0?Bad:Dim;
            this.builder.Clear();
            this.builder.Append("Source: ").Append(this.setup.SourceDescription).Append('\n');
            this.builder.Append("Layer ").Append(this.driver.Layer).Append("  view level ").Append(this.driver.ViewLevel).Append("  zoom ").Append(this.driver.Camera.Zoom.ToString("0.00")).Append("  wants ").Append(this.driver.WantedCount).Append(" tiles\n");
            this.builder.Append("Resident ").Append(s.Resident).Append("  Pending ").Append(s.Pending).Append("  Failed ").Append(s.Failed).Append("  Absent ").Append(s.Absent).Append("  Unavailable ").Append(s.Unavailable).Append('\n');
            this.builder.Append("In flight ").Append(s.InFlightRequests).Append('/').Append(o.MaximumInFlightRequests).Append(" requests, ").Append((s.InFlightBytes/1024.0).ToString("0")).Append(" KB\n");
            this.builder.Append("Requests ").Append(s.RequestsStarted).Append(" started, ").Append(s.RequestsCompleted).Append(" done, ").Append(s.RequestsFailed).Append(" failed, ").Append(s.RequestsCanceled).Append(" canceled, ").Append(s.Coalesced).Append(" merged\n");
            this.builder.Append("Downloaded ").Append((s.BytesReceived/1048576.0).ToString("0.00")).Append(" MB   store hits ").Append(s.StoreHits).Append("   evictions ").Append(s.Evictions).Append('\n');
            this.builder.Append("Decoded ").Append((s.DecodedBytes/1048576.0).ToString("0.00")).Append(o.DecodedMemoryBudget>0?" / "+(o.DecodedMemoryBudget/1048576.0).ToString("0.00"):"").Append(" MB   live payloads ").Append(this.setup.Decoder.LiveCount).Append('\n');
            this.builder.Append("Integrity failures ").Append(s.IntegrityFailures).Append(" (damaged downloads delivered: ").Append(this.setup.ContentFaults.Injected).Append(")  decode failures ").Append(s.DecodeFailures).Append('\n');
            this.builder.Append("Pins ").Append(this.driver.PinCount).Append("   data version ").Append(this.setup.Version);
            if(this.setup.DiskStore!=null){this.builder.Append("   disk cache ").Append(this.setup.DiskStore.Count).Append(" files, ").Append((this.setup.DiskStore.UsedBytes/1048576.0).ToString("0.0")).Append(" MB");}
            this.stats.text=this.builder.ToString();
            this.builder.Clear();
            List<string> pending=host.DescribePending(4);
            for(int i=0;i<pending.Count;i++){this.builder.Append(pending[i]).Append('\n');}
            this.pendingLabel.text=this.builder.Length>0?"Pending examples:\n"+this.builder:"";
            int[] c=this.grid.StateCounts;
            this.legendCounts.text="Tiles: "+c[(int)PayloadState.Unknown]+" unknown, "+c[(int)PayloadState.Pending]+" pending, "+c[(int)PayloadState.Resident]+" resident, "+c[(int)PayloadState.Failed]+" failed, "+c[(int)PayloadState.Absent]+" absent, "+c[(int)PayloadState.Unavailable]+" unavailable";
            this.builder.Clear();
            IReadOnlyList<string> log=this.setup.Log;
            for(int i=Math.Max(0,log.Count-12);i<log.Count;i++){this.builder.Append(log[i]).Append('\n');}
            this.logLabel.text=this.builder.ToString();
            if(this.driver.HasPreload){
                this.preloadLabel.text="Preload: "+(this.driver.PreloadProgress*100f).ToString("0")+"% of "+this.driver.PreloadCount+" tiles"+(this.driver.PreloadHasFailures?" (some failed)":"");
            }
            this.builder.Clear();
            if(this.scenario.IsRunning){this.builder.Append("Running: ").Append(this.scenario.CurrentStep).Append('\n');}
            if(this.scenario.Steps.Count>0||this.scenario.IsFinished){
                this.builder.Append(this.scenario.IsFinished?(this.scenario.AllPassed?"ALL STAGES PASSED\n":"SOME STAGES FAILED\n"):"");
                for(int i=0;i<this.scenario.Steps.Count;i++){this.builder.Append(this.scenario.Steps[i].Passed?"PASS  ":"FAIL  ").Append(this.scenario.Steps[i].Name).Append('\n');}
            }
            this.scenarioLabel.text=this.builder.Length>0?this.builder.ToString():"Script: not run";
        }

        private void OnDestroy(){this.grid?.Dispose();}

        /// <summary>折れ線(最新の 240 サンプル = 約 60 秒)を描く小さな部品。</summary>
        private sealed class Sparkline{
            private readonly TimeSeries series=new TimeSeries(240);
            private readonly Color color;
            private readonly Label caption;
            private readonly string title;
            private readonly VisualElement plot;
            public readonly VisualElement Root=new VisualElement();

            public Sparkline(string title,Color color){
                this.color=color;this.title=title;
                this.Root.style.marginRight=8;
                this.caption=new Label(title);this.caption.style.color=color;this.caption.style.fontSize=11;
                this.Root.Add(this.caption);
                this.plot=new VisualElement();
                this.plot.style.width=250;this.plot.style.height=54;
                this.plot.style.backgroundColor=new Color(0.01f,0.02f,0.02f,0.9f);
                this.plot.generateVisualContent+=this.Draw;
                this.Root.Add(this.plot);
            }

            public void Add(float value){
                this.series.Add(value);
                this.caption.text=this.title+" (now "+value.ToString("0")+", max "+Mathf.Max(1f,this.series.Maximum).ToString("0")+")";
                this.plot.MarkDirtyRepaint();
            }

            private void Draw(MeshGenerationContext context){
                int n=this.series.Count;
                if(n<2){return;}
                Rect rect=this.plot.contentRect;
                if(rect.width<=1||rect.height<=1){return;}
                float max=Mathf.Max(1f,this.series.Maximum);
                var painter=context.painter2D;
                painter.strokeColor=this.color;painter.lineWidth=1.5f;
                painter.BeginPath();
                for(int i=0;i<n;i++){
                    float x=rect.width*i/(this.series.Capacity-1)+rect.width*(this.series.Capacity-n)/(this.series.Capacity-1);
                    float y=rect.height-rect.height*0.92f*this.series.Get(i)/max-2f;
                    if(i==0){painter.MoveTo(new Vector2(x,y));}else{painter.LineTo(new Vector2(x,y));}
                }
                painter.Stroke();
            }
        }
    }
}
