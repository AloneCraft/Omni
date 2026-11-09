using System;
using System.Collections.Generic;
using Omni.Streaming;
using Omni.Streaming.Formats;
using UnityEngine;
using VirtualGeometry.World;

namespace VirtualGeometry.Streaming{
    /// <summary>
    /// 届いた画像タイル(<see cref="ImageTile"/>)を GPU の <see cref="Texture2DArray"/> の slice に置くキャッシュ。slice は最近使った順(frame の番号)で再利用する。
    /// GPU が BC1 を使えるときは BC1 のまま置き(展開しない)、使えないときは RGBA32 へ展開して置く。mip は持たない
    /// (Cell は画面の密度に合わせて選ばれるので、タイルは拡大して使う)。sRGB の画像として扱う。
    /// </summary>
    public sealed class CellTileCache:IDisposable{
        private readonly Dictionary<StreamKey,int> sliceByKey=new Dictionary<StreamKey,int>();
        private readonly StreamKey[] keyBySlot;
        private readonly bool[] occupied;
        private readonly int[] lastUsedFrame;
        private readonly Stack<int> free=new Stack<int>();
        // Store で置いたが、まだ Apply(GPU への送り)をしていない slice。中身は GPU 上では空(BC1 では黒)なので、Apply が済むまで使わせない。
        private readonly bool[] unapplied;
        private readonly List<int> unappliedSlices=new List<int>();
        private readonly HashSet<StreamKey> required=new HashSet<StreamKey>();
        private bool dirty;

        public CellTileCache(int capacity,int tileSize,bool allowBc1=true){
            if(capacity<1||capacity>2048){throw new ArgumentOutOfRangeException(nameof(capacity));}
            if(tileSize<4||(tileSize&3)!=0){throw new ArgumentOutOfRangeException(nameof(tileSize),"The tile size must be a multiple of 4.");}
            this.Capacity=capacity;this.TileSize=tileSize;
            this.IsBc1=allowBc1&&SystemInfo.SupportsTextureFormat(TextureFormat.DXT1);
            this.Texture=new Texture2DArray(tileSize,tileSize,capacity,this.IsBc1?TextureFormat.DXT1:TextureFormat.RGBA32,false,false){
                name="CellTiles",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear,anisoLevel=1,
            };
            this.keyBySlot=new StreamKey[capacity];this.occupied=new bool[capacity];this.lastUsedFrame=new int[capacity];this.unapplied=new bool[capacity];
            for(int i=capacity-1;i>=0;i--){this.free.Push(i);}
        }

        public Texture2DArray Texture{get;}
        public int Capacity{get;}
        public int TileSize{get;}
        public bool IsBc1{get;}
        public int Count=>this.sliceByKey.Count;
        public long Uploads{get;private set;}
        public long Evictions{get;private set;}
        public long Rejected{get;private set;}
        /// <summary>先読みは空きsliceだけ使い、現在の表示を追い出さない。</summary>
        public bool Contains(in StreamKey key)=>this.sliceByKey.ContainsKey(key);
        public bool HasFreeSlice=>this.free.Count>0;
        public bool RequiredReservationTemporarilyBlocked{get;private set;}
        public bool CanStorePrediction(int frame){
            int missing=0,available=this.free.Count;
            foreach(var key in this.required){if(!this.sliceByKey.ContainsKey(key)){missing++;}}
            for(int i=0;i<this.Capacity;i++){if(this.occupied[i]&&!this.required.Contains(this.keyBySlot[i])&&!this.unapplied[i]&&this.lastUsedFrame[i]<frame-2){available++;}}
            return available>missing;
        }
        /// <summary>直近の移動に必要な色の集合を一括予約する。表示中・upload中のsliceを保護し、失敗時は前の予約を維持する。</summary>
        public bool TryReserveRequired(IReadOnlyCollection<StreamKey> keys,int frame){
            if(keys==null){throw new ArgumentNullException(nameof(keys));}
            int protectedOutside=0,temporaryOutside=0;
            this.RequiredReservationTemporarilyBlocked=false;
            for(int i=0;i<this.Capacity;i++){
                if(!this.occupied[i]||this.ContainsKey(keys,this.keyBySlot[i])){continue;}
                if(this.unapplied[i]||this.lastUsedFrame[i]>=frame-2){
                    protectedOutside++;
                    if(this.unapplied[i]||this.required.Contains(this.keyBySlot[i])){temporaryOutside++;}
                }
            }
            if(keys.Count+protectedOutside>this.Capacity){
                this.RequiredReservationTemporarilyBlocked=keys.Count+protectedOutside-temporaryOutside<=this.Capacity;
                return false;
            }
            this.required.Clear();foreach(var key in keys){this.required.Add(key);}
            return true;
        }
        private bool ContainsKey(IReadOnlyCollection<StreamKey> keys,StreamKey key){
            if(keys is HashSet<StreamKey> set){return set.Contains(key);}
            foreach(var item in keys){if(item.Equals(key)){return true;}}return false;
        }
        /// <summary>予約解除後も、直近の描画・uploadの保護期間は維持する。</summary>
        public void CancelRequiredReservation(){this.required.Clear();this.RequiredReservationTemporarilyBlocked=false;}
        /// <summary>使われなくなった予測sliceだけを返す。直近の描画に触れたsliceは維持する。</summary>
        public bool ReleaseUnusedPrediction(in StreamKey key,int frame){
            if(!this.sliceByKey.TryGetValue(key,out int slice))return true;
            if(this.required.Contains(key)||this.lastUsedFrame[slice]>=frame-2||this.unapplied[slice])return false;
            this.sliceByKey.Remove(key);this.occupied[slice]=false;this.free.Push(slice);return true;
        }

