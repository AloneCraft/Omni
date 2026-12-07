using System;
using System.Collections.Generic;
using Omni.Streaming;
using UnityEngine;

namespace Omni.StreamingInspector{
    /// <summary>
    /// 試験台の関心(欲しいキー)の出し手。カメラ(ドラッグ・ホイール・自動巡回)から <see cref="InterestMath"/> で関心を作り、毎フレーム host へ宣言する。
    /// 2 つ目の書き手(別の場所を見るもう 1 つの関心。優先度の合成を見る)、ピン留め(視野のマスの lease を保持。追い出されないことを見る)、
    /// 一括読み込み(<see cref="StreamingHost.Preload"/>)も持つ。
    /// </summary>
    [DefaultExecutionOrder(-50)]
    [DisallowMultipleComponent]
    public sealed class InterestDriver:MonoBehaviour{
        public const int RingMargin=1;
        public const int MaximumTilesPerWriter=1500;
        public const int MaximumPins=512;

        [SerializeField] private InspectorSetup setup;

        private StreamingHost writerHost;
        private IInterestWriter writer,secondWriter;
        private readonly List<KeyValuePair<StreamKey,float>> scratch=new List<KeyValuePair<StreamKey,float>>();
        private readonly List<PayloadLease> pins=new List<PayloadLease>();
        private PreloadHandle preload;
        private float nextPinRefresh;
        private double tourStart;

        [System.NonSerialized] public InspectorCamera Camera;
        public bool Tour{get;set;}
        public bool SecondWriter{get;set;}
        public bool PinVisible{get;set;}
        public uint Layer=SyntheticWorld.NormalLayer;
        public int WantedCount{get;private set;}
        public int ViewLevel{get;private set;}
        public long PinnedLeasedPayloadsDisposed{get;private set;}
        public int PinCount=>this.pins.Count;
        public bool HasPreload=>this.preload!=null;
        public float PreloadProgress=>this.preload!=null?this.preload.Progress:0f;
        public bool PreloadHasFailures=>this.preload!=null&&this.preload.HasFailures;
        public int PreloadCount=>this.preload!=null?this.preload.Count:0;

        public void Configure(InspectorSetup inspectorSetup){this.setup=inspectorSetup;}

        private void Awake(){this.Camera=new InspectorCamera(0.5,0.5,0);}

        /// <summary>2 つ目の書き手のカメラ(世界の反対側を、少し拡大して見る)。</summary>
        public InspectorCamera SecondCamera{get{
            InspectorCamera main=this.Camera;
            var second=new InspectorCamera(1.0-main.CenterX,1.0-main.CenterY,Math.Min(this.setup!=null?this.setup.MaximumLevel:7,main.Zoom+1.0));
            second.Clamp(this.setup!=null?this.setup.MaximumLevel:7);
            return second;
        }}

        public void Pan(double deltaX,double deltaY){
            InspectorCamera c=this.Camera;c.CenterX+=deltaX;c.CenterY+=deltaY;c.Clamp(this.MaximumZoom);this.Camera=c;
        }

        public void SetCenter(double x,double y){
            InspectorCamera c=this.Camera;c.CenterX=x;c.CenterY=y;c.Clamp(this.MaximumZoom);this.Camera=c;
        }

        public void SetCamera(double x,double y,double zoom){
            var c=new InspectorCamera(x,y,zoom);c.Clamp(this.MaximumZoom);this.Camera=c;
        }

        public void ZoomBy(double delta){
            InspectorCamera c=this.Camera;c.Zoom+=delta;c.Clamp(this.MaximumZoom);this.Camera=c;
        }

        public double MaximumZoom=>this.setup!=null?Math.Max(0,this.setup.MaximumLevel-2):5;

        public void StartTour(bool on){
            this.Tour=on;
            this.tourStart=Time.realtimeSinceStartupAsDouble;
        }

        /// <summary>いまの視野の階層より 1 つ細かい階層の、視野+外周のマスを一括読み込みにする(進捗は <see cref="PreloadProgress"/>)。</summary>
        public int StartPreload(){
            this.CancelPreload();
            if(this.setup==null||this.setup.Host==null){return 0;}
            int level=Math.Min(this.setup.MaximumLevel,InterestMath.ViewLevel(this.Camera.Zoom,this.setup.MaximumLevel)+1);
            InterestMath.TileRange(this.Camera,level,RingMargin,out uint x0,out uint y0,out uint x1,out uint y1);
            var keys=new List<StreamKey>();
            for(uint y=y0;y<=y1;y++){for(uint x=x0;x<=x1;x++){keys.Add(new StreamKey(this.Layer,SyntheticWorld.Face,level,x,y));}}
            this.preload=this.setup.Host.Preload(keys,-1f);
            return keys.Count;
        }

