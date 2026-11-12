using System;
using System.Collections.Generic;

namespace Omni{
    /// <summary>
    /// 仮想シャドウマップの物理ページの割り当て。ページの番号は Unity の座標に固定した格子(段・X・Y)で、物理ページ(スロット)へ対応させる。
    /// <para>
    /// 1 フレーム: 画面が要るページの印(GPU のビット列。要求したときの窓の相対位置)を受け取り、まだ無いページを数え、
    /// 1 フレームの上限まで割り当てて描くページの一覧を作る。粗い段から先に割り当てる(どの画素にも早く何かの影が出るように)。
    /// 置き場が足りなければ、しばらく要求されていないページから外す(LRU)。今のフレームで要求されたページは外さない。
    /// </para>
    /// 光の向きが変わったときは、描いたページを「古い」として残しながら描き直す(<see cref="MarkAllStale"/>)。
    /// Unity の座標の原点が動いたときは、番号の意味が変わるので全部捨てる(<see cref="Clear"/>)。
    /// </summary>
    public sealed class OmniVirtualShadowPageCache{
        /// <summary>ページの番号(段と Unity の座標に固定した格子の X・Y)。</summary>
        public readonly struct PageKey:IEquatable<PageKey>{
            public readonly int Level;
            public readonly long X,Y;
            public PageKey(int level,long x,long y){this.Level=level;this.X=x;this.Y=y;}
            public bool Equals(PageKey other)=>this.Level==other.Level&&this.X==other.X&&this.Y==other.Y;
            public override bool Equals(object obj)=>obj is PageKey other&&this.Equals(other);
            public override int GetHashCode()=>HashCode.Combine(this.Level,this.X,this.Y);
            public override string ToString()=>$"L{this.Level}({this.X},{this.Y})";
        }

        /// <summary>このフレームに描くページ。</summary>
        public readonly struct RenderRequest{
            public readonly PageKey Key;
            public readonly int Slot;
            public RenderRequest(PageKey key,int slot){this.Key=key;this.Slot=slot;}
        }

        private sealed class Entry{
            public PageKey Key;
            public bool Used;
            public bool Rendered;
            public bool Stale;
            public int LastRequested;
            public int RenderedFrame;
        }

        private readonly OmniVirtualShadowSettings settings;
        private readonly Entry[] slots;
        private readonly Dictionary<PageKey,int> slotByKey=new Dictionary<PageKey,int>();
        private readonly Stack<int> free=new Stack<int>();
        private readonly HashSet<PageKey> requested=new HashSet<PageKey>();
        private readonly List<RenderRequest> renderList=new List<RenderRequest>();
        private readonly List<PageKey> missing=new List<PageKey>();
        private int frame;

        public OmniVirtualShadowPageCache(in OmniVirtualShadowSettings settings){
            this.settings=settings;
            this.slots=new Entry[settings.PhysicalPageCount];
            for(int i=0;i<this.slots.Length;i++){this.slots[i]=new Entry();}
            this.Clear();
        }

        public int UsedSlots=>this.slotByKey.Count;
        public int RequestedCount=>this.requested.Count;
        /// <summary>要求されたのに、まだ描いていないページの数(前のフレームの計画の後)。</summary>
        public int PendingCount{get;private set;}
        public IReadOnlyList<RenderRequest> RenderList=>this.renderList;
        /// <summary>前の計画が、上限を外して足りないページを全部描く計画だったか。</summary>
        public bool LastPlanBurst{get;private set;}

        /// <summary>全部捨てる(Unity の座標の原点が動いたとき)。</summary>
        public void Clear(){
            this.slotByKey.Clear();this.free.Clear();this.requested.Clear();this.renderList.Clear();
            for(int i=this.slots.Length-1;i>=0;i--){this.slots[i].Used=false;this.slots[i].Rendered=false;this.slots[i].Stale=false;this.free.Push(i);}
            this.PendingCount=0;
        }

        /// <summary>描いたページを全部「古い」にする(光の向きが変わったとき)。中身は描き直すまで使う。</summary>
        public void MarkAllStale(){
            foreach(var entry in this.slots){if(entry.Used&&entry.Rendered){entry.Stale=true;}}
        }

        /// <summary>
        /// 光の座標(右・上、m。ページの格子と同じ原点)の範囲に重なる、描いたページを「古い」にする(動いた物・形が変わった物の範囲)。
        /// 中身は描き直すまで使う。古いページは次の計画で、足りないページの次に描き直される。戻り値は古くしたページの数。
        /// </summary>
        public int MarkStale(double minX,double maxX,double minY,double maxY){
            int count=0;
            foreach(var entry in this.slots){
                if(!entry.Used||!entry.Rendered||entry.Stale){continue;}
                double page=this.settings.PageTexels*this.settings.Texel(entry.Key.Level);
                if(entry.Key.X*page>=maxX||(entry.Key.X+1)*page<=minX||entry.Key.Y*page>=maxY||(entry.Key.Y+1)*page<=minY){continue;}
                entry.Stale=true;count++;
            }
            return count;
        }