        /// <summary>
        /// key のタイルが、GPU から読める slice にあれば true(使った frame を記録する)。
        /// <see cref="Store"/> で置いただけの slice(<see cref="Apply"/> の前)は false を返す: Store は描画の最中に走り、Apply は描画の後なので、
        /// 置いた frame の描画に slice を渡すと、その Cell は中身が空(黒)の slice を 1 frame だけ読んでしまう。次の frame(Apply の後)から使える。
        /// </summary>
        public bool TryGetSlice(in StreamKey key,int frame,out int slice){
            if(!this.sliceByKey.TryGetValue(key,out slice)){return false;}
            if(this.unapplied[slice]){slice=-1;return false;}
            this.lastUsedFrame[slice]=frame;
            return true;
        }

        /// <summary>slice の中身が GPU に送られている(<see cref="Apply"/> 済み)なら true。</summary>
        public bool IsUploaded(int slice)=>slice>=0&&slice<this.Capacity&&!this.unapplied[slice];

        /// <summary>
        /// タイルを slice に置く(すでにあればその slice)。いっぱいなら、この frame に使っていない最も古い slice を再利用する。
        /// 全部この frame に使われているか、大きさが合わなければ −1(置かない)。
        /// </summary>
        public int Store(in StreamKey key,ImageTile tile,int frame){
            if(tile==null||tile.Width!=this.TileSize||tile.Height!=this.TileSize){this.Rejected++;return -1;}
            if(this.sliceByKey.TryGetValue(key,out int existing)){this.lastUsedFrame[existing]=frame;return existing;}
            int slice;
            if(this.free.Count>0){slice=this.free.Pop();}
            else{
                slice=-1;int oldest=int.MaxValue;
                for(int i=0;i<this.Capacity;i++){
                    if(this.occupied[i]&&!this.required.Contains(this.keyBySlot[i])&&!this.unapplied[i]&&this.lastUsedFrame[i]<frame&&this.lastUsedFrame[i]<oldest){oldest=this.lastUsedFrame[i];slice=i;}
                }
                if(slice<0){this.Rejected++;return -1;}
                this.sliceByKey.Remove(this.keyBySlot[slice]);this.Evictions++;
            }
            byte[] data=this.PrepareData(tile);
            this.Texture.SetPixelData(data,0,slice);
            this.sliceByKey[key]=slice;this.keyBySlot[slice]=key;this.occupied[slice]=true;this.lastUsedFrame[slice]=frame;
            if(!this.unapplied[slice]){this.unapplied[slice]=true;this.unappliedSlices.Add(slice);}
            this.dirty=true;this.Uploads++;
            return slice;
        }