        public void CancelPreload(){
            this.preload?.Dispose();
            this.preload=null;
        }

        private void OnDestroy(){
            this.ReleasePins();
            this.CancelPreload();
            this.writer?.Dispose();this.secondWriter?.Dispose();
        }

        private void Update(){
            if(this.setup==null||!this.setup.Initialized||this.setup.Host==null){return;}
            if(this.writerHost!=this.setup.Host){this.Reattach();}
            if(this.Tour){this.Camera=InterestMath.TourCamera(Time.realtimeSinceStartupAsDouble-this.tourStart,this.MaximumZoom);}
            int maximumLevel=this.setup.MaximumLevel;
            this.ViewLevel=InterestMath.ViewLevel(this.Camera.Zoom,maximumLevel);
            this.scratch.Clear();
            InterestMath.Compute(this.Layer,SyntheticWorld.Face,maximumLevel,this.Camera,RingMargin,MaximumTilesPerWriter,this.scratch);
            this.writer.Begin();
            for(int i=0;i<this.scratch.Count;i++){this.writer.Want(this.scratch[i].Key,this.scratch[i].Value);}
            this.writer.End();
            this.WantedCount=this.scratch.Count;
            if(this.SecondWriter){
                this.scratch.Clear();
                InterestMath.Compute(this.Layer,SyntheticWorld.Face,maximumLevel,this.SecondCamera,0,MaximumTilesPerWriter,this.scratch);
                this.secondWriter.Begin();
                for(int i=0;i<this.scratch.Count;i++){this.secondWriter.Want(this.scratch[i].Key,this.scratch[i].Value*0.5f);}
                this.secondWriter.End();
                this.WantedCount+=this.scratch.Count;
            }else{
                this.secondWriter.Begin();this.secondWriter.End();
            }
            if(this.PinVisible){
                if(Time.unscaledTime>=this.nextPinRefresh){this.nextPinRefresh=Time.unscaledTime+0.5f;this.RefreshPins();}
                this.CheckPins();
            }else if(this.pins.Count>0){
                this.ReleasePins();
            }
        }

        private void Reattach(){
            this.ReleasePins();
            this.preload=null; // host が替わったので、古い handle は無効。
            this.writer?.Dispose();this.secondWriter?.Dispose();
            this.writerHost=this.setup.Host;
            this.writer=this.writerHost.CreateInterest();
            this.secondWriter=this.writerHost.CreateInterest();
        }

        // ---- ピン留め: 視野の階層で常駐しているマスの lease を持つ(追い出されないはず) ----
        private void RefreshPins(){
            StreamingHost host=this.setup.Host;
            int level=this.ViewLevel;
            InterestMath.TileRange(this.Camera,level,0,out uint x0,out uint y0,out uint x1,out uint y1);
            var wanted=new HashSet<StreamKey>();
            for(uint y=y0;y<=y1&&wanted.Count<MaximumPins;y++){for(uint x=x0;x<=x1&&wanted.Count<MaximumPins;x++){wanted.Add(new StreamKey(this.Layer,SyntheticWorld.Face,level,x,y));}}
            for(int i=this.pins.Count-1;i>=0;i--){
                if(!wanted.Contains(this.pins[i].Key)){this.pins[i].Dispose();this.pins.RemoveAt(i);}else{wanted.Remove(this.pins[i].Key);}
            }
            foreach(StreamKey key in wanted){
                if(this.pins.Count>=MaximumPins){break;}
                if(host.GetState(key)==PayloadState.Resident&&host.TryAcquire(key,out PayloadLease lease)){this.pins.Add(lease);}
            }
        }

        private void CheckPins(){
            for(int i=0;i<this.pins.Count;i++){
                if(this.pins[i].Payload is SyntheticPayload payload&&payload.Disposed){this.PinnedLeasedPayloadsDisposed++;}
            }
        }

        public void ResetPinCounters(){this.PinnedLeasedPayloadsDisposed=0;}

        public void ReleasePins(){
            for(int i=0;i<this.pins.Count;i++){
                // host を作り直した後の古い lease も戻せるようにする(診断の道具なので、戻せなくても続ける)。
                try{this.pins[i].Dispose();}catch(Exception){}
            }
            this.pins.Clear();
        }
    }
}
