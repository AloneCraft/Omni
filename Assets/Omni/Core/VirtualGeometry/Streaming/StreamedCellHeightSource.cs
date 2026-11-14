using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Omni.Streaming;
using UnityEngine;
using VirtualGeometry.World;

namespace VirtualGeometry.Streaming{
    /// <summary>VG の <see cref="PlanetCellKey"/>(96 bit の格子番号)と、ストリーミングのキー <see cref="StreamKey"/>(31 階層まで)の対応。</summary>
    public static class CellKeyMap{
        /// <summary>階層が <see cref="StreamKey.MaximumLevel"/> を超える、または格子番号が 32 bit に収まらない Cell は false。</summary>
        public static bool TryToStreamKey(uint layer,in PlanetCellKey key,out StreamKey streamKey){
            streamKey=default;
            if(key.Level>StreamKey.MaximumLevel||key.X.High!=0||key.Y.High!=0||key.X.Low>uint.MaxValue||key.Y.Low>uint.MaxValue){return false;}
            streamKey=new StreamKey(layer,key.Face,key.Level,(uint)key.X.Low,(uint)key.Y.Low);
            return true;
        }

        public static PlanetCellKey ToCellKey(in StreamKey key)=>new PlanetCellKey(key.Face,key.Level,new PlanetCellCoordinate(key.X,0),new PlanetCellCoordinate(key.Y,0));
    }

    /// <summary>
    /// <see cref="IPlanetCellHeightSource"/> をストリーミング(<see cref="StreamingHost"/>)で満たす。階層が maximumLevel 以下の Cell は、その Cell の格子の高さ
    /// (<see cref="CellHeightGrid"/>)が常駐したら Ready、届くまで Pending(取得を宣言)。カタログが「無い」(Absent)と答えた Cell と、階層が深い Cell は
    /// NotProvided(高さの供給元 = <see cref="StreamedPlanetHeightProvider"/> などで作る)。取得に失敗した・取得手段が無い・pack に無い Cell は Unavailable
    /// (作らない。偽の高さで埋めない。pack は階層 0〜MaximumLevel の全 Cell を持つこと)。
    /// 階層が深い Cell を問い合わせると、その祖先(階層 MaximumLevel)の格子を手元に確保(pin)し、確保できてから NotProvided を返す
    /// (深い Cell を作る供給元が、同じ格子から補間するため)。届いていなければ Pending。
    /// 宣言は <see cref="PublishInterest"/> が行う(毎 frame、描画の後に呼ぶ)。直近 <see cref="InterestFrames"/> frame に問い合わせのあった Cell だけを宣言し続ける。
    /// </summary>
    public sealed partial class StreamedCellHeightSource:IPlanetGridHeightSource,IDisposable{
        private struct Want{public float Priority;public int Frame;}

        private readonly StreamingHost host;
        private readonly uint layer;
        private readonly int maximumLevel;
        private readonly IInterestWriter interest;
        private readonly Dictionary<StreamKey,Want> wants=new Dictionary<StreamKey,Want>();
        private readonly List<StreamKey> expired=new List<StreamKey>();
        private int frame;
        private sealed class Pin{public PayloadLease Lease;public int Frame;}
        private readonly Dictionary<StreamKey,Pin> pins=new Dictionary<StreamKey,Pin>();
        private readonly ConcurrentDictionary<StreamKey,CellHeightGrid> pinnedGrids=new ConcurrentDictionary<StreamKey,CellHeightGrid>();
        private readonly int[] faceOrder=new int[CubeSphere.FaceCount];

        /// <summary>この frame 数より古い問い合わせは、宣言から外す。</summary>
        public int InterestFrames=2;
        /// <summary>確保(pin)した祖先の格子を、この frame 数使われなければ手放す。</summary>
        public int PinFrames=1200;
        /// <summary>確保する格子の数の上限(超えたら使われていない古いものから手放す)。</summary>
        public int MaximumPinned=512;
        public int PinnedCount=>this.pins.Count;
        public int PendingQueries{get;private set;}
        public int ReadyQueries{get;private set;}
        public int UnavailableQueries{get;private set;}