        private byte[] PrepareData(ImageTile tile){
            if(this.IsBc1){
                if(tile.Format==ImageTileFormat.Bc1){return tile.Data;}
                return Bc1.EncodeImage(tile.Data,tile.Width,tile.Height);
            }
            return tile.Format==ImageTileFormat.Rgba32?tile.Data:Bc1.DecodeImage(tile.Data,tile.Width,tile.Height);
        }

        /// <summary>置いたタイルを GPU へ送る(1 frame に 1 回)。</summary>
        public void Apply(){
            using var measure=PlanetTerrainGenerationMarkers.ColorUpload.Auto();
            if(!this.dirty){return;}
            this.Texture.Apply(false,false);
            this.dirty=false;
            for(int i=0;i<this.unappliedSlices.Count;i++){this.unapplied[this.unappliedSlices[i]]=false;}
            this.unappliedSlices.Clear();
        }

        public void Dispose(){
            // Play 中は Destroy、Edit Mode(テストなど)では DestroyImmediate(Edit Mode で Destroy を呼ぶとエラー)。
            if(this.Texture!=null){
                if(Application.isPlaying){UnityEngine.Object.Destroy(this.Texture);}else{UnityEngine.Object.DestroyImmediate(this.Texture);}
            }
            this.sliceByKey.Clear();
        }
    }

    /// <summary>
    /// Cell ごとの色のタイルを、ストリーミング(<see cref="StreamingHost"/>)で届けて <see cref="CellTileCache"/> に置き、Cell の draw の値として渡す
    /// (<see cref="IPlanetCellPropertySource"/>)。Cell の階層が pack の最大階層を超えるときは、最大階層の祖先のタイルを拡大して使う
    /// (テクセルが画素より大きくなる所。そこから先の細部は shader の手続きの細部が受け持つ)。自分のタイルが届くまでは、届いている最も近い祖先のタイルで描く。
    /// 書く値: _PlanetTileSlice.x = slice(タイルが無ければ −1)、_PlanetTileMap = (scaleU, scaleV, offsetU, offsetV)
    /// (面の UV からタイルの UV への変換。タイルの外周の border は隣へのにじみを防ぐ余白)。
    /// </summary>
    public sealed class StreamedCellTileSource:IPlanetCellPropertySource,IDisposable{
        private static readonly int SliceId=Shader.PropertyToID("_PlanetTileSlice");
        private static readonly int MapId=Shader.PropertyToID("_PlanetTileMap");
        private struct Want{public float Priority;public int Frame;}

        private readonly StreamingHost host;
        private readonly uint layer;
        private readonly int maximumLevel;
        private readonly CellTileCache cache;
        private readonly int border;
        private readonly IInterestWriter interest;
        private readonly IInterestWriter requiredInterest;
        private readonly Dictionary<StreamKey,Want> wants=new Dictionary<StreamKey,Want>();
        private readonly List<StreamKey> expired=new List<StreamKey>();
        private int frame;

        public int InterestFrames=2;
        public long ExactTiles{get;private set;}
        public long AncestorTiles{get;private set;}
        public long MissingTiles{get;private set;}

        /// <summary>診断用: 直近の WriteProperties の結果(Cell → 使ったタイルのキー・slice・変換)。1 Cell 1 件、上限 4096 件。</summary>
        public readonly Dictionary<PlanetCellKey,string> LastWrites=new Dictionary<PlanetCellKey,string>();

        public StreamedCellTileSource(StreamingHost host,uint layer,int maximumLevel,CellTileCache cache,int border){
            this.host=host??throw new ArgumentNullException(nameof(host));
            this.cache=cache??throw new ArgumentNullException(nameof(cache));
            if(maximumLevel<0||maximumLevel>StreamKey.MaximumLevel){throw new ArgumentOutOfRangeException(nameof(maximumLevel));}
            if(border<0||border*2>=cache.TileSize){throw new ArgumentOutOfRangeException(nameof(border));}
            this.layer=layer;this.maximumLevel=maximumLevel;this.border=border;
            this.interest=host.CreateInterest();
            this.requiredInterest=host.CreateInterest();
        }

