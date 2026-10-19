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
                    if(this.occupied[i]&&this.lastUsedFrame[i]<frame&&this.lastUsedFrame[i]<oldest){oldest=this.lastUsedFrame[i];slice=i;}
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
        }

        public CellTileCache Cache=>this.cache;

        public void WriteProperties(in PlanetCellKey key,float priority,MaterialPropertyBlock block){
            PlanetCellKey candidate=key;
            while(candidate.Level>this.maximumLevel){candidate=candidate.Parent();}
            bool finest=true;
            while(true){
                if(CellKeyMap.TryToStreamKey(this.layer,in candidate,out StreamKey streamKey)){
                    if(this.TryResolve(in streamKey,priority,finest,out int slice)){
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
            this.frame=currentFrame;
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
            this.interest.Dispose();
            this.wants.Clear();
        }
    }
}