        public StreamedCellHeightSource(StreamingHost host,uint layer,int maximumLevel){
            this.host=host??throw new ArgumentNullException(nameof(host));
            if(maximumLevel<0||maximumLevel>StreamKey.MaximumLevel){throw new ArgumentOutOfRangeException(nameof(maximumLevel));}
            this.layer=layer;this.maximumLevel=maximumLevel;
            this.interest=host.CreateInterest();
        }

        public int MaximumLevel=>this.maximumLevel;
        public uint Layer=>this.layer;
        /// <summary>予測Cellの元データの取得失敗を、未到着と区別する。新しい要求やpinは作らない。</summary>
        public PlanetCellHeightStatus PredictionStatus(in PlanetCellKey key){
            var ancestor=key;while(ancestor.Level>this.maximumLevel)ancestor=ancestor.Parent();
            if(!CellKeyMap.TryToStreamKey(this.layer,in ancestor,out var streamKey))return PlanetCellHeightStatus.Unavailable;
            var state=this.host.GetState(streamKey);
            if(state==PayloadState.Failed||state==PayloadState.Unavailable||state==PayloadState.Absent)return PlanetCellHeightStatus.Unavailable;
            return state==PayloadState.Resident?PlanetCellHeightStatus.Ready:PlanetCellHeightStatus.Pending;
        }

        public PlanetCellHeightStatus TryGetRingHeights(in PlanetCellKey key,float priority,double[] ringHeights,double[] shadingHeights,out bool hasShading){
            hasShading=false;
            if(key.Level>this.maximumLevel){
                PlanetCellKey ancestor=key;
                while(ancestor.Level>this.maximumLevel){ancestor=ancestor.Parent();}
                if(!CellKeyMap.TryToStreamKey(this.layer,in ancestor,out StreamKey ancestorKey)){return PlanetCellHeightStatus.NotProvided;}
                PlanetCellHeightStatus pinned=this.EnsurePinned(ancestorKey,priority);
                return pinned==PlanetCellHeightStatus.Ready?PlanetCellHeightStatus.NotProvided:pinned;
            }
            if(!CellKeyMap.TryToStreamKey(this.layer,in key,out StreamKey streamKey)){return PlanetCellHeightStatus.NotProvided;}
            PayloadState state=this.host.GetState(streamKey);
            if(state==PayloadState.Resident&&this.host.TryAcquire(streamKey,out PayloadLease lease)){
                var grid=lease.Payload as CellHeightGrid;
                if(grid==null||grid.Heights.Length!=ringHeights.Length){lease.Dispose();this.UnavailableQueries++;return PlanetCellHeightStatus.Unavailable;}
                hasShading=grid.HasShading&&shadingHeights!=null;
                grid.CopyTo(ringHeights,hasShading?shadingHeights:null);
                // 最も細かい階層の Cell は、子(階層 MaximumLevel を超える Cell)の補間の基になる。子の問い合わせより前に、格子を確保しておく
                // (子の枠は割り当ての時に高さで持ち上げられ、その高さを確保した格子から求めるため)。
                if(key.Level==this.maximumLevel&&!this.pins.ContainsKey(streamKey)){
                    this.pins[streamKey]=new Pin{Lease=lease,Frame=this.frame};
                    this.pinnedGrids[streamKey]=grid;
                }else{
                    lease.Dispose();
                }
                this.ReadyQueries++;
                return PlanetCellHeightStatus.Ready;
            }
            // pack に無い Cell(Absent)は、親から導く規則がまだ無いので、偽の高さで埋めずに作らない。
            if(state==PayloadState.Absent){this.UnavailableQueries++;return PlanetCellHeightStatus.Unavailable;}
            this.Remember(streamKey,priority);
            if(state==PayloadState.Failed||state==PayloadState.Unavailable){this.UnavailableQueries++;return PlanetCellHeightStatus.Unavailable;}
            this.PendingQueries++;
            return PlanetCellHeightStatus.Pending;
        }