        public CellTileCache Cache=>this.cache;
        private readonly HashSet<StreamKey> requiredKeys=new HashSet<StreamKey>();
        private readonly HashSet<StreamKey> requiredCandidates=new HashSet<StreamKey>();
        private float requiredPriority=1;
        public bool RequiredBudgetLimited{get;private set;}
        public bool RequiredTemporarilyBlocked=>this.cache.RequiredReservationTemporarilyBlocked;
        public int RequiredCount=>this.requiredKeys.Count;
        public int RequiredRequestedCount=>this.requiredCandidates.Count;
        public int RequiredMissing{get;private set;}

        /// <summary>
        /// SolarSystemの直近区間で使う色タイルをpackの最大階層へ対応付け、一括予約する。
        /// GPU upload前はPending。appendは複数Viewの結合用で、容量不足なら既存予約を維持する。
        /// </summary>
        public PlanetCellHeightStatus ReserveRequired(IReadOnlyList<PlanetCellKey> keys,float priority=1f,bool append=false){
            using var measure=PlanetTerrainGenerationMarkers.ColorReserve.Auto();
            if(keys==null){throw new ArgumentNullException(nameof(keys));}
            if(!float.IsFinite(priority)||priority<0){throw new ArgumentOutOfRangeException(nameof(priority));}
            if(!append){this.requiredCandidates.Clear();}
            foreach(var leaf in keys){
                var candidate=leaf;while(candidate.Level>this.maximumLevel){candidate=candidate.Parent();}
                if(!CellKeyMap.TryToStreamKey(this.layer,in candidate,out var key)){return PlanetCellHeightStatus.Unavailable;}
                this.requiredCandidates.Add(key);
            }
            this.RequiredBudgetLimited=!this.cache.TryReserveRequired(this.requiredCandidates,Time.frameCount);
            if(this.RequiredBudgetLimited){return PlanetCellHeightStatus.Pending;}
            this.requiredKeys.Clear();this.requiredKeys.UnionWith(this.requiredCandidates);this.requiredPriority=priority;
            return this.RefreshRequired();
        }
        /// <summary>予約を選び直さず、到着済みpayloadとGPU uploadの完了を確認する。</summary>
        public PlanetCellHeightStatus RefreshRequired(){
            this.RequiredMissing=0;
            bool unavailable=false;
            foreach(var key in this.requiredKeys){
                if(this.cache.TryGetSlice(in key,Time.frameCount,out _)){continue;}
                var state=this.host.GetState(key);
                if(state==PayloadState.Failed||state==PayloadState.Unavailable||state==PayloadState.Absent){unavailable=true;this.RequiredMissing++;continue;}
                if(state==PayloadState.Resident&&this.host.TryAcquire(key,out var lease)){
                    using(lease){
                        if(!(lease.Payload is ImageTile tile)){unavailable=true;this.RequiredMissing++;continue;}
                        int slice=this.cache.Store(in key,tile,Time.frameCount);
                        if(slice>=0&&this.cache.IsUploaded(slice)){continue;}
                    }
                }
                this.RequiredMissing++;
            }
            this.PublishRequiredInterest();
            return unavailable?PlanetCellHeightStatus.Unavailable:this.RequiredMissing==0?PlanetCellHeightStatus.Ready:PlanetCellHeightStatus.Pending;
        }
        private void PublishRequiredInterest(){
            this.requiredInterest.Begin();foreach(var key in this.requiredKeys){this.requiredInterest.Want(key,this.requiredPriority);}this.requiredInterest.End();
        }
        /// <summary>Camera・経路・地表セッションの変更時に直近区間の取得とslice保護を解除する。</summary>
        public void CancelRequiredPrediction(){
            this.requiredKeys.Clear();this.requiredCandidates.Clear();this.RequiredMissing=0;this.RequiredBudgetLimited=false;this.cache.CancelRequiredReservation();this.PublishRequiredInterest();
        }
        private readonly HashSet<StreamKey> predictionWants=new HashSet<StreamKey>();
        private readonly HashSet<StreamKey> predictionOwned=new HashSet<StreamKey>();
        private int predictionFrame=-1;
        public bool PredictionBudgetLimited{get;private set;}
        /// <summary>描画前の色タイル要求。GPU upload前はPending。予測だけでは表示タイルを追い出さない。</summary>
        public PlanetCellHeightStatus Predict(in PlanetCellKey key,float priority){
            if(this.predictionFrame!=Time.frameCount){
                foreach(var old in this.predictionWants){if(this.wants.TryGetValue(old,out var want)&&want.Priority<0)this.wants.Remove(old);}
                this.predictionWants.Clear();this.predictionFrame=Time.frameCount;this.PredictionBudgetLimited=false;
                this.expired.Clear();
                foreach(var owned in this.predictionOwned){if(this.cache.ReleaseUnusedPrediction(in owned,Time.frameCount))this.expired.Add(owned);}
                foreach(var old in this.expired)this.predictionOwned.Remove(old);
            }
            var candidate=key;while(candidate.Level>this.maximumLevel)candidate=candidate.Parent();
            if(!CellKeyMap.TryToStreamKey(this.layer,in candidate,out var streamKey))return PlanetCellHeightStatus.Unavailable;
            if(this.cache.TryGetSlice(in streamKey,Time.frameCount,out _))return PlanetCellHeightStatus.Ready;
            if(!this.predictionWants.Contains(streamKey)&&this.predictionWants.Count>=Math.Max(1,this.cache.Capacity/10)){this.PredictionBudgetLimited=true;return PlanetCellHeightStatus.Pending;}
            this.predictionWants.Add(streamKey);
            var state=this.host.GetState(streamKey);
            if(state==PayloadState.Failed||state==PayloadState.Unavailable||state==PayloadState.Absent)return PlanetCellHeightStatus.Unavailable;
            if(state==PayloadState.Resident&&this.host.TryAcquire(streamKey,out var lease)){
                using(lease){
                    if(!(lease.Payload is ImageTile tile))return PlanetCellHeightStatus.Unavailable;
                    if(this.cache.Contains(in streamKey)||(this.cache.CanStorePrediction(Time.frameCount)&&this.predictionOwned.Count<Math.Max(1,this.cache.Capacity/10))){
                        int slice=this.cache.Store(in streamKey,tile,Time.frameCount);
                        if(slice>=0){this.predictionOwned.Add(streamKey);if(this.cache.IsUploaded(slice))return PlanetCellHeightStatus.Ready;}
                    }else{this.PredictionBudgetLimited=true;
                    }
                }
            }
            this.Remember(streamKey,-1f/(1f+Math.Max(0,priority)));return PlanetCellHeightStatus.Pending;
        }
        /// <summary>予測経路の取消。通常の描画要求は維持する。</summary>
        public void CancelPrediction(){foreach(var key in this.predictionWants){if(this.wants.TryGetValue(key,out var w)&&w.Priority<0)this.wants.Remove(key);}this.predictionWants.Clear();}