        /// <summary>
        /// 画面が要るページの印を受け取る。bits は段 × ページ数のビット列(段 k の窓の (x, y) は k×PagesPerLevel + y×PagesPerAxis + x 番目)。
        /// windowX/windowY は、要求したフレームの各段の窓の左下のページの番号。
        /// </summary>
        public void SetRequests(uint[] bits,long[] windowX,long[] windowY){
            this.requested.Clear();
            int perLevel=this.settings.PagesPerLevel,perAxis=this.settings.PagesPerAxis;
            int levels=Math.Min(this.settings.Levels,Math.Min(windowX.Length,windowY.Length));
            for(int k=0;k<levels;k++){
                for(int i=0;i<perLevel;i++){
                    int bit=k*perLevel+i;
                    if(bit/32>=bits.Length){break;}
                    if((bits[bit>>5]&(1u<<(bit&31)))==0){continue;}
                    this.requested.Add(new PageKey(k,windowX[k]+i%perAxis,windowY[k]+i/perAxis));
                }
            }
        }

        private readonly List<PageKey> stale=new List<PageKey>();
        private readonly List<(int Frame,PageKey Key)> aged=new List<(int Frame,PageKey Key)>();

        /// <summary>
        /// このフレームに描くページを決める。要求されたページのうち、まだ無いもの(粗い段から)、次に古いもの(光の向きが変わった)、の順に上限まで。
        /// さらに refreshBudget 枚まで、要求されている描画済みのページを、描いてから長いものから描き直す
        /// (動く物の影は、描いたページを使い回すと古い位置に残る。全部のページが順に描き直され、数秒以内に追いつく)。
        /// <para>
        /// burstWhenMostlyMissing: 要求されたページのうち描画済み(古いものも含む)が半分未満のとき(起動直後、カメラが飛んだ直後、全部捨てた直後)は、
        /// 1 フレームの上限を外して足りないページを全部描く(影が何十フレームもかけて徐々に出るのを避ける)。
        /// 光の向きが変わって描画済みが「古い」になっただけのときは、描画済みが残っているので上限は外れない。
        /// </para>
        /// </summary>
        public IReadOnlyList<RenderRequest> Plan(int refreshBudget=0,bool burstWhenMostlyMissing=false){
            this.frame++;
            int rendered=0;
            this.renderList.Clear();this.missing.Clear();
            var stale=this.stale;stale.Clear();this.aged.Clear();
            foreach(var key in this.requested){
                if(this.slotByKey.TryGetValue(key,out int slot)){
                    Entry entry=this.slots[slot];
                    entry.LastRequested=this.frame;
                    if(entry.Rendered){rendered++;}
                    if(!entry.Rendered){this.missing.Add(key);}else if(entry.Stale){stale.Add(key);}else if(refreshBudget>0){this.aged.Add((entry.RenderedFrame,key));}
                }else{
                    this.missing.Add(key);
                }
            }
            // 粗い段から(どの画素にも早く影を出す)。
            this.missing.Sort((a,b)=>b.Level.CompareTo(a.Level));
            stale.Sort((a,b)=>b.Level.CompareTo(a.Level));
            this.LastPlanBurst=burstWhenMostlyMissing&&this.requested.Count>0&&rendered*2<this.requested.Count;
            int budget=this.LastPlanBurst?int.MaxValue:this.settings.PagesPerFrame;
            foreach(var key in this.missing){
                if(this.renderList.Count>=budget){break;}
                if(!this.TryAcquire(key,out int slot)){break;}
                this.renderList.Add(new RenderRequest(key,slot));
            }
            foreach(var key in stale){
                if(this.renderList.Count>=budget){break;}
                this.renderList.Add(new RenderRequest(key,this.slotByKey[key]));
            }
            int planned=0;
            foreach(var r in this.renderList){if(!this.slots[r.Slot].Rendered){planned++;}}
            this.PendingCount=this.missing.Count-planned;
            if(refreshBudget>0&&this.aged.Count>0){
                this.aged.Sort((a,b)=>a.Frame.CompareTo(b.Frame));
                for(int i=0;i<this.aged.Count&&i<refreshBudget;i++){
                    this.renderList.Add(new RenderRequest(this.aged[i].Key,this.slotByKey[this.aged[i].Key]));
                }
            }
            return this.renderList;
        }