        // 階層 MaximumLevel の Cell の格子を手元に確保する(深い Cell が補間に使う。手放すまで host に追い出されない)。
        private PlanetCellHeightStatus EnsurePinned(in StreamKey key,float priority){
            if(this.pins.TryGetValue(key,out Pin existing)){existing.Frame=this.frame;return PlanetCellHeightStatus.Ready;}
            PayloadState state=this.host.GetState(key);
            if(state==PayloadState.Resident&&this.host.TryAcquire(key,out PayloadLease lease)){
                var grid=lease.Payload as CellHeightGrid;
                if(grid==null){lease.Dispose();this.UnavailableQueries++;return PlanetCellHeightStatus.Unavailable;}
                this.pins[key]=new Pin{Lease=lease,Frame=this.frame};
                this.pinnedGrids[key]=grid;
                return PlanetCellHeightStatus.Ready;
            }
            if(state==PayloadState.Absent){this.UnavailableQueries++;return PlanetCellHeightStatus.Unavailable;}
            this.Remember(key,priority);
            if(state==PayloadState.Failed||state==PayloadState.Unavailable){this.UnavailableQueries++;return PlanetCellHeightStatus.Unavailable;}
            this.PendingQueries++;
            return PlanetCellHeightStatus.Pending;
        }

        /// <summary>
        /// 単位方向 (x, y, z) の下の、階層 MaximumLevel の格子を確保する(確保済みなら使った frame を更新する)。Cell を作らずに高さを読む利用者
        /// (接地の問い合わせ、カメラの経路の地面など)が、読む前に毎 frame 呼ぶ。確保は Cell を作るときの問い合わせでしか更新されないので、
        /// 呼ばないと、作り終えた Cell の下の格子は <see cref="PinFrames"/> frame 後に手放され、読めなくなる(fps が高いほど早い)。
        /// 届いていなければ取得を宣言して Pending。main thread から呼ぶ。
        /// </summary>
        public PlanetCellHeightStatus RequestGridAt(double x,double y,double z,float priority){
            int[] faces=this.faceOrder;
            if(CubeGridMap.FacesNearestFirst(x,y,z,faces)==0){return PlanetCellHeightStatus.Unavailable;}
            int face=faces[0];
            int quads=PlanetLayerSource.CellQuads;
            if(!CubeGridMap.TryExtendedGrid(x,y,z,face,this.maximumLevel,quads,out double gridU,out double gridV)){return PlanetCellHeightStatus.Unavailable;}
            long last=(1L<<this.maximumLevel)-1;
            long cellX=Math.Min(last,Math.Max(0,(long)Math.Floor(gridU/quads))),cellY=Math.Min(last,Math.Max(0,(long)Math.Floor(gridV/quads)));
            var key=new StreamKey(this.layer,face,this.maximumLevel,(uint)cellX,(uint)cellY);
            return this.EnsurePinned(in key,priority);
        }

        /// <summary>確保(pin)してある格子。別 thread から読んでよい(格子は作られた後に変わらない)。</summary>
        public bool TryGetPinned(in StreamKey key,out CellHeightGrid grid)=>this.pinnedGrids.TryGetValue(key,out grid);

        private void Remember(in StreamKey key,float priority){
            if(this.wants.TryGetValue(key,out Want existing)&&existing.Frame==this.frame&&existing.Priority>=priority){return;}
            this.wants[key]=new Want{Priority=priority,Frame=this.frame};
        }

        /// <summary>直近に問い合わせのあった未到着の Cell を、ストリーミングの関心として宣言する。frame は単調に増える値(Time.frameCount など)。</summary>
        public void PublishInterest(int currentFrame){
            this.frame=currentFrame;
            this.expired.Clear();
            this.interest.Begin();
            foreach(KeyValuePair<StreamKey,Want> pair in this.wants){
                if(currentFrame-pair.Value.Frame>this.InterestFrames){this.expired.Add(pair.Key);continue;}
                this.interest.Want(pair.Key,pair.Value.Priority);
            }
            this.interest.End();
            for(int i=0;i<this.expired.Count;i++){this.wants.Remove(this.expired[i]);}
            this.SweepPins(currentFrame);
        }

        private void SweepPins(int currentFrame){
            if(this.pins.Count==0){return;}
            this.expired.Clear();
            foreach(KeyValuePair<StreamKey,Pin> pair in this.pins){if(currentFrame-pair.Value.Frame>this.PinFrames){this.expired.Add(pair.Key);}}
            // 上限を超えていたら、使われていない古いものから手放す。
            if(this.pins.Count-this.expired.Count>this.MaximumPinned){
                var all=new List<KeyValuePair<StreamKey,Pin>>(this.pins);
                all.Sort((a,b)=>a.Value.Frame.CompareTo(b.Value.Frame));
                for(int i=0;i<all.Count&&this.pins.Count-this.expired.Count>this.MaximumPinned;i++){if(!this.expired.Contains(all[i].Key)){this.expired.Add(all[i].Key);}}
            }
            for(int i=0;i<this.expired.Count;i++){
                StreamKey key=this.expired[i];
                if(this.pins.TryGetValue(key,out Pin pin)){pin.Lease.Dispose();this.pins.Remove(key);}
                this.pinnedGrids.TryRemove(key,out _);
            }
        }