        /// <summary>通常描画と同じupload済み祖先でcutを覆えるか。最終色解像度は変更しない。</summary>
        public PlanetCellHeightStatus CheckDrawableCut(IReadOnlyList<PlanetCellKey> keys,float priority=1){
            if(!float.IsFinite(priority)||priority<0)throw new ArgumentOutOfRangeException(nameof(priority));
            if(keys==null)throw new ArgumentNullException(nameof(keys));bool missing=false;
            foreach(var leaf in keys){var candidate=leaf;while(candidate.Level>this.maximumLevel)candidate=candidate.Parent();bool finest=true,found=false;
                while(true){
                    if(!CellKeyMap.TryToStreamKey(this.layer,in candidate,out var stream))return PlanetCellHeightStatus.Unavailable;
                    var state=this.host.GetState(stream);if(state==PayloadState.Failed||state==PayloadState.Unavailable||state==PayloadState.Absent)return PlanetCellHeightStatus.Unavailable;
                    if(this.TryResolve(in stream,priority,finest||candidate.Level==0,out _)){found=true;break;}
                    if(candidate.Level==0)break;candidate=candidate.Parent();finest=false;
                }
                missing|=!found;
            }
            return missing?PlanetCellHeightStatus.Pending:PlanetCellHeightStatus.Ready;
        }
        public void WriteProperties(in PlanetCellKey key,float priority,MaterialPropertyBlock block){
            PlanetCellKey candidate=key;
            while(candidate.Level>this.maximumLevel){candidate=candidate.Parent();}
            bool finest=true;
            while(true){
                if(CellKeyMap.TryToStreamKey(this.layer,in candidate,out StreamKey streamKey)){
                    if(this.TryResolve(in streamKey,priority,finest,out int slice)){
                        this.predictionOwned.Remove(streamKey);
                        if(finest){this.ExactTiles++;}else{this.AncestorTiles++;}
                        this.WriteMap(block,in candidate,slice);
                        if(this.LastWrites.Count<4096||this.LastWrites.ContainsKey(key)){this.LastWrites[key]="tile "+candidate.Face+"/"+candidate.Level+"/"+candidate.X.Low+"/"+candidate.Y.Low+" slice "+slice+(finest?"":" (ancestor)")+" frame "+this.frame;}
                        return;
                    }
                }
                if(candidate.Level==0){break;}
                candidate=candidate.Parent();finest=false;
            }
            this.MissingTiles++;
            block.SetVector(SliceId,new Vector4(-1,0,0,0));
            block.SetVector(MapId,new Vector4(1,1,0,0));
        }