        /// <summary>描き終えたページを記録する(<see cref="Plan"/> の一覧を全部描いた後)。</summary>
        public void MarkRendered(){this.MarkRendered(this.renderList);}

        /// <summary>
        /// 実際に描いたページだけを記録する。計画に入れたが描かなかったページ(今の窓の外など)は「まだ描いていない」のまま残す
        /// (描いた扱いにすると、置き場に残っていた前のページの中身が影として使われる)。
        /// </summary>
        public void MarkRendered(IReadOnlyList<RenderRequest> drawn){
            for(int i=0;i<drawn.Count;i++){
                RenderRequest r=drawn[i];
                Entry entry=this.slots[r.Slot];
                // 計画の後にスロットが別のページへ移っていたら記録しない。
                if(!entry.Used||!entry.Key.Equals(r.Key)){continue;}
                entry.Rendered=true;entry.Stale=false;entry.RenderedFrame=this.frame;
            }
        }

        private bool TryAcquire(PageKey key,out int slot){
            if(this.slotByKey.TryGetValue(key,out slot)){return true;}
            if(this.free.Count==0){
                // しばらく要求されていないページから外す(このフレームで要求されたものは外さない)。
                int victim=-1,oldest=int.MaxValue;
                for(int i=0;i<this.slots.Length;i++){
                    Entry e=this.slots[i];
                    if(!e.Used||e.LastRequested>=this.frame){continue;}
                    if(e.LastRequested<oldest){oldest=e.LastRequested;victim=i;}
                }
                if(victim<0){slot=-1;return false;}
                this.slotByKey.Remove(this.slots[victim].Key);
                this.slots[victim].Used=false;
                this.free.Push(victim);
            }
            slot=this.free.Pop();
            Entry entry=this.slots[slot];
            entry.Key=key;entry.Used=true;entry.Rendered=false;entry.Stale=false;entry.LastRequested=this.frame;
            this.slotByKey.Add(key,slot);
            return true;
        }

        /// <summary>
        /// ページ表(段 × PagesPerAxis² の uint)を作る。値は 0 = 無し、それ以外 = スロット + 1。窓は今のフレームの各段の窓。
        /// 描き終えたページだけを載せる(古いページも載せる)。
        /// </summary>
        public void BuildTable(uint[] table,long[] windowX,long[] windowY){
            Array.Clear(table,0,table.Length);
            int perAxis=this.settings.PagesPerAxis,perLevel=this.settings.PagesPerLevel;
            foreach(var pair in this.slotByKey){
                Entry entry=this.slots[pair.Value];
                if(!entry.Rendered){continue;}
                PageKey key=pair.Key;
                if(key.Level>=windowX.Length){continue;}
                long x=key.X-windowX[key.Level],y=key.Y-windowY[key.Level];
                if(x<0||y<0||x>=perAxis||y>=perAxis){continue;}
                table[key.Level*perLevel+(int)y*perAxis+(int)x]=(uint)pair.Value+1;
            }
        }

        /// <summary>要求されたページを段ごとに数えた文字列(診断用。"段:数" を並べる)。</summary>
        public string RequestedByLevel(){
            var counts=new int[this.settings.Levels];
            var minX=new long[counts.Length];var maxX=new long[counts.Length];var minY=new long[counts.Length];var maxY=new long[counts.Length];
            for(int k=0;k<counts.Length;k++){minX[k]=minY[k]=long.MaxValue;maxX[k]=maxY[k]=long.MinValue;}
            foreach(var key in this.requested){
                if(key.Level>=counts.Length){continue;}
                int k=key.Level;counts[k]++;
                minX[k]=Math.Min(minX[k],key.X);maxX[k]=Math.Max(maxX[k],key.X);minY[k]=Math.Min(minY[k],key.Y);maxY[k]=Math.Max(maxY[k],key.Y);
            }
            var text=new System.Text.StringBuilder();
            // 段:数(要求の範囲の幅×高さ、ページ)
            for(int k=0;k<counts.Length;k++){if(counts[k]>0){text.Append(k).Append(':').Append(counts[k]).Append('(').Append(maxX[k]-minX[k]+1).Append('x').Append(maxY[k]-minY[k]+1).Append(") ");}}
            return text.ToString().TrimEnd();
        }

        /// <summary>スロットのページの番号(検証用)。</summary>
        public bool TryGetSlot(PageKey key,out int slot)=>this.slotByKey.TryGetValue(key,out slot);
        public bool IsRendered(int slot)=>this.slots[slot].Used&&this.slots[slot].Rendered;
        public bool IsStale(int slot)=>this.slots[slot].Stale;
    }
}