        public void Dispose(){
            this.coarseHeightRanges.Clear();
            this.interest.Dispose();
            this.wants.Clear();
            foreach(Pin pin in this.pins.Values){pin.Lease.Dispose();}
            this.pins.Clear();this.pinnedGrids.Clear();this.variableRings.Clear();
        }
    }

    /// <summary>
    /// <see cref="PlanetHeightTerrainSource"/> に <see cref="StreamedCellHeightSource"/> を接続し、描画の後に関心を宣言する。
    /// host の組み立てと Tick(<see cref="Omni.Streaming.Unity.StreamingBehaviour"/>)は利用者が行う。
    /// Edit Mode でも動く(Scene に保存されず、利用者が足して接続したときだけ関心を宣言する)。
    /// </summary>
    [DefaultExecutionOrder(100)]
    [ExecuteAlways]
    public sealed class StreamedTerrainConnector:MonoBehaviour{
        private StreamedCellHeightSource source;
        private StreamedCellTileSource tiles;
        private PlanetHeightTerrainSource terrain;

        public StreamedCellHeightSource Source=>this.source;
        /// <summary>色のタイルの供給元(<see cref="ConnectTiles"/> の後)。</summary>
        public StreamedCellTileSource Tiles=>this.tiles;

        public void Connect(PlanetHeightTerrainSource terrain,StreamingHost host,uint layer,int maximumLevel){
            this.Connect(host,layer,maximumLevel);
            this.terrain=terrain??throw new ArgumentNullException(nameof(terrain));
            terrain.CellHeights=this.source;
        }

        /// <summary>Moon(汎用版)の汎用mesh供給元へ、Surfaceを生成せず同じ高さstreamを接続する。</summary>
        public void Connect(StreamingHost host,uint layer,int maximumLevel){
            this.Disconnect();
            this.source=new StreamedCellHeightSource(host,layer,maximumLevel);
            UnityEngine.Rendering.RenderPipelineManager.endContextRendering+=this.OnEndContextRendering;
        }

        /// <summary>Cell ごとの色のタイルを接続する(<see cref="Connect"/> の後)。タイルは cache の slice に置かれ、cache の Texture2DArray が shader の global になる想定。</summary>
        public StreamedCellTileSource ConnectTiles(StreamingHost host,uint layer,int maximumLevel,CellTileCache cache,int border){
            if(this.source==null){throw new InvalidOperationException("Connect the height source first.");}
            this.tiles?.Dispose();
            this.tiles=new StreamedCellTileSource(host,layer,maximumLevel,cache,border);
            if(this.terrain!=null){this.terrain.CellProperties=this.tiles;}
            return this.tiles;
        }

        public void Disconnect(){
            UnityEngine.Rendering.RenderPipelineManager.endContextRendering-=this.OnEndContextRendering;
            if(this.terrain!=null&&this.terrain.CellHeights==this.source){this.terrain.CellHeights=null;}
            if(this.terrain!=null&&this.terrain.CellProperties==this.tiles){this.terrain.CellProperties=null;}
            this.source?.Dispose();this.tiles?.Dispose();
            this.source=null;this.tiles=null;this.terrain=null;
        }

        // 描画で出た問い合わせを、次の frame の Tick に間に合うよう、描画の直後に宣言する。
        private void OnEndContextRendering(UnityEngine.Rendering.ScriptableRenderContext context,List<Camera> cameras){
            this.source?.PublishInterest(Time.frameCount);
            this.tiles?.PublishInterest(Time.frameCount);
        }

        private void LateUpdate(){
            this.source?.PublishInterest(Time.frameCount);
            this.tiles?.PublishInterest(Time.frameCount);
        }

        private void OnDestroy(){this.Disconnect();}
    }
}