        // タイルが GPU にあるか、host に届いていれば GPU へ置く。無ければ(finest のとき)取得を宣言する。
        private bool TryResolve(in StreamKey streamKey,float priority,bool finest,out int slice){
            if(this.cache.TryGetSlice(in streamKey,this.frame,out slice)){return true;}
            if(this.host.GetState(streamKey)==PayloadState.Resident&&this.host.TryAcquire(streamKey,out PayloadLease lease)){
                using(lease){
                    var tile=lease.Payload as ImageTile;
                    slice=this.cache.Store(in streamKey,tile,this.frame);
                }
                // 置いたばかりの slice は、GPU へ送る(Apply。描画の後)まで空なので、この frame は使わない(祖先のタイルで描く)。次の frame から使える。
                if(slice>=0&&this.cache.IsUploaded(slice)){return true;}
            }
            if(finest){this.Remember(streamKey,priority);}
            slice=-1;
            return false;
        }

        private void WriteMap(MaterialPropertyBlock block,in PlanetCellKey tileKey,int slice){
            PlanetCellSelector.FaceRange(in tileKey,out float s0,out float t0,out float size);
            float full=this.cache.TileSize;
            float inner=full-2*this.border;
            float scale=inner/(full*size);
            float offsetU=this.border/full-s0*scale,offsetV=this.border/full-t0*scale;
            block.SetVector(SliceId,new Vector4(slice,0,0,0));
            block.SetVector(MapId,new Vector4(scale,scale,offsetU,offsetV));
        }

        private void Remember(in StreamKey key,float priority){
            if(this.wants.TryGetValue(key,out Want existing)&&existing.Frame==this.frame&&existing.Priority>=priority){return;}
            this.wants[key]=new Want{Priority=priority,Frame=this.frame};
        }

        /// <summary>直近に問い合わせのあった未到着のタイルを宣言し、置いたタイルを GPU へ送る。描画の直後に毎 frame 呼ぶ。</summary>
        public void PublishInterest(int currentFrame){
            using var measure=PlanetTerrainGenerationMarkers.ColorPublish.Auto();
            this.frame=currentFrame;
            this.PublishRequiredInterest();
            this.expired.Clear();
            this.interest.Begin();
            foreach(KeyValuePair<StreamKey,Want> pair in this.wants){
                if(currentFrame-pair.Value.Frame>this.InterestFrames){this.expired.Add(pair.Key);continue;}
                this.interest.Want(pair.Key,pair.Value.Priority);
            }
            this.interest.End();
            for(int i=0;i<this.expired.Count;i++){this.wants.Remove(this.expired[i]);}
            this.cache.Apply();
        }

        public void Dispose(){
            this.CancelRequiredPrediction();this.requiredInterest.Dispose();
            this.interest.Dispose();
            this.wants.Clear();
        }
    }
}
